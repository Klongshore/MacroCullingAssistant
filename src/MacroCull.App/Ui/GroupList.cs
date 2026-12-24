using System.Globalization;
using MacroCull.Core.Decisions;
using MacroCull.Core.Grouping;

namespace MacroCull.App.Ui;

/// <summary>The list of bursts, focus stacks and single shots down the left side.</summary>
internal sealed class GroupList : ListBox
{
    public GroupList()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        IntegralHeight = false;
        BorderStyle = BorderStyle.None;
        BackColor = Style.Back;
        ForeColor = Style.Text;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }

    public ThumbCache? Thumbs { get; set; }

    private int ThumbWidth => LogicalToDeviceUnits(84);

    public ShotGroup? SelectedGroup => SelectedItem as ShotGroup;

    public void RefreshGroup(ShotGroup group)
    {
        var index = Items.IndexOf(group);
        if (index >= 0)
        {
            Invalidate(GetItemRectangle(index));
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ItemHeight = Math.Min(255, Math.Max((Font.Height * 3) + 14, LogicalToDeviceUnits(66)));
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count || Items[e.Index] is not ShotGroup group)
        {
            return;
        }

        var g = e.Graphics;
        var selected = (e.State & DrawItemState.Selected) != 0;
        using (var back = new SolidBrush(selected ? Style.Selected : (e.Index % 2 == 0 ? Style.Back : Style.Panel)))
        {
            g.FillRectangle(back, e.Bounds);
        }

        var kindColor = group.Kind switch
        {
            GroupKind.FocusStack => Color.FromArgb(170, 110, 230),
            GroupKind.Burst => Color.FromArgb(80, 160, 230),
            _ => Style.Dim,
        };
        using (var bar = new SolidBrush(kindColor))
        {
            g.FillRectangle(bar, e.Bounds.X, e.Bounds.Y + 2, 4, e.Bounds.Height - 4);
        }

        var thumbArea = new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 4, ThumbWidth, e.Bounds.Height - 8);
        if (Thumbs?.Get(group.Cover) is { } thumb)
        {
            var scale = Math.Min((double)thumbArea.Width / thumb.Width, (double)thumbArea.Height / thumb.Height);
            var w = (int)(thumb.Width * scale);
            var h = (int)(thumb.Height * scale);
            g.DrawImage(thumb, new Rectangle(thumbArea.X + ((thumbArea.Width - w) / 2), thumbArea.Y + ((thumbArea.Height - h) / 2), w, h));
        }

        var textX = thumbArea.Right + 8;
        var width = e.Bounds.Right - textX - 4;
        var lineH = Font.Height + 1;
        var y = e.Bounds.Y + 4;
        using var bold = new Font(Font, FontStyle.Bold);
        TextRenderer.DrawText(g, group.Title, bold, new Rectangle(textX, y, width, lineH), ForeColor, TextFormatFlags.EndEllipsis);
        y += lineH;
        TextRenderer.DrawText(g, group.StartTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), Font,
            new Rectangle(textX, y, width, lineH), Style.Dim, TextFormatFlags.EndEllipsis);
        y += lineH;

        var keeps = group.Shots.Count(s => s.Decision.Pick == Pick.Keep);
        var rejects = group.Shots.Count(s => s.Decision.Pick == Pick.Reject);
        var undecided = group.Shots.Count - keeps - rejects;
        var suggestedRejects = group.Shots.Count(s => s.Suggestion.SuggestedPick == Pick.Reject);
        var status = undecided == group.Shots.Count
            ? (suggestedRejects > 0 ? $"{suggestedRejects} suggested reject{(suggestedRejects == 1 ? string.Empty : "s")}" : "Undecided")
            : $"{keeps} keep, {rejects} reject" + (undecided > 0 ? $", {undecided} to go" : string.Empty);
        var statusColor = undecided == 0 ? Style.KeepColor : (undecided == group.Shots.Count ? Style.Dim : Style.StarColor);
        TextRenderer.DrawText(g, status, Font, new Rectangle(textX, y, width, lineH), statusColor, TextFormatFlags.EndEllipsis);
    }
}
