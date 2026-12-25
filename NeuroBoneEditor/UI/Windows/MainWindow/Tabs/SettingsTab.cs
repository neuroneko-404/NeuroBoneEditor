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
    Window,
    Preview,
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
    private readonly Features.Sculpt.SculptPresetStore _sculpt;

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
        Features.LookModels look,
        Features.Sculpt.SculptPresetStore sculpt)
    {
        _sculpt = sculpt;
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
            case SettingsPage.Window: DrawWindow(); break;
            case SettingsPage.Preview: DrawLookPreview(); break;
            case SettingsPage.Where: DrawWhereProfilesShow(); break;
            case SettingsPage.Editing: DrawEditing(); break;
            case SettingsPage.Plugins: DrawOtherPlugins(); break;
            case SettingsPage.Advanced: DrawAdvancedSettings(); break;
            default:
                DrawPower();
                DrawFeet();
                DrawUpdateHistory();
                break;
        }
    }

    /// <summary>A switch with its explanation, so nobody has to look for it.</summary>
    private bool Setting(string name, string explanation, bool on, Action<bool> set, bool isNew = false, bool isDev = false)
    {
        var changed = NeuroStyle.Switch(name, explanation, ref on, isNew, isDev);
        if (changed)
        {
            set(on);
            _configuration.Save();
        }

        return changed;
    }

    /// <summary>A setting with more than two choices: its explanation, and the list at the right end. The list is as wide as its longest choice.</summary>
    /// <param name="choices">Every choice with its name, and what to say when it is pointed at.</param>
    private void Pick<T>(string name, string explanation, IReadOnlyList<(T Choice, string Name, string Help)> choices, T now, Action<T> set, bool isNew = false, bool isDev = false)
    {
        var same = EqualityComparer<T>.Default;
        var width = choices.Max(c => Im.Font.CalculateSize(c.Name).X) + Im.Style.FrameHeight + 4f * Im.Style.FramePadding.X;
        NeuroStyle.Row(name, explanation, width, () =>
        {
            Im.Item.SetNextWidth(width);
            using var combo = Im.Combo.Begin("##pick"u8, $"{choices.Where(c => same.Equals(c.Choice, now)).Select(c => c.Name).FirstOrDefault() ?? choices[0].Name}");
            if (!combo)
                return;

            foreach (var (choice, label, help) in choices)
            {
                if (Im.Selectable($"{label}", same.Equals(choice, now)))
                {
                    set(choice);
                    _configuration.Save();
                }

                if (help.Length > 0)
                    CtrlHelper.AddHoverText(help);
            }
        }, isNew, isDev);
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

    /// <summary>How the 3D body looks: its colors everywhere, and for NeuroLink the way it stands and its clothes.</summary>
    private void DrawLookPreview()
    {
        var editor = _configuration.EditorConfiguration;
        NeuroStyle.Note("The 3D body in this plugin. Nothing here changes how you look in the game.");
        NeuroStyle.Section("In every preview", "NeuroLink, NeuroTemplates, NeuroProfiles, bone editing and NeuroSculpt.", NeuroStyle.View);
        Setting("Show it in full color", "The real textures of your mods, with your skin, hair, eyes and dyes. Off: a grey body, which loads quicker.",
            editor.LookInColor, on => editor.LookInColor = on, NeuroNews.IsNew(NeuroNews.LookInColor));
        NeuroNews.Seen(_configuration, NeuroNews.LookInColor);
        Setting("Full detail", "Small prints and skin stay sharp when you zoom in. Needs full color. Loads slower, and can take 2 GB of memory while you look at it.",
            editor.LookInFullDetail, on => editor.LookInFullDetail = on, NeuroNews.IsNew(NeuroNews.LookInColor));
        Setting("Draw on the graphics card", "A faster 3D view, also in NeuroSculpt. Takes a little of the card while the view moves. Turn it off if anything looks wrong.",
            editor.DrawOnCard, on =>
            {
                editor.DrawOnCard = on;
                Features.GpuRasterizer.Failure = null;
                Features.GpuRasterizer.Wanted = on;
                if (!on)
                    Features.GpuRasterizer.Stop();
            }, NeuroNews.IsNew(NeuroNews.LookInColor));
        if (editor.DrawOnCard && Features.GpuRasterizer.Failure is { } failure)
            NeuroStyle.Note($"It did not work, so the processor draws: {failure}");
        Pick("Studio behind the body", "What is behind the body in the previews.", Studios.Where(s => VersionHelper.IsDev || s.Studio != 7).ToArray(), editor.StudioNow,
            studio => editor.PreviewStudio = studio, NeuroNews.IsNew(NeuroNews.LookInColor));
        NeuroStyle.Section("Only in NeuroSculpt", string.Empty, NeuroStyle.View);
        Setting("Show the unedited body", "Changes NeuroSculpt only. Off: the body has your shape, or the template picked under Template. On: the body as the models were made. You change your shape in NeuroTemplates.",
            !_sculpt.Settings.ShowTemplates, on =>
            {
                _sculpt.Settings.ShowTemplates = !on;
                _sculpt.SaveSettings();
            }, NeuroNews.IsNew(NeuroNews.SculptUnedited));
        NeuroNews.Seen(_configuration, NeuroNews.SculptUnedited);

        NeuroStyle.Section("Only in NeuroLink", string.Empty, NeuroStyle.View);
        Setting("Show clothes", "Off: every preset without its clothes.", editor.LookClothes, on => editor.LookClothes = on, NeuroNews.IsNew(NeuroNews.LookClothes));
        NeuroNews.Seen(_configuration, NeuroNews.LookClothes);
        // This one is for the dev build for good.
        if (VersionHelper.IsDev && editor.LookClothes && _look.Parts.Count > 0)
        {
            var width = NeuroStyle.RoomFor(24, 200f);
            NeuroStyle.Row("Pieces of clothes", "Of the preset you looked at last. Take off or put back what you want.", width, () => _body.DrawLookClothes(_look, width), false, true);
        }

        Pick("How the body stands", "Pick \"Their idle\" to see every preset in its own idle.", Stances, editor.LookStance, stance => editor.LookStance = stance, NeuroNews.IsNew(NeuroNews.LookPose));
        Setting("Circle and square", "The two shapes behind the body. Off: only the body, a little larger.", editor.LookCircle, on => editor.LookCircle = on, NeuroNews.IsNew(NeuroNews.LookPose));
        Setting("Ruler", "Shows how tall the preset is, with its own height and race.", editor.LookRuler, on => editor.LookRuler = on, NeuroNews.IsNew(NeuroNews.LookPose));
        NeuroNews.Seen(_configuration, NeuroNews.LookPose);
    }

    private static readonly (int Studio, string Name, string Help)[] Studios =
    [
        (0, "Dark", "The dark of the plugin."),
        (5, "Grey gradient", "Light grey at the top, getting darker downwards, as in a photo studio."),
        (6, "Purple night", "Deep purple fading to almost black. Calm, and light clothes and hair stand out."),
        (7, "Cotton candy", "The plugin's soft pink fading into its soft blue."),
    ];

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
        NeuroStyle.Section("Opening", string.Empty, NeuroStyle.Choice);
        var ui = _configuration.UISettings;
        var builder = _pluginInterface.UiBuilder;
        Setting("Open when the game starts", "You can always open it with /neuro, /neurobone or /nbe.", ui.OpenWindowAtStart, on => ui.OpenWindowAtStart = on);
        Pick("Start page", "The page this window opens on.", MainWindow.StartPages.Select(p => (p.Page, p.Name, string.Empty)).ToList(), ui.StartPage, page => ui.StartPage = page);
        NeuroStyle.Section("Hide this window", string.Empty, NeuroStyle.Choice);
        Hide("In cutscenes", ui.HideWindowInCutscene, on => (ui.HideWindowInCutscene, builder.DisableCutsceneUiHide) = (on, !on));
        Hide("In GPose", ui.HideWindowInGPose, on => (ui.HideWindowInGPose, builder.DisableGposeUiHide) = (on, !on));
        Hide("When I hide the game's own windows", ui.HideWindowWhenUiHidden, on => (ui.HideWindowWhenUiHidden, builder.DisableUserUiHide) = (on, !on));
        Im.Line.Spacing();
    }

    private void Hide(string name, bool on, Action<bool> set)
    {
        if (!NeuroStyle.Switch(name, string.Empty, ref on))
            return;

        set(on);
        _configuration.Save();
    }

    private static readonly (bool Inches, string Name, string Help)[] RulerUnits = [(false, "Centimeters", string.Empty), (true, "Feet and inches", string.Empty)];

    private void DrawEditing()
    {
        var ui = _configuration.UISettings;
        var editor = _configuration.EditorConfiguration;
        Setting("Always start editing on my own character", "Off: bone editing starts on the last character you picked.", editor.PreviewOnCurrentCharacter, on => editor.PreviewOnCurrentCharacter = on);
        Pick("Ruler", "What the ruler next to the body counts in.", RulerUnits, editor.RulerInInches, inches => BodyGuide.Imperial = editor.RulerInInches = inches);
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
