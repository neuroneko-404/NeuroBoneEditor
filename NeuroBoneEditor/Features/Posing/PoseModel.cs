using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NeuroBoneEditor.Features.Posing;

[Flags]
public enum PoseGroup
{
    None = 0,
    Face = 1,
    Body = 2,
    Hair = 4,
    EarsAndTail = 8
}

/// <summary>Where one bone is, seen from the feet of the character.</summary>
public readonly record struct BonePose(Vector3 Position, Quaternion Rotation, Vector3 Scale)
{
    public static readonly BonePose Identity = new(Vector3.Zero, Quaternion.Identity, Vector3.One);

    public bool IsUsable
        => float.IsFinite(Position.LengthSquared() + Rotation.LengthSquared() + Scale.LengthSquared()) && Rotation.LengthSquared() > 0.5f
            && MathF.Min(MathF.Abs(Scale.X), MathF.Min(MathF.Abs(Scale.Y), MathF.Abs(Scale.Z))) > 1e-4f;

    public static BonePose From(in Matrix4x4 m)
    {
        var (x, y, z) = (new Vector3(m.M11, m.M12, m.M13), new Vector3(m.M21, m.M22, m.M23), new Vector3(m.M31, m.M32, m.M33));
        var scale = new Vector3(x.Length(), y.Length(), z.Length());
        x /= scale.X;
        y /= scale.Y;
        z /= scale.Z;
        var rotation = Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, 0f, 0f, 0f, 1f));
        return new BonePose(m.Translation, Quaternion.Normalize(rotation), scale);
    }

    public Matrix4x4 ToMatrix()
        => Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Position);

    /// <summary>The same bone as seen from another one. Sizes are not passed on from bone to bone.</summary>
    public BonePose From(in BonePose parent)
    {
        var back = Quaternion.Conjugate(parent.Rotation);
        return new BonePose(Vector3.Transform(Position - parent.Position, back), Quaternion.Normalize(back * Rotation), Scale);
    }

    /// <summary>The opposite of <see cref="From(in BonePose)"/>.</summary>
    public BonePose On(in BonePose parent)
        => new(parent.Position + Vector3.Transform(Position, parent.Rotation), Quaternion.Normalize(parent.Rotation * Rotation), Scale);
}

/// <summary>One bone of a template: what Customize+ calls position, rotation (in slider degrees) and scale.</summary>
public readonly record struct PoseBoneEdit(Vector3 Translation, Vector3 Rotation, Vector3 Scaling, bool Propagate);

/// <summary>A pose that can be changed bone by bone, and turned into bone edits or a pose file.</summary>
public sealed class PoseModel
{
    public const string Head = "j_kao";
    private const int MaxUndo = 100;

    private readonly int[] _parents;
    private readonly BonePose[] _rest;
    private readonly BonePose[] _neutral;
    private readonly BonePose[] _pose;
    private readonly PoseGroup[] _groups;
    private readonly Matrix4x4[] _fromRest;
    private readonly Dictionary<string, int> _index = new();
    private readonly List<BonePose[]> _undo = new();
    private readonly List<BonePose[]> _redo = new();

    public readonly string[] Names;

    /// <param name="groupOf">Which part of the body a bone belongs to. Bones without a part, such as clothing, are never changed or saved.</param>
    public PoseModel(IReadOnlyList<BoneNode> nodes, Func<string, PoseGroup> groupOf)
    {
        // The face and hair repeat a few body bones. One of each is enough, and it ties all the pieces together.
        var names = new List<string>();
        var parents = new List<int>();
        var rest = new List<Matrix4x4>();
        var place = new int[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            var name = nodes[i].Name;
            if (name.Length > 0 && _index.TryGetValue(name, out var known))
            {
                place[i] = known;
                continue;
            }

            place[i] = names.Count;
            if (name.Length > 0)
                _index[name] = names.Count;
            names.Add(name);
            parents.Add(nodes[i].Parent >= 0 && nodes[i].Parent < i ? place[nodes[i].Parent] : -1);
            rest.Add(nodes[i].Rest);
        }

        Names = names.ToArray();
        _parents = parents.ToArray();
        _rest = rest.Select(m => BonePose.From(m) is { IsUsable: true } pose ? pose : BonePose.Identity).ToArray();
        _fromRest = rest.Select(m => Matrix4x4.Invert(m, out var back) ? back : Matrix4x4.Identity).ToArray();
        _groups = Names.Select(n => n.Length == 0 || n == "n_root" ? PoseGroup.None : groupOf(n)).ToArray();
        _neutral = (BonePose[])_rest.Clone();
        _pose = (BonePose[])_rest.Clone();
    }

