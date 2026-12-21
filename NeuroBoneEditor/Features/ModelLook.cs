using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Penumbra.GameData.Files;
using Penumbra.GameData.Files.MaterialStructs;
using Penumbra.GameData.Structs;

namespace NeuroBoneEditor.Features;

/// <summary>The colors of a texture, to paint a model the way it looks in the game.</summary>
public sealed class Picture
{
    private const int Largest = 512;

    public readonly int Width;
    public readonly int Height;

    /// <summary>Red, green and blue from 0 to 1, row by row.</summary>
    private readonly Vector3[] _colors;

    public Picture(int width, int height, Vector3[] colors)
        => (Width, Height, _colors) = (width, height, colors);

    public static Picture Flat(Vector3 color)
        => new(1, 1, [color]);

    /// <summary>How much shows of each pixel, from 0 to 255, for see-through clothes. Null if it is solid.</summary>
    public byte[]? Opacity { get; private set; }

    private int _opacityWidth;
    private int _opacityHeight;

    public bool SeeThrough
        => Opacity != null;

    public Picture WithOpacity(int width, int height, byte[] opacity)
    {
        (Opacity, _opacityWidth, _opacityHeight) = (opacity, width, height);
        return this;
    }

    /// <summary>From 0 to 1. Wraps around, as the game does.</summary>
    public float OpacityAt(float u, float v)
    {
        if (Opacity == null)
            return 1f;

        u -= MathF.Floor(u);
        v -= MathF.Floor(v);
        var x = Math.Min(_opacityWidth - 1, (int)(u * _opacityWidth));
        var y = Math.Min(_opacityHeight - 1, (int)(v * _opacityHeight));
        return Opacity[y * _opacityWidth + x] / 255f;
    }

    /// <summary>Wraps around, as the game does.</summary>
    public Vector3 At(float u, float v)
    {
        u -= MathF.Floor(u);
        v -= MathF.Floor(v);
        var x = Math.Min(Width - 1, (int)(u * Width));
        var y = Math.Min(Height - 1, (int)(v * Height));
        return _colors[y * Width + x];
    }

    /// <summary>Makes a picture of every pixel of a texture, at most <see cref="Largest"/> wide.</summary>
    public static Picture Make(int width, int height, byte[] bgra, Func<byte, byte, byte, byte, Vector3> color)
    {
        var step = Math.Max(1, Math.Max(width, height) / Largest);
        var (w, h) = (Math.Max(1, width / step), Math.Max(1, height / step));
        var colors = new Vector3[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var at = (y * step * width + x * step) * 4;
                colors[y * w + x] = color(bgra[at + 2], bgra[at + 1], bgra[at], bgra[at + 3]);
            }
        }

        return new Picture(w, h, colors);
    }
}

/// <summary>The colors of the character itself, from 0 to 1, as they show on the screen.</summary>
public readonly record struct LookColors(Vector3 Skin, Vector3 Hair, Vector3 Highlight)
{
    public static readonly LookColors Default = new(new Vector3(0.93f, 0.80f, 0.72f), new Vector3(0.45f, 0.35f, 0.28f), new Vector3(0.55f, 0.45f, 0.38f));
}

/// <summary>
/// Paints models the way they look in the game: skin in its texture and your skin color, hair in your hair color,
/// and clothes in their textures or in the colors their material gives them. Without light effects, dyes or shine.
/// </summary>
public static class ModelLook
{
    /// <summary>Your colors in the game, as last seen. Set on the main thread of the game.</summary>
    public static LookColors Colors = LookColors.Default;

    /// <summary>Whether models are loaded with their colors. Reading all textures takes a moment, so only when a view shows them.</summary>
    public static bool Wanted;

    /// <param name="files">Every file the character uses: the file for each game path.</param>
    public static void Apply(ViewerModelPart part, string gamePath, IReadOnlyDictionary<string, string> files, Func<string, string, byte[]?> readFile)
    {
        byte[]? Read(string path)
            => readFile(files.GetValueOrDefault(path, path), path);

        Apply(part, name => Read(SeeThrough.MaterialPath(part, gamePath, files, name)), Read);
    }

    /// <param name="material">Reads the material of a name in the model.</param>
    /// <param name="read">Reads a texture by its game path.</param>
    public static void Apply(ViewerModelPart part, Func<string, byte[]?> material, Func<string, byte[]?> read)
    {
        var found = new Dictionary<int, Picture>();
        var colors = Colors;
        foreach (var (mesh, name) in part.Materials)
        {
            try
            {
                if (material(name) is { Length: > 0 } bytes && Find(bytes, read, colors, part.Group) is { } picture)
                    found[mesh] = picture;
            }
            catch (Exception)
            {
                // Then this one stays grey.
            }
        }

        // Hair and fur without a material that can be read still get the hair color.
        if (part.Group is "Hair" or "Tail" or "Ear")
        {
            foreach (var mesh in part.Meshes.Distinct().Where(m => !found.ContainsKey(m)))
                found[mesh] = Picture.Flat(colors.Hair);
        }

        part.Pictures = found.Count > 0 ? part.Meshes.Select(m => found.GetValueOrDefault(m)).ToArray() : null;
        part.HasSeeThroughColors = found.Values.Any(p => p.SeeThrough);
    }

