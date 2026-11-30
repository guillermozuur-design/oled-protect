using OledProtect.Features.TvSwitch;

namespace OledProtect.Tests.Features.TvSwitch
{
    public class TvSwitchPlannerTests
    {
        private static readonly DisplayTarget LgLeft = new(@"\\?\DISPLAY#GSM1#left", "LG ULTRAGEAR", true, "DisplayPort");
        private static readonly DisplayTarget LgRight = new(@"\\?\DISPLAY#GSM2#right", "LG ULTRAGEAR", true, "DisplayPort");
        private static readonly DisplayTarget TvOff = new(@"\\?\DISPLAY#SAM1#tv", "Samsung", false, "HDMI");
        private static readonly DisplayTarget TvOn = TvOff with { IsActive = true };

        private static DisplayTarget Off(DisplayTarget t) => t with { IsActive = false };

        [Fact]
        public void FindTv_UsesTheConfiguredScreen_EvenWhenItIsOn()
        {
            var targets = new[] { LgLeft, LgRight, TvOn };
            Assert.Equal(TvOn, TvSwitchPlanner.FindTv(targets, TvOn.DevicePath));
        }

        [Fact]
        public void FindTv_IgnoresCaseOfTheDevicePath()
        {
            var targets = new[] { LgLeft, TvOff };
            Assert.Equal(TvOff, TvSwitchPlanner.FindTv(targets, TvOff.DevicePath.ToUpperInvariant()));
        }

        [Fact]
        public void FindTv_WithoutChoice_TheOnlyScreenThatIsOff()
        {
            Assert.Equal(TvOff, TvSwitchPlanner.FindTv(new[] { LgLeft, LgRight, TvOff }, null));
        }

        [Fact]
        public void FindTv_ConfiguredButUnplugged_IsUnknown_EvenWithOneScreenOff()
        {
            // The configured TV is not plugged in and a monitor happens to be off: that monitor is not the TV.
            Assert.Null(TvSwitchPlanner.FindTv(new[] { LgLeft, TvOff }, @"\\?\DISPLAY#OTHER#x"));
        }

        [Fact]
        public void FindTv_UnknownWhenNoneOrSeveralAreOff()
        {
            Assert.Null(TvSwitchPlanner.FindTv(new[] { LgLeft, LgRight }, null));                 // TV not plugged in
            Assert.Null(TvSwitchPlanner.FindTv(new[] { LgLeft, Off(LgRight), TvOff }, null));     // two candidates
            Assert.Null(TvSwitchPlanner.FindTv(Array.Empty<DisplayTarget>(), "  "));
        }

        [Fact]
        public void TvCandidates_TheScreensThatAreOff_PlusTheCurrentTv()
        {
            var targets = new[] { LgLeft, LgRight, TvOff };
            Assert.Equal(new[] { TvOff }, TvSwitchPlanner.TvCandidates(targets, TvOff, null));

            var extended = new[] { LgLeft, LgRight, TvOn };
            Assert.Equal(new[] { TvOn }, TvSwitchPlanner.TvCandidates(extended, TvOn, TvOn.DevicePath));
        }

        [Fact]
        public void TvCandidates_ChosenTvUnplugged_NoMonitorThatIsOnCanBePicked()
        {
            var targets = new[] { LgLeft, LgRight };
            Assert.Empty(TvSwitchPlanner.TvCandidates(targets, null, TvOff.DevicePath));
        }

        [Fact]
        public void TvCandidates_NothingChosenAndEverythingOn_AllScreens()
        {
            // Windows extended to the new TV by itself: it has to be picked once by hand.
            var targets = new[] { LgLeft, LgRight, TvOn };
            Assert.Equal(targets, TvSwitchPlanner.TvCandidates(targets, null, null));
        }

        [Fact]
        public void IsOnTv_OnlyWhenTheTvIsTheOnlyActiveScreen()
        {
            Assert.True(TvSwitchPlanner.IsOnTv(new[] { Off(LgLeft), Off(LgRight), TvOn }, TvOn));
            Assert.False(TvSwitchPlanner.IsOnTv(new[] { LgLeft, Off(LgRight), TvOn }, TvOn));    // extended with a monitor
            Assert.False(TvSwitchPlanner.IsOnTv(new[] { LgLeft, LgRight, TvOff }, TvOff));
            Assert.False(TvSwitchPlanner.IsOnTv(new[] { Off(LgLeft), TvOn }, null));
        }

        [Fact]
        public void MonitorsToRemember_AreTheActiveScreensApartFromTheTv()
        {
            var remember = TvSwitchPlanner.MonitorsToRemember(new[] { LgLeft, Off(LgRight), TvOn }, TvOn);
            Assert.Equal(new[] { LgLeft.DevicePath }, remember);
        }

