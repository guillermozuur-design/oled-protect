using OledProtect.Infrastructure.Autostart;
using OledProtect.Infrastructure.Autostart.Interfaces;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using System.IO;
using System.Xml.Linq;

namespace OledProtect.Tests.Infrastructure.Autostart
{
    // docs/GEDRAG.md, "Sneller starten met Windows", rules 28-30. Everything runs against fakes: no real task,
    // Run value or registry entry is touched.
    public class AutostartRulesTests
    {
        private const string Exe = @"C:\Users\x\AppData\Local\Programs\OLED Protect\OledProtect.exe";
        private const string Name = AutostartService.EntryName;

        private sealed class FakeTask : IAutostartTask
        {
            public string? ExePath { get; set; }
            public bool Enabled { get; set; } = true;
            public bool FailCreate { get; set; }
            public bool FailDelete { get; set; }
            public int Creates { get; private set; }

            public LogonTaskInfo? Find() => ExePath is null ? null : new LogonTaskInfo(Enabled, ExePath);

            public void Create(string exePath)
            {
                Creates++;
                if (FailCreate)
                    throw new UnauthorizedAccessException("Access is denied.");
                ExePath = exePath;
                Enabled = true;
            }

            public void Delete()
            {
                if (FailDelete)
                    throw new UnauthorizedAccessException("Access is denied.");
                ExePath = null;
            }
        }

        private sealed class FakeRunKey : IRunKeyEntries
        {
            public Dictionary<string, string> Values { get; } = [];

            public string? Read(string name) => Values.GetValueOrDefault(name);

            public void Write(string name, string command) => Values[name] = command;

            public void Remove(string name) => Values.Remove(name);
        }

        private sealed class Capture : ILogEventSink
        {
            public List<LogEvent> Events { get; } = [];

            public void Emit(LogEvent logEvent) => Events.Add(logEvent);
        }

        private readonly FakeTask _task = new();
        private readonly FakeRunKey _run = new();
        private readonly Capture _log = new();

        private AutostartService Service() =>
            new(_task, _run, new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(_log).CreateLogger());

        // ---- rule 28: a logon task instead of the Run list ----

        [Fact]
        public void Rule28_enabling_creates_the_task_for_this_exe()
        {
            var kind = Service().SetEnabled(true, Exe);

            Assert.Equal(AutostartKind.Task, kind);
            Assert.Equal(Exe, _task.ExePath);
            Assert.Empty(_run.Values);
        }

        [Fact]
        public void Rule28_enabling_removes_the_old_Run_value_so_it_does_not_start_twice()
        {
            _run.Values[Name] = AutostartService.CommandFor(Exe);

            Service().SetEnabled(true, Exe);

            Assert.False(_run.Values.ContainsKey(Name));
            Assert.Equal(Exe, _task.ExePath);
        }

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        [InlineData(false, false, false)]
        public void Rule28_it_counts_as_on_when_the_task_or_the_Run_value_is_there(bool task, bool runValue, bool expected)
        {
            if (task)
                _task.ExePath = Exe;
            if (runValue)
                _run.Values[Name] = AutostartService.CommandFor(Exe);

            Assert.Equal(expected, Service().IsEnabledFor(Exe));
        }

        [Fact]
        public void Rule28_at_start_an_existing_Run_value_becomes_a_task_for_the_exe_it_points_to()
        {
            const string other = @"D:\Portable\OLED Protect\OledProtect.exe";
            _run.Values[Name] = AutostartService.CommandFor(other);

            Service().MoveRunValueToTask();

            Assert.Equal(other, _task.ExePath);
            Assert.False(_run.Values.ContainsKey(Name));
            Assert.True(Service().IsEnabledFor(other));
        }

        [Fact]
        public void Rule28_the_move_happens_once_later_starts_leave_the_task_alone()
        {
            _run.Values[Name] = AutostartService.CommandFor(Exe);
            var service = Service();

            service.MoveRunValueToTask();
            service.MoveRunValueToTask();
            service.MoveRunValueToTask();

            Assert.Equal(1, _task.Creates);
        }

        [Fact]
        public void Rule28_without_a_Run_value_nothing_is_created_at_start()
        {
            Service().MoveRunValueToTask();

            Assert.Equal(0, _task.Creates);
            Assert.False(Service().IsEnabledFor(Exe));
        }

