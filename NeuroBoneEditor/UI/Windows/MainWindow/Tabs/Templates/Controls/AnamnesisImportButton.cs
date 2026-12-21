using NeuroBoneEditor.Anamnesis;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Templates;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.ImGuiNotification;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates.Controls;

public sealed class AnamnesisImportButton(
    TemplateManager templateManager,
    TemplateEditorManager editorManager,
    PopupSystem popupSystem,
    MessageService messageService,
    PoseFileBoneLoader poseFileBoneLoader,
    FileDialogManager fileDialogManager) : BaseIconButton<AwesomeIcon>
{
    public override AwesomeIcon Icon
        => FontAwesomeIcon.PersonFalling;

    public override bool HasTooltip
        => true;

    public override bool Enabled
        => true;

    public override void DrawTooltip()
        => Im.Text("Import a template from a pose file (sizes only). For positions and rotations, use the NeuroPose tab."u8);

    public override void OnClick()
    {
        if (editorManager.IsEditorActive)
        {
            popupSystem.ShowPopup(PopupSystem.Messages.TemplateEditorActiveWarning);
            return;
        }

        fileDialogManager.OpenFileDialog("Import Pose File", ".pose", (isSuccess, path) =>
        {
            if (isSuccess)
            {
                var selectedFilePath = path.FirstOrDefault();
                if (selectedFilePath is null)
                    return;

                Dictionary<string, BoneTransform>? bones = null;
                try
                {
                    bones = poseFileBoneLoader.LoadBoneTransformsFromFile(selectedFilePath);
                }
                catch (Exception ex)
                {
                    Logger.GlobalPluginLogger.Error($"Could not read pose file: {ex}");
                }

                if (bones != null)
                {
                    if (bones.Count == 0)
                    {
                        messageService.NotificationMessage("Selected anamnesis pose file doesn't contain any scaled bones", NotificationType.Error);
                        return;
                    }

                    var template = templateManager.Create(Path.GetFileNameWithoutExtension(selectedFilePath), bones, false);
                    templateManager.SetSource(template, DataSource.PoseImport);
                }
                else
                {
                    messageService.NotificationMessage(
                        $"Error parsing anamnesis pose file at '{selectedFilePath}'", NotificationType.Error);
                }
            }
            else
            {
                Logger.GlobalPluginLogger.Debug(isSuccess + " NO valid file has been selected. " + path);
            }
        }, 1, null, true);
    }
}