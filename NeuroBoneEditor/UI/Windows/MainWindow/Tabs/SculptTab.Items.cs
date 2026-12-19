using System.Threading.Tasks;
using Dalamud.Interface.Utility;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Features.Posing;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.UI.Windows.Controls;
using Penumbra.GameData.Files;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>The optional part of the Sculpt tab: clothes and hats next to the body, that can be moved, shaped and fitted.</summary>
public sealed partial class SculptTab
{
    private const int MaxFound = 60;

    private sealed record LoadedItems(int Run, List<SculptPiece> Pieces, Dictionary<string, ModModels> Mods, string Message);

    private SculptLive.Sources? _sources;
    private List<SculptPiece> _pieces = new();
    private List<int[]> _pieceIndices = new();
    private int _pieceStart = -1;
    private Dictionary<string, ModModels> _mods = new();
    private volatile LoadedItems? _loadedItems;
    private int _itemRun;
    private bool _loadingItems;
    private string _itemMessage = string.Empty;
    private int _itemsVersion;
    private (SculptMesh?, int, bool, int, int) _followed;

    private SculptPiece? _piece;
    private bool _moving;
    private SculptPlace? _moveStart;
    private readonly List<(SculptItem Item, string Key, SculptPlace? Place)> _moves = new();
    private readonly List<(SculptItem Item, string Key, SculptPlace? Place)> _undoneMoves = new();

    private bool _choosing;
    private string _search = string.Empty;
    private List<(string Folder, string Name)> _modList = new();

    // With a piece picked, the tools either move it as a whole or shape it like the skin.
    private bool _shaping;
    private bool _fitting;

    // Clicking a part in the view hides it.
    private bool _hiding;
    private bool _hidingSeen;
    private (Vector3 Seen, SculptPiece? Piece, int Part) _pointed;
    private volatile List<(SculptPiece Piece, SculptFitResult Result)>? _fitted;

    // Saved into its mod as soon as the fit is done.
    private ClothesPreset? _saveAfterFit;

    // Something new is fitted as soon as it is loaded.
    private ClothesPreset? _fitAfterLoad;

    private bool MovesWhole
        => _piece != null && !_shaping;

    /// <summary>What the brushes work on now.</summary>
    private SculptMesh? Target
        => _piece != null && _shaping ? _piece.Shape : _mesh;

    private List<ClothesPreset> OpenClothes
        => Settings.OpenClothes.Select(_clothes.Find).OfType<ClothesPreset>().ToList();

    private void DrawItems()
    {
        if (!NeuroStyle.Fold(_configuration, "sculpt.clothes", "Clothes and hats", "own save files", NeuroStyle.Clipboard))
            return;

        var half = WideButton(2);
        using (Im.Disabled(_mesh == null || _sources == null || _loading || _painting || _fitting))
        {
            if (NeuroStyle.Button(_choosing ? "Close list" : "Load a mod", "loadmod", NeuroStyle.Clipboard, half))
                ToggleList();
            CtrlHelper.AddHoverText("Pick any mod, also one you do not wear: it is fitted to your body right away. Nothing is saved into the mod until you press the big button. It starts with the options you chose in Penumbra.");
            Im.Line.Same();
            if (NeuroStyle.Button("What I wear", "loadworn", NeuroStyle.Clipboard, half))
                AddItem(string.Empty, "What I wear");
            CtrlHelper.AddHoverText("Shows what your character wears right now.");
        }

        if (_choosing)
        {
            using (Im.Disabled(_fitting || _painting))
                DrawList();
        }

        if (_clothes.Presets.Count > OpenClothes.Count || _clothes.Presets.Count > 1)
            DrawSavedCombo();

        if (_fitting)
            Im.TextWrapped("Fitting..."u8);
        else if (_loadingItems)
            Im.TextWrapped("Loading..."u8);
        else if (_itemMessage.Length > 0)
            Im.TextWrapped($"{_itemMessage}");

        using (Im.Disabled(_painting || _fitting))
        {
            foreach (var preset in OpenClothes)
                DrawItem(preset, preset.Item);
        }
    }

    private void DrawSavedCombo()
    {
        Im.Item.SetNextWidthFull();
        using var combo = Im.Combo.Begin("##savedClothes"u8, $"Saved clothes: {OpenClothes.Count} of {_clothes.Presets.Count} open");
        if (!combo)
            return;

        foreach (var preset in _clothes.Presets.ToList())
        {
            var open = Settings.OpenClothes.Contains(preset.Id);
            if (CtrlHelper.Checkbox($"{preset.Name}###{preset.Id}", ref open) && !_painting && !_fitting)
                Open(preset, open);
        }
    }

