using OledProtect.Features.TvSwitch;
using OledProtect.Tests.TestDoubles;

namespace OledProtect.Tests.Features.TvSwitch
{
    public class TvSwitcherTests
    {
        private const string Left = "left", Right = "right", Tv = "tv";

        /// <summary>A pretend graphics card: switching just flips which screens are on.</summary>
        private sealed class FakeTopology : IDisplayTopology
        {
            public List<DisplayTarget> Targets = new()
            {
                new(Left, "LG ULTRAGEAR", true, "DisplayPort"),
                new(Right, "LG ULTRAGEAR", true, "DisplayPort"),
                new(Tv, "Samsung", false, "HDMI"),
            };
            public List<TvMode> TvModes = new() { new(3840, 2160, 60), new(3840, 2160, 120), new(1920, 1080, 60), new(640, 480, 60) };
            public TvMode TvCurrent = new(3840, 2160, 60);
            public bool RefuseActivate, RefuseExtend, CurrentUnknown;
            public readonly List<string> Calls = new();

            public IReadOnlyList<DisplayTarget> GetTargets() => Targets.ToList();

            public bool ActivateOnly(IReadOnlyList<string> devicePaths)
            {
                Calls.Add("only " + string.Join(",", devicePaths));
                if (RefuseActivate) return false;
                Targets = Targets.Select(t => t with { IsActive = devicePaths.Contains(t.DevicePath) }).ToList();
                return true;
            }

            public bool ExtendAll()
            {
                Calls.Add("extend");
                if (RefuseExtend) return false;
                Targets = Targets.Select(t => t with { IsActive = true }).ToList();
                return true;
            }

            public bool SetMode(string devicePath, TvMode mode, bool keep)
            {
                Calls.Add(keep ? $"keep {mode}" : $"mode {mode}");
                if (!TvModes.Contains(mode)) return false;
                TvCurrent = mode;
                return true;
            }

            public TvMode? GetCurrentMode(string devicePath) => IsOn(devicePath) && !CurrentUnknown ? TvCurrent : null;

            public IReadOnlyList<TvMode> GetModes(string devicePath) => IsOn(devicePath) ? TvModes : [];

            private bool IsOn(string path) => Targets.Any(t => t.DevicePath == path && t.IsActive);
        }

        private sealed class FakeConfirmation : ITvSwitchConfirmation
        {
            public bool Answer = true, Throw;
            public readonly List<string?> Notes = new();
            public TimeSpan? Timeout;
            public Action? WhileAsking;

            public Task<bool> ConfirmAsync(string? note, TimeSpan timeout)
            {
                Notes.Add(note);
                Timeout = timeout;
                WhileAsking?.Invoke();
                if (Throw) throw new InvalidOperationException("window failed");
                return Task.FromResult(Answer);
            }
        }

        private readonly FakeTopology _topology = new();
        private readonly FakeConfirmation _confirm = new();
        private readonly TvSwitchSettingsTests.JsonMemoryStore _store = new();
        private readonly TvSwitchSettings _settings;
        private readonly List<string> _notices = new();
        private readonly TvSwitcher _switcher;

        public TvSwitcherTests()
        {
            _settings = new TvSwitchSettings(_store);
            _switcher = new TvSwitcher(_settings, _topology, _confirm, new ImmediateDispatcher(), TimeSpan.Zero);
            _switcher.Notice += _notices.Add;
            _switcher.Refresh();
        }

        private bool Active(string path) => _topology.Targets.Single(t => t.DevicePath == path).IsActive;

        [Fact]
        public void DetectsTheTv_WhenItIsTheOnlyScreenThatIsOff()
        {
            Assert.True(_switcher.TvAvailable);
            Assert.Equal("Samsung", _switcher.TvName);
            Assert.False(_switcher.OnTv);
            Assert.True(_switcher.CanSwitchToTv);
            Assert.False(_switcher.CanSwitchToMonitors);
            Assert.Equal(3, _switcher.Screens.Count);
        }

        [Fact]
        public async Task ToTv_OnlyTheTvOn_InTheChosenMode_MonitorsRemembered()
        {
            _settings.SetMode(new TvMode(3840, 2160, 120));

            var result = await _switcher.SwitchToTvAsync();

            Assert.True(result.Success);
            Assert.Null(result.Message);
            Assert.True(Active(Tv));
            Assert.False(Active(Left));
            Assert.False(Active(Right));
            Assert.Equal(new TvMode(3840, 2160, 120), _topology.TvCurrent);
            Assert.Equal(new[] { Left, Right }, _settings.MonitorDevicePaths);
            Assert.Equal(Tv, _settings.TvDevicePath);
            Assert.Equal("Samsung", _settings.TvName);
            Assert.True(_settings.OnTv);
            Assert.True(_switcher.OnTv);
            Assert.True(_switcher.CanSwitchToMonitors);
            Assert.Equal(TvSwitcher.ConfirmTime, _confirm.Timeout);
            Assert.Empty(_notices);
        }

