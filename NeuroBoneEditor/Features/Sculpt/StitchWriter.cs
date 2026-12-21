using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Penumbra.GameData.Files;

namespace NeuroBoneEditor.Features.Sculpt;

/// <summary>NeuroStitch: puts pieces of different mods together into one new mod. The mods they came from are not changed.</summary>
public static class StitchWriter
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
    public static void Write(string modRoot, string folder, string name, IReadOnlyDictionary<string, byte[]> files, IEnumerable<string> from)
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
                ["Manipulations"] = new JArray(),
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
