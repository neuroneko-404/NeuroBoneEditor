using NeuroBoneEditor.Configuration.Data;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Features.Posing;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>
/// Takes a pose or expression from the character or a pose file, with positions, rotations and sizes. It can be changed here
/// and saved as a template or a pose file. Nothing on the character changes until the template is used.
/// </summary>
public sealed class PoseTab : ITab<MainTabType>, IDisposable
{
    private const int FirstPosingActor = 201;
    private const int LastPosingActor = 239;

    private static readonly (PoseGroup Group, string Name, string Help)[] Parts =
    [
        (PoseGroup.Face, "Face", "Eyes, brows, mouth, cheeks and jaw.\nTick only this one if you just want an expression."),
        (PoseGroup.Body, "Body", "Everything from the hips to the fingers, and how the head is turned.\nIn the game, a saved body pose is added on top of every animation. It only looks right while your character stands still.\nLeave this off if you only want an expression."),
        (PoseGroup.Hair, "Hair", "How the hair hangs. Every hairstyle has its own bones, and most of them swing by themselves in the game.\nLeave this off if unsure."),
        (PoseGroup.EarsAndTail, "Ears + tail", "Animal ears and the tail, for characters that have them.")
    ];

    private readonly PluginConfiguration _configuration;
    private readonly SculptLive _models;
    private readonly IObjectTable _objects;
    private readonly ITextureProvider _textures;
    private readonly TemplateManager _templates;
    private readonly Logger _logger;
    private readonly FileDialogManager _files = new();
    private readonly MeshRasterizer _rasterizer = new();
    private readonly PoseGizmo _gizmo = new();

    private sealed record Loaded(List<ViewerModelPart> Parts, Dictionary<string, SkinPoint> Dots);

    private PoseModel? _pose;
    private bool _live = true;

    /// <summary>Only the view: shows the character standing with the arms out. Editing waits until it is off.</summary>
    private bool _viewTPose;
    private readonly List<BoneNode> _tposeNodes = new();
    private PoseGroup _groups = PoseGroup.Face;
    private bool _positions = true;
    private bool _scales = true;
    private bool _mirror = true;
    private readonly ViewerPartsMenu _partsMenu = new();
    private int _actor = -1;
    private string _name = "My expression";
    private string _message = string.Empty;
    private string? _selected;

    private readonly List<BoneNode> _nodes = new();
    private readonly Dictionary<string, Matrix4x4> _skins = new();
    private readonly Dictionary<string, Vector3> _places = new();

    private Loaded? _shown;
    private volatile Tuple<Loaded?, string>? _finished;
    private bool _loading;
    private nint _loadedFor;
    private nint _bodySeen;
    private long _bodySince;
    private long _nextTry;

    private float _yaw;
    private float _pitch = 0.05f;
    private float _scale = 1500f;
    private Vector3 _center;
    private Vector2 _pan;
    private bool _frameFace = true;
    private bool _frameAll;
    private Vector2 _lastMouse;
    private bool _turning;
    private float _moved;
    private readonly List<(string Name, Vector2 Screen)> _dots = new();
    private readonly List<(Vector3[], int[])> _drawn = new();
    private readonly List<ViewerModelPart> _looks = new();
    private readonly List<Vector3> _tints = new();
    private IDalamudTextureWrap? _image;
    private int _imageKey;
    private bool _drawFailed;

    public PoseTab(PluginConfiguration configuration, SculptLive models, IObjectTable objects, ITextureProvider textures, TemplateManager templates, Logger logger)
    {
        _configuration = configuration;
        _models = models;
        _objects = objects;
        _textures = textures;
        _templates = templates;
        _logger = logger;
    }

    public ReadOnlySpan<byte> Label
        => "Pose Editor"u8;

    public MainTabType Identifier
        => MainTabType.Pose;

    public void Dispose()
        => _image?.Dispose();

    /// <summary>Clothing bones are left out: they belong to the outfit and swing around by themselves.</summary>
    private static PoseGroup GroupOf(string bone)
        => BoneEditorPanel.BoneCategory(bone) switch
        {
            "Face" or "Eyes" or "Cheeks" or "Lips" or "Jaw" when bone != PoseModel.Head => PoseGroup.Face,
            "Hair" => PoseGroup.Hair,
            "Ears" or "Tail" => PoseGroup.EarsAndTail,
            "Clothes" or "Other" => PoseGroup.None,
            _ => PoseGroup.Body
        };

