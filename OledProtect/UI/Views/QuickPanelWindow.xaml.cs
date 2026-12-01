using OledProtect.Features.BrightnessSchedule.Services;
using OledProtect.Features.EyeComfort;
using OledProtect.Features.TvSwitch;
using OledProtect.Features.WorkMode.Services;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace OledProtect.UI.Views
{
    /// <summary>
    /// Quick panel in the style of Windows' Win+P: a small panel at the bottom right of the screen you are on.
    /// The hotkey opens it with the top row (Werkmodus) highlighted; every further tap moves the highlight. Letting
    /// go of the modifier applies the highlighted choice (nothing happens if you did not move on); an on/off row
    /// (Werkmodus, Oogrust) flips. Afterwards the
    /// panel stays a few seconds so you can also just click; while the mouse is on it, it stays open. Esc closes.
    ///
    /// The panel never takes keyboard focus (the app you are in keeps it); keys are read with
    /// GetAsyncKeyState, so it works regardless of which window is in front.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public partial class QuickPanelWindow : Window
    {
        private static readonly TimeSpan Linger = TimeSpan.FromSeconds(3.5);
        private static readonly TimeSpan CloseAfterChoice = TimeSpan.FromSeconds(0.9);

        // IsToggle: an on/off row (Werkmodus, Oogrust): choosing it flips it, also while it is on, and the panel
        // stays a moment to show the new state. SeparatorAbove: a thin line stands above the row.
        private sealed record Option(string Icon, string Title, bool IsActive, Action Run, string? Detail = null, bool IsBrightness = false,
                                     bool IsToggle = false, bool SeparatorAbove = false);

        private const int VK_ESCAPE = 0x1B;
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        private readonly IWorkModeService _workMode;
        private readonly Action _openApp;
        private readonly Action _previewScreensaver;
        private readonly Action _previewFlights;
        private readonly ManualBrightnessService? _brightness;
        private readonly TvSwitcher? _tv;
        private readonly IEyeComfortService? _eyeComfort;
        private TextBlock? _brightnessValue;
        private Border? _brightnessFill;
        private MouseHook? _mouseHook;
        private int _wheelRest;
        private readonly Rect _monitorBounds;
        private readonly int _holdKey;
        private readonly DispatcherTimer _poll;
        private List<Option> _options = new();
        private readonly List<Border> _rows = new();
        private QuickPanelCursor _cursor = new(1);
        private bool _holding = true;
        private DateTime _closeAt = DateTime.MaxValue;
        private bool _closing;

        /// <param name="holdKey">Virtual key of the modifier held with the hotkey (e.g. VK_MENU for Alt).</param>
        /// <param name="hint">Short usage hint shown at the bottom.</param>
        public QuickPanelWindow(IWorkModeService workMode, Action openApp, Action previewScreensaver, Action previewFlights, Rect monitorBounds,
                                int holdKey, string hint, ManualBrightnessService? brightness = null, TvSwitcher? tv = null,
                                IEyeComfortService? eyeComfort = null)
        {
            InitializeComponent();
            _brightness = brightness;
            _tv = tv;
            _eyeComfort = eyeComfort;
            _workMode = workMode;
            _openApp = openApp;
            _previewScreensaver = previewScreensaver;
            _previewFlights = previewFlights;
            _monitorBounds = monitorBounds;
            _holdKey = holdKey;
            HintText.Text = hint;

            BuildRows();
            // Always start on the top row, Werkmodus (rule 20).
            _cursor = new QuickPanelCursor(_options.Count);
            Highlight();

            // Werkmodus can also end by its timer or be switched from the tray menu while the panel is open.
            _workMode.Changed += WorkModeChanged;
            Closed += (_, _) => _workMode.Changed -= WorkModeChanged;

            // Oogrust can also change by its schedule or from the settings window while the panel is open.
            if (_eyeComfort != null)
            {
                _eyeComfort.Changed += EyeComfortChanged;
                _eyeComfort.Settings.Changed += EyeComfortSettingsChanged;
                Closed += (_, _) =>
                {
                    _eyeComfort.Changed -= EyeComfortChanged;
                    _eyeComfort.Settings.Changed -= EyeComfortSettingsChanged;
                };
            }

            SourceInitialized += (_, _) =>
            {
                MakeNonActivating();
                // The scroll wheel changes the brightness while that row is selected (wherever the mouse is).
                if (_brightness != null) _mouseHook = new MouseHook(OnWheel);
            };
            Closed += (_, _) => _mouseHook?.Dispose();
            Loaded += (_, _) => PlaceBottomRight();

            _poll = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(25) };
            _poll.Tick += (_, _) => Poll();
            _poll.Start();
        }

        private void BuildRows()
        {
            var tv = _tv;
            bool hasTv = tv != null && (tv.TvAvailable || tv.OnTv);
            var layout = QuickPanelRules.Layout(_eyeComfort != null, hasTv, _brightness != null);

            _options = new List<Option>();
            bool separatorAbove = false;
            foreach (var kind in layout)
            {
                if (kind == QuickPanelRow.Separator) { separatorAbove = true; continue; }
                _options.Add(MakeOption(kind, tv) with { IsToggle = QuickPanelRules.IsToggle(kind), SeparatorAbove = separatorAbove });
                separatorAbove = false;
            }

            var accent = (Brush)FindResource("AccentColorBrush");
            var text = (Brush)FindResource("PrimaryForegroundColor");
            var muted = (Brush)FindResource("SecondaryForegroundColor");

            Rows.Children.Clear();
            _rows.Clear();
            for (int i = 0; i < _options.Count; i++)
            {
                var option = _options[i];
                if (option.SeparatorAbove)
                    Rows.Children.Add(new Border { Height = 1, Margin = new Thickness(10, 4, 10, 4), Background = (Brush)FindResource("SeparatorColorBrush") });

                var row = new Border { Style = (Style)FindResource("Row") };
                var line = new DockPanel { LastChildFill = true };

                var icon = new TextBlock
                {
                    Text = option.Icon,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 15,
                    Width = 28,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = option.IsActive ? accent : muted,
                };
                DockPanel.SetDock(icon, Dock.Left);
                line.Children.Add(icon);

                if (option.IsBrightness)
                    line.Children.Add(BrightnessMeter(muted, accent));
                else if (option.Detail != null || option.IsActive)
                {
                    var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    if (option.Detail != null)
                        right.Children.Add(new TextBlock { Text = option.Detail, FontSize = 11.5, Margin = new Thickness(0, 0, 8, 0), Foreground = muted, VerticalAlignment = VerticalAlignment.Center });
                    if (option.IsActive)
                        right.Children.Add(new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = accent, VerticalAlignment = VerticalAlignment.Center });
                    DockPanel.SetDock(right, Dock.Right);
                    line.Children.Add(right);
                }

                line.Children.Add(new TextBlock
                {
                    Text = option.Title,
                    FontSize = 13.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = option.IsActive ? accent : text,
                });

                row.Child = line;
                int index = i;
                row.MouseEnter += (_, _) => { _cursor.MoveTo(index); Highlight(); };
                row.MouseLeftButtonUp += (_, _) => Choose(index);
                Rows.Children.Add(row);
                _rows.Add(row);
            }
        }

        /// <summary>One row of the layout with its icon, title, state and what choosing it does.</summary>
        private Option MakeOption(QuickPanelRow kind, TvSwitcher? tv)
        {
            switch (kind)
            {
                case QuickPanelRow.WorkMode:
                    // One on/off row (rule 17): on = all screens stay on, off = protection works.
                    bool on = _workMode.IsEnabled;
                    return new("", "Werkmodus", on, _workMode.Toggle,
                               Detail: QuickPanelRules.WorkModeDetail(on, _workMode.EnabledUntil));
                case QuickPanelRow.EyeComfort:
                    // Oogrust: one row that turns it on and off, highlighted while on (rule 1).
                    return new("", "Oogrust", _eyeComfort!.IsEnabled, _eyeComfort.Toggle);
                case QuickPanelRow.Starfield:
                    return new("", "Sterrenzicht", false, _previewScreensaver);
                case QuickPanelRow.Flights:
                    return new("", "Vliegtuigradar", false, _previewFlights);
                case QuickPanelRow.Tv:
                    // One switch: to the TV while it is plugged in, back to the monitors while on it. One TV icon
                    // for both, so it never looks like the work mode row.
                    return tv!.OnTv
                        ? new("", "Monitoren", false, () => _ = tv.SwitchToMonitorsAsync())
                        : new("", "TV", false, () => _ = tv.SwitchToTvAsync());
                case QuickPanelRow.Brightness:
                    return new("", "Helderheid", false, () => { }, IsBrightness: true);
                default:
                    return new("", "Instellingen", false, _openApp);
            }
        }

        /// <summary>The brightness row's right side: a thin bar and the percentage.</summary>
        private FrameworkElement BrightnessMeter(Brush muted, Brush accent)
        {
            _brightnessValue = new TextBlock { FontSize = 11.5, Width = 34, TextAlignment = TextAlignment.Right, Foreground = muted, VerticalAlignment = VerticalAlignment.Center };
            _brightnessFill = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = accent, HorizontalAlignment = HorizontalAlignment.Left };
            var track = new Border
            {
                Width = 64,
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Background = (Brush)FindResource("SeparatorColorBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Child = _brightnessFill,
            };
            var meter = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { track, _brightnessValue } };
            DockPanel.SetDock(meter, Dock.Right);
            ShowBrightness();
            return meter;
        }

        private void ShowBrightness()
        {
            int value = _brightness?.Current ?? 100;
            if (_brightnessValue != null) _brightnessValue.Text = $"{value}%";
            if (_brightnessFill != null) _brightnessFill.Width = 64 * Math.Clamp(value, 0, 100) / 100.0;
        }

        /// <summary>A wheel turn anywhere: on the brightness row it changes the brightness (and goes no further).</summary>
        private bool OnWheel(int delta)
        {
            if (_closing || _brightness == null || !_options[_cursor.Index].IsBrightness) return false;
            _wheelRest += delta;
            int notches = _wheelRest / 120;
            if (notches == 0) return true;
            _wheelRest -= notches * 120;
            _brightness.Turn(notches);
            ShowBrightness();
            if (!_holding) _closeAt = DateTime.UtcNow + Linger;
            return true;
        }

        /// <summary>The hotkey was tapped again: move the highlight on (and hold-to-choose starts again).</summary>
        public void Next()
        {
            if (_closing) return;
            if (!_holding) { _holding = true; _cursor.StartHolding(); }
            _cursor.Next();
            Highlight();
        }

        private void Highlight()
        {
            for (int i = 0; i < _rows.Count; i++) _rows[i].Tag = i == _cursor.Index ? "sel" : null;
        }

        private void Poll()
        {
            if (_closing) return;
            if (IsDown(VK_ESCAPE)) { CloseNow(); return; }

            if (_holding)
            {
                if (IsDown(_holdKey)) return;
                _holding = false;
                // Let go: do what is highlighted, unless nothing was moved (then just wait for a click).
                var current = _options[_cursor.Index];
                if (QuickPanelRules.ChooseOnRelease(_cursor.Moved, current.IsActive, current.IsToggle)) Choose(_cursor.Index);
                else _closeAt = DateTime.UtcNow + Linger;
                return;
            }

            if (IsMouseOver) _closeAt = DateTime.UtcNow + Linger;
            else if (DateTime.UtcNow >= _closeAt) CloseNow();
        }

        private void Choose(int index)
        {
            if (_closing) return;
            var option = _options[index];

            if (option.IsBrightness)
            {
                // Nothing to do on choosing: the panel stays a moment so you can scroll.
                _holding = false;
                _closeAt = DateTime.UtcNow + Linger;
                return;
            }

            if (QuickPanelRules.ChoosingJustCloses(option.IsActive, option.IsToggle)) { CloseNow(); return; }

            if (!QuickPanelRules.StaysOpenToShowNewState(option.IsToggle))
            {
                CloseNow();
                option.Run();
                return;
            }

            // On/off row: flip it, show the new state for a moment, then close (rule 21).
            option.Run();
            BuildRows();
            _cursor.Resize(_options.Count);
            _cursor.MoveTo(index);
            Highlight();
            _holding = false;
            _closeAt = DateTime.UtcNow + CloseAfterChoice;
        }

        /// <summary>Oogrust went on or off (any thread): redraw the rows, so its highlight and the brightness are right.</summary>
        private void EyeComfortChanged() => Dispatcher.BeginInvoke(() =>
        {
            if (_eyeComfort != null) RedrawIfChanged("Oogrust", _eyeComfort.IsEnabled);
        });

        /// <summary>Werkmodus went on or off or got another end time (any thread): redraw its row.</summary>
        private void WorkModeChanged(bool on) => Dispatcher.BeginInvoke(() =>
        {
            int row = _options.FindIndex(o => o.Title == "Werkmodus");
            string? detail = QuickPanelRules.WorkModeDetail(on, _workMode.EnabledUntil);
            if (row >= 0 && _options[row].Detail != detail) { Redraw(); return; }
            RedrawIfChanged("Werkmodus", on);
        });

        // A click on a row already rebuilt it with the new state; only a change from elsewhere needs a redraw.
        private void RedrawIfChanged(string title, bool isOn)
        {
            int row = _options.FindIndex(o => o.Title == title);
            if (row >= 0 && _options[row].IsActive == isOn) return;
            Redraw();
        }

        private void Redraw()
        {
            if (_closing) return;
            BuildRows();
            _cursor.Resize(_options.Count);
            Highlight();
        }

        /// <summary>The Oogrust brightness may change on the settings tab while the panel is open: update the meter.</summary>
        private void EyeComfortSettingsChanged() => Dispatcher.BeginInvoke(() =>
        {
            if (!_closing) ShowBrightness();
        });

        private void CloseNow()
        {
            if (_closing) return;
            _closing = true;
            _poll.Stop();
            var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(150));
            fade.Completed += (_, _) => Close();
            BeginAnimation(OpacityProperty, fade);
        }

        private void PlaceBottomRight()
        {
            // Monitor bounds are physical pixels; window positions are DIPs.
            var dpi = VisualTreeHelper.GetDpi(this);
            Left = (_monitorBounds.Right) / dpi.DpiScaleX - ActualWidth - 8;
            Top = (_monitorBounds.Bottom) / dpi.DpiScaleY - ActualHeight - 56; // rechtsonder boven de taakbalk, zoals Win+P
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
        }

        private void MakeNonActivating()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var style = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new nint(style | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));
        }

        private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        /// <summary>Sees every scroll wheel turn while the panel is open; a turn it handles goes no further.</summary>
        private sealed class MouseHook : IDisposable
        {
            private const int WH_MOUSE_LL = 14, WM_MOUSEWHEEL = 0x020A;
            private readonly HookProc _proc; // keep the delegate alive while hooked
            private readonly Func<int, bool> _onWheel;
            private nint _hook;

            public MouseHook(Func<int, bool> onWheel)
            {
                _onWheel = onWheel;
                _proc = Callback;
                _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            }

            private nint Callback(int code, nint wParam, nint lParam)
            {
                if (code >= 0 && wParam == WM_MOUSEWHEEL)
                {
                    // MSLLHOOKSTRUCT: the wheel distance is the high word of mouseData (after the 8-byte point).
                    int delta = (short)((Marshal.ReadInt32(lParam, 8) >> 16) & 0xFFFF);
                    if (_onWheel(delta)) return 1;
                }
                return CallNextHookEx(_hook, code, wParam, lParam);
            }

            public void Dispose()
            {
                if (_hook == nint.Zero) return;
                UnhookWindowsHookEx(_hook);
                _hook = nint.Zero;
            }

            private delegate nint HookProc(int code, nint wParam, nint lParam);

            [DllImport("user32.dll")] private static extern nint SetWindowsHookEx(int id, HookProc proc, nint module, uint threadId);
            [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
            [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
        }

        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hWnd, int index, nint value);
    }
}
