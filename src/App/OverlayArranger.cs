using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace ArnoA2.App;

/// <summary>
/// Arrange overlays: every open overlay outlined and named, kept on screen while you arrange
/// them, and lined up with the screen's edges and with each other a moment after you let go.
/// A small bar at the top of the screen ends it. Overlays are still moved as always, by
/// dragging them; this only shows which is which and tidies where they land.
/// </summary>
public sealed class OverlayArranger
{
    /// <summary>How close, in pixels, an edge has to come to line up with another.</summary>
    public const int Reach = 14;

    readonly Func<IEnumerable<Window>> overlays;
    readonly Dictionary<Window, (Control Frame, EventHandler<PixelPointEventArgs> Moved)> arranged = new();
    readonly DispatcherTimer settle = new() { Interval = TimeSpan.FromMilliseconds(350) };
    Window? last, bar;

    public OverlayArranger(Func<IEnumerable<Window>> overlays)
    {
        this.overlays = overlays;
        settle.Tick += (_, _) =>
        {
            settle.Stop();
            if (last != null)
                Tidy(last);
        };
    }

    public bool On { get; private set; }

    /// <summary>Raised when arranging starts or ends.</summary>
    public event Action? Changed;

    public void Start()
    {
        if (On)
            return;
        On = true;
        foreach (var window in overlays().Where(w => w.IsVisible))
            Frame(window);
        bar = Bar();
        bar.Show();
        Changed?.Invoke();
    }

    /// <summary>Picks up an overlay opened while arranging, and lets go of one closed.</summary>
    public void Refresh()
    {
        if (!On)
            return;
        foreach (var gone in arranged.Keys.Where(w => !w.IsVisible).ToList())
            Unframe(gone);
        foreach (var window in overlays().Where(w => w.IsVisible && !arranged.ContainsKey(w)))
            Frame(window);
    }

    public void Stop()
    {
        if (!On)
            return;
        On = false;
        settle.Stop();
        foreach (var window in arranged.Keys.ToList())
            Unframe(window);
        bar?.Close();
        bar = null;
        Changed?.Invoke();
    }

    void Unframe(Window window)
    {
        if (!arranged.Remove(window, out var held))
            return;
        window.PositionChanged -= held.Moved;
        if (held.Frame.Parent is Panel holder)
            holder.Children.Remove(held.Frame);
        if (last == window)
            last = null;
    }

    /// <summary>The overlays being arranged, for tests.</summary>
    public int Count => arranged.Count;

    void Frame(Window window)
    {
        if (window.Content is not Visual content || AdornerLayer.GetAdornerLayer(content) is not { } layer)
            return;
        string name = window.Title is { } title && title.LastIndexOf('·') is int dot and >= 0 ? title[(dot + 1)..].Trim() : "";
        if (name.Length == 0)
            name = "overlay";
        var frame = new Panel
        {
            IsHitTestVisible = false,
            Children =
            {
                new Rectangle { Stroke = Navy.Accent, StrokeThickness = 2, StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 3 }, Fill = new SolidColorBrush(Navy.AccentColor, 0.10) },
                new Border
                {
                    Background = Navy.Accent, CornerRadius = new CornerRadius(0, 0, 6, 0), Padding = new Thickness(7, 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = char.ToUpperInvariant(name[0]) + name[1..], FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Navy.Background }
                }
            }
        };
        AdornerLayer.SetAdornedElement(frame, content);
        layer.Children.Add(frame);
        EventHandler<PixelPointEventArgs> moved = (_, _) =>
        {
            last = window;
            settle.Stop();
            settle.Start();
        };
        window.PositionChanged += moved;
        arranged[window] = (frame, moved);
    }

    // Lines up the overlay that was moved with the screen's edges and the other overlays.
    void Tidy(Window window)
    {
        if (!arranged.ContainsKey(window) || window.Screens.ScreenFromWindow(window) is not { } screen)
            return;
        var others = arranged.Keys.Where(w => w != window && w.IsVisible).Select(Rect).ToArray();
        var place = Snap(Rect(window), others, screen.WorkingArea, Reach);
        if (place != window.Position)
            window.Position = place;
    }

    static PixelRect Rect(Window window) => new(window.Position, PixelSize.FromSize(window.Bounds.Size, window.RenderScaling));

    /// <summary>Where a rectangle lands once lined up: each of its edges moves to the nearest
    /// screen or neighbour edge within reach, across and down apart. It stays put otherwise.</summary>
    public static PixelPoint Snap(PixelRect moving, IReadOnlyList<PixelRect> others, PixelRect screen, int reach)
    {
        static int Nearest(int start, int end, IEnumerable<int> lines, int reach)
        {
            int best = 0, distance = reach + 1;
            foreach (int line in lines)
                foreach (int edge in new[] { start, end })
                    if (Math.Abs(line - edge) < distance)
                        (best, distance) = (line - edge, Math.Abs(line - edge));
            return distance <= reach ? best : 0;
        }

        var across = others.SelectMany(o => new[] { o.X, o.Right }).Append(screen.X).Append(screen.Right);
        var down = others.SelectMany(o => new[] { o.Y, o.Bottom }).Append(screen.Y).Append(screen.Bottom);
        int x = moving.X + Nearest(moving.X, moving.Right, across, reach);
        int y = moving.Y + Nearest(moving.Y, moving.Bottom, down, reach);
        // Never left partly off the screen.
        x = Math.Clamp(x, screen.X, Math.Max(screen.X, screen.Right - moving.Width));
        y = Math.Clamp(y, screen.Y, Math.Max(screen.Y, screen.Bottom - moving.Height));
        return new PixelPoint(x, y);
    }

    // The bar that says what's going on and ends it.
    Window Bar()
    {
        var done = new Border
        {
            Padding = new Thickness(16, 6), CornerRadius = new CornerRadius(6), Background = Navy.Accent, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "Done", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Navy.Background }
        };
        done.PointerReleased += (_, _) => Stop();
        var window = new Window
        {
            Title = KdeWindowRules.AlertTitle, WindowDecorations = WindowDecorations.None, Topmost = true, ShowInTaskbar = false, CanResize = false,
            SizeToContent = SizeToContent.WidthAndHeight, Background = Brushes.Transparent, TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent }, Icon = ToolTheme.AppIcon,
            Content = new Border
            {
                Background = Navy.Surface2, BorderBrush = Navy.Accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 10, 10, 10),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 18,
                    Children =
                    {
                        new StackPanel
                        {
                            VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                new TextBlock { Text = "Arranging overlays", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Navy.Text },
                                new TextBlock { Text = "Drag each one into place. It lines up with the screen's edges and the others when you let go.", FontSize = 11.5, Foreground = Navy.Text2 }
                            }
                        },
                        done
                    }
                }
            }
        };
        window.Opened += (_, _) =>
        {
            if (window.Screens.Primary is { } main)
                window.Position = new PixelPoint(main.WorkingArea.X + (main.WorkingArea.Width - (int)(window.Bounds.Width * main.Scaling)) / 2, main.WorkingArea.Y + 40);
        };
        return window;
    }
}
