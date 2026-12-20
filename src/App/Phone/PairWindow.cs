using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace ArnoA2.App;

/// <summary>Asks whether a phone that found the toolkit on the network may connect. It shows above
/// the game like an alert; nobody answering in time counts as Deny.</summary>
public sealed class PairWindow : Window
{
    bool answered;

    public PairWindow(string device, TimeSpan wait, Action<bool, bool> answer)
    {
        Title = KdeWindowRules.AlertTitle;
        Icon = ToolTheme.AppIcon;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        Topmost = true;
        ShowInTaskbar = false;
        WindowDecorations = WindowDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;

        var remember = new CheckBox { IsChecked = true, Content = new TextBlock { Text = "Remember this phone", FontSize = 13, Foreground = Navy.Text } };

        void Answer(bool allowed)
        {
            if (answered)
                return;
            answered = true;
            answer(allowed, remember.IsChecked == true);
            Close();
        }

        Button Choice(string label, bool allowed, bool primary)
        {
            var button = new Button
            {
                Content = label, MinWidth = 96, Padding = new Thickness(16, 7), CornerRadius = new CornerRadius(7), HorizontalContentAlignment = HorizontalAlignment.Center,
                Background = primary ? Navy.Accent : Navy.Surface2, Foreground = primary ? Navy.Background : Navy.Text, BorderBrush = primary ? Navy.Accent : Navy.LineStrong, BorderThickness = new Thickness(1),
                FontWeight = FontWeight.SemiBold
            };
            button.Click += (_, _) => Answer(allowed);
            return button;
        }

        Content = new Border
        {
            Padding = new Thickness(20, 16),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1.5),
            BorderBrush = Navy.Accent,
            Background = Brush.Parse("#F0080D16"),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = "Connect a phone?", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White },
                    new TextBlock { Text = $"{device} found the toolkit on your network and wants to connect.", FontSize = 13, Foreground = Navy.Text2, MaxWidth = 360, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = "Allow only a phone of yours. It can then see the map and switch the toolkit's overlays. A remembered phone connects without asking again.", FontSize = 12, Foreground = Navy.Muted, MaxWidth = 360, TextWrapping = TextWrapping.Wrap },
                    new DockPanel
                    {
                        Margin = new Thickness(0, 8, 0, 0),
                        Children =
                        {
                            new StackPanel { [DockPanel.DockProperty] = Dock.Right, Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(16, 0, 0, 0), Children = { Choice("Deny", false, false), Choice("Allow", true, true) } },
                            remember
                        }
                    }
                }
            }
        };
        Closed += (_, _) => Answer(false);
        Opened += (_, _) =>
        {
            if (Screens.Primary is { } main)
                Position = new PixelPoint(main.WorkingArea.X + (main.WorkingArea.Width - (int)(Bounds.Width * main.Scaling)) / 2, main.WorkingArea.Y + 120);
            DispatcherTimer.RunOnce(() => Answer(false), wait);
        };
    }
}
