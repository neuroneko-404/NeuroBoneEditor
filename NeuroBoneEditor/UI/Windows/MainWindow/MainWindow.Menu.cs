using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow;

/// <summary>The menu on the left. It looks and works the same as the one of Neuro Stitch.</summary>
public partial class MainWindow
{
    private readonly record struct Entry(string Name, FontAwesomeIcon Icon, Vector4 Color, string Help);

    private static readonly Vector4 Quiet = new(0.74f, 0.72f, 0.81f, 1f);

    private static readonly (MainTabType Page, Entry Entry)[] Pages =
    [
        (MainTabType.Templates, new Entry("NeuroTemplates", FontAwesomeIcon.Bone, NeuroStyle.Selected, "Make and change body shapes.")),
        (MainTabType.Profiles, new Entry("NeuroProfiles", FontAwesomeIcon.Users, NeuroStyle.Choice, "Pick which character wears which templates.")),
        (MainTabType.Sculpt, new Entry("NeuroSculpt", FontAwesomeIcon.PaintBrush, NeuroStyle.Peach, "Shape your skin with brushes.")),
        (MainTabType.NeuroLink, new Entry("NeuroLink", FontAwesomeIcon.Link, NeuroStyle.View, "Put a whole look together, and change into it with one click.")),
        (MainTabType.IPCTest, new Entry("IPC test", FontAwesomeIcon.Bug, Quiet, "Only for finding bugs.")),
        (MainTabType.StateMonitoring, new Entry("State", FontAwesomeIcon.Bug, Quiet, "Only for finding bugs.")),
    ];

    private static readonly Entry SettingsEntry = new("Settings", FontAwesomeIcon.Cog, Quiet, "Settings of Neuro Bone Editor.");

    private static readonly (SettingsPage Page, Entry Entry)[] SettingsPages =
    [
        (SettingsPage.General, new Entry("General", FontAwesomeIcon.SlidersH, NeuroStyle.Choice, "Turn everything on or off, your feet on the ground, and what is new.")),
        (SettingsPage.Window, new Entry("Window", FontAwesomeIcon.WindowMaximize, NeuroStyle.Choice, "When this window opens and hides.")),
        (SettingsPage.Preview, new Entry("Preview", FontAwesomeIcon.Portrait, NeuroStyle.View, "How NeuroLink shows your presets: colors, pose and clothes.")),
        (SettingsPage.Where, new Entry("Where it shows", FontAwesomeIcon.Eye, NeuroStyle.Selected, "In which windows of the game you see your body shape.")),
        (SettingsPage.Editing, new Entry("Editing", FontAwesomeIcon.Edit, NeuroStyle.Clipboard, "Lists, bone editing and deleting.")),
        (SettingsPage.Plugins, new Entry("Other plugins", FontAwesomeIcon.Plug, NeuroStyle.View, "Customize+, Lightless and Penumbra.")),
        (SettingsPage.Advanced, new Entry("Advanced", FontAwesomeIcon.Bolt, NeuroStyle.Peach, "Leave these alone unless you know what they do.")),
    ];

    private static float MenuRow
        => MathF.Round(Im.Style.FrameHeight * 1.5f);

    /// <summary>Wide enough for the longest name, also with a large font.</summary>
    private static float MenuWidth(bool narrow)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (narrow)
            return 40f * scale;

