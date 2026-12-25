using System.Numerics;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The bone editor: this file has the colors of X, Y and Z.</summary>
public partial class BoneEditorPanel
{
    private static readonly Vector4 AxisXTint = new(0.80f, 0.28f, 0.28f, 1f);
    private static readonly Vector4 AxisYTint = new(0.35f, 0.72f, 0.35f, 1f);
    private static readonly Vector4 AxisZTint = new(0.32f, 0.52f, 0.95f, 1f);

    private Vector4? _axisTint;

    private Vector4 TintFrame(Vector4 baseColor, float amount)
        => _axisTint is { } tint ? Vector4.Lerp(baseColor, new Vector4(tint.X, tint.Y, tint.Z, baseColor.W), amount) : baseColor;
}
