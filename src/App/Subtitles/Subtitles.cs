using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using LLama;
using LLama.Common;
using LLama.Native;
using LLama.Sampling;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace ArnoA2.App;

/// <summary>What the live subtitles listen to and how they translate, remembered between starts.</summary>
public sealed class SubtitleSettings
{
    /// <summary>The app whose sound is listened to, by its name (Vesktop, Discord…), or
    /// <see cref="AllSound"/> for everything that plays.</summary>
    public string App { get; set; } = "vesktop";
    public const string AllSound = "All sound";
    /// <summary>The language spoken, or "auto" to tell from each line.</summary>
    public string Spoken { get; set; } = "auto";
    public string Target { get; set; } = "en";
    public bool ShowOriginal { get; set; } = true;
    /// <summary>A Google Cloud API key with the Cloud Translation API on. Without one, lines show
    /// untranslated.</summary>
    public string ApiKey { get; set; } = "";
    /// <summary>Who translates: "Google", "Groq", "Gemini", "Local" (a model on this PC) or "Off".</summary>
    public string Translator { get; set; } = CloudTranslators.Groq;
    /// <summary>Free keys from Groq and Google AI Studio, and the model each uses.</summary>
    public string GroqKey { get; set; } = "";
    public string GroqModel { get; set; } = CloudTranslators.GroqDefault;
    public string GeminiKey { get; set; } = "";
    public string GeminiModel { get; set; } = CloudTranslators.GeminiDefault;

    public string KeyOf(string service) => service switch { CloudTranslators.Groq => GroqKey, CloudTranslators.Gemini => GeminiKey, _ => ApiKey };
    public bool Gpu { get; set; } = true;
    /// <summary>Keep a log of what's heard, a file a day, for this many days.</summary>
    public bool KeepLog { get; set; } = true;
    public int LogDays { get; set; } = 30;
    public string Size { get; set; } = "Medium";
    public int Lines { get; set; } = 3;
    public int Seconds { get; set; } = 10;
    public int? X { get; set; }
    public int? Y { get; set; }
}

/// <summary>A model the subtitles download once: from its maker's page, checked against its checksum.</summary>
public sealed record ModelFile(string Name, string Url, string Sha256, long Bytes, string Label)
{
    /// <summary>Speech recognition: Whisper large-v3 turbo, from whisper.cpp.</summary>
    public static readonly ModelFile Speech = new("ggml-large-v3-turbo-q5_0.bin", "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3-turbo-q5_0.bin",
        "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2", 574_041_195, "Whisper large-v3 turbo");
    /// <summary>Translation on this PC: Qwen3 4B (Apache 2.0), from Qwen.</summary>
    public static readonly ModelFile Translation = new("Qwen3-4B-Q4_K_M.gguf", "https://huggingface.co/Qwen/Qwen3-4B-GGUF/resolve/main/Qwen3-4B-Q4_K_M.gguf",
        "7485fe6f11af29433bc51cab58009521f205840f5b4ae3a32fa7f92e8534fdf5", 2_497_280_256, "Qwen3 4B");

    public string Path(string folder) => System.IO.Path.Combine(folder, "models", Name);
    public bool On(string folder) => File.Exists(Path(folder));
    public string Size => Bytes >= 1_000_000_000 ? $"{Bytes / 1e9:0.0} GB" : $"{Bytes / 1_000_000} MB";

    /// <summary>Downloads the model and checks it; false when it doesn't check out.</summary>
    public async Task<bool> Download(string folder, IProgress<double> progress, CancellationToken cancel)
    {
        string target = Path(folder), part = target + ".part";
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        using (var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
        using (var response = await client.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, cancel))
        {
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(cancel);
            await using var file = File.Create(part);
            var buffer = new byte[1 << 16];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancel)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), cancel);
                total += read;
                progress.Report((double)total / Bytes);
            }
        }

        await using (var check = File.OpenRead(part))
            if (Convert.ToHexStringLower(await SHA256.HashDataAsync(check, cancel)) != Sha256)
            {
                File.Delete(part);
                return false;
            }

        File.Move(part, target, overwrite: true);
        return true;
    }
}

