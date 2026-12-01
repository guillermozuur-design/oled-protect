namespace OledProtect.Infrastructure.Autostart.Interfaces
{
    // What Task Scheduler has for the logon task: whether it is switched on there, and the exe it starts
    // (null when that cannot be read).
    public sealed record LogonTaskInfo(bool Enabled, string? ExePath);

    // The Task Scheduler logon task that starts the app when this user signs in.
    public interface IAutostartTask
    {
        // Null when there is no such task. Throws when Task Scheduler cannot be asked.
        LogonTaskInfo? Find();

        // Creates the task, or replaces it, so it starts this exe. Throws when Task Scheduler refuses.
        void Create(string exePath);

        // Removes the task; a missing task is not an error. Throws when Task Scheduler refuses.
        void Delete();
    }
}
