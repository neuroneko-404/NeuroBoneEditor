using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Extensions;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The bone editor: this file has the 3D view and its dots.</summary>
public partial class BoneEditorPanel
{
    private readonly List<BoneNode> _viewNodes = new();
    private readonly List<Vector2> _viewScreen = new();
    private readonly List<bool> _viewInPart = new();
    private readonly List<bool> _viewClickable = new();
    private readonly HashSet<string> _viewNames = new();
    private readonly Dictionary<string, Matrix4x4> _viewBones = new();
    private float _viewYaw;
    private bool _viewFaceForward = true;
    private float _viewPitch = 0.1f;
    private float _viewScale = 400f;
    private Vector3 _viewCenter;
    private Vector2 _viewPan;
    private Vector2 _viewLastMouse;
    private float _viewMoved;
    private bool _viewDragging;
    private int _viewFramedPart = -1;
    private string? _viewSelected;
    private bool _creatorShowViewer = true;
    // The still pose shown instead of the live one, or null for the live pose.
    private ViewerPose? _viewPose;
    private ViewerPose? _poseBefore;

    /// <summary>The pose that is shown, or null for live. Until one is picked, a template stands as the Vitruvian Man, to compare its sizes before you edit. A profile stands the way the body was made.</summary>
    private ViewerPose? ShownPose
        => _rulerAlways ? ViewerPose.AsMade : _viewPose ?? (IsEditorActive ? null : ViewerPose.Vitruvian);

    /// <summary>Whether another pose is shown than the last time, which needs other room.</summary>
    private bool PoseChanged()
    {
        var pose = _look != null ? _poseBefore : ShownPose;
        if (pose == _poseBefore)
            return false;

        _poseBefore = pose;
        return true;
    }
    // Once after picking the Vitruvian Man, or after Center. Another body part tab zooms in on that part as always.
    private bool _showWholeFrame;
    private readonly Dictionary<string, ViewerBoneEdit> _viewEdits = new();

    /// <summary>The 3D view of the bone editor: loads what it needs and draws the scene.</summary>
    private void DrawSkeletonViewer()
    {
        LoadModelsIfNeeded(GetEditedCharacterAddress());

        TurnToPage(0);
        if (PoseChanged())
            ResetView();

        var haveSkeleton = false;
        try
        {
            var address = GetEditedCharacterAddress();
            haveSkeleton = address != 0 && BoneSkeletonReader.Read(address, _viewNodes);
            if (haveSkeleton && _viewPose != null)
            {
                CollectViewEdits();
                FindLookFrame();
                ViewerTPose.Apply(_viewNodes, _viewEdits, _viewPose);
            }

            _viewBones.Clear();
            foreach (var node in _viewNodes)
            {
                if (node.HasSkin && node.Name.Length > 0)
                    _viewBones.TryAdd(node.Name, node.Skin);
            }
        }
        catch (Exception)
        {
            _viewNodes.Clear();
        }

        var scale = ImGuiHelpers.GlobalScale;
        // All the room there is, except for the line of help text below.
        var available = Im.ContentRegion.Available;
        var helpLine = Im.Font.CalculateSize("X"u8).Y + 2 * Im.Style.ItemSpacing.Y;
        var size = new Vector2(MathF.Max(160f * scale, available.X), MathF.Max(440f * scale, available.Y - helpLine));
        Im.InvisibleButton("##skeletonView"u8, size);
        var hovered = Im.Item.Hovered();
        var activated = Im.Item.Activated;
        var deactivated = Im.Item.Deactivated;
        var bounds = Im.Item.Bounds;
        var min = bounds.Minimum;
        var max = bounds.Maximum;
        var mouse = Im.Mouse.Position;
        var delta = mouse - _viewLastMouse;
        _viewLastMouse = mouse;

        // Always finish a gizmo drag, so it becomes one undo step.
        if (deactivated || !Im.Mouse.IsDown(MouseButton.Left))
            StopGizmo();

        // The clipping has to end before the panel and the help text, which are outside of it.
        string hint;
        var dl = Im.Window.DrawList;
        using (NeuroTheme.OnDark())
        using (dl.PushClipRect(new global::ImSharp.Rectangle(min, max), true))
        {
            DrawStudio(dl, min, max, 4f * scale);
            hint = haveSkeleton
                ? DrawViewerScene(min, max, mouse, delta, hovered, activated, deactivated)
                : "Waiting for the character to load...";
        }

        if (haveSkeleton && !string.IsNullOrEmpty(_viewSelected))
        {
            DrawValuesPanel(min, max);
            ShowDotOnCharacter(_viewSelected);
        }

        Im.Text(Environment.TickCount64 < _noticeUntil ? _notice : hint);
    }

