using NeuroBoneEditor.Armatures.Events;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.Game.Services;
using NeuroBoneEditor.GameData.Services;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.Templates.Events;
using Dalamud.Plugin;
using ECommonsLite.EzIpcManager;
using Penumbra.GameData.Actors;

namespace NeuroBoneEditor.Api;

/// <summary>
/// Customize+ IPC.
/// All of the function/event names start with "CustomizePlus." prefix.
/// For example: CustomizePlus.Profile.GetList.
/// While Customize+ is using EzIPC to make it easier to work with IPC,
/// you are not required to use it to interact with the plugin.
/// </summary>
public partial class NeuroBoneEditorIpc : IDisposable
{
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly Logger _logger;
    private readonly HookingService _hookingService;
    private readonly ProfileManager _profileManager;
    private readonly ActorManager _actorManager;
    private readonly GameObjectService _gameObjectService;
    private readonly CutsceneService _cutsceneService;
    private readonly Features.GroundedFeet _feet;
    private readonly Configuration.Data.PluginConfiguration _configuration;

    private readonly ArmatureChanged _armatureChangedEvent;
    private readonly TemplateChanged _templateChangedEvent;

    /// <summary>
    /// Shows if IPC failed to initialize or any other unrecoverable fatal error occured.
    /// </summary>
    public bool IPCFailed { get; private set; }

    public NeuroBoneEditorIpc(
        IDalamudPluginInterface pluginInterface,
        Logger logger,
        HookingService hookingService,
        ProfileManager profileManager,
        ActorManager actorManager,
        GameObjectService gameObjectService,
        CutsceneService cutsceneService,
        Configuration.Data.PluginConfiguration configuration,
        ArmatureChanged armatureChangedEvent,
        TemplateChanged templateChangedEvent, Features.GroundedFeet feet)
    {
        _pluginInterface = pluginInterface;
        _configuration = configuration;
        _logger = logger;
        _hookingService = hookingService;
        _profileManager = profileManager;
        _actorManager = actorManager;
        _gameObjectService = gameObjectService;
        _cutsceneService = cutsceneService;

        _armatureChangedEvent = armatureChangedEvent;
        _templateChangedEvent = templateChangedEvent;

        EzIPC.Init(this, "CustomizePlus");

        _feet = feet;
        _feet.SharedChanged += OnFeetChanged;
        _armatureChangedEvent.Subscribe(OnArmatureChanged, ArmatureChanged.Priority.NeuroBoneEditorIpc);
        _templateChangedEvent.Subscribe(OnTemplateChanged, TemplateChanged.Priority.NeuroBoneEditorIpc);
    }

    public void Dispose()
    {
        _feet.SharedChanged -= OnFeetChanged;
        _armatureChangedEvent.Unsubscribe(OnArmatureChanged);
        _templateChangedEvent.Unsubscribe(OnTemplateChanged);
    }
}
