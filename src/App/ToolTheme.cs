using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Controls.Primitives;

namespace ArnoA2.App;

/// <summary>The colours of a tool's maps. Spot marks the ranked farming spots.</summary>
public sealed record ToolColors(Color Accent, Color Bright, Color Window, Color Panel, Color Line, Color Muted, Color Spot);

/// <summary>The toolkit's palette ("Aether"): near-black panels with a faint teal line, aether cyan
/// for what's on or chosen, gold for highlights. Shared by the main window and the overlays.</summary>
public static class Navy
{
    public static readonly IBrush Background = Brush.Parse("#06090D"), Sidebar = Brush.Parse("#080C11"), Surface1 = Brush.Parse("#0C1319"), Surface2 = Brush.Parse("#101920"), Surface3 = Brush.Parse("#16212A"),
        Line = Brush.Parse("#1A2731"), LineStrong = Brush.Parse("#283A47"), Text = Brush.Parse("#EAF1F5"), Text2 = Brush.Parse("#B4C3CE"), Muted = Brush.Parse("#7A8B9A"),
        Accent = Brush.Parse("#3ADCD8"), Gold = Brush.Parse("#F0C36A"), AccentSoft = Brush.Parse("#1A3ADCD8"), Success = Brush.Parse("#4ADE80"), Warning = Brush.Parse("#F0C36A"), Danger = Brush.Parse("#F87171"), Track = Brush.Parse("#18242D");
    public static readonly Color AccentColor = Color.Parse("#3ADCD8");

    /// <summary>A small uppercase label, letter-spaced: card and group titles. Tag keeps the words as written.</summary>
    public static TextBlock Caps(string text, IBrush? brush = null, double size = 10.5) => new() { Text = text.ToUpperInvariant(), FontSize = size, FontWeight = FontWeight.Bold, LetterSpacing = 1.6, Foreground = brush ?? Muted, VerticalAlignment = VerticalAlignment.Center, Tag = text };
    /// <summary>The overlays' face: near-black at 72 %, a faint teal rim.</summary>
    public static readonly IBrush Overlay = Brush.Parse("#B806090D"), OverlayRim = Brush.Parse("#3A96CDDE"), OverlayText = Brush.Parse("#EEF4F7"), OverlayText2 = Brush.Parse("#B4C3CE");
}

/// <summary>Each tool's colour, the one its launcher card wears, and the frame its windows share.</summary>
public static class ToolTheme
{
    public static readonly Color Pets = Color.Parse("#3ADCD8"), Meter = Color.Parse("#FF6B7A"), Resources = Color.Parse("#4ADE80"), Cubes = Color.Parse("#A48BFF"), Toolkit = Color.Parse("#8CF0EE");
    public static readonly ToolColors PetColors = new(Pets, Color.Parse("#8CF0EE"), Color.Parse("#06090D"), Color.Parse("#0C1319"), Color.Parse("#1A2731"), Color.Parse("#7A8B9A"), Color.Parse("#FFD54F"));
    public static readonly ToolColors CubeColors = new(Cubes, Color.Parse("#C9B8FF"), Color.Parse("#06090D"), Color.Parse("#0C1319"), Color.Parse("#1A2731"), Color.Parse("#7A8B9A"), Color.Parse("#C9B8FF"));
    public static readonly ToolColors ResourceColors = new(Resources, Color.Parse("#86EFAC"), Color.Parse("#06090D"), Color.Parse("#0C1319"), Color.Parse("#1A2731"), Color.Parse("#7A8B9A"), Color.Parse("#86EFAC"));

    static readonly Lazy<WindowIcon?> Logo = new(() => File.Exists(Path.Combine(AppContext.BaseDirectory, "icon.png")) ? new WindowIcon(Path.Combine(AppContext.BaseDirectory, "icon.png")) : null);

    /// <summary>The logo, for every window's taskbar entry.</summary>
    public static WindowIcon? AppIcon => Logo.Value;

    /// <summary>Makes the standard controls under <paramref name="element"/> use the tool's colour.</summary>
    public static void Tint(StyledElement element, Color accent)
    {
        var fill = new SolidColorBrush(accent);
        foreach (string key in new[] { "SystemAccentColor", "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3", "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3" })
            element.Resources[key] = accent;
        foreach (string key in new[] { "SystemControlHighlightAccentBrush", "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundFillCheckedPressed", "CheckBoxCheckBackgroundStrokeChecked", "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed", "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed", "TextControlBorderBrushFocused", "TabItemHeaderSelectedPipeFill", "ComboBoxItemBackgroundSelected" })
            element.Resources[key] = fill;
    }

    /// <summary>A borderless window: a title strip to move it, ✕ to close it, a corner to resize it.</summary>
    public static void Frame(Window window, string label, Color accent, Control content, IBrush background, IBrush line)
    {
        window.WindowDecorations = WindowDecorations.None;
        // See-through window, rounded face: the same look as the small overlays.
        window.TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        window.Background = Brushes.Transparent;
        Tint(window, accent);
        var tint = new SolidColorBrush(accent);
        var close = new Border { Padding = new Thickness(8, 2), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Child = new TextBlock { Text = "✕", FontSize = 12, Foreground = tint } };
        close.PointerPressed += (_, e) => e.Handled = true;
        close.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
                window.Close();
        };
        var strip = new DockPanel { Height = 26, Background = Brushes.Transparent };
        strip.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(window).Properties.IsLeftButtonPressed)
                window.BeginMoveDrag(e);
        };
        DockPanel.SetDock(close, Dock.Right);
        strip.Children.Add(close);
        strip.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.SemiBold, LetterSpacing = 1.5, Foreground = tint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });

        var grip = new TextBlock { Text = "◢", FontSize = 10, Foreground = tint, Cursor = new Cursor(StandardCursorType.BottomRightCorner), Padding = new Thickness(6, 4, 2, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        grip.PointerPressed += (_, e) =>
        {
            window.BeginResizeDrag(WindowEdge.SouthEast, e);
            e.Handled = true;
        };

        DockPanel.SetDock(strip, Dock.Top);
        var layout = new DockPanel { Children = { strip, content } };
        window.Content = new Border { Background = background, CornerRadius = new CornerRadius(10), BorderBrush = Navy.OverlayRim, BorderThickness = new Thickness(1), ClipToBounds = true, Child = new Panel { Children = { layout, grip } } };
    }
}

