using System.Globalization;
using ArnoA2.Meter;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArnoA2.App;

/// <summary>Small builders for the overlays' settings pages: chips to pick one of a few, and
/// ticks for the ones that can be on together. Every change calls back so the overlay redraws.</summary>
static class OverlayUi
{
    /// <summary>A row of chips; the chosen one is lit.</summary>
    public static Control Chips(string label, string[] options, Func<string> chosen, Action<string> pick, Func<string, IBrush?>? colour = null)
    {
        var chips = new WrapPanel { Orientation = Orientation.Horizontal };
        void Draw()
        {
            chips.Children.Clear();
            foreach (string option in options)
            {
                bool on = option == chosen();
                var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                if (colour?.Invoke(option) is { } swatch)
                    words.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = swatch, VerticalAlignment = VerticalAlignment.Center });
                words.Children.Add(new TextBlock { Text = option, FontSize = 12.5, Foreground = on ? Navy.Background : Navy.Text2, FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal });
                var chip = new Border { Padding = new Thickness(11, 4), Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Background = on ? Navy.Accent : Navy.Surface2, BorderBrush = on ? Navy.Accent : Navy.LineStrong, Child = words, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
                chip.PointerReleased += (_, _) =>
                {
                    pick(option);
                    Draw();
                };
                chips.Children.Add(chip);
            }
        }

        Draw();
        return Labelled(label, chips);
    }

    /// <summary>A tick for each option, shown when ticked.</summary>
    public static Control Ticks(string label, IEnumerable<string> options, List<string> hidden, Action changed, Func<string, IBrush?>? colour = null)
    {
        var ticks = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (string option in options)
        {
            var box = new CheckBox { IsChecked = !hidden.Contains(option), Margin = new Thickness(0, 0, 16, 0), Content = new TextBlock { Text = option, Foreground = colour?.Invoke(option) ?? Navy.Text } };
            box.IsCheckedChanged += (_, _) =>
            {
                hidden.Remove(option);
                if (box.IsChecked != true)
                    hidden.Add(option);
                changed();
            };
            ticks.Children.Add(box);
        }

        return Labelled(label, ticks);
    }

    public static Control Tick(string label, bool value, Action<bool> changed) => Ui.Toggle(label, value, changed);

    public static Control Labelled(string label, Control input) => new StackPanel { Spacing = 6, Children = { new TextBlock { Text = label, FontSize = 12.5, Foreground = Navy.Text2 }, input } };

    public static Control Section(string title, params Control[] parts)
    {
        var panel = new StackPanel { Spacing = 12, Children = { new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Navy.Text } } };
        foreach (var part in parts)
            panel.Children.Add(part);
        return new Border { Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(0, 0, 0, 12), CornerRadius = new CornerRadius(8), Background = Navy.Surface2, BorderBrush = Navy.Line, BorderThickness = new Thickness(1), Child = panel, Classes = { "card" } };
    }
}

/// <summary>An overlay's right-click menu: its settings in the toolkit, a shortcut or two, Close.</summary>
static class OverlayMenu
{
    public static List<MenuItem> Items(Action? settings, Action close, params (string Label, Action Act)[] extra)
    {
        MenuItem Item(string header, Action act)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => act();
            return item;
        }

        var items = new List<MenuItem>();
        if (settings != null)
            items.Add(Item("Settings…", settings));
        items.AddRange(extra.Select(e => Item(e.Label, e.Act)));
        items.Add(Item("Close", close));
        return items;
    }
}

