using NeuroBoneEditor.Configuration.Data;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Features.Posing;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>Shape the skin of the character with brushes. Presets and brushes on the left, the model on the right.</summary>
public sealed partial class SculptTab : ITab<MainTabType>, IDisposable
{
    private static readonly (SculptTool Tool, string Name, string Help)[] Tools =
    [
        (SculptTool.Move, "Move", "Click a spot on the skin, then drag the arrows in the corner to move it."),
        (SculptTool.Rotate, "Rotate", "Click a spot on the skin, then drag the rings in the corner to turn it."),
        (SculptTool.Scale, "Scale", "Click a spot on the skin, then drag in the corner to make it bigger or smaller. The middle does all directions at once."),
        (SculptTool.Grab, "Grab", "Take hold of the skin and drag it where you want it. The skin around it follows softly.\nScroll while you drag to take more or less along.\nBlender calls this proportional editing."),
        (SculptTool.PullOut, "Pull out", "Hold the mouse on the skin to pull it outwards."),
        (SculptTool.PushIn, "Push in", "Hold the mouse on the skin to push it inwards."),
        (SculptTool.Smooth, "Smooth", "Softens bumps and edges. Small details of the body get softer too."),
        (SculptTool.Relax, "Relax", "Evens out skin that your sculpt stretched, without changing the shape much. Does nothing on untouched skin."),
        (SculptTool.Bridge, "Bridge", "Fills dips, so the skin goes straight across them. What sticks out stays as it is."),
        (SculptTool.Restore, "Restore", "Paints the original shape back."),
        (SculptTool.Shrinkwrap, "Shrinkwrap", "Only for clothes: lays what you brush snugly onto the skin below, at the gap from Fit settings.\nGreat for tights and stockings. Skin never pokes through where you brushed.")
    ];

    private static readonly (SculptGroup Group, string Name)[] PartNames =
        [(SculptGroup.Body, "Body"), (SculptGroup.Face, "Face"), (SculptGroup.Ear, "Ears"), (SculptGroup.Tail, "Tail"), (SculptGroup.Hair, "Hair")];

    private readonly PluginConfiguration _configuration;
    private readonly SculptPresetStore _store;
    private readonly ClothesStore _clothes;
    private readonly NeuroPresetStore _links;
    private readonly SculptLive _live;
    private readonly ITextureProvider _textures;
    private readonly Logger _logger;
    private readonly MeshRasterizer _rasterizer = new();

    private SculptMesh? _mesh;
    private volatile Tuple<SculptMesh?, string>? _loaded;
    private bool _loading;
    private long _nextTry;
    private string _message = string.Empty;
    private Guid _openPreset;

    private SculptTool _tool = SculptTool.PullOut;
    private SculptGroup _shown = SculptGroup.All & ~SculptGroup.Hair;

    // The last fit mark of each shape, to give it back when brush work is undone back to that fit.
    private readonly Dictionary<(SculptItem, string), string> _fitMarksBefore = new();

    // Whether Hair was ticked in Sculpt, so it is the same again when coming back from NeuroFit, which always shows hair.
    private bool _sculptHair;

    /// <summary>In Sculpt, hair waits until it is ticked, or a brush on the neck or chest would move long hair too. NeuroFit shows it, as in the game.</summary>
    private SculptGroup ShownAtStart
        => _fitPage ? SculptGroup.All : SculptGroup.All & ~SculptGroup.Hair;

    /// <summary>What the mouse points at in a list, to light up in the view: a piece of clothing with one of its parts or -1 for all, or a part of the body.</summary>
    private (SculptPiece? Piece, int Part, SculptGroup Body) _lit;
    /// <summary>Pieces of the head and tail that are hidden in the view, by name so they stay hidden when the body is loaded again.</summary>
    private readonly HashSet<(SculptGroup, string)> _hiddenBits = [];
    private int _litBit = -1;
    private static readonly Vector3 LitColor = new(0.95f, 0.60f, 0.80f);
    private const float Dimmed = 0.55f;
    private bool _showChanges = true;

    private float _yaw;
    private float _pitch = 0.1f;
    private float _scale = 400f;
    private Vector3 _center;
    private Vector2 _pan;
    private bool _frame = true;
    private Vector2 _lastMouse;
    private bool _turning;
    private bool _painting;
    private Vector3 _lastHit;
    private Vector3 _grabMove;

    // Move, Rotate and Scale work on a spot that stays picked.
    private readonly PoseGizmo _gizmo = new();
    private int _spot = -1;
    private Vector3 _turned;
    private Vector3 _grown;

    private bool UsesGizmo
        => _tool is SculptTool.Move or SculptTool.Rotate or SculptTool.Scale;

    private Vector3[] _corners = [];
    private Vector3[] _colors = [];
    private float[] _glow = [];
    private float[] _glowMirror = [];
    private readonly List<(Vector3[], int[])> _drawn = new();

    // Lashes, eyes and fur are drawn with their textures. For each model which triangles those are, and all others.
    private readonly List<ViewerModelPart?> _looks = new();
    private (SculptMesh?, int) _splitFor;
    private (int[] Own, int[] Joined)[] _split = [];
    private IDalamudTextureWrap? _image;
    private int _imageKey;
    private Matrix4x4 _imageView;

    /// <summary>How many pixels the picture has for each one on the screen. Fewer during a stroke, so the skin keeps up with the mouse.</summary>
    private float _imageDetail = 1f;
    private const float StrokeDetail = 0.6f;
    private bool _drawFailed;

    public SculptTab(PluginConfiguration configuration, SculptPresetStore store, ClothesStore clothes, SculptLive live, NeuroPresetStore links, ITextureProvider textures, Logger logger)
    {
        _links = links;
        _configuration = configuration;
        _store = store;
        _clothes = clothes;
        _live = live;
        _textures = textures;
        _logger = logger;
    }

    public ReadOnlySpan<byte> Label
        => "NeuroSculpt"u8;

    public MainTabType Identifier
        => MainTabType.Sculpt;

    private SculptSettings Settings
        => _store.Settings;

    public void Dispose()
    {
        FinishStroke();
        _image?.Dispose();
    }

    // The same view serves two tabs: Sculpt for the body and NeuroFit for clothes. Clothes only show in NeuroFit.
    private bool _fitPage;

    public void DrawContent()
        => DrawPage(false, null);

    /// <summary>The NeuroFit tab: the same view, with clothes, and its own panel on the left.</summary>
    /// <param name="top">Drawn at the top of the panel, such as the list of saved refits.</param>
    public void DrawFitPage(Action top)
        => DrawPage(true, top);

    /// <param name="top">Only for NeuroFit. NeuroStitch has clothes too, but a panel of its own.</param>
    private void DrawPage(bool fit, Action? top)
    {
        var stitch = fit && top == null;
        if (_stitchPage != stitch && !_moving && !_painting && !_fitting)
        {
            _stitchPage = stitch;
            Pick(null);
            // The hair you wear is only a piece in NeuroStitch.
            if (_mesh != null && OpenClothes.Any(c => c.Item.Mod.Length == 0))
                LoadItems(true);
        }

        if (_fitPage != fit && !_moving && !_painting && !_fitting)
        {
            _fitPage = fit;
            _hiding = false;
            if (fit)
                _sculptHair = (_shown & SculptGroup.Hair) != 0;
            _shown = fit || _sculptHair ? _shown | SculptGroup.Hair : _shown & ~SculptGroup.Hair;
            // Clothes can have changed in the game meanwhile.
            if (fit && _mesh != null && OpenClothes.Count > 0)
                LoadItems(true);
            // Clothes can not be shaped in the NeuroSculpt tab, so back to the skin there.
            if (!fit && _piece != null)
                Pick(null);
        }

        if (!Settings.WarningAccepted)
        {
            DrawWarning();
            return;
        }

        if (_loaded is { } loaded)
        {
            _loaded = null;
            _loading = false;
            _message = loaded.Item2;
            if (loaded.Item1 != null)
            {
                _mesh = loaded.Item1;
                _mesh.Hide(_hiddenBits);
                _spot = -1;
                _frame |= !_keepView;
                _drawFailed = false;
                // The bones and the head of the character can be others now.
                _still = null;
                _otherBodies.Clear();
                _otherHidden.Clear();
                OpenPreset();
            }
            else
            {
                // Keep the body that is there, and try again in a moment.
                _shownFrom = null;
                _watch.Failed();
            }
        }

        // Right after logging in the body may not be there yet, so keep asking now and then.
        if (_mesh == null && !_loading && Environment.TickCount64 >= _nextTry)
            LoadModels();
        CheckModels();

        // Also when another preset was picked or the open one was deleted.
        if (_mesh != null && _openPreset != (_store.Selected?.Id ?? Guid.Empty))
            OpenPreset();

        using var style = Im.Style.Push(ImStyleSingle.FrameRounding, 6f * ImGuiHelpers.GlobalScale)
            .Push(ImStyleDouble.ButtonTextAlign, new Vector2(0.5f, 0.5f));
        var available = Im.ContentRegion.Available;
        var width = MathF.Min(280f * ImGuiHelpers.GlobalScale, available.X * 0.45f);
        using (var tools = Im.Child.Begin("sculptTools"u8, new Vector2(width, available.Y), true))
        {
            if (tools)
            {
                if (_stitchPage)
                    DrawStitchTools();
                else if (_fitPage && top != null)
                    DrawFitTools(top);
                else
                    DrawTools();
            }
        }

        Im.Line.Same();
        using var view = Im.Child.Begin("sculptView"u8, new Vector2(0, available.Y), true);
        if (view)
            DrawView();
    }

