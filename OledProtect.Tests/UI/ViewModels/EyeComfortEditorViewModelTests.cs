using OledProtect.Features.EyeComfort;
using OledProtect.UI.ViewModels;

namespace OledProtect.Tests.UI.ViewModels
{
    /// <summary>The Oogrust tab: what it shows and what it writes to the settings (rules 1, 6-10).</summary>
    public class EyeComfortEditorViewModelTests
    {
        private sealed class FakeService : IEyeComfortService
        {
            public EyeComfortSettings Settings { get; } = new();
            public bool IsEnabled => Settings.Enabled;
            public int Brightness => Settings.Brightness;
            public event Action? Changed;
            public List<bool> Requests { get; } = new();

            public void Toggle() => _ = SetEnabledAsync(!IsEnabled);

            public Task SetEnabledAsync(bool enabled)
            {
                Requests.Add(enabled);
                Settings.SetEnabled(enabled);
                Changed?.Invoke();
                return Task.CompletedTask;
            }

            public int TurnBrightness(int notches) => 0;
            public void Start() { }
            public Task SwitchOffForExitAsync() => Task.CompletedTask;
        }

        private static (FakeService Service, EyeComfortEditorViewModel Vm) Create()
        {
            var service = new FakeService();
            return (service, new EyeComfortEditorViewModel(service, a => a()));
        }

        [Fact]
        public void Shows_the_defaults()
        {
            var (_, vm) = Create();

            Assert.False(vm.Enabled);
            Assert.Equal(60, vm.Warmth);
            Assert.Equal("60 %", vm.WarmthText);
            Assert.Equal(35, vm.Brightness);
            Assert.Equal("35 %", vm.BrightnessText);
            Assert.False(vm.ScheduleEnabled);
            Assert.Equal("21:00", vm.Start);
            Assert.Equal("07:00", vm.End);
            Assert.True(vm.SoftTransition);
        }

        [Fact]
        public void Rule01_the_switch_turns_Oogrust_on_and_off_through_the_service()
        {
            var (service, vm) = Create();

            vm.Enabled = true;
            vm.Enabled = false;

            Assert.Equal(new[] { true, false }, service.Requests);
            Assert.False(service.IsEnabled);
        }

        [Fact]
        public void Rule01_a_change_from_the_quick_panel_shows_in_the_tab()
        {
            var (service, vm) = Create();
            var changed = new List<string?>();
            vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            service.Toggle();

            Assert.True(vm.Enabled);
            Assert.Contains(nameof(vm.Enabled), changed);
        }

        [Fact]
        public void Rule06_and_07_sliders_save_warmth_and_brightness_within_their_range()
        {
            var (service, vm) = Create();

            vm.Warmth = 80;
            vm.Brightness = 50;
            Assert.Equal(80, service.Settings.Warmth);
            Assert.Equal(50, service.Settings.Brightness);

            vm.Warmth = 150;
            vm.Brightness = 1;
            Assert.Equal(100, service.Settings.Warmth);
            Assert.Equal(5, service.Settings.Brightness);
            Assert.Equal("5 %", vm.BrightnessText);
        }

        [Fact]
        public void Rule12_the_scroll_wheel_brightness_shows_in_the_tab()
        {
            var (service, vm) = Create();

            service.Settings.SetBrightness(45);

            Assert.Equal(45, vm.Brightness);
        }

        [Fact]
        public void Rule09_schedule_and_times_are_saved()
        {
            var (service, vm) = Create();

            vm.ScheduleEnabled = true;
            vm.Start = "22:30";
            vm.End = "6:15";

            Assert.True(service.Settings.ScheduleEnabled);
            Assert.Equal("22:30", service.Settings.Start);
            Assert.Equal("06:15", service.Settings.End);
            Assert.StartsWith("Opgeslagen", vm.Status);
            Assert.Equal("6:15", vm.End); // what is typed is not rewritten under the caret
        }

        [Fact]
        public void Rule09_an_invalid_time_is_not_saved_and_is_marked()
        {
            var (service, vm) = Create();

            vm.Start = "22:6";

            Assert.False(vm.IsStartValid);
            Assert.Equal("21:00", service.Settings.Start);
            Assert.Equal("Gebruik tijden als 21:00 of 07:30.", vm.Error);
            Assert.Equal("", vm.Status);

            vm.Start = "22:00";
            Assert.Equal("", vm.Error); // fixed: the red line goes away
            Assert.StartsWith("Opgeslagen", vm.Status);
        }

        [Fact]
        public void Rule09_the_schedule_switch_is_saved_even_while_a_time_is_wrong()
        {
            var (service, vm) = Create();
            vm.ScheduleEnabled = true;
            vm.Start = "25:00";

            vm.ScheduleEnabled = false;

            Assert.False(service.Settings.ScheduleEnabled);
            Assert.Equal("21:00", service.Settings.Start); // the last good time stays

            service.Settings.SetWarmth(80); // any change makes the tab show the settings again
            Assert.False(vm.ScheduleEnabled);
        }

        [Fact]
        public void Rule09_the_same_begin_and_end_time_is_not_saved()
        {
            var (service, vm) = Create();

            vm.End = "21:00";

            Assert.Equal("07:00", service.Settings.End);
            Assert.Equal("Begin- en eindtijd zijn hetzelfde.", vm.Error);
        }

        [Fact]
        public void Rule10_soft_transition_is_saved()
        {
            var (service, vm) = Create();

            vm.SoftTransition = false;

            Assert.False(service.Settings.SoftTransition);
        }

        [Fact]
        public void Events_from_another_thread_go_through_the_ui_dispatcher()
        {
            var service = new FakeService();
            var posted = new List<Action>();
            var vm = new EyeComfortEditorViewModel(service, posted.Add);

            service.Settings.SetWarmth(90);

            Assert.Equal(60, vm.Warmth);
            posted.ForEach(a => a());
            Assert.Equal(90, vm.Warmth);
        }
    }
}
