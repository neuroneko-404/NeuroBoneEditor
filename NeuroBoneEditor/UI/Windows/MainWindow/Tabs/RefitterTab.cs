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

/// <summary>All saved clothes in one list: open, rename, copy and delete them.</summary>
public sealed class RefitterTab(ClothesStore clothes, SculptTab sculpt, NeuroPresetStore links) : ITab<MainTabType>
{
    private string _search = string.Empty;
    private string _message = string.Empty;
    private Guid _selected;
    private int _quick;
    private (Guid Id, long Until) _sure;

    /// <summary>Goes to the Sculpt tab. Set by the tab bar.</summary>
    public Action? GoToSculpt { get; set; }

    public ReadOnlySpan<byte> Label
        => "NeuroFit"u8;

    public MainTabType Identifier
        => MainTabType.Refitter;

    public void DrawContent()
    {
        using var style = Im.Style.Push(ImStyleSingle.FrameRounding, 6f * ImGuiHelpers.GlobalScale);
        var available = Im.ContentRegion.Available;
        using (var list = Im.Child.Begin("neuroFitList"u8, new Vector2(MathF.Min(260f * ImGuiHelpers.GlobalScale, available.X * 0.4f), available.Y), true))
        {
            if (list)
                DrawList();
        }

        Im.Line.Same();
        using var details = Im.Child.Begin("neuroFitDetails"u8, new Vector2(0, available.Y), true);
        if (!details)
            return;

        if (_message.Length > 0)
            Im.TextWrapped($"{_message}");
        if (clothes.Find(_selected) is { } preset)
            DrawDetails(preset);
        else
            Im.TextWrapped(clothes.Presets.Count == 0
                ? "Nothing saved yet. Press + Refit a mod on the left, pick a mod, and it is fitted to your body."
                : "Pick clothes on the left to open, rename, copy or delete them.");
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

        var below = Im.Style.FrameHeight + Im.Style.ItemSpacing.Y;
        using (var rows = Im.Child.Begin("neuroFitRows"u8, new Vector2(0, MathF.Max(60f * ImGuiHelpers.GlobalScale, Im.ContentRegion.Available.Y - below))))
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
                        (_selected, _message) = (preset.Id, string.Empty);
                    CtrlHelper.AddHoverText(open ? $"{preset.Name}\nOpen in the Sculpt tab now." : preset.Name);
                }
            }
        }

        if (Im.Button("+ Refit a mod##newrefit"u8, new Vector2(Im.ContentRegion.Available.X, 0)))
        {
            sculpt.ChooseMod();
            GoToSculpt?.Invoke();
        }
        CtrlHelper.AddHoverText("Opens the Sculpt tab with the list of your mods.\nPick a mod there and it is fitted to your body right away.");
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
        if (NeuroStyle.Button(sculpt.IsOpen(preset) ? "Go to Sculpt" : "Open in Sculpt", "open", NeuroStyle.Choice, new Vector2(Im.ContentRegion.Available.X, NeuroStyle.TallButton)))
        {
            sculpt.OpenSaved(preset);
            GoToSculpt?.Invoke();
        }
        CtrlHelper.AddHoverText("Takes you to the Sculpt tab and shows only these clothes there.");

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
        CtrlHelper.AddHoverText("Deletes this save. It asks once more before it does.\nThe mod is not touched: fits you saved into it stay there."
            + (used.Count > 0 ? "\n\nIt is also taken out of the NeuroLink presets that use it." : string.Empty));
        if (sculpt.IsBusy)
            NeuroStyle.Note("Still fitting. Go to the Sculpt tab to see it finish.");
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
