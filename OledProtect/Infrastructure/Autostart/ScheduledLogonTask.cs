using OledProtect.Infrastructure.Autostart.Interfaces;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace OledProtect.Infrastructure.Autostart
{
    // The real logon task, through the Task Scheduler 2.0 COM API (late bound, no interop assembly). It lives
    // in the root folder of Task Scheduler; a standard user may register a task there that only fires for and
    // runs as that same user (rule 28). Task names in that folder are shared by everyone on the PC, so the name
    // carries the user name: two accounts on one PC each get their own task and never touch each other's.
    // Every COM object is released right after use: these calls come from the UI when a menu or window opens.
    public sealed class ScheduledLogonTask(string taskName) : IAutostartTask
    {
        private const string NamePrefix = "OLED Protect - ";

        private const int CreateOrUpdate = 6;          // TASK_CREATE_OR_UPDATE
        private const int InteractiveToken = 3;        // TASK_LOGON_INTERACTIVE_TOKEN
        private const int FileNotFound = unchecked((int)0x80070002);
        private const int PathNotFound = unchecked((int)0x80070003);

        public ScheduledLogonTask()
            : this(NameFor(Environment.UserName))
        {
        }

        // "OLED Protect - <user name>". The installer builds the same name with {username} (OledProtect.iss).
        public static string NameFor(string userName)
        {
            ArgumentException.ThrowIfNullOrEmpty(userName);
            return NamePrefix + userName;
        }

        public LogonTaskInfo? Find()
        {
            object? service = null, root = null, task = null;
            try
            {
                service = Connect();
                root = ((dynamic)service).GetFolder(@"\");
                task = ((dynamic)root).GetTask(taskName);
                dynamic found = task;
                bool enabled = (bool)found.Enabled;
                string xml = (string)found.Xml;
                return new LogonTaskInfo(enabled, LogonTaskDefinition.ExeOf(xml));
            }
            catch (Exception ex) when (IsMissing(ex))
            {
                return null;
            }
            finally
            {
                Release(task, root, service);
            }
        }

        public void Create(string exePath)
        {
            string xml = LogonTaskDefinition.Build(exePath, CurrentUser());
            object? service = null, root = null, registered = null;
            try
            {
                service = Connect();
                root = ((dynamic)service).GetFolder(@"\");
                // User and password stay empty: the principal in the XML (this user, interactive token) is used.
                registered = ((dynamic)root).RegisterTask(taskName, xml, CreateOrUpdate, null, null, InteractiveToken, null);
            }
            finally
            {
                Release(registered, root, service);
            }
        }

        public void Delete()
        {
            object? service = null, root = null;
            try
            {
                service = Connect();
                root = ((dynamic)service).GetFolder(@"\");
                ((dynamic)root).DeleteTask(taskName, 0);
            }
            catch (Exception ex) when (IsMissing(ex))
            {
                // Nothing to remove.
            }
            finally
            {
                Release(root, service);
            }
        }

        // Lets Task Scheduler parse a definition without registering it; throws when it is not accepted.
        public static void CheckDefinition(string xml)
        {
            object? service = null, definition = null;
            try
            {
                service = Connect();
                definition = ((dynamic)service).NewTask(0);
                ((dynamic)definition).XmlText = xml;
            }
            finally
            {
                Release(definition, service);
            }
        }

        public static string CurrentUser()
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.Name;
        }

        private static object Connect()
        {
            Type type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
            object service = Activator.CreateInstance(type)!;
            try
            {
                ((dynamic)service).Connect();
                return service;
            }
            catch
            {
                Release(service);
                throw;
            }
        }

        private static void Release(params object?[] comObjects)
        {
            foreach (object? item in comObjects)
            {
                if (item is not null && Marshal.IsComObject(item))
                    Marshal.FinalReleaseComObject(item);
            }
        }

        private static bool IsMissing(Exception ex)
        {
            Exception inner = ex is TargetInvocationException { InnerException: { } wrapped } ? wrapped : ex;
            return inner is COMException or FileNotFoundException or DirectoryNotFoundException
                && inner.HResult is FileNotFound or PathNotFound;
        }
    }
}
