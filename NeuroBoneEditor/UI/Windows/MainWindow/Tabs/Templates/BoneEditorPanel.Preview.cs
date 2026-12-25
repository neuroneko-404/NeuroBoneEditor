using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Extensions;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Templates.Data;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>Your own body with a body shape on it, to look at before wearing or editing it. Nothing changes in the game.</summary>
public partial class BoneEditorPanel
{
    // The whole body is in view, and not one of the parts.
    private const int WholeBody = -2;

    private bool _previewing;

    // Another outfit than the one you wear, while that is what is shown.
    private LookModels? _look;
    private List<ViewerModelPart>? _lookShown;
    private readonly ViewerPartsMenu _lookMenu = new(true);
    private Guid _lookId;
    private ViewerPose _lookPose = ViewerPose.A;
    // The other arms and legs of the drawing, faint behind the body.
    private Dictionary<string, Matrix4x4>? _otherLimbs;
    private VitruvianFrame? _lookFrame;
    private int _lookFrameKey;
    private float? _lookCrown;
    private List<ViewerModelPart>? _ownCrownOf;
    private float? _ownCrown;
    private Vector2 _framedSize;
    // Whether the ruler was there when the view was framed, as it takes room at the side.
    private bool _framedRuler;
    private float _framedScale;

    /// <summary>The character you are playing, also while nothing is edited.</summary>
    private nint GetOwnAddress()
    {
        try
        {
            foreach (var (_, actor) in _gameObjectService.FindActorsByIdentifierIgnoringOwnership(_gameObjectService.GetCurrentPlayerActorIdentifier()))
            {
                if (actor.Valid)
                    return actor.Address;
            }
        }
        catch (Exception)
        {
            // Not logged in, or between two places.
        }

        return 0;
    }

    /// <summary>Fills the room that is left with your body.</summary>
    /// <param name="templates">What is on it. If two change the same bone, the last one wins, as in a profile.</param>
    /// <param name="below">Shown under the picture.</param>
    /// <param name="look">What it wears, or null for your bare body.</param>
    /// <param name="lookId">Whose look it is, which decides how it stands, with the circle and square of the Vitruvian Man behind it.</param>
    /// <param name="over">Draws on top of the picture, given its corners.</param>
    /// <returns>Whether the picture was clicked, and not dragged to turn it.</returns>
    public bool DrawPreview(IEnumerable<Template> templates, string below, LookModels? look = null, Guid lookId = default, Action<Vector2, Vector2>? over = null, bool ruler = false)
    {
        // The view belongs to the bones that are edited until that is finished.
        if (IsEditorActive)
        {
            NeuroStyle.Note("Finish bone editing first to see this on your body.");
            return false;
        }

        (_previewing, _look, _lookId, _rulerAlways) = (true, look, lookId, ruler);
        try
        {
            return DrawPreviewView(templates, below, over);
        }
        finally
        {
            (_previewing, _look, _rulerAlways) = (false, null, false);
        }
    }

    private float _pressMoved;
    private float _belowHeight;
    private bool _frontAsked;
    // NeuroLink has no pose menu: there the two figures of the drawing take turns.
    private bool _lookSpread = true;

    /// <summary>Which figure of the drawing is bright. The arms and legs of the other one are faint behind the body.</summary>
    private bool SpreadInFront
        => _look != null ? _configuration.EditorConfiguration.StanceNow switch { LookStance.Straight => false, LookStance.Spread => true, _ => _lookSpread } : _configuration.EditorConfiguration.SpreadInFront;

    private (Guid Preset, Guid Outfit) _frontOf;

    /// <summary>Turns the look in the picture to the front again, and fits it in the picture.</summary>
    public void ShowLookFront()
        => _frontAsked = true;

