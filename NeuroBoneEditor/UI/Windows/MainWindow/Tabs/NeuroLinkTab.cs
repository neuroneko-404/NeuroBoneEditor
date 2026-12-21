using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>Presets that link a Profile with things from other plugins, to apply them all at once. Cards on the left, the chosen preset on the right.</summary>
public partial class NeuroLinkTab : ITab<MainTabType>
{
    private readonly ProfileManager _profileManager;
    private readonly NeuroPresetStore _store;
    private readonly NeuroLinkPlugins _plugins;
    private readonly SculptPresetStore _sculpts;
    private readonly ClothesStore _clothes;

    // Delete asks once more, the same as everywhere else: which preset, and until when.
    private (Guid Id, long Until) _sure;
    private readonly NeuroLinkApplier _applier;
    private readonly IPlayerState _playerState;
    private readonly IObjectTable _objectTable;
    private readonly IDalamudPluginInterface _pi;

    private List<(Guid Id, string Name)> _designs = new();
    private List<(Guid Id, string Name)> _collections = new();
    private string _status = string.Empty;
    private string _search = string.Empty;
    private string _listSearch = string.Empty;
    private int _quick;
    private string _copied = string.Empty;
    private bool _bridgeRuns;
    private long _lastDrawn = long.MinValue / 2;

    public NeuroLinkTab(ProfileManager profileManager, NeuroPresetStore store, NeuroLinkPlugins plugins, SculptPresetStore sculpts, ClothesStore clothes, NeuroLinkApplier applier, IPlayerState playerState, IObjectTable objectTable, IDalamudPluginInterface pi)
    {
        _profileManager = profileManager;
        _store = store;
        _plugins = plugins;
        _sculpts = sculpts;
        _clothes = clothes;
        _applier = applier;
        _playerState = playerState;
        _objectTable = objectTable;
        _pi = pi;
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

        if (_store.IsDamaged)
            NeuroStyle.Problem("Your saved presets could not be read, so nothing you change here is kept. The file is damaged: neurolink.json in the folder of this plugin. Put a backup in its place, or take it away to start over, and turn the plugin off and on.");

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
            Im.TextWrapped("No presets yet. Press New preset on the left. You can also right-click a profile in the NeuroProfiles tab and add it to a preset."u8);
    }

    private ulong Character
        => _playerState.IsLoaded ? _playerState.ContentId : 0;

    private void DrawList()
    {
        Im.Item.SetNextWidthFull();
        Im.Input.Text("##searchPresets"u8, ref _listSearch, "Search presets..."u8, maxLength: 64);

        var mine = _store.Presets.Count(p => !p.IsCopied);
        if (mine < _store.Presets.Count)
            _quick = NeuroList.QuickFilters([("All", _store.Presets.Count), ("Mine", mine), ("Copied", _store.Presets.Count - mine)], _quick);
        else
            _quick = 0;

        var below = (_store.HasDynamicBridge ? 3 : 2) * (Im.Style.FrameHeight + Im.Style.ItemSpacing.Y) + (_copied.Length > 0 ? 3 * Im.Style.TextHeight : 0f);
        using (var rows = Im.Child.Begin("neuroPresetRows"u8, new Vector2(0, MathF.Max(60f * ImGuiHelpers.GlobalScale, Im.ContentRegion.Available.Y - below))))
        {
            if (rows)
                DrawRows();
        }

        // Not while going through the list, as these change it.
        var change = _change;
        _change = null;
        change?.Invoke();

        DrawListButtons();
        var wide = new Vector2(Im.ContentRegion.Available.X, 0);
        if (Im.Button("+ New preset##newPreset"u8, wide))
        {
            _store.Add(new NeuroPreset());
            (_quick, _listSearch) = (0, string.Empty);
        }
        CtrlHelper.AddHoverText("A preset is one complete look: body shape, outfit, mods, title and more.\nMake one for every look you want to switch to.");

        if (!_store.HasDynamicBridge)
            return;

        if (Im.Button("Copy from Dynamic Bridge##copyBridge"u8, wide))
            _copied = _store.CopyDynamicBridge();
        CtrlHelper.AddHoverText("Looks for presets you made in Dynamic Bridge since the last time, and copies them here.\n"
          + "This also happens by itself when the game starts.\n\nThey are your own copies: nothing changes in Dynamic Bridge,\nand a copy you delete here does not come back.");
        if (_copied.Length > 0)
            Im.TextWrapped($"{_copied}");
    }

