using OledProtect.Infrastructure.Hosting;

namespace OledProtect.Tests.Infrastructure.Hosting
{
    // docs/GEDRAG.md rules 23 and 25: on quitting, the steps that give the screens back share one time budget.
    public class QuitSequenceTests
    {
        private static readonly QuitPlan ThreeSteps = new([QuitStep.EyeComfort, QuitStep.TvBack, QuitStep.Screens], TimeSpan.FromMilliseconds(600));

        [Fact]
        public void Rule23_StepsRunInPlanOrder_OneAfterTheOther()
        {
            var order = new List<QuitStep>();
            int running = 0, overlap = 0;

            var results = QuitSequence.Run(ThreeSteps, step => async () =>
            {
                if (Interlocked.Increment(ref running) > 1)
                    Interlocked.Increment(ref overlap);
                lock (order)
                    order.Add(step);
                await Task.Delay(20);
                Interlocked.Decrement(ref running);
            });

            Assert.Equal(ThreeSteps.Steps, order);
            Assert.Equal(0, overlap);
            Assert.All(results, r => Assert.Equal(QuitOutcome.Done, r.Outcome));
        }

        [Fact]
        public void Rule23_AllStepsTogether_StayWithinTheBudget_ASlowStepStopsTheRest()
        {
            bool screensStarted = false;
            var clock = System.Diagnostics.Stopwatch.StartNew();

            var results = QuitSequence.Run(ThreeSteps, step => step switch
            {
                QuitStep.EyeComfort => () => Task.Delay(200),
                QuitStep.TvBack => () => Task.Delay(5000), // hangs
                _ => StartScreens,
            });

            Task StartScreens()
            {
                screensStarted = true;
                return Task.CompletedTask;
            }

            Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromMilliseconds(1500));
            Assert.Equal(
                [QuitOutcome.Done, QuitOutcome.TimedOut, QuitOutcome.Skipped],
                results.Select(r => r.Outcome));
            // Never two steps writing to the same monitor at once: the step after a timed-out one does not start.
            Assert.False(screensStarted);
        }

        [Fact]
        public void Rule23_AFailingStep_DoesNotStopTheNextOne()
        {
            var results = QuitSequence.Run(ThreeSteps, step => step switch
            {
                QuitStep.EyeComfort => () => throw new InvalidOperationException("monitor gone"),
                QuitStep.TvBack => null, // no TV switcher
                _ => () => Task.CompletedTask,
            });

            Assert.Equal(QuitOutcome.Failed, results[0].Outcome);
            Assert.IsType<InvalidOperationException>(results[0].Failure);
            Assert.Equal(QuitOutcome.NotNeeded, results[1].Outcome);
            Assert.Equal(QuitOutcome.Done, results[2].Outcome);
        }

        [Fact]
        public void Rule23_AtSessionEnd_OogrustGoesFirst_ElseTheMonitorsComeBackFromTheTvFirst()
        {
            Assert.Equal([QuitStep.EyeComfort, QuitStep.TvBack, QuitStep.Screens], QuitPlan.For(QuitReason.SessionEnding).Steps);
            Assert.Equal([QuitStep.TvBack, QuitStep.EyeComfort, QuitStep.Screens], QuitPlan.For(QuitReason.Menu).Steps);
            Assert.Equal([QuitStep.TvBack, QuitStep.EyeComfort, QuitStep.Screens], QuitPlan.For(QuitReason.AppExit).Steps);
            Assert.True(QuitPlan.For(QuitReason.SessionEnding).Budget < TimeSpan.FromSeconds(5));
        }
    }
}