    private ICharacter? Actor()
    {
        // The chosen one may have left. In group pose the copy on screen is another character than the one standing in the world.
        if (_actor >= 0 && _objects[_actor] is ICharacter chosen)
            return chosen;

        _actor = -1;
        return _objects[FirstPosingActor] as ICharacter ?? _objects.LocalPlayer;
    }

    public void DrawContent()
    {
        _files.Draw();
        if (_finished is { } finished)
        {
            _finished = null;
            _loading = false;
            if (finished.Item1 != null)
            {
                _shown = finished.Item1;
                _drawFailed = false;
            }

            if (finished.Item2.Length > 0)
                _message = finished.Item2;
        }

        var actor = Actor();
        ReadSkeleton(actor);
        var body = BoneSkeletonReader.DrawnBody(actor?.Address ?? 0);
        if (body != _bodySeen)
            (_bodySeen, _bodySince) = (body, Environment.TickCount64);

        // A new body, such as after a sculpt, means other models and other places for the dots. It is not complete right away.
        if (actor != null && body != 0 && _nodes.Count > 0 && !_loading && body != _loadedFor && (_loadedFor == 0 || Environment.TickCount64 - _bodySince > 500) && Environment.TickCount64 >= _nextTry)
            LoadModels(actor);

        using var style = Im.Style.Push(ImStyleSingle.FrameRounding, 6f * ImGuiHelpers.GlobalScale)
            .Push(ImStyleDouble.ButtonTextAlign, new Vector2(0.5f, 0.5f));
        var available = Im.ContentRegion.Available;
        var width = MathF.Min(290f * ImGuiHelpers.GlobalScale, available.X * 0.45f);
        using (var tools = Im.Child.Begin("poseTools"u8, new Vector2(width, available.Y), true))
        {
            if (tools)
                DrawTools(actor);
        }

        Im.Line.Same();
        using var view = Im.Child.Begin("poseView"u8, new Vector2(0, available.Y), true);
        if (view)
            DrawView();
    }

    private void ReadSkeleton(ICharacter? actor)
    {
        try
        {
            if (actor == null || !BoneSkeletonReader.Read(actor.Address, _nodes))
            {
                _nodes.Clear();
                return;
            }
        }
        catch (Exception)
        {
            _nodes.Clear();
            return;
        }

        // Another hairstyle or another character has other bones. Put the pose on the new ones, as far as they match.
        var names = _nodes.Select(n => n.Name).Where(n => n.Length > 0).ToHashSet();
        if (_pose != null && names.Count == _pose.Names.Count(n => n.Length > 0) && _pose.Names.All(n => n.Length == 0 || names.Contains(n)) && actor.Address == _poseFor)
            return;

        if (_gizmo.IsDragging)
            _gizmo.Release();
        var old = _pose;
        _poseFor = actor.Address;
        _pose = new PoseModel(_nodes, GroupOf);
        if (old != null && !_live)
            _pose.Take(old.ToPose(), PoseGroup.Face | PoseGroup.Body | PoseGroup.Hair | PoseGroup.EarsAndTail, true, true);
    }

    private nint _poseFor;

    private static Vector2 Wide(int perRow)
        => new((Im.ContentRegion.Available.X - Im.Style.ItemSpacing.X * (perRow - 1)) / perRow, 0);

    private void DrawTools(ICharacter? actor)
    {
        DrawSource(actor);
        DrawPartChoice();
        DrawEditing();
        DrawSaving();
    }

    private void DrawSource(ICharacter? actor)
    {
        if (!NeuroStyle.Fold(_configuration, "pose.source", "1. Get a pose", string.Empty, NeuroStyle.View))
            return;

        DrawActorPicker(actor);
        using (Im.Disabled(_pose == null || _nodes.Count == 0))
        {
            if (NeuroStyle.Button(_live ? "Take this pose" : "Take the current pose again", "take", NeuroStyle.Selected, Wide(1) with { Y = NeuroStyle.TallButton }))
                TakeLive();
            CtrlHelper.AddHoverText("Copies the pose and expression your character has right now, so you can change it here.\nDo an emote or use group pose first, then press this at the right moment.\nPoses made with Brio or Simple Heels work too.");
            if (NeuroStyle.Button("Open pose file", "open", NeuroStyle.Clipboard, Wide(1)))
                OpenFile();
            CtrlHelper.AddHoverText("Loads a pose that was saved as a .pose file, for example one you downloaded.\nFiles from the posing tools Brio, Anamnesis and Ktisis work.\nOnly the parts you ticked under Parts are loaded.");
        }

        if (!_live && NeuroStyle.Button("Back to live view", "live", NeuroStyle.Choice, Wide(1)))
            _live = true;
        if (!_live)
            CtrlHelper.AddHoverText("Shows your character as it moves in the game right now.\nYour edited pose is hidden, and you can not edit or save it in this view. Save it first if you want to keep it.");

    }

