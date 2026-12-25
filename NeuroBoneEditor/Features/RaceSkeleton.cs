using System.Buffers.Binary;
using System.Text;

namespace NeuroBoneEditor.Features;

/// <summary>
/// The bones of any race, read from the skeleton files of the game or of a mod. So a look can be shown on another race than the one you play now.
/// It only reads bytes, and never uses the memory of the game.
/// </summary>
public static class RaceSkeleton
{
    /// <summary>The bones of a skeleton file: name, number of the parent or -1, and the place next to the parent.</summary>
    public sealed record Bones(string[] Names, int[] Parents, Matrix4x4[] Places);

    /// <summary>The body, face, hair and what the hat and top add (such as loose cords) together, standing in the pose the models were made in. Empty if there is no skeleton for this race.</summary>
    /// <param name="read">Reads a file of the game or of a mod, by game path. Null if it is not there.</param>
    /// <param name="changed">Which extra bones a mod gives to a "Face", "Hair", "Head" (a hat) or "Body" (a top) with this number. Null if no mod does.</param>
    public static List<BoneNode> Nodes(Func<string, byte[]?> read, ushort race, int face, int hair, Func<string, int, int?>? changed = null, int hat = 0, int top = 0)
    {
        var nodes = new List<BoneNode>();
        // As in the game: bones that are in more than one of them are where the body has them.
        var shared = new Dictionary<string, Matrix4x4>();
        Add($"chara/human/c{race:D4}/skeleton/base/b0001/skl_c{race:D4}b0001.sklb");
        if (nodes.Count == 0)
            return nodes;

        if ((changed?.Invoke("Face", face) ?? Extra("chara/xls/charadb/faceskeletontemplate.est", face)) is > 0 and var f)
            Add($"chara/human/c{race:D4}/skeleton/face/f{f:D4}/skl_c{race:D4}f{f:D4}.sklb");
        if ((changed?.Invoke("Hair", hair) ?? Extra("chara/xls/charadb/hairskeletontemplate.est", hair)) is > 0 and var h)
            Add($"chara/human/c{race:D4}/skeleton/hair/h{h:D4}/skl_c{race:D4}h{h:D4}.sklb");
        if (hat > 0 && (changed?.Invoke("Head", hat) ?? Extra("chara/xls/charadb/extra_met.est", hat)) is > 0 and var m)
            Add($"chara/human/c{race:D4}/skeleton/met/m{m:D4}/skl_c{race:D4}m{m:D4}.sklb");
        if (top > 0 && (changed?.Invoke("Body", top) ?? Extra("chara/xls/charadb/extra_top.est", top)) is > 0 and var t)
            Add($"chara/human/c{race:D4}/skeleton/top/t{t:D4}/skl_c{race:D4}t{t:D4}.sklb");
        return nodes;

        int Extra(string table, int id)
            => read(table) is { } bytes ? ExtraSkeleton(bytes, race, id) : 0;

        void Add(string path)
        {
            if (read(path) is not { } bytes || Read(bytes) is not { } bones)
                return;

            var offset = nodes.Count;
            var rest = new Matrix4x4[bones.Names.Length];
            for (var i = 0; i < rest.Length; i++)
            {
                var parent = bones.Parents[i] >= 0 && bones.Parents[i] < i ? bones.Parents[i] : -1;
                rest[i] = parent >= 0 ? bones.Places[i] * rest[parent] : bones.Places[i];
                if (bones.Names[i].Length > 0 && !shared.TryAdd(bones.Names[i], rest[i]))
                    rest[i] = shared[bones.Names[i]];
                nodes.Add(new BoneNode(bones.Names[i], parent >= 0 ? offset + parent : -1, rest[i].Translation, rest[i], Matrix4x4.Identity, true));
            }
        }
    }

    // What the extra bones of body mods are part of, by a piece of their name. The rest goes by distance.
    private static readonly (string Piece, string Bone)[] PartOf =
    [
        ("_asi_", "j_asi_e"), ("daitai", "j_asi_a"), ("shiri", "j_kosi"), ("koumon", "j_kosi"), ("inshin", "j_kosi"), ("fukubu", "j_sebo_a"), ("mune", "j_mune"), ("nitoukin", "j_ude_a")
    ];

