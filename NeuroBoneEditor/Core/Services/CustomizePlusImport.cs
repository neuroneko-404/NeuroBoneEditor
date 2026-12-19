using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NeuroBoneEditor.Core.Services;

/// <summary>
/// Copies the profiles and templates of the normal Customize+ plugin, so they show up here too.
/// Its own files are only read. Everything is copied once: later changes here stay, and what is deleted here stays gone.
/// </summary>
public static class CustomizePlusImport
{
    private const string Folder = "Customize+";

    /// <summary>Copies everything the test version CustomizePlusHB saved, the first time this runs under its own name.</summary>
    public static bool CopyOldData(string ownConfigFile, string ownDirectory)
    {
        var parent = Path.GetDirectoryName(ownConfigFile);
        if (parent == null || File.Exists(ownConfigFile))
            return false;

        var oldConfigFile = Path.Combine(parent, "CustomizePlusHB.json");
        var oldDirectory = Path.Combine(parent, "CustomizePlusHB");
        if (!File.Exists(oldConfigFile))
            return false;

        if (Directory.Exists(oldDirectory))
            foreach (var file in Directory.EnumerateFiles(oldDirectory, "*", SearchOption.AllDirectories))
            {
                var goal = Path.Combine(ownDirectory, Path.GetRelativePath(oldDirectory, file));
                Directory.CreateDirectory(Path.GetDirectoryName(goal)!);
                if (!File.Exists(goal))
                    File.Copy(file, goal);
            }

        // Last, as this file is what marks the copy as done.
        File.Copy(oldConfigFile, ownConfigFile);
        return true;
    }

    /// <summary>Has to run before the profiles and templates are loaded.</summary>
    /// <returns>How many templates and profiles were copied, and what went wrong.</returns>
    public static (int Templates, int Profiles, List<string> Problems) Run(string ownDirectory)
    {
        var problems = new List<string>();
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(ownDirectory));
        if (parent == null)
            return (0, 0, problems);

        var source = Path.Combine(parent, "CustomizePlus");
        if (!Directory.Exists(source) || string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(ownDirectory)), "CustomizePlus", StringComparison.OrdinalIgnoreCase))
            return (0, 0, problems);

        var listFile = Path.Combine(ownDirectory, "imported_from_customizeplus.json");
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(listFile))
            done.UnionWith(JsonConvert.DeserializeObject<List<string>>(File.ReadAllText(listFile)) ?? []);

        // Templates first, as the profiles point to them.
        var before = done.Count;
        var templates = CopyAll(source, ownDirectory, "templates", done, problems);
        var profiles = CopyAll(source, ownDirectory, "profiles", done, problems);
        if (done.Count > before)
            Write(listFile, JsonConvert.SerializeObject(done, Formatting.Indented));

        return (templates, profiles, problems);
    }

    private static int CopyAll(string source, string target, string kind, HashSet<string> done, List<string> problems)
    {
        var from = Path.Combine(source, kind);
        if (!Directory.Exists(from))
            return 0;

        Directory.CreateDirectory(Path.Combine(target, kind));
        var copied = 0;
        foreach (var file in Directory.EnumerateFiles(from, "*.json", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(file);
            var key = $"{kind}/{name}";
            var goal = Path.Combine(target, kind, name);
            if (done.Contains(key))
                continue;

            try
            {
                if (!File.Exists(goal))
                {
                    Write(goal, Prepare(file, kind == "profiles"));
                    ++copied;
                }

                done.Add(key);
            }
            catch (Exception ex)
            {
                // Not marked as done, so it is tried again next time.
                problems.Add($"{key}: {ex.Message}");
            }
        }

        return copied;
    }

    private static string Prepare(string file, bool isProfile)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var text = new StreamReader(stream);
        using var reader = new JsonTextReader(text) { DateParseHandling = DateParseHandling.None };
        var data = JObject.Load(reader);

        // Off at first, or they would change characters without asking.
        if (isProfile)
            data["Enabled"] = false;

        if (data["FileSystemPath"] is not JObject path)
            data["FileSystemPath"] = path = new JObject();

        var folder = path.Value<string>("Folder");
        path["Folder"] = string.IsNullOrEmpty(folder) ? Folder : $"{Folder}/{folder}";
        return data.ToString(Formatting.Indented);
    }

    // Through a temporary file, so a crash never leaves half a file behind.
    private static void Write(string file, string text)
    {
        var temporary = file + ".tmp";
        File.WriteAllText(temporary, text);
        File.Move(temporary, file, true);
    }
}
