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
    private readonly IClientState _clientState;
    private readonly long _gameStart = GameStart();

    /// <summary>Lightless is on and the helper is not there. Once every start of the game, after logging in.</summary>
    public event Action? SetupNeeded;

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
        PluginConfiguration configuration, Logger logger, IClientState clientState)
    {
        _pluginInterface = pluginInterface;
        _commands = commands;
        _framework = framework;
        _configuration = configuration;
        _logger = logger;
        _clientState = clientState;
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

    /// <summary>In the settings folder, which stays the same after updates.</summary>
    private string HelperFolder
        => Path.Combine(_pluginInterface.ConfigDirectory.FullName, "sync helper");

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
        // Also when it is there already: then it only gets the newest version, used from the next start of the game.
        if (!_triedFiles && (State == HelperState.Missing ? lightlessOn : File.Exists(Path.Combine(HelperFolder, "CustomizePlus.dll"))))
            PrepareFiles();
        AskOnce();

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
            var target = HelperFolder;
            Directory.CreateDirectory(target);
            foreach (var name in new[] { "CustomizePlus.json", "CustomizePlus.dll" })
            {
                var (from, to) = (Path.Combine(source, name), Path.Combine(target, name));
                if (!File.Exists(to) || !File.ReadAllBytes(from).AsSpan().SequenceEqual(File.ReadAllBytes(to)))
                    File.Copy(from, to, true);
            }

            HelperFile = Path.Combine(target, "CustomizePlus.dll");
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not put Neuro Sync Helper in the settings folder: {ex.Message}");
            // An older one that is there already works just as well.
            if (File.Exists(Path.Combine(HelperFolder, "CustomizePlus.dll")))
                HelperFile = Path.Combine(HelperFolder, "CustomizePlus.dll");
        }
    }

    private void AskOnce()
    {
        var settings = _configuration.IntegrationSettings;
        if (State != HelperState.Missing || !LightlessOn || HelperFile == null || !settings.LightlessHelperEnabled
            || !_clientState.IsLoggedIn || settings.LightlessStepsShownIn == _gameStart)
            return;

        // Saved, so an update of this plugin while playing does not show it again.
        settings.LightlessStepsShownIn = _gameStart;
        _configuration.Save();
        SetupNeeded?.Invoke();
    }

    private static long GameStart()
    {
        using var game = System.Diagnostics.Process.GetCurrentProcess();
        return game.StartTime.ToUniversalTime().Ticks;
    }

    private void Run(string command)
    {
        var worked = _commands.ProcessCommand($"{command} \"{HelperName}\"");
        _logger.Information($"Neuro Sync Helper: {command} {(worked ? "sent" : "was not accepted")}.");
    }
}