        [Fact]
        public void Rule28_a_Run_value_that_is_not_understood_is_left_alone()
        {
            _run.Values[Name] = "\"";

            Service().MoveRunValueToTask();

            Assert.Equal(0, _task.Creates);
            Assert.Equal("\"", _run.Values[Name]);
        }

        [Theory]
        [InlineData("\"C:\\Program Files\\OLED Protect\\OledProtect.exe\" -h", @"C:\Program Files\OLED Protect\OledProtect.exe")]
        [InlineData("C:\\Apps\\OledProtect.exe -h", @"C:\Apps\OledProtect.exe")]
        [InlineData("C:\\Apps\\OledProtect.exe", @"C:\Apps\OledProtect.exe")]
        public void Rule28_the_exe_is_read_from_the_Run_command(string command, string exe)
        {
            Assert.Equal(exe, AutostartService.ExeOf(command));
        }

        [Fact]
        public void Rule28_the_former_name_is_taken_over_and_then_moved_to_a_task()
        {
            _run.Values[AutostartService.FormerEntryName] = "\"C:\\Old\\OLED Space Sleeper.exe\" -h";
            var service = Service();

            service.TakeOverFormerEntry(Exe);
            service.MoveRunValueToTask();

            Assert.Empty(_run.Values);
            Assert.Equal(Exe, _task.ExePath);
        }

        // ---- rule 28: the task definition itself ----

        private static XElement Definition(out XNamespace ns)
        {
            ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
            return XElement.Parse(LogonTaskDefinition.Build(Exe, @"PC\x"));
        }

        [Fact]
        public void Rule28_the_task_fires_at_sign_in_of_this_user_only()
        {
            var task = Definition(out var ns);
            var trigger = Assert.Single(task.Element(ns + "Triggers")!.Elements());

            Assert.Equal(ns + "LogonTrigger", trigger.Name);
            Assert.Equal(@"PC\x", trigger.Element(ns + "UserId")!.Value);
        }

        [Fact]
        public void Rule28_the_task_runs_as_this_user_without_admin_rights()
        {
            var principal = Definition(out var ns).Element(ns + "Principals")!.Element(ns + "Principal")!;

            Assert.Equal(@"PC\x", principal.Element(ns + "UserId")!.Value);
            Assert.Equal("InteractiveToken", principal.Element(ns + "LogonType")!.Value);
            Assert.Equal("LeastPrivilege", principal.Element(ns + "RunLevel")!.Value);
        }

        [Fact]
        public void Rule28_the_task_starts_within_seconds_and_hidden_in_the_tray()
        {
            var task = Definition(out var ns);
            var delay = task.Element(ns + "Triggers")!.Element(ns + "LogonTrigger")!.Element(ns + "Delay")!.Value;
            var exec = task.Element(ns + "Actions")!.Element(ns + "Exec")!;

            Assert.InRange(System.Xml.XmlConvert.ToTimeSpan(delay), TimeSpan.Zero, TimeSpan.FromSeconds(5));
            Assert.Equal(Exe, exec.Element(ns + "Command")!.Value);
            Assert.Equal("-h", exec.Element(ns + "Arguments")!.Value);
            Assert.Equal(Path.GetDirectoryName(Exe), exec.Element(ns + "WorkingDirectory")!.Value);
        }

        [Fact]
        public void Rule28_the_task_is_never_stopped_by_a_time_limit_or_battery()
        {
            var settings = Definition(out var ns).Element(ns + "Settings")!;

            Assert.Equal("PT0S", settings.Element(ns + "ExecutionTimeLimit")!.Value);
            Assert.Equal("false", settings.Element(ns + "DisallowStartIfOnBatteries")!.Value);
            Assert.Equal("false", settings.Element(ns + "StopIfGoingOnBatteries")!.Value);
            Assert.InRange(int.Parse(settings.Element(ns + "Priority")!.Value), 4, 6); // normal priority
        }

        [Fact]
        public void Rule28_a_path_with_xml_characters_stays_intact()
        {
            const string odd = @"C:\Tom & Jerry's <apps>\OledProtect.exe";
            XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

            var task = XElement.Parse(LogonTaskDefinition.Build(odd, @"PC\x"));

            Assert.Equal(odd, task.Element(ns + "Actions")!.Element(ns + "Exec")!.Element(ns + "Command")!.Value);
        }

