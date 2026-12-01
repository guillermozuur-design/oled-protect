using OledProtect.Infrastructure.Autostart.Interfaces;
using Serilog;
using System.IO;

namespace OledProtect.Infrastructure.Autostart
{
    // How the app starts with Windows: a Task Scheduler logon task, with the per-user Run key as fallback.
    public enum AutostartKind
    {
        Off,
        Task,
        RunKey,
    }

    // "Starten met Windows" (rules 28-30). The Run list starts programs minutes after sign-in, a logon task
    // within seconds, so the task is preferred and the Run value is only used when the task cannot be made.
    // The logger is optional; without one the global Serilog logger of the moment is used.
    public sealed class AutostartService(IAutostartTask task, IRunKeyEntries runKey, ILogger? log = null)
    {
        // Name of the Run value (and of the task, see ScheduledLogonTask).
        public const string EntryName = "OLED Protect";

        // Until version 3 the app was called "OLED Space Sleeper"; its Run value is taken over once.
        public const string FormerEntryName = "OLED Space Sleeper";

        private ILogger Log => log ?? Serilog.Log.Logger;

        // Rule 28: on when the task starts this exe and is switched on in Task Scheduler, or when an (old or
        // fallback) Run value is there. A task for another exe (a moved portable copy, an old install folder) or
        // one switched off in Task Scheduler does not start this app, so it reads as off; ticking the box then
        // makes the task again for this exe.
        public bool IsEnabledFor(string exePath) => TaskStarts(exePath) || runKey.Read(EntryName) is not null;

        public static string CommandFor(string exePath) => "\"" + exePath + "\" " + LogonTaskDefinition.Arguments;

        // Rules 28-30. Throws only when switching off fails, so the caller can show the real state.
        public AutostartKind SetEnabled(bool enable, string exePath)
        {
            if (!enable)
            {
                SwitchOff();
                return AutostartKind.Off;
            }

            return MakeTask(exePath) ? AutostartKind.Task : FallBackToRunKey(exePath);
        }

        // Rule 28, at every start: a Run value (written by an older version, by setup, or as fallback) becomes a
        // task for the exe it points to. Once that worked the Run value is gone, so it happens only once. When
        // the task still cannot be made, the Run value stays and keeps starting the app (rule 29).
        public void MoveRunValueToTask()
        {
            string? command;
            try
            {
                command = runKey.Read(EntryName);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Autostart: could not read the Run value.");
                return;
            }

            if (command is null)
                return;

            if (ExeOf(command) is not { } exe)
            {
                Log.Warning("Autostart: Run value {Command} not understood; left as it is.", command);
                return;
            }

            if (!MakeTask(exe))
            {
                Log.Warning("Autostart: the Run value stays in use for now.");
                return;
            }

            Log.Information("Autostart moved from the Run list to a logon task for {Exe}.", exe);
        }

        // The installed build replaces a Run value left by the former name with one under the new name; the
        // move to a task follows right after (MoveRunValueToTask).
        public void TakeOverFormerEntry(string exePath)
        {
            try
            {
                if (runKey.Read(FormerEntryName) is null)
                    return;
                runKey.Remove(FormerEntryName);
                if (runKey.Read(EntryName) is null && FindTask() is null)
                    runKey.Write(EntryName, CommandFor(exePath));
            }
            catch (Exception ex)
            {
                // Not allowed right now: the old entry simply stays until the next start.
                Log.Warning(ex, "Autostart: the entry of the former name could not be taken over.");
            }
        }

        // The exe in a Run command: "C:\path\app.exe" -h, or an unquoted path without spaces.
        public static string? ExeOf(string command)
        {
            string text = command.Trim();
            if (text.StartsWith('"'))
            {
                int end = text.IndexOf('"', 1);
                return end > 1 ? text[1..end] : null;
            }

            int space = text.IndexOf(' ');
            string exe = space < 0 ? text : text[..space];
            return exe.Length > 0 ? exe : null;
        }

        // Creates (or refreshes) the task and then drops the Run value, so the app does not start twice.
        private bool MakeTask(string exePath)
        {
            try
            {
                task.Create(exePath);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Autostart: the logon task could not be created.");
                return false;
            }

            try
            {
                runKey.Remove(EntryName);
            }
            catch (Exception ex)
            {
                // Harmless: the second copy at sign-in starts with -h, finds the first one and stops silently
                // (ApplicationInstanceManager.WakesRunningCopy).
                Log.Warning(ex, "Autostart: logon task made, but the old Run value could not be removed.");
            }

            return true;
        }

        // Rule 29.
        private AutostartKind FallBackToRunKey(string exePath)
        {
            runKey.Write(EntryName, CommandFor(exePath));
            Log.Warning("Autostart: falling back to the Run list for {Exe}.", exePath);
            return AutostartKind.RunKey;
        }

        // Rule 30: both ways are removed; the first failure is passed on after trying both.
        private void SwitchOff()
        {
            Exception? failure = null;
            try
            {
                task.Delete();
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            try
            {
                runKey.Remove(EntryName);
            }
            catch (Exception ex)
            {
                failure ??= ex;
            }

            if (failure is not null)
                throw new InvalidOperationException("Autostart could not be switched off completely.", failure);
        }

        private bool TaskStarts(string exePath) =>
            FindTask() is { Enabled: true, ExePath: { } target } && SamePath(target, exePath);

        private LogonTaskInfo? FindTask()
        {
            try
            {
                return task.Find();
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Autostart: Task Scheduler could not be asked about the logon task.");
                return null;
            }
        }

        public static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
