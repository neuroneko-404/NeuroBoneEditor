using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

public partial class BoneEditorPanel
{
    private IDalamudPluginInterface? _modelPi;
    private IServiceProvider? _modelServices;
    private volatile List<ViewerModelPart> _modelParts = new();
    private readonly MeshRasterizer _meshRasterizer = new();
    private readonly List<(Vector3[] Corners, int[] Indices)> _meshDrawn = new();
    private readonly List<ViewerModelPart> _meshLooks = new();
    private IDalamudTextureWrap? _meshImage;
    private bool _meshImageFailed;
    private readonly Dictionary<string, Matrix4x4> _meshBones = new();
    private volatile Dictionary<string, SkinPoint> _skinDots = new();
    private volatile HashSet<string> _usedBones = new();
    private string _modelStatus = "Models not loaded yet.";
    private nint _modelsFor;
    private volatile bool _modelLoading;
    private bool _showMeshes = true;
    private bool _showSkeleton = true;
    private bool _meshKeyValid;
    private int _meshKey;

    private static readonly string[] MeshGroups = { "Body", "Face", "Hair", "Ear", "Tail", "Gear", "Other" };

    // Only the bare character is shown at first. "Other" is for creatures that are not built like a player.
    private readonly HashSet<string> _meshGroupsShown = new() { "Body", "Face", "Hair", "Ear", "Tail", "Other" };

    private bool MeshShown(ViewerModelPart part, List<ViewerModelPart> parts)
    {
        if (!part.Visible || !_meshGroupsShown.Contains(part.Group))
            return false;

        // Clothing brings its own skin. Leave out the bare body underneath, or it would poke through.
        return part.Group != "Body" || !_meshGroupsShown.Contains("Gear")
            || !parts.Any(p => p.Group == "Gear" && p.Visible && p.Slot == part.Slot);
    }

    private void DrawMeshControls()
    {
        if (!_showMeshes)
            return;

        var parts = _modelParts;
        Im.Text(_modelStatus);
        if (parts.Count == 0 || !Im.Tree.Header("View options##viewoptions"u8))
            return;

        var first = true;
        foreach (var group in MeshGroups)
        {
            if (!parts.Any(p => p.Group == group))
                continue;

            if (!first)
                Im.Line.Same();

            first = false;
            var shown = _meshGroupsShown.Contains(group);

            // Many Miqo'te mods keep the ears in the tail file, so this box then controls both.
            var label = group == "Tail" && parts.Any(p => p.Group == "Tail" && p.BoneNames.Any(b => b.StartsWith("j_mimi", StringComparison.Ordinal)))
                ? "Tail + ears"
                : group;
            if (CtrlHelper.Checkbox($"{label}##group{group}", ref shown))
            {
                if (shown)
                    _meshGroupsShown.Add(group);
                else
                    _meshGroupsShown.Remove(group);
            }
            CtrlHelper.AddHoverText(group switch
            {
                "Gear" => "Shows the clothes your character wears. Leave this off to see the bare body.\nOnly this view changes, not the game.",
                "Other" => "Everything that fits none of the other boxes.\nOnly this view changes, not the game.",
                _ => "Shows or hides this part here. Only this view changes, not the game."
            });
        }

        if (!Im.Tree.Header("Model parts##modelparts"u8))
            return;

        for (var i = 0; i < parts.Count; i++)
        {
            var visible = parts[i].Visible;
            if (CtrlHelper.Checkbox($"{parts[i].Group}: {parts[i].Label} ({parts[i].TriangleCount} triangles)##part{i}", ref visible))
                parts[i].Visible = visible;
            CtrlHelper.AddHoverText("Shows or hides this one piece here. Only this view changes, not the game.\nTriangles are the tiny flat pieces a model is made of. The number only tells you how detailed it is.");
        }
    }

    private void LoadModelsIfNeeded()
    {
        var address = GetEditedCharacterAddress();
        if (_showMeshes && address != 0 && address != _modelsFor && !_modelLoading)
            StartModelLoad(address);
    }