    private bool _madeBackup;

    /// <summary>Shown instead of the tab until the user says there is a backup.</summary>
    private void DrawWarning()
    {
        using (Im.Color.Push(ImGuiColor.Text, new Vector4(1f, 0.62f, 0.62f, 1f)))
            Im.TextWrapped("EXPERIMENTAL: be extremely careful and make a backup first!"u8);
        Im.Line.Spacing();
        Im.TextWrapped(_fitPage ? "Fitting clothes is new and not tested much in the game. It can look wrong, and it could crash your game." : "Sculpting is brand new and has barely been tested in the game. It can look wrong, and it could crash your game.");
        Im.TextWrapped("It only reads your mods and uses its own copies, unless you save a fit in a mod: that adds a new option to a mod. Still, do not rely on that and make a backup."u8);
        Im.Line.Spacing();
        Im.TextWrapped("Close the game and copy these to a safe place:"u8);
        Im.TextWrapped("1. Your Penumbra mod folder. You can find where it is in the Penumbra settings, under Root Directory."u8);
        Im.TextWrapped("2. The pluginConfigs folder inside your XIVLauncher folder. On Windows that is %appdata%\\XIVLauncher."u8);
        Im.Line.Spacing();
        Im.TextWrapped("If something looks wrong: press Take all off in this tab, or turn this plugin off. Then your normal body comes back."u8);
        Im.Line.Spacing();
        CtrlHelper.Checkbox("I made a backup, and I know this is experimental", ref _madeBackup);
        using (Im.Disabled(!_madeBackup))
        {
            if (NeuroStyle.Button(_fitPage ? "Open NeuroFit" : "Open NeuroSculpt", "acceptWarning", NeuroStyle.Selected, new Vector2(220f * ImGuiHelpers.GlobalScale, NeuroStyle.TallButton)))
            {
                Settings.WarningAccepted = true;
                _store.SaveSettings();
            }
        }
    }

    private static Vector2 WideButton(int perRow)
        => new((Im.ContentRegion.Available.X - Im.Style.ItemSpacing.X * (perRow - 1)) / perRow, 0);

    private void DrawTools()
    {
        DrawAdvanced();
        DrawPresets();
        DrawBrush();
        DrawLive();
        DrawParts();
        _hiding = false;
        NeuroStyle.Note("Clothes are in the NeuroFit tab now.");
    }

    private bool _brushTab;

    private void DrawFitTools(Action top)
    {
        // Two tabs at the top: fitting clothes, and shaping a piece by hand with the brushes.
        var half = WideButton(2) with { Y = NeuroStyle.TallButton };
        if (NeuroStyle.Button("Clothes", "fittab", _brushTab ? NeuroStyle.Choice : NeuroStyle.Selected, half))
        {
            _brushTab = false;
            _shaping = false;
        }
        CtrlHelper.AddHoverText("Load clothes from your mods and fit them to your body.");
        Im.Line.Same();
        if (NeuroStyle.Button("Brush", "brushtab", _brushTab ? NeuroStyle.Selected : NeuroStyle.Choice, half))
            _brushTab = true;
        CtrlHelper.AddHoverText("Shape a piece of the clothes by hand, such as a fold or a strap.");
        Im.Line.Spacing();

        _hidingSeen = false;
        // Brushes only work while their panel can be seen.
        if (!_brushTab && _shaping)
            _shaping = false;
        if (_brushTab)
            DrawBrushTab();
        else
        {
            DrawAdvanced();
            top();
            DrawItems();
        }

        _hiding &= _hidingSeen;
    }

    /// <summary>Pick a piece of the open clothes, then shape it with the brushes.</summary>
    private void DrawBrushTab()
    {
        // Hair, hats and earrings too: they follow the head sculpt by themselves, and can be brushed like the rest.
        var pieces = _pieces.Where(p => (p.CanFit || p.FollowsHead) && !p.Item.Hidden.Contains(p.Key)).ToList();
        if (pieces.Count == 0)
        {
            NeuroStyle.Note("Open clothes in the Clothes tab first.");
            return;
        }

        // A piece picked in the Clothes tab that can not be brushed, such as a ring, does not count here.
        var picked = _piece != null && pieces.Contains(_piece);
        NeuroStyle.Note(picked ? "Shaping this piece. Click it again to stop." : "1. Pick the piece to shape:");
        foreach (var piece in pieces)
        {
            if (NeuroStyle.Button(piece.FollowsHead ? $"{piece.Label} (follows your head)" : piece.Label, $"brushpiece{piece.Key}{piece.Item.GetHashCode()}", piece == _piece ? NeuroStyle.Selected : NeuroStyle.Choice, WideButton(1)))
            {
                Pick(piece == _piece ? null : piece);
                _shaping = _piece != null;
            }
            if (Im.Item.Hovered())
                _lit = (piece, -1, SculptGroup.None);
        }

        if (_piece == null || !pieces.Contains(_piece))
        {
            _shaping = false;
            return;
        }

        Im.Line.Spacing();
        _shaping = true;
        if (_piece.FollowsHead)
            NeuroStyle.Note("This fits your head by itself: it follows the shape of your head, here and in the game. Brush it to change it more.");
        else
        {
            // Not while a fit or loading works on the same piece.
            using var busy = Im.Disabled(_fitting || _loadingItems || _painting);
            if (NeuroStyle.Button("Shrinkwrap this piece", "wrapall", NeuroStyle.Selected, WideButton(1)) && WrapTo(_piece) is { } wrap)
            {
                // Far enough to reach the skin anywhere, also when the limit for brushes is low.
                if (_piece.Shape.WrapAll(wrap, 0.25f))
                    SaveShape();
                _itemMessage = $"Shrinkwrapped {_piece.Label} onto your skin, {Settings.FitGap:F1} mm above it.";
            }
        }

        if (!_piece.FollowsHead)
            CtrlHelper.AddHoverText("Lays the whole piece snugly onto your skin, at the gap from Fit settings. Skin never pokes through.\nBest for tights, stockings and bodysuits. Loose clothes such as skirts lose their shape, so use the Shrinkwrap brush on them instead.\nTake it back with the Undo button below.");
        NeuroStyle.Note("Or brush on it in the view:");
        DrawBrush();
    }

    private void DrawAdvanced()
    {
        var advanced = Settings.Advanced;
        if (CtrlHelper.Checkbox("Advanced", ref advanced))
        {
            Settings.Advanced = advanced;

            // Its buttons are out of sight now, so back to the skin.
            if (!advanced && _piece != null && !_moving && !_painting)
                Pick(null);
            _store.SaveSettings();
        }
        CtrlHelper.AddHoverText("Off: only the buttons most people need.\nOn: shows everything, such as how tight clothes sit and moving single pieces.\n\nNew here? Leave it off. You can switch at any time and nothing gets lost.");
    }