    private void Delete(ClothesPreset preset)
    {
        if (!_clothes.Remove(preset))
        {
            _itemMessage = "Could not delete it, see the log.";
            return;
        }

        if (_configuration.UISettings.FoldedSections.Remove($"clothes.{preset.Id}"))
            _configuration.Save();
        Settings.OpenClothes.Remove(preset.Id);
        if (Settings.ShownClothes.Contains(preset.Id))
            _live.ShowClothes(Settings.ShownClothes.Where(c => c != preset.Id));
        _store.SaveSettings();
        LoadItems();
    }

    private void Open(ClothesPreset preset, bool open)
    {
        Settings.OpenClothes.Remove(preset.Id);
        if (open)
            Settings.OpenClothes.Add(preset.Id);
        _store.SaveSettings();
        LoadItems();
    }

    private void ToggleList()
    {
        _choosing = !_choosing;
        if (!_choosing)
            return;

        try
        {
            _modList = _live.Mods().Select(m => (m.Key, m.Value)).OrderBy(m => m.Value, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex)
        {
            _choosing = false;
            _itemMessage = "Could not ask Penumbra for your mods. Is it loaded?";
            _logger.Error($"Listing the mods failed: {ex}");
        }
    }

    private void DrawList()
    {
        Im.Item.SetNextWidthFull();
        Im.Input.Text("##searchmod"u8, ref _search, "Search your mods..."u8, maxLength: 64);
        using var list = Im.Child.Begin("modList"u8, new Vector2(0, 170f * ImGuiHelpers.GlobalScale), true);
        if (!list)
            return;

        var found = _modList.Where(m => m.Name.Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase)).Take(MaxFound + 1).ToList();
        foreach (var (folder, name) in found.Take(MaxFound))
        {
            using var id = Im.Id.Push(folder);
            if (!Im.Selectable($"{name}", false))
                continue;

            _choosing = false;
            AddItem(folder, name);
        }

        if (found.Count > MaxFound)
            NeuroStyle.Note("Type to find more.");
        else if (found.Count == 0)
            NeuroStyle.Note("No mod with this name.");
    }

    private void AddItem(string folder, string name)
    {
        // Something that was saved before is opened again. With Copy there can be more than one for a mod.
        if (_clothes.Presets.FirstOrDefault(c => c.Item.Mod == folder) is { } saved)
        {
            Open(saved, true);
            return;
        }

        var item = new SculptItem { Mod = folder, Name = name };
        if (folder.Length > 0)
            item.Options = PenumbraOptions(item) ?? new();
        var added = _clothes.Add(name, item);
        _fitAfterLoad = folder.Length > 0 ? added : null;
        Open(added, true);
    }

    private Dictionary<string, List<string>>? PenumbraOptions(SculptItem item)
    {
        try
        {
            return _live.ChosenOptions(_sources!.Collection, item.Mod, item.Name);
        }
        catch (Exception ex)
        {
            _logger.Error($"Asking Penumbra for the options of a mod failed: {ex}");
            return null;
        }
    }

