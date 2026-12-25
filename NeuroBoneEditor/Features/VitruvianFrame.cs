namespace NeuroBoneEditor.Features;

/// <summary>
/// The circle and the square of the Vitruvian Man around a body. As on the drawing both stand on the same ground, the square is as high as the body,
/// and the circle goes through the raised hands, which reach as high as the top of the head.
/// </summary>
/// <param name="ArmDegrees">How far the arms have to go up for that.</param>
public sealed record VitruvianFrame(Vector3 CircleMiddle, float Radius, Vector3 SquareLow, float Side, float ArmDegrees)
{
    /// <summary>How wide the straight arms reach, as a part of the height. One is what the drawing calls perfect.</summary>
    public float ArmReach { get; private init; }

    /// <summary>How the body compares with the drawing.</summary>
    public string Hint
        => $"Your arms reach {ArmReach * 100f:0} percent of your height. Perfect is 100: both hands on the square.";

    private const float LegDegrees = 27f;

    /// <summary>Arms straight or raised, legs closed or apart: two of each are on the drawing.</summary>
    public ViewerPose Pose(bool raised, bool apart)
        => PoseOf(raised ? ArmDegrees : 0f, apart);

    private static ViewerPose PoseOf(float arms, bool apart)
        => new("Vitruvian Man", arms, apart ? LegDegrees : ViewerPose.Together.LegDegrees, string.Empty, true);

    /// <param name="nodes">The skeleton. It is not changed.</param>
    /// <param name="edits">The body shape on it.</param>
    /// <param name="crown">How high the top of the head is while nothing is changed, or null if that is not known.</param>
    /// <param name="soles">What it stands on. Without it, the ground is where it would be under a normal foot.</param>
    /// <param name="perfect">The sizes from the drawing for a body of this height, instead of drawn around the arms it has.</param>
    public static VitruvianFrame? Of(IReadOnlyList<BoneNode> nodes, IReadOnlyDictionary<string, ViewerBoneEdit> edits, float? crown, bool perfect = false, SolePoints? soles = null)
    {
        var straight = Posed(PoseOf(0f, false));
        if (Tip(straight, 'l') is not { } left || Tip(straight, 'r') is not { } right || Sole(straight, 'l') is not { } oneSole || Sole(straight, 'r') is not { } otherSole
            || !straight.TryGetValue("j_kao", out var head))
            return null;

        // As high as the body, or as wide as the arms if those reach further.
        var floor = soles?.Lowest(straight.Values.Where(n => n.HasSkin).ToDictionary(n => n.Name, n => n.Skin)) ?? MathF.Min(oneSole.Y, otherSole.Y);
        var top = Vector3.Transform(new Vector3(0f, crown ?? head.Rest.M42 + 0.2f, head.Rest.M43), head.Skin).Y;
        var reach = MathF.Abs(left.X - right.X);
        var side = perfect ? top - floor : MathF.Max(top - floor, reach);

        // Raise the arms until the fingers are as high as the head.
        var (low, high) = (0f, 65f);
        for (var i = 0; i < 9; i++)
        {
            var half = (low + high) * 0.5f;
            var arms = Posed(PoseOf(half, false));
            (left, right) = (Tip(arms, 'l')!.Value, Tip(arms, 'r')!.Value);
            if ((left.Y + right.Y) * 0.5f < top)
                low = half;
            else
                high = half;
        }

        // Standing on the ground and through both hands.
        var (wide, up) = (MathF.Abs(left.X - right.X) * 0.5f, (left.Y + right.Y) * 0.5f - floor);
        if (up < 0.2f)
            return null;

        // On the drawing the middle of the circle, the navel, is at 0.608 of the height.
        var radius = perfect ? side * 0.608f : (wide * wide + up * up) / (2f * up);
        if (!float.IsFinite(radius + side + floor) || radius is < 0.1f or > 20f || side is < 0.1f or > 20f)
            return null;

        var (middle, depth) = (perfect ? (oneSole.X + otherSole.X) * 0.5f : (left.X + right.X) * 0.5f, head.Position.Z);
        return new VitruvianFrame(new Vector3(middle, floor + radius, depth), radius, new Vector3(middle - side * 0.5f, floor, depth), side, low) { ArmReach = reach / MathF.Max(top - floor, 0.1f) };

        Dictionary<string, BoneNode> Posed(ViewerPose pose)
        {
            var copy = nodes.ToList();
            ViewerTPose.Apply(copy, edits, pose);
            var found = new Dictionary<string, BoneNode>();
            foreach (var node in copy)
                found.TryAdd(node.Name, node);
            return found;
        }
    }

    /// <summary>
    /// The same circle and square around a body in any pose, such as an idle. They fit how high that body is there: animations can
    /// bend a body, and those of mods can also make it longer or shorter.
    /// </summary>
    /// <param name="posed">The body in that pose.</param>
    /// <returns>The frame as it was if the height can not be measured.</returns>
    public VitruvianFrame Around(IReadOnlyList<BoneNode> posed, float? crown, SolePoints? soles)
    {
        var body = posed.Where(n => n.HasSkin && n.Name.Length > 0).DistinctBy(n => n.Name).ToDictionary(n => n.Name);
        if (!body.TryGetValue("j_kao", out var head) || Ground(posed, soles?.Lowest(body.ToDictionary(n => n.Key, n => n.Value.Skin))) is not { } ground)
            return this;

        var side = Vector3.Transform(new Vector3(0f, crown ?? head.Rest.M42 + 0.2f, head.Rest.M43), head.Skin).Y - ground.Y;
        if (!float.IsFinite(side) || side is < 0.1f or > 20f)
            return this;

        var radius = side * 0.608f;
        return this with
        {
            CircleMiddle = new Vector3(ground.X, ground.Y + radius, CircleMiddle.Z),
            Radius = radius,
            SquareLow = new Vector3(ground.X - side * 0.5f, ground.Y, SquareLow.Z),
            Side = side,
        };
    }

    /// <summary>The end of the longest finger. The last bone sits one joint before it.</summary>
    private static Vector3? Tip(Dictionary<string, BoneNode> body, char side)
        => body.TryGetValue($"j_naka_b_{side}", out var last) && body.TryGetValue($"j_naka_a_{side}", out var before) ? last.Position + (last.Position - before.Position)
            : body.TryGetValue($"j_te_{side}", out var hand) ? hand.Position : null;

    /// <summary>Between the feet, under the lowest one.</summary>
    public static Vector3? Ground(IReadOnlyList<BoneNode> nodes, float? lowest = null)
    {
        var feet = nodes.Where(n => n.HasSkin && n.Name is "j_asi_d_l" or "j_asi_d_r").DistinctBy(n => n.Name).ToDictionary(n => n.Name);
        return Sole(feet, 'l') is { } left && Sole(feet, 'r') is { } right ? ((left + right) * 0.5f) with { Y = lowest ?? MathF.Min(left.Y, right.Y) } : null;
    }

    /// <summary>Under the ankle, as far as it is above the ground.</summary>
    private static Vector3? Sole(Dictionary<string, BoneNode> body, char side)
        => body.TryGetValue($"j_asi_d_{side}", out var ankle) ? Vector3.Transform(ankle.Rest.Translation with { Y = 0f }, ankle.Skin) : null;
}
