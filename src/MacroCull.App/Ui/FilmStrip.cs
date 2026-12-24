using System.Globalization;
using MacroCull.Core.Decisions;
using MacroCull.Core.Library;

namespace MacroCull.App.Ui;

/// <summary>The frames of the current group in a row, with scores, suggestions and decisions.</summary>
internal sealed class FilmStrip : Control
{
    private readonly HScrollBar _scroll = new() { Dock = DockStyle.Bottom };
    private IReadOnlyList<Shot> _shots = [];

    public FilmStrip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Style.Back;
        ForeColor = Style.Text;
        Controls.Add(_scroll);
        _scroll.Scroll += (_, _) => Invalidate();
    }

    public event EventHandler? SelectedIndexChanged;

    private int TileWidth => LogicalToDeviceUnits(150);

    private int Gap => LogicalToDeviceUnits(6);

    public ThumbCache? Thumbs { get; set; }

    public int SelectedIndex { get; private set; } = -1;

    public Shot? SelectedShot => SelectedIndex >= 0 && SelectedIndex < _shots.Count ? _shots[SelectedIndex] : null;

    public IReadOnlyList<Shot> Shots => _shots;

    public void SetShots(IReadOnlyList<Shot> shots, int selected)
    {
        _shots = shots;
        UpdateScroll();
        Select(selected, raise: false);
        Invalidate();
    }

    public void Select(int index, bool raise = true)
    {
        index = _shots.Count == 0 ? -1 : Math.Clamp(index, 0, _shots.Count - 1);
        SelectedIndex = index;
        EnsureVisible(index);
        Invalidate();
        if (raise)
        {
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var height = ClientSize.Height - (_scroll.Visible ? _scroll.Height : 0);
        for (var i = 0; i < _shots.Count; i++)
        {
            var x = (i * (TileWidth + Gap)) - _scroll.Value + Gap;
            if (x + TileWidth < 0)
            {
                continue;
            }

            if (x > ClientSize.Width)
            {
                break;
            }

            DrawTile(g, _shots[i], new Rectangle(x, 4, TileWidth, height - 8), i, i == SelectedIndex);
        }

        if (_shots.Count == 0)
        {
            TextRenderer.DrawText(g, "Open a folder or memory card to start.", Font, ClientRectangle, Style.Dim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var index = (e.X + _scroll.Value - Gap) / (TileWidth + Gap);
        if (index >= 0 && index < _shots.Count)
        {
            Select(index);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_scroll.Enabled)
        {
            _scroll.Value = Math.Clamp(_scroll.Value - (e.Delta / 120 * (TileWidth + Gap)), 0, Math.Max(0, _scroll.Maximum - _scroll.LargeChange + 1));
            Invalidate();
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateScroll();
    }

    private void DrawTile(Graphics g, Shot shot, Rectangle tile, int index, bool selected)
    {
        using (var back = new SolidBrush(selected ? Style.Selected : Style.Panel))
        {
            g.FillRectangle(back, tile);
        }

        // Decision border.
        var decisionColor = shot.Decision.Pick switch
        {
            Pick.Keep => Style.KeepColor,
            Pick.Reject => Style.RejectColor,
            _ => Color.Empty,
        };
        if (decisionColor != Color.Empty)
        {
            using var pen = new Pen(decisionColor, 4);
            g.DrawRectangle(pen, tile.X + 2, tile.Y + 2, tile.Width - 4, tile.Height - 4);
        }

        var textHeight = (Font.Height * 2) + 6;
        var imageArea = new Rectangle(tile.X + 6, tile.Y + 6, tile.Width - 12, Math.Max(10, tile.Height - textHeight - 10));
        var thumb = Thumbs?.Get(shot);
        if (thumb is not null)
        {
            var scale = Math.Min((double)imageArea.Width / thumb.Width, (double)imageArea.Height / thumb.Height);
            var w = (int)(thumb.Width * scale);
            var h = (int)(thumb.Height * scale);
            var dest = new Rectangle(imageArea.X + ((imageArea.Width - w) / 2), imageArea.Y + ((imageArea.Height - h) / 2), w, h);
            g.DrawImage(thumb, dest);
            if (shot.Decision.Pick == Pick.Reject)
            {
                using var veil = new SolidBrush(Color.FromArgb(130, 0, 0, 0));
                g.FillRectangle(veil, dest);
            }
        }
        else
        {
            TextRenderer.DrawText(g, shot.AnalysisError is null ? "…" : "Can't read", Font, imageArea, Style.Dim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        // Frame number badge.
        TextRenderer.DrawText(g, (index + 1).ToString(CultureInfo.CurrentCulture), Font, new Point(imageArea.X + 2, imageArea.Y + 2), Color.White, Color.FromArgb(0, 0, 0));

        var line1 = new Rectangle(tile.X + 6, imageArea.Bottom + 3, tile.Width - 12, Font.Height + 2);
        var line2 = new Rectangle(tile.X + 6, line1.Bottom, tile.Width - 12, Font.Height + 2);
        var score = shot.Analysis is { } a ? a.Sharpness.Score.ToString("0", CultureInfo.CurrentCulture) : "–";
        TextRenderer.DrawText(g, $"Sharp {score}", Font, line1, ForeColor, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, Style.VerdictText(shot.Suggestion.Verdict), Font, line1, Style.VerdictColor(shot.Suggestion.Verdict),
            TextFormatFlags.Right | TextFormatFlags.EndEllipsis);

        var decision = shot.Decision.Pick switch
        {
            Pick.Keep => shot.Decision.Stars > 0 ? new string('★', shot.Decision.Stars) : "Keep",
            Pick.Reject => "Reject",
            _ => string.Empty,
        };
        TextRenderer.DrawText(g, decision, Font, line2, shot.Decision.Pick == Pick.Reject ? Style.RejectColor : Style.StarColor,
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, Path.GetFileNameWithoutExtension(shot.PrimaryPath), Font, line2, Style.Dim, TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
    }

    private void UpdateScroll()
    {
        var total = (_shots.Count * (TileWidth + Gap)) + Gap;
        var visible = Math.Max(1, ClientSize.Width);
        _scroll.Visible = total > visible;
        _scroll.Minimum = 0;
        _scroll.Maximum = Math.Max(0, total - 1);
        _scroll.LargeChange = visible;
        _scroll.SmallChange = TileWidth + Gap;
        _scroll.Value = Math.Clamp(_scroll.Value, 0, Math.Max(0, total - visible));
    }

    private void EnsureVisible(int index)
    {
        if (index < 0 || !_scroll.Visible)
        {
            return;
        }

        var left = (index * (TileWidth + Gap)) + Gap;
        var right = left + TileWidth + Gap;
        var max = Math.Max(0, _scroll.Maximum - _scroll.LargeChange + 1);
        if (left < _scroll.Value)
        {
            _scroll.Value = Math.Clamp(left - Gap, 0, max);
        }
        else if (right > _scroll.Value + ClientSize.Width)
        {
            _scroll.Value = Math.Clamp(right - ClientSize.Width, 0, max);
        }
    }
}
