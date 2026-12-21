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

    private bool _stitchPage;

    /// <summary>The NeuroStitch tab: the same view as NeuroFit, with only what is needed to put pieces together.</summary>
    public void DrawStitchPage()
        => DrawPage(true, null);

    /// <summary>The whole panel on the left of NeuroStitch.</summary>
    private void DrawStitchTools()
    {
        // No brushes here, and fitting is done in NeuroFit.
        (_shaping, _hiding) = (false, false);
        if (!UsesGizmo)
            _tool = SculptTool.Move;

        NeuroStyle.Note("Take pieces from your mods and make one new mod of them. Your own mods are never changed.");
        if (NeuroStyle.Fold(_configuration, "stitch.help", "How does this work?", string.Empty, NeuroStyle.Choice))
            DrawStitchHelp();

        Im.Line.Spacing();
        Step("1. Open the mods");
        DrawStitchMods();

        Im.Line.Spacing();
        Step("2. Pick the pieces");
        DrawStitchPieces();

        Im.Line.Spacing();
        Step("3. Make the new mod");
        DrawStitchSave();
    }

    private static void DrawStitchHelp()
    {
        NeuroStyle.Note("Mix clothes: open two mods, tick the top of one and the legs of the other, then stitch.");
        Im.Line.Spacing();
        NeuroStyle.Note("Ears of one mod, tail of another: open both. Take the tick at Tail away for the first, and the tick at Ears for the second. They become one.");
        Im.Line.Spacing();
        NeuroStyle.Note("Wear a hat and a top as one item: press Change at the hat, then Sew onto, and pick the top. Now the hat comes with the top, and your hat slot is free.");
        Im.Line.Spacing();
        NeuroStyle.Note("Put it on another item: press Change, then Lands on, and pick an item of the game. Wear that item to see it.");
        Im.Line.Spacing();
        NeuroStyle.Note("Leave out a bow or belt: use Show / hide, at the top right of the view.");
        Im.Line.Spacing();
        NeuroStyle.Note("Does something not fit your body? Fit it in NeuroFit first, then come back here.");
        Im.Line.Spacing();
        NeuroStyle.Note("Good to know: the new mod looks the way you see it here. Options of the old mods do not come along yet. It is made for the body type and race of your character.");
        Im.Line.Spacing();
    }

    private void DrawStitchMods()
    {
        var half = WideButton(2);
        using (Im.Disabled(_mesh == null || _sources == null || _loading || _painting || _fitting))
        {
            if (NeuroStyle.Button(_choosing ? "Close list" : "Load a mod", "stitchload", NeuroStyle.Clipboard, half))
                ToggleList();
            CtrlHelper.AddHoverText("Pick a mod to take pieces from. You do not have to wear it.\nOpen as many as you need.");
            Im.Line.Same();
            if (NeuroStyle.Button("What I wear", "stitchworn", NeuroStyle.Clipboard, half))
                AddItem(string.Empty, "What I wear");
            CtrlHelper.AddHoverText("Takes the clothes, tail and ears your character has on right now.");
        }

        if (_choosing)
        {
            using (Im.Disabled(_sources == null))
                DrawList();
        }

        if (_loadingItems)
            Im.TextWrapped("Loading..."u8);
        else if (_itemMessage.Length > 0)
            Im.TextWrapped($"{_itemMessage}");

        using var busy = Im.Disabled(_loadingItems || _moving);
        foreach (var preset in OpenClothes)
        {
            using var id = Im.Id.Push(preset.Id.ToString());
            if (Im.Button("X##away"u8, new Vector2(26f * Im.Style.GlobalScale, 0)))
                Open(preset, false);
            CtrlHelper.AddHoverText("Puts this mod away. Nothing is deleted.");
            Im.Line.Same();
            Im.Cursor.FrameAlign();
            Im.Text(preset.Name);
        }
    }

    private void DrawStitchPieces()
    {
        // Hair is not made for an item, so it can not be stitched.
        var shown = _pieces.Where(p => !p.Item.Hidden.Contains(p.Key)).ToList();
        if (shown.Count == 0)
        {
            NeuroStyle.Note("Nothing here yet: open a mod first.");
            return;
        }

        var change = 70f * Im.Style.GlobalScale;
        foreach (var piece in shown)
        {
            using var id = Im.Id.Push($"{piece.Item.GetHashCode()}{piece.Key}");
            var inside = !_stitchOut.Contains((piece.Item, piece.Key));
            var open = piece == _piece;
            using (Im.Disabled(!inside || _loadingItems))
            {
                if (NeuroStyle.Button(open ? "Close" : "Change", "change", open ? NeuroStyle.Selected : NeuroStyle.Choice, new Vector2(change, 0)))
                    Pick(open ? null : piece);
            }
            CtrlHelper.AddHoverText("Move this piece, put it on another item, or sew it onto another piece.");
            Im.Line.Same();
            if (Im.Checkbox($"{piece.Label}", ref inside))
            {
                if (inside)
                    _stitchOut.Remove((piece.Item, piece.Key));
                else
                {
                    _stitchOut.Add((piece.Item, piece.Key));
                    if (open)
                        Pick(null);
                }
            }
            if (Im.Item.Hovered())
                _lit = (piece, -1, SculptGroup.None);
            CtrlHelper.AddHoverText($"From: {piece.Item.Name}\n\nTicked: this piece goes into the new mod.");
            if (!inside)
                continue;

            using var indent = Im.Indent();
            NeuroStyle.Note(piece.Item.Name);
            DrawEarsAndTail(piece);
            if (HostOf(piece) is { } host)
                NeuroStyle.Note($"Sewn onto: {host.Label}");
            else if (_stitchOnto.GetValueOrDefault((piece.Item, piece.Key)).Name is { Length: > 0 } onto)
                NeuroStyle.Note($"Lands on: {onto}");
            if (piece == _piece)
                DrawStitchChange(piece);
        }

        DrawLandsOnMenu();
        DrawSewOntoMenu();
    }

    /// <summary>What can be changed about the picked piece.</summary>
    private void DrawStitchChange(SculptPiece piece)
    {
        using var busy = Im.Disabled(_loadingItems || _fitting);
        if (HostOf(piece) == null)
            DrawLandsOn(piece);
        DrawSewOnto(piece);

        var third = WideButton(3);
        foreach (var (tool, name) in (ReadOnlySpan<(SculptTool, string)>)[(SculptTool.Move, "Move"), (SculptTool.Rotate, "Turn"), (SculptTool.Scale, "Size")])
        {
            if (tool != SculptTool.Move)
                Im.Line.Same();
            if (NeuroStyle.Button(name, $"stitch{name}", _tool == tool ? NeuroStyle.Selected : NeuroStyle.Choice, third))
                _tool = tool;
            CtrlHelper.AddHoverText("Pick this, then drag the colored arrows or rings in the corner of the view.\nHold Shift for small steps.");
        }

        var half = WideButton(2);
        using (Im.Disabled(_moves.Count == 0 || _moving))
        {
            if (Im.Button("Undo##stitchundo"u8, half))
                StepMove(_moves, _undoneMoves);
        }
        CtrlHelper.AddHoverText("Takes back the last time you moved, turned or sized a piece.");
        Im.Line.Same();
        using (Im.Disabled(!piece.Item.Places.ContainsKey(piece.Key) || _moving))
        {
            if (Im.Button("Put back##stitchback"u8, half) && ClothesOf(piece.Item) is { } preset)
            {
                Remember(piece.Item, piece.Key, piece.Item.Places.GetValueOrDefault(piece.Key));
                piece.Item.Places.Remove(piece.Key);
                _itemsVersion++;
                Save(preset);
            }
        }
        CtrlHelper.AddHoverText("Puts the piece back where the mod had it.");
        Im.Line.Spacing();
    }

    private void DrawStitchSave()
    {
        var pieces = StitchPieces();
        var name = _stitchName.Length > 0 ? _stitchName : AutoName(pieces);
        Im.Item.SetNextWidthFull();
        if (Im.Input.Text("##stitchname"u8, ref name, "Name of the new mod"u8, maxLength: 64))
            _stitchName = name.Trim().Length > 0 ? name : string.Empty;
        CtrlHelper.AddHoverText($"The name of the new mod in Penumbra. It is made from the pieces until you type your own.\nEmpty it to get the made name back.");
        using (Im.Disabled(pieces.Count == 0 || _loadingItems || IsBusy || _moving || _sources == null))
        {
            if (NeuroStyle.Button(pieces.Count == 1 ? "Stitch 1 piece into a new mod" : $"Stitch {pieces.Count} pieces into a new mod", "stitch", NeuroStyle.Selected,
                    WideButton(1) with { Y = NeuroStyle.TallButton }))
                Stitch(pieces);
        }
        CtrlHelper.AddHoverText("Makes a new mod in Penumbra with these pieces, the way you see them here, and turns it on.\nTheir materials and textures are copied along.");
        if (_stitchMessage.Length > 0)
            Im.TextWrapped(_stitchMessage);
    }

    // Pieces that are sewn onto another one, and that other one.
    private readonly Dictionary<(SculptItem Item, string Key), (SculptItem Item, string Key)> _stitchInto = new();
    private bool _openInto;

    /// <summary>The piece this one is sewn onto, or null if it is on its own. Also null while that other one is not in the new mod.</summary>
    private SculptPiece? HostOf(SculptPiece piece)
        => _stitchInto.TryGetValue((piece.Item, piece.Key), out var host) ? StitchPieces().FirstOrDefault(p => (p.Item, p.Key) == host) : null;

    /// <summary>Clothes and jewelry can hold other pieces. A piece that is sewn onto another one itself can not.</summary>
    private List<SculptPiece> HostsFor(SculptPiece piece)
        => StitchPieces().Where(p => p != piece && StitchWriter.IdOf(p.Source.GamePath) is ['e' or 'a', ..] && !_stitchInto.ContainsKey((p.Item, p.Key))).ToList();

    private void DrawSewOnto(SculptPiece piece)
    {
        if (StitchWriter.IdOf(piece.Source.GamePath) == null)
        {
            NeuroStyle.Note("Hair can not be stitched yet. It is left out.");
            return;
        }

        if (_stitchInto.ContainsValue((piece.Item, piece.Key)))
        {
            NeuroStyle.Note("Another piece is sewn onto this one.");
            return;
        }

        if (NeuroStyle.Button(HostOf(piece) is { } host ? $"Sew onto: {host.Label}" : "Sew onto: nothing", "sewonto", NeuroStyle.Choice, WideButton(1)))
            _openInto = true;
        CtrlHelper.AddHoverText("Makes this piece part of another one, so you wear both with one item.\nFor example a hat that comes with a top: then your hat slot is free.\n\nThe game can show 10 materials in one item. With more it tells you, and then you hide some parts.");
    }

    private void DrawSewOntoMenu()
    {
        // Opened here, outside the row of the piece, so it has the same name where it is opened and drawn.
        if (_openInto)
        {
            _openInto = false;
            Im.Popup.Open("##sewonto"u8);
        }

        using var menu = Im.Popup.Begin("##sewonto"u8);
        if (!menu || _piece is not { } piece)
            return;

        var key = (piece.Item, piece.Key);
        if (Im.Selectable("Nothing: keep it as its own piece"u8, HostOf(piece) == null))
            _stitchInto.Remove(key);
        var hosts = HostsFor(piece);
        foreach (var host in hosts)
        {
            using var id = Im.Id.Push($"{host.Item.GetHashCode()}{host.Key}");
            if (Im.Selectable($"{host.Label}: {host.Item.Name}", HostOf(piece) == host))
                _stitchInto[key] = (host.Item, host.Key);
        }

        if (hosts.Count == 0)
            NeuroStyle.TipNote("Tick another piece of clothes or jewelry first.");
    }

    /// <summary>
    /// Ticks for the ears and the tail of a model that has both, as mods for Miqo'te do. That way the ears of one mod
    /// go with the tail of another.
    /// </summary>
    private void DrawEarsAndTail(SculptPiece piece)
    {
        if (piece.Slot != "til" || OpenClothes.FirstOrDefault(p => p.Item == piece.Item) is not { } preset)
            return;

        var onHead = _onHead.GetValue(piece.Part, part => ModelMeshLoader.PartsOnHead(part));
        var parts = piece.Part.PartNames.Select((p, i) => (p.Id, Head: onHead[i], ByMod: piece.ModTurnsOff(p.Attributes))).Where(p => !p.ByMod).ToList();
        if (parts.All(p => p.Head) || !parts.Any(p => p.Head))
            return;

        using var disabled = Im.Disabled(_fitting || _painting || _loadingItems);
        foreach (var head in (ReadOnlySpan<bool>)[true, false])
        {
            if (!head)
                Im.Line.Same();
            var these = parts.Where(p => p.Head == head).ToList();
            var on = these.Any(p => !piece.IsOff(p.Id));
            if (Im.Checkbox(head ? "Ears" : "Tail", ref on))
            {
                foreach (var part in these)
                    piece.Switch(part.Id, on);
                AfterHiding(preset);
            }
            CtrlHelper.AddHoverText(head
                ? "This tail mod has ears in it. Take the tick away to snip the ears off."
                : "Take the tick away to snip the tail off and keep only the ears.\nThen open another tail mod too: both are stitched into one.");
        }
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ViewerModelPart, bool[]> _onHead = new();

    /// <summary>The button under a piece that says where it lands, and opens the list to change that.</summary>
    private void DrawLandsOn(SculptPiece piece)
    {
        if (StitchWriter.IdOf(piece.Source.GamePath) is not { } own)
            return;

        var onto = _stitchOnto.GetValueOrDefault((piece.Item, piece.Key));
        var text = onto.Id is { Length: > 0 } ? $"Lands on: {onto.Name}" : $"Lands on: its own {ModModels.SlotName(piece.Key).ToLowerInvariant()} ({own})";
        if (NeuroStyle.Button(text, "landson", NeuroStyle.Choice, new Vector2(Im.ContentRegion.Available.X, 0)))
        {
            _ontoPiece = piece;
            _ontoSearch = string.Empty;
            _openOnto = true;
        }
        CtrlHelper.AddHoverText(own[0] is 't' or 'z'
            ? "Which tail or ears the game puts it on: the one your character has picked in the character creator."
            : "Which item of the game it shows up on. Wear that item, glamour or not, to see it.\n"
            + "Handy when two pieces would take the same spot.\nAll colors of that item show this piece. Best is an item that looks a bit alike, such as a top without sleeves for a top without sleeves.");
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
        var found = items.Where(i => search.Length == 0 || i.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || i.Id.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count > 300)
            NeuroStyle.TipNote("There are more: type a part of the name to find it.");
        foreach (var (name, id) in found.Take(300))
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
            var changes = new List<Newtonsoft.Json.Linq.JObject>();
            var targets = new Dictionary<SculptPiece, string>();
            var (joined, failed) = (0, string.Empty);
            var hosts = pieces.ToDictionary(p => p, HostOf);

            // Pieces that hold others go first, so there is something to sew onto.
            foreach (var piece in pieces.OrderBy(p => hosts[p] == null ? 0 : 1))
            {
                var name = $"{piece.Label} of {piece.Item.Name}";
                if (StitchWriter.IdOf(piece.Source.GamePath) is not { } own)
                {
                    problems.Add($"{name} is hair, which can not be stitched yet");
                    continue;
                }

                if (_live.ReadFile(piece.Source.File, piece.Source.GamePath) is not { Length: > 0 } bytes)
                {
                    failed = $"{name} could not be read.";
                    break;
                }

                // A fit saved in its mod is fitted already: only the parts hidden since are taken out.
                var model = ModOptionWriter.IsOurs(piece.Source.File)
                    ? piece.Item.Off.GetValueOrDefault(piece.ShapeKey) is { } off ? ModelMeshLoader.Hide(bytes, off) ?? bytes : bytes
                    : Reshaped(piece, bytes, sources, piece.Item.MatchBones ? bones : null, pbd) ?? bytes;

                // Parts the mod itself hides with these options stay hidden. On another piece the game does not switch any, so what is not seen now goes too.
                var host = hosts[piece];
                var seen = host == null ? null : piece.Part.TriangleParts.ToHashSet();
                var gone = piece.Part.PartNames.Where((p, i) => piece.ModTurnsOff(p.Attributes) || seen?.Contains(i) == false).Select(p => p.Id).ToHashSet();
                model = ModelMeshLoader.Hide(model, gone) ?? model;

                if (host != null)
                {
                    if (!targets.TryGetValue(host, out var onto))
                    {
                        failed = $"{name} could not be sewn onto {host.Label}.";
                        break;
                    }

                    var (from, to) = (ModelMeshLoader.ModelRace(piece.Source.GamePath), ModelMeshLoader.ModelRace(onto));
                    if (from != to)
                    {
                        if (pbd == null)
                        {
                            failed = $"{name} and {host.Label} are made for other races, and the file to change that could not be read.";
                            break;
                        }

                        List<global::Penumbra.GameData.Data.RacialDeformer>? Steps(ushort race)
                            => race == sources.Race ? null : ModelMeshLoader.GetDeformers(pbd, sources.Race, race);
                        model = ModelMeshLoader.ToRace(model, Steps(from), Steps(to), sources.BoneParents);
                    }

                    failed = StitchWriter.Join(piece.Source.GamePath, onto, model, ++joined, true, piece.Files, _live.ReadFile, files, owner, name, problems);
                    if (failed.Length > 0)
                        break;
                    continue;
                }

                var id = _stitchOnto.GetValueOrDefault((piece.Item, piece.Key)).Id ?? own;
                var target = StitchWriter.MoveTo(piece.Source.GamePath, own, id);
                targets[piece] = target;
                // Two tails, or two pairs of ears, become one: such as the ears of one mod and the tail of another.
                if (StitchWriter.NeedsJoin(target, model, files))
                {
                    failed = StitchWriter.Join(piece.Source.GamePath, target, model, ++joined, false, piece.Files, _live.ReadFile, files, owner, name, problems);
                    if (failed.Length > 0)
                        break;
                    continue;
                }

                if (files.ContainsKey(target))
                {
                    failed = $"{owner[target]} and {name} are on the same item. Press Change at one of them, and pick another item with Lands on.";
                    break;
                }

                var told = StitchWriter.Carry(piece.Source.GamePath, target, piece.Changes);
                changes.AddRange(told);
                // Put on another item, tail or ears, the way the item swap of Penumbra does it.
                if (id != own)
                {
                    if (StitchWriter.Move(piece.Source.GamePath, model, id, piece.Files, _live.ReadFile, files, owner, name, problems) == null)
                    {
                        failed = $"{name} could not be put on {id}.";
                        break;
                    }

                    changes.AddRange(StitchWriter.Versions(target, piece.Source.Attributes, _live.ReadFile));
                    changes.AddRange(StitchWriter.Races(target, sources.Race));
                    continue;
                }

                if (piece.Source.Attributes is { } parts && !told.Any(c => (string?)c["Type"] == "Imc"))
                    changes.AddRange(StitchWriter.Versions(target, parts, _live.ReadFile, true));
                StitchWriter.Put(target, model, files, owner, name, problems);
                StitchWriter.AddNeeded(piece.Source.GamePath, piece.Part, piece.Files, _live.ReadFile, files, owner, name, problems);
            }

            // Two pieces of one mod can share a material. Other clashes would give one of them the wrong colors, so then nothing is made.
            if (failed.Length == 0 && problems.FirstOrDefault(p => p.Contains(" both change ", StringComparison.Ordinal)) is { } clash)
                failed = clash;
            if (failed.Length > 0 || files.Count == 0)
            {
                _stitchMessage = failed.Length > 0 ? $"Not stitched, nothing was made. {failed}" : "Nothing to stitch: " + string.Join("; ", problems.Distinct());
                return;
            }

            var title = _stitchName.Trim().Length > 0 ? _stitchName.Trim() : AutoName(pieces);
            var folder = StitchWriter.FreeFolder(sources.ModFolder, title);
            StitchWriter.Write(sources.ModFolder, folder, title, files, pieces.Select(p => p.Item.Name).Where(n => n.Length > 0), changes);
            var answer = _live.AddNewMod(sources, folder, pieces.Select(p => p.Item.Mod));
            var others = problems.Distinct().ToList();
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
