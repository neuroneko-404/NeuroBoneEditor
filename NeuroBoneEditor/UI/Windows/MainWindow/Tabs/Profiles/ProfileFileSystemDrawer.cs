using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.Profiles.Events;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Profiles.Controls;
using Dalamud.Plugin.Services;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Profiles;

/// <summary>The list of profiles with its buttons.</summary>
public sealed class ProfileFileSystemDrawer : FileSystemDrawer<ProfileFileSystemCache.ProfileData>, IDisposable
{
    internal readonly ProfileChanged ProfileChanged;
    internal readonly ProfileManager ProfileManager;
    internal readonly PluginConfiguration Configuration;
    internal readonly IClientState ClientState;
    internal readonly ColorsService ColorsService;
    internal readonly TemplateEditorManager TemplateEditorManager;

    public ProfileFileSystemDrawer(MessageService messager,
        ProfileFileSystem fileSystem,
        ProfileChanged profileChanged,
        ProfileManager profileManager,
        PluginConfiguration configuration,
        IClientState clientState,
        ColorsService colorsService,
        NeuroPresetStore neuroPresets,
        TemplateEditorManager templateEditorManager,
        FilenameService files)
        : base(messager, fileSystem, new ProfileFilter(configuration))
    {
        ProfileChanged = profileChanged;
        ProfileManager = profileManager;
        Configuration = configuration;
        ClientState = clientState;
        ColorsService = colorsService;
        TemplateEditorManager = templateEditorManager;

        Footer.Buttons.AddButton(new NewProfileButton(profileManager), 1000);
        Footer.Buttons.AddButton(new CopyFromCustomizePlusButton(files), 750);
        Footer.Buttons.AddButton(new DuplicateProfileButton(fileSystem, profileManager), 700);
        Footer.Buttons.AddButton(new DeleteProfileButton(fileSystem, profileManager, configuration), -100);

        DataContext.AddButton(new AddToNeuroPresetMenu(neuroPresets, profileManager), 500);
        DataContext.AddButton(new RenameProfileInput(this), -1001);
        DataContext.AddButton(new MoveProfileInput(this), -1000);

        SortMode = configuration.SortMode;
    }

    public void Dispose()
    {

    }

    public override Vector4 ExpandedFolderColor
        => ColorId.FolderExpanded.Value().ToVector();

    public override Vector4 CollapsedFolderColor
        => ColorId.FolderCollapsed.Value().ToVector();

    public override Rgba32 FolderLineColor
        => ColorId.FolderLine.Value().ToVector();

    public override IEnumerable<ISortMode> ValidSortModes
        => ISortMode.Valid.Values;

    public override ReadOnlySpan<byte> Id
        => "Templates"u8;

    protected override FileSystemCache<ProfileFileSystemCache.ProfileData> CreateCache()
        => new ProfileFileSystemCache(this);
}
