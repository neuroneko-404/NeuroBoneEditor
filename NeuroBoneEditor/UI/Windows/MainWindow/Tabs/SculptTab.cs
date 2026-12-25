using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using NeuroBoneEditor.Armatures.Services;
using NeuroBoneEditor.Configuration.Data;
using System.Threading.Tasks;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Features.Posing;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.Game.Services;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.Templates.Data;
using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>Shape the skin of the character with brushes. Presets and brushes on the left, the model on the right.</summary>
public sealed partial class SculptTab : ITab<MainTabType>, IDisposable
{
    private static readonly (string Title, (SculptTool Tool, string Name, FontAwesomeIcon Icon, string Help)[] Tools)[] ToolGroups =
    [
        ("Shape",
        [
            (SculptTool.PullOut, "Pull out", FontAwesomeIcon.ArrowUp, "Hold the mouse on the skin to pull it outwards."),
            (SculptTool.PushIn, "Push in", FontAwesomeIcon.ArrowDown, "Hold the mouse on the skin to push it inwards."),
            (SculptTool.Grab, "Grab", FontAwesomeIcon.HandRock, "Take hold of the skin and drag it where you want it. The skin around it follows softly.\nScroll while you drag to take more or less along.\nBlender calls this proportional editing."),
            (SculptTool.Puff, "Puff", FontAwesomeIcon.Cloud, "Blows the skin up in every direction, so it gets round and full.\nHold Ctrl to make it thinner."),
            (SculptTool.Crease, "Crease", FontAwesomeIcon.PenNib, "Draws a sharp, deep line, such as a fold in the skin. A small brush works best.\nHold Ctrl to draw a raised line."),
            (SculptTool.Pinch, "Pinch", FontAwesomeIcon.CompressArrowsAlt, "Pulls the skin together, for a sharper line. Draw along the line you want, such as a collarbone."),
            (SculptTool.Flatten, "Flatten", FontAwesomeIcon.GripLines, "Makes bumps and dips under the brush flat."),
            (SculptTool.Bridge, "Bridge", FontAwesomeIcon.Archway, "Fills dips, so the skin goes straight across them. What sticks out stays as it is.")
        ]),
        ("Clean up",
        [
            (SculptTool.Smooth, "Smooth", FontAwesomeIcon.Water, "Softens bumps and edges. Small details of the body get softer too."),
            (SculptTool.Relax, "Relax", FontAwesomeIcon.Feather, "Evens out skin that your sculpt stretched, without changing the shape much. Does nothing on untouched skin."),
            (SculptTool.Restore, "Restore", FontAwesomeIcon.Eraser, "Paints the original shape back.")
        ]),
        ("Protect",
        [
            (SculptTool.Protect, "Protect", FontAwesomeIcon.ShieldAlt, "Paint over skin that has to stay as it is. It turns dark green, and no brush can change it.\nHold Ctrl to paint it away again.")
        ]),
        ("With arrows",
        [
            (SculptTool.Move, "Move", FontAwesomeIcon.ArrowsAlt, "Click a spot on the skin, then drag the arrows in the corner to move it."),
            (SculptTool.Rotate, "Rotate", FontAwesomeIcon.SyncAlt, "Click a spot on the skin, then drag the rings in the corner to turn it."),
            (SculptTool.Scale, "Scale", FontAwesomeIcon.ExpandArrowsAlt, "Click a spot on the skin, then drag in the corner to make it bigger or smaller. The middle does all directions at once.")
        ])
    ];

    /// <summary>A brush: its picture with the name below it.</summary>
    private static bool ToolTile(string name, FontAwesomeIcon icon, bool selected, Vector2 size, Vector4 color)
    {
        var clicked = NeuroStyle.Button(string.Empty, $"tool{name}", selected ? NeuroStyle.Selected : NeuroStyle.Choice, size);
        var (min, max) = (Im.Item.Bounds.Minimum, Im.Item.Bounds.Maximum);
        var middle = (min.X + max.X) * 0.5f;
        NeuroList.Icon(icon, new Vector2(middle, min.Y + size.Y * 0.32f), selected ? NeuroStyle.Selected : color);
        var text = Im.Font.CalculateSize(name);
        var on = NeuroStyle.TextOn(selected ? NeuroStyle.Selected : NeuroStyle.Choice);
        Im.Window.DrawList.Text(new Vector2(middle - text.X * 0.5f, max.Y - text.Y - 4f * ImGuiHelpers.GlobalScale), new Rgba32((byte)(on.X * 255), (byte)(on.Y * 255), (byte)(on.Z * 255), (byte)(255 * Im.Style.Alpha)), $"{name}");
        return clicked;
    }

    private static readonly (SculptGroup Group, string Name)[] PartNames =
        [(SculptGroup.Body, "Body"), (SculptGroup.Face, "Face"), (SculptGroup.Ear, "Ears"), (SculptGroup.Tail, "Tail"), (SculptGroup.Hair, "Hair")];

    private readonly PluginConfiguration _configuration;
    private readonly SculptPresetStore _store;

    private readonly SculptLive _live;
    private readonly ArmatureManager _armatures;
    private readonly GameObjectService _gameObjects;
    private readonly TemplateManager _templates;
    private readonly TemplateEditorManager _templateEditor;
    private readonly ITextureProvider _textures;
    private readonly Logger _logger;

    private SculptMesh? _mesh;
    private volatile Tuple<SculptMesh?, string>? _loaded;
    private bool _loading;
    private long _nextTry;
    private string _message = string.Empty;
    private Guid _openPreset;

    private SculptTool _tool = SculptTool.PullOut;
    private SculptGroup _shown = SculptGroup.All & ~SculptGroup.Hair;

    /// <summary>The part of the body the mouse points at in a list, to light up in the view.</summary>
    private SculptGroup _lit;

    private SculptLive.Sources? _sources;

    /// <summary>Pieces of the head and tail that are hidden in the view, by name so they stay hidden when the body is loaded again.</summary>
    private readonly HashSet<(SculptGroup, string)> _hiddenBits = [];
    private int _litBit = -1;
    private static readonly Vector3 LitColor = new(0.95f, 0.60f, 0.80f);
    private const float Dimmed = 0.55f;

    /// <summary>Skin that is protected from brushes.</summary>
    private static readonly Vector3 SafeColor = new(0.20f, 0.42f, 0.36f);
    private bool _showUntouched;
    private bool _showChanges = true;

    private float _yaw;
    private float _pitch = 0.1f;
    private float _scale = 400f;
    // Where the view was put when it was framed, and whether the ruler was there then.
    private Vector2 _framedPan;
    private bool _framedRuler;
    private Vector3 _center;
    private Vector2 _pan;
    private bool _frame = true;
    private Vector2 _framedSize;
    private float _framedScale;
    private Vector2 _lastMouse;
    private bool _turning;
    private bool _painting;
    private Vector3 _lastHit;
    private Vector3 _grabMove;
    private bool _smoothing;

    // Move, Rotate and Scale work on a spot that stays picked.
    private readonly PoseGizmo _gizmo = new();
    private int _spot = -1;

    /// <summary>Whether clicks pick a whole object, such as one ear, instead of using a brush.</summary>
    private bool _wholeMode;

    /// <summary>The whole objects that were picked: which spots move together. Null when there are none.</summary>
    private bool[]? _picked;

    /// <summary>The object the mouse is on, in whole part mode.</summary>
    private int[]? _pointed;
    private Vector3? _pointedAt;
    private int _pickedVersion;

    private void SetMode(bool whole)
    {
        if (_wholeMode == whole)
            return;

        LetGo();
        (_wholeMode, _spot, _pointed, _pointedAt) = (whole, -1, null, null);
        // Every tool of the whole part mode is an arrow tool, and brushing starts with a real brush.
        _tool = whole ? SculptTool.Move : SculptTool.PullOut;
    }

