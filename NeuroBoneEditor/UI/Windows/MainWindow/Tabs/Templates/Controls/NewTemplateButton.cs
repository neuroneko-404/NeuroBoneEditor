using NeuroBoneEditor.Templates;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates.Controls;


public sealed class NewTemplateButton(
    TemplateManager templateManager,
    TemplateEditorManager editorManager,
    PopupSystem popupSystem) : BaseIconButton<AwesomeIcon>, Windows.Controls.INamedButton
{
    public string Name
        => "+ New";

    public void DrawPopup()
        => PostDraw();

    public override AwesomeIcon Icon
        => LunaStyle.AddObjectIcon;

    public override bool HasTooltip
        => true;

    public override void DrawTooltip()
        => Im.Text("Create a new template with default configuration."u8);

    public override void OnClick()
    {
        if (editorManager.IsEditorActive)
        {
            popupSystem.ShowPopup(PopupSystem.Messages.TemplateEditorActiveWarning);
            return;
        }

        Im.Popup.Open("##NewTemplate"u8);
    }

    protected override void PostDraw()
    {
        if (!InputPopup.OpenName("##NewTemplate"u8, out var newName))
            return;

        templateManager.Create(newName, true);
    }
}
