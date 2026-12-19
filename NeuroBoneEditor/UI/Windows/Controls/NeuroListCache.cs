using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Rectangle = ImSharp.Rectangle;

namespace NeuroBoneEditor.UI.Windows.Controls;

/// <summary>A filter that also has the quick choices above the list. 0 shows everything.</summary>
public interface IQuickFilter
{
    int Quick { get; }
    void SetQuick(int value);
}

/// <summary>
/// Draws the list on the left of the Profiles and Templates tabs: large rows, folders with an icon and a count,
/// and quick filter buttons on top. Selecting, dragging and the right-click menus work as they do in the normal list.
/// </summary>
public abstract class NeuroListCache<TData>(FileSystemDrawer<TData> parent) : FileSystemCache<TData>(parent)
    where TData : class, IFileSystemNodeCache
{
    protected static readonly Vector4 BrightText = new(0.96f, 0.95f, 0.99f, 1f);
    protected static readonly Vector4 SoftText = new(0.74f, 0.72f, 0.81f, 1f);

    private readonly List<(IFileSystemNode Node, int Depth)> _rows = [];
    private int _total;
    private int _matching;

    private IQuickFilter Quick
        => (IQuickFilter)Filter;

    /// <summary>The names of the quick filters: everything, the ones that match, and the rest.</summary>
    protected abstract (string All, string Yes, string No) QuickLabels { get; }

    protected abstract string NothingFound { get; }

    /// <summary>Whether this belongs to the second quick filter.</summary>
    protected abstract bool QuickMatch(TData data);

    protected abstract float LeadWidth(float height);

    /// <summary>Draws what stands in front of the name.</summary>
    protected abstract void DrawLead(TData data, Vector2 position, float height, bool selected);

    protected abstract (string Name, Vector4 Color) Title(TData data);

    /// <summary>The short text on the right, which is left out if there is no room.</summary>
    protected abstract (string Text, Vector4 Color) Info(TData data);

    protected abstract void DrawTooltip(TData data);

    public override void Draw()
    {
        if (UpdateTreeList())
            UpdateRows();

        DrawQuickFilters();
        using var child = Im.Child.Begin("neuroList"u8, Im.ContentRegion.Available);
        if (!child)
            return;

        if (_rows.Count == 0)
        {
            using var color = Im.Color.Push(ImGuiColor.Text, SoftText);
            Im.TextWrapped(NothingFound);
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var height = MathF.Round(Im.Style.TextHeight + 10f * scale);
        var gap = MathF.Round(2f * scale);
        using var style = Im.Style.Push(ImStyleDouble.ItemSpacing, new Vector2(Im.Style.ItemSpacing.X, gap));

        JumpIfAsked(height + gap);
        using var clipper = new Im.ListClipper(_rows.Count, height + gap);
        foreach (var index in clipper)
        {
            var (node, depth) = _rows[index];
            if (!AllNodes.TryGetValue(node, out var data))
                continue;

            if (data.Dirty)
            {
                data.Update(this, node);
                data.Dirty = false;
            }

            using var id = Im.Id.Push((int)node.Identifier.Value);
            DrawRow(node, data, depth, height, gap);
        }
    }

    private void UpdateRows()
    {
        var nodes = AllNodes.Keys.ToDictionary(n => (int)n.Identifier.Value);
        _rows.Clear();
        foreach (var row in VisibleNodes)
            if (nodes.TryGetValue(row.Identifier, out var node))
                _rows.Add((node, row.IndentationDepth));

        var all = AllNodes.Values.OfType<TData>().ToList();
        _total = all.Count;
        _matching = all.Count(QuickMatch);
    }

    private void DrawQuickFilters()
    {
        var (all, yes, no) = QuickLabels;
        ReadOnlySpan<(string Label, int Count)> choices = [(all, _total), (yes, _matching), (no, _total - _matching)];

        var spacing = 4f * ImGuiHelpers.GlobalScale;
        Im.Cursor.Y += spacing;
        using var style = Im.Style.Push(ImStyleDouble.ItemSpacing, new Vector2(spacing, Im.Style.ItemSpacing.Y))
            .Push(ImStyleSingle.FrameRounding, 6f * ImGuiHelpers.GlobalScale);
        var width = MathF.Floor((Im.ContentRegion.Available.X - 2 * spacing) / 3);
        for (var i = 0; i < choices.Length; i++)
        {
            if (i > 0)
                Im.Line.Same();

            var label = $"{choices[i].Label} {choices[i].Count}";
            if (Im.Font.CalculateSize(label).X + 2 * Im.Style.FramePadding.X > width)
                label = choices[i].Label;
            if (NeuroStyle.Button(label, $"quick{i}", Quick.Quick == i ? NeuroStyle.Selected : NeuroStyle.Choice, new Vector2(width, 0)))
                Quick.SetQuick(i);
        }
    }

    /// <summary>Scrolls to something that was just made or selected somewhere else.</summary>
    private void JumpIfAsked(float rowHeight)
    {
        if (!JumpToNode.TryGetTarget(out var target))
            return;

        var index = _rows.FindIndex(r => r.Node == target);
        if (index < 0 && Quick.Quick != 0)
        {
            // The quick filter hides it, so show everything and look again in the next frame.
            Quick.SetQuick(0);
            return;
        }

        if (index >= 0)
            Im.Scroll.SetFromPositionY(index * rowHeight - Im.Scroll.Y);
        JumpToNode.SetTarget(null!);
    }

    private void DrawRow(IFileSystemNode node, IFileSystemNodeCache data, int depth, float height, float gap)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var step = 16f * scale;
        var cursor = Im.Cursor.Position;
        var start = Im.Cursor.ScreenPosition;
        var width = Im.ContentRegion.Available.X;
        var dl = Im.Window.DrawList;

        // A thin line for every folder this is in.
        for (var i = 0; i < depth; i++)
        {
            var x = MathF.Round(start.X + (i + 0.5f) * step);
            dl.Shape.RectangleFilled(new Vector2(x, start.Y), new Vector2(x + MathF.Max(1f, scale), start.Y + height + gap), Paint(NeuroStyle.Choice, 0.35f));
        }

        var left = depth * step;
        if (node is IFileSystemSeparator || node is IFileSystemFolder { DrawAsSeparator: true })
        {
            DrawSeparator(node, cursor, left, width, height);
            return;
        }

        var bounds = Rectangle.FromSize(start + new Vector2(left, 0), new Vector2(MathF.Max(1f, width - left), height));
        if (node.Selected)
            dl.Shape.RectangleFilled(bounds, Paint(NeuroStyle.Selected), 6f * scale);

        var item = data as TData;
        var lead = item != null ? LeadWidth(height) : 0f;
        if (item != null)
            DrawLead(item, bounds.Minimum, height, node.Selected);

        // The row itself comes last, as dragging and the menus belong to the last thing that was drawn.
        Im.Cursor.Position = cursor + new Vector2(left + lead, 0);
        var clicked = Im.InvisibleButton("row"u8, new Vector2(MathF.Max(1f, width - left - lead), height));
        var hovered = Im.Item.Hovered();
        var dragging = Im.DragDrop.PeekPayload().Valid;
        if (hovered && !node.Selected)
            dl.Shape.RectangleFilled(bounds, Paint(Vector4.One, 0.09f), 6f * scale);

        if (node is IFileSystemFolder folder && data is FileSystemFolderCache folderData)
        {
            DrawFolder(folder, folderData, bounds);
            if (clicked && !dragging && !Im.Io.KeyControl && !Im.Io.KeyShift)
            {
                if (Filter.IsEmpty)
                    FileSystem.ChangeExpandedState(folder, !folder.Expanded);
                else
                    FileSystem.ChangeTemporaryExpandedState(folder, !folder.FilterExpanded);
            }

            HandleSelection(node, true);
            if (Im.Item.MiddleClicked())
                SelectContent(folder);
            DrawMenu(Parent.FolderContext, folder);
        }
        else if (item != null && node is IFileSystemData value)
        {
            var (name, nameColor) = Title(item);
            var (info, infoColor) = Info(item);
            DrawTexts(bounds, lead, name, nameColor, info, infoColor, node.Selected);
            if (hovered && !dragging)
            {
                using var tooltip = Im.Tooltip.Begin();
                DrawTooltip(item);
            }

            HandleSelection(node, true);
            DrawMenu(Parent.DataContext, value);
        }

        IFileSystemNodeCache.DragDrop(this, node);
    }

    private void DrawFolder(IFileSystemFolder folder, FileSystemFolderCache data, Rectangle bounds)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var height = bounds.Maximum.Y - bounds.Minimum.Y;
        var open = Filter.IsEmpty ? folder.Expanded : folder.FilterExpanded;
        var color = folder.Selected ? NeuroStyle.DarkText : open ? data.ExpandedColor : data.CollapsedColor;
        DrawIcon(open ? FontAwesomeIcon.CaretDown : FontAwesomeIcon.CaretRight, bounds.Minimum + new Vector2(10f * scale, height * 0.5f), color);
        DrawIcon(open ? FontAwesomeIcon.FolderOpen : FontAwesomeIcon.Folder, bounds.Minimum + new Vector2(28f * scale, height * 0.5f), color);
        if (folder.Locked)
            DrawIcon(FontAwesomeIcon.Lock, new Vector2(bounds.Maximum.X - 12f * scale, bounds.Minimum.Y + height * 0.5f), color);

        // The count is of everything inside, so it would be confusing while a filter hides some of it.
        var count = Filter.IsEmpty && !folder.Locked ? folder.TotalDataNodes.ToString() : string.Empty;
        DrawTexts(bounds, 42f * scale, data.Name, color, count, SoftText, folder.Selected);
    }

    private static void DrawTexts(Rectangle bounds, float lead, string name, Vector4 nameColor, string info, Vector4 infoColor, bool selected)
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
                dl.Text(new Vector2(end - infoWidth, y), Paint(selected ? NeuroStyle.DarkText : infoColor, selected ? 0.75f : 1f), info);
        }

        dl.Text(new Vector2(start, y), Paint(selected ? NeuroStyle.DarkText : nameColor), name);
    }

    protected static void DrawIcon(FontAwesomeIcon icon, Vector2 center, Vector4 color)
    {
        var symbol = new AwesomeIcon(icon);
        Vector2 size;
        using (AwesomeIcon.Font.Push())
            size = Im.Font.CalculateSize(symbol.Span).Round();

        using (AwesomeIcon.Font.Push())
            Im.Window.DrawList.Text((center - size * 0.5f).Round(), Paint(color), symbol.Span);
    }

    /// <summary>A color for drawing by hand, which also gets paler while the list is disabled.</summary>
    protected static Rgba32 Paint(Vector4 color, float alpha = 1f)
        => new((byte)(color.X * 255), (byte)(color.Y * 255), (byte)(color.Z * 255), (byte)(Math.Clamp(color.W * alpha * Im.Style.Alpha, 0f, 1f) * 255));

    private void DrawSeparator(IFileSystemNode node, Vector2 cursor, float left, float width, float height)
    {
        Im.Cursor.Position = cursor + new Vector2(left, (height - Im.Style.TextHeight) * 0.5f);
        var color = node is IFileSystemSeparator line ? line.Color : ((IFileSystemFolder)node).LineColor;
        FileSystemSeparatorCache.DrawLine(this, node.Depth, color, node.Parent?.LineColor ?? ColorParameter.Default);
        Im.Cursor.Position = cursor + new Vector2(left, 0);
        Im.InvisibleButton("row"u8, new Vector2(MathF.Max(1f, width - left), height));
        if (node is IFileSystemSeparator separator)
        {
            DrawMenu(Parent.SeparatorContext, separator);
            return;
        }

        if (Im.Item.MiddleClicked())
            SelectContent((IFileSystemFolder)node);
        DrawMenu(Parent.FolderContext, (IFileSystemFolder)node);
        IFileSystemNodeCache.DragDrop(this, node);
    }

    private static void DrawMenu<T>(ButtonList<T> buttons, T node)
    {
        if (buttons.Count == 0)
            return;

        using var popup = Im.Popup.BeginContextItem();
        if (!popup)
            return;

        foreach (var button in buttons)
            button.DrawMenuItem(node);
    }

    /// <summary>Middle-clicking a folder selects or unselects everything in it.</summary>
    private void SelectContent(IFileSystemFolder folder)
    {
        bool? selected = null;
        foreach (var child in folder.GetDescendants().OfType<IFileSystemData>().ToList())
        {
            selected ??= child.Selected;
            if (selected.Value)
                FileSystem.Selection.RemoveFromSelection(child);
            else
                FileSystem.Selection.AddToSelection(child);
        }
    }
}
