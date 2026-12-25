using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NeuroBoneEditor.Core.Services;

/// <summary>
/// Keeps the templates and profiles of this plugin and of Customize+ the same, when the user turns that on. It works at the start,
/// before anything is loaded. Every time it remembers what both had, so later it knows which side was changed. Nothing is ever
/// deleted, and both sides are backed up before a file is replaced.
/// </summary>
public static partial class CustomizePlusImport
{
    private const string SyncFile = "sync_with_customizeplus.json";
    private const string SyncBackupFolder = "before_sync";
    private const int SyncBackupsKept = 20;

    /// <summary>Which one to keep when the two are different and it is not known which side was changed.</summary>
    public enum Keep
    {
        Newest,
        Mine,
        Theirs
    }

    public sealed class SyncState
    {
        public bool On { get; set; }

        /// <summary>For the first time only. After that the newest one counts.</summary>
        public Keep First { get; set; } = Keep.Newest;

        /// <summary>Undo the last time at the next start.</summary>
        public bool Undo { get; set; }

        /// <summary>What both sides had the last time, by file.</summary>
        public Dictionary<string, string> Same { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The backup of the last time something was replaced.</summary>
        public string? LastBackup { get; set; }

        public int FromCustomizePlus { get; set; }
        public int ToCustomizePlus { get; set; }

        /// <summary>Changes that could not go to Customize+ yet, because it was on.</summary>
        public int Waiting { get; set; }

        public DateTime? LastTime { get; set; }
    }

    /// <summary>How both plugins were kept the same until now. New if there is nothing or it can not be read.</summary>
    public static SyncState LoadSync(string ownDirectory)
    {
        try
        {
            var file = Path.Combine(ownDirectory, SyncFile);
            if (File.Exists(file) && JsonConvert.DeserializeObject<SyncState>(File.ReadAllText(file)) is { } state)
                return state;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // Without the file it is off, and nothing happens.
        }

        return new SyncState();
    }

    public static void SaveSync(string ownDirectory, SyncState state)
        => Write(Path.Combine(ownDirectory, SyncFile), JsonConvert.SerializeObject(state, Formatting.Indented));

    /// <summary>From the next start on. What was the same before does not count, or the choice would not either.</summary>
    public static SyncState TurnSyncOn(string ownDirectory, Keep first)
    {
        var state = LoadSync(ownDirectory);
        (state.On, state.First, state.Undo) = (true, first, false);
        state.Same.Clear();
        SaveSync(ownDirectory, state);
        return state;
    }

    public static SyncState TurnSyncOff(string ownDirectory)
    {
        var state = LoadSync(ownDirectory);
        state.On = false;
        SaveSync(ownDirectory, state);
        return state;
    }

    /// <summary>At the next start, or not after all.</summary>
    public static SyncState AskUndo(string ownDirectory, bool undo)
    {
        var state = LoadSync(ownDirectory);
        state.Undo = undo && state.LastBackup != null;
        SaveSync(ownDirectory, state);
        return state;
    }

    /// <summary>How many templates and profiles are different now, and in how many of those the one here is newer.</summary>
    public static (int Different, int NewerHere) CountDifferent(string ownDirectory)
    {
        var list = ListDifferent(ownDirectory);
        return (list.Count, list.Count(d => d.NewerHere));
    }

    /// <summary>One template or profile that is not the same in both, with when it was changed in each.</summary>
    public readonly record struct Difference(string Name, bool IsProfile, DateTimeOffset Here, DateTimeOffset There)
    {
        public bool NewerHere
            => Here > There;
    }

