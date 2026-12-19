using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

namespace NeuroBoneEditor.Features.Sculpt;

public enum SculptTool
{
    PullOut,
    PushIn,
    Grab,
    Smooth,
    Relax,
    Restore
}

/// <summary>
/// The skin models joined into one surface that can be shaped with brushes. The models themselves are never changed:
/// only an offset is kept for every spot.
/// </summary>
public sealed class SculptMesh
{
    private const float JoinDistance = 0.0002f;
    private const int MaxUndo = 60;

    private readonly int[] _triangles;
    private readonly int[] _neighborStart;
    private readonly int[] _neighbors;
    private readonly bool[] _border;
    private readonly Vector3[] _baseNormals;
    private readonly Vector3[] _normals;
    private readonly Vector3[] _current;
    private readonly Vector3[] _offsets;
    private readonly Vector3[] _before;
    private readonly float[] _weights;
    private readonly float[] _mirrorWeights;
    private readonly Vector3[] _scratch;

    private readonly List<(int[] Index, Vector3[] Old, Vector3[] New)> _undo = new();
    private readonly List<(int[] Index, Vector3[] Old, Vector3[] New)> _redo = new();
    private bool _stroke;

    /// <summary>Where every spot is on the untouched models.</summary>
    public readonly Vector3[] Base;
    public readonly SculptGroup[] Groups;
    public readonly IReadOnlyList<(SculptGroup Group, int[] Indices)> Parts;

    public SculptMesh(IEnumerable<ViewerModelPart> models)
    {
        var positions = new List<Vector3>();
        var groups = new List<SculptGroup>();
        var cells = new Dictionary<(int, int, int), List<int>>();
        var parts = new List<(SculptGroup, int[])>();

        // Models repeat a spot where the texture is cut, and where one body part meets the next. Join those, or the skin would tear open.
        int Join(Vector3 place, SculptGroup group)
        {
            var cell = ((int)MathF.Floor(place.X / JoinDistance), (int)MathF.Floor(place.Y / JoinDistance), (int)MathF.Floor(place.Z / JoinDistance));
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
            for (var z = -1; z <= 1; z++)
            {
                if (!cells.TryGetValue((cell.Item1 + x, cell.Item2 + y, cell.Item3 + z), out var there))
                    continue;

                foreach (var other in there)
                {
                    if (Vector3.DistanceSquared(positions[other], place) > JoinDistance * JoinDistance)
                        continue;

                    groups[other] |= group;
                    return other;
                }
            }

            if (!cells.TryGetValue(cell, out var list))
                cells[cell] = list = new List<int>(1);
            list.Add(positions.Count);
            positions.Add(place);
            groups.Add(group);
            return positions.Count - 1;
        }

        foreach (var model in models)
        {
            var group = GroupOf(model.Group);
            if (group == SculptGroup.None)
                continue;

            var joined = new int[model.Positions.Length];
            for (var v = 0; v < joined.Length; v++)
                joined[v] = Join(model.Positions[v], group);

            var indices = new List<int>(model.Indices.Length);
            for (var i = 0; i + 2 < model.Indices.Length; i += 3)
            {
                var (a, b, c) = (joined[model.Indices[i]], joined[model.Indices[i + 1]], joined[model.Indices[i + 2]]);
                if (a != b && b != c && a != c)
                    indices.AddRange([a, b, c]);
            }

            parts.Add((group, indices.ToArray()));
        }

        Base = positions.ToArray();
        Groups = groups.ToArray();
        Parts = parts;
        _triangles = parts.SelectMany(p => p.Item2).ToArray();

        var count = Base.Length;
        _offsets = new Vector3[count];
        _before = new Vector3[count];
        _scratch = new Vector3[count];
        _weights = new float[count];
        _mirrorWeights = new float[count];
        _current = (Vector3[])Base.Clone();
        _normals = new Vector3[count];
        _border = new bool[count];
        (_neighborStart, _neighbors) = FindNeighbors(count);
        UpdateNormals();
        _baseNormals = (Vector3[])_normals.Clone();
    }

    public IReadOnlyList<Vector3> Current
        => _current;

