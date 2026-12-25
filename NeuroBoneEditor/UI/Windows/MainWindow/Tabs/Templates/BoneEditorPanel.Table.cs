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

/// <summary>The bone editor: this file has the classic table. It works like Customize+, so nothing is renamed or removed here.</summary>
public partial class BoneEditorPanel
{
    private bool DrawBoneTable()
    {
        var showAllColumn = _editingAttribute == BoneAttribute.Scale;
        var tableSize = Im.ContentRegion.Available;
        tableSize.X = MathF.Max(1, tableSize.X);
        tableSize.Y = MathF.Max(Im.Style.FrameHeightWithSpacing * 6, tableSize.Y);

        // Only how it looks. The columns, names and buttons are those of Customize+, so its guides stay right.
        using var tableSpacing = Im.Style.PushY(ImStyleDouble.ItemSpacing, 0)
            .Push(ImStyleDouble.CellPadding, new Vector2(6f, 3f) * ImGuiHelpers.GlobalScale)
            .Push(ImStyleSingle.FrameRounding, 5f * ImGuiHelpers.GlobalScale);
        using var tableColors = Im.Color.Push(ImGuiColor.TableHeaderBackground, new Vector4(0f, 0f, 0f, 0.38f));
        using (var table = Im.Table.Begin(
            "BoneEditorContents"u8,
            showAllColumn ? 6 : 5,
            TableFlags.ScrollY | TableFlags.SizingStretchSame,
            tableSize))
        {
            if (!table)
                return false;

            var col1Label = _editingAttribute == BoneAttribute.Rotation ? "Roll" : "X";
            var col2Label = _editingAttribute == BoneAttribute.Rotation ? "Pitch" : "Y";
            var col3Label = _editingAttribute == BoneAttribute.Rotation ? "Yaw" : "Z";

            table.SetupColumn("Bones"u8, TableColumnFlags.NoReorder | TableColumnFlags.WidthFixed, 6 * CtrlHelper.IconButtonWidth);

            table.SetupColumn($"{col1Label}", TableColumnFlags.NoReorder | TableColumnFlags.WidthStretch);
            table.SetupColumn($"{col2Label}", TableColumnFlags.NoReorder | TableColumnFlags.WidthStretch);
            table.SetupColumn($"{col3Label}", TableColumnFlags.NoReorder | TableColumnFlags.WidthStretch);
            if (showAllColumn)
                table.SetupColumn("All"u8, TableColumnFlags.NoReorder | TableColumnFlags.WidthStretch);

            table.SetupColumn("Name"u8, TableColumnFlags.NoReorder | TableColumnFlags.WidthStretch);

            DrawBoneEditorHeaderRow(showAllColumn, col1Label, col2Label, col3Label);

            IEnumerable<BoneEditRow> relevantModelBones = null!;
            if (_editorManager.IsEditorActive && _editorManager.EditorProfile != null && _editorManager.EditorProfile.Armatures.Count > 0)
                relevantModelBones = _isShowLiveBones && _editorManager.EditorProfile.Armatures.Count > 0
                    ? _editorManager.EditorProfile.Armatures[0].GetAllBones().Where(x => x.BoneName.Length > 0).DistinctBy(x => x.BoneName).Select(x => new BoneEditRow(x))
                    : _editorManager.EditorProfile.Armatures[0].BoneTemplateBinding.Where(x => x.Value.Bones.ContainsKey(x.Key))
                        .Select(x => new BoneEditRow(x.Key, x.Value.Bones[x.Key])); //todo: this is awful
            else
                relevantModelBones = ((Template)_fileSystem.Selection.Selection!.Value).Bones.Select(x => new BoneEditRow(x.Key, x.Value));

            if (!string.IsNullOrEmpty(_boneSearch))
            {
                relevantModelBones = relevantModelBones
                    .Where(x => x.BoneDisplayName.Contains(_boneSearch, StringComparison.OrdinalIgnoreCase)
                             || x.BoneCodeName.Contains(_boneSearch, StringComparison.OrdinalIgnoreCase));
            }

            var favoriteRows = relevantModelBones
                .Where(b => _favoriteBones.Contains(b.BoneCodeName))
                .OrderBy(b => BoneData.GetBoneRanking(b.BoneCodeName))
                .ToList();

            var nonFavoriteRows = relevantModelBones
                .Where(b => !_favoriteBones.Contains(b.BoneCodeName))
                .ToList();

            var groupedBones = nonFavoriteRows
                .GroupBy(x => BoneData.GetBoneFamily(x.BoneCodeName));

            if (favoriteRows.Count > 0)
            {
                const string favoritesHeaderId = "FavoritesHeader";

                if (!_groupExpandedState.TryGetValue((BoneData.BoneFamily)(-1), out var expanded))
                    _groupExpandedState[(BoneData.BoneFamily)(-1)] = expanded = true;

                Im.Table.NextRow(TableRowFlags.Headers);

                using var id = Im.Id.Push("FavoritesHeader"u8);
                Im.Table.NextColumn();
                GroupBar(Constants.Colors.Favorite, expanded);
                GroupArrow($"##{favoritesHeaderId}", ref expanded);
                Im.Line.Same();
                CtrlHelper.StaticLabel("Favorites");

                if (expanded)
                {
                    Im.Table.NextRow();
                    foreach (var erp in favoriteRows)
                    {
                        var family = BoneData.GetBoneFamily(erp.BoneCodeName);
                        CompleteBoneEditor(family, erp);
                    }
                }

                _groupExpandedState[(BoneData.BoneFamily)(-1)] = expanded;
            }

            foreach (var boneGroup in groupedBones.OrderBy(x => (int)x.Key))
            {

                //Hide root bone if it's not enabled in settings or if we are in rotation mode
                if (boneGroup.Key == BoneData.BoneFamily.Root &&
                    (!_configuration.EditorConfiguration.RootPositionEditingEnabled ||
                        _editingAttribute == BoneAttribute.Rotation))
                    continue;

                //create a dropdown entry for the family if one doesn't already exist
                //mind that it'll only be rendered if bones exist to fill it
                if (!_groupExpandedState.TryGetValue(boneGroup.Key, out var expanded))
                {
                    _groupExpandedState[boneGroup.Key] = false;
                    expanded = false;
                }

                // Every group is a dark bar, open or not.
                Im.Table.NextRow(TableRowFlags.Headers);

                using var id = Im.Id.Push($"{boneGroup.Key}");
                Im.Table.NextColumn();

                GroupBar(NeuroStyle.Selected, expanded);
                GroupArrow($"##{boneGroup.Key}", ref expanded);
                Im.Line.Same();
                CtrlHelper.StaticLabel(boneGroup.Key.ToString());
                if (BoneData.DisplayableFamilies.TryGetValue(boneGroup.Key, out var tip) && tip != null)
                    CtrlHelper.AddHoverText(tip);

                // sigma
                var rowMin = Im.Item.Bounds.Minimum;
                var rowMax = new Vector2(Im.ContentRegion.Available.X + rowMin.X, Im.Item.Bounds.Maximum.Y);

                // one Copy / Paste pair for every category, on the header row (X column)
                Im.Table.NextColumn();
                var hasEdits = boneGroup.Any(b => b.Transform != null && b.Transform.IsEdited());
                using (var noEdits = Im.Disabled(!hasEdits))
                {
                    if (NeuroStyle.Button("Copy", $"copy_{boneGroup.Key}", NeuroStyle.Clipboard, Vector2.Zero))
                    {
                        var editedBones = boneGroup.Where(b => b.Transform != null && b.Transform.IsEdited()).Select(b => (b.BoneCodeName, b.Transform)).ToList();
                        if (editedBones.Count > 0) _pendingClipboardText = Base64Helper.ExportEditedBonesToBase64(editedBones);
                    }
                }
                CtrlHelper.AddHoverText($"Copies your changes to the {boneGroup.Key} bones.\nThen open another template and press Paste to use them there too.\nGray means you changed nothing in this group.");
                Im.Line.Same();
                using (Im.Disabled(!_isUnlocked))
                {
                    if (NeuroStyle.Button("Paste", $"paste_{boneGroup.Key}", NeuroStyle.Clipboard, Vector2.Zero))
                    {
                        var clipboardText = Im.Clipboard.GetUtf16();
                        if (!string.IsNullOrEmpty(clipboardText)) _pendingImportText = clipboardText;
                    }
                }
                CtrlHelper.AddHoverText("Puts copied changes onto the same bones they were copied from. It does not matter which group you press this in.\nWhat you changed on those bones before is replaced.\nThis only works while you are editing the template.");

                if (Im.Mouse.IsHoveringRectangle(rowMin, rowMax) && Im.Mouse.IsClicked(MouseButton.Right))
                {
                    Im.Popup.Open($"GroupContext##{boneGroup.Key}");
                }

                using (var popup = Im.Popup.Begin($"GroupContext##{boneGroup.Key}"))
                {
                    if (popup)
                    {
                        using (var disabled = Im.Disabled(!_isUnlocked))
                        {
                            if (Im.Menu.Item("Copy Group"u8))
                            {
                                try
                                {
                                    var editedBones = boneGroup
                                        .Where(b => b.Transform != null && b.Transform.IsEdited())
                                        .Select(b => (b.BoneCodeName, b.Transform))
                                        .ToList();

                                    if (editedBones.Count > 0)
                                    {
                                        _pendingClipboardText = Base64Helper.ExportEditedBonesToBase64(editedBones);
                                    }
                                }
                                catch (Exception ex)
                                {
                                    _logger.Error($"Error while copying bone group: {ex}");
                                    _popupSystem.ShowPopup(PopupSystem.Messages.ActionError);
                                }
                            }

                            if (Im.Menu.Item("Import Group"u8))
                            {
                                var clipboardText = Im.Clipboard.GetUtf16();
                                if (!string.IsNullOrEmpty(clipboardText))
                                    _pendingImportText = clipboardText;
                            }
                        }
                    }
                }

                if (expanded)
                {
                    Im.Table.NextRow();
                    foreach (var erp in boneGroup.OrderBy(x => BoneData.GetBoneRanking(x.BoneCodeName)))
                    {
                        CompleteBoneEditor(boneGroup.Key, erp);
                    }
                }

                _groupExpandedState[boneGroup.Key] = expanded;
            }
        }

        return true;
    }

