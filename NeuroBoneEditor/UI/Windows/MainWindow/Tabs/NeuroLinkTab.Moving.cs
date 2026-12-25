using Dalamud.Interface;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.UI.Windows.Controls;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>Moving, renaming and deleting in the list of presets.</summary>
public partial class NeuroLinkTab
{
    // What is being dragged: a preset or a folder.
    private (NeuroPreset? Preset, string Folder) _drag = (null, string.Empty);

    // A change to the list, done after it was drawn.
    private Action? _change;

    private string _typed = string.Empty;
    private string _newFolder = string.Empty;
    private (string Folder, long Until) _sureFolder = (string.Empty, 0);

    private bool IsDragging
        => (_drag.Preset != null || _drag.Folder.Length > 0) && Im.DragDrop.PeekPayload().Valid;

    private static string ParentOf(string folder)
        => folder.LastIndexOf('/') is var slash and > 0 ? folder[..slash] : string.Empty;

    private static string NameOf(string folder)
        => folder[(folder.LastIndexOf('/') + 1)..];

    /// <summary>A name that was typed, without the / that stands between folders.</summary>
    private static string Clean(string name)
        => name.Replace('/', '-').Trim();

    private static bool Dropped()
    {
        using var target = Im.DragDrop.Target();
        return target.Success && target.IsDropping("NeuroLinkMove"u8);
    }

    /// <summary>Makes the row of a preset something to drag, and to drop others on. The move itself is done after the list was drawn.</summary>
    private void DragPreset(NeuroPreset preset, string name)
    {
        // On another preset: it goes above that one, in the same folder.
        if (Dropped())
        {
            var (dragged, folder) = _drag;
            if (dragged != null)
                _change = () => _store.Move(dragged, preset.Group, preset);
            else if (folder.Length > 0)
                _change = () => PutFolderIn(folder, preset.Group);
        }

        using var source = Im.DragDrop.Source();
        if (!source)
            return;

        source.SetPayload("NeuroLinkMove"u8);
        _drag = (preset, string.Empty);
        Im.Text($"Moving {name}");
    }

    /// <summary>The same for a folder: presets go into it, and folders go into or next to it.</summary>
    private void DragFolder(string folder)
    {
        if (Dropped())
        {
            var (preset, dragged) = _drag;
            if (preset != null)
                _change = () => _store.Move(preset, folder);
            else if (dragged.Length > 0)
                _change = () => PutFolderIn(dragged, folder);
        }

        using var source = Im.DragDrop.Source();
        if (!source)
            return;

        source.SetPayload("NeuroLinkMove"u8);
        _drag = (null, folder);
        Im.Text($"Moving the folder {NameOf(folder)}");
    }

    private void PutFolderIn(string folder, string parent)
    {
        if (ParentOf(folder) != parent)
            _store.MoveFolder(folder, parent.Length == 0 ? NameOf(folder) : $"{parent}/{NameOf(folder)}");
    }

