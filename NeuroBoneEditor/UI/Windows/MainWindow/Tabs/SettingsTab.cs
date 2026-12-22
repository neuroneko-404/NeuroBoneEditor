using NeuroBoneEditor.Armatures.Services;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.Templates;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

public class SettingsTab : ITab<MainTabType>
{
    private const uint DeleteColor = 0xFF0000FF;

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly PluginConfiguration _configuration;
    private readonly ArmatureManager _armatureManager;
    private readonly HookingService _hookingService;
    private readonly TemplateEditorManager _templateEditorManager;
    private readonly NeuroChangeLog _changeLog;
    private readonly PcpService _pcpService;
    private readonly SyncHelperService _syncHelper;

    public SettingsTab(
        IDalamudPluginInterface pluginInterface,
        PluginConfiguration configuration,
        ArmatureManager armatureManager,
        HookingService hookingService,
        TemplateEditorManager templateEditorManager,
        NeuroChangeLog changeLog,
        PcpService pcpService,
        SyncHelperService syncHelper)
    {
        _pluginInterface = pluginInterface;
        _configuration = configuration;
        _armatureManager = armatureManager;
        _hookingService = hookingService;
        _templateEditorManager = templateEditorManager;
        _changeLog = changeLog;
        _pcpService = pcpService;
        _syncHelper = syncHelper;
    }

    public ReadOnlySpan<byte> Label
        => "Settings"u8;

    /// <summary>Not in the row of tabs: it opens with the cogwheel at the right end of that row.</summary>
    public bool IsVisible
        => false;

    public MainTabType Identifier
        => MainTabType.Settings;

    public void DrawContent()
    {
        UiHelpers.SetupCommonSizes();
        using var child = Im.Child.Begin("MainWindowChild"u8);
        if (!child)
            return;

        DrawGeneralSettings();

        Im.Line.New();
        Im.Line.New();
        Im.Line.New();
        Im.Line.New();

        using (var child2 = Im.Child.Begin("SettingsChild"u8))
        {
            DrawProfileApplicationSettings();
            DrawInterface();
            DrawCommands();
            DrawExternal();
            DrawAdvancedSettings();
        }

        DrawUpdateHistoryButton();
    }

    #region General Settings
    // General Settings
    private void DrawGeneralSettings()
    {
        DrawPluginEnabledCheckbox();
    }

    private void DrawPluginEnabledCheckbox()
    {
        using (var disabled = Im.Disabled(_templateEditorManager.IsEditorActive))
        {
            var isChecked = _configuration.PluginEnabled;

            //users doesn't really need to know what exactly this checkbox does so we just tell them it toggles all profiles
            if (CtrlHelper.CheckboxWithTextAndHelp("##pluginenabled", "Enable Neuro Bone Editor",
                    "Globally enables or disables all plugin functionality.", ref isChecked))
            {
                _configuration.PluginEnabled = isChecked;
                _configuration.Save();
                _hookingService.ReloadHooks();
            }
        }
    }
    #endregion

    #region Profile application settings
    private void DrawProfileApplicationSettings()
    {
        var isShouldDraw = Im.Tree.Header("Profile Application"u8);

        if (!isShouldDraw)
            return;

        DrawApplyInCharacterWindowCheckbox();
        DrawApplyInTryOnCheckbox();
        DrawApplyInCardsCheckbox();
        DrawApplyInInspectCheckbox();
        DrawApplyInLobbyCheckbox();
    }

    private void DrawApplyInCharacterWindowCheckbox()
    {
        var isChecked = _configuration.ProfileApplicationSettings.ApplyInCharacterWindow;

        if (CtrlHelper.CheckboxWithTextAndHelp("##applyincharwindow", "Apply Profiles in Character Window",
                "Apply profile for your character in your main character window, if it is set.", ref isChecked))
        {
            _configuration.ProfileApplicationSettings.ApplyInCharacterWindow = isChecked;
            _configuration.Save();
            _armatureManager.RebindAllArmatures();
        }
    }

    private void DrawApplyInTryOnCheckbox()
    {
        var isChecked = _configuration.ProfileApplicationSettings.ApplyInTryOn;

        if (CtrlHelper.CheckboxWithTextAndHelp("##applyintryon", "Apply Profiles in Try-On Window",
                "Apply profile for your character in your try-on, dye preview or glamour plate window, if it is set.", ref isChecked))
        {
            _configuration.ProfileApplicationSettings.ApplyInTryOn = isChecked;
            _configuration.Save();
            _armatureManager.RebindAllArmatures();
        }
    }

