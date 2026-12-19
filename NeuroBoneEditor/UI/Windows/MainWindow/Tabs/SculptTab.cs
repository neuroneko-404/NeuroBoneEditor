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
        (SculptTool.Grab, "Grab", "Take hold of the skin and drag it where you want it."),
        (SculptTool.PullOut, "Pull out", "Hold the mouse on the skin to pull it outwards."),
        (SculptTool.PushIn, "Push in", "Hold the mouse on the skin to push it inwards."),
        (SculptTool.Smooth, "Smooth", "Softens bumps and edges. Small details of the body get softer too."),
        (SculptTool.Relax, "Relax", "Evens out skin that your sculpt stretched, without changing the shape much. Does nothing on untouched skin."),
        (SculptTool.Bridge, "Bridge", "Fills dips, so the skin goes straight across them. What sticks out stays as it is."),
        (SculptTool.Restore, "Restore", "Paints the original shape back.")
    ];

    private static readonly (SculptGroup Group, string Name)[] PartNames =
        [(SculptGroup.Body, "Body"), (SculptGroup.Face, "Face"), (SculptGroup.Ear, "Ears"), (SculptGroup.Tail, "Tail")];

    private readonly PluginConfiguration _configuration;
    private readonly SculptPresetStore _store;
    private readonly ClothesStore _clothes;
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
    private SculptGroup _shown = SculptGroup.All;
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
    private IDalamudTextureWrap? _image;
    private int _imageKey;
    private Matrix4x4 _imageView;
    private bool _drawFailed;

    public SculptTab(PluginConfiguration configuration, SculptPresetStore store, ClothesStore clothes, SculptLive live, ITextureProvider textures, Logger logger)
    {
        _configuration = configuration;
        _store = store;
        _clothes = clothes;
        _live = live;
        _textures = textures;
        _logger = logger;
    }

    public ReadOnlySpan<byte> Label
        => "Sculpt"u8;

    public MainTabType Identifier
        => MainTabType.Sculpt;

    private SculptSettings Settings
        => _store.Settings;

    public void Dispose()
    {
        FinishStroke();
        _image?.Dispose();
    }

    public void DrawContent()
    {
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
                _spot = -1;
                _frame = true;
                _drawFailed = false;
                OpenPreset();
            }
        }

        // Right after logging in the body may not be there yet, so keep asking now and then.
        if (_mesh == null && !_loading && Environment.TickCount64 >= _nextTry)
            LoadModels();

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
                DrawTools();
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
        using (Im.Color.Push(ImGuiColor.Text, new Vector4(1f, 0.45f, 0.45f, 1f)))
            Im.TextWrapped("EXPERIMENTAL: be extremely careful and make a backup first!"u8);
        Im.Line.Spacing();
        Im.TextWrapped("Sculpting is brand new and has barely been tested in the game. It can look wrong, and it could crash your game."u8);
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
            if (NeuroStyle.Button("Open Sculpt", "acceptWarning", NeuroStyle.Selected, new Vector2(220f * ImGuiHelpers.GlobalScale, NeuroStyle.TallButton)))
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
        var advanced = Settings.Advanced;
        if (CtrlHelper.Checkbox("Advanced", ref advanced))
        {
            Settings.Advanced = advanced;

            // Its buttons are out of sight now, so back to the skin.
            if (!advanced && _piece != null && !_moving && !_painting)
                Pick(null);
            _store.SaveSettings();
        }
        CtrlHelper.AddHoverText("Shows every tool and setting: fitting and saving apart from each other, the gap and tightness, moving and shaping single pieces, and more. Leave it off to keep it simple.");
        DrawPresets();
        DrawBrush();
        DrawLive();
        DrawParts();
        _hidingSeen = false;
        DrawItems();
        _hiding &= _hidingSeen;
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
        Settings.BrushSize = DrawSlider("Size", "##size", Settings.BrushSize, $"{Settings.BrushSize:F0} mm", 5f, 250f, "How far the brush reaches around the mouse.");
        if (_tool is SculptTool.PullOut or SculptTool.PushIn)
            Settings.PullSpeed = DrawSlider("Strength", "##speed", Settings.PullSpeed, $"{Settings.PullSpeed:F0} mm per second", 1f, 60f, "How fast the skin moves while you hold the mouse.");
        else if (_tool != SculptTool.Grab && !UsesGizmo)
            Settings.SmoothStrength = DrawSlider("Strength", "##strength", Settings.SmoothStrength, $"{Settings.SmoothStrength:F0} of 100", 1f, 100f, "How fast the brush works while you hold the mouse.");
        if (Settings.Advanced)
            Settings.Limit = DrawSlider("Limit", "##limit", Settings.Limit, $"{Settings.Limit:F0} mm", 5f, 150f, "The skin can not be moved further than this from where it started.");

        var mirror = Settings.Mirror;
        if (CtrlHelper.Checkbox("Mirror left and right", ref mirror))
        {
            Settings.Mirror = mirror;
            _store.SaveSettings();
        }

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

        using (Im.Disabled(target == null || _painting || _fitting || MovesWhole))
        {
            if (Im.Button("Start over##clear"u8, WideButton(1)) && target!.Clear())
                SaveShape();
        }
        CtrlHelper.AddHoverText("Back to the original shape. You can undo this.");

    }

    private void DrawParts()
    {
        if (!NeuroStyle.Fold(_configuration, "sculpt.view", "View", string.Empty, NeuroStyle.View))
            return;

        var half = WideButton(2);
        for (var i = 0; i < PartNames.Length; i++)
        {
            if (i % 2 == 1)
            {
                Im.Line.Same();
                Im.Cursor.X = half.X + Im.Style.ItemSpacing.X + Im.Style.WindowPadding.X;
            }

            var shown = (_shown & PartNames[i].Group) != 0;
            if (CtrlHelper.Checkbox($"{PartNames[i].Name}##part{i}", ref shown))
                _shown ^= PartNames[i].Group;
            CtrlHelper.AddHoverText("Hidden parts are also safe from the brush.");
        }

        CtrlHelper.Checkbox("Color what is changed", ref _showChanges);
        using (Im.Disabled(_loading))
        {
            if (Im.Button("Reload models##reload"u8, WideButton(1)))
                LoadModels();
        }
        CtrlHelper.AddHoverText("Load your body again after changing body mods. Your sculpt is put on the new body.");
    }

    private float DrawSlider(string name, string id, float value, string text, float low, float high, string help)
    {
        Im.Item.SetNextWidth(Im.ContentRegion.Available.X - Im.Font.CalculateSize("Strength"u8).X - Im.Style.ItemSpacing.X);
        Im.Slider(id, ref value, text, low, high);
        if (Im.Item.DeactivatedAfterEdit)
            _store.SaveSettings();
        CtrlHelper.AddHoverText(help);
        Im.Line.Same();
        Im.Text(name);
        return Math.Clamp(value, low, high);
    }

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

            var third = WideButton(3);
            if (NeuroStyle.Button("New", "new", NeuroStyle.View, third))
                _store.Add("My sculpt");
            CtrlHelper.AddHoverText("Start a new sculpt from the original shape.");
            Im.Line.Same();
            using (Im.Disabled(selected == null))
            {
                if (NeuroStyle.Button("Copy", "copy", NeuroStyle.Clipboard, third))
                    _store.Add($"{selected!.Name} copy", selected.Shape);
                CtrlHelper.AddHoverText("Make a copy of this sculpt, to try something without losing this one.");
                Im.Line.Same();
                if (DeleteButton("Delete", $"sculpt{selected?.Id}", third) && selected != null)
                {
                    if (Settings.Shown == selected.Id)
                        _live.HideSculpt();
                    _store.Remove(selected);
                }
                CtrlHelper.AddHoverText("Deletes this sculpt, after asking once more.");
            }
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
                _live.Show(preset, Settings.ShownClothes.Concat(clothesToShow.Select(c => c.Id)));
        }
        CtrlHelper.AddHoverText("Puts your sculpt and the clothes you changed here on your character. Wear those clothes in the game, with their mod turned on. Your character blinks for a moment, as the game has to load the new shape.");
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
        CtrlHelper.AddHoverText("Back to your normal body and clothes. Fits you saved into the mods of the open clothes are turned off too, not deleted. Your sculpt and saved clothes stay saved.");

        if (preset == null && clothesToShow.Count == 0)
            NeuroStyle.Note("Nothing to show yet: sculpt something, or load clothes and press the Fit button.");

        if (_live.Status.Length > 0)
            Im.TextWrapped($"{_live.Status}");
        if (!Settings.Advanced || !Im.Tree.Header("Settings##live"u8))
            return;

        var update = Settings.UpdateAfterStroke;
        if (CtrlHelper.Checkbox("Update after every stroke", ref update))
        {
            Settings.UpdateAfterStroke = update;
            _store.SaveSettings();
        }
        CtrlHelper.AddHoverText("Only while the sculpt is on your character. It blinks every time.");

        var follow = Settings.ClothesFollow;
        if (CtrlHelper.Checkbox("Clothes follow", ref follow))
        {
            Settings.ClothesFollow = follow;
            _store.SaveSettings();
            if (_live.IsShown)
                _live.Refresh();
        }
        CtrlHelper.AddHoverText("Clothes on the sculpted skin move along with it. Without this, the sculpt only shows on bare body parts.");

        var restart = Settings.ShowAfterRestart;
        if (CtrlHelper.Checkbox("Put on again after a restart", ref restart))
        {
            Settings.ShowAfterRestart = restart;
            _store.SaveSettings();
        }
    }

    private void LoadModels()
    {
        if (_loading || _painting)
            return;

        _nextTry = Environment.TickCount64 + 3000;
        _loading = true;
        _message = "Loading your body...";
        try
        {
            if (_live.FindSources(out var problem) is not { } sources)
            {
                _loading = false;
                _message = problem;
                return;
            }

            _sources = sources;

            Task.Run(() =>
            {
                try
                {
                    var (parts, status) = ModelMeshLoader.Load(sources.Worn, sources.Body, _live.ReadFile, sources.Deformer, sources.Race, sources.BoneParents);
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
            _live.Show(preset);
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
            dl.Shape.RectangleFilled(min, max, new Rgba32(22, 18, 28, 255), 4f * scale);
            if (_mesh != null && !_drawFailed)
            {
                try
                {
                    DrawScene(_mesh, min, max, mouse, delta, hovered, pressed);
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
            Im.Text(MovesWhole ? $"Drag in the corner to move the {_piece!.Label}. Hold Shift for small steps." : Tools.First(t => t.Tool == _tool).Help);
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
        if (UsesGizmo)
        {
            _gizmo.Mode = _tool == SculptTool.Move ? PoseGizmoMode.Position : _tool == SculptTool.Rotate ? PoseGizmoMode.Rotation : PoseGizmoMode.Scale;
            _gizmo.Place(min, max, MovesWhole ? _piece!.Place.Turn : Quaternion.Identity, BoneEditorPanel.MeshViewMatrix(Vector3.Zero, _yaw, _pitch));
        }

        var overGizmo = UsesGizmo && _gizmo.IsOver(mouse);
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
        if (hovered && !_painting && !_moving)
        {
            if (Im.Mouse.IsDown(MouseButton.Right))
                _pan += delta;
            var wheel = Im.Io.MouseWheel;
            if (wheel != 0)
                _scale = Math.Clamp(_scale * MathF.Pow(1.12f, wheel), 30f, 30000f);
        }

        // Where the mouse touches the skin, taken from the last picture.
        var place = mouse - min;
        var toViewer = ToViewer();
        Vector3? hit = null;
        if ((hovered || _painting) && _image != null && Matrix4x4.Invert(_imageView, out var back))
        {
            if (_rasterizer.DepthAt((int)place.X, (int)place.Y) is { } depth)
                hit = Vector3.Transform(new Vector3(place, depth), back);

            if (_hiding && _pieces.Count > 0 && !_painting)
            {
                PointAtPart(hovered ? hit : null, pressed && !Im.Io.KeyAlt);
                if (_pointed.Piece != null || pressed && hit != null)
                    pressed = false;
                hit = null;
            }

            // A piece is shaped as it was before it was moved, so find the same spot there.
            if (hit is { } seen && _shaping && _piece != null)
                hit = _piece.SpotAt(seen, toViewer, MathF.Max(0.03f, Settings.BrushSize * 0.001f), out var there) >= 0 ? there : null;
            if (_shaping && _piece != null)
                toViewer = Vector3.Normalize(_piece.Place.Back(toViewer));

            if (pressed)
            {
                if (hit is { } start && !Im.Io.KeyAlt && !_loading && !_fitting && !MovesWhole && !(_shaping && _loadingItems))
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
                Paint(target, hit, delta, back, toViewer, groups);
            }
        }

        var brush = _painting && _tool == SculptTool.Grab ? _lastHit + _grabMove : hit;
        if (MovesWhole)
            brush = null;
        else if (UsesGizmo && _spot >= 0)
            brush = target.Current[_spot];
        else if (_turning || overGizmo)
            brush = null;
        UpdateItems(mesh);
        Render(mesh, width, height, size, brush, ToViewer());
        if (_image != null)
            Im.Window.DrawList.Image(_image.Id, min, min + new Vector2(width, height));

        if (UsesGizmo)
            _gizmo.Draw(mouse, hovered, MovesWhole || _spot >= 0);
        if (hit != null && !_turning && !overGizmo && !_gizmo.IsDragging && !MovesWhole)
            Im.Window.DrawList.Shape.Circle(mouse, MathF.Max(3f, Settings.BrushSize * 0.001f * _scale), new Rgba32(255, 153, 204, 200), 1.5f * ImGuiHelpers.GlobalScale);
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
        for (var v = 0; v < mesh.Base.Length; v++)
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
        var key = hash.ToHashCode();
        if (_image != null && key == _imageKey)
            return;

        var view = BoneEditorPanel.MeshViewMatrix(_center, _yaw, _pitch)
            * Matrix4x4.CreateScale(_scale, -_scale, _scale)
            * Matrix4x4.CreateTranslation(size.X * 0.5f + _pan.X, size.Y * 0.5f + _pan.Y, 0f);

        var count = mesh.Base.Length;
        var total = count + _pieces.Sum(p => p.Places.Length);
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

        var (current, normals, offsets) = (mesh.Current, mesh.Normals, mesh.Offsets);
        Parallel.For(0, (count + 4095) / 4096, block =>
        {
            for (var v = block * 4096; v < Math.Min(count, (block + 1) * 4096); v++)
            {
                _corners[v] = Vector3.Transform(current[v], view);
                var color = new Vector3(0.95f, 0.95f, 1f);
                if (_showChanges)
                    color = Vector3.Lerp(color, new Vector3(0.45f, 0.75f, 1f), MathF.Min(0.75f, offsets[v].Length() * 60f));
                if (skin)
                    color = Vector3.Lerp(color, new Vector3(1f, 0.45f, 0.75f), MathF.Max(_glow[v], _glowMirror[v]) * 0.8f);
                _colors[v] = color * (60f + 165f * MathF.Abs(Vector3.Dot(normals[v], toViewer)));
            }
        });

        _drawn.Clear();
        foreach (var (group, indices) in mesh.Parts)
        {
            if ((group & _shown) != 0)
                _drawn.Add((_corners, indices));
        }

        DrawPieces(count, view, toViewer);

        _rasterizer.Render(width, height, _drawn, _colors);
        var image = _textures.CreateFromRaw(RawImageSpecification.Rgba32(width, height), _rasterizer.Pixels, "SculptViewer");
        _image?.Dispose();
        (_image, _imageKey, _imageView) = (image, key, view);
    }
}
