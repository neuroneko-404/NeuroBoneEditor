using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Features;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The gizmo in the top right corner of the 3D view. It edits the bone that is picked in the view.</summary>
public partial class BoneEditorPanel
{
    private const int GizmoNone = -1;
    private const int GizmoCenter = 3;
    private const int GizmoRingSteps = 48;

    private static readonly (BoneAttribute Mode, string Label)[] GizmoModes =
    {
        (BoneAttribute.Position, "Position"),
        (BoneAttribute.Rotation, "Rotation"),
        (BoneAttribute.Scale, "Scale"),
    };

    // 0, 1 and 2 are the bone's X, Y and Z axes.
    private int _gizmoDragging = GizmoNone;
    private Vector2 _gizmoTangent;
    private readonly Vector3[] _gizmoAxes = new Vector3[3];
    private Vector2 _gizmoMiddle;
    private float _gizmoRadius;
    private float _gizmoRowHeight;

    /// <summary>Works out where the gizmo is and which way the picked bone's axes point on screen.</summary>
    private void PlaceGizmo(Vector2 min, Vector2 max, int selected)
    {
        var scale = ImGuiHelpers.GlobalScale;
        _gizmoRadius = 44f * scale;
        _gizmoMiddle = new Vector2(max.X - 62f * scale, min.Y + 62f * scale);
        _gizmoRowHeight = Im.Font.CalculateSize("Position"u8).Y + 6f * scale;

        var bone = selected >= 0 ? _viewNodes[selected].Rest * _viewNodes[selected].Skin : Matrix4x4.Identity;
        var axes = GizmoMath.BoneAxes(bone);
        var view = MeshViewMatrix(Vector3.Zero, _viewYaw, _viewPitch);
        for (var i = 0; i < 3; i++)
            _gizmoAxes[i] = Vector3.TransformNormal(axes[i], view);
    }

    private Vector2 OnGizmo(Vector3 direction)
        => _gizmoMiddle + new Vector2(direction.X, -direction.Y) * _gizmoRadius;

    private Vector3 RingDirection(int axis, int step)
    {
        var (sin, cos) = MathF.SinCos(step * MathF.Tau / GizmoRingSteps);
        return _gizmoAxes[(axis + 1) % 3] * cos + _gizmoAxes[(axis + 2) % 3] * sin;
    }

    private (Vector2 Min, Vector2 Max) GizmoToggle(int index)
    {
        var half = _gizmoRadius + 4f * ImGuiHelpers.GlobalScale;
        var top = _gizmoMiddle.Y + _gizmoRadius + 14f * ImGuiHelpers.GlobalScale + index * (_gizmoRowHeight + 3f * ImGuiHelpers.GlobalScale);
        return (new Vector2(_gizmoMiddle.X - half, top), new Vector2(_gizmoMiddle.X + half, top + _gizmoRowHeight));
    }

    private int GizmoToggleAt(Vector2 mouse)
    {
        for (var i = 0; i < GizmoModes.Length; i++)
        {
            var (low, high) = GizmoToggle(i);
            if (mouse.X >= low.X && mouse.X <= high.X && mouse.Y >= low.Y && mouse.Y <= high.Y)
                return i;
        }

        return -1;
    }

    private bool OverGizmo(Vector2 mouse)
        => Vector2.Distance(mouse, _gizmoMiddle) <= _gizmoRadius + 12f * ImGuiHelpers.GlobalScale || GizmoToggleAt(mouse) >= 0;

    /// <summary>Which arrow, ring or center the mouse is on.</summary>
    private int GizmoHandleAt(Vector2 mouse, out Vector2 tangent)
    {
        var scale = ImGuiHelpers.GlobalScale;
        tangent = Vector2.Zero;
        if (_editingAttribute != BoneAttribute.Rotation && Vector2.Distance(mouse, _gizmoMiddle) <= 9f * scale)
            return GizmoCenter;

        var best = GizmoNone;
        var bestDistance = 9f * scale;
        for (var axis = 0; axis < 3; axis++)
        {
            if (_editingAttribute != BoneAttribute.Rotation)
            {
                var distance = GizmoMath.DistanceToLine(mouse, _gizmoMiddle, OnGizmo(_gizmoAxes[axis]));
                if (distance < bestDistance)
                    (best, bestDistance) = (axis, distance);
                continue;
            }

            for (var step = 0; step < GizmoRingSteps; step++)
            {
                var from = RingDirection(axis, step);
                var to = RingDirection(axis, step + 1);
                // Where rings cross, take the one in front.
                var distance = GizmoMath.DistanceToLine(mouse, OnGizmo(from), OnGizmo(to)) + (from.Z < -0.05f ? 5f * scale : 0f);
                if (distance >= bestDistance)
                    continue;

                (best, bestDistance) = (axis, distance);
                var along = (to - from) * (GizmoRingSteps / MathF.Tau);
                tangent = new Vector2(along.X, -along.Y);
            }
        }

        return best;
    }