    private void DrawItem(ClothesPreset preset, SculptItem item)
    {
        using var id = Im.Id.Push(preset.Id.ToString());
        if (!NeuroStyle.Fold(_configuration, $"clothes.{preset.Id}", preset.Name, string.Empty, NeuroStyle.Choice))
            return;

        // What nearly everyone needs comes first. The rest is folded below it, each with a name that says what is in it.
        var pieces = _pieces.Where(p => p.Item == item).ToList();
        var fittable = pieces.Where(p => p.CanFit).ToList();
        var inMod = item.Mod.Length > 0 && _sources != null;
        var ready = !_loadingItems && _mesh != null;
        var half = WideButton(2);
        var tall = WideButton(1) with { Y = NeuroStyle.TallButton };
        using (Im.Disabled(fittable.Count == 0 || !ready))
        {
            if (NeuroStyle.Button(inMod ? "Fit all + save in mod" : "Fit to my body", "fitmain", NeuroStyle.Selected, tall))
                Fit(fittable, inMod ? preset : null);
        }
        CtrlHelper.AddHoverText(inMod
            ? "Everything in one click: fits all pieces of this mod to your body, with the mod options chosen below, and saves them into the mod as an option that is turned on right away. "
              + "The files of the mod stay as they are. Garters, chains and piercings in the slot of a ring, earring or hat are fitted too. Real rings, hats and hair stay as they are."
            : "Makes what you wear follow your own body. To save it into a mod, use Load a mod instead.");

        if (inMod && Settings.Advanced)
        {
            using (Im.Disabled(fittable.Count == 0 || !ready))
            {
                if (NeuroStyle.Button("Only fit", "fit", NeuroStyle.Choice, half))
                    Fit(fittable);
            }
            CtrlHelper.AddHoverText("Fits it without saving it into the mod yet, so you can still use the brushes on it first.");
            Im.Line.Same();
            using (Im.Disabled(!item.IsChanged || !ready || pieces.Count == 0))
            {
                if (NeuroStyle.Button("Only save", "export", NeuroStyle.Choice, half))
                    AddToMod(preset, pieces);
            }
            CtrlHelper.AddHoverText("Saves it into the mod the way it looks now, such as after using the brushes.");
        }

        var shown = Settings.ShownClothes.Contains(preset.Id);
        if (Settings.Advanced || !inMod || shown)
        {
            using (Im.Disabled(!item.IsChanged && !shown))
            {
                if (CtrlHelper.Checkbox("Try on without saving", ref shown))
                    _live.ShowClothes(shown ? Settings.ShownClothes.Where(c => c != preset.Id).Prepend(preset.Id) : Settings.ShownClothes.Where(c => c != preset.Id));
            }
            CtrlHelper.AddHoverText("Shows your changes on your character for now. Wear the item in the game, with this mod turned on.");
        }

        if (inMod)
            DrawInMod(preset, item);

        if (pieces.Count > 0)
            DrawHiding(preset, item, pieces, inMod);

        if (Settings.Advanced && pieces.Count > 0 && Im.Tree.Header($"Move and shape ({pieces.Count})###pieces"))
        {
            foreach (var piece in pieces)
                DrawPiece(preset, item, piece);
        }

        if (_mods.TryGetValue(item.Mod, out var mod) && mod.Groups.Count > 0 && Im.Tree.Header("Mod options"u8))
            DrawOptions(preset, item, mod);

        if (Settings.Advanced && Im.Tree.Header("Fit settings"u8))
        {
            DrawFitSettings();
            var match = item.MatchBones;
            if (CtrlHelper.Checkbox("Use the bones of my body", ref match))
            {
                item.MatchBones = match;
                Save(preset);
            }
            CtrlHelper.AddHoverText("Every body mod has its own bones and weights, such as YAS and IVCS. With this, fitted clothes move exactly like the skin below them. It follows the body you wear now.");
            using (Im.Disabled(!item.IsChanged))
            {
                if (Im.Button("Undo all changes##original"u8, WideButton(1)))
                {
                    item.Shapes.Clear();
                    item.Places.Clear();
                    item.Fitted.Clear();
                    item.Off.Clear();
                    Save(preset);
                    LoadItems();
                }
            }
            CtrlHelper.AddHoverText("Back to the original shape: takes away everything you changed here, also the fit.");
        }

        if (!Im.Tree.Header("Rename, copy, delete"u8))
            return;

        var name = preset.Name;
        Im.Item.SetNextWidthFull();
        if (Im.Input.Text("##clothesName"u8, ref name, "Name..."u8, maxLength: 64))
            preset.Name = name;
        if (Im.Item.DeactivatedAfterEdit)
            _clothes.Save(preset);
        CtrlHelper.AddHoverText("Type a new name for this save. An option you saved into the mod before keeps its old name.");

        var third = WideButton(3);
        if (Im.Button("Close##close"u8, third))
            Open(preset, false);
        CtrlHelper.AddHoverText("Takes it out of the view. It stays saved, and you find it back under Saved clothes.");
        Im.Line.Same();
        if (Im.Button("Copy##copy"u8, third))
            Open(_clothes.Add($"{preset.Name} copy", item.Copy()), true);
        CtrlHelper.AddHoverText("A second save of the same mod, such as one for another body.");
        Im.Line.Same();
        if (DeleteButton("Delete", $"save{preset.Id}", third))
            Delete(preset);
        CtrlHelper.AddHoverText("Deletes this save, after asking once more. The mod stays as it is, also the options you saved into it.");
    }

    /// <summary>Hiding parts by clicking them, with a list to bring them back.</summary>
    private void DrawHiding(ClothesPreset preset, SculptItem item, List<SculptPiece> pieces, bool inMod)
    {
        _hidingSeen = true;
        if (NeuroStyle.Button(_hiding ? "Click a part to hide it..." : "Hide parts by clicking", "hideparts", _hiding ? NeuroStyle.Selected : NeuroStyle.Choice, WideButton(1)))
            _hiding = !_hiding;
        CtrlHelper.AddHoverText("Turn this on, then click anything on the clothes in the view to hide it. Click this again when you are done. The list below brings parts back."
            + (inMod ? " Use Fit all + save in mod afterwards to keep it in the mod." : string.Empty));

        var off = pieces.Sum(p => p.Parts.Count(n => p.IsOff(n.Id))) + item.Hidden.Count;
        if (!Im.Tree.Header($"Parts{(off > 0 ? $" ({off} hidden)" : string.Empty)}###parts"))
            return;

        using (Im.Disabled(off == 0))
        {
            if (Im.Button("Show all##showall"u8, WideButton(1)))
            {
                foreach (var piece in pieces)
                {
                    foreach (var (part, _, _) in piece.Part.PartNames)
                        piece.Switch(part, true);
                }

                item.Hidden.Clear();

                AfterHiding(preset);
            }
        }

        foreach (var piece in pieces)
        {
            using var id = Im.Id.Push(piece.Key);
            if (pieces.Count > 1)
                NeuroStyle.Note(piece.Label);
            foreach (var (part, name, attributes) in piece.Parts)
            {
                var byMod = piece.ModTurnsOff(attributes);
                var on = !byMod && !piece.IsOff(part);
                using (Im.Disabled(byMod))
                {
                    if (CtrlHelper.Checkbox($"{name}###{part}", ref on))
                    {
                        piece.Switch(part, on);
                        AfterHiding(preset);
                    }
                }

                if (byMod)
                    CtrlHelper.AddHoverText("The options of the mod hide this. Change it under Mod options.");
            }
        }
    }