    /// <summary>
    /// Clothes can use bones that the skeleton does not have, such as toes or jiggle bones of a mod that is not on.
    /// Those pieces follow the nearest bone of their side of the body then, and do not stay behind when a leg moves.
    /// </summary>
    public static void ReplaceMissing(ViewerModelPart part, IReadOnlyList<BoneNode> nodes)
    {
        // Hair and faces follow the head without this.
        if (part.Group is "Face" or "Hair" or "Ear")
            return;

        var known = nodes.Select(n => n.Name).ToHashSet();
        // What a hat lacks belongs to the head. By distance, its cords would hang on the arms and chest and fly along with those.
        if (part.Label.EndsWith("_met.mdl", StringComparison.OrdinalIgnoreCase) && known.Contains("j_kao"))
        {
            part.BoneNames = part.BoneNames.Select(n => known.Contains(n) ? n : "j_kao").ToArray();
            return;
        }

        var middles = new Dictionary<int, (Vector3 Sum, float Weight)>();
        for (var v = 0; v < part.Positions.Length; v++)
        for (var i = part.InfluenceStart[v]; i < part.InfluenceStart[v + 1]; i++)
        {
            var bone = part.InfluenceBones[i];
            if (known.Contains(part.BoneNames[bone]))
                continue;

            var (sum, weight) = middles.GetValueOrDefault(bone);
            middles[bone] = (sum + part.Positions[v] * part.InfluenceWeights[i], weight + part.InfluenceWeights[i]);
        }

        if (middles.Count == 0)
            return;

        // Not the places where weapons hang, and not skirts or hair, which do not move with the leg or arm next to them.
        var body = nodes.Where(n => n.Name.StartsWith(part.Group == "Tail" ? "n_sippo" : "j_", StringComparison.Ordinal)
            && !((string[])["buki", "j_f_", "j_sk_", "j_ex_", "kami"]).Any(p => n.Name.Contains(p, StringComparison.Ordinal))).ToList();
        var names = part.BoneNames.ToArray();
        foreach (var (bone, (sum, weight)) in middles)
        {
            var (name, middle) = (names[bone], sum / MathF.Max(weight, 1e-6f));
            var side = name.EndsWith("_l", StringComparison.Ordinal) ? "_l" : name.EndsWith("_r", StringComparison.Ordinal) ? "_r" : string.Empty;
            if (name.StartsWith("iv_", StringComparison.Ordinal) || name.StartsWith("ya_", StringComparison.Ordinal))
            {
                var bones = PartOf.Where(p => name.Contains(p.Piece, StringComparison.Ordinal)).Select(p => p.Bone).ToList();
                if (bones.Count > 0 && (known.Contains(bones[0] + side) ? bones[0] + side : known.Contains(bones[0]) ? bones[0] : null) is { } whole)
                {
                    names[bone] = whole;
                    continue;
                }
            }

            var other = side switch { "_l" => "_r", "_r" => "_l", _ => null };
            var near = body.Where(n => other == null || !n.Name.EndsWith(other, StringComparison.Ordinal))
                .Select(n => (n.Name, Far: Vector3.DistanceSquared(n.Rest.Translation, middle))).DefaultIfEmpty((name, 0f)).MinBy(n => n.Item2);
            names[bone] = near.Item1;
        }

        part.BoneNames = names;
    }

