namespace NeuroBoneEditor.Features;

/// <summary>The lowest places of the feet, or of the shoes on them, so a body can stand on the ground in any pose and with any body shape.</summary>
public sealed class SolePoints
{
    private readonly record struct Point(Vector3 Place, (string Bone, float Weight)[] Pull, char Side);

    private readonly List<Point> _points = [];

    /// <summary>The cosine of the seven degrees that a foot may lean and still stand flat.</summary>
    private const float Flat = 0.9925f;

    /// <summary>About where an ankle is, in meters. Left and right are the same for how high it is.</summary>
    private static readonly Vector3 Ankle = new(0f, 0.084f, -0.019f);

    /// <summary>In meters. When the heel and the front of a shoe differ less than this, both have to reach the ground. Else the shoe is made to stand on one of them.</summary>
    private const float BothEnds = 0.013f;

    /// <summary>In meters. When two flat feet differ less than this, both have to reach the ground.</summary>
    private const float BothFeet = 0.015f;

    /// <summary>In meters. So much a sole presses into the ground, so no gap shows while breathing. Nobody can see that it is in there.</summary>
    public const float Press = 0.002f;

    /// <summary>In meters. A flat foot this much higher than the other one is not on the ground.</summary>
    private const float HeldUp = 0.04f;

    /// <summary>All ways that do not point up. A foot can only touch the ground with a point that lies the farthest in one of them.</summary>
    private static readonly Vector3[] Ways = (
        from x in Enumerable.Range(-2, 5)
        from y in Enumerable.Range(-2, 3)
        from z in Enumerable.Range(-2, 5)
        where x != 0 || y != 0 || z != 0
        select Vector3.Normalize(new Vector3(x, y, z)))
        // Almost straight down as well, for soles that are a little round.
        .Concat(from x in Enumerable.Range(-2, 5) from z in Enumerable.Range(-2, 5) select Vector3.Normalize(new Vector3(x * 0.06f, -1f, z * 0.06f)))
        .Distinct().ToArray();

    /// <summary>Finds the points under the feet or shoes, with the bones they follow.</summary>
    public SolePoints(IEnumerable<ViewerModelPart> parts)
        : this(parts.Select(p => (p, p.Indices, p.Positions)))
    { }

    /// <param name="shown">What can be seen: a body can not stand on shoes that are hidden. The triangles that are drawn, and where the corners are.</param>
    public SolePoints(IEnumerable<(ViewerModelPart Part, int[] Triangles, Vector3[] Places)> shown)
    {
        foreach (var (part, triangles, places) in shown)
        {
            var drawn = new bool[places.Length];
            for (var i = 0; i + 2 < triangles.Length; i += 3)
            {
                var (a, b, c) = (triangles[i], triangles[i + 1], triangles[i + 2]);
                // Parts that are switched off keep their corners, but all in one place.
                if (a != b && b != c && a != c)
                    drawn[a] = drawn[b] = drawn[c] = true;
            }

            // By the bone that pulls it the most, as toes can bend away from the rest of the foot.
            var corners = new Dictionary<string, List<int>>();
            for (var v = 0; v < places.Length && v + 1 < part.InfluenceStart.Length; v++)
            {
                if (!drawn[v])
                    continue;

                var (most, bone) = (0f, string.Empty);
                for (var i = part.InfluenceStart[v]; i < part.InfluenceStart[v + 1]; i++)
                {
                    if (part.InfluenceWeights[i] > most)
                        (most, bone) = (part.InfluenceWeights[i], part.BoneNames[part.InfluenceBones[i]]);
                }

                // Only what is on a foot: a long tail or cape may hang lower.
                if (!bone.StartsWith("j_asi_d_", StringComparison.Ordinal) && !bone.StartsWith("j_asi_e_", StringComparison.Ordinal) && (part.Slot != "sho" || places[v].Y > 0.1f))
                    continue;

                if (!corners.TryGetValue(bone, out var list))
                    corners[bone] = list = [];
                list.Add(v);
            }

            foreach (var v in corners.Values.SelectMany(list => Ways.Select(way => list.MaxBy(v => Vector3.Dot(places[v], way)))).Distinct())
            {
                var pull = new (string, float)[part.InfluenceStart[v + 1] - part.InfluenceStart[v]];
                for (var i = 0; i < pull.Length; i++)
                    pull[i] = (part.BoneNames[part.InfluenceBones[part.InfluenceStart[v] + i]], part.InfluenceWeights[part.InfluenceStart[v] + i]);
                _points.Add(new Point(places[v], pull, SideOf(pull.MaxBy(p => p.Item2).Item1)));
            }
        }
    }

    /// <summary>Whether these are as thick as other shoes, such as the same ones after another top was put on.</summary>
    public bool IsLike(SolePoints other)
        => "lr".All(side => MathF.Abs((Level(null, side) ?? 0f) - (other.Level(null, side) ?? 0f)) < 0.0005f);

    private static char SideOf(string? bone)
        => bone?.EndsWith("_l", StringComparison.Ordinal) == true ? 'l' : bone?.EndsWith("_r", StringComparison.Ordinal) == true ? 'r' : ' ';

