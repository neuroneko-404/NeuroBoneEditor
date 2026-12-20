using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Templates.Data;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The rows above the 3D view: undo, copy and paste, the body part tabs and the options.</summary>
public partial class BoneEditorPanel
{
    private string _notice = string.Empty;
    private long _noticeUntil;

    private void ShowNotice(string text)
    {
        _notice = text;
        _noticeUntil = Environment.TickCount64 + 5000;
    }

    private static bool PastelButton(string label, string id, Vector4 color, float width = 0)
        => NeuroStyle.Button(label, id, color, new Vector2(width, BarHeight));

    /// <summary>A button next to the last item, or on a new line if the window is too narrow.</summary>
    /// <param name="color">None for a plain button.</param>
    private static bool FlowButton(string label, string id, float right, Vector4? color, float minWidth = 0)
    {
        var width = MathF.Max(minWidth, Im.Font.CalculateSize($"{label}").X + 2 * Im.Style.FramePadding.X);
        if (Im.Item.Bounds.Maximum.X + Im.Style.ItemSpacing.X + width <= right)
            Im.Line.Same();

        return color is { } paint ? PastelButton(label, id, paint, width) : Im.Button($"{label}###{id}", new Vector2(width, BarHeight));
    }

    private static float MirrorWidth
        => Im.Style.FrameHeight + Im.Style.ItemInnerSpacing.X + Im.Font.CalculateSize("Mirror"u8).X + 12f * ImGuiHelpers.GlobalScale;

    private static float UndoRedoWidth
        => MirrorWidth + 2 * Im.Style.FrameHeight + Im.Style.ItemSpacing.X;

    /// <summary>Mirror, undo and redo, at the far right of the current row.</summary>
    private void DrawUndoRedo(float right, float rounding)
    {
        var position = Im.Cursor.ScreenPosition;
        position.X = MathF.Max(position.X, right - UndoRedoWidth);
        position.Y += (BarHeight - Im.Style.FrameHeight) * 0.5f;
        Im.Cursor.ScreenPosition = position;
        using (Im.Disabled(!_isUnlocked))
        using (Im.Style.Push(ImStyleSingle.FrameRounding, rounding))
        {
            if (CtrlHelper.Checkbox("Mirror###topmirror", ref _isMirrorModeEnabled))
            {
                _configuration.EditorConfiguration.BoneMirroringEnabled = _isMirrorModeEnabled;
                _configuration.Save();
            }
        }
        CtrlHelper.AddHoverText("Edit both sides at once: what you change on the left also happens on the right, and the other way around.\nTurn this off to change only one arm, leg or eye.");

        Im.Line.Same();
        position.X += MirrorWidth;
        Im.Cursor.ScreenPosition = position;
        if (DrawIconButton("UndoBone", FontAwesomeIcon.Undo, "Undo\nTakes back your last change. Press it again to go further back.", !_editorManager.CanUndo))
            _editorManager.Undo();

        Im.Line.Same();
        Im.Cursor.ScreenPosition = position with { X = position.X + Im.Style.FrameHeight + Im.Style.ItemSpacing.X };
        if (DrawIconButton("RedoBone", FontAwesomeIcon.Redo, "Redo\nBrings back the change you just undid.", !_editorManager.CanRedo))
            _editorManager.Redo();
    }

    // Taller than normal buttons, so this bar stands out from the rest of the window.
    private static float BarHeight
        => Im.Style.FrameHeight * 1.4f;

    /// <summary>The two big view buttons on the left, and next to them the tools of the chosen view.</summary>
    private void DrawTopBar()
    {
        var normalRounding = Im.Style.FrameRounding;
        using var style = Im.Style.Push(ImStyleDouble.ButtonTextAlign, new Vector2(0.5f, 0.5f))
            .Push(ImStyleSingle.FrameRounding, 6f * ImGuiHelpers.GlobalScale);
        var gap = 8f * ImGuiHelpers.GlobalScale;
        var width = Im.Font.CalculateSize("Neuro Bone Creator"u8).X + 32f * ImGuiHelpers.GlobalScale;
        using (Im.Group())
        {
            if (PastelButton("Neuro Bone Creator", "viewcreator", _creatorView ? NeuroStyle.Selected : NeuroStyle.Choice, width))
                _creatorView = true;
            CtrlHelper.AddHoverText("Shape your character in a 3D view.\nClick a dot on the body, then drag to change that part.\nStart here if you are new.");

            if (PastelButton("Classic Table", "viewtable", _creatorView ? NeuroStyle.Choice : NeuroStyle.Selected, width))
                _creatorView = false;
            CtrlHelper.AddHoverText("The original Customize+ list, with a row of numbers for every bone and a search box.\nUse this if you know which bone you need or want to type exact numbers.\nBoth views edit the same template, so you can switch at any time.");
        }

        var views = Im.Item.Bounds;
        Im.Window.DrawList.Shape.Line(new Vector2(views.Maximum.X + gap, views.Minimum.Y), new Vector2(views.Maximum.X + gap, views.Maximum.Y),
            new Rgba32(255, 153, 204, 150), 2f * ImGuiHelpers.GlobalScale);

        Im.Line.Same(0, 2 * gap);
        using (Im.Group())
        {
            if (_creatorView)
                DrawCreatorToolbar(normalRounding);
            else
                DrawUndoRedo(Im.Cursor.ScreenPosition.X + Im.ContentRegion.Available.X, normalRounding);
        }
    }

