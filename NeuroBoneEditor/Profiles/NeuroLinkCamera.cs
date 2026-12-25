using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Newtonsoft.Json.Linq;

namespace NeuroBoneEditor.Profiles;

/// <summary>Camera presets of Cammy for NeuroLink. Cammy has no calls for other plugins, so its presets are read from its file and picked with its chat command.</summary>
public sealed class NeuroLinkCamera : IDisposable
{
    // Cammy before this version forgets the preset at every loading screen.
    private static readonly Version KeepsPreset = new(2, 1, 1, 2);

    private readonly IDalamudPluginInterface _pi;
    private readonly ICommandManager _commands;
    private readonly ICondition _condition;
    private readonly IClientState _clientState;
    private readonly IObjectTable _objects;
    private readonly IFramework _framework;
    private readonly Logger _logger;

    // The preset that was picked from here, until logout.
    private string _picked = string.Empty;
    private bool _wasLoading;

    public List<(Guid Id, string Name)> Presets { get; } = new();
    public string Note { get; private set; } = string.Empty;

    /// <summary>Only listens to the game. The preset is picked by Apply.</summary>
    public NeuroLinkCamera(IDalamudPluginInterface pi, ICommandManager commands, ICondition condition, IClientState clientState, IObjectTable objects,
        IFramework framework, Logger logger)
    {
        _pi = pi;
        _commands = commands;
        _condition = condition;
        _clientState = clientState;
        _objects = objects;
        _framework = framework;
        _logger = logger;

        _clientState.Logout += OnLogout;
        _framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        _clientState.Logout -= OnLogout;
        _framework.Update -= OnUpdate;
    }

    private IExposedPlugin? Cammy
        => _pi.InstalledPlugins.FirstOrDefault(p => p.InternalName == "Cammy" && p.IsLoaded);

    /// <summary>Presets have no ID in Cammy, so one is made from the name.</summary>
    public static Guid IdOf(string name)
        => NeuroLinkPlugins.TitleId(name);

    /// <summary>Reads which presets Cammy has.</summary>
    public void Refresh()
    {
        Presets.Clear();
        Note = string.Empty;
        if (Cammy == null)
        {
            Note = NeuroLinkPlugins.NotLoaded;
            return;
        }

        try
        {
            var file = Path.Combine(Path.GetDirectoryName(_pi.ConfigFile.FullName)!, "Cammy.json");
            if (File.Exists(file))
            {
                // Only read, also while Cammy is saving it.
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var text = new StreamReader(stream);
                Presets.AddRange(Names(text.ReadToEnd()).Select(n => (IdOf(n), n)));
            }

            if (Presets.Count == 0)
                Note = "no presets made yet";
        }
        catch (Exception ex)
        {
            Presets.Clear();
            Note = "could not read the presets";
            _logger.Debug($"NeuroLink could not read the presets of Cammy: {ex.Message}");
        }
    }

    /// <summary>The preset names in the order of Cammy. Cammy looks them up by name, so of two with the same name only the first can be picked.</summary>
    internal static List<string> Names(string json)
    {
        // The presets are a plain list, or wrapped with the type next to it.
        var presets = JObject.Parse(json)["Presets"];
        return ((presets as JObject)?["$values"] as JArray ?? presets as JArray ?? [])
            .OfType<JObject>().Select(p => p.Value<string>("Name") ?? string.Empty)
            .Where(n => n.Length > 0 && n == n.Trim()).Distinct().ToList();
    }

    /// <summary>Lets Cammy use a preset. Returns what went wrong, or an empty text.</summary>
    public string Apply(string name)
    {
        if (Cammy == null)
            return NeuroLinkPlugins.NotLoaded;

        Refresh();
        if (Presets.All(p => p.Name != name))
            return $"could not find the preset \"{name}\"";
        if (!Send(name))
            return "failed";

        _picked = name;
        return "preset set";
    }

    private bool Send(string name)
        => _commands.ProcessCommand($"/cammy preset {name}");

    // Another character can have another camera.
    private void OnLogout(int type, int code)
        => (_picked, _wasLoading) = (string.Empty, false);

    /// <summary>Picks the preset again after a loading screen, as the camera is a new one then.</summary>
    private void OnUpdate(IFramework framework)
    {
        if (_picked.Length == 0)
            return;

        if (_condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51])
        {
            _wasLoading = true;
            return;
        }

        if (!_wasLoading || _objects.LocalPlayer == null)
            return;

        _wasLoading = false;
        try
        {
            if (Cammy is not { } cammy || cammy.Version >= KeepsPreset)
                return;

            Send(_picked);
            _logger.Debug($"NeuroLink put the camera preset {_picked} back after the loading screen.");
        }
        catch (Exception ex)
        {
            _logger.Error($"NeuroLink could not put the camera preset back: {ex}");
        }
    }
}
