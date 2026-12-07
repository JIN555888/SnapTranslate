using System.Drawing.Drawing2D;

namespace SnapTranslate;

/// <summary>
/// 화면 전체를 덮고 마우스 드래그로 사각 영역을 고르게 하는 창.
/// keepFocus 로 만들면 창이 포커스를 가져가지 않는다 — 게임 등 원래 쓰던 프로그램이 포커스를 잃지 않게 하기 위함.
/// 그 경우 키 입력을 받지 못하므로 Esc 취소는 밖에서 전역 단축키로 걸어 <see cref="Cancel"/> 을 호출한다.
/// </summary>
internal sealed class OverlayForm : Form
{
    private const int WM_DPICHANGED = 0x02E0;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private readonly Bitmap _shot;   // 원본 화면 (소유권은 호출자)
    private readonly Bitmap _dim;    // 어둡게 만든 사본
    private readonly bool _keepFocus;
    private readonly Color _lineColor;   // 드래그 선 색
    private readonly int _lineWidth;     // 드래그 선 두께(픽셀)
    private readonly TaskCompletionSource<Rectangle?> _done = new();
    private Point _start;
    private bool _dragging;
    private Rectangle _selection;

    // 안내 문구와 크기 표시. 좌표는 이 창 기준(가상 화면 왼쪽 위가 0,0)
    private const string HintText = "끌어서 번역할 영역을 고르세요   ·   Esc 또는 오른쪽 클릭: 취소";
    private readonly Rectangle _monitor;      // 단축키를 누를 때 마우스가 있던 모니터
    private Rectangle _hintRect;              // 안내 문구를 그린 자리(지울 때 씀)
    private Rectangle _sizeRect;              // 크기 표시를 그린 자리
    private Font? _font;
    private int _fontDpi;

