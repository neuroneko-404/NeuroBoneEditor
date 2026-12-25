using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.UI.Windows.Controls;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Profiles;

/// <summary>The page Profiles: the list on the left, the selected one on the right.</summary>
public class ProfilesTab : NeuroListLayout, ITab<MainTabType>
{
    private readonly PluginConfiguration _configuration;

    public ProfilesTab(
        ProfileFileSystemDrawer drawer,
        ProfilePanel panel,
        PluginConfiguration configuration)
    {
        _configuration = configuration;

        LeftHeader = new FilterHeader<ProfileFileSystemCache.ProfileData>(drawer.Header.Filter, new StringU8("Search profiles..."u8));
        LeftFooter = new NeuroFooter(drawer.Footer);
        LeftPanel = drawer;

        RightHeader = EmptyHeaderFooter.Instance;
        RightFooter = EmptyHeaderFooter.Instance;
        RightPanel = panel;
    }

    public override ReadOnlySpan<byte> Label
        => "NeuroProfiles"u8;

    public MainTabType Identifier
        => MainTabType.Profiles;

    protected override float MinimumWidth
        => LeftFooter.MinimumWidth;

    protected override float MaximumWidth
        => Im.Window.Width - 500 * Im.Style.GlobalScale;

    protected override void SetWidth(float width, ScalingMode mode)
        => _configuration.LunaUiConfiguration.ProfilesTabScale = new TwoPanelWidth(width, mode);

    public void DrawContent()
        => Draw(_configuration.LunaUiConfiguration.ProfilesTabScale);
}
