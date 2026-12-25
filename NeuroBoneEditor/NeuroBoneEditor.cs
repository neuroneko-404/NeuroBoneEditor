using NeuroBoneEditor.Api;
using NeuroBoneEditor.Armatures.Data;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Profiles;
using Dalamud.Plugin;
using ECommonsLite;
using Penumbra.GameData.Actors;

namespace NeuroBoneEditor;

/// <summary>The start of the plugin.</summary>
public sealed class NeuroBoneEditor : IDalamudPlugin
{
    private readonly ServiceManager _services;
    private readonly WarmUp? _warmUp;

    public static readonly MainLogger Logger = new("NeuroBoneEditor"); //for loggin in static classes/methods
    public static MessageService Messager { get; private set; } = null!;

    /// <summary>The start. Old data is moved and copied first, before anything reads templates or profiles.</summary>
    public NeuroBoneEditor(IDalamudPluginInterface pluginInterface)
    {
        try
        {
            ECommonsLiteMain.Init(pluginInterface, this);
            InteropAlloc.Init();

            MoveOldData(pluginInterface);
            ImportFromCustomizePlus(pluginInterface); //before anything loads profiles or templates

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
            _services.GetService<Features.GroundedFeet>();

            VersionHelper.IsDev = pluginInterface.IsDev;
            // Drawing on the graphics card is still only in the dev build.
            GpuRasterizer.Failed = e => Logger.Error($"Drawing on the graphics card stopped, the processor draws again: {e}");
            GpuRasterizer.Wanted = VersionHelper.IsDev && _services.GetService<PluginConfiguration>().EditorConfiguration.DrawOnCard;
            Logger.Information($"Neuro Bone Editor {VersionHelper.Version} ({ThisAssembly.Git.Commit}+{ThisAssembly.Git.Sha}) [FantasiaPlus] started");

            _warmUp = new WarmUp((count, ms) => Logger.Debug($"Made {count} methods ready in {ms:F0} ms."),
                typeof(NeuroBoneEditor).Assembly, typeof(global::ImSharp.Rectangle).Assembly, typeof(Luna.ServiceManager).Assembly);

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

    /// <summary>Copies templates and profiles from Customize+, the first time or when that was asked for. Nothing changes there.</summary>
    private static void ImportFromCustomizePlus(IDalamudPluginInterface pluginInterface)
    {
        var directory = pluginInterface.ConfigDirectory.FullName;
        try
        {
            var (freshTemplates, freshProfiles, freshProblems) = CustomizePlusImport.RunAgain(directory);
            if (freshTemplates > 0 || freshProfiles > 0)
                Logger.Information($"Copied {freshProfiles} profiles and {freshTemplates} templates from Customize+ again.");
            foreach (var problem in freshProblems)
                Logger.Warning($"Could not copy from Customize+ again: {problem}");
        }
        catch (Exception ex)
        {
            Logger.Error($"Could not copy profiles and templates from Customize+ again: {ex}");
        }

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

        // Last, so what was just copied counts as the same.
        try
        {
            var customizePlusOn = pluginInterface.InstalledPlugins.Any(p => p.IsLoaded && SyncHelperService.IsRealCustomizePlus(p));
            var before = CustomizePlusImport.LoadSync(directory);
            var problems = CustomizePlusImport.RunSync(directory, customizePlusOn);
            if (before.Undo)
                Logger.Information("Undid the last time templates and profiles were made the same as in Customize+.");
            else if (before.On)
            {
                var now = CustomizePlusImport.LoadSync(directory);
                Logger.Information($"Same as Customize+: {now.FromCustomizePlus} came from Customize+, {now.ToCustomizePlus} went to it, {now.Waiting} wait.");
            }

            foreach (var problem in problems)
                Logger.Warning($"Same as Customize+: {problem}");
        }
        catch (Exception ex)
        {
            Logger.Error($"Could not make the templates and profiles the same as in Customize+: {ex}");
        }
    }

    public void Dispose()
    {
        _warmUp?.Dispose();
        _services?.Dispose();
        GpuRasterizer.Wanted = false; // So a picture still being drawn does not open the card again.
        GpuRasterizer.Stop();

        ECommonsLiteMain.Dispose();
    }
}