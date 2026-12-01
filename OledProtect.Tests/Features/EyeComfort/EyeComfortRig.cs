using OledProtect.Features.BrightnessSchedule.Services;
using OledProtect.Features.EyeComfort;
using OledProtect.Features.MonitorDimming.Services.Interfaces;
using OledProtect.Features.MonitorInformation.Models;
using OledProtect.Features.MonitorInformation.Services.Interfaces;
using OledProtect.Features.TvSwitch;
using OledProtect.Storage.Interfaces;
using System.Collections.Concurrent;
using System.Text.Json;

namespace OledProtect.Tests.Features.EyeComfort
{
    /// <summary>
    /// Everything an Oogrust test needs: two LG monitors (A and B, R50 G50 B50 at 70 %), a TV without DDC/CI, a
    /// fake colour bus, a fake dimming service, a JSON store in memory and a clock the test sets.
    /// </summary>
    internal sealed class EyeComfortRig
    {
        public const string A = "LG-A", ScreenA = @"\\.\DISPLAY1";
        public const string B = "LG-B", ScreenB = @"\\.\DISPLAY2";
        public const string Tv = "SAM-TV", ScreenTv = @"\\.\DISPLAY3";

        public EyeComfortRig(EyeComfortTiming? timing = null, JsonStore? store = null)
        {
            Store = store ?? new JsonStore();
            Colour.Panels[ScreenA] = new FakePanel(new MonitorGains(50, 50, 50), 70);
            Colour.Panels[ScreenB] = new FakePanel(new MonitorGains(50, 50, 50), 70);
            Screens.Current =
            [
                new MonitorInfo { HardwareId = A, DeviceName = ScreenA, Capabilities = new DdcCiCapabilities(true, 100) },
                new MonitorInfo { HardwareId = B, DeviceName = ScreenB, Capabilities = new DdcCiCapabilities(true, 100) },
                new MonitorInfo { HardwareId = Tv, DeviceName = ScreenTv, Capabilities = new DdcCiCapabilities(false, 0) },
            ];
            Schedule = new GlobalBrightnessSchedule();
            Target = new BrightnessTarget(Schedule);
            Settings = new EyeComfortSettings(Store);
            Timing = timing ?? Instant;
        }

        /// <summary>No waiting anywhere, and no schedule timer during a test.</summary>
        public static EyeComfortTiming Instant { get; } = new(TimeSpan.Zero, TimeSpan.Zero, Timeout.InfiniteTimeSpan);

        public JsonStore Store { get; }
        public FakeColorAccess Colour { get; } = new();
        public FakeDimming Dimming { get; } = new();
        public ScreenList Screens { get; } = new();
        public GlobalBrightnessSchedule Schedule { get; }
        public BrightnessTarget Target { get; }
        public EyeComfortSettings Settings { get; }
        public EyeComfortTiming Timing { get; }
        public DateTime Now { get; set; } = new(2026, 12, 1, 12, 0, 0);

        private EyeComfortService? _service;

        /// <summary>The TV-switch settings (which screen is the TV), as the real app has them.</summary>
        public TvSwitchSettings TvSettings { get; } = new();

        public EyeComfortService Service => _service ??= new EyeComfortService(Settings, Screens, Dimming, Colour, Target, Timing, () => Now, TvSettings);

        /// <summary>A second app start on the same disk and monitors (rules 4 and 5).</summary>
        public EyeComfortRig Restart()
        {
            var next = new EyeComfortRig(Timing, Store) { Now = Now };
            foreach (var (device, panel) in Colour.Panels) next.Colour.Panels[device] = panel;
            return next;
        }

        /// <summary>Starts the service and waits for its first round of screen work.</summary>
        public async Task StartAsync()
        {
            Service.Start();
            await SettleAsync();
        }

        /// <summary>Waits until no screen work has happened for a while.</summary>
        public async Task SettleAsync(int quietMs = 150)
        {
            int last = -1;
            for (int i = 0; i < 100; i++)
            {
                int now = Colour.Writes.Count + Dimming.Calls.Count;
                if (now == last) return;
                last = now;
                await Task.Delay(quietMs);
            }
        }

        public MonitorGains GainsOf(string device) => Colour.Panels[device].Gains;

        public sealed class FakePanel(MonitorGains gains, int? brightness)
        {
            public MonitorGains Gains { get; set; } = gains;
            public int? Brightness { get; set; } = brightness;
        }

