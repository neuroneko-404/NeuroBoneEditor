using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Penumbra.GameData.Enums;
using Penumbra.GameData.Files;

namespace NeuroBoneEditor.Features.Sculpt;

/// <summary>NeuroStitch: puts pieces of different mods together into one new mod. The mods they came from are not changed.</summary>
public static partial class StitchWriter
{
    /// <summary>The start of the folder name of every mod made here.</summary>
    public const string Prefix = "NeuroStitch - ";

    /// <summary>
    /// Adds what a model needs to look the same in the new mod: its materials, and the textures those use,
    /// as far as the mod it came from has them. Files of the game itself are not copied, the game has them already.
    /// </summary>
    /// <param name="gamePath">Where the model goes in the game.</param>
    /// <param name="part">The model, read by <see cref="ModelMeshLoader"/>, for the names of its materials.</param>
    /// <param name="files">The files of the mod it came from: the file on disk for each game path.</param>
    /// <param name="read">Reads a file: the file on disk, and its game path.</param>
    /// <param name="into">The files of the new mod, by game path.</param>
    /// <param name="owner">Which piece put each file in <paramref name="into"/>, to say which ones clash.</param>
    /// <param name="name">What to call this piece when telling about a clash.</param>
    /// <param name="problems">What went wrong, said simply.</param>
    public static void AddNeeded(string gamePath, ViewerModelPart part, IReadOnlyDictionary<string, string> files, Func<string, string, byte[]?> read,
        Dictionary<string, byte[]> into, Dictionary<string, string> owner, string name, List<string> problems)
    {
        // Every version of each material the mod has, such as v0001 and v0002, as the game picks one by the item it is on.
        var materials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, material) in part.Materials)
        {
            var file = Path.GetFileName(material);
            materials.UnionWith(files.Keys.Where(k => k.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase)));
            var guess = SeeThrough.MaterialPath(part, gamePath, files, material);
            if (files.ContainsKey(guess))
                materials.Add(guess);
        }

        foreach (var material in materials)
        {
            if (!Copy(material, files, read, into, owner, name, problems) || !into.TryGetValue(material, out var bytes))
                continue;

            try
            {
                foreach (var texture in new MtrlFile(bytes).Textures)
                {
                    if (texture.Path.Length > 0 && files.ContainsKey(texture.Path))
                        Copy(texture.Path, files, read, into, owner, name, problems);
                }
            }
            catch (Exception)
            {
                problems.Add($"{name}: a material could not be read, so its textures may be missing");
            }
        }
    }

    /// <summary>Puts a file in the new mod, unless another piece already put another file there.</summary>
    /// <returns>Whether it is in the new mod now.</returns>
    public static bool Put(string gamePath, byte[] bytes, Dictionary<string, byte[]> into, Dictionary<string, string> owner, string name, List<string> problems)
    {
        gamePath = gamePath.Replace('\\', '/').ToLowerInvariant();
        if (into.TryGetValue(gamePath, out var there))
        {
            if (there.AsSpan().SequenceEqual(bytes))
                return true;

            problems.Add($"{owner[gamePath]} and {name} both change {Path.GetFileName(gamePath)}. Leave one of them out.");
            return false;
        }

        into[gamePath] = bytes;
        owner[gamePath] = name;
        return true;
    }

    private static bool Copy(string gamePath, IReadOnlyDictionary<string, string> files, Func<string, string, byte[]?> read,
        Dictionary<string, byte[]> into, Dictionary<string, string> owner, string name, List<string> problems)
    {
        // Only files on disk come from a mod. The others are the game's own.
        if (!files.TryGetValue(gamePath, out var file) || !Path.IsPathRooted(file))
            return false;

        if (read(file, gamePath) is not { Length: > 0 } bytes)
        {
            problems.Add($"{name}: {Path.GetFileName(gamePath)} could not be read");
            return false;
        }

        return Put(gamePath, bytes, into, owner, name, problems);
    }

    /// <summary>The id in a game path that says which item, tail or ears it is, such as e0052, a0012, t0004 or z0001. Null for anything else.</summary>
    public static string? IdOf(string gamePath)
        => IdRegex().Match(gamePath.Replace('\\', '/')) is { Success: true } found ? found.Groups["id"].Value.ToLowerInvariant() : null;

    /// <summary>The same game path, moved to another item, tail or ears of the same kind.</summary>
    public static string MoveTo(string gamePath, string from, string to)
        => gamePath.Replace('\\', '/').ToLowerInvariant().Replace(from, to);

    /// <summary>Whether a piece can be moved onto this id: the same kind, such as a top onto another top, or a tail onto another tail.</summary>
    public static bool SameKind(string from, string to)
        => from.Length == 5 && to.Length == 5 && from[0] == to[0] && to[1..].All(char.IsAsciiDigit);

    /// <summary>
    /// Moves a model onto another item, tail or ears, the same way the item swap of Penumbra does: the names of its materials
    /// get the new id, and those materials go into the folder of the new one. Skin keeps its own material.
    /// </summary>
    /// <param name="gamePath">Where the model is now.</param>
    /// <param name="model">The model, already fitted.</param>
    /// <param name="files">The files of the mod it came from.</param>
    /// <param name="read">Reads a file of a mod or of the game: the file, and its game path.</param>
    /// <returns>Where the model goes now.</returns>
    public static string? Move(string gamePath, byte[] model, string to, IReadOnlyDictionary<string, string> files, Func<string, string, byte[]?> read,
        Dictionary<string, byte[]> into, Dictionary<string, string> owner, string name, List<string> problems)
    {
        gamePath = gamePath.Replace('\\', '/').ToLowerInvariant();
        if (IdOf(gamePath) is not { } from || !SameKind(from, to))
        {
            problems.Add($"{name} can not be moved onto {to}");
            return null;
        }

        var mdl = new MdlFile(model);
        var target = MoveTo(gamePath, from, to);
        var (oldFolder, newFolder) = (Folder(gamePath), Folder(target));
        var materials = new List<(string Old, string New)>();
        for (var i = 0; i < mdl.Materials.Length; i++)
        {
            var material = mdl.Materials[i];
            if (SkinRegex().IsMatch(material) || material.Contains("chara/", StringComparison.OrdinalIgnoreCase))
                continue;

            var renamed = material.Replace(from, to, StringComparison.OrdinalIgnoreCase);
            materials.Add((material, renamed));
            mdl.Materials[i] = renamed;
        }

        mdl.Bones = mdl.Bones.Select(ModelJoiner.CommonBone).ToArray();

        if (!Put(target, mdl.Write(), into, owner, name, problems))
            return null;

        foreach (var (old, renamed) in materials.Distinct())
        {
            // The version of the material the mod has, else the one of the game.
            var file = Path.GetFileName(old);
            var source = files.Keys.Where(k => k.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase) && k.StartsWith(oldFolder + "/", StringComparison.OrdinalIgnoreCase))
                .OrderBy(k => k.Contains("/v0001/") ? 0 : 1).ThenBy(k => k, StringComparer.Ordinal).FirstOrDefault()
                ?? $"{oldFolder}/material/v0001/{file}".ToLowerInvariant();
            if (read(files.GetValueOrDefault(source, source), source) is not { Length: > 0 } bytes)
            {
                problems.Add($"{name}: its material {file} could not be found");
                continue;
            }

            if (!Put($"{newFolder}/material/v0001/{Path.GetFileName(renamed)}", bytes, into, owner, name, problems))
                continue;

            try
            {
                foreach (var texture in new MtrlFile(bytes).Textures)
                {
                    if (texture.Path.Length > 0 && files.ContainsKey(texture.Path))
                        Copy(texture.Path, files, read, into, owner, name, problems);
                }
            }
            catch (Exception)
            {
                problems.Add($"{name}: a material could not be read, so its textures may be missing");
            }
        }

        return target;
    }

    /// <summary>Whether another tail or ears are in this spot of the new mod already, so this one has to be joined with them.</summary>
    public static bool NeedsJoin(string target, byte[] model, IReadOnlyDictionary<string, byte[]> into)
        => IdOf(target) is ['t' or 'z', ..] && into.TryGetValue(target.Replace('\\', '/').ToLowerInvariant(), out var there) && !there.AsSpan().SequenceEqual(model);

    /// <summary>
    /// Joins a tail or ears with those already in that spot of the new mod. Its materials and textures get names of their own,
    /// so both keep their own colors even when the two mods use the same names.
    /// </summary>
    /// <param name="gamePath">Where the model is in its own mod.</param>
    /// <param name="target">Where it goes, which has a model already.</param>
    /// <param name="number">A number no other joined piece of this mod has.</param>
    /// <param name="foreign">It comes from another slot, such as a hat that goes on a top.</param>
    /// <returns>What went wrong, said simply, or empty if it worked.</returns>
    public static string Join(string gamePath, string target, byte[] model, int number, bool foreign, IReadOnlyDictionary<string, string> files, Func<string, string, byte[]?> read,
        Dictionary<string, byte[]> into, Dictionary<string, string> owner, string name, List<string> problems)
    {
        gamePath = gamePath.Replace('\\', '/').ToLowerInvariant();
        target = target.Replace('\\', '/').ToLowerInvariant();
        string Renamed(string path)
            => path.Insert(path.LastIndexOf('.'), $"_s{number}");

        var mdl = new MdlFile(model);
        var (oldFolder, newFolder) = (Folder(gamePath), Folder(target));
        var used = ModelJoiner.UsedMaterials(mdl);
        var folders = MaterialFolders(target, into, read);
        for (var i = 0; i < mdl.Materials.Length; i++)
        {
            var material = mdl.Materials[i];
            if (!used.Contains(material) || SkinRegex().IsMatch(material) || material.Contains("chara/", StringComparison.OrdinalIgnoreCase) || !material.Contains('.'))
                continue;

            var file = Path.GetFileName(material);
            var source = files.Keys.Where(k => k.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase))
                .OrderBy(k => k.StartsWith(oldFolder + "/", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(k => k.Contains("/v0001/") ? 0 : 1).ThenBy(k => k, StringComparer.Ordinal)
                .FirstOrDefault() ?? $"{oldFolder}/material/v0001/{file}".ToLowerInvariant();
            if (read(files.GetValueOrDefault(source, source), source) is not { Length: > 0 } bytes)
            {
                problems.Add($"{name}: its material {file} could not be found");
                continue;
            }

            var mtrl = new MtrlFile(bytes);
            for (var t = 0; t < mtrl.Textures.Length; t++)
            {
                var texture = mtrl.Textures[t].Path;
                // Textures of the game itself stay where they are.
                if (!texture.Contains('.') || !files.TryGetValue(texture, out var onDisk) || !Path.IsPathRooted(onDisk))
                    continue;

                if (read(onDisk, texture) is not { Length: > 0 } picture)
                {
                    problems.Add($"{name}: {Path.GetFileName(texture)} could not be read");
                    continue;
                }

                if (Put(Renamed(texture), picture, into, owner, name, problems))
                    mtrl.Textures[t].Path = Renamed(texture).ToLowerInvariant();
            }

            mdl.Materials[i] = Renamed(material);
            var written = mtrl.Write();
            foreach (var version in folders)
                Put($"{newFolder}/material/v{version:D4}/{Renamed(file)}", written, into, owner, name, problems);
        }

        try
        {
            into[target] = ModelJoiner.Join(into[target], mdl.Write(), foreign);
            owner[target] = $"{owner[target]} with {name}";
            return string.Empty;
        }
        catch (InvalidOperationException ex)
        {
            return $"{owner[target]} and {name} can not become one: {ex.Message}.";
        }
    }

    /// <summary>
    /// The numbers of the material folders the game can look in for an item: every color of an item can have its own.
    /// Tails and ears only have the first.
    /// </summary>
    private static SortedSet<int> MaterialFolders(string target, IReadOnlyDictionary<string, byte[]> into, Func<string, string, byte[]?> read)
    {
        var found = new SortedSet<int> { 1 };
        if (IdOf(target) is not ['e' or 'a', ..])
            return found;

        var folder = Folder(target) + "/material/v";
        foreach (var path in into.Keys.Where(k => k.StartsWith(folder, StringComparison.Ordinal) && k.Length > folder.Length + 4))
        {
            if (int.TryParse(path.AsSpan(folder.Length, 4), out var version))
                found.Add(version);
        }

        found.UnionWith(Entries(target, read).Select(e => (int)e.Entry[0]).Where(v => v > 0));
        return found;
    }

    /// <summary>What the game knows about every color of an item: six bytes for each, from its .imc file.</summary>
    private static List<(int Variant, byte[] Entry)> Entries(string gamePath, Func<string, string, byte[]?> read)
    {
        var found = new List<(int, byte[])>();
        if (ModModels.TargetOf(ModModels.KeyOf(gamePath)) is not { } item || IdOf(gamePath) is not { } id)
            return found;

        var slot = Array.IndexOf(id[0] == 'a' ? ["Ears", "Neck", "Wrists", "RFinger", "LFinger"] : new[] { "Head", "Body", "Hands", "Legs", "Feet" }, item.Slot);
        var path = $"chara/{(id[0] == 'a' ? "accessory" : "equipment")}/{id}/{id}.imc";
        if (slot < 0 || read(path, path) is not { Length: >= 4 } imc)
            return found;

        for (var variant = 0; variant <= BitConverter.ToUInt16(imc, 0); variant++)
        {
            var at = 4 + (variant * 5 + slot) * 6;
            if (at + 6 > imc.Length)
                break;

            found.Add((variant, imc[at..(at + 6)]));
        }

        return found;
    }

    /// <summary>
    /// What the mod told the game about the item of a piece, such as "hides the hair", so the new mod does the same.
    /// </summary>
    /// <param name="target">Where the piece goes in the new mod.</param>
    /// <param name="changes">The changes of the options that were picked, the most important first.</param>
    public static List<JObject> Carry(string gamePath, string target, IEnumerable<JObject> changes)
    {
        var found = new List<JObject>();
        if (ModModels.TargetOf(ModModels.KeyOf(gamePath)) is not { } from || ModModels.TargetOf(ModModels.KeyOf(target)) is not { } to)
            return found;

        var moved = from.Id != to.Id;
        var accessory = IdOf(gamePath) is ['a', ..];
        foreach (var change in changes)
        {
            if (change["Manipulation"] is not JObject what)
                continue;

            static int Number(JToken? token)
                => token != null && int.TryParse((string?)token, out var number) ? number : -1;
            var type = (string?)change["Type"];
            var sameSlot = (string?)what["Slot"] == from.Slot;
            var switchSlot = ModModels.IsGlasses(ModModels.KeyOf(gamePath)) ? "Glasses" : from.Slot;
            var ours = type switch
            {
                // For another item these are made new, see Versions and Races.
                "Imc" => !moved && (string?)what["ObjectType"] == (accessory ? "Accessory" : "Equipment") && Number(what["PrimaryId"]) == from.Id && (string?)what["EquipSlot"] == from.Slot,
                "Eqdp" => !moved && sameSlot && Number(what["SetId"]) == from.Id,
                "Eqp" or "Est" => sameSlot && Number(what["SetId"]) == from.Id,
                "Gmp" => from.Slot == "Head" && !accessory && Number(what["SetId"]) == from.Id,
                "Atr" or "Shp" => ((string?)what["Slot"] == switchSlot || (string?)what["Slot"] is null or "" or "Unknown") && (what["Id"] == null || Number(what["Id"]) == from.Id),
                _ => false,
            };
            if (!ours)
                continue;

            var copy = (JObject)change.DeepClone();
            var inside = (JObject)copy["Manipulation"]!;
            if (type is "Atr" or "Shp")
                (inside["Slot"], inside["Id"]) = (ModModels.IsGlasses(ModModels.KeyOf(target)) ? "Glasses" : to.Slot, to.Id);
            else if (type != "Imc")
                inside["SetId"] = to.Id;
            found.Add(copy);
        }

        return found;
    }

    /// <summary>Tells the game which race the model on this item is made for. Without it the game could look for the model of another race.</summary>
    public static List<JObject> Races(string target, ushort character)
    {
        var found = new List<JObject>();
        var made = (GenderRace)ModelMeshLoader.ModelRace(target);
        if (ModModels.TargetOf(ModModels.KeyOf(target)) is not { } item || made == 0)
            return found;

        var both = item.Slot switch { "Head" or "Ears" => 3, "Body" or "Neck" => 12, "Hands" or "Wrists" => 48, "Legs" or "RFinger" => 192, _ => 768 };
        var races = character == 0 ? [] : ((GenderRace)character).Dependencies().TakeWhile(r => r != made).ToList();
        // Not one of the races this character takes its models from: then only say it is there.
        if (character != 0 && !((GenderRace)character).Dependencies().Contains(made))
            races.Clear();
        foreach (var race in races.Append(made))
        {
            var (gender, model) = race.Split();
            found.Add(new JObject
            {
                ["Type"] = "Eqdp",
                ["Manipulation"] = new JObject { ["Gender"] = gender.ToString(), ["Race"] = model.ToString(), ["SetId"] = item.Id, ["Slot"] = item.Slot, ["Entry"] = race == made ? both : 0 },
            });
        }

        return found;
    }

    /// <summary>Only the first of changes that are about the same thing.</summary>
    private static IEnumerable<JObject> Once(IEnumerable<JObject> changes)
        => changes.DistinctBy(c =>
        {
            var copy = (JObject)c.DeepClone();
            (copy["Manipulation"] as JObject)?.Remove("Entry");
            return copy.ToString();
        });

    /// <summary>
    /// For clothes and jewelry: what the game needs to know about the item it was moved onto, for every version of it.
    /// All versions use the material that was put in v0001, and show the parts this piece shows.
    /// </summary>
    /// <param name="gamePath">Where the model went.</param>
    /// <param name="parts">The parts the piece shows, one bit for each. Null for all.</param>
    /// <param name="keepMaterials">Every color keeps its own material: for a piece that stays on its own item.</param>
    /// <returns>Nothing for tails and ears, which have no versions.</returns>
    public static List<JObject> Versions(string gamePath, ushort? parts, Func<string, string, byte[]?> read, bool keepMaterials = false)
    {
        if (ModModels.TargetOf(ModModels.KeyOf(gamePath)) is not { } item)
            return [];

        return Entries(gamePath, read).Select(e =>
        {
            var sound = BitConverter.ToUInt16(e.Entry, 2);
            return new JObject
            {
                ["Type"] = "Imc",
                ["Manipulation"] = new JObject
                {
                    ["ObjectType"] = IdOf(gamePath) is ['a', ..] ? "Accessory" : "Equipment",
                    ["PrimaryId"] = item.Id,
                    ["Variant"] = e.Variant,
                    ["EquipSlot"] = item.Slot,
                    ["Entry"] = new JObject
                    {
                        ["MaterialId"] = keepMaterials ? e.Entry[0] : 1,
                        ["DecalId"] = e.Entry[1],
                        ["VfxId"] = keepMaterials ? e.Entry[4] : 0,
                        ["MaterialAnimationId"] = keepMaterials ? e.Entry[5] : 0,
                        ["AttributeMask"] = parts ?? 1023,
                        ["SoundId"] = sound >> 10,
                    },
                },
            };
        }).ToList();
    }

    private static string Folder(string gamePath)
        => gamePath[..Math.Max(0, gamePath.IndexOf("/model/", StringComparison.OrdinalIgnoreCase))];

    [System.Text.RegularExpressions.GeneratedRegex(@"^chara/(?:equipment/(?<id>e\d{4})|accessory/(?<id>a\d{4})|human/c\d{4}/obj/(?:tail/(?<id>t\d{4})|zear/(?<id>z\d{4})))/model/", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex IdRegex();

    // The skin of the body, which a model of clothes can bring along. It is found by its own name, wherever the model is.
    [System.Text.RegularExpressions.GeneratedRegex(@"mt_c\d{4}b\d{4}", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex SkinRegex();

    /// <summary>A folder name for the new mod that is not taken yet.</summary>
    public static string FreeFolder(string modRoot, string name)
    {
        var clean = new string(name.Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        var folder = Prefix + (clean.Length > 0 ? clean : "My stitch");
        for (var n = 2; Directory.Exists(Path.Combine(modRoot, folder)); n++)
            folder = $"{Prefix}{(clean.Length > 0 ? clean : "My stitch")} {n}";
        return folder;
    }

    /// <summary>Writes the new mod into its own folder in the folder of Penumbra. It still has to be added to Penumbra.</summary>
    /// <param name="files">Every file of the mod by its game path.</param>
    /// <param name="from">The names of the mods its pieces came from, for its description.</param>
    /// <param name="versions">From <see cref="Versions"/>, for the items pieces were moved onto.</param>
    public static void Write(string modRoot, string folder, string name, IReadOnlyDictionary<string, byte[]> files, IEnumerable<string> from, IEnumerable<JObject>? versions = null)
    {
        var root = Path.Combine(modRoot, folder);
        if (Directory.Exists(root))
            throw new IOException($"{folder} is there already.");

        // Written next to it first, so a half written mod never shows up in Penumbra.
        var temporary = root + ".writing";
        if (Directory.Exists(temporary))
            Directory.Delete(temporary, true);
        Directory.CreateDirectory(temporary);
        try
        {
            var redirections = new JObject();
            foreach (var (gamePath, bytes) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                var relative = Path.Combine(gamePath.Split('/'));
                var target = Path.Combine(temporary, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, bytes);
                redirections[gamePath] = relative;
            }

            var meta = new JObject
            {
                ["FileVersion"] = 3,
                ["Name"] = name.Trim().Length > 0 ? name.Trim() : "My stitch",
                ["Author"] = "NeuroStitch",
                ["Description"] = "Made with NeuroStitch in Neuro Bone Editor, from: " + string.Join(", ", from.Distinct()),
                ["Version"] = "1.0",
                ["Website"] = string.Empty,
                ["ModTags"] = new JArray("NeuroStitch"),
            };
            var main = new JObject
            {
                ["Name"] = string.Empty,
                ["Priority"] = 0,
                ["Files"] = redirections,
                ["FileSwaps"] = new JObject(),
                ["Manipulations"] = new JArray(Once(versions ?? [])),
            };
            File.WriteAllText(Path.Combine(temporary, "meta.json"), meta.ToString(), Encoding.UTF8);
            File.WriteAllText(Path.Combine(temporary, "default_mod.json"), main.ToString(), Encoding.UTF8);
            Directory.Move(temporary, root);
        }
        catch
        {
            if (Directory.Exists(temporary))
                Directory.Delete(temporary, true);
            throw;
        }
    }
}
