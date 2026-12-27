using NeuroBoneEditor.UI.Windows.MainWindow;
using NeuroBoneEditor.Configuration.Services;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Core.Services;
using NeuroBoneEditor.UI.Windows;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Configuration;
using Dalamud.Interface.ImGuiNotification;
using Newtonsoft.Json;
using Penumbra.GameData.Actors;
using ErrorEventArgs = Newtonsoft.Json.Serialization.ErrorEventArgs;

namespace NeuroBoneEditor.Configuration.Data;

/// <summary>All settings. They are saved by these names, so renaming one loses it for everyone.</summary>
[Serializable]
public class PluginConfiguration : IPluginConfiguration, ISavable
{
    public const int CurrentVersion = Constants.ConfigurationVersion;

    public int Version { get; set; } = CurrentVersion;

    public bool PluginEnabled { get; set; } = true;

    public bool DebuggingModeEnabled { get; set; }

    /// <summary>
    /// Id of the default profile applied to all characters without any profile. Can be set to Empty to disable this feature.
    /// </summary>
    public Guid DefaultProfile { get; set; } = Guid.Empty;

    /// <summary>
    /// Id of the profile applied to any character user logins with. Can be set to Empty to disable this feature.
    /// </summary>
    public Guid DefaultLocalPlayerProfile { get; set; } = Guid.Empty;

    [Serializable]
    public class ChangelogSettingsEntries
    {
        public int LastSeenVersion { get; set; } = NeuroChangeLog.LastChangelogVersion;
        public ChangeLogDisplayType ChangeLogDisplayType { get; set; } = ChangeLogDisplayType.New;
    }

    public ChangelogSettingsEntries ChangelogSettings { get; set; } = new();

    [Serializable]
    public class UISettingsEntries
    {
        public DoubleModifier DeleteModifier { get; set; } = new(ModifierHotkey.Control, ModifierHotkey.Shift);

        /// <summary>Delete buttons work on the first click, without asking once more or needing keys held.</summary>
        /// <remarks>Kept in <see cref="NeuroStyle"/>, so every delete button knows it, also right after loading.</remarks>
        public bool DeleteWithoutAsking
        {
            get => NeuroStyle.DeleteWithoutAsking;
            set => NeuroStyle.DeleteWithoutAsking = value;
        }

        /// <summary>Whether a delete button that needs keys held may delete now.</summary>
        public bool MayDelete()
            => DeleteWithoutAsking || DeleteModifier.IsActive();

        /// <summary>Keep the dark look of the plugin, whatever theme Dalamud has. Off: follow that theme.</summary>
        /// <remarks>Kept in <see cref="NeuroTheme"/>, where every color comes from.</remarks>
        public bool OwnColors
        {
            get => NeuroTheme.OwnColors;
            set => NeuroTheme.OwnColors = value;
        }

        public bool FoldersDefaultOpen { get; set; } = true;

        public bool OpenWindowAtStart { get; set; } = false;

        /// <summary>The page the window opens on. None: the page that was open last.</summary>
        public MainTabType StartPage { get; set; } = MainTabType.NeuroLink;

        /// <summary>The page that was open last, also after the game closed.</summary>
        public MainTabType LastPage { get; set; } = MainTabType.NeuroLink;

        /// <summary>The menu on the left shows only pictures.</summary>
        public bool SmallMenu { get; set; }

        public bool HideWindowInCutscene { get; set; } = true;

        public bool HideWindowWhenUiHidden { get; set; } = true;

        public bool HideWindowInGPose { get; set; } = false;

        public bool IncognitoMode { get; set; } = false;

        public List<string> ViewedMessageWindows { get; set; } = new();

        /// <summary>New functions that were on the screen once, so the menu has no dot for them any more.</summary>
        public HashSet<string> SeenNews { get; set; } = new();

        /// <summary>The parts of a page that are folded away.</summary>
        public HashSet<string> FoldedSections { get; set; } = new();

        /// <summary>How the 3D views show models: 0 is smooth, and every step more has fewer triangles.</summary>
        public int PolygonLook { get; set; }
    }

    public UISettingsEntries UISettings { get; set; } = new();

    [Serializable]
    public class EditorConfigurationEntries
    {
        /// <summary>
        /// Off: the root bone is not in the editor, and own templates can not move it. Its size always counts.
        /// </summary>
        public bool RootPositionEditingEnabled { get; set; } = false;

