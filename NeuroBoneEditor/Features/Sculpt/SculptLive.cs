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

    /// <summary>For when the folder of Penumbra can not be used. Other players do not see what is in here.</summary>
    private readonly string _ownFolder;

    /// <summary>
    /// Where the changed models are, inside the folder of Penumbra: sync plugins only send files from there to other players.
    /// The end of the path tells them apart from the real models.
    /// </summary>
    private static readonly string LiveFolder = Path.Combine(OwnFolderName, "sculpt_live");
    private const string OwnFolderName = "NeuroBoneEditor";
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

    /// <summary>How often the models of the character are asked for again when they are not there yet, such as right after logging in.</summary>
    private const int MaxTries = 15;
    private int _tries;
    private bool _disposed;

    public string Status { get; private set; } = string.Empty;

    public bool IsShown
        => _active;

    /// <summary>Only remembers what it needs. Nothing is put on until it is asked for.</summary>
    public SculptLive(IDalamudPluginInterface pi, IDataManager data, IObjectTable objects, IFramework framework, SculptPresetStore store, Logger logger)
    {
        _pi = pi;
        _data = data;
        _objects = objects;
        _framework = framework;
        _store = store;
        _logger = logger;
        _ownFolder = Path.Combine(pi.GetPluginConfigDirectory(), "sculpt_live");
        Directory.CreateDirectory(_ownFolder);
        CleanFolder(_ownFolder, TimeSpan.Zero);
        TidyLiveFolder();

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
        ushort Race, Dictionary<string, string> BoneParents, Guid Collection, string ModFolder,
        Dictionary<string, string> Files);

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

            return new Sources(worn, body, resolve.Invoke(ModelMeshLoader.RacialDeformerPath, player.ObjectIndex), race, parents, collection.Id, new GetModDirectory(_pi).Invoke(),
                files.SelectMany(f => f.Value.Select(p => (Path: p, File: f.Key))).GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().File, StringComparer.OrdinalIgnoreCase));
        }
        finally
        {
            if (lift)
                new AddTemporaryMod(_pi).Invoke(Tag, _collection, _paths, string.Empty, Priority);
        }
    }

    /// <summary>Main thread only: the bones of the character as they are now.</summary>
    public bool ReadSkeleton(List<BoneNode> nodes)
        => _objects.LocalPlayer is { } player && BoneSkeletonReader.Read(player.Address, nodes);

    /// <summary>Main thread only: which parts of each model the game shows now, so the view hides the same ones.</summary>
    public Dictionary<string, uint>? ReadShownParts()
        => _objects.LocalPlayer is { } player ? BoneSkeletonReader.ShownParts(player.Address) : null;

    /// <summary>Your own character, or 0 while there is none.</summary>
    public nint OwnAddress
        => _objects.LocalPlayer?.Address ?? 0;

    /// <summary>How large the game shows your own character.</summary>
    public float OwnSize
        => CharacterSize.Of(_objects.LocalPlayer?.Address ?? 0);

    public byte[]? ReadFile(string resolved, string gamePath)
        => Path.IsPathRooted(resolved)
            ? AnyCase(resolved) is { } file ? File.ReadAllBytes(file) : null
            : _data.GetFile(_data.FileExists(resolved) ? resolved : gamePath)?.Data;

    /// <summary>
    /// The file, even when its name has other capitals than the mod says. Windows does not mind those, so mods are full of them,
    /// but on Linux the file would not be found.
    /// </summary>
    public static string? AnyCase(string path)
    {
        if (File.Exists(path))
            return path;

        try
        {
            var folder = Path.GetDirectoryName(path);
            var names = new List<string> { Path.GetFileName(path) };
            while (folder is { Length: > 0 } && !Directory.Exists(folder))
            {
                names.Insert(0, Path.GetFileName(folder));
                folder = Path.GetDirectoryName(folder);
            }

            if (folder is not { Length: > 0 })
                return null;

            foreach (var name in names)
            {
                var next = Directory.EnumerateFileSystemEntries(folder).FirstOrDefault(e => string.Equals(Path.GetFileName(e), name, StringComparison.OrdinalIgnoreCase));
                if (next == null)
                    return null;

                folder = next;
            }

            return File.Exists(folder) ? folder : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Puts a sculpt on the character, or brings it up to date.</summary>
    public void Show(SculptPreset preset)
    {
        _store.Settings.Shown = preset.Id;
        _store.SaveSettings();
        _takeNew = true;
        Refresh();
    }

    /// <summary>Takes the sculpt off the character.</summary>
    public void HideSculpt()
    {
        _store.Settings.Shown = Guid.Empty;
        _store.SaveSettings();
        Refresh();
    }

    /// <summary>On the character, or waiting until it can be put on.</summary>
    private bool IsWanted
        => _active || _character.Length > 0 && AnythingShown;

    private bool AnythingShown
        => _store.Find(_store.Settings.Shown) != null;

    /// <summary>Back to how the mods have it.</summary>
    public void Hide()
    {
        var before = _collection;
        _store.Settings.Shown = Guid.Empty;
        _store.SaveSettings();
        _run++;
        _refreshAt = 0;
        _again = false;
        (_tries, _character) = (0, string.Empty);
        TakeOff(false);
        // Also what an earlier start of the plugin may have left behind, which it does not know of any more.
        RemoveLeftovers(before);
        try
        {
            Redraw();
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not redraw your character: {ex.Message}");
        }

        if (!_working)
            TidyLiveFolder();
        Status = "Your character is back to its normal models.";
    }

    /// <summary>Takes a sculpt off that is still in Penumbra although nothing should be on.</summary>
    /// <returns>Whether there was one.</returns>
    private bool RemoveLeftovers(Guid collection)
    {
        try
        {
            var found = false;
            var current = _objects.LocalPlayer is { } player ? new GetCollectionForObject(_pi).Invoke(player.ObjectIndex).EffectiveCollection.Id : Guid.Empty;
            foreach (var id in new[] { collection, current }.Where(c => c != Guid.Empty).Distinct())
                found |= new RemoveTemporaryMod(_pi).Invoke(Tag, id, Priority) == PenumbraApiEc.Success;
            return found;
        }
        catch (Exception ex)
        {
            _logger.Debug($"Looking for a sculpt that was left behind failed: {ex.Message}");
            return false;
        }
    }

    // The sculpt as it was when it was put on. New strokes wait until the user puts it on again, also when other models are made because of new clothes.
    private (SculptPreset Preset, int Revision, string Shape)? _applied;
    private bool _takeNew = true;

    /// <summary>Whether this sculpt was changed after it was put on the character.</summary>
    public bool IsBehind(SculptPreset preset)
        => _applied is { } applied && applied.Preset == preset && applied.Revision != preset.Revision;

    /// <summary>Makes the models on the character again, if there are any.</summary>
    public void Refresh()
    {
        if (_working)
        {
            _again = true;
            return;
        }

        if (!AnythingShown)
        {
            _run++;
            if (_active)
                TakeOff(true);
            Status = "Your character is back to its normal models.";
            return;
        }

        var run = ++_run;
        _working = true;
        Status = "Putting it on your character...";
        _framework.RunOnFrameworkThread(() =>
        {
            Sources? sources;
            try
            {
                // Remembered here already, so it does not go to another character when nothing could be put on yet.
                if (CharacterName() is { Length: > 0 } name)
                    _character = name;
                sources = FindSources(out var problem);
                if (sources == null)
                {
                    TryLater(problem);
                    return;
                }
            }
            catch (Exception ex)
            {
                if (_tries == 0)
                    _logger.Error($"Could not find the models to sculpt: {ex}");
                TryLater("Could not ask Penumbra for your models. Is it loaded?");
                return;
            }

            _tries = 0;

            var sculpt = _store.Find(_store.Settings.Shown);
            if (_takeNew || _applied?.Preset != sculpt)
                _applied = sculpt == null ? null : (sculpt, sculpt.Revision, sculpt.Shape);
            _takeNew = false;
            var shape = _applied?.Shape ?? string.Empty;
            var clothes = _store.Settings.ClothesFollow;

            Task.Run(() =>
            {
                try
                {
                    var paths = WriteModels(sources, SculptField.Unpack(shape), clothes, out var problems);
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

    /// <summary>The character or Penumbra is not ready yet, so ask again in a moment. Not forever.</summary>
    private void TryLater(string problem)
    {
        var again = _tries < MaxTries && AnythingShown && !_disposed;
        _tries = again ? _tries + 1 : 0;
        if (again)
            _refreshAt = Environment.TickCount64 + 2000;
        Finish(again ? "Waiting for your character to be ready..." : problem);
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

    /// <summary>Writes the changed models into the folder of the plugin, in the background. Gives back the file for each game path.</summary>
    private Dictionary<string, string> WriteModels(Sources sources, List<SculptPoint> points, bool clothes, out List<string> problems)
    {
        problems = new List<string>();
        var paths = new Dictionary<string, string>();
        if (points.Count == 0)
            return paths;

        var fields = new Dictionary<SculptGroup, SculptField>();
        PbdFile? pbd = null;
        if (sources.Race != 0 && ReadFile(sources.Deformer, ModelMeshLoader.RacialDeformerPath) is { Length: > 0 } pbdBytes)
            pbd = new PbdFile(pbdBytes);

        var folder = FolderIn(sources.ModFolder);
        var body = sources.Body.Select(b => b.GamePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (resolved, gamePath) in sources.Body.Concat(sources.Worn.Where(w => !body.Contains(w.GamePath))))
        {
            var (group, isClothes) = body.Contains(gamePath) ? (SculptGroup.Body, false) : KindOf(gamePath);

            SculptField? field = null;
            // Hair always takes what was sculpted on it. It is moved like clothes, so all its layers go along with the head.
            if (group != SculptGroup.None && (clothes || !isClothes || (group & SculptGroup.Hair) != 0) && !fields.TryGetValue(group, out field))
                fields[group] = field = new SculptField(points, group);
            if (field is not { IsEmpty: false })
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

                if (ModelMeshLoader.Reshape(bytes, field, deformers, sources.BoneParents, isClothes) is not { } changed)
                    continue;

                // Named after what is in it: the game keeps files it knows by name, so a new shape needs a new name.
                var file = Path.Combine(folder, Convert.ToHexString(SHA256.HashData(changed).AsSpan(0, 12)) + ".mdl");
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

    /// <summary>The folder for the changed models. In the folder of Penumbra if that is possible, so sync plugins can find the files.</summary>
    private string FolderIn(string mods)
    {
        try
        {
            if (mods.Length > 0 && Directory.Exists(mods))
            {
                var folder = Path.Combine(mods, LiveFolder);
                Directory.CreateDirectory(folder);
                Introduce(Path.Combine(mods, OwnFolderName));
                return folder;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning($"The folder of Penumbra can not be used for the sculpt, so other players will not see it: {ex.Message}");
        }

        return _ownFolder;
    }

    /// <summary>Penumbra calls every folder without a meta.json a broken mod, so this one gets a name and says what it is.</summary>
    private void Introduce(string folder)
    {
        var file = Path.Combine(folder, "meta.json");
        if (File.Exists(file))
            return;

        try
        {
            File.WriteAllText(file, new Newtonsoft.Json.Linq.JObject
            {
                ["FileVersion"] = 3,
                ["Name"] = "Neuro Bone Editor (sculpt you wear now)",
                ["Author"] = "Neuro Bone Editor",
                ["Description"] = "Not a mod to turn on. Neuro Bone Editor keeps the sculpt you wear here, so sync plugins can show it to others. It goes away by itself.",
                ["Version"] = "1.0",
                ["Website"] = string.Empty,
                ["ModTags"] = new Newtonsoft.Json.Linq.JArray(),
            }.ToString());
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not describe the sculpt folder: {ex.Message}");
        }
    }

    /// <summary>Takes our folder out of the folder of Penumbra when no sculpt needs it. Files a sync plugin can still be reading stay for now.</summary>
    private void TidyLiveFolder()
    {
        try
        {
            var mods = new GetModDirectory(_pi).Invoke();
            if (mods.Length == 0)
                return;

            var folder = Path.Combine(mods, OwnFolderName);
            var live = Path.Combine(mods, LiveFolder);
            if (!Directory.Exists(folder))
                return;

            CleanFolder(live, TimeSpan.FromMinutes(10));
            if (Directory.Exists(live) && !Directory.EnumerateFileSystemEntries(live).Any())
                Directory.Delete(live);

            // Only when nothing but our own description is left in it.
            if (!Directory.Exists(live) && Directory.EnumerateFileSystemEntries(folder).All(f => Path.GetFileName(f) is "meta.json" or "default_mod.json"))
                Directory.Delete(folder, true);
            else
                Introduce(folder);
        }
        catch (Exception ex)
        {
            _logger.Debug($"Could not tidy the sculpt folder: {ex.Message}");
        }
    }

    private const SculptGroup Head = SculptGroup.Face | SculptGroup.Ear;

    /// <summary>Which part of a sculpt a model follows, and whether it is clothing that has to be fitted.</summary>
    private static (SculptGroup Group, bool Clothes) KindOf(string gamePath)
    {
        var lower = gamePath.ToLowerInvariant();
        // Hats, earrings and hair are not fitted, they only follow the sculpt of the head.
        var slot = Path.GetFileNameWithoutExtension(lower).Split('_')[^1];
        if (lower.StartsWith("chara/equipment/"))
            return slot is "top" or "glv" or "dwn" or "sho" ? (SculptGroup.Body, true) : slot == "met" ? (Head, true) : (SculptGroup.None, false);

        if (lower.StartsWith("chara/accessory/"))
            return slot == "ear" ? (Head, true) : (SculptGroup.None, false);

        if (!lower.StartsWith("chara/human/"))
            return (SculptGroup.None, false);

        // Hair takes what was sculpted on it, and elsewhere it follows the head.
        return lower.Contains("/obj/hair/") ? (Head | SculptGroup.Hair, true)
            : lower.Contains("/obj/body/") ? (SculptGroup.Body, false)
            : lower.Contains("/obj/face/") ? (SculptGroup.Face, false)
            : lower.Contains("/obj/zear/") ? (SculptGroup.Ear, false)
            : lower.Contains("/obj/tail/") ? (SculptGroup.Tail, false)
            : (SculptGroup.None, false);
    }

    /// <summary>Asks Penumbra to use the written files, on the main thread. Does nothing if something newer was started in the meantime.</summary>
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
                    CleanFolder(Path.Combine(sources.ModFolder, LiveFolder), TimeSpan.FromMinutes(10));
                }

                if (_active || wasActive)
                    Redraw();
            }

            _look = Look();
            Finish(paths.Count == 0 ? "Nothing on your character is changed by this." + note : $"It is on your character ({paths.Count} models)." + note);
        }
        catch (Exception ex)
        {
            _logger.Error($"Putting the sculpt on failed: {ex}");
            Finish("Could not put the sculpt on. Is Penumbra loaded?");
        }
    }

    /// <summary>Asks Penumbra to stop using the files, so the character looks like before.</summary>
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

        // Not while new files are being written into it.
        if (redraw && !_working)
            TidyLiveFolder();
    }

    /// <summary>Lets the game load the character of the player again, which is when it takes other files.</summary>
    private void Redraw()
    {
        // The plugin can be closed on another thread, where the game may not be touched.
        if (!_framework.IsInFrameworkUpdateThread)
        {
            _framework.RunOnFrameworkThread(Redraw);
            return;
        }

        if (_objects.LocalPlayer is { } player)
            new RedrawObject(_pi).Invoke(player.ObjectIndex);
    }

    private string CharacterName()
        => _objects.LocalPlayer is { } player ? $"{player.Name.TextValue}@{player.HomeWorld.RowId}" : string.Empty;

    private void OnPenumbraStarted()
    {
        _active = false;
        _paths = new Dictionary<string, string>();
        if (AnythingShown && _startChecked)
            _refreshAt = Environment.TickCount64 + 2000;
    }

    private void OnSettingChanged(ModSettingChange change, Guid collection, string mod, bool inherited)
    {
        // Other plugins add temporary mods to everyone around, and the sculpt is one itself.
        if (change == ModSettingChange.TemporaryMod)
            return;

        _settings++;
        if (IsWanted)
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
                if (RemoveLeftovers(Guid.Empty))
                    Redraw();
                if (AnythingShown)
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

            var wanted = IsWanted;
            if (wanted && CharacterName() != _character)
            {
                Hide();
                Status = "Taken off, as you switched to another character.";
                return;
            }

            if (wanted && !_working && Look() is var look && look != 0 && look != _look)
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

    private int _settings;

    /// <summary>
    /// Main thread only: a number that changes when the character may have other models than before, for the views. 0 while it can not be seen.
    /// The sculpt itself does not count, as the views show the models without it.
    /// </summary>
    public int ModelsKey()
    {
        if (_objects.LocalPlayer is not { } player || BoneSkeletonReader.ModelsKey(player.Address, false, "/sculpt_live/") is not (not 0 and var models))
            return 0;

        var key = HashCode.Combine(models, _settings, new GetCollectionForObject(_pi).Invoke(player.ObjectIndex).EffectiveCollection.Id);
        return key == 0 ? 1 : key;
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

    /// <summary>Deletes copies that are not on the character any more. They are made again when needed.</summary>
    /// <param name="age">Only those older than this: the game or a sync plugin can still be reading a new one.</param>
    private void CleanFolder(string folder, TimeSpan age)
    {
        if (!Directory.Exists(folder))
            return;

        var used = _paths.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(folder, "*.mdl*").Where(f => !used.Contains(f)))
        {
            try
            {
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) >= age)
                    File.Delete(file);
            }
            catch (Exception ex)
            {
                _logger.Debug($"Could not delete an old sculpted model: {ex.Message}");
            }
        }
    }
}
