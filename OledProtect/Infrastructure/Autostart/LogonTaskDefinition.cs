using System.IO;
using System.Xml.Linq;

namespace OledProtect.Infrastructure.Autostart
{
    // The Task Scheduler XML for "start OLED Protect when I sign in" (rule 28). Kept apart from the COM calls
    // so the exact definition can be checked in tests without registering anything.
    public static class LogonTaskDefinition
    {
        // Short pause after sign-in so the taskbar is there for the tray icon. The Run list waits minutes.
        public static readonly TimeSpan Delay = TimeSpan.FromSeconds(3);

        public const string Arguments = "-h"; // start hidden in the tray

        private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        // userId: DOMAIN\name of the current user. The trigger fires for that account only, and the task runs
        // in that user's own session without elevation, which is what lets a standard user register it.
        public static string Build(string exePath, string userId)
        {
            ArgumentException.ThrowIfNullOrEmpty(exePath);
            ArgumentException.ThrowIfNullOrEmpty(userId);

            var task = new XElement(Ns + "Task",
                new XAttribute("version", "1.2"),
                new XElement(Ns + "RegistrationInfo",
                    new XElement(Ns + "Author", "OLED Protect"),
                    new XElement(Ns + "Description", "Starts OLED Protect hidden in the system tray when you sign in.")),
                new XElement(Ns + "Triggers",
                    new XElement(Ns + "LogonTrigger",
                        new XElement(Ns + "Enabled", "true"),
                        new XElement(Ns + "UserId", userId),
                        new XElement(Ns + "Delay", Duration(Delay)))),
                new XElement(Ns + "Principals",
                    new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                        new XElement(Ns + "UserId", userId),
                        new XElement(Ns + "LogonType", "InteractiveToken"),
                        new XElement(Ns + "RunLevel", "LeastPrivilege"))),
                new XElement(Ns + "Settings",
                    new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                    new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                    new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                    new XElement(Ns + "StartWhenAvailable", "false"),
                    new XElement(Ns + "RunOnlyIfNetworkAvailable", "false"),
                    new XElement(Ns + "IdleSettings",
                        new XElement(Ns + "StopOnIdleEnd", "false"),
                        new XElement(Ns + "RestartOnIdle", "false")),
                    new XElement(Ns + "AllowStartOnDemand", "true"),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "Hidden", "false"),
                    new XElement(Ns + "RunOnlyIfIdle", "false"),
                    new XElement(Ns + "WakeToRun", "false"),
                    // The app runs until sign-out: no time limit (the default would stop it after 3 days).
                    new XElement(Ns + "ExecutionTimeLimit", "PT0S"),
                    // 4-6 is normal priority; the default 7 would run the whole app below normal.
                    new XElement(Ns + "Priority", "5")),
                new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                    new XElement(Ns + "Exec",
                        new XElement(Ns + "Command", exePath),
                        new XElement(Ns + "Arguments", Arguments),
                        Path.GetDirectoryName(exePath) is { Length: > 0 } folder ? new XElement(Ns + "WorkingDirectory", folder) : null)));

            return task.ToString(SaveOptions.DisableFormatting);
        }

        // The exe a registered task starts (its first Exec action), or null when the XML has none or cannot be read.
        // Task Scheduler may write environment variables in the path (%LOCALAPPDATA%); those are expanded.
        public static string? ExeOf(string xml)
        {
            try
            {
                var command = XDocument.Parse(xml).Descendants(Ns + "Exec").Elements(Ns + "Command").FirstOrDefault()?.Value.Trim().Trim('"');
                return string.IsNullOrEmpty(command) ? null : Environment.ExpandEnvironmentVariables(command);
            }
            catch (System.Xml.XmlException)
            {
                return null;
            }
        }

        // ISO 8601 duration as Task Scheduler writes it (PT3S).
        private static string Duration(TimeSpan span) => "PT" + (int)span.TotalSeconds + "S";
    }
}
