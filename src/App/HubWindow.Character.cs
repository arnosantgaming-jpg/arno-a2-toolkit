using ArnoA2.App.Armory;
using ArnoA2.App.Dps;
using ArnoA2.Protocol;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace ArnoA2.App;

/// <summary>My Character: your stats and gear as the official AION 2 site shows them, looked
/// up when the page opens (at most every few minutes) or when asked, and kept for next time.</summary>
public sealed partial class HubWindow
{
    public const string CharacterPage = "character";
    static readonly TimeSpan LookAgain = TimeSpan.FromMinutes(10);

    /// <summary>Where the page looks characters up; tests give it a stand-in.</summary>
    public ArmoryClient Armory { get; set; } = new();

    Saved? sheetSaved;
    bool sheetLoaded;
    IReadOnlyList<Found>? choices;
    string? armoryError;
    bool looking;
    string? typedName;
    // A character picked from the list: its server and class tell same-named ones apart.
    int? typedServer;
    PlayerClass? typedClass;
    string? gameCharacter;

    CharacterBook? book;
    DateTimeOffset bookSaved;

    /// <summary>Every character you've played, kept in characters.json.</summary>
    public CharacterBook Characters => book ??= CharacterBook.Load(folder);

    // Each second in game counts for the character you're on; saved every half minute.
    void TrackCharacter()
    {
        if (app.Meter.Character is not { } name || app.Meter.LocalEntity == null || !app.Meter.InWorld)
            return;
        var now = DateTimeOffset.Now;
        Characters.Played(name, app.Meter.Server, app.Meter.LocalClass, app.Meter.Session.Total(930100031), app.Meter.Session.Total(930100003), now, clock.Interval);
        // Logging in or switching character: the page follows to the one you're on now.
        if (gameCharacter != name)
        {
            gameCharacter = name;
            (typedName, typedServer, typedClass) = (null, null, null);
            if (opened == CharacterPage)
                ShowCharacter();
        }
        if (now - bookSaved > TimeSpan.FromSeconds(30))
        {
            Characters.Save(folder);
            bookSaved = now;
        }
    }

    // What the official site says goes with the character it's about.
    void Looked(Saved got)
    {
        try
        {
            var sheet = ArmoryClient.ParseSheet(got.Info, got.Equipment);
            var entry = Characters.Get(got.Who.Name, got.Who.ServerId);
            (entry.ServerName, entry.Level, entry.Power) = (got.Who.ServerName, sheet.Level, sheet.Power);
            entry.Class ??= sheet.Class ?? got.Who.Class;
            if (entry.LastSeen == default)
                entry.LastSeen = got.Fetched;
            Characters.Save(folder);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
        }
    }

    /// <summary>Your character's name: from the game, else the one set in the meter.</summary>
    string? MyName => app.Meter.Character ?? app.Meter.Settings.Character;

    // The character the page is about: one you picked, else the one you're playing, else the
    // last one known.
    (string? Name, int? Server, PlayerClass? Class) Shown() => typedName != null ? (typedName, typedServer, typedClass)
        : app.Meter.Character is { } playing ? (playing, app.Meter.Server, app.Meter.LocalClass)
        : (MyName ?? saved.MyCharacter?.Name, saved.MyCharacter?.ServerId, saved.MyCharacter?.Class);

    static bool Same(Found who, string name, int? server) => string.Equals(who.Name, name, StringComparison.OrdinalIgnoreCase) && (server == null || who.ServerId == server);

    /// <summary>The lookup the page last started, for tests to wait on.</summary>
    public Task Looking { get; private set; } = Task.CompletedTask;

    /// <summary>Shows one of your characters on My Character; null goes back to the one you're playing.</summary>
    public void ShowCharacter(string? name, int? server = null, PlayerClass? job = null)
    {
        (typedName, typedServer, typedClass) = (name, server, job);
        ShowCharacter();
    }