        var widest = 0f;
        foreach (var (_, entry) in Pages)
            widest = MathF.Max(widest, Im.Font.CalculateSize(entry.Name).X);
        foreach (var (_, entry) in SettingsPages)
            widest = MathF.Max(widest, Im.Font.CalculateSize(entry.Name).X + SubIndent);
        return widest + 58f * scale;
    }

    private static float SubIndent
        => 16f * ImGuiHelpers.GlobalScale;

    /// <summary>The menu on the left. A new page needs a line in Pages.</summary>
    private void DrawMenu(bool narrow, bool canChange)
    {
        foreach (var (page, entry) in Pages)
        {
            if (Shows(page) && DrawMenuRow($"page{page}", entry, _page == page, narrow, 0f, NeuroNews.HasDot(_configuration, page)))
                _page = page;
        }

        // At the bottom, away from the pages you work in. Its own pages open below it.
        var open = _page == MainTabType.Settings;
        var rows = (open ? 1 + SettingsPages.Length : 1) + (canChange ? 1 : 0);
        var bottom = Im.Cursor.Y + Im.ContentRegion.Available.Y - rows * MenuRow - (rows - 1) * Im.Style.ItemSpacing.Y;
        DrawNow(narrow, bottom);
        if (bottom > Im.Cursor.Y)
            Im.Cursor.Y = bottom;
        if (DrawMenuRow("settings", SettingsEntry, false, narrow, 0f, NeuroNews.HasDot(_configuration, MainTabType.Settings)))
            _page = MainTabType.Settings;
        if (open)
            DrawSettingsPages(narrow);
        if (canChange)
            DrawMenuSize(narrow);
    }

    /// <summary>The pages of the settings, below their button while they are open.</summary>
    private void DrawSettingsPages(bool narrow)
    {
        var settings = _mainTabBar.Settings;
        var top = Im.Cursor.ScreenPosition;
        foreach (var (page, entry) in SettingsPages)
        {
            if (DrawMenuRow($"settings{page}", entry, settings.Page == page, narrow, narrow ? 0f : SubIndent, NeuroNews.HasDot(_configuration, MainTabType.Settings, page)))
                settings.Page = page;
        }

        if (narrow)
            return;

        // The line that shows which pages belong to the settings.
        var scale = ImGuiHelpers.GlobalScale;
        var x = MathF.Round(top.X + 8f * scale);
        var end = Im.Cursor.ScreenPosition.Y - Im.Style.ItemSpacing.Y;
        Im.Window.DrawList.Shape.Line(new Vector2(x, top.Y), new Vector2(x, end), new Rgba32(255, 255, 255, 40), MathF.Max(1f, scale));
    }

    /// <summary>The last row: only the pictures, or the names too. Not in a narrow window, where the names never fit.</summary>
    private void DrawMenuSize(bool narrow)
    {
        var entry = narrow
            ? new Entry("Show names", FontAwesomeIcon.AngleDoubleRight, Quiet, "Makes this menu wide again.")
            : new Entry("Hide names", FontAwesomeIcon.AngleDoubleLeft, Quiet, "Makes this menu small, so there is more room for the rest.");
        if (!DrawMenuRow("menusize", entry, false, narrow, 0f))
            return;

        _configuration.UISettings.SmallMenu = !narrow;
        _configuration.Save();
    }

    /// <summary>One row of the menu. True if it was clicked.</summary>
    private static bool DrawMenuRow(string id, Entry entry, bool open, bool narrow, float indent, bool dot = false)
    {
        var scale = ImGuiHelpers.GlobalScale;
        Im.Cursor.X += indent;
        var start = Im.Cursor.ScreenPosition;
        var size = new Vector2(MathF.Max(1f, Im.ContentRegion.Available.X), MenuRow);
        var clicked = Im.InvisibleButton($"###{id}", size);
        var hovered = Im.Item.Hovered();
        CtrlHelper.AddHoverText(narrow ? $"{entry.Name}\n{entry.Help}" : entry.Help);

        var dl = Im.Window.DrawList;
        if (open || hovered)
            dl.Shape.RectangleFilled(start, start + size, open ? new Rgba32(0, 0, 0, 90) : NeuroList.Paint(Vector4.One, 0.06f), 6f * scale);
        if (open)
            dl.Shape.RectangleFilled(start + new Vector2(0f, 6f * scale), start + new Vector2(3f * scale, size.Y - 6f * scale), NeuroList.Paint(entry.Color), 2f * scale);
        NeuroList.Icon(entry.Icon, start + new Vector2(narrow ? size.X * 0.5f : 22f * scale, size.Y * 0.5f), entry.Color);
        if (dot)
            dl.Shape.CircleFilled(start + new Vector2((narrow ? size.X * 0.5f : 22f * scale) + 9f * scale, size.Y * 0.5f - 8f * scale), 3.5f * scale, NeuroList.Paint(NeuroStyle.Peach));
        if (!narrow)
            dl.Text(start + new Vector2(42f * scale, MathF.Round((size.Y - Im.Style.TextHeight) * 0.5f)), NeuroList.Paint(open ? NeuroStyle.Bright : Quiet), entry.Name);
        return clicked;
    }

    /// <summary>The name of the settings page. The other pages start with what is open in them.</summary>
    private void DrawTitle()
    {
        var entry = SettingsPages.First(p => p.Page == _mainTabBar.Settings.Page).Entry;
        var scale = ImGuiHelpers.GlobalScale;
        var start = Im.Cursor.ScreenPosition;
        NeuroList.Icon(entry.Icon, start + new Vector2(13f * scale, MenuRow * 0.5f), entry.Color);
        Im.Window.DrawList.Text(start + new Vector2(30f * scale, MathF.Round((MenuRow - Im.Style.TextHeight) * 0.5f)), NeuroList.Paint(NeuroStyle.Bright), entry.Name);
        Im.Dummy(new Vector2(1f, MenuRow));
    }

    /// <summary>What is going on, right above the settings. Here it never moves the page.</summary>
    private void DrawNow(bool narrow, float bottom)
    {
        if (_pluginStateBlock.Now() is not { } now)
            return;

        var scale = ImGuiHelpers.GlobalScale;
        var width = MathF.Max(1f, Im.ContentRegion.Available.X - 12f * scale);
        var height = narrow ? MenuRow : Im.Font.CalculateSize(now.Text, true, width).Y + 12f * scale;
        var top = bottom - height - Im.Style.ItemSpacing.Y;
        if (top < Im.Cursor.Y)
            return;

        Im.Cursor.Y = top;
        var start = Im.Cursor.ScreenPosition;
        Im.Dummy(new Vector2(MathF.Max(1f, Im.ContentRegion.Available.X), height));
        if (narrow)
        {
            CtrlHelper.AddHoverText(now.Text);
            NeuroList.Icon(FontAwesomeIcon.ExclamationTriangle, start + new Vector2(20f * scale, height * 0.5f), now.Color);
            return;
        }

        Im.Window.DrawList.Text(Im.Font.Current, Im.Font.CurrentSize, start + new Vector2(6f * scale), NeuroList.Paint(now.Color), now.Text, width);
    }

    /// <summary>The pages for finding bugs are only there in debug mode.</summary>
    private bool Shows(MainTabType page)
        => Find(page) is { IsVisible: true };

    private ITab<MainTabType>? Find(MainTabType page)
        => _mainTabBar.Tabs.FirstOrDefault(t => t.Identifier == page);
}