/// <summary>
/// Translates on this PC with a small language model on the processor (the graphics card is
/// left to the game and Whisper): a couple of seconds a line. Loaded on first use.
/// </summary>
public sealed class LocalTranslator : IDisposable
{
    readonly string path;
    LLamaWeights? weights;
    StatelessExecutor? executor;

    public LocalTranslator(string path) => this.path = path;

    public async Task<string?> Translate(string text, string language, CancellationToken cancel)
    {
        if (executor == null)
        {
            NativeLibraryConfig.All.WithCuda(false).WithVulkan(false).WithLogCallback((_, _) => { });
            var options = new ModelParams(path) { ContextSize = 1024, GpuLayerCount = 0, Threads = Math.Clamp(Environment.ProcessorCount / 3, 2, 6) };
            weights = LLamaWeights.LoadFromFile(options);
            executor = new StatelessExecutor(weights, options);
        }

        // Qwen3's chat form, with its thinking step left empty so it answers straight away.
        string prompt = "<|im_start|>system\nYou translate short lines of voice chat from an online game (AION 2) into " + language + ". Reply with the translation only.<|im_end|>\n"
            + "<|im_start|>user\n" + text + "<|im_end|>\n<|im_start|>assistant\n<think>\n\n</think>\n\n";
        var settings = new InferenceParams { MaxTokens = 120, AntiPrompts = new[] { "<|im_end|>" }, SamplingPipeline = new DefaultSamplingPipeline { Temperature = 0 } };
        var answer = new System.Text.StringBuilder();
        await foreach (string piece in executor.InferAsync(prompt, settings, cancel))
            answer.Append(piece);
        string translated = answer.ToString().Replace("<|im_end|>", "").Trim().Trim('"');
        return translated.Length == 0 ? null : translated;
    }

    public void Dispose() => weights?.Dispose();
}

/// <summary>A line heard: what was said, its language, and the translation when there is one.</summary>
/// <summary>A line heard. It shows at once, Pending while its translation comes; the
/// translation then takes its place, matched by Id.</summary>
public sealed record SubtitleLine(string Original, string Language, string? Translated, DateTimeOffset At, float Confidence = 1, long Id = 0, bool Pending = false);

/// <summary>Languages to translate into: Google's code and the name shown.</summary>
public static class SubtitleLanguages
{
    public static readonly (string Code, string Name)[] Targets =
    {
        ("en", "English"), ("ko", "Korean"), ("ja", "Japanese"), ("zh-CN", "Chinese (Simplified)"), ("zh-TW", "Chinese (Traditional)"), ("es", "Spanish"),
        ("pt", "Portuguese"), ("fr", "French"), ("de", "German"), ("it", "Italian"), ("ru", "Russian"), ("uk", "Ukrainian"), ("pl", "Polish"), ("tr", "Turkish"),
        ("ar", "Arabic"), ("hi", "Hindi"), ("si", "Sinhala"), ("ta", "Tamil"), ("th", "Thai"), ("vi", "Vietnamese"), ("id", "Indonesian"), ("ms", "Malay"),
        ("tl", "Filipino"), ("nl", "Dutch"), ("sv", "Swedish"), ("no", "Norwegian"), ("da", "Danish"), ("fi", "Finnish"), ("cs", "Czech"), ("hu", "Hungarian"),
        ("ro", "Romanian"), ("el", "Greek")
    };

    /// <summary>Languages Whisper is told to expect; "auto" tells from each line.</summary>
    public static readonly (string Code, string Name)[] Spoken =
    {
        ("auto", "Any (detect)"), ("ko", "Korean"), ("en", "English"), ("ja", "Japanese"), ("zh", "Chinese"), ("es", "Spanish"), ("pt", "Portuguese"),
        ("fr", "French"), ("de", "German"), ("ru", "Russian"), ("th", "Thai"), ("vi", "Vietnamese"), ("id", "Indonesian")
    };

