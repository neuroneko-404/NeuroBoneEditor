using ImSharp;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The bone editor: this file has lighting up the bone you point at.</summary>
public partial class BoneEditorPanel
{
    private void NotifyBoneHover(string boneCodeName)
    {
        if (Im.Item.Hovered()) PointAt(boneCodeName);
    }
}
