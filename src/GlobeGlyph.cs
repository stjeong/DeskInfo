using System.Drawing.Drawing2D;

namespace DeskInfo;

/// <summary>Clickable globe that opens a web page. Drawn from the control size, which the form sets from the font.</summary>
internal sealed class GlobeGlyph : Control
{
    private bool _hover;

    public GlobeGlyph()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        // No double-click: in this window a double-click means refresh.
        SetStyle(ControlStyles.Selectable | ControlStyles.StandardDoubleClick, false);
        TabStop = false;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.Link;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float size = Math.Min(Width, Height);
        float line = Math.Max(1f, size / 14f);
        float d = size - line - 1f;
        if (d <= 0) return;
        var r = new RectangleF((Width - d) / 2f, (Height - d) / 2f, d, d);
        float cx = r.X + d / 2f, cy = r.Y + d / 2f;
        using var pen = new Pen(_hover ? Theme.GlyphHover : Theme.Link, line);
        g.DrawEllipse(pen, r);
        g.DrawEllipse(pen, cx - d * 0.22f, r.Y, d * 0.44f, d); // meridians
        g.DrawLine(pen, r.X, cy, r.Right, cy);                 // equator
        float dy = d * 0.25f, dx = MathF.Sqrt(d * d / 4f - dy * dy);
        g.DrawLine(pen, cx - dx, cy - dy, cx + dx, cy - dy);   // parallels
        g.DrawLine(pen, cx - dx, cy + dy, cx + dx, cy + dy);
    }
}
