using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Features;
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
    // The live pose, or one of the still poses.
    private void DrawPoseMenu()
    {
        using var menu = Im.Popup.Begin("##viewpose"u8);
        if (!menu)
            return;

        if (IsEditorActive && Im.Selectable("Live: as in the game right now"u8, _viewPose == null))
        {
            _viewPose = null;
            ResetView();
        }

        foreach (var pose in ViewerPose.All)
        {
            if (Im.Selectable(pose.Name, pose == ShownPose))
            {
                _viewPose = pose;
                ResetView();
            }
            CtrlHelper.AddHoverText(pose.Help);
        }

        var editor = _configuration.EditorConfiguration;
        foreach (var spread in new[] { false, true })
        {
            if (Im.Selectable(spread ? "Vitruvian Man, spread" : "Vitruvian Man, straight", ShownPose == ViewerPose.Vitruvian && editor.SpreadInFront == spread))
            {
                _viewPose = ViewerPose.Vitruvian;
                editor.SpreadInFront = spread;
                _configuration.Save();
                ResetView();
            }
            CtrlHelper.AddHoverText((spread ? "Arms up and feet spread in front, for the circle.\n" : "Arms straight and feet together in front, for the square.\n") + ViewerPose.Vitruvian.Help);
        }

        using (Im.Disabled(ShownPose != ViewerPose.Vitruvian))
        {
            var shown = _configuration.EditorConfiguration.ShowPerfectFrame;
            if (CtrlHelper.Checkbox("Circle and square", ref shown))
            {
                _configuration.EditorConfiguration.ShowPerfectFrame = shown;
                _configuration.Save();
            }
        }
        CtrlHelper.AddHoverText("Untick this to hide them and keep the pose.");
    }

    private static bool FlowButton(string label, string id, float right, Vector4? color, float minWidth = 0)
    {
        var width = MathF.Max(minWidth, Im.Font.CalculateSize($"{label}").X + 2 * Im.Style.FramePadding.X);
        if (Im.Item.Bounds.Maximum.X + Im.Style.ItemSpacing.X + width <= right)
            Im.Line.Same();

        return PastelButton(label, id, color ?? NeuroStyle.View, width);
    }

    private static float MirrorWidth
        => Im.Style.FrameHeight + Im.Style.ItemInnerSpacing.X + Im.Font.CalculateSize("Mirror"u8).X + 12f * ImGuiHelpers.GlobalScale;

    /// <summary>At the far right of the current row.</summary>
    private void DrawMirror(float right, float rounding)
    {
        var position = Im.Cursor.ScreenPosition;
        position.X = MathF.Max(position.X, right - MirrorWidth);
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

    }

    /// <summary>First on the left with the same look as in NeuroSculpt, so they are always in one place.</summary>
    private void DrawUndoRedo()
    {
        var size = new Vector2(30f * ImGuiHelpers.GlobalScale, BarHeight);
        if (NeuroStyle.IconButton("UndoBone", FontAwesomeIcon.Undo, size, !_editorManager.CanUndo))
            _editorManager.Undo();
        CtrlHelper.AddHoverText("Undo: takes back the last thing you did.\nPress it again to go back further.");
        Im.Line.Same();
        if (NeuroStyle.IconButton("RedoBone", FontAwesomeIcon.Redo, size, !_editorManager.CanRedo))
            _editorManager.Redo();
        CtrlHelper.AddHoverText("Redo: brings back what you undid.");
        Im.Line.Same();
    }

    // Taller than normal buttons, so this bar stands out from the rest of the window.
    private static float BarHeight
        => Im.Style.FrameHeight * 1.4f;

    /// <summary>The two views, the tools and undo on one row, and below it the body parts. Everything under that is the body.</summary>
    private void DrawTopBar()
    {
        var normalRounding = Im.Style.FrameRounding;
        using var style = Im.Style.Push(ImStyleDouble.ButtonTextAlign, new Vector2(0.5f, 0.5f))
            .Push(ImStyleSingle.FrameRounding, 6f * ImGuiHelpers.GlobalScale);
        var left = Im.Cursor.ScreenPosition.X;
        var edge = left + Im.ContentRegion.Available.X;
        if (IsEditorActive)
            DrawUndoRedo();
        if (PastelButton("3D view", "viewcreator", _creatorView ? NeuroStyle.Selected : NeuroStyle.Choice, NeuroStyle.RoomFor(9, 80f)))
            _creatorView = true;
        CtrlHelper.AddHoverText("Shape your character in a 3D view.\nClick a dot on the body, then drag to change that part.\nStart here if you are new.");

        if (FlowButton("Classic Table", "viewtable", edge, _creatorView ? NeuroStyle.Choice : NeuroStyle.Selected))
            _creatorView = false;
        CtrlHelper.AddHoverText("The original Customize+ list, with a row of numbers for every bone and a search box.\nUse this if you know which bone you need or want to type exact numbers.\nBoth views edit the same template, so you can switch at any time.");

        if (!_creatorView)
        {
            Im.Line.Same();
            DrawMirror(edge, normalRounding);
        }
        else if (IsEditorActive)
        {
            DrawCreatorToolbar(left, edge, normalRounding);
        }
        else
        {
            DrawViewButtons(edge);
            DrawPartsMenu(edge, normalRounding);
            Im.Line.New();
        }
    }

    /// <summary>How you look at the body.</summary>
    private void DrawViewButtons(float right)
    {
        if (Im.Item.Bounds.Maximum.X + Im.Style.ItemSpacing.X + 30f * ImGuiHelpers.GlobalScale <= right)
            Im.Line.Same();
        if (BodyGuide.PoseButton(ShownPose?.Name ?? "live", _viewPose != null, BarHeight,
                "Shows your character standing still in a pose, so every part is easy to reach.\nOnly this view changes. In the game your character keeps moving."))
            Im.Popup.Open("##viewpose"u8);
        DrawPoseMenu();

        if (FlowButton("Center", "recenter", right, null))
            ResetView();
        CtrlHelper.AddHoverText("Lost the character or zoomed too far? This shows it from the front again.");

        if (FlowButton("Turn", "turnaround", right, null))
            _viewYaw += MathF.PI * 0.5f;
        CtrlHelper.AddHoverText("Turns the view a quarter: the side, the back, the other side and the front again.\nYour character in the game does not turn.");
        DrawRulerButton(right);
    }

    /// <summary>The Show / hide list. It goes to the next row if there is no room.</summary>
    private void DrawPartsMenu(float right, float rounding)
    {
        var list = NeuroStyle.RoomFor(14, 150f);
        if (Im.Item.Bounds.Maximum.X + Im.Style.ItemSpacing.X + list <= right)
            Im.Line.Same();
        // Lower than the buttons, so it goes in the middle of the row.
        var spot = Im.Cursor.ScreenPosition;
        Im.Cursor.ScreenPosition = spot with { Y = spot.Y + (BarHeight - Im.Style.FrameHeight) * 0.5f };
        using (Im.Disabled(!_showMeshes))
        using (Im.Style.Push(ImStyleSingle.FrameRounding, rounding))
            _partsMenu.Draw(_configuration, _modelParts, list);
        Im.Line.Same();
        Im.Cursor.ScreenPosition = Im.Cursor.ScreenPosition with { Y = spot.Y };
    }

    /// <summary>The buttons above the sliders of a body part.</summary>
    private void DrawCreatorToolbar(float left, float edge, float normalRounding)
    {
        // Leaves room for Mirror at the end of the row.
        var right = edge - MirrorWidth - Im.Style.ItemSpacing.X;
        var part = CreatorPartNames[_creatorPart];
        using (Im.Disabled(!_isUnlocked))
        {
            if (FlowButton($"Copy {part}", "creatorcopy", right, null))
                CopyCreatorPart();
            CtrlHelper.AddHoverText($"Copies your changes to the bones of the {part} tab.\nThen open another template and press Paste to use them there too.");

            if (FlowButton("Paste", "creatorpaste", right, null))
            {
                _pendingImportText = Im.Clipboard.GetUtf16();
                if (string.IsNullOrEmpty(_pendingImportText))
                    ShowNotice("Nothing to paste: the clipboard is empty.");
            }
            CtrlHelper.AddHoverText("Puts copied changes onto the same bones they were copied from. It does not matter which tab is open.\nWhat you changed on those bones before is replaced. Press Undo if you did not want that.");
        }

        if (_creatorShowViewer)
        {
            DrawViewButtons(right);
            if (FlowButton("Bone dots", "bonedots", right, _showSkeleton ? NeuroStyle.Selected : null))
                _showSkeleton = !_showSkeleton;
            CtrlHelper.AddHoverText("Pink: you see the dots and lines of the bones, and click a dot to pick a bone.\nTurn it off for a moment to see the body without them.");
        }

        if (FlowButton("Options", "creatoroptions", right, null))
            Im.Popup.Open("##creatoroptions"u8);
        CtrlHelper.AddHoverText("How the body looks here, which bone dots you see, and on which character you try your edits.");
        DrawCreatorOptions(new Vector2(edge, Im.Item.Bounds.Maximum.Y + Im.Style.ItemSpacing.Y), normalRounding);

        if (_creatorShowViewer)
        {
            DrawPartsMenu(right, normalRounding);
        }
        else
        {
            Im.Line.Same();
        }

        var top = Im.Cursor.ScreenPosition.Y;
        DrawMirror(edge, normalRounding);

        Im.Cursor.ScreenPosition = new Vector2(left, top + BarHeight + Im.Style.ItemSpacing.Y);
    }

    /// <summary>Copies the changed bones of this body part, to paste them in another template.</summary>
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

    /// <summary>What you set once and then leave alone. In a popup, so it takes no room from the body.</summary>
    /// <param name="corner">Its top right corner: below the button and inside the window.</param>
    private void DrawCreatorOptions(Vector2 corner, float rounding)
    {
        var width = MathF.Min(6 * NeuroStyle.RoomFor(16, 140f), Im.Window.Viewport.Size.X * 0.9f);
        Im.Window.SetNextSize(new Vector2(width, 0), Condition.Always);
        Im.Window.SetNextPosition(corner, Condition.Always, new Vector2(1f, 0f));
        using var popup = Im.Popup.Begin("##creatoroptions"u8);
        if (!popup)
            return;

        using var style = Im.Style.Push(ImStyleSingle.FrameRounding, rounding);
        CtrlHelper.Checkbox("Show 3D view", ref _creatorShowViewer);
        CtrlHelper.AddHoverText("On: you click on your character to pick a bone.\nOff: you get a list with the sliders of every bone in the tab instead.\nLeave this on if unsure.");
        if (_creatorShowViewer)
        {
            var gap = 16f * ImGuiHelpers.GlobalScale;
            Im.Line.Same(0, gap);
            CtrlHelper.Checkbox("Show body", ref _showMeshes);
            CtrlHelper.AddHoverText("Shows the body in this view, and not only the dots and lines.\nLeave this on if unsure.");
            using (Im.Disabled(!_showMeshes))
            {
                Im.Line.Same(0, gap);
                // The same setting as the Hair box in the Show / hide list.
                var hairShown = _partsMenu.HairShown;
                if (CtrlHelper.Checkbox("Show hair", ref hairShown))
                    _partsMenu.HairShown = hairShown;
                CtrlHelper.AddHoverText("Hide the hair if it covers the spot you want to edit.\nOnly this view changes. It stays on in the game.");

                Im.Line.Same(0, gap);
                ViewerPartsMenu.DrawPolygonSlider(_configuration, 130f * ImGuiHelpers.GlobalScale);

                Im.Line.Same(0, gap);
                if (NeuroStyle.Button("Reload the body", "reloadmodels", NeuroStyle.Choice, new Vector2(NeuroStyle.RoomFor(17, 140f), 0)))
                    _modelWatch.Reset();
                CtrlHelper.AddHoverText("Loads the body in this view again.\nPress this if you changed clothes or mods and still see the old ones here. Your edits stay.\n\n" + _modelStatus);
            }
        }

        Im.Cursor.FrameAlign();
        Im.Text("Digits after the dot in the numbers"u8);
        Im.Line.Same();
        Im.Item.SetNextWidth(200f * ImGuiHelpers.GlobalScale);
        DrawPrecision();

        if (_creatorShowViewer)
            DrawBoneFilter();
        Im.Separator();
        DrawPreviewCharacter();
    }
}
