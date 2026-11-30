namespace OledProtect.Features.TvSwitch
{
    /// <summary>
    /// A screen Windows can see on one of the graphics card's outputs, whether it is on (part of the desktop)
    /// or not. A TV that is not plugged in does not show up at all.
    /// </summary>
    /// <param name="DevicePath">The monitor device path; stays the same across reboots and is how screens are remembered.</param>
    /// <param name="Name">Friendly name Windows reports (e.g. "LG ULTRAGEAR", "Samsung"); never empty.</param>
    /// <param name="IsActive">True when the screen is part of the desktop right now.</param>
    /// <param name="Connector">The output, e.g. "HDMI" or "DisplayPort".</param>
    public sealed record DisplayTarget(string DevicePath, string Name, bool IsActive, string Connector)
    {
        /// <summary>"Samsung (HDMI)", for a dropdown of screens.</summary>
        public string Label => string.IsNullOrEmpty(Connector) ? Name : $"{Name} ({Connector})";

        public bool Is(string? devicePath) => string.Equals(DevicePath, devicePath, StringComparison.OrdinalIgnoreCase);
    }
}
