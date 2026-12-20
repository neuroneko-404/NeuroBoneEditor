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

    /// <summary>Goes to the Sculpt tab. Set by the tab bar.</summary>
    public Action? GoToSculpt { get; set; }

    public ReadOnlySpan<byte> Label
        => "NeuroFit"u8;

    public MainTabType Identifier
        => MainTabType.Refitter;

    public void DrawContent()
        => sculpt.DrawFitPage(DrawTop);

    private void DrawTop()
    {
        NeuroStyle.Note("Makes clothes from your mods fit your body.");
        NeuroStyle.Note("Your body itself is shaped in the Sculpt tab.");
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

        using (var rows = Im.Child.Begin("neuroFitRows"u8, new Vector2(0, 150f * ImGuiHelpers.GlobalScale)))
        {
            if (rows)
            {
                using var tight = Im.Style.Push(ImStyleDouble.ItemSpacing, new Vector2(Im.Style.ItemSpacing.X, NeuroList.Gap));
                var found = clothes.Presets.Where(p => (_quick == 0 || _quick == 1 == linked.Contains(p.Id)) && p.Name.Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase))
                    .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
                if (found.Count == 0)
                {
                    using var soft = Im.Color.Push(ImGuiColor.Text, NeuroList.SoftText);
                    Im.TextWrapped(clothes.Presets.Count == 0 ? "No clothes yet." : "No clothes here. Press All or clear the search.");
                }

                foreach (var preset in found)
                {
                    var open = sculpt.IsOpen(preset);
                    if (NeuroList.Row($"{preset.Id}", 0, FontAwesomeIcon.Tshirt, linked.Contains(preset.Id) ? NeuroStyle.Choice : NeuroList.SoftText with { W = 0.5f },
                            preset.Name, NeuroList.BrightText, open ? "open" : string.Empty, NeuroStyle.Selected, preset.Id == _selected))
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
            _sure = asking ? default : (preset.Id, now + 4000);
            if (asking)
                Delete(preset);
        }
        CtrlHelper.AddHoverText("Deletes this save here. It asks once more before it does.\nThe mod is not touched: to take a fit out of the mod, use Saved in your mods below."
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

    /// <summary>Every mod that has refits saved in it, each with a button to delete it from the mod.</summary>
    private void DrawMods(List<(string Folder, string Name, List<string> Fits)>? mods)
    {
        if (mods == null)
        {
            NeuroStyle.Note("Looking through your mods...");
            return;
        }

        if (Im.Button("Look again##findfits"u8, new Vector2(Im.ContentRegion.Available.X, 0)))
            sculpt.FindModsWithFits();
        CtrlHelper.AddHoverText("Looks through all your mods again for refits saved in them.");
        if (mods.Count == 0)
        {
            NeuroStyle.Note("No mod has a refit saved in it yet.");
            return;
        }

        NeuroStyle.Note("In Penumbra, each mod has these under the option Neuro fit.");
        var now = Environment.TickCount64;
        using var wait = Im.Disabled(sculpt.IsBusy);
        foreach (var (folder, name, fits) in mods)
        {
            using var id = Im.Id.Push(folder);
            Im.TextWrapped($"{name}");
            foreach (var fit in fits)
            {
                using var fitId = Im.Id.Push(fit);
                var key = $"{folder}/{fit}";
                var asking = _sureFit.Key == key && now < _sureFit.Until;
                if (NeuroStyle.Button(asking ? "Sure?" : "Delete", "deletefit", asking ? NeuroStyle.Selected : NeuroStyle.Choice, new Vector2(70f * ImGuiHelpers.GlobalScale, 0)))
                {
                    _sureFit = asking ? default : (key, now + 4000);
                    if (asking)
                        _message = sculpt.DeleteFitFromMod(folder, name, fit);
                }
                CtrlHelper.AddHoverText($"Deletes \"{fit}\" from this mod. It asks once more before it does.\nThe rest of the mod stays as it came, and your save in Your refits stays too.");
                Im.Line.Same();
                Im.TextWrapped($"{fit}");
            }
        }
    }
}