    /// <summary>Move and Delete for the preset that is open. While dragging it is the place to drop things outside all folders.</summary>
    private void DrawListButtons()
    {
        if (IsDragging)
        {
            NeuroStyle.Button("Drop here: outside all folders", "dropOut", NeuroStyle.Selected, new Vector2(Im.ContentRegion.Available.X, 0));
            if (!Dropped())
                return;

            var (dragged, folder) = _drag;
            if (dragged != null)
                _store.Move(dragged, string.Empty);
            else
                PutFolderIn(folder, string.Empty);
            return;
        }

        _drag = (null, string.Empty);
        var preset = _store.Selected;
        var gap = 3f * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        using var spacing = Im.Style.Push(ImStyleDouble.ItemSpacing, new Vector2(gap, Im.Style.ItemSpacing.Y));
        var (room, height) = (Im.ContentRegion.Available.X, Im.Style.FrameHeight);

        // The second click is on the same spot, so it says there what it will do.
        if (preset != null && _sure.Id == preset.Id && Environment.TickCount64 < _sure.Until)
        {
            DrawDelete(preset, new Vector2(room, height), "Sure? Click again to delete it");
            return;
        }

        // The same row as below the templates and profiles.
        var main = MathF.Max(NeuroStyle.RoomFor(5, 60f), room * 0.28f);
        if (NeuroStyle.Button("+ New", "newPreset", NeuroStyle.Action, new Vector2(main, height)))
            Im.Popup.Open("##newPresetName"u8);
        CtrlHelper.AddHoverText("A preset is one complete look: body shape, outfit, mods, title and more.\nMake one for every look you want to switch to.");
        if (InputPopup.OpenName("##newPresetName"u8, out var presetName) && presetName.Trim() is { Length: > 0 } wanted)
        {
            _store.Add(new NeuroPreset { Name = wanted });
            (_quick, _listSearch) = (0, string.Empty);
        }

        var icons = _store.HasDynamicBridge ? 5 : 4;
        var each = new Vector2(MathF.Max(1f, MathF.Floor((room - main - icons * gap) / icons)), height);
        if (_store.HasDynamicBridge)
        {
            Im.Line.Same();
            if (NeuroStyle.IconButton("copyBridge", FontAwesomeIcon.FileImport, each, false))
                _copied = _store.CopyDynamicBridge();
            CtrlHelper.AddHoverText("Copy from Dynamic Bridge: looks for presets you made there since the last time, and copies them here.\n"
              + "This also happens by itself when the game starts.\n\nThey are your own copies: nothing changes in Dynamic Bridge,\nand a copy you delete here does not come back.");
        }

        Im.Line.Same();
        if (NeuroStyle.IconButton("duplicate", FontAwesomeIcon.Clone, each, preset == null) && preset != null)
            _change = () => _store.Add(preset.Copy());
        CtrlHelper.AddHoverText("Duplicate the preset that is open.");

        Im.Line.Same();
        if (NeuroStyle.IconButton("newFolder", FontAwesomeIcon.FolderPlus, each, false))
            Im.Popup.Open("##newFolderName"u8);
        CtrlHelper.AddHoverText("Make a new, empty folder.\nDrag presets or other folders onto it to put them in.");
        if (InputPopup.OpenName("##newFolderName"u8, out var folderName) && Clean(folderName) is { Length: > 0 } made)
        {
            _store.AddFolder(made);
            (_quick, _listSearch) = (0, string.Empty);
        }

        Im.Line.Same();
        if (NeuroStyle.IconButton("move", FontAwesomeIcon.FolderOpen, each, preset == null))
        {
            _newFolder = string.Empty;
            Im.Popup.Open("##moveTo"u8);
        }
        CtrlHelper.AddHoverText("Move the preset that is open to another folder, or to a new one.\nYou can also drag presets and folders in the list.");
        using (var popup = Im.Popup.Begin("##moveTo"u8))
        {
            if (popup.Success && preset != null)
                DrawPlaces(preset.Group, group => _store.Move(preset, group), string.Empty);
        }

        Im.Line.Same();
        if (NeuroStyle.IconButton("delete", FontAwesomeIcon.Trash, each, preset == null) && preset != null)
        {
            var sure = NeuroStyle.SureToDelete(false);
            _sure = sure ? default : (preset.Id, Environment.TickCount64 + 4000);
            if (sure)
                _change = () => _store.Remove(preset);
        }
        CtrlHelper.AddHoverText("Delete the preset that is open: click twice, or Ctrl+click.\nWhat it links to, such as templates and Glamourer designs, stays.");
    }

    /// <summary>The delete button. It asks once more, and forgets that after four seconds.</summary>
    private void DrawDelete(NeuroPreset preset, Vector2 size, string question = "Sure?")
    {
        var now = Environment.TickCount64;
        var asking = _sure.Id == preset.Id && now < _sure.Until;
        if (Im.Button($"{(asking ? question : "Delete")}###delete", size))
        {
            var sure = NeuroStyle.SureToDelete(asking);
            _sure = sure ? default : (preset.Id, now + 4000);
            if (sure)
                _change = () => _store.Remove(preset);
        }
        CtrlHelper.AddHoverText("Deletes this preset: click twice, or Ctrl+click.\nWhat it links to, such as templates and Glamourer designs, stays.");
    }