    public IReadOnlyList<BonePose> Pose
        => _pose;

    public IReadOnlyList<int> Parents
        => _parents;

    public IReadOnlyList<PoseGroup> Groups
        => _groups;

    public bool CanUndo
        => _undo.Count > 0;

    public bool CanRedo
        => _redo.Count > 0;

    public int Version { get; private set; }

    public int Find(string? name)
        => name != null && _index.TryGetValue(name, out var index) ? index : -1;

    /// <summary>Moves a vertex from the rest pose to where this bone is now.</summary>
    public Matrix4x4 Skin(int bone)
        => _fromRest[bone] * _pose[bone].ToMatrix();

    /// <summary>Call once before a change, so it becomes one undo step.</summary>
    public void Remember()
    {
        _undo.Add((BonePose[])_pose.Clone());
        if (_undo.Count > MaxUndo)
            _undo.RemoveAt(0);
        _redo.Clear();
    }

    public void Undo()
        => Step(_undo, _redo);

    public void Redo()
        => Step(_redo, _undo);

    private void Step(List<BonePose[]> from, List<BonePose[]> to)
    {
        if (from.Count == 0)
            return;

        to.Add((BonePose[])_pose.Clone());
        from[^1].CopyTo(_pose, 0);
        from.RemoveAt(from.Count - 1);
        Version++;
    }

    /// <summary>Back to the neutral pose.</summary>
    public void Clear()
    {
        _neutral.CopyTo(_pose, 0);
        Version++;
    }

    /// <summary>Takes over a pose. Parts that are not chosen stay how they are.</summary>
    /// <param name="positions">Also take where face bones are, and not only how they are turned. Other bones always keep the length of this character's own limbs.</param>
    /// <returns>How many bones were found in the pose.</returns>
    public int Take(IReadOnlyDictionary<string, BonePose> source, PoseGroup groups, bool positions, bool scales)
    {
        var found = Fill(source, _neutral, _pose, _pose, groups, positions, scales);
        Version++;
        return found;
    }

    /// <summary>Uses a face without expression as the starting point that edits are counted from. The game's faces are not exactly like their models.</summary>
    public int TakeNeutralFace(IReadOnlyDictionary<string, BonePose> source)
    {
        var kept = Enumerable.Range(0, _pose.Length).Where(i => (_groups[i] & PoseGroup.Face) != 0).All(i => Same(_pose[i], _neutral[i]));
        var found = Fill(source, _rest, _neutral, _neutral, PoseGroup.Face, true, false);
        if (kept)
            Fill(source, _rest, _pose, _pose, PoseGroup.Face, true, false);
        Version++;
        return found;
    }

    private static bool Same(in BonePose a, in BonePose b)
        => Vector3.Distance(a.Position, b.Position) < 1e-5f && MathF.Abs(Quaternion.Dot(a.Rotation, b.Rotation)) > 0.999999f && Vector3.Distance(a.Scale, b.Scale) < 1e-4f;

    private int Fill(IReadOnlyDictionary<string, BonePose> source, BonePose[] start, BonePose[] other, BonePose[] result, PoseGroup groups, bool positions, bool scales)
    {
        var old = (BonePose[])other.Clone();
        var filled = new BonePose[_pose.Length];
        var found = 0;
        for (var i = 0; i < filled.Length; i++)
        {
            var chosen = (_groups[i] & groups) != 0;
            var from = chosen ? start : old;
            var parent = _parents[i];
            filled[i] = parent < 0 ? from[i] : from[i].From(from[parent]).On(filled[parent]);
            if (!chosen || !source.TryGetValue(Names[i], out var given) || !given.IsUsable)
                continue;

            // Seen from the bone it hangs on, so a turned head does not matter for the face.
            var above = parent;
            while (above >= 0 && !(source.TryGetValue(Names[above], out var there) && there.IsUsable))
                above = _parents[above];

            var target = above < 0 ? given : given.From(source[Names[above]]).On(filled[above]);
            var place = positions && _groups[i] == PoseGroup.Face ? target.Position : filled[i].Position;
            filled[i] = new BonePose(place, Quaternion.Normalize(target.Rotation), scales ? given.Scale : filled[i].Scale);
            found++;
        }

        filled.CopyTo(result, 0);
        return found;
    }