    /// <summary>The thin bar in front of the name of a group, brighter while it is open.</summary>
    private static void GroupBar(Vector4 color, bool open)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var start = Im.Cursor.ScreenPosition;
        Im.Window.DrawList.Shape.RectangleFilled(start, start + new Vector2(3f * scale, Im.Style.FrameHeight), NeuroList.Paint(color, open ? 1f : 0.45f), 2f * scale);
        Im.Cursor.X += 8f * scale;
    }

    private static void GroupArrow(string id, ref bool open)
    {
        using var quiet = Im.Color.Push(ImGuiColor.Button, Vector4.Zero).Push(ImGuiColor.Border, Vector4.Zero);
        CtrlHelper.ArrowToggle(id, ref open);
    }

    private void ApplyPendingImport()
    {
        if (!string.IsNullOrEmpty(_pendingImportText))
        {
            _logger.Debug("check import text 1: " + _pendingImportText);
            try
            {
                var importedBones = Base64Helper.ImportEditedBonesFromBase64(_pendingImportText);
                if (importedBones != null)
                {
                    _editorManager.ExecuteAtomicEdit(() =>
                    {
                        foreach (var boneData in importedBones)
                        {
                            _editorManager.ModifyBoneTransform(
                                boneData.BoneCodeName,
                                new BoneTransform
                                {
                                    Translation = boneData.Translation,
                                    Rotation = boneData.Rotation,
                                    Scaling = boneData.Scaling,
                                    ChildScaling = boneData.ChildScaling,
                                    ChildScalingIndependent = boneData.ChildScalingIndependent,
                                    PropagateTranslation = boneData.PropagateTranslation,
                                    PropagateRotation = boneData.PropagateRotation,
                                    PropagateScale = boneData.PropagateScale
                                }
                            );
                        }
                    });
                    ShowNotice($"Pasted {importedBones.Count} bones.");
                }
                else
                {
                    ShowNotice("Nothing pasted: the clipboard does not hold copied bones.");
                }
            }
            catch (Exception ex)
            {
                ShowNotice("Pasting failed, see the log.");
                _logger.Error($"Pasting bones failed: {ex}");
            }
            finally
            {
                _pendingImportText = null;
            }
        }
    }

    private void FlushPendingClipboard()
    {
        if (!string.IsNullOrEmpty(_pendingClipboardText))
        {
            try
            {
                Im.Clipboard.Set(_pendingClipboardText);
                _logger.Debug("copied to clipboard: " + _pendingClipboardText);
            }
            catch (Exception ex)
            {
                _logger.Debug($"Could not copy bone editor data to clipboard: {ex}");
            }
            _pendingClipboardText = null;
        }
    }
}
