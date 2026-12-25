using NeuroBoneEditor.Profiles.Data;
using Dalamud.Plugin;
using Newtonsoft.Json;

namespace NeuroBoneEditor.Profiles;

/// <summary>One preset of NeuroLink: everything it puts on.</summary>
public sealed class NeuroPreset
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "New preset";

    /// <summary>The folder it is in, with / between folders. Empty for none.</summary>
    public string Group { get; set; } = string.Empty;

    public Guid ProfileId { get; set; }

    /// <summary>Glamourer designs, put on in this order. A later one covers what an earlier one changed.</summary>
    public List<Guid> DesignIds { get; set; } = new();

    /// <summary>Only in files of version 0.1.1.9 and older, which had one design.</summary>
    public Guid DesignId
    {
        set
        {
            if (value != Guid.Empty && !DesignIds.Contains(value))
                DesignIds.Insert(0, value);
        }
    }

    public Guid CollectionId { get; set; }

    /// <summary>A collection that is only known by name. Becomes <see cref="CollectionId"/> once Penumbra was asked.</summary>
    public string WantedCollection { get; set; } = string.Empty;

    /// <summary>The Honorific title as Honorific gave it, or empty for none.</summary>
    public string TitleData { get; set; } = string.Empty;

    /// <summary>A title that is only known by name. Becomes <see cref="TitleData"/> once Honorific was asked.</summary>
    public string WantedTitle { get; set; } = string.Empty;

    /// <summary>A Moodles preset or a single moodle, or <see cref="NoMoodle"/> to take off what other presets put on.</summary>
    public Guid MoodleId { get; set; }

    /// <summary>A Loci preset or a single status.</summary>
    public Guid LociId { get; set; }

    /// <summary>The name of a camera preset of Cammy, or empty for none.</summary>
    public string CameraPreset { get; set; } = string.Empty;

    /// <summary>A preset of the Sculpt tab, or <see cref="NoSculpt"/> to take the sculpt off.</summary>
    public Guid SculptId { get; set; }


    /// <summary>The standing idle to start in, from 0 to 6, or null to leave it as it is.</summary>
    public int? Idle { get; set; }

    /// <summary>What could not be copied from another plugin.</summary>
    public string Note { get; set; } = string.Empty;

    public static readonly Guid NoSculpt = new("5c0197a0-0000-4000-8000-000000000001");
    public static readonly Guid NoMoodle = new("5c0197a0-0000-4000-8000-000000000002");

    /// <summary>Still in the folders that were copied from Dynamic Bridge.</summary>
    [JsonIgnore]
    public bool IsCopied
        => NeuroPresetStore.IsIn(Group, DynamicBridgeImport.GroupRoot);

    [JsonIgnore]
    public int LinkCount
        => new[] { ProfileId, MoodleId, LociId, SculptId }.Count(id => id != Guid.Empty)
            + (CollectionId != Guid.Empty || !string.IsNullOrEmpty(WantedCollection) ? 1 : 0)
            + (string.IsNullOrEmpty(TitleData) && string.IsNullOrEmpty(WantedTitle) ? 0 : 1) + (string.IsNullOrEmpty(CameraPreset) ? 0 : 1) + (Idle == null ? 0 : 1) + DesignIds.Count;

    public NeuroPreset Copy()
    {
        var copy = (NeuroPreset)MemberwiseClone();
        copy.Id = Guid.NewGuid();
        copy.DesignIds = DesignIds.ToList();
        copy.Name += " (copy)";
        return copy;
    }
}

/// <summary>What NeuroLink remembers besides the presets.</summary>
public sealed class NeuroLinkSettings
{
    /// <summary>The preset to put on at login, for each character by its content ID.</summary>
    public Dictionary<ulong, Guid> AtLogin { get; set; } = new();

    /// <summary>The groups of the list that are unfolded.</summary>
    public HashSet<string> OpenGroups { get; set; } = new();

    /// <summary>Folders that were made by hand. They stay in the list without a preset in them.</summary>
    public HashSet<string> Folders { get; set; } = new();
}

/// <summary>The NeuroLink presets, shared by the NeuroLink tab and the right-click menu of the profiles.</summary>
public sealed class NeuroPresetStore
{
    private readonly Logger _logger;
    private readonly string _savePath;
    private readonly string _settingsPath;
    private readonly string _importedPath;
    private readonly string _bridgeFile;

    // After a file could not be read, saving would wipe what is still in it.
    private bool _locked;

    /// <summary>The saved presets could not be read. Nothing is saved then, so they can still be rescued.</summary>
    public bool IsDamaged
        => _locked;

    public readonly List<NeuroPreset> Presets = new();

    public NeuroLinkSettings Settings { get; private set; } = new();

