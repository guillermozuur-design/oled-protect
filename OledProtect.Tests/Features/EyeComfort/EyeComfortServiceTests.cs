using Moq;
using OledProtect.Features.BrightnessSchedule.Services;
using OledProtect.Features.EyeComfort;
using OledProtect.Features.MonitorDimming.Services.Interfaces;
using OledProtect.Features.MonitorInformation.Models;
using OledProtect.Features.MonitorInformation.Services.Interfaces;
using OledProtect.Features.UserSettings.Models;
using OledProtect.Features.UserSettings.Services.Interfaces;
using OledProtect.Infrastructure.Hosting;
using OledProtect.Tests.Features.MonitorDimming.Services;
using static OledProtect.Tests.Features.EyeComfort.EyeComfortRig;

namespace OledProtect.Tests.Features.EyeComfort
{
    // One test (or more) per rule of docs/GEDRAG.md, against fakes: no real monitor is ever written to.
    public class EyeComfortServiceTests
    {
        private static readonly MonitorGains Neutral = new(50, 50, 50);
        private static readonly MonitorGains Warm60 = new(50, 42, 25);

        private static async Task<EyeComfortRig> StartedRig(Action<EyeComfortRig>? arrange = null)
        {
            var rig = new EyeComfortRig();
            rig.Settings.SetSoftTransition(false);
            arrange?.Invoke(rig);
            await rig.StartAsync();
            return rig;
        }

        // ===== Aan en uit =====

        [Fact]
        public async Task Rule01_OneClickOn_NextClickOff_AndTheRowHearsIt()
        {
            var rig = await StartedRig();
            int changes = 0;
            rig.Service.Changed += () => changes++;

            await rig.Service.SetEnabledAsync(true);
            Assert.True(rig.Service.IsEnabled);
            Assert.Equal(Warm60, rig.GainsOf(ScreenA));

            await rig.Service.SetEnabledAsync(false);
            Assert.False(rig.Service.IsEnabled);
            Assert.Equal(Neutral, rig.GainsOf(ScreenA));
            Assert.Equal(2, changes);
        }

        [Fact]
        public async Task Rule01_ToggleFlipsTheState()
        {
            var rig = await StartedRig();
            rig.Service.Toggle();
            Assert.True(rig.Service.IsEnabled);
            await rig.SettleAsync();
            rig.Service.Toggle();
            Assert.False(rig.Service.IsEnabled);
            await rig.SettleAsync();
            Assert.Equal(Neutral, rig.GainsOf(ScreenA));
        }

        [Fact]
        public async Task Rule02_EveryDdcScreenGetsBrightnessAndColour()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);