    private void DrawCreatorToolbar(float normalRounding)
    {
        // Leaves room for undo and redo at the end of the row.
        var edge = Im.Cursor.ScreenPosition.X + Im.ContentRegion.Available.X;
        var right = edge - UndoRedoWidth - Im.Style.ItemSpacing.X;

        // What you edit comes first, and the tools for it are in the row below. Only what is on has a color.
        for (var i = 0; i < CreatorPartNames.Length; i++)
        {
            if (FlowButton(CreatorPartNames[i], $"part_{i}", i == 0 ? float.MinValue : right, i == _creatorPart ? NeuroStyle.Selected : NeuroStyle.Choice, 64f * ImGuiHelpers.GlobalScale))
                _creatorPart = i;
            CtrlHelper.AddHoverText($"Shows the {CreatorPartNames[i]} bones. In the 3D view, their dots are bigger and brighter.");
        }

        Im.Line.Same();
        DrawUndoRedo(edge, normalRounding);

        var part = CreatorPartNames[_creatorPart];
        using (Im.Disabled(!_isUnlocked))
        {
            if (FlowButton($"Copy {part}", "creatorcopy", float.MinValue, null))
                CopyCreatorPart();
            CtrlHelper.AddHoverText($"Copies your changes to the bones of the {part} tab.\nThen open another template and press Paste to use them there too.");

            if (FlowButton("Paste", "creatorpaste", edge, null))
            {
                _pendingImportText = Im.Clipboard.GetUtf16();
                if (string.IsNullOrEmpty(_pendingImportText))
                    ShowNotice("Nothing to paste: the clipboard is empty.");
            }
            CtrlHelper.AddHoverText("Puts copied changes onto the same bones they were copied from. It does not matter which tab is open.\nWhat you changed on those bones before is replaced. Press Undo if you did not want that.");
        }

        if (FlowButton(_viewTPose ? "Back to live pose" : "T-pose", "tpose", edge, _viewTPose ? NeuroStyle.Selected : null))
        {
            _viewTPose = !_viewTPose;
            ResetView();
        }
        CtrlHelper.AddHoverText(_viewTPose
            ? "Shows your character as it stands in the game right now."
            : "Shows your character standing still with the arms out, so every part is easy to reach.\nOnly this view changes. In the game your character keeps moving.");

        if (FlowButton("Re-center view", "recenter", edge, null))
            ResetView();
        CtrlHelper.AddHoverText("Lost the character or zoomed too far? This shows the part of the open tab from the front again.");

        if (FlowButton("Turn around", "turnaround", edge, null))
            _viewYaw += MathF.PI;
        CtrlHelper.AddHoverText("Turns the view to look from the other side.\nYour character in the game does not turn.");

        // Only the 3D view has these to show.
        if (_creatorShowViewer)
            DrawViewToggles(edge, normalRounding);
    }

