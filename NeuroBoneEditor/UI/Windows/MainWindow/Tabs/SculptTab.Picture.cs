using System.Diagnostics;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Features.Sculpt;
using NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>
/// The picture of the body. It is drawn in the background, because the game waits for everything a window does itself.
/// The window copies what is to be drawn into a <see cref="Scene"/>, goes on with the last picture, and takes the new one once it is done.
/// </summary>
public sealed partial class SculptTab
{
    /// <summary>A finished picture, with the depth of every pixel to find what the mouse points at.</summary>
    private sealed class Canvas
    {
        public readonly MeshRasterizer Rasterizer = new();
        public IDalamudTextureWrap? Image;
        public Matrix4x4 View;

        /// <summary>The pose and bone edits in this picture, if any, and where they put every spot of the mesh.</summary>
        public StillPose? Still;
        public SculptMesh? Of;
        public Vector3[] Places = [];
        public Vector3[] Normals = [];

        /// <summary>How many pixels the picture has for each one on the screen. Fewer during a stroke, so the skin keeps up with the mouse.</summary>
        public float Detail = 1f;
    }

    /// <summary>A copy of places that change while brushes are used. Only copied again when they did.</summary>
    private sealed class Copied
    {
        public Vector3[] Places = [];
        public Vector3[] Normals = [];
        public Vector3[] Offsets = [];
        private (object? Of, int Version) _state;

        public Copied Take(SculptMesh mesh)
        {
            if (IsNew(mesh, mesh.Version, mesh.Base.Length))
            {
                if (Offsets.Length != Places.Length)
                    Offsets = new Vector3[Places.Length];
                mesh.CopyTo(Places, Normals, Offsets);
            }

            return this;
        }

        /// <summary>The body without the sculpt.</summary>
        public Copied TakeUntouched(SculptMesh mesh)
        {
            if (IsNew(mesh, -1, mesh.Base.Length))
            {
                Offsets = new Vector3[Places.Length];
                for (var v = 0; v < Places.Length; v++)
                    (Places[v], Normals[v]) = (mesh.Base[v], mesh.BaseNormals[v]);
            }

            return this;
        }

        private bool IsNew(object of, int version, int count)
        {
            if (_state == (of, version))
                return false;

            _state = (of, version);
            if (Places.Length != count)
                (Places, Normals) = (new Vector3[count], new Vector3[count]);
            return true;
        }
    }

    /// <summary>Everything a picture is made of. Nothing in here changes while it is drawn.</summary>
    private sealed record Scene(SculptMesh Mesh, Copied Body, int Width, int Height, float Detail, Matrix4x4 View, Vector3 ToViewer)
    {
        public Vector3? Brush { get; init; }
        public Vector3? BrushFacing { get; init; }
        public float Radius { get; init; }
        public bool Mirror { get; init; }
        public SculptGroup Shown { get; init; }
        public required HashSet<(SculptGroup, string)> HiddenBits { get; init; }
        public bool ShowChanges { get; init; }
        public bool AnyLit { get; init; }
        public SculptGroup LitBody { get; init; }
        public int LitBit { get; init; }
        public bool[]? Picked { get; init; }
        public int[]? Pointed { get; init; }
        public int Look { get; init; }
        public bool Protecting { get; init; }
        public StillPose? Still { get; init; }
        public bool InColor { get; init; }
    }

    // The real colors of the body, when the previews are in full color. The body is grey until they are there.
    private readonly BodyColors _real;
    private readonly ViewerSeams _seams = new();
    private List<ViewerModelPart> _colorParts = [];
    private SculptMesh? _colorOf;

    // The picture that is shown, and the one that is drawn next. The window only touches the first one, the background only the second.
    private Canvas _canvas = new();
    private Canvas _nextCanvas = new();
    private Task? _drawing;
    private int _askedKey;
    private long _askedAt;

    /// <summary>One picture for every frame up to this many a second. More are not seen, and only take power from the game.</summary>
    private const int MaxPictures = 100;

    // Used by the window, and only while nothing is being drawn.
    private Copied _bodyCopy = new();
    private Copied _untouchedCopy = new();

    // Used in the background only.
    private Vector3[] _corners = [];
    private Vector3[] _colors = [];
    private float[] _glow = [];
    private float[] _glowMirror = [];
    private readonly List<(Vector3[], int[])> _drawn = new();

