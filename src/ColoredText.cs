using System.ComponentModel;

namespace DeskInfo;

/// <summary>A single line made of pieces of text in different colours, sized to fit them (like an AutoSize label).</summary>
internal sealed class ColoredText : Control
{
    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    private IReadOnlyList<(string Text, Color Color)> _parts = [];

    public ColoredText()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        AutoSize = true;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<(string Text, Color Color)> Parts
    {
        get => _parts;
        set
        {
            if (_parts.SequenceEqual(value)) return;
            _parts = value.ToArray();
            Text = string.Concat(_parts.Select(p => p.Text)); // for accessibility and tests
            Visible = _parts.Count > 0;
            OnTextLayoutChanged();
        }
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        OnTextLayoutChanged();
    }

    private void OnTextLayoutChanged()
    {
        if (AutoSize) Size = GetPreferredSize(Size.Empty);
        Parent?.PerformLayout(this, nameof(Parts));
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        int width = 0;
        foreach (var (text, _) in _parts) width += TextRenderer.MeasureText(text, Font, Size.Empty, Flags).Width;
        // Same side padding as a Label, so the spacing next to other labels looks the same.
        return new Size(width + Padding.Horizontal, Font.Height + Padding.Vertical);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? BackColor);
        int x = Padding.Left;
        foreach (var (text, color) in _parts)
        {
            var size = TextRenderer.MeasureText(e.Graphics, text, Font, Size.Empty, Flags);
            TextRenderer.DrawText(e.Graphics, text, Font, new Point(x, Padding.Top), color, Flags);
            x += size.Width;
        }
    }
}
