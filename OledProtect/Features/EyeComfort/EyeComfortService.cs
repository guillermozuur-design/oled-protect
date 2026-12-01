using OledProtect.Features.BrightnessSchedule.Services;
using OledProtect.Features.MonitorDimming.Services.Interfaces;
using OledProtect.Features.MonitorInformation.Models;
using OledProtect.Features.MonitorInformation.Services.Interfaces;
using OledProtect.Features.TvSwitch;
using Serilog;
using System.Diagnostics;

namespace OledProtect.Features.EyeComfort
{
    /// <summary>How long Oogrust waits: after a slider move (rule 8), per fade step (rule 10), between schedule checks (rule 9).</summary>
    public sealed record EyeComfortTiming(TimeSpan Debounce, TimeSpan StepDelay, TimeSpan CheckInterval)
    {
        public static EyeComfortTiming Default { get; } =
            new(TimeSpan.FromMilliseconds(500), EyeComfortFade.SoftStepDelay, TimeSpan.FromSeconds(30));
    }

    /// <summary>
    /// Puts Oogrust on the screens over DDC/CI: the colour gains through <see cref="IMonitorColorAccess"/>, the
    /// brightness through the dimming service (so a dimmed or blacked-out screen stays dark and only the level it
    /// wakes to moves). Colour reads and writes go through the dimming service's per-panel queue, so they never
    /// overlap a dim or wake on the same monitor.
    ///
    /// All screen work runs one job at a time; each job makes the screens match the settings as they are at that
    /// moment. A change by hand stops a fade that is under way (the next job starts from where it got to), and at
    /// most one job waits behind the running one, so quick toggles cannot pile up fades.
    /// </summary>
    public sealed class EyeComfortService : IEyeComfortService, IDisposable
    {
        private readonly record struct Look(int? Brightness, MonitorGains Gains);

        private sealed record Plan(string Id, string Device, Look From, Look To);

        // How a fade ended: all written (Ok), stopped part way (Cancelled), and the picture it left behind.
        private readonly record struct Faded(bool Ok, bool Cancelled, Look Reached);

        private readonly record struct Seen(bool Enabled, int Warmth, int Brightness, bool Schedule, string Start, string End);

        private readonly EyeComfortSettings _settings;
        private readonly IMonitorInfoManager _monitors;
        private readonly IMonitorDimmingService _dimming;
        private readonly IMonitorColorAccess _colour;
        private readonly BrightnessTarget _target;
        private readonly EyeComfortTiming _timing;
        private readonly Func<DateTime> _now;
        private readonly TvSwitchSettings? _tv;

        private readonly SemaphoreSlim _work = new(1, 1);
        private readonly object _lock = new();

        // The job queue (under _jobs): the job waiting for its turn, whether it fades, the running job's stop
        // switch, and the job that will show the latest settings.
        private readonly object _jobs = new();
        private Task? _waiting;
        private bool _waitingSoft;
        private CancellationTokenSource? _running;
        private Task _latest = Task.CompletedTask;

        // Only touched while holding _work: what Oogrust last put on each screen, and screens whose colour could not
        // be read (only to log that once; they are tried again on every check).
        private readonly Dictionary<string, Look> _shown = new(StringComparer.Ordinal);
        private readonly HashSet<string> _noColour = new(StringComparer.Ordinal);

        private Seen _seen;
        private CancellationTokenSource? _debounce;
        private Timer? _timer;
        private bool _started;
        private volatile bool _exiting;

        public EyeComfortService(
            EyeComfortSettings settings,
            IMonitorInfoManager monitors,
            IMonitorDimmingService dimming,
            IMonitorColorAccess colour,
            BrightnessTarget target,
            EyeComfortTiming? timing = null,
            Func<DateTime>? clock = null,
            TvSwitchSettings? tv = null)
        {
            _settings = settings;
            _monitors = monitors;
            _dimming = dimming;
            _colour = colour;
            _target = target;
            _timing = timing ?? EyeComfortTiming.Default;
            _now = clock ?? (() => DateTime.Now);
            _tv = tv;
            DecideStartState(); // rules 24-26, before anything reads the on/off state
            _seen = Snapshot();
            SyncTarget(); // rule 11 from the very start, before the brightness schedule's first check
        }