    // Lashes, eyes and fur are drawn with their textures. For each model which triangles those are, and all others.
    private readonly List<ViewerModelPart?> _looks = new();
    private (SculptMesh?, int) _splitFor;
    private (int[] Own, int[] Joined, int[] Whole)[] _split = [];

    /// <summary>Shows the picture that was drawn in the background, if it is done.</summary>
    private void TakePicture()
    {
        if (_drawing is not { IsCompleted: true } done)
            return;

        _drawing = null;
        // Throws what went wrong while drawing, so the view can tell it.
        done.GetAwaiter().GetResult();
        (_canvas, _nextCanvas) = (_nextCanvas, _canvas);
        _nextCanvas.Image?.Dispose();
        _nextCanvas.Image = null;
    }

    /// <summary>
    /// The window is closed: saves what is left and lets go of the body and the pictures. Only the saves stay.
    /// Everything is loaded again when the window opens.
    /// </summary>
    /// <returns>False if it is still busy, so try again later.</returns>
    public bool Rest()
    {
        FinishStroke();
        SaveBrushSize(true);
        // What was loaded but not looked at is just loaded again.
        if (_loaded != null)
            (_loaded, _loading) = (null, false);
        if (_opening is { Found.IsCompleted: true })
            (_opening, _loading) = (null, false);
        if (_loading || _drawing is { IsCompleted: false })
            return false;

        DisposePictures();
        (_canvas, _nextCanvas, _drawing, _bodyCopy) = (new Canvas(), new Canvas(), null, new Copied());
        _untouchedCopy = new Copied();
        _drawn.Clear();
        _looks.Clear();
        (_corners, _colors, _glow, _glowMirror) = ([], [], [], []);
        (_split, _splitFor) = ([], default);
        // The colors of a body that is not kept any more.
        (_colorParts, _colorOf) = ([], null);

        (_mesh, _preparedWith, _still, _shownFrom, _sources) = (null, null, null, null, null);
        LetGo();
        _guide.Forget();
        (_spot, _litBit, _lit) = (-1, -1, SculptGroup.None);
        (_nextTry, _drawFailed) = (0, false);
        _watch.Reset();
        return true;
    }

    /// <summary>Waits until the picture that is being drawn is done, before its memory is given back.</summary>
    private void DisposePictures()
    {
        try
        {
            _drawing?.Wait(3000);
        }
        catch (Exception)
        {
            // It does not matter any more.
        }

        _canvas.Image?.Dispose();
        _nextCanvas.Image?.Dispose();
        (_canvas.Image, _nextCanvas.Image) = (null, null);
    }

    /// <summary>Starts a new picture when something in it changed, unless one is still being drawn. The next frame asks again.</summary>
    private bool _askedFine;

    /// <summary>Asks for a new picture if anything in the view changed. While brushing it is a bit coarser, so it keeps up.</summary>
    private void AskPicture(SculptMesh mesh, int width, int height, Vector2 size, Vector3? brush, Vector3 toViewer, Vector3 brushFacing)
    {
        var detail = _painting ? StrokeDetail : 1f;
        (width, height) = (Math.Max(1, (int)MathF.Ceiling(width * detail)), Math.Max(1, (int)MathF.Ceiling(height * detail)));
        var editor = _configuration.EditorConfiguration;
        if (_colorOf != mesh)
            (_colorOf, _colorParts) = (mesh, mesh.Models.ToList());
        _real.Update(_colorParts, _live.OwnAddress, editor.ColorNow, editor.LookInFullDetail);
        var hash = new HashCode();
        hash.Add(mesh);
        hash.Add(editor.ColorNow);
        // New colors come a moment later, such as after another dye.
        foreach (var model in _colorParts)
            hash.Add(model.Paints);
        hash.Add(mesh.Version);
        hash.Add(_yaw);
        hash.Add(_pitch);
        hash.Add(_scale);
        hash.Add(_pan);
        hash.Add(_center);
        hash.Add(width);
        hash.Add(height);
        hash.Add(_shown);
        hash.Add(_showChanges);
        hash.Add(brush);
        hash.Add(Settings.BrushSize);
        hash.Add(Settings.Mirror);
        hash.Add(_tool);
        hash.Add(mesh.Hardness);
        hash.Add(_showUntouched);
        hash.Add(_lit);
        hash.Add(_litBit);
        hash.Add(_pickedVersion);
        hash.Add(_configuration.UISettings.PolygonLook);
        var still = StillNow();
        hash.Add(still);
        foreach (var bit in _hiddenBits)
            hash.Add(bit);
        var key = hash.ToHashCode();
        if (_drawing != null || _canvas.Image != null && key == _askedKey && _askedFine || _askedAt != 0 && Stopwatch.GetElapsedTime(_askedAt).TotalSeconds < 1d / MaxPictures)
            return;

        var view = BoneEditorPanel.MeshViewMatrix(_center, _yaw, _pitch)
            * Matrix4x4.CreateScale(_scale, -_scale, _scale)
            * Matrix4x4.CreateTranslation(size.X * 0.5f + _pan.X, size.Y * 0.5f + _pan.Y, 0f)
            * Matrix4x4.CreateScale(detail);
        var scene = MakeScene(mesh, width, height, detail, view, brush, toViewer, brushFacing, still);
        var canvas = _nextCanvas;
        // A stroke has to keep up with the mouse. When nothing moved since the last picture, there is time for a fine one.
        var fine = !_painting && (key == _askedKey || MeshRasterizer.FineFits(18));
        _askedFine = fine || _painting;
        (_askedKey, _askedAt) = (key, Stopwatch.GetTimestamp());
        _drawing = Task.Run(() => Draw(scene, canvas, fine));
    }

