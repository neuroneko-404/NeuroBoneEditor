namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>The messages the plugin showed.</summary>
public class MessagesTab
{
    private readonly MessageService _messages;

    public MessagesTab(MessageService messages)
        => _messages = messages;

    public bool IsVisible
        => _messages.Count > 0;

    public void Draw() => _messages.DrawNotificationLog();
}