        public EyeComfortSettings Settings => _settings;

        public bool IsEnabled => _settings.Enabled;

        public int Brightness => _settings.Brightness;

        public event Action? Changed;

        public void Start()
        {
            lock (_lock)
            {
                if (_started) return;
                _started = true;
                _seen = Snapshot();
            }

            _settings.Changed += OnSettingsChanged;
            CheckSchedule();
            SyncTarget();
            // Rule 25: off with saved colours (a crash, power loss, or Windows ending too fast) gets the normal colour
            // back now; rule 26: on by the schedule keeps the saved colours as the ones to return to later.
            _ = Enqueue(soft: false, interrupt: false);
            _timer = new Timer(_ => Tick(), null, _timing.CheckInterval, _timing.CheckInterval);
            Log.Information("Oogrust started ({State}).", _settings.Enabled ? "on" : "off");
        }

        public void Toggle() => _ = SetEnabledAsync(!IsEnabled);

        public Task SetEnabledAsync(bool enabled)
        {
            if (_exiting) return Task.CompletedTask;

            // Rule 9: a change by hand holds until the next start or end time.
            MarkScheduleEdgeHandled();
            if (_settings.Enabled != enabled) _settings.SetEnabled(enabled); // OnSettingsChanged starts the work
            lock (_jobs) return _latest;
        }

        public int TurnBrightness(int notches)
        {
            _settings.SetBrightness(ManualBrightness.Turn(_settings.Brightness, notches));
            return _settings.Brightness;
        }

        public async Task SwitchOffForExitAsync()
        {
            _exiting = true;
            StopListening();
            // Rule 23: saved as off first, so even when Windows ends the session before the colour is back, the next
            // start finds it off (and puts the colour back then, rule 25).
            bool wasOn = _settings.Enabled;
            _settings.SetEnabled(false);
            _target.SetEyeComfort(null); // screens that wake during the quit go back to the normal level
            lock (_jobs) _running?.Cancel(); // a fade under way stops where it is; the colour goes back from there

            await _work.WaitAsync().ConfigureAwait(false);
            try
            {
                await RestoreAsync(soft: false, CancellationToken.None).ConfigureAwait(false);
                Log.Information("Oogrust: normal colour back for quitting (was {State}; off for the next start).", wasOn ? "on" : "off");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Oogrust: putting the normal colour back while quitting failed.");
            }
            finally
            {
                _work.Release();
            }
            // No Changed here: the app is going away, and the UI thread may no longer pump messages.
        }

        public void Dispose() => StopListening();

        // ===== Reacting to settings, the schedule and the clock =====

        private void OnSettingsChanged()
        {
            if (_exiting) return;

            var now = Snapshot();
            Seen before;
            lock (_lock)
            {
                before = _seen;
                _seen = now;
            }

            if (now.Enabled != before.Enabled)
            {
                CancelDebounce();
                SyncTarget();
                Log.Information("Oogrust {State}.", now.Enabled ? "on" : "off");
                _ = Enqueue(_settings.SoftTransition, interrupt: true);
                Changed?.Invoke();
            }
            else if (now.Enabled && (now.Warmth != before.Warmth || now.Brightness != before.Brightness))
            {
                // Rule 8: shown on the screens half a second after the last slider move.
                SyncTarget();
                Debounce();
            }

            if (now.Schedule != before.Schedule || now.Start != before.Start || now.End != before.End)
            {
                CheckSchedule();
            }
        }

        /// <summary>One schedule check and a look at the screens: what the timer does every 30 seconds.</summary>
        public void CheckNow() => Tick();

