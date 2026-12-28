using System.Globalization;
using ArnoA2.App.Dps;
using ArnoA2.Meter;
using ArnoA2.Protocol;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArnoA2.App;

/// <summary>Home: today at a glance. You and your session, what comes next, every tool's switch
/// and your last fight, all from what the toolkit has really seen; empty until it has.</summary>
public sealed partial class HubWindow
{
    // Redraws Home's live parts each second while it's open.
    Action? homeLive;
    // The last fight shown, by the meter's count of saved fights, so the history isn't read each second.
    int homeFights = -1;

    Control HomeView()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), ColumnSpacing = 14, RowSpacing = 14 };
        void Put(Control card, int row, int column)
        {
            Grid.SetRow(card, row);
            Grid.SetColumn(card, column);
            grid.Children.Add(card);
        }

        Put(YouCard(), 0, 0);
        Put(NextCard(), 0, 1);
        Put(ToolsCard(), 1, 0);
        Put(FightCard(), 1, 1);
        var overGame = OverGameCard();
        Grid.SetColumnSpan(overGame, 2);
        Put(overGame, 2, 0);
        homeFights = -1;
        return new StackPanel
        {
            Spacing = 14, Margin = new Thickness(28, 22, 28, 24),
            Children =
            {
                HomeTitle(),
                grid
            }
        };
    }

    Control HomeTitle()
    {
        var head = new DockPanel();
        var arrange = Button("Arrange overlays", Arrange, "Show every open overlay outlined and named, to drag into place", primary: true);
        DockPanel.SetDock(arrange, Dock.Right);
        head.Children.Add(arrange);
        head.Children.Add(new StackPanel { Children = { Text("Home", 24, Navy.Text, FontWeight.Bold), Text("Today at a glance. Everything here comes from the game as the toolkit sees it.", 12.5, Navy.Text2) } });
        return head;
    }

    /// <summary>Starts arranging the open overlays, or ends it.</summary>
    public void Arrange()
    {
        if (arranger.On)
            arranger.Stop();
        else
            arranger.Start();
    }

    /// <summary>Whether overlays are being arranged, and how many, for tests.</summary>
    public (bool On, int Count) Arranging => (arranger.On, arranger.Count);

    void ShowHome()
    {
        opened = HomePage;
        toolsView.IsVisible = false;
        pageView.IsVisible = true;
        pageView.Child = new ScrollViewer { Content = HomeView() };
        homeLive?.Invoke();
        Mark();
    }

    static Border HomeCard(string title, Control body, Control? action = null)
    {
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        if (action != null)
        {
            DockPanel.SetDock(action, Dock.Right);
            head.Children.Add(action);
        }

        head.Children.Add(Navy.Caps(title));
        var card = new Border
        {
            Padding = new Thickness(16, 12, 16, 16), CornerRadius = new CornerRadius(10), Background = Navy.Surface1, BorderBrush = Navy.Line, BorderThickness = new Thickness(1),
            Child = new StackPanel { Children = { head, body } }
        };
        card.Classes.Add("card");
        return card;
    }

    // A label on the left and its value on the right.
    static (Grid Row, TextBlock Value) Fact(string label)
    {
        var value = Text("—", 13, Navy.Text, FontWeight.SemiBold);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 24 };
        row.Children.Add(Text(label, 12.5, Navy.Text2));
        Grid.SetColumn(value, 1);
        row.Children.Add(value);
        return (row, value);
    }

    Control YouCard()
    {
        var who = Text("—", 18, Navy.Text, FontWeight.Bold);
        var logo = new Border { Width = 34, Height = 34 };
        var state = Text("", 12, Navy.Muted);
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 0, 0, 8), Children = { logo, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { who, state } } } };
        var (sessionRow, sessionValue) = Fact("Session");
        var (whereRow, whereValue) = Fact("Where");
        var (pingRow, pingValue) = Fact("Ping");
        var body = new StackPanel { Spacing = 2, Children = { head, sessionRow, whereRow, pingRow } };
        var gains = new StackPanel { Spacing = 2, Margin = new Thickness(0, 8, 0, 0) };
        var gainValues = SessionGains.Tracked.Select(t =>
        {
            var (row, value) = Fact(t.Name);
            gains.Children.Add(row);
            return (t.Item, value);
        }).ToArray();
        var nothing = Ui.Note("Nothing earned yet this session.");
        body.Children.Add(new Border { Height = 1, Background = Navy.Line, Margin = new Thickness(0, 8, 0, 0) });
        body.Children.Add(gains);
        body.Children.Add(nothing);
        PlayerClass? shownClass = null;
        bool firstClass = true;
        homeLive += () =>
        {
            bool found = app.CaptureStatus.StartsWith("Capturing", StringComparison.Ordinal);
            string name = app.Meter.Character ?? app.Meter.Settings.Character ?? "";
            who.Text = name.Length > 0 ? name : "Your character";
            state.Text = !found ? "Waiting for the game" : app.Meter.Connection == Connection.Live ? "Connected" : "Finding you";
            var job = app.Meter.LocalClass;
            if (firstClass || job != shownClass)
            {
                (shownClass, firstClass) = (job, false);
                logo.Child = Dps.Ui.Logo(job, 34);
            }

            sessionValue.Text = found ? SessionWindow.Elapsed(session.Elapsed) : "—";
            whereValue.Text = found && position.Region.Length > 0 ? Region() : "—";
            pingValue.Text = app.Ping is int ms ? $"{ms} ms" : "—";
            var now = DateTimeOffset.UtcNow;
            bool any = false;
            foreach (var (item, value) in gainValues)
            {
                long got = app.Meter.Session.Gained(item);
                any |= got != 0;
                value.Text = got == 0 ? "0" : $"{SessionWindow.Earned(got)}  ·  {SessionWindow.Rate(app.Meter.Session.PerHour(item, now))}";
            }

            gains.IsVisible = any;
            nothing.IsVisible = !any;
        };
        return HomeCard("You", body, Button("Session Gains", () => ShowTool(ToolOf("session"), 0), "Session Gains' page"));
    }

    Control NextCard()
    {
        var list = new StackPanel { Spacing = 2 };
        var note = Ui.Note("");
        homeLive += () =>
        {
            var now = DateTimeOffset.UtcNow;
            list.Children.Clear();
            var events = new[] { (GameEvents.Shugo, saved.Events.Shugo), (GameEvents.AirRaid, saved.Events.AirRaid), (GameEvents.Rift, saved.Events.Rift) }
                .Select(e => (Name: e.Item1, Alert: e.Item2, At: GameEvents.Next(e.Item1, now, saved.Events)))
                .Append((Name: "Black Cloud Merchant's stock", Alert: saved.Events.MerchantHourly, At: GameEvents.NextStock(now)))
                .OrderBy(e => e.At);
            foreach (var (name, alert, at) in events)
            {
                var wait = at - now;
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10, MinHeight = 28 };
                row.Children.Add(Text(at.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture), 13, Navy.Text, FontWeight.SemiBold));
                var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = { Text(name, 12.5, Navy.Text2) } };
                if (alert)
                    label.Children.Add(Pill(null, new TextBlock { Text = "alert on", FontSize = 10, Foreground = Navy.Accent }));
                Grid.SetColumn(label, 1);
                row.Children.Add(label);
                var left = Text(wait.TotalMinutes < 1 ? "now" : wait.TotalHours < 1 ? $"in {(int)wait.TotalMinutes} min" : $"in {(int)wait.TotalHours} h {wait.Minutes} min", 12, wait.TotalMinutes < 10 ? Navy.Warning : Navy.Muted);
                Grid.SetColumn(left, 2);
                row.Children.Add(left);
                list.Children.Add(row);
            }

            note.Text = "On this PC's clock, from the published schedule. After maintenance, the game's Event menu is the one to trust.";
        };
        return HomeCard("Next up", new StackPanel { Spacing = 8, Children = { list, note } }, Button("Event Alerts", () => ShowDrawer(EventsDrawer), "Choose which events alert you"));
    }

    Control ToolsCard()
    {
        var tiles = new Avalonia.Controls.Primitives.UniformGrid { Columns = 2 };
        var lives = new List<(Tool Tool, TextBlock Live)>();
        foreach (var tool in tools)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
            var icon = IconOf(tool, 18);
            icon.Width = 22;
            grid.Children.Add(icon);
            var live = Text("", 11, Navy.Muted);
            live.TextTrimming = TextTrimming.CharacterEllipsis;
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Text(tool.Name, 12.5, Navy.Text, FontWeight.SemiBold), live } };
            Grid.SetColumn(words, 1);
            grid.Children.Add(words);
            var toggle = Toggle(tool.Running, () =>
            {
                if (tool.Running())
                    tool.Close();
                else
                    tool.Open();
            }, "Show or hide the " + tool.Name + " overlay");
            Grid.SetColumn(toggle, 2);
            grid.Children.Add(toggle);
            tiles.Children.Add(Hot(new Border { Padding = new Thickness(8, 6), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Child = grid }, () => ShowTool(tool, 0), tool.About));
            lives.Add((tool, live));
        }

        homeLive += () =>
        {
            foreach (var (tool, live) in lives)
                live.Text = tool.Running() ? tool.Live() : "Off";
        };
        return HomeCard("Tools", tiles, Button("All tools", () => ShowDrawer(ToolsPage), "The Tools page"));
    }

    Control FightCard()
    {
        var body = new StackPanel { Spacing = 6 };
        homeLive += () =>
        {
            if (homeFights == app.Meter.FightsSaved)
                return;
            homeFights = app.Meter.FightsSaved;
            body.Children.Clear();
            if (app.Meter.LastFight is not { } fight)
            {
                body.Children.Add(Ui.Note("No fight saved yet. Fights show here once the DPS meter has seen one."));
                return;
            }

            string target = fight.Target.Length > 0 ? fight.Target : "Unknown";
            var start = fight.Start.ToLocalTime();
            string when = start.Date == DateTime.Today ? start.ToString("HH:mm", CultureInfo.InvariantCulture) : start.ToString("d MMM, HH:mm", CultureInfo.CurrentCulture);
            body.Children.Add(Text(target, 16, fight.Boss ? Navy.Text : Navy.Text2, FontWeight.Bold));
            body.Children.Add(Text($"{when}  ·  {SessionWindow.Elapsed(TimeSpan.FromSeconds(fight.Seconds))}{(fight.Killed ? "  ·  killed" : "")}  ·  {Plural(fight.Players.Count, "player")}", 12, Navy.Muted));
            double top = Math.Max(1, fight.Players.Count > 0 ? fight.Players.Max(p => p.Dps) : 1);
            foreach (var player in fight.Players.Take(6))
            {
                var color = new SolidColorBrush(Dps.Ui.ClassColor(player.Class));
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 2, 0, 0) };
                row.Children.Add(Dps.Ui.Logo(player.Class, 18));
                var bar = new Grid();
                bar.Children.Add(new Border { Height = 20, CornerRadius = new CornerRadius(4), Background = Navy.Track });
                bar.Children.Add(new Border { Height = 20, CornerRadius = new CornerRadius(4), Background = color, Opacity = 0.55, HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Tag = player.Dps / top });
                var name = Text(player.Name ?? (player.You ? "You" : "Player " + player.Actor), 12, Navy.Text, player.You ? FontWeight.Bold : FontWeight.Normal);
                name.Margin = new Thickness(8, 0);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                bar.Children.Add(name);
                // The filled part follows the bar's width.
                bar.SizeChanged += (_, e) => ((Border)bar.Children[1]).Width = e.NewSize.Width * (double)((Border)bar.Children[1]).Tag!;
                Grid.SetColumn(bar, 1);
                row.Children.Add(bar);
                var numbers = Text($"{MeterWindow.Short(player.Dps)}/s  {player.Share:P0}", 11.5, Navy.Text2);
                numbers.MinWidth = 96;
                numbers.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(numbers, 2);
                row.Children.Add(numbers);
                body.Children.Add(row);
            }
        };
        return HomeCard("Last fight", body, Button("Fight log", () => ShowDrawer(LogDrawer), "Every fight saved"));
    }
}
