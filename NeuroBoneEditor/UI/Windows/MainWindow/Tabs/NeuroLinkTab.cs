using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>Presets that link a Profile with things from other plugins, to apply them all at once. Cards on the left, the chosen preset on the right.</summary>
public class NeuroLinkTab : ITab<MainTabType>
{
    private readonly ProfileManager _profileManager;
    private readonly NeuroPresetStore _store;
    private readonly NeuroLinkPlugins _plugins;
    private readonly SculptPresetStore _sculpts;
    private readonly SculptLive _sculptLive;
    private readonly IObjectTable _objectTable;
    private readonly IDalamudPluginInterface _pi;
    private readonly Logger _logger;

    private List<(Guid Id, string Name)> _designs = new();
    private List<(Guid Id, string Name)> _collections = new();
    private string _status = string.Empty;
    private string _search = string.Empty;
    private NeuroPreset? _lastApplied;
    private long _lastDrawn = long.MinValue / 2;

    public NeuroLinkTab(ProfileManager profileManager, NeuroPresetStore store, NeuroLinkPlugins plugins, SculptPresetStore sculpts, SculptLive sculptLive, IObjectTable objectTable, IDalamudPluginInterface pi, Logger logger)
    {
        _profileManager = profileManager;
        _store = store;
        _plugins = plugins;
        _sculpts = sculpts;
        _sculptLive = sculptLive;
        _objectTable = objectTable;
        _pi = pi;
        _logger = logger;
    }

    public ReadOnlySpan<byte> Label
        => "NeuroLink"u8;

    public MainTabType Identifier
        => MainTabType.NeuroLink;

    private static float ButtonHeight
        => Im.Style.FrameHeight * 1.4f;

    public void DrawContent()
    {
        // Opening the tab picks up designs and collections made in the meantime.
        var now = Environment.TickCount64;
        if (now - _lastDrawn > 1000)
            RefreshLists();
        _lastDrawn = now;

        using var style = Im.Style.Push(ImStyleSingle.FrameRounding, 6f * ImGuiHelpers.GlobalScale)
            .Push(ImStyleDouble.ButtonTextAlign, new Vector2(0.5f, 0.5f));

        var available = Im.ContentRegion.Available;
        var listWidth = MathF.Min(260f * ImGuiHelpers.GlobalScale, available.X * 0.4f);
        using (var list = Im.Child.Begin("neuroPresetList"u8, new Vector2(listWidth, available.Y), true))
        {
            if (list)
                DrawList();
        }

        Im.Line.Same();
        using var details = Im.Child.Begin("neuroPresetDetails"u8, new Vector2(0, available.Y), true);
        if (!details)
            return;

        if (_store.Selected is { } preset)
            DrawPreset(preset);
        else
            Im.TextWrapped("No presets yet. Press New preset on the left. You can also right-click a profile in the Profiles tab and add it to a preset."u8);
    }

    private void DrawList()
    {
        if (NeuroStyle.Button("+ New preset", "newPreset", NeuroStyle.View, new Vector2(Im.ContentRegion.Available.X, ButtonHeight)))
            _store.Add(new NeuroPreset());

        Im.Separator();
        for (var i = 0; i < _store.Presets.Count; i++)
            DrawCard(_store.Presets[i], i);
    }

    private void DrawCard(NeuroPreset preset, int index)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var line = Im.Font.CalculateSize("X"u8).Y;
        var padding = new Vector2(10f, 7f) * scale;
        var size = new Vector2(Im.ContentRegion.Available.X, 2 * line + 2 * padding.Y + 3f * scale);
        if (NeuroStyle.Button(string.Empty, $"card{index}", preset == _store.Selected ? NeuroStyle.Selected : NeuroStyle.Choice, size))
            _store.Selected = preset;

        var bounds = Im.Item.Bounds;
        var dl = Im.Window.DrawList;
        using var clip = dl.PushClipRect(bounds, true);
        var name = string.IsNullOrWhiteSpace(preset.Name) ? "(no name)" : preset.Name;
        dl.Text(bounds.Minimum + padding, new Rgba32(26, 20, 38, 255), $"{name}");