        [Fact]
        public async Task ToTv_RecordsTheTvsRealModes_ForTheDropdowns()
        {
            Assert.False(_switcher.HasModesFromTv);
            Assert.Equal(TvSwitchPlanner.CommonModes, _switcher.ModeChoices);
            await _switcher.SwitchToTvAsync();
            Assert.True(_switcher.HasModesFromTv);
            Assert.Equal(new[] { new TvMode(3840, 2160, 120), new TvMode(3840, 2160, 60), new TvMode(1920, 1080, 60) }, _settings.KnownTvModes);
            Assert.Equal(_settings.KnownTvModes, _switcher.ModeChoices);
        }

        [Fact]
        public async Task ToTv_ModeAlreadyRight_IsNotSetAgain()
        {
            await _switcher.SwitchToTvAsync();
            Assert.DoesNotContain(_topology.Calls, c => c.StartsWith("mode"));
        }

        [Fact]
        public async Task ToTv_ModeRefused_FallsBackTo4K60_AndSaysSo()
        {
            _topology.TvCurrent = new TvMode(1920, 1080, 60); // what Windows remembered for "only the TV"
            _settings.SetMode(new TvMode(3840, 2160, 144));   // more than the cable can do

            var result = await _switcher.SwitchToTvAsync();

            Assert.True(result.Success);
            Assert.Equal(TvMode.Default, _topology.TvCurrent);
            Assert.Contains($"keep {TvMode.Default}", _topology.Calls);
            string note = "De tv kan 3840 × 2160 @ 144 Hz niet aan; hij staat nu op 3840 × 2160 @ 60 Hz.";
            Assert.Equal(note, result.Message);
            Assert.Equal(new[] { note }, _confirm.Notes);
            Assert.Equal(new[] { note }, _notices);
        }

        [Fact]
        public async Task ToTv_NotConfirmed_MonitorsComeBackOnTheirOwn()
        {
            _confirm.Answer = false;

            var result = await _switcher.SwitchToTvAsync();

            Assert.False(result.Success);
            Assert.Equal("Niet bevestigd: terug naar de monitoren.", result.Message);
            Assert.True(Active(Left));
            Assert.True(Active(Right));
            Assert.False(Active(Tv));
            Assert.False(_settings.OnTv);
            Assert.Contains(result.Message, _notices);
        }

        [Fact]
        public async Task ToTv_Refused_MonitorsStayOn_ShortMessage()
        {
            _topology.RefuseActivate = true;

            var result = await _switcher.SwitchToTvAsync();

            Assert.False(result.Success);
            Assert.Equal("Wisselen naar de tv lukte niet. Je monitoren blijven aan.", result.Message);
            Assert.True(Active(Left));
            Assert.False(_settings.OnTv);
            Assert.Empty(_confirm.Notes);
            Assert.False(_switcher.IsBusy);
        }

        [Fact]
        public async Task ToTv_NoTv_ShortMessage()
        {
            _topology.Targets.RemoveAll(t => t.DevicePath == Tv);
            _switcher.Refresh();

            Assert.False(_switcher.TvAvailable);
            Assert.False(_switcher.CanSwitchToTv);
            var result = await _switcher.SwitchToTvAsync();
            Assert.False(result.Success);
            Assert.StartsWith("Geen tv gevonden", result.Message);
            Assert.DoesNotContain(_topology.Calls, c => c.StartsWith("only"));
        }

        [Fact]
        public async Task ToTv_ChosenTvUnplugged_SaysSo()
        {
            _settings.SetTv(Tv, "Samsung");
            _topology.Targets.RemoveAll(t => t.DevicePath == Tv);

            var result = await _switcher.SwitchToTvAsync();
            Assert.Equal("Tv niet aangesloten. Sluit de tv aan en zet hem aan.", result.Message);
        }

