using System.Globalization;
using ArnoA2.Meter;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArnoA2.App.Dps;

/// <summary>Past fights, newest first. A fight opens to its players, a player to their skills.</summary>
public sealed class HistoryPanel : UserControl
{
    const string FightColumns = "96,2*,44,52,52,16";
    const string PickColumns = "24,96,2*,44,52,52,16";
    const string PlayerColumns = "22,2*,54,54,44,*";
    static readonly string[] Lengths = { "Any length", "30 s or more", "1 min or more", "3 min or more" };
    static readonly double[] LengthSeconds = { 0, 30, 60, 180 };
    static readonly string[] Dates = { "Any day", "Today", "Last 7 days", "Last 30 days" };
    const string AllTargets = "Every target";
    readonly AppState app;
    readonly StackPanel rows = new();
    readonly Border bosses, everything, select, back, remove;
    readonly TextBlock title = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Ui.Title, VerticalAlignment = VerticalAlignment.Center };
    readonly Control filters;
    readonly TextBox search = new() { PlaceholderText = "Search a target or player", MinWidth = 150, FontSize = 11.5 };
    readonly ComboBox targets = new() { MinWidth = 150, FontSize = 11.5 };
    readonly ComboBox lengths = new() { ItemsSource = Lengths, SelectedIndex = 0, FontSize = 11.5 };
    readonly ComboBox dates = new() { ItemsSource = Dates, SelectedIndex = 0, FontSize = 11.5 };
    readonly CheckBox kills = new() { Content = "Kills", FontSize = 11.5 };
    // Shown while picking fights, and to ask before anything is deleted.
    readonly Border picking = new() { IsVisible = false, Padding = new Thickness(8, 5), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(4), Background = Ui.Line };
    readonly HashSet<string> picked = new();
    IReadOnlyList<FightRecord> fights;
    FightRecord? reading;
    bool all, listing, selecting, filling;
    int saved;
    BreakdownWindow? breakdown;

    public HistoryPanel(AppState app)
    {
        this.app = app;
        fights = app.Meter.History;

        bosses = Ui.Flat("Bosses", () => Show(false));
        everything = Ui.Flat("All fights", () => Show(true));
        select = Ui.Flat("Select", () =>
        {
            selecting = !selecting;
            picked.Clear();
            List();
        }, "Pick fights to delete");
        back = Ui.Flat("← Back", () => Show(all));
        remove = Ui.Flat("Delete", () => Ask(reading is { } fight ? new[] { fight.Id } : Array.Empty<string>()), "Delete this fight", text: Ui.Muted);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { bosses, everything, select, remove, back } };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(actions, Dock.Right);
        top.Children.Add(actions);
        top.Children.Add(title);

        search.TextChanged += (_, _) => List();
        targets.SelectionChanged += (_, _) => List();
        lengths.SelectionChanged += (_, _) => List();
        dates.SelectionChanged += (_, _) => List();
        kills.IsCheckedChanged += (_, _) => List();
        filters = new WrapPanel { Margin = new Thickness(0, 0, 0, 6), ItemSpacing = 6, LineSpacing = 6, Children = { search, targets, lengths, dates, kills } };

        var head = new StackPanel { Children = { top, filters, picking } };
        DockPanel.SetDock(head, Dock.Top);
        Content = new DockPanel { Children = { head, new ScrollViewer { Content = rows } } };
        Show(false);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        app.Changed += Follow;
        Follow();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        app.Changed -= Follow;
        breakdown?.Close();
    }

    // A fight that just ended appears, unless you are reading another one or picking.
    void Follow()
    {
        if (listing && !selecting && saved != app.Meter.FightsSaved)
            Show(all);
    }

    string Ended => $"A fight appears here {app.Meter.Settings.MeterQuietSeconds} seconds after the last hit.";

    void Show(bool wholeList)
    {
        (all, listing, saved, reading) = (wholeList, true, app.Meter.FightsSaved, null);
        fights = app.Meter.History;
        (bosses.IsVisible, everything.IsVisible, select.IsVisible, back.IsVisible, remove.IsVisible, filters.IsVisible) = (true, true, true, false, false, true);
        Ui.Select(bosses, !all);
        Ui.Select(everything, all);
        // The targets to pick from: those of the fights in this list, the most fought first.
        filling = true;
        string chosen = targets.SelectedItem as string ?? AllTargets;
        var names = fights.Where(f => all || f.Boss).Select(f => f.Target).Where(t => t.Length > 0).GroupBy(t => t).OrderByDescending(g => g.Count()).Select(g => g.Key).Prepend(AllTargets).ToArray();
        targets.ItemsSource = names;
        targets.SelectedItem = names.Contains(chosen) ? chosen : AllTargets;
        filling = false;
        List();
    }

    IEnumerable<FightRecord> Filtered()
    {
        string word = search.Text?.Trim() ?? "";
        string target = targets.SelectedItem as string ?? AllTargets;
        double longest = LengthSeconds[Math.Max(0, lengths.SelectedIndex)];
        var today = DateTimeOffset.Now.Date;
        DateTimeOffset? since = dates.SelectedIndex switch { 1 => today, 2 => today.AddDays(-6), 3 => today.AddDays(-29), _ => null };
        return fights.Where(f => (all || f.Boss)
            && (target == AllTargets || f.Target == target)
            && f.Seconds >= longest
            && (kills.IsChecked != true || f.Killed)
            && (since == null || f.Start.ToLocalTime() >= since)
            && (word.Length == 0 || f.Target.Contains(word, StringComparison.OrdinalIgnoreCase) || f.Players.Any(p => p.Name?.Contains(word, StringComparison.OrdinalIgnoreCase) == true)));
    }

    void List()
    {
        if (filling || !listing)
            return;
        Ui.Select(select, selecting);
        var shown = Filtered().ToArray();
        int total = fights.Count(f => all || f.Boss);
        title.Text = shown.Length == total ? $"{total} fights" : $"{shown.Length} of {total} fights";
        picked.IntersectWith(shown.Select(f => f.Id));
        Picking(shown);
        rows.Children.Clear();
        if (total == 0)
            rows.Children.Add(Ui.Note(all ? Ended : Ended + " A boss is only recognised if the meter was running when it came into view. Everything else is under All fights."));
        else if (shown.Length == 0)
            rows.Children.Add(Ui.Note("No fight matches. Clear a filter to see more."));
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions(selecting ? PickColumns : FightColumns), Height = 18 };
        int shift = selecting ? 1 : 0;
        foreach (var (text, column, right) in new[] { ("WHEN", 0, false), ("TARGET", 1, false), ("TIME", 2, true), ("TEAM", 3, true), ("YOU", 4, true) })
            heading.Children.Add(Ui.Cell(text, 9, Ui.Muted, column + shift, right));
        if (shown.Length > 0)
            rows.Children.Add(heading);
        foreach (var fight in shown)
        {
            if (!selecting)
            {
                rows.Children.Add(Clickable(FightRow(fight, 0), () => Open(fight)));
                continue;
            }

            var grid = FightRow(fight, 1);
            grid.ColumnDefinitions = new ColumnDefinitions(PickColumns);
            var box = new CheckBox { IsChecked = picked.Contains(fight.Id), IsHitTestVisible = false, MinWidth = 0, Padding = new Thickness(0), Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            grid.Children.Add(box);
            rows.Children.Add(Clickable(grid, () =>
            {
                if (!picked.Remove(fight.Id))
                    picked.Add(fight.Id);
                box.IsChecked = picked.Contains(fight.Id);
                Picking(shown);
            }));
        }
    }

    // The bar over the list while picking: how many, all of them, delete or stop.
    void Picking(FightRecord[] shown)
    {
        picking.IsVisible = selecting;
        if (!selecting)
            return;
        var line = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children =
        {
            Ui.Flat(picked.Count == shown.Length && shown.Length > 0 ? "Pick none" : "Pick all shown", () =>
            {
                if (picked.Count == shown.Length)
                    picked.Clear();
                else
                    picked.UnionWith(shown.Select(f => f.Id));
                List();
            }),
            Ui.Flat("Cancel", () =>
            {
                selecting = false;
                picked.Clear();
                List();
            })
        } };
        if (picked.Count > 0)
            buttons.Children.Insert(1, Ui.Flat($"Delete {picked.Count}", () => Ask(picked.ToArray()), "Delete the fights you picked", text: Ui.Danger));
        DockPanel.SetDock(buttons, Dock.Right);
        line.Children.Add(buttons);
        line.Children.Add(Ui.Cell(picked.Count == 0 ? "Click fights to pick them" : $"{picked.Count} picked", 11, Ui.Title, 0));
        picking.Child = line;
    }

    // Deleting can't be undone, so it asks first, in the bar over the list.
    void Ask(string[] ids)
    {
        if (ids.Length == 0)
            return;
        picking.IsVisible = true;
        var line = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children =
        {
            Ui.Flat("Delete", () =>
            {
                app.Meter.Delete(ids);
                selecting = false;
                picked.Clear();
                Show(all);
            }, "Delete for good", text: Ui.Danger),
            Ui.Flat("Keep", () =>
            {
                if (listing)
                    List();
                else
                    picking.IsVisible = false;
            })
        } };
        DockPanel.SetDock(buttons, Dock.Right);
        line.Children.Add(buttons);
        line.Children.Add(Ui.Cell(ids.Length == 1 ? "Delete this fight for good? It can't be undone." : $"Delete {ids.Length} fights for good? It can't be undone.", 11, Ui.Title, 0, bold: true));
        picking.Child = line;
    }

    static Grid FightRow(FightRecord fight, int shift)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(FightColumns), Height = 24 };
        double seconds = Math.Max(1, fight.Seconds);
        grid.Children.Add(Ui.Cell(fight.Start.ToLocalTime().ToString("MMM d HH:mm", CultureInfo.InvariantCulture), 10.5, Ui.Muted, 0 + shift));
        grid.Children.Add(Ui.Cell(fight.Target.Length > 0 ? fight.Target : "Unknown", 11, fight.Boss ? Ui.Title : Ui.Rate, 1 + shift, bold: fight.Boss));
        grid.Children.Add(Ui.Cell(MeterWindow.Clock(fight.Seconds)[3..], 10.5, Ui.Title, 2 + shift, true));
        grid.Children.Add(Ui.Cell(MeterWindow.Short(fight.Damage / seconds), 10.5, Ui.Title, 3 + shift, true));
        grid.Children.Add(Ui.Cell(fight.Players.FirstOrDefault(p => p.You) is { } you ? MeterWindow.Short(you.Damage / seconds) : "–", 10.5, Ui.Accent, 4 + shift, true));
        if (fight.Killed)
            grid.Children.Add(Ui.Cell("✓", 10.5, Ui.Accent, 5 + shift));
        return grid;
    }

    /// <summary>Shows one fight: its players, then DPS over the fight.</summary>
    public void Open(FightRecord fight)
    {
        (listing, reading) = (false, fight);
        picking.IsVisible = false;
        (bosses.IsVisible, everything.IsVisible, select.IsVisible, back.IsVisible, remove.IsVisible, filters.IsVisible) = (false, false, false, true, true, false);
        title.Text = $"{(fight.Target.Length > 0 ? fight.Target : "Unknown")} · {MeterWindow.Clock(fight.Seconds)[3..]}{(fight.Killed ? " · killed" : "")}";
        rows.Children.Clear();
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions(PlayerColumns), Height = 18 };
        foreach (var (text, column, right) in new[] { ("PLAYER", 1, false), ("DPS", 2, true), ("TOTAL", 3, true), ("%", 4, true) })
            heading.Children.Add(Ui.Cell(text, 9, Ui.Muted, column, right));
        rows.Children.Add(heading);
        foreach (var player in fight.Players.OrderByDescending(p => p.Damage))
        {
            var color = Ui.ClassColor(player.Class);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(PlayerColumns), Height = 24, Background = new SolidColorBrush(color, player.You ? 0.16 : 0.07) };
            var logo = Ui.Logo(player.Class, 18);
            Grid.SetColumn(logo, 0);
            grid.Children.Add(logo);
            grid.Children.Add(Ui.Cell($"{player.Name ?? (player.You ? "You" : "Player " + player.Actor)} {Ui.PowerText(player.CombatPower)}", 11, Ui.Title, 1, bold: player.You));
            grid.Children.Add(Ui.Cell(MeterWindow.Short(player.Damage / Math.Max(1, fight.Seconds)), 11, new SolidColorBrush(color), 2, true, true));
            grid.Children.Add(Ui.Cell(MeterWindow.Short(player.Damage), 10.5, Ui.Title, 3, true));
            grid.Children.Add(Ui.Cell(player.Share.ToString("P0", CultureInfo.InvariantCulture), 10.5, Ui.Title, 4, true));
            grid.Children.Add(Ui.ShareBar(player.Share, color, 5));
            rows.Children.Add(Clickable(grid, () =>
            {
                breakdown?.Close();
                breakdown = new BreakdownWindow(player, fight.Seconds);
                breakdown.Closed += (_, _) => breakdown = null;
                breakdown.Show();
            }));
        }

        rows.Children.Add(Chart(fight));
    }

    // DPS over the fight, with a switch between the average so far and the last five seconds.
    static Control Chart(FightRecord fight)
    {
        var chart = new DpsChart(fight.Players);
        var head = new DockPanel { Margin = new Thickness(0, 14, 0, 6) };
        if (!chart.HasData)
        {
            head.Children.Add(Ui.Note("No DPS chart: this fight was saved before the toolkit kept one."));
            return head;
        }

        Border overall = null!, recent = null!;
        void Pick(bool last)
        {
            chart.Recent = last;
            Ui.Select(overall, !last, Ui.Accent, Ui.Muted);
            Ui.Select(recent, last, Ui.Accent, Ui.Muted);
        }

        overall = Ui.Flat("Overall", () => Pick(false), "The average so far: it ends at the fight's DPS");
        recent = Ui.Flat($"Last {DpsChart.Window} s", () => Pick(true), "The rate over the five seconds before each point: shows bursts");
        var choice = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { overall, recent } };
        DockPanel.SetDock(choice, Dock.Right);
        head.Children.Add(choice);
        head.Children.Add(new TextBlock { Text = "DPS OVER THE FIGHT", Tag = "DPS over the fight", FontSize = 9.5, FontWeight = FontWeight.Bold, LetterSpacing = 1.4, Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center });
        Pick(false);
        return new StackPanel { Children = { head, chart, Ui.Note("Point at the chart to read every line. Your line is the thick one.") } };
    }

    static Border Clickable(Grid grid, Action action)
    {
        var row = new Border { Child = grid, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
        row.PointerEntered += (_, _) => row.Background = Ui.Line;
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        row.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
                action();
        };
        return row;
    }
}
