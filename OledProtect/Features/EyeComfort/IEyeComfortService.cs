namespace OledProtect.Features.EyeComfort
{
    /// <summary>
    /// Oogrust: a warmer, dimmer picture on every DDC/CI screen. Get it from DI as <see cref="IEyeComfortService"/>.
    /// </summary>
    public interface IEyeComfortService
    {
        /// <summary>The settings behind it (for the Oogrust tab); changing them while on is shown on the screens within half a second.</summary>
        EyeComfortSettings Settings { get; }

        /// <summary>Whether Oogrust is on (the quick-panel row is highlighted).</summary>
        bool IsEnabled { get; }

        /// <summary>Fires when <see cref="IsEnabled"/> changed, by hand or by the schedule. May come on any thread.</summary>
        event Action? Changed;

        /// <summary>The Oogrust brightness (percent), shown on the Helderheid row while Oogrust is on.</summary>
        int Brightness { get; }

        /// <summary>On becomes off and off becomes on (rule 1).</summary>
        void Toggle();

        /// <summary>Switches Oogrust on or off; the returned task ends when the screens have the new picture.</summary>
        Task SetEnabledAsync(bool enabled);

        /// <summary>The scroll wheel on Helderheid while Oogrust is on (rule 12): changes and saves the Oogrust brightness. Returns the new value.</summary>
        int TurnBrightness(int notches);

        /// <summary>
        /// Starts the schedule timer and puts the screens right: off after a start (rule 24), with any colour left
        /// warm by a crash put back (rule 25), unless the start falls inside the on-times (rule 26).
        /// </summary>
        void Start();

        /// <summary>
        /// Quitting, shutting down, restarting or signing out (rule 23): Oogrust is saved as off and every screen gets
        /// its normal colour and brightness back. Nothing switches it on again until the next start.
        /// </summary>
        Task SwitchOffForExitAsync();
    }
}
