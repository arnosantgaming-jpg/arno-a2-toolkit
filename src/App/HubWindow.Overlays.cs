using Avalonia.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArnoA2.App;

/// <summary>Over the game: what every overlay shares. Lock lets clicks through them all to the
/// game; fade when idle dims them while nothing is being fought; and the menu and in-game
/// hiding live here too.</summary>
public sealed partial class HubWindow
{
    // Which overlays clicks go through now, so each is only told when that changes.
    readonly Dictionary<Window, bool> through = new();
    long seenDamage = -1;
    DateTimeOffset active = DateTimeOffset.Now;

    /// <summary>Whether overlays let clicks through to the game.</summary>
    public bool Locked => saved.Locked;

    /// <summary>Locks the overlays, or unlocks them.</summary>
    public void ToggleLock()
    {
        Remember(s => s.Locked = !s.Locked);
        OverGame();
        Refresh();
    }

    /// <summary>The opacity overlays have now: full while something's happening, the idle level
    /// after <see cref="HubSettings.IdleSeconds"/> without a hit.</summary>
    public static double Faded(int idlePercent, int idleSeconds, TimeSpan quiet, bool pointed, bool arranging) =>
        arranging || pointed || idlePercent >= 100 || quiet.TotalSeconds < idleSeconds ? 1 : Math.Clamp(idlePercent, 0, 100) / 100.0;

    // Keeps every overlay's lock and fade as they should be; cheap enough to run often.
    void OverGame()
    {
        long damage = app.Meter.Damage.Fight.Damage;
        if (damage != seenDamage)
            (seenDamage, active) = (damage, DateTimeOffset.Now);
        bool locked = saved.Locked && !arranger.On;
        var windows = ArrangedWindows().ToList();
        foreach (var gone in through.Keys.Except(windows).ToList())
            through.Remove(gone);
        foreach (var window in windows)
        {
            if (!through.TryGetValue(window, out bool now) || now != locked)
                if (ClickThrough.Set(window, locked) || !locked)
                    through[window] = locked;
            if (window.Title == KdeWindowRules.SubtitleTitle)
                continue;
            double opacity = Faded(saved.IdleFade, saved.IdleSeconds, DateTimeOffset.Now - active, !locked && window.IsPointerOver, arranger.On);
            if (Math.Abs(window.Opacity - opacity) > 0.01)
                window.Opacity = opacity;
        }
    }

    Border OverGameCard()
    {
        var left = new StackPanel { Spacing = 10 };
        var right = new StackPanel { Spacing = 10 };
        Control Line(string label, string about, Control control)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Text(label, 13, Navy.Text), new TextBlock { Text = about, FontSize = 11, Foreground = Navy.Muted, TextWrapping = TextWrapping.Wrap } } };
            row.Children.Add(words);
            Grid.SetColumn(control, 1);
            control.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(control);
            return row;
        }

        Control Slider(int value, int min, int max, int step, Func<int, string> show, Action<int> set)
        {
            var reading = Text(show(value), 12, Navy.Text, FontWeight.SemiBold);
            reading.Width = 44;
            reading.TextAlignment = TextAlignment.Right;
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, SmallChange = step, LargeChange = step, IsSnapToTickEnabled = true, TickFrequency = step, Width = 150, VerticalAlignment = VerticalAlignment.Center };
            slider.ValueChanged += (_, e) =>
            {
                int v = (int)Math.Round(e.NewValue);
                reading.Text = show(v);
                set(v);
            };
            return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { slider, reading } };
        }

        left.Children.Add(Line("Lock", "Clicks go through every overlay to the game. Also in the toolkit's launcher menu.", Toggle(() => saved.Locked, ToggleLock, "Let clicks through the overlays to the game")));
        left.Children.Add(Line("Fade when idle", "How visible overlays stay while nothing is being fought. Pointing at one brings it back.",
            Slider(saved.IdleFade, 10, 100, 10, v => v >= 100 ? "Off" : $"{v} %", v => Remember(s => s.IdleFade = v))));
        left.Children.Add(Line("Fade after", "Seconds without a hit before they fade.",
            Slider(saved.IdleSeconds, 5, 60, 5, v => $"{v} s", v => Remember(s => s.IdleSeconds = v))));
        right.Children.Add(Line("Hide in game menus", "Steps aside while the bag, map or another menu is open.", Toggle(() => saved.HideInMenus, () => Remember(s => s.HideInMenus = !s.HideInMenus), "Hide overlays while a game menu is open")));
        right.Children.Add(Line("Hide when the game is closed", "Back when you start it.", Toggle(() => saved.HideWhenClosed, () => Remember(s => s.HideWhenClosed = !s.HideWhenClosed), "Hide overlays while AION 2 isn't running")));
        right.Children.Add(Line("Only while in game", "Waits until you're in the world.", Toggle(() => saved.InGameOnly, () => Remember(s => s.InGameOnly = !s.InGameOnly), "Show overlays only once you're in game")));
        right.Children.Add(Line("Monitor", "Moves every overlay to that screen, each in the same place on it.", MonitorPicker()));
        right.Children.Add(Line("Place them", "Outline and drag every open overlay; they snap to each other.", Button(arranger.On ? "Done" : "Arrange", Arrange, "Arrange the open overlays")));

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 28 };
        grid.Children.Add(left);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return HomeCard("Over the game", grid);
    }
}

