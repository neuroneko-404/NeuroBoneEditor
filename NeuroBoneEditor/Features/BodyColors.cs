using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Newtonsoft.Json.Linq;

namespace NeuroBoneEditor.Features;

/// <summary>
/// The real colors and textures of your own character as it is now, for the 3D view of the bone editor, the templates and the profiles.
/// NeuroLink has <see cref="LookModels"/> for the same, as that shows things you do not wear.
/// </summary>
public sealed partial class BodyColors(IDalamudPluginInterface pi, IDataManager data, IFramework framework, Logger logger) : IDisposable
{
    // Another dye does not load the models again, so look now and then.
    private const int LookEvery = 2000;
    private const int GoneAfter = 20000;

    /// <summary>In which order the game has the slots. Advanced dyes are saved by these numbers.</summary>
    private static readonly string[] SlotOrder = ["met", "top", "glv", "dwn", "sho", "ear", "nek", "wrs", "rir", "ril"];

    private List<ViewerModelPart>? _of;
    private volatile bool _busy;
    private string _key = string.Empty;
    private long _nextLook;
    private long _usedAt;
    private Timer? _cleaner;

    /// <summary>Everything that has to be asked on the thread of the game.</summary>
    /// <param name="Files">What is really used for every game path of the character.</param>
    /// <param name="State">How Glamourer has the character now, written like a design. Null without Glamourer.</param>
    private sealed record Question(Dictionary<string, string> Files, JObject? State, WornColors Worn, ushort Race, ushort Index, bool IsFull);

