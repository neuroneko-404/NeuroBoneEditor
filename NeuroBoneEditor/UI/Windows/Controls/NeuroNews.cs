using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.UI.Windows.MainWindow;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

namespace NeuroBoneEditor.UI.Windows.Controls;

/// <summary>
/// New functions. As long as one is in this list, it has a colored NEW behind its name. The menu has a dot on the page it is on, until that was opened once.
/// Take it out of the list together with its own entry in <see cref="NeuroChangeLog"/>, at the next big version.
/// </summary>
public static class NeuroNews
{
    public const string FeetOnGround = "feet_on_ground";

    public const string LookClothes = "look_clothes";

    /// <summary>Only in the dev build, so nobody else gets a dot for it.</summary>
    public const string LookInColor = "look_in_color";

    /// <summary>Only in the dev build, so nobody else gets a dot for it.</summary>
    public const string LookPose = "look_pose";

    private static readonly (string Id, MainTabType Page, SettingsPage Part)[] All =
    [
        (FeetOnGround, MainTabType.Settings, SettingsPage.General),
        (LookClothes, MainTabType.Settings, SettingsPage.Preview),
        (LookInColor, MainTabType.Settings, SettingsPage.Preview),
        (LookPose, MainTabType.Settings, SettingsPage.Preview),
    ];

    public static bool IsNew(string id)
        => All.Any(n => n.Id == id);

    /// <summary>Whether there is something new on this page that was not on the screen yet.</summary>
    /// <param name="part">Which part of the settings, or null for all of them.</param>
    public static bool HasDot(PluginConfiguration configuration, MainTabType page, SettingsPage? part = null)
        => All.Any(n => n.Page == page && (n.Id is not (LookPose or LookInColor) || VersionHelper.IsDev) && (part == null || n.Part == part) && !configuration.UISettings.SeenNews.Contains(n.Id));

    /// <summary>It is on the screen now, so its dot goes away for good.</summary>
    public static void Seen(PluginConfiguration configuration, string id)
    {
        if (IsNew(id) && configuration.UISettings.SeenNews.Add(id))
            configuration.Save();
    }
}