    /// <summary>Copies everything the picture needs. The drawing is in the background, while the brushes go on with the real one.</summary>
    private Scene MakeScene(SculptMesh mesh, int width, int height, float detail, Matrix4x4 view, Vector3? brush, Vector3 toViewer, Vector3 brushFacing, StillPose? still)
    {
        var body = _showUntouched ? _untouchedCopy.TakeUntouched(mesh) : _bodyCopy.Take(mesh);
        return new Scene(mesh, body, width, height, detail, view, toViewer)
        {
            Brush = brush,
            BrushFacing = _tool == SculptTool.Grab || UsesGizmo ? null : brushFacing,
            Radius = Settings.BrushSize * 0.001f,
            Mirror = Settings.Mirror,
            Shown = _shown,
            HiddenBits = _hiddenBits.ToHashSet(),
            ShowChanges = _showChanges,
            AnyLit = _lit != SculptGroup.None,
            LitBody = _lit,
            LitBit = _litBit,
            // Never changed after it was made: picking makes a new one.
            Picked = _lit == SculptGroup.None && _litBit < 0 && _picked?.Length == mesh.Base.Length ? _picked : null,
            Pointed = _lit == SculptGroup.None && _litBit < 0 ? _pointed : null,
            Look = _configuration.UISettings.PolygonLook,
            Still = still,
            Protecting = _tool == SculptTool.Protect,
            InColor = _configuration.EditorConfiguration.ColorNow,
        };
    }

