using System.Security.Cryptography;
using System.Text;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NeuroBoneEditor.Profiles;

/// <summary>Talks to Honorific, Moodles and Loci for NeuroLink. The call names and types are the ones those plugins register.</summary>
public sealed class NeuroLinkPlugins(IDalamudPluginInterface pi, Logger logger)
{
    /// <summary>Saved instead of a title: takes away a title that was set from here, so Honorific shows its own again.</summary>
    public const string RemoveTitle = "remove";

    private const string NotLoaded = "plugin not loaded";

    private static readonly string[] LociResults =
    {
        "applied", "already active", "only partly applied", "character not found", "character not found", "no longer exists in Loci",
        "no longer exists in Loci", "locked", "locked", "cannot be removed", "not allowed by Loci"
    };

    private readonly HashSet<Guid> _moodlePresets = new();
    private readonly HashSet<Guid> _lociPresets = new();

    public List<(Guid Id, string Name)> Titles { get; } = new();
    public List<(Guid Id, string Name)> Moodles { get; } = new();
    public List<(Guid Id, string Name)> Loci { get; } = new();
    public string TitleNote { get; private set; } = string.Empty;
    public string MoodleNote { get; private set; } = string.Empty;
    public string LociNote { get; private set; } = string.Empty;

    private readonly Dictionary<Guid, string> _titleData = new();

    public void Refresh(IPlayerCharacter? player)
    {
        TitleNote = Load(Titles, () =>
        {
            _titleData.Clear();
            if (player == null)
                return "your character is not loaded";

            var found = pi.GetIpcSubscriber<string, uint, JArray>("Honorific.GetCharacterTitleList")
                .InvokeFunc(player.Name.TextValue, player.HomeWorld.RowId);
            foreach (var title in found.OfType<JObject>())
            {
                var data = title.ToString(Formatting.None);
                if (!string.IsNullOrWhiteSpace(TitleName(data)) && _titleData.TryAdd(TitleId(data), data))
                    Titles.Add((TitleId(data), TitleName(data)));
            }

            var note = Titles.Count == 0 ? "no titles made for this character yet" : string.Empty;
            _titleData[TitleId(RemoveTitle)] = RemoveTitle;
            Titles.Insert(0, (TitleId(RemoveTitle), TitleName(RemoveTitle)));
            return note;
        });

        MoodleNote = Load(Moodles, () =>
        {
            _moodlePresets.Clear();
            var presets = pi.GetIpcSubscriber<List<(Guid, string)>>("Moodles.GetRegisteredProfilesV2").InvokeFunc();
            _moodlePresets.UnionWith(presets.Select(p => p.Item1));
            Moodles.AddRange(presets.Select(p => (p.Item1, "Preset: " + p.Item2)).OrderBy(p => p.Item2));
            Moodles.AddRange(pi.GetIpcSubscriber<List<(Guid, uint, string, string)>>("Moodles.GetRegisteredMoodlesV2").InvokeFunc()
                .Select(m => (m.Item1, m.Item3)).OrderBy(m => m.Item2));
            return Moodles.Count == 0 ? "nothing made yet" : string.Empty;
        });

        LociNote = Load(Loci, () =>
        {
            _lociPresets.Clear();
            var presets = pi.GetIpcSubscriber<List<(Guid, string, List<uint>, string, string)>>("Loci.GetPresetSummaryList").InvokeFunc();
            _lociPresets.UnionWith(presets.Select(p => p.Item1));
            Loci.AddRange(presets.Select(p => (p.Item1, "Preset: " + PathOr(p.Item2, p.Item4))).OrderBy(p => p.Item2));
            Loci.AddRange(pi.GetIpcSubscriber<List<(Guid, string, uint, string, string)>>("Loci.GetStatusSummaryList").InvokeFunc()
                .Select(s => (s.Item1, PathOr(s.Item2, s.Item4))).OrderBy(s => s.Item2));
            return Loci.Count == 0 ? "nothing made yet" : string.Empty;
        });
    }

    private static string PathOr(string path, string title)
        => string.IsNullOrWhiteSpace(path) ? title : path;

    private string Load(List<(Guid Id, string Name)> list, Func<string> load)
    {
        list.Clear();
        try
        {
            return load();
        }
        catch (Exception ex)
        {
            list.Clear();
            logger.Debug($"NeuroLink could not read a plugin: {ex.Message}");
            return NotLoaded;
        }
    }

    /// <summary>Titles have no ID of their own, so one is made from their content.</summary>
    public static Guid TitleId(string data)
        => data.Length == 0 ? Guid.Empty : new Guid(MD5.HashData(Encoding.UTF8.GetBytes(data)));

    public static string TitleName(string data)
    {
        if (data.Length == 0)
            return "(none)";
        if (data == RemoveTitle)
            return "(remove the NeuroLink title)";

        try
        {
            return JObject.Parse(data).Value<string>("Title") ?? string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    public string TitleData(Guid id)
        => _titleData.GetValueOrDefault(id, string.Empty);

    public string ApplyTitle(int index, string data)
    {
        if (data == RemoveTitle)
            pi.GetIpcSubscriber<int, object>("Honorific.ClearCharacterTitle").InvokeAction(index);
        else
            pi.GetIpcSubscriber<int, string, object>("Honorific.SetCharacterTitle").InvokeAction(index, data);
        return data == RemoveTitle ? "title removed" : "title set";
    }

    /// <summary>Moodles gives no answer, so this can only say that it was asked.</summary>
    public string ApplyMoodle(IPlayerCharacter player, Guid id, IEnumerable<Guid> others)
    {
        if (Moodles.All(m => m.Id != id))
            return MoodleNote == NotLoaded ? NotLoaded : "no longer exists in Moodles";

        foreach (var other in others.Where(o => Moodles.Any(m => m.Id == o)))
        {
            pi.GetIpcSubscriber<Guid, IPlayerCharacter, object>(_moodlePresets.Contains(other) ? "Moodles.RemovePresetByPlayerV2" : "Moodles.RemoveMoodleByPlayerV2")
                .InvokeAction(other, player);
        }

        pi.GetIpcSubscriber<Guid, IPlayerCharacter, object>(_moodlePresets.Contains(id) ? "Moodles.ApplyPresetByPlayerV2" : "Moodles.AddOrUpdateMoodleByPlayerV2")
            .InvokeAction(id, player);
        return "sent";
    }

    public string ApplyLoci(Guid id, IEnumerable<Guid> others)
    {
        foreach (var other in others)
            pi.GetIpcSubscriber<Guid, uint, int>(_lociPresets.Contains(other) ? "Loci.RemovePreset" : "Loci.RemoveStatus").InvokeFunc(other, 0);

        var result = pi.GetIpcSubscriber<Guid, uint, int>(_lociPresets.Contains(id) ? "Loci.ApplyPreset" : "Loci.ApplyStatus").InvokeFunc(id, 0);
        return result >= 0 && result < LociResults.Length ? LociResults[result] : $"failed ({result})";
    }
}
