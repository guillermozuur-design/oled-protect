using OledProtect.Features.TaskbarDim;
using System.Windows;

namespace OledProtect.Tests.Features.TaskbarDim
{
    public class TaskbarDimTests
    {
        private static readonly Rect Monitor = new(0, 0, 2560, 1440);
        private static readonly Rect Bottom = new(0, 1392, 2560, 48);

        [Fact]
        public void DimsOnlyAfterFiveSecondsWithoutTheMouse()
        {
            var t = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            Assert.False(TaskbarDimRules.ShouldDim(t, t.AddSeconds(4.9)));
            Assert.True(TaskbarDimRules.ShouldDim(t, t.AddSeconds(5)));
        }

        [Fact]
        public void MouseNearTheTaskbarCounts()
        {
            Assert.True(TaskbarDimRules.IsNear(Bottom, new Point(1000, 1420)));  // on it
            Assert.True(TaskbarDimRules.IsNear(Bottom, new Point(1000, 1375)));  // just above it
            Assert.False(TaskbarDimRules.IsNear(Bottom, new Point(1000, 900)));  // far away
        }

        [Fact]
        public void MouseAtOneTaskbarCountsForAll()
        {
            var second = new Rect(2560, 1392, 2560, 48);
            Assert.True(TaskbarDimRules.IsNearAny(new[] { Bottom, second }, new Point(3000, 1420)));  // on the second screen's
            Assert.False(TaskbarDimRules.IsNearAny(new[] { Bottom, second }, new Point(3000, 600)));  // away from both
        }

        [Fact]
        public void Rule31_ADimmedTaskbarThatSlidAboveItsShade_GetsItBackOnTop()
        {
            Assert.True(TaskbarDimRules.NeedsRaise(dimmed: true, taskbarAboveShade: true));   // e.g. a screen back from black
            Assert.False(TaskbarDimRules.NeedsRaise(dimmed: true, taskbarAboveShade: false)); // already fine: nothing to do
            Assert.False(TaskbarDimRules.NeedsRaise(dimmed: false, taskbarAboveShade: true)); // lit up: the taskbar may be on top
        }

        [Fact]
        public void Rule32_FullScreenOnOneScreen_KeepsOnlyThatTaskbarLit()
        {
            var right = new Rect(2560, 0, 2560, 1440);
            Assert.False(TaskbarDimRules.DimsOn(dimAll: true, Monitor, fullScreenMonitor: Monitor)); // the game's screen
            Assert.True(TaskbarDimRules.DimsOn(dimAll: true, right, fullScreenMonitor: Monitor));    // the other screen dims
            Assert.True(TaskbarDimRules.DimsOn(dimAll: true, Monitor, fullScreenMonitor: null));
        }

        [Fact]
        public void Rule33_WhenTheyAreAllLit_NoScreenDims()
        {
            Assert.False(TaskbarDimRules.DimsOn(dimAll: false, Monitor, fullScreenMonitor: null));
            Assert.False(TaskbarDimRules.DimsOn(dimAll: false, new Rect(2560, 0, 2560, 1440), fullScreenMonitor: Monitor));
        }

        [Fact]
        public void HiddenTaskbarIsNotDimmed()
        {
            Assert.True(TaskbarDimRules.IsShown(Bottom, Monitor));
            Assert.False(TaskbarDimRules.IsShown(new Rect(0, 1438, 2560, 48), Monitor)); // auto-hide: a 2 px sliver
        }

        private sealed class MemoryStore : OledProtect.Storage.Interfaces.IAppDataFileStore
        {
            public readonly Dictionary<string, object> Files = new();
            public T? Read<T>(string fileName) => Files.TryGetValue(fileName, out var v) ? (T)v : default;
            public bool TryWrite<T>(string fileName, T value) { Files[fileName] = value!; return true; }
        }

        [Fact]
        public void Setting_OffByDefault_SavedAndAnnounced()
        {
            var store = new MemoryStore();
            var s = new TaskbarDimSettings(store);
            int changes = 0;
            s.Changed += () => changes++;
            Assert.False(s.Enabled);
            s.SetEnabled(true);
            s.SetEnabled(true);
            Assert.Equal(1, changes);
            Assert.True(new TaskbarDimSettings(store).Enabled);
        }
    }
}