    private void DrawBrush()
    {
        if (!NeuroStyle.Fold(_configuration, "sculpt.brush", "Brush", string.Empty, NeuroStyle.Selected))
            return;

        var half = WideButton(2);
        for (var i = 0; i < Tools.Length; i++)
        {
            if (i % 2 == 1)
                Im.Line.Same();
            var (tool, name, help) = Tools[i];
            // Not for hair: tests showed it bends strands, as hair is made to sit partly inside the scalp.
            if (tool == SculptTool.Shrinkwrap && (_piece == null || _piece.FollowsHead))
                continue;

            if (NeuroStyle.Button(name, $"tool{i}", tool == _tool ? NeuroStyle.Selected : NeuroStyle.Choice, half))
            {
                _tool = tool;

                // Brushes can not move a piece as a whole.
                if (!UsesGizmo && _piece != null)
                    _shaping = true;
            }

            CtrlHelper.AddHoverText(help);
        }

        Im.Line.Spacing();
        Settings.BrushSize = DrawSlider("Size", "##size", Settings.BrushSize, $"{Settings.BrushSize:F0} mm", 5f, 250f, "How big the brush is. The circle in the view shows it.\nHigher: changes a wide area softly.\nLower: only changes a small detail.");
        if (_tool is SculptTool.PullOut or SculptTool.PushIn)
            Settings.PullSpeed = DrawSlider("Strength", "##speed", Settings.PullSpeed, $"{Settings.PullSpeed:F0} mm per second", 1f, 60f, "How fast the skin moves while you hold the mouse.\nHigher: big changes quickly.\nLower: slower and easier to control. Start low if you are new to this.");
        else if (_tool != SculptTool.Grab && !UsesGizmo)
            Settings.SmoothStrength = DrawSlider("Strength", "##strength", Settings.SmoothStrength, $"{Settings.SmoothStrength:F0} of 100", 1f, 100f, "How strongly the brush works while you hold the mouse.\nHigher: you see the change right away.\nLower: small steps, easier to stop in time.");
        if (Target is { AtLimit: true })
        {
            using (Im.Color.Push(ImGuiColor.Text, NeuroStyle.Wrong))
                Im.TextWrapped($"The skin stops here: the Limit is {Settings.Limit:F0} mm. Make it higher to go further.");
        }

        if (Settings.Advanced || Target is { AtLimit: true })
            Settings.Limit = DrawSlider("Limit", "##limit", Settings.Limit, $"{Settings.Limit:F0} mm", 5f, 150f, "A safety stop: skin can never move further than this from where it started.\nHigher: allows bigger shapes, but they can look stretched.\nLower: keeps you close to the original body.");

        var mirror = Settings.Mirror;
        if (CtrlHelper.Checkbox("Mirror left and right", ref mirror))
        {
            Settings.Mirror = mirror;
            _store.SaveSettings();
        }
        CtrlHelper.AddHoverText("On: what you do on one side also happens on the other side, so both stay the same.\nOff: only the side you touch changes.");

        var target = Target;
        using (Im.Disabled(_fitting || (MovesWhole ? _moves.Count == 0 : target is not { CanUndo: true })))
        {
            if (Im.Button("Undo##undo"u8, half))
            {
                if (MovesWhole)
                {
                    StepMove(_moves, _undoneMoves);
                }
                else
                {
                    target!.Undo();
                    SaveShape();
                }
            }
        }
        CtrlHelper.AddHoverText("Takes back the last thing you did.\nPress it again to go back further.");

        Im.Line.Same();
        using (Im.Disabled(_fitting || (MovesWhole ? _undoneMoves.Count == 0 : target is not { CanRedo: true })))
        {
            if (Im.Button("Redo##redo"u8, half))
            {
                if (MovesWhole)
                {
                    StepMove(_undoneMoves, _moves);
                }
                else
                {
                    target!.Redo();
                    SaveShape();
                }
            }
        }
        CtrlHelper.AddHoverText("Pressed Undo too often? This brings the change back.");

        using (Im.Disabled(target == null || _painting || _fitting || MovesWhole))
        {
            if (Im.Button("Start over##clear"u8, WideButton(1)) && target!.Clear())
                SaveShape();
        }
        CtrlHelper.AddHoverText("Removes all sculpting from what you are working on now.\nPressed it by accident? Use Undo.");

    }

    private void DrawBodyToggle(int i)
    {
        var shown = (_shown & PartNames[i].Group) != 0;
        if (CtrlHelper.Checkbox($"{PartNames[i].Name}##part{i}", ref shown))
            _shown ^= PartNames[i].Group;
        if (Im.Item.Hovered())
            _lit = (null, -1, PartNames[i].Group);
        CtrlHelper.AddHoverText(PartNames[i].Group == SculptGroup.Hair
            ? "Tick this to see your hair and shape it with the brushes. What you change is used in the game too.\nWhere you do not change it, your hair follows the shape of your head by itself.\nOff at the start, so brushes on your neck or chest do not move long hair."
            : "Show or hide this part here in the view. Nothing changes in the game.\nThe brush can not touch hidden parts.");
    }

    /// <summary>A box for every loose piece of the face, ears or tail, such as horns.</summary>
    private void DrawBits(SculptGroup group)
    {
        if (_mesh is not { } mesh || (_shown & group) == 0 || mesh.Pieces.Count(p => p.Group == group) < 2)
            return;

        using var indent = Im.Indent();
        var used = new Dictionary<string, int>();
        for (var i = 0; i < mesh.Pieces.Count; i++)
        {
            var piece = mesh.Pieces[i];
            if (piece.Group != group)
                continue;

            var name = ViewerPartsMenu.PieceName(piece.Name);
            var number = used[name] = used.GetValueOrDefault(name) + 1;
            var shown = !_hiddenBits.Contains((group, piece.Name));
            if (CtrlHelper.Checkbox($"{(number > 1 ? $"{name} {number}" : name)}##bit{i}", ref shown))
            {
                if (!_hiddenBits.Remove((group, piece.Name)))
                    _hiddenBits.Add((group, piece.Name));
                mesh.Hide(_hiddenBits);
            }

            if (Im.Item.Hovered() && shown)
                _litBit = i;
            CtrlHelper.AddHoverText($"Show or hide this piece here in the view, such as horns or ears.\nNothing changes in the game.\n\nNot sure which one it is? Point at it and look for the pink piece.\nName in the file: {piece.Name}");
        }
    }

    private void DrawParts()
    {
        if (!NeuroStyle.Fold(_configuration, "sculpt.view", "View", string.Empty, NeuroStyle.View))
            return;

        CtrlHelper.Checkbox("Color what is changed", ref _showChanges);
        using (Im.Disabled(_loading))
        {
            if (Im.Button("Reload models##reload"u8, WideButton(1)))
                LoadModels();
        }
        CtrlHelper.AddHoverText("Press this after you changed your body or body mods in the game.\nThe view then shows your new body, with your sculpt on it.");
    }

    private float DrawSlider(string name, string id, float value, string text, float low, float high, string help)
    {
        Im.Item.SetNextWidth(Im.ContentRegion.Available.X - Im.Font.CalculateSize(name.Length > 8 ? name : "Strength").X - Im.Style.ItemSpacing.X);
        Im.Slider(id, ref value, text, low, high);
        if (Im.Item.DeactivatedAfterEdit)
            _store.SaveSettings();
        CtrlHelper.AddHoverText(help);
        Im.Line.Same();
        Im.Text(name);
        return Math.Clamp(value, low, high);
    }

    private long _savedAt = -10000;

