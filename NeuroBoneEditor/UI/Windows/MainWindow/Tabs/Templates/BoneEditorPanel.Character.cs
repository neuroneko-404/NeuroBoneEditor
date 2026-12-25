namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The bone editor: this file has finding the character that is edited.</summary>
public partial class BoneEditorPanel
{
    /// <summary>Where the character that is edited is in the memory of the game, or 0. Ask it again every frame: it moves.</summary>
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
