using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

namespace NeuroBoneEditor.Features.Sculpt;

/// <summary>Where a piece of clothing is put. It turns and grows around its own middle.</summary>
public sealed record SculptPlace(Vector3 Pivot, Vector3 Move, Quaternion Turn, Vector3 Scale)
{
    public static SculptPlace At(Vector3 pivot)
        => new(pivot, Vector3.Zero, Quaternion.Identity, Vector3.One);

    public Vector3 Apply(Vector3 place)
        => Pivot + Move + Vector3.Transform((place - Pivot) * Scale, Turn);

    /// <summary>Where a direction points afterwards, just as long as before.</summary>
    /// <param name="normal">Directions straight out of the surface. They lean the other way when something is stretched.</param>
    public Vector3 Point(Vector3 direction, bool normal)
    {
        var turned = Vector3.Transform(normal ? direction / Scale : direction * Scale, Turn);
        return turned.LengthSquared() > 1e-12f ? Vector3.Normalize(turned) * direction.Length() : direction;
    }
}

/// <summary>A mod loaded next to the body, or with an empty folder the things the character wears.</summary>
public sealed class SculptItem
{
    public string Mod { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Dictionary<string, List<string>> Options { get; set; } = new();
    public Dictionary<string, SculptPlace> Places { get; set; } = new();
    public HashSet<string> Hidden { get; set; } = new();

    public SculptItem Copy()
        => new()
        {
            Mod = Mod, Name = Name, Options = Options.ToDictionary(o => o.Key, o => o.Value.ToList()),
            Places = new Dictionary<string, SculptPlace>(Places), Hidden = new HashSet<string>(Hidden)
        };
}

/// <summary>One model of an item, as drawn in the Sculpt tab.</summary>
public sealed class SculptPiece
{
    public readonly SculptItem Item;
    public readonly string Key;
    public readonly ViewerModelPart Part;

    private readonly Vector3[] _followed;
    private SculptPlace? _placed;
    private bool _ready;

    public readonly Vector3[] Places;
    public readonly Vector3[] Normals;

    public SculptPiece(SculptItem item, string key, ViewerModelPart part)
    {
        (Item, Key, Part) = (item, key, part);
        _followed = (Vector3[])part.Positions.Clone();
        Places = (Vector3[])part.Positions.Clone();
        Normals = new Vector3[Places.Length];
        var (low, high) = (part.Positions.Aggregate(Vector3.Min), part.Positions.Aggregate(Vector3.Max));
        Middle = (low + high) * 0.5f;
        Size = (high - low).Length();
    }

    public Vector3 Middle { get; }
    public float Size { get; }

    public string Label
        => $"{ModModels.SlotName(Key)} ({Key.Split('_')[0]})";

    public SculptPlace Place
        => Item.Places.GetValueOrDefault(Key) ?? SculptPlace.At(Middle);

    /// <summary>Lets clothes lie on the sculpted skin, the same way as on the character.</summary>
    public void Follow(SculptField? skin)
    {
        var positions = Part.Positions;
        if (skin is { IsEmpty: false } && Key.Split('_')[^1] is "top" or "glv" or "dwn" or "sho")
            Parallel.For(0, positions.Length, v => _followed[v] = skin!.Find(positions[v], null, out var offset, out _) ? positions[v] + offset : positions[v]);
        else
            positions.CopyTo(_followed, 0);
        _ready = false;
    }

    public void Update()
    {
        var place = Place;
        if (_ready && place == _placed)
            return;

        (_ready, _placed) = (true, place);
        for (var v = 0; v < Places.Length; v++)
            Places[v] = place.Apply(_followed[v]);

        Array.Clear(Normals);
        var indices = Part.Indices;
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var (a, b, c) = (indices[i], indices[i + 1], indices[i + 2]);
            var normal = Vector3.Cross(Places[b] - Places[a], Places[c] - Places[a]);
            Normals[a] += normal;
            Normals[b] += normal;
            Normals[c] += normal;
        }

        for (var v = 0; v < Normals.Length; v++)
            Normals[v] = Normals[v].LengthSquared() > 1e-24f ? Vector3.Normalize(Normals[v]) : Vector3.Zero;
    }
}