    /// <summary>The preset opened in the NeuroLink tab.</summary>
    public NeuroPreset? Selected { get; set; }

    public bool HasDynamicBridge
        => File.Exists(_bridgeFile);

    /// <summary>Reads the presets and settings.</summary>
    public NeuroPresetStore(IDalamudPluginInterface pi, Logger logger)
    {
        _logger = logger;
        var directory = pi.GetPluginConfigDirectory();
        _savePath = Path.Combine(directory, "neurolink.json");
        _settingsPath = Path.Combine(directory, "neurolink_settings.json");
        _importedPath = Path.Combine(directory, "imported_from_dynamicbridge.json");
        _bridgeFile = DynamicBridgeImport.SourceFile(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(directory)) ?? directory);
        Load();
        CopyDynamicBridge();
        Selected = Presets.FirstOrDefault();
    }

    /// <summary>Copies the presets of Dynamic Bridge that were not copied before.</summary>
    /// <returns>What to tell the user.</returns>
    public string CopyDynamicBridge()
    {
        if (_locked)
            return "Your NeuroLink presets could not be read, so nothing is copied.";
        if (!HasDynamicBridge)
            return "Dynamic Bridge has no saved presets here.";

        try
        {
            var done = File.Exists(_importedPath)
                ? JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(_importedPath)) ?? []
                : new Dictionary<string, string>();
            var found = DynamicBridgeImport.Read(_bridgeFile, done);
            if (found.Count == 0)
            {
                Write(_importedPath, done);
                return "No new presets in Dynamic Bridge. You already have them all.";
            }

            foreach (var preset in found)
                preset.Id = Guid.NewGuid();
            Presets.AddRange(found);
            Write(_savePath, Presets);
            Write(_importedPath, done);
            _logger.Information($"Copied {found.Count} presets from Dynamic Bridge.");
            return $"Copied {found.Count} presets from Dynamic Bridge.";
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not copy the presets of Dynamic Bridge: {ex}");
            return "Could not copy the presets of Dynamic Bridge, see the log.";
        }
    }

    /// <summary>The preset to put on when this character logs in.</summary>
    public NeuroPreset? AtLogin(ulong character)
        => character != 0 && Settings.AtLogin.TryGetValue(character, out var id) ? Presets.FirstOrDefault(p => p.Id == id) : null;

    public void SetAtLogin(ulong character, NeuroPreset? preset)
    {
        if (character == 0)
            return;

        if (preset == null)
            Settings.AtLogin.Remove(character);
        else
            Settings.AtLogin[character] = preset.Id;
        SaveSettings();
    }

    public NeuroPreset Add(NeuroPreset preset)
    {
        if (preset.Id == Guid.Empty)
            preset.Id = Guid.NewGuid();
        Presets.Add(preset);
        Selected = preset;
        Save();
        return preset;
    }

    /// <summary>Deletes a preset, and picks the one next to it.</summary>
    public void Remove(NeuroPreset preset)
    {
        var index = Presets.IndexOf(preset);
        if (index < 0)
            return;

        Presets.RemoveAt(index);
        if (Selected == preset)
            Selected = Presets.Count == 0 ? null : Presets[Math.Min(index, Presets.Count - 1)];
        Save();

        foreach (var character in Settings.AtLogin.Where(p => p.Value == preset.Id).Select(p => p.Key).ToList())
            SetAtLogin(character, null);
    }

    /// <summary>Whether a folder is this one, or somewhere in it.</summary>
    public static bool IsIn(string group, string folder)
        => group == folder || group.StartsWith(folder + "/", StringComparison.Ordinal);

    /// <summary>Puts a preset in a folder.</summary>
    /// <param name="before">The preset it goes above, or null for the end.</param>
    public void Move(NeuroPreset preset, string group, NeuroPreset? before = null)
    {
        if (preset == before || !Presets.Remove(preset))
            return;

        preset.Group = group;
        var index = before == null ? -1 : Presets.IndexOf(before);
        Presets.Insert(index < 0 ? Presets.Count : index, preset);
        Open(group);
        Save();
    }

    /// <summary>Gives a folder another name or place. All that is in it goes along.</summary>
    /// <param name="to">The whole new path. Empty puts the presets outside all folders.</param>
    public void MoveFolder(string folder, string to)
    {
        // Not into itself.
        if (folder.Length == 0 || IsIn(to, folder))
            return;

        string Moved(string group)
            => to.Length == 0 ? group[folder.Length..].TrimStart('/') : to + group[folder.Length..];

        foreach (var preset in Presets.Where(p => IsIn(p.Group, folder)))
            preset.Group = Moved(preset.Group);
        Settings.OpenGroups = Settings.OpenGroups.Select(g => IsIn(g, folder) ? Moved(g) : g).Where(g => g.Length > 0).ToHashSet();
        Settings.Folders = Settings.Folders.Select(g => IsIn(g, folder) ? Moved(g) : g).Where(g => g.Length > 0).ToHashSet();
        Open(to);
        Save();
    }

    /// <summary>Deletes a folder with every preset in it. The list as it was stays next to the save file.</summary>
    public void RemoveFolder(string folder)
    {
        if (folder.Length == 0 || _locked)
            return;

        try
        {
            if (File.Exists(_savePath))
                File.Copy(_savePath, _savePath + ".before-delete", true);
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not make a backup of the NeuroLink presets, so the folder is not deleted: {ex}");
            return;
        }

        var gone = Presets.Where(p => IsIn(p.Group, folder)).ToList();
        Presets.RemoveAll(gone.Contains);
        if (Selected != null && gone.Contains(Selected))
            Selected = Presets.FirstOrDefault();
        var ids = gone.Select(p => p.Id).ToHashSet();
        foreach (var character in Settings.AtLogin.Where(p => ids.Contains(p.Value)).Select(p => p.Key).ToList())
            Settings.AtLogin.Remove(character);
        Settings.OpenGroups.RemoveWhere(g => IsIn(g, folder));
        Settings.Folders.RemoveWhere(g => IsIn(g, folder));
        SaveSettings();
        Save();
    }

    /// <summary>Makes an empty folder, outside all others. One that is there already is only opened.</summary>
    public void AddFolder(string folder)
    {
        if (folder.Length == 0)
            return;

        if (!AllFolders().Contains(folder))
            Settings.Folders.Add(folder);
        Open(folder);
    }

    /// <summary>Every folder, also those that are empty or only have folders in them. "Cats" and "cats" are two folders, as in the list.</summary>
    public SortedSet<string> AllFolders()
    {
        var folders = new SortedSet<string>(Comparer<string>.Create((a, b)
            => StringComparer.OrdinalIgnoreCase.Compare(a, b) is var order and not 0 ? order : StringComparer.Ordinal.Compare(a, b)));
        foreach (var group in Presets.Select(p => p.Group).Concat(Settings.Folders).Distinct())
        {
            for (var end = group.Length; end > 0; end = group.LastIndexOf('/', end - 1))
                folders.Add(group[..end]);
        }

        return folders;
    }

    /// <summary>Unfolds a folder and those it is in, so what was put there can be seen.</summary>
    private void Open(string folder)
    {
        for (var end = folder.Length; end > 0; end = folder.LastIndexOf('/', end - 1))
            Settings.OpenGroups.Add(folder[..end]);
        SaveSettings();
    }

    public void SetProfile(NeuroPreset preset, Profile profile)
    {
        preset.ProfileId = profile.UniqueId;
        Selected = preset;
        Save();
    }

    /// <summary>Reads the presets. If the file is damaged nothing is saved any more, so it can still be repaired.</summary>
    private void Load()
    {
        try
        {
            if (File.Exists(_savePath) && JsonConvert.DeserializeObject<List<NeuroPreset>>(File.ReadAllText(_savePath)) is { } loaded)
                Presets.AddRange(loaded.Where(p => p != null));
        }
        catch (Exception ex)
        {
            _locked = true;
            _logger.Error($"Could not load NeuroLink presets, so they will not be saved either: {ex}");
        }

        // Presets of older versions have no ID yet.
        var missing = Presets.Where(p => p.Id == Guid.Empty).ToList();
        foreach (var preset in missing)
            preset.Id = Guid.NewGuid();
        if (missing.Count > 0)
            Save();

        try
        {
            if (File.Exists(_settingsPath))
                Settings = JsonConvert.DeserializeObject<NeuroLinkSettings>(File.ReadAllText(_settingsPath)) ?? new NeuroLinkSettings();
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not load the NeuroLink settings: {ex}");
            Features.Sculpt.SculptPresetStore.KeepDamaged(_logger, _settingsPath);
        }
    }

    /// <summary>Writes all presets. Does nothing if the file could not be read, see Load.</summary>
    public void Save()
    {
        if (_locked)
            return;

        try
        {
            Write(_savePath, Presets);
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not save NeuroLink presets: {ex}");
        }
    }

    public void SaveSettings()
    {
        try
        {
            Write(_settingsPath, Settings);
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not save the NeuroLink settings: {ex}");
        }
    }

    // Through a temporary file, so a crash never leaves half a file behind.
    private static void Write(string file, object data)
    {
        File.WriteAllText(file + ".tmp", JsonConvert.SerializeObject(data, Formatting.Indented));
        File.Move(file + ".tmp", file, true);
    }
}
