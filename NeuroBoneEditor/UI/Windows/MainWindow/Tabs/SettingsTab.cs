using NeuroBoneEditor.Armatures.Services;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

public class SettingsTab : ITab<MainTabType>
{
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly PluginConfiguration _configuration;
    private readonly ArmatureManager _armatureManager;
    private readonly HookingService _hookingService;
    private readonly TemplateEditorManager _templateEditorManager;
    private readonly NeuroChangeLog _changeLog;
    private readonly PcpService _pcpService;
    private readonly SyncHelperService _syncHelper;
    private readonly SyncHelperWindow _syncHelperWindow;

    public SettingsTab(
        IDalamudPluginInterface pluginInterface,
        PluginConfiguration configuration,
        ArmatureManager armatureManager,
        HookingService hookingService,
        TemplateEditorManager templateEditorManager,
        NeuroChangeLog changeLog,
        PcpService pcpService,
        SyncHelperService syncHelper,
        SyncHelperWindow syncHelperWindow)
    {
        _pluginInterface = pluginInterface;
        _configuration = configuration;
        _armatureManager = armatureManager;
        _hookingService = hookingService;
        _templateEditorManager = templateEditorManager;
        _changeLog = changeLog;
        _pcpService = pcpService;
        _syncHelper = syncHelper;
        _syncHelperWindow = syncHelperWindow;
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

        DrawPower();
        DrawWhereProfilesShow();
        DrawWindow();
        DrawEditing();
        DrawOtherPlugins();
        DrawAdvancedSettings();
        DrawUpdateHistory();
    }

    /// <summary>A tick with its explanation below it, so nobody has to look for it.</summary>
    private bool Setting(string name, string explanation, bool on, Action<bool> set)
    {
        var changed = CtrlHelper.Checkbox(name, ref on);
        if (changed)
        {
            set(on);
            _configuration.Save();
        }

        Below(() => NeuroStyle.Note(explanation));
        return changed;
    }

    /// <summary>Right below the name of a tick, and not below the box in front of it.</summary>
    private static void Below(Action draw)
    {
        using (new Im.IndentDisposable().Indent(Im.Style.FrameHeight + Im.Style.ItemInnerSpacing.X))
            draw();
        Im.Line.Spacing();
    }

    private void DrawPower()
    {
        var on = _configuration.PluginEnabled;
        using (Im.Disabled(_templateEditorManager.IsEditorActive))
        {
            if (NeuroStyle.Button(on ? "Neuro Bone Editor is ON" : "Neuro Bone Editor is OFF", "power", on ? NeuroStyle.Selected : NeuroStyle.Choice,
                    new Vector2(NeuroStyle.RoomFor(28, 240f), NeuroStyle.TallButton)))
            {
                _configuration.PluginEnabled = !on;
                _configuration.Save();
                _hookingService.ReloadHooks();
            }
        }

        NeuroStyle.Note(_templateEditorManager.IsEditorActive ? "You are editing bones right now. Finish that first in the NeuroTemplates tab."
            : on ? "Click to turn all your body shapes off at once. Nothing is deleted."
            : "Your body shapes are not used now. Click to turn them on again.");
    }

    private void DrawWhereProfilesShow()
    {
        if (!NeuroStyle.Fold(_configuration, "settings.where", "Where your body shape shows", string.Empty, NeuroStyle.Selected))
            return;

        NeuroStyle.Note("In the game world it always shows. These are the other places.");
        var places = _configuration.ProfileApplicationSettings;
        Place("Character window", "Your own character in the character window.", places.ApplyInCharacterWindow, on => places.ApplyInCharacterWindow = on);
        Place("Try-on, dye preview and glamour plates", "Your own character in the windows where you try things on.", places.ApplyInTryOn, on => places.ApplyInTryOn = on);
        Place("Adventurer plates", "The character on the adventurer plate you look at.", places.ApplyInCards, on => places.ApplyInCards = on);
        Place("Inspecting someone", "The character you inspect.", places.ApplyInInspect, on => places.ApplyInInspect = on);
        Place("Character select screen", "The character you pick when you log in.", places.ApplyInLobby, on => places.ApplyInLobby = on);
    }

    private void Place(string name, string help, bool on, Action<bool> set)
    {
        if (CtrlHelper.Checkbox(name, ref on))
        {
            set(on);
            _configuration.Save();
            _armatureManager.RebindAllArmatures();
        }

        CtrlHelper.AddHoverText(help);
    }

    private void DrawWindow()
    {
        if (!NeuroStyle.Fold(_configuration, "settings.window", "This window", string.Empty, NeuroStyle.Choice))
            return;

        var ui = _configuration.UISettings;
        var builder = _pluginInterface.UiBuilder;
        Setting("Open when the game starts", "You can always open it with /neurobone.", ui.OpenWindowAtStart, on => ui.OpenWindowAtStart = on);
        NeuroStyle.Note("Hide this window");
        Hide("In cutscenes", ui.HideWindowInCutscene, on => (ui.HideWindowInCutscene, builder.DisableCutsceneUiHide) = (on, !on));
        Hide("In GPose", ui.HideWindowInGPose, on => (ui.HideWindowInGPose, builder.DisableGposeUiHide) = (on, !on));
        Hide("When I hide the game's own windows", ui.HideWindowWhenUiHidden, on => (ui.HideWindowWhenUiHidden, builder.DisableUserUiHide) = (on, !on));
        Im.Line.Spacing();
    }

    private void Hide(string name, bool on, Action<bool> set)
    {
        if (!CtrlHelper.Checkbox(name, ref on))
            return;

        set(on);
        _configuration.Save();
    }

