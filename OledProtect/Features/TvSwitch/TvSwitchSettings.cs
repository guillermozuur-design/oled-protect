using OledProtect.Storage.Interfaces;

namespace OledProtect.Features.TvSwitch
{
    /// <summary>A resolution with a refresh rate, e.g. 3840 x 2160 at 60 Hz.</summary>
    public sealed record TvMode(int Width, int Height, int Hz)
    {
        /// <summary>What the HDMI cable to the TV handles for sure: 4K at 60 Hz.</summary>
        public static TvMode Default { get; } = new(3840, 2160, 60);

        /// <summary>"3840 × 2160", for the resolution dropdown.</summary>
        public string ResolutionText => $"{Width} × {Height}";

        public override string ToString() => $"{ResolutionText} @ {Hz} Hz";
    }

    /// <summary>
    /// The "Wisselen naar TV" choices, remembered in <c>tv.json</c>: which screen is the TV, the mode it should
    /// get, the monitors that were on right before switching (so the way back restores exactly those), whether
    /// we are on the TV now, and the modes the TV reported the last time it was on.
    /// </summary>
    public class TvSwitchSettings
    {
        private const string FileName = "tv.json";

        public sealed class Stored
        {
            public string? TvDevicePath { get; set; }
            public string? TvName { get; set; }
            public int Width { get; set; } = TvMode.Default.Width;
            public int Height { get; set; } = TvMode.Default.Height;
            public int Hz { get; set; } = TvMode.Default.Hz;
            public List<string> MonitorDevicePaths { get; set; } = new();
            public bool OnTv { get; set; }
            public bool AwaitingConfirm { get; set; }
            public List<TvMode> KnownTvModes { get; set; } = new();
        }

        private readonly IAppDataFileStore? _fileStore;
        private readonly object _lock = new();
        private readonly Stored _data;

        public TvSwitchSettings(IAppDataFileStore? fileStore = null)
        {
            _fileStore = fileStore;
            _data = Sanitize(_fileStore?.Read<Stored>(FileName));
        }

        /// <summary>Fires after any of the settings changed.</summary>
        public event Action? Changed;

        /// <summary>Monitor device path of the TV (stable across reboots); null until chosen or first used.</summary>
        public string? TvDevicePath { get { lock (_lock) return _data.TvDevicePath; } }

        /// <summary>Friendly name of the TV as Windows reports it (e.g. "Samsung").</summary>
        public string? TvName { get { lock (_lock) return _data.TvName; } }

        /// <summary>The resolution and refresh rate the TV gets when switching to it.</summary>
        public TvMode Mode { get { lock (_lock) return new TvMode(_data.Width, _data.Height, _data.Hz); } }

        /// <summary>The screens that were on right before switching to the TV.</summary>
        public IReadOnlyList<string> MonitorDevicePaths { get { lock (_lock) return _data.MonitorDevicePaths.ToList(); } }

        /// <summary>True while the TV is the only screen that is on (switched by us).</summary>
        public bool OnTv { get { lock (_lock) return _data.OnTv; } }

        /// <summary>
        /// True from just before switching to the TV until the picture is confirmed or the monitors are back. Still
        /// true at start-up means the app stopped during the "Beeld goed?" question: go back to the monitors.
        /// </summary>
        public bool AwaitingConfirm { get { lock (_lock) return _data.AwaitingConfirm; } }

        /// <summary>The modes the TV offered the last time it was on; empty until then.</summary>
        public IReadOnlyList<TvMode> KnownTvModes { get { lock (_lock) return _data.KnownTvModes.ToList(); } }

        /// <summary>Which screen is the TV. Null clears the choice (detect it automatically again).</summary>
        public void SetTv(string? devicePath, string? name)
        {
            devicePath = string.IsNullOrWhiteSpace(devicePath) ? null : devicePath;
            Update(d =>
            {
                bool samePath = string.Equals(d.TvDevicePath, devicePath, StringComparison.OrdinalIgnoreCase);
                if (samePath && d.TvName == name) return false;
                if (!samePath) d.KnownTvModes = new(); // another screen: its modes are not known yet
                d.TvDevicePath = devicePath;
                d.TvName = devicePath is null ? null : name;
                return true;
            });
        }

        public void SetMode(TvMode mode)
        {
            if (!IsValid(mode)) return;
            Update(d =>
            {
                if (d.Width == mode.Width && d.Height == mode.Height && d.Hz == mode.Hz) return false;
                (d.Width, d.Height, d.Hz) = (mode.Width, mode.Height, mode.Hz);
                return true;
            });
        }

        public void RememberMonitors(IEnumerable<string> devicePaths)
        {
            var paths = Distinct(devicePaths);
            Update(d =>
            {
                if (d.MonitorDevicePaths.SequenceEqual(paths, StringComparer.OrdinalIgnoreCase)) return false;
                d.MonitorDevicePaths = paths;
                return true;
            });
        }

        public void SetOnTv(bool onTv) => Update(d =>
        {
            if (d.OnTv == onTv) return false;
            d.OnTv = onTv;
            return true;
        });

        public void SetAwaitingConfirm(bool awaiting) => Update(d =>
        {
            if (d.AwaitingConfirm == awaiting) return false;
            d.AwaitingConfirm = awaiting;
            return true;
        });

        public void SetKnownTvModes(IEnumerable<TvMode> modes)
        {
            var list = modes.Where(IsValid).Distinct().ToList();
            Update(d =>
            {
                if (d.KnownTvModes.SequenceEqual(list)) return false;
                d.KnownTvModes = list;
                return true;
            });
        }

        private void Update(Func<Stored, bool> change)
        {
            lock (_lock)
            {
                if (!change(_data)) return;
                _fileStore?.TryWrite(FileName, Copy(_data));
            }
            Changed?.Invoke();
        }

        private static bool IsValid(TvMode? mode) => mode is { Width: > 0, Height: > 0, Hz: > 0 };

        private static List<string> Distinct(IEnumerable<string>? paths) =>
            (paths ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // A hand-edited or damaged file must not leave the TV without a usable mode.
        private static Stored Sanitize(Stored? stored)
        {
            var data = stored is null ? new Stored() : Copy(stored);
            if (!IsValid(new TvMode(data.Width, data.Height, data.Hz)))
                (data.Width, data.Height, data.Hz) = (TvMode.Default.Width, TvMode.Default.Height, TvMode.Default.Hz);
            if (string.IsNullOrWhiteSpace(data.TvDevicePath)) (data.TvDevicePath, data.TvName) = (null, null);
            return data;
        }

        private static Stored Copy(Stored s) => new()
        {
            TvDevicePath = s.TvDevicePath,
            TvName = s.TvName,
            Width = s.Width,
            Height = s.Height,
            Hz = s.Hz,
            MonitorDevicePaths = Distinct(s.MonitorDevicePaths),
            OnTv = s.OnTv,
            AwaitingConfirm = s.AwaitingConfirm,
            KnownTvModes = (s.KnownTvModes ?? []).Where(IsValid).Distinct().ToList(),
        };
    }
}
