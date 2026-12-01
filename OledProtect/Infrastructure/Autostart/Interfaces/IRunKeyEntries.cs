namespace OledProtect.Infrastructure.Autostart.Interfaces
{
    // Values under the per-user Run key (HKCU\...\CurrentVersion\Run): the old way of starting with Windows.
    public interface IRunKeyEntries
    {
        string? Read(string name);

        void Write(string name, string command);

        // A missing value is not an error.
        void Remove(string name);
    }
}
