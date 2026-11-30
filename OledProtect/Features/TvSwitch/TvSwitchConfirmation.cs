using OledProtect.Infrastructure.Runtime.Interfaces;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace OledProtect.Features.TvSwitch
{
    /// <summary>Shows <see cref="TvSwitchConfirmWindow"/> on the UI thread and waits for its answer.</summary>
    [ExcludeFromCodeCoverage]
    public sealed class TvSwitchConfirmation(IDispatcher dispatcher) : ITvSwitchConfirmation
    {
        public async Task<bool> ConfirmAsync(string? note, TimeSpan timeout)
        {
            var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await dispatcher.InvokeAsync(() =>
            {
                var window = new TvSwitchConfirmWindow(note, timeout);
                window.Closed += (_, _) => answer.TrySetResult(window.Confirmed);
                window.Show();
                window.Activate();
            });
            return await answer.Task;
        }
    }

    /// <summary>
    /// "Beeld goed?" in the middle of the TV (after switching it is the only screen), dark like the app, with a
    /// countdown. A click on the window, Enter or Space confirms; the keys are read with GetAsyncKeyState like the
    /// quick panel, so it works even when another window has the keyboard. Moving the mouse does nothing.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public sealed class TvSwitchConfirmWindow : Window
    {
        private const int VK_RETURN = 0x0D, VK_SPACE = 0x20;

        private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly DateTime _deadline;
        private readonly TextBlock _countdown;
        // A key already held when the window opens only counts after it was let go once.
        private bool _enterWasDown = IsDown(VK_RETURN), _spaceWasDown = IsDown(VK_SPACE);

        public bool Confirmed { get; private set; }

        public TvSwitchConfirmWindow(string? note, TimeSpan timeout)
        {
            _deadline = DateTime.UtcNow + timeout;

            Title = "OLED Protect";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Bahnschrift");
            Cursor = Cursors.Hand;

            var lines = new StackPanel { MinWidth = 380 };
            lines.Children.Add(Line("Beeld goed?", 30, "#ECEEF4", FontWeights.SemiBold));
            lines.Children.Add(Line("Klik of druk op Enter", 18, "#ECEEF4", FontWeights.Normal, top: 6));
            if (!string.IsNullOrWhiteSpace(note))
                lines.Children.Add(Line(note, 15, "#F3D48C", FontWeights.Normal, top: 14));
            _countdown = Line("", 14, "#8B91A1", FontWeights.Normal, top: 18);
            lines.Children.Add(_countdown);

            Content = new Border
            {
                Background = Brush("#0C0E12"),
                BorderBrush = Brush("#272B37"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(36, 28, 36, 26),
                Margin = new Thickness(16),
                Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 0, Opacity = 0.6 },
                Child = lines,
            };

            MouseLeftButtonUp += (_, _) => Answer(true);
            _poll.Tick += (_, _) => Tick();
            Loaded += (_, _) =>
            {
                Tick();
                _poll.Start();
            };
            Closed += (_, _) => _poll.Stop();
        }

        private void Tick()
        {
            var left = _deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                Answer(false);
                return;
            }
            _countdown.Text = $"Anders terug naar de monitoren over {Math.Ceiling(left.TotalSeconds):0} s";

            if (Pressed(VK_RETURN, ref _enterWasDown) | Pressed(VK_SPACE, ref _spaceWasDown))
                Answer(true);
        }

        private void Answer(bool confirmed)
        {
            if (!IsVisible) return;
            Confirmed = confirmed;
            _poll.Stop();
            Close();
        }

        /// <summary>True on the moment the key goes down (not while it is held).</summary>
        private static bool Pressed(int vk, ref bool wasDown)
        {
            bool down = IsDown(vk);
            bool pressed = down && !wasDown;
            wasDown = down;
            return pressed;
        }

        private static TextBlock Line(string text, double size, string color, FontWeight weight, double top = 0) => new()
        {
            Text = text,
            FontSize = size,
            FontWeight = weight,
            Foreground = Brush(color),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 560,
            Margin = new Thickness(0, top, 0, 0),
        };

        private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

        private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    }
}