    /// <summary>Puts a bone somewhere else. Everything that hangs on it comes along.</summary>
    public void Set(int bone, BonePose wanted)
    {
        var old = _pose[bone];
        var moved = new bool[_pose.Length];
        moved[bone] = true;
        for (var i = bone + 1; i < _pose.Length; i++)
        {
            if (_parents[i] < 0 || !moved[_parents[i]])
                continue;

            moved[i] = true;
            _pose[i] = _pose[i].From(old).On(wanted);
        }

        _pose[bone] = wanted;
        Version++;
    }

    /// <summary>Back to neutral for one bone.</summary>
    public void Reset(int bone)
    {
        var parent = _parents[bone];
        Set(bone, parent < 0 ? _neutral[bone] : _neutral[bone].From(_neutral[parent]).On(_pose[parent]));
    }

    /// <summary>Gives the bone on the other side the same change, mirrored.</summary>
    public void Mirror(int bone, int twin)
    {
        var (turn, shift) = ChangeOf(bone);
        turn = new Quaternion(turn.X, -turn.Y, -turn.Z, turn.W);
        shift.X = -shift.X;

        var (parent, start) = (_parents[twin], _neutral[twin]);
        var (from, to) = parent < 0 ? (BonePose.Identity, BonePose.Identity) : (_neutral[parent], _pose[parent]);
        var carried = Quaternion.Normalize(to.Rotation * Quaternion.Conjugate(from.Rotation));
        Set(twin, new BonePose(to.Position + Vector3.Transform(start.Position - from.Position + shift, carried),
            Quaternion.Normalize(carried * turn * start.Rotation), start.Scale * (_pose[bone].Scale / _neutral[bone].Scale)));
    }

    /// <summary>How a bone was changed apart from what the bones above it do, in the directions of the neutral pose.</summary>
    private (Quaternion Turn, Vector3 Shift) ChangeOf(int bone)
    {
        var parent = _parents[bone];
        var (from, to) = parent < 0 ? (BonePose.Identity, BonePose.Identity) : (_neutral[parent], _pose[parent]);
        var back = Quaternion.Conjugate(Quaternion.Normalize(to.Rotation * Quaternion.Conjugate(from.Rotation)));
        return (Quaternion.Normalize(back * _pose[bone].Rotation * Quaternion.Conjugate(_neutral[bone].Rotation)),
            Vector3.Transform(_pose[bone].Position - to.Position, back) - (_neutral[bone].Position - from.Position));
    }

