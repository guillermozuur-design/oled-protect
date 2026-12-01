using OledProtect.Features.EyeComfort;

namespace OledProtect.Tests.Features.EyeComfort
{
    // The pure rules behind Oogrust (docs/GEDRAG.md): warmth to colour, the on-times and the fade.
    public class EyeComfortRulesTests
    {
        private static readonly MonitorGains Lg = new(50, 50, 50);

        [Fact]
        public void Rule06_Warmth0_ChangesNoColour()
        {
            Assert.Equal(new MonitorGains(50, 50, 50), EyeComfortColor.GainsFor(0, Lg));
        }

        [Fact]
        public void Rule06_Warmth60_IsTestLevel3_R50_G42_B25()
        {
            Assert.Equal(new MonitorGains(50, 42, 25), EyeComfortColor.GainsFor(60, Lg));
        }

        [Fact]
        public void Rule06_Warmth100_IsG38_B10()
        {
            Assert.Equal(new MonitorGains(50, 38, 10), EyeComfortColor.GainsFor(100, Lg));
        }

        [Fact]
        public void Rule06_WarmerIsNeverLessWarm()
        {
            for (int w = 1; w <= 100; w++)
            {
                var less = EyeComfortColor.GainsFor(w - 1, Lg);
                var more = EyeComfortColor.GainsFor(w, Lg);
                Assert.True(more.Green <= less.Green && more.Blue <= less.Blue, $"warmth {w}");
            }
        }

        [Fact]
        public void Rule06_IsRelativeToTheScreensOwnGains_RedUnchanged()
        {
            var own = new MonitorGains(80, 100, 60);
            Assert.Equal(new MonitorGains(80, 84, 30), EyeComfortColor.GainsFor(60, own));
        }

        [Fact]
        public void Rule06_ClampsToTheScreensRange_AndOutOfRangeWarmth()
        {
            var odd = new MonitorGains(120, 120, 120, 100);
            var gains = EyeComfortColor.GainsFor(150, odd); // warmth above 100 counts as 100
            Assert.Equal(100, gains.Red);
            Assert.InRange(gains.Green, 0, 100);
            Assert.Equal(EyeComfortColor.GainsFor(100, odd), gains);
            Assert.Equal(EyeComfortColor.GainsFor(0, Lg), EyeComfortColor.GainsFor(-5, Lg));
        }

        // ===== Rule 9: the on-times =====

        private static readonly TimeOnly Nine = new(21, 0), Seven = new(7, 0);

        [Theory]
        [InlineData(22, 0, true)]
        [InlineData(2, 0, true)]   // across midnight
        [InlineData(6, 59, true)]
        [InlineData(7, 0, false)]
        [InlineData(12, 0, false)]
        [InlineData(21, 0, true)]
        public void Rule09_WindowCrossesMidnight(int h, int m, bool inside)
        {
            Assert.Equal(inside, EyeComfortSchedule.IsInside(new TimeOnly(h, m), Nine, Seven));
        }

        [Fact]
        public void Rule09_LatestEdge_IsTheLastStartOrEndBeforeNow()
        {
            var day = new DateTime(2026, 12, 1);
            Assert.Equal<(DateTime, bool)?>((day.AddDays(-1).AddHours(21), true), EyeComfortSchedule.LatestEdge(day.AddHours(3), Nine, Seven));
            Assert.Equal<(DateTime, bool)?>((day.AddHours(7), false), EyeComfortSchedule.LatestEdge(day.AddHours(12), Nine, Seven));
            Assert.Equal<(DateTime, bool)?>((day.AddHours(21), true), EyeComfortSchedule.LatestEdge(day.AddHours(21), Nine, Seven));
            Assert.Null(EyeComfortSchedule.LatestEdge(day, Nine, Nine)); // same times: no window
        }

        [Fact]
        public void Rule09_Due_OnlyOncePerEdge()
        {
            var at2200 = new DateTime(2026, 12, 1, 22, 0, 0);

            // Nothing handled yet: the schedule's current state applies.
            Assert.True(EyeComfortSchedule.Due(at2200, Nine, Seven, null, out var edge));
            Assert.Equal(at2200.Date.AddHours(21), edge);

            // That edge was handled (or overruled by hand): nothing until the next one.
            Assert.Null(EyeComfortSchedule.Due(at2200, Nine, Seven, edge, out _));
            Assert.Null(EyeComfortSchedule.Due(at2200.AddHours(8.9), Nine, Seven, edge, out _));
            Assert.False(EyeComfortSchedule.Due(at2200.AddHours(9), Nine, Seven, edge, out var end));
            Assert.Equal(at2200.Date.AddDays(1).AddHours(7), end);
        }

