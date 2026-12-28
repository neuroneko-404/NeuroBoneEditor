using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using NeuroBoneEditor.Profiles;
using Newtonsoft.Json.Linq;
using Penumbra.Api.Enums;
using Penumbra.GameData.Data;
using Penumbra.GameData.Enums;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NeuroBoneEditor.Features;

/// <summary>The models of a NeuroLink preset, without putting it on: the clothes, hair, face and tail of its designs, with the mods of its collection.</summary>
public sealed partial class LookModels(IDalamudPluginInterface pi, IDataManager data, IFramework framework, Logger logger) : IDisposable
{
    private const int LookEvery = 2500;

    // Asking for the settings of all mods takes long with thousands of them. So only after one changed, and now and then for new mods.
    private const int ModsEvery = 30000;
    private global::Luna.EventSubscriber<ModSettingChange, Guid, string, bool>? _settingChanged;
    private volatile bool _modsChanged = true;
    private (Guid Collection, long At, List<(ModChoice Mod, bool IsOn)>? Mods) _mods;

    public void Dispose()
    {
        _settingChanged?.Dispose();
        _cleaner?.Dispose();
    }

    /// <summary>All mods of a collection with their options, also those that are off. Remembered for a moment, as asking for all of them is slow.</summary>
    private List<(ModChoice Mod, bool IsOn)>? ModsOf(Guid collection)
    {
        _settingChanged ??= global::Penumbra.Api.IpcSubscribers.ModSettingChanged.Subscriber(pi, (_, _, _, _) => _modsChanged = true);
        var now = Environment.TickCount64;
        if (!_modsChanged && _mods.Mods != null && _mods.Collection == collection && now - _mods.At < ModsEvery)
            return _mods.Mods;

        _modsChanged = false;
        var (code, settings) = new global::Penumbra.Api.IpcSubscribers.GetAllModSettings(pi).Invoke(collection);
        _mods = (collection, now, code == PenumbraApiEc.Success && settings != null
            ? settings.Select(s => (new ModChoice(s.Key, s.Value.Item2, s.Value.Item3), s.Value.Item1)).ToList()
            : null);
        return _mods.Mods;
    }

