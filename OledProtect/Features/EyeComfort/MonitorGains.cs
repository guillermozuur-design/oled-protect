namespace OledProtect.Features.EyeComfort
{
    /// <summary>
    /// The red, green and blue video gain of one monitor (VCP 0x16, 0x18, 0x1A), with the top of their range.
    /// </summary>
    public readonly record struct MonitorGains(int Red, int Green, int Blue, int Max = MonitorGains.DefaultMax)
    {
        /// <summary>The range the LG monitors report (and what is assumed when a monitor reports none).</summary>
        public const int DefaultMax = 100;

        public override string ToString() => $"R{Red} G{Green} B{Blue}";
    }

    /// <summary>One read of a monitor's picture: its colour gains and its brightness in percent (null when unknown).</summary>
    public readonly record struct MonitorPicture(MonitorGains Gains, int? BrightnessPercent);

    /// <summary>
    /// The colour gains of a monitor over DDC/CI. The seam that lets Oogrust run against fakes in tests.
    /// </summary>
    public interface IMonitorColorAccess
    {
        /// <summary>
        /// Reads the gains (and brightness) of the monitor shown as <paramref name="deviceName"/>. Null when its
        /// gains cannot be read; Oogrust then leaves that screen alone until a later check can read them.
        /// </summary>
        MonitorPicture? Read(string deviceName);

        /// <summary>Writes all three gains. False when the monitor could not be reached or refused one of them.</summary>
        bool WriteGains(string deviceName, MonitorGains gains);
    }
}