        [Fact]
        public async Task ToTv_OnlyTheMonitorsThatWereOn_AreRemembered()
        {
            _topology.ActivateOnly(new[] { Left });
            _switcher.ChooseTv(Tv); // two screens are off now, so the TV has to be chosen
            _switcher.Refresh();

            await _switcher.SwitchToTvAsync();
            var back = await _switcher.SwitchToMonitorsAsync();

            Assert.True(back.Success);
            Assert.True(Active(Left));
            Assert.False(Active(Right)); // was off before, stays off
            Assert.False(Active(Tv));
        }

        [Fact]
        public async Task BackToMonitors_ExactlyTheOldSet_TvOff()
        {
            await _switcher.SwitchToTvAsync();

            var result = await _switcher.SwitchToMonitorsAsync();

            Assert.True(result.Success);
            Assert.Equal($"only {Left},{Right}", _topology.Calls.Last(c => c.StartsWith("only")));
            Assert.False(Active(Tv));
            Assert.False(_settings.OnTv);
            Assert.False(_switcher.OnTv);
            Assert.True(_switcher.CanSwitchToTv);
        }

        [Fact]
        public async Task BackToMonitors_Refused_EveryScreenOnRatherThanADarkDesk()
        {
            await _switcher.SwitchToTvAsync();
            _topology.RefuseActivate = true;

            var result = await _switcher.SwitchToMonitorsAsync();

            Assert.False(result.Success);
            Assert.Equal("Terug naar alleen de monitoren lukte niet; alle schermen staan nu aan.", result.Message);
            Assert.True(Active(Left) && Active(Right) && Active(Tv));
            Assert.False(_settings.OnTv);
        }

        [Fact]
        public async Task BackToMonitors_NothingWorks_PointsToWinP()
        {
            await _switcher.SwitchToTvAsync();
            _topology.RefuseActivate = _topology.RefuseExtend = true;

            var result = await _switcher.SwitchToMonitorsAsync();

            Assert.Equal("Terug naar de monitoren lukte niet. Gebruik Windows-toets + P.", result.Message);
            Assert.True(_settings.OnTv);
        }

        [Fact]
        public async Task Toggle_GoesEitherWay()
        {
            await _switcher.ToggleAsync();
            Assert.True(_switcher.OnTv);
            await _switcher.ToggleAsync();
            Assert.False(_switcher.OnTv);
        }

        [Fact]
        public async Task AFailingTopology_NeverThrows()
        {
            var switcher = new TvSwitcher(_settings, new ThrowingTopology(), _confirm, new ImmediateDispatcher(), TimeSpan.Zero);
            switcher.Refresh();
            Assert.Empty(switcher.Screens);

            _settings.SetTv("tv", "Samsung");
            var result = await switcher.SwitchToMonitorsAsync();
            Assert.False(result.Success);
        }

        [Fact]
        public void UnpluggingTheTvWhileOnIt_ClearsOnTv_AndAnnouncesIt()
        {
            _topology.ActivateOnly(new[] { Tv });
            _settings.SetTv(Tv, "Samsung");
            _settings.SetOnTv(true);
            _switcher.Refresh();
            int changes = 0;
            _switcher.StateChanged += () => changes++;

            // Windows brings the monitors back by itself when the TV goes.
            _topology.Targets = new() { new(Left, "LG", true, "DisplayPort"), new(Right, "LG", true, "DisplayPort") };
            _switcher.Refresh();

            Assert.False(_settings.OnTv);
            Assert.False(_switcher.TvAvailable);
            Assert.Equal("Samsung", _switcher.TvName); // remembered name
            Assert.True(changes > 0);
        }

        [Fact]
        public void StateChanged_NotRaisedWhenNothingChanged()
        {
            int changes = 0;
            _switcher.StateChanged += () => changes++;
            _switcher.Refresh();
            _switcher.Refresh();
            Assert.Equal(0, changes);

            _topology.Targets.RemoveAll(t => t.DevicePath == Tv); // TV unplugged
            _switcher.Refresh();
            Assert.Equal(1, changes);
        }

        [Fact]
        public void ChooseTvAndMode_AreSaved()
        {
            _switcher.ChooseTv(Right);
            Assert.Equal(Right, _settings.TvDevicePath);
            Assert.Equal("LG ULTRAGEAR", _settings.TvName);
            Assert.Equal(Right, _switcher.Tv!.DevicePath);

            _switcher.ChooseMode(new TvMode(1920, 1080, 120));
            Assert.Equal(new TvMode(1920, 1080, 120), _switcher.Mode);

            _switcher.ChooseTv(null);
            Assert.Equal(Tv, _switcher.Tv!.DevicePath); // automatic again
        }