    /// <summary>The view of NeuroLink and of the templates: the body with these templates, without anything to edit.</summary>
    private bool DrawPreviewView(IEnumerable<Template> templates, string below, Action<Vector2, Vector2>? over)
    {
        var address = GetOwnAddress();
        if (_look == null)
        {
            LoadModelsIfNeeded(address);
        }
        else if (_lookShown != _look.Parts)
        {
            _lookShown = _look.Parts;
            _meshImageFailed = false;
            _viewFramedPart = -1;
            _lookCrown = CrownOf(_look.Parts);
        }

        _lookMenu.ClothesShown = _configuration.EditorConfiguration.LookClothes;
        TurnToPage(_look != null ? 2 : _rulerAlways ? 1 : 0);
        if (PoseChanged())
            ResetView();
        // Another preset or another outfit is looked at from the front again.
        if (_look != null && (_frontAsked || (_lookId, _look.Outfit) != _frontOf))
        {
            // The outfit is found a moment after the preset. That is not another change.
            if (_frontAsked || _lookId != _frontOf.Preset || (_look.Outfit != Guid.Empty && _frontOf.Outfit != Guid.Empty))
                _lookSpread = !_lookSpread;
            (_frontAsked, _frontOf) = (false, (_lookId, _look.Outfit));
            ResetView();
        }

        var ready = false;
        try
        {
            // A preset for another race stands on the bones of that race.
            if (_look?.Bones is { } bones)
            {
                _viewNodes.Clear();
                _viewNodes.AddRange(bones);
                ready = address != 0;
            }
            else
            {
                ready = address != 0 && BoneSkeletonReader.Read(address, _viewNodes);
            }

            _viewBones.Clear();
            if (ready)
            {
                _viewEdits.Clear();
                foreach (var template in templates.Reverse())
                    ViewerBoneEdit.Collect(template, _viewEdits);
                FindLookFrame();
                // Standing still, as the live pose already has the body shape in it that is worn now.
                ViewerTPose.Apply(_viewNodes, _viewEdits, _look != null ? _lookPose : ShownPose ?? ViewerPose.A);
                foreach (var node in _viewNodes)
                {
                    if (node.HasSkin && node.Name.Length > 0)
                        _viewBones.TryAdd(node.Name, node.Skin);
                }
            }
        }
        catch (Exception)
        {
            ready = false;
            _viewNodes.Clear();
        }

        var scale = ImGuiHelpers.GlobalScale;
        var available = Im.ContentRegion.Available;
        var width = MathF.Max(160f * scale, available.X);
        var size = new Vector2(width, MathF.Max(260f * scale, available.Y));
        var pad = 10f * scale;
        var textLeft = RulerShown ? BodyGuide.RulerWidth : 0f;
        _belowHeight = below.Length == 0 ? _look != null && RulerShown ? BodyGuide.RulerHeight : 0f : Im.Font.CalculateSize(below, true, width - textLeft - 2f * pad).Y + 1.5f * pad + (RulerShown ? BodyGuide.RulerHeight : 0f);
        var free = FreeViewSize(size);
        Im.InvisibleButton("##bodyPreview"u8, size);
        var (hovered, activated) = (Im.Item.Hovered(), Im.Item.Activated);
        var (min, max) = (Im.Item.Bounds.Minimum, Im.Item.Bounds.Maximum);
        var mouse = Im.Mouse.Position;
        var delta = mouse - _viewLastMouse;
        _viewLastMouse = mouse;

        var clicked = false;
        var dl = Im.Window.DrawList;
        using (dl.PushClipRect(new global::ImSharp.Rectangle(min, max), true))
        {
            DrawStudio(dl, min, max, 4f * scale);
            if (ready)
            {
                if (_viewFaceForward)
                    FaceForward();
                // In a window of another size it has to fit again, unless you moved the view yourself.
                if (_viewFramedPart != WholeBody || (_framedSize != free || _framedRuler != RulerShown) && _viewScale == _framedScale)
                    FrameWholeBody(free);
                var pressed = _viewDragging;
                _pressMoved = activated ? 0f : _pressMoved + delta.Length();
                MoveCamera(activated ? Vector2.Zero : delta, hovered, activated);
                clicked = pressed && !_viewDragging && hovered && _pressMoved < 5f * scale;
                if (_look is { Parts.Count: > 0 } && CircleShown || FrameShown)
                    DrawLookFrame(min, size);
            }

            if (!ready || DrawMeshLayer(min, max, []) == null)
                dl.Text(min + new Vector2(14f, 12f) * scale, _configuration.EditorConfiguration.StudioIsLight ? new Rgba32(60, 50, 75, 255) : NeuroList.Paint(NeuroList.SoftText),
                    !ready ? "Your character is not loaded yet." : _look != null ? _look.Status : _meshImageFailed || !_modelLoading && _modelParts.Count == 0 ? _modelStatus : "Loading your body...");
            else
                over?.Invoke(min, max);
            if (ready)
                DrawRuler(min, max, min + free * 0.5f, mouse, hovered && !_viewDragging);
            if (below.Length > 0)
            {
                // In the view itself, so the body has all the room there is. Dark behind it, for when you zoom in.
                var corner = new Vector2(min.X + textLeft, max.Y - _belowHeight);
                dl.Shape.RectangleFilled(corner, new Vector2(max.X, max.Y - (RulerShown ? BodyGuide.RulerHeight : 0f)), new Rgba32(22, 18, 28, 215));
                dl.Text(Im.Font.Current, Im.Font.CurrentSize, corner + new Vector2(pad, pad * 0.5f), NeuroList.Paint(NeuroList.SoftText), below, width - textLeft - 2f * pad);
            }
        }

        return clicked;
    }

