using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Penumbra.GameData.Enums;

namespace NeuroBoneEditor.Features;

/// <summary>How a mod is set in a collection.</summary>
public sealed record ModChoice(string Folder, int Priority, IReadOnlyDictionary<string, List<string>> Options);

/// <summary>
/// What a Penumbra collection does with the files of a character: which mods are on, their priorities, options and toggles.
/// Penumbra itself only knows that for collections that a character uses right now, so this reads the mods the same way.
/// </summary>
public sealed class CollectionFiles
{
    private const int AllVariants = -1;

    // Instead of a version of the materials: the one the game has for the item.
    private const int GameVersion = -1;

    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Slot, bool IsAccessory, int Set, int Variant), ushort> _parts = new();
    private readonly List<(string Name, string? Slot, int? Set, bool On)> _attributes = new();
    private readonly List<(string Name, string? Slot, int? Set, bool On)> _shapes = new();

    private readonly Dictionary<(string Slot, int Race, int Id), int> _skeletons = new();
    private readonly Dictionary<(string Slot, bool IsAccessory, int Set, int Variant), int> _materials = new();

    /// <summary>Mods whose files could not be read.</summary>
    public readonly List<string> Unread = new();

    public int Count
        => _files.Count;

    /// <summary>The file that is used for a game path, or null if no mod changes it.</summary>
    public string? Find(string gamePath)
        => _files.GetValueOrDefault(gamePath);

    /// <summary>Which extra bones a face, hairstyle, hat or top gets, or null if no mod says so. 0 is none.</summary>
    /// <param name="slot">"Face", "Hair", "Head" or "Body".</param>
    /// <param name="race">Race code, such as 801.</param>
    public int? SkeletonOf(string slot, int race, int id)
        => _skeletons.TryGetValue((slot, race, id), out var skeleton) ? skeleton : null;

    private readonly Dictionary<(string Clan, string Attribute), float> _sizes = new();

    /// <summary>A size of a clan, or null if no mod changes it.</summary>
    public float? SizeOf(SubRace clan, RspAttribute attribute)
        => _sizes.TryGetValue((clan.ToString(), attribute.ToString()), out var size) ? size : null;

    /// <summary>Which switchable parts of an item are on, one bit each, or null if no mod says so.</summary>
    /// <param name="slot">As designs call it, such as "Body".</param>
    public ushort? PartsOn(string slot, bool isAccessory, int set, int variant)
        => _parts.TryGetValue((slot, isAccessory, set, variant), out var on) || _parts.TryGetValue((slot, isAccessory, set, AllVariants), out on) ? on : null;

    /// <summary>Which version of its materials an item has, or null if it has the one of the game.</summary>
    public int? MaterialOf(string slot, bool isAccessory, int set, int variant)
        => (_materials.TryGetValue((slot, isAccessory, set, variant), out var id) || _materials.TryGetValue((slot, isAccessory, set, AllVariants), out id)) && id != GameVersion ? id : null;

    /// <summary>Whether a part with a name of its own is switched off.</summary>
    public bool IsPartOff(string attribute, string slot, int set)
        => Decide(_attributes, attribute, slot, set) == false;

    /// <summary>Whether another shape of the model is switched on.</summary>
    public bool IsShapeOn(string shape, string slot, int set)
        => Decide(_shapes, shape, slot, set) == true;

    private static bool? Decide(List<(string Name, string? Slot, int? Set, bool On)> all, string name, string slot, int set)
    {
        foreach (var one in all)
        {
            if (one.Name == name && (one.Slot == null || one.Slot == slot) && (one.Set == null || one.Set == set))
                return one.On;
        }

        return null;
    }

    /// <param name="root">The folder with all mods.</param>
    /// <param name="mods">The mods that are on. Can be called on any thread.</param>
    public static CollectionFiles Read(string root, IEnumerable<ModChoice> mods)
    {
        // What is added first stays, so the highest priority goes first.
        var result = new CollectionFiles();
        foreach (var mod in mods.OrderByDescending(m => m.Priority).ThenBy(m => m.Folder, StringComparer.OrdinalIgnoreCase))
        {
            var folder = Path.Combine(root, mod.Folder);
            try
            {
                result.Add(folder, mod.Options);
            }
            catch (Exception)
            {
                result.Unread.Add(mod.Folder);
            }
        }

        return result;
    }

    /// <summary>Adds the files of a mod with these options. The first one that has a file wins, so the most important mod goes first.</summary>
    private void Add(string folder, IReadOnlyDictionary<string, List<string>> chosen)
    {
        var (always, groups) = Open(folder);
        foreach (var (group, _) in groups.Select((g, i) => (g, i)).OrderByDescending(g => g.g.Value<int?>("Priority") ?? 0).ThenByDescending(g => g.i))
        {
            var options = (group["Options"] as JArray)?.OfType<JObject>().ToList() ?? [];
            var picked = Picked(group, options, chosen.GetValueOrDefault(group.Value<string>("Name") ?? string.Empty));
            switch (group.Value<string>("Type"))
            {
                case "Imc":
                    AddToggles(group, options.Where((_, i) => picked[i]).ToList());
                    break;
                case "Combining":
                    // Every combination of options has its own files.
                    var index = 0;
                    for (var i = 0; i < picked.Length; i++)
                        index |= picked[i] ? 1 << i : 0;
                    if (group["Containers"] is JArray containers && index < containers.Count && containers[index] is JObject container)
                        AddData(folder, container);
                    break;
                default:
                    foreach (var option in options.Where((_, i) => picked[i]).OrderByDescending(o => o.Value<int?>("Priority") ?? 0))
                        AddData(folder, option);
                    break;
            }
        }

        if (always != null)
            AddData(folder, always);
    }

    /// <summary>Newer mods have everything in one file, older ones a file for every group of options.</summary>
    private static (JObject? Always, List<JObject> Groups) Open(string folder)
    {
        var meta = ReadJson(Path.Combine(folder, "meta.json"));
        if (meta["DefaultData"] != null || meta["Groups"] != null || (meta.Value<int?>("FileVersion") ?? 0) >= 4)
            return (meta["DefaultData"] as JObject, (meta["Groups"] as JArray)?.OfType<JObject>().ToList() ?? []);

        var always = Path.Combine(folder, "default_mod.json");
        return (File.Exists(always) ? ReadJson(always) : null,
            Directory.GetFiles(folder, "group_*.json").Order(StringComparer.OrdinalIgnoreCase).Select(ReadJson).ToList());
    }

    private static JObject ReadJson(string file)
    {
        using var reader = new JsonTextReader(new StreamReader(file)) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }

    /// <summary>Which options are on. A group that was never set has the choice of the maker.</summary>
    private static bool[] Picked(JObject group, List<JObject> options, List<string>? names)
    {
        var single = group.Value<string>("Type") == "Single";
        var standard = group.Value<ulong?>("DefaultSettings") ?? 0;
        var picked = options.Select((o, i) => names != null ? names.Contains(o.Value<string>("Name") ?? string.Empty)
            : single ? standard == (ulong)i : i < 64 && (standard >> i & 1) != 0).ToArray();
        // Settings saved in a design are added behind those of the collection. Only one can be on: the last.
        if (single && names is { Count: > 1 })
            picked = options.Select(o => o.Value<string>("Name") == names[^1]).ToArray();
        // One of them is always on.
        if (single && picked.Length > 0 && !picked.Contains(true))
            picked[0] = true;
        return picked;
    }

    /// <summary>Adds the files and swaps of one option.</summary>
    private void AddData(string folder, JObject option)
    {
        foreach (var file in (option["Files"] as JObject)?.Properties() ?? [])
        {
            if (IsWanted(file.Name))
                _files.TryAdd(Clean(file.Name), Path.Combine(folder, file.Value.ToString().Replace('\\', Path.DirectorySeparatorChar)));
        }

        foreach (var swap in (option["FileSwaps"] as JObject)?.Properties() ?? [])
        {
            if (IsWanted(swap.Name))
                _files.TryAdd(Clean(swap.Name), Clean(swap.Value.ToString()));
        }

        foreach (var change in (option["Manipulations"] as JArray)?.OfType<JObject>() ?? [])
        {
            if (change["Manipulation"] is not JObject what)
                continue;

            switch (change.Value<string>("Type"))
            {
                case "Imc" when what["Entry"] is JObject entry:
                    AddParts(what, what.Value<int?>("Variant") ?? 0, entry.Value<int?>("AttributeMask") ?? 0x3FF, entry.Value<int?>("MaterialId") ?? 0);
                    break;
                case "Est" when what.Value<string>("Slot") is "Face" or "Hair" or "Head" or "Body":
                    AddSkeleton(what);
                    break;
                case "Rsp" when what.Value<string>("SubRace") is { } clan && what.Value<string>("Attribute") is { } attribute && what.Value<float?>("Entry") is { } size:
                    _sizes.TryAdd((clan, attribute), size);
                    break;
                case "Atr":
                    AddNamed(_attributes, what, "Attribute");
                    break;
                // Those with a condition join two pieces of clothing, which Penumbra decides while they are worn.
                case "Shp" when what["ConnectorCondition"] == null || what.Value<string>("ConnectorCondition") == "None":
                    AddNamed(_shapes, what, "Shape");
                    break;
            }
        }
    }

    /// <summary>Remembers which extra bones a mod gives to a face or hairstyle of one race.</summary>
    private void AddSkeleton(JObject what)
    {
        var race = what.Value<string>("Race") switch
        {
            "Midlander" => 101,
            "Highlander" => 301,
            "Elezen" => 501,
            "Miqote" => 701,
            "Roegadyn" => 901,
            "Lalafell" => 1101,
            "AuRa" => 1301,
            "Hrothgar" => 1501,
            "Viera" => 1701,
            _ => 0
        };
        // The code of a woman is 100 more than that of a man.
        if (race > 0 && what.Value<string>("Gender") is "Male" or "Female")
            _skeletons.TryAdd((what.Value<string>("Slot")!, race + (what.Value<string>("Gender") == "Female" ? 100 : 0), what.Value<int?>("SetId") ?? 0), what.Value<int?>("Entry") ?? 0);
    }

    /// <summary>Remembers which parts of an item are on, from a group of a mod that switches them one by one.</summary>
    private void AddToggles(JObject group, List<JObject> picked)
    {
        if (group["Identifier"] is not JObject what || picked.Any(o => o.Value<bool?>("IsDisableSubMod") == true))
            return;

        var mask = (group["DefaultEntry"] as JObject)?.Value<int?>("AttributeMask") ?? 0;
        foreach (var option in picked)
            mask ^= option.Value<int?>("AttributeMask") ?? 0;
        // Some groups only switch parts. Penumbra then takes the version of the materials from the game, also if another option says something else.
        var material = group.Value<bool?>("OnlyAttributes") == true ? GameVersion : (group["DefaultEntry"] as JObject)?.Value<int?>("MaterialId") ?? 0;
        AddParts(what, group.Value<bool?>("AllVariants") == true ? AllVariants : what.Value<int?>("Variant") ?? 0, mask, material);
    }

    /// <summary>Remembers which parts of an item are on, and which version of its materials it has.</summary>
    private void AddParts(JObject what, int variant, int mask, int material)
    {
        var kind = what.Value<string>("ObjectType");
        if (kind is not ("Equipment" or "Accessory") || what.Value<string>("EquipSlot") is not { } slot)
            return;

        var (accessory, set) = (kind == "Accessory", what.Value<int?>("PrimaryId") ?? 0);
        // A mod with a higher priority already decided about all of them.
        if (variant == AllVariants || !_parts.ContainsKey((slot, accessory, set, AllVariants)))
            _parts.TryAdd((slot, accessory, set, variant), (ushort)(mask & 0x3FF));
        if (material != 0 && (variant == AllVariants || !_materials.ContainsKey((slot, accessory, set, AllVariants))))
            _materials.TryAdd((slot, accessory, set, variant), material);
    }

    private static void AddNamed(List<(string, string?, int?, bool)> list, JObject what, string name)
    {
        if (what.Value<string>(name) is not { } found)
            return;

        var slot = what.Value<string>("Slot");
        list.Add((found, slot is null or "Unknown" ? null : slot, what.Value<int?>("Id"), what.Value<bool?>("Entry") == true));
    }

    /// <summary>Only what a picture of a character needs. Collections also hold sounds, effects and animations.</summary>
    private static bool IsWanted(string path)
        => path.StartsWith("chara/", StringComparison.OrdinalIgnoreCase)
            && (path.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".mtrl", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".pbd", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".sklb", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".est", StringComparison.OrdinalIgnoreCase)
                // Idles, for the way a preset stands.
                || path.EndsWith(".pap", StringComparison.OrdinalIgnoreCase));

    private static string Clean(string path)
        => path.Replace('\\', '/').ToLowerInvariant();
}
