using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VoK.HealersHelper;

internal sealed class StatusHudWindow : Form
{
    private const double EditDurationSeconds = 20.0;
    private static readonly double TimestampFrequency = Stopwatch.Frequency;

    private readonly IHealerEngineView _engine;
    private readonly HudSurface _surface = new();
    private readonly FontFamily _family = new("Segoe UI");
    private readonly DynamicTextFitter _textFitter = new();
    private int _lastRenderedColorArgb;
    private int _lastRenderedFontSize = -1;
    private bool _lastRenderedShowDragBox;

    private Settings _settings;
    private int _revision = -1;
    private bool _appliedExcludeFromCapture;
    private double _editUntil = double.NegativeInfinity;
    private double _nextRaise;
    private double _nextScreenCheck;
    private double _lastMove;
    private double _lastErrorLog = -100;
    private bool _editing;
    private bool _movingProgrammatically;
    private bool _positionDirty;
    private bool _needsPosition = true;
    private string _lastRenderKey = "";
    private Rectangle _screen;
    private IntPtr _lastGameWindow;
    private IntPtr _foreground;
    private bool _foregroundAllowed;
    private uint _gamePid;

    internal HudSurface Surface => _surface;
    internal StatusHudFrame LastFrame { get; private set; }
    internal bool AllowClose { get; set; }

    public StatusHudWindow(IHealerEngineView engine)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _settings = _engine.GetSettings();
        _appliedExcludeFromCapture = _settings.ExcludeFromCapture;

