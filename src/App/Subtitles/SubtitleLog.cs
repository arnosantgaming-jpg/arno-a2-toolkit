using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace ArnoA2.App;

/// <summary>
/// What the subtitles heard, a text file a day in the toolkit's data folder: each line with its
/// time, language and translation, and what happened along the way (started, restarted, a
/// translation refused). It stays on this PC, and old days are deleted.
/// </summary>
public sealed class SubtitleLog
{
    readonly object gate = new();

    public SubtitleLog(string folder) => Folder = Path.Combine(folder, "subtitles");

    public string Folder { get; }

    public string PathOf(DateTime day) => Path.Combine(Folder, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt");

    /// <summary>A line as it ends up: translated, or as said when there's nothing to translate.</summary>
    public void Add(SubtitleLine line)
    {
        string text = $"[{line.Language}] {line.Original}";
        if (line.Translated is { } translated && translated != line.Original)
            text += "\n          → " + translated;
        Write(line.At.ToLocalTime(), text);
    }

    /// <summary>Something that happened, such as listening starting or speech recognition restarting.</summary>
    public void Note(string what, DateTimeOffset? at = null) => Write((at ?? DateTimeOffset.Now).ToLocalTime(), "· " + what);

    void Write(DateTimeOffset at, string text)
    {
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(PathOf(at.Date), $"{at:HH:mm:ss}  {text}\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>The days with a log, newest first.</summary>
    public IReadOnlyList<DateTime> Days()
    {
        if (!Directory.Exists(Folder))
            return Array.Empty<DateTime>();
        return Directory.GetFiles(Folder, "*.txt")
            .Select(f => DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : (DateTime?)null)
            .OfType<DateTime>().OrderDescending().ToArray();
    }

    public string Read(DateTime day)
    {
        lock (gate)
        {
            try
            {
                return File.Exists(PathOf(day)) ? File.ReadAllText(PathOf(day)) : "";
            }
            catch (IOException)
            {
                return "";
            }
        }
    }

    /// <summary>Deletes the days older than the ones kept.</summary>
    public void Prune(int keepDays, DateTime today)
    {
        foreach (var day in Days().Where(d => d <= today.Date.AddDays(-keepDays)))
        {
            try
            {
                File.Delete(PathOf(day));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}

/// <summary>The subtitles' log: a day's lines to read back, copy, or find in the folder.</summary>
public sealed class SubtitleLogPanel : UserControl
{
    public SubtitleLogPanel(SubtitleLog log, SubtitleSettings saved, Action save)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Ui.Heading("Keeping it"));
        panel.Children.Add(Ui.Toggle("Keep a log of what's heard", saved.KeepLog, v =>
        {
            saved.KeepLog = v;
            save();
        }));
        panel.Children.Add(Ui.Number("Days kept", saved.LogDays, 1, 365, v =>
        {
            saved.LogDays = v;
            save();
        }));
        panel.Children.Add(Ui.Note("Each line with its time and translation, and what happened along the way. It's kept as a text file a day on this PC only, and older days are deleted."));

        var days = new ComboBox { Width = 200 };
        var text = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 320, MaxHeight = 520, FontSize = 12.5,
            FontFamily = new FontFamily("monospace")
        };
        DateTime? day = null;
        void Fill()
        {
            var all = log.Days();
            var labels = all.Select(d => d == DateTime.Today ? "Today" : d == DateTime.Today.AddDays(-1) ? "Yesterday" : d.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture)).ToArray();
            // Nothing to pick before the first line is heard.
            days.ItemsSource = labels.Length > 0 ? labels : new[] { "Nothing yet" };
            days.Tag = all;
            days.IsEnabled = all.Count > 0;
            days.SelectedIndex = all.Count > 0 && day is { } d && all.Contains(d) ? all.ToList().IndexOf(d) : 0;
        }

        void Show()
        {
            string body = day is { } d ? log.Read(d) : "";
            text.Text = body.Length > 0 ? body : "Nothing logged yet. Lines show up here as they're heard.";
            text.CaretIndex = text.Text.Length;
        }

        days.SelectionChanged += (_, _) =>
        {
            if (days.Tag is IReadOnlyList<DateTime> all && days.SelectedIndex >= 0 && days.SelectedIndex < all.Count)
                day = all[days.SelectedIndex];
            Show();
        };
        panel.Children.Add(Ui.Heading("Read it"));
        var row = new DockPanel();
        DockPanel.SetDock(days, Dock.Right);
        row.Children.Add(days);
        row.Children.Add(new TextBlock { Text = "Day", VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(row);
        panel.Children.Add(text);
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children =
            {
                Ui.Button("Copy", async () =>
                {
                    if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard && day is { } d)
                        await clipboard.SetTextAsync(log.Read(d));
                }, "Copy this day's log"),
                Ui.Button("Open the folder", () => Desktop.Open(Directory.Exists(log.Folder) ? log.Folder : Path.GetDirectoryName(log.Folder)!, "xdg-open"), "The log files, one a day")
            }
        });

        // Today's log grows while it's open.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        string last = "";
        timer.Tick += (_, _) =>
        {
            if (!log.Days().SequenceEqual(days.Tag as IReadOnlyList<DateTime> ?? Array.Empty<DateTime>()))
                Fill();
            string now = day is { } d ? log.Read(d) : "";
            if (now != last)
            {
                last = now;
                Show();
            }
        };
        AttachedToVisualTree += (_, _) =>
        {
            Fill();
            Show();
            timer.Start();
        };
        DetachedFromVisualTree += (_, _) => timer.Stop();
        Content = panel;
    }
}
