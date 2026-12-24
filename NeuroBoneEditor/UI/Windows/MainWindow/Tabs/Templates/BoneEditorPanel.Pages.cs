using NeuroBoneEditor.Features;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>Templates, profiles and presets share this 3D view. Each of them keeps how it was turned and zoomed while you are on another page.</summary>
public partial class BoneEditorPanel
{
    private sealed class PageView
    {
        public float Yaw, Pitch = 0.1f, Scale = 400f, FramedScale;
        public Vector3 Center;
        public Vector2 Pan, FramedSize;
        public int FramedPart = -1, FrameKey;
        public bool FaceForward = true, WholeFrame;
        public ViewerPose? PoseBefore;
        public ViewerPose LookPose = ViewerPose.A;
        public VitruvianFrame? Frame;
        public Dictionary<string, Matrix4x4>? OtherLimbs;
    }

    private readonly PageView?[] _pages = new PageView?[3];

    // Which one is in the view now, or -1 before the first.
    private int _pageNow = -1;

    /// <summary>The window was opened: every page starts from the front again, and the templates as the Vitruvian Man with the circle and square.</summary>
    public void WindowOpened()
    {
        Array.Clear(_pages);
        _pageNow = -1;
        if (!IsEditorActive)
            _viewPose = null;
        (_configuration.EditorConfiguration.ShowPerfectFrame, _configuration.EditorConfiguration.ShowRuler) = (true, false);
    }

    /// <param name="page">0 for templates and the editor, 1 for profiles, 2 for presets.</param>
    private void TurnToPage(int page)
    {
        if (page == _pageNow)
            return;

        if (_pageNow >= 0)
        {
            _pages[_pageNow] = new PageView
            {
                Yaw = _viewYaw, Pitch = _viewPitch, Scale = _viewScale, FramedScale = _framedScale, Center = _viewCenter, Pan = _viewPan, FramedSize = _framedSize,
                FramedPart = _viewFramedPart, FrameKey = _lookFrameKey, FaceForward = _viewFaceForward, WholeFrame = _showWholeFrame, PoseBefore = _poseBefore,
                LookPose = _lookPose, Frame = _lookFrame, OtherLimbs = _otherLimbs,
            };
        }

        _pageNow = page;
        var view = _pages[page] ?? new PageView();
        (_viewYaw, _viewPitch, _viewScale, _framedScale, _viewCenter, _viewPan, _framedSize) = (view.Yaw, view.Pitch, view.Scale, view.FramedScale, view.Center, view.Pan, view.FramedSize);
        (_viewFramedPart, _lookFrameKey, _viewFaceForward, _showWholeFrame, _poseBefore) = (view.FramedPart, view.FrameKey, view.FaceForward, view.WholeFrame, view.PoseBefore);
        (_lookPose, _lookFrame, _otherLimbs) = (view.LookPose, view.Frame, view.OtherLimbs);
        _viewDragging = false;
        if (_pages[page] == null)
            ResetView();
    }
}
