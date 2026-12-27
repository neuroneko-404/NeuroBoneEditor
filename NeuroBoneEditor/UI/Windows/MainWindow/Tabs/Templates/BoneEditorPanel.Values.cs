using NeuroBoneEditor.UI.Windows.Controls;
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
    private Vector2 FreeViewSize(Vector2 viewSize)
    {
        // Above the text at the bottom.
        if (_previewing)
            return viewSize with { Y = MathF.Max(1f, viewSize.Y - _belowHeight) };

        var column = ValuesPanelWidth(viewSize.X) + 16f * ImGuiHelpers.GlobalScale;
        return viewSize with { X = viewSize.X - MathF.Min(column, viewSize.X * 0.4f) };
    }

    /// <summary>How long the dot of a bone in the list stays after a move, in milliseconds.</summary>
    private const long MarksRest = 1500;

    /// <summary>How long the pink marks on the picked bone show after a click, and after how long a click counts as holding, in milliseconds.</summary>
    private const long MarksStay = 2000, HoldAfter = 300;

    private long _marksUntil;
    private long _heldSince;
    private bool _valuesHeld;

    /// <summary>The pink marks show where the picked bone is, but are in the way while looking at what a value does.</summary>
    private bool MarksHidden
        => Environment.TickCount64 >= _marksUntil;

    private void ShowMarks()
        => _marksUntil = Environment.TickCount64 + MarksStay;

    private void HideMarks()
    {
        if (MarksHidden)
            return;

        _marksUntil = 0;
        _highlightManager.Clear();
    }

    private long _dotUntil = long.MaxValue;
    private string? _dotBone;
    private bool _moving;
    private bool _dotFaded;

    /// <summary>
    /// The dot on the character in the game. It shows as long as the one in the 3D view: a moment after every click.
    /// </summary>
    private void ShowDotOnCharacter(string bone)
    {
        if (bone != _dotBone)
        {
            (_dotBone, _dotUntil) = (bone, long.MaxValue);
            ShowMarks();
        }

        if (!Im.Mouse.IsDown(MouseButton.Left))
            _moving = false;

        if (!MarksHidden)
        {
            _dotFaded = false;
            _highlightManager.NotifyHover(bone);
        }
        else if (!_dotFaded)
        {
            // Only once, or it would also dim the dot of a bone the mouse is on in the list.
            _dotFaded = true;
            _highlightManager.FadeWithin(0.3f);
        }
    }

    /// <summary>The mouse is on a bone in the list. The slider that is being dragged there counts too, so its dot has to go as well.</summary>
    private void PointAt(string bone)
    {
        if (!Im.Mouse.IsDown(MouseButton.Left))
            _moving = false;
        if (_moving && Environment.TickCount64 >= _dotUntil)
            _highlightManager.FadeWithin(0.3f);
        else
            _highlightManager.NotifyHover(bone);
    }

    /// <summary>A bone was changed. Only the first change of every move counts.</summary>
    private void NoteMove()
    {
        if (_moving)
            return;

        _moving = Im.Mouse.IsDown(MouseButton.Left);
        _dotUntil = Environment.TickCount64 + MarksRest;
    }

    /// <summary>The numbers of the picked bone, over the view.</summary>
    private void DrawValuesPanel(Vector2 min, Vector2 max)
    {
        // It lies over the 3D view, so it is dark with every theme.
        using var dark = NeuroTheme.OnDark();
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
        if (inside && !_viewDragging && Im.Mouse.IsClicked(MouseButton.Left))
        {
            (_valuesHeld, _heldSince) = (true, Environment.TickCount64);
            ShowMarks();
        }

        _valuesHeld &= Im.Mouse.IsDown(MouseButton.Left);
        if (_valuesHeld && Environment.TickCount64 - _heldSince > HoldAfter)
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

    /// <summary>The sliders of position, rotation or scale of a bone.</summary>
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
