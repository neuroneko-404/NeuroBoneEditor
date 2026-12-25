using NeuroBoneEditor.Armatures.Data;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Game.Services;
using NeuroBoneEditor.GameData.Extensions;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.Templates.Data;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The bone editor: this file has the buttons and sliders of a bone.</summary>
public partial class BoneEditorPanel
{
    private bool ResetBoneButton(BoneEditRow bone)
    {
        var output = DrawIconButton(
            bone.BoneCodeName,
            FontAwesomeIcon.Recycle,
            $"Reset {BoneData.GetBoneDisplayName(bone.BoneCodeName)}\nRemoves your {_editingAttribute} change from this bone, as if you never touched it.\nWith Mirror on, the other side is reset too.");

        if (output)
        {
            _editorManager.ExecuteAtomicEdit(() =>
            {
                _editorManager.ResetBoneAttributeChanges(bone.BoneCodeName, _editingAttribute);
                if (_isMirrorModeEnabled && bone.Basis?.TwinBone != null) //todo: put it inside manager
                    _editorManager.ResetBoneAttributeChanges(bone.Basis.TwinBone.BoneName, _editingAttribute);
            });
        }

        return output;
    }

    private bool RevertBoneButton(BoneEditRow bone)
    {
        var output = DrawIconButton(
            bone.BoneCodeName,
            FontAwesomeIcon.ArrowCircleLeft,
            $"Back to saved: {BoneData.GetBoneDisplayName(bone.BoneCodeName)}\nPuts {_editingAttribute} back to how it was when you last saved this template.\nUse this if you only want to drop the changes you made just now.\nWith Mirror on, the other side goes back too.");

        if (output)
        {
            _editorManager.ExecuteAtomicEdit(() =>
            {
                _editorManager.RevertBoneAttributeChanges(bone.BoneCodeName, _editingAttribute);
                if (_isMirrorModeEnabled && bone.Basis?.TwinBone != null) //todo: put it inside manager
                    _editorManager.RevertBoneAttributeChanges(bone.Basis.TwinBone.BoneName, _editingAttribute);
            });
        }

        return output;
    }

    private bool PropagateCheckbox(BoneEditRow bone, ref bool enabled)
    {
        const FontAwesomeIcon icon = FontAwesomeIcon.Link;
        var id = $"##Propagate{bone.BoneCodeName}";

        using var color = ImGuiColor.Text.Push(Constants.Colors.Active, enabled);
        var output = DrawIconButton(
            id,
            icon,
            $"Also change everything attached to {BoneData.GetBoneDisplayName(bone.BoneCodeName)}\nOn: the bones that hang on this one follow its {_editingAttribute} change. For example, the hand follows the arm.\nOff: only this bone changes.\nTry it on if the body looks torn apart or stretched around this bone.");

        if (output)
            enabled = !enabled;

        return output;
    }

    private bool FavoriteButton(BoneEditRow bone)
    {
        var isFavorite = _favoriteBones.Contains(bone.BoneCodeName);

        const FontAwesomeIcon icon = FontAwesomeIcon.Star;
        var id = $"##Favorite{bone.BoneCodeName}";

        using var color = ImGuiColor.Text.Push(Constants.Colors.Favorite, isFavorite);
        var output = DrawIconButton(
            id,
            icon,
            $"Favorite: {BoneData.GetBoneDisplayName(bone.BoneCodeName)}\nFavorites are listed at the top of the Classic Table, so you find them quickly. Click again to remove the star.");

        if (output)
        {
            if (isFavorite)
                _favoriteBones.Remove(bone.BoneCodeName);
            else
                _favoriteBones.Add(bone.BoneCodeName);

            _configuration.EditorConfiguration.FavoriteBones = _favoriteBones.ToHashSet();
            _configuration.Save();
        }

        return isFavorite;
    }

    private static bool DrawIconButton(string id, FontAwesomeIcon icon, string tooltip, bool disabled = false)
    {
        using var pushId = Im.Id.Push(id);
        // Only the picture. A block appears behind it when the mouse is on it.
        using var quiet = Im.Color.Push(ImGuiColor.Button, Vector4.Zero).Push(ImGuiColor.Border, Vector4.Zero);
        return ImEx.Icon.Button(icon.Icon(), tooltip, disabled);
    }

    private static void DrawBoneEditorHeaderRow(bool showAllColumn, string col1Label, string col2Label, string col3Label)
    {
        Im.Table.NextRow(TableRowFlags.Headers);

        DrawHeaderCell("Bones");
        DrawHeaderCell(col1Label, AxisXHeaderColor);
        DrawHeaderCell(col2Label, AxisYHeaderColor);
        DrawHeaderCell(col3Label, AxisZHeaderColor);

        if (showAllColumn)
            DrawHeaderCell("All");

        DrawHeaderCell("Name");
    }

    private static void DrawHeaderCell(string label, Vector4? color = null)
    {
        Im.Table.NextColumn();
        if (color.HasValue)
            Im.Table.SetBackgroundColor(TableBackgroundTarget.Cell, color.Value);

        Im.Table.Header(label);
        CtrlHelper.AddHoverText(label switch
        {
            "Bones" => "The buttons in front of each bone. Point at one to see what it does.",
            "Name" => "What the bone is called. Point at a name to see the name the game uses for it.",
            _ => ValueHelp(label)
        });
    }

