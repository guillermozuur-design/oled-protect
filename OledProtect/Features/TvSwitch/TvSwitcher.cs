using OledProtect.Infrastructure.Runtime.Interfaces;
using Serilog;
using System.Windows.Threading;

namespace OledProtect.Features.TvSwitch
{
    /// <summary>How a switch went. <see cref="Message"/> is a short Dutch line for the user, or null.</summary>
    public sealed record TvSwitchResult(bool Success, string? Message)
    {
        public static TvSwitchResult Done(string? message = null) => new(true, message);

        public static TvSwitchResult Failed(string message) => new(false, message);
    }

    /// <summary>
    /// "Wisselen naar TV": with one call the monitors go off and the TV becomes the only screen, in the chosen
    /// mode; with one call back exactly the monitors that were on return, in the layout Windows remembers for
    /// them. After switching to the TV the user has <see cref="ConfirmTime"/> to confirm the picture; otherwise
    /// the monitors come back on their own (a TV that shows nothing cannot strand anyone).
    ///
    /// Keeps an eye on the screens every few seconds, so plugging the TV in or out shows up in
    /// <see cref="TvAvailable"/> and <see cref="StateChanged"/>. Never throws: problems are logged and come back
    /// as a <see cref="TvSwitchResult"/> and a <see cref="Notice"/>.
    /// </summary>
    public sealed class TvSwitcher : IDisposable
    {
        /// <summary>How long the "Beeld goed?" question waits before switching back.</summary>
        public static readonly TimeSpan ConfirmTime = TimeSpan.FromSeconds(15);

        private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
        private const int SettleAttempts = 10;

        private readonly TvSwitchSettings _settings;
        private readonly IDisplayTopology _topology;
        private readonly ITvSwitchConfirmation _confirmation;
        private readonly IDispatcher _dispatcher;
        private readonly TimeSpan _settleDelay;
        private readonly object _lock = new();
        private IReadOnlyList<DisplayTarget> _targets = [];
        private string _lastState = "";
        private DispatcherTimer? _timer;
        private int _busy;

        public TvSwitcher(TvSwitchSettings settings, IDisplayTopology topology, ITvSwitchConfirmation confirmation, IDispatcher dispatcher,
                          TimeSpan? settleDelay = null)
        {
            _settings = settings;
            _topology = topology;
            _confirmation = confirmation;
            _dispatcher = dispatcher;
            _settleDelay = settleDelay ?? TimeSpan.FromMilliseconds(300);
            _settings.Changed += () => Raise(force: true);
        }

        /// <summary>Something the UI shows changed: TV plugged in or out, switched, other TV or mode chosen. On the UI thread.</summary>
        public event Action? StateChanged;

        /// <summary>A short Dutch message for the user (a switch failed, a mode was refused). On the UI thread.</summary>
        public event Action<string>? Notice;

        /// <summary>Every screen Windows sees right now, on or off (for the "which screen is the TV" dropdown).</summary>
        public IReadOnlyList<DisplayTarget> Screens { get { lock (_lock) return _targets; } }

        /// <summary>The screen used as the TV: the chosen one, or the one detected automatically; null when not there.</summary>
        public DisplayTarget? Tv => TvSwitchPlanner.FindTv(Screens, _settings.TvDevicePath);

        /// <summary>The device path of the screen chosen as the TV; null while it is detected automatically.</summary>
        public string? ChosenTvPath => _settings.TvDevicePath;

        /// <summary>The screens to offer as the TV (see <see cref="TvSwitchPlanner.TvCandidates"/>).</summary>
        public IReadOnlyList<DisplayTarget> TvCandidates => TvSwitchPlanner.TvCandidates(Screens, Tv, _settings.TvDevicePath);

        /// <summary>The TV is plugged in (Windows sees it).</summary>
        public bool TvAvailable => Tv is not null;

        /// <summary>The TV is the only screen that is on.</summary>
        public bool OnTv => TvSwitchPlanner.IsOnTv(Screens, Tv);

        /// <summary>The TV's name: as Windows reports it now, else as remembered.</summary>
        public string? TvName => Tv?.Name ?? _settings.TvName;

        /// <summary>A switch is in progress (including the "Beeld goed?" question).</summary>
        public bool IsBusy => Volatile.Read(ref _busy) == 1;