    /// <summary>The templates and profiles that are in both but not the same, by name.</summary>
    public static List<Difference> ListDifferent(string ownDirectory)
    {
        var list = new List<Difference>();
        if (SourceOf(ownDirectory) is not { } source)
            return list;

        foreach (var kind in Kinds)
            foreach (var (_, theirs, ours) in Pairs(source, ownDirectory, kind))
                try
                {
                    if (!File.Exists(theirs) || !File.Exists(ours))
                        continue;

                    var (a, b) = (Read(theirs), Read(ours));
                    if (Print(a) == Print(b))
                        continue;

                    var name = b["Name"]?.ToString();
                    list.Add(new Difference(string.IsNullOrWhiteSpace(name) ? "(no name)" : name, kind == "profiles", Changed(b), Changed(a)));
                }
                catch (Exception ex) when (ex is IOException or JsonException)
                {
                    // A broken file is told when it is copied.
                }

        return [.. list.OrderBy(d => d.IsProfile).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Has to run before the profiles and templates are loaded.</summary>
    /// <param name="customizePlusOn">Customize+ keeps its data in memory, so its files are left alone while it is on.</param>
    public static List<string> RunSync(string ownDirectory, bool customizePlusOn)
    {
        var problems = new List<string>();
        var state = LoadSync(ownDirectory);
        if (SourceOf(ownDirectory) is not { } source || !Directory.Exists(source))
            return problems;

        if (state.Undo)
        {
            UndoSync(source, ownDirectory, state, customizePlusOn, problems);
            return problems;
        }

        if (!state.On)
            return problems;

        var done = Imported(ownDirectory);
        var work = new List<(string Key, string File, string Text, bool ToThem, string Print)>();
        (state.FromCustomizePlus, state.ToCustomizePlus, state.Waiting) = (0, 0, 0);
        foreach (var kind in Kinds)
        {
            var isProfile = kind == "profiles";
            var theirVersion = NewestVersion(Path.Combine(source, kind));
            foreach (var (name, theirs, ours) in Pairs(source, ownDirectory, kind))
            {
                var key = $"{kind}/{name}";
                try
                {
                    var a = File.Exists(theirs) ? Read(theirs) : null;
                    var b = File.Exists(ours) ? Read(ours) : null;
                    if (a != null && VersionOf(a) > NewestReadable)
                        throw new InvalidDataException("saved by a newer Customize+ than this plugin can read");

                    // Only here: new ones go over once. What was deleted there stays deleted there.
                    if (a == null)
                    {
                        if (state.Same.ContainsKey(key) || done.Contains(key))
                            continue;

                        if (customizePlusOn || VersionOf(b!) > theirVersion)
                        {
                            ++state.Waiting;
                            continue;
                        }

                        work.Add((key, theirs, ForThem(b!, null, isProfile), true, Print(b!)));
                        continue;
                    }

                    // Only there: the normal copy brings in new ones, the others were deleted here.
                    if (b == null)
                        continue;

                    var (printA, printB) = (Print(a), Print(b));
                    if (printA == printB)
                    {
                        state.Same[key] = printA;
                        continue;
                    }

                    var last = state.Same.GetValueOrDefault(key);
                    var keepMine = last == printA || last != printB && (last != null || state.First == Keep.Newest ? Changed(b) >= Changed(a) : state.First == Keep.Mine);
                    if (!keepMine)
                    {
                        work.Add((key, ours, ForUs(a, b, isProfile), false, printA));
                        continue;
                    }

                    if (customizePlusOn || VersionOf(b) > theirVersion)
                    {
                        ++state.Waiting;
                        continue;
                    }

                    work.Add((key, theirs, ForThem(b, a, isProfile), true, printB));
                }
                catch (Exception ex)
                {
                    problems.Add($"{key}: {ex.Message}");
                }
            }
        }

        if (work.Count > 0)
        {
            state.LastBackup = BackUpBoth(source, ownDirectory, work.Select(w => (w.Key, w.ToThem)));
            foreach (var (key, file, text, toThem, print) in work)
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    Write(file, text);
                    state.Same[key] = print;
                    // So the normal copy does not bring it back after it is deleted here.
                    done.Add(key);
                    if (toThem)
                        ++state.ToCustomizePlus;
                    else
                        ++state.FromCustomizePlus;
                }
                catch (Exception ex)
                {
                    problems.Add($"{key}: {ex.Message}");
                }

            Write(Path.Combine(ownDirectory, ImportedFile), JsonConvert.SerializeObject(done, Formatting.Indented));
        }

        // What still has to wait, or went wrong, needs the choice again the next time.
        if (state.Waiting == 0 && problems.Count == 0)
            state.First = Keep.Newest;
        state.LastTime = DateTime.Now;
        SaveSync(ownDirectory, state);
        return problems;
    }

    private const string ImportedFile = "imported_from_customizeplus.json";
    private static readonly string[] Kinds = ["templates", "profiles"];

    private static HashSet<string> Imported(string ownDirectory)
    {
        var file = Path.Combine(ownDirectory, ImportedFile);
        return new HashSet<string>(File.Exists(file) ? JsonConvert.DeserializeObject<List<string>>(File.ReadAllText(file)) ?? [] : [], StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<(string Name, string Theirs, string Ours)> Pairs(string source, string own, string kind)
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in new[] { Path.Combine(source, kind), Path.Combine(own, kind) })
            if (Directory.Exists(directory))
                names.UnionWith(Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly).Select(f => Path.GetFileName(f)!));
        return names.Select(n => (n, Path.Combine(source, kind, n), Path.Combine(own, kind, n))).ToList();
    }

    private static int VersionOf(JObject data)
        => data.Value<int?>("Version") ?? 0;

    /// <summary>The newest version Customize+ saved itself, so it never gets a file it can not read.</summary>
    private static int NewestVersion(string directory)
    {
        var newest = 0;
        if (Directory.Exists(directory))
            foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
                try
                {
                    newest = Math.Max(newest, VersionOf(Read(file)));
                }
                catch (Exception ex) when (ex is IOException or JsonException)
                {
                    // Not one to learn from.
                }

        return newest;
    }

