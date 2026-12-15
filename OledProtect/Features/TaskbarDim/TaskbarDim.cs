using OledProtect.Storage.Interfaces;
using Serilog;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace OledProtect.Features.TaskbarDim
{
    /// <summary>The "Taakbalk dimmen" switch in the Algemeen tab, remembered in <c>taskbar.json</c>.</summary>
    public class TaskbarDimSettings
    {
        private const string FileName = "taskbar.json";

        public sealed class Stored
        {
            public bool Enabled { get; set; }
        }

        private readonly IAppDataFileStore? _fileStore;
        private bool _enabled;

        public TaskbarDimSettings(IAppDataFileStore? fileStore = null)
        {
            _fileStore = fileStore;
            _enabled = _fileStore?.Read<Stored>(FileName)?.Enabled ?? false;
        }

        public event Action? Changed;

        public bool Enabled => _enabled;

        public void SetEnabled(bool enabled)
        {
            if (enabled == _enabled) return;
            _enabled = enabled;
            _fileStore?.TryWrite(FileName, new Stored { Enabled = enabled });
            Changed?.Invoke();
        }
    }

    /// <summary>When the taskbar is dimmed (no window or clock here, so it can be tested).</summary>
    public static class TaskbarDimRules
    {
        /// <summary>This long without the mouse near the taskbar, and it goes darker.</summary>
        public static readonly TimeSpan After = TimeSpan.FromSeconds(5);

        /// <summary>How dark: 0 = not at all, 1 = black.</summary>
        public const double Strength = 0.55;

        /// <summary>The mouse counts as "at the taskbar" this close to it (pixels), so it brightens just before.</summary>
        public const int Reach = 24;

        public static bool IsNear(Rect taskbar, Point cursor)
        {
            var near = taskbar;
            near.Inflate(Reach, Reach);
            return near.Contains(cursor);
        }

        /// <summary>A taskbar that is hidden (auto-hide) is only a sliver on screen: nothing to dim.</summary>
        public static bool IsShown(Rect taskbar, Rect monitor)
        {
            var visible = Rect.Intersect(taskbar, monitor);
            return !visible.IsEmpty && Math.Min(visible.Width, visible.Height) >= 16;
        }

        /// <summary>The mouse at any taskbar counts for all of them: they light up and go dark together.</summary>
        public static bool IsNearAny(IEnumerable<Rect> taskbars, Point cursor) => taskbars.Any(t => IsNear(t, cursor));

        public static bool ShouldDim(DateTime lastNearUtc, DateTime nowUtc) => nowUtc - lastNearUtc >= After;

        /// <summary>
        /// Whether one taskbar is dimmed: when they all go dark, but only while that taskbar is really what you see
        /// there. A game or video full screen on its screen covers it, and then nothing is laid over the picture
        /// (rule 32), also when you click on another screen. The taskbar on any other screen still dims.
        /// </summary>
        public static bool DimsOn(bool dimAll, bool taskbarUncovered) => dimAll && taskbarUncovered;

        /// <summary>The window seen in the middle of the taskbar belongs to the taskbar itself (not to a program over it).</summary>
        public static bool IsUncovered(nint taskbar, nint windowSeenThere) => windowSeenThere == taskbar;

        /// <summary>
        /// A dimmed taskbar that came to lie above its shade (a screen back from black, the Windows key, a
        /// notification) gets the shade back on top at the next check (rule 31).
        /// </summary>
        public static bool NeedsRaise(bool dimmed, bool taskbarAboveShade) => dimmed && taskbarAboveShade;
    }

    /// <summary>
    /// Lays a dark, see-through strip over every taskbar after <see cref="TaskbarDimRules.After"/> without the
    /// mouse near one, so their icons and clocks wear an OLED screen less. All taskbars move together: the mouse
    /// at any of them lights them all up at once, and they go dark again together. Clicks go straight through.
    /// A taskbar that slides above its shade gets it back within a tick; a taskbar that a full-screen program
    /// covers is left alone, so nothing darkens the picture.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public sealed class TaskbarDimmer
    {
        private readonly TaskbarDimSettings _settings;
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
        private readonly Dictionary<nint, (Window Shade, bool Dimmed)> _shades = new();
        private DateTime _lastNear = DateTime.UtcNow; // the mouse at any taskbar, shared by all of them

        public TaskbarDimmer(TaskbarDimSettings settings)
        {
            _settings = settings;
            _timer.Tick += (_, _) => Tick();
        }

        public void Start()
        {
            _settings.Changed += Apply;
            Apply();
        }

        private void Apply()
        {
            if (_settings.Enabled) _timer.Start();
            else
            {
                _timer.Stop();
                foreach (var s in _shades.Values) s.Shade.Close();
                _shades.Clear();
            }
        }

        private void Tick()
        {
            var now = DateTime.UtcNow;
            GetCursorPos(out var c);
            var cursor = new Point(c.X, c.Y);
            var taskbars = FindTaskbars();

            foreach (var gone in _shades.Keys.Where(h => !taskbars.ContainsKey(h)).ToList())
            {
                _shades[gone].Shade.Close();
                _shades.Remove(gone);
            }

            bool near = TaskbarDimRules.IsNearAny(taskbars.Values.Select(t => t.Rect), cursor);
            if (near) _lastNear = now;
            bool dimAll = !near && TaskbarDimRules.ShouldDim(_lastNear, now);

            foreach (var (handle, (rect, monitor)) in taskbars)
            {
                if (!_shades.TryGetValue(handle, out var entry))
                    entry = (CreateShade(), false);

                bool uncovered = TaskbarDimRules.IsUncovered(handle, SeenAt(rect));
                bool dim = TaskbarDimRules.DimsOn(dimAll, uncovered) && TaskbarDimRules.IsShown(rect, monitor);

                if (dim && !entry.Dimmed) Show(entry.Shade, rect);
                else if (!dim && entry.Dimmed) Hide(entry.Shade);
                else if (dim)
                {
                    bool raise = TaskbarDimRules.NeedsRaise(dim, IsAbove(handle, entry.Shade));
                    if (raise) Log.Debug("Taskbar dim: the taskbar slid above its shade; shade back on top.");
                    Place(entry.Shade, rect, topmost: raise);
                }
                entry.Dimmed = dim;
                _shades[handle] = entry;
            }
        }

        private static Window CreateShade()
        {
            var shade = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = new SolidColorBrush(Color.FromArgb((byte)(TaskbarDimRules.Strength * 255), 0, 0, 0)),
                Topmost = true,
                ShowInTaskbar = false,
                ShowActivated = false,
                Focusable = false,
                ResizeMode = ResizeMode.NoResize,
                Opacity = 0,
                Width = 1,
                Height = 1,
                Left = -32000,
                Top = -32000,
            };
            shade.SourceInitialized += (_, _) =>
            {
                // Click-through, never takes focus, not in Alt+Tab.
                var hwnd = new WindowInteropHelper(shade).Handle;
                long style = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
                SetWindowLongPtr(hwnd, GWL_EXSTYLE, new nint(style | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
            };
            shade.Show();
            return shade;
        }

        private static void Show(Window shade, Rect rect)
        {
            Place(shade, rect, topmost: true);
            shade.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(700)));
        }

        private static void Hide(Window shade) =>
            shade.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)));

        /// <summary>Exactly over the taskbar, in screen pixels (above it, since the taskbar is topmost too).</summary>
        private static void Place(Window shade, Rect rect, bool topmost)
        {
            var hwnd = new WindowInteropHelper(shade).Handle;
            if (hwnd == nint.Zero) return;
            SetWindowPos(hwnd, topmost ? HWND_TOPMOST : nint.Zero, (int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height,
                         SWP_NOACTIVATE | (topmost ? 0 : SWP_NOZORDER));
        }

        /// <summary>Every taskbar (main and on other screens) with its rectangle and its screen.</summary>
        private static Dictionary<nint, (Rect Rect, Rect Monitor)> FindTaskbars()
        {
            var found = new Dictionary<nint, (Rect, Rect)>();
            foreach (var cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            {
                nint h = nint.Zero;
                while ((h = FindWindowEx(nint.Zero, h, cls, null)) != nint.Zero)
                {
                    if (!IsWindowVisible(h) || !GetWindowRect(h, out var r)) continue;
                    var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                    if (!GetMonitorInfo(MonitorFromWindow(h, MONITOR_DEFAULTTONEAREST), ref info)) continue;
                    found[h] = (ToRect(r), ToRect(info.rcMonitor));
                }
            }
            return found;
        }

        /// <summary>
        /// The top-level window you see in the middle of the taskbar. The shades are click-through, so hit-testing
        /// passes them and finds the taskbar, or a full-screen program lying over it.
        /// </summary>
        private static nint SeenAt(Rect taskbar)
        {
            var middle = new POINT { X = (int)(taskbar.X + taskbar.Width / 2), Y = (int)(taskbar.Y + taskbar.Height / 2) };
            var h = WindowFromPoint(middle);
            return h == nint.Zero ? nint.Zero : GetAncestor(h, GA_ROOT);
        }

        /// <summary>Whether the taskbar lies above its shade: walking up from the shade, the taskbar is met.</summary>
        private static bool IsAbove(nint taskbar, Window shade)
        {
            var h = new WindowInteropHelper(shade).Handle;
            if (h == nint.Zero) return false;
            for (int i = 0; i < 4096 && (h = GetWindow(h, GW_HWNDPREV)) != nint.Zero; i++)
            {
                if (h == taskbar) return true;
            }
            return false;
        }

        private static Rect ToRect(RECT r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);

        // ---- Win32 ----
        private const int GWL_EXSTYLE = -20;
        private const long WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        private static readonly nint HWND_TOPMOST = new(-1);
        private const uint SWP_NOACTIVATE = 0x0010, SWP_NOZORDER = 0x0004;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const uint GW_HWNDPREV = 3;
        private const uint GA_ROOT = 2;

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out RECT rect);
        [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MONITORINFO info);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint cmd);
        [DllImport("user32.dll")] private static extern nint WindowFromPoint(POINT point);
        [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hWnd, int index, nint value);
    }
}