    public IReadOnlyList<Vector3> Normals
        => _normals;

    public IReadOnlyList<Vector3> Offsets
        => _offsets;

    public bool CanUndo
        => _undo.Count > 0 && !_stroke;

    public bool CanRedo
        => _redo.Count > 0 && !_stroke;

    public bool IsChanged
        => _offsets.Any(o => o != Vector3.Zero);

    /// <summary>Goes up with every change, so the picture is only drawn again when needed.</summary>
    public int Version { get; private set; }

    public static SculptGroup GroupOf(string modelGroup)
        => modelGroup switch
        {
            "Body" => SculptGroup.Body,
            "Face" => SculptGroup.Face,
            "Ear" => SculptGroup.Ear,
            "Tail" => SculptGroup.Tail,
            _ => SculptGroup.None
        };

    private (int[] Start, int[] List) FindNeighbors(int count)
    {
        // An edge with a triangle on only one side is the rim of the skin, such as around the eyes.
        var edges = new Dictionary<(int, int), int>(_triangles.Length);
        for (var i = 0; i < _triangles.Length; i++)
        {
            var a = _triangles[i];
            var b = _triangles[i % 3 == 2 ? i - 2 : i + 1];
            var edge = a < b ? (a, b) : (b, a);
            edges[edge] = edges.GetValueOrDefault(edge) + 1;
        }

        var start = new int[count + 1];
        foreach (var ((a, b), uses) in edges)
        {
            start[a + 1]++;
            start[b + 1]++;
            if (uses == 1)
                _border[a] = _border[b] = true;
        }

        for (var i = 0; i < count; i++)
            start[i + 1] += start[i];

        var fill = (int[])start.Clone();
        var list = new int[start[count]];
        foreach (var (a, b) in edges.Keys)
        {
            list[fill[a]++] = b;
            list[fill[b]++] = a;
        }

        return (start, list);
    }

    private void UpdateNormals()
    {
        Array.Clear(_normals);
        for (var i = 0; i + 2 < _triangles.Length; i += 3)
        {
            var (a, b, c) = (_triangles[i], _triangles[i + 1], _triangles[i + 2]);
            var normal = Vector3.Cross(_current[b] - _current[a], _current[c] - _current[a]);
            _normals[a] += normal;
            _normals[b] += normal;
            _normals[c] += normal;
        }

        for (var v = 0; v < _normals.Length; v++)
        {
            var length = _normals[v].Length();
            _normals[v] = length > 1e-12f ? _normals[v] / length : Vector3.Zero;
        }
    }

    private void Changed()
    {
        for (var v = 0; v < _current.Length; v++)
            _current[v] = Base[v] + _offsets[v];
        UpdateNormals();
        Version++;
    }

    /// <summary>The way the skin around a place faces, of the side turned towards the viewer.</summary>
    public Vector3 FacingAt(Vector3 place, Vector3 toViewer)
    {
        var best = float.MaxValue;
        var facing = toViewer;
        for (var v = 0; v < _current.Length; v++)
        {
            var distance = Vector3.DistanceSquared(_current[v], place);
            if (distance < best && Vector3.Dot(_normals[v], toViewer) > 0f)
                (best, facing) = (distance, _normals[v]);
        }

        return facing;
    }

    /// <summary>How strongly a brush works on every spot, from 0 to 1.</summary>
    /// <param name="facing">If given, only skin that faces roughly this way is touched, so the brush does not reach through an arm.</param>
    public void Weigh(float[] weights, Vector3 center, float radius, Vector3? facing, SculptGroup groups)
    {
        var square = radius * radius;
        for (var v = 0; v < weights.Length; v++)
        {
            weights[v] = 0f;
            var distance = Vector3.DistanceSquared(_current[v], center);
            if (distance >= square || (Groups[v] & groups) == 0)
                continue;

            var weight = 1f - distance / square;
            weight *= weight;
            if (facing is { } front)
                weight *= Math.Clamp((Vector3.Dot(_normals[v], front) + 0.2f) / 0.5f, 0f, 1f);
            weights[v] = weight;
        }
    }