        public bool ShowLiveBones { get; set; } = true;

        public bool BoneMirroringEnabled { get; set; } = false;

        [JsonConverter(typeof(ActorIdentifierJsonConverter))]

        public ActorIdentifier PreviewCharacter { get; set; } = ActorIdentifier.Invalid;

        public int EditorValuesPrecision { get; set; } = 3;

        public BoneAttribute EditorMode { get; set; } = BoneAttribute.Position;

        /// <summary>
        /// Start every editing session on the character being played instead of the last picked one.
        /// </summary>
        public bool PreviewOnCurrentCharacter { get; set; } = true;

        public HashSet<string> FavoriteBones { get; set; } = new();

        /// <summary>
        /// Bone groups whose dots are hidden in the 3D view of the creator. Null until the user changes it.
        /// The defaults are not set here: loading adds to an existing list, which would hide them again every time.
        /// </summary>
        public HashSet<string>? HiddenBoneDots { get; set; }

        /// <summary>The group with the roots and eye sockets came later. It is hidden once for everyone who already had a filter.</summary>
        public bool RootDotsHiddenOnce { get; set; }

        /// <summary>The circle and square behind the Vitruvian Man pose.</summary>
        public bool ShowPerfectFrame { get; set; } = true;

        /// <summary>The Vitruvian Man in the pose menu has the raised arms and spread legs in front, and the straight ones faint behind them.</summary>
        public bool SpreadInFront { get; set; }

        /// <summary>The ruler next to the body in the 3D view.</summary>
        public bool ShowRuler { get; set; }

        /// <summary>The ruler counts in feet and inches in place of centimeters.</summary>
        public bool RulerInInches { get; set; }

        // These two and the next three are only for the dev build until about 1.0. Everybody else has them the way they start here: see ColorNow and below.

        /// <summary>NeuroLink, the templates, the profiles and the bone editor show the real colors and textures, and not a grey body.</summary>
        public bool LookInColor { get; set; }

        /// <summary>Those use the largest textures there are, which takes a lot of memory.</summary>
        public bool LookInFullDetail { get; set; }

        /// <summary>The 3D view is drawn on the graphics card, and not by the processor.</summary>
        public bool DrawOnCard { get; set; }

        /// <summary>The studio box behind the body in the previews: 0 the plugin's dark, 5 grey that gets darker downwards, 6 purple night, 7 pink to blue. Other numbers show the dark one.</summary>
        public int PreviewStudio { get; set; }

        // Cotton candy (7) is for the dev build for good.
        [JsonIgnore]
        public int StudioNow
            => PreviewStudio == 7 && !Core.Helpers.VersionHelper.IsDev ? 0 : PreviewStudio;

        /// <summary>Whether that box is a light one, which needs dark letters or edges on it.</summary>
        [JsonIgnore]
        public bool StudioIsLight
            => StudioNow == 7;

        /// <summary>How the body stands in the preview of NeuroLink.</summary>
        public LookStance LookStance { get; set; } = LookStance.TakeTurns;

        /// <summary>Whether the circle and square are behind the body in the preview of NeuroLink.</summary>
        public bool LookCircle { get; set; } = true;

        /// <summary>Whether the ruler is next to the body in the preview of NeuroLink.</summary>
        public bool LookRuler { get; set; }

        /// <summary>Whether the preview of NeuroLink wears its clothes.</summary>
        public bool LookClothes { get; set; } = true;

        [JsonIgnore]
        public bool ColorNow
            => LookInColor;

        [JsonIgnore]
        public LookStance StanceNow
            => LookStance;

        [JsonIgnore]
        public bool CircleNow
            => LookCircle;

        [JsonIgnore]
        public bool RulerNow
            => LookRuler;


        /// <summary>The soles of the player's own character always touch the ground, through Simple Heels.</summary>
        public bool FeetOnGround { get; set; }
    }

    public EditorConfigurationEntries EditorConfiguration { get; set; } = new();

    [Serializable]
    public class CommandSettingsEntries
    {
        public bool PrintSuccessMessages { get; set; } = true;
    }

    public CommandSettingsEntries CommandSettings { get; set; } = new();