        public sealed class FakeColorAccess : IMonitorColorAccess
        {
            public ConcurrentDictionary<string, FakePanel> Panels { get; } = new();
            public ConcurrentQueue<(string Device, MonitorGains Gains)> Writes { get; } = new();
            public ConcurrentQueue<string> Reads { get; } = new();

            /// <summary>Screens that do not answer a read (asleep, or no colour control).</summary>
            public ConcurrentDictionary<string, bool> Silent { get; } = new();

            /// <summary>Screens that refuse every gain write.</summary>
            public ConcurrentDictionary<string, bool> Refusing { get; } = new();

            /// <summary>How long each write takes, like a real DDC/CI transaction.</summary>
            public TimeSpan WriteTime { get; set; } = TimeSpan.Zero;

            public MonitorPicture? Read(string deviceName)
            {
                Reads.Enqueue(deviceName);
                if (Silent.ContainsKey(deviceName)) return null;
                return Panels.TryGetValue(deviceName, out var p) ? new MonitorPicture(p.Gains, p.Brightness) : null;
            }

            public bool WriteGains(string deviceName, MonitorGains gains)
            {
                if (WriteTime > TimeSpan.Zero) Thread.Sleep(WriteTime);
                Writes.Enqueue((deviceName, gains));
                if (Refusing.ContainsKey(deviceName) || !Panels.TryGetValue(deviceName, out var p)) return false;
                p.Gains = gains;
                return true;
            }

            public List<MonitorGains> WritesTo(string device) => Writes.Where(w => w.Device == device).Select(w => w.Gains).ToList();
        }

        public sealed class FakeDimming : IMonitorDimmingService
        {
            public ConcurrentQueue<(string Id, int Percent, bool Glide)> Calls { get; } = new();
            public Dictionary<string, uint> Dimmed { get; } = new();

            public Task DimMonitorAsync(string? hardwareId, int percent) => Task.CompletedTask;
            public Task UndimMonitorAsync(string hardwareId) => Task.CompletedTask;

            public Task<bool> SetScheduledBrightnessAsync(string hardwareId, int percent) =>
                SetScheduledBrightnessAsync(hardwareId, percent, true);

            /// <summary>How long each brightness write takes, like a real DDC/CI transaction.</summary>
            public TimeSpan WriteTime { get; set; } = TimeSpan.Zero;

            /// <summary>Screens whose brightness cannot be set (the call answers false).</summary>
            public ConcurrentDictionary<string, bool> Refusing { get; } = new();

            /// <summary>Work run in a panel's queue (Oogrust's colour reads and writes), by hardware ID.</summary>
            public ConcurrentQueue<string> PanelWork { get; } = new();

            public async Task<bool> SetScheduledBrightnessAsync(string hardwareId, int percent, bool glide)
            {
                if (WriteTime > TimeSpan.Zero) await Task.Delay(WriteTime);
                Calls.Enqueue((hardwareId, percent, glide));
                return !Refusing.ContainsKey(hardwareId);
            }

            public Task<T> RunOnPanelAsync<T>(string hardwareId, Func<T> work)
            {
                PanelWork.Enqueue(hardwareId);
                return Task.FromResult(work());
            }

            public Dictionary<string, uint> GetDimmedMonitors() => new(Dimmed);

            /// <summary>The last brightness written to the screen, or null when none was.</summary>
            public int? LastFor(string id) => Calls.Where(c => c.Id == id).Select(c => (int?)c.Percent).LastOrDefault();
        }

        public sealed class ScreenList : IMonitorInfoManager
        {
            public IReadOnlyList<MonitorInfo> Current { get; set; } = [];
            public Task<IReadOnlyList<MonitorInfo>> GetCurrentMonitorsAsync() => Task.FromResult(Current);
            public Task<IReadOnlyList<MonitorInfo>> RefreshMonitorsAsync() => Task.FromResult(Current);
            public List<MonitorInfo> GetLatestMonitorsBasicInfo() => Current.ToList();
            public void EnrichMonitorInfoList(List<MonitorInfo> readings) { }
        }

        /// <summary>Keeps files as JSON text, like the real store, so a restart goes through the serializer.</summary>
        public sealed class JsonStore : IAppDataFileStore
        {
            public ConcurrentDictionary<string, string> Files { get; } = new();
            public T? Read<T>(string fileName) => Files.TryGetValue(fileName, out var v) ? JsonSerializer.Deserialize<T>(v) : default;
            public bool TryWrite<T>(string fileName, T value) { Files[fileName] = JsonSerializer.Serialize(value); return true; }
        }
    }
}