    private void DrawApplyInCardsCheckbox()
    {
        var isChecked = _configuration.ProfileApplicationSettings.ApplyInCards;

        if (CtrlHelper.CheckboxWithTextAndHelp("##applyincards", "Apply Profiles in Adventurer Cards",
                "Apply appropriate profile for the adventurer card you are currently looking at.", ref isChecked))
        {
            _configuration.ProfileApplicationSettings.ApplyInCards = isChecked;
            _configuration.Save();
            _armatureManager.RebindAllArmatures();
        }
    }

    private void DrawApplyInInspectCheckbox()
    {
        var isChecked = _configuration.ProfileApplicationSettings.ApplyInInspect;

        if (CtrlHelper.CheckboxWithTextAndHelp("##applyininspect", "Apply Profiles in Inspect Window",
                "Apply appropriate profile for the character you are currently inspecting.", ref isChecked))
        {
            _configuration.ProfileApplicationSettings.ApplyInInspect = isChecked;
            _configuration.Save();
            _armatureManager.RebindAllArmatures();
        }
    }

    private void DrawApplyInLobbyCheckbox()
    {
        var isChecked = _configuration.ProfileApplicationSettings.ApplyInLobby;

        if (CtrlHelper.CheckboxWithTextAndHelp("##applyinlobby", "Apply Profiles on Character Select Screen",
                "Apply appropriate profile for the character you have currently selected on character select screen during login.", ref isChecked))
        {
            _configuration.ProfileApplicationSettings.ApplyInLobby = isChecked;
            _configuration.Save();
            _armatureManager.RebindAllArmatures();
        }
    }
    #endregion

    #region Chat Commands Settings
    private void DrawCommands()
    {
        var isShouldDraw = Im.Tree.Header("Chat Commands"u8);

        if (!isShouldDraw)
            return;

        DrawPrintSuccessMessages();
    }

    private void DrawPrintSuccessMessages()
    {
        var isChecked = _configuration.CommandSettings.PrintSuccessMessages;

        if (CtrlHelper.CheckboxWithTextAndHelp("##displaychatcommandconfirms", "Print Successful Command Execution Messages to Chat",
                "Controls whether successful execution of chat commands will be acknowledged by separate chat message or not.", ref isChecked))
        {
            _configuration.CommandSettings.PrintSuccessMessages = isChecked;
            _configuration.Save();
        }
    }
    #endregion

    #region Interface Settings

    private void DrawInterface()
    {
        var isShouldDraw = Im.Tree.Header("Interface"u8);

        if (!isShouldDraw)
            return;

        DrawOpenWindowAtStart();
        DrawHideWindowInCutscene();
        DrawHideWindowWhenUiHidden();
        DrawHideWindowInGPose();

        UiHelpers.DefaultLineSpace();

        DrawFoldersDefaultOpen();

        UiHelpers.DefaultLineSpace();

        DrawPreviewOnCurrentCharacter();

        UiHelpers.DefaultLineSpace();

        var notDummy = _configuration.UISettings.DeleteWithoutAsking;
        if (CtrlHelper.CheckboxWithTextAndHelp("##deletewithoutasking", "I'm not a dummy: delete without asking",
                "Delete buttons delete on the first click: no \"Sure?\" and no keys to hold.\nThis is everywhere in the plugin: templates, profiles, presets and sculpts.\nWhat is deleted cannot be brought back.", ref notDummy))
        {
            _configuration.UISettings.DeleteWithoutAsking = notDummy;
            _configuration.Save();
        }

        if (KeySelector.DoubleModifier("Delete Modifier"u8,
            "The keys you hold while deleting templates and profiles, so it never happens by accident."u8, 100 * ImGuiHelpers.GlobalScale,
            _configuration.UISettings.DeleteModifier, v => _configuration.UISettings.DeleteModifier = v))
            _configuration.Save();
    }

    private void DrawOpenWindowAtStart()
    {
        var isChecked = _configuration.UISettings.OpenWindowAtStart;

        if (CtrlHelper.CheckboxWithTextAndHelp("##openwindowatstart", "Open Neuro Bone Editor Window at Game Start",
                "Controls whether the main Neuro Bone Editor window will be opened when you launch the game or not.", ref isChecked))
        {
            _configuration.UISettings.OpenWindowAtStart = isChecked;

            _configuration.Save();
        }
    }

