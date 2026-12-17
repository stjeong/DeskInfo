using System.ComponentModel;
using System.Diagnostics;

namespace DeskInfo;

/// <summary>The globes left of the section titles, which open a web page in the default browser.</summary>
public sealed partial class MainForm
{
    private readonly ToolTip _webToolTip = new();

    /// <param name="address">Read at each click; may throw <see cref="UsageException"/>.</param>
    private void SetUpWebGlyph(GlobeGlyph glyph, string text, Func<string> address)
    {
        glyph.AccessibleName = text;
        _webToolTip.SetToolTip(glyph, text);
        glyph.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenWebPage(address); };
    }

    private void ScaleWebGlyph(GlobeGlyph glyph, PanelFonts fonts)
    {
        int size = (int)Math.Round(fonts.Header.Height * 0.8);
        glyph.Size = new Size(size, size);
        glyph.Margin = new Padding(S(2), 0, S(3), 0);
    }

    private void OpenWebPage(Func<string> address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address()) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is UsageException or Win32Exception)
        {
            MessageBox.Show(this, $"웹 페이지를 열지 못했습니다.\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