    /// <summary>Draws the character, dots and gizmo and handles the mouse. Returns the help text to show.</summary>
    private string DrawViewerScene(Vector2 min, Vector2 max, Vector2 mouse, Vector2 delta, bool hovered, bool activated, bool deactivated)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var size = FreeViewSize(max - min);
        var origin = min + size * 0.5f;
        var dl = Im.Window.DrawList;
        if (_viewFaceForward)
            FaceForward();

        if (_viewFramedPart != _creatorPart)
            FrameViewer(size);
        // The ruler came or went while the whole body fits: fit it again, beside the ruler.
        else if (FrameShown && _framedRuler != RulerShown && _viewScale == _framedScale)
        {
            FrameWholeBody(size);
            _viewFramedPart = _creatorPart;
        }
        if (FrameShown)
            DrawLookFrame(min, max - min);

        PlaceGizmo(min, max, FindViewNode(_viewSelected));
        var gizmoBusy = UpdateGizmo(mouse, delta, hovered, activated);
        if (activated && gizmoBusy)
        {
            _heldSince = Environment.TickCount64;
            ShowMarks();
        }
        else if (gizmoBusy && Im.Mouse.IsDown(MouseButton.Left) && Environment.TickCount64 - _heldSince > HoldAfter)
            HideMarks();

        if (activated && !gizmoBusy)
        {
            _viewDragging = true;
            _viewMoved = 0f;
        }

        if (_viewDragging && Im.Mouse.IsDown(MouseButton.Left))
        {
            _viewMoved += MathF.Abs(delta.X) + MathF.Abs(delta.Y);
            _viewYaw -= delta.X * 0.01f;
            _viewPitch = Math.Clamp(_viewPitch + delta.Y * 0.01f, -1.5f, 1.5f);
        }

        if (hovered && Im.Mouse.IsDown(MouseButton.Right))
            _viewPan += delta;

        var wheel = Im.Io.MouseWheel;
        if (hovered && wheel != 0)
            _viewScale = Math.Clamp(_viewScale * MathF.Pow(1.12f, wheel), 30f, 30000f);

        _viewScreen.Clear();
        _viewInPart.Clear();
        _viewClickable.Clear();
        _viewNames.Clear();
        foreach (var node in _viewNodes)
        {
            _viewScreen.Add(ViewProject(DotPosition(node), origin));
            _viewInPart.Add(node.Name.Length > 0 && InCreatorPart(_creatorPart, BoneData.GetBoneFamily(node.Name)));
            // The face and hair repeat some body bones; one dot each is enough.
            _viewClickable.Add(node.Name.Length > 0 && _viewNames.Add(node.Name) && BoneDotShown(node.Name) && MovesSomething(node.Name));
        }

        // The picture can be a moment older than the bones. The dots go where they are on the picture, so they never slide over it.
        var count = _viewNodes.Count;
        var marks = _viewScreen.Concat(_viewNodes.Select(n => ViewProject(n.Position, origin))).Select(s => s - min).ToArray();
        if (DrawMeshLayer(min, max, marks) is { } pictured && pictured.Length == marks.Length)
            marks = pictured;
        for (var i = 0; i < count; i++)
            _viewScreen[i] = min + marks[i];

        var lineOff = new Rgba32(120, 120, 140, (byte)(_showSkeleton ? 70 : 0));
        var lineOn = new Rgba32(200, 200, 230, (byte)(_showSkeleton ? 170 : 0));
        for (var i = 0; i < _viewNodes.Count; i++)
        {
            var parent = _viewNodes[i].Parent;
            if (parent < 0 || parent >= _viewNodes.Count || !BoneDotShown(_viewNodes[i].Name) || !MovesSomething(_viewNodes[i].Name)
                || BoneCategory(_viewNodes[parent].Name) == Roots && !BoneDotShown(_viewNodes[parent].Name))
                continue;

            var on = _viewInPart[i];
            dl.Shape.Line(_viewScreen[parent], _viewScreen[i], on ? lineOn : lineOff, on ? 1.5f * scale : 1f);
        }

        var pickRadius = 14f * scale;
        var nearest = hovered && !gizmoBusy ? NearestViewBone(mouse, pickRadius) : -1;
        if (deactivated)
        {
            if (_viewDragging && _viewMoved < 4f)
            {
                var picked = NextViewBone(mouse, pickRadius);
                if (picked >= 0)
                {
                    _viewSelected = _viewNodes[picked].Name;
                    ShowMarks();
                }
            }

            _viewDragging = false;
        }

