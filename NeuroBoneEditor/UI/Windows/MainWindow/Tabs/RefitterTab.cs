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

/// <summary>Makes clothes from mods fit the body: the mods with refits in them, and the 3D view.</summary>
public sealed class RefitterTab(SculptTab sculpt) : ITab<MainTabType>
{
    private string _message = string.Empty;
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

        if (!_looked)
            _looked = sculpt.FindModsWithFits();

        var mods = sculpt.ModsWithFits;
        if (Im.Tree.Header(mods == null ? "Saved in your mods###inmods" : $"Saved in your mods ({mods.Count})###inmods", TreeNodeFlags.DefaultOpen))
            DrawMods(mods);

        Im.Line.Spacing();
        Im.Separator();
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
                        CtrlHelper.AddHoverText($"{fit}\nIn Penumbra under the option Neuro fit of this mod.\nClick to pick it, then open, rename or delete it below.");
                    }
                }
            }
        }

        if (_picked.Fit == null || !mods.Any(m => m.Folder == _picked.Folder && m.Fits.Contains(_picked.Fit)))
        {
            NeuroStyle.Note("Pick a refit to open its mod, rename it or delete it.");
            return;
        }

        var now = Environment.TickCount64;
        var key = $"{_picked.Folder}/{_picked.Fit}";
        var asking = _sureFit.Key == key && now < _sureFit.Until;
        using var wait = Im.Disabled(sculpt.IsBusy);
        if (NeuroStyle.Button("Open this mod", "openmod", NeuroStyle.Choice, new Vector2(Im.ContentRegion.Available.X, 0)))
            sculpt.OpenMod(_picked.Folder, _picked.Name);
        CtrlHelper.AddHoverText("Shows the clothes of this mod in the view, to fit them again or make toggles.");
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
        CtrlHelper.AddHoverText($"Deletes \"{_picked.Fit}\" from {_picked.Name}: click twice, or Ctrl+click.\nThe rest of the mod stays as it came.");
    }
}
