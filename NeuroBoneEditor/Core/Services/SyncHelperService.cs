using NeuroBoneEditor.Configuration.Data;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace NeuroBoneEditor.Core.Services;

/// <summary>
/// Turns Neuro Sync Helper on and off. Lightless only sends and shows body shapes when a plugin with the internal
/// name "CustomizePlus" is on. The helper is an empty plugin with that name; this plugin answers what Lightless asks.
/// </summary>
public sealed class SyncHelperService : IDisposable
{
    public const string HelperName = "Neuro Sync Helper";
    private const string WantedName = "CustomizePlus";
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(5);

    public enum HelperState
    {
        Missing,
        Off,
        On,
        RealCustomizePlus,
    }

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commands;
    private readonly IFramework _framework;
    private readonly PluginConfiguration _configuration;
    private readonly Logger _logger;

    private DateTime _next = DateTime.UtcNow + Pause;
    private bool _triedOn;
    private bool _triedOff;
    private bool _triedFiles;

    public HelperState State { get; private set; } = HelperState.Missing;

    /// <summary>Whether Lightless is on. Without it nobody needs the helper.</summary>
    public bool LightlessOn { get; private set; }

    /// <summary>The file to add to the Dev Plugin Locations of Dalamud, or null when it could not be put there.</summary>
    public string? HelperFile { get; private set; }

    public SyncHelperService(IDalamudPluginInterface pluginInterface, ICommandManager commands, IFramework framework,
        PluginConfiguration configuration, Logger logger)
    {
        _pluginInterface = pluginInterface;
        _commands = commands;
        _framework = framework;
        _configuration = configuration;
        _logger = logger;
        _framework.Update += OnUpdate;
    }

    public void Dispose()
        => _framework.Update -= OnUpdate;

    public void SetEnabled(bool enabled)
    {
        _configuration.IntegrationSettings.LightlessHelperEnabled = enabled;
        _configuration.Save();
        _triedOn = false;
        _triedOff = false;
        _next = DateTime.UtcNow;
    }

    private void OnUpdate(IFramework _)
    {
        if (DateTime.UtcNow < _next)
            return;

        _next = DateTime.UtcNow + Pause;
        var helperThere = false;
        var helperOn = false;
        var realOn = false;
        var lightlessOn = false;
        foreach (var plugin in _pluginInterface.InstalledPlugins)
        {
            lightlessOn |= plugin.InternalName == "LightlessSync" && plugin.IsLoaded;
            if (!string.Equals(plugin.InternalName, WantedName, StringComparison.OrdinalIgnoreCase))
                continue;

            if (plugin.Name == HelperName)
            {
                helperThere = true;
                helperOn |= plugin.IsLoaded;
            }
            else
            {
                realOn |= plugin.IsLoaded;
            }
        }

        State = realOn ? HelperState.RealCustomizePlus
            : !helperThere ? HelperState.Missing
            : helperOn ? HelperState.On : HelperState.Off;
        LightlessOn = lightlessOn;
        if (State == HelperState.Missing && lightlessOn && HelperFile == null && !_triedFiles)
            PrepareFiles();

        // Only once each, so it never works against someone who switches the helper in the plugin list.
        var wanted = _configuration.IntegrationSettings.LightlessHelperEnabled && !realOn;
        if (wanted)
        {
            _triedOff = false;
            if (helperThere && !helperOn && !_triedOn)
            {
                _triedOn = true;
                Run("/xlenableplugin");
            }
        }
        else
        {
            _triedOn = false;
            if (helperOn && !_triedOff)
            {
                _triedOff = true;
                Run("/xldisableplugin");
            }
        }
    }

    /// <summary>
    /// Puts the helper in the settings folder, which stays the same after updates. It does not turn anything on:
    /// the user adds this file in the settings of Dalamud.
    /// </summary>
    private void PrepareFiles()
    {
        _triedFiles = true;
        try
        {
            var source = Path.Combine(_pluginInterface.AssemblyLocation.DirectoryName!, "sync helper");
            var target = Path.Combine(_pluginInterface.ConfigDirectory.FullName, "sync helper");
            Directory.CreateDirectory(target);
            foreach (var name in new[] { "CustomizePlus.json", "CustomizePlus.dll" })
                File.Copy(Path.Combine(source, name), Path.Combine(target, name), true);
            HelperFile = Path.Combine(target, "CustomizePlus.dll");
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not put Neuro Sync Helper in the settings folder: {ex.Message}");
        }
    }

    private void Run(string command)
    {
        var worked = _commands.ProcessCommand($"{command} \"{HelperName}\"");
        _logger.Information($"Neuro Sync Helper: {command} {(worked ? "sent" : "was not accepted")}.");
    }
}
