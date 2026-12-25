using NeuroBoneEditor.Api;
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
        /// <summary>Customize+ itself is on, and the user did not choose to use it for this.</summary>
        RealCustomizePlus,
        /// <summary>Customize+ takes the place of the helper, and it is on.</summary>
        WithCustomizePlus,
        CustomizePlusOff,
        CustomizePlusMissing,
    }

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commands;
    private readonly IFramework _framework;
    private readonly PluginConfiguration _configuration;
    private readonly Logger _logger;
    private readonly IClientState _clientState;
    private readonly NeuroBoneEditorIpc _ipc;
    private readonly long _gameStart = GameStart();

    /// <summary>Lightless is on and the helper is not there. Once every start of the game, after logging in.</summary>
    public event Action? SetupNeeded;

    private DateTime _next = DateTime.UtcNow + Pause;
    private bool _triedOn;
    private bool _triedOff;
    private bool _triedFiles;
    private bool _wasShared;
    private bool _onceMore;
    private DateTime? _lookAt;
    private string _customizePlusName = "Customize+";

    public HelperState State { get; private set; } = HelperState.Missing;

    /// <summary>Whether Lightless is on. Without it nobody needs the helper.</summary>
    public bool LightlessOn { get; private set; }

    /// <summary>Nothing left to do for the user.</summary>
    public bool Done
        => State is HelperState.On or HelperState.WithCustomizePlus;

    /// <summary>Whether the real Customize+ is installed.</summary>
    public bool CustomizePlusThere { get; private set; }

    /// <summary>How many profiles are on in Customize+ itself. Only looked up while it is used for Lightless.</summary>
    public int ProfilesOnThere { get; private set; }

    /// <summary>The button to turn those off was used and some are still on.</summary>
    public bool SomeStayedOn { get; private set; }

    /// <summary>The file to add to the Dev Plugin Locations of Dalamud, or null when it could not be put there.</summary>
    public string? HelperFile { get; private set; }

    /// <summary>Starts looking which of the plugins are there. See OnUpdate.</summary>
    public SyncHelperService(IDalamudPluginInterface pluginInterface, ICommandManager commands, IFramework framework,
        PluginConfiguration configuration, Logger logger, IClientState clientState, NeuroBoneEditorIpc ipc)
    {
        _pluginInterface = pluginInterface;
        _commands = commands;
        _framework = framework;
        _configuration = configuration;
        _logger = logger;
        _clientState = clientState;
        _ipc = ipc;
        _framework.Update += OnUpdate;
        _pluginInterface.ActivePluginsChanged += OnPluginsChanged;
    }

    public void Dispose()
    {
        _pluginInterface.ActivePluginsChanged -= OnPluginsChanged;
        _framework.Update -= OnUpdate;
    }

    /// <summary>Customize+ from the plugin list. The helper has the same internal name.</summary>
    public static bool IsRealCustomizePlus(IExposedPlugin plugin)
        => string.Equals(plugin.InternalName, WantedName, StringComparison.OrdinalIgnoreCase) && plugin.Name != HelperName;

    // Can come from another thread, so it only makes the next look come sooner.
    private void OnPluginsChanged(IActivePluginsChangedEventArgs _)
        => _next = DateTime.UtcNow;

    public void SetEnabled(bool enabled)
    {
        _configuration.IntegrationSettings.LightlessHelperEnabled = enabled;
        _configuration.Save();
        _triedOn = false;
        _triedOff = false;
        _next = DateTime.UtcNow;
    }

    /// <summary>Whether Customize+ takes the place of the helper.</summary>
    public void UseCustomizePlus(bool use)
    {
        _configuration.IntegrationSettings.LightlessWithCustomizePlus = use;
        SetEnabled(true);
    }

    public void TurnOnCustomizePlus()
        => Run("/xlenableplugin", _customizePlusName);

    /// <summary>
    /// Only after a click. Customize+ can not be asked directly while this plugin gives its answers, so this uses its chat command.
    /// </summary>
    public void TurnOffProfilesThere()
    {
        var (_, characters) = CustomizePlusImport.ProfilesOn(_pluginInterface.ConfigDirectory.FullName);
        foreach (var character in characters)
            _commands.ProcessCommand($"/customize profile disable {character}");
        _logger.Information($"Asked Customize+ to turn off the profiles of {characters.Count} characters.");
        // It saves a moment later.
        _lookAt = DateTime.UtcNow + Pause;
        SomeStayedOn = false;
    }

    /// <summary>Counts the profiles that are on in Customize+ too, as those would count twice.</summary>
    public void LookAtProfilesThere()
    {
        try
        {
            ProfilesOnThere = CustomizePlusImport.ProfilesOn(_pluginInterface.ConfigDirectory.FullName).On;
        }
        catch (Exception ex)
        {
            _logger.Warning($"Could not look at the profiles of Customize+: {ex.Message}");
        }

        SomeStayedOn &= ProfilesOnThere > 0;
    }

    /// <summary>In the settings folder, which stays the same after updates.</summary>
    private string HelperFolder
        => Path.Combine(_pluginInterface.ConfigDirectory.FullName, "sync helper");

    /// <summary>Looks now and then which plugins are on (Lightless, Customize+, the helper), and works out what there is still to do.</summary>
    private void OnUpdate(IFramework _)
    {
        if (DateTime.UtcNow < _next)
            return;

        _next = DateTime.UtcNow + Pause;
        var helperThere = false;
        var helperOn = false;
        var realOn = false;
        var realThere = false;
        var lightlessOn = false;
        foreach (var plugin in _pluginInterface.InstalledPlugins)
        {
            lightlessOn |= plugin.InternalName == "LightlessSync" && plugin.IsLoaded;
            if (!string.Equals(plugin.InternalName, WantedName, StringComparison.OrdinalIgnoreCase))
                continue;

            if (IsRealCustomizePlus(plugin))
            {
                realThere = true;
                realOn |= plugin.IsLoaded;
                _customizePlusName = plugin.Name;
            }
            else
            {
                helperThere = true;
                helperOn |= plugin.IsLoaded;
            }
        }

        var useReal = _configuration.IntegrationSettings is { LightlessHelperEnabled: true, LightlessWithCustomizePlus: true };
        CustomizePlusThere = realThere;
        KeepAnswering(useReal && realOn);
        State = useReal ? realOn ? HelperState.WithCustomizePlus : realThere ? HelperState.CustomizePlusOff : HelperState.CustomizePlusMissing
            : realOn ? HelperState.RealCustomizePlus
            : !helperThere ? HelperState.Missing
            : helperOn ? HelperState.On : HelperState.Off;
        LightlessOn = lightlessOn;
        // Also when it is there already: then it only gets the newest version, used from the next start of the game.
        if (!_triedFiles && (State == HelperState.Missing ? lightlessOn : File.Exists(Path.Combine(HelperFolder, "CustomizePlus.dll"))))
            PrepareFiles();
        AskOnce();

        // Only once each, so it never works against someone who switches the helper in the plugin list.
        var wanted = _configuration.IntegrationSettings.LightlessHelperEnabled && !realOn && !useReal;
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

    /// <param name="shared">Customize+ is on, and it is only there so Lightless works.</param>
    private void KeepAnswering(bool shared)
    {
        var who = _ipc.WhoAnswers();
        // Nobody: Customize+ was turned off, and that took the answers of this plugin away too.
        var needed = who == NeuroBoneEditorIpc.Answering.Nobody || shared && who == NeuroBoneEditorIpc.Answering.CustomizePlus;
        // Once more a moment later: Customize+ can have been busy turning on or off.
        if (needed || _onceMore && who == NeuroBoneEditorIpc.Answering.Us)
        {
            _ipc.AnswerAgain();
            if (needed)
                _logger.Information($"Neuro Bone Editor answers other plugins again (before: {who}).");
        }

        _onceMore = needed;

        var now = DateTime.UtcNow;
        if (shared && !_wasShared)
            LookAtProfilesThere();
        else if (_lookAt is { } at && now >= at)
        {
            _lookAt = null;
            SomeStayedOn = true;
            LookAtProfilesThere();
        }

        _wasShared = shared;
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

    /// <summary>Shows the steps, once every start of the game and only if something has to be done.</summary>
    private void AskOnce()
    {
        var settings = _configuration.IntegrationSettings;
        var toDo = State is HelperState.CustomizePlusOff or HelperState.CustomizePlusMissing || State == HelperState.Missing && HelperFile != null;
        if (!toDo || !LightlessOn || !settings.LightlessHelperEnabled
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

    private void Run(string command, string name = HelperName)
    {
        var worked = _commands.ProcessCommand($"{command} \"{name}\"");
        _logger.Information($"{name}: {command} {(worked ? "sent" : "was not accepted")}.");
    }
}