    /// <summary>The pieces of clothes to show or hide in the picture of NeuroLink. It is in the settings, so the picture has all the room.</summary>
    public void DrawLookClothes(LookModels look, float width)
    {
        look.Keep();
        _lookMenu.Draw(_configuration, look.Parts, width);
        // There is no picture here in which it could light up.
        _lookMenu.Unlight();
    }

    /// <summary>The color of the studio box behind the body.</summary>
    private Rgba32 Studio
        => _configuration.EditorConfiguration.StudioNow switch
        {
            6 => new Rgba32(34, 25, 48, 255),
            7 => new Rgba32(206, 198, 234, 255),
            _ => new Rgba32(22, 18, 28, 255),
        };

    /// <summary>The box behind the body: one color, or a soft change from the top to the bottom.</summary>
    private void DrawStudio(Im.DrawList dl, Vector2 min, Vector2 max, float rounding)
    {
        // Each of these fades from the top to the bottom. Anything else is the plain dark box.
        (Rgba32 Top, Rgba32 Bottom)? change = _configuration.EditorConfiguration.StudioNow switch
        {
            5 => (new Rgba32(176, 176, 184, 255), new Rgba32(48, 46, 56, 255)),
            6 => (new Rgba32(62, 44, 88, 255), new Rgba32(16, 12, 24, 255)),
            7 => (new Rgba32(245, 190, 222, 255), new Rgba32(170, 206, 245, 255)),
            _ => null,
        };
        if (change is not var (top, bottom))
        {
            dl.Shape.RectangleFilled(min, max, Studio, rounding);
            return;
        }

        dl.Shape.RectangleMulticolor(min, max, top, top, bottom, bottom);
    }

    /// <summary>How high the top of the head is, without ears, horns and hair.</summary>
    private static float? CrownOf(List<ViewerModelPart> parts)
    {
        var highest = parts.Where(p => p.Group == "Face").SelectMany(p => p.Positions).Where(p => MathF.Abs(p.X) < 0.03f).Select(p => p.Y).DefaultIfEmpty(0f).Max();
        return highest > 0f ? highest : null;
    }

