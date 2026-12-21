using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.Interop.Ipc;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.Templates.Events;
using NeuroBoneEditor.UI.Windows.Controls;
using ECommonsLite.Schedulers;
using LunaWindow = Luna.Window;
using WindowSizeConstraints = Dalamud.Interface.Windowing.WindowSizeConstraints;

namespace NeuroBoneEditor.UI.Windows.MainWindow;

public class MainWindow : LunaWindow, IDisposable
{
    private readonly PluginStateBlock _pluginStateBlock;

    private readonly TemplateEditorManager _templateEditorManager;
    private readonly HookingService _hookingService;

    private readonly TemplateEditorEvent _templateEditorEvent;

    private readonly MainTabBar _mainTabBar;

    private readonly PenumbraIpcHandler _penumbraIpcHander;

    /// <summary>
    /// Used to force the main window to switch to specific tab
    /// </summary>
    private MainTabType? _switchToTab = null;

    private Action? _actionAfterTabSwitch = null;

    // Settings are shown instead of the tabs, opened with the cogwheel in the title bar.
    private bool _showSettings;

    public MainWindow(
        MainTabBar mainTabBar,
        PluginStateBlock pluginStateBlock,
        TemplateEditorManager templateEditorManager,
        PluginConfiguration configuration,
        HookingService hookingService,
        TemplateEditorEvent templateEditorEvent,
        PenumbraIpcHandler penumbraIpcHandler
        ) : base($"Neuro Bone Editor {VersionHelper.Version}###CPlusMainWindow")
    {
        _mainTabBar = mainTabBar;

        _pluginStateBlock = pluginStateBlock;

        _templateEditorManager = templateEditorManager;
        _hookingService = hookingService;

        _templateEditorEvent = templateEditorEvent;

        _templateEditorEvent.Subscribe(OnTemplateEditorEvent, TemplateEditorEvent.Priority.MainWindow);

        _penumbraIpcHander = penumbraIpcHandler;
        _penumbraIpcHander.DrawSettingsSection += _mainTabBar.Settings.DrawPenumbraIntegrationSettings;

        SizeConstraints = new WindowSizeConstraints()
        {
            MinimumSize = new Vector2(700, 675),
            MaximumSize = Im.Viewport.Main.Size,
        };

        IsOpen = configuration.UISettings.OpenWindowAtStart;

        //override some Luna settings
        AllowClickthrough = true;
        AllowPinning = true;

        var settings = new Luna.TitleBarButton
        {
            Icon = Dalamud.Interface.FontAwesomeIcon.Cog,
            IconOffset = new Vector2(1.5f, 1f),
            ShowTooltip = () => Im.Tooltip.Set("Settings"u8),
        };
        settings.Click += _ => _showSettings = !_showSettings;
        TitleBarButtons.Add(settings);
    }

    public void Dispose()
    {
        _templateEditorEvent.Unsubscribe(OnTemplateEditorEvent);

        _penumbraIpcHander.DrawSettingsSection -= _mainTabBar.Settings.DrawPenumbraIntegrationSettings;
    }

    public override void Draw()
    {
        var yPos = Im.Cursor.Position.Y - 5; //remember starting position to draw plugin state block in a proper place

        using (var disabled = Im.Disabled(_hookingService.RenderHookFailed || _hookingService.MovementHookFailed))
        {
            LockWindowClosureIfNeeded();

            if (_switchToTab != null)
            {
                // Settings are not a tab: they are shown instead of the tabs.
                _showSettings = _switchToTab == MainTabType.Settings;
                if (!_showSettings)
                    _mainTabBar.NextTab = _switchToTab;
                _switchToTab = null;
            }

            if (_showSettings)
            {
                DrawSettings();
                return;
            }

            _mainTabBar.Draw();

            if (_actionAfterTabSwitch != null)
            {
                _actionAfterTabSwitch();
                _actionAfterTabSwitch = null;
            }
        }

        _pluginStateBlock.Draw(yPos, CalculatePluginStateLeftEdge(_mainTabBar.Tabs));
    }

    private void DrawSettings()
    {
        if (NeuroStyle.Button("< Back", "settingsback", NeuroStyle.Choice, Vector2.Zero))
            _showSettings = false;
        CtrlHelper.AddHoverText("Back to the tabs. The cogwheel at the top right does the same.");
        Im.Line.Same();
        Im.Text("Settings"u8);
        Im.Separator();
        _mainTabBar.Settings.DrawContent();
    }

    /// <summary>The window always opens on the templates, unless something asked for another tab.</summary>
    public override void OnOpen()
    {
        base.OnOpen();
        _switchToTab ??= MainTabType.Templates;
    }

    public void OpenSettings()
    {
        IsOpen = true;
        _switchToTab = MainTabType.Settings;
    }

    private static float CalculatePluginStateLeftEdge(IEnumerable<ITab> tabs)
    {
        var leftEdge = Im.Window.MinimumContentRegion.X;
        foreach (var tab in tabs.Where(t => t.IsVisible))
        {
            leftEdge += CalculateTabWidth(tab.Label);
        }

        return leftEdge + Im.Style.ItemSpacing.X;
    }

    private static float CalculateTabWidth(Utf8StringHandler<ImSharp.TextStringHandlerBuffer> label)
        => Im.Font.CalculateSize(label, false).X + (2 * Im.Style.FramePadding.X) + Im.Style.ItemInnerSpacing.X;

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
    Pose = 7,
    Refitter = 8,
    Stitch = 9,
}
