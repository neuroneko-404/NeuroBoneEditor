using NeuroBoneEditor.Armatures.Data;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.Templates.Data;
using Dalamud.Interface.Utility;
using Dalamud.Interface;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

public partial class BoneEditorPanel
{
    private static readonly string[] CreatorPartNames = { "Face", "Eyes", "Ears", "Hair", "Body", "Chest", "Arms", "Legs", "Tail" };

    private bool _creatorView = true;
    private int _creatorPart;

    private static bool InCreatorPart(int part, BoneData.BoneFamily family)
        => part switch
        {
            0 => family is BoneData.BoneFamily.Face or BoneData.BoneFamily.Cheeks or BoneData.BoneFamily.Jaw or BoneData.BoneFamily.Lips or BoneData.BoneFamily.Tongue,
            1 => family == BoneData.BoneFamily.Eyes,
            2 => family == BoneData.BoneFamily.Ears,
            3 => family == BoneData.BoneFamily.Hair,
            4 => family == BoneData.BoneFamily.Spine,
            5 => family == BoneData.BoneFamily.Chest,
            6 => family is BoneData.BoneFamily.Arms or BoneData.BoneFamily.Hands,
            7 => family is BoneData.BoneFamily.Legs or BoneData.BoneFamily.Feet,
            _ => family == BoneData.BoneFamily.Tail
        };

    public bool IsCreatorView
        => _creatorView;

    /// <summary>One button for every body part, with how many of its bones this template changes.</summary>
    /// <returns>Whether one was clicked. That part is then the open one.</returns>
    public bool DrawPartChoice(Template template)
    {
        var clicked = false;
        // All on one row over the whole width, or on more rows if the names would not fit.
        var room = Im.ContentRegion.Available.X;
        var count = CreatorPartNames.Length;
        var width = MathF.Max(NeuroStyle.RoomFor(10, 80f), MathF.Floor((room - (count - 1) * Im.Style.ItemSpacing.X) / count));
        var edge = Im.Cursor.ScreenPosition.X + room + 1f;
        using var style = Im.Style.Push(ImStyleDouble.ButtonTextAlign, new Vector2(0.5f, 0.5f))
            .Push(ImStyleSingle.FrameRounding, 6f * ImGuiHelpers.GlobalScale);
        for (var i = 0; i < CreatorPartNames.Length; i++)
        {
            var changed = 0;
            foreach (var (bone, transform) in template.Bones)
            {
                if (transform.IsEdited() && InCreatorPart(i, BoneData.GetBoneFamily(bone)))
                    changed++;
            }

            if (FlowButton(changed > 0 ? $"{CreatorPartNames[i]} ({changed})" : CreatorPartNames[i], $"start_{i}", i == 0 ? float.MinValue : edge, changed > 0 ? NeuroStyle.Choice : null, width))
                (_creatorPart, clicked) = (i, true);
            Im.Tooltip.OnHover(changed == 0 ? "Not changed yet. Click to start editing here."
                : changed == 1 ? "1 bone is changed. Click to start editing here."
                : $"{changed} bones are changed. Click to start editing here.", HoveredFlags.AllowWhenDisabled);
        }

        return clicked;
    }

    private void DrawCreator()
    {
        if (!_isUnlocked)
        {
            // Before editing, the template panel shows what is in the template.
            if (IsEditorActive && !IsCharacterFound)
                Im.TextWrapped("Your character is not loaded. You can pick another one under Options, Change preview character."u8);
            return;
        }

        if (_creatorShowViewer)
        {
            DrawSkeletonViewer();
            return;
        }

        _viewDragging = false;
        // In the 3D view these are below the arrows.
        foreach (var (mode, label) in GizmoModes)
        {
            if (mode != GizmoModes[0].Mode)
                Im.Line.Same();
            if (!NeuroStyle.Button(label, $"mode{label}", _editingAttribute == mode ? NeuroStyle.Selected : NeuroStyle.Choice, new Vector2(NeuroStyle.RoomFor(10, 100f), 0)))
                continue;

            _editingAttribute = mode;
            _configuration.EditorConfiguration.EditorMode = mode;
            _configuration.Save();
        }

        if (_editorManager.EditorProfile == null || _editorManager.EditorProfile.Armatures.Count == 0)
        {
            Im.Text("No character loaded."u8);
            return;
        }

        var rows = _editorManager.EditorProfile.Armatures[0].GetAllBones()
            .Where(x => x.BoneName.Length > 0)
            .DistinctBy(x => x.BoneName)
            .Select(x => new BoneEditRow(x))
            .Where(x => InCreatorPart(_creatorPart, BoneData.GetBoneFamily(x.BoneCodeName)))
            .Where(x => !(_isMirrorModeEnabled && x.Basis?.TwinBone != null && x.BoneCodeName.EndsWith("_r")))
            .OrderBy(x => BoneData.GetBoneRanking(x.BoneCodeName))
            .ToList();

        if (rows.Count == 0)
        {
            Im.Text("No bones found for this part."u8);
            return;
        }

        var size = Im.ContentRegion.Available;
        size.X = MathF.Max(1, size.X);
        size.Y = MathF.Max(Im.Style.FrameHeightWithSpacing * 6, size.Y);

        using var table = Im.Table.Begin("CreatorRows"u8, 1, TableFlags.ScrollY | TableFlags.SizingStretchSame, size);
        if (!table)
            return;

        table.SetupColumn("Bones"u8, TableColumnFlags.NoReorder | TableColumnFlags.WidthStretch);

        foreach (var row in rows)
        {
            Im.Table.NextRow();
            Im.Table.NextColumn();
            DrawCreatorRow(row);
            Im.Separator();
        }
    }

    private void DrawCreatorRow(BoneEditRow bone)
    {
        var codename = bone.BoneCodeName;
        var transform = new BoneTransform(bone.Transform);
        var vector = _editingAttribute switch
        {
            BoneAttribute.Position => transform.Translation,
            BoneAttribute.Rotation => transform.Rotation,
            _ => transform.Scaling
        };
        var propagate = _editingAttribute switch
        {
            BoneAttribute.Position => transform.PropagateTranslation,
            BoneAttribute.Rotation => transform.PropagateRotation,
            _ => transform.PropagateScale
        };

        var changed = false;
        var ended = false;
        using var id = Im.Id.Push(codename);
        Im.Text(CreatorBoneName(bone));

        if (_editingAttribute == BoneAttribute.Scale)
        {
            changed |= TrackedFullBoneSlider($"##{codename}-size", ref vector, out var sizeEnded);
            ended |= sizeEnded;
            NotifyBoneHover(codename);
        }
        else
        {
            _axisTint = AxisXTint;
            var x = vector.X;
            changed |= TrackedSingleValueSlider($"##{codename}-x", ref x, out var xEnded);
            ended |= xEnded;
            NotifyBoneHover(codename);

            _axisTint = AxisYTint;
            var y = vector.Y;
            changed |= TrackedSingleValueSlider($"##{codename}-y", ref y, out var yEnded);
            ended |= yEnded;
            NotifyBoneHover(codename);

            _axisTint = AxisZTint;
            var z = vector.Z;
            changed |= TrackedSingleValueSlider($"##{codename}-z", ref z, out var zEnded);
            ended |= zEnded;
            NotifyBoneHover(codename);

            _axisTint = null;
            vector = new Vector3(x, y, z);
        }

        if (changed)
        {
            transform.UpdateAttribute(_editingAttribute, vector, propagate);
            ApplyBoneTransform(bone, transform);
        }

        if (ended)
            _editorManager.EndEdit();
    }
}
