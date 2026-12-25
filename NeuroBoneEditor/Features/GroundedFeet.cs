using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Features.Sculpt;
using Newtonsoft.Json.Linq;
using System.Globalization;
using System.Threading.Tasks;

namespace NeuroBoneEditor.Features;

/// <summary>
/// Keeps the soles of the player's own character on the ground, with any shoes, body and sculpt. It measures the lowest point of the feet
/// while the character stands still, and sets that as the temporary height of Simple Heels. That one goes before the heights typed in there,
/// and Simple Heels hands it to the plugins that show the character to friends.
/// </summary>
public sealed class GroundedFeet : IDisposable
{
    private const int LookEvery = 100;
    private const int Samples = 6;

    /// <summary>In meters. A bigger spread than this is a character that moves.</summary>
    private const float Steady = 0.004f;
    private const float Change = 0.0015f;

    /// <summary>Lower or higher than this is a pose that floats or kneels, not a pair of shoes. Bare feet on a body with short legs can need quite a bit down.</summary>
    private const float MostDown = -0.15f;
    private const float MostUp = 0.50f;

    private readonly PluginConfiguration _configuration;
    private readonly IDalamudPluginInterface _pi;
    private readonly IObjectTable _objects;
    private readonly ICondition _condition;
    private readonly IClientState _clientState;
    private readonly IDataManager _data;
    private readonly IFramework _framework;
    private readonly Logger _logger;

    private readonly ICommandManager _commands;
    private readonly ICallGateSubscriber<string> _heelsOwn;

    private readonly ModelWatch _watch = new();
    private readonly List<BoneNode> _nodes = new();
    private readonly List<float> _heights = new();
    private volatile SolePoints? _soles;
    private volatile bool _loading;
    private volatile bool _newSoles;
    private bool _measured;

    /// <summary>How the bones stood at the last measurement. New shoes are worked out with it while dancing or walking.</summary>
    private (Dictionary<string, Matrix4x4> Skins, float Size, ushort Race)? _standing;
    private float? _offset;
    private float? _set;
    private long _next;
    private long _nextOwn;
    private Vector3 _place;
    private (CharacterModes, byte) _mode;
    private bool _failed;

    /// <summary>What it does now, for in the settings.</summary>
    public string Status { get; private set; } = string.Empty;

    public GroundedFeet(PluginConfiguration configuration, IDalamudPluginInterface pi, IObjectTable objects, ICondition condition,
        IClientState clientState, ICommandManager commands, IDataManager data, IFramework framework, Logger logger)
    {
        (_configuration, _pi, _objects, _condition) = (configuration, pi, objects, condition);
        (_clientState, _commands, _data, _framework, _logger) = (clientState, commands, data, framework, logger);
        _heelsOwn = pi.GetIpcSubscriber<string>("SimpleHeels.GetLocalPlayer");
        _framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        _framework.RunOnFrameworkThread(Release);
    }

    /// <summary>Looks ten times a second, not every frame, to keep the game quick.</summary>
    private void OnUpdate(IFramework framework)
    {
        var now = Environment.TickCount64;
        if (now < _next)
            return;

        _next = now + LookEvery;
        try
        {
            Look(now);
            _failed = false;
        }
        catch (Exception ex)
        {
            _next = now + 5000;
            Status = "Could not reach Simple Heels or Penumbra. Are both on?";
            if (!_failed)
                _logger.Error($"Keeping the feet on the ground failed: {ex}");
            _failed = true;
        }
    }

    /// <summary>Loads the shoes again if they changed, and measures how far they are from the ground.</summary>
    private void Look(long now)
    {
        if (!_configuration.EditorConfiguration.FeetOnGround)
        {
            Release();
            (_soles, _offset, _standing, Status) = (null, null, null, string.Empty);
            _watch.Reset();
            return;
        }

        // A picture that stands still, or no character at all.
        if (_clientState.IsGPosing || _condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51]
         || _objects.LocalPlayer is not { } player)
            return;

        if (!_heelsOwn.HasFunction)
        {
            (Status, _set) = ("Simple Heels is not on. This needs it.", null);
            return;
        }

        if (!_loading && _watch.ShouldLoad(() => BoneSkeletonReader.ModelsKey(player.Address)))
        {
            _watch.Started();
            if (!Load(player.Address))
                _watch.Failed();
        }

        Expect(player.Address);
        Measure(player.Address, player.Position);
        if (_offset is not { } offset)
        {
            Status = "Stand still for a moment, then your shoes are measured.";
            return;
        }

        // At once when an emote starts or ends, as the height of Simple Heels shows until then.
        var mode = ModeOf(player.Address);
        if (now < _nextOwn && mode == _mode)
            return;