        // ===== Rule 10: soft transition =====

        [Fact]
        public void Rule10_Soft_IsAboutThreeSecondsInSmallSteps()
        {
            var steps = EyeComfortFade.Fractions(soft: true);
            Assert.True(steps.Count >= 8);
            Assert.Equal(1.0, steps[^1]);
            Assert.True(steps.Zip(steps.Skip(1)).All(p => p.Second > p.First));
            var total = EyeComfortFade.SoftStepDelay * (steps.Count - 1);
            Assert.InRange(total.TotalSeconds, 2.0, 3.5);
        }

        [Fact]
        public void Rule10_NotSoft_IsOneStep()
        {
            Assert.Equal(new[] { 1.0 }, EyeComfortFade.Fractions(soft: false));
        }

        [Fact]
        public void Rule10_Between_GoesFromStartToGoal()
        {
            var warm = new MonitorGains(50, 42, 25);
            Assert.Equal(Lg, EyeComfortFade.Between(Lg, warm, 0));
            Assert.Equal(warm, EyeComfortFade.Between(Lg, warm, 1));
            Assert.Equal(new MonitorGains(50, 46, 38), EyeComfortFade.Between(Lg, warm, 0.5));
            Assert.Equal(53, EyeComfortFade.Between(70, 35, 0.5));
        }

        [Fact]
        public void Rule10_TheStepsKeepToTheClock_SoSlowWritesDoNotStretchTheFade()
        {
            var step = TimeSpan.FromMilliseconds(300);
            Assert.Equal(TimeSpan.FromMilliseconds(300), EyeComfortFade.WaitBeforeNextStep(0, TimeSpan.Zero, step));
            Assert.Equal(TimeSpan.FromMilliseconds(200), EyeComfortFade.WaitBeforeNextStep(0, TimeSpan.FromMilliseconds(100), step));
            Assert.Equal(TimeSpan.FromMilliseconds(50), EyeComfortFade.WaitBeforeNextStep(2, TimeSpan.FromMilliseconds(850), step));
            Assert.Equal(TimeSpan.Zero, EyeComfortFade.WaitBeforeNextStep(1, TimeSpan.FromMilliseconds(700), step)); // behind: no wait
        }

        [Fact]
        public void Rule10_NinePausesOfTheSoftStep_AreAboutThreeSeconds()
        {
            var total = EyeComfortFade.SoftStepDelay * (EyeComfortFade.SoftSteps - 1);
            Assert.InRange(total.TotalSeconds, 2.5, 3.0);
        }

        // ===== Rule 16: the TV =====

        private const string TvPath = @"\\?\DISPLAY#SAM7366#5&1a2b3c&0&UID4353#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";

        [Fact]
        public void Rule16_TheTvChosenForTheSwitch_IsRecognisedByItsModelCode()
        {
            Assert.True(EyeComfortScreens.IsTv(@"MONITOR\SAM7366\{4d36e96e-e325-11ce-bfc1-08002be10318}\0003", TvPath));
            Assert.True(EyeComfortScreens.IsTv(@"monitor\sam7366\{4d36e96e-e325-11ce-bfc1-08002be10318}\0003", TvPath));
        }

        [Fact]
        public void Rule16_AMonitorIsNotTheTv()
        {
            Assert.False(EyeComfortScreens.IsTv(@"MONITOR\GSM5BBF\{4d36e96e-e325-11ce-bfc1-08002be10318}\0001", TvPath));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not a path")]
        public void Rule16_WithoutAChosenTv_NoScreenIsTheTv(string? path)
        {
            Assert.False(EyeComfortScreens.IsTv(@"MONITOR\SAM7366\{4d36e96e-e325-11ce-bfc1-08002be10318}\0003", path));
        }

        [Fact]
        public void Rule16_AnIdWithoutAModelCode_IsNotTheTv()
        {
            Assert.False(EyeComfortScreens.IsTv("SAM-TV", TvPath));
            Assert.False(EyeComfortScreens.IsTv(null, TvPath));
        }
    }
}
