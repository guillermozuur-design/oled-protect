using OledProtect.Infrastructure.Autostart;
using System.Diagnostics;

namespace OledProtect.Infrastructure.Helpers
{
    // "Start with Windows" for the tray menu, the settings window and the start-up stages. The work is done by
    // AutostartService: a Task Scheduler logon task, with the per-user Run key as fallback (rules 28-30).
    // Both need no admin rights. The portable build points the task at its own exe wherever it is unpacked.
    public static class StartupHelper
    {
        // Asking Task Scheduler means a COM round trip; the tray menu and the main window ask on every opening,
        // on the UI thread. One answer is reused for a few seconds; changing the setting here forgets it.
        private static readonly TimeSpan AnswerKeptFor = TimeSpan.FromSeconds(5);

        private static readonly AutostartService Autostart = new(new ScheduledLogonTask(), new RunKeyEntries());
        private static readonly object Gate = new();
        private static bool _lastAnswer;
        private static long _answeredAt = long.MinValue;

        public static bool IsRunAtStartupEnabled()
        {
            lock (Gate)
            {
                if (_answeredAt != long.MinValue && Stopwatch.GetElapsedTime(_answeredAt) < AnswerKeptFor)
                    return _lastAnswer;

                _lastAnswer = Environment.ProcessPath is { Length: > 0 } exe && Autostart.IsEnabledFor(exe);
                _answeredAt = Stopwatch.GetTimestamp();
                return _lastAnswer;
            }
        }

        public static void SetRunAtStartup(bool enable)
        {
            lock (Gate)
                _answeredAt = long.MinValue;

            if (enable && Environment.ProcessPath is not { Length: > 0 })
                return;
            Autostart.SetEnabled(enable, Environment.ProcessPath ?? "");
        }

        // Called once at start by the installed build: replaces an autostart entry left by the former name.
        public static void TakeOverFormerEntry()
        {
#if !PORTABLE
            if (Environment.ProcessPath is { Length: > 0 } exe)
                Autostart.TakeOverFormerEntry(exe);
#endif
        }

        // Called once at start (rule 28): an existing Run value becomes a logon task. Never throws.
        public static void MoveRunValueToTask() => Autostart.MoveRunValueToTask();
    }
}
