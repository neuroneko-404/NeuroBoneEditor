using System;
using System.Linq;
using System.Numerics;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.UI.Windows.Controls;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>Makes clothes from mods fit the body: the saved refits, the mods with refits in them, and the 3D view.</summary>
public sealed class RefitterTab(ClothesStore clothes, SculptTab sculpt, NeuroPresetStore links) : ITab<MainTabType>
{
    private string _search = string.Empty;
    private string _message = string.Empty;
    private Guid _selected;
    private int _quick;
    private (Guid Id, long Until) _sure;
    private (string Key, long Until) _sureFit;
    private bool _looked;
    private string _modSearch = string.Empty;
    private readonly HashSet<string> _openMods = new();
    private (string Folder, string Name, string Fit) _picked;
    private string _newName = string.Empty;

    /// <summary>Goes to the NeuroSculpt tab. Set by the tab bar.</summary>
    public Action? GoToSculpt { get; set; }

    public ReadOnlySpan<byte> Label
        => "NeuroFit"u8;

    public MainTabType Identifier
        => MainTabType.Refitter;

    public void DrawContent()
        => sculpt.DrawFitPage(DrawTop);

    private void DrawTop()
    {
        NeuroStyle.Note("Fits clothes from your mods to your body.");
        NeuroStyle.Note("Shaping your body is in the NeuroSculpt tab.");
        if (_message.Length > 0)
            Im.TextWrapped($"{_message}");

        if (Im.Tree.Header($"Your refits ({clothes.Presets.Count})###yourrefits", TreeNodeFlags.DefaultOpen))
        {
            DrawList();
            if (clothes.Find(_selected) is { } preset)
                DrawDetails(preset);
        }

        if (!_looked)
            _looked = sculpt.FindModsWithFits();

        var mods = sculpt.ModsWithFits;
        if (Im.Tree.Header(mods == null ? "Saved in your mods###inmods" : $"Saved in your mods ({mods.Count})###inmods"))
            DrawMods(mods);

        Im.Line.Spacing();
        Im.Separator();
    }

    private List<string> UsedBy(ClothesPreset preset)
        => links.Presets.Where(l => l.ClothesIds.Contains(preset.Id)).Select(l => l.Name).ToList();

