using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NeuroBoneEditor.Profiles;

/// <summary>
/// Copies the presets of Dynamic Bridge into NeuroLink. Its own file is only read. Every preset is copied once:
/// later changes here stay, and what is deleted here stays gone.
/// </summary>
public static class DynamicBridgeImport
{
    public const string GroupRoot = "Dynamic Bridge";

    /// <param name="configs">The folder in which all plugins save.</param>
    public static string SourceFile(string configs)
        => Path.Combine(configs, "DynamicBridge", "DefaultConfig.json");

    /// <param name="done">What was copied before, and what was linked in it. New ones are added to it.</param>
    public static List<NeuroPreset> Read(string file, Dictionary<string, string> done)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var text = new StreamReader(stream);
        using var reader = new JsonTextReader(text) { DateParseHandling = DateParseHandling.None };
        var data = JObject.Load(reader);

        var titlesOn = data.Value<bool?>("EnableHonorific") ?? false;
        var moodlesOn = data.Value<bool?>("EnableMoodles") ?? false;
        var all = new List<(string Key, string Links, NeuroPreset Preset)>();
        var seen = new Dictionary<string, int>();

        void Take(JObject? source, string group, string fallbackName)
        {
            if (source == null)
                return;

            var name = source.Value<string>("Name")?.Trim() ?? string.Empty;
            if (fallbackName.Length > 0)
                name = fallbackName;

            var preset = Convert(source, titlesOn, moodlesOn);
            if (preset == null)
                return;

            // They have no ID, so they are told apart by their place, name and number.
            var key = $"{group}/{name}";
            var number = seen[key] = seen.GetValueOrDefault(key) + 1;
            preset.Name = name.Length == 0 ? "(no name)" : name;
            preset.Group = group;
            all.Add(($"{key}#{number}", Links(source), preset));
        }

        foreach (var profile in Objects(data["ProfilesL"]).Append(data["GlobalProfile"] as JObject).OfType<JObject>())
        {
            var profileName = profile.Value<string>("Name")?.Trim() is { Length: > 0 } given ? given : "(no name)";
            var group = $"{GroupRoot}/{profileName.Replace('/', '-')}";
            foreach (var preset in Objects(profile["Presets"]))
                Take(preset, group, string.Empty);

            foreach (var folder in Objects(profile["PresetsFolders"]))
            {
                var folderName = folder.Value<string>("Name")?.Trim() is { Length: > 0 } called ? called : "(no name)";
                foreach (var preset in Objects(folder["Presets"]))
                    Take(preset, $"{group}/{folderName.Replace('/', '-')}", string.Empty);
            }

            Take(profile["FallbackPreset"] as JObject, group, "Fallback look");
        }

        // One that was renamed or moved there is not new: its old place is gone, and it still links the same things.
        var keys = all.Select(a => a.Key).ToHashSet();
        var gone = done.Where(d => !keys.Contains(d.Key)).ToList();
        var found = new List<NeuroPreset>();
        foreach (var (key, links, preset) in all.Where(a => !done.ContainsKey(a.Key)).ToList())
        {
            var old = gone.FindIndex(g => g.Value == links);
            if (old >= 0)
            {
                done.Remove(gone[old].Key);
                gone.RemoveAt(old);
            }
            else
            {
                found.Add(preset);
            }

            done[key] = links;
        }

        return found;
    }

    private static string Links(JObject source)
        => string.Join("|", new[] { "Glamourer", "Customize", "Penumbra", "Honorific" }.Select(k => string.Join(",", Strings(source[k])))
            .Concat(new[] { "Moodles", "LociData" }.Select(k => string.Join(",", Ids(source[k])))));

    /// <returns>Null if there is nothing in it.</returns>
    private static NeuroPreset? Convert(JObject source, bool titlesOn, bool moodlesOn)
    {
        var preset = new NeuroPreset();
        var notes = new List<string>();

        var designs = Strings(source["Glamourer"]);
        var shapes = Strings(source["Customize"]);
        var collections = Strings(source["Penumbra"]);
        var titles = Strings(source["Honorific"]);
        var moodles = Ids(source["Moodles"]);
        var loci = Ids(source["LociData"]);

        if (First(designs, "design", notes) is var design && design != Guid.Empty)
            preset.DesignIds.Add(design);
        preset.ProfileId = First(shapes, "body shape", notes);
        preset.MoodleId = moodles.FirstOrDefault();
        preset.LociId = loci.FirstOrDefault();

        // Anything but 0 is a special choice, such as using no collection at all.
        if ((source.Value<int?>("PenumbraType") ?? 0) != 0)
            notes.Add("a special Penumbra setting");
        else
            preset.WantedCollection = collections.FirstOrDefault() ?? string.Empty;
        preset.WantedTitle = titles.FirstOrDefault() ?? string.Empty;

        foreach (var (count, what) in new[] { (designs.Count, "design"), (shapes.Count, "body shape"), (collections.Count, "collection"), (titles.Count, "title"),
                     (moodles.Count, "moodle"), (loci.Count, "Loci status") })
        {
            if (count > 1)
                notes.Add($"{count - 1} more {what}{(count == 2 ? string.Empty : "s")}");
        }

        if (source["ComplexGlamourer"] is JArray { Count: > 0 } layered)
            notes.Add($"{layered.Count} layered design{(layered.Count == 1 ? string.Empty : "s")}");

        if (preset.LinkCount == 0 && notes.Count == 0)
            return null;

        // Dynamic Bridge takes these off when a preset has none.
        if (titlesOn && titles.Count == 0)
            preset.TitleData = NeuroLinkPlugins.RemoveTitle;
        if (moodlesOn && moodles.Count == 0)
            preset.MoodleId = NeuroPreset.NoMoodle;

        if (notes.Count > 0)
            preset.Note = "Not copied from Dynamic Bridge: " + string.Join(", ", notes) + ".";
        return preset;
    }

    private static Guid First(List<string> values, string what, List<string> notes)
    {
        if (values.Count == 0)
            return Guid.Empty;
        if (Guid.TryParse(values[0], out var id))
            return id;

        notes.Add($"the {what} \"{values[0]}\"");
        return Guid.Empty;
    }

    private static IEnumerable<JObject> Objects(JToken? list)
        => (list as JArray)?.OfType<JObject>() ?? [];

    private static List<string> Strings(JToken? list)
        => (list as JArray)?.Where(v => v.Type == JTokenType.String).Select(v => v.Value<string>()!).Where(v => v.Length > 0).ToList() ?? [];

    private static List<Guid> Ids(JToken? list)
        => Objects(list).Select(o => Guid.TryParse(o["Guid"]?.ToString() ?? o["GUID"]?.ToString(), out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToList();
}