/// <summary>The "Aether" look for the standard controls: the Fluent theme recoloured to the
/// palette, and rounder, flatter buttons, boxes and lists.</summary>
public static class Aether
{
    public static FluentTheme Theme() => new()
    {
        Palettes =
        {
            [Avalonia.Styling.ThemeVariant.Dark] = new ColorPaletteResources
            {
                Accent = Color.Parse("#3ADCD8"),
                RegionColor = Color.Parse("#06090D"),
                AltHigh = Color.Parse("#06090D"), AltLow = Color.Parse("#06090D"), AltMedium = Color.Parse("#06090D"), AltMediumHigh = Color.Parse("#06090D"), AltMediumLow = Color.Parse("#06090D"),
                BaseHigh = Color.Parse("#EAF1F5"), BaseMediumHigh = Color.Parse("#B4C3CE"), BaseMedium = Color.Parse("#7A8B9A"), BaseMediumLow = Color.Parse("#4E5F6C"), BaseLow = Color.Parse("#22313C"),
                ChromeAltLow = Color.Parse("#B4C3CE"), ChromeBlackHigh = Color.Parse("#000000"), ChromeBlackLow = Color.Parse("#B4C3CE"), ChromeBlackMedium = Color.Parse("#06090D"), ChromeBlackMediumLow = Color.Parse("#06090D"),
                ChromeDisabledHigh = Color.Parse("#22313C"), ChromeDisabledLow = Color.Parse("#4E5F6C"), ChromeGray = Color.Parse("#7A8B9A"), ChromeHigh = Color.Parse("#4E5F6C"),
                ChromeLow = Color.Parse("#0C1319"), ChromeMedium = Color.Parse("#101920"), ChromeMediumLow = Color.Parse("#16212A"), ChromeWhite = Color.Parse("#EAF1F5"),
                ListLow = Color.Parse("#16212A"), ListMedium = Color.Parse("#1A2731"), ErrorText = Color.Parse("#F87171")
            }
        }
    };

    /// <summary>Puts the look on the whole app.</summary>
    public static void Apply(Application app)
    {
        app.Styles.Add(Theme());
        var dark = new SolidColorBrush(Color.Parse("#06090D"));
        // Text and ticks on cyan read in near-black, not white.
        foreach (string key in new[] { "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver", "CheckBoxCheckGlyphForegroundCheckedPressed", "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed", "ToggleButtonForegroundChecked", "ToggleButtonForegroundCheckedPointerOver", "ToggleButtonForegroundCheckedPressed", "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed" })
            app.Resources[key] = dark;
        foreach (var (key, colour) in new[]
        {
            ("ButtonBackground", "#16212A"), ("ButtonBackgroundPointerOver", "#1E2C37"), ("ButtonBackgroundPressed", "#101920"), ("ButtonBorderBrush", "#283A47"), ("ButtonBorderBrushPointerOver", "#3ADCD8"),
            ("TextControlBackground", "#0C1319"), ("TextControlBackgroundPointerOver", "#0C1319"), ("TextControlBackgroundFocused", "#0C1319"), ("TextControlBorderBrush", "#283A47"), ("TextControlBorderBrushPointerOver", "#3A5060"),
            ("ComboBoxBackground", "#0C1319"), ("ComboBoxBackgroundPointerOver", "#101920"), ("ComboBoxBorderBrush", "#283A47"), ("ComboBoxBorderBrushPointerOver", "#3A5060"), ("ComboBoxDropDownBackground", "#0C1319"), ("ComboBoxDropDownBorderBrush", "#283A47"),
            ("CheckBoxCheckBackgroundStrokeUnchecked", "#4E5F6C"), ("CheckBoxCheckBackgroundFillUnchecked", "#0C1319"),
            ("SliderTrackFill", "#1A2731"), ("SliderTrackFillPointerOver", "#22313C"), ("SliderThumbBackground", "#3ADCD8"),
            ("ToolTipBackground", "#101920"), ("ToolTipBorderBrush", "#283A47"), ("ToolTipForeground", "#EAF1F5"),
            ("MenuFlyoutPresenterBackground", "#0C1319"), ("MenuFlyoutPresenterBorderBrush", "#283A47")
        })
            app.Resources[key] = new SolidColorBrush(Color.Parse(colour));

        app.Styles.Add(new Style(x => x.OfType<Button>()) { Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(6)), new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)) } });
        foreach (var type in new[] { typeof(TextBox), typeof(ComboBox), typeof(NumericUpDown) })
            app.Styles.Add(new Style(x => x.OfType(type)) { Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(6)) } });
        app.Styles.Add(new Style(x => x.OfType<ToolTip>()) { Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(6)), new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)) } });
    }
}

/// <summary>Sets a margin in passing, for controls built in one expression.</summary>
public static class ControlMargins
{
    public static T WithMargin<T>(this T control, Thickness margin) where T : Control
    {
        control.Margin = margin;
        return control;
    }
}