    private void DrawPartChoice()
    {
        if (!NeuroStyle.Fold(_configuration, "pose.parts", "Parts", "to take and save", NeuroStyle.Choice))
            return;

        var half = Wide(2).X;
        for (var i = 0; i < Parts.Length; i++)
        {
            if (i % 2 == 1)
            {
                Im.Line.Same();
                Im.Cursor.X = half + Im.Style.ItemSpacing.X + Im.Style.WindowPadding.X;
            }

            var on = (_groups & Parts[i].Group) != 0;
            if (CtrlHelper.Checkbox($"{Parts[i].Name}##group{i}", ref on))
                _groups ^= Parts[i].Group;
            CtrlHelper.AddHoverText(Parts[i].Help);
        }

        CtrlHelper.Checkbox("Take positions of the face", ref _positions);
        CtrlHelper.AddHoverText("On: the face parts also move to where they are in the pose. Best for poses of your own character.\nOff: they only turn. Use this for poses made on another race or face, or your face takes on the shape of that one.\n\nThis counts the next time you take or open a pose.");
        CtrlHelper.Checkbox("Take sizes", ref _scales);
        CtrlHelper.AddHoverText("Also copies how big each part is in the pose.\nTurn this off if the pose comes from a character with other proportions and you want to keep your own.\n\nThis counts the next time you take or open a pose.");
    }

    private void DrawActorPicker(ICharacter? actor)
    {
        Im.Item.SetNextWidthFull();
        using var combo = Im.Combo.Begin("##actor"u8, $"{(actor == null ? "No character" : NameOf(actor))}");
        if (!combo)
        {
            CtrlHelper.AddHoverText("Whose pose you see and take.\nIn group pose you can pick any character that is in it.\nLeave it on Choose for me if unsure.");
            return;
        }

        if (Im.Selectable("Choose for me"u8, _actor < 0))
            _actor = -1;
        if (_objects.LocalPlayer is { } player && Im.Selectable($"{NameOf(player)}##own", _actor == player.ObjectIndex))
            _actor = player.ObjectIndex;
        for (var i = FirstPosingActor; i <= LastPosingActor; i++)
        {
            if (_objects[i] is ICharacter posing && Im.Selectable($"{NameOf(posing)}##actor{i}", _actor == i))
                _actor = i;
        }
    }

    private static string NameOf(ICharacter actor)
        => actor.ObjectIndex is >= FirstPosingActor and <= LastPosingActor ? $"{actor.Name.TextValue} (group pose {actor.ObjectIndex - FirstPosingActor + 1})" : "My character";

    private void DrawEditing()
    {
        if (!NeuroStyle.Fold(_configuration, "pose.edit", "2. Edit", string.Empty, NeuroStyle.Selected))
            return;

        if (_live || _pose == null)
        {
            Im.TextWrapped("You see your character live, so there is nothing to edit yet. Press Take this pose or Open pose file first."u8);
            return;
        }

        var bone = _pose.Find(_selected);
        Im.TextWrapped($"{(bone < 0 ? "Click a dot in the view to pick a bone." : BoneData.GetBoneDisplayName(_selected!))}");
        CtrlHelper.Checkbox("Mirror left and right", ref _mirror);
        CtrlHelper.AddHoverText("What you do to one side also happens on the other side.\nTurn this off for a wink or a crooked smile.");

        var half = Wide(2);
        using (Im.Disabled(!_pose.CanUndo || _gizmo.IsDragging))
        {
            if (Im.Button("Undo##undo"u8, half))
                _pose.Undo();
        }
        CtrlHelper.AddHoverText("Takes back your last change. Press it again to go further back.");

        Im.Line.Same();
        using (Im.Disabled(!_pose.CanRedo || _gizmo.IsDragging))
        {
            if (Im.Button("Redo##redo"u8, half))
                _pose.Redo();
        }
        CtrlHelper.AddHoverText("Brings back the change you just undid.");

        using (Im.Disabled(bone < 0))
        {
            if (Im.Button("Reset bone##resetbone"u8, half))
            {
                _pose.Remember();
                _pose.Reset(bone);
                if (Twin(bone) is var twin and >= 0)
                    _pose.Reset(twin);
            }
        }
        CtrlHelper.AddHoverText("Puts the picked bone back to how it is without any pose.\nWith Mirror left and right on, the same bone on the other side goes back too.");

        Im.Line.Same();
        if (Im.Button("Start over##clear"u8, half))
        {
            _pose.Remember();
            _pose.Clear();
        }
        CtrlHelper.AddHoverText("Removes the whole pose, so you can build one from nothing.\nPressed it by mistake? Press Undo.");
    }