    private void DrawList()
    {
        Im.Item.SetNextWidthFull();
        Im.Input.Text("##searchclothes"u8, ref _search, "Search clothes..."u8, maxLength: 64);
        var linked = links.Presets.SelectMany(l => l.ClothesIds).ToHashSet();
        var used = clothes.Presets.Count(p => linked.Contains(p.Id));
        _quick = NeuroList.QuickFilters([("All", clothes.Presets.Count), ("Used", used), ("Unused", clothes.Presets.Count - used)], _quick);

        var found = clothes.Presets.Where(p => (_quick == 0 || _quick == 1 == linked.Contains(p.Id)) && p.Name.Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var inMods = sculpt.ModsWithFits?.Select(m => m.Folder).ToHashSet() ?? [];
        using (var rows = Im.Child.Begin("neuroFitRows"u8, new Vector2(0, ListHeight(found.Count))))
        {
            if (rows)
            {
                using var tight = Im.Style.Push(ImStyleDouble.ItemSpacing, new Vector2(Im.Style.ItemSpacing.X, NeuroList.Gap));
                if (found.Count == 0)
                {
                    using var soft = Im.Color.Push(ImGuiColor.Text, NeuroList.SoftText);
                    Im.TextWrapped(clothes.Presets.Count == 0 ? "No clothes yet." : "No clothes here. Press All or clear the search.");
                }

                foreach (var preset in found)
                {
                    var open = sculpt.IsOpen(preset);
                    if (NeuroList.Row($"{preset.Id}", 0, FontAwesomeIcon.Tshirt, linked.Contains(preset.Id) ? NeuroStyle.Choice : NeuroList.SoftText with { W = 0.5f },
                            preset.Name, NeuroList.BrightText, open ? "open" : inMods.Contains(preset.Item.Mod) ? "in mod" : string.Empty, open ? NeuroStyle.Selected : NeuroStyle.Choice, preset.Id == _selected))
                    {
                        (_selected, _message) = (preset.Id, string.Empty);
                        if (!sculpt.IsBusy && !open)
                            sculpt.OpenSaved(preset);
                    }
                    CtrlHelper.AddHoverText(open ? $"{preset.Name}\nShown in the view now." : $"{preset.Name}\nClick to show it in the view.");
                }
            }
        }

        if (clothes.Presets.Count == 0)
            NeuroStyle.Note("Press Load a mod below to make your first.");
    }

    private void DrawDetails(ClothesPreset preset)
    {
        // Fields remember what is typed in them by this ID, so every save needs its own.
        using var id = Im.Id.Push($"{preset.Id}");
        Im.Text("Name"u8);
        var name = preset.Name;
        Im.Item.SetNextWidthFull();
        if (Im.Input.Text("##name"u8, ref name, "Name..."u8, maxLength: 64) && name.Trim().Length > 0)
            preset.Name = name;
        if (Im.Item.DeactivatedAfterEdit)
        {
            // The name is also that of the option in the mod, so two saves with one name would overwrite each other there.
            var given = preset.Name.Trim();
            preset.Name = given;
            for (var n = 2; clothes.Presets.Any(p => p != preset && p.Name.Trim().Equals(preset.Name, StringComparison.OrdinalIgnoreCase)); n++)
                preset.Name = $"{given} {n}";
            clothes.Save(preset);
        }
        CtrlHelper.AddHoverText("Click to type another name.\nWhat you saved into the mod before keeps its old name.");

        var used = UsedBy(preset);
        var fitted = preset.Item.Fitted.Select(ModModels.SlotName).Distinct().ToList();
        Im.Line.Spacing();
        Im.TextWrapped($"Fitted: {(fitted.Count == 0 ? "nothing yet" : string.Join(", ", fitted))}");
        Im.TextWrapped($"Used in NeuroLink: {(used.Count == 0 ? "not used" : string.Join(", ", used))}");
        Im.Line.Spacing();

        using var wait = Im.Disabled(sculpt.IsBusy);
        if (!sculpt.IsOpen(preset))
        {
            if (NeuroStyle.Button("Show in the view", "open", NeuroStyle.Choice, new Vector2(Im.ContentRegion.Available.X, 0)))
                sculpt.OpenSaved(preset);
            CtrlHelper.AddHoverText("Shows only these clothes in the view, to look at them or fit them again.");
        }

        var half = new Vector2((Im.ContentRegion.Available.X - Im.Style.ItemSpacing.X) * 0.5f, 0);
        if (Im.Button("Copy##copy"u8, half))
        {
            var copy = clothes.Add($"{preset.Name} copy", preset.Item.Copy());
            (_selected, _message) = (copy.Id, $"Made \"{copy.Name}\".");
        }
        CtrlHelper.AddHoverText("Makes a second save of these clothes, to try something without losing this one.");
        Im.Line.Same();

        var now = Environment.TickCount64;
        var asking = _sure.Id == preset.Id && now < _sure.Until;
        if (Im.Button($"{(asking ? "Sure?" : "Delete")}###delete", half))
        {
            // Ctrl+click deletes at once, a plain click asks once more.
            var sure = NeuroStyle.SureToDelete(asking);
            _sure = sure ? default : (preset.Id, now + 4000);
            if (sure)
                Delete(preset);
        }
        CtrlHelper.AddHoverText("Deletes this save here: click twice, or Ctrl+click.\nThe mod is not touched: to take a fit out of the mod, use Saved in your mods below."
            + (used.Count > 0 ? "\n\nIt is also taken out of the NeuroLink presets that use it." : string.Empty));
        if (sculpt.IsBusy)
            NeuroStyle.Note("Still fitting, one moment.");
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

    /// <summary>Tall enough for a few rows, and scrolls when there are more, so hundreds still fit.</summary>
    private static float ListHeight(int rows)
        => Math.Clamp(rows, 2, 8) * (NeuroList.RowHeight + NeuroList.Gap) + Im.Style.WindowPadding.Y * 2f;

    /// <summary>Every mod that has refits saved in it, folded by mod. Pick one to rename it or delete it from the mod.</summary>
    private void DrawMods(List<(string Folder, string Name, List<string> Fits)>? mods)
    {
        if (mods == null)
        {
            NeuroStyle.Note("Looking through your mods...");
            return;
        }

        var refresh = 70f * ImGuiHelpers.GlobalScale;
        Im.Item.SetNextWidth(MathF.Max(1f, Im.ContentRegion.Available.X - refresh - Im.Style.ItemSpacing.X));
        Im.Input.Text("##searchmods"u8, ref _modSearch, "Search mods..."u8, maxLength: 64);
        Im.Line.Same();
        if (Im.Button("Refresh##findfits"u8, new Vector2(refresh, 0)))
            sculpt.FindModsWithFits();
        CtrlHelper.AddHoverText("Looks through all your mods again for refits saved in them.");
        if (mods.Count == 0)
        {
            NeuroStyle.Note("No mod has a refit saved in it yet.");
            return;
        }

        var search = _modSearch.Trim();
        var found = mods.Select(m => (m.Folder, m.Name, Fits: m.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ? m.Fits : m.Fits.Where(f => f.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList()))
            .Where(m => m.Fits.Count > 0).ToList();
        bool IsOpen(string folder)
            => search.Length > 0 || _openMods.Contains(folder);

        using (var rows = Im.Child.Begin("modsWithFits"u8, new Vector2(0, ListHeight(found.Sum(m => 1 + (IsOpen(m.Folder) ? m.Fits.Count : 0))))))
        {
            if (rows)
            {
                using var tight = Im.Style.Push(ImStyleDouble.ItemSpacing, new Vector2(Im.Style.ItemSpacing.X, NeuroList.Gap));
                if (found.Count == 0)
                    NeuroStyle.Note("Nothing found.");
                foreach (var (folder, name, fits) in found)
                {
                    var open = IsOpen(folder);
                    if (NeuroList.Folder($"mod{folder}", 0, name, fits.Count, open) && search.Length == 0 && !_openMods.Remove(folder))
                        _openMods.Add(folder);
                    CtrlHelper.AddHoverText($"{name}\nClick to see the refits saved in this mod.");
                    if (!open)
                        continue;

                    foreach (var fit in fits)
                    {
                        var picked = _picked == (folder, name, fit);
                        if (NeuroList.Row($"fit{folder}/{fit}", 1, FontAwesomeIcon.Tshirt, NeuroStyle.Choice, fit, NeuroList.BrightText, string.Empty, NeuroStyle.Choice, picked))
                            (_picked, _newName) = (picked ? default : (folder, name, fit), fit);
                        CtrlHelper.AddHoverText($"{fit}\nIn Penumbra under the option Neuro fit of this mod.\nClick to pick it, then rename or delete it below.");
                    }
                }
            }
        }

        if (_picked.Fit == null || !mods.Any(m => m.Folder == _picked.Folder && m.Fits.Contains(_picked.Fit)))
        {
            NeuroStyle.Note("Pick a refit to rename it or delete it from its mod.");
            return;
        }

        var now = Environment.TickCount64;
        var key = $"{_picked.Folder}/{_picked.Fit}";
        var asking = _sureFit.Key == key && now < _sureFit.Until;
        using var wait = Im.Disabled(sculpt.IsBusy);
        var rename = 70f * ImGuiHelpers.GlobalScale;
        Im.Item.SetNextWidth(MathF.Max(1f, Im.ContentRegion.Available.X - rename - Im.Style.ItemSpacing.X));
        Im.Input.Text("##fitname"u8, ref _newName, "Name..."u8, maxLength: 64);
        Im.Line.Same();
        using (Im.Disabled(_newName.Trim().Length == 0 || _newName.Trim() == _picked.Fit))
        {
            if (Im.Button("Rename##renamefit"u8, new Vector2(rename, 0)))
            {
                _message = sculpt.RenameFit(new SculptItem { Mod = _picked.Folder, Name = _picked.Name }, _picked.Fit, _newName);
                return;
            }
        }
        CtrlHelper.AddHoverText("Gives this refit the name in the field. It changes in Penumbra too.");
        if (NeuroStyle.Button(asking ? "Sure? Click again to delete" : "Delete from the mod", "deletefit", asking ? NeuroStyle.Selected : NeuroStyle.Choice, new Vector2(Im.ContentRegion.Available.X, 0)))
        {
            var sure = NeuroStyle.SureToDelete(asking);
            _sureFit = sure ? default : (key, now + 4000);
            if (sure)
            {
                _message = sculpt.DeleteFitFromMod(_picked.Folder, _picked.Name, _picked.Fit);
                _picked = default;
            }
        }
        CtrlHelper.AddHoverText($"Deletes \"{_picked.Fit}\" from {_picked.Name}: click twice, or Ctrl+click.\nThe rest of the mod stays as it came, and your save in Your refits stays too.");
    }
}