    // Where it is in the list, whether it is on, and when it was saved is not part of what has to be the same.
    private static string Print(JObject data)
    {
        var copy = (JObject)data.DeepClone();
        foreach (var key in new[] { "FileSystemPath", "Enabled", "ModifiedDate", "CreationDate" })
            copy.Remove(key);
        var sorted = new JObject(copy.Properties().OrderBy(p => p.Name, StringComparer.Ordinal));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sorted.ToString(Formatting.None))));
    }

    private static string ForUs(JObject theirs, JObject ours, bool isProfile)
        => KeepOwn(theirs, ours, isProfile).ToString(Formatting.Indented);

    /// <summary>What to write in Customize+ for one of ours. What only Customize+ knows stays as it is there.</summary>
    private static string ForThem(JObject ours, JObject? theirs, bool isProfile)
    {
        var data = (JObject)ours.DeepClone();
        if (theirs != null)
            return KeepOwn(data, theirs, isProfile).ToString(Formatting.Indented);

        if (isProfile)
            data["Enabled"] = false;
        // The folder of the copies here is not one of theirs.
        if (data["FileSystemPath"] is JObject path && path.Value<string>("Folder") is { } folder
            && (folder == Folder || folder.StartsWith(Folder + "/", StringComparison.Ordinal)))
            path["Folder"] = folder.Length <= Folder.Length + 1 ? string.Empty : folder[(Folder.Length + 1)..];
        return data.ToString(Formatting.Indented);
    }

    private static JObject KeepOwn(JObject from, JObject own, bool isProfile)
    {
        foreach (var key in isProfile ? new[] { "FileSystemPath", "Enabled" } : ["FileSystemPath"])
            if (own[key] is { } value)
                from[key] = value.DeepClone();
        return from;
    }

    /// <summary>Only the files that get replaced, each side in its own folder.</summary>
    /// <param name="keep">A backup that still has to be put back, so it is never cleaned up.</param>
    private static string BackUpBoth(string source, string ownDirectory, IEnumerable<(string Key, bool ToThem)> files, string? keep = null)
    {
        var all = Path.Combine(ownDirectory, SyncBackupFolder);
        var time = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff", CultureInfo.InvariantCulture);
        var name = time;
        // Two in the same moment must not share a folder.
        for (var n = 2; Directory.Exists(Path.Combine(all, name)); n++)
            name = $"{time}_{n}";
        foreach (var (key, toThem) in files)
        {
            var from = Path.Combine(toThem ? source : ownDirectory, key);
            if (!File.Exists(from))
                continue;

            var goal = Path.Combine(all, name, toThem ? "Customize+" : "Neuro Bone Editor", key);
            Directory.CreateDirectory(Path.GetDirectoryName(goal)!);
            File.Copy(from, goal);
        }

        Directory.CreateDirectory(Path.Combine(all, name));
        foreach (var old in Directory.GetDirectories(all).OrderDescending(StringComparer.Ordinal).Skip(SyncBackupsKept).Where(d => Path.GetFileName(d) != keep))
            Directory.Delete(old, true);
        return name;
    }

    /// <summary>Gives a folder of a backup another name, so it stays but is not put back a second time.</summary>
    private static void MarkDone(string folder)
    {
        try
        {
            Directory.Move(folder, folder + " (put back)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Then it is put back once more, and what is there at that moment is kept in a backup of its own.
        }
    }

    /// <summary>Puts back what was replaced the last time and turns it off, or it would do the same again.</summary>
    private static void UndoSync(string source, string ownDirectory, SyncState state, bool customizePlusOn, List<string> problems)
    {
        var backup = state.LastBackup is { } name ? Path.Combine(ownDirectory, SyncBackupFolder, name) : null;
        var missed = false;
        if (backup != null && Directory.Exists(backup))
        {
            // They can have been changed since then, so those are kept too.
            var now = new List<(string Key, bool ToThem)>();
            foreach (var (side, toThem) in new[] { ("Neuro Bone Editor", false), ("Customize+", true) })
                if (Directory.Exists(Path.Combine(backup, side)) && !(toThem && customizePlusOn))
                    now.AddRange(Directory.EnumerateFiles(Path.Combine(backup, side), "*.json", SearchOption.AllDirectories)
                        .Select(f => (Path.GetRelativePath(Path.Combine(backup, side), f), toThem)));
            if (now.Count > 0)
                BackUpBoth(source, ownDirectory, now, state.LastBackup);

            foreach (var (side, root) in new[] { ("Neuro Bone Editor", ownDirectory), ("Customize+", source) })
            {
                var from = Path.Combine(backup, side);
                if (!Directory.Exists(from))
                    continue;

                if (side == "Customize+" && customizePlusOn)
                {
                    missed = true;
                    problems.Add("Customize+ was on, so its own files were not put back yet. Turn it off and start again.");
                    continue;
                }

                var allBack = true;
                foreach (var file in Directory.EnumerateFiles(from, "*.json", SearchOption.AllDirectories))
                    try
                    {
                        Write(Path.Combine(root, Path.GetRelativePath(from, file)), File.ReadAllText(file));
                    }
                    catch (Exception ex)
                    {
                        (missed, allBack) = (true, false);
                        problems.Add($"{Path.GetFileName(file)}: {ex.Message}");
                    }

                // The other side can have to wait for another start. This one must not be put back again then, over what was changed since.
                if (allBack)
                    MarkDone(from);
            }
        }

        (state.On, state.Undo) = (false, missed);
        if (!missed)
            (state.LastBackup, state.FromCustomizePlus, state.ToCustomizePlus, state.Waiting) = (null, 0, 0, 0);
        state.Same.Clear();
        SaveSync(ownDirectory, state);
    }
}