        [Fact]
        public void MonitorsToRestore_TheRememberedOnesThatAreStillThere()
        {
            var targets = new[] { Off(LgLeft), Off(LgRight), TvOn };
            var restore = TvSwitchPlanner.MonitorsToRestore(targets, new[] { LgRight.DevicePath, @"\\?\DISPLAY#GONE#x" }, TvOn);
            Assert.Equal(new[] { LgRight.DevicePath }, restore);
        }

        [Fact]
        public void MonitorsToRestore_NeverTheTv_AndNoDuplicates()
        {
            var targets = new[] { Off(LgLeft), TvOn };
            var restore = TvSwitchPlanner.MonitorsToRestore(targets,
                new[] { LgLeft.DevicePath, LgLeft.DevicePath.ToUpperInvariant(), TvOn.DevicePath }, TvOn);
            Assert.Equal(new[] { LgLeft.DevicePath }, restore);
        }

        [Fact]
        public void MonitorsToRestore_NothingRemembered_EveryScreenButTheTv()
        {
            var targets = new[] { Off(LgLeft), Off(LgRight), TvOn };
            Assert.Equal(new[] { LgLeft.DevicePath, LgRight.DevicePath }, TvSwitchPlanner.MonitorsToRestore(targets, Array.Empty<string>(), TvOn));
            Assert.Equal(new[] { LgLeft.DevicePath, LgRight.DevicePath },
                TvSwitchPlanner.MonitorsToRestore(targets, new[] { @"\\?\DISPLAY#GONE#x" }, TvOn));
        }

        [Fact]
        public void CanSwitchToTv_NeedsATvThatIsNotAlreadyTheOnlyScreen()
        {
            Assert.True(TvSwitchPlanner.CanSwitchToTv(new[] { LgLeft, LgRight, TvOff }, TvOff));
            Assert.True(TvSwitchPlanner.CanSwitchToTv(new[] { LgLeft, TvOn }, TvOn)); // extended: still one click to "only the TV"
            Assert.False(TvSwitchPlanner.CanSwitchToTv(new[] { Off(LgLeft), TvOn }, TvOn));
            Assert.False(TvSwitchPlanner.CanSwitchToTv(new[] { LgLeft, LgRight }, null));
        }

        [Fact]
        public void CanSwitchToMonitors_OnlyOnTheTvWithAMonitorToGoBackTo()
        {
            Assert.True(TvSwitchPlanner.CanSwitchToMonitors(new[] { Off(LgLeft), TvOn }, TvOn, Array.Empty<string>()));
            Assert.False(TvSwitchPlanner.CanSwitchToMonitors(new[] { TvOn }, TvOn, new[] { LgLeft.DevicePath }));
            Assert.False(TvSwitchPlanner.CanSwitchToMonitors(new[] { LgLeft, TvOff }, TvOff, new[] { LgLeft.DevicePath }));
        }

        [Fact]
        public void ModeChoices_CommonListUntilTheTvReportedItsModes()
        {
            Assert.Equal(TvSwitchPlanner.CommonModes, TvSwitchPlanner.ModeChoices(null));
            Assert.Equal(TvSwitchPlanner.CommonModes, TvSwitchPlanner.ModeChoices(new[] { new TvMode(640, 480, 60) }));
            Assert.Contains(TvMode.Default, TvSwitchPlanner.CommonModes);

            var known = new[] { new TvMode(1920, 1080, 60), new TvMode(3840, 2160, 60) };
            Assert.Equal(new[] { new TvMode(3840, 2160, 60), new TvMode(1920, 1080, 60) }, TvSwitchPlanner.ModeChoices(known));
        }

        [Fact]
        public void ChoicesWith_AddsTheChosenModeOnlyWhenItIsMissing()
        {
            var known = new[] { new TvMode(3840, 2160, 60), new TvMode(1920, 1080, 60) };
            Assert.Same(known, TvSwitchPlanner.ChoicesWith(known, new TvMode(1920, 1080, 60)));
            Assert.Equal(new[] { new TvMode(3840, 2160, 144), new TvMode(3840, 2160, 60), new TvMode(1920, 1080, 60) },
                         TvSwitchPlanner.ChoicesWith(known, new TvMode(3840, 2160, 144)));
            Assert.Equal(new[] { 144, 60 }, TvSwitchPlanner.RefreshRates(TvSwitchPlanner.ChoicesWith(known, new TvMode(3840, 2160, 144)), 3840, 2160));
        }

        [Fact]
        public void CommonModes_AreTheAgreedList()
        {
            Assert.Equal(new[]
            {
                new TvMode(3840, 2160, 60), new TvMode(3840, 2160, 120), new TvMode(3840, 2160, 144),
                new TvMode(2560, 1440, 60), new TvMode(2560, 1440, 120),
                new TvMode(1920, 1080, 60), new TvMode(1920, 1080, 120),
            }, TvSwitchPlanner.CommonModes);
        }

