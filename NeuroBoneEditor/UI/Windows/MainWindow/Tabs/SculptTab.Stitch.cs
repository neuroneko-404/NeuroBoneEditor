using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.UI.Windows.Controls;
using Penumbra.GameData.Files;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>NeuroStitch: pieces of the open mods, put together into one new mod.</summary>
public sealed partial class SculptTab
{
    // Pieces the user took out of the stitch. All others that are shown go in.
    private readonly HashSet<(SculptItem Item, string Key)> _stitchOut = new();
    // Empty until the user types a name of their own. Until then the name is made from the pieces.
    private string _stitchName = string.Empty;
    private string _stitchMessage = string.Empty;

    /// <summary>The pieces that go into the new mod: those shown in the view and not taken out here.</summary>
    private List<SculptPiece> StitchPieces()
        => _pieces.Where(p => !p.Item.Hidden.Contains(p.Key) && !_stitchOut.Contains((p.Item, p.Key))).ToList();

    /// <summary>A name made from the pieces, such as "Cement top + Heatwave legs".</summary>
    private static string AutoName(List<SculptPiece> pieces)
    {
        if (pieces.Count == 0)
            return "My stitch";

        var mods = pieces.GroupBy(p => ShortName(p.Item.Name)).ToList();
        var name = string.Join(" + ", mods.Select(g => $"{g.Key} {string.Join(" + ", g.Select(p => ModModels.SlotName(p.Key).ToLowerInvariant()).Distinct())}".Trim()));
        return name.Length <= 60 ? name : $"Stitch of {mods.Count} mods";
    }

    /// <summary>The name of a mod without the maker and the body, such as "Cement" for "[alee] Cement - Rue+".</summary>
    private static string ShortName(string mod)
    {
        var name = System.Text.RegularExpressions.Regex.Replace(mod, @"\[[^\]]*\]|\([^)]*\)", " ");
        name = name.Split(" - ")[0].Trim(' ', '_', '-', '.', '\u2661', '\u2665');
        return name.Length > 0 ? name : mod.Length > 0 ? mod : "What I wear";
    }

    /// <summary>The top of the NeuroStitch tab.</summary>
    public void DrawStitchTop()
    {
        NeuroStyle.Note("Snip pieces off your mods and stitch them into one new mod. The mods you take them from stay as they are.");
        Im.Line.Spacing();
        Step("1. Open the mods");
        NeuroStyle.Note("Open the mods with the pieces you want below, under Clothes. What I wear works too. Fit them first if you like.");
        Step("2. Snip off what you do not want");
        NeuroStyle.Note("Show / hide, at the top right of the view: parts you hide there are left out of the new mod.");
        Step("3. Pick the pieces and stitch");

        var shown = _pieces.Where(p => !p.Item.Hidden.Contains(p.Key)).ToList();
        if (shown.Count == 0)
            NeuroStyle.Note("No pieces yet: open a mod below first.");
        foreach (var piece in shown)
        {
            using var id = Im.Id.Push($"{piece.Item.GetHashCode()}{piece.Key}");
            var inside = !_stitchOut.Contains((piece.Item, piece.Key));
            if (Im.Checkbox($"{piece.Label}: {piece.Item.Name}", ref inside))
            {
                if (inside)
                    _stitchOut.Remove((piece.Item, piece.Key));
                else
                    _stitchOut.Add((piece.Item, piece.Key));
            }
            if (Im.Item.Hovered())
                _lit = (piece, -1, SculptGroup.None);
        }

        var pieces = StitchPieces();
        Im.Line.Spacing();
        var name = _stitchName.Length > 0 ? _stitchName : AutoName(pieces);
        Im.Item.SetNextWidthFull();
        if (Im.Input.Text("##stitchname"u8, ref name, "Name of the new mod"u8, maxLength: 64))
            _stitchName = name.Trim().Length > 0 ? name : string.Empty;
        CtrlHelper.AddHoverText($"The name of the new mod in Penumbra. It is made from the pieces until you type your own.\nEmpty it to get the made name back. Its folder is called \"{StitchWriter.Prefix}\" and this name.");
        using (Im.Disabled(pieces.Count == 0 || _loadingItems || IsBusy || _sources == null))
        {
            if (NeuroStyle.Button(pieces.Count == 1 ? "Stitch 1 piece into a new mod" : $"Stitch {pieces.Count} pieces into a new mod", "stitch", NeuroStyle.Selected,
                    WideButton(1) with { Y = NeuroStyle.TallButton }))
                Stitch(pieces);
        }
        CtrlHelper.AddHoverText("Makes a new mod in Penumbra with these pieces, as you see them here: fitted, moved and with the hidden parts left out.\n"
            + "Their materials and textures are copied along. The new mod is turned on, over the mods the pieces came from.\n"
            + "Two pieces can not take the same spot yet, such as two tops: leave one of them out.");
        if (_stitchMessage.Length > 0)
            Im.TextWrapped(_stitchMessage);

        Im.Line.Spacing();
        Im.Separator();
    }