    [Serializable]
    public class ProfileApplicationSettingsEntries
    {
        public bool ApplyInCharacterWindow { get; set; } = true;
        public bool ApplyInTryOn { get; set; } = true;
        public bool ApplyInCards { get; set; } = true;
        public bool ApplyInInspect { get; set; } = true;
        public bool ApplyInLobby { get; set; } = true;
    }

    public ProfileApplicationSettingsEntries ProfileApplicationSettings { get; set; } = new();

    [Serializable]
    public class IntegrationSettingsEntries
    {
        public bool PenumbraPCPIntegrationEnabled { get; set; } = true;

        /// <summary>Keep Neuro Sync Helper on, so Lightless sends and shows body shapes.</summary>
        public bool LightlessHelperEnabled { get; set; } = true;

        /// <summary>Customize+ stays on next to this plugin, in place of Neuro Sync Helper. This plugin still gives the answers.</summary>
        public bool LightlessWithCustomizePlus { get; set; }

        /// <summary>The start of the game in which the steps for Lightless were shown last, so they show once every start.</summary>
        public long LightlessStepsShownIn { get; set; }
    }

    public IntegrationSettingsEntries IntegrationSettings { get; set; } = new();

    [JsonConverter(typeof(SortModeConverter))]
    [JsonProperty(Order = int.MaxValue)]
    public ISortMode SortMode { get; set; } = ISortMode.FoldersFirst;

    [JsonIgnore]
    public LunaUiConfiguration LunaUiConfiguration { get; internal set; }

    [JsonIgnore]
    private readonly SaveService _saveService;

    [JsonIgnore]
    private readonly MessageService _messageService;

    public PluginConfiguration(
        SaveService saveService,
        MessageService messageService,
        ConfigurationMigrator migrator,
        LunaUiConfiguration lunaUiConfiguration)
    {
        _saveService = saveService;
        _messageService = messageService;
        LunaUiConfiguration = lunaUiConfiguration;

        Load(migrator);
    }

    public void Load(ConfigurationMigrator migrator)
    {
        static void HandleDeserializationError(object? sender, ErrorEventArgs errorArgs)
        {
            NeuroBoneEditor.Logger.Error(
                $"Error parsing configuration at {errorArgs.ErrorContext.Path}, using default or migrating:\n{errorArgs.ErrorContext.Error}");
            errorArgs.ErrorContext.Handled = true;
        }

        if (!File.Exists(_saveService.FileNames.ConfigurationFile))
            return;

        try
        {
            var text = File.ReadAllText(_saveService.FileNames.ConfigurationFile);
            JsonConvert.PopulateObject(text, this, new JsonSerializerSettings
            {
                Error = HandleDeserializationError,
                Converters = new List<JsonConverter> { new ActorIdentifierJsonConverter() }
            });
        }
        catch (Exception ex)
        {
            _messageService.NotificationMessage(ex,
                "Error reading configuration, reverting to default.\nYou may be able to restore your configuration using the rolling backups in the XIVLauncher/backups/NeuroBoneEditor directory.",
                "Error reading configuration", NotificationType.Error);
        }

        migrator.Migrate(this);
    }

    public string ToFilePath(FilenameService fileNames)
        => fileNames.ConfigurationFile;

    public void Save(Stream stream)
    {
        //todo: replace with Utf8JsonWriter
        using var writer = new StreamWriter(stream, null, -1, true); //stream should be left open as per luna docs
        using var jWriter = new JsonTextWriter(writer);
        jWriter.Formatting = Formatting.Indented;
        var serializer = new JsonSerializer { Formatting = Formatting.Indented };
        serializer.Serialize(jWriter, this);
    }

    public void Save()
        => _saveService.DelaySave(this);

    /// <summary> Convert SortMode Types to their name. </summary>
    private class SortModeConverter : JsonConverter<ISortMode>
    {
        public override void WriteJson(JsonWriter writer, ISortMode? value, JsonSerializer serializer)
        {
            value ??= ISortMode.FoldersFirst;
            serializer.Serialize(writer, value.GetType().Name);
        }

        public override ISortMode ReadJson(JsonReader reader, Type objectType, ISortMode? existingValue, bool hasExistingValue,
            JsonSerializer serializer)
        {
            if (serializer.Deserialize<string>(reader) is { } name)
                return ISortMode.Valid.GetValueOrDefault(name, existingValue ?? ISortMode.FoldersFirst);

            return existingValue ?? ISortMode.FoldersFirst;
        }
    }
}
