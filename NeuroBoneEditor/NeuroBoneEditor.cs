using NeuroBoneEditor.Api;
using NeuroBoneEditor.Armatures.Data;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.Profiles;
using Dalamud.Plugin;
using ECommonsLite;
using Penumbra.GameData.Actors;

namespace NeuroBoneEditor;

public sealed class NeuroBoneEditor : IDalamudPlugin
{
    private readonly ServiceManager _services;

    public static readonly MainLogger Logger = new("NeuroBoneEditor"); //for loggin in static classes/methods
    public static MessageService Messager { get; private set; } = null!;

    public NeuroBoneEditor(IDalamudPluginInterface pluginInterface)
    {
        try
        {
            ECommonsLiteMain.Init(pluginInterface, this);
            InteropAlloc.Init();

            MoveOldData(pluginInterface);
            ImportFromCustomizePlus(pluginInterface.ConfigDirectory.FullName); //before anything loads profiles or templates

            _services = ServiceManagerBuilder.CreateProvider(pluginInterface, Logger);
            Messager = _services.GetService<MessageService>();
            foreach (var _ in _services.GetServicesImplementing<IHookService>())
                ;
            _ = _services.GetService<ImSharpDalamudContext>();
            _services.EnsureRequiredServices();

            _services.GetService<PluginConfiguration>(); //initialize early

            _services.GetService<IpcHandler>().Initialize();
            _services.GetService<PcpService>();
            _services.GetService<ActorManager>(); //needs to be initialized early for config to be read properly

            _services.GetService<UserNotifierService>();
            _services.GetService<NeuroBoneEditorIpc>();
            _services.GetService<NeuroWindowSystem>();
            _services.GetService<CommandService>();
            _services.GetService<SyncHelperService>();
            _services.GetService<NeuroLinkLogin>();

            Logger.Information($"Neuro Bone Editor {VersionHelper.Version} ({ThisAssembly.Git.Commit}+{ThisAssembly.Git.Sha}) [FantasiaPlus] started");

            if (!VersionHelper.IsTrustedBuild(pluginInterface)) //for the love of god don't be an asshole and never delete this.
                Logger.Warning($"Neuro Bone Editor is a fork, not an official build of Customize+. Please do not ask the makers of Customize+ for help with it. Installed from: {VersionHelper.GetInstallationSource(pluginInterface)}. Internal name: ({pluginInterface.Manifest.InternalName})");
        }
        catch (Exception ex)
        {
            Logger.Error($"Error instantiating plugin: {ex}");

            Dispose();
            throw;
        }
    }

    /// <summary>Test versions were called CustomizePlusHB and saved under that name. The old files stay where they are.</summary>
    private static void MoveOldData(IDalamudPluginInterface pluginInterface)
    {
        try
        {
            if (CustomizePlusImport.CopyOldData(pluginInterface.ConfigFile.FullName, pluginInterface.ConfigDirectory.FullName))
                Logger.Information("Copied the settings, profiles and templates of the test version.");
        }
        catch (Exception ex)
        {
            Logger.Error($"Could not copy the data of the test version: {ex}");
        }
    }

    private static void ImportFromCustomizePlus(string directory)
    {
        try
        {
            var (templates, profiles, problems) = CustomizePlusImport.Run(directory);
            if (templates > 0 || profiles > 0)
                Logger.Information($"Copied {profiles} profiles and {templates} templates from Customize+.");
            foreach (var problem in problems)
                Logger.Warning($"Could not copy from Customize+: {problem}");
        }
        catch (Exception ex)
        {
            Logger.Error($"Could not copy profiles and templates from Customize+: {ex}");
        }
    }

    public void Dispose()
    {
        _services?.Dispose();

        ECommonsLiteMain.Dispose();
    }
}