    private static Picture? Find(byte[] material, Func<string, byte[]?> read, LookColors colors, string group)
    {
        var file = new MtrlFile(material);
        var shader = file.ShaderPackage.Name;

        Picture? Texture(uint sampler, Func<byte, byte, byte, byte, Vector3> color)
        {
            var at = Array.FindIndex(file.ShaderPackage.Samplers, s => s.SamplerId == sampler);
            if (at < 0 || file.ShaderPackage.Samplers[at].TextureIndex >= file.Textures.Length
             || read(file.Textures[file.ShaderPackage.Samplers[at].TextureIndex].Path) is not { } data
             || SeeThrough.DecodeAll(data) is not { } decoded)
                return null;

            return Picture.Make(decoded.Width, decoded.Height, decoded.Colors, color);
        }

        static Vector3 Plain(byte r, byte g, byte b)
            => new(r / 255f, g / 255f, b / 255f);

        switch (shader)
        {
            case "skin.shpk":
                // The skin texture is light, the game colors it with your skin color.
                return Texture(ShpkFile.DiffuseSamplerId, (r, g, b, _) => Plain(r, g, b) * colors.Skin) ?? Picture.Flat(colors.Skin);
            case "hair.shpk":
                return Picture.Flat(group == "Face" ? colors.Hair * 0.8f : colors.Hair);
            case "iris.shpk":
                return null;
        }

        if (!shader.StartsWith("character", StringComparison.Ordinal) && shader != "bg.shpk")
            return null;

        var picture = Clothes();
        if (picture == null)
            return null;

        // See-through clothes keep how much shows in the blue of their normal texture. Glass shows through everywhere.
        if (shader == "characterglass.shpk")
            return picture.WithOpacity(1, 1, [90]);

        if ((file.ShaderPackage.Flags & 0x10u) != 0)
        {
            var normal = Array.FindIndex(file.ShaderPackage.Samplers, s => s.SamplerId == ShpkFile.NormalSamplerId);
            if (normal >= 0 && file.ShaderPackage.Samplers[normal].TextureIndex < file.Textures.Length
             && read(file.Textures[file.ShaderPackage.Samplers[normal].TextureIndex].Path) is { } data && SeeThrough.DecodeAll(data) is { } decoded)
            {
                var shown = new byte[decoded.Width * decoded.Height];
                for (var i = 0; i < shown.Length; i++)
                    shown[i] = decoded.Colors[i * 4];
                if (shown.Any(s => s < 245))
                    return picture.WithOpacity(decoded.Width, decoded.Height, shown);
            }
        }

        return picture;

        Picture? Clothes()
        {
        // Older clothes have a texture with their colors.
        if (Texture(ShpkFile.DiffuseSamplerId, (r, g, b, _) => Plain(r, g, b)) is { } diffuse)
            return diffuse;

        // Newer clothes take their colors from rows of a table, which a texture points to.
        switch (file.Table)
        {
            case ColorTable table:
            {
                var rows = Enumerable.Range(0, ColorTable.NumRows).Select(i => Shown(table[i].DiffuseColor)).ToArray();
                return Texture(ShpkFile.IndexSamplerId, (r, g, _, _) =>
                {
                    var pair = Math.Clamp((int)MathF.Round(r / 17f), 0, rows.Length / 2 - 1);
                    return Vector3.Lerp(rows[pair * 2 + 1], rows[pair * 2], g / 255f);
                }) ?? Picture.Flat(rows[0]);
            }
            case LegacyColorTable legacy:
            {
                var rows = Enumerable.Range(0, LegacyColorTable.NumRows).Select(i => Shown(legacy[i].DiffuseColor)).ToArray();
                return Texture(ShpkFile.NormalSamplerId, (_, _, _, a) =>
                {
                    var place = Math.Clamp(a / 17f, 0f, rows.Length - 1);
                    var low = (int)MathF.Floor(place);
                    return Vector3.Lerp(rows[low], rows[Math.Min(rows.Length - 1, low + 1)], place - low);
                }) ?? Picture.Flat(rows[0]);
            }
        }

        return null;
        }
    }

    /// <summary>Tables keep colors squared. On the screen they are the root of that.</summary>
    private static Vector3 Shown(HalfColor color)
        => new(Root((float)color.Red), Root((float)color.Green), Root((float)color.Blue));

    private static float Root(float value)
        => MathF.Sqrt(Math.Clamp(value, 0f, 1f));
}