    private void DrawSaving()
    {
        if (!NeuroStyle.Fold(_configuration, "pose.save", "3. Save", string.Empty, NeuroStyle.Clipboard))
            return;

        Im.Item.SetNextWidthFull();
        Im.Input.Text("##name"u8, ref _name, "Name..."u8, maxLength: 64);
        CtrlHelper.AddHoverText("The name of the new template. It is also the suggested name for a pose file.");
        using (Im.Disabled(_live || _pose == null || _gizmo.IsDragging))
        {
            using (Im.Disabled(_groups == PoseGroup.None || string.IsNullOrWhiteSpace(_name)))
            {
                if (NeuroStyle.Button("Save as template", "template", NeuroStyle.Selected, Wide(1) with { Y = NeuroStyle.TallButton }))
                    SaveTemplate();
            }
            CtrlHelper.AddHoverText("Saves the pose so your character can wear it in the game.\n\n1. Type a name above and press this.\n2. Go to Profiles and add the new template to your profile.\n\nOnly the parts you ticked under Parts are saved.");

            if (NeuroStyle.Button("Save as pose file", "file", NeuroStyle.Clipboard, Wide(1)))
                SaveFile();
            CtrlHelper.AddHoverText("Saves the pose as a .pose file on your computer.\nUse this to share it, to open it in Brio, Anamnesis or Ktisis, or to open it here again later.\nThe whole pose is saved, also the parts you did not tick.");
        }

        using (Im.Disabled(_pose == null || _nodes.Count == 0))
        {
            if (Im.Button("Use my face now as neutral##neutral"u8, Wide(1)))
            {
                var count = _pose!.TakeNeutralFace(LivePose());
                _message = $"Your current face is the starting point now ({count} bones).";
            }
        }
        CtrlHelper.AddHoverText("You normally do not need this. Use it only if a saved expression looks a bit off in the game.\n\n1. Turn your profiles off.\n2. Stand still without any expression.\n3. Press this.\n4. Save the template again.");

        if (_message.Length > 0)
            Im.TextWrapped($"{_message}");
    }

    private Dictionary<string, BonePose> LivePose()
    {
        var bones = new Dictionary<string, BonePose>();
        foreach (var node in _nodes)
        {
            if (node.HasSkin && node.Name.Length > 0 && BonePose.From(node.Rest * node.Skin) is { IsUsable: true } pose)
                bones.TryAdd(node.Name, pose);
        }

        return bones;
    }

    private void TakeLive()
        => Take(LivePose(), "Took the pose");

    private void Take(Dictionary<string, BonePose> bones, string what)
    {
        if (_pose == null)
            return;

        if (_groups == PoseGroup.None)
        {
            _message = "Tick at least one part first.";
            return;
        }

        _pose.Remember();
        var count = _pose.Take(bones, _groups, _positions, _scales);
        _live = false;
        _message = count > 0 ? $"{what}: {count} bones." : "None of the bones of the ticked parts are in this pose.";
        if (_groups == PoseGroup.Face)
            _frameFace = true;
        else
            _frameAll = true;
    }

    private void OpenFile()
        => _files.OpenFileDialog("Open a pose file", ".pose", (chosen, paths) =>
        {
            if (!chosen || paths.FirstOrDefault() is not { } path)
                return;

            try
            {
                Take(PoseFiles.Read(File.ReadAllText(path)), "Opened the pose");
                _name = Path.GetFileNameWithoutExtension(path);
            }
            catch (Exception ex)
            {
                _message = $"Could not open this file: {ex.Message}";
                _logger.Error($"Opening a pose file failed: {ex}");
            }
        }, 1, null, true);