    private void DrawHideWindowInCutscene()
    {
        var isChecked = _configuration.UISettings.HideWindowInCutscene;

        if (CtrlHelper.CheckboxWithTextAndHelp("##hidewindowincutscene", "Hide Plugin Windows in Cutscenes",
                "Controls whether any Neuro Bone Editor windows are hidden during cutscenes or not.", ref isChecked))
        {
            _pluginInterface.UiBuilder.DisableCutsceneUiHide = !isChecked;
            _configuration.UISettings.HideWindowInCutscene = isChecked;

            _configuration.Save();
        }
    }

    private void DrawHideWindowWhenUiHidden()
    {
        var isChecked = _configuration.UISettings.HideWindowWhenUiHidden;

        if (CtrlHelper.CheckboxWithTextAndHelp("##hidewindowwhenuihidden", "Hide Plugin Windows when UI is Hidden",
                "Controls whether any Neuro Bone Editor windows are hidden when you manually hide the in-game user interface.", ref isChecked))
        {
            _pluginInterface.UiBuilder.DisableUserUiHide = !isChecked;
            _configuration.UISettings.HideWindowWhenUiHidden = isChecked;
            _configuration.Save();
        }
    }

    private void DrawHideWindowInGPose()
    {
        var isChecked = _configuration.UISettings.HideWindowInGPose;

        if (CtrlHelper.CheckboxWithTextAndHelp("##hidewindowingpose", "Hide Plugin Windows in GPose",
                "Controls whether any Neuro Bone Editor windows are hidden when you enter GPose.", ref isChecked))
        {
            _pluginInterface.UiBuilder.DisableGposeUiHide = !isChecked;
            _configuration.UISettings.HideWindowInGPose = isChecked;
            _configuration.Save();
        }
    }

    private void DrawFoldersDefaultOpen()
    {
        var isChecked = _configuration.UISettings.FoldersDefaultOpen;

        if (CtrlHelper.CheckboxWithTextAndHelp("##foldersdefaultopen", "Open All Folders by Default",
                "Controls whether folders in template and profile lists are open by default or not.", ref isChecked))
        {
            _configuration.UISettings.FoldersDefaultOpen = isChecked;
            _configuration.Save();
        }
    }

    private void DrawPreviewOnCurrentCharacter()
    {
        var isChecked = _configuration.EditorConfiguration.PreviewOnCurrentCharacter;

        if (CtrlHelper.CheckboxWithTextAndHelp("##previewoncurrentchara", "Always Start Editing on My Current Character",
                "Every time you start bone editing, the preview is set to the character you are playing. Turn this off to keep the last character you picked.", ref isChecked))
        {
            _configuration.EditorConfiguration.PreviewOnCurrentCharacter = isChecked;
            _configuration.Save();
        }
    }

    #endregion

    #region Integrations

    private void DrawExternal()
    {
        var isShouldDraw = Im.Tree.Header("Integrations"u8);

        if (!isShouldDraw)
            return;

        DrawLightlessHelper();
        DrawPenumbraIntegrationSettings();
    }

    private void DrawLightlessHelper()
    {
        var isChecked = _configuration.IntegrationSettings.LightlessHelperEnabled;
        if (CtrlHelper.CheckboxWithTextAndHelp("##lightlesshelper", "Body shapes in Lightless",
                "Lightless only sends and shows body shapes when it finds a plugin named CustomizePlus.\nOn: Neuro Sync Helper is kept on, so Lightless finds this plugin.\nPlayerSync does not need this.", ref isChecked))
            _syncHelper.SetEnabled(isChecked);

        if (!isChecked)
            return;

        switch (_syncHelper.State)
        {
            case SyncHelperService.HelperState.On:
                Im.Text("Working: Lightless can find this plugin. The other person needs this too."u8);
                break;
            case SyncHelperService.HelperState.Off:
                Im.Text("Neuro Sync Helper is off. Untick and tick this to turn it on."u8);
                break;
            case SyncHelperService.HelperState.RealCustomizePlus:
                Im.Text("The real Customize+ is on, so the helper stays off."u8);
                break;
            default:
                DrawHelperSteps();
                break;
        }
    }

