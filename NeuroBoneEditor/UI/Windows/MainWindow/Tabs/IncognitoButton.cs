using NeuroBoneEditor.Configuration.Data;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>The button that hides names, for screenshots.</summary>
public sealed class IncognitoButton(PluginConfiguration config) : BaseIconButton<AwesomeIcon>, IUiService
{
    public override AwesomeIcon Icon
        => config.UISettings.IncognitoMode
            ? LunaStyle.IncognitoOn
            : LunaStyle.IncognitoOff;

    public override bool HasTooltip
        => true;

    public override void DrawTooltip()
    {
        Im.Text(config.UISettings.IncognitoMode ? "Toggle incognito mode off."u8 : "Toggle incognito mode on."u8);
    }

    public override void OnClick()
    {
        config.UISettings.IncognitoMode = !config.UISettings.IncognitoMode;
    }
}
