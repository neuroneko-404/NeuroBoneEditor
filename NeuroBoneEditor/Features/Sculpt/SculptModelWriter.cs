using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Penumbra.GameData.Data;
using Penumbra.GameData.Enums;
using Penumbra.GameData.Files;

namespace NeuroBoneEditor.Features;

public static partial class ModelMeshLoader
{
    /// <param name="deformers">The steps that fit this model to the character's race, or null if it was made for that race.</param>
    /// <param name="clothes">Clothes can be turned any way, so their fabric follows the closest skin. Skin only follows skin that faces the same way.</param>
    /// <returns>Null if the sculpt does not touch this model.</returns>
    public static byte[]? Reshape(byte[] original, Sculpt.SculptField field, List<RacialDeformer>? deformers, IReadOnlyDictionary<string, string> boneParents, bool clothes)
    {
        var mdl = new MdlFile(original);
        if (!mdl.Valid)
            return null;

        var bytes = (byte[])original.Clone();
        var start = bytes.Length - mdl.RemainingData.Length;
        var touched = 0;
        var lods = Math.Min((int)mdl.LodCount, mdl.Lods.Length);
        for (var lod = 0; lod < lods; lod++)
        {
            var info = mdl.Lods[lod];
            var meshes = Enumerable.Range(info.MeshIndex, info.MeshCount)
                .Concat(Enumerable.Range(info.ShadowMeshIndex, info.ShadowMeshCount))
                .Where(m => m < mdl.Meshes.Length && m < mdl.VertexDeclarations.Length).Distinct();
            foreach (var m in meshes)
                touched += ReshapeMesh(mdl, m, lod, bytes, start, field, deformers, boneParents, clothes);
        }

        // Fitting to another race goes by the bones, so those stay as they are then.
        if (touched > 0 && deformers is not { Count: > 0 })
            FollowNewTail(mdl, bytes, start);
        return touched == 0 ? null : bytes;
    }