    private void DrawHelperSteps()
    {
        if (!_syncHelper.LightlessOn)
        {
            Im.Text("Only needed with Lightless, and Lightless is not on."u8);
            return;
        }

        if (_syncHelper.HelperFile is not { } file)
        {
            Im.Text("The helper file could not be made. Restart the game and look again."u8);
            return;
        }

        Im.Text("Needed once, because Dalamud does not let a plugin do this by itself:"u8);
        if (Im.Button("1. Copy the path"u8))
            Im.Clipboard.Set(file);
        Im.Line.Same();
        if (Im.Button("2. Open the Dalamud settings"u8))
            _pluginInterface.OpenDalamudSettingsTo(SettingsOpenKind.Experimental);
        Im.Text("3. Paste it under Dev Plugin Locations, press + and save. Then connect Lightless again."u8);
    }

    public void DrawPenumbraIntegrationSettings()
    {
        var isChecked = _configuration.IntegrationSettings.PenumbraPCPIntegrationEnabled;

        if (CtrlHelper.CheckboxWithTextAndHelp("##pcpintegrationenabled", "Enable Penumbra PCP integration",
            "Controls whether Neuro Bone Editor will add the currently active profile data from an actor to .pcp files upon creation, and construct new profile for said actor upon import.", ref isChecked))
        {
            _configuration.IntegrationSettings.PenumbraPCPIntegrationEnabled = isChecked;
            _pcpService.SetEnabled(isChecked);
            _configuration.Save();
        }

        var active = _configuration.UISettings.MayDelete();
        Im.Line.Same();
        if (ImEx.Button("Delete all imported PCP data"u8, default,
            "Deletes all imported PCP data. This action cannot be undone. Any modified PCP templates or profiles will not be deleted."u8, !active))
        {
            _pcpService.DeletePCPData();
        }

        if (!active)
            Im.Tooltip.OnHover(HoveredFlags.AllowWhenDisabled, $"\nHold {_configuration.UISettings.DeleteModifier} while clicking.");
    }

    #endregion

    #region Advanced Settings
    // Advanced Settings
    private void DrawAdvancedSettings()
    {
        var isShouldDraw = Im.Tree.Header("Advanced"u8);

        if (!isShouldDraw)
            return;

        Im.Line.New();
        CtrlHelper.LabelWithIcon(FontAwesomeIcon.ExclamationTriangle,
            "These are advanced settings. Enable them at your own risk.");
        Im.Line.New();

        DrawEnableRootPositionCheckbox();
        DrawDebugModeCheckbox();
    }

    private void DrawEnableRootPositionCheckbox()
    {
        var isChecked = _configuration.EditorConfiguration.RootPositionEditingEnabled;
        if (CtrlHelper.CheckboxWithTextAndHelp("##rootpos", "Root editing",
                "The root bone moves your whole character.\nOff: templates can not move it, also not the ones that try to, so Simple Heels keeps working. Your overall size still counts.\nOn: you can edit it, and templates can move your character. Simple Heels can stop working then.", ref isChecked))
        {
            _configuration.EditorConfiguration.RootPositionEditingEnabled = isChecked;
            _configuration.Save();
            _armatureManager.RebindAllArmatures();
        }
    }

    private void DrawDebugModeCheckbox()
    {
        var isChecked = _configuration.DebuggingModeEnabled;
        if (CtrlHelper.CheckboxWithTextAndHelp("##debugmode", "Debug mode",
                "Enables debug mode. Requires plugin restart for all features to become properly initialized.", ref isChecked))
        {
            _configuration.DebuggingModeEnabled = isChecked;
            _configuration.Save();
        }
    }

    #endregion

    #region Update history
    private void DrawUpdateHistoryButton()
    {
        var width = Im.Font.CalculateSize("Show update history"u8).X + Im.Style.FramePadding.X * 2;
        var xPos = Im.Window.Width - width;
        // Respect the scroll bar width.
        if (Im.Scroll.MaximumY > 0)
            xPos -= Im.Style.ScrollbarSize + Im.Style.FramePadding.X;

        Im.Cursor.Position = new Vector2(xPos, 0);
        if (Im.Button("Show update history"u8, new Vector2(width, 0)))
            _changeLog.Changelog.ForceOpen = true;
    }
    #endregion
}