    public OverlayForm(Bitmap shot, Rectangle virtualScreen, bool keepFocus, Color lineColor, int lineWidth, int dimPercent)
    {
        _shot = shot;
        _keepFocus = keepFocus;
        _lineColor = lineColor;
        _lineWidth = Math.Clamp(lineWidth, 1, 10);
        _monitor = Screen.FromPoint(Cursor.Position).Bounds;
        _monitor.Offset(-virtualScreen.X, -virtualScreen.Y);
        _dim = new Bitmap(shot);
        // 고르지 않은 부분을 어둡게 하는 정도(0~90%)를 검은색의 불투명도로 바꾼다
        int alpha = (int)Math.Round(Math.Clamp(dimPercent, 0, 90) * 255 / 100.0);
        if (alpha > 0)
        {
            using var g = Graphics.FromImage(_dim);
            using var shade = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0));
            g.FillRectangle(shade, 0, 0, _dim.Width, _dim.Height);
        }

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = virtualScreen;
        ShowInTaskbar = false;
        // TopMost 속성은 창을 띄울 때 포커스를 가져오므로, 포커스 유지 모드에서는 CreateParams 의 확장 스타일로 맨 위에 둔다
        if (!keepFocus) TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
    }

    protected override bool ShowWithoutActivation => _keepFocus;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            if (_keepFocus) cp.ExStyle |= WS_EX_TOPMOST | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    /// <summary>창을 띄우고 선택이 끝날 때까지 기다린다. 취소하면 null, 고르면 캡처 그림 기준 픽셀 좌표</summary>
    public Task<Rectangle?> PickAsync()
    {
        Show();
        if (!_keepFocus) Activate();
        return _done.Task;
    }

    /// <summary>선택을 취소한다(Esc)</summary>
    public void Cancel() => Finish(false);

    private void Finish(bool ok)
    {
        if (_done.Task.IsCompleted) return;
        _done.SetResult(ok ? _selection : null);
        Hide();
    }

    protected override void WndProc(ref Message m)
    {
        // 그림과 창이 1:1 로 맞아야 하므로 DPI 변경에 따른 자동 크기 조정을 막는다
        if (m.Msg == WM_DPICHANGED) return;
        base.WndProc(ref m);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // 배경은 OnPaint 에서 그림으로 다 덮으므로 지우지 않는다(깜박임 방지)
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_dim, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);

        if (_selection.Width > 0 && _selection.Height > 0)
        {
            // 선택 영역만 원래 밝기로 보여 준다
            g.DrawImage(_shot, _selection, _selection, GraphicsUnit.Pixel);
            // 선은 고른 영역 바깥쪽으로 그려서 두꺼워도 안쪽 글자를 가리지 않게 한다
            var outline = _selection;
            outline.Inflate((_lineWidth + 1) / 2, (_lineWidth + 1) / 2);
            using var pen = new Pen(_lineColor, _lineWidth);
            g.DrawRectangle(pen, outline);
        }

        // 고르기 전에는 사용법을, 고르는 중에는 영역 크기를 보인다
        if (!_dragging && _selection.IsEmpty)
        {
            _hintRect = HintRect(g);
            if (_hintRect.IntersectsWith(e.ClipRectangle)) DrawPill(g, _hintRect, HintText);
        }
        else if (_dragging && _selection.Width > 0 && _selection.Height > 0)
        {
            string size = SizeText();
            _sizeRect = SizeRect(g, size);
            DrawPill(g, _sizeRect, size);
        }
    }

    private float DpiScale => DeviceDpi / 96f;

    /// <summary>점검용(--shot): 창을 띄우지 않고 선택 화면을 그림으로 그린다. 돌려주는 그림은 마우스가 있는 모니터 부분</summary>
    internal Bitmap RenderForTest(Rectangle selection, bool dragging)
    {
        _selection = selection;
        _dragging = dragging;
        using var all = new Bitmap(_shot.Width, _shot.Height);
        using (var g = Graphics.FromImage(all))
            OnPaint(new PaintEventArgs(g, new Rectangle(Point.Empty, all.Size)));
        return all.Clone(Rectangle.Intersect(_monitor, new Rectangle(Point.Empty, all.Size)), all.PixelFormat);
    }

    /// <summary>점검용: 마우스가 있는 모니터 영역(이 창 기준 좌표)</summary>
    internal Rectangle MonitorArea => _monitor;

    private Font LabelFont()
    {
        if (_font == null || _fontDpi != DeviceDpi)
        {
            _font?.Dispose();
            _font = new Font(Theme.FontName, 14 * DpiScale, GraphicsUnit.Pixel);
            _fontDpi = DeviceDpi;
        }
        return _font;
    }

    private string SizeText() => $"{_selection.Width} × {_selection.Height}";

    /// <summary>글 둘레에 여백을 둔 둥근 상자 크기</summary>
    private Size PillSize(Graphics g, string text)
    {
        Size text_ = TextRenderer.MeasureText(g, text, LabelFont(), Size.Empty, TextFormatFlags.NoPadding);
        return new Size(text_.Width + (int)(24 * DpiScale), text_.Height + (int)(12 * DpiScale));
    }

    /// <summary>안내 문구 자리: 마우스가 있던 모니터의 위쪽 가운데</summary>
    private Rectangle HintRect(Graphics g)
    {
        Size size = PillSize(g, HintText);
        return new Rectangle(_monitor.Left + (_monitor.Width - size.Width) / 2, _monitor.Top + (int)(24 * DpiScale), size.Width, size.Height);
    }

    /// <summary>크기 표시 자리: 고른 영역 오른쪽 아래 바깥. 화면 밖으로 나가면 안쪽으로 들인다</summary>
    private Rectangle SizeRect(Graphics g, string text)
    {
        Size size = PillSize(g, text);
        int gap = (int)(6 * DpiScale) + _lineWidth;
        Rectangle area = Screen.FromRectangle(RectangleToScreen(_selection)).Bounds;
        area = RectangleToClient(area);
        int x = _selection.Right - size.Width;
        int y = _selection.Bottom + gap;
        if (y + size.Height > area.Bottom) y = _selection.Bottom - size.Height - gap;
        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - size.Width));
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - size.Height));
        return new Rectangle(x, y, size.Width, size.Height);
    }

    private void DrawPill(Graphics g, Rectangle rect, string text)
    {
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int radius = rect.Height / 2;
        using (var path = new GraphicsPath())
        {
            path.AddArc(rect.Left, rect.Top, radius * 2, rect.Height, 90, 180);
            path.AddArc(rect.Right - radius * 2, rect.Top, radius * 2, rect.Height, 270, 180);
            path.CloseFigure();
            using var fill = new SolidBrush(Color.FromArgb(225, 28, 30, 36));
            g.FillPath(fill, path);
        }
        g.SmoothingMode = smoothing;
        TextRenderer.DrawText(g, text, LabelFont(), rect, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            Finish(false);
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        _dragging = true;
        _start = e.Location;
        Invalidate(_hintRect);   // 고르기 시작하면 안내 문구를 지운다
        UpdateSelection(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging) UpdateSelection(e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!_dragging || e.Button != MouseButtons.Left) return;
        _dragging = false;
        UpdateSelection(e.Location);
        Finish(true);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) Finish(false);
        base.OnKeyDown(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // 밖에서 창이 닫혀도 기다리는 쪽이 멈춰 있지 않게 한다
        _done.TrySetResult(null);
        base.OnFormClosed(e);
    }

    private void UpdateSelection(Point current)
    {
        var old = _selection;
        var rect = Rectangle.FromLTRB(
            Math.Min(_start.X, current.X), Math.Min(_start.Y, current.Y),
            Math.Max(_start.X, current.X), Math.Max(_start.Y, current.Y));
        rect.Intersect(new Rectangle(0, 0, _shot.Width, _shot.Height));
        _selection = rect;

        // 바뀐 부분만 다시 그린다(크기 표시가 있던 자리와 새로 그릴 자리 포함)
        var dirty = Rectangle.Union(old, rect);
        dirty.Inflate(_lineWidth + 4, _lineWidth + 4);
        Invalidate(dirty);
        if (!_sizeRect.IsEmpty) Invalidate(_sizeRect);
        if (!rect.IsEmpty)
        {
            using var g = CreateGraphics();
            Invalidate(SizeRect(g, SizeText()));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _dim.Dispose();
            _font?.Dispose();
        }
        base.Dispose(disposing);
    }
}
