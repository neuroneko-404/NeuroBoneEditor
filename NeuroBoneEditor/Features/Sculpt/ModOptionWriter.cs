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
    public const string Off = "Off";

    /// <param name="mod">The folder of the mod.</param>
    /// <param name="option">The name of the option. If it exists already, its models are replaced.</param>
    /// <param name="models">The changed model for every game path.</param>
    /// <param name="backups">Where to keep the old list of options.</param>
    public static void Add(string mod, string option, IReadOnlyDictionary<string, byte[]> models, string backups)
    {
        var metaFile = Path.Combine(mod, "meta.json");
        var meta = Read(metaFile) ?? throw new InvalidDataException("This mod has no meta.json.");

        // Newer mods keep all options in one file, older ones have a file for every group.
        var together = meta["Groups"] is JArray || (int?)meta["FileVersion"] >= 4;
        var groupFiles = together ? [] : Directory.GetFiles(mod, "group_*.json");
        var groups = together
            ? (meta["Groups"] as JArray)?.OfType<JObject>().Select(g => (File: metaFile, Group: g)).ToList() ?? []
            : groupFiles.Select(f => (File: f, Group: Read(f)!)).ToList();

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
        foreach (var (gamePath, bytes) in models)
        {
            var relative = Path.Combine(place, Path.GetFileName(gamePath));
            var target = Path.Combine(mod, relative);
            File.WriteAllBytes(target + ".tmp", bytes);
            File.Move(target + ".tmp", target, true);
            files[gamePath] = relative.Replace('/', '\\');
        }

        if (File.Exists(file))
        {
            var safe = Path.Combine(backups, SafeName(Path.GetFileName(mod)), DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
            Directory.CreateDirectory(safe);

            // The oldest one is the one to keep.
            if (Path.Combine(safe, Path.GetFileName(file)) is var copy && !File.Exists(copy))
                File.Copy(file, copy);
        }

        File.WriteAllText(file + ".tmp", (together ? meta : group).ToString(Formatting.Indented));
        File.Move(file + ".tmp", file, true);
    }

    /// <summary>Whether a file was made by this class, so it already has the fit in it.</summary>
    public static bool IsOurs(string file)
        => file.Replace('\\', '/').Contains($"/{Folder}/", StringComparison.OrdinalIgnoreCase);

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