    /// <summary>Which extra skeleton a face or hairstyle uses, from the table of the game. 0 if it has none.</summary>
    internal static int ExtraSkeleton(ReadOnlySpan<byte> table, ushort race, int id)
    {
        if (table.Length < 4)
            return 0;

        var count = BinaryPrimitives.ReadInt32LittleEndian(table);
        if (count < 0 || 4 + 6L * count > table.Length)
            return 0;

        // First all faces or hairstyles with their race, then the skeleton of each.
        for (var i = 0; i < count; i++)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(table[(4 + 4 * i)..]) == id && BinaryPrimitives.ReadUInt16LittleEndian(table[(6 + 4 * i)..]) == race)
                return BinaryPrimitives.ReadUInt16LittleEndian(table[(4 + 4 * count + 2 * i)..]);
        }

        return 0;
    }

    /// <summary>Reads a skeleton file. Null if it is broken, or saved in a way that is not known here.</summary>
    public static Bones? Read(byte[] file)
    {
        try
        {
            var start = file.AsSpan().IndexOf((ReadOnlySpan<byte>)[0x1E, 0x0D, 0xB0, 0xCA, 0xCE, 0xFA, 0x11, 0xD0]);
            return start < 0 ? null : new TagFile(file, start + 8).Skeleton();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Havok's own way to save things: first it says what kinds of things there are and which fields they have, and then the things themselves.
    /// Numbers take as few bytes as they need, and every text is only written once.
    /// </summary>
    private sealed class TagFile
    {
        private sealed record Field(string Name, int Kind, int Size, string Class);
        private sealed record Class(string Name, int Parent, List<Field> Fields);

        private const int IsList = 0x10;
        private const int IsTuple = 0x20;
        private const int MostItems = 1 << 20;

        private readonly byte[] _file;
        private int _at;
        private readonly List<Class> _classes = [new(string.Empty, 0, [])];
        private readonly List<string> _texts = ["string", string.Empty];
        private readonly List<Dictionary<string, object?>?> _things = [null];

        /// <summary>Reads a whole file: first the list of kinds of things, then the things themselves.</summary>
        public TagFile(byte[] file, int at)
        {
            (_file, _at) = (file, at);
            while (true)
            {
                switch (Number())
                {
                    case 1:
                        if (Number() > 3)
                        {
                            Text();
                            _at += 6;
                        }

                        break;
                    case 2:
                        var name = Text();
                        Number();
                        var parent = Number();
                        var fields = new List<Field>();
                        for (var i = Number(); i > 0; i--)
                        {
                            var field = Text();
                            var kind = Number();
                            var size = (kind & IsTuple) != 0 ? Number() : 0;
                            fields.Add(new Field(field, kind, size, (kind & 15) is 8 or 9 ? Text() : string.Empty));
                        }

                        _classes.Add(new Class(name, parent, fields));
                        break;
                    case 3 or 4:
                        var place = _things.Count;
                        _things.Add(null);
                        _things[place] = Thing(_classes[Number()]);
                        break;
                    case 7:
                        return;
                    default:
                        throw new InvalidDataException("Unknown part in a skeleton file");
                }
            }
        }

        /// <summary>The first skeleton in the file is the one of the character. Any others are only for converting movements.</summary>
        public Bones? Skeleton()
        {
            var container = _things.FirstOrDefault(t => t != null && t.ContainsKey("skeletons") && t.ContainsKey("animations") || t?.GetValueOrDefault("skeletons") is object?[] { Length: > 0 });
            if (container?["skeletons"] is not object?[] { Length: > 0 } list || list[0] is not int number || _things[number] is not { } skeleton
             || skeleton["bones"] is not object?[] bones || skeleton["parentIndices"] is not object?[] parents || skeleton["referencePose"] is not object?[] places
             || parents.Length < bones.Length || places.Length < bones.Length)
                return null;

            return new Bones(bones.Select(b => (b as Dictionary<string, object?>)?.GetValueOrDefault("name") as string ?? string.Empty).ToArray(),
                parents.Take(bones.Length).Select(p => (int)p!).ToArray(), places.Take(bones.Length).Select(p => Place((float[])p!)).ToArray());
        }

        /// <summary>Four numbers each for the place, the turn and the size.</summary>
        private static Matrix4x4 Place(float[] n)
            => Matrix4x4.CreateScale(n[8], n[9], n[10]) * Matrix4x4.CreateFromQuaternion(new Quaternion(n[4], n[5], n[6], n[7])) * Matrix4x4.CreateTranslation(n[0], n[1], n[2]);

        /// <summary>Reads a whole number. Small ones take fewer bytes: every byte tells whether another one follows.</summary>
        private int Number()
        {
            int part = _file[_at++];
            var (value, negative) = ((part & 0x7F) >> 1, (part & 1) != 0);
            for (var shift = 6; (part & 0x80) != 0; shift += 7)
            {
                part = _file[_at++];
                value |= (part & 0x7F) << shift;
            }

            return negative ? -value : value;
        }

        private int Count()
            => Number() is >= 0 and <= MostItems and var count ? count : throw new InvalidDataException("Too many things in a skeleton file");

        /// <summary>Reads a text. One that was used before is only saved as its number.</summary>
        private string Text()
        {
            var length = Number();
            if (length < 0)
                return _texts[-length];
            if (length == 0)
                return string.Empty;

            var text = Encoding.Latin1.GetString(_file, _at, length);
            _at += length;
            _texts.Add(text);
            return text;
        }

        private float[] Floats(int count)
        {
            var numbers = new float[count];
            for (var i = 0; i < count; i++, _at += 4)
                numbers[i] = BinaryPrimitives.ReadSingleLittleEndian(_file.AsSpan(_at));
            return numbers;
        }

        private List<Field> FieldsOf(Class of)
            => of.Parent > 0 ? [.. FieldsOf(_classes[of.Parent]), .. of.Fields] : of.Fields;

        private Class ClassOf(Field field)
            => _classes.First(c => c.Name == field.Class);

        /// <summary>One bit for each field: whether it is written, or left at nothing.</summary>
        private bool[] Written(int count)
        {
            var bits = new bool[count];
            for (var i = 0; i < count; i++)
                bits[i] = (_file[_at + i / 8] >> i % 8 & 1) != 0;
            _at += (count + 7) / 8;
            return bits;
        }

        /// <summary>Reads one thing with all its values. Things can point to each other.</summary>
        private Dictionary<string, object?> Thing(Class of)
        {
            var fields = FieldsOf(of);
            var written = Written(fields.Count);
            var thing = new Dictionary<string, object?>();
            for (var i = 0; i < fields.Count; i++)
            {
                if (written[i])
                    thing[fields[i].Name] = Value(fields[i]);
            }

            return thing;
        }

        /// <summary>Reads one value, in the way its kind is saved.</summary>
        private object? Value(Field field)
        {
            if ((field.Kind & IsList) != 0)
                return Items(field, Count());
            if ((field.Kind & IsTuple) != 0)
                return Items(field, field.Size);

            return (field.Kind & 15) switch
            {
                1 => (int)_file[_at++],
                2 or 8 => Number(),
                3 => Floats(1)[0],
                >= 4 and <= 7 and var kind => Floats(4 * (kind - 3)),
                9 => Thing(ClassOf(field)),
                10 => Text(),
                _ => throw new InvalidDataException("Unknown field in a skeleton file"),
            };
        }

        /// <summary>A list is written field by field: first the first field of all things in it, then the second of all, and so on.</summary>
        private object?[] Items(Field field, int count)
        {
            var items = new object?[count];
            switch (field.Kind & 15)
            {
                case 2:
                    // How many bytes each number takes in the game.
                    Number();
                    goto case 8;
                case 8:
                    for (var i = 0; i < count; i++)
                        items[i] = Number();
                    return items;
                case 9:
                    var fields = FieldsOf(ClassOf(field));
                    var written = Written(fields.Count);
                    var things = items.Select(_ => new Dictionary<string, object?>()).ToArray();
                    for (var f = 0; f < fields.Count; f++)
                    {
                        if (!written[f])
                            continue;

                        var single = (fields[f].Kind & (IsList | IsTuple)) == 0;
                        var values = single ? Items(fields[f], count) : null;
                        for (var i = 0; i < count; i++)
                            things[i][fields[f].Name] = single ? values![i] : Value(fields[f]);
                    }

                    return things;
                default:
                    for (var i = 0; i < count; i++)
                        items[i] = Value(field with { Kind = field.Kind & 15 });
                    return items;
            }
        }
    }
}
