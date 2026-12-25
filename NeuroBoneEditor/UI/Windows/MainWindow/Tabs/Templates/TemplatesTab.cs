using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.Templates;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The page Templates: the list on the left, the selected one on the right.</summary>
public class TemplatesTab : NeuroListLayout, ITab<MainTabType>
{
    private readonly PluginConfiguration _configuration;
    private readonly TemplateEditorManager _templateEditorManager;

    public TemplatesTab(
        TemplateFileSystemDrawer drawer,
        TemplatePanel panel,
        PluginConfiguration configuration,
        TemplateEditorManager templateEditorManager)
    {
        _configuration = configuration;
        _templateEditorManager = templateEditorManager;

        LeftHeader = new FilterHeader<TemplateFileSystemCache.TemplateData>(drawer.Header.Filter, new StringU8("Search templates..."u8));
        LeftFooter = new NeuroFooter(drawer.Footer);
        LeftPanel = drawer;

        RightHeader = EmptyHeaderFooter.Instance;
        RightFooter = EmptyHeaderFooter.Instance;
        RightPanel = panel;
    }

    public override ReadOnlySpan<byte> Label
        => "NeuroTemplates"u8;

    public MainTabType Identifier
        => MainTabType.Templates;

    protected override void DrawLeftGroup(in TwoPanelWidth width)
    {
        using (var disabled = Im.Disabled(_templateEditorManager.IsEditorActive))
            base.DrawLeftGroup(width);
    }

    protected override float MinimumWidth
        => LeftFooter.MinimumWidth;

    protected override float MaximumWidth
        => Im.Window.Width - 500 * Im.Style.GlobalScale;

    protected override void SetWidth(float width, ScalingMode mode)
        => _configuration.LunaUiConfiguration.TemplatesTabScale = new TwoPanelWidth(width, mode);

    public void DrawContent()
    {
        // Another template can not be picked while editing, so the list makes room for the body.
        if (_templateEditorManager.IsEditorActive)
        {
            using var id = Im.Id.Push(Label);
            DrawRightGroup();
            return;
        }

        Draw(_configuration.LunaUiConfiguration.TemplatesTabScale);
    }
}
