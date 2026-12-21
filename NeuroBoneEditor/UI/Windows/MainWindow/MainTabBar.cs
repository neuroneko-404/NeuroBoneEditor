using NeuroBoneEditor.UI.Windows.MainWindow.Tabs;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Debug;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Profiles;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

namespace NeuroBoneEditor.UI.Windows.MainWindow;

public sealed class MainTabBar : TabBar<MainTabType>
{
    public readonly SettingsTab Settings;

    public MainTabBar(LunaLogger log, SettingsTab settings, TemplatesTab templates, ProfilesTab profiles, NeuroLinkTab neuroLink, SculptTab sculpt, RefitterTab refitter, NeuroStitchTab stitch, PoseTab pose,
        IPCTestTab ipcTest, StateMonitoringTab stateMonitoring)
        : base("MainTabBar", log, templates, profiles, pose, sculpt, refitter, stitch, neuroLink, ipcTest, stateMonitoring, settings)
    {
        Settings = settings;
        refitter.GoToSculpt = () => NextTab = MainTabType.Sculpt;
    }
}