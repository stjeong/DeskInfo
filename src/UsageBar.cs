using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace DeskInfo;

/// <summary>Flat, rounded progress bar. Size is set by the owning form (DPI-scaled there).</summary>
internal sealed class UsageBar : Control
{
    private double? _value;

    public UsageBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
    }

    /// <summary>Percent 0–100, or null when unknown.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double? Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = value;
            Invalidate();
        }
    }

    private double? _elapsed;

    /// <summary>Share of the time window already elapsed, 0–100 (the even-pace usage), or null when unknown.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double? ElapsedPercent
    {
        get => _elapsed;
        set
        {
            if (_elapsed == value) return;
            _elapsed = value;
            Invalidate();
        }
    }

    /// <summary>Normal fill colour (below 70%); identifies the service.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color Accent { get; set; } = ClaudeAccent;

    public static readonly Color ClaudeAccent = Color.FromArgb(204, 120, 92);   // terracotta
    public static readonly Color ChatGptAccent = Color.FromArgb(16, 163, 127);  // green

    public Color ColorFor(double? percent) => percent switch
    {
        null => Theme.UnknownPercent,
        >= 90 => Theme.CriticalUsage,
        >= 70 => Theme.HighUsage,
        _ => Accent,
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? BackColor);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        if (rect.Width <= 0 || rect.Height <= 0) return;

        using (var track = RoundedRect(rect))
        using (var brush = new SolidBrush(Theme.BarTrack))
            g.FillPath(brush, track);

        // Elapsed-time zone: what would have been used at an even pace.
        float? markerX = null;
        if (_elapsed is { } el)
        {
            var w = (float)(rect.Width * Math.Clamp(el, 0, 100) / 100.0);
            markerX = rect.X + w;
            if (w > 0)
            {
                using var zone = RoundedRect(new RectangleF(rect.X, rect.Y, Math.Min(Math.Max(w, rect.Height), rect.Width), rect.Height));
                using var zb = new SolidBrush(Theme.BarElapsed);
                g.FillPath(zb, zone);
            }
        }

        if (_value is { } v && v > 0)
            DrawFill(g, rect, v);

        if (markerX is { } x)
        {
            // Pace marker: a dark tick at the elapsed-time position, drawn over the fill.
            var mw = Math.Max(2f, Height / 4f);
            x = Math.Clamp(x, rect.X + mw / 2, rect.Right - mw / 2);
            g.SmoothingMode = SmoothingMode.None;
            using var mb = new SolidBrush(Theme.BarMarker);
            g.FillRectangle(mb, x - mw / 2, 0, mw, Height);
        }
    }

    private void DrawFill(Graphics g, RectangleF rect, double v)
    {
        var fillWidth = (float)(rect.Width * Math.Clamp(v, 0, 100) / 100.0);
        fillWidth = Math.Max(fillWidth, rect.Height); // keep the rounded end visible for tiny values
        using var fill = RoundedRect(new RectangleF(rect.X, rect.Y, Math.Min(fillWidth, rect.Width), rect.Height));
        using var fb = new SolidBrush(ColorFor(v));
        g.FillPath(fb, fill);
    }

    private static GraphicsPath RoundedRect(RectangleF r)
    {
        var d = Math.Min(r.Height, r.Width);
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 90, 180);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 180);
        path.CloseFigure();
        return path;
    }
}
