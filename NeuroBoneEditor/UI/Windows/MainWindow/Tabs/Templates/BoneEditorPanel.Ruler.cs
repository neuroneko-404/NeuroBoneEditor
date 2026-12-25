using NeuroBoneEditor.Features;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>Centimeters along the left and the bottom of the 3D view, and at the mouse.</summary>
public partial class BoneEditorPanel
{
    /// <summary>For a page that always has the ruler, whatever is chosen in the editor.</summary>
    private bool _rulerAlways;

    /// <summary>How much of the left side of the picture the ruler takes, so nothing else is drawn there.</summary>
    public float RulerRoom
        => RulerShown ? BodyGuide.RulerWidth : 0f;

    private bool RulerShown
        => _look == null ? _rulerAlways || _configuration.EditorConfiguration.ShowRuler : _configuration.EditorConfiguration.RulerNow;

    /// <summary>The buttons for the background and the ruler, on the same row if there is room.</summary>
    private void DrawRulerButton(float right)
    {
        DrawStudioButton(right);
        if (Im.Item.Bounds.Maximum.X + Im.Style.ItemSpacing.X + 30f * ImGuiHelpers.GlobalScale <= right)
            Im.Line.Same();
        if (!BodyGuide.RulerButton(RulerShown, BarHeight))
            return;

        _configuration.EditorConfiguration.ShowRuler = !_configuration.EditorConfiguration.ShowRuler;
        _configuration.Save();
        // Straight from the front and fitted again, so the feet are on the line. While a part is edited without the circle, the view stays where you put it.
        if (!IsEditorActive || FrameShown)
            ResetView();
    }

    /// <summary>The button for the box behind the body.</summary>
    private void DrawStudioButton(float right)
    {
        if (Im.Item.Bounds.Maximum.X + Im.Style.ItemSpacing.X + 30f * ImGuiHelpers.GlobalScale <= right)
            Im.Line.Same();
        if (BodyGuide.StudioButton(_configuration.EditorConfiguration.StudioNow, BarHeight) is not { } studio)
            return;

        _configuration.EditorConfiguration.PreviewStudio = studio;
        _configuration.Save();
    }

    /// <summary>The top of the head on your own body while nothing is changed.</summary>
    private float? OwnCrown()
    {
        if (_ownCrownOf != _modelParts)
            (_ownCrownOf, _ownCrown) = (_modelParts, CrownOf(_modelParts));
        return _ownCrown;
    }

    private (List<ViewerModelPart>, int)? _solesOf;
    private SolePoints _soles = new(Array.Empty<ViewerModelPart>());

    /// <summary>What the body that is shown now stands on.</summary>
    private SolePoints Soles()
    {
        var parts = _look?.Parts ?? _modelParts;
        var menu = _look == null ? _partsMenu : _lookMenu;
        if (_solesOf != (parts, menu.Version))
            (_solesOf, _soles) = ((parts, menu.Version), new SolePoints(menu.ShownNow(parts).Select(p => (p.Part, p.Triangles, p.Part.Positions))));
        return _soles;
    }

    /// <summary>The ruler next to the body, and the height at the mouse.</summary>
    private void DrawRuler(Vector2 min, Vector2 max, Vector2 origin, Vector2 mouse, bool atMouse)
    {
        if (!RulerShown || VitruvianFrame.Ground(_viewNodes, Soles().Lowest(_viewBones)) is not { } ground)
            return;

        // Spread legs do not reach the ground, and that must not make the body shorter.
        if ((_look == null ? ShownPose == ViewerPose.Vitruvian : LookStanding == null) && _lookFrame is { } frame)
            ground.Y = frame.SquareLow.Y;

        var own = _look?.Size ?? CharacterSize.Of(GetOwnAddress());
        (float, float)? tall = null;
        if ((_look == null ? OwnCrown() : _lookCrown) is { } crown && _viewNodes.FirstOrDefault(n => n.Name == "j_kao") is { HasSkin: true } head)
        {
            var top = Vector3.Transform(new Vector3(0f, crown, head.Rest.M43), head.Skin);
            tall = (ViewProject(top with { X = ground.X, Z = ground.Z }, origin).Y, (top.Y - ground.Y) * 100f * own);
        }

        BodyGuide.DrawRuler(min, max, ViewProject(ground, origin), _viewScale * 0.01f / own, _viewPitch, tall, mouse, atMouse);
    }
}