    void ShowCharacter()
    {
        var (shownName, shownServer, _) = Shown();
        if (!sheetLoaded || shownName != null && (sheetSaved == null || !Same(sheetSaved.Who, shownName, shownServer)))
        {
            // That character's own last lookup, shown at once; looked up again below if it's old.
            sheetSaved = shownName != null ? ArmoryClient.LoadSaved(folder, shownName, shownServer) : ArmoryClient.LoadSaved(folder);
            sheetLoaded = true;
            if (!looking)
                (choices, armoryError) = (null, null);
        }
        opened = CharacterPage;
        toolsView.IsVisible = false;
        pageView.IsVisible = true;
        pageView.Child = new ScrollViewer { Content = CharacterView() };
        Mark();
        string? name = shownName;
        bool stale = sheetSaved == null || DateTimeOffset.Now - sheetSaved.Fetched > LookAgain || name != null && !Same(sheetSaved.Who, name, shownServer);
        if (!looking && choices == null && armoryError == null && name != null && stale)
            Looking = LookUp(name);
    }

    /// <summary>Looks the character up: <paramref name="who"/> if given, else the one chosen
    /// before under that name, else whoever the search finds that's you.</summary>
    public async Task LookUp(string name, Found? who = null, bool choose = false)
    {
        if (looking)
            return;
        (looking, armoryError, choices) = (true, null, null);
        Redraw();
        try
        {
            var (_, server, job) = string.Equals(Shown().Name, name, StringComparison.OrdinalIgnoreCase) ? Shown() : (name, null, null);
            who ??= choose ? null : saved.MyCharacters.FirstOrDefault(c => Same(c, name, server))
                ?? (saved.MyCharacter is { } chosen && Same(chosen, name, server) ? chosen : null);
            if (who == null)
            {
                var all = await Armory.Find(name);
                who = choose ? null : ArmoryClient.Pick(all, job, server);
                if (who == null)
                {
                    choices = all;
                    if (all.Count == 0)
                        armoryError = $"The official site has no character named {name}.";
                    return;
                }
            }

            var got = await Armory.Load(who, DateTimeOffset.Now);
            sheetSaved = got;
            ArmoryClient.Keep(folder, got);
            Looked(got);
            Remember(s =>
            {
                s.MyCharacter = who;
                s.MyCharacters.RemoveAll(c => Same(c, who.Name, who.ServerId));
                s.MyCharacters.Add(who);
            });
            if (typedName != null)
                (typedName, typedServer, typedClass) = (who.Name, who.ServerId, who.Class);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            armoryError = ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } ? ex.Message : "Couldn't reach the official AION 2 site. Try again in a moment.";
        }
        finally
        {
            looking = false;
            Redraw();
        }