            Assert.Equal(Warm60, rig.GainsOf(ScreenA));
            Assert.Equal(Warm60, rig.GainsOf(ScreenB));
            Assert.Equal(35, rig.Dimming.LastFor(A));
            Assert.Equal(35, rig.Dimming.LastFor(B));
        }

        [Fact]
        public async Task Rule02_AScreenWhoseColourCannotBeReadIsSkipped()
        {
            var rig = await StartedRig(r => r.Colour.Panels.TryRemove(ScreenB, out _));
            await rig.Service.SetEnabledAsync(true);

            Assert.Equal(Warm60, rig.GainsOf(ScreenA));
            Assert.Empty(rig.Colour.WritesTo(ScreenB));
            Assert.Null(rig.Dimming.LastFor(B));
            Assert.Null(rig.Settings.GetOriginal(B));
        }

        [Fact]
        public async Task Rule03_Off_GivesBackTheExactColourFromBefore()
        {
            var rig = await StartedRig(r => r.Colour.Panels[ScreenB].Gains = new MonitorGains(48, 51, 47));
            await rig.Service.SetEnabledAsync(true);
            Assert.Equal(new MonitorGains(48, 43, 24), rig.GainsOf(ScreenB));

            await rig.Service.SetEnabledAsync(false);

            Assert.Equal(new MonitorGains(48, 51, 47), rig.GainsOf(ScreenB));
            Assert.Equal(Neutral, rig.GainsOf(ScreenA));
            Assert.Empty(rig.Settings.SavedScreenIds); // nothing left to put back
        }

        [Fact]
        public async Task Rule03_Off_GetsTheScheduleBrightness()
        {
            var rig = await StartedRig(r => r.Schedule.Set(true, [new BrightnessScheduleEntry { Start = "00:00", Brightness = 60 }]));
            await rig.Service.SetEnabledAsync(true);
            await rig.Service.SetEnabledAsync(false);
            Assert.Equal(60, rig.Dimming.LastFor(A));
        }

        [Fact]
        public async Task Rule03_Off_GetsTheLastManualBrightness()
        {
            var rig = await StartedRig();
            rig.Target.SetManual(80, TimeOnly.FromDateTime(rig.Now));
            await rig.Service.SetEnabledAsync(true);
            await rig.Service.SetEnabledAsync(false);
            Assert.Equal(80, rig.Dimming.LastFor(A));
        }

        [Fact]
        public async Task Rule03_Off_WithoutScheduleOrManual_GetsTheBrightnessFromBefore()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);
            await rig.Service.SetEnabledAsync(false);
            Assert.Equal(70, rig.Dimming.LastFor(A));
        }

        // ===== Uitzetten (rules 23-27, replacing 4 and 5) =====

        [Fact]
        public async Task Rule23_ShutdownOrQuitWhileOn_PutsTheNormalColourBack_AndSavesOff()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);

            await rig.Service.SwitchOffForExitAsync();

            Assert.Equal(Neutral, rig.GainsOf(ScreenA));
            Assert.Equal(Neutral, rig.GainsOf(ScreenB));
            Assert.Equal(70, rig.Dimming.LastFor(A));
            Assert.False(rig.Service.IsEnabled);
            Assert.False(new EyeComfortSettings(rig.Store).Enabled); // on disk
            Assert.Empty(rig.Settings.SavedScreenIds);
            Assert.Null(rig.Target.EyeComfortPercent); // a screen waking during the quit gets the normal level
        }

        [Fact]
        public async Task Rule23_OffIsSavedBeforeTheColourIsBack_SoAFastWindowsCannotLeaveItOn()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);
            rig.Colour.WriteTime = TimeSpan.FromMilliseconds(400); // slow DDC/CI

            var quitting = rig.Service.SwitchOffForExitAsync();
            await Task.Delay(100);
            Assert.False(new EyeComfortSettings(rig.Store).Enabled); // Windows may end the session right here
            await quitting;
            Assert.Equal(Neutral, rig.GainsOf(ScreenA));
        }

        [Fact]
        public void Rule23_EveryOrderlyQuit_SwitchesOogrustOff_AndASessionEndWaitsOnlyBriefly()
        {
            foreach (var reason in Enum.GetValues<QuitReason>())
                Assert.True(QuitPlan.For(reason).SwitchOffEyeComfort, reason.ToString());

            // Windows shows "apps are preventing shutdown" after about 5 s: all steps together stay below that, with
            // room for the DDC writes, and the Oogrust colour goes first so a slow TV switch cannot eat its time.
            var sessionEnd = QuitPlan.For(QuitReason.SessionEnding);
            Assert.InRange(sessionEnd.Budget, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4));
            Assert.Equal(QuitStep.EyeComfort, sessionEnd.Steps[0]);
            Assert.Equal(TimeSpan.FromSeconds(20), QuitPlan.For(QuitReason.Menu).Budget);
        }

        [Fact]
        public async Task Rule23_ShutdownWhileAlreadyOff_WritesNothing()
        {
            var rig = await StartedRig();
            await rig.Service.SwitchOffForExitAsync();
            Assert.Empty(rig.Colour.Writes);
            Assert.Empty(rig.Dimming.Calls);
        }

        [Fact]
        public async Task Rule23_QuitDuringAFade_StopsIt_PutsTheColourBack_AndLaterWorkWritesNothing()
        {
            var rig = new EyeComfortRig(new EyeComfortTiming(TimeSpan.Zero, TimeSpan.FromMilliseconds(300), Timeout.InfiniteTimeSpan));
            await rig.StartAsync();
            var fade = rig.Service.SetEnabledAsync(true); // soft: about 3 seconds
            await Task.Delay(500);

            var clock = System.Diagnostics.Stopwatch.StartNew();
            await rig.Service.SwitchOffForExitAsync();
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1.5), $"took {clock.Elapsed}");
            await fade;

            Assert.Equal(Neutral, rig.GainsOf(ScreenA));
            Assert.Equal(Neutral, rig.GainsOf(ScreenB));
            Assert.DoesNotContain(Warm60, rig.Colour.WritesTo(ScreenA)); // the fade never got there
            Assert.False(rig.Settings.Enabled);

            int writes = rig.Colour.Writes.Count;
            rig.Service.CheckNow();
            rig.Service.Toggle();
            rig.Settings.SetWarmth(100);
            await Task.Delay(100);
            await rig.SettleAsync();
            Assert.Equal(writes, rig.Colour.Writes.Count);
            Assert.Equal(Neutral, rig.GainsOf(ScreenA));
            Assert.False(rig.Settings.Enabled);
        }

        [Fact]
        public async Task Rule24_AfterAShutdownWhileOn_TheNextStartIsOff()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);
            await rig.Service.SwitchOffForExitAsync();

            var again = rig.Restart();
            await again.StartAsync();

            Assert.False(again.Service.IsEnabled);
            Assert.Equal(Neutral, again.GainsOf(ScreenA));
            Assert.Empty(again.Colour.Writes); // nothing left to do
        }

        [Fact]
        public async Task Rule24_EvenWhenSavedAsOn_AStartIsOff()
        {
            var store = new JsonStore();
            new EyeComfortSettings(store).SetEnabled(true); // e.g. saved by the previous version of the app
            var rig = new EyeComfortRig(store: store);

            await rig.StartAsync();

            Assert.False(rig.Service.IsEnabled);
            Assert.False(new EyeComfortSettings(store).Enabled);
            Assert.Empty(rig.Colour.Writes);
            Assert.Null(rig.Target.EyeComfortPercentFor(A));
        }

        [Fact]
        public void Rule24_TheBrightnessScheduleIsNotKeptAway_BeforeTheStart()
        {
            var rig = new EyeComfortRig();
            rig.Settings.SetEnabled(true); // on when the PC lost power
            rig.Settings.SaveOriginal(A, SavedScreen.From(Neutral, 70));

            _ = rig.Service; // created, not started yet: the brightness schedule may already run

            Assert.Null(rig.Target.EyeComfortPercentFor(A));
        }

        [Fact]
        public async Task Rule25_Crash_TheNextStartPutsTheNormalColourBack_AndIsOff()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);
            // The app dies here (crash, power gone): no exit restore. The monitors keep the warm colour.
            Assert.Equal(Warm60, rig.GainsOf(ScreenA));

            var again = rig.Restart();
            await again.StartAsync();

            Assert.False(again.Service.IsEnabled);
            Assert.Equal(Neutral, again.GainsOf(ScreenA));
            Assert.Equal(Neutral, again.GainsOf(ScreenB));
            Assert.Equal(70, again.Dimming.LastFor(A)); // the brightness from before Oogrust
            Assert.Empty(again.Settings.SavedScreenIds);
        }

        [Fact]
        public async Task Rule25_CrashWhileGoingOff_TheColourIsPutBackOnTheNextStart()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);
            new EyeComfortSettings(rig.Store).SetEnabled(false); // saved as off, but the screens never got their colour back

            var again = rig.Restart();
            await again.StartAsync();
            Assert.Equal(Neutral, again.GainsOf(ScreenA));
            Assert.Empty(again.Settings.SavedScreenIds);
        }

        [Fact]
        public async Task Rule25_AScreenAwayAtTheStart_GetsItsColourBackWhenItIsThere()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);

            var again = rig.Restart();
            var both = again.Screens.Current;
            again.Screens.Current = both.Where(s => s.HardwareId != B).ToList(); // still waking up
            await again.StartAsync();
            Assert.Equal(Warm60, again.GainsOf(ScreenB));

            again.Screens.Current = both;
            await TickAsync(again);
            Assert.Equal(Neutral, again.GainsOf(ScreenB));
            Assert.False(again.Service.IsEnabled);
        }

        [Fact]
        public async Task Rule26_StartInsideTheOnTimes_SwitchesOn()
        {
            var rig = await StartedRig();
            rig.Settings.SetSchedule(true, "21:00", "07:00", rig.Now); // 12:00: off
            await rig.Service.SwitchOffForExitAsync();

            var again = rig.Restart();
            again.Now = new DateTime(2026, 12, 1, 22, 0, 0);
            await again.StartAsync();

            Assert.True(again.Service.IsEnabled);
            Assert.Equal(Warm60, again.GainsOf(ScreenA));
            Assert.Equal(35, again.Target.EyeComfortPercentFor(A));

            again.Now = new DateTime(2026, 12, 2, 7, 0, 0); // and the end time still switches it off
            await TickAsync(again);
            Assert.False(again.Service.IsEnabled);
            Assert.Equal(Neutral, again.GainsOf(ScreenA));
        }

        [Fact]
        public async Task Rule26_StartInsideTheOnTimesAfterACrash_KeepsTheRealColourFromBefore()
        {
            var rig = await StartedRig(r => r.Now = new DateTime(2026, 12, 1, 22, 0, 0));
            rig.Settings.SetSchedule(true, "21:00", "07:00", rig.Now);
            await rig.SettleAsync();
            Assert.Equal(Warm60, rig.GainsOf(ScreenA));
            // Crash: the screens stay warm.

            var again = rig.Restart();
            again.Now = new DateTime(2026, 12, 1, 23, 0, 0);
            await again.StartAsync();
            Assert.True(again.Service.IsEnabled);
            Assert.Equal(Warm60, again.GainsOf(ScreenA)); // not warmed a second time

            await again.Service.SetEnabledAsync(false);
            Assert.Equal(Neutral, again.GainsOf(ScreenA));
        }

        [Fact]
        public async Task Rule26_StartOutsideTheOnTimes_OrWithTheScheduleOff_IsOff()
        {
            var rig = await StartedRig();
            rig.Settings.SetSchedule(true, "21:00", "07:00", rig.Now);
            await rig.Service.SwitchOffForExitAsync();

            var outside = rig.Restart();
            outside.Now = new DateTime(2026, 12, 2, 8, 0, 0);
            await outside.StartAsync();
            Assert.False(outside.Service.IsEnabled);

            outside.Settings.SetSchedule(false, "21:00", "07:00", outside.Now);
            await outside.Service.SwitchOffForExitAsync();
            var scheduleOff = outside.Restart();
            scheduleOff.Now = new DateTime(2026, 12, 2, 22, 0, 0);
            await scheduleOff.StartAsync();
            Assert.False(scheduleOff.Service.IsEnabled);
        }

        [Fact]
        public void Rule26_StartsOn_OnlyInsideTheWindow()
        {
            var start = new TimeOnly(21, 0);
            var end = new TimeOnly(7, 0);
            Assert.True(EyeComfortSchedule.StartsOn(new DateTime(2026, 12, 1, 22, 0, 0), start, end));
            Assert.True(EyeComfortSchedule.StartsOn(new DateTime(2026, 12, 1, 3, 0, 0), start, end));
            Assert.True(EyeComfortSchedule.StartsOn(new DateTime(2026, 12, 1, 21, 0, 0), start, end));
            Assert.False(EyeComfortSchedule.StartsOn(new DateTime(2026, 12, 1, 7, 0, 0), start, end));
            Assert.False(EyeComfortSchedule.StartsOn(new DateTime(2026, 12, 1, 12, 0, 0), start, end));
            Assert.False(EyeComfortSchedule.StartsOn(new DateTime(2026, 12, 1, 12, 0, 0), start, start)); // no window
        }

        [Fact]
        public async Task Rule27_ScreensGoingOffAndComingBack_LeaveOogrustOn()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);
            var both = rig.Screens.Current;

            rig.Screens.Current = []; // monitors powered off (or the PC in standby)
            rig.Now = rig.Now.AddHours(8);
            await TickAsync(rig);
            Assert.True(rig.Service.IsEnabled);

            rig.Screens.Current = both;
            await TickAsync(rig);
            Assert.True(rig.Service.IsEnabled);
            Assert.True(new EyeComfortSettings(rig.Store).Enabled);
            Assert.Equal(Warm60, rig.GainsOf(ScreenA));
            Assert.Contains(A, rig.Settings.SavedScreenIds); // still knows the colour to go back to
        }

        [Fact]
        public void Rule27_SleepIsNotAReasonToQuit()
        {
            // Only these end the app (and so switch Oogrust off); standby and screens powering off are not among them.
            Assert.Equal(["Menu", "SessionEnding", "AppExit"], Enum.GetNames<QuitReason>());
        }

        // ===== Instellingen =====

        [Fact]
        public void Rule06_07_09_10_Defaults()
        {
            var s = new EyeComfortSettings(new JsonStore());
            Assert.False(s.Enabled);
            Assert.Equal(60, s.Warmth);
            Assert.Equal(35, s.Brightness);
            Assert.False(s.ScheduleEnabled);
            Assert.Equal("21:00", s.Start);
            Assert.Equal("07:00", s.End);
            Assert.True(s.SoftTransition);
        }

        [Fact]
        public void Rule07_BrightnessStaysBetween5And100()
        {
            var s = new EyeComfortSettings();
            s.SetBrightness(1);
            Assert.Equal(5, s.Brightness);
            s.SetBrightness(140);
            Assert.Equal(100, s.Brightness);
            s.SetWarmth(-3);
            Assert.Equal(0, s.Warmth);
        }

        [Fact]
        public void Settings_AreSavedInEyecomfortJson_AndReadBack()
        {
            var store = new JsonStore();
            var s = new EyeComfortSettings(store);
            int changes = 0;
            s.Changed += () => changes++;
            s.SetEnabled(true);
            s.SetWarmth(80);
            s.SetBrightness(40);
            s.SetSchedule(true, "22:30", "6:15");
            s.SetSoftTransition(false);
            s.SaveOriginal(A, SavedScreen.From(new MonitorGains(48, 51, 47), 70));
            s.SetSchedule(true, "nonsense", "06:15"); // a broken time keeps the old one: nothing changes

            Assert.Contains("eyecomfort.json", store.Files.Keys);
            Assert.Equal(5, changes);
            var back = new EyeComfortSettings(store);
            Assert.True(back.Enabled);
            Assert.Equal(80, back.Warmth);
            Assert.Equal(40, back.Brightness);
            Assert.True(back.ScheduleEnabled);
            Assert.Equal("22:30", back.Start);
            Assert.Equal("06:15", back.End);
            Assert.False(back.SoftTransition);
            Assert.Equal(new MonitorGains(48, 51, 47), back.GetOriginal(A)!.Gains);
            Assert.Equal(70, back.GetOriginal(A)!.Brightness);
        }

        [Fact]
        public async Task Rule08_SliderMoveWhileOn_IsShownAfterHalfASecond()
        {
            var rig = new EyeComfortRig(new EyeComfortTiming(TimeSpan.FromMilliseconds(500), TimeSpan.Zero, Timeout.InfiniteTimeSpan));
            rig.Settings.SetSoftTransition(false);
            await rig.StartAsync();
            await rig.Service.SetEnabledAsync(true);

            rig.Settings.SetWarmth(100);
            rig.Settings.SetBrightness(50);
            await Task.Delay(150);
            Assert.Equal(Warm60, rig.GainsOf(ScreenA)); // not yet

            await Task.Delay(800);
            await rig.SettleAsync();
            Assert.Equal(new MonitorGains(50, 38, 10), rig.GainsOf(ScreenA));
            Assert.Equal(50, rig.Dimming.LastFor(A));
        }

        [Fact]
        public async Task Rule08_SliderMoveWhileOff_ChangesNothingOnTheScreens()
        {
            var rig = await StartedRig();
            rig.Settings.SetWarmth(100);
            await Task.Delay(100);
            await rig.SettleAsync();
            Assert.Empty(rig.Colour.Writes);
            Assert.Equal(Neutral, rig.GainsOf(ScreenA));
        }

        [Fact]
        public async Task Rule09_OnAtTheStartTime_OffAtTheEndTime()
        {
            var rig = await StartedRig(r => r.Now = new DateTime(2026, 12, 1, 20, 59, 0));
            rig.Settings.SetSchedule(true, "21:00", "07:00");
            Assert.False(rig.Service.IsEnabled); // 20:59: the window has not started

            rig.Now = new DateTime(2026, 12, 1, 21, 0, 0);
            await TickAsync(rig);
            Assert.True(rig.Service.IsEnabled);
            Assert.Equal(Warm60, rig.GainsOf(ScreenA));

            rig.Now = new DateTime(2026, 12, 2, 7, 0, 0); // across midnight
            await TickAsync(rig);
            Assert.False(rig.Service.IsEnabled);
            Assert.Equal(Neutral, rig.GainsOf(ScreenA));
        }

        [Fact]
        public async Task Rule09_AChangeByHandHoldsUntilTheNextEdge()
        {
            var rig = await StartedRig(r => r.Now = new DateTime(2026, 12, 1, 22, 0, 0));
            rig.Settings.SetSchedule(true, "21:00", "07:00");
            await rig.SettleAsync();
            Assert.True(rig.Service.IsEnabled); // switched on inside the window: on at once

            await rig.Service.SetEnabledAsync(false); // by hand
            rig.Now = new DateTime(2026, 12, 2, 3, 0, 0);
            await TickAsync(rig);
            Assert.False(rig.Service.IsEnabled); // still off: the hand wins until 07:00

            rig.Now = new DateTime(2026, 12, 2, 7, 0, 0);
            await TickAsync(rig);
            Assert.False(rig.Service.IsEnabled);

            await rig.Service.SetEnabledAsync(true); // by hand during the day
            rig.Now = new DateTime(2026, 12, 2, 12, 0, 0);
            await TickAsync(rig);
            Assert.True(rig.Service.IsEnabled);

            rig.Now = new DateTime(2026, 12, 2, 21, 0, 0);
            await TickAsync(rig);
            Assert.True(rig.Service.IsEnabled); // the start time keeps it on

            await rig.Service.SetEnabledAsync(false);
            rig.Now = new DateTime(2026, 12, 3, 7, 0, 0);
            await TickAsync(rig);
            Assert.False(rig.Service.IsEnabled);
        }

        [Fact]
        public async Task Rule09_ScheduleOff_DoesNothingAtTheTimes()
        {
            var rig = await StartedRig(r => r.Now = new DateTime(2026, 12, 1, 22, 0, 0));
            await TickAsync(rig);
            Assert.False(rig.Service.IsEnabled);
        }

        [Fact]
        public async Task Rule10_Soft_GoesInSmallSteps()
        {
            var rig = new EyeComfortRig();
            await rig.StartAsync();
            Assert.True(rig.Settings.SoftTransition);

            await rig.Service.SetEnabledAsync(true);

            var steps = rig.Colour.WritesTo(ScreenA);
            Assert.True(steps.Count >= 8, $"{steps.Count} steps");
            Assert.Equal(Warm60, steps[^1]);
            Assert.True(steps.Zip(steps.Skip(1)).All(p => p.Second.Blue <= p.First.Blue));
            var levels = rig.Dimming.Calls.Where(c => c.Id == A).Select(c => c.Percent).ToList();
            Assert.True(levels.Count >= 8);
            Assert.Equal(35, levels[^1]);
            Assert.All(rig.Dimming.Calls, c => Assert.False(c.Glide)); // the steps are Oogrust's own
        }

        [Fact]
        public async Task Rule10_NotSoft_IsOneStep()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);
            Assert.Equal(new[] { Warm60 }, rig.Colour.WritesTo(ScreenA));
            Assert.Single(rig.Dimming.Calls, c => c.Id == A);
        }

        // ===== Samen met wat er al is =====

        [Fact]
        public async Task Rule11_WhileOn_TheBrightnessScheduleStaysAway()
        {
            var settings = new Mock<IMonitorSettingsFileService>();
            settings.Setup(s => s.LoadSettings()).Returns(new List<MonitorSettings>());
            var monitors = new Mock<IMonitorInfoManager>();
            monitors.Setup(m => m.GetCurrentMonitorsAsync()).ReturnsAsync(new[]
            {
                new MonitorInfo { HardwareId = A, Capabilities = new DdcCiCapabilities(true, 100) }
            });
            var dimming = new Mock<IMonitorDimmingService>();
            dimming.Setup(d => d.SetScheduledBrightnessAsync(A, It.IsAny<int>())).ReturnsAsync(true);
            var schedule = new GlobalBrightnessSchedule();
            schedule.Set(true, [new BrightnessScheduleEntry { Start = "00:00", Brightness = 80 }]);
            var target = new BrightnessTarget(schedule);
            var service = new BrightnessScheduleService(settings.Object, monitors.Object, dimming.Object, schedule, target);

            target.SetEyeComfort(35);
            service.Reapply();
            await Task.Delay(300);
            dimming.Verify(d => d.SetScheduledBrightnessAsync(A, It.IsAny<int>()), Times.Never);

            target.SetEyeComfort(null); // off: the schedule counts again
            service.Reapply();
            for (int i = 0; i < 40 && dimming.Invocations.Count == 0; i++) await Task.Delay(25);
            dimming.Verify(d => d.SetScheduledBrightnessAsync(A, 80), Times.Once);
        }

        [Fact]
        public async Task Rule11_WhileOn_TheTargetIsTheOogrustBrightness_AfterwardsTheScheduleAgain()
        {
            var rig = await StartedRig(r => r.Schedule.Set(true, [new BrightnessScheduleEntry { Start = "00:00", Brightness = 60 }]));
            var now = TimeOnly.FromDateTime(rig.Now);
            Assert.Equal(60, rig.Target.Current(now));

            await rig.Service.SetEnabledAsync(true);
            Assert.Equal(35, rig.Target.Current(now));

            await rig.Service.SetEnabledAsync(false);
            Assert.Equal(60, rig.Target.Current(now));
        }

        [Fact]
        public async Task Rule12_WheelWhileOn_ChangesAndSavesTheOogrustBrightness()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);
            var wheel = new ManualBrightnessService(rig.Dimming, rig.Screens, rig.Target, rig.Service);

            Assert.Equal(35, wheel.Current);
            Assert.Equal(45, wheel.Turn(2));
            Assert.Equal(45, wheel.Current);
            Assert.Equal(45, rig.Settings.Brightness);
            Assert.Equal(45, new EyeComfortSettings(rig.Store).Brightness); // saved
            await Task.Delay(100);
            await rig.SettleAsync();
            Assert.Equal(45, rig.Dimming.LastFor(A));
            Assert.Null(rig.Target.Normal(TimeOnly.FromDateTime(rig.Now))); // the normal brightness is untouched
        }

        [Fact]
        public async Task Rule12_WheelWhileOff_WorksAsBefore()
        {
            var rig = await StartedRig();
            var wheel = new ManualBrightnessService(rig.Dimming, rig.Screens, rig.Target, rig.Service);

            Assert.Equal(100, wheel.Current);
            Assert.Equal(90, wheel.Turn(-2));
            Assert.Equal(90, rig.Target.Normal(TimeOnly.FromDateTime(rig.Now)));
            Assert.Equal(35, rig.Settings.Brightness);
        }

        [Fact]
        public async Task Rule13_AScreenWakingWhileOn_ComesBackAtTheOogrustBrightness()
        {
            var schedule = new GlobalBrightnessSchedule();
            var target = new BrightnessTarget(schedule);
            var rig = new DimmingRig(brightnessOverride: target);
            rig.Saved.Seed(DimmingRig.Oled, 204); // dimmed from 80 % (of 255)

            target.SetEyeComfort(35);
            await rig.Service.UndimMonitorAsync(DimmingRig.Oled);

            Assert.Equal(89u, rig.OledPanel.Level); // 35 % of 255
        }

        [Fact]
        public async Task Rule13_AScreenWakingWhileOff_ComesBackAtItsOwnLevel()
        {
            var target = new BrightnessTarget(new GlobalBrightnessSchedule());
            var rig = new DimmingRig(brightnessOverride: target);
            rig.Saved.Seed(DimmingRig.Oled, 204);

            await rig.Service.UndimMonitorAsync(DimmingRig.Oled);

            Assert.Equal(204u, rig.OledPanel.Level);
        }

        [Fact]
        public async Task Rule13_ADimmedScreen_KeepsItsRealBrightnessAsTheOneFromBefore()
        {
            var rig = await StartedRig(r =>
            {
                r.Colour.Panels[ScreenA].Brightness = 0; // dark at the moment
                r.Dimming.Dimmed[A] = 70;               // it wakes to 70
            });
            await rig.Service.SetEnabledAsync(true);
            Assert.Equal(70, rig.Settings.GetOriginal(A)!.Brightness);
        }

        [Fact]
        public async Task Rule14_AColourChangedInTheMonitorMenuWhileOn_IsReplacedByTheOneFromBefore()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);
            rig.Colour.Panels[ScreenA].Gains = new MonitorGains(40, 30, 20); // done in the monitor's own menu

            rig.Settings.SetWarmth(80); // and a re-apply does not take it for the original either
            await Task.Delay(100);
            await rig.SettleAsync();
            await rig.Service.SetEnabledAsync(false);

            Assert.Equal(Neutral, rig.GainsOf(ScreenA));
        }

        [Fact]
        public async Task Rule16_TheTvGetsNoOogrust()
        {
            var rig = await StartedRig(r => r.Colour.Panels[ScreenTv] = new FakePanel(Neutral, 50));
            await rig.Service.SetEnabledAsync(true);

            Assert.Empty(rig.Colour.WritesTo(ScreenTv));
            Assert.DoesNotContain(rig.Colour.Reads, d => d == ScreenTv);
            Assert.Null(rig.Dimming.LastFor(Tv));
        }

        [Fact]
        public async Task NewScreenWhileOn_GetsOogrustOnTheNextCheck()
        {
            var rig = await StartedRig();
            var both = rig.Screens.Current;
            rig.Screens.Current = both.Where(s => s.HardwareId != B).ToList();
            await rig.Service.SetEnabledAsync(true);
            Assert.Equal(Neutral, rig.GainsOf(ScreenB));

            rig.Screens.Current = both;
            await TickAsync(rig);
            Assert.Equal(Warm60, rig.GainsOf(ScreenB));
        }

        // ===== Found in review: retries, fades that are interrupted, the screens Oogrust looks after =====

        [Fact]
        public async Task Rule03_AScreenAwayWhenGoingOff_GetsItsColourBackOnALaterCheck()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);
            var both = rig.Screens.Current;
            rig.Screens.Current = both.Where(s => s.HardwareId != B).ToList(); // on the TV, or switched off

            await rig.Service.SetEnabledAsync(false);
            Assert.Equal(Warm60, rig.GainsOf(ScreenB));
            Assert.Contains(B, rig.Settings.SavedScreenIds);

            rig.Screens.Current = both;
            await TickAsync(rig);
            Assert.Equal(Neutral, rig.GainsOf(ScreenB));
            Assert.Empty(rig.Settings.SavedScreenIds);
        }

        [Fact]
        public async Task Rule03_AColourWriteThatFailsWhenGoingOff_IsTriedAgain()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);
            rig.Colour.Refusing[ScreenB] = true;

            await rig.Service.SetEnabledAsync(false);
            Assert.Equal(Warm60, rig.GainsOf(ScreenB));
            Assert.Equal(Neutral, rig.GainsOf(ScreenA));

            rig.Colour.Refusing.Clear();
            await TickAsync(rig);
            Assert.Equal(Neutral, rig.GainsOf(ScreenB));
            Assert.Empty(rig.Settings.SavedScreenIds);
        }

        [Fact]
        public async Task Rule03_Off_WithNothingKnownAboutTheBrightness_GoesToFullBrightness()
        {
            var rig = await StartedRig(r => r.Colour.Panels[ScreenA].Brightness = null);
            await rig.Service.SetEnabledAsync(true);
            Assert.Null(rig.Settings.GetOriginal(A)!.Brightness);

            await rig.Service.SetEnabledAsync(false);
            Assert.Equal(100, rig.Dimming.LastFor(A)); // not left at the Oogrust 35
        }

        [Fact]
        public async Task Rule02_AScreenThatDoesNotAnswerAtFirst_GetsOogrustOnALaterCheck()
        {
            var rig = await StartedRig(r => r.Colour.Silent[ScreenB] = true); // asleep, or still starting up
            await rig.Service.SetEnabledAsync(true);
            Assert.Equal(Neutral, rig.GainsOf(ScreenB));

            rig.Colour.Silent.Clear();
            await TickAsync(rig);
            Assert.Equal(Warm60, rig.GainsOf(ScreenB));
            Assert.Equal(35, rig.Dimming.LastFor(B));
        }

        [Fact]
        public async Task Rule02_ABrightnessThatDidNotLand_IsTriedAgain()
        {
            var rig = await StartedRig(r => r.Dimming.Refusing[A] = true);
            await rig.Service.SetEnabledAsync(true);
            int tries = rig.Dimming.Calls.Count(c => c.Id == A);

            rig.Dimming.Refusing.Clear();
            await TickAsync(rig);
            Assert.True(rig.Dimming.Calls.Count(c => c.Id == A) > tries);
            Assert.Equal(35, rig.Dimming.LastFor(A));
        }

        [Fact]
        public async Task ColourReadsAndWrites_GoThroughThePanelsQueue()
        {
            var rig = await StartedRig();
            await rig.Service.SetEnabledAsync(true);
            Assert.Equal(rig.Colour.Reads.Count + rig.Colour.Writes.Count, rig.Dimming.PanelWork.Count);
            Assert.Contains(A, rig.Dimming.PanelWork);
            Assert.Contains(B, rig.Dimming.PanelWork);
        }

        [Fact]
        public async Task Rule10_Soft_TakesAboutThreeSeconds_EvenWithSlowDdcWrites()
        {
            var rig = new EyeComfortRig(new EyeComfortTiming(TimeSpan.Zero, EyeComfortFade.SoftStepDelay, Timeout.InfiniteTimeSpan));
            await rig.StartAsync();
            rig.Colour.WriteTime = TimeSpan.FromMilliseconds(50);
            rig.Dimming.WriteTime = TimeSpan.FromMilliseconds(50);

            var clock = System.Diagnostics.Stopwatch.StartNew();
            await rig.Service.SetEnabledAsync(true);

            Assert.InRange(clock.Elapsed.TotalSeconds, 2.5, 4.0);
            Assert.Equal(Warm60, rig.GainsOf(ScreenA));
        }

        [Fact]
        public async Task Rule10_ASwitchDuringAFade_StopsIt_AndGoesBackFromWhereItGot()
        {
            var rig = new EyeComfortRig(new EyeComfortTiming(TimeSpan.Zero, TimeSpan.FromMilliseconds(200), Timeout.InfiniteTimeSpan));
            await rig.StartAsync();
            var on = rig.Service.SetEnabledAsync(true); // soft: about 2 seconds at this step time
            await Task.Delay(500);

            var clock = System.Diagnostics.Stopwatch.StartNew();
            await rig.Service.SetEnabledAsync(false);
            await on;

            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"took {clock.Elapsed}"); // not first all the way warm
            Assert.DoesNotContain(Warm60, rig.Colour.WritesTo(ScreenA));
            Assert.Equal(Neutral, rig.GainsOf(ScreenA));
            Assert.Empty(rig.Settings.SavedScreenIds);
        }

        [Fact]
        public async Task Rule10_QuickTogglesDoNotPileUpFades()
        {
            var rig = new EyeComfortRig(new EyeComfortTiming(TimeSpan.Zero, TimeSpan.FromMilliseconds(100), Timeout.InfiniteTimeSpan));
            await rig.StartAsync();

            var clock = System.Diagnostics.Stopwatch.StartNew();
            _ = rig.Service.SetEnabledAsync(true);
            _ = rig.Service.SetEnabledAsync(false);
            _ = rig.Service.SetEnabledAsync(true);
            _ = rig.Service.SetEnabledAsync(false);
            await rig.Service.SetEnabledAsync(true);

            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2.5), $"took {clock.Elapsed}"); // five full fades would be 4.5 s
            Assert.Equal(Warm60, rig.GainsOf(ScreenA));
        }

        [Fact]
        public async Task Rule09_ChangingATime_SwitchesNothing_AndAChoiceByHandStays()
        {
            var rig = await StartedRig(r => r.Now = new DateTime(2026, 12, 1, 23, 0, 0));
            rig.Settings.SetSchedule(true, "21:00", "07:00", rig.Now);
            await rig.SettleAsync();
            Assert.True(rig.Service.IsEnabled); // switched on inside the window

            // Typing 21:00 -> 22:00 passes "2:00", which is a valid time too: nothing may switch.
            rig.Settings.SetSchedule(true, "2:00", "07:00", rig.Now);
            await TickAsync(rig);
            Assert.True(rig.Service.IsEnabled);
            rig.Settings.SetSchedule(true, "22:00", "07:00", rig.Now);
            await TickAsync(rig);
            Assert.True(rig.Service.IsEnabled);

            await rig.Service.SetEnabledAsync(false); // by hand
            rig.Settings.SetSchedule(true, "22:00", "06:30", rig.Now);
            await TickAsync(rig);
            Assert.False(rig.Service.IsEnabled); // stays off until the next start or end time

            rig.Now = new DateTime(2026, 12, 2, 22, 0, 0);
            await TickAsync(rig);
            Assert.True(rig.Service.IsEnabled); // the next start time
        }

        [Fact]
        public async Task Rule09_AStartAfterAMissedEndTime_IsOff()
        {
            var rig = await StartedRig(r => r.Now = new DateTime(2026, 12, 1, 22, 0, 0));
            rig.Settings.SetSchedule(true, "21:00", "07:00", rig.Now);
            await rig.SettleAsync();
            Assert.True(rig.Service.IsEnabled);
            // The app crashes at night (the screens stay warm) and is started again at 08:00.

            var again = rig.Restart();
            again.Now = new DateTime(2026, 12, 2, 8, 0, 0);
            await again.StartAsync();

            Assert.False(again.Service.IsEnabled);
            Assert.Equal(Neutral, again.GainsOf(ScreenA));
            Assert.Empty(again.Settings.SavedScreenIds);
        }

        [Fact]
        public void Rule09_Settings_OnlySwitchingTheScheduleOnForgetsTheHandledEdge()
        {
            var s = new EyeComfortSettings();
            var now = new DateTime(2026, 12, 1, 23, 0, 0);

            s.SetSchedule(true, "21:00", "07:00", now);
            Assert.Null(s.LastScheduleEdge); // switched on: the current state applies at once

            s.SetSchedule(true, "22:00", "07:00", now);
            Assert.Equal(new DateTime(2026, 12, 1, 22, 0, 0), s.LastScheduleEdge); // a new time: its latest edge counts as handled

            s.SetSchedule(false, "22:00", "07:00", now);
            Assert.Equal(new DateTime(2026, 12, 1, 22, 0, 0), s.LastScheduleEdge);
        }

        [Fact]
        public void Rule11_26_TheBrightnessScheduleIsToldToKeepAway_AsSoonAsOogrustExists()
        {
            var rig = new EyeComfortRig { Now = new DateTime(2026, 12, 1, 22, 0, 0) };
            rig.Settings.SetSchedule(true, "21:00", "07:00", rig.Now); // a start inside the on-times
            rig.Settings.SaveOriginal(A, SavedScreen.From(Neutral, 70));

            _ = rig.Service; // created, not started yet: the brightness schedule may already run

            Assert.Equal(35, rig.Target.EyeComfortPercentFor(A));
        }

        [Fact]
        public async Task Rule11_13_OnlyTheScreensOogrustChanged_GetItsBrightness()
        {
            var rig = await StartedRig(r => r.Colour.Silent[ScreenB] = true); // B: no colour control
            await rig.Service.SetEnabledAsync(true);

            Assert.Equal(35, rig.Target.EyeComfortPercentFor(A));
            Assert.Null(rig.Target.EyeComfortPercentFor(B)); // B keeps the schedule and wakes to its own level
            Assert.Null(rig.Target.EyeComfortPercentFor(Tv));

            await rig.Service.SetEnabledAsync(false);
            Assert.Null(rig.Target.EyeComfortPercentFor(A));
        }

        [Fact]
        public async Task Rule11_WhileOn_TheScheduleStillServesTheScreensOogrustLeavesAlone()
        {
            var settings = new Mock<IMonitorSettingsFileService>();
            settings.Setup(s => s.LoadSettings()).Returns(new List<MonitorSettings>());
            var monitors = new Mock<IMonitorInfoManager>();
            monitors.Setup(m => m.GetCurrentMonitorsAsync()).ReturnsAsync(new[]
            {
                new MonitorInfo { HardwareId = A, Capabilities = new DdcCiCapabilities(true, 100) },
                new MonitorInfo { HardwareId = B, Capabilities = new DdcCiCapabilities(true, 100) },
            });
            var dimming = new Mock<IMonitorDimmingService>();
            dimming.Setup(d => d.SetScheduledBrightnessAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
            var schedule = new GlobalBrightnessSchedule();
            schedule.Set(true, [new BrightnessScheduleEntry { Start = "00:00", Brightness = 80 }]);
            var target = new BrightnessTarget(schedule);
            var service = new BrightnessScheduleService(settings.Object, monitors.Object, dimming.Object, schedule, target);

            target.SetEyeComfort(35, id => id == A); // Oogrust looks after A only
            service.Reapply();
            for (int i = 0; i < 40 && dimming.Invocations.Count == 0; i++) await Task.Delay(25);
            await Task.Delay(100);

            dimming.Verify(d => d.SetScheduledBrightnessAsync(B, 80), Times.Once);
            dimming.Verify(d => d.SetScheduledBrightnessAsync(A, It.IsAny<int>()), Times.Never);
        }

        [Fact]
        public async Task Rule13_AScreenOogrustLeavesAlone_WakesToItsOwnLevel()
        {
            var target = new BrightnessTarget(new GlobalBrightnessSchedule());
            var rig = new DimmingRig(brightnessOverride: target);
            rig.Saved.Seed(DimmingRig.Oled, 204);

            target.SetEyeComfort(35, id => id != DimmingRig.Oled);
            await rig.Service.UndimMonitorAsync(DimmingRig.Oled);

            Assert.Equal(204u, rig.OledPanel.Level);
        }

        [Fact]
        public async Task Rule16_TheTvChosenForTheSwitch_GetsNoOogrust_EvenWhenItAnswersOverDdc()
        {
            const string tvId = @"MONITOR\SAM7366\{4d36e96e-e325-11ce-bfc1-08002be10318}\0003";
            var rig = await StartedRig(r =>
            {
                r.Screens.Current = r.Screens.Current
                    .Where(s => s.HardwareId != Tv)
                    .Append(new MonitorInfo { HardwareId = tvId, DeviceName = ScreenTv, Capabilities = new DdcCiCapabilities(true, 100) })
                    .ToList();
                r.Colour.Panels[ScreenTv] = new FakePanel(Neutral, 50);
                r.TvSettings.SetTv(@"\\?\DISPLAY#SAM7366#5&1a2b3c&0&UID4353#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}", "Samsung");
            });
            await rig.Service.SetEnabledAsync(true);

            Assert.Equal(Warm60, rig.GainsOf(ScreenA));
            Assert.Empty(rig.Colour.WritesTo(ScreenTv));
            Assert.DoesNotContain(rig.Colour.Reads, d => d == ScreenTv);
            Assert.Null(rig.Dimming.LastFor(tvId));
            Assert.Null(rig.Target.EyeComfortPercentFor(tvId));
        }

        // The 30-second timer is off in tests; this stands in for one of its ticks.
        private static async Task TickAsync(EyeComfortRig rig)
        {
            rig.Service.CheckNow();
            await Task.Delay(50);
            await rig.SettleAsync();
        }
    }
}