    /// <summary>The menu of a right click on a preset.</summary>
    private void DrawPresetMenu(NeuroPreset preset)
    {
        using var popup = Im.Popup.BeginContextItem();
        if (!popup)
            return;

        if (Im.Window.Appearing)
        {
            _store.Selected = preset;
            _newFolder = string.Empty;
        }

        if (Im.Menu.Item("Apply to my character"u8))
            _change = () => _applier.Apply(preset, _look.LeftOut(preset));
        if (Im.Menu.Item("Duplicate"u8))
            _change = () => _store.Add(preset.Copy());
        using (var menu = Im.Menu.Begin("Move to"u8))
        {
            if (menu)
                DrawPlaces(preset.Group, group => _store.Move(preset, group), string.Empty);
        }

        Im.Separator();
        DrawDelete(preset, new Vector2(140f * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale, 0));
    }

    /// <summary>The menu of a right click on a folder.</summary>
    private void DrawFolderMenu(string folder, int count)
    {
        using var popup = Im.Popup.BeginContextItem();
        if (!popup)
            return;

        if (Im.Window.Appearing)
            (_typed, _newFolder) = (NameOf(folder), string.Empty);

        var wide = new Vector2(220f * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale, 0);
        Im.Item.SetNextWidth(wide.X);
        Im.Input.Text("##folderName"u8, ref _typed, "Folder name..."u8, maxLength: 64);
        var name = Clean(_typed);
        using (Im.Disabled(name.Length == 0 || name == NameOf(folder)))
        {
            if (NeuroStyle.Button("Rename folder", "rename", NeuroStyle.Choice, wide))
            {
                var parent = ParentOf(folder);
                _change = () => _store.MoveFolder(folder, parent.Length == 0 ? name : $"{parent}/{name}");
                Im.Popup.CloseCurrent();
            }
        }

        Im.Separator();
        using (var menu = Im.Menu.Begin("Move folder to"u8))
        {
            if (menu)
                DrawPlaces(ParentOf(folder), parent => PutFolderIn(folder, parent), folder);
        }

        if (Im.Menu.Item("Remove folder, keep the presets"u8))
            _change = () => _store.MoveFolder(folder, ParentOf(folder));
        CtrlHelper.AddHoverText("The presets go to where this folder was. Nothing is deleted.");

        Im.Separator();
        var now = Environment.TickCount64;
        var asking = _sureFolder.Folder == folder && now < _sureFolder.Until;
        var presets = count == 1 ? "1 preset" : $"{count} presets";
        if (Im.Button($"{(asking ? count == 0 ? "Sure? Click again" : $"Sure? {presets} will be gone" : count == 0 ? "Delete this empty folder" : $"Delete folder and {presets}")}###deleteFolder", wide))
        {
            // This can be over a hundred presets, so it always asks, also with Ctrl or with asking turned off.
            _sureFolder = asking ? (string.Empty, 0) : (folder, now + 4000);
            if (asking)
            {
                _change = () => _store.RemoveFolder(folder);
                Im.Popup.CloseCurrent();
            }
        }
        CtrlHelper.AddHoverText("Deletes this folder and every preset in it. Click twice.\nWhat the presets link to stays.");
    }

    /// <summary>All folders to pick from, and a line to type a new one.</summary>
    /// <param name="current">Where it is now.</param>
    /// <param name="not">A folder that can not be picked, with all that is in it.</param>
    private void DrawPlaces(string current, Action<string> move, string not)
    {
        var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        Im.Item.SetNextWidth(170f * scale);
        Im.Input.Text("##newFolder"u8, ref _newFolder, "New folder..."u8, maxLength: 64);
        Im.Line.Same();
        var name = Clean(_newFolder);
        using (Im.Disabled(name.Length == 0))
        {
            if (NeuroStyle.Button("Make", "make", NeuroStyle.Choice, Vector2.Zero))
            {
                _change = () => move(name);
                Im.Popup.CloseCurrent();
            }
        }

        Im.Separator();
        if (Im.Menu.Item("(outside all folders)"u8, current.Length == 0))
            _change = () => move(string.Empty);

        foreach (var folder in _store.AllFolders().Where(f => not.Length == 0 || !NeuroPresetStore.IsIn(f, not)))
        {
            if (Im.Menu.Item($"{folder.Replace("/", " / ")}###{folder}", folder == current))
                _change = () => move(folder);
        }
    }
}