        [Fact]
        public void Rule28_a_task_switched_off_in_Task_Scheduler_reads_as_off()
        {
            _task.ExePath = Exe;
            _task.Enabled = false;

            Assert.False(Service().IsEnabledFor(Exe));

            Service().SetEnabled(true, Exe); // ticking the box makes it again, switched on
            Assert.True(Service().IsEnabledFor(Exe));
        }

        [Fact]
        public void Rule28_a_task_for_another_exe_reads_as_off_until_the_box_is_ticked_here()
        {
            _task.ExePath = @"D:\Old place\OledProtect.exe";

            Assert.False(Service().IsEnabledFor(Exe));
            Assert.True(Service().IsEnabledFor(@"d:\old place\OLEDPROTECT.EXE")); // same file, other spelling

            Service().SetEnabled(true, Exe);
            Assert.Equal(Exe, _task.ExePath);
            Assert.True(Service().IsEnabledFor(Exe));
        }

        [Fact]
        public void Rule28_the_exe_is_read_back_from_a_registered_task()
        {
            string registered = "<?xml version=\"1.0\" encoding=\"UTF-16\"?>" + LogonTaskDefinition.Build(Exe, @"PC\x");

            Assert.Equal(Exe, LogonTaskDefinition.ExeOf(registered));
            Assert.Null(LogonTaskDefinition.ExeOf("<not xml"));
            Assert.Null(LogonTaskDefinition.ExeOf("<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"/>"));
        }

        [Fact]
        public void Rule28_the_task_belongs_to_this_account_its_name_carries_the_user()
        {
            Assert.Equal("OLED Protect - anna", ScheduledLogonTask.NameFor("anna"));
            Assert.NotEqual(ScheduledLogonTask.NameFor("anna"), ScheduledLogonTask.NameFor("bob"));
            Assert.Throws<ArgumentException>(() => ScheduledLogonTask.NameFor(""));
        }

        [Fact]
        public void Rule28_a_second_autostart_copy_stops_silently_a_copy_started_by_hand_brings_the_window()
        {
            // -h comes from the logon task or the Run value: when both start the app, the main window must not pop up.
            Assert.False(OledProtect.Infrastructure.Hosting.ApplicationInstanceManager.WakesRunningCopy(startHidden: true));
            Assert.True(OledProtect.Infrastructure.Hosting.ApplicationInstanceManager.WakesRunningCopy(startHidden: false));
        }

        // Read-only check against the real Task Scheduler: it parses the definition, nothing is registered.
        // Needs the Schedule service, so it is marked as an integration test (filter: Category!=Integration).
        [Fact]
        [Trait("Category", "Integration")]
        public void Rule28_Task_Scheduler_accepts_the_definition()
        {
            string xml = LogonTaskDefinition.Build(Exe, ScheduledLogonTask.CurrentUser());

            var failure = Record.Exception(() => ScheduledLogonTask.CheckDefinition(xml));

            Assert.Null(failure);
        }

        // Read-only: asking for a task that is not there must answer null, not throw.
        [Fact]
        [Trait("Category", "Integration")]
        public void Rule28_a_missing_task_reads_as_not_there()
        {
            var missing = new ScheduledLogonTask("OLED Protect test " + Guid.NewGuid().ToString("N"));

            Assert.Null(missing.Find());
        }

        // ---- rule 29: fallback to the Run list ----

        [Fact]
        public void Rule29_when_the_task_cannot_be_made_the_Run_value_is_used()
        {
            _task.FailCreate = true;

            var kind = Service().SetEnabled(true, Exe);

            Assert.Equal(AutostartKind.RunKey, kind);
            Assert.Equal("\"" + Exe + "\" -h", _run.Values[Name]);
            Assert.True(Service().IsEnabledFor(Exe));
        }

        [Fact]
        public void Rule29_the_fallback_is_written_to_the_log()
        {
            _task.FailCreate = true;

            Service().SetEnabled(true, Exe);

            Assert.Contains(_log.Events, e => e.Level == LogEventLevel.Warning && e.Exception is UnauthorizedAccessException);
            Assert.Contains(_log.Events, e => e.Level == LogEventLevel.Warning && e.MessageTemplate.Text.Contains("falling back to the Run list"));
        }

        [Fact]
        public void Rule29_at_start_the_Run_value_stays_when_the_task_cannot_be_made()
        {
            _task.FailCreate = true;
            _run.Values[Name] = AutostartService.CommandFor(Exe);

            Service().MoveRunValueToTask();

            Assert.Equal(AutostartService.CommandFor(Exe), _run.Values[Name]);
            Assert.True(Service().IsEnabledFor(Exe));
            Assert.Contains(_log.Events, e => e.Level == LogEventLevel.Warning);
        }

        [Fact]
        public void Rule29_Task_Scheduler_not_answering_does_not_break_the_check()
        {
            var service = new AutostartService(new ThrowingTask(), _run);
            _run.Values[Name] = AutostartService.CommandFor(Exe);

            Assert.True(service.IsEnabledFor(Exe));
        }

        private sealed class ThrowingTask : IAutostartTask
        {
            public LogonTaskInfo? Find() => throw new System.Runtime.InteropServices.COMException("Service not available");

            public void Create(string exePath) => throw new System.Runtime.InteropServices.COMException("Service not available");

            public void Delete() => throw new System.Runtime.InteropServices.COMException("Service not available");
        }

        // ---- rule 30: switching off ----

        [Fact]
        public void Rule30_switching_off_removes_the_task()
        {
            _task.ExePath = Exe;

            var kind = Service().SetEnabled(false, Exe);

            Assert.Equal(AutostartKind.Off, kind);
            Assert.Null(_task.ExePath);
            Assert.False(Service().IsEnabledFor(Exe));
        }

        [Fact]
        public void Rule30_switching_off_removes_a_fallback_Run_value_too()
        {
            _task.ExePath = Exe;
            _run.Values[Name] = AutostartService.CommandFor(Exe);

            Service().SetEnabled(false, Exe);

            Assert.Empty(_run.Values);
            Assert.False(Service().IsEnabledFor(Exe));
        }

        [Fact]
        public void Rule30_switching_off_still_clears_the_Run_value_when_the_task_cannot_be_removed()
        {
            _task.ExePath = Exe;
            _task.FailDelete = true;
            _run.Values[Name] = AutostartService.CommandFor(Exe);

            var failure = Record.Exception(() => Service().SetEnabled(false, Exe));

            Assert.IsType<InvalidOperationException>(failure);
            Assert.Empty(_run.Values);
            Assert.True(Service().IsEnabledFor(Exe)); // the task is still there, so the toggle shows the truth
        }

        [Fact]
        public void Rule30_switching_off_when_nothing_is_there_is_fine()
        {
            var failure = Record.Exception(() => Service().SetEnabled(false, Exe));

            Assert.Null(failure);
        }

        [Fact]
        public void Rule30_the_uninstaller_removes_the_task_and_keeps_the_Run_value_cleanup()
        {
            string script = File.ReadAllText(Path.Combine(RepoRoot(), "installer", "OledProtect.iss"));
            int section = script.IndexOf("[UninstallRun]", StringComparison.Ordinal);

            Assert.True(section >= 0, "installer has no [UninstallRun] section");
            string uninstallRun = script[section..script.IndexOf("\n[", section + 1, StringComparison.Ordinal)];
            Assert.Contains("schtasks.exe", uninstallRun);
            Assert.Contains("/Delete /TN \"\"{#AutostartTaskName}\"\" /F", uninstallRun);
            Assert.Contains("RunOnceId:", uninstallRun);
            Assert.Contains("runhidden", uninstallRun);
            Assert.Contains("#define AutostartTaskName \"" + ScheduledLogonTask.NameFor("{username}") + "\"", script);
            Assert.Contains("ExpandConstant('/Delete /TN \"{#AutostartTaskName}\" /F')", script);
            Assert.Contains("ExpandConstant('/Query /TN \"{#AutostartTaskName}\"')", script);
            Assert.Contains("ClearRunValue('{#AppName}')", script);
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "OledProtect.sln")))
                dir = dir.Parent;
            return dir?.FullName ?? throw new DirectoryNotFoundException("OledProtect.sln not found above the test output.");
        }
    }
}