    /// <summary>Changes one mesh inside the bytes of a model. The size of the file stays the same: values are only written over.</summary>
    private static int ReshapeMesh(MdlFile mdl, int meshIndex, int lod, byte[] bytes, int start, Sculpt.SculptField field,
        List<RacialDeformer>? deformers, IReadOnlyDictionary<string, string> boneParents, bool clothes)
    {
        var mesh = mdl.Meshes[meshIndex];
        var data = mdl.RemainingData;
        int count = mesh.VertexCount;
        if (count == 0 || FindElement(mdl, meshIndex, MdlFile.VertexUsage.Position, lod) is not { } position
            || position.Type is not (MdlFile.VertexType.Half4 or MdlFile.VertexType.Single3 or MdlFile.VertexType.Single4)
            || !position.Fits(data, count))
            return 0;

        var places = new Vector3[count];
        for (var v = 0; v < count; v++)
            places[v] = ReadDirection(data, position.At(v), position.Type);

        // The sculpt is made on the model as fitted to the character's race, while the file has to stay as it was before fitting.
        // Fitting is the same small matrix for a whole spot, so trying three directions is enough to undo it.
        var fitted = places;
        Vector3[]? fitX = null, fitY = null, fitZ = null;
        var (starts, bones, weights) = (new List<int> { 0 }, new List<ushort>(), new List<float>());
        if (deformers != null)
            ReadInfluences(mdl, meshIndex, starts, bones, weights, lod);
        var rigged = mdl.Bones;

        Vector3[] Fit(Vector3 shift, List<RacialDeformer> steps)
        {
            var part = new ViewerModelPart
            {
                Positions = places.Select(p => p + shift).ToArray(), BoneNames = rigged,
                InfluenceStart = starts.ToArray(), InfluenceBones = bones.ToArray(), InfluenceWeights = weights.ToArray()
            };
            Refit(part, steps, boneParents);
            return part.Positions;
        }

        if (deformers != null)
            fitted = Fit(Vector3.Zero, deformers);

        if (deformers != null)
            (fitX, fitY, fitZ) = (Fit(Vector3.UnitX, deformers), Fit(Vector3.UnitY, deformers), Fit(Vector3.UnitZ, deformers));

        var directions = new[] { MdlFile.VertexUsage.Normal, MdlFile.VertexUsage.Tangent1, MdlFile.VertexUsage.Tangent2 }
            .Select(usage => FindElement(mdl, meshIndex, usage, lod)).Where(e => e is { } found && found.Fits(data, count)).Select(e => e!.Value).ToArray();
        var normals = FindElement(mdl, meshIndex, MdlFile.VertexUsage.Normal, lod) is { } n && n.Fits(data, count) ? n : (Element?)null;
        var ownSkin = mesh.MaterialIndex < mdl.Materials.Length && SkinRegex().IsMatch(mdl.Materials[mesh.MaterialIndex]);
        var skin = !clothes || ownSkin;

        var touched = 0;
        Parallel.For(0, count, v =>
        {
            Vector3? facing = null;
            if (skin && normals is { } normal && ReadDirection(data, normal.At(v), normal.Type) is var stored && stored.LengthSquared() > 0.25f)
                facing = stored;

            if (!field.Find(fitted[v], facing, out var offset, out var turn, ownSkin))
                return;

            if (fitX != null)
            {
                var (x, y, z) = (fitX[v] - fitted[v], fitY![v] - fitted[v], fitZ![v] - fitted[v]);
                var fit = new Matrix4x4(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, 0f, 0f, 0f, 1f);
                if (Matrix4x4.Invert(fit, out var back))
                    offset = Vector3.TransformNormal(offset, back);
            }

            var moved = places[v] + offset;
            if (!float.IsFinite(moved.LengthSquared()))
                return;

            WriteDirection(bytes, start + position.At(v), position.Type, moved);
            var angle = turn.Length();
            if (angle > 1e-4f)
            {
                var rotation = Quaternion.CreateFromAxisAngle(turn / angle, angle);
                foreach (var element in directions)
                {
                    var direction = ReadDirection(bytes, start + element.At(v), element.Type);
                    var length = direction.Length();

                    // Some models leave these empty or use them for something else.
                    if (length is not (> 0.7f and < 1.3f))
                        continue;

                    WriteDirection(bytes, start + element.At(v), element.Type, Vector3.Transform(direction, rotation));
                }
            }

            Interlocked.Increment(ref touched);
        });
        return touched;
    }

    private static Vector3 ReadDirection(byte[] data, int at, MdlFile.VertexType type)
        => type switch
        {
            MdlFile.VertexType.Half4 => new Vector3((float)BitConverter.ToHalf(data, at), (float)BitConverter.ToHalf(data, at + 2), (float)BitConverter.ToHalf(data, at + 4)),
            MdlFile.VertexType.Single3 or MdlFile.VertexType.Single4 => new Vector3(BitConverter.ToSingle(data, at), BitConverter.ToSingle(data, at + 4), BitConverter.ToSingle(data, at + 8)),
            MdlFile.VertexType.NByte4 => new Vector3(data[at], data[at + 1], data[at + 2]) * (2f / 255f) - Vector3.One,
            _ => Vector3.Zero
        };

    // Writes only the first three numbers. The fourth means something else and is left alone.
    private static void WriteDirection(byte[] data, int at, MdlFile.VertexType type, Vector3 value)
    {
        for (var i = 0; i < 3; i++)
        {
            switch (type)
            {
                case MdlFile.VertexType.Half4:
                    BitConverter.TryWriteBytes(data.AsSpan(at + 2 * i), (Half)value[i]);
                    break;
                case MdlFile.VertexType.Single3 or MdlFile.VertexType.Single4:
                    BitConverter.TryWriteBytes(data.AsSpan(at + 4 * i), value[i]);
                    break;
                case MdlFile.VertexType.NByte4:
                    data[at + i] = (byte)Math.Clamp(MathF.Round((value[i] + 1f) * 127.5f), 0f, 255f);
                    break;
            }
        }
    }
}
