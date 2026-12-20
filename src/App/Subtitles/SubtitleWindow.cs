using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace ArnoA2.App;

/// <summary>The live subtitles: the newest lines heard, translated, each fading after a while.
/// Drag it anywhere; right-click for its settings.</summary>
public sealed class SubtitleWindow : Window
{
    readonly SubtitleSettings look;
    readonly Func<string> status;
    readonly StackPanel lines = new() { Spacing = 6 };
    readonly TextBlock waiting = new() { Foreground = Navy.OverlayText2, TextAlignment = TextAlignment.Center };
    readonly List<SubtitleLine> shown = new();
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(1) };

    public SubtitleWindow(SubtitleSettings look, Func<string> status, Action<int, int> moved)
    {
        this.look = look;
        this.status = status;
        Title = KdeWindowRules.SubtitleTitle;
        Icon = ToolTheme.AppIcon;
        SizeToContent = SizeToContent.Height;
        Width = 620;
        CanResize = false;
        Topmost = true;
        ShowInTaskbar = false;
        WindowDecorations = WindowDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;

        var face = new Border
        {
            Padding = new Thickness(14, 8), CornerRadius = new CornerRadius(8), Background = Navy.Overlay, BorderBrush = Navy.OverlayRim, BorderThickness = new Thickness(1),
            Child = new StackPanel { Children = { lines, waiting } }, Cursor = new Cursor(StandardCursorType.SizeAll)
        };
        ToolTip.SetTip(face, "Live subtitles. Drag to move, right-click for options");
        face.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(face).Properties.IsLeftButtonPressed)
                BeginMoveDrag(e);
        };
        face.ContextMenu = new ContextMenu();
        face.ContextMenu.Opening += (_, _) => face.ContextMenu.ItemsSource = OverlayMenu.Items(ShowSettings, Close, ("Clear", Clear));
        Content = face;

        Opened += (_, _) =>
        {
            if (look.X is int left && look.Y is int top && Screens.ScreenFromPoint(new PixelPoint(left, top)) != null)
                Position = new PixelPoint(left, top);
            else if (Screens.Primary is { } main)
                Position = new PixelPoint(main.WorkingArea.X + (main.WorkingArea.Width - 620) / 2, main.WorkingArea.Bottom - 260);
            PositionChanged += (_, e) => moved(e.Point.X, e.Point.Y);
        };
        tick.Tick += (_, _) => Draw();
        tick.Start();
        Closed += (_, _) => tick.Stop();
        Draw();
    }

    /// <summary>Opens the subtitles' settings in the toolkit.</summary>
    public Action? ShowSettings { get; set; }

    /// <summary>Adds a line, or puts a translation in place of the line it translates.</summary>
    public void Add(SubtitleLine line)
    {
        int at = line.Id == 0 ? -1 : shown.FindIndex(l => l.Id == line.Id);
        if (at >= 0)
            shown[at] = line;
        else
            shown.Add(line);
        Draw();
    }

    public void Clear()
    {
        shown.Clear();
        Draw();
    }

    /// <summary>Redraws: the newest lines that haven't faded yet.</summary>
    public void Draw()
    {
        var now = DateTimeOffset.UtcNow;
        shown.RemoveAll(l => now - l.At > TimeSpan.FromSeconds(look.Seconds));
        while (shown.Count > look.Lines)
            shown.RemoveAt(0);
        double scale = SessionWindow.Scale(look.Size);
        lines.Children.Clear();
        foreach (var line in shown)
        {
            var block = new StackPanel { Spacing = 1 };
            // Waiting for its translation, what was said shows dimmed.
            block.Children.Add(new TextBlock { Text = line.Translated ?? (line.Pending ? line.Original + " …" : line.Original), FontSize = 17 * scale, FontWeight = FontWeight.SemiBold, Foreground = line.Pending ? Navy.OverlayText2 : Navy.Text, FontStyle = line.Pending ? FontStyle.Italic : FontStyle.Normal, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
            if (look.ShowOriginal && line.Translated != null)
                block.Children.Add(new TextBlock { Text = line.Original, FontSize = 12.5 * scale, Foreground = Navy.OverlayText2, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
            lines.Children.Add(block);
        }

        waiting.FontSize = 12 * scale;
        waiting.Text = status();
        waiting.IsVisible = shown.Count == 0;
    }
}

public sealed class SubtitleSettingsPanel : UserControl
{
    public SubtitleSettingsPanel(SubtitleSettings saved, Func<SubtitleService?> current, Action save, Action restart, Action restyle)
    {
        var panel = new StackPanel { Spacing = 10 };
        var state = Ui.Note("");
        void Show() => state.Text = current() is { } running ? running.Status : "Off";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Show();
        AttachedToVisualTree += (_, _) => timer.Start();
        DetachedFromVisualTree += (_, _) => timer.Stop();
        Show();

        panel.Children.Add(Ui.Heading("Listen to"));
        var apps = new[] { SubtitleSettings.AllSound }.Concat(SubtitleService.Apps()).Append(saved.App).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        panel.Children.Add(Ui.Choice("App", apps, apps.First(a => string.Equals(a, saved.App, StringComparison.OrdinalIgnoreCase)), v =>
        {
            saved.App = v;
            save();
            restart();
        }));
        panel.Children.Add(Ui.Note("Only this app's sound is heard, so pick your voice chat (Vesktop or Discord). The list shows apps playing sound now; open this page again after starting one. All sound hears everything your speakers or headset play, game and videos included, so game noise can turn into stray lines."));
        panel.Children.Add(state);

        panel.Children.Add(Ui.Heading("Languages"));
        var spoken = SubtitleLanguages.Spoken;
        panel.Children.Add(Ui.Choice("Spoken", spoken.Select(l => l.Name).ToArray(), spoken.FirstOrDefault(l => l.Code == saved.Spoken).Name ?? spoken[0].Name, v =>
        {
            saved.Spoken = spoken.First(l => l.Name == v).Code;
            save();
        }));
        var targets = SubtitleLanguages.Targets;
        panel.Children.Add(Ui.Choice("Subtitles in", targets.Select(l => l.Name).ToArray(), targets.FirstOrDefault(l => l.Code == saved.Target).Name ?? targets[0].Name, v =>
        {
            saved.Target = targets.First(l => l.Name == v).Code;
            save();
        }));
        panel.Children.Add(Ui.Note("Picking the spoken language is quicker and surer than detecting it, when everyone speaks the same one."));

        panel.Children.Add(Ui.Heading("Translation"));
        var engines = new[] { ("Groq", "Groq (free)"), ("Gemini", "Gemini (free)"), ("Google", "Google Translate"), ("Local", "This PC"), ("Off", "Off") };
        var google = new StackPanel { Spacing = 8 };
        var localModel = new StackPanel { Spacing = 8 };
        var groq = Cloud(CloudTranslators.Groq, saved, save, "Groq API key", "console.groq.com",
            "Free with a sign-in, no card: make a key at console.groq.com → API Keys. The quickest: a line in well under a second. The free plan allows a few dozen lines a minute and a daily amount; past that, lines show untranslated until it resets. Only the recognised text is sent.");
        var gemini = Cloud(CloudTranslators.Gemini, saved, save, "Gemini API key", "aistudio.google.com",
            "Free with a Google account, no card: make a key at aistudio.google.com → Get API key. Strong with Korean. The free plan allows a set number of lines a minute and a day, and Google may use what's sent on it to improve its models. Only the recognised text is sent.");
        void ShowEngine()
        {
            google.IsVisible = saved.Translator == "Google";
            localModel.IsVisible = saved.Translator == "Local";
            groq.IsVisible = saved.Translator == CloudTranslators.Groq;
            gemini.IsVisible = saved.Translator == CloudTranslators.Gemini;
        }

        panel.Children.Add(Ui.Choice("Translate with", engines.Select(e => e.Item2).ToArray(), engines.FirstOrDefault(e => e.Item1 == saved.Translator).Item2 ?? "Google Translate", v =>
        {
            saved.Translator = engines.First(e => e.Item2 == v).Item1;
            save();
            ShowEngine();
        }));
        var key = new TextBox { Text = saved.ApiKey, PasswordChar = '•', PlaceholderText = "Google Cloud API key", Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
        key.LostFocus += (_, _) =>
        {
            saved.ApiKey = key.Text?.Trim() ?? "";
            save();
        };
        google.Children.Add(key);
        google.Children.Add(Ui.Note("Make a key in the Google Cloud console with the Cloud Translation API turned on, and paste it here. Only the recognised text goes to Google, never the sound. It's kept in this PC's settings file. Google is quick and knows the most languages, but its API needs a card on the account."));
        localModel.Children.Add(ModelRow(ModelFile.Translation, "translation model", restart));
        localModel.Children.Add(Ui.Note("Nothing leaves this PC. It runs on the processor, so the graphics card stays free for the game: a couple of seconds a line. It's good with the bigger languages (English, Korean, Japanese, Chinese, European ones) and weak with smaller ones such as Sinhala."));
        panel.Children.Add(groq);
        panel.Children.Add(gemini);
        panel.Children.Add(google);
        panel.Children.Add(localModel);
        panel.Children.Add(Ui.Note("Without translation, or for lines already in your language, the subtitles show what was said."));
        ShowEngine();

        panel.Children.Add(Ui.Heading("Speech model"));
        panel.Children.Add(ModelRow(ModelFile.Speech, "speech model", restart));
        panel.Children.Add(Ui.Toggle("Use the graphics card", saved.Gpu, v =>
        {
            saved.Gpu = v;
            save();
        }));
        panel.Children.Add(Ui.Note("On the graphics card it takes about 1 GB of its memory and a fraction of a second per line. If the game takes that memory, speech recognition restarts by itself and a line or two is missed. Leave this on: on the processor, with the game running, a line can take most of a minute."));

        panel.Children.Add(Ui.Heading("Look"));
        panel.Children.Add(Ui.Choice("Text size", SessionLook.Sizes, saved.Size, v =>
        {
            saved.Size = v;
            save();
            restyle();
        }));
        panel.Children.Add(Ui.Number("Lines shown", saved.Lines, 1, 6, v =>
        {
            saved.Lines = v;
            save();
            restyle();
        }));
        panel.Children.Add(Ui.Number("Seconds each line stays", saved.Seconds, 3, 60, v =>
        {
            saved.Seconds = v;
            save();
            restyle();
        }));
        panel.Children.Add(Ui.Toggle("Show what was said under the translation", saved.ShowOriginal, v =>
        {
            saved.ShowOriginal = v;
            save();
            restyle();
        }));
        Content = panel;
    }

    /// <summary>A key box and the models that key can use, read from the service.</summary>
    static Control Cloud(string service, SubtitleSettings saved, Action save, string placeholder, string site, string about)
    {
        bool groq = service == CloudTranslators.Groq;
        string Model() => groq ? saved.GroqModel : saved.GeminiModel;
        void SetModel(string m)
        {
            if (groq)
                saved.GroqModel = m;
            else
                saved.GeminiModel = m;
        }

        var key = new TextBox { Text = saved.KeyOf(service), PasswordChar = '•', PlaceholderText = placeholder, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
        var models = new ComboBox { ItemsSource = new[] { Model() }, SelectedItem = Model(), Width = 260 };
        var found = Ui.Note("");
        bool filling = false;
        models.SelectionChanged += (_, _) =>
        {
            if (!filling && models.SelectedItem is string m && m != Model())
            {
                SetModel(m);
                save();
            }
        };

        async Task Load()
        {
            string k = key.Text?.Trim() ?? "";
            if (k.Length == 0)
            {
                found.Text = $"Paste a key from {site}, then the models it can use show here.";
                return;
            }

            found.Text = "Asking for its models…";
            var offered = await CloudTranslators.Models(service, k);
            string pick = CloudTranslators.Pick(service, Model(), offered);
            filling = true;
            models.ItemsSource = offered is { Length: > 0 } ? offered : new[] { pick };
            models.SelectedItem = pick;
            filling = false;
            if (pick != Model())
            {
                SetModel(pick);
                save();
            }

            found.Text = offered == null ? $"{service} didn't list its models: check the key." : $"{offered.Length} models. {pick} is picked; any other works too.";
        }

        key.LostFocus += async (_, _) =>
        {
            string k = key.Text?.Trim() ?? "";
            if (k == saved.KeyOf(service))
                return;
            if (groq)
                saved.GroqKey = k;
            else
                saved.GeminiKey = k;
            save();
            await Load();
        };
        var box = new StackPanel { Spacing = 8, Children = { key } };
        var row = new DockPanel();
        DockPanel.SetDock(models, Dock.Right);
        row.Children.Add(models);
        row.Children.Add(new TextBlock { Text = "Model", VerticalAlignment = VerticalAlignment.Center });
        box.Children.Add(row);
        box.Children.Add(found);
        box.Children.Add(Ui.Note(about));
        box.AttachedToVisualTree += async (_, _) => await Load();
        return box;
    }

    /// <summary>The toolkit's data folder, where the model is kept.</summary>
    public static string Folder { get; set; } = "";

    /// <summary>Whether the model is here, and a button to download it with its progress.</summary>
    static Control ModelRow(ModelFile file, string what, Action done)
    {
        var note = Ui.Note("");
        var progress = new ProgressBar { Minimum = 0, Maximum = 1, Width = 320, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false };
        var download = Ui.Button($"Download the {what} ({file.Size})", () => { });
        void Show()
        {
            bool has = file.On(Folder);
            note.Text = has ? $"{file.Label} is on this PC." : $"{file.Label}, from its maker's page on Hugging Face: a one-time download of {file.Size}.";
            download.IsVisible = !has;
        }

        download.Click += async (_, _) =>
        {
            download.IsEnabled = false;
            progress.IsVisible = true;
            bool ok;
            try
            {
                ok = await file.Download(Folder, new Progress<double>(p => progress.Value = p), CancellationToken.None);
            }
            catch (Exception e) when (e is HttpRequestException or IOException)
            {
                ok = false;
            }

            progress.IsVisible = false;
            download.IsEnabled = true;
            Show();
            if (!ok)
                note.Text = "The download failed or didn't check out; try again.";
            else
                done();
        };
        Show();
        return new StackPanel { Spacing = 8, Children = { note, progress, download } };
    }
}
