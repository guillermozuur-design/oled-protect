using OledProtect.Features.BrightnessSchedule.Services;
using OledProtect.Storage.Interfaces;

namespace OledProtect.Features.EyeComfort
{
    /// <summary>The colour (and brightness) a screen had before Oogrust went on, so it can be put back exactly (rule 3).</summary>
    public sealed class SavedScreen
    {
        public int Red { get; set; }
        public int Green { get; set; }
        public int Blue { get; set; }
        public int Max { get; set; } = MonitorGains.DefaultMax;

        /// <summary>Brightness in percent before Oogrust; used on the way back when no schedule or manual level applies.</summary>
        public int? Brightness { get; set; }

        public MonitorGains Gains => new(Red, Green, Blue, Max > 0 ? Max : MonitorGains.DefaultMax);

        public static SavedScreen From(MonitorGains gains, int? brightness) =>
            new() { Red = gains.Red, Green = gains.Green, Blue = gains.Blue, Max = gains.Max, Brightness = brightness };

        internal SavedScreen Copy() => new() { Red = Red, Green = Green, Blue = Blue, Max = Max, Brightness = Brightness };
    }

    /// <summary>
    /// The Oogrust settings, remembered in <c>eyecomfort.json</c>: on/off (off again after every start, rules 23-26), warmth (rule 6), brightness
    /// (rule 7), the on-times (rule 9), soft transition (rule 10), plus the pre-Oogrust colour of every screen so a
    /// crash or a session that ended too fast can still put it back (rules 3, 14 and 25).
    /// </summary>
    public class EyeComfortSettings
    {
        private const string FileName = "eyecomfort.json";

        public const int MinBrightness = 5, MaxBrightness = 100, DefaultBrightness = 35;
        public const string DefaultStart = "21:00", DefaultEnd = "07:00";

        public sealed class Stored
        {
            public bool Enabled { get; set; }
            public int Warmth { get; set; } = EyeComfortColor.DefaultWarmth;
            public int Brightness { get; set; } = DefaultBrightness;
            public bool ScheduleEnabled { get; set; }
            public string Start { get; set; } = DefaultStart;
            public string End { get; set; } = DefaultEnd;
            public bool SoftTransition { get; set; } = true;

            /// <summary>Hardware ID to the colour that screen had before Oogrust went on.</summary>
            public Dictionary<string, SavedScreen> OriginalScreens { get; set; } = new();

            /// <summary>The last start/end moment of the schedule that was acted on (or overruled by hand).</summary>
            public DateTime? LastScheduleEdge { get; set; }
        }

        private readonly IAppDataFileStore? _fileStore;
        private readonly object _lock = new();
        private readonly Stored _data;

        public EyeComfortSettings(IAppDataFileStore? fileStore = null)
        {
            _fileStore = fileStore;
            _data = Sanitize(_fileStore?.Read<Stored>(FileName));
        }

        /// <summary>Fires after a setting the user sees changed (not for the saved colours or the schedule bookkeeping).</summary>
        public event Action? Changed;

        public bool Enabled { get { lock (_lock) return _data.Enabled; } }

        /// <summary>0-100 %.</summary>
        public int Warmth { get { lock (_lock) return _data.Warmth; } }

        /// <summary>5-100 %.</summary>
        public int Brightness { get { lock (_lock) return _data.Brightness; } }

        public bool ScheduleEnabled { get { lock (_lock) return _data.ScheduleEnabled; } }

        /// <summary>"HH:mm".</summary>
        public string Start { get { lock (_lock) return _data.Start; } }

        /// <summary>"HH:mm".</summary>
        public string End { get { lock (_lock) return _data.End; } }

        public bool SoftTransition { get { lock (_lock) return _data.SoftTransition; } }

        public DateTime? LastScheduleEdge { get { lock (_lock) return _data.LastScheduleEdge; } }

        /// <summary>The hardware IDs whose pre-Oogrust colour is saved (screens that still have to get it back).</summary>
        public IReadOnlyList<string> SavedScreenIds { get { lock (_lock) return _data.OriginalScreens.Keys.ToList(); } }

        public void SetEnabled(bool enabled) => Update(d =>
        {
            if (d.Enabled == enabled) return false;
            d.Enabled = enabled;
            return true;
        });

        public void SetWarmth(int warmth)
        {
            int value = Math.Clamp(warmth, EyeComfortColor.MinWarmth, EyeComfortColor.MaxWarmth);
            Update(d =>
            {
                if (d.Warmth == value) return false;
                d.Warmth = value;
                return true;
            });
        }

        public void SetBrightness(int percent)
        {
            int value = Math.Clamp(percent, MinBrightness, MaxBrightness);
            Update(d =>
            {
                if (d.Brightness == value) return false;
                d.Brightness = value;
                return true;
            });
        }

