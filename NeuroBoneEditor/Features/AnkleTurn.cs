namespace NeuroBoneEditor.Features;

/// <summary>
/// Works out how an ankle has to turn so the shoe lies on the ground. A foot that stands almost flat gets flat, and one that goes through
/// the ground with its toes turns up until it only touches it. In shoes that bend, the toes take their share, so both turn as little as possible.
/// </summary>
public static class AnkleTurn
{
    /// <summary>In degrees. A foot that tips less than the first is meant to stand flat, more than the second is meant to be on its toes or in the air. Between them it goes over slowly.</summary>
    private const float MeantFlat = 8f;
    private const float MeantTipped = 13f;

    /// <summary>In degrees. More than this would look like a broken ankle.</summary>
    private const float Most = 25f;

    /// <summary>In meters. An ankle this far off the ground does not reach it, or the character sits or lies in it.</summary>
    private const float DeepestToe = 0.12f;

    /// <summary>A point under the shoe, and how much of it follows the toes, from 0 to 1.</summary>
    public readonly record struct SolePoint(Vector3 Place, float Toes);

    /// <summary>How far to turn. The toes first, around their own bone, and then the whole foot with them around the ankle.</summary>
    public readonly record struct Turns(Quaternion Ankle, Quaternion Toes);

    /// <param name="ankle">Where the ankle is.</param>
    /// <param name="ball">Where the bone of the toes is, or null to leave the toes alone.</param>
    /// <param name="foot">How the bone of the ankle moved from how the models were made, which is standing flat.</param>
    /// <param name="sole">The points under the shoe, where they are now.</param>
    /// <param name="ground">How high the ground is.</param>
    /// <returns>Null if nothing has to turn.</returns>
    public static Turns? Find(Vector3 ankle, Vector3? ball, Matrix4x4 foot, IReadOnlyList<SolePoint> sole, float ground)
    {
        var up = Vector3.Normalize(new Vector3(foot.M21, foot.M22, foot.M23));
        var forward = new Vector3(foot.M31, 0f, foot.M33);
        if (sole.Count == 0 || !float.IsFinite(up.X + up.Y + up.Z) || !(forward.Length() > 0.01f))
            return null;

        var tipped = MathF.Acos(Math.Clamp(up.Y, -1f, 1f)) * 180f / MathF.PI;
        var flat = Math.Clamp((MeantTipped - tipped) / (MeantTipped - MeantFlat), 0f, 1f);
        var level = flat > 0f && tipped > 0.05f
            ? Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(up, Vector3.UnitY)), tipped * flat * MathF.PI / 180f)
            : Quaternion.Identity;
        var turn = new Turns(level, Quaternion.Identity);

        // The toes of a foot that is not flat: up until nothing is in the ground anymore, or as far as it helps.
        var under = ground - Lowest(turn);
        if (flat < 1f && under > 0.0005f && under < DeepestToe)
        {
            var axis = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
            // Toes in a stiff shoe would come out of it.
            var bends = ball != null && sole.OrderBy(p => p.Place.Y).Take(5).Average(p => p.Toes) > 0.5f;
            var (best, high) = (0f, ground - under);
            for (var degrees = 0.5f; degrees <= Most; degrees += 0.5f)
            {
                var low = Lowest(Raised(degrees));
                if (low <= high)
                    break;

                // The last half degree only as far as needed, so it does not go in steps while breathing.
                if (low >= ground)
                {
                    best = degrees - 0.5f + 0.5f * (ground - high) / (low - high);
                    break;
                }

                (best, high) = (degrees, low);
            }

            turn = Raised(best * (1f - flat));

            Turns Raised(float degrees)
            {
                var up = Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f);
                return new Turns(Quaternion.Normalize(up * level), bends ? up : Quaternion.Identity);
            }
        }

        return MathF.Abs(turn.Ankle.W) > 0.9999999f && MathF.Abs(turn.Toes.W) > 0.9999999f ? null : turn;

        float Lowest(Turns by)
        {
            var low = float.PositiveInfinity;
            foreach (var (place, part) in sole)
            {
                var at = place;
                if (part > 0f && ball is { } joint)
                    at += (joint + Vector3.Transform(place - joint, by.Toes) - place) * part;
                low = MathF.Min(low, Vector3.Transform(at - ankle, by.Ankle).Y);
            }

            return ankle.Y + low;
        }
    }
}