    private void SaveFile()
        => _files.SaveFileDialog("Save the pose", ".pose", string.Concat(_name.Split(Path.GetInvalidFileNameChars())), ".pose", (chosen, path) =>
        {
            if (!chosen || _pose == null)
                return;

            try
            {
                File.WriteAllText(path, PoseFiles.Write(_pose.ToPose()));
                _message = "Saved the pose file.";
            }
            catch (Exception ex)
            {
                _message = $"Could not save the file: {ex.Message}";
                _logger.Error($"Saving a pose file failed: {ex}");
            }
        }, null, true);

    private void SaveTemplate()
    {
        try
        {
            var bones = new Dictionary<string, BoneTransform>();
            foreach (var (bone, edit) in _pose!.ToEdits(_groups))
            {
                var transform = new BoneTransform
                {
                    Translation = edit.Translation, Rotation = edit.Rotation, Scaling = edit.Scaling,
                    PropagateTranslation = edit.Propagate, PropagateRotation = edit.Propagate
                };
                if (transform.IsEdited())
                    bones[bone] = transform;
            }

            if (bones.Count == 0)
            {
                _message = "There is nothing to save: the ticked parts are all neutral.";
                return;
            }

            var template = _templates.Create(_name.Trim(), bones, false);
            _templates.SetSource(template, DataSource.PoseImport);
            _message = $"Saved the template \"{template.Name}\" with {bones.Count} bones. Add it to a profile to wear it. If another template there changes the same bones, put this one where it wins.";
        }
        catch (Exception ex)
        {
            _message = $"Could not save the template: {ex.Message}";
            _logger.Error($"Saving a pose as template failed: {ex}");
        }
    }

    private void LoadModels(ICharacter actor)
    {
        _nextTry = Environment.TickCount64 + 3000;
        try
        {
            if (_models.FindSources(out var problem, actor, true) is not { } sources)
            {
                _message = problem;
                return;
            }

            _loading = true;
            _loadedFor = BoneSkeletonReader.DrawnBody(actor.Address);
            Task.Run(() =>
            {
                try
                {
                    var (parts, _) = ModelMeshLoader.Load(sources.Worn, sources.Body, _models.ReadFile, sources.Deformer, sources.Race, sources.BoneParents, sources.Files);
                    // Weapons have bones of their own, so they would float around.
                    parts.RemoveAll(p => p.Group == "Other" || p.Group == "Gear" && p.Label.StartsWith('w'));
                    var dots = ModelMeshLoader.FindFaceDots(parts, sources.BoneParents);
                    foreach (var (bone, dot) in ModelMeshLoader.FindChestDots(parts))
                        dots.TryAdd(bone, dot);
                    _finished = Tuple.Create<Loaded?, string>(new Loaded(parts, dots), string.Empty);
                }
                catch (Exception ex)
                {
                    _logger.Error($"Loading the models for the pose editor failed: {ex}");
                    _finished = Tuple.Create<Loaded?, string>(null, $"Loading the models failed: {ex.Message}");
                }
            });
        }
        catch (Exception ex)
        {
            _message = "Could not ask Penumbra for the models. Is it loaded?";
            _logger.Error($"Finding the models for the pose editor failed: {ex}");
        }
    }

    private int Twin(int bone)
        => _mirror && bone >= 0 && _pose != null && BoneData.GetBoneMirror(_pose.Names[bone]) is { } known && _pose.Find(known) is var index and >= 0
            ? index
            : _mirror && bone >= 0 && _pose != null ? _pose.Find(OtherSide(_pose.Names[bone])) : -1;

    // Many of the newer face bones are not in the list of Customize+, but their names all end the same way.
    private static string? OtherSide(string name)
        => name.EndsWith("_l", StringComparison.Ordinal) ? name[..^2] + "_r" : name.EndsWith("_r", StringComparison.Ordinal) ? name[..^2] + "_l" : null;

    private void DrawView()
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (NeuroStyle.Button("Face", "viewface", NeuroStyle.View, Vector2.Zero))
            _frameFace = true;
        CtrlHelper.AddHoverText("Zooms in on the face. Only the view changes, not the pose.");
        Im.Line.Same();
        if (NeuroStyle.Button("Whole body", "viewbody", NeuroStyle.View, Vector2.Zero))
            _frameAll = true;
        CtrlHelper.AddHoverText("Zooms out so you see the whole character. Only the view changes, not the pose.");
        Im.Line.Same();
        if (NeuroStyle.Button("Turn around", "viewturn", NeuroStyle.View, Vector2.Zero))
            _yaw += MathF.PI;
        CtrlHelper.AddHoverText("Turns the view to look from the other side. Only the view changes, not the pose.");
        Im.Line.Same();
        var hairShown = _partsMenu.HairShown;
        if (CtrlHelper.Checkbox("Show hair", ref hairShown))
            _partsMenu.HairShown = hairShown;
        CtrlHelper.AddHoverText("Hide the hair if it covers the spot you want to edit.\nIt stays on in the game, and nothing is removed from the pose.");