    private void DrawPresets()
    {
        if (!NeuroStyle.Fold(_configuration, "sculpt.preset", "Sculpt preset", string.Empty, NeuroStyle.Clipboard))
            return;

        var selected = _store.Selected;
        using (Im.Disabled(_painting))
        {
            Im.Item.SetNextWidthFull();
            using (var combo = Im.Combo.Begin("##preset"u8, $"{selected?.Name ?? "(none yet)"}"))
            {
                if (combo)
                {
                    foreach (var preset in _store.Presets)
                    {
                        using var id = Im.Id.Push(preset.Id.ToString());
                        if (Im.Selectable($"{preset.Name}", preset == selected))
                            _store.Selected = preset;
                    }
                }
            }

            var third = WideButton(2);
            using (Im.Disabled(selected == null))
            {
                if (NeuroStyle.Button("Save", "save", NeuroStyle.Selected, third))
                {
                    _savedAt = _store.Save(selected!) ? Environment.TickCount64 : 0;
                    _message = _savedAt == 0 ? "Saving the sculpt failed, see the log." : _message;
                }
            }
            CtrlHelper.AddHoverText("Saves this sculpt now.\nEvery stroke is saved by itself too, so you never lose anything.");
            Im.Line.Same();
            if (NeuroStyle.Button("New", "new", NeuroStyle.View, third))
                _store.Add("My sculpt");
            CtrlHelper.AddHoverText("Starts a new, empty sculpt.\nThe one you have now stays saved in the list above.");
            using (Im.Disabled(selected == null))
            {
                if (NeuroStyle.Button("Copy", "copy", NeuroStyle.Clipboard, third))
                    _store.Add($"{selected!.Name} copy", selected.Shape);
                CtrlHelper.AddHoverText("Makes a copy of this sculpt and opens it.\nUse it to try something without losing what you have.");
                Im.Line.Same();
                if (DeleteButton("Delete", $"sculpt{selected?.Id}", third) && selected != null)
                {
                    if (Settings.Shown == selected.Id)
                        _live.HideSculpt();
                    _store.Remove(selected);
                }
                CtrlHelper.AddHoverText("Deletes this sculpt for good. Click twice, or Ctrl+click.");
            }

            if (Environment.TickCount64 - _savedAt < 3000)
                NeuroStyle.Note($"Saved: {selected?.Name}");
        }

        if (_store.Selected is not { } open)
        {
            Im.TextWrapped("Just start painting. Your first sculpt is made for you."u8);
            return;
        }

        using var own = Im.Id.Push(open.Id.ToString());
        var name = open.Name;
        Im.Text("Name (click to rename)"u8);
        Im.Item.SetNextWidthFull();
        if (Im.Input.Text("##name"u8, ref name, "Name..."u8, maxLength: 64))
            open.Name = name;
        if (Im.Item.DeactivatedAfterEdit)
            _store.Save(open);
    }

    private void DrawLive()
    {
        if (!NeuroStyle.Fold(_configuration, "sculpt.live", "On my character", string.Empty, NeuroStyle.Selected))
            return;

        var preset = _store.Selected;
        var shown = preset != null && Settings.Shown == preset.Id;
        var clothesToShow = OpenClothes.Where(c => c.Item.IsChanged).ToList();
        shown |= preset == null && clothesToShow.Any(c => Settings.ShownClothes.Contains(c.Id));
        using (Im.Disabled(preset == null && clothesToShow.Count == 0 || _painting || _fitting))
        {
            if (NeuroStyle.Button(shown ? "Update" : "Show on me", "show", NeuroStyle.Selected, WideButton(2)))
            {
                _live.Show(preset, Settings.ShownClothes.Concat(clothesToShow.Select(c => c.Id)));
                _watch.Reset();
            }
        }
        CtrlHelper.AddHoverText("Puts your sculpt and the clothes you changed here on your character in the game.\n\nFor clothes: wear them in the game, with their mod turned on in Penumbra.\nYour character blinks for a moment. That is normal.\n\nOther players see it too if you are synced with them (Lightless, PlayerSync and others). That can take a minute.");
        Im.Line.Same();
        var inMods = _sources == null ? [] : OpenClothes.Where(c => c.Item.Mod.Length > 0 && FitsOf(c.Item) is { } fits && fits.On != ModOptionWriter.Off).ToList();
        using (Im.Disabled(Settings.Shown == Guid.Empty && Settings.ShownClothes.Count == 0 && !_live.IsShown && inMods.Count == 0))
        {
            if (NeuroStyle.Button("Take all off", "hide", NeuroStyle.Choice, WideButton(2)))
            {
                _live.Hide();
                foreach (var clothes in inMods)
                    ChangeMod(clothes.Item, () => _live.TurnOn(_sources!, clothes.Item, ModOptionWriter.Off));
            }
        }
        CtrlHelper.AddHoverText("Puts your normal body and clothes back. Use this if something looks wrong.\n\nNothing is deleted: your sculpts and saved clothes stay here.\nFits you saved into the mods of the open clothes are turned off too. You can turn them on again.");

        if (preset == null && clothesToShow.Count == 0)
            NeuroStyle.Note("Nothing to show yet: sculpt something, or load clothes and press the Fit button.");

        if (_live.Status.Length > 0)
            Im.TextWrapped($"{_live.Status}");
        if (!Settings.Advanced || !Im.Tree.Header("Settings##live"u8))
            return;

        var update = Settings.UpdateAfterStroke;
        if (CtrlHelper.Checkbox("Update while I sculpt", ref update))
        {
            Settings.UpdateAfterStroke = update;
            _store.SaveSettings();
        }
        CtrlHelper.AddHoverText("On: your character in the game changes a moment after you stop brushing. It blinks every time.\nOff: nothing changes in the game until you press Update.\nOnly does something while the sculpt is on your character.");

        var follow = Settings.ClothesFollow;
        if (CtrlHelper.Checkbox("Clothes follow", ref follow))
        {
            Settings.ClothesFollow = follow;
            _store.SaveSettings();
            if (_live.IsShown)
                _live.Refresh();
        }
        CtrlHelper.AddHoverText("On: your clothes change shape together with the skin below them.\nOff: only bare skin shows your sculpt, and skin can poke through clothes.\nMost people want this on.");

        var restart = Settings.ShowAfterRestart;
        if (CtrlHelper.Checkbox("Put on again after a restart", ref restart))
        {
            Settings.ShowAfterRestart = restart;
            _store.SaveSettings();
        }
        CtrlHelper.AddHoverText("On: what you have on now is put on again the next time you start the game.\nOff: you start with your normal body, and press Show on me yourself.");
    }

    private readonly ModelWatch _watch = new();
    private bool _keepView;

    /// <summary>What the body in the view was loaded from. <see cref="_sources"/> can be newer, as loading clothes asks again.</summary>
    private SculptLive.Sources? _shownFrom;

    /// <summary>
    /// Loads the body again when the character got another one, such as when mods are put on a moment after logging in.
    /// Only if it really is another one, and never while something is being changed here.
    /// </summary>
    private void CheckModels()
    {
        if (_mesh == null || _sources is not { } old || _loading || _painting || _moving || _fitting || _loadingItems || _sizesToMake.Count > 0 || _fitAfterLoad != null
            || _bodyChanged != Guid.Empty || _gizmo.IsDragging || Im.Mouse.IsDown(MouseButton.Left) || !_watch.ShouldLoad(_live.ModelsKey))
            return;

        _watch.Started();
        try
        {
            if (_live.FindSources(out _) is not { } fresh)
            {
                _watch.Failed();
                return;
            }

            static bool Same(IEnumerable<(string, string)> a, IEnumerable<(string, string)> b)
                => a.ToHashSet().SetEquals(b);
            static IEnumerable<(string, string)> You(SculptLive.Sources sources)
                => sources.Worn.Where(w => w.GamePath.StartsWith("chara/human/", StringComparison.OrdinalIgnoreCase));

            if (_shownFrom is not { } body || fresh.Race != body.Race || !Same(fresh.Body, body.Body) || !Same(You(fresh), You(body)))
            {
                LoadModels(true);
                return;
            }

            _sources = fresh;
            // The view of clothes from a mod follows its options in Penumbra, and What I wear follows what is worn.
            if (fresh.Collection != old.Collection || !Same(fresh.Worn, old.Worn) && OpenClothes.Any(c => c.Item.Mod.Length == 0))
                LoadItems(true);
        }
        catch (Exception ex)
        {
            _watch.Failed();
            _logger.Debug($"Looking for a changed body failed: {ex.Message}");
        }
    }