    private void StartModelLoad(nint address)
    {
        _modelsFor = address;
        _modelStatus = "Finding the models your character is wearing...";
        try
        {
            if (_modelPi == null)
            {
                _modelStatus = "Models unavailable: plugin interface missing.";
                return;
            }

            var index = BoneSkeletonReader.ObjectIndex(address);
            var found = new global::Penumbra.Api.IpcSubscribers.GetGameObjectResourcePaths(_modelPi).Invoke(new[] { index });
            var entries = new List<(string Resolved, string GamePath)>();
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (found.Length > 0 && found[0] != null)
            {
                foreach (var pair in found[0]!)
                {
                    foreach (var path in pair.Value)
                        files.TryAdd(path, pair.Key);

                    string? gamePath = null;
                    foreach (var candidate in pair.Value)
                    {
                        if (candidate.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase))
                        {
                            gamePath = candidate;
                            break;
                        }
                    }

                    if (gamePath != null)
                        entries.Add((pair.Key, gamePath));
                }
            }

            if (entries.Count == 0)
            {
                _modelStatus = "Penumbra reported no model files for this character.";
                return;
            }

            var data = _modelServices?.GetService(typeof(Dalamud.Plugin.Services.IDataManager)) as Dalamud.Plugin.Services.IDataManager;
            var race = BoneSkeletonReader.RaceCode(address);
            var deformerPath = new global::Penumbra.Api.IpcSubscribers.ResolveGameObjectPath(_modelPi)
                .Invoke(ModelMeshLoader.RacialDeformerPath, index);
            var nodes = new List<BoneNode>();
            BoneSkeletonReader.Read(address, nodes);
            var boneParents = new Dictionary<string, string>();
            foreach (var node in nodes)
            {
                if (node.Parent >= 0)
                    boneParents.TryAdd(node.Name, nodes[node.Parent].Name);
            }

            byte[]? ReadFile(string resolved, string gamePath)
                => System.IO.Path.IsPathRooted(resolved) && System.IO.File.Exists(resolved)
                    ? System.IO.File.ReadAllBytes(resolved)
                    : data?.GetFile(data.FileExists(resolved) ? resolved : gamePath)?.Data;

            // Ask Penumbra as well, so a body mod is used if there is one.
            var resolver = new global::Penumbra.Api.IpcSubscribers.ResolveGameObjectPath(_modelPi);
            var baseBody = ModelMeshLoader.FindBaseBody(race, gamePath =>
            {
                var resolved = resolver.Invoke(gamePath, index);
                var exists = System.IO.Path.IsPathRooted(resolved) ? System.IO.File.Exists(resolved) : data?.FileExists(resolved) == true;
                return exists ? resolved : null;
            });

            _modelLoading = true;
            _modelStatus = $"Loading {entries.Count} models...";
            Task.Run(() =>
            {
                try
                {
                    var (parts, status) = ModelMeshLoader.Load(entries, baseBody, ReadFile, deformerPath, race, boneParents, files);
                    var dots = ModelMeshLoader.FindFaceDots(parts, boneParents);
                    foreach (var (bone, dot) in ModelMeshLoader.FindChestDots(parts))
                        dots.TryAdd(bone, dot);
                    _skinDots = dots;
                    _usedBones = ModelMeshLoader.FindUsedBones(parts);
                    _modelParts = parts;
                    _modelStatus = status;
                }
                catch (Exception ex)
                {
                    _modelStatus = $"Loading models failed: {ex.Message}";
                    _logger.Error($"Model loading failed: {ex}");
                }
                finally
                {
                    _modelLoading = false;
                }
            });
        }
        catch (Exception ex)
        {
            _modelStatus = $"Could not list models: {ex.Message}";
            _logger.Error($"Listing models failed: {ex}");
        }
    }

    private void DrawMeshLayer(Vector2 min, Vector2 max)
    {
        if (!_showMeshes || _meshImageFailed)
            return;

        var parts = _modelParts;
        var width = Math.Clamp((int)MathF.Ceiling(max.X - min.X), 1, 4096);
        var height = Math.Clamp((int)MathF.Ceiling(max.Y - min.Y), 1, 4096);
        var hash = new HashCode();
        hash.Add(_viewYaw);
        hash.Add(_viewPitch);
        hash.Add(_viewScale);
        hash.Add(_viewPan);
        hash.Add(_viewCenter);
        hash.Add(width);
        hash.Add(height);
        foreach (var node in _viewNodes)
            hash.Add(node.Skin);

        var any = false;
        foreach (var part in parts)
        {
            var shown = MeshShown(part, parts);
            hash.Add(part.GetHashCode());
            hash.Add(shown);
            any |= shown;
        }

        if (!any)
            return;

        var key = hash.ToHashCode();
        if (!_meshKeyValid || key != _meshKey)
        {
            try
            {
                RenderMeshes(parts, width, height, FreeViewSize(max - min) * 0.5f + _viewPan);
            }
            catch (Exception ex)
            {
                // Stop instead of failing again on every frame.
                _meshImageFailed = true;
                _modelStatus = $"Could not draw the meshes: {ex.Message}";
                _logger.Error($"Drawing the viewer meshes failed: {ex}");
                return;
            }

            _meshKey = key;
            _meshKeyValid = true;
        }

        if (_meshImage != null)
            Im.Window.DrawList.Image(_meshImage.Id, min, min + new Vector2(width, height));
    }

    private void RenderMeshes(List<ViewerModelPart> parts, int width, int height, Vector2 center)
    {
        var view = MeshViewMatrix(_viewCenter, _viewYaw, _viewPitch)
            * Matrix4x4.CreateScale(_viewScale, -_viewScale, _viewScale)
            * Matrix4x4.CreateTranslation(center.X, center.Y, 0f);

        // Same live bones the skeleton dots are drawn from, so both always agree.
        _meshBones.Clear();
        foreach (var node in _viewNodes)
        {
            if (node.HasSkin && node.Name.Length > 0)
                _meshBones.TryAdd(node.Name, node.Skin * view);
        }

        _meshDrawn.Clear();
        _meshLooks.Clear();
        foreach (var part in parts)
        {
            if (!MeshShown(part, parts))
                continue;

            var palette = new Matrix4x4[part.BoneNames.Length];
            var available = new bool[part.BoneNames.Length];
            for (var i = 0; i < palette.Length; i++)
                available[i] = _meshBones.TryGetValue(part.BoneNames[i], out palette[i]);

            var fallbackBone = part.Group is "Face" or "Hair" or "Ear" ? "j_kao" : "j_kosi";
            if (!_meshBones.TryGetValue(fallbackBone, out var fallback))
                fallback = view;

            if (part.Screen.Length != part.Positions.Length)
                part.Screen = new Vector3[part.Positions.Length];

            const int block = 2048;
            Parallel.For(0, (part.Positions.Length + block - 1) / block, b =>
            {
                var end = Math.Min(part.Positions.Length, (b + 1) * block);
                for (var v = b * block; v < end; v++)
                    part.Screen[v] = part.Skin(v, palette, available, fallback);
            });
            _meshDrawn.Add((part.Screen, part.Indices));
            _meshLooks.Add(part);
        }

        Parallel.ForEach(_meshLooks, part => part.UpdateShades());
        _meshRasterizer.Render(width, height, _meshDrawn, null, _meshLooks);

        var textures = (ITextureProvider?)((IServiceProvider?)_modelPi)?.GetService(typeof(ITextureProvider))
            ?? throw new InvalidOperationException("no texture service");
        var image = textures.CreateFromRaw(RawImageSpecification.Rgba32(width, height), _meshRasterizer.Pixels, "BoneEditorViewer");
        _meshImage?.Dispose();
        _meshImage = image;
    }

    /// <summary>The same turn and tilt as <see cref="ViewProject"/>, as a matrix. Z is the distance towards the viewer.</summary>
    internal static Matrix4x4 MeshViewMatrix(Vector3 center, float yaw, float pitch)
    {
        var (sinY, cosY) = MathF.SinCos(yaw);
        var (sinP, cosP) = MathF.SinCos(pitch);
        return Matrix4x4.CreateTranslation(-center) * new Matrix4x4(
            cosY, sinY * sinP, -sinY * cosP, 0f,
            0f, cosP, sinP, 0f,
            sinY, -cosY * sinP, cosY * cosP, 0f,
            0f, 0f, 0f, 1f);
    }
}