    /// <summary>Handles the mouse. Returns true if it is busy with the gizmo, so the view should not react as well.</summary>
    private bool UpdateGizmo(Vector2 mouse, Vector2 delta, bool hovered, bool activated)
    {
        if (activated && OverGizmo(mouse))
        {
            var toggle = GizmoToggleAt(mouse);
            if (toggle >= 0)
            {
                _editingAttribute = GizmoModes[toggle].Mode;
                _configuration.EditorConfiguration.EditorMode = _editingAttribute;
                _configuration.Save();
            }
            else if (CanUseGizmo() && GizmoHandleAt(mouse, out _gizmoTangent) is var handle and not GizmoNone)
            {
                _gizmoDragging = handle;
                _editorManager.BeginEdit();
            }

            return true;
        }

        if (_gizmoDragging == GizmoNone)
            return hovered && !_viewDragging && OverGizmo(mouse);

        if (delta != Vector2.Zero)
            DragGizmo(Im.Io.KeyShift ? delta * 0.2f : delta);

        return true;
    }

    private void StopGizmo()
    {
        if (_gizmoDragging == GizmoNone)
            return;

        _gizmoDragging = GizmoNone;
        _editorManager.EndEdit();
    }

    private bool CanUseGizmo()
        => _isUnlocked && !string.IsNullOrEmpty(_viewSelected) && FindEditRow(_viewSelected) != null;

    /// <summary>Changes the picked bone with the gizmo.</summary>
    private void DragGizmo(Vector2 delta)
    {
        if (!_isUnlocked || string.IsNullOrEmpty(_viewSelected) || FindEditRow(_viewSelected) is not { } bone)
            return;

        var transform = new BoneTransform(bone.Transform);
        var axis = _gizmoDragging;
        switch (_editingAttribute)
        {
            case BoneAttribute.Position:
            {
                // The bone moves as far as the mouse does in the view.
                var move = Vector3.Zero;
                if (axis == GizmoCenter)
                {
                    var across = new Vector3(delta.X, -delta.Y, 0f);
                    for (var i = 0; i < 3; i++)
                        move[i] = Vector3.Dot(across, _gizmoAxes[i]);
                }
                else
                {
                    move[axis] = GizmoMath.AlongAxis(delta, new Vector2(_gizmoAxes[axis].X, -_gizmoAxes[axis].Y));
                }

                var position = Vector3.Clamp(transform.Translation + move / _viewScale, new Vector3(-10f), new Vector3(10f));
                transform.UpdateAttribute(BoneAttribute.Position, position, transform.PropagateTranslation);
                break;
            }
            case BoneAttribute.Rotation:
            {
                var degrees = GizmoMath.AlongAxis(delta, _gizmoTangent) / _gizmoRadius * 180f / MathF.PI;
                transform.UpdateAttribute(BoneAttribute.Rotation, GizmoMath.Turn(transform.Rotation, axis, degrees), transform.PropagateRotation);
                break;
            }
            default:
            {
                var pixels = axis == GizmoCenter
                    ? delta.X - delta.Y
                    : GizmoMath.AlongAxis(delta, new Vector2(_gizmoAxes[axis].X, -_gizmoAxes[axis].Y));
                var factor = MathF.Exp(pixels / (150f * ImGuiHelpers.GlobalScale));
                var size = transform.Scaling;
                for (var i = 0; i < 3; i++)
                {
                    if (axis == GizmoCenter || axis == i)
                        size[i] = Math.Clamp(size[i] * factor, -10f, 10f);
                }

                transform.UpdateAttribute(BoneAttribute.Scale, size, transform.PropagateScale);
                break;
            }
        }

        ApplyBoneTransform(bone, transform);
    }

