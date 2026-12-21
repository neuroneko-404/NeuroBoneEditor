using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NeuroBoneEditor.Features.Sculpt;

/// <summary>
/// Adds changed models to a Penumbra mod as a new option. The files of the mod stay as they are: the models go into a folder of their own,
/// and the list of options is copied to a safe place before anything is added to it.
/// </summary>
public static class ModOptionWriter
{
    public const string Folder = "neuro_fit";
    public const string GroupName = "Neuro fit";

    // With a dot, which the folder of a fit never has.
    private const string Originals = "original.off";
    public const string Off = "Off";

    /// <summary>The group with the ticks that hide parts.</summary>
    public const string SwitchGroup = "Neuro show and hide";
    private const int MaxSwitches = 32;

    public static bool IsOwnGroup(string name)
        => name is GroupName or SwitchGroup;

    /// <param name="mod">The folder of the mod.</param>
    /// <param name="option">The name of the option. If it exists already, its models are replaced.</param>
    /// <param name="models">The changed model for every game path.</param>
    /// <param name="backups">Where to keep the old list of options.</param>
    public static void Add(string mod, string option, IReadOnlyDictionary<string, byte[]> models, string backups)
    {
        if (option == Off)
            throw new ArgumentException("This name is taken.", nameof(option));

        var (meta, together, groupFiles, groups) = Open(mod);
        var metaFile = Path.Combine(mod, "meta.json");
        var (file, group) = groups.FirstOrDefault(g => (string?)g.Group["Name"] == GroupName);
        var first = group == null;
        if (group == null)
        {
            group = new JObject
            {
                ["Version"] = 0,
                ["Name"] = GroupName,
                ["Description"] = "Fitted to a body with the Neuro Bone Editor.",
                ["Type"] = "Single",
                ["DefaultSettings"] = 0,
                ["Options"] = new JArray(NewOption(Off, together))
            };
            if (together)
            {
                group.Remove("Version");
                group["Id"] = Guid.NewGuid().ToString();
                if (meta["Groups"] is not JArray list)
                    meta["Groups"] = list = new JArray();
                list.Add(group);
                file = metaFile;
            }
            else
            {
                var number = groupFiles.Select(f => Path.GetFileName(f).Split('_')).Select(p => p.Length > 1 && int.TryParse(p[1], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
                file = Path.Combine(mod, $"group_{number:D3}_{GroupName.ToLowerInvariant()}.json");
            }
        }

        // It has to win from the options the mod came with.
        var others = groups.Where(g => g.Group != group).Select(g => g.Group["Priority"] is { Type: JTokenType.Integer } p ? (int)p : 0).DefaultIfEmpty(0).Max();
        if (first || (int?)group["Priority"] is not { } own || own <= others)
            group["Priority"] = others + 1;

        if (group["Options"] is not JArray options)
            group["Options"] = options = new JArray(NewOption(Off, together));
        var entry = options.OfType<JObject>().FirstOrDefault(o => (string?)o["Name"] == option);
        if (entry == null)
            options.Add(entry = NewOption(option, together));
        if (entry["Files"] is not JObject files)
            entry["Files"] = files = new JObject();

        // Models first: if something goes wrong here, the mod does not know about them yet.
        var place = Path.Combine(Folder, SafeName(option));
        Directory.CreateDirectory(Path.Combine(mod, place));
        var replaced = new List<string>();
        foreach (var (gamePath, bytes) in models)
        {
            // Named after what is in it too: the game keeps files it knows by name, so a new shape needs a new name.
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..8];
            var relative = Path.Combine(place, $"{Path.GetFileNameWithoutExtension(gamePath)}_{hash}.mdl");
            var target = Path.Combine(mod, relative);
            File.WriteAllBytes(target + ".tmp", bytes);
            File.Move(target + ".tmp", target, true);
            if ((string?)files[gamePath] is { } old)
                replaced.Add(old);
            files[gamePath] = relative.Replace('/', '\\');
        }

        Backup(mod, file, backups);
        Write(file, together ? meta : group);
        DeleteUnused(mod, replaced, group);
    }

    /// <summary>The fits this plugin saved in a mod, by name. Empty if there are none, or the mod can not be read.</summary>
    public static List<string> FitOptions(string mod)
    {
        // Every fit brings its models into this folder, so without it there is nothing to look for.
        if (!Directory.Exists(Path.Combine(mod, Folder)))
            return [];

        try
        {
            var (_, _, _, groups) = Open(mod);
            return groups.FirstOrDefault(g => (string?)g.Group["Name"] == GroupName).Group?["Options"] is JArray options
                ? options.OfType<JObject>().Select(o => (string?)o["Name"]).OfType<string>().Where(n => n != Off).ToList()
                : [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>Takes an option made by <see cref="Add"/> out of the mod again, with its models. The last one takes the whole group along.</summary>
    /// <returns>False if the mod does not have it.</returns>
    public static bool Remove(string mod, string option, string backups)
    {
        if (option == Off)
            return false;

        var (meta, together, _, groups) = Open(mod);
        var (file, group) = groups.FirstOrDefault(g => (string?)g.Group["Name"] == GroupName);
        if (group?["Options"] is not JArray options || options.OfType<JObject>().FirstOrDefault(o => (string?)o["Name"] == option) is not { } entry)
            return false;

        // The last fit takes the originals under "Off" along too.
        var last = options.OfType<JObject>().Count(o => (string?)o["Name"] != Off) == 1;
        var models = options.OfType<JObject>().Where(o => o == entry || last).SelectMany(o => (o["Files"] as JObject)?.Properties() ?? []).Select(p => (string?)p.Value).OfType<string>().ToList();
        Backup(mod, file, backups);
        entry.Remove();
        group["DefaultSettings"] = 0;
        if (options.OfType<JObject>().Any(o => (string?)o["Name"] != Off))
        {
            Write(file, together ? meta : group);
        }
        else if (together)
        {
            group.Remove();
            Write(file, meta);
        }
        else
        {
            File.Delete(file);
        }

        // The mod does not know about them anymore, so now they can go.
        if (last)
            options.Clear();
        DeleteUnused(mod, models, group);

        // Without any of these models the ticks have nothing left to hide.
        if (!options.OfType<JObject>().Any(o => (string?)o["Name"] != Off))
            RemoveSwitches(mod, backups);
        return true;
    }

    /// <summary>Adds ticks that hide parts of the models made by <see cref="Add"/>. Those that are there already keep their place.</summary>
    /// <param name="dropped">Attributes that should have no tick anymore.</param>
    public static void AddSwitches(string mod, IReadOnlyList<PartSwitch> switches, IReadOnlySet<string> dropped, string backups)
    {
        if (switches.Count == 0 && dropped.Count == 0)
            return;

        var (meta, together, groupFiles, groups) = Open(mod);
        var (file, group) = groups.FirstOrDefault(g => (string?)g.Group["Name"] == SwitchGroup);
        if (group == null && switches.Count == 0)
            return;

        if (group == null)
        {
            group = new JObject
            {
                ["Version"] = 0,
                ["Name"] = SwitchGroup,
                ["Description"] = string.Empty,
                ["Priority"] = 0,
                ["Type"] = "Multi",
                ["DefaultSettings"] = 0,
                ["Options"] = new JArray()
            };
            if (together)
            {
                group.Remove("Version");
                group["Id"] = Guid.NewGuid().ToString();
                if (meta["Groups"] is not JArray list)
                    meta["Groups"] = list = new JArray();
                list.Add(group);
                file = Path.Combine(mod, "meta.json");
            }
            else
            {
                var number = groupFiles.Select(f => Path.GetFileName(f).Split('_')).Select(p => p.Length > 1 && int.TryParse(p[1], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
                file = Path.Combine(mod, $"group_{number:D3}_{SwitchGroup.ToLowerInvariant()}.json");
            }
        }

        // Groups from before had a text here, which showed as an info icon in Penumbra.
        group["Description"] = string.Empty;
        if (group["Options"] is not JArray options)
            group["Options"] = options = new JArray();
        foreach (var old in options.OfType<JObject>().Where(o => AttributeOf(o) is { } name && dropped.Contains(name)).ToList())
            old.Remove();
        if (options.Count == 0 && switches.Count == 0)
        {
            RemoveSwitches(mod, backups);
            return;
        }

        string Free(string wanted, JObject? self)
        {
            var name = wanted;
            for (var n = 2; options.OfType<JObject>().Any(o => o != self && (string?)o["Name"] == name); n++)
                name = $"{wanted} {n}";
            return name;
        }

        foreach (var part in switches)
        {
            if (options.OfType<JObject>().FirstOrDefault(o => AttributeOf(o) == part.Attribute) is { } there)
            {
                there["Name"] = Free(part.Name, there);
                continue;
            }

            if (options.Count >= MaxSwitches || ModModels.SwitchTargetOf(part.Key) is not { } target)
                continue;

            var option = NewOption(Free(part.Name, null), together);
            option["Priority"] = 0;
            var what = new JObject { ["Entry"] = false, ["Slot"] = target.Slot, ["Attribute"] = part.Attribute };
            if (target.Id is { } id)
                what["Id"] = id.ToString();
            option["Manipulations"] = new JArray(new JObject { ["Type"] = "Atr", ["Manipulation"] = what });
            options.Add(option);
        }

        Backup(mod, file, backups);
        Write(file, together ? meta : group);
    }

    private static string? AttributeOf(JObject option)
        => (string?)(option["Manipulations"] as JArray)?.OfType<JObject>().FirstOrDefault()?["Manipulation"]?["Attribute"];

    /// <summary>The names of the ticks in the mod, by the attribute they belong to.</summary>
    public static Dictionary<string, string> SwitchNames(string mod)
    {
        var names = new Dictionary<string, string>();
        if (Open(mod).Groups.FirstOrDefault(g => (string?)g.Group["Name"] == SwitchGroup).Group?["Options"] is JArray options)
        {
            foreach (var option in options.OfType<JObject>())
                if (AttributeOf(option) is { } attribute && (string?)option["Name"] is { } name)
                    names[attribute] = name;
        }

        return names;
    }

    /// <summary>
    /// Lets the toggles work without a fit too: the choice "Off" gets the model as the mod came, but listening to the toggles.
    /// Only for models of which the mod always uses one and the same file, or "Off" would show the wrong size.
    /// </summary>
    /// <param name="originals">For every game path the listening original, or null to take it out.</param>
    public static void SetOriginals(string mod, IReadOnlyDictionary<string, byte[]?> originals, string backups)
    {
        var (meta, together, _, groups) = Open(mod);
        var (file, group) = groups.FirstOrDefault(g => (string?)g.Group["Name"] == GroupName);
        if ((group?["Options"] as JArray)?.OfType<JObject>().FirstOrDefault(o => (string?)o["Name"] == Off) is not { } off)
            return;

        var always = together ? meta["DefaultData"] as JObject : Read(Path.Combine(mod, "default_mod.json"));
        var others = groups.Where(g => !IsOwnGroup((string?)g.Group["Name"] ?? string.Empty)).Select(g => g.Group).ToList();
        if (off["Files"] is not JObject files)
            off["Files"] = files = new JObject();
        var (replaced, changed) = (new List<string>(), false);
        foreach (var (gamePath, bytes) in originals)
        {
            string? made = null;
            if (bytes != null && IsAlwaysTheSame(always, others, gamePath))
            {
                var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..8];
                made = Path.Combine(Folder, Originals, $"{Path.GetFileNameWithoutExtension(gamePath)}_{hash}.mdl");
                var target = Path.Combine(mod, made);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target + ".tmp", bytes);
                File.Move(target + ".tmp", target, true);
                made = made.Replace('/', '\\');
            }

            var old = (string?)files[gamePath];
            if (old == made)
                continue;

            changed = true;
            if (old != null)
                replaced.Add(old);
            if (made == null)
                files.Remove(gamePath);
            else
                files[gamePath] = made;
        }

        if (!changed)
            return;

        Backup(mod, file, backups);
        Write(file, together ? meta : group!);
        DeleteUnused(mod, replaced, group!);
    }

    /// <summary>Whether the mod uses the same file for a model whatever is chosen, so no sizes or other versions of it.</summary>
    private static bool IsAlwaysTheSame(JObject? always, List<JObject> groups, string gamePath)
    {
        static string Same(string path)
            => path.Replace('\\', '/').ToLowerInvariant();

        var wanted = Same(gamePath);
        string? In(JObject? data, string list)
            => (data?[list] as JObject)?.Properties().FirstOrDefault(p => Same(p.Name) == wanted) is { } found ? Same((string?)found.Value ?? string.Empty) : null;

        var containers = groups.Select(g => (Group: g, All: ((g["Options"] as JArray)?.OfType<JObject>() ?? []).Concat((g["Containers"] as JArray)?.OfType<JObject>() ?? []).ToList())).ToList();
        var everywhere = containers.SelectMany(c => c.All).Append(always).ToList();
        if (everywhere.Any(d => In(d, "FileSwaps") != null) || everywhere.Select(d => In(d, "Files")).OfType<string>().Distinct().Count() != 1)
            return false;

        return In(always, "Files") != null || containers.Any(c => (string?)c.Group["Type"] == "Single" && c.All.Count > 0 && c.All.All(d => In(d, "Files") != null));
    }

    /// <summary>Gives a fit another name. Its place in the list stays, so Penumbra keeps wearing it.</summary>
    /// <returns>What is wrong with the name, or null if it worked.</returns>
    public static string? RenameFit(string mod, string option, string name, string backups)
    {
        name = name.Trim();
        if (name.Length == 0)
            return "Type a name first.";
        if (option == Off || name.Equals(Off, StringComparison.OrdinalIgnoreCase))
            return $"\"{Off}\" is the choice without a fit. Pick another name.";

        return Rename(mod, GroupName, o => (string?)o["Name"] == option, name, backups);
    }

    /// <summary>Gives a tick another name.</summary>
    /// <returns>What is wrong with the name, or null if it worked.</returns>
    public static string? RenameSwitch(string mod, string attribute, string name, string backups)
        => name.Trim() is { Length: > 0 } wanted ? Rename(mod, SwitchGroup, o => AttributeOf(o) == attribute, wanted, backups) : "Type a name first.";

    private static string? Rename(string mod, string groupName, Func<JObject, bool> which, string name, string backups)
    {
        var (meta, together, _, groups) = Open(mod);
        var (file, group) = groups.FirstOrDefault(g => (string?)g.Group["Name"] == groupName);
        var options = (group?["Options"] as JArray)?.OfType<JObject>().ToList() ?? [];
        if (options.FirstOrDefault(which) is not { } entry)
            return "That is not in the mod anymore.";
        if (options.Any(o => o != entry && name.Equals((string?)o["Name"], StringComparison.OrdinalIgnoreCase)))
            return $"There already is a \"{name}\" in this mod. Pick another name.";

        Backup(mod, file, backups);
        entry["Name"] = name;
        Write(file, together ? meta : group!);
        return null;
    }

    /// <summary>Takes the ticks out of the mod again. The parts are then always shown.</summary>
    /// <param name="keep">Attributes of which the tick stays.</param>
    public static bool RemoveSwitches(string mod, string backups, IReadOnlySet<string>? keep = null)
    {
        var (meta, together, _, groups) = Open(mod);
        var (file, group) = groups.FirstOrDefault(g => (string?)g.Group["Name"] == SwitchGroup);
        if (group == null)
            return false;

        Backup(mod, file, backups);
        if (keep != null && group["Options"] is JArray options && options.OfType<JObject>().Any(o => AttributeOf(o) is { } name && keep.Contains(name)))
        {
            foreach (var old in options.OfType<JObject>().Where(o => AttributeOf(o) is not { } name || !keep.Contains(name)).ToList())
                old.Remove();
            Write(file, together ? meta : group);
        }
        else if (together)
        {
            group.Remove();
            Write(file, meta);
        }
        else
        {
            File.Delete(file);
        }

        return true;
    }

    private static (JObject Meta, bool Together, string[] GroupFiles, List<(string File, JObject Group)> Groups) Open(string mod)
    {
        var metaFile = Path.Combine(mod, "meta.json");
        var meta = Read(metaFile) ?? throw new InvalidDataException("This mod has no meta.json.");

        // Newer mods keep all options in one file, older ones have a file for every group.
        var together = meta["Groups"] is JArray || (int?)meta["FileVersion"] >= 4;
        var groupFiles = together ? [] : Directory.GetFiles(mod, "group_*.json");
        var groups = together
            ? (meta["Groups"] as JArray)?.OfType<JObject>().Select(g => (File: metaFile, Group: g)).ToList() ?? []
            : groupFiles.Select(f => (File: f, Group: Read(f)!)).ToList();
        return (meta, together, groupFiles, groups);
    }

    /// <summary>Deletes models made by this class that no option uses anymore. Never touches anything outside of its own folder.</summary>
    private static void DeleteUnused(string mod, List<string> files, JObject group)
    {
        static string Same(string file)
            => file.Replace('\\', '/').ToLowerInvariant();

        var used = (group["Options"] as JArray)?.OfType<JObject>().SelectMany(o => (o["Files"] as JObject)?.Properties() ?? [])
            .Select(p => Same((string?)p.Value ?? string.Empty)).ToHashSet() ?? [];
        var own = Path.GetFullPath(Path.Combine(mod, Folder)) + Path.DirectorySeparatorChar;
        foreach (var file in files.Where(f => !used.Contains(Same(f))))
        {
            var full = Path.GetFullPath(Path.Combine(mod, file.Replace('\\', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(own, StringComparison.OrdinalIgnoreCase) || !full.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                File.Delete(full);
                for (var folder = Path.GetDirectoryName(full)!; folder.Length >= own.Length - 1 && !Directory.EnumerateFileSystemEntries(folder).Any(); folder = Path.GetDirectoryName(folder)!)
                    Directory.Delete(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A model that is left behind is not used by anything.
            }
        }
    }

    private static void Backup(string mod, string file, string backups)
    {
        if (File.Exists(file))
        {
            var safe = Path.Combine(backups, SafeName(Path.GetFileName(mod)), DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
            Directory.CreateDirectory(safe);

            // The oldest one is the one to keep.
            if (Path.Combine(safe, Path.GetFileName(file)) is var copy && !File.Exists(copy))
                File.Copy(file, copy);
        }
    }

    private static void Write(string file, JObject data)
    {
        File.WriteAllText(file + ".tmp", data.ToString(Formatting.Indented));
        File.Move(file + ".tmp", file, true);
    }

    /// <summary>Whether a file was made by this class, so it already has the fit in it.</summary>
    public static bool IsOurs(string file)
        => file.Replace('\\', '/').Contains($"/{Folder}/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a file is the untouched model that is used while no fit is on, see <see cref="SetOriginals"/>.</summary>
    public static bool IsOriginal(string file)
        => file.Replace('\\', '/').Contains($"/{Folder}/{Originals}/", StringComparison.OrdinalIgnoreCase);

    private static JObject NewOption(string name, bool together)
    {
        var option = new JObject { ["Name"] = name, ["Description"] = string.Empty, ["Files"] = new JObject(), ["FileSwaps"] = new JObject(), ["Manipulations"] = new JArray() };
        if (together)
            option["Id"] = Guid.NewGuid().ToString();
        return option;
    }

    private static string SafeName(string name)
    {
        var kept = new string(name.Select(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '_').Take(40).ToArray()).Trim();
        if (kept == name)
            return kept;

        // Names that only differ in signs that can not be kept still need a folder of their own.
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name)))[..8];
        return $"{(kept.Length == 0 ? "fit" : kept)}_{hash}";
    }

    // Dates stay the text they are, instead of being read and written back in another form.
    private static JObject? Read(string file)
    {
        if (!File.Exists(file))
            return null;

        using var reader = new JsonTextReader(new StringReader(File.ReadAllText(file))) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }
}
