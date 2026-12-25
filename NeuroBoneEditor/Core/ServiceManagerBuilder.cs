using NeuroBoneEditor.Anamnesis;
using NeuroBoneEditor.Api;
using NeuroBoneEditor.Armatures.Events;
using NeuroBoneEditor.Armatures.Services;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Configuration.Services;
using NeuroBoneEditor.Core.Events;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.Game.Events;
using NeuroBoneEditor.Game.Services;
using NeuroBoneEditor.Game.Services.GPose;
using NeuroBoneEditor.Game.Services.GPose.ExternalTools;
using NeuroBoneEditor.GameData.Services;
using NeuroBoneEditor.Interop.Ipc;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.Profiles.Events;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.Templates.Events;
using NeuroBoneEditor.UI.Windows;
using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.UI.Windows.MainWindow;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Debug;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Profiles;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;
using Dalamud.Plugin;
using Microsoft.Extensions.DependencyInjection;
using Penumbra.GameData.Actors;
using Penumbra.GameData.Interop;
using Penumbra.GameData.Structs;

namespace NeuroBoneEditor.Core;

/// <summary>Makes every service and page, once. Something new has to be added here.</summary>
public static class ServiceManagerBuilder
{
    public static ServiceManager CreateProvider(IDalamudPluginInterface pi, Logger logger)
    {
        var services = new ServiceManager(logger, "Neuro Bone Editor")
            .AddExistingService(logger)
            .AddCore()
            .AddEvents()
            .AddGPoseServices()
            .AddArmatureServices()
            .AddUI()
            .AddGameDataServices()
            .AddTemplateServices()
            .AddProfileServices()
            .AddGameServices()
            .AddInterop()
            .AddConfigServices()
            .AddDataLoaders()
            .AddApi();

        services.AddDalamudServices(pi);

        services.AddIServices(typeof(EquipItem).Assembly);
        services.AddIServices(typeof(NeuroBoneEditor).Assembly);
        services.AddIServices(typeof(CutsceneService).Assembly);
        services.AddIServices(typeof(MessageService).Assembly);

        services.BuildProvider();

        return services;
    }

    private static ServiceManager AddGPoseServices(this ServiceManager services)
    {
        services
            .AddSingleton<PosingModeDetectService>()
            .AddSingleton<GPoseService>()
            .AddSingleton<GPoseStateChanged>();
        return services;
    }

    private static ServiceManager AddArmatureServices(this ServiceManager services)
    {
        services
            .AddSingleton<ArmatureManager>();
        return services;
    }

    private static ServiceManager AddUI(this ServiceManager services)
    {
        services
            .AddSingleton<TemplateCombo>()
            .AddSingleton<PluginStateBlock>()
            .AddSingleton<ActorAssignmentUi>()
            .AddSingleton<SettingsTab>()
            // template
            .AddSingleton<TemplatesTab>()
            // .AddSingleton<TemplateFileSystemSelector>()
            .AddSingleton<TemplatePanel>()
            .AddSingleton<BoneEditorPanel>()
            // /template
            // profile
            .AddSingleton<ProfilesTab>()
            .AddSingleton<NeuroPresetStore>()
            .AddSingleton<NeuroLinkPlugins>()
            .AddSingleton<NeuroLinkCamera>()
            .AddSingleton<NeuroLinkIdle>()
            .AddSingleton<LookModels>()
            .AddSingleton<BodyColors>()
            .AddSingleton<NeuroLinkApplier>()
            .AddSingleton<NeuroLinkLogin>()
            .AddSingleton<GroundedFeet>()
            .AddSingleton<NeuroLinkTab>()
            .AddSingleton<SculptPresetStore>()
            .AddSingleton<SculptLive>()
            .AddSingleton<SculptTab>()
            //.AddSingleton<ProfileFileSystemSelector>()
            .AddSingleton<ProfilePanel>()
            // /profile
            // messages
            .AddSingleton<MessageService>()
            .AddSingleton<MessagesTab>()
            // /messages
            //
            .AddSingleton<IPCTestTab>()
            .AddSingleton<StateMonitoringTab>()
            //
            .AddSingleton<PopupSystem>()
            .AddSingleton<NeuroChangeLog>()
            .AddSingleton<NeuroWindowSystem>()
            .AddSingleton<SyncHelperWindow>()
            .AddSingleton<MainWindow>();

        return services;
    }

    private static ServiceManager AddEvents(this ServiceManager services)
    {
        services
            .AddSingleton<ProfileChanged>()
            .AddSingleton<TemplateChanged>()
            .AddSingleton<ReloadEvent>()
            .AddSingleton<ArmatureChanged>();

        return services;
    }

    private static ServiceManager AddCore(this ServiceManager services)
    {
        services
            .AddSingleton<HookingService>()
            .AddSingleton<ChatService>()
            .AddSingleton<CommandService>()
            .AddSingleton<SyncHelperService>()
            .AddSingleton<SaveService>()
            .AddSingleton<FilenameService>()
            .AddSingleton<BackupService>()
            .AddSingleton<FrameworkManager>()
            .AddSingleton<SupportLogBuilderService>()
            .AddSingleton<UserNotifierService>();

        return services;
    }

    // might be scuffed, not sure
    private static ServiceManager AddInterop(this ServiceManager services)
    {
        services
            .AddSingleton<PenumbraIpcHandler>()
            .AddSingleton<PcpService>()
            .AddSingleton<IpcHandler>(provider =>
            {
                var subscribers = new List<IIpcSubscriber>
                {
                provider.GetRequiredService<PenumbraIpcHandler>(),
                };

                return new IpcHandler(subscribers);
            });

        return services;
    }

    private static ServiceManager AddDataLoaders(this ServiceManager services)
    {
        services
            .AddSingleton<PoseFileBoneLoader>();

        return services;
    }

    private static ServiceManager AddApi(this ServiceManager services)
    {
        services
            .AddSingleton<NeuroBoneEditorIpc>();

        return services;
    }

    private static ServiceManager AddConfigServices(this ServiceManager services)
    {
        services
            .AddSingleton<PluginConfiguration>()
            .AddSingleton<ConfigurationMigrator>();

        return services;
    }

    private static ServiceManager AddGameServices(this ServiceManager services)
    {
        services
            .AddSingleton<GameObjectService>()
            .AddSingleton<GameStateService>()
            .AddSingleton<EmoteService>();

        return services;
    }

    private static ServiceManager AddProfileServices(this ServiceManager services)
    {
        services
            .AddSingleton<ProfileManager>()
            .AddSingleton<ProfileFileSystem>()
            .AddSingleton<TemplateEditorManager>();

        return services;
    }

    private static ServiceManager AddTemplateServices(this ServiceManager services)
    {
        services
            .AddSingleton<TemplateManager>()
            .AddSingleton<TemplateFileSystem>()
            .AddSingleton<TemplateEditorManager>();

        return services;
    }

    private static ServiceManager AddGameDataServices(this ServiceManager services)
    {
        services
            .AddSingleton<ActorManager>()
            .AddSingleton<CutsceneService>()
            .AddSingleton(p => new CutsceneResolver(idx => p.GetRequiredService<CutsceneService>().GetParentIndex(idx)))
            .AddSingleton<ActorObjectManager>();

        return services;
    }
}