        var summary = preset == _lastApplied ? $"{preset.LinkCount} linked, last applied" : $"{preset.LinkCount} linked";
        dl.Text(bounds.Minimum + padding + new Vector2(0, line + 3f * scale), new Rgba32(26, 20, 38, 170), $"{summary}");
    }

    private void DrawPreset(NeuroPreset preset)
    {
        // Fields remember what is typed in them by this ID, so every preset needs its own.
        using var id = Im.Id.Push(_store.Presets.IndexOf(preset));

        Im.Text("Preset name"u8);
        var name = preset.Name;
        Im.Item.SetNextWidthFull();
        if (Im.Input.Text("##name"u8, ref name, "Preset name..."u8, maxLength: 64))
        {
            preset.Name = name;
            _store.Save();
        }

        Im.Line.Spacing();
        var profiles = _profileManager.Profiles.Where(p => !p.IsTemporary).Select(p => (Id: p.UniqueId, Name: p.Name)).OrderBy(p => p.Name).ToList();
        if (DrawLink("Body shape", "Profile", NeuroStyle.Selected, profiles, preset.ProfileId, out var profileId))
        {
            preset.ProfileId = profileId;
            _store.Save();
        }

        var sculpts = _sculpts.Presets.Select(s => (s.Id, s.Name)).OrderBy(s => s.Name).Prepend((Id: NeuroPreset.NoSculpt, Name: "(take the sculpt off)")).ToList();
        if (DrawLink("Skin shape", _sculpts.Settings.WarningAccepted ? "Sculpt preset (experimental)" : "Sculpt preset (open the Sculpt tab first)", NeuroStyle.View,
                sculpts, preset.SculptId, out var sculptId))
        {
            preset.SculptId = sculptId;
            _store.Save();
        }

        if (DrawLink("Outfit", "Glamourer design", NeuroStyle.Choice, _designs, preset.DesignId, out var designId))
        {
            preset.DesignId = designId;
            _store.Save();
        }

        if (DrawLink("Mods", "Penumbra collection", NeuroStyle.Clipboard, _collections, preset.CollectionId, out var collectionId))
        {
            preset.CollectionId = collectionId;
            _store.Save();
        }

        var title = preset.TitleData ?? string.Empty;
        if (DrawLink("Title", Source("Honorific title", _plugins.TitleNote), TitleColor, _plugins.Titles, NeuroLinkPlugins.TitleId(title), out var titleId,
                NeuroLinkPlugins.TitleName(title)))
        {
            preset.TitleData = _plugins.TitleData(titleId);
            _store.Save();
        }

        if (DrawLink("Moodles", Source("Moodles preset or moodle", _plugins.MoodleNote), MoodleColor, _plugins.Moodles, preset.MoodleId, out var moodleId))
        {
            preset.MoodleId = moodleId;
            _store.Save();
        }

        if (DrawLink("Loci", Source("Loci preset or status", _plugins.LociNote), NeuroStyle.View, _plugins.Loci, preset.LociId, out var lociId))
        {
            preset.LociId = lociId;
            _store.Save();
        }

        if (NeuroStyle.Button("Apply to my character", "apply", NeuroStyle.Selected, new Vector2(Im.ContentRegion.Available.X, ButtonHeight * 1.25f)))
            ApplyPreset(preset);

        if (!string.IsNullOrEmpty(_status))
            Im.TextWrapped($"{_status}");

        Im.Line.Spacing();
        Im.Separator();
        Im.Line.Spacing();
        if (Im.Button("Duplicate##duplicate"u8))
            _store.Add(preset.Copy());

        Im.Line.Same();
        if (Im.Button("Refresh lists##refresh"u8))
            RefreshLists();
        CtrlHelper.AddHoverText("Look for new things made in the other plugins.");

        Im.Line.Same();
        using (Im.Disabled(!Im.Io.KeyControl))
        {
            if (Im.Button("Delete (hold Ctrl)##delete"u8))
                _store.Remove(preset);
        }
    }

    private static readonly Vector4 TitleColor = new(1.00f, 0.88f, 0.58f, 1f);
    private static readonly Vector4 MoodleColor = new(1.00f, 0.74f, 0.60f, 1f);

    private static string Source(string source, string note)
        => note.Length == 0 ? source : $"{source} ({note})";

    /// <summary>One linked item: a colored bar, what it does, and the list to pick from.</summary>
    private bool DrawLink(string title, string source, Vector4 color, IReadOnlyList<(Guid Id, string Name)> items, Guid current, out Guid picked,
        string? savedName = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        using var id = Im.Id.Push(title);
        bool changed;
        Im.Cursor.X += 14f * scale;
        using (Im.Group())
        {
            using (Im.Color.Push(ImGuiColor.Text, color))
                Im.Text(title);

            Im.Line.Same();
            using (Im.Color.Push(ImGuiColor.Text, new Vector4(0.62f, 0.60f, 0.70f, 1f)))
                Im.Text(source);

            changed = PickFrom("##pick"u8, items, current, out picked, savedName);
        }

        var bounds = Im.Item.Bounds;
        Im.Window.DrawList.Shape.RectangleFilled(new Vector2(bounds.Minimum.X - 12f * scale, bounds.Minimum.Y), new Vector2(bounds.Minimum.X - 8f * scale, bounds.Maximum.Y),
            new Rgba32((byte)(color.X * 255), (byte)(color.Y * 255), (byte)(color.Z * 255), 255), 2f * scale);
        Im.Line.Spacing();
        Im.Line.Spacing();
        return changed;
    }

    private bool PickFrom(ReadOnlySpan<byte> label, IReadOnlyList<(Guid Id, string Name)> items, Guid current, out Guid picked, string? savedName)
    {
        picked = current;
        var currentName = current == Guid.Empty ? "(none)" : items.FirstOrDefault(x => x.Id == current).Name ?? savedName ?? "(not found)";
        Im.Item.SetNextWidthFull();
        using var combo = Im.Combo.Begin(label, $"{currentName}");
        if (!combo)
            return false;

        if (Im.Window.Appearing)
        {
            _search = string.Empty;
            Im.Keyboard.SetFocusHere();
        }

        Im.Item.SetNextWidthFull();
        Im.Input.Text("##search"u8, ref _search, "Search..."u8, maxLength: 64);

        var changed = false;
        if (Im.Selectable("(none)"u8, current == Guid.Empty))
        {
            picked = Guid.Empty;
            changed = true;
        }

        foreach (var item in items)
        {
            if (!item.Name.Contains(_search, StringComparison.OrdinalIgnoreCase))
                continue;

            using var itemId = Im.Id.Push(item.Id.ToString());
            if (Im.Selectable($"{item.Name}", item.Id == current))
            {
                picked = item.Id;
                changed = true;
            }
        }

        return changed;
    }

    private void RefreshLists()
    {
        _status = string.Empty;
        _plugins.Refresh(_objectTable.LocalPlayer);
        try
        {
            _designs = new global::Glamourer.Api.IpcSubscribers.GetDesignList(_pi).Invoke()
                .Select(x => (Id: x.Key, Name: x.Value)).OrderBy(x => x.Name).ToList();
        }
        catch (Exception)
        {
            _designs = new List<(Guid Id, string Name)>();
            _status = "Could not read Glamourer designs. Is Glamourer loaded?";
        }

        try
        {
            _collections = new global::Penumbra.Api.IpcSubscribers.GetCollections(_pi).Invoke()
                .Select(x => (Id: x.Key, Name: x.Value)).OrderBy(x => x.Name).ToList();
        }
        catch (Exception)
        {
            _collections = new List<(Guid Id, string Name)>();
            _status = (_status + " Could not read Penumbra collections. Is Penumbra loaded?").Trim();
        }
    }

    private void ApplyPreset(NeuroPreset preset)
    {
        var player = _objectTable.LocalPlayer;
        if (player == null)
        {
            _status = "Your character is not loaded yet.";
            return;
        }

        _plugins.Refresh(player);
        var index = (int)player.ObjectIndex;
        var results = new List<string>();

        if (preset.CollectionId != Guid.Empty)
        {
            try
            {
                var (code, _) = new global::Penumbra.Api.IpcSubscribers.SetCollectionForObject(_pi).Invoke(index, preset.CollectionId);
                results.Add($"Penumbra: {code}");
            }
            catch (Exception ex)
            {
                results.Add("Penumbra: failed");
                _logger.Error($"NeuroLink Penumbra step failed: {ex}");
            }
        }

        if (preset.DesignId != Guid.Empty)
        {
            try
            {
                var code = new global::Glamourer.Api.IpcSubscribers.ApplyDesign(_pi).Invoke(preset.DesignId, index);
                results.Add($"Glamourer: {code}");
            }
            catch (Exception ex)
            {
                results.Add("Glamourer: failed");
                _logger.Error($"NeuroLink Glamourer step failed: {ex}");
            }
        }

        if (preset.ProfileId != Guid.Empty)
        {
            try
            {
                // Look the profiles up, as a preset can still point to one that was deleted.
                var profile = _profileManager.Profiles.FirstOrDefault(p => p.UniqueId == preset.ProfileId);
                if (profile == null)
                {
                    results.Add("Body shape: this profile no longer exists");
                }
                else
                {
                    var linked = _store.Presets.Select(p => p.ProfileId).ToHashSet();
                    foreach (var other in _profileManager.Profiles.Where(p => p != profile && linked.Contains(p.UniqueId)).ToList())
                        _profileManager.SetEnabled(other, false);

                    _profileManager.SetEnabled(profile, true);
                    results.Add("Body shape: profile enabled");
                }
            }
            catch (Exception ex)
            {
                results.Add("Body shape: failed");
                _logger.Error($"NeuroLink body shape step failed: {ex}");
            }
        }

        if (preset.SculptId != Guid.Empty)
        {
            // After the collection and the outfit, as the sculpt is made for the models those bring.
            if (preset.SculptId == NeuroPreset.NoSculpt)
            {
                _sculptLive.Hide();
                results.Add("Sculpt: taken off");
            }
            else if (!_sculpts.Settings.WarningAccepted)
            {
                results.Add("Sculpt: skipped, read the warning in the Sculpt tab first");
            }
            else if (_sculpts.Find(preset.SculptId) is { } sculpt)
            {
                _sculptLive.Show(sculpt);
                results.Add("Sculpt: put on");
            }
            else
            {
                results.Add("Sculpt: this sculpt no longer exists");
            }
        }

        void Step(string plugin, bool linked, Func<string> run)
        {
            if (!linked)
                return;

            try
            {
                results.Add($"{plugin}: {run()}");
            }
            catch (Exception ex)
            {
                results.Add($"{plugin}: failed, is it loaded?");
                _logger.Error($"NeuroLink {plugin} step failed: {ex}");
            }
        }

        // Like the profiles: what the other presets put on is taken off first, so two looks do not pile up.
        Step("Honorific", !string.IsNullOrEmpty(preset.TitleData), () => _plugins.ApplyTitle(index, preset.TitleData));
        Step("Moodles", preset.MoodleId != Guid.Empty, () => _plugins.ApplyMoodle(player, preset.MoodleId,
            _store.Presets.Select(p => p.MoodleId).Where(id => id != Guid.Empty && id != preset.MoodleId).Distinct()));
        Step("Loci", preset.LociId != Guid.Empty, () => _plugins.ApplyLoci(preset.LociId,
            _store.Presets.Select(p => p.LociId).Where(id => id != Guid.Empty && id != preset.LociId).Distinct()));

        if (results.Count > 0)
            _lastApplied = preset;

        _status = results.Count == 0 ? "This preset has nothing linked yet." : $"Applied {preset.Name}: " + string.Join(", ", results);
    }
}
