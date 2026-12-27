using NeuroBoneEditor.Api.Data;
using NeuroBoneEditor.Core.Extensions;

namespace NeuroBoneEditor.Features;

/// <summary>
/// How the ankles and toes of the own character are turned to stand on the ground, written as bone rotations of a profile. Sync plugins ask for the
/// profile and show it to other players. Without this they only get the height (from Simple Heels), and see the shoes go through the floor.
/// It is only added to the copy that is handed out, never to the templates, so the own screen does not turn them twice.
/// </summary>
public readonly record struct SharedAnkles(Quaternion LeftAnkle, Quaternion LeftToes, Quaternion RightAnkle, Quaternion RightToes)
{
    public static readonly SharedAnkles None = new(Quaternion.Identity, Quaternion.Identity, Quaternion.Identity, Quaternion.Identity);

    /// <summary>In degrees. Smaller differences are breathing, not worth telling others about.</summary>
    private const float Same = 1.5f;

    public bool IsLike(SharedAnkles other)
        => Angle(LeftAnkle, other.LeftAnkle) < Same && Angle(LeftToes, other.LeftToes) < Same
        && Angle(RightAnkle, other.RightAnkle) < Same && Angle(RightToes, other.RightToes) < Same;

    private static float Angle(Quaternion a, Quaternion b)
        => 2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(a, b)), 0f, 1f)) * 180f / MathF.PI;

    /// <summary>Puts the turns into a profile that is about to be handed out. Rotations it already has on these bones stay, with the turn on top.</summary>
    public void AddTo(IPCCharacterProfile profile)
    {
        Add(profile, "j_asi_d_l", LeftAnkle);
        Add(profile, "j_asi_e_l", LeftToes);
        Add(profile, "j_asi_d_r", RightAnkle);
        Add(profile, "j_asi_e_r", RightToes);
    }

    private static void Add(IPCCharacterProfile profile, string bone, Quaternion turn)
    {
        if (Angle(turn, Quaternion.Identity) < 0.5f)
            return;

        if (!profile.Bones.TryGetValue(bone, out var transform))
            profile.Bones[bone] = transform = new IPCBoneTransform { Scaling = Vector3.One, ChildScaling = Vector3.One };

        transform.Rotation = Degrees(Quaternion.Normalize(transform.Rotation.ToQuaternion() * turn));
        // What hangs on the bone, such as toes and nails, has to come along.
        transform.PropagateRotation = true;
    }

    /// <summary>The other way round from <c>ToQuaternion</c>: the three angles a profile holds for this rotation (yaw, pitch, roll).</summary>
    public static Vector3 Degrees(Quaternion turn)
    {
        var m = Matrix4x4.CreateFromQuaternion(turn);
        return new Vector3(MathF.Atan2(m.M31, m.M33), MathF.Asin(Math.Clamp(-m.M32, -1f, 1f)), MathF.Atan2(m.M12, m.M22)) * (180f / MathF.PI);
    }
}
