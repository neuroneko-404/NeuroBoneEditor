using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features;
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
    private readonly NeuroLinkCamera _camera;
    private readonly SculptPresetStore _sculpts;

    // Delete asks once more, the same as everywhere else: which preset, and until when.
    private (Guid Id, long Until) _sure;
    private readonly NeuroLinkApplier _applier;
    private readonly IPlayerState _playerState;
    private readonly IObjectTable _objectTable;
    private readonly IDalamudPluginInterface _pi;
    private readonly Templates.BoneEditorPanel _body;
    private readonly LookModels _look;
    private readonly PluginConfiguration _configuration;

    private List<(Guid Id, string Name)> _designs = new();
    private List<(Guid Id, string Name)> _collections = new();
    private string _status = string.Empty;
    private string _search = string.Empty;
    private string _listSearch = string.Empty;
    private int _quick;
    private string _copied = string.Empty;
    private bool _bridgeRuns;
    private bool _refresh;
    private long _lastDrawn = long.MinValue / 2;

    /// <summary>Only remembers what it needs. The lists are asked for when the page is opened.</summary>
    public NeuroLinkTab(ProfileManager profileManager, NeuroPresetStore store, NeuroLinkPlugins plugins, NeuroLinkCamera camera, SculptPresetStore sculpts, NeuroLinkApplier applier, IPlayerState playerState, IObjectTable objectTable, IDalamudPluginInterface pi, Templates.BoneEditorPanel body, LookModels look, PluginConfiguration configuration)
    {
        _body = body;
        _look = look;
        _configuration = configuration;
        _profileManager = profileManager;
        _store = store;
        _plugins = plugins;
        _camera = camera;
        _sculpts = sculpts;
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

    /// <summary>The page: the list of presets on the left, and the picked one on the right.</summary>
    public void DrawContent()
    {
        // Opening the tab picks up designs and collections made in the meantime.
        var now = Environment.TickCount64;
        if (_refresh || now - _lastDrawn > 1000)
            RefreshLists();
        _refresh = false;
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
            Im.TextWrapped("No presets yet. Press + New on the left. You can also right-click a profile in the NeuroProfiles tab and add it to a preset."u8);
    }

    private ulong Character
        => _playerState.IsLoaded ? _playerState.ContentId : 0;

    /// <summary>The search, the quick filters and the presets.</summary>
    private void DrawList()
    {
        Im.Item.SetNextWidthFull();
        Im.Input.Text("##searchPresets"u8, ref _listSearch, "Search presets..."u8, maxLength: 64);

        var mine = _store.Presets.Count(p => !p.IsCopied);
        if (mine < _store.Presets.Count)
            _quick = NeuroList.QuickFilters([("All", _store.Presets.Count), ("Mine", mine), ("Copied", _store.Presets.Count - mine)], _quick);
        else
            _quick = 0;

        var below = Im.Style.FrameHeight + Im.Style.ItemSpacing.Y + (_copied.Length > 0 ? 3 * Im.Style.TextHeight + Im.Style.ItemSpacing.Y : 0f);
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
        if (_copied.Length > 0)
            Im.TextWrapped($"{_copied}");
    }

    /// <summary>The presets in their folders. While searching, folders without a result are left out.</summary>
    private void DrawRows()
    {
        var shown = _store.Presets.Select((p, i) => (Preset: p, Index: i))
            .Where(p => (_quick == 0 || _quick == 1 == !p.Preset.IsCopied) && (_listSearch.Length == 0
                || p.Preset.Name.Contains(_listSearch, StringComparison.OrdinalIgnoreCase) || p.Preset.Group.Contains(_listSearch, StringComparison.OrdinalIgnoreCase))).ToList();
        // Empty folders have nothing to find in them.
        var folders = _listSearch.Length == 0 && _quick != 2 ? _store.AllFolders() : [];
        if (shown.Count == 0 && folders.Count == 0)
        {
            using var color = Im.Color.Push(ImGuiColor.Text, NeuroList.SoftText);
            Im.TextWrapped(_store.Presets.Count == 0 ? "No presets yet. Press + New below to make one." : "No presets here. Press All or clear the search.");
            return;
        }

        using var style = Im.Style.Push(ImStyleDouble.ItemSpacing, new Vector2(Im.Style.ItemSpacing.X, NeuroList.Gap));
        DrawFolder(string.Empty, shown, folders, _store.AtLogin(Character), 0);
    }

    /// <summary>The presets of a folder, and the folders in it.</summary>
    private void DrawFolder(string folder, List<(NeuroPreset Preset, int Index)> shown, IReadOnlyCollection<string> folders, NeuroPreset? atLogin, int depth)
    {
        foreach (var (preset, index) in shown.Where(p => p.Preset.Group == folder))
            DrawRow(preset, index, preset == atLogin, depth);

        var start = folder.Length == 0 ? 0 : folder.Length + 1;
        var inside = shown.Where(p => p.Preset.Group.Length > start && (start == 0 || p.Preset.Group.StartsWith(folder + "/", StringComparison.Ordinal)))
            .GroupBy(p => p.Preset.Group.IndexOf('/', start) is var slash and > 0 ? p.Preset.Group[..slash] : p.Preset.Group)
            .Select(g => (g.Key, Presets: g.ToList())).ToList();
        var filled = inside.Select(g => g.Key).ToHashSet();
        inside.AddRange(folders.Where(f => ParentOf(f) == folder && !filled.Contains(f)).Select(f => (f, new List<(NeuroPreset Preset, int Index)>())));
        foreach (var group in inside)
        {
            // A search unfolds everything.
            var presets = group.Presets;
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
                DrawFolder(group.Key, presets, folders, atLogin, depth + 1);
        }
    }

    /// <summary>One preset in the list.</summary>
    private void DrawRow(NeuroPreset preset, int index, bool atLogin, int depth)
    {
        var name = string.IsNullOrWhiteSpace(preset.Name) ? "(no name)" : preset.Name;
        var last = preset == _applier.LastApplied;
        if (NeuroList.Row($"preset{index}", depth, FontAwesomeIcon.Link, atLogin ? NeuroStyle.Selected : preset.LinkCount > 0 ? NeuroStyle.Choice : NeuroList.SoftText with { W = 0.5f },
                name, preset.LinkCount > 0 ? NeuroList.BrightText : NeuroList.SoftText, atLogin ? "at login" : last ? "last used" : string.Empty,
                atLogin ? NeuroStyle.Selected : NeuroStyle.Choice, preset == _store.Selected))
        {
            // Clicked again: the next outfit of the same preset.
            if (preset == _store.Selected)
                ShowAnother();
            _store.Selected = preset;
        }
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

    /// <summary>Everything that is linked in a preset, and the button to put it on.</summary>
    private void DrawPreset(NeuroPreset preset)
    {
        // Fields remember what is typed in them by this ID, so every preset needs its own.
        using var id = Im.Id.Push(_store.Presets.IndexOf(preset));

        // The name and what you do most, together at the top.
        var applyWidth = NeuroStyle.RoomFor(24, 200f);
        using (Im.Style.Push(ImStyleDouble.FramePadding, Im.Style.FramePadding + new Vector2(0, (ButtonHeight - Im.Style.FrameHeight) * 0.5f)))
        {
            var name = preset.Name;
            Im.Item.SetNextWidth(MathF.Max(100f * ImGuiHelpers.GlobalScale, Im.ContentRegion.Available.X - applyWidth - Im.Style.ItemSpacing.X));
            if (Im.Input.Text("##name"u8, ref name, "Preset name..."u8, maxLength: 64))
            {
                preset.Name = name;
                _store.Save();
            }
        }

        Im.Line.Same();
        if (NeuroStyle.Button("Apply to my character", "apply", NeuroStyle.Action, new Vector2(applyWidth, ButtonHeight)))
            _applier.Apply(preset, _look.LeftOut(preset));
        CtrlHelper.AddHoverText("Puts this whole look on your character right now, with the outfit you see in the picture.\nWithout a sculpt in the preset, the sculpt you wear is taken off.\nEverything else you did not pick is left as it is.");

        if (!string.IsNullOrEmpty(_applier.Status))
            Im.TextWrapped($"{_applier.Status}");
        if (!string.IsNullOrEmpty(_status))
            Im.TextWrapped($"{_status}");
        if (preset.Note.Length > 0)
            Im.TextWrapped($"{preset.Note}");

        // What you choose on the left, and that body next to it. In a narrow window only the choices.
        var room = Im.ContentRegion.Available;
        var choices = NeuroStyle.RoomFor(44, 360f);
        if (room.X < 1.7f * choices)
        {
            DrawChoices(preset);
            return;
        }

        using (var left = Im.Child.Begin("linkchoices"u8, new Vector2(MathF.Max(choices, room.X * 0.48f), room.Y), false))
        {
            if (left)
                DrawChoices(preset);
        }

        Im.Line.Same();
        using var group = Im.Group();
        _look.InColor = _configuration.EditorConfiguration.LookInColor;
        _look.InFullDetail = _look.InColor && _configuration.EditorConfiguration.LookInFullDetail;
        _look.Idle = _configuration.EditorConfiguration.LookStance == Configuration.Data.LookStance.Idle ? preset.Idle ?? NeuroLinkIdle.Now : null;
        _look.Update(preset, _objectTable.LocalPlayer?.Address ?? 0);
        var profile = _profileManager.Profiles.FirstOrDefault(p => p.UniqueId == preset.ProfileId);
        var outfit = _look.Outfits.Count > 0 ? $"Outfit: {_designs.FirstOrDefault(d => d.Id == _look.Outfit).Name}. This is {_look.Outfits.ToList().IndexOf(_look.Outfit) + 1} of {_look.Outfits.Count}, click the picture for the next one." : string.Empty;
        if (_body.DrawPreview(profile?.Templates.Where(t => !profile.DisabledTemplates.Contains(t.UniqueId)) ?? [],
            (outfit + " " + _look.Note).Trim(), _look, preset.Id, (min, max) => DrawNameplate(preset, min, max)))
            ShowAnother();
    }

    /// <summary>The next outfit, seen from the front.</summary>
    private void ShowAnother()
    {
        _look.ShowAnother();
        _body.ShowLookFront();
    }

    private void DrawChoices(NeuroPreset preset)
    {
        DrawLook(preset);
        DrawExtras(preset);
        Im.Line.Spacing();
        DrawAtLogin(preset);
        Im.Line.Spacing();
        if (NeuroStyle.Button("Duplicate", "duplicate", NeuroStyle.Choice, Vector2.Zero))
            _store.Add(preset.Copy());
        CtrlHelper.AddHoverText("Makes a second preset with the same things in it, to change a little.");
    }

    /// <summary>How the character looks: body, skin, clothes and mods.</summary>
    private void DrawLook(NeuroPreset preset)
    {
        NeuroStyle.Section("Your look", string.Empty, NeuroStyle.Selected);
        var profiles = _profileManager.Profiles.Where(p => !p.IsTemporary).Select(p => (Id: p.UniqueId, Name: p.Name)).OrderBy(p => p.Name).ToList();
        if (DrawLink("NeuroProfiles", "Your body, from a profile", NeuroStyle.Selected, profiles, preset.ProfileId, out var profileId))
        {
            preset.ProfileId = profileId;
            _store.Save();
        }

        var sculpts = _sculpts.Presets.Select(s => (s.Id, s.Name)).OrderBy(s => s.Name).ToList();
        // Does the same as no sculpt, so it is only there for presets that already have it.
        if (preset.SculptId == NeuroPreset.NoSculpt)
            sculpts.Insert(0, (NeuroPreset.NoSculpt, "(take the sculpt off)"));
        if (DrawLink("NeuroSculpt", "Your skin, from a sculpt", NeuroStyle.View,
                sculpts, preset.SculptId, out var sculptId, none: "(no sculpt)"))
        {
            preset.SculptId = sculptId;
            _store.Save();
        }

        DrawDesigns(preset);
        if (DrawLink("Penumbra", "Your mods, from a collection", NeuroStyle.Clipboard, _collections, preset.CollectionId, out var collectionId,
                preset.WantedCollection.Length > 0 ? $"{preset.WantedCollection} (not found in Penumbra)" : null))
        {
            preset.WantedCollection = string.Empty;
            preset.CollectionId = collectionId;
            _store.Save();
        }
    }

    /// <summary>What other plugins show around the character. One that is off is left out, unless this preset uses it.</summary>
    private void DrawExtras(NeuroPreset preset)
    {
        NeuroStyle.Section("Extras", string.Empty, NeuroStyle.Choice);
        var off = new List<string>();
        DrawIdle(preset);
        var title = preset.TitleData ?? string.Empty;
        if (_plugins.TitleNote == NeuroLinkPlugins.NotLoaded && title.Length == 0 && preset.WantedTitle.Length == 0)
            off.Add("Honorific (titles)");
        else if (DrawLink("Honorific", Source("Your title", _plugins.TitleNote), TitleColor, _plugins.Titles, NeuroLinkPlugins.TitleId(title), out var titleId,
                preset.WantedTitle.Length > 0 ? $"{preset.WantedTitle} (not found in Honorific)" : NeuroLinkPlugins.TitleName(title)))
        {
            preset.WantedTitle = string.Empty;
            preset.TitleData = _plugins.TitleData(titleId);
            _store.Save();
        }

        if (_plugins.MoodleNote == NeuroLinkPlugins.NotLoaded && preset.MoodleId == Guid.Empty)
            off.Add("Moodles");
        else if (DrawLink("Moodles", Source("Your moodles, from a preset or one moodle", _plugins.MoodleNote), MoodleColor, _plugins.Moodles, preset.MoodleId, out var moodleId))
        {
            preset.MoodleId = moodleId;
            _store.Save();
        }

        if (_plugins.LociNote == NeuroLinkPlugins.NotLoaded && preset.LociId == Guid.Empty)
            off.Add("Loci");
        else if (DrawLink("Loci", Source("Your statuses, from a preset or one status", _plugins.LociNote), NeuroStyle.View, _plugins.Loci, preset.LociId, out var lociId))
        {
            preset.LociId = lociId;
            _store.Save();
        }

        var camera = preset.CameraPreset ?? string.Empty;
        if (_camera.Note == NeuroLinkPlugins.NotLoaded && camera.Length == 0)
            off.Add("Cammy (camera)");
        else if (DrawLink("Cammy", Source("Your camera, from a preset", _camera.Note), CameraColor, _camera.Presets, NeuroLinkCamera.IdOf(camera), out var cameraId,
                camera.Length > 0 ? $"{camera} (not found in Cammy)" : null))
        {
            preset.CameraPreset = _camera.Presets.FirstOrDefault(p => p.Id == cameraId).Name ?? string.Empty;
            _store.Save();
        }

        if (off.Count > 0)
            NeuroStyle.Note($"{(off.Count == 4 ? "Turn on one of these plugins to use it here" : "Also possible, if you turn that plugin on")}: {string.Join(", ", off)}.");
    }

    /// <summary>The way of standing that the preset starts with. There are only a few, so they are buttons and not a list to search in.</summary>
    private void DrawIdle(NeuroPreset preset)
        => DrawBar("Idle", "How you stand, the same as with /cpose", NeuroStyle.View, () =>
        {
            var right = Im.Cursor.ScreenPosition.X + Im.ContentRegion.Available.X;
            var small = NeuroStyle.RoomFor(3, 30f);
            Choice("Leave as it is", null, NeuroStyle.RoomFor(16, 120f), "You keep standing the way you do.");
            for (var i = 0; i <= Features.IdlePose.Last; i++)
                Choice($"{i}", i, small, i == 0 ? "The normal way of standing." : $"The same as {i} times /cpose from the normal one.");

            void Choice(string label, int? idle, float width, string help)
            {
                // On the same line as long as there is room.
                if (idle != null && Im.Item.Bounds.Maximum.X + Im.Style.ItemSpacing.X + width <= right)
                    Im.Line.Same();
                if (NeuroStyle.Button(label, $"idle{idle}", preset.Idle == idle ? NeuroStyle.Selected : NeuroStyle.Choice, new Vector2(width, 0)) && preset.Idle != idle)
                {
                    preset.Idle = idle;
                    _store.Save();
                }

                CtrlHelper.AddHoverText(help);
            }
        });

    /// <summary>The designs in the order they are put on, and a list below them to add one more.</summary>
    private void DrawDesigns(NeuroPreset preset)
    {
        var ids = preset.DesignIds;
        List<Guid>? changed = null;
        DrawBar("Glamourer", "Your outfit, from your designs", NeuroStyle.Choice, () =>
        {
            for (var i = 0; i < ids.Count; i++)
            {
                using var row = Im.Id.Push(i);
                if (NeuroStyle.Button("X", "remove", NeuroStyle.Choice, Vector2.Zero))
                    changed = ids.Where((_, n) => n != i).ToList();
                CtrlHelper.AddHoverText("Take this design out of the preset. The design itself stays in Glamourer.");

                if (ids.Count > 1)
                {
                    Im.Line.Same();
                    using (Im.Disabled(i == 0))
                    {
                        if (NeuroStyle.Button("Up", "up", NeuroStyle.Choice, Vector2.Zero))
                        {
                            changed = ids.ToList();
                            (changed[i - 1], changed[i]) = (changed[i], changed[i - 1]);
                        }
                    }
                    CtrlHelper.AddHoverText("Put this one on earlier. The ones below it go over it.");
                }

                Im.Line.Same();
                if (_designs.FirstOrDefault(d => d.Id == ids[i]).Name is not { } name)
                {
                    Im.Text($"{i + 1}. (not found any more)");
                    continue;
                }

                if (Im.Selectable($"{i + 1}. {name}"))
                    OpenInGlamourer(ids[i]);
                CtrlHelper.AddHoverText("Click to open this design in Glamourer.");
            }

            // The current pick is always empty here: this list only adds.
            var more = _designs.Where(d => !ids.Contains(d.Id)).ToList();
            if (PickFrom("##add"u8, more, Guid.Empty, out var picked, ids.Count == 0 ? NotPicked : "+ Add another design") && picked != Guid.Empty)
                changed = [.. ids, picked];
            CtrlHelper.AddHoverText("They are put on from top to bottom.\nIf two designs change the same thing, the lowest one wins.\n\n"
              + "More than one full outfit? Then a click on the picture or on the preset shows the next one,\nand Apply puts on the one you see.\n\n"
              + "Tip: start with your full outfit, then add small designs\nthat only change the hair, a hat or the dyes.");
        });

        if (changed == null)
            return;

        preset.DesignIds = changed;
        _store.Save();
    }

    /// <summary>Opens the window of Glamourer with this design picked.</summary>
    private void OpenInGlamourer(Guid design)
    {
        try
        {
            // Older versions of Glamourer do not have this.
            _pi.GetIpcSubscriber<Guid, object?>("Glamourer.OpenDesign").InvokeAction(design);
            _status = string.Empty;
        }
        catch (Exception)
        {
            _status = "Could not open the design. Is Glamourer loaded and up to date?";
        }
    }

    private static readonly Vector4 TitleColor = new(1.00f, 0.88f, 0.58f, 1f);
    private static readonly Vector4 MoodleColor = new(1.00f, 0.74f, 0.60f, 1f);
    private static readonly Vector4 CameraColor = new(0.56f, 0.90f, 0.90f, 1f);

    // What it means for the look, and not only that it is empty.
    private const string NotPicked = "(leave as it is)";

    private static string Source(string source, string note)
        => note.Length == 0 ? source : $"{source} ({note})";

    /// <summary>One linked item: a colored bar, what it does, and the list to pick from.</summary>
    private bool DrawLink(string title, string source, Vector4 color, IReadOnlyList<(Guid Id, string Name)> items, Guid current, out Guid picked,
        string? savedName = null, string none = NotPicked)
    {
        var (changed, chosen) = (false, current);
        DrawBar(title, source, color, () => changed = PickFrom("##pick"u8, items, current, out chosen, savedName, none));
        picked = chosen;
        return changed;
    }

    /// <summary>One block of the preset, with a colored line in front that says what kind it is.</summary>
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

    /// <summary>A list to pick one thing from. Something that is not there any more keeps its saved name. True if another one was picked.</summary>
    private bool PickFrom(ReadOnlySpan<byte> label, IReadOnlyList<(Guid Id, string Name)> items, Guid current, out Guid picked, string? savedName, string none = NotPicked)
    {
        picked = current;
        var currentName = current == Guid.Empty ? string.IsNullOrEmpty(savedName) ? none : savedName : items.FirstOrDefault(x => x.Id == current).Name ?? savedName ?? "(not found any more, pick another one)";
        Im.Item.SetNextWidthFull();
        using var combo = Im.Combo.Begin(label, $"{currentName}");
        if (!combo)
            return false;

        if (Im.Window.Appearing)
        {
            _search = string.Empty;
            // Things made in the other plugins since then are in the list right after.
            _refresh = true;
            Im.Keyboard.SetFocusHere();
        }

        Im.Item.SetNextWidthFull();
        Im.Input.Text("##search"u8, ref _search, "Search..."u8, maxLength: 64);

        var changed = false;
        if (Im.Selectable($"{none}", current == Guid.Empty))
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

    /// <summary>Asks all other plugins again what there is.</summary>
    private void RefreshLists()
    {
        _status = string.Empty;
        _plugins.Refresh(_objectTable.LocalPlayer);
        _camera.Refresh();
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