    private void DrawRows()
    {
        var shown = _store.Presets.Select((p, i) => (Preset: p, Index: i))
            .Where(p => (_quick == 0 || _quick == 1 == !p.Preset.IsCopied) && (_listSearch.Length == 0
                || p.Preset.Name.Contains(_listSearch, StringComparison.OrdinalIgnoreCase) || p.Preset.Group.Contains(_listSearch, StringComparison.OrdinalIgnoreCase))).ToList();
        if (shown.Count == 0)
        {
            using var color = Im.Color.Push(ImGuiColor.Text, NeuroList.SoftText);
            Im.TextWrapped(_store.Presets.Count == 0 ? "No presets yet. Press + New preset below to make one." : "No presets here. Press All or clear the search.");
            return;
        }

        using var style = Im.Style.Push(ImStyleDouble.ItemSpacing, new Vector2(Im.Style.ItemSpacing.X, NeuroList.Gap));
        DrawFolder(string.Empty, shown, _store.AtLogin(Character), 0);
    }

    /// <summary>The presets of a folder, and the folders in it.</summary>
    private void DrawFolder(string folder, List<(NeuroPreset Preset, int Index)> shown, NeuroPreset? atLogin, int depth)
    {
        foreach (var (preset, index) in shown.Where(p => p.Preset.Group == folder))
            DrawRow(preset, index, preset == atLogin, depth);

        var start = folder.Length == 0 ? 0 : folder.Length + 1;
        var inside = shown.Where(p => p.Preset.Group.Length > start && (start == 0 || p.Preset.Group.StartsWith(folder + "/", StringComparison.Ordinal)))
            .GroupBy(p => p.Preset.Group.IndexOf('/', start) is var slash and > 0 ? p.Preset.Group[..slash] : p.Preset.Group);
        foreach (var group in inside)
        {
            // A search unfolds everything.
            var presets = group.ToList();
            var searching = _listSearch.Length > 0;
            var open = searching || _store.Settings.OpenGroups.Contains(group.Key);
            if (NeuroList.Folder($"folder{group.Key}", depth, group.Key[start..], presets.Count, open) && !searching)
            {
                if (!_store.Settings.OpenGroups.Remove(group.Key))
                    _store.Settings.OpenGroups.Add(group.Key);
                _store.SaveSettings();
            }

            DrawFolderMenu(group.Key, _store.Presets.Count(p => NeuroPresetStore.IsIn(p.Group, group.Key)));
            DragFolder(group.Key);
            CtrlHelper.AddHoverText("Drag presets or folders onto this folder to put them in it.\nRight-click to rename, move or delete it.");

            if (open)
                DrawFolder(group.Key, presets, atLogin, depth + 1);
        }
    }

    private void DrawRow(NeuroPreset preset, int index, bool atLogin, int depth)
    {
        var name = string.IsNullOrWhiteSpace(preset.Name) ? "(no name)" : preset.Name;
        var last = preset == _applier.LastApplied;
        if (NeuroList.Row($"preset{index}", depth, FontAwesomeIcon.Link, atLogin ? NeuroStyle.Selected : preset.LinkCount > 0 ? NeuroStyle.Choice : NeuroList.SoftText with { W = 0.5f },
                name, preset.LinkCount > 0 ? NeuroList.BrightText : NeuroList.SoftText, atLogin ? "at login" : last ? "last used" : string.Empty,
                atLogin ? NeuroStyle.Selected : NeuroStyle.Choice, preset == _store.Selected))
            _store.Selected = preset;
        DrawPresetMenu(preset);
        DragPreset(preset, name);
        CtrlHelper.AddHoverText($"{name}\n{preset.LinkCount} {(preset.LinkCount == 1 ? "thing" : "things")} linked."
            + (atLogin ? "\nPut on when this character logs in." : string.Empty) + (last ? "\nThis is the last one you put on." : string.Empty)
            + "\n\nDrag it to move it. Right-click for more.");
    }