    public static string NameOf(string code) => Targets.FirstOrDefault(t => t.Code == code).Name ?? code;

    /// <summary>Whether a Whisper language and a Google target are the same, so there's nothing to translate.</summary>
    public static bool Same(string spoken, string target) => target.Split('-')[0] == spoken;
}

/// <summary>
/// Cuts a stream of 16 kHz samples into spoken phrases: speech starts when a 30 ms frame is well
/// above the background level, and a phrase ends after a pause or when it gets long. A little of
/// what came before is kept, so a phrase doesn't start mid-word. The level is judged against the
/// background, not a fixed loudness, as a low system volume reaches it very quietly; each phrase
/// is then raised to a normal level for Whisper.
/// </summary>
public sealed class SpeechCutter
{
    public const int Rate = 16_000;
    const int Frame = Rate * 30 / 1000;
    static readonly int PreRoll = Rate * 300 / 1000, EndAfter = Rate * 500 / 1000, Longest = Rate * 8, Shortest = Rate * 400 / 1000;
    readonly List<float> pending = new(), phrase = new();
    readonly Queue<float[]> before = new();
    float floor = 0.003f;
    int quiet, loud;
    bool speaking;

    /// <summary>Phrases completed by these samples.</summary>
    public List<float[]> Feed(ReadOnlySpan<float> samples)
    {
        var done = new List<float[]>();
        foreach (float s in samples)
            pending.Add(s);
        int at = 0;
        for (; at + Frame <= pending.Count; at += Frame)
        {
            var frame = pending.GetRange(at, Frame).ToArray();
            double sum = 0;
            foreach (float s in frame)
                sum += s * s;
            float level = (float)Math.Sqrt(sum / Frame);
            bool voice = level > Math.Max(0.001f, floor * 3);
            if (!speaking)
            {
                // The background level follows quiet frames, slowly, and never voice.
                if (!voice)
                    floor = floor * 0.95f + level * 0.05f;
                loud = voice ? loud + 1 : 0;
                before.Enqueue(frame);
                while (before.Count * Frame > PreRoll)
                    before.Dequeue();
                if (loud >= 2)
                {
                    speaking = true;
                    quiet = 0;
                    foreach (var kept in before)
                        phrase.AddRange(kept);
                    before.Clear();
                }

                continue;
            }

            phrase.AddRange(frame);
            quiet = voice ? 0 : quiet + Frame;
            if (quiet >= EndAfter || phrase.Count >= Longest)
                done.AddRange(End());
        }

        pending.RemoveRange(0, at);
        return done;
    }

    /// <summary>The phrase with its peak raised to 0.8, at most 100 times louder.</summary>
    public static float[] Louder(float[] samples)
    {
        float peak = samples.Length == 0 ? 0 : samples.Max(Math.Abs);
        if (peak <= 0 || peak >= 0.8f)
            return samples;
        float gain = Math.Min(100, 0.8f / peak);
        for (int i = 0; i < samples.Length; i++)
            samples[i] *= gain;
        return samples;
    }

    IEnumerable<float[]> End()
    {
        speaking = false;
        loud = 0;
        var cut = phrase.ToArray();
        phrase.Clear();
        if (cut.Length - quiet >= Shortest)
            yield return Louder(cut);
    }
}