        // Every bone the filter lets through has a dot. The ones from the chosen tab are drawn last, bigger and brighter.
        if (_showSkeleton)
        {
            for (var i = 0; i < _viewNodes.Count; i++)
            {
                if (_viewClickable[i] && !_viewInPart[i])
                    dl.Shape.CircleFilled(_viewScreen[i], 2.2f * scale, new Rgba32(150, 160, 215, 190));
            }

            for (var i = 0; i < _viewNodes.Count; i++)
            {
                if (_viewClickable[i] && _viewInPart[i])
                    dl.Shape.CircleFilled(_viewScreen[i], 3.2f * scale, new Rgba32(235, 235, 255, 235));
            }
        }

        if (nearest >= 0)
            dl.Shape.Circle(_viewScreen[nearest], 7f * scale, new Rgba32(255, 255, 255, 220), 1.5f);

        var selectedIndex = FindViewNode(_viewSelected);
        if (selectedIndex >= 0 && !MarksHidden)
        {
            var center = _viewScreen[selectedIndex];

            // A ring marks the point the bone really turns around, if the dot is somewhere else. It says nothing while moving a bone.
            var pivot = min + marks[count + selectedIndex];
            if (_editingAttribute != BoneAttribute.Position && Vector2.Distance(pivot, center) > 6f * scale)
            {
                dl.Shape.Line(center, pivot, new Rgba32(245, 160, 205, 120), 1.5f * scale);
                dl.Shape.Circle(pivot, 5f * scale, new Rgba32(245, 160, 205, 200), 1.5f * scale);
            }

            dl.Shape.CircleFilled(center, 10f * scale, new Rgba32(245, 160, 205, 70));
            dl.Shape.CircleFilled(center, 5.5f * scale, new Rgba32(245, 160, 205, 230));
        }

        // After a click on a dot, the axes belong to the new bone.
        PlaceGizmo(min, max, selectedIndex);
        DrawGizmo(mouse, hovered);

        DrawRuler(min, max, origin, mouse, hovered && !gizmoBusy && !_viewDragging);
        if (gizmoBusy)
            return GizmoHint(mouse);
        if (nearest >= 0)
            return DotHint(nearest);
        if (_showMeshes && (_modelParts.Count == 0 || _meshImageFailed))
            return _modelStatus;

        if (FrameShown)
            return FrameHint();

