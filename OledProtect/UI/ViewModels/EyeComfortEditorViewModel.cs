using OledProtect.Features.BrightnessSchedule.Services;
using OledProtect.Features.EyeComfort;

namespace OledProtect.UI.ViewModels
{
    /// <summary>
    /// The Oogrust tab in the settings window. Every change goes straight to <see cref="EyeComfortSettings"/> (the
    /// service puts it on the screens within half a second, rule 8); a change made elsewhere (quick panel, the
    /// schedule, the scroll wheel) is shown here as well.
    /// </summary>
    public class EyeComfortEditorViewModel : ViewModelBase
    {
        private readonly IEyeComfortService _service;
        private readonly EyeComfortSettings _settings;
        private readonly Action<Action> _post;
        private bool _enabled;
        private int _warmth;
        private int _brightness;
        private bool _scheduleEnabled;
        private string _start;
        private string _end;
        private bool _softTransition;
        private string _status = "";
        private string _error = "";

        /// <param name="post">Runs an action on the UI thread; the service's events may come from any thread.</param>
        public EyeComfortEditorViewModel(IEyeComfortService service, Action<Action> post)
        {
            ArgumentNullException.ThrowIfNull(service);
            ArgumentNullException.ThrowIfNull(post);
            _service = service;
            _settings = service.Settings;
            _post = post;
            _enabled = service.IsEnabled;
            _warmth = _settings.Warmth;
            _brightness = _settings.Brightness;
            _scheduleEnabled = _settings.ScheduleEnabled;
            _start = _settings.Start;
            _end = _settings.End;
            _softTransition = _settings.SoftTransition;

            _service.Changed += () => _post(Reload);
            _settings.Changed += () => _post(Reload);
        }

        /// <summary>On or off, the same as the quick-panel row (rule 1).</summary>
        public bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                OnPropertyChanged();
                _ = _service.SetEnabledAsync(value);
            }
        }

        /// <summary>0-100 % (rule 6).</summary>
        public int Warmth
        {
            get => _warmth;
            set
            {
                int v = Math.Clamp(value, EyeComfortColor.MinWarmth, EyeComfortColor.MaxWarmth);
                if (_warmth == v) return;
                _warmth = v;
                OnPropertyChanged();
                OnPropertyChanged(nameof(WarmthText));
                _settings.SetWarmth(v);
            }
        }

        public string WarmthText => $"{_warmth} %";

        /// <summary>5-100 % (rule 7).</summary>
        public int Brightness
        {
            get => _brightness;
            set
            {
                int v = Math.Clamp(value, EyeComfortSettings.MinBrightness, EyeComfortSettings.MaxBrightness);
                if (_brightness == v) return;
                _brightness = v;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BrightnessText));
                _settings.SetBrightness(v);
            }
        }

        public string BrightnessText => $"{_brightness} %";

        /// <summary>"Vanzelf aan op tijden" (rule 9).</summary>
        public bool ScheduleEnabled
        {
            get => _scheduleEnabled;
            set
            {
                if (_scheduleEnabled == value) return;
                _scheduleEnabled = value;
                OnPropertyChanged();
                SaveSchedule();
            }
        }

        public string Start
        {
            get => _start;
            set
            {
                _start = value ?? "";
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsStartValid));
                SaveSchedule();
            }
        }

        public string End
        {
            get => _end;
            set
            {
                _end = value ?? "";
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsEndValid));
                SaveSchedule();
            }
        }

        public bool IsStartValid => BrightnessScheduleCalculator.ParseTime(_start) != null;

        public bool IsEndValid => BrightnessScheduleCalculator.ParseTime(_end) != null;

        /// <summary>"Zacht overgaan" (rule 10).</summary>
        public bool SoftTransition
        {
            get => _softTransition;
            set
            {
                if (_softTransition == value) return;
                _softTransition = value;
                OnPropertyChanged();
                _settings.SetSoftTransition(value);
            }
        }

        /// <summary>Under the times, in grey: saved.</summary>
        public string Status
        {
            get => _status;
            private set { _status = value; OnPropertyChanged(); }
        }

        /// <summary>Under the times, in red: what is wrong with them (empty when nothing is).</summary>
        public string Error
        {
            get => _error;
            private set { _error = value; OnPropertyChanged(); }
        }

        private void SaveSchedule()
        {
            string? problem =
                !IsStartValid || !IsEndValid ? "Gebruik tijden als 21:00 of 07:30."
                : BrightnessScheduleCalculator.ParseTime(_start) == BrightnessScheduleCalculator.ParseTime(_end) ? "Begin- en eindtijd zijn hetzelfde."
                : null;
            Error = problem ?? "";

            if (problem != null)
            {
                // The on/off switch is always saved; the times keep their last good value until they are fixed.
                _settings.SetSchedule(_scheduleEnabled, _settings.Start, _settings.End);
                Status = "";
                return;
            }

            _settings.SetSchedule(_scheduleEnabled, _start, _end);
            Status = _scheduleEnabled ? $"Opgeslagen ✓  Oogrust gaat om {_settings.Start} aan en om {_settings.End} uit." : "Opgeslagen ✓";
        }

        /// <summary>Shows what the settings say now, without overwriting a time that is being typed.</summary>
        private void Reload()
        {
            Set(ref _enabled, _service.IsEnabled, nameof(Enabled));
            Set(ref _warmth, _settings.Warmth, nameof(Warmth), nameof(WarmthText));
            Set(ref _brightness, _settings.Brightness, nameof(Brightness), nameof(BrightnessText));
            Set(ref _scheduleEnabled, _settings.ScheduleEnabled, nameof(ScheduleEnabled));
            Set(ref _softTransition, _settings.SoftTransition, nameof(SoftTransition));
            // Only a time that really differs (so "9:00" being typed is not turned into "09:00" under the caret).
            if (IsStartValid && BrightnessScheduleCalculator.ParseTime(_start) != BrightnessScheduleCalculator.ParseTime(_settings.Start))
                Set(ref _start, _settings.Start, nameof(Start), nameof(IsStartValid));
            if (IsEndValid && BrightnessScheduleCalculator.ParseTime(_end) != BrightnessScheduleCalculator.ParseTime(_settings.End))
                Set(ref _end, _settings.End, nameof(End), nameof(IsEndValid));
        }

        private void Set<T>(ref T field, T value, params string[] names)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            foreach (var name in names) OnPropertyChanged(name);
        }
    }
}
