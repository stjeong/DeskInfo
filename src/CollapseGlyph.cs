using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace DeskInfo;

/// <summary>
/// Clickable triangle next to a service name: pointing down (▼) while the section is expanded, right (▶) while
/// collapsed. Drawn from the control size, which the panel sets from the DPI-scaled header font.
/// </summary>
internal sealed class CollapseGlyph : Control
{
    private bool _collapsed;
    private bool _hover;

    public CollapseGlyph()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        // No double-click: two quick clicks are two toggles.
        SetStyle(ControlStyles.Selectable | ControlStyles.StandardDoubleClick, false);
        TabStop = false;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PushButton;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Collapsed
    {
        get => _collapsed;
        set
        {
            if (_collapsed == value) return;
            _collapsed = value;
            Invalidate();
        }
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

        // The triangle fills a centred square 55% of the control; the rest is click margin.
        float h = Math.Min(Width, Height) * 0.55f / 2f;
        float cx = Width / 2f, cy = Height / 2f;
        PointF[] pts = _collapsed
            ? [new(cx - h * 0.75f, cy - h), new(cx + h * 0.85f, cy), new(cx - h * 0.75f, cy + h)]   // ▶
            : [new(cx - h, cy - h * 0.75f), new(cx + h, cy - h * 0.75f), new(cx, cy + h * 0.85f)];  // ▼
        using var brush = new SolidBrush(_hover ? Color.FromArgb(40, 40, 40) : Color.FromArgb(120, 120, 120));
        g.FillPolygon(brush, pts);
    }
}
