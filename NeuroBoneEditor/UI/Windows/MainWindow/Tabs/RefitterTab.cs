using System;
using System.Linq;
using System.Numerics;
using Dalamud.Interface.Utility;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.UI.Windows.Controls;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>All saved clothes in one list: open, rename, copy and delete them.</summary>
public sealed class RefitterTab(ClothesStore clothes, SculptTab sculpt, NeuroPresetStore links) : ITab<MainTabType>
{
    private string _search = string.Empty;
    private string _message = string.Empty;
    private (Guid Id, string Name) _renaming;
    private (Guid Id, long Until) _sure;

    /// <summary>Goes to the Sculpt tab. Set by the tab bar.</summary>
    public Action? GoToSculpt { get; set; }

    public ReadOnlySpan<byte> Label
        => "NeuroFit"u8;

    public MainTabType Identifier
        => MainTabType.Refitter;

    public void DrawContent()
    {
        using var child = Im.Child.Begin("refitter"u8, Im.ContentRegion.Available, true);
        if (!child)
            return;

        Im.TextWrapped("All clothes you refitted. Press Open to work on one, or Delete to throw it away."u8);
        if (NeuroStyle.Button("+ Refit clothes from a mod", "newrefit", NeuroStyle.Selected, new Vector2(Im.ContentRegion.Available.X, NeuroStyle.TallButton)))
        {
            sculpt.ChooseMod();
            GoToSculpt?.Invoke();
        }
        CtrlHelper.AddHoverText("Opens the Sculpt tab with the list of your mods.\nPick a mod there and it is fitted to your body right away.");

        Im.Item.SetNextWidthFull();
        Im.Input.Text("##searchclothes"u8, ref _search, "Search your saved clothes..."u8, maxLength: 64);
        if (_message.Length > 0)
            Im.TextWrapped($"{_message}");

        var found = clothes.Presets.Where(p => p.Name.Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (found.Count == 0)
            NeuroStyle.Note(clothes.Presets.Count == 0 ? "Nothing saved yet. Press the pink button to start." : "Nothing with this name.");

        if (sculpt.IsBusy)
            NeuroStyle.Note("Still fitting. Go to the Sculpt tab to see it finish.");
        using var wait = Im.Disabled(sculpt.IsBusy);
        foreach (var preset in found)
            DrawRow(preset);
    }

    private void DrawRow(ClothesPreset preset)
    {
        using var id = Im.Id.Push($"{preset.Id}");
        Im.Separator();
        var open = sculpt.IsOpen(preset);
        var name = _renaming.Id == preset.Id ? _renaming.Name : preset.Name;
        Im.Item.SetNextWidthFull();
        if (Im.Input.Text("##name"u8, ref name, "Name..."u8, maxLength: 64))
            _renaming = (preset.Id, name);
        if (Im.Item.DeactivatedAfterEdit && _renaming.Id == preset.Id)
        {
            if (_renaming.Name.Trim() is { Length: > 0 } given)
            {
                preset.Name = given;
                clothes.Save(preset);
            }

            _renaming = default;
        }
        CtrlHelper.AddHoverText("Click to type another name.\nWhat you saved into the mod before keeps its old name.");

        var size = new Vector2((Im.ContentRegion.Available.X - 2 * Im.Style.ItemSpacing.X) / 3f, 0);
        if (NeuroStyle.Button(open ? "Opened, go there" : "Open", "open", open ? NeuroStyle.Selected : NeuroStyle.Choice, size))
        {
            sculpt.OpenSaved(preset);
            GoToSculpt?.Invoke();
        }
        CtrlHelper.AddHoverText("Takes you to the Sculpt tab and shows only these clothes there.\nThe bottom right tells what was edited and which NeuroLink presets use it.");
        Im.Line.Same();
        if (Im.Button("Copy##copy"u8, size))
            _message = $"Made \"{clothes.Add($"{preset.Name} copy", preset.Item.Copy()).Name}\".";
        CtrlHelper.AddHoverText("Makes a second save of these clothes, to try something without losing this one.");
        Im.Line.Same();

        var now = Environment.TickCount64;
        var asking = _sure.Id == preset.Id && now < _sure.Until;
        if (Im.Button($"{(asking ? "Sure?" : "Delete")}###delete", size))
        {
            _sure = asking ? default : (preset.Id, now + 4000);
            if (asking)
                Delete(preset);
        }

        var used = links.Presets.Where(l => l.ClothesIds.Contains(preset.Id)).Select(l => l.Name).ToList();
        CtrlHelper.AddHoverText("Deletes this save. It asks once more before it does.\nThe mod is not touched: fits you saved into it stay there."
            + (used.Count > 0 ? $"\n\nIt is also taken out of these NeuroLink presets: {string.Join(", ", used.Take(5))}{(used.Count > 5 ? "..." : string.Empty)}" : string.Empty));
    }

    private void Delete(ClothesPreset preset)
    {
        if (!sculpt.DeleteSaved(preset))
        {
            _message = "Could not delete it, see the log.";
            return;
        }

        var changed = false;
        foreach (var link in links.Presets)
            changed |= link.ClothesIds.RemoveAll(c => c == preset.Id) > 0;
        if (changed)
            links.Save();
        _message = $"Deleted \"{preset.Name}\".";
    }
}
