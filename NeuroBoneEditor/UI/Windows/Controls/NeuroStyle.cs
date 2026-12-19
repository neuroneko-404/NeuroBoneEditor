using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.Controls;

/// <summary>The button colors of the Neuro Bone Editor. What a button is for decides its color, and whatever is selected is pink.</summary>
public static class NeuroStyle
{
    public static readonly Vector4 Selected = new(1.00f, 0.60f, 0.80f, 1f);
    public static readonly Vector4 Choice = new(0.64f, 0.81f, 0.96f, 1f);
    public static readonly Vector4 Clipboard = new(0.80f, 0.73f, 0.96f, 1f);
    public static readonly Vector4 View = new(0.68f, 0.90f, 0.79f, 1f);
    public static readonly Vector4 DarkText = new(0.10f, 0.08f, 0.15f, 1f);

    public static bool Button(string label, string id, Vector4 color, Vector2 size)
    {
        using var colors = Im.Color.Push(ImGuiColor.Button, color)
            .Push(ImGuiColor.ButtonHovered, Vector4.Lerp(color, Vector4.One, 0.45f))
            .Push(ImGuiColor.ButtonActive, color with { X = color.X * 0.85f, Y = color.Y * 0.85f, Z = color.Z * 0.85f })
            .Push(ImGuiColor.Text, DarkText);
        return Im.Button($"{label}###{id}", size);
    }

    public static float TallButton
        => Im.Style.FrameHeight * 1.4f;

    /// <summary>The title of a part of a page, with a colored bar in front of it and a short explanation behind it.</summary>
    public static void Section(string title, string explanation, Vector4 color)
    {
        var scale = ImGuiHelpers.GlobalScale;
        Im.Line.Spacing();
        var start = Im.Cursor.ScreenPosition;
        var height = Im.Font.CalculateSize("X"u8).Y;
        Im.Window.DrawList.Shape.RectangleFilled(start, start + new Vector2(4f * scale, height),
            new Rgba32((byte)(color.X * 255), (byte)(color.Y * 255), (byte)(color.Z * 255), 255), 2f * scale);
        Im.Cursor.X += 12f * scale;
        using (Im.Color.Push(ImGuiColor.Text, color))
            Im.Text(title);

        Im.Line.Same();
        Note(explanation);
        Im.Line.Spacing();
    }

    /// <summary>Quiet text that explains something.</summary>
    public static void Note(string text)
    {
        using var color = Im.Color.Push(ImGuiColor.Text, new Vector4(0.62f, 0.60f, 0.70f, 1f));
        Im.Text(text);
    }
}
