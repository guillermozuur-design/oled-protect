using OledProtect.Features.MonitorDimming.Services.Interfaces;

namespace OledProtect.Features.BrightnessSchedule.Services
{
    /// <summary>
    /// The one place that says which brightness the screens should have: the Oogrust brightness while Oogrust is
    /// on, otherwise the last brightness set by hand (until the schedule's next step), otherwise the schedule.
    /// The brightness schedule, the scroll wheel, Oogrust and waking from dim/blackout all go by this.
    /// </summary>
    public sealed class BrightnessTarget : IBrightnessOverride
    {
        private readonly GlobalBrightnessSchedule _schedule;
        private readonly object _lock = new();
        private int? _eyeComfort;
        private Func<string, bool>? _eyeComfortScreens;
        private int? _manual;
        private int? _scheduleAtManual;

        public BrightnessTarget(GlobalBrightnessSchedule schedule) => _schedule = schedule;

        /// <summary>The Oogrust brightness while Oogrust is on; null when it is off.</summary>
        public int? EyeComfortPercent { get { lock (_lock) return _eyeComfort; } }

        /// <summary>True while Oogrust is on (rule 11): the schedule then stays away from the screens Oogrust looks after.</summary>
        public bool EyeComfortActive => EyeComfortPercent != null;

        int? IBrightnessOverride.OverridePercentFor(string hardwareId) => EyeComfortPercentFor(hardwareId);

        /// <summary>
        /// Oogrust's brightness (0-100), or null when Oogrust goes off. <paramref name="screens"/> says which screens
        /// Oogrust looks after (null: all of them); the others keep following the schedule and their own wake level.
        /// </summary>
        public void SetEyeComfort(int? percent, Func<string, bool>? screens = null)
        {
            lock (_lock)
            {
                _eyeComfort = percent is int p ? Math.Clamp(p, 0, 100) : null;
                _eyeComfortScreens = percent is null ? null : screens;
            }
        }

        /// <summary>The Oogrust brightness for this screen, or null when Oogrust is off or leaves this screen alone.</summary>
        public int? EyeComfortPercentFor(string hardwareId)
        {
            int? percent;
            Func<string, bool>? screens;
            lock (_lock) (percent, screens) = (_eyeComfort, _eyeComfortScreens);
            return percent is int p && (screens?.Invoke(hardwareId) ?? true) ? p : null;
        }

        /// <summary>A brightness set by hand; it holds until the schedule moves to another step.</summary>
        public void SetManual(int percent, TimeOnly now)
        {
            int? step = _schedule.TargetAt(now);
            lock (_lock)
            {
                _manual = Math.Clamp(percent, 0, 100);
                _scheduleAtManual = step;
            }
        }

        /// <summary>
        /// The brightness without Oogrust: the last one set by hand while the schedule is still on the same step,
        /// else what the schedule says. Null when neither says anything.
        /// </summary>
        public int? Normal(TimeOnly now)
        {
            int? step = _schedule.TargetAt(now);
            lock (_lock)
            {
                if (_manual is int manual && (step == null || step == _scheduleAtManual)) return manual;
                return step;
            }
        }

        /// <summary>What the screens should show now (null when nothing is known).</summary>
        public int? Current(TimeOnly now) => EyeComfortPercent ?? Normal(now);
    }
}
