using System.Globalization;
using Avalonia.Controls;

namespace ArnoA2.App;

/// <summary>Which timed events to be told about, and how early.</summary>
public sealed class EventAlerts
{
    public bool Shugo { get; set; }
    public bool AirRaid { get; set; }
    public bool Rift { get; set; }
    /// <summary>Which of the three-hourly rift times your server uses: rifts open when the UTC
    /// hour divided by 3 leaves this. 2 (08:00 UTC and every three hours) was seen on Global.</summary>
    public int RiftHour { get; set; } = 2;
    public int Minutes { get; set; } = 2;
    /// <summary>A reminder on the hour, when the merchant's stock changes.</summary>
    public bool MerchantHourly { get; set; }

    public bool Any => Shugo || AirRaid || Rift || MerchantHourly;
}

/// <summary>
/// The game's timed events, from their published schedule: the Shugo Festival on the hour, a
/// Dimensional Invasion (an Air Raid, Accursed Sword or Incursion of the Spirits, picked at
/// random) at half past, and the Spacetime Rift every three hours, at hours that differ between
/// servers, so you pick yours. Nothing is read from the game, so a schedule change after
/// maintenance needs an update here.
/// </summary>
public static class GameEvents
{
    public const string Shugo = "Shugo Festival", AirRaid = "Dimensional Invasion", Rift = "Spacetime Rift";

    /// <summary>When the Black Cloud Merchant's stock next changes: on the hour.</summary>
    public static DateTimeOffset NextStock(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero).AddHours(1);
    }

    static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    /// <summary>The chosen events that start at this minute.</summary>
    public static IEnumerable<string> StartingAt(DateTimeOffset start, EventAlerts on)
    {
        // Every server clock is a whole number of hours from UTC, so minutes and rift hours read alike.
        var utc = start.ToUniversalTime();
        if (utc.Minute == 0 && on.Shugo)
            yield return Shugo;
        if (utc.Minute == 30 && on.AirRaid)
            yield return AirRaid;
        if (utc.Minute == 0 && on.Rift && utc.Hour % 3 == on.RiftHour)
            yield return Rift;
    }

    /// <summary>Events whose alert time, the start less the chosen minutes, falls after
    /// <paramref name="from"/> and up to <paramref name="to"/>. A long gap, such as the PC
    /// sleeping, only looks back two minutes, so old events aren't announced late.</summary>
    public static List<(DateTimeOffset Start, List<string> Names)> Due(DateTimeOffset from, DateTimeOffset to, EventAlerts on)
    {
        var found = new List<(DateTimeOffset, List<string>)>();
        if (to - from > 2 * Minute)
            from = to - 2 * Minute;
        var lead = TimeSpan.FromMinutes(Math.Max(0, on.Minutes));
        var start = Floor(from + lead) + Minute;
        for (; start <= to + lead; start += Minute)
            if (StartingAt(start, on).ToList() is { Count: > 0 } names)
                found.Add((start, names));
        return found;
    }

    /// <summary>When an event next starts, on or after now.</summary>
    public static DateTimeOffset Next(string name, DateTimeOffset now, EventAlerts on)
    {
        var only = new EventAlerts { Shugo = name == Shugo, AirRaid = name == AirRaid, Rift = name == Rift, RiftHour = on.RiftHour };
        var start = Floor(now) + (now == Floor(now) ? TimeSpan.Zero : Minute);
        while (!StartingAt(start, only).Any())
            start += Minute;
        return start;
    }

    /// <summary>What an alert says, e.g. "Shugo Festival and Spacetime Rift in 2 min".</summary>
    public static string Text(IReadOnlyList<string> names, int minutes) =>
        string.Join(" and ", names) + (minutes > 0 ? $" in {minutes.ToString(CultureInfo.InvariantCulture)} min" : (names.Count > 1 ? " start now" : " starts now"));

    /// <summary>A rift choice in this PC's time, e.g. "01:30, 04:30, 07:30 … every 3 hours".</summary>
    public static string RiftTimes(int riftHour, TimeSpan local)
    {
        var times = Enumerable.Range(0, 8).Select(i => TimeSpan.FromHours(riftHour + 3 * i) + local)
            .Select(t => TimeSpan.FromMinutes(((t.TotalMinutes % 1440) + 1440) % 1440)).OrderBy(t => t).Take(3);
        return string.Join(", ", times.Select(t => t.ToString(@"hh\:mm", CultureInfo.InvariantCulture))) + " … every 3 hours";
    }

    static DateTimeOffset Floor(DateTimeOffset time) => new(time.UtcTicks - time.UtcTicks % Minute.Ticks, TimeSpan.Zero);
}

public sealed class EventSettingsPanel : UserControl
{
    public EventSettingsPanel(EventAlerts saved, Action save)
    {
        var next = Ui.Note("");
        void Changed()
        {
            save();
            Show();
        }

        void Show()
        {
            var now = DateTimeOffset.UtcNow;
            next.Text = "Next, on this PC's clock: " + string.Join(" · ", new[] { GameEvents.Shugo, GameEvents.AirRaid, GameEvents.Rift }
                .Select(name => (name, at: GameEvents.Next(name, now, saved).ToLocalTime())).OrderBy(e => e.at).Select(e => $"{e.name} {e.at:HH:mm}"))
                + $"\nBlack Cloud Merchant's next stock: {GameEvents.NextStock(now).ToLocalTime():HH:mm}";
        }

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Ui.Heading("Alerts"));
        panel.Children.Add(Ui.Toggle("Shugo Festival, every hour on the hour", saved.Shugo, v =>
        {
            saved.Shugo = v;
            Changed();
        }));
        panel.Children.Add(Ui.Toggle("Dimensional Invasion (Air Raid and others), every hour at half past", saved.AirRaid, v =>
        {
            saved.AirRaid = v;
            Changed();
        }));
        panel.Children.Add(Ui.Toggle("Spacetime Rift, every three hours", saved.Rift, v =>
        {
            saved.Rift = v;
            Changed();
        }));
        var local = TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);
        var riftChoices = Enumerable.Range(0, 3).Select(h => GameEvents.RiftTimes(h, local)).ToArray();
        var riftTimes = Ui.Choice("Rift times", riftChoices, riftChoices[Math.Clamp(saved.RiftHour, 0, 2)], v =>
        {
            saved.RiftHour = Array.IndexOf(riftChoices, v);
            Changed();
        });
        ((ComboBox)((DockPanel)riftTimes).Children[0]).Width = 300;
        panel.Children.Add(riftTimes);
        panel.Children.Add(Ui.Note("Rifts open at different hours on different servers. Pick the times your rifts open, on this PC's clock; the game's Event menu shows them."));
        panel.Children.Add(Ui.Number("Minutes before it starts", saved.Minutes, 0, 15, v =>
        {
            saved.Minutes = v;
            Changed();
        }));
        panel.Children.Add(next);
        panel.Children.Add(Ui.Heading("Black Cloud Merchant"));
        panel.Children.Add(Ui.Toggle("Remind me each hour when its stock changes", saved.MerchantHourly, v =>
        {
            saved.MerchantHourly = v;
            Changed();
        }));
        panel.Children.Add(Ui.Note("The stock changes on the hour and differs for each character."));
        panel.Children.Add(Ui.Note("Each alert is a sound and a note at the top of the screen, and a banner on the phone map. The times come from the published schedule, not from the game, so after maintenance they can be off: the game's own Event menu is always right."));
        Content = panel;
        Show();
    }

}
