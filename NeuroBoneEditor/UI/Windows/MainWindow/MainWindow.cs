using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.Interop.Ipc;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.Templates.Events;
using NeuroBoneEditor.UI.Windows.Controls;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;
using ECommonsLite.Schedulers;
using LunaWindow = Luna.Window;
using WindowSizeConstraints = Dalamud.Interface.Windowing.WindowSizeConstraints;

namespace NeuroBoneEditor.UI.Windows.MainWindow;

/// <summary>The window. This file has the window itself, .Menu the menu on the left.</summary>
public partial class MainWindow : LunaWindow, IDisposable
{
    private static readonly Vector2 MinimumSize = new(700, 675);

    private readonly PluginConfiguration _configuration;
    private readonly PluginStateBlock _pluginStateBlock;

    private readonly TemplateEditorManager _templateEditorManager;
    private readonly HookingService _hookingService;

    private readonly TemplateEditorEvent _templateEditorEvent;

    private readonly MainTabBar _mainTabBar;

    private readonly PenumbraIpcHandler _penumbraIpcHander;
    private readonly Dalamud.Plugin.Services.IFramework _framework;
    private readonly Func<bool>[] _rests;
    private readonly Action[] _opens;
    private int _closed;
    private bool _disposed;

    /// <summary>
    /// Used to force the main window to switch to specific tab
    /// </summary>
    private MainTabType? _switchToTab = null;

    private Action? _actionAfterTabSwitch = null;

    private MainTabType _page = MainTabType.NeuroLink;

    public MainWindow(
        MainTabBar mainTabBar,
        PluginStateBlock pluginStateBlock,
        TemplateEditorManager templateEditorManager,
        PluginConfiguration configuration,
        HookingService hookingService,
        TemplateEditorEvent templateEditorEvent,
        PenumbraIpcHandler penumbraIpcHandler,
        Dalamud.Plugin.Services.IFramework framework,
        SculptTab sculpt,
        BoneEditorPanel bones
        ) : base($"Neuro Bone Editor {VersionHelper.Version}###CPlusMainWindow")
    {
        _mainTabBar = mainTabBar;
        (_framework, _rests, _opens) = (framework, [sculpt.Rest, bones.Rest], [sculpt.WindowOpened, bones.WindowOpened]);

        _configuration = configuration;
        _pluginStateBlock = pluginStateBlock;

        _templateEditorManager = templateEditorManager;
        _hookingService = hookingService;

        _templateEditorEvent = templateEditorEvent;

        _templateEditorEvent.Subscribe(OnTemplateEditorEvent, TemplateEditorEvent.Priority.MainWindow);

        _penumbraIpcHander = penumbraIpcHandler;
        _penumbraIpcHander.DrawSettingsSection += _mainTabBar.Settings.DrawPenumbraIntegrationSettings;

        IsOpen = configuration.UISettings.OpenWindowAtStart;
        BodyGuide.Imperial = configuration.EditorConfiguration.RulerInInches;

        //override some Luna settings
        AllowClickthrough = true;
        AllowPinning = true;
    }

    public void Dispose()
    {
        _disposed = true;
        _templateEditorEvent.Unsubscribe(OnTemplateEditorEvent);

        _penumbraIpcHander.DrawSettingsSection -= _mainTabBar.Settings.DrawPenumbraIntegrationSettings;
    }