    /// <summary>Finds what the mouse is on, to light it up before it is clicked.</summary>
    private void PointAt(SculptMesh mesh, Vector3? place, SculptGroup groups)
    {
        if (place == _pointedAt)
            return;

        var found = place is { } at ? mesh.ObjectAt(at, groups) : null;
        if (found != _pointed)
            _pickedVersion++;
        (_pointed, _pointedAt) = (found, place);
    }

    /// <summary>Picks a whole object to move.</summary>
    /// <param name="add">Together with what was picked already, or not any more if it was one of those.</param>
    private void PickObject(SculptMesh mesh, Vector3 place, SculptGroup groups, bool add)
    {
        if (mesh.ObjectAt(place, groups) is { Length: > 0 } found)
            PickSpots(mesh, found, add);
    }

    /// <summary>Picks a whole part, such as an ear. With add it is put with those that were picked, or taken out again.</summary>
    private void PickSpots(SculptMesh mesh, int[] found, bool add)
    {
        SetMode(true);
        if (!add)
            LetGo();
        var now = _picked is { } old && old.Length == mesh.Base.Length ? (bool[])old.Clone() : new bool[mesh.Base.Length];
        var on = !Array.TrueForAll(found, v => now[v]);
        foreach (var v in found)
            now[v] = on;
        _spot = Array.IndexOf(now, true);
        (_picked, _pickedVersion) = (_spot < 0 ? null : now, _pickedVersion + 1);
    }

    private void LetGo()
    {
        if (_picked != null)
            (_picked, _spot, _pickedVersion) = (null, -1, _pickedVersion + 1);
    }
    private Vector3 _turned;
    private Vector3 _grown;

    private bool UsesGizmo
        => _tool is SculptTool.Move or SculptTool.Rotate or SculptTool.Scale;

    private const float StrokeDetail = 0.6f;
    private bool _drawFailed;

    public SculptTab(PluginConfiguration configuration, SculptPresetStore store, SculptLive live, ArmatureManager armatures, GameObjectService gameObjects, TemplateManager templates, TemplateEditorManager templateEditor, ITextureProvider textures, Logger logger,
        IDalamudPluginInterface pi, IDataManager data, IFramework framework)
    {
        _real = new BodyColors(pi, data, framework, logger);
        _configuration = configuration;
        _store = store;
        _live = live;
        (_armatures, _gameObjects, _templates, _templateEditor) = (armatures, gameObjects, templates, templateEditor);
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
        DisposePictures();
        _real.Dispose();
        _store.FinishSaving();
    }

    public void DrawContent()
        => DrawPage();

