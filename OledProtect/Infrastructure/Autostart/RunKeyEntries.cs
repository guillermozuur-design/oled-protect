using Microsoft.Win32;
using OledProtect.Infrastructure.Autostart.Interfaces;

namespace OledProtect.Infrastructure.Autostart
{
    // The real per-user Run key; no admin rights needed.
    public sealed class RunKeyEntries : IRunKeyEntries
    {
        private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

        public string? Read(string name)
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            return run?.GetValue(name) as string;
        }

        public void Write(string name, string command)
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            run.SetValue(name, command);
        }

        public void Remove(string name)
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            run?.DeleteValue(name, throwOnMissingValue: false);
        }
    }
}
