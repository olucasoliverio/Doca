using System.Windows;
using System.Windows.Media;

namespace Doca;

/// <summary>
/// Doca's visual rules, the only place for them: one accent, one red, five text sizes, four corner radii.
/// Every screen used to pick its own (19 sizes, six reds, three blues), so they looked like different apps.
/// Shapes that are round by construction (pills, circles, thin bars) use half their height instead of a radius
/// from here, and icon glyphs keep the size their drawing needs.
/// </summary>
internal static class Look
{
    /// <summary>Marks on dark: bars, sliders, switches, icons.</summary>
    public static readonly Color Accent = Color.FromRgb(0x7C, 0x6C, 0xF6);
    /// <summary>Under white text (selected row, main button): a bit darker, so the text keeps 4.5:1.</summary>
    public static readonly Color AccentFill = Color.FromRgb(0x6A, 0x5A, 0xE8);
    public static readonly Color AccentFillHover = Color.FromRgb(0x7C, 0x6C, 0xF6);
    public static readonly Color AccentFillPressed = Color.FromRgb(0x57, 0x48, 0xCC);
    /// <summary>Accent-colored text and thin outlines on dark.</summary>
    public static readonly Color AccentText = Color.FromRgb(0xA7, 0x9B, 0xFF);
    public static readonly Color Red = Color.FromRgb(0xFF, 0x45, 0x3A);
    /// <summary>Windows that float over other apps (Spotlight): nearly opaque, or text behind shows through.</summary>
    public static readonly Color Panel = Color.FromArgb(0xF7, 0x17, 0x17, 0x1A);
    public static readonly Color PanelBorder = Color.FromRgb(0x30, 0x30, 0x36);

    public static readonly SolidColorBrush AccentBrush = Frozen(Accent), AccentFillBrush = Frozen(AccentFill), RedBrush = Frozen(Red), PanelBrush = Frozen(Panel);

    /// <summary>Captions and secondary text, body, titles, big input, big numbers.</summary>
    public const double Small = 12, Body = 13, Title = 15, Large = 22, Display = 30;

    /// <summary>Hovers and chips; buttons, rows and covers; cards; tiles and floating panels.</summary>
    public const double RadiusSmall = 6, RadiusControl = 8, RadiusCard = 12, RadiusPanel = 16;

    /// <summary>The mark: three apps standing on the dock, the middle one magnified. 36 x 25.</summary>
    public const string Logo = "M4.5,8 H7.5 A2.5,2.5 0 0 1 10,10.5 V13.5 A2.5,2.5 0 0 1 7.5,16 H4.5 A2.5,2.5 0 0 1 2,13.5 V10.5 A2.5,2.5 0 0 1 4.5,8 Z M15.5,0 H20.5 A3.5,3.5 0 0 1 24,3.5 V12.5 A3.5,3.5 0 0 1 20.5,16 H15.5 A3.5,3.5 0 0 1 12,12.5 V3.5 A3.5,3.5 0 0 1 15.5,0 Z M28.5,8 H31.5 A2.5,2.5 0 0 1 34,10.5 V13.5 A2.5,2.5 0 0 1 31.5,16 H28.5 A2.5,2.5 0 0 1 26,13.5 V10.5 A2.5,2.5 0 0 1 28.5,8 Z M2.5,20 H33.5 A2.5,2.5 0 0 1 36,22.5 V22.5 A2.5,2.5 0 0 1 33.5,25 H2.5 A2.5,2.5 0 0 1 0,22.5 V22.5 A2.5,2.5 0 0 1 2.5,20 Z";

    private static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>
    /// Fluent controls below this element in Doca's accent instead of the Windows one. The slider, the main
    /// button and links read aliases resolved when the theme loads, so those are set one by one.
    /// </summary>
    public static void ApplyAccent(ResourceDictionary r, Color accent)
    {
        SolidColorBrush A(byte alpha) => Frozen(Color.FromArgb(alpha, accent.R, accent.G, accent.B));
        foreach (var key in new[] { "AccentFillColorDefaultBrush", "SliderThumbBackground", "AccentButtonBackground" }) r[key] = A(0xFF);
        foreach (var key in new[] { "AccentFillColorSecondaryBrush", "SliderThumbBackgroundPointerOver", "AccentButtonBackgroundPointerOver" }) r[key] = A(0xE6);
        foreach (var key in new[] { "AccentFillColorTertiaryBrush", "SliderThumbBackgroundPressed", "AccentButtonBackgroundPressed" }) r[key] = A(0xCC);
        r["TextOnAccentFillColorPrimaryBrush"] = r["AccentButtonForeground"] = IslandBrushes.On(accent);
        r["AccentTextFillColorPrimaryBrush"] = Frozen(accent == Accent ? AccentText : accent);
    }
}