    /// <summary>Only when the preset, the body shape or the head changed, as it takes a few more poses.</summary>
    private void FindLookFrame()
    {
        if (_look == null)
        {
            if (ShownPose != ViewerPose.Vitruvian)
                return;
        }

        var crown = _look == null ? OwnCrown() : _lookCrown;
        var hash = new HashCode();
        hash.Add(_look == null);
        hash.Add(_lookId);
        hash.Add(crown);
        hash.Add(SpreadInFront);
        hash.Add(LookStanding);
        hash.Add(CircleShown);
        var soles = Soles();
        hash.Add(soles);
        foreach (var node in _viewNodes)
            hash.Add(node.Rest);
        foreach (var (bone, edit) in _viewEdits)
        {
            hash.Add(bone);
            hash.Add(edit);
        }

        var key = hash.ToHashCode();
        if (key == _lookFrameKey)
            return;

        _lookFrameKey = key;
        _lookFrame = VitruvianFrame.Of(_viewNodes, _viewEdits, crown, _look == null, soles);
        // While you edit, the view stays where you put it.
        if (_look != null)
            _viewFramedPart = -1;
        (_lookPose, _otherLimbs) = (LookStanding ?? ViewerPose.A, null);
        if (_lookFrame is not { } frame)
            return;

        if (LookStanding != null)
        {
            var posed = _viewNodes.ToList();
            ViewerTPose.Apply(posed, _viewEdits, _lookPose);
            _lookFrame = frame.Around(posed, crown, soles);
            _logger.Debug($"NeuroLink preview: {_lookFrame.Side / frame.Side:P1} of the straight height in this pose.");
            return;
        }

        // As on the drawing: straight arms go with closed legs in the square, raised arms with spread legs in the circle.
        var spread = SpreadInFront;
        _lookPose = frame.Pose(spread, spread);
        if (!CircleShown)
            return;

        var others = _viewNodes.ToList();
        ViewerTPose.Apply(others, _viewEdits, frame.Pose(!spread, !spread));
        _otherLimbs = new Dictionary<string, Matrix4x4>();
        foreach (var node in others)
        {
            if (node.HasSkin && node.Name.Length > 0)
                _otherLimbs.TryAdd(node.Name, node.Skin);
        }
    }

    /// <summary>How the look stands, or null for one of the two figures of the drawing.</summary>
    private ViewerPose? LookStanding
        => _look == null ? null : _configuration.EditorConfiguration.StanceNow switch
        {
            LookStance.Idle     => _look.IdlePose ?? ViewerPose.A,
            LookStance.A        => ViewerPose.A,
            LookStance.T        => ViewerPose.T,
            LookStance.Star     => ViewerPose.Star,
            LookStance.Together => ViewerPose.Together,
            _                   => null,
        };

    /// <summary>Whether the circle and square are behind the body. That is a choice for NeuroLink, and a tick at the poses in the bone editor.</summary>
    private bool CircleShown
        => _look == null || _configuration.EditorConfiguration.CircleNow;

    /// <summary>Whether your own body stands in the circle and square now.</summary>
    private bool FrameShown
        => _look == null && !_rulerAlways && ShownPose == ViewerPose.Vitruvian && _configuration.EditorConfiguration.ShowPerfectFrame && _lookFrame != null;

    /// <summary>How the body compares with the drawing.</summary>
    private string FrameHint()
        => _lookFrame!.Hint;

    /// <summary>The circle and square behind the body, in the colors of the icon. They turn with the body.</summary>
    private void DrawLookFrame(Vector2 min, Vector2 size)
    {
        if (_lookFrame is not { } frame)
            return;

        var origin = min + FreeViewSize(size) * 0.5f;
        BodyGuide.DrawFrame(frame, point => ViewProject(point, origin));
    }

    /// <summary>Turns, moves and zooms the view with the mouse.</summary>
    private void MoveCamera(Vector2 delta, bool hovered, bool activated)
    {
        if (activated)
            _viewDragging = true;
        if (!Im.Mouse.IsDown(MouseButton.Left))
            _viewDragging = false;
        if (_viewDragging)
        {
            _viewYaw -= delta.X * 0.01f;
            _viewPitch = Math.Clamp(_viewPitch + delta.Y * 0.01f, -1.5f, 1.5f);
        }

        if (!hovered)
            return;

        if (Im.Mouse.IsDown(MouseButton.Right))
            _viewPan += delta;
        if (Im.Io.MouseWheel is var wheel and not 0)
            _viewScale = Math.Clamp(_viewScale * MathF.Pow(1.12f, wheel), 30f, 30000f);
    }

