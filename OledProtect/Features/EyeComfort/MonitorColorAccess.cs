using OledProtect.Features.MonitorDimming.Services.Interfaces;
using OledProtect.Native;
using Serilog;

namespace OledProtect.Features.EyeComfort
{
    /// <summary>
    /// Reads and writes the colour gains over the same DDC/CI channels the dimming feature uses.
    /// </summary>
    public sealed class MonitorColorAccess(IDdcCiAccess bus) : IMonitorColorAccess
    {
        public const byte RedGain = NativeMethods.VCP_CODE_RED_GAIN;
        public const byte GreenGain = NativeMethods.VCP_CODE_GREEN_GAIN;
        public const byte BlueGain = NativeMethods.VCP_CODE_BLUE_GAIN;
        public const byte Brightness = NativeMethods.VCP_CODE_BRIGHTNESS;

        public MonitorPicture? Read(string deviceName)
        {
            using var link = bus.OpenSession(deviceName);
            if (link is null) return null;

            if (!link.TryGetVcp(RedGain, out uint red, out uint redMax)
                || !link.TryGetVcp(GreenGain, out uint green, out uint greenMax)
                || !link.TryGetVcp(BlueGain, out uint blue, out uint blueMax))
            {
                Log.Debug("{Device}: colour gains cannot be read.", deviceName); // Oogrust logs it once per screen
                return null;
            }

            uint top = Math.Min(redMax, Math.Min(greenMax, blueMax));
            int max = top is 0 or > int.MaxValue ? MonitorGains.DefaultMax : (int)top;

            int? brightness = null;
            if (link.TryGetVcp(Brightness, out uint level, out uint levelMax))
            {
                brightness = levelMax is 0 or 100
                    ? (int)Math.Min(level, 100)
                    : (int)Math.Round(Math.Min(level, levelMax) * 100.0 / levelMax, MidpointRounding.AwayFromZero);
            }

            return new MonitorPicture(new MonitorGains(Clip(red), Clip(green), Clip(blue), max), brightness);
        }

        public bool WriteGains(string deviceName, MonitorGains gains)
        {
            using var link = bus.OpenSession(deviceName);
            if (link is null) return false;

            // All three are tried even when one is refused, so a hiccup leaves as little of a colour cast as possible.
            bool red = link.SetVcp(RedGain, (uint)Math.Max(0, gains.Red));
            bool green = link.SetVcp(GreenGain, (uint)Math.Max(0, gains.Green));
            bool blue = link.SetVcp(BlueGain, (uint)Math.Max(0, gains.Blue));
            return red && green && blue;
        }

        private static int Clip(uint value) => (int)Math.Min(value, int.MaxValue);
    }
}