    private static Vector3 Flip(Vector3 v)
        => v with { X = -v.X };

    public void BeginStroke()
    {
        Array.Copy(_offsets, _before, _offsets.Length);
        _stroke = true;
    }

    /// <summary>Marks what the Grab tool holds. Call after <see cref="BeginStroke"/>.</summary>
    public void BeginGrab(Vector3 center, float radius, bool mirror, SculptGroup groups)
    {
        Weigh(_weights, center, radius, null, groups);
        if (mirror)
            Weigh(_mirrorWeights, Flip(center), radius, null, groups);
        else
            Array.Clear(_mirrorWeights);
    }

    /// <param name="move">The whole way moved since the stroke began.</param>
    public void Grab(Vector3 move, float limit)
    {
        var mirrored = Flip(move);
        for (var v = 0; v < _offsets.Length; v++)
        {
            var (one, two) = (_weights[v], _mirrorWeights[v]);
            if (one + two <= 0f)
                continue;

            // Where both sides hold the same skin, they share it.
            var step = (move * one + mirrored * two) * (MathF.Max(one, two) / (one + two));
            _offsets[v] = Limit(_before[v], _before[v] + step, limit);
        }

        Changed();
    }

    /// <param name="amount">Distance for Pull out and Push in; for the others a share from 0 to 1.</param>
    public void Dab(SculptTool tool, Vector3 center, Vector3 facing, float radius, float amount, float limit, bool mirror, SculptGroup groups)
    {
        Weigh(_weights, center, radius, facing, groups);
        var front = AverageNormal(_weights, facing);
        var mirrorFront = Vector3.Zero;
        if (mirror)
        {
            Weigh(_mirrorWeights, Flip(center), radius, Flip(facing), groups);
            mirrorFront = AverageNormal(_mirrorWeights, Flip(facing));
        }
        else
        {
            Array.Clear(_mirrorWeights);
        }

        for (var v = 0; v < _offsets.Length; v++)
        {
            var weight = MathF.Max(_weights[v], _mirrorWeights[v]);
            _scratch[v] = _offsets[v];
            if (weight <= 0f)
                continue;

            switch (tool)
            {
                case SculptTool.PullOut or SculptTool.PushIn:
                {
                    // Partly along the whole patch and not only along each spot, so folds do not blow up like balloons.
                    var patch = front * _weights[v] + mirrorFront * _mirrorWeights[v];
                    var way = _normals[v] * 0.6f + (patch.LengthSquared() > 1e-12f ? Vector3.Normalize(patch) * 0.4f : Vector3.Zero);
                    if (way.LengthSquared() < 1e-8f)
                        break;

                    var step = Vector3.Normalize(way) * (amount * weight * (tool == SculptTool.PushIn ? -1f : 1f));
                    _scratch[v] = Limit(_offsets[v], _offsets[v] + step, limit);
                    break;
                }
                case SculptTool.Smooth or SculptTool.Relax:
                {
                    var (start, end) = (_neighborStart[v], _neighborStart[v + 1]);
                    if (_border[v] || start == end)
                        break;

                    var sum = Vector3.Zero;
                    for (var i = start; i < end; i++)
                        sum += _current[_neighbors[i]];
                    var step = sum / (end - start) - _current[v];

                    // Relax only slides along the skin, which evens out stretched spots without changing the shape.
                    if (tool == SculptTool.Relax)
                        step -= _normals[v] * Vector3.Dot(step, _normals[v]);
                    _scratch[v] = Limit(_offsets[v], _offsets[v] + step * (weight * Math.Clamp(amount, 0f, 1f)), limit);
                    break;
                }
                case SculptTool.Restore:
                {
                    var left = _offsets[v] * (1f - weight * Math.Clamp(amount, 0f, 1f));
                    _scratch[v] = left.LengthSquared() < 1e-10f ? Vector3.Zero : left;
                    break;
                }
            }
        }

        Array.Copy(_scratch, _offsets, _offsets.Length);
        Changed();
    }

