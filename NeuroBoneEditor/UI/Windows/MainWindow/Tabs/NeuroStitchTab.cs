using System;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs;

/// <summary>Puts pieces of different mods together into one new mod, in the same 3D view as NeuroFit.</summary>
public sealed class NeuroStitchTab(SculptTab sculpt) : ITab<MainTabType>
{
    public ReadOnlySpan<byte> Label
        => "NeuroStitch"u8;

    public MainTabType Identifier
        => MainTabType.Stitch;

    public void DrawContent()
        => sculpt.DrawFitPage(sculpt.DrawStitchTop);
}
