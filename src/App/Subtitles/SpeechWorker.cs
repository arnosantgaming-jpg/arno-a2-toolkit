using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace ArnoA2.App;

/// <summary>What Whisper heard in a phrase.</summary>
public sealed record SpeechResult(string[] Parts, string Language, float Confidence);

/// <summary>The speech helper stopped: it crashed, or stopped answering.</summary>
public sealed class SpeechStopped(string why) : Exception(why);

/// <summary>
/// Whisper runs in a helper process, the toolkit started again with <see cref="Flag"/>. When the
/// graphics card runs out of memory (a game can take nearly all of it), whisper.cpp aborts the
/// whole process; that way only the helper goes, and the toolkit starts another.
/// The toolkit sends each phrase as a sample count and 32-bit samples; the helper answers each
/// with a line of JSON, and says it's ready once Whisper has warmed up.
/// </summary>
public sealed class SpeechProcess : IDisposable
{
    public const string Flag = "--speech-helper";

    /// <summary>The program to start as the helper: this one, unless a test says otherwise.</summary>
    public static Func<ProcessStartInfo> Command { get; set; } = () => new ProcessStartInfo(Environment.ProcessPath!);

    readonly Process process;
    readonly Stream input;
    readonly StreamReader output;
    readonly Queue<string> said = new();

    public bool Gpu { get; }
    public string Language { get; }

    SpeechProcess(Process process, bool gpu, string language)
    {
        this.process = process;
        Gpu = gpu;
        Language = language;
        input = process.StandardInput.BaseStream;
        output = process.StandardOutput;
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null)
                return;
            lock (said)
            {
                said.Enqueue(e.Data);
                if (said.Count > 30)
                    said.Dequeue();
            }
        };
        process.BeginErrorReadLine();
    }

    /// <summary>Starts the helper and waits until Whisper is loaded and warmed up.</summary>
    public static async Task<SpeechProcess> Start(string model, bool gpu, string language, CancellationToken cancel)
    {
        var info = Command();
        info.ArgumentList.Add(Flag);
        info.ArgumentList.Add(model);
        info.ArgumentList.Add(gpu ? "gpu" : "cpu");
        info.ArgumentList.Add(language);
        info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;
        info.UseShellExecute = false;
        var process = Process.Start(info) ?? throw new SpeechStopped("the speech helper didn't start");
        var helper = new SpeechProcess(process, gpu, language);
        try
        {
            // The graphics card's first run takes a while.
            using var json = await helper.Answer(TimeSpan.FromMinutes(2), cancel);
            if (json.RootElement.TryGetProperty("error", out var error))
                throw new SpeechStopped(error.GetString() ?? "the speech model didn't load");
            return helper;
        }
        catch
        {
            helper.Dispose();
            throw;
        }
    }

    public async Task<SpeechResult> Recognise(float[] samples, CancellationToken cancel)
    {
        try
        {
            await input.WriteAsync(BitConverter.GetBytes(samples.Length), cancel);
            await input.WriteAsync(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray(), cancel);
            await input.FlushAsync(cancel);
        }
        catch (IOException)
        {
            throw new SpeechStopped(Why());
        }

        // The processor can take most of a minute for a phrase while the game runs.
        using var json = await Answer(TimeSpan.FromSeconds(Gpu ? 30 : 180), cancel);
        var root = json.RootElement;
        if (root.TryGetProperty("error", out var error))
            throw new SpeechStopped(error.GetString() ?? "speech recognition failed");
        return new SpeechResult(root.GetProperty("parts").EnumerateArray().Select(p => p.GetString() ?? "").ToArray(),
            root.GetProperty("language").GetString() ?? Language, root.GetProperty("confidence").GetSingle());
    }

    async Task<JsonDocument> Answer(TimeSpan wait, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(wait);
        string? line;
        try
        {
            line = await output.ReadLineAsync(limit.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new SpeechStopped("speech recognition stopped answering");
        }

        if (line == null)
            throw new SpeechStopped(Why());

        try
        {
            return JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            throw new SpeechStopped("the speech helper said something unexpected");
        }
    }

    /// <summary>Why the helper went, from what it printed last.</summary>
    string Why()
    {
        // Its last words may still be on their way: once it has exited, waiting again
        // without a limit also waits for the rest of what it printed.
        try
        {
            if (process.WaitForExit(2000))
                process.WaitForExit();
        }
        catch (InvalidOperationException)
        {
        }

        string[] last;
        lock (said)
            last = said.ToArray();
        bool memory = last.Any(l => l.Contains("ErrorOutOfDeviceMemory", StringComparison.OrdinalIgnoreCase) || l.Contains("out of memory", StringComparison.OrdinalIgnoreCase)
            || l.Contains("failed to allocate", StringComparison.OrdinalIgnoreCase));
        return memory ? "the graphics card ran out of memory" : "speech recognition crashed";
    }

    public void Dispose()
    {
        try
        {
            input.Close();
            if (!process.WaitForExit(1500))
                process.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
        }

        process.Dispose();
    }

    /// <summary>The helper itself: loads Whisper, then answers phrases until the toolkit closes
    /// its input.</summary>
    public static int Run(string[] args)
    {
        var answers = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        void Say(object what) => answers.WriteLine(JsonSerializer.Serialize(what));
        if (args.Length < 4)
        {
            Say(new { error = "the speech helper was started without its model" });
            return 2;
        }

        string model = args[1], language = args[3];
        bool gpu = args[2] == "gpu";
        try
        {
            // Flash attention needs less of the graphics card's memory while it works.
            RuntimeOptions.RuntimeLibraryOrder = gpu ? new() { RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu } : new() { RuntimeLibrary.Cpu };
            using var factory = WhisperFactory.FromPath(model, new WhisperFactoryOptions { UseGpu = gpu, UseFlashAttention = gpu });
            using var whisper = factory.CreateBuilder().WithLanguage(language).WithNoContext().WithSingleSegment().WithProbabilities().Build();
            Hear(whisper, new float[SpeechCutter.Rate]);
            Say(new { ready = true });

            using var phrases = Console.OpenStandardInput();
            var count = new byte[4];
            while (true)
            {
                try
                {
                    phrases.ReadExactly(count);
                }
                catch (EndOfStreamException)
                {
                    return 0;
                }

                int length = BitConverter.ToInt32(count);
                if (length is < 0 or > SpeechCutter.Rate * 60)
                {
                    Say(new { error = "a phrase arrived broken" });
                    return 3;
                }

                var bytes = new byte[length * sizeof(float)];
                phrases.ReadExactly(bytes);
                var (parts, heardIn, confidence) = Hear(whisper, MemoryMarshal.Cast<byte, float>(bytes).ToArray());
                Say(new { parts, language = heardIn ?? language, confidence });
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Say(new { error = e.Message });
            return 1;
        }
    }

    static (string[] Parts, string? Language, float Confidence) Hear(WhisperProcessor whisper, float[] samples)
    {
        var parts = new List<string>();
        var confidence = new List<float>();
        string? language = null;
        foreach (var segment in whisper.ProcessAsync(samples).ToBlockingEnumerable())
        {
            if (segment.NoSpeechProbability > 0.6f || string.IsNullOrWhiteSpace(segment.Text))
                continue;
            parts.Add(segment.Text.Trim());
            confidence.Add(segment.Probability);
            language = segment.Language;
        }

        return (parts.ToArray(), language, confidence.Count == 0 ? 0 : confidence.Average());
    }
}
