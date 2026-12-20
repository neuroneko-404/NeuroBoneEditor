using Dalamud.Plugin;
using Newtonsoft.Json;
using NeuroBoneEditor.Profiles;

namespace NeuroBoneEditor.Features.Sculpt;

/// <summary>One mod with the shape and place its clothes were given.</summary>
public sealed class ClothesPreset
{
    public int Version { get; set; } = 1;
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "My clothes";
    public SculptItem Item { get; set; } = new();

    /// <summary>The body these clothes are fitted to. Null for the body of the character.</summary>
    public FitBody? Body { get; set; }
}

/// <summary>The saved clothes: one file each in their own "clothes" folder, apart from the sculpts of the skin.</summary>
public sealed class ClothesStore
{
    private readonly Logger _logger;
    private readonly string _folder;

    public List<ClothesPreset> Presets { get; } = new();

    public ClothesStore(IDalamudPluginInterface pi, Logger logger, SculptPresetStore sculpts, NeuroPresetStore links)
    {
        _logger = logger;
        _folder = Path.Combine(pi.GetPluginConfigDirectory(), "clothes");
        Load();
        TakeFromSculpts(sculpts, links);
    }

    public ClothesPreset? Find(Guid id)
        => id == Guid.Empty ? null : Presets.FirstOrDefault(p => p.Id == id);

    public ClothesPreset Add(string name, SculptItem item)
    {
        var free = name;
        for (var i = 2; Presets.Any(p => p.Name == free); i++)
            free = $"{name} {i}";

        var preset = new ClothesPreset { Name = free, Item = item };
        Presets.Add(preset);
        Save(preset);
        return preset;
    }

    public bool Remove(ClothesPreset preset)
    {
        try
        {
            File.Delete(FileOf(preset));
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not delete the saved clothes: {ex}");
            return false;
        }

        Presets.Remove(preset);
        return true;
    }

    public bool Save(ClothesPreset preset)
        => SculptPresetStore.Write(_logger, FileOf(preset), preset);

    private string FileOf(ClothesPreset preset)
        => Path.Combine(_folder, $"{preset.Id}.json");

    private void Load()
    {
        try
        {
            Directory.CreateDirectory(_folder);
            foreach (var file in Directory.EnumerateFiles(_folder, "*.json"))
            {
                try
                {
                    if (JsonConvert.DeserializeObject<ClothesPreset>(File.ReadAllText(file)) is { Item: not null } preset)
                        Presets.Add(preset);
                }
                catch (Exception ex)
                {
                    // Left where it is, so it can still be rescued by hand.
                    _logger.Error($"Could not load the clothes {Path.GetFileName(file)}: {ex}");
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not load the saved clothes: {ex}");
        }

        Presets.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>In version 0.1.1.6 moved clothes were part of the sculpt of the skin. Those get files of their own.</summary>
    private void TakeFromSculpts(SculptPresetStore sculpts, NeuroPresetStore links)
    {
        var settings = sculpts.Settings;
        var linked = false;
        foreach (var sculpt in sculpts.Presets.Where(s => s.Items.Count > 0).ToList())
        {
            try
            {
                sculpts.KeepCopy(sculpt);
                var taken = sculpt.Items.Where(i => i.Places.Count > 0).Select(i => Add($"{i.Name} ({sculpt.Name})", i.Copy()).Id).ToList();
                if (taken.Any(id => !File.Exists(FileOf(Find(id)!))))
                    continue;

                sculpt.Items.Clear();
                sculpts.Save(sculpt);
                if (settings.Selected == sculpt.Id)
                    settings.OpenClothes.AddRange(taken);
                if (settings.Shown == sculpt.Id)
                    settings.ShownClothes.AddRange(taken);
                foreach (var link in links.Presets.Where(l => l.SculptId == sculpt.Id))
                {
                    link.ClothesIds.AddRange(taken);
                    linked = true;
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"Could not give the clothes of {sculpt.Name} their own files: {ex}");
            }
        }

        sculpts.SaveSettings();
        if (linked)
            links.Save();
    }
}