        private void Tick()
        {
            if (_exiting) return;
            try
            {
                CheckSchedule();
                // On: a screen that turned up (or answers again) gets Oogrust; screens already done are not touched.
                // Off: a screen that was away or did not take its colour when Oogrust went off gets it back now.
                if (_settings.Enabled || _settings.SavedScreenIds.Count > 0) _ = Enqueue(soft: false, interrupt: false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Oogrust: schedule check failed.");
            }
        }

        private void CheckSchedule()
        {
            if (!_settings.ScheduleEnabled || !TryGetTimes(out var start, out var end)) return;

            if (EyeComfortSchedule.Due(_now(), start, end, _settings.LastScheduleEdge, out var edge) is not bool on) return;

            _settings.SetLastScheduleEdge(edge);
            if (_settings.Enabled == on) return;

            Log.Information("Oogrust schedule: {State} at {Edge:HH:mm}.", on ? "on" : "off", edge);
            _settings.SetEnabled(on);
        }

        // Rules 24-26: after a start Oogrust is off, unless "Vanzelf aan op tijden" is on and the start falls inside
        // its window. The latest start/end moment counts as handled, so the schedule check does not switch it again.
        private void DecideStartState()
        {
            bool on = false;
            if (_settings.ScheduleEnabled && TryGetTimes(out var start, out var end))
            {
                var now = _now();
                on = EyeComfortSchedule.StartsOn(now, start, end);
                if (EyeComfortSchedule.LatestEdge(now, start, end) is { } latest) _settings.SetLastScheduleEdge(latest.At);
            }

            if (_settings.Enabled != on)
                Log.Information("Oogrust: {State} after the start ({Why}).", on ? "on" : "off", on ? "inside the on-times" : "always off after a start");
            _settings.SetEnabled(on);
        }

        private void MarkScheduleEdgeHandled()
        {
            if (!_settings.ScheduleEnabled || !TryGetTimes(out var start, out var end)) return;
            if (EyeComfortSchedule.LatestEdge(_now(), start, end) is { } latest) _settings.SetLastScheduleEdge(latest.At);
        }

        private bool TryGetTimes(out TimeOnly start, out TimeOnly end)
        {
            var s = BrightnessScheduleCalculator.ParseTime(_settings.Start);
            var e = BrightnessScheduleCalculator.ParseTime(_settings.End);
            start = s ?? default;
            end = e ?? default;
            return s != null && e != null;
        }

        private void Debounce()
        {
            var cts = new CancellationTokenSource();
            Interlocked.Exchange(ref _debounce, cts)?.Cancel();
            _ = Task.Run(async () =>
            {
                try { await Task.Delay(_timing.Debounce, cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                _ = Enqueue(soft: false, interrupt: true);
            });
        }

        private void CancelDebounce() => Interlocked.Exchange(ref _debounce, null)?.Cancel();

        // Rules 11 and 13 only for the screens Oogrust changed (those with a saved colour): a screen without colour
        // control, or the TV, keeps the schedule and wakes to its own level.
        private void SyncTarget() => _target.SetEyeComfort(_settings.Enabled ? _settings.Brightness : null, _settings.HasOriginal);

        private void StopListening()
        {
            _settings.Changed -= OnSettingsChanged;
            Interlocked.Exchange(ref _timer, null)?.Dispose();
            CancelDebounce();
        }

        private Seen Snapshot() => new(_settings.Enabled, _settings.Warmth, _settings.Brightness,
            _settings.ScheduleEnabled, _settings.Start, _settings.End);

        // ===== Screen work, one job at a time =====

        // A change by hand (interrupt) stops the running fade. A job that is still waiting already reads the
        // settings when it starts, so it is reused instead of queueing another one behind it.
        private Task Enqueue(bool soft, bool interrupt)
        {
            lock (_jobs)
            {
                if (interrupt) _running?.Cancel();
                if (_waiting is { } waiting)
                {
                    _waitingSoft |= soft;
                    return waiting;
                }

                _waitingSoft = soft;
                var job = Task.Run(RunJobAsync); // takes _jobs itself, so it cannot start before this is set
                _waiting = _latest = job;
                return job;
            }
        }

        private async Task RunJobAsync()
        {
            await _work.WaitAsync().ConfigureAwait(false);
            CancellationTokenSource stop;
            bool soft;
            lock (_jobs)
            {
                _waiting = null;
                soft = _waitingSoft;
                _running = stop = new CancellationTokenSource();
            }

            try
            {
                if (_exiting) return;
                if (_settings.Enabled) await ApplyAsync(soft, stop.Token).ConfigureAwait(false);
                else await RestoreAsync(soft, stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Oogrust: updating the screens failed.");
            }
            finally
            {
                lock (_jobs) _running = null;
                stop.Dispose();
                _work.Release();
            }
        }

        // Rule 2: every screen whose colour can be read over DDC/CI; the others (such as the TV) are left alone.
        private async Task ApplyAsync(bool soft, CancellationToken stop)
        {
            int warmth = _settings.Warmth, brightness = _settings.Brightness;
            var screens = await _monitors.GetCurrentMonitorsAsync().ConfigureAwait(false);
            var dimmed = _dimming.GetDimmedMonitors();
            var plans = new List<Plan>();

            foreach (var screen in screens.Where(IsOurs))
            {
                string id = screen.HardwareId;
                var saved = _settings.GetOriginal(id);
                bool shown = _shown.TryGetValue(id, out var was);
                MonitorPicture? picture = saved == null || !shown ? await ReadAsync(screen).ConfigureAwait(false) : null;

                if (saved == null)
                {
                    if (picture is not { } now)
                    {
                        // Often a monitor that is asleep or still starting up: tried again on the next check.
                        if (_noColour.Add(id)) Log.Information("Oogrust: the colour of {HardwareId} cannot be read over DDC/CI (yet).", id);
                        continue;
                    }

                    // A dimmed screen reads dark; the level it wakes to is its real brightness.
                    int? before = dimmed.TryGetValue(id, out uint raw)
                        ? ToPercent(raw, screen.Capabilities?.MaxBrightness ?? 0)
                        : now.BrightnessPercent;
                    saved = SavedScreen.From(now.Gains, before);
                    _settings.SaveOriginal(id, saved); // on disk before the first write (rule 25)
                }
                _noColour.Remove(id);

                var goal = new Look(brightness, EyeComfortColor.GainsFor(warmth, saved.Gains));
                if (shown && was == goal) continue;

                var from = shown ? was
                    : picture is { } p ? new Look(p.BrightnessPercent ?? brightness, p.Gains)
                    : goal;
                plans.Add(new Plan(id, screen.DeviceName, from, goal));
            }

            foreach (var (plan, result) in await RunAsync(plans, soft, stop).ConfigureAwait(false))
            {
                if (result.Cancelled) _shown[plan.Id] = result.Reached; // the next job carries on from here
                else if (result.Ok) _shown[plan.Id] = plan.To;
                else _shown.Remove(plan.Id); // tried again on the next check
            }
        }

        // Rule 3: the exact colour from before Oogrust, and the brightness that applies now (schedule or the last
        // manual level; else the pre-Oogrust level; else full brightness, as the scroll wheel assumes).
        private async Task RestoreAsync(bool soft, CancellationToken stop)
        {
            var ids = _settings.SavedScreenIds;
            if (ids.Count == 0)
            {
                _shown.Clear();
                return;
            }

            int? normal = _target.Normal(TimeOnly.FromDateTime(_now()));
            var screens = (await _monitors.GetCurrentMonitorsAsync().ConfigureAwait(false))
                .Where(s => ids.Contains(s.HardwareId) && !string.IsNullOrEmpty(s.DeviceName))
                .ToList();
            var plans = new List<Plan>();

            foreach (var screen in screens)
            {
                if (_settings.GetOriginal(screen.HardwareId) is not { } saved) continue;

                var goal = new Look(normal ?? saved.Brightness ?? ManualBrightness.Highest, saved.Gains);
                var from = _shown.TryGetValue(screen.HardwareId, out var was) ? was
                    : soft && await ReadAsync(screen).ConfigureAwait(false) is { } p ? new Look(p.BrightnessPercent, p.Gains)
                    : goal;
                plans.Add(new Plan(screen.HardwareId, screen.DeviceName, from, goal));
            }

            // A screen that is not there keeps its saved colour and gets it back on a check once it is (see Tick).
            foreach (var gone in _shown.Keys.Where(id => !screens.Any(s => s.HardwareId == id)).ToList()) _shown.Remove(gone);

            foreach (var (plan, result) in await RunAsync(plans, soft, stop).ConfigureAwait(false))
            {
                if (result.Cancelled)
                {
                    _shown[plan.Id] = result.Reached;
                    continue;
                }

                _shown.Remove(plan.Id);
                if (result.Ok) _settings.RemoveOriginal(plan.Id); // else kept, and tried again on the next check
            }
        }

        // The screens fade side by side.
        private async Task<IEnumerable<(Plan Plan, Faded Result)>> RunAsync(List<Plan> plans, bool soft, CancellationToken stop)
        {
            if (plans.Count == 0) return [];
            var fractions = EyeComfortFade.Fractions(soft);
            var results = await Task.WhenAll(plans.Select(p => Task.Run(() => FadeAsync(p, fractions, stop)))).ConfigureAwait(false);
            return plans.Zip(results);
        }

        // Rule 10: the in-between steps only write what changed; the last step always writes everything, and only
        // its outcome (brightness and colour) counts. The steps keep to the clock, so slow writes do not stretch it.
        private async Task<Faded> FadeAsync(Plan plan, IReadOnlyList<double> fractions, CancellationToken stop)
        {
            int? lastBrightness = plan.From.Brightness;
            MonitorGains lastGains = plan.From.Gains;
            bool brightnessOk = true, gainsOk = true;
            var clock = Stopwatch.StartNew();

            for (int i = 0; i < fractions.Count; i++)
            {
                if (stop.IsCancellationRequested) return Stopped();

                bool final = i == fractions.Count - 1;
                double f = fractions[i];

                if (plan.To.Brightness is int to)
                {
                    int level = EyeComfortFade.Between(plan.From.Brightness ?? to, to, f);
                    if (final || level != lastBrightness)
                    {
                        brightnessOk = await _dimming.SetScheduledBrightnessAsync(plan.Id, level, glide: false).ConfigureAwait(false);
                        lastBrightness = level;
                    }
                }

                var gains = EyeComfortFade.Between(plan.From.Gains, plan.To.Gains, f);
                if (final || gains != lastGains)
                {
                    gainsOk = await _dimming.RunOnPanelAsync(plan.Id, () => _colour.WriteGains(plan.Device, gains)).ConfigureAwait(false);
                    lastGains = gains;
                }

                if (final) break;
                try
                {
                    await Task.Delay(EyeComfortFade.WaitBeforeNextStep(i, clock.Elapsed, _timing.StepDelay), stop).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return Stopped();
                }
            }

            bool ok = brightnessOk && gainsOk;
            if (ok) Log.Information("Oogrust: {HardwareId} now {Gains}, brightness {Brightness}%.", plan.Id, plan.To.Gains, plan.To.Brightness);
            else Log.Warning("Oogrust: {HardwareId} did not take {What} (colour {Gains}, brightness {Brightness}%); tried again on the next check.",
                plan.Id, gainsOk ? "the brightness" : "the colour", plan.To.Gains, plan.To.Brightness);
            return new Faded(ok, false, plan.To);

            Faded Stopped()
            {
                Log.Information("Oogrust: fade on {HardwareId} stopped at {Gains} for a newer change.", plan.Id, lastGains);
                return new Faded(false, true, new Look(lastBrightness, lastGains));
            }
        }

        private Task<MonitorPicture?> ReadAsync(MonitorInfo screen) =>
            _dimming.RunOnPanelAsync(screen.HardwareId, () => _colour.Read(screen.DeviceName));

        // Rule 2 and 16: a DDC/CI screen that is not the TV chosen for the TV switch.
        private bool IsOurs(MonitorInfo m) =>
            m.Capabilities?.IsSupported == true && !string.IsNullOrEmpty(m.HardwareId) && !string.IsNullOrEmpty(m.DeviceName)
            && !EyeComfortScreens.IsTv(m.HardwareId, _tv?.TvDevicePath);

        private static int ToPercent(uint raw, uint max) =>
            max is 0 or 100 ? (int)Math.Min(raw, 100) : (int)Math.Round(Math.Min(raw, max) * 100.0 / max, MidpointRounding.AwayFromZero);
    }
}
