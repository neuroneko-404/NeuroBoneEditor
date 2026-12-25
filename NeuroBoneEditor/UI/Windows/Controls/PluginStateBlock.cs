using NeuroBoneEditor.Api;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.Game.Services;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;
using Dalamud.Interface;

namespace NeuroBoneEditor.UI.Windows.Controls;

/// <summary>The line that says if something is wrong with the plugin.</summary>
public class PluginStateBlock
{
    private readonly BoneEditorPanel _boneEditorPanel;
    private readonly PluginConfiguration _configuration;
    private readonly GameStateService _gameStateService;
    private readonly HookingService _hookingService;
    private readonly NeuroBoneEditorIpc _ipcService;
    private readonly PcpService _pcpService;

    public PluginStateBlock(
        BoneEditorPanel boneEditorPanel,
        PluginConfiguration configuration,
        GameStateService gameStateService,
        HookingService hookingService,
        NeuroBoneEditorIpc ipcService,
        PcpService pcpService)
    {
        _boneEditorPanel = boneEditorPanel;
        _configuration = configuration;
        _gameStateService = gameStateService;
        _hookingService = hookingService;
        _ipcService = ipcService;
        _pcpService = pcpService;
    }

    /// <summary>What has to be said now, or nothing.</summary>
    public (string Text, Vector4 Color)? Now()
    {
        var severity = PluginStateSeverity.Normal;
        string? message = null;

        if (_hookingService.RenderHookFailed || _hookingService.MovementHookFailed)
        {
            severity = PluginStateSeverity.Error;
            message = "Detected failure in game hooks. Neuro Bone Editor disabled.";
        }
        else if (!_configuration.PluginEnabled)
        {
            severity = PluginStateSeverity.Warning;
            message = "Turned off. Turn it on in Settings.";
        }
        else if (_boneEditorPanel.IsEditorActive)
        {
            if (!_boneEditorPanel.IsCharacterFound)
            {
                severity = PluginStateSeverity.Error;
                message = "The character you picked for editing is not here.";
            }
            else if (_boneEditorPanel.HasChanges)
            {
                severity = PluginStateSeverity.Warning;
                message = "Not saved yet. Press Finish bone editing to save.";
            }
        }
        else if (_gameStateService.GameInPosingMode())
        {
            severity = PluginStateSeverity.Warning;
            message = "GPose active. Compatibility with posing tools is limited.";
        }
        else if (_ipcService.IPCFailed) //this is a low priority error
        {
            severity = PluginStateSeverity.Error;
            message = "Detected failure in IPC. Integrations with other plugins will not function.";
        }
        else if (_pcpService.IsEnabled && !_pcpService.IsPenumbraAvailable)
        {
            severity = PluginStateSeverity.Error;
            message = "Unable to connect to Penumbra. PCP integration will not function.";
        }
        else if (VersionHelper.IsTesting)
        {
            severity = PluginStateSeverity.Warning;
            message = "This is a testing version. Some things might not work yet.";
        }

        if (message == null)
            return null;

        return (message, severity switch
        {
            PluginStateSeverity.Error => NeuroStyle.Wrong,
            PluginStateSeverity.Warning => NeuroStyle.Peach,
            _ => NeuroStyle.Bright,
        });
    }

    private enum PluginStateSeverity
    {
        Normal,
        Warning,
        Error
    }
}
