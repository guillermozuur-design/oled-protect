using System.Diagnostics;

namespace OledProtect.Infrastructure.Hosting
{
    /// <summary>
    /// Why the app stops. There is deliberately no reason for sleep/standby or screens powering off: those are not
    /// quitting, so nothing in them switches Oogrust off (Oogrust rule 27).
    /// </summary>
    public enum QuitReason
    {
        /// <summary>Afsluiten in the tray menu.</summary>
        Menu,

        /// <summary>Windows shuts down, restarts or signs out (WM_QUERYENDSESSION / Application.SessionEnding).</summary>
        SessionEnding,

        /// <summary>Any other orderly end of the process (Application.OnExit).</summary>
        AppExit,
    }

    /// <summary>The steps that give the screens back while quitting.</summary>
    public enum QuitStep
    {
        /// <summary>An unconfirmed switch to the TV goes back to the monitors (the TV may be showing nothing).</summary>
        TvBack,

        /// <summary>Oogrust is saved as off and every screen gets its normal colour back (rule 23).</summary>
        EyeComfort,

        /// <summary>The engine wakes dimmed screens and gives them their normal brightness.</summary>
        Screens,
    }

    /// <summary>What became of one quit step.</summary>
    public enum QuitOutcome
    {
        /// <summary>The step had nothing to work on (no TV switcher, no Oogrust, no engine).</summary>
        NotNeeded,

        Done,

        Failed,

        /// <summary>Still running when the time ran out; it is left behind.</summary>
        TimedOut,

        /// <summary>Never started: an earlier step used up the time.</summary>
        Skipped,
    }

    /// <summary>
    /// What quitting does: the steps in order and one time budget for all of them together. Oogrust goes off and
    /// gives the screens their normal colour back on every orderly quit (rule 23). When Windows ends the session it
    /// waits only about 5 seconds for an app before it shows "apps are preventing shutdown", so the whole plan then
    /// fits in a shorter budget and the Oogrust colour comes first: a slow TV switch can no longer eat its time.
    /// Whatever does not make it is put right on the next start (rule 25).
    /// </summary>
    public sealed record QuitPlan(IReadOnlyList<QuitStep> Steps, TimeSpan Budget)
    {
        /// <summary>Quit via the menu or OnExit: nobody is waiting on us.</summary>
        public static readonly TimeSpan RelaxedBudget = TimeSpan.FromSeconds(20);

        /// <summary>
        /// Windows ending the session: all steps together, well under Windows' ~5 s. The Oogrust colour restore
        /// (a few hundred ms of DDC/CI writes) easily fits.
        /// </summary>
        public static readonly TimeSpan SessionEndBudget = TimeSpan.FromSeconds(4);

        public bool SwitchOffEyeComfort => Steps.Contains(QuitStep.EyeComfort);

        public static QuitPlan For(QuitReason reason) => reason switch
        {
            QuitReason.SessionEnding => new([QuitStep.EyeComfort, QuitStep.TvBack, QuitStep.Screens], SessionEndBudget),
            // A person is watching: first the monitors back from the TV, so the colour restore reaches them.
            _ => new([QuitStep.TvBack, QuitStep.EyeComfort, QuitStep.Screens], RelaxedBudget),
        };
    }

    /// <summary>
    /// Runs a <see cref="QuitPlan"/>: the steps one after the other on the thread pool (the UI dispatcher may no
    /// longer pump messages while quitting), sharing one deadline. Each step gets only the time that is left. A step
    /// that runs over is left behind and no later step starts, so two steps never write to the same monitor at once.
    /// </summary>
    public static class QuitSequence
    {
        public sealed record Result(QuitStep Step, QuitOutcome Outcome, Exception? Failure = null);

        /// <param name="workFor">The work of a step, or null when there is nothing to do for it.</param>
        public static IReadOnlyList<Result> Run(QuitPlan plan, Func<QuitStep, Func<Task>?> workFor)
        {
            var clock = Stopwatch.StartNew();
            var results = new List<Result>(plan.Steps.Count);
            bool outOfTime = false;

            foreach (var step in plan.Steps)
            {
                if (workFor(step) is not { } work)
                {
                    results.Add(new(step, QuitOutcome.NotNeeded));
                    continue;
                }

                TimeSpan left = plan.Budget - clock.Elapsed;
                if (outOfTime || left <= TimeSpan.Zero)
                {
                    outOfTime = true;
                    results.Add(new(step, QuitOutcome.Skipped));
                    continue;
                }

                results.Add(RunOne(step, work, left, ref outOfTime));
            }

            return results;
        }

        private static Result RunOne(QuitStep step, Func<Task> work, TimeSpan left, ref bool outOfTime)
        {
            Task running = Task.Run(work);
            try
            {
                if (running.Wait(left))
                    return new(step, QuitOutcome.Done);

                outOfTime = true;
                return new(step, QuitOutcome.TimedOut);
            }
            catch (AggregateException trouble)
            {
                return new(step, QuitOutcome.Failed, trouble.GetBaseException());
            }
        }
    }
}
