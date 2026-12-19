namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

public partial class BoneEditorPanel
{
    private nint GetEditedCharacterAddress()
    {
        try
        {
            if (!_editorManager.IsEditorActive) return 0;
            foreach (var (_, actor) in _gameObjectService.FindActorsByIdentifierIgnoringOwnership(_editorManager.Character))
                if (actor.Valid) return actor.Address;
        }
        catch (Exception)
        {
        }

        return 0;
    }
}
