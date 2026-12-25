using System.Globalization;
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

/// <summary>One bone of a template: what Customize+ calls position and rotation (in slider degrees).</summary>
public readonly record struct PoseBoneEdit(Vector3 Translation, Vector3 Rotation, bool Propagate);

/// <summary>Turns a .pose file of Anamnesis, Brio or Ktisis into the bone edits that put a character in that pose.</summary>
public static class PoseImport
{
    /// <summary>Reads the bones from a pose file. Throws with a simple explanation if it is no pose.</summary>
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
            var pose = new BonePose(new Vector3(p[0], p[1], p[2]), new Quaternion(r[0], r[1], r[2], r[3]), Vector3.One);
            if (pose.IsUsable)
                bones[name] = pose with { Rotation = Quaternion.Normalize(pose.Rotation) };
        }

        return bones;
    }

    /// <summary>Reads numbers with commas in between. Null if there are not as many as there should be.</summary>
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

    /// <summary>
    /// The edits are found by doing what the plugin itself does with edits, bone after bone, and always filling in what is still missing.
    /// </summary>
    /// <param name="nodes">The character as the game animates it, without any edits of this plugin.</param>
    /// <param name="groupOf">Which part of the body a bone belongs to. Bones without a part, such as clothing, are never changed.</param>
    /// <param name="facePlaces">Also take where face bones are, and not only how they are turned. Other bones always keep the length of this character's own limbs.</param>
    public static Dictionary<string, PoseBoneEdit> ToEdits(IReadOnlyList<BoneNode> nodes, IReadOnlyDictionary<string, BonePose> source,
        Func<string, PoseGroup> groupOf, PoseGroup chosen, bool facePlaces)
    {
        // The face and hair repeat a few body bones. One of each is enough, and it ties all the pieces together.
        var index = new Dictionary<string, int>();
        var names = new List<string>();
        var parents = new List<int>();
        var rest = new List<BonePose>();
        var live = new List<BonePose>();
        var place = new int[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node.Name.Length > 0 && index.TryGetValue(node.Name, out var known))
            {
                place[i] = known;
                continue;
            }

            place[i] = names.Count;
            if (node.Name.Length > 0)
                index[node.Name] = names.Count;
            names.Add(node.Name);
            parents.Add(node.Parent >= 0 && node.Parent < i ? place[node.Parent] : -1);
            var still = BonePose.From(node.Rest) is { IsUsable: true } r ? r : BonePose.Identity;
            rest.Add(still);
            live.Add(node.HasSkin && BonePose.From(node.Rest * node.Skin) is { IsUsable: true } l ? l : still);
        }

        var count = names.Count;
        var groups = names.Select(n => n.Length == 0 || n == "n_root" ? PoseGroup.None : groupOf(n)).ToArray();

        // The body is counted from how it stands now, as edits are added on top of the animation. A face blinks and hair swings,
        // so those are counted from how they are made.
        var now = new BonePose[count];
        var goal = new BonePose[count];
        for (var i = 0; i < count; i++)
        {
            var parent = parents[i];
            var swings = groups[i] is PoseGroup.Face or PoseGroup.Hair;
            now[i] = !swings ? live[i] : parent < 0 ? rest[i] : rest[i].From(rest[parent]).On(now[parent]);
            goal[i] = parent < 0 ? now[i] : now[i].From(now[parent]).On(goal[parent]);
            if ((groups[i] & chosen) == 0 || !source.TryGetValue(names[i], out var given))
                continue;

            // Seen from the bone it hangs on, so a turned head does not matter for the face.
            var above = parent;
            while (above >= 0 && (!source.ContainsKey(names[above]) || groups[above] == PoseGroup.None && names[above] != "n_root"))
                above = parents[above];

            var target = above < 0 ? given : given.From(source[names[above]]).On(goal[above]);
            goal[i] = goal[i] with
            {
                Position = facePlaces && groups[i] == PoseGroup.Face && above >= 0 ? target.Position : goal[i].Position,
                Rotation = Quaternion.Normalize(target.Rotation)
            };
        }

        var edits = new Dictionary<string, PoseBoneEdit>();
        var below = new bool[count];
        for (var i = 0; i < count; i++)
        {
            if ((groups[i] & chosen) == 0)
                continue;

            var parent = parents[i];
            var want = parent < 0 ? goal[i] : goal[i].From(goal[parent]).On(now[parent]);
            var turn = Quaternion.Normalize(Quaternion.Conjugate(now[i].Rotation) * want.Rotation);
            var shift = Vector3.Transform(want.Position - now[i].Position, Quaternion.Conjugate(want.Rotation));
            var turned = new Vector3(turn.X, turn.Y, turn.Z).Length() > 0.001f;
            var shifted = shift.Length() > 0.00005f;
            if (!turned && !shifted)
                continue;

            // Every face bone gets its own edit, so nothing has to be passed on there. The body is moved by animations all the time,
            // and only stays together if each bone takes the ones below it along.
            var propagate = groups[i] != PoseGroup.Face;
            edits[names[i]] = new PoseBoneEdit(shifted ? shift : Vector3.Zero, turned ? GizmoMath.ToSliders(turn, Vector3.Zero) : Vector3.Zero, propagate);

            var old = now[i];
            now[i] = old with { Position = shifted ? want.Position : old.Position, Rotation = turned ? want.Rotation : old.Rotation };
            if (!propagate)
                continue;

            var carry = Quaternion.Normalize(now[i].Rotation * Quaternion.Conjugate(old.Rotation));
            Array.Clear(below);
            below[i] = true;
            for (var j = i + 1; j < count; j++)
            {
                if (parents[j] < 0 || !below[parents[j]])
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
}
