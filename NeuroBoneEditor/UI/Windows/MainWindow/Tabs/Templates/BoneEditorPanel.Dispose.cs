namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

public partial class BoneEditorPanel : System.IDisposable
{
    public void Dispose()
    {
        _highlightManager.Dispose();
        _meshPicture.Dispose();
    }
}