    /// <summary>The switch that puts a preset on by itself when this character logs in.</summary>
    private void DrawAtLogin(NeuroPreset preset)
    {
        var character = Character;
        var current = _store.AtLogin(character);
        var on = current != null && current == preset;
        using (Im.Disabled(character == 0))
        {
            if (NeuroStyle.Button(on ? "Put on when I log in: ON" : "Put on when I log in: OFF", "atLogin", on ? NeuroStyle.Selected : NeuroStyle.Choice,
                    new Vector2(Im.ContentRegion.Available.X, ButtonHeight)))
                _store.SetAtLogin(character, on ? null : preset);
        }

        CtrlHelper.AddHoverText("ON: every time you log in with this character, this look is put on by itself.\n\n"
          + "Every character has its own choice, and only one preset at a time.\nTo choose for another character, log in with that one first.");

        NeuroStyle.Note(character == 0 ? "Log in with a character to choose this."
            : current == null ? $"Nothing is put on by itself for {_playerState.CharacterName} yet."
            : $"{_playerState.CharacterName} logs in with: {current.Name}");
        if (_bridgeRuns && current != null)
            Im.TextWrapped("Dynamic Bridge is still turned on and can change your look again after NeuroLink did. Turn it off in the plugin list, so only one of them does it."u8);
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

        if (preset.Note.Length > 0)
            Im.TextWrapped($"{preset.Note}");

        Im.Line.Spacing();
        var profiles = _profileManager.Profiles.Where(p => !p.IsTemporary).Select(p => (Id: p.UniqueId, Name: p.Name)).OrderBy(p => p.Name).ToList();
        if (DrawLink("NeuroProfiles", "Your body shape, a profile from the NeuroProfiles tab", NeuroStyle.Selected, profiles, preset.ProfileId, out var profileId))
        {
            preset.ProfileId = profileId;
            _store.Save();
        }

        var sculpts = _sculpts.Presets.Select(s => (s.Id, s.Name)).OrderBy(s => s.Name).Prepend((Id: NeuroPreset.NoSculpt, Name: "(take the sculpt off)")).ToList();
        if (DrawLink("NeuroSculpt", _sculpts.Settings.WarningAccepted ? "Your skin shape, a preset from the NeuroSculpt tab (experimental)" : "Your skin shape (open the NeuroSculpt tab first)", NeuroStyle.View,
                sculpts, preset.SculptId, out var sculptId))
        {
            preset.SculptId = sculptId;
            _store.Save();
        }

        DrawClothes(preset);

        DrawDesigns(preset);

        if (DrawLink("Mods", "Penumbra collection", NeuroStyle.Clipboard, _collections, preset.CollectionId, out var collectionId,
                preset.WantedCollection.Length > 0 ? $"{preset.WantedCollection} (not found in Penumbra)" : null))
        {
            preset.WantedCollection = string.Empty;
            preset.CollectionId = collectionId;
            _store.Save();
        }

        var title = preset.TitleData ?? string.Empty;
        if (DrawLink("Title", Source("Honorific title", _plugins.TitleNote), TitleColor, _plugins.Titles, NeuroLinkPlugins.TitleId(title), out var titleId,
                preset.WantedTitle.Length > 0 ? $"{preset.WantedTitle} (not found in Honorific)" : NeuroLinkPlugins.TitleName(title)))
        {
            preset.WantedTitle = string.Empty;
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
            _applier.Apply(preset);
        CtrlHelper.AddHoverText("Puts this whole look on your character right now.\nA sculpt and fitted clothes set to (none) are taken off.\nOther things set to (none) are left as they are.");

        if (!string.IsNullOrEmpty(_applier.Status))
            Im.TextWrapped($"{_applier.Status}");
        if (!string.IsNullOrEmpty(_status))
            Im.TextWrapped($"{_status}");

        Im.Line.Spacing();
        DrawAtLogin(preset);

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
        var now = Environment.TickCount64;
        var asking = _sure.Id == preset.Id && now < _sure.Until;
        if (Im.Button($"{(asking ? "Sure?" : "Delete")}###delete"))
        {
            // Ctrl+click deletes at once, a plain click asks once more.
            var sure = NeuroStyle.SureToDelete(asking);
            _sure = sure ? default : (preset.Id, now + 4000);
            if (sure)
                _store.Remove(preset);
        }
        CtrlHelper.AddHoverText("Deletes this preset: click twice, or Ctrl+click.\nWhat it links to, such as templates and Glamourer designs, stays.");
    }

    /// <summary>The designs in the order they are put on, and a list below them to add one more.</summary>
    private void DrawDesigns(NeuroPreset preset)
    {
        var ids = preset.DesignIds;
        List<Guid>? changed = null;
        DrawBar("Outfit", "Glamourer designs, as many as you want", NeuroStyle.Choice, () =>
        {
            for (var i = 0; i < ids.Count; i++)
            {
                using var row = Im.Id.Push(i);
                if (Im.Button("X##remove"u8))
                    changed = ids.Where((_, n) => n != i).ToList();
                CtrlHelper.AddHoverText("Take this design out of the preset. The design itself stays in Glamourer.");

                if (ids.Count > 1)
                {
                    Im.Line.Same();
                    using (Im.Disabled(i == 0))
                    {
                        if (Im.Button("Up##up"u8))
                        {
                            changed = ids.ToList();
                            (changed[i - 1], changed[i]) = (changed[i], changed[i - 1]);
                        }
                    }
                    CtrlHelper.AddHoverText("Put this one on earlier. The ones below it go over it.");
                }

                Im.Line.Same();
                var name = _designs.FirstOrDefault(d => d.Id == ids[i]).Name ?? "(not found)";
                Im.Text($"{i + 1}. {name}");
            }

            // The current pick is always empty here: this list only adds.
            var more = _designs.Where(d => !ids.Contains(d.Id)).ToList();
            if (PickFrom("##add"u8, more, Guid.Empty, out var picked, ids.Count == 0 ? "(none, click to pick a design)" : "+ Add another design") && picked != Guid.Empty)
                changed = [.. ids, picked];
            CtrlHelper.AddHoverText("They are put on from top to bottom.\nIf two designs change the same thing, the lowest one wins.\n\n"
              + "Tip: start with your full outfit, then add small designs\nthat only change the hair, a hat or the dyes.");
        });

        if (changed == null)
            return;

        preset.DesignIds = changed;
        _store.Save();
    }

    /// <summary>Unlike the others, any number of these can be picked.</summary>
    private void DrawClothes(NeuroPreset preset)
    {
        var ids = preset.ClothesIds;
        var summary = ids.Count == 0 ? "(none)" : ids.Contains(NeuroPreset.NoSculpt) ? "(take all fitted clothes off)"
            : string.Join(", ", ids.Select(id => _clothes.Find(id)?.Name ?? "(not found)"));
        DrawBar("NeuroFit", "Your fitted clothes from the NeuroFit tab, pick as many as you want", NeuroStyle.Clipboard, () =>
        {
            Im.Item.SetNextWidthFull();
            using var combo = Im.Combo.Begin("##pick"u8, $"{summary}");
            if (!combo)
                return;

            if (Im.Window.Appearing)
            {
                _search = string.Empty;
                Im.Keyboard.SetFocusHere();
            }

            Im.Item.SetNextWidthFull();
            Im.Input.Text("##search"u8, ref _search, "Search..."u8, maxLength: 64);
            if (Im.Selectable("(none)"u8, ids.Count == 0))
                ids = [];

            var off = ids.Contains(NeuroPreset.NoSculpt);
            if (CtrlHelper.Checkbox("(take all fitted clothes off)", ref off))
                ids = off ? [NeuroPreset.NoSculpt] : [];

            // Deleted ones stay in the list, so they can be unticked.
            foreach (var (id, name) in _clothes.Presets.Select(c => (c.Id, c.Name)).OrderBy(c => c.Name)
                         .Concat(ids.Where(i => i != NeuroPreset.NoSculpt && _clothes.Find(i) == null).Select(i => (Id: i, Name: "(not found)"))).ToList())
            {
                if (!name.Contains(_search, StringComparison.OrdinalIgnoreCase))
                    continue;

                var on = ids.Contains(id);
                if (CtrlHelper.Checkbox($"{name}###{id}", ref on))
                    ids = on ? [.. ids.Where(i => i != NeuroPreset.NoSculpt), id] : ids.Where(i => i != id).ToList();
            }
        });

        if (ids == preset.ClothesIds)
            return;

        preset.ClothesIds = ids;
        _store.Save();
    }

    private static readonly Vector4 TitleColor = new(1.00f, 0.88f, 0.58f, 1f);
    private static readonly Vector4 MoodleColor = new(1.00f, 0.74f, 0.60f, 1f);

    private static string Source(string source, string note)
        => note.Length == 0 ? source : $"{source} ({note})";

    /// <summary>One linked item: a colored bar, what it does, and the list to pick from.</summary>
    private bool DrawLink(string title, string source, Vector4 color, IReadOnlyList<(Guid Id, string Name)> items, Guid current, out Guid picked,
        string? savedName = null)
    {
        var (changed, chosen) = (false, current);
        DrawBar(title, source, color, () => changed = PickFrom("##pick"u8, items, current, out chosen, savedName));
        picked = chosen;
        return changed;
    }

    private static void DrawBar(string title, string source, Vector4 color, Action content)
    {
        var scale = ImGuiHelpers.GlobalScale;
        using var id = Im.Id.Push(title);
        Im.Cursor.X += 14f * scale;
        using (Im.Group())
        {
            using (Im.Color.Push(ImGuiColor.Text, color))
                Im.Text(title);

            Im.Line.Same();
            using (Im.Color.Push(ImGuiColor.Text, new Vector4(0.62f, 0.60f, 0.70f, 1f)))
                Im.Text(source);

            content();
        }

        var bounds = Im.Item.Bounds;
        Im.Window.DrawList.Shape.RectangleFilled(new Vector2(bounds.Minimum.X - 12f * scale, bounds.Minimum.Y), new Vector2(bounds.Minimum.X - 8f * scale, bounds.Maximum.Y),
            new Rgba32((byte)(color.X * 255), (byte)(color.Y * 255), (byte)(color.Z * 255), 255), 2f * scale);
        Im.Line.Spacing();
        Im.Line.Spacing();
    }

    private bool PickFrom(ReadOnlySpan<byte> label, IReadOnlyList<(Guid Id, string Name)> items, Guid current, out Guid picked, string? savedName)
    {
        picked = current;
        var currentName = current == Guid.Empty ? string.IsNullOrEmpty(savedName) ? "(none)" : savedName : items.FirstOrDefault(x => x.Id == current).Name ?? savedName ?? "(not found)";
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
        _applier.FindWanted(_store.Presets);
        _bridgeRuns = _pi.InstalledPlugins.Any(p => p.InternalName == "DynamicBridge" && p.IsLoaded);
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
}