    private Vector3 AverageNormal(float[] weights, Vector3 fallback)
    {
        var sum = Vector3.Zero;
        for (var v = 0; v < weights.Length; v++)
        {
            if (weights[v] > 0f)
                sum += _normals[v] * weights[v];
        }

        return sum.LengthSquared() > 1e-12f ? Vector3.Normalize(sum) : fallback;
    }

    // Skin that is already past the limit stays where it is, but does not go any further.
    private static Vector3 Limit(Vector3 old, Vector3 wanted, float limit)
    {
        var allowed = MathF.Max(limit, old.Length());
        var length = wanted.Length();
        return length > allowed ? wanted * (allowed / length) : wanted;
    }

    /// <returns>Whether anything changed.</returns>
    public bool EndStroke()
    {
        if (!_stroke)
            return false;

        _stroke = false;
        var moved = Enumerable.Range(0, _offsets.Length).Where(v => _offsets[v] != _before[v]).ToArray();
        if (moved.Length == 0)
            return false;

        _undo.Add((moved, moved.Select(v => _before[v]).ToArray(), moved.Select(v => _offsets[v]).ToArray()));
        if (_undo.Count > MaxUndo)
            _undo.RemoveAt(0);
        _redo.Clear();
        return true;
    }

    public void Undo()
    {
        if (!CanUndo)
            return;

        var step = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(step);
        for (var i = 0; i < step.Index.Length; i++)
            _offsets[step.Index[i]] = step.Old[i];
        Changed();
    }

    public void Redo()
    {
        if (!CanRedo)
            return;

        var step = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(step);
        for (var i = 0; i < step.Index.Length; i++)
            _offsets[step.Index[i]] = step.New[i];
        Changed();
    }

    /// <summary>Back to the untouched models. Can be undone.</summary>
    public bool Clear()
    {
        BeginStroke();
        Array.Clear(_offsets);
        Changed();
        return EndStroke();
    }

    /// <summary>Puts a saved sculpt on these models, also if it was made on a slightly different body.</summary>
    public void Load(IReadOnlyCollection<SculptPoint> points)
    {
        _undo.Clear();
        _redo.Clear();
        _stroke = false;
        Array.Clear(_offsets);
        foreach (var group in (ReadOnlySpan<SculptGroup>)[SculptGroup.Tail, SculptGroup.Ear, SculptGroup.Face, SculptGroup.Body])
        {
            var field = new SculptField(points, group);
            if (field.IsEmpty)
                continue;

            Parallel.For(0, Base.Length, v =>
            {
                if ((Groups[v] & group) != 0 && field.Find(Base[v], _baseNormals[v], out var offset, out _))
                    _offsets[v] = offset;
            });
        }

        Changed();
    }

    /// <summary>
    /// What to save: everything that moved, plus the unmoved skin around it. Without that, skin nearby would be pulled along.
    /// </summary>
    public List<SculptPoint> ToPoints()
    {
        var moved = Enumerable.Range(0, _offsets.Length).Where(v => _offsets[v] != Vector3.Zero).Select(v => Base[v]).ToArray();
        var points = new List<SculptPoint>();
        if (moved.Length == 0)
            return points;

        var tree = new PointTree(moved);
        var keep = new bool[Base.Length];
        Parallel.For(0, Base.Length, v =>
        {
            Span<int> near = stackalloc int[1];
            Span<float> distance = stackalloc float[1];
            keep[v] = tree.Nearest(Base[v], SculptField.Reach * 1.5f, near, distance) > 0;
        });

        for (var v = 0; v < Base.Length; v++)
        {
            if (keep[v])
                points.Add(new SculptPoint(Base[v], _baseNormals[v], _offsets[v], Turn(_baseNormals[v], _normals[v]), Groups[v]));
        }

        return points;
    }

    private static Vector3 Turn(Vector3 from, Vector3 to)
    {
        var axis = Vector3.Cross(from, to);
        var sine = axis.Length();
        return sine < 1e-5f || from == Vector3.Zero || to == Vector3.Zero ? Vector3.Zero : axis * (MathF.Atan2(sine, Vector3.Dot(from, to)) / sine);
    }
}