    private void DrawEditing()
    {
        if (!NeuroStyle.Fold(_configuration, "settings.editing", "Lists and editing", string.Empty, NeuroStyle.Clipboard))
            return;

        var ui = _configuration.UISettings;
        var editor = _configuration.EditorConfiguration;
        Setting("Always start editing on my own character", "Off: bone editing starts on the last character you picked.", editor.PreviewOnCurrentCharacter, on => editor.PreviewOnCurrentCharacter = on);
        Setting("Folders start open", "In the lists of templates and profiles.", ui.FoldersDefaultOpen, on => ui.FoldersDefaultOpen = on);
        Setting("Say it in chat when a command worked", "For the chat commands of this plugin.", _configuration.CommandSettings.PrintSuccessMessages, on => _configuration.CommandSettings.PrintSuccessMessages = on);
        Setting("I'm not a dummy: delete without asking", "Delete buttons work on the first click, everywhere in this plugin. What is deleted cannot be brought back.", ui.DeleteWithoutAsking, on => ui.DeleteWithoutAsking = on);
        if (ui.DeleteWithoutAsking)
            return;

        // Two keys next to each other, read as one line: Control + Shift.
        var keys = ui.DeleteModifier;
        var width = NeuroStyle.RoomFor(12, 100f);
        NeuroStyle.Note("Hold these keys while you delete a template or profile, so it never happens by accident");
        Im.Item.SetNextWidth(width);
        var changed = KeySelector.Modifier("##deletekey1"u8, "The key to hold."u8, keys.Modifier1, k => keys.SetModifier1(k));
        if (ui.DeleteModifier.Modifier1 != ModifierHotkey.NoKey)
        {
            Im.Line.Same();
            Im.Text("+"u8);
            Im.Line.Same();
            Im.Item.SetNextWidth(width);
            changed |= KeySelector.Modifier("##deletekey2"u8, "A second key to hold together with the first one. It can be empty."u8, keys.Modifier2, k => keys.SetModifier2(k));
        }

        if (!changed)
            return;

        ui.DeleteModifier = keys;
        _configuration.Save();
    }

    private void DrawOtherPlugins()
    {
        if (!NeuroStyle.Fold(_configuration, "settings.plugins", "Other plugins", string.Empty, NeuroStyle.View))
            return;

        DrawLightlessHelper();
        Im.Line.Spacing();
        DrawPenumbraIntegrationSettings();
    }

    private void DrawLightlessHelper()
    {
        var isChecked = _configuration.IntegrationSettings.LightlessHelperEnabled;
        if (CtrlHelper.Checkbox("Body shapes in Lightless", ref isChecked))
            _syncHelper.SetEnabled(isChecked);
        Below(() => NeuroStyle.Note("Lets you and your friends see each other's body shapes in Lightless. PlayerSync does not need this."));

        if (!isChecked)
            return;

        Below(_syncHelperWindow.DrawSteps);
    }

    public void DrawPenumbraIntegrationSettings()
    {
        Setting("Body shapes in Penumbra character files (.pcp)", "A .pcp file holds a whole character, to share it with someone. Your body shape is saved in it too, and opening one makes a profile for that character.",
            _configuration.IntegrationSettings.PenumbraPCPIntegrationEnabled, on =>
            {
                _configuration.IntegrationSettings.PenumbraPCPIntegrationEnabled = on;
                _pcpService.SetEnabled(on);
            });

        var active = _configuration.UISettings.MayDelete();
        using var indent = new Im.IndentDisposable().Indent(Im.Style.FrameHeight + Im.Style.ItemInnerSpacing.X);
        if (ImEx.Button("Delete all from character files"u8, default,
            "Deletes the templates and profiles that came from .pcp files. This cannot be undone.\nThe ones you changed yourself stay."u8, !active))
        {
            _pcpService.DeletePCPData();
        }

        if (!active)
            Im.Tooltip.OnHover(HoveredFlags.AllowWhenDisabled, $"\nHold {_configuration.UISettings.DeleteModifier} while clicking.");
    }

    private void DrawAdvancedSettings()
    {
        if (!NeuroStyle.Fold(_configuration, "settings.advanced", "Advanced", string.Empty, NeuroStyle.Choice))
            return;

        NeuroStyle.Note("Leave these alone unless you know what they do.");
        DrawEnableRootPositionCheckbox();
        DrawDebugModeCheckbox();
    }

    private void DrawEnableRootPositionCheckbox()
    {
        if (Setting("Root editing", "The root bone moves your whole character. Off: templates cannot move it, so Simple Heels keeps working. On: you can edit it, and Simple Heels may stop working.",
                _configuration.EditorConfiguration.RootPositionEditingEnabled, on => _configuration.EditorConfiguration.RootPositionEditingEnabled = on))
            _armatureManager.RebindAllArmatures();
    }

    private void DrawDebugModeCheckbox()
    {
        Setting("Debug mode", "Only for finding bugs. Turn the plugin off and on again after you change this.", _configuration.DebuggingModeEnabled, on => _configuration.DebuggingModeEnabled = on);
    }

    private void DrawUpdateHistory()
    {
        if (!NeuroStyle.Fold(_configuration, "settings.news", "What is new", string.Empty, NeuroStyle.Selected))
            return;

        NeuroStyle.Note("Only big updates open by themselves, and only once. Everything is in this list.");
        if (NeuroStyle.Button("Show all updates", "updates", NeuroStyle.Choice, new Vector2(NeuroStyle.RoomFor(20, 200f), 0)))
            _changeLog.Changelog.ForceOpen = true;
    }
}