/// <summary>The HP, mana and stamina bars' settings, on the toolkit's HP and Mana page.</summary>
public sealed class BarsSettingsPanel : UserControl
{
    public BarsSettingsPanel(BarSettings bars, Action changed, AppState? app = null)
    {
        static string[] Names((string Name, string Color)[] colours) => colours.Select(c => c.Name).ToArray();
        static Func<string, IBrush?> Swatch((string Name, string Color)[] colours) => name => Brush.Parse(colours.First(c => c.Name == name).Color);
        Action<string> Set(Action<string> apply) => value =>
        {
            apply(value);
            changed();
        };

        string[] pulses = { "Off", "Below 20 %", "Below 30 %", "Below 50 %" };
        Content = new StackPanel
        {
            Children =
            {
                OverlayUi.Section("Look",
                    OverlayUi.Chips("Size", BarSettings.Sizes, () => bars.Size, Set(v => bars.Size = v)),
                    OverlayUi.Chips("Text on the bars", BarSettings.NumberStyles, () => bars.Numbers, Set(v => bars.Numbers = v))),
                OverlayUi.Section("Colours",
                    OverlayUi.Chips("HP", Names(BarSettings.HpColors), () => bars.HpColor, Set(v => bars.HpColor = v), Swatch(BarSettings.HpColors)),
                    OverlayUi.Chips("Mana", Names(BarSettings.ManaColors), () => bars.ManaColor, Set(v => bars.ManaColor = v), Swatch(BarSettings.ManaColors)),
                    OverlayUi.Chips("Stamina", Names(BarSettings.StaminaColors), () => bars.StaminaColor, Set(v => bars.StaminaColor = v), Swatch(BarSettings.StaminaColors))),
                OverlayUi.Section("Behaviour",
                    OverlayUi.Tick("Stamina bar", bars.Stamina, on => { bars.Stamina = on; changed(); }),
                    OverlayUi.Chips("Buff and debuff timers", BarSettings.TimerChoices, () => bars.Timers, Set(v => bars.Timers = v)),
                    Ui.Note("Timers sit under the bars: red from an enemy, gold for scrolls, food and potions, cyan your own skills, green someone else's. Each shows its icon and the time left."),
                    OverlayUi.Chips("Pulse the HP bar when low", pulses, () => bars.LowHp == 0 ? "Off" : $"Below {bars.LowHp} %",
                        Set(v => bars.LowHp = v == "Off" ? 0 : int.Parse(v.Split(' ')[1], CultureInfo.InvariantCulture))),
                    OverlayUi.Tick("Fade when HP, mana and stamina are full", bars.Fade, on => { bars.Fade = on; changed(); }),
                    OverlayUi.Tick("Fade when you've done nothing for a moment", bars.IdleFade, on => { bars.IdleFade = on; changed(); }),
                    Ui.Note("Drag the bars to move them. The game sends each value only when it changes, so a bar shows full, without numbers, until its first change. On KDE, System Settings → Shortcuts can give Show or hide HP bars a key."))
            }
        };
        if (app != null)
            ((StackPanel)Content).Children.Add(IconSection(bars, changed, app));
    }

    // The timed effects on you now, each with the icon picked for it and a button to pick one.
    static Control IconSection(BarSettings bars, Action changed, AppState app)
    {
        var list = new StackPanel { Spacing = 8 };
        void Fill()
        {
            list.Children.Clear();
            var now = DateTimeOffset.UtcNow;
            var auras = app.Meter.Auras();
            if (auras.Count == 0)
                list.Children.Add(Ui.Note(app.Meter.LocalEntity == null ? "Waiting for the toolkit to know which character is you." : "Nothing timed is on you right now. Use a scroll or a skill, then press Show what's on you."));
            foreach (var aura in auras)
                list.Children.Add(Row(aura, now));
        }

        Control Row(Aura aura, DateTimeOffset now)
        {
            string id = aura.Effect.ToString(CultureInfo.InvariantCulture);
            string? picked = AuraIcons.For(bars.Icons, aura.Effect);
            string? key = picked ?? AuraIcons.Guess(aura.Name, aura.Summary, aura.Source);
            var (rim, from) = aura.Source switch
            {
                AuraSource.Enemy => (Brush.Parse("#F87171"), "From " + (aura.CasterName.Length > 0 ? aura.CasterName : "an enemy")),
                AuraSource.You => (Brush.Parse("#3ADCD8"), "From you"),
                _ => (Brush.Parse("#4ADE80"), "From " + (aura.CasterName.Length > 0 ? aura.CasterName : "someone else"))
            };
            Control face = key != null && AuraIcons.Picture(key) is { } picture
                ? new Image { Source = picture, Width = 34, Height = 34 }
                : new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(5), BorderBrush = rim, BorderThickness = new Thickness(1), Child = new TextBlock { Text = "?", Foreground = rim, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
            {
                new TextBlock { Text = aura.Name ?? "Unknown effect", FontSize = 13, Foreground = Navy.Text, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = aura.Summary is { Length: > 0 } does ? does : key != null ? AuraIcons.Words(key) : "", FontSize = 11.5, Foreground = Navy.Text2, TextWrapping = TextWrapping.Wrap, IsVisible = aura.Summary is { Length: > 0 } || key != null },
                new TextBlock { Text = (picked != null ? "Your icon · " : key != null ? "Icon chosen for you · " : "No icon · ") + $"{from} · {BarsWindow.Countdown(aura.Left(now))}{(BarsWindow.Countdown(aura.Left(now)).EndsWith('m') ? "" : " s")} left · effect {id}", FontSize = 11.5, Foreground = Navy.Muted }
            } };
            var icons = new WrapPanel { Width = 12 * 40 };
            var pick = new Button { Content = key != null ? "Change icon" : "Pick icon", VerticalAlignment = VerticalAlignment.Center, Flyout = new Flyout { Content = icons } };
            foreach (string option in AuraIcons.All(aura.Source == AuraSource.Enemy))
            {
                var choice = new Border { Width = 38, Height = 38, Margin = new Thickness(1), CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), BorderBrush = option == key ? Navy.Accent : Brushes.Transparent,
                    Child = new Image { Source = AuraIcons.Picture(option), Width = 34, Height = 34 }, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
                ToolTip.SetTip(choice, AuraIcons.Words(option));
                choice.PointerReleased += (_, _) =>
                {
                    bars.Icons[id] = option;
                    changed();
                    pick.Flyout?.Hide();
                    Fill();
                };
                icons.Children.Add(choice);
            }

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 12 };
            row.Children.Add(face);
            Grid.SetColumn(words, 1);
            row.Children.Add(words);
            Grid.SetColumn(pick, 2);
            row.Children.Add(pick);
            if (picked != null && bars.Icons.ContainsKey(id))
            {
                var clear = new Button { Content = "Clear", VerticalAlignment = VerticalAlignment.Center };
                clear.Click += (_, _) =>
                {
                    bars.Icons.Remove(id);
                    changed();
                    Fill();
                };
                Grid.SetColumn(clear, 3);
                row.Children.Add(clear);
            }

            return row;
        }

