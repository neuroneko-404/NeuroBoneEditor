using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Penumbra.GameData.Files;

namespace NeuroBoneEditor.Features;

/// <summary>The separate parts inside a model, such as the shorts and the tights of one leg item, and hiding them.</summary>
public static partial class ModelMeshLoader
{
    private static string PartId(int mesh, uint mask)
        => $"{mesh}.{mask:X}";

    private static string[] AttributesOf(MdlFile mdl, uint mask)
        => mdl.Attributes.Where((_, i) => i < 32 && (mask >> i & 1) != 0).ToArray();

    /// <summary>Pieces of a mesh that are switched by the same attributes belong together. The ranges count from the start of the mesh.</summary>
    private static List<(uint Mask, List<(long Start, long End)> Ranges)> PartsOf(MdlFile mdl, int meshIndex)
    {
        var mesh = mdl.Meshes[meshIndex];
        var parts = Enumerable.Range(mesh.SubMeshIndex, mesh.SubMeshCount).Where(s => s < mdl.SubMeshes.Length).Select(s => mdl.SubMeshes[s])
            .GroupBy(s => s.AttributeIndexMask)
            .Select(g => (g.Key, g.Select(s => ((long)s.IndexOffset - mesh.StartIndex, (long)s.IndexOffset - mesh.StartIndex + s.IndexCount)).ToList())).ToList();
        return parts.Count > 0 ? parts : [(0u, [(0L, (long)mesh.IndexCount)])];
    }

    private static string PartName(MdlFile mdl, int meshIndex, uint mask)
    {
        var attributes = AttributesOf(mdl, mask);
        var name = attributes.Length > 0
            ? string.Join(" ", attributes.Select(a => a.StartsWith("atrx_", StringComparison.OrdinalIgnoreCase) ? a[5..] : a.StartsWith("atr_", StringComparison.OrdinalIgnoreCase) ? a[4..] : a))
            : mdl.Meshes[meshIndex].MaterialIndex < mdl.Materials.Length
                ? Path.GetFileNameWithoutExtension(mdl.Materials[mdl.Meshes[meshIndex].MaterialIndex])
                : "part";
        return name.Replace('_', ' ').Trim();
    }

    private static IEnumerable<(string Name, int Corner, int Vertex)> ShapeChanges(MdlFile mdl, int meshIndex, int lod)
    {
        foreach (var shape in mdl.Shapes)
        {
            for (int s = shape.ShapeMeshStartIndex[lod]; s < Math.Min(shape.ShapeMeshStartIndex[lod] + shape.ShapeMeshCount[lod], mdl.ShapeMeshes.Length); s++)
            {
                var changes = mdl.ShapeMeshes[s];
                if (changes.MeshIndexOffset != mdl.Meshes[meshIndex].StartIndex)
                    continue;

                for (var c = (long)changes.ShapeValueOffset; c < Math.Min((long)changes.ShapeValueOffset + changes.ShapeValueCount, mdl.ShapeValues.Length); c++)
                    yield return (shape.ShapeName, mdl.ShapeValues[(int)c].BaseIndicesIndex, mdl.ShapeValues[(int)c].ReplacingVertexIndex);
            }
        }
    }

    /// <summary>A copy of a model in which some parts can not be seen. Everything else stays where it is.</summary>
    /// <param name="hidden">Names from <see cref="ViewerModelPart.PartNames"/>.</param>
    /// <returns>Null if it has none of these parts.</returns>
    public static byte[]? Hide(byte[] original, IReadOnlySet<string> hidden)
    {
        var mdl = new MdlFile(original);
        if (hidden.Count == 0 || !mdl.Valid)
            return null;

        var data = (byte[])mdl.RemainingData.Clone();
        var touched = false;
        for (var lod = 0; lod < Math.Min((int)mdl.LodCount, mdl.Lods.Length); lod++)
        {
            var info = mdl.Lods[lod];
            for (int m = info.MeshIndex; m < Math.Min(info.MeshIndex + info.MeshCount, mdl.Meshes.Length); m++)
            {
                var mesh = mdl.Meshes[m];
                foreach (var (mask, ranges) in PartsOf(mdl, m))
                {
                    if (!hidden.Contains(PartId(m - info.MeshIndex, mask)))
                        continue;

                    // Triangles with all corners in one spot are not drawn.
                    foreach (var (start, end) in ranges)
                    {
                        for (var i = Math.Max(0, start); i < Math.Min(end, mesh.IndexCount); i++)
                        {
                            var at = (long)mdl.IndexOffset[lod] + 2L * (mesh.StartIndex + i);
                            if (at + 2 <= data.Length)
                                (data[at], data[at + 1], touched) = (0, 0, true);
                        }
                    }

                    // The other shapes of the model would bring corners of them back.
                    foreach (var shape in mdl.Shapes)
                    {
                        for (int s = shape.ShapeMeshStartIndex[lod]; s < Math.Min(shape.ShapeMeshStartIndex[lod] + shape.ShapeMeshCount[lod], mdl.ShapeMeshes.Length); s++)
                        {
                            var changes = mdl.ShapeMeshes[s];
                            if (changes.MeshIndexOffset != mesh.StartIndex)
                                continue;

                            for (var c = (long)changes.ShapeValueOffset; c < Math.Min((long)changes.ShapeValueOffset + changes.ShapeValueCount, mdl.ShapeValues.Length); c++)
                            {
                                var change = mdl.ShapeValues[(int)c];
                                if (!ranges.Any(r => change.BaseIndicesIndex >= r.Start && change.BaseIndicesIndex < r.End))
                                    continue;

                                change.ReplacingVertexIndex = 0;
                                mdl.ShapeValues[(int)c] = change;
                            }
                        }
                    }
                }
            }
        }

        if (!touched)
            return null;

        mdl.RemainingData = data;
        return mdl.Write();
    }
}
