using Microsoft.Win32;

namespace Calepin;

/// <summary>One palette for the window chrome and the editor. The look is a French school notebook: ink blue, red margin line.</summary>
public sealed record Theme(bool Dark, Color Window, Color Surface, Color Raised, Color Border, Color Text, Color Muted, Color Accent, Color OnAccent,
    Color Margin, Color CaretLine, Color Selection, Color Whitespace, Color Hover, Color Danger, Color Changed, Color Saved, Color[] Styles, Color[] Syntax)
{
    static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static readonly Theme LightTheme = new(false,
        Window: C(0xEEF0F6), Surface: C(0xFFFFFF), Raised: C(0xF7F8FC), Border: C(0xD5D9E6), Text: C(0x1C2236), Muted: C(0x5C6580),
        Accent: C(0x2B50C8), OnAccent: C(0xFFFFFF), Margin: C(0xE79AA6), CaretLine: C(0xF1F4FE), Selection: C(0xC6D3FA), Whitespace: C(0xAAB3CC),
        Hover: C(0xDFE3EF), Danger: C(0xC0293F), Changed: C(0xE08A1E), Saved: C(0x3F9B5C),
        Styles: [C(0x2FA8C9), C(0xE0912B), C(0xC9B511), C(0x9457C9), C(0x46A04A)],
        // Languages.ClassLetters: comment, string, number, keyword, type, preprocessor, operator, tag, attribute, error, heading, link, variable, added, removed
        Syntax: [C(0x5A7F62), C(0x9B4D18), C(0x0F7F6E), C(0x2B50C8), C(0x7A3EB1), C(0x8A6A00), C(0x4A5170), C(0x2B50C8), C(0x1B6E9E), C(0xC0293F), C(0x2B50C8), C(0x2B50C8), C(0xA0306E), C(0x2F8A4A), C(0xC0293F)]);

    public static readonly Theme DarkTheme = new(true,
        Window: C(0x14161D), Surface: C(0x1B1E27), Raised: C(0x20242F), Border: C(0x2F3443), Text: C(0xDCE1EE), Muted: C(0x929BB3),
        Accent: C(0x8AA8FF), OnAccent: C(0x10131C), Margin: C(0x8E4655), CaretLine: C(0x232836), Selection: C(0x35487F), Whitespace: C(0x4C556E),
        Hover: C(0x2A2F3D), Danger: C(0xFF7B8C), Changed: C(0xE5A24A), Saved: C(0x62B77C),
        Styles: [C(0x3FB9DB), C(0xE99F45), C(0xD8C53A), C(0xB27EE6), C(0x62BA66)],
        Syntax: [C(0x7F9C87), C(0xE5A472), C(0x7FD4C1), C(0x8AA8FF), C(0xC59CF0), C(0xDDB866), C(0xA7AEC4), C(0x8AA8FF), C(0x6EC3DD), C(0xFF7B8C), C(0x8AA8FF), C(0x8AA8FF), C(0xEE95C4), C(0x7CC98B), C(0xFF7B8C)]);

    public static Theme Current { get; private set; } = LightTheme;

    static bool WindowsIsDark => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    /// <summary>Loads the palette into the application resources. Returns false when nothing changed.</summary>
    public static bool Load(string setting)
    {
        var t = (setting == "System" ? WindowsIsDark : setting == "Dark") ? DarkTheme : LightTheme;
        var app = Application.Current.Resources;
        if (ReferenceEquals(t, Current) && app.Contains("Surface")) return false;
        Current = t;
        app.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{(t.Dark ? "Dark" : "Light")}.xaml") };
        void Set(string key, Color c) { var b = new SolidColorBrush(c); b.Freeze(); app[key] = b; }
        Set("Window", t.Window); Set("Surface", t.Surface); Set("Raised", t.Raised); Set("Border", t.Border); Set("Text", t.Text); Set("Muted", t.Muted);
        Set("Accent", t.Accent); Set("OnAccent", t.OnAccent); Set("Margin", t.Margin); Set("Hover", t.Hover); Set("Danger", t.Danger); Set("Selection", t.Selection);
        Set("AccentSoft", Color.FromArgb(0x30, t.Accent.R, t.Accent.G, t.Accent.B));
        for (int i = 0; i < 5; i++) Set("Tab" + (i + 1), t.Styles[i]);
        // Fluent controls follow our ink blue, not the Windows accent: repaint the brushes that use one of its shades.
        // Reading a brush creates it, so only the families that can have one are looked at (it halves the time this takes at startup).
        string[] families = ["Accent", "CheckBox", "ComboBox", "DataGridRow", "KeyboardFocus", "ListBoxItem", "ProgressBar", "RadioButton", "TextControl", "ToggleButton", "TreeViewItem"];
        Color[] accents = [SystemColors.AccentColor, SystemColors.AccentColorLight1, SystemColors.AccentColorLight2, SystemColors.AccentColorLight3, SystemColors.AccentColorDark1, SystemColors.AccentColorDark2, SystemColors.AccentColorDark3];
        foreach (var key in AllKeys(app.MergedDictionaries[0]).OfType<string>().Where(k => families.Any(k.StartsWith)).ToList())
        {
            if (app.MergedDictionaries[0][key] is not Brush b) continue;
            if (b is SolidColorBrush s && accents.Contains(s.Color)) app[key] = new SolidColorBrush(t.Accent) { Opacity = s.Opacity };
            else if (b is LinearGradientBrush g && g.GradientStops.Any(x => accents.Contains(x.Color)))
            {
                g = g.Clone();
                foreach (var stop in g.GradientStops) if (accents.Contains(stop.Color)) stop.Color = t.Accent;
                app[key] = g;
            }
            else app.Remove(key); // left over from the other theme
        }
        Set("TextFillColorPrimaryBrush", t.Text);
        Set("FlyoutBackground", t.Raised);
        Set("FlyoutBorderBrush", t.Border);
        try { Native.SetPreferredAppMode(t.Dark ? 2 : 3); Native.FlushMenuThemes(); }
        catch (EntryPointNotFoundException) { } // only scroll bars and menus of native parts stay light
        return true;
    }

    static IEnumerable<object> AllKeys(ResourceDictionary d) => d.Keys.Cast<object>().Concat(d.MergedDictionaries.SelectMany(AllKeys));

    public static void TitleBar(nint hwnd)
    {
        int dark = Current.Dark ? 1 : 0;
        Native.DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
        int caption = Sci(Current.Raised);
        Native.DwmSetWindowAttribute(hwnd, 35, ref caption, 4); // Windows 11 only, ignored before
    }

    /// <summary>Scintilla colours are 0xBBGGRR, with alpha on top where it is supported.</summary>
    public static int Sci(Color c, byte alpha = 0) => c.R | c.G << 8 | c.B << 16 | alpha << 24;
}