        Fill();
        var refresh = new Button { Content = "Show what's on you" };
        refresh.Click += (_, _) => Fill();
        return OverlayUi.Section("Buff and debuff icons",
            Ui.Note("Each effect on you, with its name from the game's own text. Each gets an icon from what it does; Change icon picks another, which its timer shows from then on."),
            refresh, list);
    }
}

/// <summary>Session Gains' settings, on the toolkit's Session Gains page.</summary>
public sealed class GainsSettingsPanel : UserControl
{
    public GainsSettingsPanel(SessionLook look, Action changed, Action restart)
    {
        string[] columns = Enumerable.Range(1, SessionGains.Tracked.Length).Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray();
        var body = new StackPanel();
        void Build()
        {
            body.Children.Clear();
            body.Children.Add(OverlayUi.Section("Show",
                OverlayUi.Ticks("Currencies", SessionGains.Tracked.Select(t => t.Name), look.Hidden, changed, name => Brush.Parse(SessionWindow.Colors[name])),
                OverlayUi.Tick("Per hour", look.Rates, on => { look.Rates = on; changed(); })));
            body.Children.Add(OverlayUi.Section("Layout",
                OverlayUi.Chips("Size", SessionLook.Sizes, () => look.Size, v => { look.Size = v; changed(); }),
                OverlayUi.Chips("Columns", columns, () => look.Columns.ToString(CultureInfo.InvariantCulture), v => { look.Columns = int.Parse(v, CultureInfo.InvariantCulture); changed(); }),
                Ui.Note("One row puts SESSION and the timer in front."),
                Ui.Button("Reset layout", () =>
                {
                    look.Reset();
                    changed();
                    Build();
                })));
            body.Children.Add(OverlayUi.Section("Session",
                Ui.Note("Counts from when the toolkit found you, or from the last reset, and leaves out what a defeat costs."),
                Ui.Button("Reset session", restart, "Start counting again from now")));
        }

        Build();
        Content = body;
    }
}

/// <summary>The item log's settings, on the toolkit's Item Log page.</summary>
public sealed class ItemLogSettingsPanel : UserControl
{
    public ItemLogSettingsPanel(ItemLogLook look, Action changed, Action clear)
    {
        string[] lines = ItemLogLook.LineChoices.Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray();
        var body = new StackPanel();
        void Build()
        {
            body.Children.Clear();
            body.Children.Add(OverlayUi.Section("Show",
                OverlayUi.Ticks("Grades", ItemTable.Grades.Select(g => g.Grade), look.HiddenGrades, changed, grade => Brush.Parse(ItemTable.ColorOf(grade))),
                OverlayUi.Ticks("Types", ItemTable.Types, look.HiddenTypes, changed)));
            body.Children.Add(OverlayUi.Section("Layout",
                OverlayUi.Chips("Lines", lines, () => look.Lines.ToString(CultureInfo.InvariantCulture), v => { look.Lines = int.Parse(v, CultureInfo.InvariantCulture); changed(); }),
                OverlayUi.Chips("Size", SessionLook.Sizes, () => look.Size, v => { look.Size = v; changed(); }),
                OverlayUi.Tick("Show times", look.Times, on => { look.Times = on; changed(); }),
                Ui.Button("Reset layout", () =>
                {
                    look.Reset();
                    changed();
                    Build();
                })));
            body.Children.Add(OverlayUi.Section("Log",
                Ui.Note("Item names, grades and types come from " + ItemTable.SourcePage + "."),
                Ui.Button("Clear log", clear, "Empty the item log")));
        }

        Build();
        Content = body;
    }
}
