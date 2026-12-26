namespace NeuroBoneEditor.Features;

/// <summary>
/// Turns many measurements of a character that stands still into one height that stays. Breathing moves the feet a few millimeters up and down,
/// so after a quick first height it takes the middle of whole breaths once, and holds that. Then only another body or a real difference changes it.
/// </summary>
public sealed class SteadyHeight
{
    /// <summary>With ten measurements a second: a bit more than half a second for the first height, and five seconds for a few breaths.</summary>
    private const int Quick = 6;
    private const int Breaths = 50;

    /// <summary>In meters. A bigger spread than this in half a second is a character that moves.</summary>
    private const float Steady = 0.004f;

    /// <summary>In meters. Smaller than the first is never worth a change. A height that is held only gives way for the second.</summary>
    private const float Change = 0.0015f;
    private const float Hold = 0.004f;

    /// <summary>A bigger difference in the legs than this is another body shape.</summary>
    private const float OtherShape = 0.01f;

    private readonly List<float> _heights = new();
    private bool _held;
    private float _legs;

    /// <summary>Whether the height is the middle of whole breaths, so there is nothing more to measure.</summary>
    public bool IsHeld
        => _held;

    /// <summary>Whether the character stood still in the last half second.</summary>
    public bool IsStill { get; private set; }

    /// <summary>The character moved, so the measurements start again. A height that is held stays.</summary>
    public void Moved()
    {
        _heights.Clear();
        IsStill = false;
    }

    /// <summary>Other shoes, or switched off: nothing is held anymore.</summary>
    public void Forget()
    {
        Moved();
        (_held, _legs) = (false, 0f);
    }

    /// <summary>Adds one measurement.</summary>
    /// <param name="height">How high the character has to go to stand on the ground, in meters.</param>
    /// <param name="legs">The length of the legs, to notice another body.</param>
    /// <param name="now">The height that is used now, if there is one.</param>
    /// <returns>The new height, or null to keep the one that is used now.</returns>
    public float? Add(float height, float legs, float? now)
    {
        if (_legs > 0f && MathF.Abs(legs / _legs - 1f) > OtherShape)
            Forget();
        if (_legs == 0f)
            _legs = legs;

        _heights.Add(height);
        if (_heights.Count > Breaths)
            _heights.RemoveAt(0);
        if (_heights.Count < Quick)
            return null;

        var last = _heights.TakeLast(Quick).ToList();
        IsStill = last.Max() - last.Min() <= Steady;
        if (!IsStill)
            return null;

        if (now is not { } used)
            return Middle(last);

        if (_heights.Count < Breaths)
            return !_held && Middle(last) is var quick && MathF.Abs(quick - used) >= 2f * Hold ? quick : null;

        var middle = Middle(_heights);
        var least = _held ? Hold : Change;
        _held = true;
        return MathF.Abs(middle - used) >= least ? middle : null;
    }

    private static float Middle(IEnumerable<float> heights)
    {
        var sorted = heights.Order().ToList();
        return sorted[sorted.Count / 2];
    }
}
