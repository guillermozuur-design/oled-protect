using OledProtect.Features.TvSwitch;
using OledProtect.Storage.Interfaces;
using System.Text.Json;

namespace OledProtect.Tests.Features.TvSwitch
{
    public class TvSwitchSettingsTests
    {
        /// <summary>Keeps files as JSON text, like the real store, so a round trip goes through the serializer.</summary>
        internal sealed class JsonMemoryStore : IAppDataFileStore
        {
            public readonly Dictionary<string, string> Files = new();
            public int Writes;
            public T? Read<T>(string fileName) => Files.TryGetValue(fileName, out var v) ? JsonSerializer.Deserialize<T>(v) : default;
            public bool TryWrite<T>(string fileName, T value) { Writes++; Files[fileName] = JsonSerializer.Serialize(value); return true; }
        }

        [Fact]
        public void Defaults_4K60_NothingChosenYet()
        {
            var s = new TvSwitchSettings(new JsonMemoryStore());
            Assert.Null(s.TvDevicePath);
            Assert.Null(s.TvName);
            Assert.Equal(new TvMode(3840, 2160, 60), s.Mode);
            Assert.Empty(s.MonitorDevicePaths);
            Assert.False(s.OnTv);
            Assert.False(s.AwaitingConfirm);
            Assert.Empty(s.KnownTvModes);
        }

        [Fact]
        public void WorksWithoutAStore()
        {
            var s = new TvSwitchSettings();
            s.SetOnTv(true);
            Assert.True(s.OnTv);
        }

        [Fact]
        public void EverythingIsSavedInTvJson_AndReadBack()
        {
            var store = new JsonMemoryStore();
            var s = new TvSwitchSettings(store);
            s.SetTv(@"\\?\DISPLAY#SAM1#tv", "Samsung");
            s.SetMode(new TvMode(2560, 1440, 120));
            s.RememberMonitors(new[] { "left", "right" });
            s.SetOnTv(true);
            s.SetAwaitingConfirm(true);
            s.SetKnownTvModes(new[] { new TvMode(3840, 2160, 60), new TvMode(3840, 2160, 120) });

            Assert.Single(store.Files.Keys, "tv.json");
            var again = new TvSwitchSettings(store);
            Assert.Equal(@"\\?\DISPLAY#SAM1#tv", again.TvDevicePath);
            Assert.Equal("Samsung", again.TvName);
            Assert.Equal(new TvMode(2560, 1440, 120), again.Mode);
            Assert.Equal(new[] { "left", "right" }, again.MonitorDevicePaths);
            Assert.True(again.OnTv);
            Assert.True(again.AwaitingConfirm);
            Assert.Equal(new[] { new TvMode(3840, 2160, 60), new TvMode(3840, 2160, 120) }, again.KnownTvModes);
        }

        [Fact]
        public void Changed_OnlyWhenSomethingReallyChanged()
        {
            var store = new JsonMemoryStore();
            var s = new TvSwitchSettings(store);
            int changes = 0;
            s.Changed += () => changes++;

            s.SetOnTv(true);
            s.SetOnTv(true);
            s.SetMode(TvMode.Default);                 // already the default
            s.SetMode(new TvMode(1920, 1080, 120));
            s.SetMode(new TvMode(1920, 1080, 120));
            s.RememberMonitors(new[] { "a", "b" });
            s.RememberMonitors(new[] { "A", "B" });    // same screens, other case
            s.SetTv("tv", "Samsung");
            s.SetTv("tv", "Samsung");

            Assert.Equal(4, changes);
            Assert.Equal(4, store.Writes);
        }

        [Fact]
        public void InvalidModesAreIgnored()
        {
            var s = new TvSwitchSettings(new JsonMemoryStore());
            s.SetMode(new TvMode(0, 2160, 60));
            s.SetMode(new TvMode(3840, 2160, -1));
            Assert.Equal(TvMode.Default, s.Mode);

            s.SetKnownTvModes(new[] { new TvMode(3840, 2160, 60), new TvMode(0, 0, 0), new TvMode(3840, 2160, 60) });
            Assert.Equal(new[] { new TvMode(3840, 2160, 60) }, s.KnownTvModes);
        }

        [Fact]
        public void RememberMonitors_DropsEmptyAndDuplicatePaths()
        {
            var s = new TvSwitchSettings(new JsonMemoryStore());
            s.RememberMonitors(new[] { "left", "", "  ", "LEFT", "right" });
            Assert.Equal(new[] { "left", "right" }, s.MonitorDevicePaths);
        }

        [Fact]
        public void ChoosingAnotherTv_ForgetsTheModesOfThePreviousOne()
        {
            var s = new TvSwitchSettings(new JsonMemoryStore());
            s.SetTv("tv1", "Samsung");
            s.SetKnownTvModes(new[] { TvMode.Default });

            s.SetTv("TV1", "Samsung S95D");  // same screen, new name: modes stay
            Assert.Single(s.KnownTvModes);
            Assert.Equal("Samsung S95D", s.TvName);

            s.SetTv("tv2", "LG");
            Assert.Empty(s.KnownTvModes);
        }

        [Fact]
        public void ClearingTheTv_DetectsItAutomaticallyAgain()
        {
            var s = new TvSwitchSettings(new JsonMemoryStore());
            s.SetTv("tv1", "Samsung");
            s.SetTv("  ", "ignored");
            Assert.Null(s.TvDevicePath);
            Assert.Null(s.TvName);
        }

        [Fact]
        public void DamagedFile_FallsBackToUsableValues()
        {
            var store = new JsonMemoryStore();
            store.Files["tv.json"] = """
                {"TvDevicePath":"","TvName":"x","Width":0,"Height":2160,"Hz":60,"MonitorDevicePaths":null,"OnTv":true,"KnownTvModes":[null,{"Width":1920,"Height":1080,"Hz":60}]}
                """;
            var s = new TvSwitchSettings(store);
            Assert.Null(s.TvDevicePath);
            Assert.Null(s.TvName);
            Assert.Equal(TvMode.Default, s.Mode);
            Assert.Empty(s.MonitorDevicePaths);
            Assert.True(s.OnTv);
            Assert.Equal(new[] { new TvMode(1920, 1080, 60) }, s.KnownTvModes);
        }

        [Fact]
        public void ListsHandedOutAreCopies()
        {
            var s = new TvSwitchSettings(new JsonMemoryStore());
            s.RememberMonitors(new[] { "left" });
            var list = (List<string>)s.MonitorDevicePaths;
            list.Add("intruder");
            Assert.Equal(new[] { "left" }, s.MonitorDevicePaths);
        }
    }
}
