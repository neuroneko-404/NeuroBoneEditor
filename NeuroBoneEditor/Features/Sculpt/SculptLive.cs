using System.Security.Cryptography;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Penumbra.Api.Enums;
using Penumbra.Api.IpcSubscribers;
using Penumbra.GameData.Enums;
using Penumbra.GameData.Files;
using Penumbra.GameData.Interop;

namespace NeuroBoneEditor.Features.Sculpt;

/// <summary>
/// Puts a sculpt on the player's own character. It writes changed copies of the models into a folder of this plugin
/// and asks Penumbra to use those for now. The mods themselves are only ever read.
/// </summary>
public sealed class SculptLive : IDisposable
{
    private const string Tag = "NeuroBoneEditor.Sculpt";
    private const int Priority = 1000;

    private readonly IDalamudPluginInterface _pi;
    private readonly IDataManager _data;
    private readonly IObjectTable _objects;
    private readonly IFramework _framework;
    private readonly SculptPresetStore _store;
    private readonly Logger _logger;
    private readonly string _folder;
    private readonly IDisposable _penumbraStarted;
    private readonly IDisposable _settingChanged;

    private Dictionary<string, string> _paths = new();
    private Guid _collection;
    private string _character = string.Empty;
    private bool _active;
    private int _run;
    private bool _working;
    private bool _again;
    private long _nextLook;
    private int _look;
    private long _refreshAt;
    private bool _startChecked;
    private bool _disposed;

    public string Status { get; private set; } = string.Empty;

    public bool IsShown
        => _active;

    public SculptLive(IDalamudPluginInterface pi, IDataManager data, IObjectTable objects, IFramework framework, SculptPresetStore store, Logger logger)
    {
        _pi = pi;
        _data = data;
        _objects = objects;
        _framework = framework;
        _store = store;
        _logger = logger;
        _folder = Path.Combine(pi.GetPluginConfigDirectory(), "sculpt_live");
        Directory.CreateDirectory(_folder);
        CleanFolder();

        _penumbraStarted = Initialized.Subscriber(pi, OnPenumbraStarted);
        _settingChanged = ModSettingChanged.Subscriber(pi, OnSettingChanged);
        _framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        _disposed = true;
        _framework.Update -= OnUpdate;
        _penumbraStarted.Dispose();
        _settingChanged.Dispose();

        // "Shown" stays remembered, so it can come back after a restart.
        if (_active)
            TakeOff(true);
    }

    /// <summary>The model files of the character, as the mods have them, so without the sculpt that may be on it.</summary>
    public sealed record Sources(List<(string Resolved, string GamePath)> Worn, List<(string Resolved, string GamePath)> Body, string Deformer,
        ushort Race, Dictionary<string, string> BoneParents, Guid Collection, string ModFolder);

