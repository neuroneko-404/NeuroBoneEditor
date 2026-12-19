using System.Threading.Tasks;
using Dalamud.Interface.Utility;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Features.Posing;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.UI.Windows.Controls;
using Penumbra.GameData.Files;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>The optional part of the Sculpt tab: clothes and hats next to the body, that can be moved as a whole.</summary>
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
    private (SculptMesh?, int, bool, int) _followed;

    private SculptPiece? _piece;
    private bool _moving;
    private SculptPlace? _moveStart;
    private readonly List<(SculptItem Item, string Key, SculptPlace? Place)> _moves = new();
    private readonly List<(SculptItem Item, string Key, SculptPlace? Place)> _undoneMoves = new();

    private bool _choosing;
    private string _search = string.Empty;
    private List<(string Folder, string Name)> _modList = new();

    private void DrawItems()
    {
        NeuroStyle.Section("Clothes and hats", "optional", NeuroStyle.Clipboard);
        var half = WideButton(2);
        using (Im.Disabled(_mesh == null || _sources == null || _loading || _painting))
        {
            if (NeuroStyle.Button(_choosing ? "Close list" : "Load a mod", "loadmod", NeuroStyle.Clipboard, half))
                ToggleList();
            CtrlHelper.AddHoverText("Shows the clothes, hats, jewelry or hair of any mod on your body, also if you do not wear it. It starts with the options you chose in Penumbra.");
            Im.Line.Same();
            if (NeuroStyle.Button("What I wear", "loadworn", NeuroStyle.Clipboard, half))
                AddItem(string.Empty, "What I wear");
            CtrlHelper.AddHoverText("Shows what your character wears right now.");
        }

        if (_choosing)
            DrawList();

        if (_store.Selected is { } preset)
        {
            foreach (var item in preset.Items.ToList())
                DrawItem(preset, item);
        }

        if (_loadingItems)
            Im.TextWrapped("Loading..."u8);
        else if (_itemMessage.Length > 0)
            Im.TextWrapped($"{_itemMessage}");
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
        var preset = OwnPreset();
        if (preset.Items.Any(i => i.Mod == folder))
        {
            _itemMessage = folder.Length == 0 ? string.Empty : "This mod is already loaded.";
            LoadItems();
            return;
        }

        var item = new SculptItem { Mod = folder, Name = name };
        if (folder.Length > 0)
            item.Options = PenumbraOptions(item) ?? new();
        preset.Items.Add(item);
        Save(preset);
        LoadItems();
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

    private void DrawItem(SculptPreset preset, SculptItem item)
    {
        using var id = Im.Id.Push($"item{item.Mod}");
        Im.Line.Spacing();
        Im.TextWrapped($"{item.Name}");
        foreach (var piece in _pieces.Where(p => p.Item == item))
        {
            var shown = !item.Hidden.Contains(piece.Key);
            if (CtrlHelper.Checkbox($"##show{piece.Key}", ref shown))
            {
                if (!item.Hidden.Remove(piece.Key))
                    item.Hidden.Add(piece.Key);
                _itemsVersion++;
                Save(preset);
            }

            CtrlHelper.AddHoverText("Show or hide it here in the view.");
            Im.Line.Same();
            if (NeuroStyle.Button(piece.Label, $"piece{piece.Key}", piece == _piece ? NeuroStyle.Selected : NeuroStyle.Choice, WideButton(1)))
            {
                _piece = piece == _piece ? null : piece;
                if (_piece != null && !UsesGizmo)
                    _tool = SculptTool.Move;
            }

            CtrlHelper.AddHoverText("Click to move, turn or scale this with the gizmo in the corner of the view. Click again to go back to the skin.");
            if (piece != _piece)
                continue;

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
            CtrlHelper.AddHoverText("Back to where the mod has it.");
            NeuroStyle.Note(item.Mod.Length == 0 ? "Moves with \"Show on my character\"." : "To see it in the game, wear it\nwith this mod turned on.");
        }

        if (_mods.TryGetValue(item.Mod, out var mod) && mod.Groups.Count > 0 && Im.Tree.Header("Options"u8))
            DrawOptions(preset, item, mod);

        if (Im.Button("Remove##remove"u8, WideButton(1)))
        {
            preset.Items.Remove(item);
            Save(preset);
            LoadItems();
        }
        CtrlHelper.AddHoverText("Takes it out of this sculpt. The mod itself stays.");
    }

    private void DrawOptions(SculptPreset preset, SculptItem item, ModModels mod)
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

    /// <summary>Loads all clothes of the open preset again.</summary>
    private void LoadItems()
    {
        var run = ++_itemRun;
        var items = _store.Selected?.Items.Select(i => (Item: i, Copy: i.Copy())).ToList() ?? [];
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
                        pieces.AddRange(ModelMeshLoader.LoadItem(item, models, pbd, sources.Race, sources.BoneParents, m => _live.ReadFile(m.File, m.GamePath), problems));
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

            _loadedItems = new LoadedItems(run, pieces, mods, problems.Count == 0 ? string.Empty : $"Note: {string.Join(", ", problems.Take(3))}.");
        });
    }

    private void TakeItems(LoadedItems loaded)
    {
        // The same piece stays picked when only an option changed.
        var (item, key) = (_piece?.Item, _piece?.Key);
        (_pieces, _mods, _itemMessage) = (loaded.Pieces, loaded.Mods, loaded.Message);
        _piece = _pieces.FirstOrDefault(p => p.Item == item && p.Key == key);
        _pieceStart = -1;
        _itemsVersion++;
        _moves.RemoveAll(m => _store.Selected?.Items.Contains(m.Item) != true);
        _undoneMoves.RemoveAll(m => _store.Selected?.Items.Contains(m.Item) != true);
    }

    /// <summary>Takes over what was loaded, and lays clothes on the sculpted skin.</summary>
    private void UpdateItems(SculptMesh mesh)
    {
        if (_loadedItems is { } loaded && !_moving)
        {
            _loadedItems = null;
            if (loaded.Run == _itemRun)
            {
                _loadingItems = false;
                TakeItems(loaded);
            }
        }

        if (_pieces.Count == 0 || _painting)
            return;

        var state = (mesh, mesh.Version, Settings.ClothesFollow, _pieceStart < 0 ? -1 : _itemRun);
        if (state != _followed)
        {
            _followed = (mesh, mesh.Version, Settings.ClothesFollow, _itemRun);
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
                _pieceIndices.Add(piece.Part.Indices.Select(i => i + offset).ToArray());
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

            var color = piece == _piece ? new Vector3(1f, 0.6f, 0.8f) : new Vector3(0.95f, 0.82f, 0.6f);
            Parallel.For(0, (piece.Places.Length + 4095) / 4096, block =>
            {
                for (var v = block * 4096; v < Math.Min(piece.Places.Length, (block + 1) * 4096); v++)
                {
                    _corners[from + v] = Vector3.Transform(piece.Places[v], view);
                    _colors[from + v] = color * (60f + 165f * MathF.Abs(Vector3.Dot(piece.Normals[v], toViewer)));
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
        if (_piece == null || _store.Selected is not { } preset || _piece.Item.Places.GetValueOrDefault(_piece.Key) == _moveStart)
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
        if (from.Count == 0 || _store.Selected is not { } preset)
            return;

        var (item, key, place) = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add((item, key, item.Places.GetValueOrDefault(key)));
        if (place == null)
            item.Places.Remove(key);
        else
            item.Places[key] = place;
        _itemsVersion++;
        Save(preset);
    }
}
