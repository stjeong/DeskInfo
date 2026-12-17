using System.Runtime.InteropServices;

namespace DeskInfo;

/// <summary>
/// The colours of the light and dark theme. Controls read them when they paint or are (re)built;
/// <see cref="MainForm"/> re-applies them to everything that is open when the theme is switched.
/// </summary>
internal static class Theme
{
    public static bool Dark { get; set; }

    private static Color Pick(Color light, Color dark) => Dark ? dark : light;
    private static Color Gray(int light, int dark) => Dark ? Color.FromArgb(dark, dark, dark) : Color.FromArgb(light, light, light);

    public static Color Background => Pick(Color.White, Color.FromArgb(32, 32, 32));
    public static Color Text => Pick(Color.Black, Color.FromArgb(235, 235, 235));
    public static Color SecondaryText => Gray(60, 205);
    public static Color MutedText => Pick(Color.DimGray, Color.FromArgb(165, 165, 165));
    public static Color Error => Pick(Color.Firebrick, Color.FromArgb(255, 125, 115));
    public static Color Link => Pick(Color.FromArgb(0, 102, 204), Color.FromArgb(105, 175, 255));
    public static Color Border => Pick(Color.Silver, Color.FromArgb(85, 85, 85));

    public static Color Glyph => Gray(120, 150);
    public static Color GlyphHover => Gray(40, 235);

    public static Color UnknownPercent => Pick(Color.Gray, Color.FromArgb(150, 150, 150));
    public static Color NormalPercent => Gray(40, 230);
    public static Color HighUsage => Color.FromArgb(230, 140, 30);
    public static Color CriticalUsage => Pick(Color.FromArgb(214, 54, 56), Color.FromArgb(240, 88, 88));

    public static Color BarTrack => Pick(Color.FromArgb(226, 226, 230), Color.FromArgb(58, 58, 63));
    public static Color BarElapsed => Pick(Color.FromArgb(192, 192, 200), Color.FromArgb(96, 96, 106));
    public static Color BarMarker => Pick(Color.FromArgb(45, 45, 55), Color.FromArgb(240, 240, 245));

    public static Color ControlBackground => Color.FromArgb(51, 51, 51); // dark theme only: buttons, text boxes
    public static Color MenuBackground => Color.FromArgb(43, 43, 43);    // dark theme only
    public static Color MenuHighlight => Color.FromArgb(65, 65, 65);     // dark theme only

    /// <summary>Window background, default text colour and title bar. Call again when the handle is created.</summary>
    public static void ApplyTo(Form form)
    {
        form.BackColor = Background;
        form.ForeColor = Pick(Color.Empty, Text);
        if (!form.IsHandleCreated) return;
        int dark = Dark ? 1 : 0;
        // Fails harmlessly on Windows versions without dark title bars.
        _ = DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
    }

    /// <summary>A link with the standard colours: the WinForms defaults in the light theme.</summary>
    public static void ApplyTo(LinkLabel link)
    {
        link.LinkColor = Pick(Color.Empty, Link);
        link.ActiveLinkColor = Pick(Color.Empty, Text);
        link.DisabledLinkColor = Pick(Color.Empty, MutedText);
    }

    public static void ApplyTo(Button button)
    {
        button.FlatStyle = Dark ? FlatStyle.Flat : FlatStyle.Standard;
        button.BackColor = Pick(Color.Empty, ControlBackground);
        button.ForeColor = Pick(Color.Empty, Text);
        button.FlatAppearance.BorderColor = Pick(Color.Empty, Border);
        if (!Dark) button.UseVisualStyleBackColor = true;
    }

    public static void ApplyTo(TextBox box)
    {
        box.BorderStyle = Dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
        box.BackColor = Pick(Color.Empty, ControlBackground);
        box.ForeColor = Pick(Color.Empty, Text);
    }

    public static void ApplyTo(ToolStrip menu)
    {
        if (Dark) menu.Renderer = new DarkMenuRenderer();
        else menu.RenderMode = ToolStripRenderMode.ManagerRenderMode;
    }

    /// <summary>Scroll bars are drawn by Windows; this selects their light or dark look.</summary>
    public static void ApplyScrollBars(Control control)
    {
        if (control.IsHandleCreated) _ = SetWindowTheme(control.Handle, Dark ? "DarkMode_Explorer" : null, null);
    }

    /// <summary>Tooltips are drawn here only in the dark theme.</summary>
    public static void ApplyTo(ToolTip tip)
    {
        tip.Draw -= DrawToolTip;
        tip.OwnerDraw = Dark;
        if (Dark) tip.Draw += DrawToolTip;
    }

    private static void DrawToolTip(object? sender, DrawToolTipEventArgs e)
    {
        using var back = new SolidBrush(MenuBackground);
        using var border = new Pen(Border);
        e.Graphics.FillRectangle(back, e.Bounds);
        e.Graphics.DrawRectangle(border, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
        TextRenderer.DrawText(e.Graphics, e.ToolTipText, e.Font, e.Bounds, Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? subAppName, string? subIdList);

    private sealed class DarkMenuRenderer() : ToolStripProfessionalRenderer(new DarkMenuColors())
    {
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Text : MutedText;
            base.OnRenderItemText(e);
        }

        /// <summary>The standard check mark is a black image; draw a light one instead.</summary>
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen = new Pen(Theme.Text, Math.Max(1.5f, r.Height / 9f));
            e.Graphics.DrawLines(pen,
            [
                new PointF(r.X + r.Width * 0.22f, r.Y + r.Height * 0.52f),
                new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.72f),
                new PointF(r.X + r.Width * 0.78f, r.Y + r.Height * 0.30f),
            ]);
        }
    }

    private sealed class DarkMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => MenuBackground;
        public override Color ImageMarginGradientBegin => MenuBackground;
        public override Color ImageMarginGradientMiddle => MenuBackground;
        public override Color ImageMarginGradientEnd => MenuBackground;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => MenuHighlight;
        public override Color MenuItemSelected => MenuHighlight;
        public override Color MenuItemSelectedGradientBegin => MenuHighlight;
        public override Color MenuItemSelectedGradientEnd => MenuHighlight;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => MenuBackground;
    }
}
