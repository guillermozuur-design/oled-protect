namespace OledProtect.Features.EyeComfort
{
    /// <summary>
    /// Warmth to colour gains (rule 6). Measured on the LG monitors with a 50/50/50 baseline: 60 % warmth is
    /// R50 G42 B25 and 100 % is R50 G38 B10. Each screen keeps its own baseline: green and blue are lowered by the
    /// same share of whatever that screen had before Oogrust, and red is never touched.
    /// </summary>
    public static class EyeComfortColor
    {
        public const int MinWarmth = 0, MaxWarmth = 100, DefaultWarmth = 60;

        // The share of the original gain taken off green and blue at the two measured points.
        private const int MeasuredWarmth = 60;
        private const double GreenAtMeasured = 0.16, BlueAtMeasured = 0.50; // 50 -> 42, 50 -> 25
        private const double GreenAtFull = 0.24, BlueAtFull = 0.80;         // 50 -> 38, 50 -> 10

        /// <summary>How much of the original green and blue is taken off at <paramref name="warmth"/> (0-100).</summary>
        public static (double Green, double Blue) Reduction(int warmth)
        {
            int w = Math.Clamp(warmth, MinWarmth, MaxWarmth);
            if (w <= MeasuredWarmth)
            {
                double t = w / (double)MeasuredWarmth;
                return (GreenAtMeasured * t, BlueAtMeasured * t);
            }

            double u = (w - MeasuredWarmth) / (double)(MaxWarmth - MeasuredWarmth);
            return (GreenAtMeasured + (GreenAtFull - GreenAtMeasured) * u, BlueAtMeasured + (BlueAtFull - BlueAtMeasured) * u);
        }

        /// <summary>The gains a screen gets at <paramref name="warmth"/>, starting from its pre-Oogrust gains.</summary>
        public static MonitorGains GainsFor(int warmth, MonitorGains original)
        {
            var (green, blue) = Reduction(warmth);
            int max = original.Max > 0 ? original.Max : MonitorGains.DefaultMax;
            return new MonitorGains(
                Math.Clamp(original.Red, 0, max),
                Math.Clamp(Scale(original.Green, green), 0, max),
                Math.Clamp(Scale(original.Blue, blue), 0, max),
                max);
        }

        private static int Scale(int value, double reduction) =>
            (int)Math.Round(value * (1 - reduction), MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// "Vanzelf aan op tijden" (rule 9): Oogrust goes on at the start time and off at the end time, also across
    /// midnight. Only the moments themselves (the edges) switch it, so a change by hand holds until the next edge.
    /// </summary>
    public static class EyeComfortSchedule
    {
        /// <summary>
        /// The most recent start or end moment at or before <paramref name="now"/>, and whether it turns Oogrust on.
        /// Null when start and end are the same time (no window).
        /// </summary>
        public static (DateTime At, bool TurnsOn)? LatestEdge(DateTime now, TimeOnly start, TimeOnly end)
        {
            if (start == end) return null;

            var today = now.Date;
            (DateTime At, bool TurnsOn)[] candidates =
            [
                (today + start.ToTimeSpan(), true),
                (today.AddDays(-1) + start.ToTimeSpan(), true),
                (today + end.ToTimeSpan(), false),
                (today.AddDays(-1) + end.ToTimeSpan(), false),
            ];
            return candidates.Where(c => c.At <= now).MaxBy(c => c.At);
        }

        /// <summary>Whether <paramref name="now"/> lies in the window from start to end (crossing midnight when end is earlier).</summary>
        public static bool IsInside(TimeOnly now, TimeOnly start, TimeOnly end) =>
            start != end && (start < end ? now >= start && now < end : now >= start || now < end);

        /// <summary>
        /// Rule 26: whether Oogrust starts on when the app starts at <paramref name="now"/> with the schedule on:
        /// only inside the window (rule 24: otherwise it always starts off).
        /// </summary>
        public static bool StartsOn(DateTime now, TimeOnly start, TimeOnly end) => IsInside(TimeOnly.FromDateTime(now), start, end);

        /// <summary>
        /// What the schedule asks for now: on/off when an edge passed that was not handled yet (or nothing was
        /// handled since the schedule was set), else null (leave it as it is). <paramref name="edge"/> is the edge
        /// to remember as handled.
        /// </summary>
        public static bool? Due(DateTime now, TimeOnly start, TimeOnly end, DateTime? lastHandled, out DateTime edge)
        {
            edge = default;
            if (LatestEdge(now, start, end) is not { } latest) return null;
            edge = latest.At;
            if (lastHandled is { } handled && latest.At <= handled) return null;
            return latest.TurnsOn;
        }
    }

    /// <summary>Which screens Oogrust leaves alone (rule 16).</summary>
    public static class EyeComfortScreens
    {
        /// <summary>
        /// Whether the screen with PnP hardware ID <paramref name="hardwareId"/> (<c>MONITOR\SAM7366\{...}\0003</c>) is
        /// the TV chosen for the TV switch (device path <c>\\?\DISPLAY#SAM7366#5&amp;...#{...}</c>). Both carry the
        /// screen's EDID make and model code, which is what is compared.
        /// </summary>
        public static bool IsTv(string? hardwareId, string? tvDevicePath)
        {
            string? model = Segment(hardwareId, '\\', "MONITOR");
            string? tvModel = Segment(tvDevicePath, '#', @"\\?\DISPLAY");
            return model != null && tvModel != null && string.Equals(model, tvModel, StringComparison.OrdinalIgnoreCase);
        }

        // The part after the expected prefix, e.g. "SAM7366".
        private static string? Segment(string? text, char separator, string prefix)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var parts = text.Split(separator);
            return parts.Length >= 2 && string.Equals(parts[0], prefix, StringComparison.OrdinalIgnoreCase) && parts[1].Length > 0
                ? parts[1]
                : null;
        }
    }

    /// <summary>
    /// "Zacht overgaan" (rule 10): with it on, about 3 seconds in small steps; with it off, one step.
    /// </summary>
    public static class EyeComfortFade
    {
        public const int SoftSteps = 10;

        /// <summary>
        /// Time per soft step. The steps are timed against the clock (see <see cref="WaitBeforeNextStep"/>), so the
        /// DDC/CI writes count towards it: 10 steps end after about 9 × 300 ms plus the last write, about 3 seconds.
        /// </summary>
        public static readonly TimeSpan SoftStepDelay = TimeSpan.FromMilliseconds(300);

        /// <summary>How far along each step is (0 exclusive to 1 inclusive); the last one is always 1.</summary>
        public static IReadOnlyList<double> Fractions(bool soft) =>
            soft ? Enumerable.Range(1, SoftSteps).Select(i => i / (double)SoftSteps).ToArray() : [1.0];

        /// <summary>
        /// How long to wait after step <paramref name="step"/> (0-based) when <paramref name="elapsed"/> has passed
        /// since the first step: step n+1 starts at n+1 times <paramref name="stepTime"/>, however long the writes took.
        /// </summary>
        public static TimeSpan WaitBeforeNextStep(int step, TimeSpan elapsed, TimeSpan stepTime)
        {
            var wait = stepTime * (step + 1) - elapsed;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        public static int Between(int from, int to, double fraction) =>
            (int)Math.Round(from + (to - from) * Math.Clamp(fraction, 0, 1), MidpointRounding.AwayFromZero);

        public static MonitorGains Between(MonitorGains from, MonitorGains to, double fraction) => new(
            Between(from.Red, to.Red, fraction),
            Between(from.Green, to.Green, fraction),
            Between(from.Blue, to.Blue, fraction),
            to.Max);
    }
}