    /// <param name="keepView">Do not turn and zoom the view back to the start.</param>
    private void LoadModels(bool keepView = false)
    {
        if (_loading || _painting)
            return;

        _keepView = keepView;

        _live.ReadShownParts();

        _nextTry = Environment.TickCount64 + 3000;
        _loading = true;
        _message = "Loading your body...";
        try
        {
            if (_live.FindSources(out var problem) is not { } sources)
            {
                _loading = false;
                _message = problem;
                _watch.Failed();
                return;
            }

            _sources = _shownFrom = sources;
            _watch.ShouldLoad(_live.ModelsKey);
            _watch.Started();

            Task.Run(() =>
            {
                try
                {
                    var (parts, status) = ModelMeshLoader.Load(sources.Worn, sources.Body, _live.ReadFile, sources.Deformer, sources.Race, sources.BoneParents, sources.Files);
                    var mesh = new SculptMesh(parts);
                    _loaded = mesh.Base.Length == 0
                        ? Tuple.Create<SculptMesh?, string>(null, $"No body was found. {status}")
                        : Tuple.Create<SculptMesh?, string>(mesh, string.Empty);
                }
                catch (Exception ex)
                {
                    _logger.Error($"Loading the body to sculpt failed: {ex}");
                    _loaded = Tuple.Create<SculptMesh?, string>(null, $"Loading your body failed: {ex.Message}");
                }
            });
        }
        catch (Exception ex)
        {
            _loading = false;
            _watch.Failed();
            _message = "Could not ask Penumbra for your models. Is it loaded?";
            _logger.Error($"Finding the body to sculpt failed: {ex}");
        }
    }

    private void OpenPreset()
    {
        _openPreset = _store.Selected?.Id ?? Guid.Empty;
        try
        {
            _mesh!.Load(SculptField.Unpack(_store.Selected?.Shape ?? string.Empty));
        }
        catch (Exception ex)
        {
            // Painting now would save over the damaged file, so open a new one instead.
            _message = $"This sculpt could not be opened: {ex.Message}";
            _logger.Error($"Opening a sculpt failed: {ex}");
            _mesh!.Load([]);
            _store.Selected = null;
            _openPreset = Guid.Empty;
        }

        LoadItems();
    }

    private void SaveShape()
    {
        if (_mesh == null)
            return;

        if (_shaping && _piece != null)
        {
            StoreShape(_piece);
            // Changed by hand: the next fit keeps this work. Undone back to how a fit made it: it is that fit again,
            // so the next fit starts over from how the mod came.
            var (item, key) = (_piece.Item, _piece.ShapeKey);
            if (item.FitMarks.TryGetValue(key, out var mark))
                _fitMarksBefore[(item, key)] = mark;
            item.FitMarks.Remove(key);
            if (_fitMarksBefore.TryGetValue((item, key), out var before))
            {
                item.FitMarks[key] = before;
                if (!item.IsJustFitted(key))
                    item.FitMarks.Remove(key);
            }
            _itemsVersion++;

            // Without any shape left, such as after undoing the fit, it is the original again.
            if (!_piece.Item.Shapes.ContainsKey(_piece.ShapeKey))
                _piece.Item.Fitted.Remove(_piece.Key);
            if (ClothesOf(_piece.Item) is { } clothes)
                Save(clothes);
            return;
        }

        var preset = OwnPreset();
        preset.Shape = SculptField.Pack(_mesh.ToPoints());
        Save(preset);
    }

    private SculptPreset OwnPreset()
    {
        if (_store.Selected is { } open)
            return open;

        var preset = _store.Add("My sculpt");
        _openPreset = preset.Id;
        return preset;
    }

    private void Save(SculptPreset preset)
    {
        if (!_store.Save(preset))
            _message = "Saving the sculpt failed, see the log.";
        if (Settings.UpdateAfterStroke && Settings.Shown == preset.Id)
            _live.RefreshSoon();
    }

    /// <summary>With fewer triangles in the view, the picture is a bit in front of or behind the model. Finds the spot on the model itself.</summary>
    private Vector3 OnRealSkin(Vector3 seen, Vector3 toViewer)
    {
        if (_mesh is not { } mesh || _shaping || !PolygonLook.IsCoarse(_configuration.UISettings.PolygonLook))
            return seen;

        var (best, depth) = (0.03f * 0.03f, 0f);
        var current = mesh.Current;
        for (var v = 0; v < current.Count; v++)
        {
            if ((mesh.Groups[v] & _shown) == 0)
                continue;

            // What lies right under the mouse counts most, how deep it is only a little.
            var away = current[v] - seen;
            var deep = Vector3.Dot(away, toViewer);
            var distance = away.LengthSquared() - 0.8f * deep * deep;
            if (distance < best)
                (best, depth) = (distance, deep);
        }

        return seen + toViewer * depth;
    }

    private void FinishStroke()
    {
        FinishMove();
        if (!_painting)
            return;

        _painting = false;
        _gizmo.Release();
        if (Target?.EndStroke() == true)
            SaveShape();
    }

    private void DrawView()
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (NeuroStyle.Button("Front", "front", NeuroStyle.View, Vector2.Zero))
            (_yaw, _pitch) = (0f, 0.1f);
        Im.Line.Same();
        if (NeuroStyle.Button("Side", "side", NeuroStyle.View, Vector2.Zero))
            (_yaw, _pitch) = (MathF.PI * 0.5f, 0.1f);
        Im.Line.Same();
        if (NeuroStyle.Button("Back", "back", NeuroStyle.View, Vector2.Zero))
            (_yaw, _pitch) = (MathF.PI, 0.1f);
        Im.Line.Same();
        if (NeuroStyle.Button("Re-center view", "center", NeuroStyle.View, Vector2.Zero))
            _frame = true;
        CtrlHelper.AddHoverText("Lost your character? This puts it back in the middle of the view.");
        Im.Line.Same();
        if (NeuroStyle.Button(StudioNames[Settings.Studio % 3], "studio", NeuroStyle.View, Vector2.Zero))
        {
            Settings.Studio = (Settings.Studio + 1) % 3;
            _store.SaveSettings();
        }

        CtrlHelper.AddHoverText("The studio box around your character. Click for dark, black or white.\nWhite shows dark clothes best, black shows light clothes best.");
        Im.Line.Same();
        if (NeuroStyle.Button(_viewPose == null ? "Pose: as made" : $"Pose: {_viewPose.Name}", "stillpose", _viewPose != null ? NeuroStyle.Selected : NeuroStyle.View, Vector2.Zero))
            Im.Popup.Open("##stillpose"u8);
        CtrlHelper.AddHoverText("Shows your character standing still in another pose, such as a T-pose or the two poses of the Vitruvian Man.\nOnly this view changes: your sculpt and clothes stay as they are.\nBrushes work in the pose as made, so pick that one again to brush.");
        DrawStillPoseMenu();
        DrawPartsMenu();

        var available = Im.ContentRegion.Available;
        var lines = 2 * Im.Font.CalculateSize("X"u8).Y + 3 * Im.Style.ItemSpacing.Y;
        var size = new Vector2(MathF.Max(160f * scale, available.X), MathF.Max(200f * scale, available.Y - lines));
        Im.InvisibleButton("##sculptView"u8, size);
        var hovered = Im.Item.Hovered();
        var pressed = Im.Item.Activated;
        var bounds = Im.Item.Bounds;
        var (min, max) = (bounds.Minimum, bounds.Maximum);
        var mouse = Im.Mouse.Position;
        var delta = mouse - _lastMouse;
        _lastMouse = mouse;

        var dl = Im.Window.DrawList;
        using (dl.PushClipRect(new global::ImSharp.Rectangle(min, max), true))
        {
            dl.Shape.RectangleFilled(min, max, (Settings.Studio % 3) switch { 1 => new Rgba32(0, 0, 0, 255), 2 => new Rgba32(245, 245, 245, 255), _ => new Rgba32(22, 18, 28, 255) }, 4f * scale);
            if (_mesh != null && !_drawFailed)
            {
                try
                {
                    DrawScene(_fitPage ? BodyMesh ?? _mesh : _mesh, min, max, mouse, delta, hovered, pressed);
                    _lit = default;
                    _litBit = -1;
                }
                catch (Exception ex)
                {
                    // Stop instead of failing again on every frame.
                    _drawFailed = true;
                    _message = $"Could not draw your body: {ex.Message}";
                    _logger.Error($"Drawing the sculpt view failed: {ex}");
                }
            }
        }