    /// <summary>Draws the gizmo over the view, with the handle under the mouse lit up.</summary>
    private void DrawGizmo(Vector2 mouse, bool hovered)
    {
        var dl = Im.Window.DrawList;
        var scale = ImGuiHelpers.GlobalScale;
        var usable = CanUseGizmo();
        var active = _gizmoDragging != GizmoNone ? _gizmoDragging
            : usable && hovered && !_viewDragging ? GizmoHandleAt(mouse, out _) : GizmoNone;

        dl.Shape.CircleFilled(_gizmoMiddle, _gizmoRadius + 12f * scale, new Rgba32(12, 10, 18, 170));

        // Furthest first, so the nearest handle ends up on top.
        Span<int> order = [0, 1, 2];
        order.Sort((a, b) => _gizmoAxes[a].Z.CompareTo(_gizmoAxes[b].Z));
        foreach (var axis in order)
        {
            var lit = active == axis;
            var width = (lit ? 4f : 2.5f) * scale;
            if (_editingAttribute == BoneAttribute.Rotation)
            {
                for (var step = 0; step < GizmoRingSteps; step++)
                {
                    var from = RingDirection(axis, step);
                    var to = RingDirection(axis, step + 1);
                    dl.Shape.Line(OnGizmo(from), OnGizmo(to), GizmoColor(axis, lit, usable, from.Z < -0.05f), width);
                }

                continue;
            }

            var color = GizmoColor(axis, lit, usable, false);
            var tip = OnGizmo(_gizmoAxes[axis]);
            dl.Shape.Line(_gizmoMiddle, tip, color, width);
            if (_editingAttribute == BoneAttribute.Scale)
            {
                var half = new Vector2((lit ? 6f : 5f) * scale);
                dl.Shape.RectangleFilled(tip - half, tip + half, color);
                continue;
            }

            var length = Vector2.Distance(tip, _gizmoMiddle);
            if (length < 8f * scale)
            {
                // The arrow points straight at or away from the viewer.
                dl.Shape.CircleFilled(tip, 5f * scale, color);
                continue;
            }

            var forward = (tip - _gizmoMiddle) / length * ((lit ? 11f : 9f) * scale);
            var side = new Vector2(-forward.Y, forward.X) * 0.55f;
            dl.Shape.TriangleFilled(tip + forward * 0.5f, tip - forward * 0.5f + side, tip - forward * 0.5f - side, color);
        }

        if (_editingAttribute != BoneAttribute.Rotation)
            dl.Shape.CircleFilled(_gizmoMiddle, (active == GizmoCenter ? 7f : 5.5f) * scale, GizmoColor(GizmoCenter, active == GizmoCenter, usable, false));

        var pointed = hovered ? GizmoToggleAt(mouse) : -1;
        for (var i = 0; i < GizmoModes.Length; i++)
        {
            var (low, high) = GizmoToggle(i);
            var on = _editingAttribute == GizmoModes[i].Mode;
            var back = on ? new Rgba32(92, 84, 168, 240) : pointed == i ? new Rgba32(62, 58, 84, 235) : new Rgba32(34, 31, 46, 225);
            dl.Shape.RectangleFilled(low, high, back, 4f * scale);
            var textSize = Im.Font.CalculateSize($"{GizmoModes[i].Label}");
            dl.Text(low + (high - low - textSize) * 0.5f, new Rgba32(235, 235, 245, (byte)(on ? 255 : 190)), $"{GizmoModes[i].Label}");
        }
    }

    // A ring has the color of the slider it turns. For Customize+, the red rotation slider turns around Y and the green one around X.
    private Rgba32 GizmoColor(int axis, bool lit, bool usable, bool behind)
    {
        var slider = _editingAttribute == BoneAttribute.Rotation && axis < 2 ? 1 - axis : axis;
        var color = slider switch
        {
            0 => new Vector3(230f, 85f, 85f),
            1 => new Vector3(100f, 205f, 100f),
            2 => new Vector3(95f, 145f, 255f),
            _ => new Vector3(215f, 215f, 225f)
        };
        if (!usable)
            color = new Vector3(105f);
        else if (lit)
            color = Vector3.Lerp(color, new Vector3(255f), 0.45f);

        return new Rgba32((byte)color.X, (byte)color.Y, (byte)color.Z, (byte)(behind ? 70 : usable ? 255 : 150));
    }

    /// <summary>What the part of the gizmo under the mouse does.</summary>
    private string GizmoHint(Vector2 mouse)
    {
        if (GizmoToggleAt(mouse) >= 0)
            return "Choose what the gizmo changes.";
        if (!CanUseGizmo())
            return "Click a bone dot first, then use the gizmo.";

        return _editingAttribute switch
        {
            BoneAttribute.Position => "Drag an arrow to move the bone, or the center to move it freely. Hold Shift for small steps.",
            BoneAttribute.Rotation => "Drag along a ring to turn the bone. Hold Shift for small steps.",
            _ => "Drag a square to stretch the bone, or the center to resize it evenly. Hold Shift for small steps."
        };
    }
}