        Im.Line.Same();
        if (NeuroStyle.Button(_viewTPose ? "Pose: T-pose" : "Pose: yours", "viewtpose", _viewTPose ? NeuroStyle.Selected : NeuroStyle.View, Vector2.Zero))
            _viewTPose = !_viewTPose;
        CtrlHelper.AddHoverText("Yours: shows the pose you edit, or the one you have in the game.\nT-pose: shows your character standing with the arms out, to see the shape of the model.\nOnly the view changes. Bones can be moved again when it is back on Yours.");

        // The look slider and Show / hide at the right end, the same as in the other 3D views.
        _partsMenu.DrawRightEnd(_configuration, _shown?.Parts ?? []);

        var available = Im.ContentRegion.Available;
        var size = new Vector2(MathF.Max(160f * scale, available.X), MathF.Max(200f * scale, available.Y - Im.Font.CalculateSize("X"u8).Y - 2 * Im.Style.ItemSpacing.Y));
        Im.InvisibleButton("##poseView"u8, size);
        var hovered = Im.Item.Hovered();
        var pressed = Im.Item.Activated;
        var bounds = Im.Item.Bounds;
        var (min, max) = (bounds.Minimum, bounds.Maximum);
        var mouse = Im.Mouse.Position;
        var delta = mouse - _lastMouse;
        _lastMouse = mouse;

        var hint = "Waiting for the character to load...";
        var dl = Im.Window.DrawList;
        using (dl.PushClipRect(new global::ImSharp.Rectangle(min, max), true))
        {
            dl.Shape.RectangleFilled(min, max, new Rgba32(22, 18, 28, 255), 4f * scale);
            if (_drawFailed)
            {
                hint = _message;
            }
            else if (_pose != null && (_nodes.Count > 0 || !_live))
            {
                try
                {
                    hint = DrawScene(_pose, min, max, mouse, delta, hovered, pressed);
                }
                catch (Exception ex)
                {
                    // Stop instead of failing again on every frame.
                    _drawFailed = true;
                    _message = $"Could not draw the pose: {ex.Message}";
                    _logger.Error($"Drawing the pose view failed: {ex}");
                }
            }
        }

