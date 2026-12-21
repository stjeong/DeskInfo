using System.Runtime.CompilerServices;

namespace DeskInfo;

/// <summary>
/// Sets fonts that are already right for the window's current DPI.
/// A new control assumes the DPI the process started with, and WinForms rescales its explicit font to the window's DPI
/// when its handle is created. When the two differ (started at 175%, then used over RDP at 100%), a font made for the
/// current DPI is scaled a second time and the text comes out too small or too big. These methods remember the font
/// and put it back after the handle is created, whether that happens now or when the control is first shown.
/// </summary>
internal static class ControlFont
{
    private sealed class Intended
    {
        public required Font Font;
    }

    private static readonly ConditionalWeakTable<Control, Intended> Fonts = new();

    public static void SetFont(this Control control, Font font)
    {
        if (Fonts.TryGetValue(control, out var intended)) intended.Font = font;
        else
        {
            Fonts.Add(control, new Intended { Font = font });
            control.HandleCreated += OnHandleCreated; // raised after WinForms has rescaled the font
        }
        Apply(control, font);
    }

    /// <summary><see cref="SetFont"/> for a control that was just created.</summary>
    public static T WithFont<T>(this T control, Font font) where T : Control
    {
        control.SetFont(font);
        return control;
    }

    private static void OnHandleCreated(object? sender, EventArgs e)
    {
        if (sender is Control control && Fonts.TryGetValue(control, out var intended)) Apply(control, intended.Font);
    }

    private static void Apply(Control control, Font font)
    {
        control.Font = font;
        if (control.Font.Equals(font)) return;
        // WinForms ignores a font equal to the one set before, although it now uses a rescaled copy of it.
        control.Font = null;
        control.Font = font;
    }
}