        public bool CanSwitchToTv => !IsBusy && TvSwitchPlanner.CanSwitchToTv(Screens, Tv);

        public bool CanSwitchToMonitors => !IsBusy && TvSwitchPlanner.CanSwitchToMonitors(Screens, Tv, _settings.MonitorDevicePaths);

        /// <summary>The mode the TV gets.</summary>
        public TvMode Mode => _settings.Mode;

        /// <summary>The modes to offer: what the TV reported when it was last on, else a common list.</summary>
        public IReadOnlyList<TvMode> ModeChoices => TvSwitchPlanner.ModeChoices(_settings.KnownTvModes);

        /// <summary>True when <see cref="ModeChoices"/> are the TV's own modes rather than the common list.</summary>
        public bool HasModesFromTv => TvSwitchPlanner.UsefulModes(_settings.KnownTvModes).Count > 0;

        /// <summary>
        /// Use this screen as the TV (a device path from <see cref="Screens"/>); null detects it automatically.
        /// Ignored while on the TV or switching: the TV that is on now must stay the TV, or the way back is lost.
        /// </summary>
        public void ChooseTv(string? devicePath)
        {
            if (IsBusy || OnTv || _settings.OnTv) return;
            var screen = Screens.FirstOrDefault(t => t.Is(devicePath));
            _settings.SetTv(screen?.DevicePath ?? devicePath, screen?.Name);
        }

        /// <summary>The resolution and refresh rate for the TV (takes effect on the next switch).</summary>
        public void ChooseMode(TvMode mode) => _settings.SetMode(mode);

        /// <summary>
        /// Reads the screens once and starts watching them. Call on the UI thread. When the app stopped during the
        /// "Beeld goed?" question last time, goes back to the monitors first.
        /// </summary>
        public void Start()
        {
            if (_timer is not null) return;
            Refresh();
            if (_settings.AwaitingConfirm)
            {
                Log.Warning("TV switch: the last switch to the TV was never confirmed; going back to the monitors.");
                if (OnTv) _ = SwitchToMonitorsAsync();
                else _settings.SetAwaitingConfirm(false);
            }
            _timer = new DispatcherTimer { Interval = PollInterval };
            _timer.Tick += async (_, _) => await RefreshAsync();
            _timer.Start();
        }

        public void Dispose()
        {
            _timer?.Stop();
            _timer = null;
        }

        /// <summary>
        /// For quitting: when the "Beeld goed?" question is still open, brings the monitors back right now
        /// (blocking), so the TV is never left as the only, possibly black, screen. Never throws.
        /// </summary>
        public void BackToMonitorsIfUnconfirmed()
        {
            if (!_settings.AwaitingConfirm) return;
            try
            {
                var targets = ReadTargets();
                var tv = TvSwitchPlanner.FindTv(targets, _settings.TvDevicePath);
                if (!TvSwitchPlanner.IsOnTv(targets, tv))
                {
                    _settings.SetAwaitingConfirm(false);
                    return;
                }

                var monitors = TvSwitchPlanner.MonitorsToRestore(targets, _settings.MonitorDevicePaths, tv);
                Log.Information("TV switch: quitting before the picture was confirmed; back to {Monitors}.", string.Join(", ", monitors));
                if (monitors.Count > 0 && _topology.ActivateOnly(monitors))
                {
                    _settings.SetOnTv(false);
                    _settings.SetAwaitingConfirm(false);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "TV switch: going back to the monitors while quitting failed.");
            }
        }

        /// <summary>Reads the screens now (blocking, a few milliseconds).</summary>
        public void Refresh() => Apply(ReadTargets());

        /// <summary>Reads the screens on a background thread; skipped while switching.</summary>
        public async Task RefreshAsync()
        {
            if (IsBusy) return;
            var targets = await Task.Run(ReadTargets);
            if (!IsBusy) Apply(targets);
        }

        /// <summary>Whichever way is possible now: to the TV, or back to the monitors.</summary>
        public Task<TvSwitchResult> ToggleAsync() => OnTv ? SwitchToMonitorsAsync() : SwitchToTvAsync();