        [Fact]
        public async Task ToTv_TheModeIsOnlyKeptAfterTheConfirmation()
        {
            var wanted = new TvMode(3840, 2160, 120);
            _settings.SetMode(wanted);
            _confirm.WhileAsking = () => Assert.DoesNotContain($"keep {wanted}", _topology.Calls);

            await _switcher.SwitchToTvAsync();

            Assert.Equal(new[] { $"mode {wanted}", $"keep {wanted}" }, _topology.Calls.Where(c => c.StartsWith("mode") || c.StartsWith("keep")));
        }

        [Fact]
        public async Task ToTv_NotConfirmed_TheModeIsNeverKept()
        {
            _settings.SetMode(new TvMode(3840, 2160, 120));
            _confirm.Answer = false;

            await _switcher.SwitchToTvAsync();

            Assert.DoesNotContain(_topology.Calls, c => c.StartsWith("keep"));
        }

        [Fact]
        public async Task ToTv_AwaitingConfirm_IsStoredWhileAsking_AndClearedAfterwards()
        {
            bool? whileAsking = null;
            _confirm.WhileAsking = () => whileAsking = new TvSwitchSettings(_store).AwaitingConfirm;

            await _switcher.SwitchToTvAsync();

            Assert.True(whileAsking);
            Assert.False(_settings.AwaitingConfirm);
        }

        [Fact]
        public async Task ToTv_NotConfirmed_AwaitingConfirmCleared()
        {
            _confirm.Answer = false;
            await _switcher.SwitchToTvAsync();
            Assert.False(_settings.AwaitingConfirm);
        }

        [Fact]
        public async Task ToTv_FailureAfterSwitching_MonitorsComeBack()
        {
            _confirm.Throw = true; // e.g. the "Beeld goed?" window could not be shown

            var result = await _switcher.SwitchToTvAsync();

            Assert.False(result.Success);
            Assert.True(Active(Left));
            Assert.True(Active(Right));
            Assert.False(Active(Tv));
            Assert.False(_settings.OnTv);
            Assert.False(_settings.AwaitingConfirm);
            Assert.False(_switcher.IsBusy);
        }

        [Fact]
        public async Task ToTv_ModeRefused_CurrentModeUnknown_SaysStandaardstand()
        {
            _topology.CurrentUnknown = true;
            _settings.SetMode(new TvMode(3840, 2160, 144));

            var result = await _switcher.SwitchToTvAsync();

            Assert.Equal("De tv kan 3840 × 2160 @ 144 Hz niet aan; hij staat op zijn standaardstand.", result.Message);
        }

        [Fact]
        public async Task ToTv_ChosenTvUnplugged_AMonitorThatIsOffIsNotTakenForTheTv()
        {
            _settings.SetTv(Tv, "Samsung");
            _topology.Targets.RemoveAll(t => t.DevicePath == Tv);
            _topology.ActivateOnly(new[] { Left });
            _topology.Calls.Clear();
            _switcher.Refresh();

            Assert.False(_switcher.TvAvailable);
            var result = await _switcher.SwitchToTvAsync();

            Assert.False(result.Success);
            Assert.Equal(Tv, _settings.TvDevicePath);
            Assert.Equal("Samsung", _settings.TvName);
            Assert.Empty(_topology.Calls);
        }

        [Fact]
        public async Task ChooseTv_IgnoredWhileOnTheTv()
        {
            await _switcher.SwitchToTvAsync();

            _switcher.ChooseTv(Left);

            Assert.Equal(Tv, _settings.TvDevicePath);
            Assert.True(_switcher.OnTv);
            Assert.True(_switcher.CanSwitchToMonitors);
        }

        [Fact]
        public async Task Restart_WhileOnTheTv_StillOnTv_AndBackToExactlyTheOldMonitors()
        {
            await _switcher.SwitchToTvAsync();

            var settings = new TvSwitchSettings(_store);
            var switcher = new TvSwitcher(settings, _topology, _confirm, new ImmediateDispatcher(), TimeSpan.Zero);
            switcher.Refresh();

            Assert.True(settings.OnTv);
            Assert.True(switcher.OnTv);
            Assert.True(switcher.CanSwitchToMonitors);
            var back = await switcher.SwitchToMonitorsAsync();
            Assert.True(back.Success);
            Assert.Equal($"only {Left},{Right}", _topology.Calls.Last());
        }