        /// <summary>
        /// The on-times. A time that is not "HH:mm" keeps the old one. Switching the schedule on forgets which edge was
        /// handled, so the schedule's current state is applied right away. Only changing a time switches nothing
        /// (rule 9: only the start and end moments do): the most recent edge of the new times, as of
        /// <paramref name="now"/> (default: the clock), counts as handled, so a choice made by hand stays.
        /// </summary>
        public void SetSchedule(bool enabled, string start, string end, DateTime? now = null)
        {
            Update(d =>
            {
                string s = Normalize(start) ?? d.Start, e = Normalize(end) ?? d.End;
                if (d.ScheduleEnabled == enabled && d.Start == s && d.End == e) return false;

                bool switchedOn = enabled && !d.ScheduleEnabled;
                bool timesChanged = d.Start != s || d.End != e;
                (d.ScheduleEnabled, d.Start, d.End) = (enabled, s, e);
                if (switchedOn)
                {
                    d.LastScheduleEdge = null;
                }
                else if (timesChanged
                         && BrightnessScheduleCalculator.ParseTime(s) is { } from
                         && BrightnessScheduleCalculator.ParseTime(e) is { } to
                         && EyeComfortSchedule.LatestEdge(now ?? DateTime.Now, from, to) is { } latest)
                {
                    d.LastScheduleEdge = latest.At;
                }
                return true;
            });
        }

        public void SetSoftTransition(bool soft) => Update(d =>
        {
            if (d.SoftTransition == soft) return false;
            d.SoftTransition = soft;
            return true;
        });

        /// <summary>Remembers that the schedule's edge at <paramref name="edge"/> was dealt with.</summary>
        public void SetLastScheduleEdge(DateTime? edge) => Update(d =>
        {
            if (d.LastScheduleEdge == edge) return false;
            d.LastScheduleEdge = edge;
            return true;
        }, announce: false);

        /// <summary>Whether a pre-Oogrust colour is saved for the screen: Oogrust has changed it and looks after it.</summary>
        public bool HasOriginal(string hardwareId)
        {
            lock (_lock) return _data.OriginalScreens.ContainsKey(hardwareId);
        }

        /// <summary>The colour the screen had before Oogrust, or null when none is saved.</summary>
        public SavedScreen? GetOriginal(string hardwareId)
        {
            lock (_lock) return _data.OriginalScreens.TryGetValue(hardwareId, out var s) ? s.Copy() : null;
        }

        /// <summary>
        /// Saves the screen's pre-Oogrust colour, unless one is already saved: a start inside the on-times after a crash
        /// must not take the warm colour for the original (rules 25 and 26), and a change in the monitor menu is overruled (rule 14).
        /// </summary>
        public void SaveOriginal(string hardwareId, SavedScreen screen) => Update(d =>
        {
            if (d.OriginalScreens.ContainsKey(hardwareId)) return false;
            d.OriginalScreens[hardwareId] = screen.Copy();
            return true;
        }, announce: false);

        public void RemoveOriginal(string hardwareId) => Update(d => d.OriginalScreens.Remove(hardwareId), announce: false);

        private void Update(Func<Stored, bool> change, bool announce = true)
        {
            lock (_lock)
            {
                if (!change(_data)) return;
                _fileStore?.TryWrite(FileName, Copy(_data));
            }
            if (announce) Changed?.Invoke();
        }

        private static string? Normalize(string? time) =>
            BrightnessScheduleCalculator.ParseTime(time) is { } t ? t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : null;

        // A hand-edited or damaged file falls back on the defaults for whatever is out of range.
        private static Stored Sanitize(Stored? stored)
        {
            var d = stored is null ? new Stored() : Copy(stored);
            d.Warmth = Math.Clamp(d.Warmth, EyeComfortColor.MinWarmth, EyeComfortColor.MaxWarmth);
            d.Brightness = Math.Clamp(d.Brightness, MinBrightness, MaxBrightness);
            d.Start = Normalize(d.Start) ?? DefaultStart;
            d.End = Normalize(d.End) ?? DefaultEnd;
            return d;
        }

        private static Stored Copy(Stored s) => new()
        {
            Enabled = s.Enabled,
            Warmth = s.Warmth,
            Brightness = s.Brightness,
            ScheduleEnabled = s.ScheduleEnabled,
            Start = s.Start,
            End = s.End,
            SoftTransition = s.SoftTransition,
            OriginalScreens = (s.OriginalScreens ?? new())
                .Where(p => !string.IsNullOrEmpty(p.Key) && p.Value != null)
                .ToDictionary(p => p.Key, p => p.Value.Copy()),
            LastScheduleEdge = s.LastScheduleEdge,
        };
    }
}
