using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.Controls;

/// <summary>A list on the left and what is picked in it on the right. The search box, the list and its buttons lie together in one frame, with some air around them.</summary>
public abstract class NeuroListLayout : TwoPanelLayout
{
    /// <summary>The list on the left, that can be made wider and smaller.</summary>
    protected override void DrawLeftGroup(in TwoPanelWidth width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var (mode, room) = (width.Mode, Im.ContentRegion.Available.X);
        var size = width.ComputeWidth();
        using var frame = Im.Style.Push(ImStyleDouble.WindowPadding, new Vector2(8f, 8f) * scale)
            .Push(ImStyleSingle.ChildRounding, 0);
        using var child = ImEx.ResizableChild("list"u8, size, out _, s => SetWidth(mode is ScalingMode.Absolute ? s.X : s.X / room, mode),
            size with { X = MinimumWidth + 16f * scale }, size with { X = MaximumWidth });
        if (!child)
            return;

        frame.Pop(2);
        LeftHeader.Draw(new Vector2(Im.ContentRegion.Available.X, Im.Style.FrameHeight));
        var buttons = Im.Style.FrameHeight * 1.2f;
        using (var list = Im.Child.Begin(LeftPanel.Id, new Vector2(Im.ContentRegion.Available.X, MathF.Max(1f, Im.ContentRegion.Available.Y - buttons - Im.Style.ItemSpacing.Y)), false))
        {
            if (list)
                LeftPanel.Draw();
        }

        LeftFooter.Draw(new Vector2(Im.ContentRegion.Available.X, buttons));
    }
}
