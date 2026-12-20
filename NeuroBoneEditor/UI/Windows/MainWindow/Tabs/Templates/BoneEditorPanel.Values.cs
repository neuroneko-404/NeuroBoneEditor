using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Helpers;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The small panel in the bottom right corner of the 3D view with the values of the picked bone.</summary>
public partial class BoneEditorPanel
{
    private static float ValuesPanelWidth(float viewWidth)
        => MathF.Min(250f * ImGuiHelpers.GlobalScale, viewWidth - 16f * ImGuiHelpers.GlobalScale);

    /// <summary>
    /// The part of the 3D view left of the gizmo and the values panel. The model is centered in it.
    /// It stays the same with no bone picked, so the model does not jump on a click.
    /// </summary>
    private static Vector2 FreeViewSize(Vector2 viewSize)
    {
        var column = ValuesPanelWidth(viewSize.X) + 16f * ImGuiHelpers.GlobalScale;
        return viewSize with { X = viewSize.X - MathF.Min(column, viewSize.X * 0.4f) };
    }

    /// <summary>How long the pink marks stay away after the values were touched, in milliseconds.</summary>
    private const long MarksRest = 1500;

    private long _marksBackAt;
    private bool _valuesHeld;

    /// <summary>The pink marks on the picked bone are in the way while looking at what a value does.</summary>
    private bool MarksHidden
        => Environment.TickCount64 < _marksBackAt;

    private void HideMarks()
    {
        _marksBackAt = Environment.TickCount64 + MarksRest;
        _highlightManager.Clear();
    }

    private void DrawValuesPanel(Vector2 min, Vector2 max)
    {
        if (string.IsNullOrEmpty(_viewSelected))
            return;

        var scale = ImGuiHelpers.GlobalScale;
        var style = Im.Style;
        var found = FindEditRow(_viewSelected);
        var name = found is { } row ? CreatorBoneName(row) : BoneData.GetBoneDisplayName(_viewSelected);

        var width = ValuesPanelWidth(max.X - min.X);
        var nameLines = Im.Font.CalculateSize($"{name}").X > width - 2 * style.WindowPadding.X ? 2 : 1;
        var rows = _editingAttribute == BoneAttribute.Scale ? 5 : 4;
        var height = 2 * style.WindowPadding.Y + nameLines * Im.Font.CalculateSize("X"u8).Y + rows * style.FrameHeightWithSpacing + 4f * scale;

        // Never over the gizmo's buttons, even in a low window.
        var top = MathF.Max(max.Y - height - 8f * scale, GizmoToggle(GizmoModes.Length - 1).Max.Y + 10f * scale);
        height = MathF.Min(height, max.Y - top - 8f * scale);

        // A slider that is being dragged still counts once the mouse leaves the panel.
        var corner = new Vector2(max.X - width - 8f * scale, top);
        var mouse = Im.Mouse.Position;
        var inside = mouse.X >= corner.X && mouse.Y >= corner.Y && mouse.X < corner.X + width && mouse.Y < corner.Y + height;
        _valuesHeld = Im.Mouse.IsDown(MouseButton.Left) && (_valuesHeld || inside && Im.Mouse.IsClicked(MouseButton.Left));
        if (inside && !_viewDragging && !Im.Mouse.IsDown(MouseButton.Right) || _valuesHeld)
            HideMarks();

        // A child window gets the mouse before the 3D view behind it.
        var after = Im.Cursor.ScreenPosition;
        Im.Cursor.ScreenPosition = corner;
        using (Im.Color.Push(ImGuiColor.ChildBackground, new Vector4(0.10f, 0.09f, 0.14f, 0.94f)))
        using (var child = Im.Child.Begin("viewerValues"u8, new Vector2(width, height), true, WindowFlags.NoMove))
        {
            if (child)
            {
                Im.TextWrapped($"{name}");
                if (found is { } bone)
                    DrawBoneValues(bone);
                else
                    Im.TextWrapped("This bone can not be edited. Click another dot."u8);
            }
        }

        Im.Cursor.ScreenPosition = after;
    }

    private string CreatorBoneName(BoneEditRow bone)
    {
        var name = bone.BoneDisplayName;
        return _isMirrorModeEnabled && bone.Basis?.TwinBone != null && name.EndsWith(" Left") ? name[..^5] + " (both sides)" : name;
    }

    private void DrawBoneValues(BoneEditRow bone)
    {
        var codename = bone.BoneCodeName;
        var transform = new BoneTransform(bone.Transform);
        var (vector, propagate) = _editingAttribute switch
        {
            BoneAttribute.Position => (transform.Translation, transform.PropagateTranslation),
            BoneAttribute.Rotation => (transform.Rotation, transform.PropagateRotation),
            _ => (transform.Scaling, transform.PropagateScale)
        };

        using var id = Im.Id.Push(codename);
        var changed = false;
        var ended = false;
        var rotating = _editingAttribute == BoneAttribute.Rotation;

        void Axis(string label, int axis, Vector4 tint)
        {
            AxisLabel(label);
            _axisTint = tint;
            var value = vector[axis];
            if (TrackedSingleValueSlider($"##value-{axis}", ref value, out var axisEnded))
            {
                vector[axis] = value;
                changed = true;
            }

            _axisTint = null;
            ended |= axisEnded;
        }

        Axis(rotating ? "Roll" : "X", 0, AxisXTint);
        Axis(rotating ? "Pitch" : "Y", 1, AxisYTint);
        Axis(rotating ? "Yaw" : "Z", 2, AxisZTint);
        if (_editingAttribute == BoneAttribute.Scale)
        {
            AxisLabel("All");
            changed |= TrackedFullBoneSlider("##value-all", ref vector, out var allEnded);
            ended |= allEnded;
        }

        if (changed)
        {
            HideMarks();
            transform.UpdateAttribute(_editingAttribute, vector, propagate);
            ApplyBoneTransform(bone, transform);
        }

        if (ended)
            _editorManager.EndEdit();

        ResetBoneButton(bone);
        Im.Line.Same();
        RevertBoneButton(bone);
        Im.Line.Same();
        if (PropagateCheckbox(bone, ref propagate))
        {
            _editorManager.ExecuteAtomicEdit(() =>
            {
                transform.UpdateAttribute(_editingAttribute, vector, propagate);
                ApplyBoneTransform(bone, transform);
            });
        }

        Im.Line.Same();
        FavoriteButton(bone);
        Im.Line.Same();
        if (DrawIconButton("closeValues", FontAwesomeIcon.Times, "Closes this panel. Your changes to the bone stay.\nClick a dot in the view to open it again."))
            _viewSelected = null;
    }

    private static void AxisLabel(string label)
    {
        Im.Cursor.FrameAlign();
        Im.Text(label);
        CtrlHelper.AddHoverText(ValueHelp(label));
        Im.Line.Same(Im.Style.WindowPadding.X + Im.Font.CalculateSize("Pitch "u8).X);
    }
}
