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

/// <summary>The bone editor: this file has the whole page, and the question when closing with changes.</summary>
public partial class BoneEditorPanel
{
    /// <param name="template">The one that is open.</param>
    /// <param name="below">What is said under the body before editing.</param>
    /// <param name="mayEdit">Whether editing can start now.</param>
    /// <returns>Whether editing should start.</returns>
    public bool Draw(Template template, string below, bool mayEdit)
    {
        _isUnlocked = IsCharacterFound && IsEditorActive && !IsEditorPaused;

        DrawEditorConfirmationPopup();

        Im.Line.Spacing();
        var start = false;
        using (var style = Im.Style.Push(ImStyleDouble.ButtonTextAlign, new Vector2(0, 0.5f)))
        {
            ApplyPendingImport();
            DrawTopBar();

            if (_creatorView)
            {
                start = DrawCreatorPage(template, below, mayEdit);
            }
            else
            {
                Im.Separator();
                if (!DrawEditorHeader() || !DrawBoneTable())
                    return false;
            }
        }

        FlushPendingClipboard();
        return start;
    }

    private void DrawEditorConfirmationPopup()
    {
        ReadOnlySpan<byte> popupName = "Unsaved Changes##SavePopup"u8;
        const WindowFlags popupFlags = WindowFlags.NoResize | WindowFlags.NoMove | WindowFlags.NoSavedSettings;

        if (_openSavePopup)
        {
            Im.Popup.Open(popupName);
            _openSavePopup = false;
        }

        var viewportSize = Im.Window.Viewport.Size;
        var scale = ImGuiHelpers.GlobalScale;
        var style = Im.Style;
        var popupWidth = MathF.Min(
            660 * scale,
            viewportSize.X * 0.95f);
        var buttonWidth = MathF.Min(
            150 * scale,
            (popupWidth - (2 * style.WindowPadding.X) - (3 * style.ItemSpacing.X)) / 4);
        var buttonSize = new Vector2(buttonWidth, 0);
        var totalButtonsWidth = (4 * buttonWidth) + (3 * style.ItemSpacing.X);

        Im.Window.SetNextSize(new Vector2(popupWidth, 0), Condition.Always);
        Im.Window.SetNextPosition(viewportSize / 2, Condition.Always, new Vector2(0.5f));
        using var popup = Im.Popup.BeginModal(popupName, popupFlags);
        if (!popup)
            return;

        Im.Cursor.Y = Im.Cursor.Y + style.ItemSpacing.Y;
        Im.TextWrapped("You have unsaved changes in current template, what would you like to do?"u8);
        Im.Line.Spacing();
        Im.Separator();
        Im.Line.Spacing();

        var exitedEditor = false;
        Im.Cursor.X = (Im.Window.Width - totalButtonsWidth) / 2;

        if (NeuroStyle.Button("Save", "leaveSave", NeuroStyle.Action, buttonSize))
        {
            _editorManager.SaveChangesAndDisableEditor();
            exitedEditor = true;
            Im.Popup.CloseCurrent();
        }
        CtrlHelper.AddHoverText("Saves your changes into this template and stops editing.");

        Im.Line.Same();
        if (NeuroStyle.Button("Save as a copy", "leaveSave as a copy", NeuroStyle.Choice, buttonSize))
        {
            _editorManager.SaveChangesAndDisableEditor(true);
            exitedEditor = true;
            Im.Popup.CloseCurrent();
        }
        CtrlHelper.AddHoverText("Saves your changes into a new template and stops editing.\nThe old template stays as it was.");

        Im.Line.Same();
        if (NeuroStyle.Button("Do not save", "leaveDo not save", NeuroStyle.Choice, buttonSize))
        {
            _editorManager.DisableEditor();
            exitedEditor = true;
            Im.Popup.CloseCurrent();
        }
        CtrlHelper.AddHoverText("Throws away everything you changed since you started editing and stops editing.\nYou can not undo this.");

        Im.Line.Same();
        if (NeuroStyle.Button("Keep editing", "leaveKeep editing", NeuroStyle.Choice, buttonSize))
        {
            Im.Popup.CloseCurrent();
        }
        CtrlHelper.AddHoverText("Closes this question and goes back to editing. Nothing is saved or lost.");

        if (exitedEditor)
            _openSavePopup = false;
    }
}
