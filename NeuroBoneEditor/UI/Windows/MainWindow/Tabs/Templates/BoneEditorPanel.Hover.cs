using ImSharp;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

public partial class BoneEditorPanel
{
    private void NotifyBoneHover(string boneCodeName)
    {
        if (Im.Item.Hovered()) _highlightManager.NotifyHover(boneCodeName);
    }
}