public sealed partial class HubWindow
{
    // Overlays already checked against the chosen monitor, so one you then drag elsewhere stays.
    readonly HashSet<Window> carried = new();

    /// <summary>Where a window of <paramref name="size"/> at <paramref name="at"/> on one screen
    /// goes on another: the same share of the free space across and down, so one at an edge or
    /// corner stays there, one in the middle stays in the middle.</summary>
    public static PixelPoint Carry(PixelPoint at, PixelSize size, PixelRect from, PixelRect to)
    {
        static int Along(int at, int size, int fromStart, int fromLength, int toStart, int toLength)
        {
            int freeFrom = Math.Max(1, fromLength - size), freeTo = Math.Max(0, toLength - size);
            double share = Math.Clamp((at - fromStart) / (double)freeFrom, 0, 1);
            return toStart + (int)Math.Round(share * freeTo);
        }

        return new PixelPoint(Along(at.X, size.Width, from.X, from.Width, to.X, to.Width), Along(at.Y, size.Height, from.Y, from.Height, to.Y, to.Height));
    }

    static string Key(PixelRect r) => $"{r.X},{r.Y},{r.Width},{r.Height}";

    /// <summary>The monitor overlays are kept on, or null to leave each where it was put.</summary>
    Screen? OverlayScreen() => saved.OverlayScreen is { } key ? Screens.All.FirstOrDefault(s => Key(s.Bounds) == key) : null;

    // Carries an overlay to the chosen monitor if it's on another one.
    void Carry(Window window, Screen target)
    {
        bool hidden = stepped.TryGetValue(window, out var at);
        if (!hidden)
            at = window.Position;
        var from = Screens.ScreenFromPoint(at) ?? Screens.ScreenFromWindow(window);
        if (from == null || Key(from.Bounds) == Key(target.Bounds))
            return;
        var size = new PixelSize((int)(window.Bounds.Width * from.Scaling), (int)(window.Bounds.Height * from.Scaling));
        var place = Carry(at, size, from.WorkingArea, target.WorkingArea);
        if (hidden)
            stepped[window] = place;
        else
            window.Position = place;
    }

    /// <summary>Moves every overlay to <paramref name="target"/> (null: leave them be).</summary>
    public void KeepOverlaysOn(Screen? target)
    {
        Remember(s => s.OverlayScreen = target is null ? null : Key(target.Bounds));
        carried.Clear();
        if (target != null)
            CarryNew();
    }

    // Run with the overlay checks: one opened since goes to the chosen monitor.
    void CarryNew()
    {
        if (OverlayScreen() is not { } target)
            return;
        foreach (var window in ArrangedWindows().Where(w => w.IsVisible || stepped.ContainsKey(w)).ToList())
            if (carried.Add(window))
                Carry(window, target);
        carried.RemoveWhere(w => !w.IsVisible && !stepped.ContainsKey(w));
    }

    Control MonitorPicker()
    {
        var all = Screens.All;
        var box = new ComboBox { MinWidth = 190, VerticalAlignment = VerticalAlignment.Center, IsEnabled = all.Count > 1 };
        box.Items.Add(new ComboBoxItem { Content = "Where each was put", Tag = null });
        int chosen = 0;
        for (int i = 0; i < all.Count; i++)
        {
            var s = all[i];
            string name = $"Monitor {i + 1} · {s.Bounds.Width}×{s.Bounds.Height}" + (s.IsPrimary ? " (main)" : "");
            box.Items.Add(new ComboBoxItem { Content = name, Tag = s });
            if (saved.OverlayScreen == Key(s.Bounds))
                chosen = i + 1;
        }

        box.SelectedIndex = chosen;
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem item)
                KeepOverlaysOn(item.Tag as Screen);
        };
        ToolTip.SetTip(box, all.Count > 1 ? "Move every overlay to this monitor, each in the same place on it" : "Only one monitor is connected");
        return box;
    }
}