    /// <summary>Has to run on the main thread of the game.</summary>
    /// <param name="who">Whose models to find. The player's own if not given.</param>
    /// <param name="sculpted">Take the models with the sculpt on them, if there is one.</param>
    public Sources? FindSources(out string problem, Dalamud.Game.ClientState.Objects.Types.IGameObject? who = null, bool sculpted = false)
    {
        problem = string.Empty;
        if ((who ?? _objects.LocalPlayer) is not { } player)
        {
            problem = "Your character is not loaded yet.";
            return null;
        }

        var (valid, _, collection) = new GetCollectionForObject(_pi).Invoke(player.ObjectIndex);
        var found = new GetGameObjectResourcePaths(_pi).Invoke(player.ObjectIndex);
        if (!valid || found.Length == 0 || found[0] is not { } files)
        {
            problem = "Penumbra does not know your character yet. Try again in a moment.";
            return null;
        }

        var gamePaths = files.Values.SelectMany(p => p).Where(p => p.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
        if (gamePaths.Count == 0)
        {
            problem = "Penumbra reported no models for your character.";
            return null;
        }

        // While the sculpt is on, Penumbra answers with the changed copies. Lift it for a moment to see the real files.
        var lift = _active && !sculpted;
        if (lift)
            new RemoveTemporaryMod(_pi).Invoke(Tag, _collection, Priority);
        try
        {
            var resolve = new ResolveGameObjectPath(_pi);
            var race = BoneSkeletonReader.RaceCode(player.Address);
            var worn = gamePaths.Select(p => (Resolved: resolve.Invoke(p, player.ObjectIndex), GamePath: p)).ToList();
            var body = ModelMeshLoader.FindBaseBody(race, p =>
            {
                var file = resolve.Invoke(p, player.ObjectIndex);
                return Path.IsPathRooted(file) ? File.Exists(file) ? file : null : _data.FileExists(file) ? file : null;
            });

            var nodes = new List<BoneNode>();
            BoneSkeletonReader.Read(player.Address, nodes);
            var parents = new Dictionary<string, string>();
            foreach (var node in nodes)
            {
                if (node.Parent >= 0)
                    parents.TryAdd(node.Name, nodes[node.Parent].Name);
            }

            return new Sources(worn, body, resolve.Invoke(ModelMeshLoader.RacialDeformerPath, player.ObjectIndex), race, parents, collection.Id, new GetModDirectory(_pi).Invoke());
        }
        finally
        {
            if (lift)
                new AddTemporaryMod(_pi).Invoke(Tag, _collection, _paths, string.Empty, Priority);
        }
    }

    /// <summary>The folder and name of every mod in Penumbra.</summary>
    public Dictionary<string, string> Mods()
        => new GetModList(_pi).Invoke();

    /// <summary>The options that are chosen for a mod in Penumbra, or null if it was never set up there.</summary>
    public Dictionary<string, List<string>>? ChosenOptions(Guid collection, string mod, string name)
    {
        var (answer, settings) = new GetCurrentModSettings(_pi).Invoke(collection, mod, name);
        return answer == PenumbraApiEc.Success && settings is { } found ? found.Item3.ToDictionary(o => o.Key, o => o.Value.ToList()) : null;
    }

    public byte[]? ReadFile(string resolved, string gamePath)
        => Path.IsPathRooted(resolved) && File.Exists(resolved)
            ? File.ReadAllBytes(resolved)
            : _data.GetFile(_data.FileExists(resolved) ? resolved : gamePath)?.Data;

    /// <summary>Puts a sculpt on the character, or brings it up to date.</summary>
    public void Show(SculptPreset preset)
    {
        _store.Settings.Shown = preset.Id;
        _store.SaveSettings();
        Refresh();
    }

    /// <summary>Back to how the mods have it.</summary>
    public void Hide()
    {
        _store.Settings.Shown = Guid.Empty;
        _store.SaveSettings();
        _run++;
        _refreshAt = 0;
        _again = false;
        if (_active)
            TakeOff(true);
        Status = "Your character is back to its normal models.";
    }

    private void Refresh()
    {
        if (_working)
        {
            _again = true;
            return;
        }

        if (_store.Find(_store.Settings.Shown) is not { } preset)
            return;

        var run = ++_run;
        _working = true;
        Status = "Putting the sculpt on your character...";
        _framework.RunOnFrameworkThread(() =>
        {
            Sources? sources;
            try
            {
                sources = FindSources(out var problem);
                if (sources == null)
                {
                    Finish(problem);
                    return;
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"Could not find the models to sculpt: {ex}");
                Finish("Could not ask Penumbra for your models. Is it loaded?");
                return;
            }

            var shape = preset.Shape;
            var clothes = _store.Settings.ClothesFollow;
            var items = preset.Items.Select(i => i.Copy()).Where(i => i.Places.Count > 0).ToList();
            Task.Run(() =>
            {
                try
                {
                    var paths = WriteModels(sources, SculptField.Unpack(shape), items, clothes, out var problems);
                    _framework.RunOnFrameworkThread(() => PutOn(run, sources, paths, problems));
                }
                catch (Exception ex)
                {
                    _logger.Error($"Writing the sculpted models failed: {ex}");
                    _framework.RunOnFrameworkThread(() => Finish("Could not write the sculpted models, see the log."));
                }
            });
        });
    }

    private void Finish(string status)
    {
        _working = false;
        Status = status;
        if (!_again || _disposed)
            return;

        _again = false;
        Refresh();
    }

    private Dictionary<string, string> WriteModels(Sources sources, List<SculptPoint> points, List<SculptItem> items, bool clothes, out List<string> problems)
    {
        problems = new List<string>();
        var paths = new Dictionary<string, string>();
        if (points.Count == 0 && items.Count == 0)
            return paths;

        var fields = new Dictionary<SculptGroup, SculptField>();
        PbdFile? pbd = null;
        if (sources.Race != 0 && ReadFile(sources.Deformer, ModelMeshLoader.RacialDeformerPath) is { Length: > 0 } pbdBytes)
            pbd = new PbdFile(pbdBytes);

        var body = sources.Body.Select(b => b.GamePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (resolved, gamePath) in sources.Body.Concat(sources.Worn.Where(w => !body.Contains(w.GamePath))))
        {
            var (group, isClothes) = body.Contains(gamePath) ? (SculptGroup.Body, false) : KindOf(gamePath);
            var place = body.Contains(gamePath) ? null : FindPlace(items, sources.ModFolder, resolved, gamePath);
            SculptField? field = null;
            if (group != SculptGroup.None && (clothes || !isClothes) && !fields.TryGetValue(group, out field))
                fields[group] = field = new SculptField(points, group);
            if (field is { IsEmpty: true })
                field = null;
            if (field == null && place == null)
                continue;

            var name = Path.GetFileName(gamePath);
            try
            {
                if (ReadFile(resolved, gamePath) is not { Length: > 0 } bytes)
                {
                    problems.Add($"{name} could not be read");
                    continue;
                }

                List<global::Penumbra.GameData.Data.RacialDeformer>? deformers = null;
                var race = ModelMeshLoader.ModelRace(gamePath);
                if (sources.Race != 0 && race != 0 && race != sources.Race)
                {
                    deformers = pbd == null ? null : ModelMeshLoader.GetDeformers(pbd, sources.Race, race);
                    if (deformers == null)
                    {
                        problems.Add($"{name} could not be fitted to your race");
                        continue;
                    }
                }

                if (ModelMeshLoader.Reshape(bytes, field, deformers, sources.BoneParents, isClothes, place) is not { } changed)
                    continue;

                // Named after what is in it: the game keeps files it knows by name, so a new shape needs a new name.
                var file = Path.Combine(_folder, Convert.ToHexString(SHA256.HashData(changed).AsSpan(0, 12)) + ".mdl");
                if (!File.Exists(file))
                {
                    File.WriteAllBytes(file + ".tmp", changed);
                    File.Move(file + ".tmp", file, true);
                }

                paths[gamePath] = file;
            }
            catch (Exception ex)
            {
                problems.Add($"{name}: {ex.GetType().Name}");
                _logger.Error($"Sculpting {gamePath} failed: {ex}");
            }
        }

        return paths;
    }

    /// <summary>Where a worn piece was moved to. Only counts for the mod it was moved for, as another mod can use the same item for something else.</summary>
    private static SculptPlace? FindPlace(List<SculptItem> items, string modFolder, string resolved, string gamePath)
    {
        if (!ModModels.IsItem(gamePath))
            return null;

        var key = ModModels.KeyOf(gamePath);
        var file = resolved.Replace('\\', '/');
        var root = modFolder.Replace('\\', '/').TrimEnd('/');
        return items.OrderBy(i => i.Mod.Length == 0)
            .Where(i => i.Mod.Length == 0 || file.StartsWith($"{root}/{i.Mod}/", StringComparison.OrdinalIgnoreCase))
            .Select(i => i.Places.GetValueOrDefault(key)).FirstOrDefault(p => p != null);
    }

    private static (SculptGroup Group, bool Clothes) KindOf(string gamePath)
    {
        var lower = gamePath.ToLowerInvariant();
        if (lower.StartsWith("chara/equipment/"))
            return Path.GetFileNameWithoutExtension(lower).Split('_')[^1] is "top" or "glv" or "dwn" or "sho" ? (SculptGroup.Body, true) : (SculptGroup.None, false);

        if (!lower.StartsWith("chara/human/"))
            return (SculptGroup.None, false);

        return lower.Contains("/obj/body/") ? (SculptGroup.Body, false)
            : lower.Contains("/obj/face/") ? (SculptGroup.Face, false)
            : lower.Contains("/obj/zear/") ? (SculptGroup.Ear, false)
            : lower.Contains("/obj/tail/") ? (SculptGroup.Tail, false)
            : (SculptGroup.None, false);
    }

    private void PutOn(int run, Sources sources, Dictionary<string, string> paths, List<string> problems)
    {
        // Switched off, or the plugin closed, while the files were being written.
        if (run != _run || _disposed)
        {
            Finish(Status);
            return;
        }

        try
        {
            var note = problems.Count > 0 ? $" {problems.Count} model(s) left out (first: {problems[0]})." : string.Empty;
            var same = _active && sources.Collection == _collection && paths.Count == _paths.Count
                && paths.All(p => _paths.TryGetValue(p.Key, out var old) && old == p.Value);
            if (!same)
            {
                var wasActive = _active;
                if (_active)
                    TakeOff(false);

                if (paths.Count > 0)
                {
                    var answer = new AddTemporaryMod(_pi).Invoke(Tag, sources.Collection, paths, string.Empty, Priority);
                    if (answer != PenumbraApiEc.Success)
                    {
                        Finish($"Penumbra did not accept the sculpt: {answer}");
                        if (wasActive)
                            Redraw();
                        return;
                    }

                    (_active, _paths, _collection, _character) = (true, paths, sources.Collection, CharacterName());
                }

                if (_active || wasActive)
                    Redraw();
            }

            _look = Look();
            Finish(paths.Count == 0 ? "This sculpt has no changes for your models yet." + note : $"The sculpt is on your character ({paths.Count} models)." + note);
        }
        catch (Exception ex)
        {
            _logger.Error($"Putting the sculpt on failed: {ex}");
            Finish("Could not put the sculpt on. Is Penumbra loaded?");
        }
    }

    private void TakeOff(bool redraw)
    {
        _active = false;
        _paths = new Dictionary<string, string>();
        try
        {
            new RemoveTemporaryMod(_pi).Invoke(Tag, _collection, Priority);
            if (redraw)
                Redraw();
        }
        catch (Exception ex)
        {
            // Happens when Penumbra was closed first, which takes the sculpt off as well.
            _logger.Debug($"Could not take the sculpt off: {ex.Message}");
        }
    }

    private void Redraw()
    {
        if (_objects.LocalPlayer is { } player)
            new RedrawObject(_pi).Invoke(player.ObjectIndex);
    }

    private string CharacterName()
        => _objects.LocalPlayer?.Name.TextValue ?? string.Empty;

    private void OnPenumbraStarted()
    {
        _active = false;
        _paths = new Dictionary<string, string>();
        if (_store.Settings.Shown != Guid.Empty && _startChecked)
            _refreshAt = Environment.TickCount64 + 2000;
    }

    private void OnSettingChanged(ModSettingChange change, Guid collection, string mod, bool inherited)
    {
        if (_active)
            _refreshAt = Environment.TickCount64 + 1000;
    }

    /// <summary>Once a second: did the character change clothes, mods or body? Then the sculpt has to be made for the new models.</summary>
    private void OnUpdate(IFramework framework)
    {
        var now = Environment.TickCount64;
        if (now < _nextLook)
            return;

        _nextLook = now + 1000;
        try
        {
            if (_objects.LocalPlayer == null)
                return;

            if (!_startChecked)
            {
                _startChecked = true;
                if (_store.Settings.Shown != Guid.Empty)
                {
                    if (_store.Settings.ShowAfterRestart)
                    {
                        _refreshAt = now + 3000;
                    }
                    else
                    {
                        _store.Settings.Shown = Guid.Empty;
                        _store.SaveSettings();
                    }
                }
            }

            if (_active && CharacterName() != _character)
            {
                Hide();
                Status = "Taken off, as you switched to another character.";
                return;
            }

            if (_active && !_working && Look() is var look && look != 0 && look != _look)
            {
                _look = look;
                _refreshAt = now + 900;
            }

            if (_refreshAt != 0 && now >= _refreshAt)
            {
                _refreshAt = 0;
                Refresh();
            }
        }
        catch (Exception ex)
        {
            _logger.Debug($"Looking for changed models failed: {ex.Message}");
        }
    }

    /// <summary>A number that changes when the character wears other models. 0 while it cannot be seen.</summary>
    private int Look()
    {
        if (_objects.LocalPlayer is not { } player)
            return 0;

        var model = ((Actor)player.Address).Model;
        if (!model.IsHuman)
            return 0;

        var hash = new HashCode();
        foreach (var slot in (ReadOnlySpan<HumanSlot>)[HumanSlot.Body, HumanSlot.Hands, HumanSlot.Legs, HumanSlot.Feet, HumanSlot.Face, HumanSlot.Ear,
                     HumanSlot.Head, HumanSlot.Hair, HumanSlot.Ears, HumanSlot.Neck, HumanSlot.Wrists, HumanSlot.RFinger, HumanSlot.LFinger])
            hash.Add(model.GetModelId(slot).Id);
        hash.Add(BoneSkeletonReader.RaceCode(player.Address));
        hash.Add(new GetCollectionForObject(_pi).Invoke(player.ObjectIndex).EffectiveCollection.Id);
        var result = hash.ToHashCode();
        return result == 0 ? 1 : result;
    }

    // Leftovers of the last time. They are only copies and are made again when needed.
    private void CleanFolder()
    {
        foreach (var file in Directory.EnumerateFiles(_folder, "*.mdl*"))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex)
            {
                _logger.Debug($"Could not delete an old sculpted model: {ex.Message}");
            }
        }
    }
}