        void Redraw() => Dispatcher.UIThread.Post(() =>
        {
            if (opened == CharacterPage)
                pageView.Child = new ScrollViewer { Content = CharacterView() };
        });
    }

    Control CharacterView()
    {
        var page = new StackPanel { Spacing = 14, Margin = new Thickness(28, 22, 28, 24), MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Left };
        string? name = Shown().Name ?? sheetSaved?.Who.Name;
        var head = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (sheetSaved is { } shown)
            actions.Children.Add(Button("Open on the site", () => Desktop.Open(SiteLink(shown.Who), "xdg-open"), "The same character on the official AION 2 site, in your browser"));
        if (name != null)
            actions.Children.Add(Button(looking ? "Looking up…" : "Look up again", () => _ = LookUp(name), "Get your stats and gear from the official site now", primary: true));
        DockPanel.SetDock(actions, Dock.Right);
        head.Children.Add(actions);
        head.Children.Add(new StackPanel { Children = { Text("My Character", 24, Navy.Text, FontWeight.Bold), Text("Your stats and gear, from the official AION 2 site.", 12.5, Navy.Text2) } });
        if (Picker() is { } picker)
        {
            DockPanel.SetDock(picker, Dock.Right);
            picker.Margin = new Thickness(0, 0, 10, 0);
            head.Children.Insert(1, picker);
        }
        page.Children.Add(head);
        if (Characters.Entries.Count > 0)
            page.Children.Add(CharactersCard());

        if (looking)
            page.Children.Add(Ui.Note("Looking you up on the official site…"));
        if (armoryError != null)
            page.Children.Add(new TextBlock { Text = armoryError, FontSize = 12.5, Foreground = Navy.Warning, TextWrapping = TextWrapping.Wrap });
        if (name == null || choices is { Count: 0 } || armoryError != null && sheetSaved == null)
            page.Children.Add(HomeCard("Who are you?", NameBox(name)));
        if (choices is { Count: > 0 })
            page.Children.Add(ChoiceCard(choices));

        if (sheetSaved is { } got && (choices == null || choices.Count == 0))
        {
            Sheet sheet;
            try
            {
                sheet = ArmoryClient.ParseSheet(got.Info, got.Equipment);
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
            {
                page.Children.Add(Ui.Note("The saved lookup can't be read. Look up again."));
                return page;
            }

            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 14 };
            var profile = ProfileCard(sheet, got);
            var extras = ExtrasCard(sheet);
            Grid.SetColumn(extras, 1);
            top.Children.Add(profile);
            top.Children.Add(extras);
            page.Children.Add(top);
            page.Children.Add(StatsCard(sheet));
            page.Children.Add(GearCard(sheet));
            page.Children.Add(Ui.Note("From the official AION 2 site (aion2.plaync.com), which can lag behind the game. Looking up sends your character's name there; nothing else."));
        }
        else if (!looking && name != null && choices == null && armoryError == null)
            page.Children.Add(Ui.Note("Nothing looked up yet."));

        return page;
    }

    // Every character you have, to switch the page between them. The one you log in as is picked
    // for you; one looked up by name joins the list too.
    ComboBox? Picker()
    {
        var all = Characters.Recent;
        if (all.Count == 0)
            return null;
        var (name, server, _) = Shown();
        var box = new ComboBox { MinWidth = 210, VerticalAlignment = VerticalAlignment.Center };
        int chosen = -1;
        for (int i = 0; i < all.Count; i++)
        {
            var c = all[i];
            box.Items.Add(new ComboBoxItem { Tag = c, Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
            {
                ArnoA2.App.Dps.Ui.Logo(c.Class, 18),
                Text(c.Name, 13, Navy.Text, FontWeight.SemiBold),
                Text(c.ServerName ?? (c.Server is int id ? $"Server {id}" : ""), 11.5, Navy.Muted)
            } } });
            if (name != null && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase) && (server == null || c.Server == null || c.Server == server) && chosen < 0)
                chosen = i;
        }

        box.SelectedIndex = chosen;
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: CharacterEntry c })
                Dispatcher.UIThread.Post(() => ShowCharacter(c.Name, c.Server, c.Class));
        };
        ToolTip.SetTip(box, "Switch between your characters. The one you log in as is picked for you.");
        return box;
    }

    // Every character you've played: where, what the site last said, what's in the bag and how
    // long you've played. Picking one looks it up below.
    Control CharactersCard()
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        string[] heads = { "CHARACTER", "SERVER", "LEVEL", "COMBAT POWER", "KINAH", "ABYSS POINTS", "TODAY", "PLAYED", "LAST PLAYED" };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,1.2*,0.7*,1.2*,1.3*,1.1*,0.9*,0.9*,1.2*"), ColumnSpacing = 10 };
        void Cell(Control c, int row, int col)
        {
            Grid.SetRow(c, row);
            Grid.SetColumn(c, col);
            grid.Children.Add(c);
        }

        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int i = 0; i < heads.Length; i++)
        {
            var h = Text(heads[i], 10.5, Navy.Muted, FontWeight.SemiBold);
            h.LetterSpacing = 0.8;
            h.Margin = new Thickness(0, 0, 0, 6);
            h.HorizontalAlignment = i is 0 or 1 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            Cell(h, 0, i);
        }

        string Hours(double seconds) => seconds < 60 ? "—" : seconds < 3600 ? $"{(int)(seconds / 60)} m" : $"{(int)(seconds / 3600)} h {(int)(seconds % 3600 / 60):00} m";
        string When(DateTimeOffset at)
        {
            if (at == default)
                return "—";
            var local = at.ToLocalTime();
            return DateTimeOffset.Now - at < TimeSpan.FromMinutes(2) ? "Now" : local.Date == DateTime.Today ? "Today " + local.ToString("HH:mm", invariant)
                : local.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : local.ToString("d MMM", invariant);
        }

        int r = 1;
        foreach (var c in Characters.Recent)
        {
            grid.RowDefinitions.Add(new RowDefinition(new GridLength(38)));
            bool you = c.Name == MyName && (app.Meter.Server == null || c.Server == null || c.Server == app.Meter.Server);
            var band = Hot(new Border { CornerRadius = new CornerRadius(6), Background = you ? Navy.AccentSoft : Brushes.Transparent, Margin = new Thickness(-8, 1) }, () =>
            {
                ShowCharacter(c.Name, c.Server, c.Class);
            }, "Look " + c.Name + " up on the official site");
            Grid.SetColumnSpan(band, heads.Length);
            Cell(band, r, 0);
            var logo = ArnoA2.App.Dps.Ui.Logo(c.Class, 20);
            var who = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Children = { logo, Text(c.Name, 13, you ? Navy.Accent : Navy.Text, FontWeight.SemiBold) } };
            Cell(who, r, 0);
            string[] values =
            {
                c.ServerName ?? (c.Server is int id ? $"Server {id}" : "—"),
                c.Level?.ToString(invariant) ?? "—",
                c.Power?.ToString("N0", invariant) ?? "—",
                c.Kinah?.ToString("N0", invariant) ?? "—",
                c.Abyss?.ToString("N0", invariant) ?? "—",
                Hours(c.Day == DateOnly.FromDateTime(DateTime.Now) ? c.TodaySeconds : 0),
                Hours(c.PlayedSeconds),
                When(c.LastSeen)
            };
            for (int i = 0; i < values.Length; i++)
            {
                var t = Text(values[i], 12.5, i == 3 && c.Kinah != null ? Navy.Gold : Navy.Text2, i == 2 ? FontWeight.SemiBold : FontWeight.Normal);
                t.VerticalAlignment = VerticalAlignment.Center;
                t.IsHitTestVisible = false;
                t.HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                Cell(t, r, i + 1);
            }

            r++;
        }

        return HomeCard("Your characters", new StackPanel { Spacing = 8, Children =
        {
            grid,
            Ui.Note("Every character you've played while the toolkit was running. Level and combat power come from the official site when a character is looked up; Kinah and Abyss Points from your bag as last seen. Pick one to look it up.")
        } });
    }

    static string SiteLink(Found who) => $"https://aion2.plaync.com/en-us/characters/{who.ServerId}/{Uri.EscapeDataString(who.CharacterId)}?region={who.Region}";

    Control NameBox(string? name)
    {
        var box = new TextBox { Text = name ?? "", PlaceholderText = "Character name", Width = 220 };
        void Go()
        {
            if (string.IsNullOrWhiteSpace(box.Text))
                return;
            (typedName, typedServer, typedClass) = (box.Text.Trim(), null, null);
            _ = LookUp(typedName, choose: false);
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
                Go();
        };
        return new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Ui.Note(name == null ? "The toolkit learns your name when you log in. Or type it here:" : "Type the name to look up:"),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { box, Button("Find", Go, "Look this name up on the official site", primary: true) } }
            }
        };
    }

    Control ChoiceCard(IReadOnlyList<Found> all)
    {
        var list = new StackPanel { Spacing = 6 };
        list.Children.Add(Ui.Note($"The official site has {all.Count} characters named {all[0].Name}. Pick yours; the toolkit remembers it."));
        foreach (var f in all.Take(30))
        {
            var row = new DockPanel { MinHeight = 32 };
            var pick = Button("This is me", () => _ = LookUp(f.Name, f), $"Show {f.Name} of {f.ServerName}");
            DockPanel.SetDock(pick, Dock.Right);
            row.Children.Add(pick);
            var who = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            who.Children.Add(Dps.Ui.Logo(f.Class, 22));
            who.Children.Add(Text($"Level {f.Level} {(f.Class is { } c ? PlayerClasses.Name(c) : "")}".TrimEnd(), 13, Navy.Text, FontWeight.SemiBold));
            who.Children.Add(Text($"{f.ServerName} ({ArmoryClient.RegionNames.GetValueOrDefault(f.Region, f.Region.ToUpperInvariant())})", 12.5, Navy.Text2));
            row.Children.Add(who);
            list.Children.Add(row);
        }

        if (all.Count > 30)
            list.Children.Add(Ui.Note($"And {all.Count - 30} more with lower levels."));
        return HomeCard("Which one is you?", list);
    }

    Border ProfileCard(Sheet sheet, Saved got)
    {
        var body = new StackPanel { Spacing = 4 };
        var who = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 0, 0, 8) };
        who.Children.Add(Dps.Ui.Logo(sheet.Class, 40));
        who.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Text(sheet.Name, 20, sheet.Class is { } c ? new SolidColorBrush(Dps.Ui.ClassColor(c)) : Navy.Text, FontWeight.Bold),
                Text($"Level {sheet.Level} {sheet.ClassName} · {sheet.Server} ({ArmoryClient.RegionNames.GetValueOrDefault(got.Who.Region, got.Who.Region)}) · {sheet.Race}", 12, Navy.Text2)
            }
        });
        body.Children.Add(who);
        void Line(string label, string value)
        {
            var (row, text) = Fact(label);
            text.Text = value;
            body.Children.Add(row);
        }

        Line("Combat power", sheet.Power.ToString("N0"));
        if (sheet.ItemLevel is { } level)
            Line("Item level", level.ToString("N0"));
        if (!string.IsNullOrEmpty(sheet.Title))
            Line("Title", sheet.Title);
        Line("Looked up", Ago(DateTimeOffset.Now - got.Fetched));
        var other = Button("Not you?", () => _ = LookUp(got.Who.Name, choose: true), "Choose another character with this name");
        return HomeCard("Profile", body, other);
    }

    static string Ago(TimeSpan span) => span.TotalMinutes < 1 ? "just now" : span.TotalHours < 1 ? $"{(int)span.TotalMinutes} min ago" : span.TotalDays < 1 ? $"{(int)span.TotalHours} h ago" : $"{(int)span.TotalDays} days ago";

    Border ExtrasCard(Sheet sheet)
    {
        var body = new StackPanel { Spacing = 4 };
        var (petRow, petText) = Fact("Pet");
        petText.Text = sheet.Pet == null ? "None" : $"{sheet.Pet}{(sheet.PetLevel is { } l ? $" · level {l}" : "")}";
        var (wingRow, wingText) = Fact("Wings");
        wingText.Text = sheet.Wing == null ? "None" : $"{sheet.Wing}{(sheet.WingEnchant is > 0 ? $" +{sheet.WingEnchant}" : "")}";
        body.Children.Add(petRow);
        body.Children.Add(wingRow);
        if (sheet.Boards.Count > 0)
        {
            body.Children.Add(Text("Daevanion boards", 12, Navy.Muted).WithMargin(new Thickness(0, 10, 0, 2)));
            foreach (var b in sheet.Boards)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("90,*,64"), MinHeight = 22 };
                row.Children.Add(Text(b.Name, 12.5, Navy.Text2));
                var bar = new ProgressBar { Minimum = 0, Maximum = Math.Max(1, b.Total), Value = b.Open, Height = 6, MinHeight = 6, VerticalAlignment = VerticalAlignment.Center, Foreground = Navy.Accent, Background = Navy.Track };
                Grid.SetColumn(bar, 1);
                row.Children.Add(bar);
                var count = Text($"{b.Open}/{b.Total}", 12, Navy.Text, FontWeight.SemiBold);
                count.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(count, 2);
                row.Children.Add(count);
                body.Children.Add(row);
            }
        }

        return HomeCard("Pet, wings and Daevanion", body);
    }

    static readonly HashSet<string> BaseStats = new() { "STR", "DEX", "INT", "CON", "AGI", "WIS" };

    Border StatsCard(Sheet sheet)
    {
        StackPanel Column(string title, IEnumerable<StatLine> stats)
        {
            var column = new StackPanel { Spacing = 6 };
            column.Children.Add(Text(title, 12, Navy.Muted));
            foreach (var s in stats)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                var words = new StackPanel { Children = { Text(s.Name, 13, s.Value > 0 ? Navy.Text : Navy.Muted) } };
                if (s.Effects.Count > 0)
                    words.Children.Add(new TextBlock { Text = string.Join(" · ", s.Effects), FontSize = 11.5, Foreground = Navy.Text2, TextWrapping = TextWrapping.Wrap });
                row.Children.Add(words);
                var value = Text(s.Value.ToString(), 14, s.Value > 0 ? Navy.Text : Navy.Muted, FontWeight.SemiBold);
                value.VerticalAlignment = VerticalAlignment.Top;
                value.Margin = new Thickness(10, 0, 0, 0);
                Grid.SetColumn(value, 1);
                row.Children.Add(value);
                column.Children.Add(row);
            }

            return column;
        }

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 28 };
        grid.Children.Add(Column("Base", sheet.Stats.Where(s => BaseStats.Contains(s.Type))));
        var gods = Column("Daevanion", sheet.Stats.Where(s => !BaseStats.Contains(s.Type)));
        Grid.SetColumn(gods, 1);
        grid.Children.Add(gods);
        return HomeCard("Stats", grid);
    }

    static readonly HashSet<string> Armour = new() { "MainHand", "SubHand", "Helmet", "Shoulder", "Torso", "Pants", "Gloves", "Boots", "Cape", "Belt" };

    Border GearCard(Sheet sheet)
    {
        StackPanel Column(string title, IEnumerable<GearPiece> pieces)
        {
            var column = new StackPanel { Spacing = 2 };
            column.Children.Add(Text(title, 12, Navy.Muted).WithMargin(new Thickness(0, 0, 0, 4)));
            foreach (var g in pieces)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("84,*,Auto"), MinHeight = 24 };
                row.Children.Add(Text(ArmoryClient.SlotName(g.Slot), 12, Navy.Muted));
                var item = new TextBlock { Text = g.Name, FontSize = 13, Foreground = GradeColor(g.Grade), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                ToolTip.SetTip(item, $"{g.Name}\n{g.Grade}{(g.Exceed > 0 ? $", {g.Exceed} breakthrough{(g.Exceed == 1 ? "" : "s")}" : "")}");
                Grid.SetColumn(item, 1);
                row.Children.Add(item);
                var level = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 0, 0, 0) };
                if (g.Exceed > 0)
                    level.Children.Add(Text($"★{g.Exceed}", 12, Navy.Warning, FontWeight.SemiBold));
                level.Children.Add(Text($"+{g.Enchant}", 13, Navy.Text, FontWeight.SemiBold));
                Grid.SetColumn(level, 2);
                row.Children.Add(level);
                column.Children.Add(row);
            }

            return column;
        }

        if (sheet.Gear.Count == 0)
            return HomeCard("Gear", Ui.Note("The official site shows no equipped gear."));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 28 };
        var left = new StackPanel { Spacing = 14, Children = { Column("Weapons and armour", sheet.Gear.Where(g => Armour.Contains(g.Slot))) } };
        var right = new StackPanel { Spacing = 14, Children = { Column("Accessories", sheet.Gear.Where(g => !Armour.Contains(g.Slot) && !g.Slot.StartsWith("Arcana"))) } };
        if (sheet.Gear.Any(g => g.Slot.StartsWith("Arcana")))
            left.Children.Add(Column("Arcana", sheet.Gear.Where(g => g.Slot.StartsWith("Arcana"))));
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        string legend = sheet.Gear.Any(g => g.Exceed > 0) ? "+ is the enchant level, ★ the breakthroughs." : "+ is the enchant level.";
        return HomeCard("Gear", new StackPanel { Spacing = 10, Children = { grid, Ui.Note(legend) } });
    }

    /// <summary>A colour for each item grade.</summary>
    public static IBrush GradeColor(string grade) => grade switch
    {
        "Rare" => Brush.Parse("#5BD37A"),
        "Legend" or "Legendary" => Brush.Parse("#4FA6FF"),
        "Unique" => Brush.Parse("#F2C14B"),
        "Epic" => Brush.Parse("#FF8A3D"),
        "Special" => Brush.Parse("#C38BFF"),
        "Mythic" => Brush.Parse("#FF5A6E"),
        _ => Navy.Text
    };
}