    /// <summary>The checkboxes at the bottom right of the bar, on their own line if the window is too narrow.</summary>
    private void DrawViewToggles(float right, float rounding)
    {
        using var style = Im.Style.Push(ImStyleSingle.FrameRounding, rounding);
        var box = Im.Style.FrameHeight + Im.Style.ItemInnerSpacing.X;
        var gap = 12f * ImGuiHelpers.GlobalScale;
        var meshes = box + Im.Font.CalculateSize("Show meshes"u8).X + gap;
        var hair = box + Im.Font.CalculateSize("Show hair"u8).X + gap;
        var skeleton = box + Im.Font.CalculateSize("Show skeleton"u8).X + gap;
        var reload = Im.Font.CalculateSize("Reload models"u8).X + 2 * Im.Style.FramePadding.X + gap;
        var menu = 190f * ImGuiHelpers.GlobalScale;
        var width = meshes + hair + skeleton + reload + menu;
        if (Im.Item.Bounds.Maximum.X + Im.Style.ItemSpacing.X + width <= right)
            Im.Line.Same();

        var position = Im.Cursor.ScreenPosition;
        // In a narrow window the list gets smaller before anything falls off the edge.
        var smallest = 110f * ImGuiHelpers.GlobalScale;
        menu = Math.Clamp(menu + right - position.X - width, smallest, menu);
        width = meshes + hair + skeleton + reload + menu;
        position = new Vector2(MathF.Round(MathF.Max(position.X, right - width)), MathF.Round(position.Y + (BarHeight - Im.Style.FrameHeight) * 0.5f));

        // Each one gets its place by hand, as "same line" would go back to the height of the taller tabs.
        Im.Cursor.ScreenPosition = position;
        CtrlHelper.Checkbox("Show meshes", ref _showMeshes);
        CtrlHelper.AddHoverText("Shows the body in this view, and not only the dots and lines.\nLeave this on if unsure.");
        Im.Line.Same();
        Im.Cursor.ScreenPosition = position with { X = position.X + meshes };
        using (Im.Disabled(!_showMeshes))
        {
            // The same setting as the Hair box in the Show / hide list.
            var hairShown = _partsMenu.HairShown;
            if (CtrlHelper.Checkbox("Show hair", ref hairShown))
                _partsMenu.HairShown = hairShown;
            CtrlHelper.AddHoverText("Hide the hair if it covers the spot you want to edit.\nOnly this view changes. It stays on in the game.");
        }

        Im.Line.Same();
        Im.Cursor.ScreenPosition = position with { X = position.X + meshes + hair };
        CtrlHelper.Checkbox("Show skeleton", ref _showSkeleton);
        CtrlHelper.AddHoverText("Shows the dots and lines of the bones. You click a dot to pick a bone.\nTurn it off for a moment to see the body without them.");
        Im.Line.Same();
        Im.Cursor.ScreenPosition = position with { X = position.X + meshes + hair + skeleton };
        if (Im.Button("Reload models##reloadmodels"))
            _modelsFor = 0;
        CtrlHelper.AddHoverText("Loads the body in this view again.\nPress this if you changed clothes or mods and still see the old ones here. Your edits stay.");
        Im.Line.Same();
        Im.Cursor.ScreenPosition = position with { X = position.X + meshes + hair + skeleton + reload };
        using (Im.Disabled(!_showMeshes))
            _partsMenu.Draw(_configuration, _modelParts, menu);
    }

    private void CopyCreatorPart()
    {
        if (_editorManager.EditorProfile == null || _editorManager.EditorProfile.Armatures.Count == 0)
            return;

        var edited = _editorManager.EditorProfile.Armatures[0].GetAllBones()
            .DistinctBy(b => b.BoneName)
            .Select(b => new BoneEditRow(b))
            .Where(b => b.Transform.IsEdited() && InCreatorPart(_creatorPart, BoneData.GetBoneFamily(b.BoneCodeName)))
            .Select(b => (b.BoneCodeName, b.Transform))
            .ToList();
        var part = CreatorPartNames[_creatorPart];
        if (edited.Count == 0)
        {
            ShowNotice($"Nothing to copy: no bones of the {part} tab are edited.");
            return;
        }

        _pendingClipboardText = Base64Helper.ExportEditedBonesToBase64(edited);
        ShowNotice($"Copied {edited.Count} edited bones of the {part} tab.");
    }

    private void DrawCreatorOptions()
    {
        if (!Im.Tree.Header("Options###creatoroptions"u8))
            return;

        // Scrolls on its own, so the 3D view stays visible while changing things.
        var height = MathF.Max(150f * ImGuiHelpers.GlobalScale, Im.ContentRegion.Available.Y * 0.35f);
        using var child = Im.Child.Begin("creatorOptionsArea"u8, new Vector2(0, height), true);
        if (!child)
            return;

        DrawEditorHeader();
        Im.Separator();
        CtrlHelper.Checkbox("Show 3D view", ref _creatorShowViewer);
        CtrlHelper.AddHoverText("On: you click on your character to pick a bone.\nOff: you get a list with the sliders of every bone in the tab instead.\nLeave this on if unsure.");
        if (!_creatorShowViewer)
            return;

        if (_showMeshes)
            Im.Text(_modelStatus);
        DrawBoneFilter();
    }
}