    /// <summary>As big as the game is now. At the start of the game its window is often still small, and it can move to another screen later.</summary>
    public override void PreOpenCheck()
    {
        base.PreOpenCheck();
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = MinimumSize,
            MaximumSize = Vector2.Max(MinimumSize, Im.Viewport.Main.Size),
        };
    }

    public override void Draw()
    {
        LockWindowClosureIfNeeded();
        if (_switchToTab is { } next)
        {
            _page = next;
            _switchToTab = null;
        }

        if (_page != MainTabType.Settings && !Shows(_page))
            _page = MainTabType.Templates;

        // In a narrow window only the pictures, so the 3D view keeps its room.
        var room = Im.ContentRegion.Available;
        var tight = room.X < 1050f * Im.Style.GlobalScale;
        var narrow = tight || _configuration.UISettings.SmallMenu;
        using (var menu = Im.Child.Begin("menu"u8, new Vector2(MenuWidth(narrow), room.Y), false))
        {
            if (menu)
                DrawMenu(narrow, !tight);
        }

        Im.Line.Same();
        using var content = Im.Child.Begin("page"u8, new Vector2(0, room.Y), false);
        if (!content)
            return;

        if (_page == MainTabType.Settings)
            DrawTitle();
        using var disabled = Im.Disabled(_hookingService.RenderHookFailed || _hookingService.MovementHookFailed);
        Find(_page)?.DrawContent();

        if (_actionAfterTabSwitch is not { } action)
            return;

        _actionAfterTabSwitch = null;
        action();
    }

    /// <summary>The window opens on the page picked in the settings, unless something asked for another tab or bones are being edited.</summary>
    public override void OnOpen()
    {
        base.OnOpen();
        _switchToTab ??= _templateEditorManager.IsEditorActive ? MainTabType.Templates : StartPage();
        // Every 3D view starts as it should look at first. After that each page keeps its own until the window closes.
        foreach (var open in _opens)
            open();
    }

    /// <summary>The picked page, or the one that was open last. A page that is not there any more counts as NeuroLink.</summary>
    private MainTabType StartPage()
    {
        var ui = _configuration.UISettings;
        var page = ui.StartPage == MainTabType.None ? ui.LastPage : ui.StartPage;
        return StartPages.Any(x => x.Page == page && page != MainTabType.None) ? page : MainTabType.NeuroLink;
    }

    /// <summary>What can be picked as the first page.</summary>
    internal static readonly (MainTabType Page, string Name)[] StartPages =
    [
        (MainTabType.NeuroLink, "NeuroLink"),
        (MainTabType.Templates, "NeuroTemplates"),
        (MainTabType.Profiles, "NeuroProfiles"),
        (MainTabType.Sculpt, "NeuroSculpt"),
        (MainTabType.None, "The page I had open last"),
    ];

    /// <summary>Closed for a moment: the 3D views let go of all models. Then the plugin only keeps the saves.</summary>
    public override void OnClose()
    {
        base.OnClose();
        if (_page != MainTabType.Settings && _configuration.UISettings.LastPage != _page)
        {
            _configuration.UISettings.LastPage = _page;
            _configuration.Save();
        }

        RestLater(++_closed, _rests);
    }

    private void RestLater(int closed, Func<bool>[] busy)
        => _framework.RunOnTick(() =>
        {
            // Opened again meanwhile, so everything is needed.
            if (_disposed || IsOpen || closed != _closed)
                return;

            var left = busy.Where(rest => !rest()).ToArray();
            if (left.Length > 0)
                RestLater(closed, left);
        }, TimeSpan.FromSeconds(10));

    public void OpenSettings()
        => OpenPage(MainTabType.Settings);

    public void OpenPage(MainTabType page)
    {
        IsOpen = true;
        _switchToTab = page;
    }

    private void LockWindowClosureIfNeeded()
    {
        if (_templateEditorManager.IsEditorActive)
        {
            ShowCloseButton = false;
            RespectCloseHotkey = false;
        }
        else
        {
            ShowCloseButton = true;
            RespectCloseHotkey = true;
        }
    }

    private void OnTemplateEditorEvent(in TemplateEditorEvent.Arguments args)
    {
        var (type, template) = args;
        if (type != TemplateEditorEvent.Type.EditorEnableRequested)
            return;

        if (template == null)
            return;

        if (!template.IsWriteProtected && !_templateEditorManager.IsEditorActive)
        {
            new TickScheduler(() =>
            {
                _switchToTab = MainTabType.Templates;

                //To make sure the tab has switched, ugly but imgui is shit and I don't trust it.
                _actionAfterTabSwitch = () => { _templateEditorEvent.Invoke(new TemplateEditorEvent.Arguments(TemplateEditorEvent.Type.EditorEnableRequestedStage2, template)); };
            });
        }
    }
}

public enum MainTabType
{
    None = -1,
    Settings = 0,
    Templates = 1,
    Profiles = 2,
    IPCTest = 3,
    StateMonitoring = 4,
    NeuroLink = 5,
    Sculpt = 6,
}
