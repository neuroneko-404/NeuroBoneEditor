using NeuroBoneEditor.Profiles.Data;
using Dalamud.Plugin;
using Newtonsoft.Json;

namespace NeuroBoneEditor.Profiles;

public sealed class NeuroPreset
{
    public string Name { get; set; } = "New preset";
    public Guid ProfileId { get; set; }
    public Guid DesignId { get; set; }
    public Guid CollectionId { get; set; }

    /// <summary>The Honorific title as Honorific gave it, or empty for none.</summary>
    public string TitleData { get; set; } = string.Empty;

    /// <summary>A Moodles preset or a single moodle.</summary>
    public Guid MoodleId { get; set; }

    /// <summary>A Loci preset or a single status.</summary>
    public Guid LociId { get; set; }

    /// <summary>A preset of the Sculpt tab, or <see cref="NoSculpt"/> to take the sculpt off.</summary>
    public Guid SculptId { get; set; }

    /// <summary>Saved clothes of the Sculpt tab, or only <see cref="NoSculpt"/> to take them off.</summary>
    public List<Guid> ClothesIds { get; set; } = new();

    public static readonly Guid NoSculpt = new("5c0197a0-0000-4000-8000-000000000001");

    [JsonIgnore]
    public int LinkCount
        => new[] { ProfileId, DesignId, CollectionId, MoodleId, LociId, SculptId }.Count(id => id != Guid.Empty) + (string.IsNullOrEmpty(TitleData) ? 0 : 1) + ClothesIds.Count;

    public NeuroPreset Copy()
    {
        var copy = (NeuroPreset)MemberwiseClone();
        copy.ClothesIds = ClothesIds.ToList();
        copy.Name += " (copy)";
        return copy;
    }
}

/// <summary>The NeuroLink presets, shared by the NeuroLink tab and the right-click menu of the profiles.</summary>
public sealed class NeuroPresetStore
{
    private readonly Logger _logger;
    private readonly string _savePath;

    public readonly List<NeuroPreset> Presets = new();

    /// <summary>The preset opened in the NeuroLink tab.</summary>
    public NeuroPreset? Selected { get; set; }

    public NeuroPresetStore(IDalamudPluginInterface pi, Logger logger)
    {
        _logger = logger;
        _savePath = Path.Combine(pi.GetPluginConfigDirectory(), "neurolink.json");
        Load();
        Selected = Presets.FirstOrDefault();
    }

    public NeuroPreset Add(NeuroPreset preset)
    {
        Presets.Add(preset);
        Selected = preset;
        Save();
        return preset;
    }

    public void Remove(NeuroPreset preset)
    {
        var index = Presets.IndexOf(preset);
        if (index < 0)
            return;

        Presets.RemoveAt(index);
        if (Selected == preset)
            Selected = Presets.Count == 0 ? null : Presets[Math.Min(index, Presets.Count - 1)];
        Save();
    }

    public void SetProfile(NeuroPreset preset, Profile profile)
    {
        preset.ProfileId = profile.UniqueId;
        Selected = preset;
        Save();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_savePath))
                return;

            var loaded = JsonConvert.DeserializeObject<List<NeuroPreset>>(File.ReadAllText(_savePath));
            if (loaded != null)
                Presets.AddRange(loaded);
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not load NeuroLink presets: {ex}");
        }
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(_savePath, JsonConvert.SerializeObject(Presets, Formatting.Indented));
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not save NeuroLink presets: {ex}");
        }
    }
}
