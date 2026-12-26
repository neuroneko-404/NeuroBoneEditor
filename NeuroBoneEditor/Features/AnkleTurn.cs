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

    /// <summary>In degrees and meters. A foot may tip more when it lands on the ground quite well once it is flat: this close to it surely, and not at all beyond the last.</summary>
    private const float MaybeFlat = 18f;
    private const float MaybeTipped = 23f;
    private const float Close = 0.006f;
    private const float NotClose = 0.011f;

    /// <summary>In meters. A shoe that hangs less than the first above the ground is left as it is. More than the last is lifted on purpose. In between it goes over slowly.</summary>
    private const float SmallGap = 0.002f;
    private const float ClearGap = 0.006f;
    private const float MostGap = 0.036f;
    private const float Lifted = 0.05f;

    /// <summary>In meters. A shoe this far off the ground shows a gap, and over how much a change goes slowly.</summary>
    private const float SeenGap = 0.0025f;
    private const float Slowly = 0.002f;

    /// <summary>In meters. A degree more has to bring the shoe at least this much nearer to the ground.</summary>
    private const float CostOfDegree = 0.0005f;

    /// <summary>In degrees. More than this looks like a dancer.</summary>
    private const float MostDown = 20f;

    /// <summary>In degrees. No shoe has a heel that is more than this too long for its front.</summary>
    private const float MostSettle = 9f;

    /// <summary>In degrees. More than this would look like a broken ankle.</summary>
    private const float Most = 25f;

    /// <summary>In meters. An ankle this far off the ground does not reach it, or the character sits or lies in it.</summary>
    private const float DeepestToe = 0.12f;

    /// <summary>Which end of a shoe a point belongs to. Whole is for shoes that are made to stand on one end only.</summary>
    public enum End { Whole, Heel, Front }

    /// <summary>A point under the shoe, how much of it follows the toes, from 0 to 1, and which end it belongs to.</summary>
    public readonly record struct SolePoint(Vector3 Place, float Toes, End End);

    /// <summary>How far to turn. The toes first, around their own bone, and then the whole foot with them around the ankle.</summary>
    public readonly record struct Turns(Quaternion Ankle, Quaternion Toes);

    /// <summary>
    /// The turn that puts a foot flat on the ground: first the foot itself, and then the small rest until the heel and the front of the shoe
    /// are equally low, as in many shoes one of them is a few millimeters longer.
    /// </summary>
    /// <param name="part">How much of it, from 0 to 1.</param>
    public static Quaternion Flat(Vector3 ankle, Matrix4x4 foot, IReadOnlyList<SolePoint> sole, float part = 1f)
    {
        var up = Vector3.Normalize(new Vector3(foot.M21, foot.M22, foot.M23));
        var (forward, axis) = (new Vector3(foot.M31, 0f, foot.M33), Vector3.Cross(up, Vector3.UnitY));
        var level = axis.Length() > 1e-5f ? Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(Math.Clamp(up.Y, -1f, 1f))) : Quaternion.Identity;
        var degrees = 0f;
        var toes = Vector3.UnitX;
        if (forward.Length() > 0.01f && sole.Any(p => p.End == End.Heel) && sole.Any(p => p.End == End.Front))
        {
            toes = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
            // Halving, as the lowest point of a round sole changes while it turns.
            var (down, high) = (-MostSettle, MostSettle);
            for (var i = 0; i < 14 && FrontAbove(0f) is > 0.0001f or < -0.0001f; i++)
            {
                degrees = (down + high) / 2f;
                if (FrontAbove(degrees) > 0f)
                    high = degrees;
                else
                    down = degrees;
            }
        }

        return Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, By(degrees), part));

        Quaternion By(float raised)
            => Quaternion.CreateFromAxisAngle(toes, raised * MathF.PI / 180f) * level;

        float FrontAbove(float raised)
        {
            var (turn, front, heel) = (By(raised), float.PositiveInfinity, float.PositiveInfinity);
            foreach (var point in sole)
            {
                var height = Vector3.Transform(point.Place - ankle, turn).Y;
                if (point.End == End.Front)
                    front = MathF.Min(front, height);
                else
                    heel = MathF.Min(heel, height);
            }

            return front - heel;
        }
    }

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
        if (flat < 1f && tipped < MaybeTipped)
        {
            var landed = MathF.Abs(Lowest(new Turns(Flat(ankle, foot, sole), Quaternion.Identity)) - ground);
            flat = MathF.Max(flat, Math.Clamp((MaybeTipped - tipped) / (MaybeTipped - MaybeFlat), 0f, 1f) * Math.Clamp((NotClose - landed) / (NotClose - Close), 0f, 1f));
        }

        var level = flat > 0f ? Flat(ankle, foot, sole, flat * Helps()) : Quaternion.Identity;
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

        // A tipped foot that the pose holds a bit too high turns until it touches, or gets as near as a small turn can bring it, as nothing above
        // the ankle may move. One that stands flat stays flat. Which way is the shorter one depends on the shoe: with a high heel the front is
        // almost right under the ankle, so with the toes further down it only swings up.
        var gap = Lowest(turn) - ground;
        if (flat < 1f && gap is > SmallGap and < Lifted)
        {
            var axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, forward));
            var (best, least) = (0f, float.PositiveInfinity);
            for (var degrees = -MostDown; degrees <= MostDown; degrees += 0.5f)
                Try(degrees);
            for (var (middle, step) = (best, -10); step <= 10; step++)
                Try(middle + step * 0.05f);

            turn = Lowered(best * (1f - flat) * Math.Clamp((gap - SmallGap) / (ClearGap - SmallGap), 0f, 1f) * Math.Clamp((Lifted - gap) / (Lifted - MostGap), 0f, 1f));

            // As near to the ground as it gets, not in it, and with as little turning as possible.
            void Try(float degrees)
            {
                var above = Lowest(Lowered(degrees)) - ground;
                var cost = (above < 0f ? -4f * above : above) + MathF.Abs(degrees) * CostOfDegree;
                if (cost < least)
                    (best, least) = (degrees, cost);
            }

            Turns Lowered(float degrees)
                => turn with { Ankle = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f) * turn.Ankle) };
        }

        return MathF.Abs(turn.Ankle.W) > 0.9999999f && MathF.Abs(turn.Toes.W) > 0.9999999f ? null : turn;

        // Turning a shoe flat also raises or lowers it a little. When the height of the character was not made for that, such as one typed in by hand,
        // it could take the shoe off the ground. Then it stays as it was. In between it goes over slowly.
        float Helps()
        {
            var after = Lowest(new Turns(Flat(ankle, foot, sole), Quaternion.Identity)) - ground;
            var worse = after - MathF.Abs(Lowest(new Turns(Quaternion.Identity, Quaternion.Identity)) - ground);
            return 1f - Math.Clamp((after - SeenGap) / Slowly, 0f, 1f) * Math.Clamp(worse / Slowly, 0f, 1f);
        }

        float Lowest(Turns by)
        {
            var low = float.PositiveInfinity;
            foreach (var (place, part, _) in sole)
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