        if (_message.Length > 0)
            Im.Text(_message);
        else
            Im.Text(MovesWhole ? $"Drag in the corner to move the {_piece!.Label}. Hold Shift for small steps."
                : _stitchPage ? "Point at a piece in the list and it lights up here." : _fitPage && _piece == null ? "Hold the mouse still on clothes to see how well they fit." : Tools.First(t => t.Tool == _tool).Help);
        NeuroStyle.Note("Experimental, keep backups. Drag next to the body, or hold Alt, to turn it. Right-drag moves it, scroll zooms. Every stroke is saved.");
    }

    private void DrawScene(SculptMesh mesh, Vector2 min, Vector2 max, Vector2 mouse, Vector2 delta, bool hovered, bool pressed)
    {
        var size = max - min;
        var (width, height) = (Math.Clamp((int)MathF.Ceiling(size.X), 1, 4096), Math.Clamp((int)MathF.Ceiling(size.Y), 1, 4096));
        if (_frame)
            Frame(mesh, size);

        var down = Im.Mouse.IsDown(MouseButton.Left);
        if (!down)
        {
            FinishStroke();
            _gizmo.Release();
            _turning = false;
        }

        var target = Target ?? mesh;
        var groups = target == mesh ? _shown : SculptGroup.All;
        // In a still pose the gizmo would not sit on what it moves, so it waits.
        var gizmo = UsesGizmo && _viewPose == null;
        if (gizmo)
        {
            _gizmo.Mode = _tool == SculptTool.Move ? PoseGizmoMode.Position : _tool == SculptTool.Rotate ? PoseGizmoMode.Rotation : PoseGizmoMode.Scale;
            _gizmo.Place(min, max, MovesWhole ? _piece!.Place.Turn : Quaternion.Identity, BoneEditorPanel.MeshViewMatrix(Vector3.Zero, _yaw, _pitch));
        }

        var overGizmo = gizmo && _gizmo.IsOver(mouse);
        if (pressed && overGizmo)
        {
            _gizmo.Press(mouse, (MovesWhole || _spot >= 0) && !_loading && !_fitting);
            _tool = _gizmo.Mode switch { PoseGizmoMode.Position => SculptTool.Move, PoseGizmoMode.Rotation => SculptTool.Rotate, _ => SculptTool.Scale };
            if (_gizmo.IsDragging && MovesWhole)
                StartMove(_piece!);
            else if (_gizmo.IsDragging)
                StartStroke(target, target.Current[_spot], groups);
            pressed = false;
        }
        else if (_gizmo.IsDragging && delta != Vector2.Zero)
        {
            if (Im.Io.KeyShift)
                delta *= 0.2f;
            if (_moving && _piece != null)
                MovePiece(_piece, delta);
            else if (_painting)
                DragGizmo(target, delta);
        }

        if (_turning)
        {
            _yaw -= delta.X * 0.01f;
            _pitch = Math.Clamp(_pitch + delta.Y * 0.01f, -1.5f, 1.5f);
        }

        // The view stands still during a stroke, so the brush stays on its spot.
        if (_painting && _tool == SculptTool.Grab && Im.Io.MouseWheel is var turned && turned != 0)
        {
            Settings.BrushSize = Math.Clamp(Settings.BrushSize * MathF.Pow(1.12f, turned), 5f, 250f);
            target.ResizeGrab(_lastHit, Settings.BrushSize * 0.001f, Settings.Mirror, groups, _grabMove, Settings.Limit * 0.001f);
        }

        if (hovered && !_painting && !_moving)
        {
            if (Im.Mouse.IsDown(MouseButton.Right))
                _pan += delta;
            var wheel = Im.Io.MouseWheel;
            if (wheel != 0)
                _scale = Math.Clamp(_scale * MathF.Pow(1.12f, wheel), 30f, 30000f);
        }

        // Where the mouse touches the skin, taken from the last picture.
        var place = (mouse - min) * _imageDetail;
        var toViewer = ToViewer();
        Vector3? hit = null;
        if ((hovered || _painting) && _image != null && Matrix4x4.Invert(_imageView, out var back))
        {
            // In a still pose the picture does not match the shape that is brushed, so the mouse only turns the view.
            if (_viewPose == null && _rasterizer.DepthAt((int)place.X, (int)place.Y) is { } depth)
                hit = Vector3.Transform(new Vector3(place, depth), back);

            TellAbout(_fitPage && !_stitchPage && hovered && !down && !_hiding && !_painting && !_turning && !overGizmo && !_gizmo.IsDragging ? hit : null, mouse);
            if (_fitPage && _hiding && _pieces.Count > 0 && !_painting)
            {
                PointAtPart(hovered ? hit : null, pressed && !Im.Io.KeyAlt);
                if (_pointed.Piece != null || pressed && hit != null)
                    pressed = false;
                hit = null;
            }

            // A piece is shaped as it was before it was moved, so find the same spot there.
            if (hit is { } seen && _shaping && _piece != null)
                hit = _piece.SpotAt(seen, toViewer, MathF.Max(0.03f, Settings.BrushSize * 0.001f), out var there) >= 0 ? there : null;
            else if (hit is { } onPicture)
                hit = OnRealSkin(onPicture, toViewer);
            if (_shaping && _piece != null)
                toViewer = Vector3.Normalize(_piece.Place.Back(toViewer));

            if (pressed)
            {
                // In NeuroFit the brushes only shape a piece picked in the Brush tab, never your body by mistake.
                if (hit is { } start && !Im.Io.KeyAlt && !_loading && !_fitting && !MovesWhole && !(_shaping && _loadingItems) && (!_fitPage || _shaping && _piece != null))
                {
                    if (UsesGizmo)
                        _spot = target.SpotAt(start, toViewer);
                    else
                        StartStroke(target, start, groups);
                }
                else
                    _turning = true;
            }
            else if (_painting && down && !UsesGizmo)
            {
                Paint(target, hit, delta * _imageDetail, back, toViewer, groups);
            }
        }

        var brush = _painting && _tool == SculptTool.Grab ? _lastHit + _grabMove : hit;
        if (MovesWhole || _fitPage && !(_shaping && _piece != null))
            brush = null;
        else if (gizmo && _spot >= 0)
            brush = target.Current[_spot];
        else if (_turning || overGizmo)
            brush = null;
        UpdateItems(mesh);
        Render(mesh, width, height, size, brush, ToViewer());
        if (_image != null)
            Im.Window.DrawList.Image(_image.Id, min, min + new Vector2(MathF.Ceiling(width * _imageDetail), MathF.Ceiling(height * _imageDetail)) / _imageDetail);

        if (gizmo)
            _gizmo.Draw(mouse, hovered, MovesWhole || _spot >= 0);
        if (hit != null && !_turning && !overGizmo && !_gizmo.IsDragging && !MovesWhole && (!_fitPage || _shaping && _piece != null))
            Im.Window.DrawList.Shape.Circle(mouse, MathF.Max(3f, Settings.BrushSize * 0.001f * _scale), new Rgba32(245, 184, 217, 220), 1.5f * ImGuiHelpers.GlobalScale);
        if (brush != null && !MovesWhole)
            DrawBrushLegend(min, height);
        if (_fitPage && !_stitchPage)
            DrawGearInfo(min + size);
    }

    // Away from the blue of what is changed, so the two cannot be mixed up.
    private static readonly Vector3 LeastColor = new(1f, 0.93f, 0.45f);
    private static readonly Vector3 MiddleColor = new(1f, 0.62f, 0.35f);
    private static readonly Vector3 MostColor = new(1f, 0.15f, 0.55f);

    /// <param name="strength">How much the brush moves this spot, from 0 to 1.</param>
    private static Vector3 StrengthColor(float strength)
        => strength < 0.5f ? Vector3.Lerp(LeastColor, MiddleColor, strength * 2f) : Vector3.Lerp(MiddleColor, MostColor, strength * 2f - 1f);

    private static Vector3 BrushColor(Vector3 color, float strength)
        => strength <= 0f ? color : Vector3.Lerp(color, StrengthColor(strength), MathF.Min(0.85f, strength * 6f));

    /// <summary>Says what the colors under the brush mean.</summary>
    private static void DrawBrushLegend(Vector2 corner, float height)
    {
        const int steps = 24;
        var scale = ImGuiHelpers.GlobalScale;
        var dl = Im.Window.DrawList;
        var line = Im.Font.CalculateSize("X"u8).Y;
        var bar = new Vector2(120f, 10f) * scale;
        var text = new Rgba32(225, 222, 235, 255);
        var at = corner + new Vector2(12f * scale, height - 12f * scale - line);
        var least = Im.Font.CalculateSize("moves least"u8).X + 8f * scale;
        dl.Text(at, text, $"moves least");
        var start = at + new Vector2(least, (line - bar.Y) * 0.5f);
        for (var i = 0; i < steps; i++)
        {
            var color = StrengthColor((i + 0.5f) / steps) * 255f;
            dl.Shape.RectangleFilled(start + new Vector2(bar.X * i / steps, 0f), start + new Vector2(bar.X * (i + 1) / steps, bar.Y), new Rgba32((byte)color.X, (byte)color.Y, (byte)color.Z, 255), 0f);
        }

        dl.Text(at + new Vector2(least + bar.X + 8f * scale, 0f), text, $"moves most");
    }

    private void StartStroke(SculptMesh mesh, Vector3 hit, SculptGroup groups)
    {
        _painting = true;
        _lastHit = hit;
        _grabMove = Vector3.Zero;
        mesh.BeginStroke();
        if (_tool == SculptTool.Grab)
            mesh.BeginGrab(hit, Settings.BrushSize * 0.001f, Settings.Mirror, groups);
        else if (UsesGizmo)
            mesh.BeginTransform(hit, Settings.BrushSize * 0.001f, Settings.Mirror, groups);
        _turned = Vector3.Zero;
        _grown = Vector3.One;
    }

    private void DragGizmo(SculptMesh mesh, Vector2 delta)
    {
        var to = _gizmo.Drag(new BonePose(_grabMove, Quaternion.Identity, _grown), delta, _scale);
        (_grabMove, _grown) = (to.Position, to.Scale);

        // Only one ring is dragged at a time, so the small turns add up to one big one.
        var axis = new Vector3(to.Rotation.X, to.Rotation.Y, to.Rotation.Z);
        if (axis.Length() is var sine and > 1e-7f)
            _turned += axis * (2f * MathF.Atan2(sine, to.Rotation.W) / sine);
        var (move, turn) = (_grabMove, _turned);
        if (_shaping && _piece != null)
            (move, turn) = (_piece.Place.Back(move), Vector3.Transform(turn, Quaternion.Conjugate(_piece.Place.Turn)));
        mesh.Transform(move, turn, _grown, Settings.Limit * 0.001f);
    }

    private static readonly string[] StudioNames = ["Studio: dark", "Studio: black", "Studio: white"];

    // The still pose shown in the view, or null for the pose the models were made in. Only the view changes.
    private ViewerPose? _viewPose;
    private StillPose? _still;
    private readonly List<BoneNode> _poseNodes = new();
    private Vector3[] _posedPlaces = [];
    private Vector3[] _posedNormals = [];

    /// <summary>Main thread: the still pose to show now, or null to show the pose the models were made in.</summary>
    private StillPose? StillNow()
    {
        if (_viewPose == null)
            return null;
        if (_still?.Pose != _viewPose)
            _still = _live.ReadSkeleton(_poseNodes) ? StillPose.Of(_poseNodes, _viewPose) : null;
        return _still;
    }

    private void DrawStillPoseMenu()
    {
        using var menu = Im.Popup.Begin("##stillpose"u8);
        if (!menu)
            return;

        if (Im.Selectable("As made: for brushing"u8, _viewPose == null))
            _viewPose = null;
        CtrlHelper.AddHoverText("The pose the models were made in. Brushes work in this pose.");
        foreach (var pose in ViewerPose.All)
        {
            if (Im.Selectable(pose.Name, pose == _viewPose))
                _viewPose = pose;
            CtrlHelper.AddHoverText(pose.Help);
        }
    }

    private (SculptMesh Body, int Version, PointTree Tree, Vector3[] Places, Vector3[] Normals)? _wrapBody;

    /// <summary>Where a spot of this piece lies just above the skin, in the piece's own space.</summary>
    private Func<Vector3, Vector3?>? WrapTo(SculptPiece piece)
    {
        if ((_fitPage ? BodyMesh : _mesh) is not { } body)
            return null;

        if (_wrapBody is not { } known || known.Body != body || known.Version != _itemsVersion)
        {
            // Only the skin of the body: not hair, ears or the tail, which can lie over it.
            var spots = body.Parts.Where(p => p.Group == SculptGroup.Body).SelectMany(p => p.Indices).Distinct().ToArray();
            var places = spots.Select(s => body.Current[s]).ToArray();
            _wrapBody = known = (body, _itemsVersion, new PointTree(places), places, spots.Select(s => body.Normals[s]).ToArray());
        }

        var (place, gap) = (piece.Place, Settings.FitGap * 0.001f);
        return spot =>
        {
            var world = place.Apply(spot);
            Span<int> near = stackalloc int[1];
            Span<float> square = stackalloc float[1];
            if (known.Tree.Nearest(world, 0.08f, near, square) == 0)
                return null;

            // On the skin's surface at the closest spot, then the gap out from it.
            var (on, normal) = (known.Places[near[0]], known.Normals[near[0]]);
            if (normal.LengthSquared() < 1e-8f)
                return null;

            normal = Vector3.Normalize(normal);
            var height = Vector3.Dot(world - on, normal);

            var goal = world - normal * height + normal * gap;
            return spot + place.Back(goal - world);
        };
    }

    private void Paint(SculptMesh mesh, Vector3? hit, Vector2 delta, in Matrix4x4 back, Vector3 toViewer, SculptGroup groups)
    {
        var limit = Settings.Limit * 0.001f;
        if (_tool == SculptTool.Grab)
        {
            if (delta == Vector2.Zero)
                return;

            var step = Vector3.TransformNormal(new Vector3(delta, 0f), back);
            _grabMove += _shaping && _piece != null ? _piece.Place.Back(step) : step;
            mesh.Grab(_grabMove, limit);
            return;
        }

        if (hit is not { } goal)
            return;

        mesh.WrapTarget = _tool == SculptTool.Shrinkwrap && _shaping && _piece != null ? WrapTo(_piece) : null;

        // A slow frame should not make one big jump.
        var time = Math.Clamp(Im.Io.DeltaTime, 0f, 0.1f);
        var radius = Settings.BrushSize * 0.001f;
        var amount = _tool is SculptTool.PullOut or SculptTool.PushIn ? Settings.PullSpeed * 0.001f * time : Settings.SmoothStrength * 0.01f * time * 15f;

        // Fill the way since the last frame, so a fast stroke is a line and not a row of dots.
        var steps = Math.Clamp((int)MathF.Ceiling(Vector3.Distance(_lastHit, goal) / (radius * 0.3f)), 1, 6);
        for (var i = 1; i <= steps; i++)
        {
            var spot = Vector3.Lerp(_lastHit, goal, i / (float)steps);
            mesh.Dab(_tool, spot, mesh.FacingAt(spot, toViewer), radius, amount / steps, limit, Settings.Mirror, groups);
        }

        _lastHit = goal;
    }

    private Vector3 ToViewer()
    {
        var (sinY, cosY) = MathF.SinCos(_yaw);
        var (sinP, cosP) = MathF.SinCos(_pitch);
        return new Vector3(-sinY * cosP, sinP, cosY * cosP);
    }

    private void Frame(SculptMesh mesh, Vector2 size)
    {
        _frame = false;
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        // Coming from the NeuroFit tab, look at the gear that was opened there.
        var gear = _pieces.Where(p => _clothes.Find(_focus)?.Item == p.Item).ToList();
        foreach (var place in gear.SelectMany(p => p.Part.Positions))
            (low, high) = (Vector3.Min(low, place), Vector3.Max(high, place));
        if (gear.Count > 0)
            _focus = Guid.Empty;

        for (var v = 0; gear.Count == 0 && v < mesh.Base.Length; v++)
        {
            if ((mesh.Groups[v] & _shown) == 0)
                continue;

            low = Vector3.Min(low, mesh.Base[v]);
            high = Vector3.Max(high, mesh.Base[v]);
        }

        if (low.X > high.X)
            return;

        _center = (low + high) * 0.5f;
        _pan = Vector2.Zero;
        var extent = high - low;
        _scale = 0.92f * MathF.Min(size.X / MathF.Max(0.05f, MathF.Max(extent.X, extent.Z)), size.Y / MathF.Max(0.05f, extent.Y));
    }

    private void Render(SculptMesh mesh, int width, int height, Vector2 size, Vector3? brush, Vector3 toViewer)
    {
        var detail = _painting ? StrokeDetail : 1f;
        (width, height) = (Math.Max(1, (int)MathF.Ceiling(width * detail)), Math.Max(1, (int)MathF.Ceiling(height * detail)));
        var target = Target ?? mesh;
        var hash = new HashCode();
        hash.Add(mesh);
        hash.Add(mesh.Version);
        hash.Add(_yaw);
        hash.Add(_pitch);
        hash.Add(_scale);
        hash.Add(_pan);
        hash.Add(_center);
        hash.Add(width);
        hash.Add(height);
        hash.Add(_shown);
        hash.Add(_showChanges);
        hash.Add(brush);
        hash.Add(Settings.BrushSize);
        hash.Add(Settings.Mirror);
        hash.Add(_tool);
        hash.Add(_itemsVersion);
        hash.Add(_piece);
        hash.Add(_shaping);
        hash.Add(target.Version);
        hash.Add(_lit);
        hash.Add(_litBit);
        hash.Add(_configuration.UISettings.PolygonLook);
        hash.Add(_fitPage);
        var still = StillNow();
        hash.Add(still);
        foreach (var bit in _hiddenBits)
            hash.Add(bit);
        var key = hash.ToHashCode();
        if (_image != null && key == _imageKey)
            return;

        var view = BoneEditorPanel.MeshViewMatrix(_center, _yaw, _pitch)
            * Matrix4x4.CreateScale(_scale, -_scale, _scale)
            * Matrix4x4.CreateTranslation(size.X * 0.5f + _pan.X, size.Y * 0.5f + _pan.Y, 0f)
            * Matrix4x4.CreateScale(detail);

        var count = mesh.Base.Length;
        var total = count + _pieces.Sum(p => p.Places.Length) + _pieces.Where(ReplacesSkin).Sum(p => p.Shape.Base.Length);
        if (_corners.Length != total)
            (_corners, _colors) = (new Vector3[total], new Vector3[total]);
        if (_glow.Length != target.Base.Length)
            (_glow, _glowMirror) = (new float[target.Base.Length], new float[target.Base.Length]);
        var skin = target == mesh;
        var groups = skin ? _shown : SculptGroup.All;

        Array.Clear(_glow);
        Array.Clear(_glowMirror);
        if (brush is { } spot)
        {
            var radius = Settings.BrushSize * 0.001f;
            Vector3? facing = _tool == SculptTool.Grab || UsesGizmo ? null : target.FacingAt(spot, skin ? toViewer : Vector3.Normalize(_piece!.Place.Back(toViewer)));
            target.Weigh(_glow, spot, radius, facing, groups);
            if (Settings.Mirror)
                target.Weigh(_glowMirror, spot with { X = -spot.X }, radius, facing is { } f ? f with { X = -f.X } : null, groups);
        }

        var lit = _litBit >= 0 && _litBit < mesh.Pieces.Count ? mesh.Pieces[_litBit].Indices.ToHashSet() : null;
        var (current, normals, offsets) = (mesh.Current, mesh.Normals, mesh.Offsets);
        if (still != null)
        {
            if (_posedPlaces.Length != count)
                (_posedPlaces, _posedNormals) = (new Vector3[count], new Vector3[count]);
            still.Move(mesh, current, normals, _posedPlaces, _posedNormals);
            (current, normals) = (_posedPlaces, _posedNormals);
        }

        Parallel.For(0, (count + 4095) / 4096, block =>
        {
            for (var v = block * 4096; v < Math.Min(count, (block + 1) * 4096); v++)
            {
                _corners[v] = Vector3.Transform(current[v], view);
                var color = new Vector3(0.95f, 0.95f, 1f);
                if (_showChanges)
                    color = Vector3.Lerp(color, new Vector3(0.45f, 0.75f, 1f), MathF.Min(0.75f, offsets[v].Length() * 60f));
                if (_lit != default || lit != null)
                    color = (lit?.Contains(v) ?? (mesh.Groups[v] & _lit.Body) != 0) ? LitColor : color * Dimmed;
                if (skin)
                    color = BrushColor(color, MathF.Max(_glow[v], _glowMirror[v]));
                _colors[v] = color * (60f + 165f * MathF.Abs(Vector3.Dot(normals[v], toViewer)));
            }
        });

        var look = _configuration.UISettings.PolygonLook;
        _drawn.Clear();
        _looks.Clear();
        var hiddenNow = _hiddenBits.Aggregate(_hiddenBits.Count, (sum, bit) => sum ^ bit.GetHashCode());
        if (_splitFor != (mesh, hiddenNow))
        {
            _splitFor = (mesh, hiddenNow);
            _split = mesh.Models.Select((m, i) => SculptMesh.GroupOf(m.Group) is var of && of == SculptGroup.Body ? ([], [])
                : SeeThrough.Split(m, mesh.Joined[i], t => t >= m.TriangleParts.Length || !_hiddenBits.Contains((of, m.PartNames[m.TriangleParts[t]].Name)))).ToArray();
        }

        var replaced = (_fitPage ? _pieces : []).Where(ReplacesSkin).Select(p => SculptCheck.Replaces(p.Key)).ToHashSet();
        // Hair, a tail or ears from a mod are shown instead of your own, so they are not there twice.
        var ownHidden = _fitPage ? _pieces.Where(p => !p.Item.Hidden.Contains(p.Key)).Aggregate(SculptGroup.None, (all, p) => all | p.Replaces) : SculptGroup.None;
        for (var i = 0; i < mesh.Parts.Count; i++)
        {
            var (group, indices) = mesh.Parts[i];
            if (group == SculptGroup.Body && replaced.Contains(mesh.Models[i].Slot))
                continue;

            var show = (group & _shown) != 0 && (group & ownHidden) == 0;

            if (show)
            {
                if (group != SculptGroup.Body)
                    indices = _split[i].Joined;
                if (_split[i].Own.Length > 0)
                {
                    var (model, joined) = (mesh.Models[i], mesh.Joined[i]);
                    if (model.Screen.Length != joined.Length)
                        (model.Screen, model.Tones) = (new Vector3[joined.Length], new Vector3[joined.Length]);
                    for (var v = 0; v < joined.Length; v++)
                    {
                        // The color without its light, as the light on fur comes from the cards themselves.
                        var place = joined[v];
                        model.Screen[v] = _corners[place];
                        model.Tones[v] = _colors[place] / (60f + 165f * MathF.Abs(Vector3.Dot(normals[place], toViewer)));
                    }

                    model.UpdateShades();
                    _drawn.Add((model.Screen, PolygonLook.Simplify(_split[i].Own, v => model.Positions[v], look, group == SculptGroup.Face)));
                    _looks.Add(model);
                }

                _drawn.Add((_corners, PolygonLook.Simplify(indices, v => mesh.Base[v], look, group == SculptGroup.Face)));
                _looks.Add(null);
            }
        }

        if (_fitPage)
            DrawPieces(count, view, toViewer);

        while (_looks.Count < _drawn.Count)
            _looks.Add(null);
        _rasterizer.Render(width, height, _drawn, _colors, _looks, facets: look > 0);
        var image = _textures.CreateFromRaw(RawImageSpecification.Rgba32(width, height), _rasterizer.Pixels, "SculptViewer");
        _image?.Dispose();
        (_image, _imageKey, _imageView, _imageDetail) = (image, key, view, detail);
    }
}
