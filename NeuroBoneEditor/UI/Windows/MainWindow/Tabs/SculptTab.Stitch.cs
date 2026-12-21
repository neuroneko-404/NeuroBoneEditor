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
    // Where a piece lands in the new mod, when not on its own item: the id, such as e6178 or t0001, and a name for it.
    private readonly Dictionary<(SculptItem Item, string Key), (string Id, string Name)> _stitchOnto = new();
    private string _ontoSearch = string.Empty;
    private SculptPiece? _ontoPiece;
    // The list is opened outside the row of the piece, so it has the same name where it is opened and drawn.
    private bool _openOnto;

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
            if (inside)
                DrawLandsOn(piece);
        }
        DrawLandsOnMenu();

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
            + "Two pieces can not take the same spot, such as two tops: put one on another item with Lands on.");
        if (_stitchMessage.Length > 0)
            Im.TextWrapped(_stitchMessage);

        Im.Line.Spacing();
        Im.Separator();
    }

    /// <summary>The button under a piece that says where it lands, and opens the list to change that.</summary>
    private void DrawLandsOn(SculptPiece piece)
    {
        if (StitchWriter.IdOf(piece.Source.GamePath) is not { } own)
            return;

        var onto = _stitchOnto.GetValueOrDefault((piece.Item, piece.Key));
        var text = onto.Id is { Length: > 0 } ? $"Lands on: {onto.Name}" : $"Lands on: its own {ModModels.SlotName(piece.Key).ToLowerInvariant()} ({own})";
        Im.Cursor.X += 24f * Im.Style.GlobalScale;
        if (NeuroStyle.Button(text, "landson", NeuroStyle.Choice, new Vector2(Im.ContentRegion.Available.X, 0)))
        {
            _ontoPiece = piece;
            _ontoSearch = string.Empty;
            _openOnto = true;
        }
        CtrlHelper.AddHoverText(own[0] is 't' or 'z'
            ? "Which tail or ears the game puts it on: the one your character has picked in the character creator."
            : "Which item of the game it shows up on. Wear that item, glamour or not, to see it.\n"
            + "Handy for tails and clothes that would take the same spot as another piece.\nAll colors of that item show this piece.");
    }

    private void DrawLandsOnMenu()
    {
        if (_openOnto)
        {
            _openOnto = false;
            Im.Popup.Open("##landson"u8);
        }

        using var menu = Im.Popup.Begin("##landson"u8);
        if (!menu || _ontoPiece is not { } piece || StitchWriter.IdOf(piece.Source.GamePath) is not { } own)
            return;

        var key = (piece.Item, piece.Key);
        void Pick(string id, string name)
        {
            if (id == own)
                _stitchOnto.Remove(key);
            else
                _stitchOnto[key] = (id, name);
            Im.Popup.CloseCurrent();
        }

        var current = _stitchOnto.GetValueOrDefault(key).Id ?? own;
        if (own[0] is 't' or 'z')
        {
            var kind = own[0] == 't' ? "Tail" : "Ears";
            for (var shape = 1; shape <= 4; shape++)
            {
                var id = $"{own[0]}{shape:D4}";
                if (Im.Selectable(id == own ? $"{kind} {shape} (its own)" : $"{kind} {shape}", id == current))
                    Pick(id, $"{kind.ToLowerInvariant()} {shape} ({id})");
            }

            return;
        }

        if (Im.Selectable($"Its own {ModModels.SlotName(piece.Key).ToLowerInvariant()} ({own})", current == own))
            Pick(own, own);
        Im.Item.SetNextWidth(360f * Im.Style.GlobalScale);
        if (Im.Window.Appearing)
            Im.Keyboard.SetFocusHere();
        Im.Input.Text("##ontosearch"u8, ref _ontoSearch, "Search items of the game..."u8, maxLength: 64);
        using var list = Im.Child.Begin("ontolist"u8, new Vector2(360f * Im.Style.GlobalScale, 260f * Im.Style.GlobalScale), true);
        if (!list)
            return;

        var items = _live.ItemsFor(piece.Slot);
        if (items.Count == 0)
            NeuroStyle.Note("No items found for this slot.");
        var search = _ontoSearch.Trim();
        foreach (var (name, id) in items.Where(i => search.Length == 0 || i.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || i.Id.Contains(search, StringComparison.OrdinalIgnoreCase)).Take(300))
        {
            using var itemId = Im.Id.Push(id);
            if (Im.Selectable($"{name} ({id})", id == current))
                Pick(id, name);
        }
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
            var versions = new List<Newtonsoft.Json.Linq.JObject>();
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
                // Put on another item, tail or ears, the way the item swap of Penumbra does it.
                if (_stitchOnto.GetValueOrDefault((piece.Item, piece.Key)).Id is { Length: > 0 } onto && onto != StitchWriter.IdOf(piece.Source.GamePath))
                {
                    if (StitchWriter.Move(piece.Source.GamePath, model, onto, piece.Files, _live.ReadFile, files, owner, name, problems) is { } moved)
                        versions.AddRange(StitchWriter.Versions(moved, null, _live.ReadFile));
                    continue;
                }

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
            StitchWriter.Write(sources.ModFolder, folder, title, files, pieces.Select(p => p.Item.Name).Where(n => n.Length > 0), versions);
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