        /// <summary>Monitors off, the TV as the only screen in the chosen mode, then "Beeld goed?".</summary>
        public Task<TvSwitchResult> SwitchToTvAsync() => RunExclusive("to the TV", ToTvAsync);

        /// <summary>The monitors that were on before back, the TV off.</summary>
        public Task<TvSwitchResult> SwitchToMonitorsAsync() => RunExclusive("back to the monitors", () => ToMonitorsAsync(ReadTargets()));

        private async Task<TvSwitchResult> ToTvAsync()
        {
            var targets = ReadTargets();
            var tv = TvSwitchPlanner.FindTv(targets, _settings.TvDevicePath);
            if (tv is null)
                return TvSwitchResult.Failed(string.IsNullOrEmpty(_settings.TvDevicePath)
                    ? "Geen tv gevonden. Sluit de tv aan, zet hem aan en kies hem op de pagina TV."
                    : "Tv niet aangesloten. Sluit de tv aan en zet hem aan.");
            if (TvSwitchPlanner.IsOnTv(targets, tv)) return TvSwitchResult.Done();

            var monitors = TvSwitchPlanner.MonitorsToRemember(targets, tv);
            if (monitors.Count > 0) _settings.RememberMonitors(monitors);
            _settings.SetTv(tv.DevicePath, tv.Name);

            Log.Information("TV switch: to {Tv} ({Path}); monitors on before: {Monitors}.", tv.Name, tv.DevicePath, string.Join(", ", monitors));
            _settings.SetAwaitingConfirm(true);
            if (!await Task.Run(() => _topology.ActivateOnly([tv.DevicePath])))
            {
                _settings.SetAwaitingConfirm(false);
                return TvSwitchResult.Failed("Wisselen naar de tv lukte niet. Je monitoren blijven aan.");
            }

            // From here on the TV is the only screen: whatever goes wrong, the monitors must come back.
            bool confirmed = false;
            string? note = null;
            TvMode? applied = null;
            try
            {
                _settings.SetOnTv(true);
                await WaitUntil(t => TvSwitchPlanner.IsOnTv(t, tv));

                var modes = await Task.Run(() => _topology.GetModes(tv.DevicePath));
                var useful = TvSwitchPlanner.UsefulModes(modes);
                if (useful.Count > 0) _settings.SetKnownTvModes(useful);

                (applied, note) = await Task.Run(() => ApplyMode(tv.DevicePath));
                if (note is not null) Say(note);
                Apply(ReadTargets());

                confirmed = await _confirmation.ConfirmAsync(note, ConfirmTime);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "TV switch: failed after switching to the TV; going back to the monitors.");
            }

            if (confirmed)
            {
                Log.Information("TV switch: picture confirmed on the TV.");
                // Only a confirmed mode is stored for "only the TV"; until now it lasted for this switch only.
                if (applied is not null && !await Task.Run(() => KeepMode(tv.DevicePath, applied)))
                    Log.Warning("TV switch: could not store {Mode} for the TV; it lasts until the next switch.", applied);
                _settings.SetAwaitingConfirm(false);
                return TvSwitchResult.Done(note);
            }

            Log.Information("TV switch: not confirmed within {Time}; going back to the monitors.", ConfirmTime);
            var back = await ToMonitorsAsync(ReadTargets(), tv);
            return TvSwitchResult.Failed(back.Success ? "Niet bevestigd: terug naar de monitoren." : back.Message ?? "Niet bevestigd.");
        }

        /// <summary>
        /// Gives the TV the chosen mode, for this switch only; when that is refused, its default (4K at 60 Hz).
        /// Returns the mode that was set (null when nothing changed) and a line for the user when the chosen mode
        /// was refused.
        /// </summary>
        private (TvMode? Applied, string? Note) ApplyMode(string tvPath)
        {
            var wanted = _settings.Mode;
            var current = _topology.GetCurrentMode(tvPath);
            if (current == wanted) return (null, null);
            if (_topology.SetMode(tvPath, wanted, keep: false)) return (wanted, null);

            TvMode? applied = null;
            if (wanted != TvMode.Default && current != TvMode.Default && _topology.SetMode(tvPath, TvMode.Default, keep: false))
                applied = TvMode.Default;

            var now = _topology.GetCurrentMode(tvPath);
            Log.Warning("TV switch: {Wanted} refused; the TV is at {Now}.", wanted, now);
            string note = now is null
                ? $"De tv kan {wanted} niet aan; hij staat op zijn standaardstand."
                : $"De tv kan {wanted} niet aan; hij staat nu op {now}.";
            return (applied, note);
        }