    /// <summary>In the background: may not touch anything of the window but what is only for this.</summary>
    private void Draw(Scene scene, Canvas canvas, bool fine)
    {
        var (mesh, view, toViewer, look) = (scene.Mesh, scene.View, scene.ToViewer, scene.Look);
        var count = mesh.Base.Length;
        var total = count;
        if (_corners.Length != total)
            (_corners, _colors) = (new Vector3[total], new Vector3[total]);
        if (_glow.Length != count)
            (_glow, _glowMirror) = (new float[count], new float[count]);

        Array.Clear(_glow);
        Array.Clear(_glowMirror);
        if (scene.Brush is { } spot)
        {
            Vector3? facing = scene.BrushFacing is { } way ? SculptMesh.FacingAt(spot, way, scene.Body.Places, scene.Body.Normals) : null;
            mesh.Weigh(_glow, spot, scene.Radius, facing, scene.Shown, scene.Body.Places, scene.Body.Normals, scene.Protecting);
            if (scene.Mirror)
                mesh.Weigh(_glowMirror, spot with { X = -spot.X }, scene.Radius, facing is { } f ? f with { X = -f.X } : null, scene.Shown, scene.Body.Places, scene.Body.Normals, scene.Protecting);
        }

        var lit = scene.LitBit >= 0 && scene.LitBit < mesh.Pieces.Count ? mesh.Pieces[scene.LitBit].Indices.ToHashSet() : null;
        var pointed = scene.Pointed?.ToHashSet();
        var safe = mesh.Safe;
        var (current, normals, offsets) = (scene.Body.Places, scene.Body.Normals, scene.Body.Offsets);
        if (scene.Still is { } still)
        {
            if (canvas.Places.Length != count)
                (canvas.Places, canvas.Normals) = (new Vector3[count], new Vector3[count]);
            still.Move(mesh, current, normals, canvas.Places, canvas.Normals);
            (current, normals) = (canvas.Places, canvas.Normals);
        }

        Parallel.For(0, (count + 4095) / 4096, block =>
        {
            for (var v = block * 4096; v < Math.Min(count, (block + 1) * 4096); v++)
            {
                _corners[v] = Vector3.Transform(current[v], view);
                var color = new Vector3(0.95f, 0.95f, 1f);
                if (scene.ShowChanges)
                    color = Vector3.Lerp(color, new Vector3(0.45f, 0.75f, 1f), MathF.Min(0.75f, offsets[v].Length() * 60f));
                if (safe[v] > 0f)
                    color = Vector3.Lerp(color, SafeColor, 0.85f * safe[v]);
                if (scene.AnyLit || lit != null)
                    color = (lit?.Contains(v) ?? (mesh.Groups[v] & scene.LitBody) != 0) ? LitColor : color * Dimmed;
                else if (scene.Picked != null || pointed != null)
                    color = scene.Picked?[v] == true ? LitColor : pointed?.Contains(v) == true ? Vector3.Lerp(color, LitColor, 0.6f) : color * Dimmed;
                color = BrushColor(color, MathF.Max(_glow[v], _glowMirror[v]));
                _colors[v] = color * (60f + 165f * MathF.Abs(Vector3.Dot(normals[v], toViewer)));
            }
        });

        _drawn.Clear();
        _looks.Clear();
        var hiddenNow = scene.HiddenBits.Aggregate(scene.HiddenBits.Count, (sum, bit) => sum ^ bit.GetHashCode());
        if (_splitFor != (mesh, hiddenNow))
        {
            _split = mesh.Models.Select((m, i) => SculptMesh.GroupOf(m.Group) is var of && of == SculptGroup.Body ? ([], [], m.Indices)
                : WithWhole(m, mesh.Joined[i], t => t >= m.TriangleParts.Length || !scene.HiddenBits.Contains((of, m.PartNames[m.TriangleParts[t]].Name)))).ToArray();
            _splitFor = (mesh, hiddenNow);
        }

        for (var i = 0; i < mesh.Parts.Count; i++)
        {
            var (group, indices) = mesh.Parts[i];
            if ((group & scene.Shown) == 0)
                continue;

            var colored = mesh.Models[i];
            if (scene.InColor && look == 0 && colored.Paints?.Length == colored.Positions.Length && colored.Normals.Length == colored.Positions.Length)
            {
                var spots = mesh.Joined[i];
                AddColored(scene, colored, _split[i].Whole, v => _corners[spots[v]], v => scene.AnyLit || lit != null || scene.Picked != null || pointed != null
                        ? _colors[spots[v]] / (60f + 165f * MathF.Abs(Vector3.Dot(normals[spots[v]], toViewer))) / Plain
                        : BrushMark(MathF.Max(_glow[spots[v]], _glowMirror[spots[v]]), safe[spots[v]], scene.ShowChanges ? offsets[spots[v]].Length() : 0f),
                    v => scene.Still?.Move(colored, v, colored.Positions[v], colored.Normals[v]).Normal ?? colored.Normals[v]);
                continue;
            }

            if (group != SculptGroup.Body)
                indices = _split[i].Joined;
            if (_split[i].Own.Length > 0)
            {
                var (model, joined) = (mesh.Models[i], mesh.Joined[i]);
                if (model.Screen.Length != joined.Length)
                    (model.Screen, model.Tones) = (new Vector3[joined.Length], new Vector3[joined.Length]);
                for (var v = 0; v < joined.Length; v++)
                {
                    // The color without its light, as the light on fur comes from the cards themselves.
                    var place = joined[v];
                    model.Screen[v] = _corners[place];
                    model.Tones[v] = _colors[place] / (60f + 165f * MathF.Abs(Vector3.Dot(normals[place], toViewer)));
                }

                model.UpdateShades();
                _drawn.Add((model.Screen, PolygonLook.Simplify(_split[i].Own, v => model.Positions[v], look, group == SculptGroup.Face)));
                _looks.Add(model);
            }

            _drawn.Add((_corners, PolygonLook.Simplify(indices, v => mesh.Base[v], look, group == SculptGroup.Face)));
            _looks.Add(null);
        }

        while (_looks.Count < _drawn.Count)
            _looks.Add(null);
        if (scene.InColor)
            _seams.Join(_looks.OfType<ViewerModelPart>().Distinct().ToList());
        canvas.Rasterizer.Render(scene.Width, scene.Height, _drawn, _colors, _looks, facets: look > 0, fine: fine);
        canvas.Image = _textures.CreateFromRaw(RawImageSpecification.Rgba32(scene.Width, scene.Height), canvas.Rasterizer.Pixels, "SculptViewer");
        (canvas.View, canvas.Detail, canvas.Still, canvas.Of) = (view, scene.Detail, scene.Still, mesh);
    }