    private void AfterHiding(ClothesPreset preset)
    {
        _pieceStart = -1;
        _itemsVersion++;
        _pointed = default;
        Save(preset);
    }

    /// <summary>Shows which part is under the mouse, and hides it on a click.</summary>
    private void PointAtPart(Vector3? seen, bool pressed)
    {
        if (seen is not { } place || _fitting || _loadingItems)
            return;

        if (place != _pointed.Seen)
        {
            _pointed = (place, null, -1);
            var best = 0.004f;
            foreach (var piece in _pieces.Where(p => !p.Item.Hidden.Contains(p.Key)))
            {
                if (piece.PartAt(place) is { Part: >= 0 } found && found.Distance < best)
                    (best, _pointed) = (found.Distance, (place, piece, found.Part));
            }
        }

        if (_pointed.Piece is not { } target || ClothesOf(target.Item) is not { } preset)
            return;

        var (part, name, _) = target.Part.PartNames[_pointed.Part];
        if (pressed)
        {
            target.Switch(part, false);
            AfterHiding(preset);
        }
        else
        {
            Im.Tooltip.Set($"Click to hide: {name}");
        }
    }

    private readonly Dictionary<string, (long Until, SculptLive.ModFits Fits)> _modFits = new();
    private (string Id, long Until) _sure;

    /// <summary>A delete button that asks once more. The second click has to come within a few seconds.</summary>
    private bool DeleteButton(string label, string id, Vector2 size)
    {
        var now = Environment.TickCount64;
        var asking = _sure.Id == id && now < _sure.Until;
        if (!Im.Button($"{(asking ? "Sure?" : label)}###{id}", size))
            return false;

        _sure = asking ? (string.Empty, 0) : (id, now + 4000);
        return asking;
    }