        return "Left-drag turns the view, right-drag moves it, scroll zooms, click a dot to pick a bone.";
    }

    // The same edits Customize+ puts on the character. The root bone is skipped, as it moves the whole character.
    private void CollectViewEdits()
    {
        _viewEdits.Clear();
        if (_editorManager.EditorProfile == null || _editorManager.EditorProfile.Armatures.Count == 0)
            return;

        ViewerBoneEdit.Collect(_editorManager.EditorProfile.Armatures[0], _viewEdits);
    }

    private void ResetView()
    {
        _showWholeFrame = ShownPose == ViewerPose.Vitruvian;
        _viewFaceForward = true;
        _viewFramedPart = -1;
    }

    /// <summary>Turns the view so the character's face looks straight at the user, also if the head is turned away from the body.</summary>
    private void FaceForward()
    {
        _viewFaceForward = false;
        _viewPitch = 0.1f;
        _viewYaw = 0f;
        // Straight from the front, or the circle would not be round and the feet not on the line.
        if (_look != null || _rulerAlways || ShownPose == ViewerPose.Vitruvian)
        {
            _viewPitch = 0f;
            return;
        }

        if (!_viewBones.TryGetValue("j_kao", out var head))
            return;

        // Models look along Z before they are posed.
        var front = Vector3.TransformNormal(Vector3.UnitZ, head);
        if (new Vector2(front.X, front.Z).Length() > 0.2f * front.Length())
            _viewYaw = MathF.Atan2(-front.X, front.Z);
    }

    /// <summary>Puts the view so that the body, or the part that is edited, fits in it.</summary>
    private void FrameViewer(Vector2 panelSize)
    {
        if (_showWholeFrame && FrameShown)
        {
            FrameWholeBody(panelSize);
            (_viewFramedPart, _showWholeFrame) = (_creatorPart, false);
            return;
        }

        _showWholeFrame = false;
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        var any = false;
        foreach (var node in _viewNodes)
        {
            if (node.Name.Length == 0 || !InCreatorPart(_creatorPart, BoneData.GetBoneFamily(node.Name)))
                continue;

            low = Vector3.Min(low, DotPosition(node));
            high = Vector3.Max(high, DotPosition(node));
            any = true;
        }

        if (!any)
        {
            foreach (var node in _viewNodes)
            {
                low = Vector3.Min(low, DotPosition(node));
                high = Vector3.Max(high, DotPosition(node));
                any = true;
            }
        }

        if (!any)
            return;

        _viewCenter = (low + high) * 0.5f;
        var extent = high - low;
        var largest = MathF.Max(MathF.Max(extent.X, extent.Y), MathF.Max(extent.Z, 0.05f));
        _viewScale = MathF.Min(panelSize.X, panelSize.Y) * 0.8f / largest;
        _viewPan = Vector2.Zero;
        _viewFramedPart = _creatorPart;
    }

    // Face and chest dots sit on the skin their bone moves. Skin is pulled by several bones at once, so the dot follows that same mix.
    // Every other dot is in the middle of what its bone moves. Only a bone that moves nothing by itself is shown where it turns.
    private Vector3 DotPosition(in BoneNode node)
    {
        if (_skinDots.TryGetValue(node.Name, out var dot) && dot.At(_viewBones) is { } onSkin)
            return onSkin;

        return _middles.TryGetValue(node.Name, out var middle) && _viewBones.TryGetValue(node.Name, out var bone) ? Vector3.Transform(middle, bone) : node.Position;
    }

    /// <summary>Whether a bone does anything on this character. Until the models are read, every bone counts.</summary>
    private bool MovesSomething(string bone)
        => _movingBones.Count == 0 || _movingBones.Contains(bone);

    /// <summary>Where a place on the body is on the screen.</summary>
    private Vector2 ViewProject(Vector3 point, Vector2 origin)
    {
        var v = point - _viewCenter;
        var cosY = MathF.Cos(_viewYaw);
        var sinY = MathF.Sin(_viewYaw);
        var x = v.X * cosY + v.Z * sinY;
        var z = -v.X * sinY + v.Z * cosY;
        var cosP = MathF.Cos(_viewPitch);
        var sinP = MathF.Sin(_viewPitch);
        var y = v.Y * cosP - z * sinP;
        return new Vector2(origin.X + _viewPan.X + x * _viewScale, origin.Y + _viewPan.Y - y * _viewScale);
    }

    /// <summary>The dot closest to the mouse, or -1.</summary>
    private int NearestViewBone(Vector2 mouse, float radius)
    {
        var best = -1;
        var bestDistance = radius * radius;
        for (var i = 0; i < _viewNodes.Count; i++)
        {
            if (!_viewClickable[i])
                continue;

            // Of dots in the same spot, the bone that really moves this body goes first.
            var distance = Vector2.DistanceSquared(mouse, _viewScreen[i]) + (_usedBones.Contains(_viewNodes[i].Name) ? 0f : 1f);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return best;
    }

    /// <summary>The bone to pick on a click. Clicking the same spot again goes on to the next bone there.</summary>
    private int NextViewBone(Vector2 mouse, float radius)
    {
        var nearest = NearestViewBone(mouse, radius);
        if (nearest < 0)
            return -1;

        var stacked = StackedViewBones(nearest);
        var current = stacked.FindIndex(i => _viewNodes[i].Name == _viewSelected);
        return current < 0 ? nearest : stacked[(current + 1) % stacked.Count];
    }

    /// <summary>All bones with a dot in the same spot as this one, itself included.</summary>
    private List<int> StackedViewBones(int bone)
    {
        var stacked = new List<int>();
        for (var i = 0; i < _viewNodes.Count; i++)
        {
            if (_viewClickable[i] && Vector2.Distance(_viewScreen[i], _viewScreen[bone]) < 4f * ImGuiHelpers.GlobalScale)
                stacked.Add(i);
        }

        return stacked;
    }

    private string DotHint(int nearest)
    {
        var stacked = StackedViewBones(nearest);
        var name = BoneData.GetBoneDisplayName(_viewNodes[nearest].Name);
        if (stacked.Count < 2)
            return name;

        var others = string.Join(", ", stacked.Where(i => i != nearest).Select(i => BoneData.GetBoneDisplayName(_viewNodes[i].Name)));
        return $"{name}. Also here: {others}. Click again to switch.";
    }

    /// <summary>The number of a bone in the view, or -1.</summary>
    private int FindViewNode(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return -1;

        for (var i = 0; i < _viewNodes.Count; i++)
        {
            if (_viewNodes[i].Name == name)
                return i;
        }

        return -1;
    }

    /// <summary>A bone of the template that is edited, or null.</summary>
    private BoneEditRow? FindEditRow(string codename)
    {
        if (_editorManager.EditorProfile == null || _editorManager.EditorProfile.Armatures.Count == 0)
            return null;

        foreach (var bone in _editorManager.EditorProfile.Armatures[0].GetAllBones())
        {
            if (bone.BoneName == codename)
                return new BoneEditRow(bone);
        }

        return null;
    }
}
