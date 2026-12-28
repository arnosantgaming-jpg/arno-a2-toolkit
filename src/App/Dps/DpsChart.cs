using System.Globalization;
using ArnoA2.Meter;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace ArnoA2.App.Dps;

/// <summary>
/// DPS over the fight: a line per player in their class colour, from the damage they did in
/// each second. "Overall" is the average so far (it ends at the fight's DPS); "Last 5 s" is the
/// rate over the five seconds before each point. Pointing at it reads out every line there.
/// </summary>
public sealed class DpsChart : Control
{
    public const int Window = 5;
    readonly IReadOnlyList<(FightPlayer Player, double[] Line)> lines;
    readonly int length;
    double? pointer;
    bool recent;

    public DpsChart(IEnumerable<FightPlayer> players)
    {
        var withTimes = players.Where(p => p.Timeline is { Count: > 0 }).OrderByDescending(p => p.Damage).ToList();
        length = withTimes.Count == 0 ? 0 : withTimes.Max(p => p.Timeline!.Count);
        lines = withTimes.Select(p => (p, new double[length])).ToList();
        Compute();
        Height = 190;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    /// <summary>Whether any player has a timeline: fights saved before it was kept have none.</summary>
    public bool HasData => length > 1;

    /// <summary>The rate over the last five seconds rather than the average so far.</summary>
    public bool Recent
    {
        get => recent;
        set
        {
            recent = value;
            Compute();
            InvalidateVisual();
        }
    }

    /// <summary>Each second's DPS for a timeline: the average so far, or over the last
    /// <see cref="Window"/> seconds.</summary>
    public static double[] Rates(IReadOnlyList<long> timeline, int length, bool recent)
    {
        var rates = new double[length];
        double sum = 0;
        for (int i = 0; i < length; i++)
        {
            sum += i < timeline.Count ? timeline[i] : 0;
            if (recent && i >= Window)
                sum -= i - Window < timeline.Count ? timeline[i - Window] : 0;
            rates[i] = sum / (recent ? Math.Min(i + 1, Window) : i + 1);
        }

        return rates;
    }

    void Compute()
    {
        foreach (var (player, line) in lines)
            Rates(player.Timeline!, length, recent).CopyTo(line, 0);
    }

    const double Left = 46, Bottom = 20, Top = 8, Right = 8;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        pointer = e.GetPosition(this).X;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        pointer = null;
        InvalidateVisual();
    }

    static readonly Typeface Face = new(FontFamily.Default);

    static FormattedText Label(string text, double size, IBrush brush) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, brush);

    /// <summary>A round step for the axis: 1, 2 or 5 times a power of ten.</summary>
    public static double Step(double top, int marks = 4)
    {
        if (top <= 0)
            return 1;
        double raw = top / marks, power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        return (raw / power) switch { <= 1 => 1, <= 2 => 2, <= 5 => 5, _ => 10 } * power;
    }

    /// <summary>Seconds between time marks: about five marks, on 10 s, 15 s, 30 s or whole minutes.</summary>
    public static int TimeStep(int seconds) => new[] { 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800 }.FirstOrDefault(s => seconds / s <= 5, 3600);

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        double width = size.Width - Left - Right, height = size.Height - Top - Bottom;
        if (width < 20 || height < 20 || !HasData)
            return;
        double most = lines.Max(l => l.Line.Skip(Math.Min(2, length - 1)).DefaultIfEmpty(0).Max());
        double step = Step(most), top = Math.Max(step, Math.Ceiling(most / step) * step);
        var grid = new Pen(Navy.Line, 1);
        for (double v = 0; v <= top + step / 2; v += step)
        {
            double y = Top + height - v / top * height;
            context.DrawLine(grid, new Point(Left, y), new Point(Left + width, y));
            var text = Label(MeterWindow.Short(v), 10, Navy.Muted);
            context.DrawText(text, new Point(Left - 6 - text.Width, y - text.Height / 2));
        }

        double X(int second) => Left + (length <= 1 ? 0 : second / (double)(length - 1) * width);
        double timeStep = TimeStep(length);
        for (double t = 0; t < length; t += timeStep)
        {
            var text = Label(MeterWindow.Clock(t)[3..], 10, Navy.Muted);
            double x = X((int)t);
            context.DrawText(text, new Point(Math.Min(x - text.Width / 2, Left + width - text.Width), Top + height + 4));
        }

        // Others first, so your line is drawn on top.
        foreach (var (player, line) in lines.OrderBy(l => l.Player.You))
        {
            var pen = new Pen(new SolidColorBrush(Ui.ClassColor(player.Class)), player.You ? 2.4 : 1.4) { LineJoin = PenLineJoin.Round };
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                for (int i = 0; i < length; i++)
                {
                    var point = new Point(X(i), Top + height - Math.Min(line[i], top) / top * height);
                    if (i == 0)
                        g.BeginFigure(point, false);
                    else
                        g.LineTo(point);
                }

                g.EndFigure(false);
            }

            context.DrawGeometry(null, pen, geometry);
        }

        if (pointer is not { } at || at < Left || at > Left + width)
            return;
        int second = (int)Math.Round((at - Left) / width * (length - 1));
        double px = X(second);
        context.DrawLine(new Pen(Navy.LineStrong, 1), new Point(px, Top), new Point(px, Top + height));
        var readout = lines.OrderByDescending(l => l.Line[second]).Select(l => (Name: l.Player.Name ?? (l.Player.You ? "You" : "Player " + l.Player.Actor), Value: l.Line[second], l.Player.Class)).ToList();
        var heading = Label(MeterWindow.Clock(second)[3..], 10.5, Navy.Text2);
        var rows = readout.Select(r => (Name: Label(r.Name, 11, Navy.Text), Value: Label(MeterWindow.Short(r.Value), 11, new SolidColorBrush(Ui.ClassColor(r.Class))))).ToList();
        double boxWidth = Math.Max(heading.Width, rows.Max(r => r.Name.Width + 14 + r.Value.Width)) + 16, boxHeight = 8 + heading.Height + rows.Count * 15 + 6;
        double bx = px + 10 + boxWidth > Left + width ? px - 10 - boxWidth : px + 10, by = Top + 4;
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#F0101920")), new Pen(Navy.LineStrong, 1), new Rect(bx, by, boxWidth, Math.Min(boxHeight, height)), 6, 6);
        context.DrawText(heading, new Point(bx + 8, by + 6));
        double ry = by + 8 + heading.Height;
        foreach (var (name, value) in rows)
        {
            if (ry + 15 > by + height)
                break;
            context.DrawText(name, new Point(bx + 8, ry));
            context.DrawText(value, new Point(bx + boxWidth - 8 - value.Width, ry));
            ry += 15;
        }
    }
}
