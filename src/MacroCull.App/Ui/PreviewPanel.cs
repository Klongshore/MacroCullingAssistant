using System.Drawing.Drawing2D;
using MacroCull.Core.Analysis;

namespace MacroCull.App.Ui;

/// <summary>Large photo view: fit to window or zoomed, with focus peaking and the sharpest-area box.</summary>
internal sealed class PreviewPanel : Control
{
    private static readonly double[] ZoomSteps = [0.25, 0.5, 1, 2, 4];

    private DisplayImage? _image;
    private Image? _placeholder;
    private Bitmap? _fitCache;
    private Size _fitCacheSize;
    private bool _fit = true;
    private double _zoom = 1;
    private PointF _center;
    private Point? _dragFrom;
    private PointF _dragCenter;
    private RegionF? _region;
    private string? _message;
    private Size _lastSize;
    private bool _recenter = true;

    public PreviewPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(28, 28, 28);
        ForeColor = Color.Gainsboro;
    }

    public event EventHandler? ZoomChanged;

    public bool ShowPeaking { get; set { field = value; Invalidate(); } }

    public bool ShowRegion { get; set { field = value; Invalidate(); } } = true;

    public bool IsFit => _fit;

    public string ZoomText => _fit ? "Fit" : $"{_zoom * 100:0}%";

    /// <summary>Shows a small placeholder (the thumbnail) while the full photo loads.</summary>
    public void ShowPlaceholder(Image? thumbnail, RegionF? region, string? message = null)
    {
        _image = null;
        _placeholder = thumbnail;
        _region = region;
        _message = message;
        DropFitCache();
        Invalidate();
    }

    /// <summary>Shows the full photo. The panel does not own it.</summary>
    public void ShowImage(DisplayImage image, RegionF? region)
    {
        var keepView = !_recenter && _lastSize == image.Full.Size;
        _recenter = false;
        _lastSize = image.Full.Size;
        _image = image;
        _placeholder = null;
        _region = region;
        _message = null;
        DropFitCache();
        if (!_fit && !keepView)
        {
            CenterOnRegion();
        }

        Invalidate();
    }

    /// <summary>The next photo shown at a zoom is centred on its sharpest area, not where the last one was.</summary>
    public void RecenterOnNextImage() => _recenter = true;

    public void Clear()
    {
        _recenter = true;
        _image = null;
        _placeholder = null;
        _region = null;
        _message = null;
        DropFitCache();
        Invalidate();
    }

    /// <summary>Switches between fit-to-window and 100%, centred on the sharpest area.</summary>
    public void ToggleZoom()
    {
        if (_fit)
        {
            ZoomTo(1, null);
        }
        else
        {
            SetFit();
        }
    }

    public void SetFit()
    {
        _fit = true;
        Invalidate();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Zooms to <paramref name="zoom"/>; centres on <paramref name="imagePoint"/> or the sharpest area.</summary>
    public void ZoomTo(double zoom, PointF? imagePoint)
    {
        if (_image is null)
        {
            return;
        }

        _fit = false;
        _zoom = zoom;
        if (imagePoint is { } p)
        {
            _center = p;
        }
        else
        {
            CenterOnRegion();
        }

        Clamp();
        Invalidate();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DropFitCache();
        }

        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var full = _image?.Full;
        if (full is null)
        {
            PaintPlaceholder(g);
            return;
        }

        var (scale, origin) = Transform(full.Size);
        if (_fit)
        {
            var dest = new Rectangle((int)origin.X, (int)origin.Y, (int)Math.Round(full.Width * scale), (int)Math.Round(full.Height * scale));
            g.DrawImageUnscaled(FitBitmap(full, dest.Size), dest.Location);
            DrawOverlays(g, full.Size, scale, origin, new RectangleF(0, 0, full.Width, full.Height));
        }
        else
        {
            // Draw only the visible part of the photo.
            var src = RectangleF.Intersect(
                new RectangleF(-origin.X / (float)scale, -origin.Y / (float)scale, ClientSize.Width / (float)scale, ClientSize.Height / (float)scale),
                new RectangleF(0, 0, full.Width, full.Height));
            if (src.Width > 0 && src.Height > 0)
            {
                var dest = new RectangleF(origin.X + (src.X * (float)scale), origin.Y + (src.Y * (float)scale), src.Width * (float)scale, src.Height * (float)scale);
                g.InterpolationMode = scale >= 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(full, dest, src, GraphicsUnit.Pixel);
                DrawOverlays(g, full.Size, scale, origin, src);
            }
        }

        DrawBadge(g, ZoomText);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_image is null)
        {
            return;
        }

        var (scale, origin) = Transform(_image.Full.Size);
        var under = new PointF((e.X - origin.X) / (float)scale, (e.Y - origin.Y) / (float)scale);
        var current = _fit ? scale : _zoom;
        var next = e.Delta > 0
            ? ZoomSteps.FirstOrDefault(z => z > current * 1.01, ZoomSteps[^1])
            : ZoomSteps.LastOrDefault(z => z < current * 0.99, 0);
        if (next <= 0 || next <= FitScale(_image.Full.Size))
        {
            SetFit();
            return;
        }

        // Keep the point under the mouse where it is.
        _fit = false;
        _zoom = next;
        _center = new PointF(
            under.X - ((e.X - (ClientSize.Width / 2f)) / (float)next),
            under.Y - ((e.Y - (ClientSize.Height / 2f)) / (float)next));
        Clamp();
        Invalidate();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (_image is null || e.Button != MouseButtons.Left)
        {
            return;
        }

        if (_fit)
        {
            var (scale, origin) = Transform(_image.Full.Size);
            ZoomTo(1, new PointF((e.X - origin.X) / (float)scale, (e.Y - origin.Y) / (float)scale));
        }
        else
        {
            SetFit();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (!_fit && e.Button == MouseButtons.Left)
        {
            _dragFrom = e.Location;
            _dragCenter = _center;
            Cursor = Cursors.SizeAll;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragFrom is { } from && !_fit)
        {
            _center = new PointF(
                _dragCenter.X - ((e.X - from.X) / (float)_zoom),
                _dragCenter.Y - ((e.Y - from.Y) / (float)_zoom));
            Clamp();
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragFrom = null;
        Cursor = Cursors.Default;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        DropFitCache();
        Clamp();
    }

    private void PaintPlaceholder(Graphics g)
    {
        if (_placeholder is not null)
        {
            var scale = FitScale(_placeholder.Size);
            var w = (int)(_placeholder.Width * scale);
            var h = (int)(_placeholder.Height * scale);
            var x = (ClientSize.Width - w) / 2;
            var y = (ClientSize.Height - h) / 2;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(_placeholder, new Rectangle(x, y, w, h));
            DrawRegion(g, _placeholder.Size, scale, new PointF(x, y));
        }

        DrawBadge(g, _message ?? (_placeholder is null ? string.Empty : "Loading…"));
    }

    private void DrawOverlays(Graphics g, Size imageSize, double scale, PointF origin, RectangleF visible)
    {
        if (ShowPeaking && _image?.Peaking is { } peaking)
        {
            var k = (float)peaking.Width / imageSize.Width;
            var src = new RectangleF(visible.X * k, visible.Y * k, visible.Width * k, visible.Height * k);
            var dest = new RectangleF(origin.X + (visible.X * (float)scale), origin.Y + (visible.Y * (float)scale), visible.Width * (float)scale, visible.Height * (float)scale);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(peaking, dest, src, GraphicsUnit.Pixel);
        }

        DrawRegion(g, imageSize, scale, origin);
    }

    private void DrawRegion(Graphics g, Size imageSize, double scale, PointF origin)
    {
        if (!ShowRegion || _region is not { } r)
        {
            return;
        }

        var rect = new RectangleF(
            origin.X + (float)(r.X * imageSize.Width * scale),
            origin.Y + (float)(r.Y * imageSize.Height * scale),
            (float)(r.Width * imageSize.Width * scale),
            (float)(r.Height * imageSize.Height * scale));
        using var pen = new Pen(Color.FromArgb(220, 255, 210, 0), 2) { DashStyle = DashStyle.Dash };
        g.SmoothingMode = SmoothingMode.None;
        g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
    }

    private void DrawBadge(Graphics g, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var size = TextRenderer.MeasureText(g, text, Font);
        var box = new Rectangle(8, 8, size.Width + 10, size.Height + 4);
        using var back = new SolidBrush(Color.FromArgb(160, 0, 0, 0));
        g.FillRectangle(back, box);
        TextRenderer.DrawText(g, text, Font, box, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    private double FitScale(Size size) =>
        size.Width <= 0 || size.Height <= 0 || ClientSize.Width <= 0 || ClientSize.Height <= 0
            ? 1
            : Math.Min(1.0, Math.Min((double)ClientSize.Width / size.Width, (double)ClientSize.Height / size.Height));

    /// <summary>Screen pixels per photo pixel, and where the photo's top-left corner lands.</summary>
    private (double Scale, PointF Origin) Transform(Size size)
    {
        if (_fit)
        {
            var s = FitScale(size);
            return (s, new PointF((float)((ClientSize.Width - (size.Width * s)) / 2), (float)((ClientSize.Height - (size.Height * s)) / 2)));
        }

        return (_zoom, new PointF(
            (float)((ClientSize.Width / 2.0) - (_center.X * _zoom)),
            (float)((ClientSize.Height / 2.0) - (_center.Y * _zoom))));
    }

    private void CenterOnRegion()
    {
        if (_image is null)
        {
            return;
        }

        var r = _region ?? new RegionF(0.25, 0.25, 0.5, 0.5);
        _center = new PointF((float)(r.CenterX * _image.Full.Width), (float)(r.CenterY * _image.Full.Height));
        Clamp();
    }

    private void Clamp()
    {
        if (_image is null || _fit)
        {
            return;
        }

        var size = _image.Full.Size;
        var halfW = ClientSize.Width / 2f / (float)_zoom;
        var halfH = ClientSize.Height / 2f / (float)_zoom;
        _center.X = size.Width <= 2 * halfW ? size.Width / 2f : Math.Clamp(_center.X, halfW, size.Width - halfW);
        _center.Y = size.Height <= 2 * halfH ? size.Height / 2f : Math.Clamp(_center.Y, halfH, size.Height - halfH);
    }

    private Bitmap FitBitmap(Bitmap full, Size size)
    {
        size = new Size(Math.Max(1, size.Width), Math.Max(1, size.Height));
        if (_fitCache is not null && _fitCacheSize == size)
        {
            return _fitCache;
        }

        DropFitCache();
        var bitmap = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(full, new Rectangle(Point.Empty, size));
        }

        _fitCache = bitmap;
        _fitCacheSize = size;
        return bitmap;
    }

    private void DropFitCache()
    {
        _fitCache?.Dispose();
        _fitCache = null;
    }
}
