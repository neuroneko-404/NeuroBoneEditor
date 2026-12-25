namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The bone editor: this file has cleaning up.</summary>
public partial class BoneEditorPanel : System.IDisposable
{
    /// <summary>The window is closed: lets go of the models. Edits stay.</summary>
    /// <returns>False if it is still busy, so try again later.</returns>
    public bool Rest()
    {
        if (_modelLoading || !_meshPicture.Release())
            return false;

        _modelParts = new();
        _modelWatch.Reset();
        return true;
    }

    public void Dispose()
    {
        _highlightManager.Dispose();
        _meshPicture.Dispose();
    }
}
