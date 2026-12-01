namespace OledProtect.Features.MonitorDimming.Services.Interfaces
{
    /// <summary>
    /// Changes monitors' hardware brightness over DDC/CI: dimming, undimming and the brightness schedule.
    /// </summary>
    public interface IMonitorDimmingService
    {
        /// <summary>
        /// Remembers the monitor's current brightness and lowers it to <paramref name="percent"/> (0-100, mapped
        /// onto the panel's own range).
        /// </summary>
        Task DimMonitorAsync(string? hardwareId, int percent);

        /// <summary>
        /// Puts the monitor back on the brightness remembered when it was dimmed. Does nothing when it is not dimmed.
        /// </summary>
        Task UndimMonitorAsync(string hardwareId);

        /// <summary>
        /// Applies a brightness (percent, 0-100) chosen by the brightness schedule.
        /// </summary>
        /// <returns>False when the monitor did not answer, so the caller can try again later.</returns>
        Task<bool> SetScheduledBrightnessAsync(string hardwareId, int percent);

        /// <summary>
        /// Like <see cref="SetScheduledBrightnessAsync(string, int)"/>, but with <paramref name="glide"/> false the
        /// level is written in one go, for callers that fade in steps of their own (Oogrust).
        /// </summary>
        Task<bool> SetScheduledBrightnessAsync(string hardwareId, int percent, bool glide);

        /// <summary>
        /// The monitors that are dimmed right now, with the raw brightness each will be restored to.
        /// </summary>
        Dictionary<string, uint> GetDimmedMonitors();

        /// <summary>
        /// Runs other DDC/CI work for the panel (such as Oogrust's colour gains) in that panel's queue, so it never
        /// talks to the monitor at the same time as a dim, wake or brightness change.
        /// </summary>
        Task<T> RunOnPanelAsync<T>(string hardwareId, Func<T> work);
    }
}