/// <summary>
/// Live subtitles: listens to one app's sound (Linux, through PipeWire's Pulse server), cuts it
/// into phrases, recognises each with Whisper on this PC and translates it with Google. Only the
/// recognised text goes to Google; the sound stays here.
/// </summary>
public sealed class SubtitleService : IDisposable
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    // Words Whisper makes up from noise or silence, as seen in its training on video captions.
    static readonly string[] MadeUp = { "시청해주셔서 감사합니다", "구독과 좋아요", "Thank you for watching", "Thanks for watching", "ご視聴ありがとうございました", "字幕", "MBC 뉴스" };

    readonly SubtitleSettings settings;
    readonly string modelPath;
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim work = new(1, 1), translating = new(1, 1);
    readonly string folder;
    LocalTranslator? local;
    SpeechProcess? speech;
    // Crashes in a row; a phrase heard puts it back to 0.
    int crashes;
    string? lostWhy;
    Process? capture;

    public SubtitleService(SubtitleSettings settings, string folder)
    {
        this.settings = settings;
        this.folder = folder;
        modelPath = ModelFile.Speech.Path(folder);
    }

    /// <summary>A line heard, raised on a background thread.</summary>
    public event Action<SubtitleLine>? Heard;

    /// <summary>What it's doing, for the settings page and the overlay.</summary>
    public string Status
    {
        get => status;
        private set
        {
            if (status == value)
                return;
            status = value;
            StatusChanged?.Invoke(value);
        }
    }

    string status = "Off";

    /// <summary>The status changed, raised on a background thread.</summary>
    public event Action<string>? StatusChanged;

    public bool HasModel => File.Exists(modelPath);
    public static bool CanListen => OperatingSystem.IsLinux();

    /// <summary>Apps playing sound now, by name, for picking one.</summary>
    public static IReadOnlyList<string> Apps() => Streams().Select(s => s.App).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    static List<(int Index, string App)> Streams()
    {
        var found = new List<(int, string)>();
        if (!CanListen)
            return found;
        try
        {
            using var pactl = Process.Start(new ProcessStartInfo("pactl", "-f json list sink-inputs") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
            if (pactl == null)
                return found;
            string json = pactl.StandardOutput.ReadToEnd();
            pactl.WaitForExit(3000);
            foreach (var input in JsonDocument.Parse(json).RootElement.EnumerateArray())
            {
                var props = input.GetProperty("properties");
                string? app = props.TryGetProperty("application.process.binary", out var binary) ? binary.GetString() : null;
                app ??= props.TryGetProperty("application.name", out var name) ? name.GetString() : null;
                if (app != null)
                    found.Add((input.GetProperty("index").GetInt32(), app));
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or JsonException or InvalidOperationException or KeyNotFoundException)
        {
        }

        return found;
    }

    /// <summary>Starts listening, and keeps finding the app again when it restarts.</summary>
    public void Start()
    {
        if (!CanListen)
        {
            Status = "Listening to an app works on Linux only for now";
            return;
        }

        if (!HasModel)
        {
            Status = "Download the speech model first";
            return;
        }

        if (settings.Translator == "Local" && !ModelFile.Translation.On(folder))
            Status = "Download the translation model to translate on this PC";

        _ = Task.Run(async () =>
        {
            await WarmUp();
            await Listen();
        });
    }

    // The graphics card prepares Whisper on its first phrase, which takes a while; done here,
    // the first real line isn't late.
    async Task WarmUp()
    {
        Status = lostWhy == null ? "Loading the speech model…" : $"Restarting speech recognition ({lostWhy})…";
        try
        {
            await work.WaitAsync(stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        bool again = false;
        try
        {
            await Speech();
            if (lostWhy != null)
                Status = $"Speech recognition restarted after {lostWhy}";
        }
        catch (OperationCanceledException)
        {
        }
        catch (SpeechStopped e)
        {
            again = Lost(e);
        }
        finally
        {
            work.Release();
        }

        if (again)
            await Restart();
    }

    async Task Restart()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await WarmUp();
    }

    // The helper for the spoken language and the graphics card choice, started when needed.
    async Task<SpeechProcess> Speech()
    {
        bool gpu = settings.Gpu;
        if (speech != null && speech.Gpu == gpu && speech.Language == settings.Spoken)
            return speech;
        speech?.Dispose();
        speech = null;
        speech = await SpeechProcess.Start(modelPath, gpu, settings.Spoken, stop.Token);
        return speech;
    }

    // The helper went, most often because the game took the graphics card's memory: it starts
    // again there, as the processor is far too slow for Whisper while the game runs. False when
    // it keeps crashing.
    bool Lost(SpeechStopped e)
    {
        speech?.Dispose();
        speech = null;
        lostWhy = e.Message;
        if (++crashes >= 5)
        {
            Status = $"Speech recognition keeps stopping ({e.Message}). Close other programs using the graphics card, or lower the game's texture quality, then turn Live Subtitles off and on";
            return false;
        }

        Status = $"Restarting speech recognition ({e.Message})…";
        return true;
    }

    async Task Listen()
    {
        while (!stop.IsCancellationRequested)
        {
            if (settings.App == SubtitleSettings.AllSound)
            {
                // What the speakers or headset play: the default output's monitor.
                Status = "Listening to all sound";
                await Capture("--device=@DEFAULT_MONITOR@");
                await Delay(1000);
                continue;
            }

            var stream = Streams().FirstOrDefault(s => string.Equals(s.App, settings.App, StringComparison.OrdinalIgnoreCase));
            if (stream.App == null)
            {
                Status = $"Waiting for {settings.App} to play sound";
                await Delay(3000);
                continue;
            }

            Status = $"Listening to {stream.App}";
            await Capture($"--monitor-stream={stream.Index}");
            await Delay(1000);
        }
    }

    async Task Delay(int ms)
    {
        try
        {
            await Task.Delay(ms, stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    // parecord follows one stream, ending when the app stops it, or the default output's monitor.
    async Task Capture(string source)
    {
        var start = new ProcessStartInfo("parecord", $"{source} --raw --format=s16le --rate={SpeechCutter.Rate} --channels=1 --latency-msec=100")
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        try
        {
            capture = Process.Start(start);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Status = "parecord isn't installed (it comes with PipeWire's Pulse tools)";
            await Delay(10_000);
            return;
        }

        if (capture == null)
            return;
        var cutter = new SpeechCutter();
        var raw = capture.StandardOutput.BaseStream;
        var buffer = new byte[SpeechCutter.Rate / 5 * 2];
        var samples = new float[buffer.Length / 2];
        int carry = 0;
        try
        {
            int read;
            while ((read = await raw.ReadAsync(buffer.AsMemory(carry), stop.Token)) > 0)
            {
                int bytes = carry + read, count = bytes / 2;
                for (int i = 0; i < count; i++)
                    samples[i] = BitConverter.ToInt16(buffer, i * 2) / 32768f;
                carry = bytes % 2;
                if (carry == 1)
                    buffer[0] = buffer[bytes - 1];
                foreach (var phrase in cutter.Feed(samples.AsSpan(0, count)))
                    _ = Task.Run(() => Recognise(phrase));
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            try
            {
                if (!capture.HasExited)
                    capture.Kill();
            }
            catch (InvalidOperationException)
            {
            }

            capture.Dispose();
            capture = null;
        }
    }

    async Task Recognise(float[] phrase)
    {
        try
        {
            await work.WaitAsync(stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        bool again = false;
        try
        {
            // While it restarts after a crash, phrases go by unheard.
            if (speech == null)
                return;
            var heardNow = await (await Speech()).Recognise(phrase, stop.Token);
            crashes = 0;
            string language = heardNow.Language;
            var confidence = new List<float> { heardNow.Confidence };
            string text = Clean(string.Join(" ", heardNow.Parts));
            if (text.Length == 0 || MadeUp.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase)))
                return;
            bool translate = Translates(language);
            var heard = new SubtitleLine(text, language, null, DateTimeOffset.UtcNow, confidence.Average(), Interlocked.Increment(ref lineIds), translate);
            // What was said shows straight away; translating waits in its own line, so the next
            // phrase is recognised meanwhile.
            Heard?.Invoke(heard);
            if (translate)
                _ = Task.Run(() => Translated(heard));
        }
        catch (OperationCanceledException)
        {
        }
        catch (SpeechStopped e)
        {
            again = Lost(e);
        }
        finally
        {
            work.Release();
        }

        if (again)
            await Restart();
    }

    /// <summary>What was said, without the sounds Whisper describes ("*gunshot*", "[music]") or
    /// its speaker dashes; empty when nothing but those is left.</summary>
    public static string Clean(string text)
    {
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\*[^*]*\*|\[[^\]]*\]|\([^)]*\)|♪", " ");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"(^|\s)-\s*", "$1");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
        return text.Any(char.IsLetterOrDigit) ? text : "";
    }

    long lineIds;

    bool Translates(string language) => !SubtitleLanguages.Same(language, settings.Target) &&
        (settings.Translator is "Google" or CloudTranslators.Groq or CloudTranslators.Gemini && settings.KeyOf(settings.Translator).Length > 0 || settings.Translator == "Local" && ModelFile.Translation.On(folder));

    async Task Translated(SubtitleLine line)
    {
        try
        {
            await translating.WaitAsync(stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            string? translated;
            if (settings.Translator == "Google")
            {
                translated = await Translate(line.Original, settings.Target, settings.ApiKey);
                Status = translated == null ? "Google didn't translate the last line: check the API key, and that the Cloud Translation API is on for it" : $"Listening to {settings.App}";
            }
            else if (settings.Translator is CloudTranslators.Groq or CloudTranslators.Gemini)
            {
                string service = settings.Translator;
                var answer = await CloudTranslators.Translate(service, line.Original, SubtitleLanguages.NameOf(settings.Target), settings.KeyOf(service), service == CloudTranslators.Groq ? settings.GroqModel : settings.GeminiModel);
                translated = answer.Text;
                Status = translated == null ? $"The last line wasn't translated: {answer.Problem}" : $"Listening to {settings.App}";
            }
            else
            {
                local ??= new LocalTranslator(ModelFile.Translation.Path(folder));
                translated = await local.Translate(line.Original, SubtitleLanguages.NameOf(settings.Target), stop.Token);
            }

            Heard?.Invoke(line with { Translated = translated, At = DateTimeOffset.UtcNow, Pending = false });
        }
        catch (OperationCanceledException)
        {
        }
        // Runs on its own, so nothing else would see a failure: whatever goes wrong, the line
        // still shows untranslated and the status says why.
        catch (Exception e)
        {
            Status = "Translating failed: " + e.Message;
            Heard?.Invoke(line with { Pending = false });
        }
        finally
        {
            translating.Release();
        }
    }

    /// <summary>Google Cloud Translation (basic, v2): the text in the target language, or null
    /// when it can't be reached or the key is refused.</summary>
    public static async Task<string?> Translate(string text, string target, string key, HttpMessageHandler? handler = null)
    {
        using var client = handler == null ? null : new HttpClient(handler);
        var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["q"] = text, ["target"] = target, ["format"] = "text", ["key"] = key });
        try
        {
            using var response = await (client ?? Http).PostAsync("https://translation.googleapis.com/language/translate/v2", form);
            if (!response.IsSuccessStatusCode)
                return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("data").GetProperty("translations")[0].GetProperty("translatedText").GetString();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        try
        {
            if (capture is { HasExited: false })
                capture.Kill();
        }
        catch (InvalidOperationException)
        {
        }

        // A phrase being recognised finishes before the model is freed; freeing it under Whisper
        // would crash the toolkit.
        work.Wait(TimeSpan.FromSeconds(5));
        speech?.Dispose();

        if (translating.Wait(TimeSpan.FromSeconds(10)))
            local?.Dispose();

        Status = "Off";
    }
}