    /// <summary>What the number under this label does.</summary>
    private static string ValueHelp(string label)
    {
        var what = label switch
        {
            "Roll" or "Pitch" or "Yaw" => "Turns the bone in one direction, in degrees. 360 is a full turn.\nLeave it at 0 if unsure.",
            "All" => "Changes the size in all directions at once, so the shape stays even.\n1 is the normal size, 0.5 is half and 2 is double. Leave it at 1 if unsure.",
            _ => "Changes the bone in one direction only.\nPosition: 0 is the normal place.\nScale: 1 is the normal size, 2 is double.\nLeave it at the normal value if unsure."
        };
        return $"{what}\n\nHold the left mouse button on the number and drag left or right to change it.\nCtrl + click the number to type it.";
    }

    private static void NextAxisCell(Vector4 color)
    {
        Im.Table.NextColumn();
        Im.Table.SetBackgroundColor(TableBackgroundTarget.Cell, color);
    }

    private static void SetEditedRowBackground(bool edited)
    {
        if (edited)
            Im.Table.SetBackgroundColor(TableBackgroundTarget.Row1, WithAlpha(ImGuiColor.CheckMark, 0.08f));
    }

    private static (bool X, bool Y, bool Z) GetEditedAxes(Vector3 value, BoneAttribute attribute)
        => (
            IsValueEdited(value.X, attribute),
            IsValueEdited(value.Y, attribute),
            IsValueEdited(value.Z, attribute)
        );

    private static bool IsValueEdited(float value, BoneAttribute attribute)
    {
        return attribute switch
        {
            BoneAttribute.Rotation => Math.Abs(value) > 0.1f,
            BoneAttribute.Scale or BoneAttribute.ChildScaling => Math.Abs(value - 1f) > 0.00001f,
            _ => Math.Abs(value) > 0.00001f
        };
    }

    private bool FullBoneSlider(string label, ref Vector3 value)
    {
        var velocity = _editingAttribute == BoneAttribute.Rotation ? 0.1f : 0.001f;
        var minValue = _editingAttribute == BoneAttribute.Rotation ? -360.0f : -10.0f;
        var maxValue = _editingAttribute == BoneAttribute.Rotation ? 360.0f : 10.0f;

        var temp = _editingAttribute switch
        {
            BoneAttribute.Position => 0.0f,
            BoneAttribute.Rotation => 0.0f,
            _ => value.X == value.Y && value.Y == value.Z ? value.X : 1.0f
        };

        if (DragBoneValue(label, ref temp, minValue, maxValue, velocity, IsValueEdited(temp, _editingAttribute)))
        {
            value = new Vector3(temp, temp, temp);
            return true;

        }

        return false;
    }

    private bool TrackedFullBoneSlider(string label, ref Vector3 value, out bool editEnded)
    {
        var changed = FullBoneSlider(label, ref value);
        if (Im.Item.Activated)
            _editorManager.BeginEdit();

        editEnded = Im.Item.Deactivated;
        return changed;
    }

    private bool SingleValueSlider(string label, ref float value)
    {
        var velocity = _editingAttribute == BoneAttribute.Rotation ? 0.1f : 0.001f;
        var minValue = _editingAttribute == BoneAttribute.Rotation ? -360.0f : -10.0f;
        var maxValue = _editingAttribute == BoneAttribute.Rotation ? 360.0f : 10.0f;

        var temp = value;
        if (DragBoneValue(label, ref temp, minValue, maxValue, velocity, IsValueEdited(temp, _editingAttribute)))
        {
            value = temp;
            return true;
        }

        return false;
    }

    private bool TrackedSingleValueSlider(string label, ref float value, out bool editEnded)
    {
        var changed = SingleValueSlider(label, ref value);
        if (Im.Item.Activated)
            _editorManager.BeginEdit();

        editEnded = Im.Item.Deactivated;
        return changed;
    }

    private bool DragBoneValue(string label, ref float value, float minValue, float maxValue, float velocity, bool edited)
    {
        using var colors = Im.Color.Push(ImGuiColor.FrameBackground, TintFrame(DarkenWithMinimumAlpha(ImGuiColor.FrameBackground, 0.52f, 0.78f), 0.30f))
            .Push(ImGuiColor.FrameBackgroundHovered, TintFrame(DarkenWithMinimumAlpha(ImGuiColor.FrameBackgroundHovered, 0.64f, 0.86f), 0.40f))
            .Push(ImGuiColor.FrameBackgroundActive, TintFrame(DarkenWithMinimumAlpha(ImGuiColor.FrameBackgroundActive, 0.76f, 0.94f), 0.50f))
            .Push(ImGuiColor.Border, edited ? NeuroStyle.Selected with { W = 0.55f } : new Vector4(1f, 1f, 1f, 0.09f))
            // What you changed stands out from what is still normal.
            .Push(ImGuiColor.Text, edited ? NeuroStyle.TextOn(NeuroStyle.Selected) : NeuroList.SoftText);
        using var style = Im.Style.Push(ImStyleSingle.FrameBorderThickness, ImGuiHelpers.GlobalScale);

        Im.Item.SetNextWidthFull();
        return Im.Drag(label, ref value, $"%.{_precision}f", minValue, maxValue, velocity);
    }

    private static Vector4 DarkenWithMinimumAlpha(ImGuiColor color, float brightness, float alpha)
    {
        var value = Im.Color.Get(color).ToVector();
        value.X *= brightness;
        value.Y *= brightness;
        value.Z *= brightness;
        value.W = MathF.Max(value.W, alpha);
        return value;
    }

    private static Vector4 WithAlpha(ImGuiColor color, float alpha)
    {
        var value = Im.Color.Get(color).ToVector();
        value.W = alpha;
        return value;
    }
}
