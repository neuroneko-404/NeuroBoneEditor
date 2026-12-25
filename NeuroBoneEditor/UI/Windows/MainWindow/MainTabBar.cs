using NeuroBoneEditor.UI.Windows.MainWindow.Tabs;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Debug;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Profiles;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

namespace NeuroBoneEditor.UI.Windows.MainWindow;

/// <summary>All pages of the window.</summary>
public sealed class MainTabBar : TabBar<MainTabType>
{
    public readonly SettingsTab Settings;

    public MainTabBar(LunaLogger log, SettingsTab settings, TemplatesTab templates, ProfilesTab profiles, NeuroLinkTab neuroLink, SculptTab sculpt,
        IPCTestTab ipcTest, StateMonitoringTab stateMonitoring)
        : base("MainTabBar", log, templates, profiles, sculpt, neuroLink, ipcTest, stateMonitoring, settings)
    {
        Settings = settings;
    }
}