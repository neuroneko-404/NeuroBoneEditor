using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using Dalamud.Interface.Utility;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.UI.Windows.Controls;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>Fitting clothes to another body than the character's: any body mod in Penumbra, in any of its sizes.</summary>
public sealed partial class SculptTab
{
    private List<(string Folder, string Name)>? _bodyMods;
    private bool _findingBodies;
    private readonly ConcurrentDictionary<string, List<ModOptionGroup>?> _bodySizes = new();
    private readonly ConcurrentDictionary<string, SculptMesh?> _otherBodies = new();
    private readonly Dictionary<SculptMesh, int> _otherHidden = new();
    private Guid _bodyChanged;

    /// <summary>The body the clothes in the view are fitted to. Null for the character's own.</summary>
    private FitBody? WantedBody
        => _fitPage ? OpenClothes.Select(c => c.Body).FirstOrDefault(b => b != null) : null;

    /// <summary>The body to fit to and to show: the character's own, or another one once it is loaded.</summary>
    private SculptMesh? BodyMesh
    {
        get
        {
            if (WantedBody is not { } wanted)
                return _mesh;
            if (!_otherBodies.TryGetValue(wanted.Key, out var mesh))
            {
                LoadOtherBody(wanted);
                return null;
            }

            if (mesh != null)
            {
                var hidden = _hiddenBits.Aggregate(_hiddenBits.Count, (sum, bit) => sum ^ bit.GetHashCode());
                if (!_otherHidden.TryGetValue(mesh, out var known) || known != hidden)
                {
                    mesh.Hide(_hiddenBits);
                    _otherHidden[mesh] = hidden;
                }
            }

            return mesh;
        }
    }

    private void LoadOtherBody(FitBody body)
    {
        // Marked while loading. A failure stays null, and the message says so.
        if (_sources is not { } sources || !_otherBodies.TryAdd(body.Key + "|loading", null))
            return;

        Task.Run(() =>
        {
            SculptMesh? mesh = null;
            try
            {
                var mod = new ModModels(Path.Combine(sources.ModFolder, body.Mod));
                var files = SculptBodies.BodyFiles(mod, body.Options, sources.Body);
                var (parts, _) = ModelMeshLoader.Load(sources.Worn, files, _live.ReadFile, sources.Deformer, sources.Race, sources.BoneParents, sources.Files);
                mesh = new SculptMesh(parts);
                if (mesh.Base.Length == 0)
                    mesh = null;
            }
            catch (Exception ex)
            {
                _logger.Error($"Loading the body {body.Label} failed: {ex}");
            }

            if (mesh == null)
                _itemMessage = $"Could not load {body.Label}. Is the mod still there?";
            _otherBodies[body.Key] = mesh;
        });
    }

    private bool BodyLoading(FitBody body)
        => _otherBodies.ContainsKey(body.Key + "|loading") && !_otherBodies.ContainsKey(body.Key);

    private void FindBodyMods()
    {
        if (_findingBodies || _sources is not { } sources)
            return;

        Dictionary<string, string> mods;
        try
        {
            mods = _live.Mods();
        }
        catch (Exception ex)
        {
            _logger.Error($"Listing the mods failed: {ex}");
            return;
        }

        _findingBodies = true;
        Task.Run(() =>
        {
            try
            {
                _bodyMods = SculptBodies.FindBodyMods(sources.ModFolder, mods);
            }
            catch (Exception ex)
            {
                _logger.Error($"Looking for body mods failed: {ex}");
                _bodyMods = [];
            }
            finally
            {
                _findingBodies = false;
            }
        });
    }

    private List<ModOptionGroup>? SizesOf(string folder)
    {
        if (_bodySizes.TryGetValue(folder, out var known))
            return known;
        if (_sources is not { } sources || !_bodySizes.TryAdd(folder, null))
            return null;

        Task.Run(() =>
        {
            try
            {
                _bodySizes[folder] = SculptBodies.SizeGroups(new ModModels(Path.Combine(sources.ModFolder, folder)));
            }
            catch (Exception ex)
            {
                _logger.Error($"Reading the sizes of {folder} failed: {ex}");
                _bodySizes[folder] = [];
            }
        });
        return null;
    }

    /// <summary>A step title in pink, so the order is clear at a glance.</summary>
    private static void Step(string title)
    {
        using var color = Im.Color.Push(ImGuiColor.Text, NeuroStyle.Selected);
        Im.TextWrapped(title);
    }

    /// <summary>The name without the body it was for, such as "SOLNA" for "SOLNA (Bibo+ Large)".</summary>
    private static string BaseName(ClothesPreset preset)
        => preset.Body is { Label.Length: > 0 } body && preset.Name.EndsWith($" ({body.Label})") ? preset.Name[..^(body.Label.Length + 3)] : preset.Name;