        _mode = mode;

        _nextOwn = now + 300;
        var own = Own();
        // Placed by hand in Simple Heels for now, so that has the last word.
        if (own["TempOffset"] is JObject placed && !IsMine(placed))
        {
            Status = "Paused: you have a temporary offset on in Simple Heels.";
            return;
        }

        Status = offset >= 0f ? $"Your shoes lift you {offset * 100f:0.0} cm now." : $"You are {-offset * 100f:0.0} cm lower now.";
        // Simple Heels forgets it at every new emote and every loading screen.
        var height = MathF.Round(offset, 4);
        if (own["TempOffset"] is JObject && _set == height || !IsOnFeet(player.Address, own))
            return;

        if (_commands.ProcessCommand(string.Create(CultureInfo.InvariantCulture, $"/heels temp set height {height:0.0000} silent")))
            _set = height;
    }

    private static unsafe (CharacterModes, byte) ModeOf(nint address)
        => (((Character*)address)->Mode, ((Character*)address)->ModeParam);

    private JObject Own()
        => _heelsOwn.InvokeFunc() is { Length: > 0 } text ? JObject.Parse(text) : new JObject();

    /// <summary>Whether this is the height that was set from here, and nobody changed it since.</summary>
    private bool IsMine(JObject offset)
        => _set is { } height && MathF.Abs((offset.Value<float?>("Y") ?? 0f) - height) < 0.0002f
         && new[] { "X", "Z", "R", "Pitch", "Roll" }.All(k => MathF.Abs(offset.Value<float?>(k) ?? 0f) < 0.0002f);

    /// <summary>
    /// Standing, walking or dancing. Sitting and lying down are left to Simple Heels, and so are emotes that are moved aside or turned there.
    /// An emote that only has a height there gets the measured height, as that number was made for the shoes set in Simple Heels.
    /// </summary>
    private static unsafe bool IsOnFeet(nint address, JObject own)
    {
        var character = (Character*)address;
        if (character->Mode == CharacterModes.Normal)
            return true;

        // 1 to 3 are sitting on the ground, on a chair, and sleeping.
        int emote = character->ModeParam;
        return character->Mode == CharacterModes.EmoteLoop && emote > 3
         && (own["EmoteConfigs"] is not JArray places || !places.OfType<JObject>().Any(p => IsFor(p, emote) && HasPlace(p)));
    }

    /// <summary>Whether these settings of Simple Heels are for this emote, also as one of the linked ones.</summary>
    private static bool IsFor(JObject settings, int emote)
        => settings.Descendants().OfType<JProperty>().Any(p => p.Name is "e" or "EmoteModeId" && p.Value.Type == JTokenType.Integer && (int)p.Value == emote);

    /// <summary>Whether these settings of Simple Heels move the character aside or turn it, and not only up or down.</summary>
    private static bool HasPlace(JObject settings)
        => settings.Descendants().OfType<JProperty>().Any(p => p.Name is "X" or "Z" or "R" or "Rotation" or "Pitch" or "Roll"
         && p.Value.Type is JTokenType.Float or JTokenType.Integer && MathF.Abs((float)p.Value) > 0.0002f);

    /// <summary>Simple Heels uses its own height again.</summary>
    private void Release()
    {
        if (_set == null)
            return;

        // With nobody there, Simple Heels has nothing to let go of.
        if (_objects.LocalPlayer != null && _heelsOwn.HasFunction && Own()["TempOffset"] is JObject placed && IsMine(placed))
            _commands.ProcessCommand("/heels temp reset");
        _set = null;
    }

    /// <summary>Works out the height of new shoes, or of bare feet, from how the character stood before. So it is right at once, also in the middle of a dance.</summary>
    private void Expect(nint address)
    {
        if (!_newSoles || _loading || _soles is not { } soles)
            return;

        _newSoles = false;
        if (_standing is not { } stood || stood.Race != BoneSkeletonReader.RaceCode(address) || soles.Lowest(stood.Skins) is not { } lowest)
            return;

        var height = -lowest * stood.Size;
        if (height is < MostDown or > MostUp || _offset is { } old && MathF.Abs(old - height) < Change)
            return;

        _logger.Information($"Feet on the ground: {height * 100f:0.00} cm for the new shoes, worked out from the last time standing.");
        _offset = height;
    }

    /// <summary>Works out the height from how the character stands now. Only while standing still: in any other case the last height stays.</summary>
    private unsafe void Measure(nint address, Vector3 place)
    {
        var moved = Vector3.DistanceSquared(place, _place) > 1e-6f;
        _place = place;
        // Between other things on, walking, sitting, dancing, riding or swimming: the last height stays.
        if (_loading || _soles is not { } soles || moved || ((Character*)address)->Mode != CharacterModes.Normal
         || _condition[ConditionFlag.Jumping] || _condition[ConditionFlag.Mounted] || _condition[ConditionFlag.InFlight]
         || _condition[ConditionFlag.Swimming] || _condition[ConditionFlag.Diving]
            // On stairs and slopes the game bends the legs. New shoes are measured there as well, as that is better than nothing.
         || _measured && !IsFlat(place)
         || !BoneSkeletonReader.Read(address, _nodes))
        {
            _heights.Clear();
            return;
        }

        var skins = new Dictionary<string, Matrix4x4>();
        foreach (var node in _nodes)
        {
            if (node.HasSkin)
                skins.TryAdd(node.Name, node.Skin);
        }

        // Many poses of mods sit or lie down without the game knowing it.
        var hips = _nodes.FirstOrDefault(n => n.Name == "j_kosi");
        if (hips.Name == null || hips.Position.Y < 0.6f * hips.Rest.Translation.Y || soles.Lowest(skins) is not { } lowest)
        {
            _heights.Clear();
            return;
        }

        _heights.Add(-lowest * CharacterSize.Of(address));
        if (_heights.Count < Samples)
            return;

        var sorted = _heights.Order().ToList();
        _heights.RemoveAt(0);
        var height = sorted[sorted.Count / 2];
        if (sorted[^1] - sorted[0] > Steady || height is < MostDown or > MostUp)
            return;

        _measured = true;
        _standing = (skins, CharacterSize.Of(address), BoneSkeletonReader.RaceCode(address));
        if (_offset is { } old && MathF.Abs(old - height) < Change)
            return;

        _logger.Information($"Feet on the ground: {height * 100f:0.00} cm, was {(_offset is { } was ? $"{was * 100f:0.00} cm" : "not known")}.");
        _offset = height;
    }

    /// <summary>Whether the ground is level around the feet.</summary>
    private static bool IsFlat(Vector3 place)
    {
        foreach (var side in (ReadOnlySpan<Vector3>)[Vector3.Zero, new(0.2f, 0, 0), new(-0.2f, 0, 0), new(0, 0, 0.2f), new(0, 0, -0.2f)])
        {
            if (!BGCollisionModule.RaycastMaterialFilter(place + side + Vector3.UnitY * 0.5f, -Vector3.UnitY, out var hit, 1f)
             || MathF.Abs(hit.Point.Y - place.Y) > 0.01f)
                return false;
        }

        return true;
    }

    /// <summary>Reads the clothes the character wears, as those are what it stands on.</summary>
    /// <returns>False if the character is not complete yet.</returns>
    private bool Load(nint address)
    {
        var index = BoneSkeletonReader.ObjectIndex(address);
        var found = new global::Penumbra.Api.IpcSubscribers.GetGameObjectResourcePaths(_pi).Invoke(index).FirstOrDefault();
        var worn = (found ?? []).Select(f => (Resolved: f.Key, GamePath: f.Value.FirstOrDefault(p => p.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)) ?? string.Empty))
            .Where(f => f.GamePath.StartsWith("chara/equipment/", StringComparison.OrdinalIgnoreCase)).ToList();
        if (worn.Count == 0 || !BoneSkeletonReader.Read(address, _nodes))
            return false;

        var parents = new Dictionary<string, string>();
        foreach (var node in _nodes.Where(n => n.Parent >= 0))
            parents.TryAdd(node.Name, _nodes[node.Parent].Name);

        ModelMeshLoader.Shown = BoneSkeletonReader.ShownParts(address);
        var race = BoneSkeletonReader.RaceCode(address);
        var deformer = new global::Penumbra.Api.IpcSubscribers.ResolveGameObjectPath(_pi).Invoke(ModelMeshLoader.RacialDeformerPath, index);
        (_loading, _measured) = (true, false);
        Task.Run(() =>
        {
            try
            {
                var (parts, status) = ModelMeshLoader.Load(worn, [], Read, deformer, race, parents);
                _soles = new SolePoints(parts);
                _newSoles = true;
                _logger.Debug($"Feet on the ground, new clothes: {status}");
            }
            catch (Exception ex)
            {
                _logger.Error($"The shoes could not be read: {ex}");
            }
            finally
            {
                _loading = false;
            }
        });
        return true;

        byte[]? Read(string resolved, string gamePath)
            => Path.IsPathRooted(resolved)
                ? SculptLive.AnyCase(resolved) is { } file ? File.ReadAllBytes(file) : null
                : _data.GetFile(_data.FileExists(resolved) ? resolved : gamePath)?.Data;
    }
}