    private void Stitch(List<SculptPiece> pieces)
    {
        if (_sources is not { } sources)
            return;

        try
        {
            PbdFile? pbd = null;
            if (sources.Race != 0 && _live.ReadFile(sources.Deformer, ModelMeshLoader.RacialDeformerPath) is { Length: > 0 } deformer)
                pbd = new PbdFile(deformer);
            var bones = pieces.Any(p => p.Item.MatchBones && p.Item.Fitted.Contains(p.Key)) ? new SculptFit(_live.LoadBody(sources), false) : null;

            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var owner = new Dictionary<string, string>(StringComparer.Ordinal);
            var problems = new List<string>();
            foreach (var piece in pieces)
            {
                var name = $"{piece.Label} of {piece.Item.Name}";
                if (_live.ReadFile(piece.Source.File, piece.Source.GamePath) is not { Length: > 0 } bytes)
                {
                    problems.Add($"{name} could not be read");
                    continue;
                }

                // A fit saved in its mod is fitted already: only the parts hidden since are taken out.
                var model = ModOptionWriter.IsOurs(piece.Source.File)
                    ? piece.Item.Off.GetValueOrDefault(piece.ShapeKey) is { } off ? ModelMeshLoader.Hide(bytes, off) ?? bytes : bytes
                    : Reshaped(piece, bytes, sources, piece.Item.MatchBones ? bones : null, pbd) ?? bytes;
                if (StitchWriter.Put(piece.Source.GamePath, model, files, owner, name, problems))
                    StitchWriter.AddNeeded(piece.Source.GamePath, piece.Part, piece.Files, _live.ReadFile, files, owner, name, problems);
            }

            // Nothing is written when two pieces would fight over the same file.
            var clashes = problems.Where(p => p.Contains(" both change ", StringComparison.Ordinal)).Distinct().ToList();
            if (clashes.Count > 0 || files.Count == 0)
            {
                _stitchMessage = files.Count == 0 ? "Nothing to stitch: " + string.Join("; ", problems.Distinct()) : "Not stitched. " + string.Join("\n", clashes);
                return;
            }

            var title = _stitchName.Trim().Length > 0 ? _stitchName.Trim() : AutoName(pieces);
            var folder = StitchWriter.FreeFolder(sources.ModFolder, title);
            StitchWriter.Write(sources.ModFolder, folder, title, files, pieces.Select(p => p.Item.Name).Where(n => n.Length > 0));
            var answer = _live.AddNewMod(sources, folder, pieces.Select(p => p.Item.Mod));
            var others = problems.Except(clashes).Distinct().ToList();
            _stitchMessage = (answer.Length > 0 ? answer : $"Stitched {pieces.Count} piece{(pieces.Count == 1 ? string.Empty : "s")} into the new mod \"{title}\". It is on in Penumbra.")
                + (others.Count > 0 ? "\nBut: " + string.Join("; ", others) : string.Empty);
        }
        catch (Exception ex)
        {
            _logger.Error($"NeuroStitch failed: {ex}");
            _stitchMessage = $"Stitching did not work: {ex.Message}";
        }
    }
}
