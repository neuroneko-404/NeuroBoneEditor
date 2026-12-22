using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace NeuroSyncHelper;

/// <summary>
/// Almost empty on purpose. Lightless looks for a loaded plugin with the internal name "CustomizePlus" before it asks for
/// body shapes. Neuro Bone Editor answers those questions; this only makes Lightless ask them.
/// </summary>
public sealed class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commands;

    public Plugin(IDalamudPluginInterface pluginInterface, ICommandManager commands)
    {
        _pluginInterface = pluginInterface;
        _commands = commands;
        _pluginInterface.UiBuilder.OpenMainUi += OpenEditor;
        _pluginInterface.UiBuilder.OpenConfigUi += OpenEditor;
    }

    public void Dispose()
    {
        _pluginInterface.UiBuilder.OpenMainUi -= OpenEditor;
        _pluginInterface.UiBuilder.OpenConfigUi -= OpenEditor;
    }

    /// <summary>There is nothing to see or set here, so the buttons in the plugin list go to Neuro Bone Editor. Does nothing while that is off.</summary>
    private void OpenEditor()
        => _commands.ProcessCommand("/neuro");
}