    /// <summary>The whole page. First takes the models that were loaded in the background.</summary>
    private void DrawPage()
    {
        if (_loaded is { } loaded)
        {
            _loaded = null;
            _loading = false;
            _message = loaded.Item2;
            if (loaded.Item1 != null)
            {
                _mesh = loaded.Item1;
                _mesh.Hide(_hiddenBits);
                LetGo();
                _spot = -1;
                _frame |= !_keepView;
                _drawFailed = false;
                // The bones and the head of the character can be others now.
                _still = null;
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
        TakeOpened();
        SaveBrushSize();
        if (_mesh != null && !_loading && _openPreset != (_store.Selected?.Id ?? Guid.Empty))
            OpenPreset();
        if (_store.TakeSaveFailed())
            _message = "Saving the sculpt failed, see the log.";

        using var style = Im.Style.Push(ImStyleSingle.FrameRounding, 6f * ImGuiHelpers.GlobalScale)
            .Push(ImStyleDouble.ButtonTextAlign, new Vector2(0.5f, 0.5f));
        var available = Im.ContentRegion.Available;
        var width = MathF.Min(NeuroStyle.RoomFor(38, 280f), available.X * 0.45f);
        using (var tools = Im.Child.Begin("sculptTools"u8, new Vector2(width, available.Y), true))
        {
            if (tools)
            {
                var line = Im.Font.CalculateSize("X"u8).Y;
                var below = NeuroStyle.TallButton + 3 * line + 5 * Im.Style.ItemSpacing.Y;
                using (var scroll = Im.Child.Begin("sculptScroll"u8, new Vector2(0, MathF.Max(80f, Im.ContentRegion.Available.Y - below))))
                {
                    if (scroll)
                        DrawTools();
                }

                Im.Separator();
                DrawShow();
            }
        }

        Im.Line.Same();
        using var view = Im.Child.Begin("sculptView"u8, new Vector2(0, available.Y), true);
        if (view)
            DrawView();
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
    }

    private void DrawAdvanced()
    {
        var advanced = Settings.Advanced;
        if (CtrlHelper.Checkbox("Advanced", ref advanced))
        {
            Settings.Advanced = advanced;
            _store.SaveSettings();
        }
        CtrlHelper.AddHoverText("Off: only the buttons most people need.\nOn: shows everything, such as the limit of the brushes.\n\nNew here? Leave it off. You can switch at any time and nothing gets lost.");
    }

    /// <summary>The brushes, or moving a whole part.</summary>
    private void DrawBrush()
    {
        if (!NeuroStyle.Fold(_configuration, "sculpt.brush", "Brush", string.Empty, NeuroStyle.Selected))
            return;

        var half = WideButton(2);
        using (Im.Disabled(_painting))
        {
            if (NeuroStyle.Button("Brush", "modebrush", _wholeMode ? NeuroStyle.Choice : NeuroStyle.Selected, half))
                SetMode(false);
            CtrlHelper.AddHoverText("Shape the skin with a round brush: pull out, push in, smooth and more.");
            Im.Line.Same();
            if (NeuroStyle.Button("Whole part", "modewhole", _wholeMode ? NeuroStyle.Selected : NeuroStyle.Choice, half))
                SetMode(true);
            CtrlHelper.AddHoverText("Move, rotate or scale one whole thing, such as one ear, a horn or the tail.\nThe rest stays where it is.");
        }

        Im.Line.Spacing();
        if (_wholeMode)
            NeuroStyle.Note(_picked == null ? "Point at an ear, horn or tail: it lights up. Click to pick it." : "Drag in the corner to change what is pink. Ctrl+click adds more to it, or takes it out again.");
        if (_wholeMode && !_loading && _mesh is { } whole && (_shown & SculptGroup.Tail) != 0 && whole.EarsAndTail() is { Ears.Length: > 0 } both)
        {
            using (Im.Disabled(_painting))
            {
                foreach (var (name, spots) in new[] { ("Left ear", both.Left), ("Right ear", both.Right), ("Both ears", both.Ears), ("Whole tail", both.Tail) })
                {
                    if (spots.Length == 0)
                        continue;

                    if (name is "Right ear" or "Whole tail")
                        Im.Line.Same();
                    var isPicked = _picked is { } now && now.Length == whole.Base.Length && Array.TrueForAll(spots, v => now[v]);
                    if (NeuroStyle.Button(name, $"set{name}", isPicked ? NeuroStyle.Selected : NeuroStyle.Choice, half))
                        PickSpots(whole, spots, Im.Io.KeyControl);
                    CtrlHelper.AddHoverText(name == "Whole tail" ? "Picks everything of the tail, with its bows and beads. The ears stay where they are."
                        : name == "Both ears" ? "Picks both ears. The tail stays where it is."
                        : "Picks everything on this ear, with its fur, bows and piercings.\nLeft and right are those of your character.");
                }
            }
        }

        var tile = WideButton(3) with { Y = Im.Font.CalculateSize("X"u8).Y * 2f + 14f * ImGuiHelpers.GlobalScale };
        foreach (var (title, tools) in ToolGroups)
        {
            // A whole ear or tail can only be moved, turned and sized.
            if (_wholeMode && tools[0].Tool != SculptTool.Move)
                continue;

            if (!_wholeMode)
                NeuroStyle.Note(title);
            for (var i = 0; i < tools.Length; i++)
            {
                if (i % 3 != 0)
                    Im.Line.Same();
                var (tool, name, icon, help) = tools[i];
                if (ToolTile(name, icon, tool == _tool, tile, ColorOf(tools[0].Tool)) && !_painting)
                    _tool = tool;
                CtrlHelper.AddHoverText(_wholeMode ? $"{name} what you picked, with the arrows in the corner of the view." : help);
            }

            if (tools[0].Tool == SculptTool.Protect)
                DrawProtectButtons(tile);
        }

        Im.Line.Spacing();
        if (!_wholeMode)
            DrawBrushSettings();

        var target = _mesh;
        using (Im.Disabled(target == null || _loading || _painting))
        {
            if (NeuroStyle.Button("Reset this sculpt", "clear", NeuroStyle.Choice, WideButton(1)) && target!.Clear())
                SaveShape();
        }
        CtrlHelper.AddHoverText("Removes all sculpting from what you are working on now.\nPressed it by accident? Use Undo.");

    }

    /// <summary>The two buttons next to Protect: the other way round, and nothing protected.</summary>
    private void DrawProtectButtons(Vector2 tile)
    {
        using var busy = Im.Disabled(_loading || _painting || _mesh == null);
        Im.Line.Same();
        if (ToolTile("Swap", FontAwesomeIcon.ExchangeAlt, false, tile, NeuroStyle.Peach))
            _mesh?.SwapProtected();
        CtrlHelper.AddHoverText("Protects everything that is not protected now, and lets the rest go.\nHandy to change only one small area: paint that area, then press this.");
        Im.Line.Same();
        if (ToolTile("Clear", FontAwesomeIcon.Times, false, tile, NeuroStyle.Peach))
            _mesh?.ProtectNothing();
        CtrlHelper.AddHoverText("Protects nothing any more. Your sculpt stays as it is.");
    }

    /// <summary>Every group of brushes has pictures of its own color.</summary>
    private static Vector4 ColorOf(SculptTool first)
        => first switch
        {
            SculptTool.Protect => NeuroStyle.Peach,
            SculptTool.Move => NeuroStyle.Clipboard,
            SculptTool.PullOut => NeuroStyle.Choice,
            _ => NeuroStyle.View,
        };

    private static bool MovesByDistance(SculptTool tool)
        => tool is SculptTool.PullOut or SculptTool.PushIn or SculptTool.Puff or SculptTool.Crease;

    /// <summary>The sliders of the picked brush.</summary>
    private void DrawBrushSettings()
    {
        Settings.BrushSize = DrawSlider("Size", "##size", Settings.BrushSize, $"{Settings.BrushSize:F0} mm", 5f, 250f, "How big the brush is. The circle in the view shows it.\nHigher: changes a wide area softly.\nLower: only changes a small detail.");
        if (MovesByDistance(_tool))
            Settings.PullSpeed = DrawSlider("Strength", "##speed", Settings.PullSpeed, $"{Settings.PullSpeed:F0} mm per second", 1f, 60f, "How fast the skin moves while you hold the mouse.\nHigher: big changes quickly.\nLower: slower and easier to control. Start low if you are new to this.");
        else if (_tool != SculptTool.Grab && !UsesGizmo)
            Settings.SmoothStrength = DrawSlider("Strength", "##strength", Settings.SmoothStrength, $"{Settings.SmoothStrength:F0} of 100", 1f, 100f, "How strongly the brush works while you hold the mouse.\nHigher: you see the change right away.\nLower: small steps, easier to stop in time.");
        Settings.Hardness = DrawSlider("Edge", "##edge", Settings.Hardness, Settings.Hardness < 1f ? "soft" : $"{Settings.Hardness:F0} of 100 hard", 0f, 100f, "How the brush fades out.\nSoft: for big round shapes.\nHard: works up to its edge, for small details.");
        if (_mesh is { AtLimit: true })
        {
            using (Im.Color.Push(ImGuiColor.Text, NeuroStyle.Wrong))
                Im.TextWrapped($"The skin stops here: the Limit is {Settings.Limit:F0} mm. Make it higher to go further.");
        }

        if (Settings.Advanced || _mesh is { AtLimit: true })
            Settings.Limit = DrawSlider("Limit", "##limit", Settings.Limit, $"{Settings.Limit:F0} mm", 5f, 150f, "A safety stop: skin can never move further than this from where it started.\nHigher: allows bigger shapes, but they can look stretched.\nLower: keeps you close to the original body.");

        var mirror = Settings.Mirror;
        if (CtrlHelper.Checkbox("Mirror left and right", ref mirror))
        {
            Settings.Mirror = mirror;
            _store.SaveSettings();
        }
        CtrlHelper.AddHoverText("On: what you do on one side also happens on the other side, so both stay the same.\nOff: only the side you touch changes.");
    }

    private void DrawBodyToggle(int i)
    {
        var shown = (_shown & PartNames[i].Group) != 0;
        if (CtrlHelper.Checkbox($"{PartNames[i].Name}##part{i}", ref shown))
            _shown ^= PartNames[i].Group;
        if (Im.Item.Hovered())
            _lit = PartNames[i].Group;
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

    /// <summary>What the view shows.</summary>
    private void DrawParts()
    {
        if (!NeuroStyle.Fold(_configuration, "sculpt.view", "View", string.Empty, NeuroStyle.View))
            return;

        ViewerPartsMenu.DrawPolygonSlider(_configuration, Im.ContentRegion.Available.X);
        CtrlHelper.Checkbox("Color what is changed", ref _showChanges);
        using (Im.Disabled(_loading))
        {
            if (NeuroStyle.Button("Reload models", "reload", NeuroStyle.Choice, WideButton(1)))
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

    /// <summary>The saved sculpts: picking, renaming and the menu.</summary>
    private void DrawPresets()
    {
        if (!NeuroStyle.Fold(_configuration, "sculpt.preset", "Sculpt preset", string.Empty, NeuroStyle.Clipboard))
            return;

        var selected = _store.Selected;
        using (Im.Disabled(_painting))
        {
            var small = NeuroStyle.RoomFor(4, 54f);
            Im.Item.SetNextWidth(MathF.Max(60f, Im.ContentRegion.Available.X - 2 * (small + Im.Style.ItemSpacing.X)));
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

            Im.Line.Same();
            using (Im.Disabled(selected == null))
            {
                if (NeuroStyle.Button("Save", "save", NeuroStyle.Action, new Vector2(small, 0)))
                {
                    _savedAt = _store.Save(selected!) ? Environment.TickCount64 : 0;
                    _message = _savedAt == 0 ? "Saving the sculpt failed, see the log." : string.Empty;
                }
            }
            CtrlHelper.AddHoverText("Saves this sculpt now.\nEvery stroke is saved by itself too, so you never lose anything.");
            Im.Line.Same();
            if (NeuroStyle.Button("More", "more", NeuroStyle.Choice, new Vector2(small, 0)))
                Im.Popup.Open("##sculptmore"u8);
            CtrlHelper.AddHoverText("New sculpt, copy, rename and delete.");
            DrawPresetMenu(selected);

            if (Environment.TickCount64 - _savedAt < 3000)
                NeuroStyle.Note($"Saved: {selected?.Name}");
        }

        if (_store.Selected == null)
            Im.TextWrapped("Just start painting. Your first sculpt is made for you."u8);
    }

    /// <summary>What can be done with sculpts: new, copy, delete.</summary>
    private void DrawPresetMenu(SculptPreset? selected)
    {
        using var menu = Im.Popup.Begin("##sculptmore"u8);
        if (!menu)
            return;

        var wide = new Vector2(220f * ImGuiHelpers.GlobalScale, 0);
        if (NeuroStyle.Button("New sculpt", "new", NeuroStyle.View, wide))
        {
            _store.Add("My sculpt");
            Im.Popup.CloseCurrent();
        }
        CtrlHelper.AddHoverText("Starts a new, empty sculpt.\nThe one you have now stays saved in the list.");
        if (selected == null)
            return;

        if (NeuroStyle.Button("Copy this sculpt", "copy", NeuroStyle.Clipboard, wide))
        {
            _store.Add($"{selected.Name} copy", selected.Shape);
            Im.Popup.CloseCurrent();
        }
        CtrlHelper.AddHoverText("Makes a copy of this sculpt and opens it.\nUse it to try something without losing what you have.");

        using (Im.Id.Push(selected.Id.ToString()))
        {
            var name = selected.Name;
            NeuroStyle.Note("Name");
            Im.Item.SetNextWidth(wide.X);
            if (Im.Input.Text("##name"u8, ref name, "Name..."u8, maxLength: 64))
                selected.Name = name;
            if (Im.Item.DeactivatedAfterEdit)
                _store.Save(selected);
        }

        Im.Line.Spacing();
        if (DeleteButton("Delete this sculpt", $"sculpt{selected.Id}", wide))
        {
            if (Settings.Shown == selected.Id)
                _live.HideSculpt();
            _store.Remove(selected);
            Im.Popup.CloseCurrent();
        }
        CtrlHelper.AddHoverText("Deletes this sculpt for good. Click twice, or Ctrl+click.");
    }

    /// <summary>Always at the bottom of the panel: this is what puts the sculpt on in the game.</summary>
    private void DrawShow()
    {
        var preset = _store.Selected;
        var shown = preset != null && Settings.Shown == preset.Id;
        // Measured once: after the first button there is less room left.
        var half = WideButton(2) with { Y = NeuroStyle.TallButton };
        using (Im.Disabled(preset == null || _painting))
        {
            if (NeuroStyle.Button(shown ? "Update" : "Show on me", "show", NeuroStyle.Action, half))
            {
                _live.Show(preset!);
                _watch.Reset();
            }
        }
        CtrlHelper.AddHoverText("Puts your sculpt on your character in the game.\nUntil you press this, only the 3D view changes.\n\nYour character blinks for a moment. That is normal.\n\nOther players see it too if you are synced with them (Lightless, PlayerSync and others). That can take a minute.");
        Im.Line.Same();
        using (Im.Disabled(Settings.Shown == Guid.Empty && !_live.IsShown))
        {
            if (NeuroStyle.Button("Back to normal", "hide", NeuroStyle.Choice, half))
                _live.Hide();
        }
        CtrlHelper.AddHoverText("Gives your character its normal body back in the game. Use this if something looks wrong.\n\nNothing is deleted: your sculpts stay here.");

        if (preset != null && Settings.Shown == preset.Id && _live.IsBehind(preset))
            NeuroStyle.Note("You changed your sculpt. Press Update to see it in the game.");
        else if (!shown && preset != null)
            NeuroStyle.Note("Sculpting only changes the 3D view. Press Show on me to see it in the game.");
        if (preset == null)
            NeuroStyle.Note("Nothing to show yet: sculpt something first.");

        if (_live.Status.Length > 0)
            Im.TextWrapped($"{_live.Status}");
    }

    /// <summary>The extra settings for the sculpt on the character in the game.</summary>
    private void DrawLive()
    {
        if (!Settings.Advanced || !NeuroStyle.Fold(_configuration, "sculpt.live", "On my character", string.Empty, NeuroStyle.Selected))
            return;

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

    /// <summary>What the body in the view was loaded from. <see cref="_sources"/> can be newer.</summary>
    private SculptLive.Sources? _shownFrom;

    /// <summary>
    /// Loads the body again when the character got another one, such as when mods are put on a moment after logging in.
    /// Only if it really is another one, and never while something is being changed here.
    /// </summary>
    private void CheckModels()
    {
        if (_mesh == null || _sources is not { } old || _loading || _painting || _gizmo.IsDragging || Im.Mouse.IsDown(MouseButton.Left))
            return;

        try
        {
            // This asks Penumbra too, and that can be off for a moment.
            if (!_watch.ShouldLoad(_live.ModelsKey))
                return;

            _watch.Started();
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

        var shown = _live.ReadShownParts();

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

            var preset = _store.Selected;
            _sources = _shownFrom = sources;
            _watch.ShouldLoad(_live.ModelsKey);
            _watch.Started();

            Task.Run(() =>
            {
                try
                {
                    var (parts, status) = ModelMeshLoader.Load(sources.Worn, sources.Body, _live.ReadFile, sources.Deformer, sources.Race, sources.BoneParents, sources.Files, shown: shown);
                    var mesh = new SculptMesh(parts);
                    mesh.Prepare();
                    try
                    {
                        mesh.Load(SculptField.Unpack(preset?.Shape ?? string.Empty));
                        _preparedWith = (mesh, preset?.Id ?? Guid.Empty);
                    }
                    catch (Exception)
                    {
                        // Opened again below, which tells what is wrong with it.
                        _preparedWith = null;
                    }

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

    // The body and the sculpt that was put on it while it was loaded.
    private (SculptMesh Mesh, Guid Preset)? _preparedWith;

    // A sculpt that is being opened in the background. No brush can be used meanwhile, the same as when the body is loading.
    private (Guid Preset, Task<(Vector3[] Offsets, SculptPoint[] Elsewhere)> Found)? _opening;

    /// <summary>Puts the picked sculpt on the body in the view. If that was already done in the background, that one is used.</summary>
    private void OpenPreset()
    {
        _openPreset = _store.Selected?.Id ?? Guid.Empty;
        if (_preparedWith is { } prepared && prepared.Mesh == _mesh && prepared.Preset == _openPreset)
        {
            _preparedWith = null;
            return;
        }

        var (mesh, preset) = (_mesh!, _store.Selected);
        _preparedWith = null;
        _loading = true;
        _opening = (_openPreset, Task.Run(() =>
        {
            var points = SculptField.Unpack(preset?.Shape ?? string.Empty);
            return (mesh.FindOffsets(points), mesh.Elsewhere(points));
        }));
    }

    /// <summary>Puts a sculpt in the view once it was read in the background.</summary>
    private void TakeOpened()
    {
        if (_opening is not { Found.IsCompleted: true } opened)
            return;

        (_opening, _loading) = (null, false);
        try
        {
            var (offsets, elsewhere) = opened.Found.GetAwaiter().GetResult();
            _mesh!.TakeLoaded(offsets, elsewhere);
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
    }

    private void SaveShape()
    {
        if (_mesh == null)
            return;

        var preset = OwnPreset();
        _store.SaveLater(preset, _mesh.ToPointsLater());
    }

    private SculptPreset OwnPreset()
    {
        if (_store.Selected is { } open)
            return open;

        var preset = _store.Add("My sculpt");
        _openPreset = preset.Id;
        return preset;
    }

    /// <summary>With fewer triangles in the view, the picture is a bit in front of or behind the model. Finds the spot on the model itself.</summary>
    private Vector3 OnRealSkin(Vector3 seen, Vector3 toViewer, IReadOnlyList<Vector3> current)
    {
        if (_mesh is not { } mesh || !PolygonLook.IsCoarse(_configuration.UISettings.PolygonLook))
            return seen;

        var (best, depth) = (0.03f * 0.03f, 0f);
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

    /// <summary>The spot of the body in the picture that is closest to a place in it, or -1.</summary>
    private int PosedSpotAt(SculptMesh mesh, Vector3 seen, Vector3 toViewer)
    {
        var (spot, best) = (-1, float.MaxValue);
        var (places, normals) = (_canvas.Places, _canvas.Normals);
        for (var v = 0; v < places.Length; v++)
        {
            var distance = Vector3.DistanceSquared(places[v], seen);
            if (distance < best && (mesh.Groups[v] & _shown) != 0 && Vector3.Dot(normals[v], toViewer) > 0f)
                (spot, best) = (v, distance);
        }

        return spot;
    }

    /// <summary>From how a spot looks in the picture, with the template on it, back to the body that is sculpted.</summary>
    private Matrix4x4 BackAt(SculptMesh mesh, int spot)
        => _canvas.Still is { } still && _canvas.Of == mesh && still.BackFrom(mesh, spot, out var back) ? back : Matrix4x4.Identity;

    // For the whole stroke, so what is dragged goes where the mouse goes.
    private Matrix4x4 _strokeBack = Matrix4x4.Identity;

    private void FinishStroke()
    {
        if (!_painting)
            return;

        _painting = false;
        _gizmo.Release();
        if (_mesh?.EndStroke() == true)
            SaveShape();
    }

    /// <summary>Above the body, close to where you work.</summary>
    private void DrawUndo()
    {
        var size = new Vector2(30f * ImGuiHelpers.GlobalScale, 0);
        foreach (var undo in (ReadOnlySpan<bool>)[true, false])
        {
            var off = _loading || _painting || !(undo ? _mesh is { CanUndo: true } : _mesh is { CanRedo: true });
            if (NeuroStyle.IconButton(undo ? "undo" : "redo", undo ? FontAwesomeIcon.Undo : FontAwesomeIcon.Redo, size, off))
            {
                if (undo)
                    _mesh!.Undo();
                else
                    _mesh!.Redo();
                SaveShape();
            }
            CtrlHelper.AddHoverText(undo ? "Undo: takes back the last thing you did.\nPress it again to go back further." : "Redo: brings back what you undid.");
            Im.Line.Same();
        }

        using (Im.Disabled(_painting || _mesh is not { IsChanged: true }))
            NeuroStyle.Button("Before", "untouched", _showUntouched ? NeuroStyle.Selected : NeuroStyle.View, Vector2.Zero);
        _showUntouched = !_painting && Im.Item.Active;
        CtrlHelper.AddHoverText("Hold this to see the body without your sculpt. Let go and your sculpt is back.\nNothing is changed.");
        Im.Line.Same();
    }

    private float _textBelow;

    // When a brush size that was changed with the mouse wheel is saved, or 0. Not on every step of the wheel.
    private long _saveSizeAt;

    private void SaveBrushSize(bool now = false)
    {
        if (_saveSizeAt == 0 || !now && Environment.TickCount64 < _saveSizeAt)
            return;

        _saveSizeAt = 0;
        _store.SaveSettings();
    }

    private void ResizeBrush(float wheel)
    {
        Settings.BrushSize = Math.Clamp(Settings.BrushSize * MathF.Pow(1.12f, wheel), 5f, 250f);
        _saveSizeAt = Environment.TickCount64 + 1000;
    }

    /// <summary>The window was opened: from the front again, in the A pose. Another page and back changes nothing.</summary>
    public void WindowOpened()
    {
        (_viewPose, _yaw, _pitch) = (ViewerPose.A, 0f, 0.1f);
        Recenter();
    }

    /// <summary>Puts the character back in the middle. Also tries again when drawing went wrong before.</summary>
    private void Recenter()
    {
        _frame = true;
        if (_drawFailed)
            (_drawFailed, _message) = (false, string.Empty);
    }

    /// <summary>The right side: the buttons above the view, and the view itself.</summary>
    private void DrawView()
    {
        var scale = ImGuiHelpers.GlobalScale;
        DrawUndo();
        if (NeuroStyle.Button(_viewPose == null ? "Pose: as made" : $"Pose: {_viewPose.Name}", "stillpose", _viewPose != ViewerPose.A ? NeuroStyle.Selected : NeuroStyle.View, Vector2.Zero))
            Im.Popup.Open("##stillpose"u8);
        CtrlHelper.AddHoverText("Shows your character standing still in another pose, such as a T-pose or the two poses of the Vitruvian Man.\nOnly this view changes: your sculpt stays as it is.\nBrushes work in every pose.");
        DrawStillPoseMenu();
        Im.Line.Same();
        if (NeuroStyle.Button("Center", "center", NeuroStyle.View, Vector2.Zero))
        {
            (_yaw, _pitch) = (0f, _viewPose == ViewerPose.Vitruvian ? 0f : 0.1f);
            Recenter();
        }
        CtrlHelper.AddHoverText("Lost your character or zoomed too far? This shows the whole body from the front again.");
        Im.Line.Same();
        if (NeuroStyle.Button("Turn", "turnaround", NeuroStyle.View, Vector2.Zero))
            (_yaw, _pitch) = (_yaw + MathF.PI * 0.5f, 0.1f);
        CtrlHelper.AddHoverText("Turns the view a quarter: the side, the back, the other side and the front again.\nYour character in the game does not turn.");
        Im.Line.Same();
        if (BodyGuide.RulerButton(_configuration.EditorConfiguration.ShowRuler, 0f))
        {
            _configuration.EditorConfiguration.ShowRuler = !_configuration.EditorConfiguration.ShowRuler;
            _configuration.Save();
        }
        if (Core.Helpers.VersionHelper.IsDev)
        {
            Im.Line.Same();
            if (BodyGuide.StudioButton(_configuration.EditorConfiguration.StudioNow, 0f) is { } studio)
            {
                _configuration.EditorConfiguration.PreviewStudio = studio;
                _configuration.Save();
            }
        }
        Im.Line.Same();
        using (Im.Disabled(_painting))
        {
            var picked = PickedTemplate();
            var name = !Settings.ShowTemplates ? "none" : picked == null ? "on me now" : picked.Name is { Length: > 22 } text ? $"{text[..20]}..." : picked.Name;
            if (NeuroStyle.Button($"Template: {name}", "viewtemplate", Settings.ShowTemplates ? NeuroStyle.Selected : NeuroStyle.View, Vector2.Zero))
            {
                _templateSearch = string.Empty;
                Im.Popup.Open("##viewtemplate"u8);
            }
        }
        CtrlHelper.AddHoverText("Which template you see on the body while you sculpt.\nOnly this view changes: your templates and your character stay as they are.\nBrushes work on what you see.");
        DrawTemplateMenu();
        DrawPartsMenu();

        var available = Im.ContentRegion.Available;
        // As high as the text below was the last time: in a narrow window it takes more lines.
        var lines = MathF.Max(2 * Im.Font.CalculateSize("X"u8).Y + 3 * Im.Style.ItemSpacing.Y, _textBelow);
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
            BodyGuide.DrawStudio(dl, _configuration.EditorConfiguration.StudioNow, min, max, 4f * scale);
            if (_mesh != null && !_drawFailed)
            {
                try
                {
                    DrawScene(_mesh, min, max, mouse, delta, hovered, pressed);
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
            Im.TextWrapped(_message);
        else
            Im.Text(_mesh != null && FrameNow(_mesh) is { } circle ? circle.Hint : _wholeMode ? "Click what you want to move. Ctrl+click adds more to it." : ToolGroups.SelectMany(g => g.Tools).First(t => t.Tool == _tool).Help.Split('\n')[0]);
        NeuroStyle.Note("Look around: drag next to the body or hold Alt to turn, right-drag to move, scroll to zoom." + (_wholeMode ? string.Empty : " Shift smooths, Ctrl does the opposite, Ctrl+scroll sizes the brush."));
        _textBelow = Im.Cursor.ScreenPosition.Y - max.Y;
    }

    /// <summary>The view with everything the mouse does in it: brushing, picking, turning, moving and zooming. It shows the last picture that is done, and asks for the next one.</summary>
    private void DrawScene(SculptMesh mesh, Vector2 min, Vector2 max, Vector2 mouse, Vector2 delta, bool hovered, bool pressed)
    {
        TakePicture();
        var size = max - min;
        var (width, height) = (Math.Clamp((int)MathF.Ceiling(size.X), 1, 4096), Math.Clamp((int)MathF.Ceiling(size.Y), 1, 4096));
        // The whole body when you open the plugin, and again in a window of another size, unless you moved the view yourself.
        if (_frame || (_framedSize != size || _framedRuler != _configuration.EditorConfiguration.ShowRuler) && _scale == _framedScale && _pan == _framedPan && !Im.Mouse.IsDown(MouseButton.Left) && !_painting)
            Frame(mesh, size);

        var down = Im.Mouse.IsDown(MouseButton.Left);
        if (!down)
        {
            FinishStroke();
            _gizmo.Release();
            _turning = false;
        }

        var groups = _shown;
        mesh.Hardness = Settings.Hardness * 0.01f;
        var gizmo = UsesGizmo && _spot >= 0;
        if (gizmo)
        {
            _gizmo.Mode = _tool == SculptTool.Move ? PoseGizmoMode.Position : _tool == SculptTool.Rotate ? PoseGizmoMode.Rotation : PoseGizmoMode.Scale;
            _gizmo.Place(min, max, Quaternion.Identity, BoneEditorPanel.MeshViewMatrix(Vector3.Zero, _yaw, _pitch));
        }

        var overGizmo = gizmo && _gizmo.IsOver(mouse);
        if (pressed && overGizmo)
        {
            pressed = !_gizmo.Press(mouse, _spot >= 0 && !_loading);
            _tool = _gizmo.Mode switch { PoseGizmoMode.Position => SculptTool.Move, PoseGizmoMode.Rotation => SculptTool.Rotate, _ => SculptTool.Scale };
            if (_gizmo.IsDragging)
            {
                _strokeBack = BackAt(mesh, _spot);
                StartStroke(mesh, mesh.Current[_spot], groups);
            }
        }
        else if (_gizmo.IsDragging && delta != Vector2.Zero)
        {
            if (Im.Io.KeyShift)
                delta *= 0.2f;
            if (_painting)
                DragGizmo(mesh, delta);
        }

        if (_turning)
        {
            _yaw -= delta.X * 0.01f;
            _pitch = Math.Clamp(_pitch + delta.Y * 0.01f, -1.5f, 1.5f);
        }

        // The view stands still during a stroke, so the brush stays on its spot.
        if (_painting && _tool == SculptTool.Grab && Im.Io.MouseWheel is var turned && turned != 0)
        {
            ResizeBrush(turned);
            mesh.ResizeGrab(_lastHit, Settings.BrushSize * 0.001f, Settings.Mirror, groups, _grabMove, Settings.Limit * 0.001f);
        }

        if (hovered && !_painting)
        {
            if (Im.Mouse.IsDown(MouseButton.Right))
                _pan += delta;
            var wheel = Im.Io.MouseWheel;
            if (wheel != 0 && Im.Io.KeyControl && !_wholeMode)
            {
                ResizeBrush(wheel);
            }
            else if (wheel != 0)
                _scale = Math.Clamp(_scale * MathF.Pow(1.12f, wheel), 30f, 30000f);
        }

        // Where the mouse touches the skin, taken from the last picture.
        var place = (mouse - min) * _canvas.Detail;
        var toViewer = ToViewer();
        // The same direction, but for the body that is sculpted: a template can turn a part of it.
        var facing = toViewer;
        var zoom = 1f;
        Vector3? hit = null;
        if ((hovered || _painting) && _canvas.Image != null && Matrix4x4.Invert(_canvas.View, out var back))
        {
            if (_canvas.Rasterizer.DepthAt((int)place.X, (int)place.Y) is { } depth)
                hit = Vector3.Transform(new Vector3(place, depth), back);

            var posed = _canvas.Still != null;
            if (posed && _canvas.Of != mesh)
                hit = null;
            if (hit is { } onPicture)
                hit = OnRealSkin(onPicture, toViewer, posed ? _canvas.Places : mesh.Current);
            var hereBack = Matrix4x4.Identity;
            if (posed && hit is { } seen)
            {
                if (_canvas.Still!.BackFrom(mesh, PosedSpotAt(mesh, seen, toViewer), out hereBack))
                {
                    hit = Vector3.Transform(seen, hereBack);
                    facing = Vector3.Normalize(Vector3.TransformNormal(toViewer, hereBack));
                    // How much larger the template makes this spot, for the circle of the brush.
                    zoom = Math.Clamp(1f / MathF.Cbrt(MathF.Abs(hereBack.GetDeterminant())), 0.05f, 20f);
                }
                else
                    hit = null;
            }

            if (pressed)
            {
                if (hit is { } start && !overGizmo && !Im.Io.KeyAlt && !_loading)
                {
                    // On the skin itself there is nothing to pick, so there Ctrl makes the brush do the opposite.
                    if (_wholeMode || Im.Io.KeyControl && (UsesGizmo || mesh.ObjectAt(start, groups) != null))
                        PickObject(mesh, start, groups, Im.Io.KeyControl);
                    else if (UsesGizmo)
                        _spot = mesh.SpotAt(start, facing);
                    else
                    {
                        _strokeBack = hereBack;
                        StartStroke(mesh, start, groups);
                    }
                }
                else
                    _turning = true;
            }
            else if (_painting && down && !UsesGizmo)
            {
                Paint(mesh, hit, delta * _canvas.Detail, back, facing, groups);
            }
        }

        var brush = _painting && _tool == SculptTool.Grab ? _lastHit + _grabMove : hit;
        PointAt(mesh, _wholeMode && !_painting && !_turning && !overGizmo ? hit : null, groups);
        if (_wholeMode)
            brush = null;
        else if (gizmo && _spot >= 0)
            brush = mesh.Current[_spot];
        else if (_turning || overGizmo)
            brush = null;
        AskPicture(mesh, width, height, size, brush, ToViewer(), facing);
        // The same way as the picture is drawn.
        var onScreen = BoneEditorPanel.MeshViewMatrix(_center, _yaw, _pitch) * Matrix4x4.CreateScale(_scale, -_scale, _scale) * Matrix4x4.CreateTranslation(size.X * 0.5f + _pan.X, size.Y * 0.5f + _pan.Y, 0f);
        Vector2 Project(Vector3 point)
        {
            var there = Vector3.Transform(point, onScreen);
            return min + new Vector2(there.X, there.Y);
        }

        if (FrameNow(mesh) is { } circle)
            BodyGuide.DrawFrame(circle, Project);
        if (_canvas.Image is { } image)
            Im.Window.DrawList.Image(image.Id, min, min + new Vector2(_canvas.Rasterizer.Width, _canvas.Rasterizer.Height) / _canvas.Detail);

        if (_configuration.EditorConfiguration.ShowRuler)
            _guide.DrawRuler(mesh, StillNow(), min, max, Project, _scale, _live.OwnSize, _pitch, mouse, hovered && !_turning && !_painting && !overGizmo);

        if (gizmo)
            _gizmo.Draw(mouse, hovered, _spot >= 0);
        if (hit != null && !_turning && !overGizmo && !_gizmo.IsDragging && !_wholeMode)
            Im.Window.DrawList.Shape.Circle(mouse, MathF.Max(3f, Settings.BrushSize * 0.001f * _scale * zoom), new Rgba32(245, 184, 217, 220), 1.5f * ImGuiHelpers.GlobalScale);
        if (brush != null)
            DrawBrushLegend(min + (_configuration.EditorConfiguration.ShowRuler ? new Vector2(BodyGuide.RulerWidth, -BodyGuide.RulerHeight) : Vector2.Zero), height);
    }

    // Away from the blue of what is changed, so the two cannot be mixed up.
    private static readonly Vector3 LeastColor = new(0.35f, 0.65f, 1f);
    private static readonly Vector3 MiddleColor = new(0.70f, 0.45f, 0.95f);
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
        // Dark behind it, so it can be read on every studio box.
        var edge = new Vector2(6f, 4f) * scale;
        var wide = least + bar.X + 8f * scale + Im.Font.CalculateSize("moves most"u8).X;
        dl.Shape.RectangleFilled(at - edge, at + new Vector2(wide, line) + edge, new Rgba32(22, 18, 28, 215), 4f * scale);
        dl.Text(at, text, $"moves least");
        var start = at + new Vector2(least, (line - bar.Y) * 0.5f);
        for (var i = 0; i < steps; i++)
        {
            var color = StrengthColor((i + 0.5f) / steps) * 255f;
            dl.Shape.RectangleFilled(start + new Vector2(bar.X * i / steps, 0f), start + new Vector2(bar.X * (i + 1) / steps, bar.Y), new Rgba32((byte)color.X, (byte)color.Y, (byte)color.Z, 255), 0f);
        }

        dl.Text(at + new Vector2(least + bar.X + 8f * scale, 0f), text, $"moves most");
    }

    /// <summary>The mouse went down on the body: everything until it goes up is one step for undo.</summary>
    private void StartStroke(SculptMesh mesh, Vector3 hit, SculptGroup groups)
    {
        _painting = true;
        _smoothing = false;
        _lastHit = hit;
        _grabMove = Vector3.Zero;
        if (_tool == SculptTool.Protect)
            mesh.BeginProtect();
        else
            mesh.BeginStroke();
        if (_tool == SculptTool.Grab)
            mesh.BeginGrab(hit, Settings.BrushSize * 0.001f, Settings.Mirror, groups);
        else if (UsesGizmo && _picked != null)
            mesh.BeginPart(_picked);
        else if (UsesGizmo)
            mesh.BeginTransform(hit, Settings.BrushSize * 0.001f, Settings.Mirror, groups);
        _turned = Vector3.Zero;
        _grown = Vector3.One;
    }

    /// <summary>Moves, turns or sizes with the gizmo. The total since the start of the drag is what counts, so nothing adds up wrongly.</summary>
    private void DragGizmo(SculptMesh mesh, Vector2 delta)
    {
        var to = _gizmo.Drag(new BonePose(_grabMove, Quaternion.Identity, _grown), delta, _scale);
        // The arrows point the way the picture shows, so with a template on it that has to be turned back.
        _grabMove += Vector3.TransformNormal(to.Position - _grabMove, _strokeBack);
        _grown = to.Scale;

        // Only one ring is dragged at a time, so the small turns add up to one big one.
        var axis = new Vector3(to.Rotation.X, to.Rotation.Y, to.Rotation.Z);
        if (axis.Length() is var sine and > 1e-7f)
            _turned += Vector3.Normalize(Vector3.TransformNormal(axis, _strokeBack)) * (2f * MathF.Atan2(sine, to.Rotation.W));
        // The limit is there against stretched skin. A whole object does not stretch.
        mesh.Transform(_grabMove, _turned, _grown, _picked != null ? 2f : Settings.Limit * 0.001f);
    }

    // The still pose shown in the view, or null for the pose the models were made in. Only the view changes.
    private ViewerPose? _viewPose = ViewerPose.A;
    private StillPose? _still;
    private readonly List<BoneNode> _poseNodes = new();

    // The bone edits on the character now. The template that is being edited is on it too.
    private readonly Dictionary<string, ViewerBoneEdit> _edits = new();
    private int _stillKey;

    /// <summary>Main thread: the pose and bone edits to show now, or null to show the body the way it was made.</summary>
    private StillPose? StillNow()
    {
        // Not during a stroke, or the skin would move away under the brush.
        if (_painting)
            return _still;

        _edits.Clear();
        if (Settings.ShowTemplates && PickedTemplate() is { } picked)
        {
            // While it is being edited, the changes are in a copy.
            var edited = _templateEditor.IsEditorActive && _templateEditor.CurrentlyEditedTemplateId == picked.UniqueId ? _templateEditor.CurrentlyEditedTemplate : null;
            ViewerBoneEdit.Collect(edited ?? picked, _edits);
        }
        else if (Settings.ShowTemplates && _armatures.Armatures.TryGetValue(_gameObjects.GetCurrentPlayerActorIdentifier().CreatePermanent(), out var armature))
            ViewerBoneEdit.Collect(armature, _edits);
        if (_viewPose == null && _edits.Count == 0)
            return _still = null;

        var pose = _viewPose ?? ViewerPose.AsMade;
        var hash = new HashCode();
        foreach (var (bone, edit) in _edits)
        {
            hash.Add(bone);
            hash.Add(edit);
        }

        var key = hash.ToHashCode();
        if (_still?.Pose != pose || key != _stillKey)
            (_still, _stillKey) = (_live.ReadSkeleton(_poseNodes) ? StillPose.Of(_poseNodes, pose, _edits) : null, key);
        return _still;
    }

    private string _templateSearch = string.Empty;

    /// <summary>The template that was picked for the view, or null for what is on the character. Also when the picked one was deleted.</summary>
    private Template? PickedTemplate()
        => Settings.ViewTemplate == Guid.Empty ? null : _templates.GetTemplate(Settings.ViewTemplate);

    /// <summary>Which template the body in the view has: the one that is on, none, or another one.</summary>
    private void DrawTemplateMenu()
    {
        using var menu = Im.Popup.Begin("##viewtemplate"u8);
        if (!menu)
            return;

        void Pick(bool show, Guid template)
        {
            (Settings.ShowTemplates, Settings.ViewTemplate) = (show, template);
            _store.SaveSettings();
        }

        var now = PickedTemplate();
        if (Im.Selectable("On me now"u8, Settings.ShowTemplates && now == null))
            Pick(true, Guid.Empty);
        CtrlHelper.AddHoverText("What your character wears now, also while you edit it in NeuroTemplates.");
        if (Im.Selectable("None: the plain body"u8, !Settings.ShowTemplates))
            Pick(false, Settings.ViewTemplate);
        CtrlHelper.AddHoverText("The body as the maker made it.");
        Im.Separator();
        Im.Item.SetNextWidth(260f * ImGuiHelpers.GlobalScale);
        Im.Input.Text("##find"u8, ref _templateSearch, "Search a template..."u8, maxLength: 64);
        using var list = Im.Child.Begin("templates"u8, new Vector2(260f, 280f) * ImGuiHelpers.GlobalScale);
        if (!list)
            return;

        foreach (var template in _templates.Templates.Where(t => t.Name.Contains(_templateSearch, StringComparison.OrdinalIgnoreCase)).OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            using var id = Im.Id.Push(template.UniqueId.ToString());
            if (!Im.Selectable($"{template.Name}", Settings.ShowTemplates && Settings.ViewTemplate == template.UniqueId))
                continue;

            Pick(true, template.UniqueId);
            Im.Popup.CloseCurrent();
        }
    }

    private readonly SculptGuide _guide = new();

    /// <summary>The circle and square to show now, or null.</summary>
    private VitruvianFrame? FrameNow(SculptMesh mesh)
        => _viewPose == ViewerPose.Vitruvian && _configuration.EditorConfiguration.ShowPerfectFrame ? _guide.Frame(mesh, StillNow(), _poseNodes, _edits) : null;

    /// <summary>The poses the view can show the body in.</summary>
    private void DrawStillPoseMenu()
    {
        using var menu = Im.Popup.Begin("##stillpose"u8);
        if (!menu)
            return;

        if (Im.Selectable("As made"u8, _viewPose == null))
            _viewPose = null;
        CtrlHelper.AddHoverText("The pose the models were made in.");
        foreach (var pose in ViewerPose.All)
        {
            if (Im.Selectable(pose.Name, pose == _viewPose))
                _viewPose = pose;
            CtrlHelper.AddHoverText(pose.Help);
        }

        if (Im.Selectable("Vitruvian Man"u8, _viewPose == ViewerPose.Vitruvian))
        {
            // Straight from the front, or the circle would not be round.
            (_viewPose, _yaw, _pitch) = (ViewerPose.Vitruvian, 0f, 0f);
            Recenter();
        }
        CtrlHelper.AddHoverText(ViewerPose.Vitruvian.Help);

        using (Im.Disabled(_viewPose != ViewerPose.Vitruvian))
        {
            var shown = _configuration.EditorConfiguration.ShowPerfectFrame;
            if (CtrlHelper.Checkbox("Circle and square", ref shown))
            {
                _configuration.EditorConfiguration.ShowPerfectFrame = shown;
                _configuration.Save();
            }
        }
        CtrlHelper.AddHoverText("Untick this to hide them and keep the pose.");
    }

    /// <summary>One step of a stroke with the picked brush.</summary>
    private void Paint(SculptMesh mesh, Vector3? hit, Vector2 delta, in Matrix4x4 back, Vector3 toViewer, SculptGroup groups)
    {
        var limit = Settings.Limit * 0.001f;
        if (_tool == SculptTool.Grab)
        {
            if (delta == Vector2.Zero)
                return;

            var step = Vector3.TransformNormal(Vector3.TransformNormal(new Vector3(delta, 0f), back), _strokeBack);
            _grabMove += step;
            mesh.Grab(_grabMove, limit);
            return;
        }

        if (hit is not { } goal)
            return;

        // Shift smooths with any brush, and letting go goes on with the brush.
        var protect = _tool == SculptTool.Protect;
        var opposite = Im.Io.KeyControl;
        _smoothing = Im.Io.KeyShift && !protect;
        var tool = _smoothing ? SculptTool.Smooth : _tool switch
        {
            SculptTool.PullOut when opposite => SculptTool.PushIn,
            SculptTool.PushIn when opposite => SculptTool.PullOut,
            _ => _tool
        };

        // A slow frame should not make one big jump.
        var time = Math.Clamp(Im.Io.DeltaTime, 0f, 0.1f);
        var radius = Settings.BrushSize * 0.001f;
        var amount = MovesByDistance(tool) ? Settings.PullSpeed * 0.001f * time : Settings.SmoothStrength * 0.01f * time * 15f;
        // These two change the shape itself, so they go slower.
        if (tool is SculptTool.Pinch or SculptTool.Flatten)
            amount *= tool == SculptTool.Pinch ? opposite ? -0.2f : 0.2f : 0.4f;

        if (opposite && (tool is SculptTool.Puff or SculptTool.Crease))
            amount = -amount;

        // Fill the way since the last frame, so a fast stroke is a line and not a row of dots.
        var steps = Math.Clamp((int)MathF.Ceiling(Vector3.Distance(_lastHit, goal) / (radius * 0.3f)), 1, 6);
        for (var i = 1; i <= steps; i++)
        {
            var spot = Vector3.Lerp(_lastHit, goal, i / (float)steps);
            if (protect)
            {
                mesh.Protect(spot, mesh.FacingAt(spot, toViewer), radius, (opposite ? -amount : amount) / steps, Settings.Mirror, groups);
                continue;
            }

            mesh.Dab(tool, spot, mesh.FacingAt(spot, toViewer), radius, amount / steps, limit, Settings.Mirror, groups);
        }

        _lastHit = goal;
    }

    private Vector3 ToViewer()
    {
        var (sinY, cosY) = MathF.SinCos(_yaw);
        var (sinP, cosP) = MathF.SinCos(_pitch);
        return new Vector3(-sinY * cosP, sinP, cosY * cosP);
    }

    /// <summary>Puts the view so that the whole body fits in it.</summary>
    private void Frame(SculptMesh mesh, Vector2 size)
    {
        _frame = false;
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        var places = mesh.Base;
        if (StillNow() is { } still)
            still.Move(mesh, mesh.Base, mesh.Normals, places = new Vector3[mesh.Base.Length], new Vector3[mesh.Base.Length]);
        for (var v = 0; v < mesh.Base.Length; v++)
        {
            if ((mesh.Groups[v] & _shown) == 0)
                continue;

            low = Vector3.Min(low, places[v]);
            high = Vector3.Max(high, places[v]);
        }

        if (FrameNow(mesh) is { } circle)
        {
            var around = new Vector3(circle.Radius, circle.Radius, 0f);
            low = Vector3.Min(circle.CircleMiddle - around, circle.SquareLow);
            high = Vector3.Max(circle.CircleMiddle + around, circle.SquareLow + new Vector3(circle.Side, circle.Side, 0f));
        }

        if (low.X > high.X)
            return;

        _center = (low + high) * 0.5f;
        var extent = high - low;
        // Beside the ruler and above it, so it covers none of the body or the circle.
        _framedRuler = _configuration.EditorConfiguration.ShowRuler;
        var ruler = _framedRuler ? new Vector2(BodyGuide.RulerWidth, BodyGuide.RulerHeight) : Vector2.Zero;
        var room = size - ruler;
        _pan = _framedPan = new Vector2(ruler.X, -ruler.Y) * 0.5f;
        _scale = 0.92f * MathF.Min(room.X / MathF.Max(0.05f, MathF.Max(extent.X, extent.Z)), room.Y / MathF.Max(0.05f, extent.Y));
        (_framedSize, _framedScale) = (size, _scale);
    }

    private void ShowAllParts()
    {
        _shown = SculptGroup.All & ~SculptGroup.Hair;
        _hiddenBits.Clear();
        _mesh?.Hide(_hiddenBits);
    }

    /// <summary>The list in the top right corner, to show and hide parts without looking for them on the left.</summary>
    private void DrawPartsMenu()
    {
        var width = NeuroStyle.RoomFor(14, 150f);
        Im.Line.Same();
        var room = Im.ContentRegion.Available.X;
        if (room < width)
            Im.Line.New();

        // Hair waits until it is ticked: that is not hidden by you, so it is not counted.
        var off = PartNames.Count(p => p.Group != SculptGroup.Hair && (_shown & p.Group) == 0) + (_mesh?.Pieces.Count(p => _hiddenBits.Contains((p.Group, p.Name))) ?? 0);
        Im.Item.SetNextWidth(MathF.Min(width, MathF.Max(1f, Im.ContentRegion.Available.X)));
        using var combo = Im.Combo.Begin("##partsMenu"u8, off == 0 ? "Show / hide" : $"Show / hide ({off} off)", ComboFlags.HeightLargest);
        if (!combo)
        {
            CtrlHelper.AddHoverText("Hide ears, horns and more, here in the view.\nPoint at a name and that part lights up pink.");
            return;
        }

        using (Im.Disabled(_painting))
        {
            if (NeuroStyle.Button("Show everything", "showall", NeuroStyle.Choice, new Vector2(Im.ContentRegion.Available.X, 0)))
                ShowAllParts();
            CtrlHelper.AddHoverText("Brings back everything you hid.");
        }

        for (var i = 0; i < PartNames.Length; i++)
        {
            DrawBodyToggle(i);
            DrawBits(PartNames[i].Group);
        }
    }

    private (string Id, long Until) _sure;

    /// <summary>A delete button that asks once more, unless Ctrl is held. The second click has to come within a few seconds.</summary>
    private bool DeleteButton(string label, string id, Vector2 size)
    {
        var now = Environment.TickCount64;
        var asking = _sure.Id == id && now < _sure.Until;
        if (!Im.Button($"{(asking ? "Sure?" : label)}###{id}", size))
            return false;

        // Ctrl+click deletes at once, a plain click asks once more.
        var sure = NeuroStyle.SureToDelete(asking);
        _sure = sure ? (string.Empty, 0) : (id, now + 4000);
        return sure;
    }
}
