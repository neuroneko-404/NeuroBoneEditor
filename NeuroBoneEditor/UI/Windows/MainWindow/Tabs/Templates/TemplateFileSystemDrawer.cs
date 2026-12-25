using NeuroBoneEditor.Anamnesis;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.Profiles.Events;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.Templates.Events;
using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates.Controls;
using Dalamud.Interface.ImGuiFileDialog;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The list of templates with its buttons.</summary>
public sealed class TemplateFileSystemDrawer : FileSystemDrawer<TemplateFileSystemCache.TemplateData>, IDisposable
{
    internal readonly TemplateChanged TemplateChanged;
    internal readonly ProfileChanged ProfileChanged;
    internal readonly TemplateManager TemplateManager;
    internal readonly PluginConfiguration Configuration;
    internal readonly ColorsService ColorsService;
    internal readonly ProfileManager ProfileManager;

    private readonly FileDialogManager fileDialogManager = new();

    public TemplateFileSystemDrawer(MessageService messager,
        TemplateFileSystem fileSystem,
        TemplateChanged templateChanged,
        ProfileChanged profileChanged,
        TemplateManager templateManager,
        TemplateEditorManager editorManager,
        PopupSystem popupSystem,
        PoseFileBoneLoader poseFileBoneLoader,
        PluginConfiguration configuration,
        ColorsService colorsService,
        ProfileManager profileManager,
        Armatures.Services.ArmatureManager armatureManager,
        Dalamud.Plugin.Services.IObjectTable objects,
        FilenameService files)
        : base(messager, fileSystem, new TemplateFilter(configuration, profileManager))
    {
        TemplateChanged = templateChanged;
        ProfileChanged = profileChanged;
        TemplateManager = templateManager;
        Configuration = configuration;
        ColorsService = colorsService;
        ProfileManager = profileManager;

        Footer.Buttons.AddButton(new NewTemplateButton(templateManager, editorManager, popupSystem), 1000);
        Footer.Buttons.AddButton(new AnamnesisImportButton(templateManager, editorManager, popupSystem, messager, poseFileBoneLoader, fileDialogManager, armatureManager, objects), 800);
        Footer.Buttons.AddButton(new ImportTemplateButton(templateManager, editorManager, popupSystem), 800);
        Footer.Buttons.AddButton(new CopyFromCustomizePlusButton(files), 750);
        Footer.Buttons.AddButton(new DuplicateTemplateButton(fileSystem, templateManager, editorManager, popupSystem), 700);
        Footer.Buttons.AddButton(new DeleteTemplateButton(fileSystem, templateManager, editorManager, popupSystem, configuration), -100);

        DataContext.AddButton(new RenameTemplateInput(this), -1001);
        DataContext.AddButton(new MoveTemplateInput(this), -1000);

        SortMode = configuration.SortMode;
    }

    public void Dispose()
    {

    }

    public override void Draw()
    {
        base.Draw();

        fileDialogManager.Draw();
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

    protected override FileSystemCache<TemplateFileSystemCache.TemplateData> CreateCache()
        => new TemplateFileSystemCache(this);
}
