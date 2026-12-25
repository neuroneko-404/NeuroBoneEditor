using NeuroBoneEditor.Profiles;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>The title and the moodles of a preset, drawn on the picture of your character.</summary>
public partial class NeuroLinkTab
{
    private const int MostMoodles = 8;

    private (string Data, string Text, bool IsAbove, Vector4 Color, Vector4? Glow) _title = (string.Empty, string.Empty, false, Vector4.One, null);

    /// <summary>Shows the name with the title and moodles of the preset over the view, about as they look in the game.</summary>
    private void DrawNameplate(NeuroPreset preset, Vector2 min, Vector2 max)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ReadTitle(preset.TitleData ?? string.Empty);
        // Where the icons go: next to the ruler, and below the title if there is no room next to that.
        var corner = min + new Vector2(_body.RulerRoom + 12f * scale, 12f * scale);
        if (_title.Text.Length > 0)
        {
            var name = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
            var middle = MathF.Round((min.X + max.X) * 0.5f);
            var y = min.Y + 12f * scale;
            var title = $"«{_title.Text}»";
            if (_title.IsAbove)
                Line(title, _title.Color, _title.Glow);
            Line(name, NeuroStyle.Bright, null);
            if (!_title.IsAbove)
                Line(title, _title.Color, _title.Glow);

            var moodles = _plugins.IconsOf(preset.MoodleId).Concat(_plugins.IconsOf(preset.LociId)).ToList();
            var wide = Math.Min(moodles.Count, MostMoodles) * 36f * scale;
            // A single one has its name next to it.
            if (moodles.Count == 1)
                wide += Im.Font.CalculateSize(moodles[0].Title).X + 8f * scale;
            var titleLeft = middle - MathF.Max(Im.Font.CalculateSize(title).X, Im.Font.CalculateSize(name).X) * 0.5f;
            if (corner.X + wide > titleLeft)
                corner.Y = y + 6f * scale;

            void Line(string text, Vector4 color, Vector4? glow)
            {
                var at = new Vector2(MathF.Round(middle - Im.Font.CalculateSize(text).X * 0.5f), y);
                // Light studio boxes would swallow the light letters, so they get a dark edge, as names have in the game.
                if (_configuration.EditorConfiguration.StudioIsLight)
                {
                    foreach (var side in Around)
                        Im.Window.DrawList.Text(at + side * scale * 1.5f, NeuroList.Paint(new Vector4(0.12f, 0.1f, 0.16f, 0.75f)), text);
                }

                if (glow is { } around)
                {
                    foreach (var side in Around)
                        Im.Window.DrawList.Text(at + side * scale, NeuroList.Paint(around with { W = 0.35f }), text);
                }

                Im.Window.DrawList.Text(at, NeuroList.Paint(color), text);
                y += Im.Style.TextHeight + 3f * scale;
            }
        }

        var icons = _plugins.IconsOf(preset.MoodleId).Concat(_plugins.IconsOf(preset.LociId)).ToList();
        if (icons.Count > 0)
            DrawMoodles(icons, corner, scale);
    }

    /// <summary>Light letters over the view, with a dark edge around them on a light studio box.</summary>
    private void EdgedText(Vector2 at, Vector4 color, string text, float scale)
    {
        if (_configuration.EditorConfiguration.StudioIsLight)
        {
            foreach (var side in Around)
                Im.Window.DrawList.Text(at + side * scale * 1.5f, NeuroList.Paint(new Vector4(0.12f, 0.1f, 0.16f, 0.75f)), text);
        }

        Im.Window.DrawList.Text(at, NeuroList.Paint(color), text);
    }

    private static readonly Vector2[] Around = [new(-1, 0), new(1, 0), new(0, -1), new(0, 1), new(-1, -1), new(1, 1), new(-1, 1), new(1, -1)];

    /// <summary>The pictures of the moodles in a row.</summary>
    private void DrawMoodles(List<(uint Icon, string Title)> icons, Vector2 at, float scale)
    {
        var textures = (ITextureProvider?)((IServiceProvider)_pi).GetService(typeof(ITextureProvider));
        var high = 32f * scale;
        // One moodle has room for its name next to it. More go next to each other, as in the game.
        foreach (var (icon, title) in icons.Take(MostMoodles))
        {
            var wide = high * 0.75f;
            try
            {
                if (icon > 0 && textures?.GetFromGameIcon(new GameIconLookup(icon)).GetWrapOrDefault() is { } image)
                {
                    wide = high * image.Width / Math.Max(1, image.Height);
                    Im.Window.DrawList.Image(image.Id, at, at + new Vector2(wide, high));
                }
            }
            catch (Exception)
            {
                // An icon the game does not have. The name still says which one it is.
            }

            at.X += wide + 4f * scale;
            if (icons.Count == 1 && title.Length > 0)
                EdgedText(at + new Vector2(4f * scale, (high - Im.Style.TextHeight) * 0.5f), NeuroStyle.Bright, title, scale);
        }

        if (icons.Count > MostMoodles)
            EdgedText(at + new Vector2(4f * scale, (high - Im.Style.TextHeight) * 0.5f), NeuroList.SoftText, $"+ {icons.Count - MostMoodles}", scale);
    }

    /// <summary>Titles are kept as Honorific gives them, and only read again when another one is picked.</summary>
    private void ReadTitle(string data)
    {
        if (data == _title.Data)
            return;

        _title = (data, string.Empty, false, Vector4.One, null);
        if (data.Length == 0 || data == NeuroLinkPlugins.RemoveTitle)
            return;

        try
        {
            var title = JObject.Parse(data);
            _title = (data, title.Value<string>("Title") ?? string.Empty, title.Value<bool?>("IsPrefix") == true, Color(title["Color"]) ?? Vector4.One, Color(title["Glow"]));
        }
        catch (JsonException)
        {
            // Then there is no title to show.
        }

        static Vector4? Color(JToken? color)
            => color is JObject found ? new Vector4(found.Value<float?>("X") ?? 1f, found.Value<float?>("Y") ?? 1f, found.Value<float?>("Z") ?? 1f, 1f) : null;
    }
}
