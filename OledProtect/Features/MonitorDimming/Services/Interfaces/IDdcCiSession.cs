namespace OledProtect.Features.MonitorDimming.Services.Interfaces
{
    /// <summary>
    /// An open DDC/CI channel to one panel. All reads and writes go through the same physical monitor handle,
    /// which disposing the channel releases.
    /// </summary>
    public interface IDdcCiSession : IDisposable
    {
        /// <summary>The panel's current brightness in its own units, or null when it did not answer.</summary>
        uint? GetBrightness();

        /// <summary>Writes a brightness in the panel's own units (not a percentage). False when it was refused.</summary>
        bool SetBrightness(uint rawValue);

        /// <summary>
        /// Reads any VCP code (for example a colour gain): its current value and the top of its range. False when
        /// the panel did not answer. Panels that only do brightness keep this default.
        /// </summary>
        bool TryGetVcp(byte code, out uint current, out uint maximum)
        {
            current = 0;
            maximum = 0;
            return false;
        }

        /// <summary>Writes any VCP code. False when it was refused.</summary>
        bool SetVcp(byte code, uint value) => false;
    }
}