    /// <summary>
    /// How high the soles of the feet that stand flat are, as shoes land on the floor with their whole sole.
    /// Null if none does, such as on the toes. A foot that is held up in the air does not count.
    /// </summary>
    public float? LowestFlat(IReadOnlyDictionary<string, Matrix4x4> skins)
    {
        float? flat = null;
        foreach (var side in (ReadOnlySpan<char>)['l', 'r'])
        {
            // The models are made standing flat, so a foot is flat when up is still up.
            if (!skins.TryGetValue($"j_asi_d_{side}", out var foot) || Vector3.Normalize(new Vector3(foot.M21, foot.M22, foot.M23)).Y < Flat
             || Level(skins, side) is not { } low
             || skins.TryGetValue(side == 'l' ? "j_asi_d_r" : "j_asi_d_l", out var other) && Raised(foot) > Raised(other) + HeldUp)
                continue;

            // No foot may hang above the ground, unless one is clearly higher because the pose is made like that.
            flat = flat is not { } first ? low : MathF.Abs(first - low) <= BothFeet ? MathF.Max(first, low) : MathF.Min(first, low);
        }

        return flat + Press;

        // How far the ankle is above where it was made. The toes say less, as those of a thick sole reach far down when the heel is up.
        static float Raised(Matrix4x4 foot)
            => Vector3.Transform(Ankle, foot).Y - Ankle.Y;
    }

    /// <summary>
    /// How high the sole of one foot is, for the end of it that would hang above the ground the most: a gap shows, a sole that is a few millimeters
    /// in the ground does not. A foot that stands flat still tips a few degrees in many poses. The ankle is turned for that, see <see cref="AnkleTurn"/>.
    /// </summary>
    /// <param name="skins">How every bone moved, or null for how the models were made.</param>
    private float? Level(IReadOnlyDictionary<string, Matrix4x4>? skins, char side)
    {
        var sole = _points.Where(p => p.Side == side).ToList();
        if (sole.Count == 0)
            return null;

        // The lowest point of the heel, and that of the front.
        var made = sole.Min(p => p.Place.Y);
        var low = sole.Where(p => p.Place.Y < made + 0.03f).ToList();
        var middle = (low.Min(p => p.Place.Z) + low.Max(p => p.Place.Z)) / 2f;
        var ends = new[] { sole.Where(p => p.Place.Z < middle), sole.Where(p => p.Place.Z >= middle) }
            .Where(end => end.Any()).Select(end => end.MinBy(p => p.Place.Y)).ToList();

        // Measured with the ankle turned flat, as it is drawn like that.
        var ankle = Ankle with { X = low.Average(p => p.Place.X) };
        var (at, flat) = (ankle, Quaternion.Identity);
        if (skins != null && skins.TryGetValue($"j_asi_d_{side}", out var foot) && Vector3.Normalize(new Vector3(foot.M21, foot.M22, foot.M23)) is var up && up.Y is > Flat and < 0.9999999f)
            (at, flat) = (Vector3.Transform(ankle, foot), Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(up, Vector3.UnitY)), MathF.Acos(up.Y)));

        var tipped = ends.Select(p => (PlaceOf(p, skins) is { } now ? at.Y + Vector3.Transform(now - at, flat).Y : (float?)null) - (p.Place.Y - made)).Where(h => h != null).Select(h => h!.Value).ToList();
        var shape = ends.Max(p => p.Place.Y) - made;
        return tipped.Count == 0 ? Lowest(skins, side) : tipped.Average() + (shape <= BothEnds ? shape : 0f);
    }

    /// <summary>Where a point is in this pose, or null if none of its bones is there.</summary>
    private static Vector3? PlaceOf(Point point, IReadOnlyDictionary<string, Matrix4x4>? skins)
    {
        if (skins == null)
            return point.Place;

        var (place, total) = (Vector3.Zero, 0f);
        foreach (var (bone, weight) in point.Pull)
        {
            if (!skins.TryGetValue(bone, out var skin))
                continue;

            place += Vector3.Transform(point.Place, skin) * weight;
            total += weight;
        }

        return total > 0f ? place / total : null;
    }

    /// <summary>Where all points of one foot are in this pose.</summary>
    public void Places(IReadOnlyDictionary<string, Matrix4x4> skins, char side, List<AnkleTurn.SolePoint> into)
    {
        into.Clear();
        foreach (var point in _points)
        {
            if (point.Side == side && PlaceOf(point, skins) is { } place)
                into.Add(new AnkleTurn.SolePoint(place, point.Pull.Where(p => p.Bone.StartsWith("j_asi_e_", StringComparison.Ordinal)).Sum(p => p.Weight)));
        }
    }

    /// <summary>The bones that the points hang on.</summary>
    public IReadOnlySet<string> Bones
        => _bones ??= _points.SelectMany(p => p.Pull.Select(x => x.Bone)).Append("j_asi_d_l").Append("j_asi_d_r").ToHashSet();

    private HashSet<string>? _bones;

    /// <summary>How high the lowest point is in this pose, or null without feet.</summary>
    /// <param name="skins">How every bone moved, or null for how the models were made.</param>
    /// <param name="side">'l' or 'r' for one foot only.</param>
    public float? Lowest(IReadOnlyDictionary<string, Matrix4x4>? skins, char? side = null)
    {
        if (skins == null)
            return _points.Count > 0 ? _points.Min(p => p.Place.Y) : null;

        var lowest = float.PositiveInfinity;
        foreach (var (place, pull, foot) in _points)
        {
            if (side != null && side != foot)
                continue;

            var (height, total) = (0f, 0f);
            foreach (var (bone, weight) in pull)
            {
                if (!skins.TryGetValue(bone, out var skin))
                    continue;

                height += Vector3.Transform(place, skin).Y * weight;
                total += weight;
            }

            if (total > 0.01f)
                lowest = MathF.Min(lowest, height / total);
        }

        return float.IsFinite(lowest) ? lowest : null;
    }
}
