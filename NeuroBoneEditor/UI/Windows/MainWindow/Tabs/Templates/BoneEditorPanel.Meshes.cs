using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The bone editor: this file has the body in the 3D view.</summary>
public partial class BoneEditorPanel
{
    private IDalamudPluginInterface? _modelPi;
    private IServiceProvider? _modelServices;
    private readonly BodyColors _bodyColors;
    private volatile List<ViewerModelPart> _modelParts = new();
    // With where every dot is on the picture, and behind those the points the bones turn around.
    private readonly PosedPicture<Vector2[]> _meshPicture = new("BoneEditorViewer");
    private bool _meshImageFailed;
    private volatile Dictionary<string, SkinPoint> _skinDots = new();
    private volatile Dictionary<string, Vector3> _middles = new();
    private volatile HashSet<string> _usedBones = new();

    /// <summary>Bones that move something of the models, also through the bones below them.</summary>
    private volatile HashSet<string> _movingBones = new();
    private string _modelStatus = "Models not loaded yet.";
    private readonly ModelWatch _modelWatch = new();
    private volatile bool _modelsFailed;
    private volatile bool _modelLoading;
    private bool _showMeshes = true;
    private bool _showSkeleton = true;

    private readonly ViewerPartsMenu _partsMenu = new();

    /// <summary>Loads the models in the background when the character changed. Can be called every frame.</summary>
    private void LoadModelsIfNeeded(nint address)
    {
        var editor = _configuration.EditorConfiguration;
        if (_showMeshes)
            _bodyColors.Update(_modelParts, address, editor.ColorNow && _configuration.UISettings.PolygonLook == 0, editor.LookInFullDetail);

        if (_modelsFailed)
        {
            _modelsFailed = false;
            _modelWatch.Failed();
        }

        // Other models means the dots have to be placed again too.
        if (!_showMeshes || !_modelWatch.ShouldLoad(() => BoneSkeletonReader.ModelsKey(address)) || _modelLoading)
            return;

        _modelWatch.Started();
        if (!StartModelLoad(address))
            _modelWatch.Failed();
    }

    /// <returns>False if it could not start, such as when the character is not complete yet.</returns>
    private bool StartModelLoad(nint address)
    {
        _modelStatus = "Finding the models your character is wearing...";
        try
        {
            if (_modelPi == null)
            {
                _modelStatus = "Models unavailable: plugin interface missing.";
                return false;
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
                return false;
            }

            var shown = BoneSkeletonReader.ShownParts(address);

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
            _meshImageFailed = false;
            _modelStatus = $"Loading {entries.Count} models...";
            Task.Run(() =>
            {
                try
                {
                    var (parts, status) = ModelMeshLoader.Load(entries, baseBody, ReadFile, deformerPath, race, boneParents, files, shown: shown);
                    var dots = ModelMeshLoader.FindFaceDots(parts, boneParents);
                    foreach (var (bone, dot) in ModelMeshLoader.FindChestDots(parts))
                        dots.TryAdd(bone, dot);
                    _skinDots = dots;
                    _middles = ModelMeshLoader.FindMiddles(parts);
                    var used = ModelMeshLoader.FindUsedBones(parts);
                    var moving = new HashSet<string>();
                    foreach (var bone in used)
                    {
                        for (var up = bone; moving.Add(up) && boneParents.TryGetValue(up, out var parent);)
                            up = parent;
                    }

                    _usedBones = used;
                    _movingBones = moving;
                    _modelParts = parts;
                    _modelStatus = status;
                }
                catch (Exception ex)
                {
                    _modelStatus = $"Loading models failed: {ex.Message}";
                    _modelsFailed = true;
                    _logger.Error($"Model loading failed: {ex}");
                }
                finally
                {
                    _modelLoading = false;
                }
            });
            return true;
        }
        catch (Exception ex)
        {
            _modelStatus = $"Could not list models: {ex.Message}";
            _logger.Error($"Listing models failed: {ex}");
            return false;
        }
    }

    /// <param name="marks">Where the dots are now, and behind those the points the bones turn around, from the corner of the view.</param>
    /// <returns>The same for the picture that is shown, or null without one.</returns>
    private Vector2[]? DrawMeshLayer(Vector2 min, Vector2 max, Vector2[] marks)
    {
        if (!_showMeshes || _meshImageFailed)
            return null;

        var parts = _look?.Parts ?? _modelParts;
        var menu = _look == null ? _partsMenu : _lookMenu;
        var width = Math.Clamp((int)MathF.Ceiling(max.X - min.X), 1, 4096);
        var height = Math.Clamp((int)MathF.Ceiling(max.Y - min.Y), 1, 4096);
        var hash = new HashCode();
        hash.Add(_viewYaw);
        hash.Add(_viewPitch);
        hash.Add(_viewScale);
        hash.Add(_viewPan);
        hash.Add(_viewCenter);
        // The ruler and the text below take some room, which moves the middle.
        hash.Add(FreeViewSize(max - min));
        hash.Add(width);
        hash.Add(height);
        hash.Add(menu.Key);
        var behind = _look != null || ShownPose == ViewerPose.Vitruvian;
        hash.Add(behind ? _lookFrameKey : 0);
        hash.Add(_configuration.UISettings.PolygonLook);
        foreach (var node in _viewNodes)
            hash.Add(node.Skin);

        var any = false;
        foreach (var part in parts)
        {
            var shown = menu.IsShown(part, parts);
            hash.Add(part.GetHashCode());
            hash.Add(part.Paints);
            hash.Add(shown);
            any |= shown;
        }

        if (!any)
            return null;

        try
        {
            var textures = (ITextureProvider?)((IServiceProvider?)_modelPi)?.GetService(typeof(ITextureProvider))
                ?? throw new InvalidOperationException("no texture service");
            _meshPicture.Update(textures, hash.ToHashCode(), () =>
            {
                var center = FreeViewSize(max - min) * 0.5f + _viewPan;
                var view = MeshViewMatrix(_viewCenter, _viewYaw, _viewPitch)
                    * Matrix4x4.CreateScale(_viewScale, -_viewScale, _viewScale)
                    * Matrix4x4.CreateTranslation(center.X, center.Y, 0f);
                // Same live bones the skeleton dots are drawn from, so both always agree.
                return new PosedPicture<Vector2[]>.Scene(parts.Where(p => menu.IsShown(p, parts)).ToList(), new Dictionary<string, Matrix4x4>(_viewBones), view, width, height,
                    menu.Now(), _configuration.UISettings.PolygonLook, marks, behind ? _otherLimbs : null);
            });
        }
        catch (Exception ex)
        {
            // Stop instead of failing again on every frame.
            _meshImageFailed = true;
            _modelStatus = $"Could not draw the meshes: {ex.Message}";
            _logger.Error($"Drawing the viewer meshes failed: {ex}");
            return null;
        }

        _meshPicture.Show(min);
        return _meshPicture.Marks;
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
