using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using NeuroBoneEditor.Armatures.Services;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Game.Services.GPose.ExternalTools;

namespace NeuroBoneEditor.Features;

/// <summary>
/// The part for the ankles and toes. One height is right for a foot that stands flat, but poses tip feet or put one on its toes, and with a thick sole
/// those hang above the ground or go through it. So while standing still, the ankles turn until the shoes lie on the ground.
/// </summary>
public sealed partial class GroundedFeet
{
    /// <summary>In milliseconds. How long an ankle takes to turn, so it never jumps.</summary>
    private const float TurnTime = 300f;

    /// <summary>In degrees for each second. A foot that turns faster than this takes a step or dances, and is left alone.</summary>
    private const float CalmFoot = 25f;

    /// <summary>The first character of a group pose, which is a copy of the player.</summary>
    private const int GPosePlayer = 201;

    private readonly ArmatureManager _armatures;
    private readonly PosingModeDetectService _posing;

    /// <summary>Standing on a flat ground, and nothing else decides where the feet are.</summary>
    private volatile bool _onFloor;
    private bool _byHand;
    private bool _turnFailed;
    private long _turnAt;
    private Vector3 _turnPlace;

    /// <summary>For each foot how far it is turned, from 0 to 1, and how it stood in the frame before.</summary>
    private readonly Dictionary<char, float> _turned = new() { ['l'] = 0f, ['r'] = 0f };
    private readonly Dictionary<char, Vector3> _stood = new() { ['l'] = Vector3.UnitY, ['r'] = Vector3.UnitY };

    private readonly List<BoneNode> _read = new();
    private readonly List<AnkleTurn.SolePoint> _sole = new();
    private readonly Dictionary<string, Matrix4x4> _live = new();

    /// <summary>What does not change as long as the skeleton and the shoes stay the same: which bones hang on each foot and on its toes, and which ones the soles need.</summary>
    private sealed record Rig(nint Skeleton, SolePoints Soles, Dictionary<char, int[]> Feet, Dictionary<char, int[]> Toes, (int Bone, string Name, Matrix4x4 InverseRest)[] Bones);

    private Rig? _rig;

    /// <summary>Every frame, right before it is drawn.</summary>
    private void OnEdited()
    {
        if (!_configuration.EditorConfiguration.FeetOnGround || _turnFailed || _soles is not { } soles)
            return;

        try
        {
            var shown = _clientState.IsGPosing ? _objects[GPosePlayer] : _objects.LocalPlayer;
            if (shown != null)
                TurnAnkles(shown.Address, shown.Position, soles);
        }
        catch (Exception ex)
        {
            _turnFailed = true;
            _logger.Error($"Turning the ankles failed, so it is off until the plugin starts again: {ex}");
        }
    }