    /// <summary>Which body to fit to: the character's own, or a body mod in one of its sizes.</summary>
    private void DrawFitTo(ClothesPreset preset)
    {
        var body = preset.Body;
        Step("1. Body to fit to");
        CtrlHelper.AddHoverText("Fit these clothes to your own body, or to any body mod you have in Penumbra, in any of its sizes.\nThe body mods hold the same shapes as the devkits of their makers, so no Blender is needed.");
        Im.Item.SetNextWidthFull();
        using (var combo = Im.Combo.Begin("##fitto"u8, body?.Name is { Length: > 0 } name ? name : "My body", ComboFlags.HeightLarge))
        {
            if (!combo)
            {
                CtrlHelper.AddHoverText("Fit to your own body, or to another body and size.\nTo make clothes for many bodies: pick one, press Fit all + save in mod, then the next.");
            }
            else
            {
                if (_bodyMods == null)
                    FindBodyMods();
                if (Im.Selectable("My body"u8, body == null))
                    SetBody(preset, null);
                if (_bodyMods == null)
                    NeuroStyle.Note("Looking for body mods...");
                else if (_bodyMods.Count == 0)
                    NeuroStyle.Note("No body mods found in Penumbra.");
                else
                    foreach (var (folder, modName) in _bodyMods)
                    {
                        if (Im.Selectable($"{modName}##{folder}", body?.Mod == folder) && body?.Mod != folder)
                            SetBody(preset, new FitBody { Mod = folder, Name = modName, Label = SculptBodies.LabelOf(modName, new Dictionary<string, List<string>>()) });
                    }
            }
        }

        if (body == null)
        {
            NeuroStyle.Note("Click to pick another body and size instead, such as Bibo+ or Rue+.");
            return;
        }

        if (BodyLoading(body))
            NeuroStyle.Note($"Loading {body.Label}...");
        var sizes = SizesOf(body.Mod);
        if (sizes == null)
        {
            NeuroStyle.Note("Reading the sizes...");
            return;
        }

        if (sizes.Count == 0)
            NeuroStyle.Note("This body has only 1 size.");
        foreach (var group in sizes)
        {
            using var id = Im.Id.Push(group.Name);
            var chosen = body.Options.GetValueOrDefault(group.Name);
            Im.TextWrapped($"{group.Name}");
            Im.Item.SetNextWidthFull();
            using var combo = Im.Combo.Begin("##size"u8, chosen is { Count: > 0 } ? string.Join(", ", chosen) : "As the mod starts");
            if (!combo)
                continue;

            for (var o = 0; o < group.Options.Length; o++)
            {
                var option = group.Options[o];
                var on = chosen?.Contains(option) == true;
                if (!Im.Selectable($"{option}##o{o}", on) || on)
                    continue;

                var options = new Dictionary<string, List<string>>(body.Options) { [group.Name] = [option] };
                SetBody(preset, new FitBody { Mod = body.Mod, Name = body.Name, Options = options, Label = SculptBodies.LabelOf(body.Name, options) });
            }
        }
    }

    /// <summary>Fits the clothes to another body. A fit for the old body is kept as its own save when it is another body.</summary>
    private void SetBody(ClothesPreset preset, FitBody? body)
    {
        if (_fitting || _loadingItems)
            return;

        var fitted = preset.Item.Fitted.Count > 0 || preset.Item.Shapes.Count > 0;
        var otherBody = preset.Body?.Mod != body?.Mod;
        var baseName = BaseName(preset);
        var name = body == null ? baseName : $"{baseName} ({body.Label})";
        var target = preset;
        if (fitted && otherBody)
        {
            // Keep what was made for the old body, and make a new save for this one.
            var item = preset.Item.Copy();
            target = _clothes.Add(name, item);
            _itemMessage = $"Made \"{target.Name}\". \"{preset.Name}\" stays as it was.";
        }
        else
        {
            target.Name = name;
        }

        target.Body = body;
        target.Item.Shapes.Clear();
        target.Item.Fitted.Clear();
        target.Item.FitMarks.Clear();
        _clothes.Save(target);
        if (target != preset)
            OpenSaved(target);
        else
            LoadItems(true);
        _bodyChanged = target.Id;
    }

    /// <summary>Once the other body is there: the closest size of the clothes, then the fit.</summary>
    private void FitToChangedBody()
    {
        if (_bodyChanged == Guid.Empty || _loadingItems || _fitting || _loading || BodyMesh == null)
            return;

        var preset = OpenClothes.FirstOrDefault(c => c.Id == _bodyChanged);
        _bodyChanged = Guid.Empty;
        if (preset == null)
            return;

        if (preset.Item.Mod.Length > 0)
            _findSize = preset.Id;
        _fitAfterLoad = preset;
        LoadItems(true);
    }
}
