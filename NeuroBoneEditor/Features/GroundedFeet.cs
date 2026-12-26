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

    /// <summary>Three seconds of a pose or dance for the first height, and then again and again five seconds to check it.</summary>
    private const int DanceSamples = 30;
    private const int CheckSamples = 50;

    /// <summary>Once the height of a pose is known, only a difference like this changes it. So nobody bobs up and down in a dance.</summary>
    private const float PoseChange = 0.02f;

    /// <summary>On bumpy ground the game bends the legs, so there a pose this close to standing just keeps the height of standing.</summary>
    private const float Bumps = 0.015f;

    /// <summary>A bigger difference in the legs than this is another body shape. Dances of mods stretch the legs a little as well.</summary>
    private const float OtherShape = 0.015f;

    /// <summary>In meters. A bigger spread than this is a character that moves.</summary>
    private const float Steady = 0.004f;
    private const float Change = 0.0015f;

    /// <summary>Lower or higher than this is a pose that floats or kneels, not a pair of shoes. Bare feet on a body with short legs can need quite a bit down.</summary>
    private const float MostDown = -0.15f;
    private const float MostUp = 0.50f;

    /// <summary>Hips this much higher than when standing, or this far aside (both as a part of the hip height), are held by somebody else.</summary>
    private const float LiftedUp = 1.15f;
    private const float LiftedAside = 0.5f;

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
    private (Dictionary<string, Matrix4x4> Skins, float Size, ushort Race, float Legs)? _standing;

    /// <summary>The legs that the height is right for. 0 if it has to be measured again.</summary>
    private float _legs;
    private bool _moved;

    /// <summary>The height per animation, as many poses hold the feet above the ground. The key is the number the game has for the animation.</summary>
    private readonly Dictionary<ushort, float> _poses = new();
    private ushort _pose;
    private ushort _standingPose;
    private int _checks;
    private readonly List<(float Height, float Legs)> _dance = new();
    private float? _offset;
    private float? _set;
    private long _next;
    private long _nextOwn;
    private Vector3 _place;
    private (CharacterModes, byte) _mode;
    private bool _failed;

    /// <summary>Carried by somebody, with a plugin such as Slappy &amp; Grabby. Nothing is measured then.</summary>
    private bool _lifted;
    private long _nextLiftedLog;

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
            (_soles, _offset, _standing, _legs, Status) = (null, null, null, 0f, string.Empty);
            _poses.Clear();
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
        if (IsLifted(player.Address, now))
        {
            _heights.Clear();
            _dance.Clear();
            Status = "Paused: someone carries you.";
            return;
        }

        Measure(player.Address, player.Position);
        MeasureDance(player.Address);
        if (PoseHeight(player.Address) is not { } offset)
        {
            Status = "Measuring your feet. Stay in one place for about three seconds.";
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

    /// <summary>
    /// Whether somebody carries the character. The carrying plugin holds the hips at a place in the world, so lowering the character
    /// makes the feet seem higher, and measuring that would lower it again and again.
    /// </summary>
    private bool IsLifted(nint address, long now)
    {
        // Jumping, flying and swimming have rules of their own, and move the whole character and not the hips.
        if (_loading || !BoneSkeletonReader.Read(address, _nodes)
         || _nodes.FirstOrDefault(n => n.Name == "j_kosi") is not { Name: not null } hips || hips.Rest.Translation.Y < 0.1f)
            return _lifted = false;

        var tall = hips.Rest.Translation.Y;
        var aside = new Vector2(hips.Position.X, hips.Position.Z).Length();
        var lifted = hips.Position.Y > LiftedUp * tall || aside > LiftedAside * tall;
        if (lifted != _lifted || lifted && now >= _nextLiftedLog)
        {
            // Legs that got longer mean that the feet stayed behind while the body was lifted.
            _nextLiftedLog = now + 2000;
            var foot = _nodes.FirstOrDefault(n => n.Name == "j_asi_d_l");
            _logger.Information($"Lifted: {lifted}, hips {hips.Position.Y:0.00} m up and {aside:0.00} m aside (standing {tall:0.00}), "
                + $"left foot {foot.Position.Y:0.00} m up, legs {LegsOf(_nodes):0.00} m (standing {_legs:0.00}).");
        }

        return _lifted = lifted;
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
        _legs = 0f;
        _dance.Clear();
        _checks = 0;
        if (_standing is not { } stood || stood.Race != BoneSkeletonReader.RaceCode(address) || soles.Lowest(stood.Skins) is not { } lowest
         || -lowest * stood.Size is var height && height is < MostDown or > MostUp)
        {
            _poses.Clear();
            return;
        }

        // The other shoes are just as much higher or lower in every pose, until that is measured again.
        if (_offset is { } before)
        {
            foreach (var pose in _poses.Keys.ToList())
                _poses[pose] += height - before;
        }

        _legs = stood.Legs;
        if (_offset is { } old && MathF.Abs(old - height) < Change)
            return;

        _logger.Information($"Feet on the ground: {height * 100f:0.00} cm for the new shoes, worked out from the last time standing.");
        _offset = height;
    }

    /// <summary>Works out the height from how the character stands now. Only while standing still: in any other case the last height stays.</summary>
    private unsafe void Measure(nint address, Vector3 place)
    {
        var moved = _moved = Vector3.DistanceSquared(place, _place) > 1e-6f;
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
        _legs = LegsOf(_nodes);
        _standingPose = PoseOf(address);
        _standing = (skins, CharacterSize.Of(address), BoneSkeletonReader.RaceCode(address), _legs);
        if (_offset is { } old && MathF.Abs(old - height) < Change)
            return;

        _logger.Information($"Feet on the ground: {height * 100f:0.00} cm, was {(_offset is { } was ? $"{was * 100f:0.00} cm" : "not known")}.");
        _offset = height;
    }

    /// <summary>The animation that is played now, by the number the game has for it.</summary>
    private static unsafe ushort PoseOf(nint address)
        => ((Character*)address)->Timeline.TimelineSequencer.TimelineIds[0];

    /// <summary>
    /// A pose or dance: 1 to 3 are sitting and sleeping. Some plugins play a dance without the game knowing it, so standing with
    /// another animation than the one that was measured counts too.
    /// </summary>
    private unsafe bool IsPose(nint address)
    {
        var character = (Character*)address;
        return character->Mode == CharacterModes.EmoteLoop && character->ModeParam > 3
         || character->Mode == CharacterModes.Normal && !_moved && PoseOf(address) != _standingPose;
    }

    /// <summary>The height to use now: that of the pose if it is known, or else that of standing.</summary>
    private float? PoseHeight(nint address)
        => IsPose(address) && _poses.TryGetValue(PoseOf(address), out var height) ? height : _offset;

    /// <summary>
    /// Measures a pose or dance on its own, as the animation itself can hold the feet above the ground. It watches for three seconds and takes the
    /// height where the feet touch the ground. After that it only checks whether it still fits, for when the body shape or the mod changes.
    /// </summary>
    private void MeasureDance(nint address)
    {
        var pose = PoseOf(address);
        if (pose != _pose)
        {
            _pose = pose;
            _dance.Clear();
            _checks = 0;
        }

        if (!IsPose(address) || _moved || _loading || _soles is not { } soles || _condition[ConditionFlag.Jumping] || _condition[ConditionFlag.Mounted]
         || _condition[ConditionFlag.InFlight] || _condition[ConditionFlag.Swimming] || _condition[ConditionFlag.Diving]
         || !BoneSkeletonReader.Read(address, _nodes))
        {
            _dance.Clear();
            return;
        }

        var skins = new Dictionary<string, Matrix4x4>();
        foreach (var node in _nodes.Where(n => n.HasSkin))
            skins.TryAdd(node.Name, node.Skin);

        // Down on the floor for a moment: that part of the dance does not count.
        var hips = _nodes.FirstOrDefault(n => n.Name == "j_kosi");
        if (hips.Name == null || hips.Position.Y < 0.6f * hips.Rest.Translation.Y || soles.Lowest(skins) is not { } lowest)
            return;

        _dance.Add((-lowest * CharacterSize.Of(address), LegsOf(_nodes)));
        if (_dance.Count < (_checks == 0 ? DanceSamples : CheckSamples))
            return;

        var height = Touching(_dance.Select(d => d.Height));
        var legs = _dance.Select(d => d.Legs).Order().ElementAt(_dance.Count / 2);
        _dance.Clear();
        // The first two times it may still get better, and with another body shape it starts again.
        var sameBody = _legs > 0f && MathF.Abs(legs / _legs - 1f) < OtherShape;
        var least = _checks < 2 || !sameBody ? 2f * Change : PoseChange;
        (_checks, _legs) = (_checks + 1, legs);
        // Lifted up by someone, or floating on purpose.
        if (height is < MostDown or > MostUp || _poses.TryGetValue(pose, out var known) && MathF.Abs(known - height) < least)
            return;

        if (!_poses.ContainsKey(pose) && _offset is { } standing && MathF.Abs(standing - height) < Bumps && !IsFlat(_place))
            return;

        _logger.Information($"Feet on the ground: {height * 100f:0.00} cm in pose {pose}.");
        _poses[pose] = height;
    }

    /// <summary>The height for the moments that a foot is on the ground. Jumps give a lower one, and a toe that dips for a moment a higher one.</summary>
    private static float Touching(IEnumerable<float> heights)
    {
        var sorted = heights.Order().ToList();
        return sorted[sorted.Count * 3 / 4];
    }

    /// <summary>How long the legs are and how big the feet, the same in every pose. So it only changes with the body shape.</summary>
    private static float LegsOf(IReadOnlyList<BoneNode> nodes)
    {
        var total = 0f;
        foreach (var side in (ReadOnlySpan<string>)["_l", "_r"])
        {
            Vector3? last = null;
            foreach (var name in (ReadOnlySpan<string>)["j_asi_a", "j_asi_b", "j_asi_c", "j_asi_d"])
            {
                var node = nodes.FirstOrDefault(n => n.Name == name + side);
                if (node.Name == null)
                    continue;

                if (last is { } from)
                    total += Vector3.Distance(from, node.Position);
                last = node.Position;
                if (name == "j_asi_d" && node.HasSkin)
                    total += 0.2f * new Vector3(node.Skin.M21, node.Skin.M22, node.Skin.M23).Length();
            }
        }

        return total;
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

        var shown = BoneSkeletonReader.ShownParts(address);
        var race = BoneSkeletonReader.RaceCode(address);
        var deformer = new global::Penumbra.Api.IpcSubscribers.ResolveGameObjectPath(_pi).Invoke(ModelMeshLoader.RacialDeformerPath, index);
        (_loading, _measured) = (true, false);
        Task.Run(() =>
        {
            try
            {
                var (parts, status) = ModelMeshLoader.Load(worn, [], Read, deformer, race, parents, shown: shown);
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