        Text = "DDO Healer's Helper Status";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);

        try
        {
            RefreshGameWindowBinding();
            _screen = HudHostHelper.GetTargetScreenBounds(_lastGameWindow);
            _ = Handle;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= NativeHud.Layered | NativeHud.NoActivate | NativeHud.ToolWindow;
            if (!_editing)
            {
                p.ExStyle |= NativeHud.Transparent;
            }
            return p;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _lastRenderKey = "";
        _needsPosition = true;
        HudHostHelper.SetClickThrough(Handle, !_editing);
        _appliedExcludeFromCapture = _settings.ExcludeFromCapture;
        HudHostHelper.ApplyCaptureExclusion(Handle, _settings.ExcludeFromCapture);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!AllowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnPaint(PaintEventArgs e) { }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeHud.WmNcHitTest)
        {
            m.Result = _editing ? new IntPtr(NativeHud.HtCaption) : new IntPtr(NativeHud.HtTransparent);
            return;
        }

        if (m.Msg == NativeHud.WmMouseActivate)
        {
            m.Result = new IntPtr(NativeHud.MaNoActivate);
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        if (_editing && !_movingProgrammatically)
        {
            _positionDirty = true;
            _lastMove = NowSeconds();
        }
    }

    internal void BeginMove() => _editUntil = NowSeconds() + EditDurationSeconds;

    internal void FlushPositionIfDirty()
    {
        if (!_positionDirty) return;
        double x = Math.Clamp((Left - _screen.Left) / (double)Math.Max(1, _screen.Width - Width), 0.0, 1.0);
        double y = Math.Clamp((Top - _screen.Top) / (double)Math.Max(1, _screen.Height - Height), 0.0, 1.0);
        _positionDirty = false;
        _settings.StatusHudX = x;
        _settings.StatusHudY = y;
        _engine.SaveStatusPosition(x, y);
    }

    internal void RenderForSmoke(StatusHudFrame frame, bool forceReposition = false)
    {
        RefreshGameWindowBinding();
        _screen = HudHostHelper.GetTargetScreenBounds(_lastGameWindow);
        RenderFrame(frame, forceReposition || _needsPosition);
    }

    private void RefreshGameWindowBinding()
    {
        IntPtr gw = _engine.GameWindow;
        if (gw != _lastGameWindow)
        {
            _lastGameWindow = gw;
            _foreground = IntPtr.Zero;
            if (gw != IntPtr.Zero)
                NativeHud.GetWindowThreadProcessId(gw, out _gamePid);
            else
                _gamePid = 0;
        }
    }

    internal void TickFrame(double now)
    {
        if (IsDisposed || Disposing) return;

        try
        {
            RefreshGameWindowBinding();
            bool editing = now < _editUntil;
            if (_positionDirty && (!editing || now - _lastMove > 0.5))
            {
                FlushPositionIfDirty();
            }

            if (editing != _editing)
            {
                _editing = editing;
                _lastRenderKey = "";
                if (IsHandleCreated)
                {
                    HudHostHelper.SetClickThrough(Handle, !editing);
                }
            }

            int revision = _engine.SettingsRevision;
            if (revision != _revision)
            {
                _settings = _engine.GetSettings();
                _revision = revision;
                _lastRenderKey = "";
                if (!_editing && !_positionDirty)
                {
                    _needsPosition = true;
                }
                if (IsHandleCreated && _settings.ExcludeFromCapture != _appliedExcludeFromCapture)
                {
                    _appliedExcludeFromCapture = _settings.ExcludeFromCapture;
                    HudHostHelper.ApplyCaptureExclusion(Handle, _settings.ExcludeFromCapture);
                }
            }

            if (now >= _nextScreenCheck)
            {
                var screen = HudHostHelper.GetTargetScreenBounds(_lastGameWindow);
                if (screen != _screen)
                {
                    _screen = screen;
                    if (!_editing && !_positionDirty)
                    {
                        _needsPosition = true;
                    }
                }

                _nextScreenCheck = now + 1.0;
            }

            var live = _engine.View();
            bool foreground = HudHostHelper.ForegroundAllowed(_lastGameWindow, _gamePid, ref _foreground, ref _foregroundAllowed);
            double editRemaining = editing ? Math.Max(0.0, _editUntil - now) : 0.0;
            var frame = StatusHudPresentation.Compute(live, _settings, editing, editRemaining);

            bool display = frame.Visible && (editing || foreground);
            if (!display)
            {
                if (Visible)
                {
                    Hide();
                }

                return;
            }

            string renderKey = $"{frame.Text}|{frame.FontSizePixels}|{frame.TextColorArgb}|{frame.ShowDragBox}|{frame.DragHint}";
            if (renderKey != _lastRenderKey || _needsPosition)
            {
                RenderFrame(frame, _needsPosition);
                _lastRenderKey = renderKey;
            }

            if (!Visible)
            {
                Show();
                _nextRaise = 0;
            }

            if (now >= _nextRaise && IsHandleCreated)
            {
                NativeHud.SetWindowPos(Handle, NativeHud.HwndTopMost, 0, 0, 0, 0, NativeHud.SwpTopMostFlags);
                _nextRaise = now + 0.5;
            }
        }
        catch (Exception e)
        {
            if (now - _lastErrorLog > 15.0)
            {
                _engine.Report("Status HUD rendering error: " + e);
                _lastErrorLog = now;
            }
        }
    }

    private void RenderFrame(StatusHudFrame frame, bool reposition)
    {
        LastFrame = frame;

        if (!frame.Visible)
        {
            _surface.Resize(4, 4);
            var clearGraphics = _surface.Graphics!;
            clearGraphics.CompositingMode = CompositingMode.SourceCopy;
            clearGraphics.Clear(Color.Transparent);
            clearGraphics.Flush();
            if (IsHandleCreated)
            {
                _surface.Present(Handle, Location);
            }

            _textFitter.ResetWidth("dh4.status");
            _lastRenderedColorArgb = 0;
            _lastRenderedFontSize = -1;
            _lastRenderedShowDragBox = false;
            _needsPosition = false;
            return;
        }

        string text = string.IsNullOrWhiteSpace(frame.Text) ? " " : frame.Text;
        int fontPixels = Math.Clamp(frame.FontSizePixels, StatusHudPresentation.MinFontSizePixels, StatusHudPresentation.MaxFontSizePixels);
        bool hasHint = frame.ShowDragBox && !string.IsNullOrWhiteSpace(frame.DragHint);

        const int padX = 8;
        const int padY = 4;
        const int hintGap = 3;
        int maxStatusWidth = Math.Max(64, (_screen.Width > 0 ? _screen.Width : 1920) - 16);
        int maxStatusHeight = Math.Max(24, (_screen.Height > 0 ? _screen.Height : 1080) - 16);

        (float Width, float Height) MeasureBold(string s, float px) =>
            GdiPathTextMeasure.Measure(_family, FontStyle.Bold, px, s);
        (float Width, float Height) MeasureRegular(string s, float px) =>
            GdiPathTextMeasure.Measure(_family, FontStyle.Regular, px, s);

        var (canonTextW, _) = MeasureBold(DynamicTextFitter.CanonicalizeDigits(text), fontPixels);
        var (canonHintW, _) = hasHint
            ? MeasureRegular(DynamicTextFitter.CanonicalizeDigits(frame.DragHint), 11f)
            : (0f, 0f);
        float canonContentW = Math.Max(canonTextW, canonHintW);
        int idealWidth = Math.Min(maxStatusWidth, Math.Max(48, (int)Math.Ceiling(canonContentW) + (padX * 2)));

        bool resetRatchet = reposition
            || frame.TextColorArgb != _lastRenderedColorArgb
            || fontPixels != _lastRenderedFontSize
            || frame.ShowDragBox != _lastRenderedShowDragBox;
        int width = Math.Min(
            maxStatusWidth,
            (int)Math.Ceiling(_textFitter.SmoothWidth(
                "dh4.status",
                idealWidth,
                NowSeconds(),
                shrinkDeltaThreshold: 16f,
                shrinkHoldSeconds: 1.2,
                forceReset: resetRatchet)));
        _lastRenderedColorArgb = frame.TextColorArgb;
        _lastRenderedFontSize = fontPixels;
        _lastRenderedShowDragBox = frame.ShowDragBox;

        float innerAvailW = Math.Max(32f, width - (padX * 2f));
        float availTextH = Math.Max(10f, maxStatusHeight - (padY * 2f) - (hasHint ? 11f + hintGap : 0f));
        FittedTextResult fittedText = _textFitter.Fit(
            "dh4.status.text",
            text,
            fontPixels,
            innerAvailW,
            availTextH,
            MeasureBold);

        FittedTextResult fittedHint = default;
        if (hasHint)
        {
            float availHintH = Math.Max(9f, maxStatusHeight - (padY * 2f) - fittedText.MeasuredHeight - hintGap);
            fittedHint = _textFitter.Fit(
                "dh4.status.hint",
                frame.DragHint,
                11f,
                innerAvailW,
                availHintH,
                MeasureRegular);
        }

        using var path = new GraphicsPath();
        path.AddString(fittedText.Text, _family, (int)FontStyle.Bold, fittedText.FontSize, PointF.Empty, StringFormat.GenericTypographic);
        var bounds = path.GetBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            bounds = new RectangleF(0, 0, fittedText.FontSize, fittedText.FontSize);
        }

        GraphicsPath? hintPath = null;
        try
        {
            RectangleF hintBounds = RectangleF.Empty;
            if (hasHint)
            {
                hintPath = new GraphicsPath();
                hintPath.AddString(fittedHint.Text, _family, (int)FontStyle.Regular, fittedHint.FontSize, PointF.Empty, StringFormat.GenericTypographic);
                hintBounds = hintPath.GetBounds();
            }

            int height = Math.Min(
                maxStatusHeight,
                (int)Math.Ceiling(bounds.Height) + (padY * 2) + (hintPath is not null ? (int)Math.Ceiling(hintBounds.Height) + hintGap : 0));

            bool sizeChanged = _surface.Size.Width != width || _surface.Size.Height != height;
            _surface.Resize(width, height);

            float textX = ((width - bounds.Width) * 0.5f) - bounds.X;
            float textY = padY - bounds.Y;
            using (var shift = new Matrix())
            {
                shift.Translate(textX, textY);
                path.Transform(shift);
            }

            if (hintPath is not null)
            {
                float hintX = ((width - hintBounds.Width) * 0.5f) - hintBounds.X;
                float hintY = padY + bounds.Height + hintGap - hintBounds.Y;
                using var shift = new Matrix();
                shift.Translate(hintX, hintY);
                hintPath.Transform(shift);
            }

            _movingProgrammatically = true;
            try
            {
                ClientSize = _surface.Size;
                if (reposition || (sizeChanged && !_editing))
                {
                    var pos = BannerPresentation.ComputePosition(
                        _screen.Left,
                        _screen.Top,
                        _screen.Width,
                        _screen.Height,
                        Size.Width,
                        Size.Height,
                        _settings.StatusHudX,
                        _settings.StatusHudY);
                    Location = new Point(pos.X, pos.Y);
                }
            }
            finally
            {
                _movingProgrammatically = false;
            }

            _needsPosition = false;

            var g = _surface.Graphics!;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.Clear(Color.Transparent);
            g.CompositingMode = CompositingMode.SourceOver;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (frame.ShowDragBox)
            {
                var pal = UiThemePalette.For(_settings.Theme);
                Color baseCol = Color.FromArgb(pal.SurfaceBaseArgb);
                using var plate = new SolidBrush(Color.FromArgb(215, baseCol.R, baseCol.G, baseCol.B));
                using var border = new Pen(Color.FromArgb(pal.PrimaryArgb), 1.5f);
                g.FillRectangle(plate, 0, 0, width, height);
                g.DrawRectangle(border, 0.75f, 0.75f, width - 1.5f, height - 1.5f);
            }

            RectangleF textClip = frame.ShowDragBox
                ? new RectangleF(2f, 1f, Math.Max(1f, width - 4f), Math.Max(1f, height - 2f))
                : new RectangleF(0f, 0f, width, height);
            g.SetClip(textClip);
            try
            {
                using var outline = new Pen(Color.FromArgb(230, 0, 0, 0), 2.0f) { LineJoin = LineJoin.Round };
                using var fill = new SolidBrush(Color.FromArgb(frame.TextColorArgb));
                g.DrawPath(outline, path);
                g.FillPath(fill, path);
                if (hintPath is not null)
                {
                    using var hintFill = new SolidBrush(Color.FromArgb(235, 220, 232, 248));
                    g.FillPath(hintFill, hintPath);
                }
            }
            finally
            {
                g.ResetClip();
            }

            g.Flush();
            if (IsHandleCreated)
            {
                _surface.Present(Handle, Location);
            }
        }
        finally
        {
            hintPath?.Dispose();
        }
    }

    private static double NowSeconds() => Stopwatch.GetTimestamp() / TimestampFrequency;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _surface.Dispose();
            _family.Dispose();
        }

        base.Dispose(disposing);
    }
}
