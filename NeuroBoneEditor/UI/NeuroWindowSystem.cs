using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.UI.Windows;
using NeuroBoneEditor.UI.Windows.MainWindow;
using Dalamud.Interface;

namespace NeuroBoneEditor.UI;

/// <summary>All windows of the plugin, and the buttons in the plugin list that open them.</summary>
public class NeuroWindowSystem : IDisposable, IUiService
{
    private readonly IUiBuilder _uiBuilder;
    private readonly MainWindow _mainWindow;
    private readonly WindowSystem _windowSystem;

    /// <summary>Adds all windows. Dispose has to take them away again.</summary>
    public NeuroWindowSystem(
        WindowSystem windowSystem,
        IUiBuilder uiBuilder,
        MainWindow mainWindow,
        NeuroChangeLog changelog,
        PopupSystem popupSystem,
        SyncHelperWindow syncHelperWindow,
        PluginConfiguration configuration)
    {
        _uiBuilder = uiBuilder;
        _mainWindow = mainWindow;
        _windowSystem = windowSystem;

        _windowSystem.AddWindow(mainWindow);
        _windowSystem.AddWindow(changelog.Changelog);
        _windowSystem.AddWindow(popupSystem);
        _windowSystem.AddWindow(syncHelperWindow);
        _uiBuilder.OpenMainUi += _mainWindow.Toggle;
        _uiBuilder.OpenConfigUi += _mainWindow.OpenSettings;

        _uiBuilder.DisableGposeUiHide = !configuration.UISettings.HideWindowInGPose; //seems to be broken as of 2024/10/18
        _uiBuilder.DisableCutsceneUiHide = !configuration.UISettings.HideWindowInCutscene;
        _uiBuilder.DisableUserUiHide = !configuration.UISettings.HideWindowWhenUiHidden;
    }

    public void Dispose()
    {
        _uiBuilder.OpenMainUi -= _mainWindow.Toggle;
        _uiBuilder.OpenConfigUi -= _mainWindow.OpenSettings;
    }
}
