using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace NeuroBoneEditor.Features;

/// <summary>
/// Draws grey triangles into an image and remembers the depth of every pixel, so the nearest surface always wins.
/// Both sides of every triangle are drawn.
/// </summary>
public sealed class MeshRasterizer
{
    private uint[] _pixels = Array.Empty<uint>();
    private float[] _depths = Array.Empty<float>();

    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>The finished image: 4 bytes per pixel (red, green, blue, alpha).</summary>
    public ReadOnlySpan<byte> Pixels => MemoryMarshal.AsBytes(_pixels.AsSpan(0, Width * Height));

    /// <param name="meshes">Corners in pixels (Z is also in pixels, larger is nearer) and three indices per triangle.</param>
    public void Render(int width, int height, IReadOnlyList<(Vector3[] Corners, int[] Indices)> meshes)
    {
        Width = width;
        Height = height;
        if (_pixels.Length < width * height)
        {
            _pixels = new uint[width * height];
            _depths = new float[width * height];
        }

        // Each strip of the image belongs to one worker, so they never touch the same pixel.
        var strips = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        Parallel.For(0, strips, strip =>
        {
            var top = height * strip / strips;
            var bottom = height * (strip + 1) / strips;
            Array.Clear(_pixels, top * width, (bottom - top) * width);
            Array.Fill(_depths, float.NegativeInfinity, top * width, (bottom - top) * width);
            foreach (var (corners, indices) in meshes)
            {
                for (var t = 0; t + 2 < indices.Length; t += 3)
                    DrawTriangle(corners[indices[t]], corners[indices[t + 1]], corners[indices[t + 2]], top, bottom);
            }
        });
    }

    private void DrawTriangle(Vector3 a, Vector3 b, Vector3 c, int top, int bottom)
    {
        var low = Vector3.Min(a, Vector3.Min(b, c));
        var high = Vector3.Max(a, Vector3.Max(b, c));
        // Written so that broken (NaN) corners are skipped too.
        if (!(high.X >= 0f && low.X <= Width && high.Y >= top && low.Y <= bottom))
            return;

        var normal = Vector3.Cross(b - a, c - a);
        if (!(MathF.Abs(normal.Z) > 1e-6f))
            return;

        var minX = (int)MathF.Max(0f, MathF.Ceiling(low.X - 0.5f));
        var maxX = (int)MathF.Min(Width - 1f, MathF.Floor(high.X - 0.5f));
        var minY = (int)MathF.Max(top, MathF.Ceiling(low.Y - 0.5f));
        var maxY = (int)MathF.Min(bottom - 1f, MathF.Floor(high.Y - 0.5f));

        var shade = 0.30f + 0.70f * MathF.Abs(normal.Z) / normal.Length();
        var grey = (uint)(50f + shade * 170f);
        var color = 0xFF000000u | (Math.Min(255u, grey + 8u) << 16) | (grey << 8) | grey;

        // Edge values are all 0..1 inside the triangle, whichever way round its corners go.
        var inverse = 1f / normal.Z;
        var stepB = (c.Y - a.Y) * inverse;
        var stepC = -(b.Y - a.Y) * inverse;
        var stepDepth = stepB * (b.Z - a.Z) + stepC * (c.Z - a.Z);
        const float edge = -1e-4f;
        for (var y = minY; y <= maxY; y++)
        {
            var dx = minX + 0.5f - a.X;
            var dy = y + 0.5f - a.Y;
            var weightB = (dx * (c.Y - a.Y) - dy * (c.X - a.X)) * inverse;
            var weightC = (dy * (b.X - a.X) - dx * (b.Y - a.Y)) * inverse;
            var depth = a.Z + weightB * (b.Z - a.Z) + weightC * (c.Z - a.Z);
            var at = y * Width + minX;
            for (var x = minX; x <= maxX; x++, at++)
            {
                if (weightB >= edge && weightC >= edge && weightB + weightC <= 1f - edge && depth > _depths[at])
                {
                    _depths[at] = depth;
                    _pixels[at] = color;
                }

                weightB += stepB;
                weightC += stepC;
                depth += stepDepth;
            }
        }
    }
}