        private bool KeepMode(string tvPath, TvMode mode)
        {
            try
            {
                return _topology.SetMode(tvPath, mode, keep: true);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "TV switch: storing the mode for the TV failed.");
                return false;
            }
        }

        /// <summary>Back to the remembered monitors; <paramref name="tv"/> is the TV just used, when known.</summary>
        private async Task<TvSwitchResult> ToMonitorsAsync(IReadOnlyList<DisplayTarget> targets, DisplayTarget? tv = null)
        {
            tv ??= TvSwitchPlanner.FindTv(targets, _settings.TvDevicePath);
            var monitors = TvSwitchPlanner.MonitorsToRestore(targets, _settings.MonitorDevicePaths, tv);
            if (monitors.Count == 0)
                return TvSwitchResult.Failed("Geen monitoren gevonden om naar terug te gaan.");

            Log.Information("TV switch: back to {Monitors}.", string.Join(", ", monitors));
            if (await Task.Run(() => _topology.ActivateOnly(monitors)))
            {
                _settings.SetOnTv(false);
                _settings.SetAwaitingConfirm(false);
                await WaitUntil(t => !TvSwitchPlanner.IsOnTv(t, tv));
                return TvSwitchResult.Done();
            }

            // Better every screen on than a dark desk.
            if (await Task.Run(_topology.ExtendAll))
            {
                _settings.SetOnTv(false);
                _settings.SetAwaitingConfirm(false);
                return TvSwitchResult.Failed("Terug naar alleen de monitoren lukte niet; alle schermen staan nu aan.");
            }
            return TvSwitchResult.Failed("Terug naar de monitoren lukte niet. Gebruik Windows-toets + P.");
        }

        private async Task<TvSwitchResult> RunExclusive(string what, Func<Task<TvSwitchResult>> work)
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1)
                return TvSwitchResult.Failed("Even geduld, het wisselen is nog bezig.");

            Raise(force: true);
            TvSwitchResult result;
            try
            {
                result = await work();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "TV switch {What} failed.", what);
                result = TvSwitchResult.Failed("Wisselen lukte niet door een fout. Kijk in het logbestand.");
            }
            finally
            {
                Volatile.Write(ref _busy, 0);
            }

            if (!result.Success && result.Message is not null) Say(result.Message);
            Apply(ReadTargets());
            Raise(force: true);
            return result;
        }

        /// <summary>Windows takes a moment to show the new set of screens; reads until it does (or gives up).</summary>
        private async Task WaitUntil(Func<IReadOnlyList<DisplayTarget>, bool> done)
        {
            for (int i = 0; i < SettleAttempts; i++)
            {
                var targets = await Task.Run(ReadTargets);
                if (done(targets)) return;
                await Task.Delay(_settleDelay);
            }
        }

        private IReadOnlyList<DisplayTarget> ReadTargets()
        {
            try
            {
                return _topology.GetTargets();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "TV switch: reading the screens failed.");
                return [];
            }
        }

        private void Apply(IReadOnlyList<DisplayTarget> targets)
        {
            lock (_lock) _targets = targets;

            // Keep the remembered state honest: unplugging the TV brings the monitors back without us.
            if (!IsBusy)
            {
                var tv = TvSwitchPlanner.FindTv(targets, _settings.TvDevicePath);
                if (_settings.OnTv && !TvSwitchPlanner.IsOnTv(targets, tv)) _settings.SetOnTv(false);
            }

            Raise(force: false);
        }

        private void Raise(bool force)
        {
            string state = string.Join("|", Screens.Select(t => $"{t.DevicePath}:{t.Name}:{t.IsActive}")) + $"|{IsBusy}";
            lock (_lock)
            {
                if (!force && state == _lastState) return;
                _lastState = state;
            }
            _ = _dispatcher.InvokeAsync(() => StateChanged?.Invoke());
        }

        private void Say(string message) => _ = _dispatcher.InvokeAsync(() => Notice?.Invoke(message));
    }
}