        Im.Text(hint);
    }

    private string DrawScene(PoseModel pose, Vector2 min, Vector2 max, Vector2 mouse, Vector2 delta, bool hovered, bool pressed)
    {
        var ui = ImGuiHelpers.GlobalScale;
        var size = max - min;
        CollectBones(pose);
        if (_frameFace || _frameAll)
            Frame(size);

        var flat = BoneEditorPanel.MeshViewMatrix(Vector3.Zero, _yaw, _pitch);
        var bone = _live || _viewTPose ? -1 : pose.Find(_selected);
        _gizmo.Place(min, max, bone < 0 ? Quaternion.Identity : pose.Pose[bone].Rotation, flat);

        var down = Im.Mouse.IsDown(MouseButton.Left);
        var clicked = false;
        if (!down)
        {
            _gizmo.Release();
            clicked = _turning && _moved < 4f * ui;
            _turning = false;
        }

        if (pressed && (_live || _viewTPose || !_gizmo.Press(mouse, bone >= 0)))
        {
            _turning = true;
            _moved = 0f;
        }
        else if (pressed && _gizmo.IsDragging)
        {
            pose.Remember();
        }

        if (_gizmo.IsDragging && bone >= 0)
        {
            if (!pressed && delta != Vector2.Zero)
            {
                pose.Set(bone, _gizmo.Drag(pose.Pose[bone], Im.Io.KeyShift ? delta * 0.2f : delta, _scale));
                if (Twin(bone) is var twin and >= 0)
                    pose.Mirror(bone, twin);
                CollectBones(pose);
            }
        }
        else if (_turning && !pressed)
        {
            _moved += MathF.Abs(delta.X) + MathF.Abs(delta.Y);
            _yaw -= delta.X * 0.01f;
            _pitch = Math.Clamp(_pitch + delta.Y * 0.01f, -1.5f, 1.5f);
        }

        if (hovered && !_gizmo.IsDragging)
        {
            if (Im.Mouse.IsDown(MouseButton.Right))
                _pan += delta;
            var wheel = Im.Io.MouseWheel;
            if (wheel != 0)
                _scale = Math.Clamp(_scale * MathF.Pow(1.12f, wheel), 30f, 30000f);
        }

        var view = BoneEditorPanel.MeshViewMatrix(_center, _yaw, _pitch)
            * Matrix4x4.CreateScale(_scale, -_scale, _scale)
            * Matrix4x4.CreateTranslation(size.X * 0.5f + _pan.X, size.Y * 0.5f + _pan.Y, 0f);
        DrawMeshes(view, min, size);

        // One dot for every bone of the ticked parts.
        var dl = Im.Window.DrawList;
        _dots.Clear();
        for (var i = 0; i < pose.Names.Length; i++)
        {
            if ((pose.Groups[i] & _groups) == 0 || !_places.TryGetValue(pose.Names[i], out var place))
                continue;

            var seen = Vector3.Transform(place, view);
            _dots.Add((pose.Names[i], min + new Vector2(seen.X, seen.Y)));
        }

        var overGizmo = !_live && _gizmo.IsOver(mouse);
        var near = _dots.Where(d => Vector2.Distance(d.Screen, mouse) < 12f * ui).OrderBy(d => Vector2.Distance(d.Screen, mouse)).ToList();
        if (clicked && near.Count > 0)
        {
            // Clicking again goes on to the next bone in the same spot.
            var stack = near.Where(d => Vector2.Distance(d.Screen, near[0].Screen) < 4f * ui).Select(d => d.Name).ToList();
            var current = stack.IndexOf(_selected ?? string.Empty);
            _selected = stack[(current + 1) % stack.Count];
        }

        foreach (var (name, screen) in _dots)
        {
            if (!_live && name == _selected)
            {
                dl.Shape.CircleFilled(screen, 10f * ui, new Rgba32(255, 140, 200, 70));
                dl.Shape.CircleFilled(screen, 5.5f * ui, new Rgba32(255, 140, 200, 230));
            }
            else
            {
                dl.Shape.CircleFilled(screen, 2.8f * ui, new Rgba32(235, 235, 255, (byte)(_live ? 110 : 220)));
            }
        }

        var pointing = hovered && !overGizmo && !_gizmo.IsDragging && near.Count > 0;
        if (pointing)
            dl.Shape.Circle(near[0].Screen, 7f * ui, new Rgba32(255, 255, 255, 220), 1.5f);

        if (_live)
            return pointing ? $"{BoneData.GetBoneDisplayName(near[0].Name)}. Press Take this pose to edit." : "Live view. Left-drag turns it, right-drag moves it, scroll zooms.";

        bone = pose.Find(_selected);
        _gizmo.Place(min, max, bone < 0 ? Quaternion.Identity : pose.Pose[bone].Rotation, flat);
        _gizmo.Draw(mouse, hovered, bone >= 0);
        if (pointing)
            return $"{BoneData.GetBoneDisplayName(near[0].Name)}. Click to pick it, click again for the next one in the same spot.";
        if (overGizmo || _gizmo.IsDragging)
            return bone < 0 ? "Click a bone dot first, then use the gizmo." : "Drag to change the bone. Hold Shift for small steps.";

        return "Click a dot to pick a bone. Left-drag turns the view, right-drag moves it, scroll zooms.";
    }

    /// <summary>Where every bone and its dot is, from the live character or the edited pose.</summary>
    private void CollectBones(PoseModel pose)
    {
        _skins.Clear();
        _places.Clear();
        if (_viewTPose && _nodes.Count > 0)
        {
            _tposeNodes.Clear();
            _tposeNodes.AddRange(_nodes);
            ViewerTPose.Apply(_tposeNodes, new Dictionary<string, ViewerBoneEdit>());
            foreach (var node in _tposeNodes)
            {
                if (node.Name.Length == 0 || !node.HasSkin)
                    continue;

                _skins.TryAdd(node.Name, node.Skin);
                _places.TryAdd(node.Name, node.Position);
            }
        }
        else if (_live)
        {
            foreach (var node in _nodes)
            {
                if (node.Name.Length == 0 || !node.HasSkin)
                    continue;

                _skins.TryAdd(node.Name, node.Skin);
                _places.TryAdd(node.Name, node.Position);
            }
        }
        else
        {
            for (var i = 0; i < pose.Names.Length; i++)
            {
                if (pose.Names[i].Length == 0)
                    continue;

                _skins[pose.Names[i]] = pose.Skin(i);
                _places[pose.Names[i]] = pose.Pose[i].Position;
            }
        }

        // Face bones sit deep in the head, so their dots go on the skin they move.
        if (_shown == null)
            return;

        foreach (var (name, dot) in _shown.Dots)
        {
            if (_places.ContainsKey(name) && dot.At(_skins) is { } onSkin)
                _places[name] = onSkin;
        }
    }

    private void Frame(Vector2 size)
    {
        var face = _frameFace;
        _frameFace = _frameAll = false;
        _pan = Vector2.Zero;
        _pitch = 0.05f;
        _yaw = 0f;
        if (_skins.TryGetValue(PoseModel.Head, out var head))
        {
            // Models look along Z before they are posed.
            var front = Vector3.TransformNormal(Vector3.UnitZ, head);
            if (new Vector2(front.X, front.Z).Length() > 0.2f * front.Length())
                _yaw = MathF.Atan2(-front.X, front.Z);
        }

        var places = _pose!.Names.Where((n, i) => _pose.Groups[i] == PoseGroup.Face == face && _pose.Groups[i] != PoseGroup.None && _places.ContainsKey(n))
            .Select(n => _places[n]).ToList();
        if (places.Count == 0)
            return;

        var (low, high) = (places.Aggregate(Vector3.Min), places.Aggregate(Vector3.Max));
        _center = (low + high) * 0.5f;
        var extent = high - low;
        _scale = MathF.Min(size.X, size.Y) * (face ? 0.6f : 0.85f) / MathF.Max(0.05f, MathF.Max(extent.X, MathF.Max(extent.Y, extent.Z)));
    }

    private void DrawMeshes(in Matrix4x4 view, Vector2 min, Vector2 size)
    {
        if (_shown == null)
            return;

        var (width, height) = (Math.Clamp((int)MathF.Ceiling(size.X), 1, 4096), Math.Clamp((int)MathF.Ceiling(size.Y), 1, 4096));
        var hash = new HashCode();
        hash.Add(_shown);
        hash.Add(view);
        hash.Add(width);
        hash.Add(height);
        hash.Add(_partsMenu.Key);
        hash.Add(_configuration.UISettings.PolygonLook);
        hash.Add(_live);
        hash.Add(_viewTPose);
        if (_live || _viewTPose)
        {
            foreach (var node in _nodes)
                hash.Add(node.Skin);
        }
        else
        {
            hash.Add(_pose);
            hash.Add(_pose!.Version);
        }

        var key = hash.ToHashCode();
        if (_image == null || key != _imageKey)
        {
            _drawn.Clear();
            _looks.Clear();
            _tints.Clear();
            foreach (var part in _shown.Parts)
            {
                if (!_partsMenu.IsShown(part, _shown.Parts))
                    continue;

                var palette = new Matrix4x4[part.BoneNames.Length];
                var available = new bool[palette.Length];
                for (var i = 0; i < palette.Length; i++)
                {
                    available[i] = _skins.TryGetValue(part.BoneNames[i], out var skin);
                    palette[i] = skin * view;
                }

                var fallback = (_skins.TryGetValue(part.Group is "Face" or "Hair" or "Ear" ? PoseModel.Head : "j_kosi", out var main) ? main : Matrix4x4.Identity) * view;
                if (part.Screen.Length != part.Positions.Length)
                    part.Screen = new Vector3[part.Positions.Length];
                Parallel.For(0, (part.Positions.Length + 2047) / 2048, block =>
                {
                    for (var v = block * 2048; v < Math.Min(part.Positions.Length, (block + 1) * 2048); v++)
                        part.Screen[v] = part.Skin(v, palette, available, fallback);
                });
                _partsMenu.AddTo(part, _drawn, _looks, _tints, _configuration.UISettings.PolygonLook);
            }

            Parallel.ForEach(_looks.Distinct(), part => part.UpdateShades());
            _rasterizer.Render(width, height, _drawn, null, _looks, _tints, _configuration.UISettings.PolygonLook > 0);
            var image = _textures.CreateFromRaw(RawImageSpecification.Rgba32(width, height), _rasterizer.Pixels, "PoseViewer");
            _image?.Dispose();
            (_image, _imageKey) = (image, key);
        }

        Im.Window.DrawList.Image(_image.Id, min, min + new Vector2(width, height));
    }
}
