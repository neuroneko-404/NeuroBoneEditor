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
    /// <param name="colors">A color (0 to 255) for every corner, blended across the triangles. Without it, everything is flat grey.</param>
    /// <param name="parts">The model of every mesh or null, to paint its eyes and leave out what is see-through on its textures.</param>
    public void Render(int width, int height, IReadOnlyList<(Vector3[] Corners, int[] Indices)> meshes, Vector3[]? colors = null, IReadOnlyList<ViewerModelPart?>? parts = null)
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
            for (var m = 0; m < meshes.Count; m++)
            {
                var (corners, indices) = meshes[m];
                var part = parts?[m];
                var eye = part?.Eyes;
                var (thin, places) = (part?.SeeThrough, part?.Texture);
                var shades = part != null && part.Shades.Length == corners.Length ? part.Shades : null;
                for (var t = 0; t + 2 < indices.Length; t += 3)
                {
                    var (a, b, c) = (indices[t], indices[t + 1], indices[t + 2]);
                    var light = shades == null ? default : new Vector3(shades[a], shades[b], shades[c]);
                    if (eye != null && eye[a].X + eye[b].X + eye[c].X is var known && !float.IsNaN(known))
                        DrawTriangle(corners[a], corners[b], corners[c], top, bottom, false, new Vector3(eye[a], 0f), new Vector3(eye[b], 0f), new Vector3(eye[c], 0f), true, light: light);
                    else if (thin?[a] is { } shown && places![a].X + places[b].X + places[c].X is var painted && !float.IsNaN(painted))
                        DrawTriangle(corners[a], corners[b], corners[c], top, bottom, false, new Vector3(places[a], 0f), new Vector3(places[b], 0f), new Vector3(places[c], 0f), false, shown, part!.Group == "Face" ? 0.4f : 0.8f, light);
                    else if (colors == null)
                        DrawTriangle(corners[a], corners[b], corners[c], top, bottom, light: light);
                    else
                        DrawTriangle(corners[a], corners[b], corners[c], top, bottom, true, colors[a], colors[b], colors[c]);
                }
            }
        });
    }

    /// <summary>The depth of the nearest surface at a pixel, or null if there is nothing there.</summary>
    public float? DepthAt(int x, int y)
        => x >= 0 && y >= 0 && x < Width && y < Height && _depths[y * Width + x] is var depth && float.IsFinite(depth) ? depth : null;

    private static uint Pack(Vector3 color)
    {
        color = Vector3.Clamp(color, Vector3.Zero, new Vector3(255f));
        return 0xFF000000u | ((uint)color.Z << 16) | ((uint)color.Y << 8) | (uint)color.X;
    }

    /// <summary>The white, iris and pupil, with the sizes they have on the eyes of the game.</summary>
    private static uint PaintEye(Vector3 place, float shade)
    {
        var fromMiddle = new Vector2(place.X - 0.5f, place.Y - 0.5f).Length();
        var dark = fromMiddle < 0.08f ? 0.22f : fromMiddle < 0.18f ? 0.62f : fromMiddle < 0.2f ? 0.4f : 1f;
        return Pack(new Vector3(50f + shade * 170f) * dark);
    }

    private void DrawTriangle(Vector3 a, Vector3 b, Vector3 c, int top, int bottom, bool colored = false, Vector3 colorA = default, Vector3 colorB = default, Vector3 colorC = default, bool eye = false, SeeThrough? thin = null, float dark = 1f, Vector3 light = default)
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
        var grey = (uint)((50f + shade * 170f) * dark);
        var color = 0xFF000000u | (Math.Min(255u, grey + 8u) << 16) | (grey << 8) | grey;
        var round = light != default;

        // Edge values are all 0..1 inside the triangle, whichever way round its corners go.
        var inverse = 1f / normal.Z;
        var stepB = (c.Y - a.Y) * inverse;
        var stepC = -(b.Y - a.Y) * inverse;
        var stepDepth = stepB * (b.Z - a.Z) + stepC * (c.Z - a.Z);
        var size = thin?.SizeFor(new Vector2(colorA.X, colorA.Y), new Vector2(colorB.X, colorB.Y), new Vector2(colorC.X, colorC.Y), MathF.Abs(normal.Z)) ?? 0;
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
                if (weightB >= edge && weightC >= edge && weightB + weightC <= 1f - edge && depth > _depths[at]
                    && (thin == null || thin.IsShown(size, colorA.X + (colorB.X - colorA.X) * weightB + (colorC.X - colorA.X) * weightC, colorA.Y + (colorB.Y - colorA.Y) * weightB + (colorC.Y - colorA.Y) * weightC)))
                {
                    _depths[at] = depth;
                    if (round)
                    {
                        shade = 0.30f + 0.70f * Math.Clamp(light.X + (light.Y - light.X) * weightB + (light.Z - light.X) * weightC, 0f, 1f);
                        grey = (uint)((50f + shade * 170f) * dark);
                        color = 0xFF000000u | (Math.Min(255u, grey + 8u) << 16) | (grey << 8) | grey;
                    }

                    _pixels[at] = eye ? PaintEye(colorA + (colorB - colorA) * weightB + (colorC - colorA) * weightC, shade) : colored ? Pack(colorA + (colorB - colorA) * weightB + (colorC - colorA) * weightC) : color;
                }

                weightB += stepB;
                weightC += stepC;
                depth += stepDepth;
            }
        }
    }
}
