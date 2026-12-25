using NeuroBoneEditor.Armatures.Services;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>The settings in parts, each with its own place in the menu on the left.</summary>
public enum SettingsPage
{
    General,
    Where,
    Editing,
    Plugins,
    Advanced,
}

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
    private readonly Features.GroundedFeet _feet;
    private readonly PopupSystem _popups;
    private readonly Templates.BoneEditorPanel _body;
    private readonly Features.LookModels _look;

    public SettingsTab(
        IDalamudPluginInterface pluginInterface,
        PluginConfiguration configuration,
        ArmatureManager armatureManager,
        HookingService hookingService,
        TemplateEditorManager templateEditorManager,
        NeuroChangeLog changeLog,
        PcpService pcpService,
        SyncHelperService syncHelper,
        SyncHelperWindow syncHelperWindow,
        Features.GroundedFeet feet,
        PopupSystem popups,
        Templates.BoneEditorPanel body,
        Features.LookModels look)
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
        _feet = feet;
        _popups = popups;
        _body = body;
        _look = look;
    }

    public ReadOnlySpan<byte> Label
        => "Settings"u8;

    /// <summary>Which part of the settings is open.</summary>
    public SettingsPage Page { get; set; }

    public MainTabType Identifier
        => MainTabType.Settings;

    public void DrawContent()
    {
        UiHelpers.SetupCommonSizes();
        using var child = Im.Child.Begin("MainWindowChild"u8);
        if (!child)
            return;

        switch (Page)
        {
            case SettingsPage.Where: DrawWhereProfilesShow(); break;
            case SettingsPage.Editing: DrawEditing(); break;
            case SettingsPage.Plugins: DrawOtherPlugins(); break;
            case SettingsPage.Advanced: DrawAdvancedSettings(); break;
            default:
                DrawPower();
                DrawFeet();
                DrawLookPreview();
                DrawWindow();
                DrawUpdateHistory();
                break;
        }
    }

    /// <summary>A switch with its explanation, so nobody has to look for it.</summary>
    private bool Setting(string name, string explanation, bool on, Action<bool> set, bool isNew = false)
    {
        var changed = NeuroStyle.Switch(name, explanation, ref on, isNew);
        if (changed)
        {
            set(on);
            _configuration.Save();
        }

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

    private void DrawFeet()
    {
        NeuroStyle.Section("Your feet", string.Empty, NeuroStyle.View);
        var editor = _configuration.EditorConfiguration;
        var changed = Setting("Feet always on the ground", "Measures the shoes you wear and sets your height by itself, also with another body or sculpt. "
          + "Needs Simple Heels, and is used in place of the height for shoes that you set there. Friends who sync with you and have Simple Heels see it too.",
            editor.FeetOnGround, on => editor.FeetOnGround = on, NeuroNews.IsNew(NeuroNews.FeetOnGround));
        NeuroNews.Seen(_configuration, NeuroNews.FeetOnGround);
        if (changed && editor.FeetOnGround)
            _popups.ShowPopup(PopupSystem.Messages.FeetOnGround);
        if (_feet.Status.Length > 0)
            NeuroStyle.Note(_feet.Status);
    }

    private void DrawLookPreview()
    {
        NeuroStyle.Section("NeuroLink preview", string.Empty, NeuroStyle.View);
        var editor = _configuration.EditorConfiguration;
        Setting("Show it in full color", "The real textures of your mods, with your skin, hair, eyes, dyes and advanced dyes. Off: a grey body, which loads quicker and takes less memory.",
            editor.LookInColor, on => editor.LookInColor = on, NeuroNews.IsNew(NeuroNews.LookInColor));
        NeuroNews.Seen(_configuration, NeuroNews.LookInColor);
        if (editor.LookInColor)
            Setting("Full detail", "Textures as large as they are in the mod, so small prints and skin stay sharp when you zoom in. It loads slower and can take 2 GB of memory while you look at it.",
                editor.LookInFullDetail, on => editor.LookInFullDetail = on);
        DrawStance(editor);
        Setting("Circle and square", "The two shapes of the Vitruvian Man behind the body. Off: only the body, a little larger.", editor.LookCircle, on => editor.LookCircle = on);
        _body.DrawLookClothes(_look);
    }

    private static readonly (LookStance Stance, string Name, string Help)[] Stances =
    [
        (LookStance.TakeTurns, "Straight and spread take turns", "Another one for every preset."),
        (LookStance.Straight, "Vitruvian Man, straight", "Arms straight out and feet together."),
        (LookStance.Spread, "Vitruvian Man, spread", "Arms up and feet spread."),
        (LookStance.Idle, "Their idle", "The idle you picked in the preset, also if it comes from a mod in its collection. Without one it is the idle you have now."),
        (LookStance.A, ViewerPose.A.Name, ViewerPose.A.Help),
        (LookStance.T, ViewerPose.T.Name, ViewerPose.T.Help),
        (LookStance.Star, ViewerPose.Star.Name, ViewerPose.Star.Help),
        (LookStance.Together, ViewerPose.Together.Name, ViewerPose.Together.Help),
    ];

    /// <summary>The list with ways to stand in the preview of NeuroLink.</summary>
    private void DrawStance(PluginConfiguration.EditorConfigurationEntries editor)
    {
        NeuroStyle.Note("How the body stands");
        Im.Item.SetNextWidth(NeuroStyle.RoomFor(30, 220f));
        using var combo = Im.Combo.Begin("##lookStance"u8, $"{Stances.FirstOrDefault(s => s.Stance == editor.LookStance).Name ?? Stances[0].Name}");
        if (!combo)
            return;

        foreach (var (stance, name, help) in Stances)
        {
            if (Im.Selectable($"{name}", stance == editor.LookStance))
            {
                editor.LookStance = stance;
                _configuration.Save();
            }

            CtrlHelper.AddHoverText(help);
        }
    }

    private void DrawWhereProfilesShow()
    {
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
        if (NeuroStyle.Switch(name, help, ref on))
        {
            set(on);
            _configuration.Save();
            _armatureManager.RebindAllArmatures();
        }
    }

    private void DrawWindow()
    {
        NeuroStyle.Section("This window", string.Empty, NeuroStyle.Choice);
        var ui = _configuration.UISettings;
        var builder = _pluginInterface.UiBuilder;
        Setting("Open when the game starts", "You can always open it with /neuro, /neurobone or /nbe.", ui.OpenWindowAtStart, on => ui.OpenWindowAtStart = on);
        DrawStartPage(ui);
        DrawRulerUnit();
        NeuroStyle.Section("Hide this window", string.Empty, NeuroStyle.Choice);
        Hide("In cutscenes", ui.HideWindowInCutscene, on => (ui.HideWindowInCutscene, builder.DisableCutsceneUiHide) = (on, !on));
        Hide("In GPose", ui.HideWindowInGPose, on => (ui.HideWindowInGPose, builder.DisableGposeUiHide) = (on, !on));
        Hide("When I hide the game's own windows", ui.HideWindowWhenUiHidden, on => (ui.HideWindowWhenUiHidden, builder.DisableUserUiHide) = (on, !on));
        Im.Line.Spacing();
    }

    /// <summary>Centimeters, or feet and inches.</summary>
    private void DrawRulerUnit()
    {
        const string Cm = "Centimeters";
        const string Inches = "Feet and inches";
        var editor = _configuration.EditorConfiguration;
        NeuroStyle.Note("The ruler next to the body counts in");
        Im.Item.SetNextWidth(NeuroStyle.RoomFor(26, 180f));
        using var combo = Im.Combo.Begin("##rulerUnit"u8, editor.RulerInInches ? Inches : Cm);
        if (!combo)
            return;

        foreach (var inches in new[] { false, true })
        {
            if (!Im.Selectable(inches ? Inches : Cm, inches == editor.RulerInInches))
                continue;

            BodyGuide.Imperial = editor.RulerInInches = inches;
            _configuration.Save();
        }
    }

    /// <summary>Which page the window opens on.</summary>
    private void DrawStartPage(PluginConfiguration.UISettingsEntries ui)
    {
        NeuroStyle.Note("The page this window opens on");
        var now = MainWindow.StartPages.FirstOrDefault(x => x.Page == ui.StartPage).Name ?? MainWindow.StartPages[0].Name;
        Im.Item.SetNextWidth(NeuroStyle.RoomFor(26, 180f));
        using var combo = Im.Combo.Begin("##startPage"u8, $"{now}");
        if (!combo)
            return;

        foreach (var (page, name) in MainWindow.StartPages)
        {
            if (!Im.Selectable($"{name}", page == ui.StartPage))
                continue;

            ui.StartPage = page;
            _configuration.Save();
        }
    }

    private void Hide(string name, bool on, Action<bool> set)
    {
        if (!NeuroStyle.Switch(name, string.Empty, ref on))
            return;

        set(on);
        _configuration.Save();
    }

    private void DrawEditing()
    {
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
        NeuroStyle.Section("Customize+ and Lightless", string.Empty, NeuroStyle.View);
        CustomizePlusSame.Draw(_pluginInterface.ConfigDirectory.FullName, Below);
        DrawLightlessHelper();
        NeuroStyle.Section("Penumbra", string.Empty, NeuroStyle.View);
        DrawPenumbraIntegrationSettings();
    }

    private void DrawLightlessHelper()
    {
        var isChecked = _configuration.IntegrationSettings.LightlessHelperEnabled;
        if (NeuroStyle.Switch("Body shapes in Lightless", "Lets you and your friends see each other's body shapes in Lightless. PlayerSync does not need this.", ref isChecked))
            _syncHelper.SetEnabled(isChecked);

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
        NeuroStyle.Section("What is new", "Only big updates open by themselves, and only once.", NeuroStyle.Choice);
        if (NeuroStyle.Button("Show all updates", "updates", NeuroStyle.Choice, new Vector2(NeuroStyle.RoomFor(20, 200f), 0)))
            _changeLog.Changelog.ForceOpen = true;
    }
}