    /// <summary>What Penumbra says about the fits in a mod, asked again every second.</summary>
    private SculptLive.ModFits? FitsOf(SculptItem item)
    {
        var now = Environment.TickCount64;
        if (_modFits.TryGetValue(item.Mod, out var known) && now < known.Until)
            return known.Fits;

        try
        {
            var fits = _live.FindFits(_sources!, item);
            _modFits[item.Mod] = (now + 1000, fits);
            return fits;
        }
        catch (Exception ex)
        {
            _logger.Debug($"Asking Penumbra for the fits of {item.Mod} failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>The fits saved in the mod, to turn on, off or delete.</summary>
    private void DrawInMod(ClothesPreset preset, SculptItem item)
    {
        var fits = FitsOf(item);
        if (fits == null || fits.Options.Count == 0)
            return;

        NeuroStyle.Note(fits.Enabled ? "Saved in the mod:" : "Saved in the mod (the mod is off in Penumbra):");
        foreach (var name in fits.Options)
        {
            using var id = Im.Id.Push(name);
            if (DeleteButton("X", $"fit{preset.Id}{name}", new Vector2(60f * ImGuiHelpers.GlobalScale, 0)))
                ChangeMod(item, () => _live.DeleteFromMod(_sources!, item, name));
            CtrlHelper.AddHoverText("Deletes this option and its models from the mod, after asking once more. Your save here and the rest of the mod stay.");
            Im.Line.Same();
            var on = fits.On == name;
            if (CtrlHelper.Checkbox($"{name}###on", ref on))
                ChangeMod(item, () => _live.TurnOn(_sources!, item, on ? name : ModOptionWriter.Off));
            CtrlHelper.AddHoverText($"{name}\nTurns this option on or off in Penumbra. One can be on at a time. Off is the mod as it came.");
        }
    }

    private void ChangeMod(SculptItem item, Func<string> change)
    {
        try
        {
            _itemMessage = change();
        }
        catch (Exception ex)
        {
            _itemMessage = "That did not work, see the log.";
            _logger.Error($"Changing the fits in {item.Mod} failed: {ex}");
        }

        _modFits.Remove(item.Mod);
    }

    private void DrawPiece(ClothesPreset preset, SculptItem item, SculptPiece piece)
    {
        var shown = !item.Hidden.Contains(piece.Key);
        if (CtrlHelper.Checkbox($"##show{piece.Key}", ref shown))
        {
            if (!item.Hidden.Remove(piece.Key))
                item.Hidden.Add(piece.Key);
            _itemsVersion++;
            _clothes.Save(preset);
        }

        CtrlHelper.AddHoverText("Show or hide it here in the view.");
        Im.Line.Same();
        var fitted = item.Fitted.Contains(piece.Key) ? ", fitted" : string.Empty;
        if (NeuroStyle.Button(piece.Label + fitted, $"piece{piece.Key}", piece == _piece ? NeuroStyle.Selected : NeuroStyle.Choice, WideButton(1)))
        {
            Pick(piece == _piece ? null : piece);
            _shaping = _piece != null && !UsesGizmo;
        }

        CtrlHelper.AddHoverText("Click to work on this piece. Click again to go back to the skin.");
        if (piece != _piece)
            return;

        var half = WideButton(2);
        if (NeuroStyle.Button("Move whole", $"whole{piece.Key}", _shaping ? NeuroStyle.Choice : NeuroStyle.Selected, half))
        {
            (_shaping, _spot) = (false, -1);
            if (!UsesGizmo)
                _tool = SculptTool.Move;
        }
        CtrlHelper.AddHoverText("Move, turn or scale all of it with the gizmo in the corner of the view.");
        Im.Line.Same();
        if (NeuroStyle.Button("Shape it", $"shape{piece.Key}", _shaping ? NeuroStyle.Selected : NeuroStyle.Choice, half))
            (_shaping, _spot) = (true, -1);
        CtrlHelper.AddHoverText("Use the brushes on this piece, the same way as on the skin.");

        using (Im.Disabled(!item.Places.ContainsKey(piece.Key)))
        {
            if (Im.Button("Put back##putback"u8, WideButton(1)))
            {
                Remember(item, piece.Key, item.Places.GetValueOrDefault(piece.Key));
                item.Places.Remove(piece.Key);
                _itemsVersion++;
                Save(preset);
            }
        }
        CtrlHelper.AddHoverText("Back to the place where the mod has it. Its shape stays.");
    }

    private void Pick(SculptPiece? piece)
        => (_piece, _spot, _shaping) = (piece, -1, false);

    private void DrawFitSettings()
    {
        Settings.FitGap = DrawSlider("Gap", "##fitgap", Settings.FitGap, $"{Settings.FitGap:F1} mm", 0.5f, 10f, "How far above your skin the clothes lie. More helps if skin still pokes through while moving.");
        Settings.FitSnug = DrawSlider("Snug", "##fitsnug", Settings.FitSnug, $"{Settings.FitSnug:F0} of 100", 0f, 100f, "How much loose clothes are pulled in. 0 only moves them where your body is in the way.");
    }

    /// <summary>Fits pieces to the body in the view, starting from the shape they have now.</summary>
    /// <param name="save">Save these clothes into their mod afterwards.</param>
    private void Fit(List<SculptPiece> pieces, ClothesPreset? save = null)
    {
        _fitting = true;
        _saveAfterFit = save;
        _itemMessage = string.Empty;

        // Clothes that follow the sculpt do so on top of the fit, so they are fitted to the body without it.
        // Jewelry does not follow it, so that is fitted to the sculpted body.
        var (body, follow, gap, snug) = (_mesh!, Settings.ClothesFollow, Settings.FitGap * 0.001f, Settings.FitSnug * 0.01f);
        Task.Run(() =>
        {
            var results = new List<(SculptPiece, SculptFitResult)>();
            try
            {
                foreach (var group in pieces.GroupBy(p => !(follow && p.FollowsSkin && body.IsChanged)))
                {
                    var fit = new SculptFit(body, group.Key);
                    if (!fit.IsEmpty)
                        results.AddRange(group.Select(p => (p, fit.Fit(p, gap, snug))));
                }
            }
            catch (Exception ex)
            {
                results.Clear();
                _logger.Error($"Fitting clothes failed: {ex}");
            }

            _fitted = results;
        });
    }

    private void TakeFit(List<(SculptPiece Piece, SculptFitResult Result)> results)
    {
        _fitting = false;
        var save = _saveAfterFit;
        _saveAfterFit = null;
        var failed = results.Count == 0;
        results = results.Where(r => _pieces.Contains(r.Piece)).ToList();
        if (results.Count == 0)
        {
            _itemMessage = failed ? "Fitting failed, see the log." : "The clothes were loaded again while fitting. Please click it once more.";
            return;
        }

        var (before, after) = (0, 0);
        foreach (var (piece, result) in results)
        {
            piece.Shape.Apply(result.Offsets);
            piece.Item.Fitted.Add(piece.Key);
            StoreShape(piece);
            (before, after) = (before + result.InsideBefore, after + result.InsideAfter);
        }

        foreach (var preset in OpenClothes.Where(c => results.Any(r => r.Piece.Item == c.Item)))
            Save(preset);
        _itemsVersion++;
        _itemMessage = before == 0 ? "Fitted. Nothing was inside your body." : $"Fitted. Spots inside your body: {before} before, {after} now.";
        if (save == null || !OpenClothes.Contains(save))
            return;

        AddToMod(save, _pieces.Where(p => p.Item == save.Item).ToList(), _itemMessage + " ");
    }

    private static void StoreShape(SculptPiece piece)
    {
        var points = piece.Shape.ToPoints();
        if (points.Count > 0)
        {
            piece.Item.Shapes[piece.ShapeKey] = SculptField.Pack(points);
            return;
        }

        piece.Item.Shapes.Remove(piece.ShapeKey);
    }

    private void AddToMod(ClothesPreset preset, List<SculptPiece> pieces, string before = "")
    {
        try
        {
            var sources = _sources!;
            var item = preset.Item;
            var bones = item.MatchBones && item.Fitted.Count > 0 ? new SculptFit(_live.LoadBody(sources), false) : null;
            PbdFile? pbd = null;
            if (sources.Race != 0 && _live.ReadFile(sources.Deformer, ModelMeshLoader.RacialDeformerPath) is { Length: > 0 } deformer)
                pbd = new PbdFile(deformer);

            var models = new Dictionary<string, byte[]>();
            foreach (var piece in pieces.Where(p => item.Changes(p.Key)))
            {
                if (ModOptionWriter.IsOurs(piece.Source.File) || _live.ReadFile(piece.Source.File, piece.Source.GamePath) is not { Length: > 0 } bytes)
                    continue;

                var hidden = item.Off.GetValueOrDefault(piece.ShapeKey) is { } off ? ModelMeshLoader.Hide(bytes, off) : null;
                var race = ModelMeshLoader.ModelRace(piece.Source.GamePath);
                var steps = race == sources.Race || race == 0 || sources.Race == 0 || pbd == null ? null : ModelMeshLoader.GetDeformers(pbd, sources.Race, race);
                var shape = item.Shapes.GetValueOrDefault(piece.ShapeKey) is { } saved ? new SculptField(SculptField.Unpack(saved), SculptGroup.Body) : null;
                if ((ModelMeshLoader.Reshape(hidden ?? bytes, null, steps, sources.BoneParents, true, item.Places.GetValueOrDefault(piece.Key), shape,
                        shape != null && item.Fitted.Contains(piece.Key) ? bones : null) ?? hidden) is { } changed)
                    models[piece.Source.GamePath] = changed;
            }

            if (models.Count == 0)
            {
                _itemMessage = "There is nothing to save into the mod: your changes are for another size or option of it. Press Only fit and then Only save for this one.";
                return;
            }

            _itemMessage = before + _live.AddToMod(sources, preset, models);
            _modFits.Remove(item.Mod);
            _mods.Remove(item.Mod);
            LoadItems(true);
        }
        catch (Exception ex)
        {
            _itemMessage = "Saving into the mod failed, see the log. If the option is in the mod already, press Reload Mod in Penumbra.";
            _logger.Error($"Adding an option to {preset.Item.Mod} failed: {ex}");
        }
    }

    private void DrawOptions(ClothesPreset preset, SculptItem item, ModModels mod)
    {
        if (Im.Button("Same as in Penumbra##sync"u8, WideButton(1)))
        {
            item.Options = PenumbraOptions(item) ?? new();
            Save(preset);
            LoadItems();
        }
        CtrlHelper.AddHoverText("Options changed here are only for this view. Penumbra keeps its own.");

        var defaults = mod.Defaults();
        for (var g = 0; g < mod.Groups.Count; g++)
        {
            using var id = Im.Id.Push($"group{g}");
            var group = mod.Groups[g];
            var chosen = item.Options.GetValueOrDefault(group.Name) ?? defaults.GetValueOrDefault(group.Name) ?? [];
            List<string>? changed = null;
            Im.TextWrapped($"{group.Name}");
            if (group.OnlyOne)
            {
                Im.Item.SetNextWidthFull();
                using var combo = Im.Combo.Begin("##option"u8, $"{chosen.FirstOrDefault() ?? "(none)"}");
                if (!combo)
                    continue;

                for (var o = 0; o < group.Options.Length; o++)
                {
                    using var own = Im.Id.Push($"o{o}");
                    if (Im.Selectable($"{group.Options[o]}", chosen.Contains(group.Options[o])))
                        changed = [group.Options[o]];
                }
            }
            else
            {
                for (var o = 0; o < group.Options.Length; o++)
                {
                    var name = group.Options[o];
                    var on = chosen.Contains(name);
                    if (CtrlHelper.Checkbox($"{name}###o{o}", ref on))
                        changed = on ? [.. chosen, name] : chosen.Where(c => c != name).ToList();
                }
            }

            if (changed == null)
                continue;

            item.Options[group.Name] = changed;
            Save(preset);
            LoadItems();
        }
    }

    /// <summary>Loads all open clothes again.</summary>
    private void LoadItems(bool keepMessage = false)
    {
        var run = ++_itemRun;
        var message = keepMessage ? _itemMessage : string.Empty;
        var items = OpenClothes.Select(c => (c.Item, Copy: c.Item.Copy())).ToList();
        if (items.Count == 0 || _sources is not { } sources)
        {
            _loadingItems = false;
            TakeItems(new LoadedItems(run, [], new(), string.Empty));
            return;
        }

        _loadingItems = true;
        var known = _mods;
        Task.Run(() =>
        {
            var pieces = new List<SculptPiece>();
            var mods = new Dictionary<string, ModModels>();
            var problems = new List<string>();
            try
            {
                PbdFile? pbd = null;
                if (sources.Race != 0 && _live.ReadFile(sources.Deformer, ModelMeshLoader.RacialDeformerPath) is { Length: > 0 } bytes)
                    pbd = new PbdFile(bytes);

                var body = sources.Body.Select(b => b.GamePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var (item, copy) in items)
                {
                    try
                    {
                        List<ModModels.Model> models;
                        if (item.Mod.Length == 0)
                        {
                            models = sources.Worn.Where(w => ModModels.IsItem(w.GamePath) && !body.Contains(w.GamePath))
                                .Select(w => new ModModels.Model(w.GamePath, w.Resolved, null)).ToList();
                        }
                        else
                        {
                            var mod = known.GetValueOrDefault(item.Mod) ?? new ModModels(Path.Combine(sources.ModFolder, item.Mod));
                            mods[item.Mod] = mod;
                            var options = mod.Defaults();
                            foreach (var (group, chosen) in copy.Options)
                                options[group] = chosen;
                            models = mod.Find(options);
                        }

                        if (models.Count == 0)
                            problems.Add(item.Mod.Length == 0 ? "you wear nothing" : $"{item.Name} has no clothes, hats, jewelry or hair with these options");
                        pieces.AddRange(ModelMeshLoader.LoadItem(item, copy.Shapes, models, pbd, sources.Race, sources.BoneParents, m => _live.ReadFile(m.File, m.GamePath), problems, mods.GetValueOrDefault(item.Mod) is { } from ? from.WithSkin : null));
                    }
                    catch (Exception ex)
                    {
                        problems.Add($"{item.Name} could not be loaded");
                        _logger.Error($"Loading the mod {item.Mod} in the sculpt view failed: {ex}");
                    }
                }
            }
            catch (Exception ex)
            {
                problems.Add("loading failed, see the log");
                _logger.Error($"Loading clothes in the sculpt view failed: {ex}");
            }

            _loadedItems = new LoadedItems(run, pieces, mods, problems.Count == 0 ? message : $"Note: {string.Join(", ", problems.Take(3))}.");
        });
    }

    private void TakeItems(LoadedItems loaded)
    {
        // The same piece stays picked when only an option changed.
        var (item, key) = (_piece?.Item, _piece?.Key);
        (_pieces, _mods, _itemMessage) = (loaded.Pieces, loaded.Mods, loaded.Message);
        _piece = _pieces.FirstOrDefault(p => p.Item == item && p.Key == key);
        _spot = -1;
        _pointed = default;
        _shaping &= _piece != null;
        _pieceStart = -1;
        _itemsVersion++;
        var open = OpenClothes.Select(c => c.Item).ToHashSet();
        _moves.RemoveAll(m => !open.Contains(m.Item));
        _undoneMoves.RemoveAll(m => !open.Contains(m.Item));
        RepairShapes();
    }

    /// <summary>Version 0.1.1.7 saved wrong directions for thin fabric, which gave black marks. Storing a shape again makes them right.</summary>
    private void RepairShapes()
    {
        foreach (var preset in OpenClothes)
        {
            var repaired = false;
            foreach (var piece in _pieces.Where(p => p.Item == preset.Item && p.Shape.IsChanged))
            {
                var old = piece.Item.Shapes.GetValueOrDefault(piece.ShapeKey);
                if (old == null)
                    continue;

                StoreShape(piece);
                repaired |= old != piece.Item.Shapes.GetValueOrDefault(piece.ShapeKey);
            }

            if (repaired)
                _clothes.Save(preset);
        }
    }

    /// <summary>Takes over what was loaded, and lays clothes on the sculpted skin.</summary>
    private void UpdateItems(SculptMesh mesh)
    {
        if (_loadedItems is { } loaded && !_moving && !_painting)
        {
            _loadedItems = null;
            if (loaded.Run == _itemRun)
            {
                _loadingItems = false;
                TakeItems(loaded);
            }
        }

        if (_fitAfterLoad is { } fresh && !_loadingItems && !_fitting && !_loading)
        {
            _fitAfterLoad = null;
            if (_mesh != null && _pieces.Where(p => p.Item == fresh.Item && p.CanFit).ToList() is { Count: > 0 } ready)
                Fit(ready);
        }

        if (_fitted is { } fitted && !_moving && !_painting)
        {
            _fitted = null;
            TakeFit(fitted);
        }

        if (_pieces.Count == 0)
            return;

        // While painting, only the piece itself changes. The rest waits for the end of the stroke.
        if (_painting)
        {
            if (_shaping)
                _piece?.Update();
            return;
        }

        var shapes = _pieces.Sum(p => p.Shape.Version);
        var state = (mesh, mesh.Version, Settings.ClothesFollow, _pieceStart < 0 ? -1 : _itemRun, shapes);
        if (state != _followed)
        {
            _followed = (mesh, mesh.Version, Settings.ClothesFollow, _itemRun, shapes);
            var skin = Settings.ClothesFollow && mesh.IsChanged ? new SculptField(mesh.ToPoints(), SculptGroup.Body) : null;
            foreach (var piece in _pieces)
                piece.Follow(skin);
            _itemsVersion++;
        }

        foreach (var piece in _pieces)
            piece.Update();
    }

    /// <summary>Adds the clothes to the picture, behind the spots of the body in the same lists.</summary>
    private void DrawPieces(int start, Matrix4x4 view, Vector3 toViewer)
    {
        if (_pieces.Count == 0)
            return;

        if (_pieceStart != start)
        {
            _pieceStart = start;
            _pieceIndices = new List<int[]>();
            var first = start;
            foreach (var piece in _pieces)
            {
                var offset = first;
                _pieceIndices.Add(piece.Shown.Select(i => i + offset).ToArray());
                first += piece.Places.Length;
            }
        }

        var at = start;
        for (var i = 0; i < _pieces.Count; i++)
        {
            var (piece, from) = (_pieces[i], at);
            at += piece.Places.Length;
            if (piece.Item.Hidden.Contains(piece.Key))
                continue;

            var shaping = piece == _piece && _shaping;
            var color = piece == _piece && !shaping ? new Vector3(1f, 0.6f, 0.8f) : new Vector3(0.95f, 0.82f, 0.6f);
            Parallel.For(0, (piece.Places.Length + 4095) / 4096, block =>
            {
                for (var v = block * 4096; v < Math.Min(piece.Places.Length, (block + 1) * 4096); v++)
                {
                    _corners[from + v] = Vector3.Transform(piece.Places[v], view);
                    var own = shaping ? Vector3.Lerp(color, new Vector3(1f, 0.45f, 0.75f), MathF.Max(_glow[piece.Spots[v]], _glowMirror[piece.Spots[v]]) * 0.8f) : color;
                    _colors[from + v] = own * (60f + 165f * MathF.Abs(Vector3.Dot(piece.Normals[v], toViewer)));
                }
            });
            _drawn.Add((_corners, _pieceIndices[i]));
        }
    }

    private void StartMove(SculptPiece piece)
    {
        _moving = true;
        _moveStart = piece.Item.Places.GetValueOrDefault(piece.Key);
    }

    private void MovePiece(SculptPiece piece, Vector2 delta)
    {
        var place = piece.Place;
        var to = _gizmo.Drag(new BonePose(place.Move, place.Turn, place.Scale), delta, _scale);
        var move = to.Position.Length() > 2f ? Vector3.Normalize(to.Position) * 2f : to.Position;
        piece.Item.Places[piece.Key] = place with { Move = move, Turn = to.Rotation, Scale = to.Scale };
        _itemsVersion++;
    }

    private void FinishMove()
    {
        if (!_moving)
            return;

        _moving = false;
        _gizmo.Release();
        if (_piece == null || ClothesOf(_piece.Item) is not { } preset || _piece.Item.Places.GetValueOrDefault(_piece.Key) == _moveStart)
            return;

        Remember(_piece.Item, _piece.Key, _moveStart);
        Save(preset);
    }

    private void Remember(SculptItem item, string key, SculptPlace? before)
    {
        _moves.Add((item, key, before));
        _undoneMoves.Clear();
    }

    private void StepMove(List<(SculptItem Item, string Key, SculptPlace? Place)> from, List<(SculptItem Item, string Key, SculptPlace? Place)> to)
    {
        if (from.Count == 0)
            return;

        var (item, key, place) = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add((item, key, item.Places.GetValueOrDefault(key)));
        if (place == null)
            item.Places.Remove(key);
        else
            item.Places[key] = place;
        _itemsVersion++;
        if (ClothesOf(item) is { } preset)
            Save(preset);
    }

    private ClothesPreset? ClothesOf(SculptItem item)
        => _clothes.Presets.FirstOrDefault(c => c.Item == item);

    private void Save(ClothesPreset preset)
    {
        if (!_clothes.Save(preset))
            _itemMessage = "Saving the clothes failed, see the log.";
        if (Settings.UpdateAfterStroke && Settings.ShownClothes.Contains(preset.Id))
            _live.Refresh();
    }
}
