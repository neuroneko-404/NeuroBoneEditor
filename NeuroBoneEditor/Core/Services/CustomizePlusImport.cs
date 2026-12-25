using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NeuroBoneEditor.Core.Services;

/// <summary>
/// Copies the profiles and templates of the normal Customize+ plugin, so they show up here too.
/// Its own files are only read. Everything is copied once: later changes here stay, and what is deleted here stays gone.
/// Only when the user asks for it are the copies refreshed, at the next start, as nothing may be loaded while files are replaced.
/// </summary>
public static partial class CustomizePlusImport
{
    private const string Folder = "Customize+";
    private const string AskedFile = "import_again.json";
    private const string BackupFolder = "before_import_again";
    private const int BackupsKept = 5;
    private const int NewestReadable = 7; // of both kinds, see where they are loaded

    /// <summary>What to do with the copies at the next start.</summary>
    public enum Again
    {
        No,

        /// <summary>Copies that are newer in Customize+. What was changed or deleted here later stays that way.</summary>
        Newer,

        /// <summary>Every copy becomes the same as in Customize+ again, also the changed and deleted ones.</summary>
        Everything
    }

    /// <summary>Whether the user asked to copy from Customize+ again at the next start.</summary>
    public static Again Asked(string ownDirectory)
    {
        try
        {
            var file = Path.Combine(ownDirectory, AskedFile);
            return File.Exists(file) && Enum.TryParse<Again>(File.ReadAllText(file).Trim(), out var again) ? again : Again.No;
        }
        catch (IOException)
        {
            return Again.No;
        }
    }

    public static void Ask(string ownDirectory, Again again)
    {
        var file = Path.Combine(ownDirectory, AskedFile);
        if (again == Again.No)
            File.Delete(file);
        else
            Write(file, again.ToString());
    }

    /// <summary>Whether Customize+ saved anything on this computer.</summary>
    public static bool Exists(string ownDirectory)
        => SourceOf(ownDirectory) is { } source && Directory.Exists(source);

    /// <summary>Refreshes the copies if that was asked for. Has to run before the profiles and templates are loaded.</summary>
    /// <returns>How many templates and profiles were brought in, and what went wrong.</returns>
    public static (int Templates, int Profiles, List<string> Problems) RunAgain(string ownDirectory)
    {
        var problems = new List<string>();
        var again = Asked(ownDirectory);
        if (again == Again.No)
            return (0, 0, problems);

        // Once only, or a problem would come back at every start.
        Ask(ownDirectory, Again.No);
        if (SourceOf(ownDirectory) is not { } source || !Directory.Exists(source))
            return (0, 0, problems);

        BackUp(ownDirectory);
        return (Refresh(source, ownDirectory, "templates", again, problems), Refresh(source, ownDirectory, "profiles", again, problems), problems);
    }

    private static string? SourceOf(string ownDirectory)
    {
        var own = Path.TrimEndingDirectorySeparator(ownDirectory);
        return Path.GetDirectoryName(own) is { } parent && !string.Equals(Path.GetFileName(own), "CustomizePlus", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(parent, "CustomizePlus")
            : null;
    }

    /// <summary>Copies the templates or profiles again that were copied before. Returns how many.</summary>
    private static int Refresh(string source, string target, string kind, Again again, List<string> problems)
    {
        var from = Path.Combine(source, kind);
        if (!Directory.Exists(from))
            return 0;

        Directory.CreateDirectory(Path.Combine(target, kind));
        var isProfile = kind == "profiles";
        var brought = 0;
        foreach (var file in Directory.EnumerateFiles(from, "*.json", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(file);
            var goal = Path.Combine(target, kind, name);
            try
            {
                var theirs = Read(file);
                if ((theirs.Value<int?>("Version") ?? 0) > NewestReadable)
                    throw new InvalidDataException("saved by a newer Customize+ than this plugin can read");

                if (!File.Exists(goal))
                {
                    // New ones are copied by the normal run, the others were deleted here.
                    if (again != Again.Everything)
                        continue;

                    Write(goal, Prepare(file, isProfile));
                    ++brought;
                    continue;
                }

                var ours = Read(goal);
                // Where it is in the list, and whether it is on, belongs to this plugin.
                foreach (var key in isProfile ? new[] { "FileSystemPath", "Enabled" } : ["FileSystemPath"])
                    if (ours[key] is { } own)
                        theirs[key] = own.DeepClone();

                if (JToken.DeepEquals(theirs, ours) || again == Again.Newer && Changed(theirs) <= Changed(ours))
                    continue;

                Write(goal, theirs.ToString(Formatting.Indented));
                ++brought;
            }
            catch (Exception ex)
            {
                problems.Add($"{kind}/{name}: {ex.Message}");
            }
        }

        return brought;
    }

    private static DateTimeOffset Changed(JObject data)
        => DateTimeOffset.TryParse(data.Value<string>("ModifiedDate"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : DateTimeOffset.MinValue;

    /// <summary>Keeps the templates and profiles as they were, for the last few times.</summary>
    private static void BackUp(string ownDirectory)
    {
        var all = Path.Combine(ownDirectory, BackupFolder);
        var goal = Path.Combine(all, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture));
        foreach (var kind in new[] { "templates", "profiles" })
        {
            var from = Path.Combine(ownDirectory, kind);
            if (!Directory.Exists(from))
                continue;

            Directory.CreateDirectory(Path.Combine(goal, kind));
            foreach (var file in Directory.EnumerateFiles(from, "*.json", SearchOption.TopDirectoryOnly))
                File.Copy(file, Path.Combine(goal, kind, Path.GetFileName(file)), true);
        }

        if (Directory.Exists(all))
            foreach (var old in Directory.GetDirectories(all).OrderDescending(StringComparer.Ordinal).Skip(BackupsKept))
                Directory.Delete(old, true);
    }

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

        var listFile = Path.Combine(ownDirectory, ImportedFile);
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

    /// <summary>Copies the templates or profiles that were never copied before. Returns how many.</summary>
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

    /// <summary>Makes a file of Customize+ ready to use here. Its own file is not changed.</summary>
    private static string Prepare(string file, bool isProfile)
    {
        var data = Read(file);

        // Off at first, or they would change characters without asking.
        if (isProfile)
            data["Enabled"] = false;

        if (data["FileSystemPath"] is not JObject path)
            data["FileSystemPath"] = path = new JObject();

        var folder = path.Value<string>("Folder");
        path["Folder"] = string.IsNullOrEmpty(folder) ? Folder : $"{Folder}/{folder}";
        return data.ToString(Formatting.Indented);
    }

    private static JObject Read(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var text = new StreamReader(stream);
        using var reader = new JsonTextReader(text) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }

    // Through a temporary file, so a crash never leaves half a file behind.
    private static void Write(string file, string text)
    {
        var temporary = file + ".tmp";
        File.WriteAllText(temporary, text);
        File.Move(temporary, file, true);
    }
}
