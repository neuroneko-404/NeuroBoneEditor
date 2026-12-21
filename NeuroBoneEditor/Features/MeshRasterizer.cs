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
    /// <param name="tints">A color (0 to 1) to mix into every mesh, or zero to leave it grey.</param>
    /// <param name="facets">Show every triangle flat and with its edges, and without what is see-through.</param>
    /// <param name="look">Paint models in their colors in the game, where those are known.</param>
    public void Render(int width, int height, IReadOnlyList<(Vector3[] Corners, int[] Indices)> meshes, Vector3[]? colors = null, IReadOnlyList<ViewerModelPart?>? parts = null, IReadOnlyList<Vector3>? tints = null, bool facets = false, bool look = false)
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
            // Solid first, then what is see-through over it, so it shows what lies behind.
            for (var pass = 0; pass < (look ? 2 : 1); pass++)
            for (var m = 0; m < meshes.Count; m++)
            {
                var (corners, indices) = meshes[m];
                var part = parts?[m];
                if (pass == 1 && part?.HasSeeThroughColors != true)
                    continue;
                var eye = part?.Eyes;
                var tint = tints?[m] ?? default;
                var tones = part != null && part.Tones.Length == corners.Length ? part.Tones : null;
                var (thin, places) = (facets ? null : part?.SeeThrough, part?.Texture);
                // Strands of fur stand every way, also sideways to the view. Full light and shadow would turn short fur into dark speckles.
                var fur = part?.Group is "Ear" or "Tail";
                var shades = !facets && part != null && part.Shades.Length == corners.Length ? part.Shades : null;
                var pictures = look && !facets && part?.Pictures is { } inColor && inColor.Length == corners.Length && part.Texture.Length == corners.Length ? inColor : null;
                for (var t = 0; t + 2 < indices.Length; t += 3)
                {
                    var (a, b, c) = (indices[t], indices[t + 1], indices[t + 2]);
                    var light = shades == null ? default : new Vector3(shades[a], shades[b], shades[c]);
                    if (pictures?[a] is { } picture && places![a].X + places[b].X + places[c].X is var mapped && !float.IsNaN(mapped) && (eye == null || float.IsNaN(eye[a].X + eye[b].X + eye[c].X)))
                    {
                        if (pass == 0 || picture.SeeThrough)
                            DrawTriangle(corners[a], corners[b], corners[c], top, bottom, false, new Vector3(places[a], 0f), new Vector3(places[b], 0f), new Vector3(places[c], 0f), false, thin?[a], 1f, fur && light != default ? new Vector3(0.45f) + light * 0.55f : light, picture: picture, layer: pass);
                    }
                    else if (pass == 1)
                    {
                    }
                    else if (eye != null && eye[a].X + eye[b].X + eye[c].X is var known && !float.IsNaN(known))
                        DrawTriangle(corners[a], corners[b], corners[c], top, bottom, false, new Vector3(eye[a], 0f), new Vector3(eye[b], 0f), new Vector3(eye[c], 0f), true, light: light, tint: tint, lines: facets, toneA: tones?[a] ?? default, toneB: tones?[b] ?? default, toneC: tones?[c] ?? default);
                    else if (thin?[a] is { } shown && places![a].X + places[b].X + places[c].X is var painted && !float.IsNaN(painted))
                        DrawTriangle(corners[a], corners[b], corners[c], top, bottom, false, new Vector3(places[a], 0f), new Vector3(places[b], 0f), new Vector3(places[c], 0f), false, shown, part!.Group == "Face" ? 0.4f : 0.8f, fur && light != default ? new Vector3(0.45f) + light * 0.55f : light, tint, tones?[a] ?? default, tones?[b] ?? default, tones?[c] ?? default);
                    else if (tones != null)
                        DrawTriangle(corners[a], corners[b], corners[c], top, bottom, light: light, toneA: tones[a], toneB: tones[b], toneC: tones[c], lines: facets);
                    else if (colors == null)
                        DrawTriangle(corners[a], corners[b], corners[c], top, bottom, light: light, tint: tint, lines: facets);
                    else if (facets && (colors[a] + colors[b] + colors[c]) / 3f is var flat)
                        DrawTriangle(corners[a], corners[b], corners[c], top, bottom, true, flat, flat, flat, lines: true);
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
    private static uint PaintEye(Vector3 place, float shade, Vector3 tint)
    {
        var fromMiddle = new Vector2(place.X - 0.5f, place.Y - 0.5f).Length();
        var dark = fromMiddle < 0.08f ? 0.22f : fromMiddle < 0.18f ? 0.62f : fromMiddle < 0.2f ? 0.4f : 1f;
        return Pack(new Vector3(50f + shade * 170f) * dark * (tint == default ? Vector3.One : tint));
    }

    private static uint Grey(float shade, float dark, Vector3 tint)
    {
        var grey = (uint)((50f + shade * 170f) * dark);
        return tint == default ? 0xFF000000u | (Math.Min(255u, grey + 8u) << 16) | (grey << 8) | grey : Pack(tint * grey);
    }

    private void DrawTriangle(Vector3 a, Vector3 b, Vector3 c, int top, int bottom, bool colored = false, Vector3 colorA = default, Vector3 colorB = default, Vector3 colorC = default, bool eye = false, SeeThrough? thin = null, float dark = 1f, Vector3 light = default, Vector3 tint = default, Vector3 toneA = default, Vector3 toneB = default, Vector3 toneC = default, bool lines = false, Picture? picture = null, int layer = 0)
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
        var color = Grey(shade, dark, tint);
        var round = light != default;
        var toned = toneA != default;

        // Edge values are all 0..1 inside the triangle, whichever way round its corners go.
        var inverse = 1f / normal.Z;
        var stepB = (c.Y - a.Y) * inverse;
        var stepC = -(b.Y - a.Y) * inverse;
        var stepDepth = stepB * (b.Z - a.Z) + stepC * (c.Z - a.Z);
        var size = thin?.SizeFor(new Vector2(colorA.X, colorA.Y), new Vector2(colorB.X, colorB.Y), new Vector2(colorC.X, colorC.Y), MathF.Abs(normal.Z)) ?? 0;
        const float edge = -1e-4f;

        // How many pixels it is from each side to the opposite corner. Lines on tiny triangles would only make everything dark.
        var tallB = 1f / new Vector2(stepB, (c.X - a.X) * inverse).Length();
        var tallC = 1f / new Vector2(stepC, (b.X - a.X) * inverse).Length();
        var tallA = 1f / new Vector2(stepB + stepC, (c.X - b.X) * inverse).Length();
        lines &= MathF.Min(tallA, MathF.Min(tallB, tallC)) > 5f;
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
                    // See-through pixels wait for the second round, and then do not hide what comes behind them.
                    var shows = picture?.OpacityAt(colorA.X + (colorB.X - colorA.X) * weightB + (colorC.X - colorA.X) * weightC, colorA.Y + (colorB.Y - colorA.Y) * weightB + (colorC.Y - colorA.Y) * weightC) ?? 1f;
                    var solid = shows > 0.97f;
                    if (solid == (layer == 1) || shows < 0.02f)
                    {
                        weightB += stepB;
                        weightC += stepC;
                        depth += stepDepth;
                        continue;
                    }

                    if (solid)
                        _depths[at] = depth;
                    if (round)
                    {
                        shade = 0.30f + 0.70f * Math.Clamp(light.X + (light.Y - light.X) * weightB + (light.Z - light.X) * weightC, 0f, 1f);
                        color = Grey(shade, dark, tint);
                    }

                    if (toned)
                    {
                        // As bright as the colored corners of the other meshes, so both fit together.
                        tint = toneA + (toneB - toneA) * weightB + (toneC - toneA) * weightC;
                        color = Pack(tint * (60f + 165f * (shade - 0.30f) / 0.70f) * dark);
                    }

                    if (picture != null)
                    {
                        // The colors as in the game, with soft light so the shape still shows.
                        var seen = picture.At(colorA.X + (colorB.X - colorA.X) * weightB + (colorC.X - colorA.X) * weightC, colorA.Y + (colorB.Y - colorA.Y) * weightB + (colorC.Y - colorA.Y) * weightC);
                        var lit = seen * (255f * (0.45f + 0.55f * (shade - 0.30f) / 0.70f));
                        if (!solid)
                        {
                            // Over what lies behind it. Where nothing is behind, the studio box shows through, so it stays see-through there.
                            var under = _pixels[at];
                            var behind = (under >> 24) / 255f;
                            var all = MathF.Max(shows + behind * (1f - shows), 1e-4f);
                            lit = (lit * shows + new Vector3(under & 0xFF, under >> 8 & 0xFF, under >> 16 & 0xFF) * (behind * (1f - shows))) / all;
                            _pixels[at] = Pack(lit) & 0x00FFFFFFu | (uint)Math.Clamp(all * 255f + 0.5f, 0f, 255f) << 24;
                        }
                        else
                            _pixels[at] = Pack(lit);
                        weightB += stepB;
                        weightC += stepC;
                        depth += stepDepth;
                        continue;
                    }

                    _pixels[at] = eye ? PaintEye(colorA + (colorB - colorA) * weightB + (colorC - colorA) * weightC, shade, tint) : colored ? Pack(colorA + (colorB - colorA) * weightB + (colorC - colorA) * weightC) : color;
                    if (lines && MathF.Min(weightB * tallB, MathF.Min(weightC * tallC, (1f - weightB - weightC) * tallA)) < 0.6f)
                        _pixels[at] = 0xFF000000u | (_pixels[at] >> 1 & 0x7F7F7Fu) + (_pixels[at] >> 2 & 0x3F3F3Fu);
                }

                weightB += stepB;
                weightC += stepC;
                depth += stepDepth;
            }
        }
    }
}