    /// <summary>Colors the models if that is asked for, and makes them grey again if not. Call it on every frame in which they are shown.</summary>
    /// <param name="parts">The models of the character. They get their colors a moment later.</param>
    public void Update(List<ViewerModelPart> parts, nint address, bool inColor, bool isFull)
    {
        var now = Environment.TickCount64;
        Interlocked.Exchange(ref _usedAt, now);
        if (_busy || parts.Count == 0 || address == 0)
            return;

        if (!inColor)
        {
            Clear();
            return;
        }

        if (_of == parts && now < _nextLook)
            return;

        _nextLook = now + LookEvery;
        try
        {
            var index = BoneSkeletonReader.ObjectIndex(address);
            var worn = BoneSkeletonReader.ColorsOf(address);
            var state = StateOf(index);
            var key = KeyOf(worn, state, isFull);
            if (_of == parts && key == _key)
                return;

            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (file, paths) in new global::Penumbra.Api.IpcSubscribers.GetGameObjectResourcePaths(pi).Invoke(index).FirstOrDefault() ?? [])
            foreach (var path in paths)
                files.TryAdd(path, file);

            var question = new Question(files, state, worn, BoneSkeletonReader.RaceCode(address), index, isFull);
            if (question.Race == 0 || files.Count == 0)
                return;

            _cleaner ??= new Timer(_ => Clean(), null, 10000, 10000);
            (_of, _key, _busy) = (parts, key, true);
            Task.Run(() => Paint(parts, question));
        }
        catch (Exception ex)
        {
            // It stays grey then.
            _nextLook = now + 5 * LookEvery;
            logger.Debug($"Asking for the colors of the character failed: {ex.Message}");
        }
    }

    /// <summary>What Glamourer has on the character, also its advanced dyes. Null without Glamourer: then only the normal colors and dyes are known.</summary>
    private JObject? StateOf(int index)
    {
        try
        {
            return new global::Glamourer.Api.IpcSubscribers.GetState(pi).Invoke(index).Item2;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Changes with every color of the character.</summary>
    private static string KeyOf(WornColors worn, JObject? state, bool isFull)
    {
        var text = new StringBuilder(isFull ? "full" : "").Append(Convert.ToHexString(worn.Customize)).AppendJoin(',', worn.Stains)
            .Append(state?["Customize"]).Append(state?["Parameters"]).Append(state?["Materials"]).Append(state?["Equipment"]);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>Mixes the colors. Runs in the background.</summary>
    private void Paint(List<ViewerModelPart> parts, Question question)
    {
        try
        {
            // Almost everything is known already. The rest is asked one by one, such as the skin below clothes that cover it.
            var others = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            byte[]? Read(string path)
            {
                var file = question.Files.GetValueOrDefault(path) ?? others.GetOrAdd(path, p => ResolveNow(p, question.Index));
                if (Path.IsPathRooted(file))
                    return Sculpt.SculptLive.AnyCase(file) is { } found ? File.ReadAllBytes(found) : null;
                return data.FileExists(file) ? data.GetFile(file)?.Data : null;
            }

            var colors = LookColors.Of([question.State], question.Worn, data.GetFile("chara/xls/charamake/human.cmp")?.Data);
            var isWet = (question.State?["Customize"] as JObject)?["Wetness"] is JObject wet && wet.Value<int?>("Value") is > 0;
            // Xaela have a skin of their own.
            var hasOtherBody = question.Race is 1301 or 1401 && question.Worn.Customize.ElementAtOrDefault(4) == 12;
            var materials = question.Files.Keys.Where(p => p.EndsWith(".mtrl", StringComparison.OrdinalIgnoreCase)).ToList();
            var models = parts.Select(part => ModelOf(part, question, materials)).ToList();
            // First with small textures, which shows colors in a moment. Then the sharp ones take their place.
            var first = new LookPainter(Read, question.Race, hasOtherBody, colors, isWet, question.IsFull, largest: LookPainter.FirstLook);
            first.PaintAll(models);
            var painter = new LookPainter(Read, question.Race, hasOtherBody, colors, isWet, question.IsFull, first.Made);
            painter.PaintAll(models);
            // Whatever stays grey is named in the log, as the picture alone does not say why.
            var grey = models.Where(m => m.Part.Materials.Count > 0 && (m.Part.Paints == null || Array.IndexOf(m.Part.Paints, null) >= 0))
                .Select(m => $"{m.Part.Label} ({m.Part.Group}, normals {m.Part.Normals.Length} of {m.Part.Positions.Length}, {string.Join(" ", m.Part.Materials.Values.Distinct())})").ToList();
            if (grey.Count > 0)
                logger.Information($"Colors of the character: {grey.Count} of {models.Count} models stay grey: {string.Join("; ", grey)}. Not found: {string.Join(", ", painter.Missing.Distinct())}");
            if (!painter.Missing.IsEmpty)
                logger.Debug($"Colors of the character: nothing found for {string.Join(", ", painter.Missing.Distinct())}");
        }
        catch (Exception ex)
        {
            logger.Error($"Coloring the character failed: {ex}");
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Which file the game would use for a path. Waits for the thread of the game.</summary>
    private string ResolveNow(string path, int index)
        => framework.RunOnFrameworkThread(() =>
        {
            try
            {
                return new global::Penumbra.Api.IpcSubscribers.ResolveGameObjectPath(pi).Invoke(path, index) is { Length: > 0 } file ? file : path;
            }
            catch (Exception)
            {
                return path;
            }
        }).GetAwaiter().GetResult();

    /// <summary>Where a model is worn, and where its materials are.</summary>
    private static LookPainter.Model ModelOf(ViewerModelPart part, Question question, List<string> materials)
    {
        var path = question.Files.Keys.FirstOrDefault(p => p.EndsWith("/" + part.Label, StringComparison.OrdinalIgnoreCase));
        // Bare skin below clothes is not in the game now, so its place comes from its name.
        if (path == null)
            path = ItemRegex().Match(part.Label) is { Success: true } item
                ? $"chara/{(item.Groups[1].Value == "a" ? "accessory" : "equipment")}/{item.Groups[1].Value}{item.Groups[2].Value}/model/{part.Label}"
                : part.Label;

        var slot = part.Group switch
        {
            "Hair"          => 10,
            "Face"          => 11,
            "Ear" or "Tail" => 12,
            _               => GlassesRegex().IsMatch(path) ? 16 : Array.FindIndex(SlotOrder, s => path.EndsWith($"_{s}.mdl", StringComparison.OrdinalIgnoreCase)),
        };
        return new LookPainter.Model(part, path, slot, 1, materials);
    }

    /// <summary>Textures take a lot of memory. So they go when nobody looks at them any more.</summary>
    private void Clean()
    {
        if (!_busy && Environment.TickCount64 - Interlocked.Read(ref _usedAt) > GoneAfter)
            Clear();
    }

    private void Clear()
    {
        if (_of is not { } parts)
            return;

        foreach (var part in parts)
            part.Paints = null;
        (_of, _key, _nextLook) = (null, string.Empty, 0);
    }

    public void Dispose()
        => _cleaner?.Dispose();

    [GeneratedRegex(@"^c\d{4}([ea])(\d{4})_", RegexOptions.IgnoreCase)]
    private static partial Regex ItemRegex();

    [GeneratedRegex(@"e5[5-9]\d\d_met\.mdl$", RegexOptions.IgnoreCase)]
    private static partial Regex GlassesRegex();
}
