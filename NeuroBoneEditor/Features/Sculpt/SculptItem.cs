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

    /// <summary>Turns a way in the view into the way it was before everything was turned and scaled.</summary>
    public Vector3 Back(Vector3 way)
        => Vector3.Transform(way, Quaternion.Conjugate(Turn)) / Vector3.Max(Vector3.Abs(Scale), new Vector3(0.01f));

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

    /// <summary>
    /// The shape given to each model, packed by <see cref="SculptField.Pack"/>. The name is <see cref="ShapeKey"/>, as every size
    /// a mod comes in needs a shape of its own.
    /// </summary>
    public Dictionary<string, string> Shapes { get; set; } = new();

    /// <summary>The pieces that were fitted to the body.</summary>
    public HashSet<string> Fitted { get; set; } = new();

    /// <summary>Fitted pieces hang on the same bones as the body, such as those of YAS and IVCS.</summary>
    public bool MatchBones { get; set; } = true;

    [Newtonsoft.Json.JsonIgnore]
    public bool IsChanged
        => Places.Count > 0 || Shapes.Count > 0 || MatchBones && Fitted.Count > 0;

    /// <param name="content">From <see cref="ModelMeshLoader.ContentHash"/>.</param>
    public static string ShapeKey(string key, string content)
        => $"{key}@{content}";

    public bool Changes(string key)
        => Places.ContainsKey(key) || Fitted.Contains(key) || Shapes.Keys.Any(s => s.StartsWith(key + "@", StringComparison.Ordinal));

    public SculptItem Copy()
        => new()
        {
            Mod = Mod, Name = Name, Options = Options.ToDictionary(o => o.Key, o => o.Value.ToList()),
            Places = new Dictionary<string, SculptPlace>(Places), Hidden = new HashSet<string>(Hidden),
            Shapes = new Dictionary<string, string>(Shapes), Fitted = new HashSet<string>(Fitted), MatchBones = MatchBones
        };
}

/// <summary>One model of an item, as drawn in the Sculpt tab.</summary>
public sealed class SculptPiece
{
    public readonly SculptItem Item;
    public readonly string Key;
    public readonly ViewerModelPart Part;

    /// <summary>The file it came from.</summary>
    public readonly ModModels.Model Source;
    public readonly string ShapeKey;

    /// <summary>The same clothes to use brushes on, together with the skin they bring along.</summary>
    public readonly SculptMesh Shape;

    /// <summary>Which spots of <see cref="Shape"/> are skin.</summary>
    public readonly bool[] Skin;

    /// <summary>Which spot of <see cref="Shape"/> each place is.</summary>
    public readonly int[] Spots;

    private readonly Vector3[] _follow;
    private SculptPlace? _placed;
    private int _shaped = -1;

    public readonly Vector3[] Places;
    public readonly Vector3[] Normals;

    /// <param name="skin">The skin of the model, or null if it has none or is nothing but skin.</param>
    public SculptPiece(SculptItem item, string key, ViewerModelPart part, ViewerModelPart? skin, ModModels.Model source, string content, string shape)
    {
        (Item, Key, Part, Source) = (item, key, part, source);
        ShapeKey = SculptItem.ShapeKey(key, content);

        // Brushes work on everything of this group.
        part.Group = "Body";
        if (skin != null)
            skin.Group = "Body";
        Shape = new SculptMesh(skin == null ? [part] : [part, skin]);
        Spots = Shape.Joined[0];
        Skin = new bool[Shape.Base.Length];
        if (skin != null)
        {
            foreach (var spot in Shape.Joined[1])
                Skin[spot] = true;
        }

        for (var v = 0; v < Spots.Length; v++)
            Skin[Spots[v]] = part.IsSkin[v];
        if (shape.Length > 0)
            Shape.Load(SculptField.Unpack(shape));

        _follow = new Vector3[part.Positions.Length];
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

    public bool CanFit
        => Fits(Key);

    /// <summary>Hats, hair and rings do not lie on the body.</summary>
    public static bool Fits(string key)
        => key.Split('_')[^1] is "top" or "glv" or "dwn" or "sho" or "nek" or "wrs";

    /// <summary>Lets clothes lie on the sculpted skin, the same way as on the character.</summary>
    public void Follow(SculptField? skin)
    {
        if (skin is { IsEmpty: false } && Key.Split('_')[^1] is "top" or "glv" or "dwn" or "sho")
            Parallel.For(0, _follow.Length, v => _follow[v] = skin!.Find(Shape.Current[Spots[v]], null, out var offset, out _) ? offset : Vector3.Zero);
        else
            Array.Clear(_follow);
        _shaped = -1;
    }

    public void Update()
    {
        var place = Place;
        if (_shaped == Shape.Version && place == _placed)
            return;

        (_shaped, _placed) = (Shape.Version, place);
        for (var v = 0; v < Places.Length; v++)
            Places[v] = place.Apply(Part.Positions[v] + Shape.Offsets[Spots[v]] + _follow[v]);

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

    /// <summary>The spot of the clothes closest to a place in the view, on the side turned towards the viewer. -1 if nothing is near.</summary>
    public int SpotAt(Vector3 seen, Vector3 toViewer, float reach, out Vector3 there)
    {
        there = Vector3.Zero;
        var (found, best) = (-1, reach * reach);
        for (var v = 0; v < Places.Length; v++)
        {
            var distance = Vector3.DistanceSquared(Places[v], seen);
            if (distance < best && Vector3.Dot(Normals[v], toViewer) > 0f)
                (found, best) = (v, distance);
        }

        if (found < 0)
            return -1;

        // From where it is seen to where it is before it was moved as a whole.
        there = Shape.Current[Spots[found]] + Place.Back(seen - Places[found]);
        return Spots[found];
    }
}
