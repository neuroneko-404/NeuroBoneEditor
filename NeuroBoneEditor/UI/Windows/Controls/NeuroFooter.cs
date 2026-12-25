using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.Controls;

/// <summary>A button of a list with its name on it, for the one that is used most.</summary>
public interface INamedButton
{
    public string Name { get; }

    public void OnClick();

    /// <summary>What the button opens. Has to be drawn on every frame.</summary>
    public void DrawPopup();
}

/// <summary>The buttons below a list: the main one with its name, and the others as quiet pictures.</summary>
public sealed class NeuroFooter(ButtonFooter footer) : IFooter
{
    public bool Collapsed
        => false;

    public float MinimumWidth
        => footer.Buttons.Count * Im.Style.FrameHeight + NeuroStyle.RoomFor(5, 60f);

    /// <summary>Draws the main button with its name, and the others as pictures next to it.</summary>
    public void Draw(Vector2 size)
    {
        var gap = 3f * ImGuiHelpers.GlobalScale;
        using var spacing = Im.Style.Push(ImStyleDouble.ItemSpacing, new Vector2(gap, 0f));
        var icons = footer.Buttons.Where(b => b.IsVisible && b is not INamedButton).ToList();
        var width = size.X;
        if (footer.Buttons.OfType<INamedButton>().FirstOrDefault() is { } main)
        {
            var wide = MathF.Max(NeuroStyle.RoomFor(main.Name.Length, 60f), size.X * 0.28f);
            if (NeuroStyle.Button(main.Name, "footermain", NeuroStyle.Action, new Vector2(wide, size.Y)))
                main.OnClick();
            main.DrawPopup();
            Im.Line.Same();
            width -= wide + gap;
        }

        var each = new Vector2(MathF.Max(1f, MathF.Floor((width - (icons.Count - 1) * gap) / Math.Max(1, icons.Count))), size.Y);
        for (var i = 0; i < icons.Count; i++)
        {
            if (i > 0)
                Im.Line.Same();
            using var id = Im.Id.Push(i);
            NeuroStyle.Quiet(icons[i], each);
        }
    }
}
