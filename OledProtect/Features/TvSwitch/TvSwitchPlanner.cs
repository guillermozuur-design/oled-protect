namespace OledProtect.Features.TvSwitch
{
    /// <summary>
    /// The decisions behind "Wisselen naar TV", without any Win32, so they can be tested: which screen is the
    /// TV, which screens to bring back, whether a switch is possible and which modes to offer.
    /// </summary>
    public static class TvSwitchPlanner
    {
        /// <summary>Offered while the TV has never been on yet.</summary>
        public static IReadOnlyList<TvMode> CommonModes { get; } =
        [
            new(3840, 2160, 60), new(3840, 2160, 120), new(3840, 2160, 144),
            new(2560, 1440, 60), new(2560, 1440, 120),
            new(1920, 1080, 60), new(1920, 1080, 120),
        ];

        // Smaller or slower modes are not worth offering for playing on a TV.
        private const int MinWidth = 1280, MinHeight = 720, MinHz = 50;

        /// <summary>
        /// The TV: the configured screen when Windows sees it (null while it is not plugged in: a monitor that
        /// happens to be off is not the TV); with nothing configured, the only available screen that is off (the
        /// monitors are on, the TV that was just plugged in is not); otherwise unknown.
        /// </summary>
        public static DisplayTarget? FindTv(IReadOnlyList<DisplayTarget> targets, string? tvDevicePath)
        {
            if (!string.IsNullOrWhiteSpace(tvDevicePath))
                return targets.FirstOrDefault(t => t.Is(tvDevicePath));

            var inactive = targets.Where(t => !t.IsActive).ToList();
            return inactive.Count == 1 ? inactive[0] : null;
        }

        /// <summary>
        /// The screens to offer in "which screen is the TV": the ones that are off plus the current TV, so a
        /// monitor that is on cannot be picked by mistake while the TV is unplugged. Only while no TV was ever
        /// chosen and every screen is on (Windows extended to a new TV by itself) are all screens offered.
        /// </summary>
        public static IReadOnlyList<DisplayTarget> TvCandidates(IReadOnlyList<DisplayTarget> targets, DisplayTarget? tv, string? tvDevicePath)
        {
            bool chosen = !string.IsNullOrWhiteSpace(tvDevicePath);
            if (!chosen && tv is null && targets.All(t => t.IsActive)) return targets;
            return targets.Where(t => !t.IsActive || (tv is not null && t.Is(tv.DevicePath))).ToList();
        }

        /// <summary>True when the TV is on and no other screen is.</summary>
        public static bool IsOnTv(IReadOnlyList<DisplayTarget> targets, DisplayTarget? tv) =>
            tv is not null && targets.Any(t => t.Is(tv.DevicePath) && t.IsActive) && !targets.Any(t => !t.Is(tv.DevicePath) && t.IsActive);

        /// <summary>The screens that are on now, apart from the TV: what to remember before switching to the TV.</summary>
        public static IReadOnlyList<string> MonitorsToRemember(IReadOnlyList<DisplayTarget> targets, DisplayTarget? tv) =>
            targets.Where(t => t.IsActive && (tv is null || !t.Is(tv.DevicePath))).Select(t => t.DevicePath).ToList();

        /// <summary>
        /// The screens to turn back on: the remembered ones Windows still sees (never the TV); when none of those
        /// is there, every screen Windows sees apart from the TV.
        /// </summary>
        public static IReadOnlyList<string> MonitorsToRestore(IReadOnlyList<DisplayTarget> targets, IEnumerable<string> remembered, DisplayTarget? tv)
        {
            bool NotTv(DisplayTarget t) => tv is null || !t.Is(tv.DevicePath);

            var stored = remembered
                .Select(path => targets.FirstOrDefault(t => t.Is(path)))
                .OfType<DisplayTarget>()
                .Where(NotTv)
                .Select(t => t.DevicePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return stored.Count > 0 ? stored : targets.Where(NotTv).Select(t => t.DevicePath).ToList();
        }

        /// <summary>The TV is known and not already the only screen that is on.</summary>
        public static bool CanSwitchToTv(IReadOnlyList<DisplayTarget> targets, DisplayTarget? tv) =>
            tv is not null && !IsOnTv(targets, tv);

        /// <summary>On the TV, with at least one monitor to go back to.</summary>
        public static bool CanSwitchToMonitors(IReadOnlyList<DisplayTarget> targets, DisplayTarget? tv, IEnumerable<string> remembered) =>
            IsOnTv(targets, tv) && MonitorsToRestore(targets, remembered, tv).Count > 0;

        /// <summary>The modes to choose from: what the TV reported, or a common list while that is not known yet.</summary>
        public static IReadOnlyList<TvMode> ModeChoices(IEnumerable<TvMode>? known)
        {
            var useful = UsefulModes(known ?? []);
            return useful.Count > 0 ? useful : CommonModes;
        }

        /// <summary>
        /// The choices plus the chosen mode when it is not among them (chosen from the common list before the TV
        /// reported its own modes), so the dropdowns can always show what is set; same order as the choices.
        /// </summary>
        public static IReadOnlyList<TvMode> ChoicesWith(IReadOnlyList<TvMode> choices, TvMode chosen) =>
            choices.Contains(chosen)
                ? choices
                : choices.Append(chosen).OrderByDescending(m => m.Width).ThenByDescending(m => m.Height).ThenByDescending(m => m.Hz).ToList();

        /// <summary>Removes duplicates and tiny or slow modes; largest first, then fastest first.</summary>
        public static IReadOnlyList<TvMode> UsefulModes(IEnumerable<TvMode> modes) =>
            modes.Where(m => m is not null && m.Width >= MinWidth && m.Height >= MinHeight && m.Hz >= MinHz)
                 .Distinct()
                 .OrderByDescending(m => m.Width).ThenByDescending(m => m.Height).ThenByDescending(m => m.Hz)
                 .ToList();

        /// <summary>The resolutions among the choices, largest first (one entry per width and height).</summary>
        public static IReadOnlyList<TvMode> Resolutions(IEnumerable<TvMode> choices) =>
            choices.GroupBy(m => (m.Width, m.Height))
                   .Select(g => g.OrderByDescending(m => m.Hz).First())
                   .OrderByDescending(m => m.Width).ThenByDescending(m => m.Height)
                   .ToList();

        /// <summary>The refresh rates offered at one resolution, highest first.</summary>
        public static IReadOnlyList<int> RefreshRates(IEnumerable<TvMode> choices, int width, int height) =>
            choices.Where(m => m.Width == width && m.Height == height).Select(m => m.Hz).Distinct().OrderByDescending(hz => hz).ToList();

        /// <summary>
        /// The mode to use for a new resolution: the same Hz when that resolution has it, else 60 Hz, else the
        /// highest it has. Null when the resolution is not among the choices.
        /// </summary>
        public static TvMode? ModeFor(IEnumerable<TvMode> choices, int width, int height, int preferredHz)
        {
            var rates = RefreshRates(choices, width, height);
            if (rates.Count == 0) return null;
            int hz = rates.Contains(preferredHz) ? preferredHz : rates.Contains(60) ? 60 : rates[0];
            return new TvMode(width, height, hz);
        }

        /// <summary>One display path the hardware offers: a source (a desktop slot on an adapter) to a screen.</summary>
        public sealed record PathOption(string DevicePath, string SourceAdapter, uint SourceId, bool Active);

        /// <summary>
        /// Picks one path per screen so that no two screens share a source; a screen keeps the source it is on
        /// now when it can. Null when a screen has no path or no free source.
        /// </summary>
        public static IReadOnlyList<PathOption>? ChoosePaths(IReadOnlyList<PathOption> options, IReadOnlyList<string> devicePaths)
        {
            var chosen = new List<PathOption>();
            var taken = new HashSet<(string, uint)>();

            foreach (string path in devicePaths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var mine = options.Where(o => string.Equals(o.DevicePath, path, StringComparison.OrdinalIgnoreCase))
                                  .OrderByDescending(o => o.Active).ThenBy(o => o.SourceId)
                                  .ToList();
                var pick = mine.FirstOrDefault(o => !taken.Contains((o.SourceAdapter, o.SourceId)));
                if (pick is null) return null;
                taken.Add((pick.SourceAdapter, pick.SourceId));
                chosen.Add(pick);
            }

            return chosen;
        }
    }
}