    /// <summary>
    /// The bone edits that turn the neutral pose into this one. They are found by doing what the plugin itself does with edits,
    /// bone after bone, and always filling in what is still missing.
    /// </summary>
    public Dictionary<string, PoseBoneEdit> ToEdits(PoseGroup groups)
    {
        var edits = new Dictionary<string, PoseBoneEdit>();
        var now = (BonePose[])_neutral.Clone();
        var below = new bool[now.Length];
        for (var i = 0; i < now.Length; i++)
        {
            if ((_groups[i] & groups) == 0)
                continue;

            var parent = _parents[i];
            var goal = parent < 0 ? _pose[i] : _pose[i].From(_pose[parent]).On(now[parent]);
            var turn = Quaternion.Normalize(Quaternion.Conjugate(now[i].Rotation) * goal.Rotation);
            var shift = Vector3.Transform(goal.Position - now[i].Position, Quaternion.Conjugate(goal.Rotation));
            var scale = goal.Scale / now[i].Scale;

            var turned = new Vector3(turn.X, turn.Y, turn.Z).Length() > 0.001f;
            var shifted = shift.Length() > 0.00005f;
            var scaled = Vector3.Distance(scale, Vector3.One) > 0.002f;
            if (!turned && !shifted && !scaled)
                continue;

            // Every face bone gets its own edit, so nothing has to be passed on there. The body is moved by animations all the time,
            // and only stays together if each bone takes the ones below it along.
            var propagate = _groups[i] != PoseGroup.Face && (turned || shifted);
            edits[Names[i]] = new PoseBoneEdit(shifted ? shift : Vector3.Zero, turned ? GizmoMath.ToSliders(turn, Vector3.Zero) : Vector3.Zero,
                scaled ? scale : Vector3.One, propagate);

            var old = now[i];
            now[i] = new BonePose(shifted ? goal.Position : old.Position, turned ? goal.Rotation : old.Rotation, scaled ? goal.Scale : old.Scale);
            if (!propagate)
                continue;

            var carry = Quaternion.Normalize(now[i].Rotation * Quaternion.Conjugate(old.Rotation));
            Array.Clear(below);
            below[i] = true;
            for (var j = i + 1; j < now.Length; j++)
            {
                if (_parents[j] < 0 || !below[_parents[j]])
                    continue;

                // Exactly as ModelBone.PropagateChildren does it, also where that is not what one would expect.
                below[j] = true;
                var offset = now[j].Position - now[i].Position;
                now[j] = now[j] with
                {
                    Position = now[i].Position - old.Position + now[i].Position + (turned ? Vector3.Transform(offset, carry) : offset),
                    Rotation = turned ? Quaternion.Normalize(carry * now[j].Rotation) : now[j].Rotation
                };
            }
        }

        return edits;
    }

    /// <summary>Everything there is to know about the pose, for a pose file.</summary>
    public Dictionary<string, BonePose> ToPose()
        => Enumerable.Range(0, Names.Length).Where(i => Names[i].Length > 0).ToDictionary(i => Names[i], i => _pose[i]);
}

/// <summary>Reads and writes .pose files, as used by Anamnesis, Brio and Ktisis.</summary>
public static class PoseFiles
{
    public static Dictionary<string, BonePose> Read(string text)
    {
        var bones = new Dictionary<string, BonePose>();
        if (JObject.Parse(text)["Bones"] is not JObject list)
            throw new InvalidDataException("There are no bones in this file.");

        foreach (var (name, value) in list)
        {
            if (value is not JObject bone || Numbers(bone["Rotation"], 4) is not { } r)
                continue;

            var p = Numbers(bone["Position"], 3) ?? [0f, 0f, 0f];
            var s = Numbers(bone["Scale"], 3) ?? [1f, 1f, 1f];
            var pose = new BonePose(new Vector3(p[0], p[1], p[2]), new Quaternion(r[0], r[1], r[2], r[3]), new Vector3(s[0], s[1], s[2]));
            if (pose.Scale == Vector3.Zero)
                pose = pose with { Scale = Vector3.One };
            if (pose.IsUsable)
                bones[name] = pose with { Rotation = Quaternion.Normalize(pose.Rotation) };
        }

        return bones.Count > 0 ? bones : throw new InvalidDataException("There are no bones with rotations in this file.");
    }

    private static float[]? Numbers(JToken? token, int count)
    {
        if (token is not { Type: JTokenType.String })
            return null;

        var parts = token.Value<string>()!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var numbers = new float[count];
        if (parts.Length != count)
            return null;

        for (var i = 0; i < count; i++)
        {
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]))
                return null;
        }

        return numbers;
    }

    public static string Write(IReadOnlyDictionary<string, BonePose> bones)
    {
        static string Text(params float[] numbers)
            => string.Join(", ", numbers.Select(n => n.ToString("R", CultureInfo.InvariantCulture)));

        var list = new JObject();
        foreach (var (name, b) in bones)
        {
            list[name] = new JObject
            {
                ["Position"] = Text(b.Position.X, b.Position.Y, b.Position.Z),
                ["Rotation"] = Text(b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W),
                ["Scale"] = Text(b.Scale.X, b.Scale.Y, b.Scale.Z)
            };
        }

        return new JObject { ["FileExtension"] = ".pose", ["TypeName"] = "Anamnesis Pose", ["FileVersion"] = 2, ["Bones"] = list }.ToString(Formatting.Indented);
    }
}