        [Fact]
        public void UsefulModes_DropsDuplicatesTinyAndSlowModes_SortsLargestAndFastestFirst()
        {
            var raw = new[]
            {
                new TvMode(1920, 1080, 60), new TvMode(3840, 2160, 30), new TvMode(3840, 2160, 60), new TvMode(3840, 2160, 60),
                new TvMode(800, 600, 60), new TvMode(1920, 1080, 24), new TvMode(3840, 2160, 120), new TvMode(1280, 720, 50),
            };
            Assert.Equal(new[]
            {
                new TvMode(3840, 2160, 120), new TvMode(3840, 2160, 60), new TvMode(1920, 1080, 60), new TvMode(1280, 720, 50),
            }, TvSwitchPlanner.UsefulModes(raw));
        }

        [Fact]
        public void Resolutions_AndRefreshRates_ForTheTwoDropdowns()
        {
            var choices = TvSwitchPlanner.CommonModes;
            Assert.Equal(new[] { "3840 × 2160", "2560 × 1440", "1920 × 1080" }, TvSwitchPlanner.Resolutions(choices).Select(m => m.ResolutionText));
            Assert.Equal(new[] { 144, 120, 60 }, TvSwitchPlanner.RefreshRates(choices, 3840, 2160));
            Assert.Equal(new[] { 120, 60 }, TvSwitchPlanner.RefreshRates(choices, 1920, 1080));
            Assert.Empty(TvSwitchPlanner.RefreshRates(choices, 1024, 768));
        }

        [Fact]
        public void ModeFor_KeepsTheHzWhenPossible_Else60_ElseTheHighest()
        {
            var choices = new[] { new TvMode(3840, 2160, 120), new TvMode(3840, 2160, 60), new TvMode(2560, 1440, 144), new TvMode(2560, 1440, 100) };
            Assert.Equal(new TvMode(3840, 2160, 120), TvSwitchPlanner.ModeFor(choices, 3840, 2160, 120));
            Assert.Equal(new TvMode(3840, 2160, 60), TvSwitchPlanner.ModeFor(choices, 3840, 2160, 144));
            Assert.Equal(new TvMode(2560, 1440, 144), TvSwitchPlanner.ModeFor(choices, 2560, 1440, 60));
            Assert.Null(TvSwitchPlanner.ModeFor(choices, 1920, 1080, 60));
        }

        [Fact]
        public void ModeTexts()
        {
            Assert.Equal("3840 × 2160", TvMode.Default.ResolutionText);
            Assert.Equal("3840 × 2160 @ 60 Hz", TvMode.Default.ToString());
        }

        private static TvSwitchPlanner.PathOption Option(string path, uint source, bool active = false, string adapter = "A") => new(path, adapter, source, active);

        [Fact]
        public void ChoosePaths_KeepsTheCurrentSource_AndNeverSharesOne()
        {
            var options = new[]
            {
                Option("left", 0), Option("left", 1, active: true), Option("left", 2),
                Option("right", 0, active: true), Option("right", 1), Option("right", 2),
            };
            var chosen = TvSwitchPlanner.ChoosePaths(options, new[] { "left", "right" })!;
            Assert.Equal(new uint[] { 1, 0 }, chosen.Select(c => c.SourceId));
        }

        [Fact]
        public void ChoosePaths_InactiveScreensGetTheLowestFreeSource()
        {
            var options = new[]
            {
                Option("left", 0), Option("left", 1), Option("left", 2),
                Option("right", 0), Option("right", 1), Option("right", 2),
                Option("tv", 0, active: true), // not asked for, so its source is free for the monitors
            };
            var chosen = TvSwitchPlanner.ChoosePaths(options, new[] { "left", "right" })!;
            Assert.Equal(new[] { ("left", 0u), ("right", 1u) }, chosen.Select(c => (c.DevicePath, c.SourceId)));
        }

        [Fact]
        public void ChoosePaths_SourcesOnDifferentAdaptersDoNotClash()
        {
            var options = new[] { Option("left", 0, adapter: "A"), Option("tv", 0, adapter: "B") };
            Assert.Equal(2, TvSwitchPlanner.ChoosePaths(options, new[] { "left", "tv" })!.Count);
        }

        [Fact]
        public void ChoosePaths_NullWhenAScreenHasNoPathOrNoFreeSource()
        {
            Assert.Null(TvSwitchPlanner.ChoosePaths(new[] { Option("left", 0) }, new[] { "left", "tv" }));
            Assert.Null(TvSwitchPlanner.ChoosePaths(new[] { Option("left", 0), Option("right", 0) }, new[] { "left", "right" }));
        }

        [Fact]
        public void DisplayTarget_LabelAndMatching()
        {
            Assert.Equal("Samsung (HDMI)", TvOff.Label);
            Assert.Equal("Scherm", (TvOff with { Name = "Scherm", Connector = "" }).Label);
            Assert.True(TvOff.Is(TvOff.DevicePath.ToUpperInvariant()));
            Assert.False(TvOff.Is(null));
        }
    }
}