    // The body without colors.
    private static readonly Vector3 Plain = new(0.95f, 0.95f, 1f);

    /// <summary>
    /// The tint on a corner of a colored model that says what the brush does there, what the Protect brush keeps, and how far the skin was moved if that is shown. A part of a tint over 1
    /// is added to the surface, and under 1 darkens it, so the color of the brush shows on black cloth as well as on white.
    /// </summary>
    private static Vector3 BrushMark(float strength, float safe, float moved)
    {
        var mark = Vector3.One;
        if (moved > 0f)
            mark = Over(mark, new Vector3(0.45f, 0.75f, 1f), MathF.Min(0.6f, moved * 60f));
        if (safe > 0f)
            mark = Over(mark, SafeMark, 0.85f * safe);
        return strength <= 0f ? mark : Over(mark, StrengthColor(strength), MathF.Min(0.85f, strength * 6f));
    }

    private static readonly Vector3 SafeMark = new(0.20f, 0.75f, 0.60f);

    /// <summary>Lays a color over a tint: what is strong in it is added, what is weak in it is taken away.</summary>
    private static Vector3 Over(Vector3 mark, Vector3 color, float amount)
    {
        static float One(float mark, float color, float amount)
            => color > 0.5f ? mark + amount * color * 0.8f : mark * (1f - amount * (1f - color));

        return new Vector3(One(mark.X, color.X, amount), One(mark.Y, color.Y, amount), One(mark.Z, color.Z, amount));
    }

    /// <summary>What <see cref="SeeThrough.Split"/> gives, and all triangles together for when the model is drawn in color.</summary>
    private static (int[], int[], int[]) WithWhole(ViewerModelPart model, int[] joined, Func<int, bool> shown)
    {
        var (own, rest) = SeeThrough.Split(model, joined, shown);
        return (own, rest, Enumerable.Range(0, model.Indices.Length / 3).Where(shown).SelectMany(t => new[] { model.Indices[t * 3], model.Indices[t * 3 + 1], model.Indices[t * 3 + 2] }).ToArray());
    }

    /// <summary>Adds a model with its real surface to the picture.</summary>
    /// <param name="place">Where a corner is in the picture.</param>
    /// <param name="mark">The color to mix in there. White for none.</param>
    /// <param name="way">Which way the surface faces there.</param>
    private void AddColored(Scene scene, ViewerModelPart model, int[] indices, Func<int, Vector3> place, Func<int, Vector3> mark, Func<int, Vector3> way)
    {
        var count = model.Positions.Length;
        if (model.Screen.Length != count)
            model.Screen = new Vector3[count];
        if (model.Facing.Length != count)
            model.Facing = new Vector3[count];
        if (model.Tones.Length != count)
            model.Tones = new Vector3[count];
        if (model.Marks?.Length != count)
            model.Marks = new Vector3[count];
        var marks = model.Marks!;
        // The first one alone, as a pose works out the bones of a model only once.
        Set(0, Math.Min(1, count));
        Parallel.For(0, (count + 4095) / 4096, block => Set(block * 4096, Math.Min(count, (block + 1) * 4096)));
        // For what has no colors, such as when a file of the mod is missing.
        if (model.Paints is not { } paints || Array.IndexOf(paints, null) >= 0)
            model.UpdateShades();
        while (_looks.Count < _drawn.Count)
            _looks.Add(null);
        _drawn.Add((model.Screen, indices));
        _looks.Add(model);

        void Set(int from, int to)
        {
            for (var v = from; v < to; v++)
            {
                model.Screen[v] = place(v);
                marks[v] = mark(v);
                model.Tones[v] = Plain * marks[v];
                var facing = Vector3.TransformNormal(way(v), scene.View);
                model.Facing[v] = facing.Length() is > 1e-9f and var length && float.IsFinite(length) ? facing / length : Vector3.UnitZ;
            }
        }
    }
}
