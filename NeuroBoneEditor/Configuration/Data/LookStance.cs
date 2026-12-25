namespace NeuroBoneEditor.Configuration.Data;

/// <summary>How the body stands in the preview of NeuroLink. Saved by number, so new ones go at the end.</summary>
public enum LookStance
{
    /// <summary>Straight and spread, another one for every preset.</summary>
    TakeTurns,
    Straight,
    Spread,

    /// <summary>The idle of the preset, or else the one you have now.</summary>
    Idle,
    A,
    T,
    Star,
    Together,
}
