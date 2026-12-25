using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Rectangle = ImSharp.Rectangle;

namespace NeuroBoneEditor.UI.Windows.Controls;

/// <summary>How the lists on the left of every tab look, so all of them look the same.</summary>
public static class NeuroList
{
    public static readonly Vector4 BrightText = new(0.96f, 0.95f, 0.99f, 1f);
    public static readonly Vector4 SoftText = new(0.74f, 0.72f, 0.81f, 1f);

    public static float RowHeight
        => MathF.Round(Im.Style.TextHeight + 10f * ImGuiHelpers.GlobalScale);

    public static float Gap
        => MathF.Round(2f * ImGuiHelpers.GlobalScale);

    /// <summary>Three buttons above a list, of which one is always on.</summary>
    /// <returns>The button that is on now.</returns>
    public static int QuickFilters(ReadOnlySpan<(string Label, int Count)> choices, int current)
    {
        var spacing = 4f * ImGuiHelpers.GlobalScale;
        Im.Cursor.Y += spacing;
        using var style = Im.Style.Push(ImStyleDouble.ItemSpacing, new Vector2(spacing, Im.Style.ItemSpacing.Y))
            .Push(ImStyleSingle.FrameRounding, 6f * ImGuiHelpers.GlobalScale);
        var width = MathF.Floor((Im.ContentRegion.Available.X - (choices.Length - 1) * spacing) / choices.Length);
        var picked = current;
        for (var i = 0; i < choices.Length; i++)
        {
            if (i > 0)
                Im.Line.Same();

            var label = $"{choices[i].Label} {choices[i].Count}";
            if (Im.Font.CalculateSize(label).X + 2 * Im.Style.FramePadding.X > width)
                label = choices[i].Label;
            if (NeuroStyle.Button(label, $"quick{i}", current == i ? NeuroStyle.Selected : NeuroStyle.Choice, new Vector2(width, 0)))
                picked = i;
        }

        return picked;
    }

    /// <summary>One row with an icon, a name and a short text on the right.</summary>
    /// <returns>Whether it was clicked.</returns>
    public static bool Row(string id, int depth, FontAwesomeIcon icon, Vector4 iconColor, string name, Vector4 nameColor, string info, Vector4 infoColor, bool selected)
    {
        var (clicked, bounds) = Space(id, depth, selected);
        var scale = ImGuiHelpers.GlobalScale;
        Icon(icon, bounds.Minimum + new Vector2(14f * scale, RowHeight * 0.5f), iconColor);
        Texts(bounds, 24f * scale, name, nameColor, info, infoColor, selected);
        return clicked;
    }

    public static bool Folder(string id, int depth, string name, int count, bool open)
    {
        var (clicked, bounds) = Space(id, depth, false);
        var scale = ImGuiHelpers.GlobalScale;
        var color = (open ? ColorId.FolderExpanded : ColorId.FolderCollapsed).Value().ToVector();
        FolderIcons(bounds, open, color);
        Texts(bounds, 42f * scale, name, color, $"{count}", SoftText, false);
        return clicked;
    }

    public static void FolderIcons(Rectangle bounds, bool open, Vector4 color)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var middle = (bounds.Maximum.Y - bounds.Minimum.Y) * 0.5f;
        Icon(open ? FontAwesomeIcon.CaretDown : FontAwesomeIcon.CaretRight, bounds.Minimum + new Vector2(10f * scale, middle), color);
        Icon(open ? FontAwesomeIcon.FolderOpen : FontAwesomeIcon.Folder, bounds.Minimum + new Vector2(28f * scale, middle), color);
    }

    /// <summary>A thin line for every folder something is in.</summary>
    public static void FolderLines(Vector2 start, int depth, float height)
    {
        var scale = ImGuiHelpers.GlobalScale;
        for (var i = 0; i < depth; i++)
        {
            var x = MathF.Round(start.X + (i + 0.5f) * 16f * scale);
            Im.Window.DrawList.Shape.RectangleFilled(new Vector2(x, start.Y), new Vector2(x + MathF.Max(1f, scale), start.Y + height), Paint(NeuroStyle.Choice, 0.35f));
        }
    }

    /// <summary>Keeps room for one row and draws its background. Says whether it was clicked and where it is.</summary>
    private static (bool Clicked, Rectangle Bounds) Space(string id, int depth, bool selected)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var start = Im.Cursor.ScreenPosition;
        var left = depth * 16f * scale;
        var width = MathF.Max(1f, Im.ContentRegion.Available.X - left);
        FolderLines(start, depth, RowHeight + Gap);
        var bounds = Rectangle.FromSize(start + new Vector2(left, 0), new Vector2(width, RowHeight));
        Im.Cursor.X += left;
        var clicked = Im.InvisibleButton(id, new Vector2(width, RowHeight));
        if (selected)
            Im.Window.DrawList.Shape.RectangleFilled(bounds, Paint(NeuroStyle.Selected, NeuroStyle.PickedFill), 6f * scale);
        else if (Im.Item.Hovered())
            Im.Window.DrawList.Shape.RectangleFilled(bounds, Paint(Vector4.One, 0.09f), 6f * scale);
        return (clicked, bounds);
    }

    /// <summary>The name on the left and the information on the right. A name that is too long is cut off.</summary>
    public static void Texts(Rectangle bounds, float lead, string name, Vector4 nameColor, string info, Vector4 infoColor, bool selected)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var dl = Im.Window.DrawList;
        var y = MathF.Round((bounds.Minimum.Y + bounds.Maximum.Y - Im.Style.TextHeight) * 0.5f);
        var start = bounds.Minimum.X + lead + 4f * scale;
        var end = bounds.Maximum.X - 8f * scale;

        using var clip = dl.PushClipRect(bounds, true);
        if (info.Length > 0)
        {
            var infoWidth = Im.Font.CalculateSize(info).X;
            if (start + Im.Font.CalculateSize(name).X + 12f * scale + infoWidth <= end)
                dl.Text(new Vector2(end - infoWidth, y), Paint(infoColor), info);
        }

        dl.Text(new Vector2(start, y), Paint(selected ? NeuroStyle.TextOn(NeuroStyle.Selected) : nameColor), name);
    }

    public static void Icon(FontAwesomeIcon icon, Vector2 center, Vector4 color)
    {
        var symbol = new AwesomeIcon(icon);
        Vector2 size;
        using (AwesomeIcon.Font.Push())
            size = Im.Font.CalculateSize(symbol.Span).Round();

        using (AwesomeIcon.Font.Push())
            Im.Window.DrawList.Text((center - size * 0.5f).Round(), Paint(color), symbol.Span);
    }

    /// <summary>A color for drawing by hand, which also gets paler while the list is disabled.</summary>
    public static Rgba32 Paint(Vector4 color, float alpha = 1f)
        => new((byte)(color.X * 255), (byte)(color.Y * 255), (byte)(color.Z * 255), (byte)(Math.Clamp(color.W * alpha * Im.Style.Alpha, 0f, 1f) * 255));
}