    /// <summary>Whether Glamourer also uses the mod settings that are saved in a design. That is a choice in its own settings, off for most.</summary>
    private bool UsesModsOfDesigns()
    {
        try
        {
            var file = Path.Combine(pi.ConfigFile.DirectoryName!, "Glamourer.json");
            return File.Exists(file) && JObject.Parse(File.ReadAllText(file)).Value<bool?>("AlwaysApplyAssociatedMods") == true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>The mods that are on, after the designs changed some of them. A design can switch a mod on or off, and choose its options.</summary>
    /// <param name="mods">All mods of the collection, also those that are off.</param>
    internal static List<ModChoice> WithDesigns(IEnumerable<(ModChoice Mod, bool IsOn)> mods, IEnumerable<JObject?> designs)
    {
        var all = new Dictionary<string, (ModChoice Mod, bool IsOn)>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
            all[mod.Mod.Folder] = mod;

        foreach (var saved in designs.SelectMany(d => (d?["Mods"] as JArray)?.OfType<JObject>() ?? []))
        {
            if (saved.Value<string>("Directory") is not { Length: > 0 } folder)
                continue;

            // Older designs only save whether it is on. Other states, such as "Inherit", leave the mod as it is in the collection.
            var state = saved.Value<string>("State") ?? (saved.Value<bool?>("Enabled") is { } on ? on ? "Enabled" : "Disabled" : string.Empty);
            if (state is not ("Enabled" or "Disabled"))
                continue;

            var before = all.TryGetValue(folder, out var known) ? known.Mod : new ModChoice(folder, 0, new Dictionary<string, List<string>>());
            var options = before.Options.ToDictionary(o => o.Key, o => o.Value.ToList());
            if (saved["Settings"] is JArray groups)
            {
                foreach (var group in groups.OfType<JObject>())
                {
                    if (group.Value<string>("Name") is not { } name)
                        continue;

                    var names = group.Value<bool?>("DisableAllUnknown") == true ? [] : options.GetValueOrDefault(name) ?? [];
                    foreach (var option in (group["Options"] as JArray)?.OfType<JObject>() ?? [])
                    {
                        if (option.Value<string>("Name") is not { } choice)
                            continue;

                        names.Remove(choice);
                        if (option.Value<string>("State") == "Enabled")
                            names.Add(choice);
                    }

                    options[name] = names;
                }
            }
            else if (saved["Settings"] is JObject older)
            {
                foreach (var group in older.Properties())
                    options[group.Name] = group.Value is JArray list ? list.Select(o => o.ToString()).ToList() : [group.Value.ToString()];
            }

            all[folder] = (new ModChoice(folder, saved.Value<int?>("Priority") ?? before.Priority, options), state == "Enabled");
        }

        return all.Values.Where(m => m.IsOn).Select(m => m.Mod).ToList();
    }

    /// <summary>The names in a design, how the files of that slot end, and its place in the file that says which parts are on.</summary>
    private static readonly (string Name, string Slot, int Part)[] Slots =
    [
        ("Head", "met", 0), ("Body", "top", 1), ("Hands", "glv", 2), ("Legs", "dwn", 3), ("Feet", "sho", 4),
        ("Ears", "ear", 0), ("Neck", "nek", 1), ("Wrists", "wrs", 2), ("RFinger", "rir", 3), ("LFinger", "ril", 4)
    ];

    private volatile List<ViewerModelPart> _parts = [];
    private volatile string _status = string.Empty;
    private volatile bool _loading;
    private volatile string _loaded = string.Empty;
    private volatile string _note = string.Empty;
    private volatile string _sculptNote = string.Empty;
    private Guid _preset;
    private long _nextLook;
    private List<Guid> _outfits = [];

    /// <summary>The complete outfits in the preset, if there is more than one. Only one of them can be seen, as each covers all the others.</summary>
    public IReadOnlyList<Guid> Outfits
        => _outfits;

    /// <summary>The one of <see cref="Outfits"/> that is shown now.</summary>
    public Guid Outfit { get; private set; }

    /// <summary>The designs that are left out for a preset, because another outfit is shown.</summary>
    public IReadOnlyCollection<Guid> LeftOut(NeuroPreset preset)
        => preset.Id != _preset ? [] : _outfits.Where(o => o != Outfit).ToArray();

    /// <summary>Shows the next one of the outfits. It starts with a random one, and then goes round.</summary>
    public void ShowAnother()
    {
        if (_outfits.Count > 1)
            (Outfit, _nextLook) = (_outfits[(_outfits.IndexOf(Outfit) + 1) % _outfits.Count], 0);
    }

    /// <summary>Whether a design is a whole outfit, and not something small to put over one.</summary>
    private static bool IsOutfit(JObject design)
        => design["Equipment"] is JObject equipment && ((string[])["Body", "Legs"]).All(slot => (equipment[slot] as JObject)?.Value<bool?>("Apply") == true);

    public List<ViewerModelPart> Parts
        => _parts;

    /// <summary>The bones of the preset to stand on, or null to use your own, if they could not be read.</summary>
    public IReadOnlyList<BoneNode>? Bones
        => _bones;

    private volatile List<BoneNode>? _bones;

    /// <summary>Whether to show the look with its real colors and textures, or grey.</summary>
    public bool InColor { get; set; }

    /// <summary>Whether to use textures as large as they are in the mod.</summary>
    public bool InFullDetail { get; set; }

    /// <summary>Somebody still uses the models, so they stay. <see cref="Update"/> does this too.</summary>
    public void Keep()
        => Interlocked.Exchange(ref _usedAt, Environment.TickCount64);

    /// <summary>The standing idle to show the look in, or null if it is not needed.</summary>
    public int? Idle
    {
        get => _idle;
        set
        {
            if (_idle != value)
                (_idle, _nextLook) = (value, 0);
        }
    }

    private int? _idle;

    /// <summary>How the look stands in <see cref="Idle"/>, or null if that is not known yet or can not be shown.</summary>
    public ViewerPose? IdlePose
        => _idlePose;

    private volatile ViewerPose? _idlePose;
    private volatile string _idleNote = string.Empty;
    private (string Key, ViewerPose? Pose) _idleRead = (string.Empty, null);

    /// <summary>How large the game shows this look, next to the models. 1 is as large as they are.</summary>
    public float Size { get; private set; } = 1f;

    private long _usedAt;
    private Timer? _cleaner;

    // What was mixed for the look on screen. The next look takes the same skin, face and hair from here, which costs no memory.
    private volatile IReadOnlyDictionary<string, (int Most, Paint[]? Paints)>? _mixed;

    /// <summary>Textures take a lot of memory. So they go when nobody looks at them any more.</summary>
    private void Clean()
    {
        if (!_loading && _parts.Count > 0 && Environment.TickCount64 - Interlocked.Read(ref _usedAt) > 20000)
            (_loaded, _parts, _nextLook, _mixed) = (string.Empty, [], 0, null);
    }

    private ((CollectionFiles, ushort, int, int, int, int) Key, List<BoneNode> Bones)? _bonesRead;

    /// <summary>What to show while there is no picture.</summary>
    public string Status
        => _status;

    /// <summary>What is not as it will be in the game. Empty if there is nothing to say.</summary>
    public string Note
        => _note;

    /// <summary>Everything that has to be asked on the thread of the game. The rest is worked out next to it.</summary>
    /// <param name="Mods">The mods of the collection that are on, or null if Penumbra did not say.</param>
    private sealed record Question(Guid Preset, IReadOnlyList<(Guid Id, JObject? Design)> Designs, Guid Collection, string ModFolder, List<ModChoice>? Mods, List<string> Worn, ushort Index, ushort Race, ushort RaceNow,
        Dictionary<string, string> BoneParents, Dictionary<string, uint> ShownNow, ushort FaceParts, bool HasModsOfDesigns,
        List<string> WornMaterials, WornColors WornColors, bool InColor, bool InFullDetail, int? Idle);

    /// <summary>The models to show, by slot, with the number and version of the item, so its parts can be looked up.</summary>
    /// <param name="FaceParts">Which switchable parts of the face are on, one bit for each.</param>
    internal sealed record Dressed(SortedDictionary<string, string> Models, Dictionary<string, (string Slot, bool IsAccessory, int Set, int Variant, int Part)> Items, List<string> Notes, ushort FaceParts);

    // The mods of a collection, and what they looked like when they were read.
    private (string Key, CollectionFiles Files)? _known;

    /// <summary>Looks now and then if the preset, a design or a mod changed, and loads the models again if so. Call it on every frame.</summary>
    public void Update(NeuroPreset preset, nint address)
    {
        Interlocked.Exchange(ref _usedAt, Environment.TickCount64);
        _cleaner ??= new Timer(_ => Clean(), null, 10000, 10000);
        if (preset.Id != _preset)
        {
            (_preset, _parts, _bones, _loaded, _status, _note, _nextLook) = (preset.Id, [], null, string.Empty, "Loading this look...", string.Empty, 0);
            (_outfits, Outfit) = ([], Guid.Empty);
            (_idlePose, _idleNote) = (null, string.Empty);
        }

        var now = Environment.TickCount64;
        if (_loading || now < _nextLook)
            return;

        _nextLook = now + LookEvery;
        try
        {
            var race = address == 0 ? (ushort)0 : BoneSkeletonReader.RaceCode(address);
            if (race == 0)
            {
                _status = "Your character is not loaded yet.";
                return;
            }

            var question = Ask(preset, address, race);
            _loading = true;
            Task.Run(() => Answer(question));
        }
        catch (Exception ex)
        {
            _status = "This look could not be read. Are Penumbra and Glamourer on?";
            _nextLook = now + 5 * LookEvery;
            logger.Debug($"Reading the look of a NeuroLink preset failed: {ex}");
        }
    }

    /// <summary>Asks Glamourer and Penumbra everything that is needed for a preset. Only on the main thread; Answer does the rest in the background.</summary>
    private Question Ask(NeuroPreset preset, nint address, ushort race)
    {
        var index = BoneSkeletonReader.ObjectIndex(address);
        var designs = preset.DesignIds.Select(id => (Id: id, Design: new global::Glamourer.Api.IpcSubscribers.GetDesignJObject(pi).Invoke(id))).ToList();
        var outfits = designs.Where(d => d.Design != null && IsOutfit(d.Design)).Select(d => d.Id).Distinct().ToList();
        _outfits = outfits.Count > 1 ? outfits : [];
        if (!_outfits.Contains(Outfit))
            Outfit = _outfits.Count > 0 ? _outfits[Random.Shared.Next(_outfits.Count)] : Guid.Empty;
        designs.RemoveAll(d => d.Id != Outfit && _outfits.Contains(d.Id));

        // Without one in the preset, it is the collection you have now.
        var collection = preset.CollectionId != Guid.Empty ? preset.CollectionId : new global::Penumbra.Api.IpcSubscribers.GetCollectionForObject(pi).Invoke(index).EffectiveCollection.Id;
        var fromDesigns = designs.Any(d => d.Design?["Mods"] is JArray { Count: > 0 }) && UsesModsOfDesigns();
        var mods = ModsOf(collection) is { } all ? WithDesigns(all, fromDesigns ? designs.Select(d => d.Design) : []) : null;

        // What the preset leaves as it is, is what you wear now.
        var worn = new global::Penumbra.Api.IpcSubscribers.GetGameObjectResourcePaths(pi).Invoke(index).FirstOrDefault()?.Values
            .Select(paths => paths.Where(p => p.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).FirstOrDefault()).OfType<string>().ToList() ?? [];
        var materials = !InColor ? [] : new global::Penumbra.Api.IpcSubscribers.GetGameObjectResourcePaths(pi).Invoke(index).FirstOrDefault()?.Values
            .SelectMany(paths => paths.Where(p => p.EndsWith(".mtrl", StringComparison.OrdinalIgnoreCase))).ToList() ?? [];
        if (worn.Count == 0)
            throw new InvalidOperationException("Penumbra reported no models");

        var nodes = new List<BoneNode>();
        BoneSkeletonReader.Read(address, nodes);
        var parents = new Dictionary<string, string>();
        foreach (var node in nodes.Where(n => n.Parent >= 0))
            parents.TryAdd(node.Name, nodes[node.Parent].Name);

        var sculpted = preset.SculptId != Guid.Empty && preset.SculptId != NeuroPreset.NoSculpt;
        _sculptNote = sculpted ? "The sculpt is not in this picture." : string.Empty;
        return new Question(preset.Id, designs, collection, new global::Penumbra.Api.IpcSubscribers.GetModDirectory(pi).Invoke(), mods, worn, index, RaceOf(designs.Select(d => d.Design), race), race, parents,
            BoneSkeletonReader.ShownParts(address), BoneSkeletonReader.FaceParts(address), fromDesigns, materials,
            BoneSkeletonReader.ColorsOf(address), InColor, InFullDetail, _idle);
    }

    /// <summary>Works out which models the preset would show, and loads them. Runs in the background.</summary>
    private void Answer(Question question)
    {
        try
        {
            var collection = question.Mods == null ? new CollectionFiles() : ReadCollection(question.ModFolder, question.Mods);
            string Resolve(string path)
                => collection.Find(path) ?? path;
            // Always its own bones: another race, hairstyle or collection has others than you have now. Without them, the clothes are shown on the body you have now.
            var race = question.Race;
            List<BoneNode>? bones = BonesOf(question, Resolve, collection);
            if (bones is { Count: 0 })
                (race, bones) = (question.RaceNow, null);
            var parents = question.BoneParents;
            if (bones != null)
            {
                parents = new Dictionary<string, string>();
                foreach (var bone in bones.Where(b => b.Parent >= 0))
                    parents.TryAdd(bone.Name, bones[bone.Parent].Name);
            }

            FindIdle(question, race, Resolve);
            FindSize(question, race, collection);
            var look = Dress(question.Designs.Select(d => d.Design), question.Worn, race, Resolve, question.RaceNow, question.FaceParts);

            // Where Penumbra knows the answer itself, it has the last word. It does not know what the designs would change.
            var files = look.Models.Values.Distinct().ToDictionary(p => p, Resolve);
            foreach (var (path, file) in question.HasModsOfDesigns ? [] : AskPenumbra(question.Collection, files.Keys.ToList()))
            {
                if (!string.Equals(ModelMeshLoader.FileKey(file), ModelMeshLoader.FileKey(files[path]), StringComparison.Ordinal))
                    logger.Debug($"NeuroLink preview: {path} is {file} in Penumbra, and was {files[path]} here.");
                files[path] = file;
            }

            var notes = look.Notes.Append(_sculptNote).Append(_idleNote);
            if (question.Mods == null)
                notes = notes.Prepend("Penumbra did not tell which mods are on.");
            var isBody = look.Models.Where(m => m.Key.StartsWith("body ", StringComparison.Ordinal)).Select(m => m.Value).ToHashSet();
            var entries = files.Where(f => Exists(f.Value)).Select(f => (Resolved: f.Value, GamePath: f.Key)).ToList();
            var key = string.Join('|', entries.Select(e => $"{e.GamePath}>{e.Resolved}{PartsOf(e.GamePath)}")) + _known?.Key + race + (bones != null) + ColorKey(question);
            if (question.Preset != _preset)
                return;

            _note = string.Join(" ", notes.Where(n => n.Length > 0).Distinct());
            if (key == _loaded)
                return;

            var (parts, status) = ModelMeshLoader.Load(entries.Where(e => !isBody.Contains(e.GamePath)), entries.Where(e => isBody.Contains(e.GamePath)).ToList(), Read,
                Resolve(ModelMeshLoader.RacialDeformerPath), race, parents, new Dictionary<string, string>(), PartsOf, IsOff, question.ShownNow);
            foreach (var part in parts)
            {
                SwitchShapes(part, look, collection);
                if (bones != null)
                    RaceSkeleton.ReplaceMissing(part, bones);
            }

            // The first time the grey body is there right away, as the colors take a moment.
            if (question.InColor && question.Preset == _preset && _parts.Count == 0)
                (_bones, _parts, _status) = (bones, parts, status);
            if (question.InColor)
                PaintParts();
            else
                _mixed = null; // Without color nothing of it is shown, so it does not stay in memory.

            // Another preset can be picked in the meantime.
            if (question.Preset == _preset)
                (_bones, _parts, _status, _loaded) = (bones, parts, status, key);

            void PaintParts()
            {
                try
                {
                    var colors = LookColors.Of(question.Designs.Select(d => d.Design), question.WornColors, data.GetFile("chara/xls/charamake/human.cmp")?.Data);
                    var models = ModelsToPaint(parts, look, collection, question.RaceNow == race ? question.WornMaterials : []);
                    // First with small textures, which shows colors in a moment. Then the sharp ones take their place.
                    var first = new LookPainter(path => Read(path, path), race, HasOtherBody(question, race), colors, IsWet(question), question.InFullDetail, _mixed, LookPainter.FirstLook) { SecondClan = IsSecondClan(question) };
                    first.PaintAll(models);
                    _mixed = first.Made;
                    if (question.Preset != _preset)
                        return;

                    (_bones, _parts, _status) = (bones, parts, status);
                    var painter = new LookPainter(path => Read(path, path), race, HasOtherBody(question, race), colors, IsWet(question), question.InFullDetail, first.Made) { SecondClan = IsSecondClan(question) };
                    painter.PaintAll(models);
                    _mixed = painter.Made;
                    if (!painter.Missing.IsEmpty)
                        logger.Debug($"NeuroLink preview: no colors for {string.Join(", ", painter.Missing.Distinct())}");
                }
                catch (Exception ex)
                {
                    // Then it stays grey, as without colors.
                    logger.Error($"Coloring the look of a NeuroLink preset failed: {ex}");
                }
            }

            ushort? PartsOf(string path)
                => path == look.Models.GetValueOrDefault("face") ? look.FaceParts : look.Items.TryGetValue(path, out var item)
                    ? collection.PartsOn(Slots.First(s => s.Slot == item.Slot).Name, item.IsAccessory, item.Set, item.Variant)
                        ?? AttributesOf($"chara/{(item.IsAccessory ? "accessory/a" : "equipment/e")}{item.Set:D4}/{(item.IsAccessory ? 'a' : 'e')}{item.Set:D4}.imc", item.Part, item.Variant)
                    : null;

            bool IsOff(string path, string attribute)
                => look.Items.TryGetValue(path, out var item) && collection.IsPartOff(attribute, Slots.First(s => s.Slot == item.Slot).Name, item.Set);

            // Materials and textures are only known once the models are read.
            byte[]? Read(string resolved, string gamePath)
            {
                if (ReadAt(resolved, gamePath) is { } found)
                    return found;

                foreach (var shared in OtherPlaces(gamePath))
                {
                    if (ReadAt(shared, shared) is { } other)
                        return other;
                }

                return null;
            }

            byte[]? ReadAt(string resolved, string gamePath)
            {
                if (resolved == gamePath)
                    resolved = Resolve(gamePath);
                if (Path.IsPathRooted(resolved) && File.Exists(resolved))
                    return File.ReadAllBytes(resolved);
                if (data.FileExists(resolved))
                    return data.GetFile(resolved)?.Data;
                // A mod can name a file it does not have.
                return data.FileExists(gamePath) ? data.GetFile(gamePath)?.Data : null;
            }
        }
        catch (Exception ex)
        {
            if (question.Preset == _preset)
                _status = "The models of this look could not be loaded.";
            _nextLook = Environment.TickCount64 + 5 * LookEvery;
            logger.Error($"Loading the look of a NeuroLink preset failed: {ex}");
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Changes with every color of the look.</summary>
    private static string ColorKey(Question question)
    {
        if (!question.InColor)
            return "grey";

        var text = new StringBuilder(question.InFullDetail ? "full" : "").Append(Convert.ToHexString(question.WornColors.Customize)).AppendJoin(',', question.WornColors.Stains).AppendJoin(',', question.WornMaterials.Order(StringComparer.Ordinal));
        foreach (var (_, design) in question.Designs)
            text.Append(design?["Customize"]).Append(design?["Parameters"]).Append(design?["Materials"]).Append(design?["Equipment"]);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>The last value of the designs, or what you have now.</summary>
    private static int CustomizeOf(Question question, string name, int now)
        => question.Designs.Select(d => (d.Design?["Customize"] as JObject)?[name] as JObject).LastOrDefault(v => v?.Value<bool?>("Apply") == true)?["Value"] is { } value ? (int)value : now;

    /// <summary>Xaela have a skin of their own, and share their race with Raen.</summary>
    private static bool HasOtherBody(Question question, ushort race)
        => race is 1301 or 1401 && CustomizeOf(question, "Clan", question.WornColors.Customize.ElementAtOrDefault(4)) == 12;

    private static bool IsSecondClan(Question question)
        => CustomizeOf(question, "Clan", question.WornColors.Customize.ElementAtOrDefault(4)) is > 0 and var clan && clan % 2 == 0;

    private static bool IsWet(Question question)
        => CustomizeOf(question, "Wetness", 0) != 0;

    /// <summary>In which order the game has the slots. Advanced dyes are saved by these numbers.</summary>
    private static readonly string[] SlotOrder = ["met", "top", "glv", "dwn", "sho", "ear", "nek", "wrs", "rir", "ril", "hair", "face", "tail"];

    /// <summary>Finds for every model where it is worn and which version of its materials it has.</summary>
    internal List<LookPainter.Model> ModelsToPaint(List<ViewerModelPart> parts, Dressed look, CollectionFiles collection, IReadOnlyList<string> wornMaterials)
    {
        var models = new List<LookPainter.Model>();
        foreach (var part in parts)
        {
            if (look.Models.FirstOrDefault(m => m.Value.EndsWith("/" + part.Label, StringComparison.OrdinalIgnoreCase)) is not { Key: { } place, Value: var path })
                continue;

            var slot = place == "glasses" ? 16 : Array.IndexOf(SlotOrder, place == "zear" ? "tail" : place);
            // Bare skin has the slot of what could be worn there. Its nails take the dyes of the gloves and shoes.
            if (slot < 0)
                slot = Array.FindIndex(SlotOrder, s => path.EndsWith($"_{s}.mdl", StringComparison.OrdinalIgnoreCase));
            var version = 1;
            if (look.Items.TryGetValue(path, out var item))
                version = collection.MaterialOf(Slots.First(s => s.Slot == item.Slot).Name, item.IsAccessory, item.Set, item.Variant)
                    ?? MaterialVersionOf($"chara/{(item.IsAccessory ? "accessory/a" : "equipment/e")}{item.Set:D4}/{(item.IsAccessory ? 'a' : 'e')}{item.Set:D4}.imc", item.Part, item.Variant) ?? 1;
            // What a design puts on has its version from that. Only for the rest it is known from what you wear.
            models.Add(new LookPainter.Model(part, path, slot, version, look.Items.ContainsKey(path) ? [] : wornMaterials));
        }

        return models;
    }

    /// <summary>Which version of its materials the game uses for a color of an item.</summary>
    private int? MaterialVersionOf(string path, int part, int variant)
    {
        try
        {
            return variant > 0 && data.GetFile<Lumina.Data.Files.ImcFile>(path) is { } file && variant <= file.Count && file.GetVariant(part, variant - 1).MaterialId is > 0 and var id ? id : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The race and gender a character has with these designs on, as a code such as 801.</summary>
    /// <param name="now">What it is now. A design can also leave that as it is, or only change the gender.</param>
    internal static ushort RaceOf(IEnumerable<JObject?> designs, ushort now)
    {
        // The code of a woman is 100 more than that of a man.
        var isWoman = now / 100 % 2 == 0;
        var man = isWoman ? now - 100 : now;
        foreach (var look in designs.Select(d => d?["Customize"]).OfType<JObject>())
        {
            int Value(string name)
                => (look[name] as JObject)?.Value<int?>("Value") ?? 0;
            bool Applies(string name)
                => (look[name] as JObject)?.Value<bool?>("Apply") == true;
            if (Applies("Clan") && RaceCode(Value("Race"), Value("Clan"), 0) is > 0 and var other)
                man = other;
            if (Applies("Gender"))
                isWoman = Value("Gender") == 1;
        }

        return (ushort)(man + (isWoman ? 100 : 0));
    }

    /// <summary>The bones of the race of the preset, with those of its face and hair. Mods can bring bones of their own.</summary>
    private List<BoneNode> BonesOf(Question question, Func<string, string> resolve, CollectionFiles collection)
    {
        var (face, hair, hat, top) = (1, 1, 0, 0);
        foreach (var path in Dress(question.Designs.Select(d => d.Design), question.Worn, question.Race, resolve, question.RaceNow).Models.Values)
        {
            if (FaceRegex().Match(path) is { Success: true } f)
                face = int.Parse(f.Groups[1].ValueSpan);
            else if (HairRegex().Match(path) is { Success: true } h)
                hair = int.Parse(h.Groups[1].ValueSpan);
            else if (HatOrTopRegex().Match(path) is { Success: true } item && !GlassesRegex().IsMatch(path))
                (hat, top) = item.Groups[2].Value.Equals("met", StringComparison.OrdinalIgnoreCase) ? (int.Parse(item.Groups[1].ValueSpan), top) : (hat, int.Parse(item.Groups[1].ValueSpan));
        }

        // This is asked every few seconds, and the files are only read when something changed.
        var key = (collection, question.Race, face, hair, hat, top);
        if (_bonesRead is { } read && ReferenceEquals(read.Key.Item1, collection) && read.Key == key)
            return read.Bones;

        // Of a mod if it has one. If that can not be read, the one of the game.
        var bones = RaceSkeleton.Nodes(path => SkeletonFile(path, resolve), question.Race, face, hair, (slot, id) => collection.SkeletonOf(slot, question.Race, id), hat, top);
        _bonesRead = (key, bones);
        return bones;
    }

    /// <summary>The mods are only read again if something about them changed.</summary>
    private CollectionFiles ReadCollection(string root, List<ModChoice> mods)
    {
        var text = new StringBuilder(root);
        foreach (var mod in mods.OrderBy(m => m.Folder, StringComparer.Ordinal))
        {
            text.Append('|').Append(mod.Folder).Append(mod.Priority).Append(File.GetLastWriteTimeUtc(Path.Combine(root, mod.Folder, "meta.json")).Ticks);
            foreach (var (group, names) in mod.Options.OrderBy(o => o.Key, StringComparer.Ordinal))
                text.Append(';').Append(group).Append('=').AppendJoin(',', names);
        }

        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        if (_known is { } known && known.Key == key)
            return known.Files;

        var files = CollectionFiles.Read(root, mods);
        _known = (key, files);
        if (files.Unread.Count > 0)
            logger.Debug($"NeuroLink preview: could not read {string.Join(", ", files.Unread)}");
        return files;
    }

    /// <summary>A skeleton file of a mod, if it can be read. Otherwise the one of the game. Also for the tables that say which skeleton to use.</summary>
    private byte[]? SkeletonFile(string path, Func<string, string> resolve)
    {
        var file = resolve(path);
        if (Path.IsPathRooted(file) && File.Exists(file) && File.ReadAllBytes(file) is var bytes && (!path.EndsWith(".sklb", StringComparison.Ordinal) || RaceSkeleton.Read(bytes) != null))
            return bytes;
        return data.FileExists(path) ? data.GetFile(path)?.Data : null;
    }

    /// <summary>The height from the designs, or else your own, in the race of the look.</summary>
    private void FindSize(Question question, ushort race, CollectionFiles collection)
    {
        var now = question.WornColors.Customize;
        if (now.Length < 5)
            return;

        var size = CharacterSize.Of(data.GetFile("chara/xls/charamake/human.cmp")?.Data, (SubRace)CustomizeOf(question, "Clan", now[4]), race / 100 % 2 == 0, CustomizeOf(question, "Height", now[3]), collection.SizeOf);
        if (question.Preset == _preset)
            Size = size;
    }

    /// <summary>Reads the idle that is asked for, of a mod in the collection or of the game. Only when it is another one than before.</summary>
    private void FindIdle(Question question, ushort race, Func<string, string> resolve)
    {
        if (question.Idle is not { } idle)
        {
            (_idlePose, _idleNote) = (null, string.Empty);
            return;
        }

        // Penumbra knows best which mod wins, unless the designs change the mods.
        var paths = Features.IdlePose.Paths(race, idle).ToList();
        var known = question.HasModsOfDesigns ? [] : AskPenumbra(question.Collection, paths.Select(p => p.Path).ToList());
        var (from, _, file) = paths.Select(p => (p.Race, p.Path, File: known.GetValueOrDefault(p.Path) ?? resolve(p.Path)))
            .FirstOrDefault(p => Path.IsPathRooted(p.File) ? File.Exists(p.File) : data.FileExists(p.File));
        var skeleton = $"chara/human/c{race:D4}/skeleton/base/b0001/skl_c{race:D4}b0001.sklb";
        var key = $"{file}|{(Path.IsPathRooted(file ?? string.Empty) ? File.GetLastWriteTimeUtc(file!).Ticks : 0)}|{race}|{resolve(skeleton)}";
        if (_idleRead.Key != key)
        {
            ViewerPose? pose = null;
            try
            {
                var pap = file == null ? null : Path.IsPathRooted(file) ? File.ReadAllBytes(file) : data.GetFile(file)?.Data;
                if (pap != null && SkeletonFile(skeleton, resolve) is { } sklb
                 && framework.RunOnFrameworkThread(() => Features.IdlePose.Read(pap, sklb, race, pi.ConfigDirectory.FullName)).GetAwaiter().GetResult() is { } bones)
                    pose = new ViewerPose(Features.IdlePose.NameOf(idle), 0f, 0f, string.Empty) { Bones = bones };
            }
            catch (Exception ex)
            {
                logger.Error($"Reading idle {idle} for a NeuroLink preset failed: {ex}");
            }

            logger.Information($"NeuroLink preview: idle {idle} of c{from:D4} for c{race:D4} {(pose == null ? "can not be shown" : "is shown")}, from {(Path.IsPathRooted(file ?? string.Empty) ? Path.GetRelativePath(question.ModFolder, file!) : "the game")}.");
            _idleRead = (key, pose);
        }

        if (question.Preset == _preset)
            (_idlePose, _idleNote) = (_idleRead.Pose, _idleRead.Pose == null ? $"Idle {idle} can not be shown here, so the body stands in the A-pose." : string.Empty);
    }

    /// <summary>What Penumbra makes of the paths. Nothing if no character uses the collection now.</summary>
    private Dictionary<string, string> AskPenumbra(Guid collection, List<string> paths)
        => framework.RunOnFrameworkThread(() =>
        {
            var found = new Dictionary<string, string>();
            var ask = new global::Penumbra.Api.IpcSubscribers.ResolvePath(pi);
            foreach (var path in paths)
            {
                if (ask.Invoke(collection, path, out var file) != PenumbraApiEc.Success)
                    break;
                found[path] = string.IsNullOrEmpty(file) ? path : file;
            }

            return found;
        }).GetAwaiter().GetResult();

    /// <summary>Mods can hold other shapes of a model, which the collection switches on.</summary>
    private static void SwitchShapes(ViewerModelPart part, Dressed look, CollectionFiles collection)
    {
        if (look.Items.FirstOrDefault(i => i.Key.EndsWith("/" + part.Label, StringComparison.OrdinalIgnoreCase)) is not { Key: not null } item)
            return;

        var slot = Slots.First(s => s.Slot == item.Value.Slot).Name;
        foreach (var (name, changes) in part.Shapes)
        {
            if (!collection.IsShapeOn(name, slot, item.Value.Set))
                continue;

            foreach (var (corner, vertex) in changes)
                part.Indices[corner] = vertex;
        }
    }

    /// <summary>Puts the designs on, over what is worn now.</summary>
    /// <param name="resolve">Turns a game path into the file of the collection.</param>
    /// <param name="now">The race of the character that wears it. If the look is for another race, that one gets a face, hair and tail of its own.</param>
    /// <param name="faceParts">Which switchable parts of the face are on now. The designs can change them.</param>
    internal Dressed Dress(IEnumerable<JObject?> designs, IEnumerable<string> worn, ushort race, Func<string, string> resolve, ushort now = 0, ushort faceParts = 0)
    {
        var isOther = now != 0 && now != race;
        var models = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var items = new Dictionary<string, (string Slot, bool IsAccessory, int Set, int Variant, int Part)>(StringComparer.OrdinalIgnoreCase);
        var notes = new List<string>();
        foreach (var path in worn)
        {
            if (SlotOf(path) is not { } slot)
                continue;

            if (!isOther)
                models.TryAdd(slot, path);
            // The same clothes, but the file for the other race. The face and hair of your own race stay behind.
            else if (WornRegex().Match(path) is { Success: true } clothes && Choose(code => $"{clothes.Groups[1].Value}{code:D4}{clothes.Groups[2].Value}") is { } fitting)
                models.TryAdd(slot, fitting);
        }

        if (isOther)
        {
            Own("face", 'f', "fac");
            Own("hair", 'h', "hir");
            Own("tail", 't', "til");
            Own("zear", 'z', "zer");
        }

        foreach (var slot in (string[])["top", "glv", "dwn", "sho"])
        {
            if (Choose(code => $"chara/equipment/e0000/model/c{code:D4}e0000_{slot}.mdl") is { } path)
                models["body " + slot] = path;
        }

        foreach (var design in designs)
        {
            if (design == null)
            {
                notes.Add("One of its designs is not in Glamourer any more.");
                continue;
            }

            Wear(design["Equipment"] as JObject);
            SwitchFaceParts(design["Customize"] as JObject);
            if ((design["Bonus"] as JObject)?["Glasses"] is JObject glasses && glasses.Value<bool?>("Apply") == true)
                Put("glasses", "met", 0, GlassesOf(glasses.Value<ulong?>("BonusId") ?? 0));
            if (!Customize(design["Customize"] as JObject))
                notes.Add("Its design is for another race or gender. Here you see the clothes on the body you have now.");
        }

        // A design can also hide the hat, or the ears of Viera. The last one that says something about it decides, whichever design the hat is from.
        if (IsHidden("Hat"))
            models.Remove("met");
        if (IsHidden("VieraEars"))
            models.Remove("zear");
        return new Dressed(models, items, notes, faceParts);

        bool IsHidden(string what)
            => designs.Select(d => (d?["Equipment"] as JObject)?[what] as JObject).LastOrDefault(e => e?.Value<bool?>("Apply") == true)?.Value<bool?>("Show") == false;

        // Horns, whiskers, tattoos and such. A design saves each of them on its own, and can also leave one as it is.
        void SwitchFaceParts(JObject? look)
        {
            for (var i = 0; i < 7; i++)
            {
                if (look?[$"FacialFeature{i + 1}"] is not JObject one || one.Value<bool?>("Apply") != true)
                    continue;

                var bit = 1 << i;
                faceParts = (ushort)(one.Value<int?>("Value") is > 0 ? faceParts | bit : faceParts & ~bit);
            }
        }

        void Wear(JObject? equipment)
        {
            if (equipment == null)
                return;

            foreach (var (name, slot, part) in Slots)
            {
                if (equipment[name] is JObject item && item.Value<bool?>("Apply") == true)
                    Put(slot, slot, part, ModelOf(item.Value<ulong?>("ItemId") ?? 0));
            }
        }

        void Put(string place, string slot, int part, (ushort Set, byte Variant)? wanted)
        {
            var before = models.GetValueOrDefault(place);
            models.Remove(place);
            if (wanted is not { } model)
                return;

            var isAccessory = slot is "ear" or "nek" or "wrs" or "rir" or "ril";
            var (kind, letter) = isAccessory ? ("accessory", 'a') : ("equipment", 'e');
            var folder = $"chara/{kind}/{letter}{model.Set:D4}/";
            // The game knows best which race's file it takes, if this is worn already.
            var path = before != null && before.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && Exists(resolve(before)) ? before
                : Choose(code => $"{folder}model/c{code:D4}{letter}{model.Set:D4}_{slot}.mdl");
            if (path == null)
                return;

            models[place] = path;
            items[path] = (slot, isAccessory, model.Set, model.Variant, part);
        }

        // False if it is for another race: then those files would not fit on this body.
        bool Customize(JObject? look)
        {
            if (look == null)
                return true;

            int Value(string name)
                => (look[name] as JObject)?.Value<int?>("Value") ?? 0;
            bool Applies(string name)
                => (look[name] as JObject)?.Value<bool?>("Apply") == true && Value(name) > 0;
            if (RaceCode(Value("Race"), Value("Clan"), Value("Gender")) != race)
                return !Applies("Clan") && (look["Gender"] as JObject)?.Value<bool?>("Apply") != true;

            if (!isOther && Applies("Hairstyle"))
                Swap("hair", 'h', "hir", Value("Hairstyle"));
            if (!isOther && Applies("TailShape"))
            {
                if (models.ContainsKey("tail"))
                    Swap("tail", 't', "til", Value("TailShape"));
                else if (models.ContainsKey("zear"))
                    Swap("zear", 'z', "zer", Value("TailShape"));
            }

            if (isOther)
            {
                // The second clan of most races has faces of its own.
                var number = Value("Face");
                Own("face", 'f', "fac", number > 100 ? number : 0, Value("Clan") % 2 == 0 ? 100 + number % 100 : 0, number % 100);
                Own("hair", 'h', "hir", Value("Hairstyle"));
                Own("tail", 't', "til", Value("TailShape"));
                Own("zear", 'z', "zer", Value("TailShape"));
                return true;
            }

            // The second clan of a race has its faces from 101 on.
            if (Applies("Face") && models.GetValueOrDefault("face") is { } face && FaceRegex().Match(face) is { Success: true } now)
                Swap("face", 'f', "fac", int.Parse(now.Groups[1].ValueSpan) / 100 * 100 + Value("Face") % 100);
            return true;
        }

        // For another race: the first of these numbers that it has. If it has none of them, the first one there is. Not every race starts at 1.
        void Own(string slot, char letter, string end, params int[] wanted)
        {
            foreach (var id in wanted.Where(i => i > 0).Concat(Enumerable.Range(1, 16)))
            {
                var path = $"chara/human/c{race:D4}/obj/{slot}/{letter}{id:D4}/model/c{race:D4}{letter}{id:D4}_{end}.mdl";
                if (!Exists(resolve(path)))
                    continue;

                models[slot] = path;
                return;
            }
        }

        void Swap(string slot, char letter, string end, int id)
        {
            if (Choose(code => $"chara/human/c{code:D4}/obj/{slot}/{letter}{id:D4}/model/c{code:D4}{letter}{id:D4}_{end}.mdl") is { } path)
                models[slot] = path;
        }

        // Races without a file of their own borrow one. A mod mostly replaces only the one that is borrowed, so that one goes first.
        string? Choose(Func<ushort, string> pathOf)
        {
            string? first = null;
            foreach (var code in ((GenderRace)race).Dependencies().Select(r => (ushort)r))
            {
                var path = pathOf(code);
                var file = resolve(path);
                if (!Exists(file))
                    continue;
                if (Path.IsPathRooted(file) && code / 100 % 2 == race / 100 % 2)
                    return path;
                first ??= path;
            }

            return first;
        }
    }

    private bool Exists(string file)
        => Path.IsPathRooted(file) ? File.Exists(file) : data.FileExists(file);

    private static string? SlotOf(string path)
        => path.StartsWith("chara/equipment/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("chara/accessory/", StringComparison.OrdinalIgnoreCase)
            ? GlassesRegex().IsMatch(path) ? "glasses" : Path.GetFileNameWithoutExtension(path) is { Length: > 3 } name ? name[^3..].ToLowerInvariant() : null
            : !path.StartsWith("chara/human/", StringComparison.OrdinalIgnoreCase) ? null
            : KindRegex().Match(path) is { Success: true } kind ? kind.Groups[1].Value.ToLowerInvariant() : path;

    /// <summary>The model of an item, or null if nothing is worn there.</summary>
    private (ushort Set, byte Variant)? ModelOf(ulong item)
    {
        // Glamourer can also save a model without an item: the set, the second number, the version and what it is, behind one bit that marks it.
        if (item > uint.MaxValue)
            return (item & 1ul << 48) != 0 ? ((ushort)item, (byte)(item >> 32)) : null;

        // The highest numbers are "nothing" of every slot.
        if (item is 0 or > uint.MaxValue - 1024 || data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault((uint)item) is not { } row || row.ModelMain == 0)
            return null;

        return ((ushort)row.ModelMain, (byte)(row.ModelMain >> 16));
    }

    /// <summary>Glasses and other things on the face. The number of the item is in the lowest part.</summary>
    private (ushort Set, byte Variant)? GlassesOf(ulong item)
        => (ushort)item is > 0 and var id && data.GetExcelSheet<Lumina.Excel.Sheets.Glasses>().GetRowOrDefault(id) is { Model: > 0 } row ? ((ushort)row.Model, (byte)(row.Model >> 16)) : null;

    /// <summary>Which parts of an item the game shows for a color, one bit for each. Null if the game does not say.</summary>
    private ushort? AttributesOf(string path, int part, int variant)
    {
        try
        {
            if (variant == 0 || data.GetFile<Lumina.Data.Files.ImcFile>(path) is not { } file || variant > file.Count)
                return null;

            return (ushort)(file.GetVariant(part, variant - 1).AttributeMask & 0x3FF);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Where else a material can be that is not at the place its name gives. Races share materials: the race in the file name has them
    /// in its own folder. Many hairstyles have only one, with the Midlanders, while their models still name the race that wears them.
    /// Without it the hair is drawn as solid strips.
    /// Materials of old mods can also ask for textures of hair, tails and ears by names that the game does not have any more.
    /// </summary>
    internal static IEnumerable<string> OtherPlaces(string gamePath)
    {
        if (gamePath.Contains("/obj/hair/", StringComparison.OrdinalIgnoreCase) || gamePath.Contains("/obj/tail/", StringComparison.OrdinalIgnoreCase)
         || gamePath.Contains("/obj/zear/", StringComparison.OrdinalIgnoreCase))
        {
            if (gamePath.EndsWith("_n.tex", StringComparison.OrdinalIgnoreCase))
                yield return gamePath[..^"_n.tex".Length] + "_norm.tex";
            if (gamePath.EndsWith("_s.tex", StringComparison.OrdinalIgnoreCase))
                yield return gamePath[..^"_s.tex".Length] + "_mask.tex";
        }

        if (MaterialRegex().Match(gamePath) is not { Success: true } m)
            yield break;

        var (folder, named) = (m.Groups[2].Value, m.Groups[4].Value);
        string At(string code)
            => $"{m.Groups[1].Value}{code}{m.Groups[3].Value}{code}{m.Groups[5].Value}";

        if (folder != named)
            yield return At(named);
        if (!gamePath.Contains("/obj/hair/", StringComparison.OrdinalIgnoreCase))
            yield break;

        // The codes of women have an even number of hundreds. Their own Midlanders first, then the other.
        var woman = int.Parse(named) / 100 % 2 == 0;
        foreach (var code in (string[])(woman ? ["0201", "0101"] : ["0101", "0201"]))
        {
            if (code != named)
                yield return At(code);
        }
    }

    /// <summary>The number in the names of the files, such as 801, from what a design saves.</summary>
    internal static ushort RaceCode(int race, int clan, int gender)
    {
        var male = race switch
        {
            1 => clan == 2 ? 301 : 101,
            2 => 501,
            3 => 1101,
            4 => 701,
            5 => 901,
            6 => 1301,
            7 => 1501,
            8 => 1701,
            _ => 0
        };
        return (ushort)(male == 0 ? 0 : male + 100 * gender);
    }

    // These have numbers of their own, and can be worn with a hat.
    [GeneratedRegex(@"/e5[5-9]\d\d_met\.mdl$|/c\d{4}e5[5-9]\d\d_met\.mdl$", RegexOptions.IgnoreCase)]
    private static partial Regex GlassesRegex();

    [GeneratedRegex(@"e(\d{4})_(met|top)\.mdl$", RegexOptions.IgnoreCase)]
    private static partial Regex HatOrTopRegex();

    [GeneratedRegex(@"/obj/(hair|face|tail|zear)/", RegexOptions.IgnoreCase)]
    private static partial Regex KindRegex();

    [GeneratedRegex(@"^(chara/human/c)(\d{4})(/.*/mt_c)(\d{4})([^/]*)$", RegexOptions.IgnoreCase)]
    private static partial Regex MaterialRegex();

    [GeneratedRegex(@"/obj/hair/h(\d{4})/", RegexOptions.IgnoreCase)]
    private static partial Regex HairRegex();

    [GeneratedRegex(@"^(chara/(?:equipment|accessory)/[ea]\d{4}/model/c)\d{4}([ea]\d{4}_\w+\.mdl)$", RegexOptions.IgnoreCase)]
    private static partial Regex WornRegex();

    [GeneratedRegex(@"/f(\d{4})/", RegexOptions.IgnoreCase)]
    private static partial Regex FaceRegex();
}
