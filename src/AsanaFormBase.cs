using System.ComponentModel;
using System.Diagnostics;

namespace DeskInfo;

/// <summary>
/// Base of the Asana windows. DPI: PerMonitorV2 with AutoScaleMode.None. Fonts are converted from the main window's
/// font (see <see cref="SyncthingPopup"/> for why the form's own font is not used) and all sizes come from logical
/// 96-DPI values in <see cref="ApplyScale"/>, which runs once the handle exists and again on every DPI change.
/// </summary>
internal abstract class AsanaFormBase : Form
{
    private readonly Font _baseFont;
    private readonly int _baseDpi;
    private int _dpi = 96;

    protected Font Regular { get; private set; } = null!;
    protected Font Bold { get; private set; } = null!;
    protected Font Title { get; private set; } = null!;
    protected Font Small { get; private set; } = null!;

    /// <param name="baseFont">The main window's font, correct for <paramref name="baseDpi"/>.</param>
    protected AsanaFormBase(Font baseFont, int baseDpi)
    {
        _baseFont = (Font)baseFont.Clone();
        _baseDpi = baseDpi;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        Icon = MainForm.LoadAppIcon();
        KeyPreview = true;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyTo(this);
    }

    /// <summary>Switches an open window to the current theme; ApplyScale sets the colours of the content.</summary>
    public void ApplyTheme()
    {
        Theme.ApplyTo(this);
        ApplyScale();
    }

    protected int S(int logical) => (int)Math.Round(logical * _dpi / 96.0, MidpointRounding.AwayFromZero);

    protected int ScrollBarWidth => SystemInformation.GetVerticalScrollBarWidthForDpi(_dpi);

    /// <summary>Sets every font, size and margin for the current DPI.</summary>
    protected abstract void ApplyScale();

    /// <summary>Creates the handle on the main window's monitor, lays the window out and places it next to the main window.</summary>
    /// <param name="logicalClientSize">Initial size, or null when ApplyScale sizes the window to its content.</param>
    protected void PrepareBeside(Rectangle main, Size? logicalClientSize)
    {
        var area = Screen.FromRectangle(main).WorkingArea;
        Location = new Point(Math.Max(area.Left, main.Left), Math.Max(area.Top, main.Top));
        if (!IsHandleCreated) CreateHandle(); // created on that monitor, so DeviceDpi is final
        _dpi = DeviceDpi;
        CreateFonts();
        if (logicalClientSize is { } size)
        {
            ClientSize = new Size(S(size.Width), S(size.Height));
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        }
        ApplyScale();

        // Left of the main window, else right of it, else as far as the monitor allows.
        int x = main.Left - Width - S(8);
        if (x < area.Left) x = main.Right + S(8);
        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - Width));
        Location = new Point(x, Math.Clamp(main.Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e); // moves/resizes the window
        _dpi = e.DeviceDpiNew;
        var old = new[] { Regular, Bold, Title, Small };
        CreateFonts();
        ApplyScale();
        foreach (var f in old) f?.Dispose();
    }

    private void CreateFonts()
    {
        float size = _baseFont.Size * _dpi / _baseDpi;
        Regular = new Font(_baseFont.FontFamily, size, FontStyle.Regular, _baseFont.Unit);
        Bold = new Font(Regular, FontStyle.Bold);
        Title = new Font(_baseFont.FontFamily, size * 1.35f, FontStyle.Bold, _baseFont.Unit);
        Small = new Font(_baseFont.FontFamily, size * 0.9f, FontStyle.Regular, _baseFont.Unit);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) Close();
    }

    /// <summary>Opens a web address in the default browser; anything that is not http(s) is ignored.</summary>
    protected void OpenUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception ex)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        Regular?.Dispose();
        Bold?.Dispose();
        Title?.Dispose();
        Small?.Dispose();
        _baseFont.Dispose();
    }
}
