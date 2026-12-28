using ArnoA2.App.Map;

namespace ArnoA2.App;

/// <summary>
/// Whether the game is open: its window is on the desktop, or, where windows can't be seen, its
/// connection is being captured. A few seconds without it count as closed, so a moment of the
/// window changing doesn't hide the overlays.
/// </summary>
public sealed class GameWatch : IDisposable
{
    static readonly TimeSpan Grace = TimeSpan.FromSeconds(4);
    readonly IGameCapture? capture;
    DateTimeOffset lastSeen = DateTimeOffset.MinValue;

    public GameWatch(bool lookForWindow = true)
    {
        if (!lookForWindow)
            return;
        try
        {
            capture = GameCapture.Open();
            if (!capture.Available)
            {
                capture.Dispose();
                capture = null;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            capture = null;
        }
    }

    /// <summary>Last answer from <see cref="Check"/>.</summary>
    public bool Open { get; private set; }

    /// <summary>Looks again; <paramref name="capturing"/> is whether the game's connection is seen.</summary>
    public bool Check(bool capturing, DateTimeOffset now)
    {
        bool seen = capture != null ? capture.Find() : capturing;
        if (seen)
            lastSeen = now;
        Open = seen || now - lastSeen < Grace;
        return Open;
    }

    public void Dispose() => capture?.Dispose();
}
