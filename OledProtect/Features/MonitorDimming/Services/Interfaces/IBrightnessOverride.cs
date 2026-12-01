namespace OledProtect.Features.MonitorDimming.Services.Interfaces
{
    /// <summary>
    /// A brightness that must win over the level a dimmed or blacked-out screen saved before it went dark, such as
    /// the Oogrust brightness. The dimming service asks this when a screen wakes, so every wake lands on the
    /// brightness that applies at that moment.
    /// </summary>
    public interface IBrightnessOverride
    {
        /// <summary>
        /// The brightness (percent, 0-100) the screen <paramref name="hardwareId"/> should have now, or null when
        /// nothing overrides it for that screen.
        /// </summary>
        int? OverridePercentFor(string hardwareId);
    }
}