    /// <summary>From head to toes. Hair and tails that swing do not count, or the body would be small.</summary>
    private void FrameWholeBody(Vector2 size)
    {
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        foreach (var node in _viewNodes)
        {
            if (node.Name.Length == 0 || BoneData.GetBoneFamily(node.Name) is not (BoneData.BoneFamily.Face or BoneData.BoneFamily.Eyes or BoneData.BoneFamily.Spine
                    or BoneData.BoneFamily.Chest or BoneData.BoneFamily.Arms or BoneData.BoneFamily.Hands or BoneData.BoneFamily.Legs or BoneData.BoneFamily.Feet))
                continue;

            low = Vector3.Min(low, node.Position);
            high = Vector3.Max(high, node.Position);
        }

        if (low.X > high.X)
            return;

        // The bones end at the eyes and ankles, so there is some room for the head and feet.
        var room = high - low + new Vector3(0.15f, 0.30f, 0f);
        _viewCenter = (low + high) * 0.5f + new Vector3(0f, 0.06f, 0f);
        if ((_look != null && CircleShown || FrameShown) && _lookFrame is { } frame)
        {
            var around = new Vector3(frame.Radius, frame.Radius, 0f);
            low = Vector3.Min(frame.CircleMiddle - around, frame.SquareLow);
            high = Vector3.Max(frame.CircleMiddle + around, frame.SquareLow + new Vector3(frame.Side, frame.Side, 0f));
            (room, _viewCenter) = (high - low, (low + high) * 0.5f);
        }

        // With a title above the head.
        var above = _look == null ? 0f : MathF.Min(70f * ImGuiHelpers.GlobalScale, size.Y * 0.2f);
        // Beside the ruler and above it, so it covers none of the circle. The text below may have left room for it already.
        var beside = RulerRoom;
        var under = RulerShown && !(_previewing && _belowHeight > 0f) ? BodyGuide.RulerHeight : 0f;
        _viewScale = MathF.Max(30f, 0.94f * MathF.Min((size.X - beside) / MathF.Max(room.X, 0.1f), (size.Y - above - under) / MathF.Max(room.Y, 0.1f)));
        _viewPan = new Vector2(beside * 0.5f, (above - under) * 0.5f);
        _framedRuler = RulerShown;
        _viewFramedPart = WholeBody;
        (_framedSize, _framedScale) = (size, _viewScale);
    }

    private static float PartWidth
        => NeuroStyle.RoomFor(12, 104f);

    /// <summary>The body parts below each other, left of the body, with how many bones of each are changed.</summary>
    /// <returns>Whether one was clicked. That part is then the open one.</returns>
    private bool DrawPartColumn(Template? template)
    {
        var clicked = false;
        var scale = ImGuiHelpers.GlobalScale;
        var changed = new int[CreatorPartNames.Length];
        foreach (var (bone, transform) in template?.Bones ?? [])
        {
            if (!transform.IsEdited())
                continue;

            var family = BoneData.GetBoneFamily(bone);
            for (var i = 0; i < changed.Length; i++)
            {
                if (InCreatorPart(i, family))
                    changed[i]++;
            }
        }

        var size = new Vector2(PartWidth, BarHeight);
        using var group = Im.Group();
        for (var i = 0; i < CreatorPartNames.Length; i++)
        {
            var open = IsEditorActive && i == _creatorPart;
            if (NeuroStyle.Button(string.Empty, $"part_{i}", open ? NeuroStyle.Selected : NeuroStyle.Choice, size))
                (_creatorPart, clicked) = (i, true);
            var (min, max) = (Im.Item.Bounds.Minimum, Im.Item.Bounds.Maximum);
            Im.Tooltip.OnHover(changed[i] == 0 ? $"{CreatorPartNames[i]}: nothing changed yet." : $"{CreatorPartNames[i]}: {changed[i]} bone{(changed[i] == 1 ? " is" : "s are")} changed.",
                HoveredFlags.AllowWhenDisabled);

            var dl = Im.Window.DrawList;
            var y = MathF.Round((min.Y + max.Y - Im.Style.TextHeight) * 0.5f);
            dl.Text(new Vector2(min.X + 10f * scale, y), NeuroList.Paint(open || changed[i] > 0 ? NeuroStyle.Bright : NeuroList.SoftText), CreatorPartNames[i]);
            if (changed[i] == 0)
                continue;

            var count = $"{changed[i]}";
            dl.Text(new Vector2(max.X - 10f * scale - Im.Font.CalculateSize(count).X, y), NeuroList.Paint(NeuroStyle.Selected), count);
        }

        return clicked;
    }
}