        [Fact]
        public async Task BackToMonitors_ARememberedMonitorThatIsGone_IsLeftOut()
        {
            await _switcher.SwitchToTvAsync();
            _topology.Targets.RemoveAll(t => t.DevicePath == Right);

            var back = await _switcher.SwitchToMonitorsAsync();

            Assert.True(back.Success);
            Assert.Equal($"only {Left}", _topology.Calls.Last(c => c.StartsWith("only")));
        }

        [Fact]
        public async Task Start_AfterAnUnconfirmedSwitch_GoesBackToTheMonitors()
        {
            _topology.ActivateOnly(new[] { Tv });
            _settings.SetTv(Tv, "Samsung");
            _settings.RememberMonitors(new[] { Left, Right });
            _settings.SetOnTv(true);
            _settings.SetAwaitingConfirm(true);

            using var switcher = new TvSwitcher(new TvSwitchSettings(_store), _topology, _confirm, new ImmediateDispatcher(), TimeSpan.Zero);
            switcher.Start();

            for (int i = 0; i < 200 && !Active(Left); i++) await Task.Delay(10);
            Assert.True(Active(Left) && Active(Right));
            Assert.False(Active(Tv));
            for (int i = 0; i < 200 && switcher.IsBusy; i++) await Task.Delay(10);
            Assert.False(new TvSwitchSettings(_store).AwaitingConfirm);
        }

        [Fact]
        public void Start_StaleAwaitingConfirmButNotOnTheTv_IsJustCleared()
        {
            _settings.SetAwaitingConfirm(true);

            using var switcher = new TvSwitcher(_settings, _topology, _confirm, new ImmediateDispatcher(), TimeSpan.Zero);
            switcher.Start();

            Assert.False(_settings.AwaitingConfirm);
            Assert.DoesNotContain(_topology.Calls, c => c.StartsWith("only"));
        }

        [Fact]
        public void BackToMonitorsIfUnconfirmed_WhileAsking_BringsTheMonitorsBackAtOnce()
        {
            _topology.ActivateOnly(new[] { Tv });
            _settings.SetTv(Tv, "Samsung");
            _settings.RememberMonitors(new[] { Left, Right });
            _settings.SetOnTv(true);
            _settings.SetAwaitingConfirm(true);
            _switcher.Refresh();

            _switcher.BackToMonitorsIfUnconfirmed();

            Assert.True(Active(Left) && Active(Right));
            Assert.False(Active(Tv));
            Assert.False(_settings.OnTv);
            Assert.False(_settings.AwaitingConfirm);
        }

        [Fact]
        public async Task BackToMonitorsIfUnconfirmed_ConfirmedSwitch_StaysOnTheTv()
        {
            await _switcher.SwitchToTvAsync();
            _topology.Calls.Clear();

            _switcher.BackToMonitorsIfUnconfirmed();

            Assert.Empty(_topology.Calls);
            Assert.True(Active(Tv));
        }

        [Fact]
        public void BackToMonitorsIfUnconfirmed_NeverThrows()
        {
            _settings.SetAwaitingConfirm(true);
            var switcher = new TvSwitcher(_settings, new ThrowingTopology(), _confirm, new ImmediateDispatcher(), TimeSpan.Zero);
            switcher.BackToMonitorsIfUnconfirmed();
        }

        [Fact]
        public void TvCandidates_ComeFromThePlanner()
        {
            Assert.Equal(new[] { Tv }, _switcher.TvCandidates.Select(t => t.DevicePath));
            Assert.Null(_switcher.ChosenTvPath);
            _switcher.ChooseTv(Tv);
            Assert.Equal(Tv, _switcher.ChosenTvPath);
        }

        [Fact]
        public async Task RefreshAsync_ReadsTheScreens()
        {
            _topology.Targets.RemoveAll(t => t.DevicePath == Tv);
            await _switcher.RefreshAsync();
            Assert.False(_switcher.TvAvailable);
        }

        private sealed class ThrowingTopology : IDisplayTopology
        {
            public IReadOnlyList<DisplayTarget> GetTargets() => throw new InvalidOperationException("boom");
            public bool ActivateOnly(IReadOnlyList<string> devicePaths) => throw new InvalidOperationException("boom");
            public bool ExtendAll() => throw new InvalidOperationException("boom");
            public bool SetMode(string devicePath, TvMode mode, bool keep) => throw new InvalidOperationException("boom");
            public TvMode? GetCurrentMode(string devicePath) => throw new InvalidOperationException("boom");
            public IReadOnlyList<TvMode> GetModes(string devicePath) => throw new InvalidOperationException("boom");
        }
    }
}