    /// <summary>Turns each ankle until its shoe lies on the ground.</summary>
    private unsafe void TurnAnkles(nint address, Vector3 place, SolePoints soles)
    {
        var now = Environment.TickCount64;
        var time = Math.Clamp(now - _turnAt, 1, 100);
        var wanted = _onFloor && !_lifted && _offset != null && Vector3.DistanceSquared(place, _turnPlace) < 1e-6f && !(_clientState.IsGPosing && _posing.IsInPosingMode);
        (_turnAt, _turnPlace) = (now, place);
        if (!wanted && _turned['l'] <= 0f && _turned['r'] <= 0f)
            return;

        var body = (CharacterBase*)((Character*)address)->GameObject.DrawObject;
        var havok = body == null || body->Skeleton == null || body->Skeleton->PartialSkeletonCount < 1 ? null : body->Skeleton->PartialSkeletons[0].GetHavokPose(Constants.TruePoseIndex);
        if (havok == null || havok->ModelInSync == 0 || havok->Skeleton == null || havok->ModelPose.Length < havok->Skeleton->Bones.Length)
            return;

        if (_rig is not { } rig || rig.Skeleton != (nint)havok->Skeleton || rig.Soles != soles)
        {
            if (!BoneSkeletonReader.Read(address, _read) || _read.Count < havok->Skeleton->Bones.Length)
                return;

            _rig = rig = RigOf((nint)havok->Skeleton, havok->Skeleton->Bones.Length, soles);
        }

        var pose = havok->ModelPose.Data;
        ReadLive();
        var size = CharacterSize.Of(address);
        // The height it is drawn at now, from whatever plugin that comes.
        var above = body->DrawObject.Object.Position.Y - ((Character*)address)->GameObject.Position.Y;
        if (size < 0.01f)
            return;

        // The feet of somebody who kneels, sits or lies down are not on their soles.
        wanted &= rig.Bones.FirstOrDefault(b => b.Name == Hips) is not { Name: not null } hips || !Matrix4x4.Invert(hips.InverseRest, out var rest) || pose[hips.Bone].Translation.Y > 0.6f * rest.Translation.Y;
        foreach (var (side, bones) in rig.Feet)
        {
            if (bones.Length == 0 || !_live.TryGetValue($"j_asi_d_{side}", out var foot))
                continue;

            var up = Vector3.Normalize(new Vector3(foot.M21, foot.M22, foot.M23));
            var speed = Vector3.Distance(up, _stood[side]) * 180f / MathF.PI / (time / 1000f);
            _stood[side] = up;
            var before = _turned[side];
            var part = _turned[side] = Math.Clamp(_turned[side] + (wanted && speed < CalmFoot ? time : -time) / TurnTime, 0f, 1f);
            if (part <= 0f)
                continue;

            soles.Places(_live, side, _sole);
            var ankle = At(bones[0]);
            var toes = rig.Toes[side];
            Vector3? ball = toes.Length > 0 ? At(toes[0]) : null;
            if (AnkleTurn.Find(ankle, ball, foot, _sole, (-above - SolePoints.Press) / size) is not { } whole)
                continue;

            var slow = part * part * (3f - 2f * part);
            if (ball is { } joint && MathF.Abs(whole.Toes.W) < 0.9999999f)
                Turn(toes, joint, Quaternion.Slerp(Quaternion.Identity, whole.Toes, slow));
            Turn(bones, ankle, Quaternion.Slerp(Quaternion.Identity, whole.Ankle, slow));
            if (before >= 1f || part < 1f)
                continue;

            // Once for each time a foot is put down, to look up what happened when somebody says that it is not right.
            var was = _sole.Min(p => p.Place.Y);
            ReadLive();
            soles.Places(_live, side, _sole);
            _logger.Information($"Feet on the ground: {(side == 'l' ? "left" : "right")} ankle turned {Degrees(whole.Ankle):0.0} and toes {Degrees(whole.Toes):0.0} degrees, "
                + $"lowest point {(was * size + above) * 100f:0.0} > {(_sole.Min(p => p.Place.Y) * size + above) * 100f:0.0} cm from the ground.");
        }

        static float Degrees(Quaternion turn)
            => 2f * MathF.Acos(Math.Clamp(MathF.Abs(turn.W), 0f, 1f)) * 180f / MathF.PI;

        Vector3 At(int bone)
            => new(pose[bone].Translation.X, pose[bone].Translation.Y, pose[bone].Translation.Z);

        // Turns all these bones together around one place.
        void Turn(int[] bones, Vector3 around, Quaternion turn)
        {
            foreach (var i in bones)
            {
                ref var t = ref pose[i];
                var to = around + Vector3.Transform(At(i) - around, turn);
                var r = Quaternion.Normalize(turn * new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W));
                (t.Translation.X, t.Translation.Y, t.Translation.Z) = (to.X, to.Y, to.Z);
                (t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W) = (r.X, r.Y, r.Z, r.W);
            }
        }

        // How the bones of the soles moved from how the models were made.
        void ReadLive()
        {
            _live.Clear();
            foreach (var (bone, name, inverse) in rig.Bones)
            {
                ref var t = ref pose[bone];
                _live[name] = inverse * Matrix4x4.CreateScale(t.Scale.X, t.Scale.Y, t.Scale.Z)
                    * Matrix4x4.CreateFromQuaternion(new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W))
                    * Matrix4x4.CreateTranslation(t.Translation.X, t.Translation.Y, t.Translation.Z);
            }
        }
    }

    private const string Hips = "j_kosi";

    /// <summary>Looks up once which bones hang on each foot and its toes, with the ankle or the ball of the foot first, and which ones the soles need.</summary>
    private Rig RigOf(nint skeleton, int count, SolePoints soles)
    {
        var (feet, toes) = ("lr".ToDictionary(side => side, side => AllOn($"j_asi_d_{side}")), "lr".ToDictionary(side => side, side => AllOn($"j_asi_e_{side}")));

        var bones = new List<(int, string, Matrix4x4)>();
        for (var i = 0; i < count; i++)
        {
            if ((_read[i].Name == Hips || soles.Bones.Contains(_read[i].Name)) && Matrix4x4.Invert(_read[i].Rest, out var inverse))
                bones.Add((i, _read[i].Name, inverse));
        }

        return new Rig(skeleton, soles, feet, toes, bones.ToArray());

        int[] AllOn(string name)
        {
            var first = _read.FindIndex(0, count, n => n.Name == name);
            return first < 0 ? [] : Enumerable.Range(0, count).Where(i => i != first && HangsOn(i, first)).Prepend(first).ToArray();
        }

        bool HangsOn(int bone, int on)
        {
            for (var steps = 0; bone >= 0 && steps < count; steps++, bone = _read[bone].Parent)
            {
                if (bone == on)
                    return true;
            }

            return false;
        }
    }
}
