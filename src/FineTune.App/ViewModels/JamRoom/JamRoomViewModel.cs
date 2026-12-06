// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.Models;
using FineTune.Services;

// Shared Jam Room value types. They stay in FineTune.ViewModels because FineTune.Components.JamPickerButton and the
// metronome card consume them from there; this file supersedes the former monolithic
// src/FineTune.App/ViewModels/JamRoomViewModel.cs (+ JamRoomViewModel.EQ.cs), which must not coexist with it.
namespace FineTune.ViewModels
{
    /// <summary>One entry of a Jam Room picker menu (capture / monitor device, backing app). <c>Id == null</c> = default / none.</summary>
    public sealed record JamChoice(string? Id, string Label, string? Detail = null, bool IsSelected = false);

    /// <summary>Metronome beat pulse (drives the shape-morphing beat dots).</summary>
    public sealed class JamBeatEventArgs : EventArgs
    {
        public JamBeatEventArgs(int beatInBar, int beatsPerBar, bool isAccent, bool isCountIn)
        {
            BeatInBar = beatInBar;
            BeatsPerBar = beatsPerBar;
            IsAccent = isAccent;
            IsCountIn = isCountIn;
        }

        /// <summary>0-based beat within the bar.</summary>
        public int BeatInBar { get; }

        public int BeatsPerBar { get; }

        /// <summary>First beat of the bar with "Accent first beat" on.</summary>
        public bool IsAccent { get; }

        /// <summary>The beat belongs to a recording count-in.</summary>
        public bool IsCountIn { get; }
    }
}

namespace FineTune.ViewModels.JamRoom
{
    /// <summary>settings.jamRoom changed (snapshots before / after; both are copies).</summary>
    public sealed class JamSettingsChangedEventArgs : EventArgs
    {
        public JamSettingsChangedEventArgs(JamRoomSettings oldSettings, JamRoomSettings newSettings)
        {
            OldSettings = oldSettings;
            NewSettings = newSettings;
        }

        public JamRoomSettings OldSettings { get; }

        public JamRoomSettings NewSettings { get; }
    }

    /// <summary>
    /// Root view model of the Jam Room (popup "Jam" tab and the pop-out <c>JamRoomWindow</c>; both share one instance).
    /// Wraps <see cref="JamRoomService"/> (state machine, settings.jamRoom, 30 Hz status polling while a view is
    /// attached) and <see cref="RecordingService"/>. Owns the room lifecycle (start / stop, status chip, error banner),
    /// the metronome / tuner / recording state consumed by the <c>MetronomeViewModel</c> / <c>TunerViewModel</c> /
    /// <c>RecordBarViewModel</c> facades, and the card view models <see cref="Input"/> (<see cref="InputCardViewModel"/>)
    /// and <see cref="Backing"/> (<see cref="BackingCardViewModel"/>). Further parts can be shared between the popup tab
    /// and the pop-out window with <see cref="GetPart{T}"/>.
    /// WinUI-free: values are plain numbers / strings; views format nothing themselves.
    /// </summary>
    public sealed partial class JamRoomViewModel : ObservableObject, IDisposable
    {
        /// <summary>Win32 E_ACCESSDENIED: capture blocked by Settings › Privacy › Microphone.</summary>
        public const int AccessDeniedHResult = unchecked((int)0x80070005);

        public const string MicrophoneSettingsUri = "ms-settings:privacy-microphone";

        public const string MicrophoneAccessText = "Microphone access is off for desktop apps.";

        public const string LatencyTipText = InputCardViewModel.LatencyTipText;

        /// <summary>A4 reference step (Hz) of the tuner +/− buttons.</summary>
        public const double A4Step = 1.0;

        public const double MeterFloorDb = JamFormat.MeterFloorDb;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private readonly JamRoomService _jam;
        private readonly RecordingService _recorder;
        private readonly AudioEngineCoordinator _coordinator;
        private readonly IClock _clock;
        private readonly DateTimeOffset _epoch;
        private readonly Dictionary<Type, object> _parts = new();
        private JamRoomSettings _s;
        private JamStatus _status = JamStatus.Stopped;
        private EngineResult _lastStartResult = EngineResult.Ok;
        private RecordingSession? _recording;
        private int _viewCount;
        private int _lastBeatIndex = -1;
        private int _currentBeat = -1;
        private string? _lastRecordingPath;
        private string? _lastRecordingName;
        private bool _disposed;

        public JamRoomViewModel(JamRoomService jam, RecordingService recorder, AudioEngineCoordinator coordinator, IClock? clock = null)
        {
            _jam = jam ?? throw new ArgumentNullException(nameof(jam));
            _recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
            _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
            _clock = clock ?? SystemClock.Instance;
            _epoch = _clock.UtcNow;
            _s = _jam.Settings;
            _status = _jam.Status;

            ToggleRunCommand = new RelayCommand(ToggleRun);
            StartCommand = new RelayCommand(() => Start(), () => CanStart);
            StopCommand = new RelayCommand(Stop, () => CanStop);
            PopOutCommand = new RelayCommand(() => PopOutRequested?.Invoke(this, EventArgs.Empty));
            OpenMicrophoneSettingsCommand = new RelayCommand(() => OpenUriRequested?.Invoke(this, MicrophoneSettingsUri));
            ToggleRecordCommand = new RelayCommand(ToggleRecord, () => CanToggleRecord);
            OpenFolderCommand = new RelayCommand(OpenFolder);
            OpenLastRecordingCommand = new RelayCommand(OpenLastRecording, () => HasLastRecording);
            IncreaseBpmCommand = new RelayCommand(() => StepBpm(+1), () => CanIncreaseBpm);
            DecreaseBpmCommand = new RelayCommand(() => StepBpm(-1), () => CanDecreaseBpm);
            TapTempoCommand = new RelayCommand(() => TapTempo());
            IncreaseA4Command = new RelayCommand(() => StepA4(+1), () => CanIncreaseA4);
            DecreaseA4Command = new RelayCommand(() => StepA4(-1), () => CanDecreaseA4);

            Input = new InputCardViewModel(this);
            Backing = new BackingCardViewModel(this);

            _jam.PropertyChanged += OnJamPropertyChanged;
            _jam.StatusUpdated += OnJamStatusUpdated;
            _recorder.RecordingFinished += OnRecordingFinished;
            AttachRecording(_jam.ActiveRecording);
        }

        // ================================================================== services / parts

        public JamRoomService Service => _jam;

        public RecordingService Recorder => _recorder;

        public AudioEngineCoordinator Coordinator => _coordinator;

        public IClock Clock => _clock;

        /// <summary>Time since this view model was created (VU meter ballistics time base).</summary>
        public TimeSpan Now => _clock.UtcNow - _epoch;

        /// <summary>Input card: capture device / channel, gain, gate, EQ, reverb, monitor, input VU, latency.</summary>
        public InputCardViewModel Input { get; }

        /// <summary>Backing card: playing-app picker, level, mute, ducking.</summary>
        public BackingCardViewModel Backing { get; }

        /// <summary>
        /// Returns the shared part view model of type <typeparamref name="T"/>, creating it with <paramref name="factory"/>
        /// on first use (e.g. <c>room.GetPart(r =&gt; new MetronomeViewModel(r))</c>). Parts implementing
        /// <see cref="IDisposable"/> are disposed with the room.
        /// </summary>
        public T GetPart<T>(Func<JamRoomViewModel, T> factory) where T : class
        {
            ArgumentNullException.ThrowIfNull(factory);
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_parts.TryGetValue(typeof(T), out var existing)) return (T)existing;
            var part = factory(this) ?? throw new InvalidOperationException("The part factory returned null.");
            _parts[typeof(T)] = part;
            return part;
        }

        /// <summary>The pop-out button was pressed (the shell opens / focuses <c>JamRoomWindow</c>).</summary>
        public event EventHandler? PopOutRequested;

        /// <summary>A view should launch this URI (e.g. <see cref="MicrophoneSettingsUri"/>).</summary>
        public event EventHandler<string>? OpenUriRequested;

        /// <summary>"Open folder": the view opens this folder in Explorer.</summary>
        public event EventHandler<string>? OpenFolderRequested;

        /// <summary>Last recording chip: the view opens this file with the default app.</summary>
        public event EventHandler<string>? OpenFileRequested;

        /// <summary>A metronome beat arrived (status poll saw a new beat index).</summary>
        public event EventHandler<JamBeatEventArgs>? Beat;

        /// <summary>settings.jamRoom changed (any writer). Raised after <see cref="Settings"/> is updated.</summary>
        public event EventHandler<JamSettingsChangedEventArgs>? SettingsChanged;

        /// <summary>A status poll arrived (30 Hz while a view is attached and the room runs). Raised after the cards updated.</summary>
        public event EventHandler<JamStatus>? StatusUpdated;

        /// <summary>Current settings.jamRoom snapshot (do not mutate; write through <see cref="UpdateSettings"/>).</summary>
        public JamRoomSettings Settings => _s;

        /// <summary>Latest engine status (<see cref="JamStatus.Stopped"/> while idle).</summary>
        public JamStatus Status => _status;

        /// <summary>Persists a settings change (normalized) and reconfigures the running chain.</summary>
        public void UpdateSettings(Action<JamRoomSettings> mutate)
        {
            ArgumentNullException.ThrowIfNull(mutate);
            if (_disposed) return;
            _jam.UpdateSettings(mutate);
            // JamRoomService raises PropertyChanged(Settings) → Reload(); reload again in case it was suppressed.
            Reload();
        }

        // ================================================================== view lifetime

        /// <summary>A view became visible (popup Jam tab selected while the popup is open, or the window shown).
        /// Status polling runs while at least one view is attached.</summary>
        public void AttachView()
        {
            if (_disposed) return;
            _viewCount++;
            if (_viewCount == 1)
            {
                Reload();
                _jam.SetVisible(true);
                Input.RaiseDeviceLabels();
                Backing.RaiseAppLabels();
                OnPropertyChanged(nameof(IsViewAttached));
            }
        }

        /// <summary>Counterpart of <see cref="AttachView"/>.</summary>
        public void DetachView()
        {
            if (_viewCount == 0) return;
            _viewCount--;
            if (_viewCount == 0)
            {
                _jam.SetVisible(false);
                ResetMeters();
                OnPropertyChanged(nameof(IsViewAttached));
            }
        }

        public bool IsViewAttached => _viewCount > 0;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_viewCount > 0) _jam.SetVisible(false);
            _viewCount = 0;
            _jam.PropertyChanged -= OnJamPropertyChanged;
            _jam.StatusUpdated -= OnJamStatusUpdated;
            _recorder.RecordingFinished -= OnRecordingFinished;
            AttachRecording(null);
            Input.Dispose();
            Backing.Dispose();
            foreach (var part in _parts.Values)
            {
                if (part is IDisposable d) d.Dispose();
            }
            _parts.Clear();
        }

        // ================================================================== room state

        public IRelayCommand ToggleRunCommand { get; }

        public IRelayCommand StartCommand { get; }

        public IRelayCommand StopCommand { get; }

        public IRelayCommand PopOutCommand { get; }

        public IRelayCommand OpenMicrophoneSettingsCommand { get; }

        public JamRoomState State => _jam.State;

        public bool IsActive => _jam.IsActive;

        public bool IsIdle => !_jam.IsActive;

        public bool IsStarting => _jam.State == JamRoomState.Starting;

        /// <summary>Live or recording (audio flows).</summary>
        public bool IsLive => _jam.State is JamRoomState.Live or JamRoomState.Recording;

        public bool CanStart => _jam.CanStart;

        public bool CanStop => _jam.CanStop;

        public string? ErrorMessage => IsMicrophoneAccessDenied ? MicrophoneAccessText : _jam.ErrorMessage;

        public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

        /// <summary>
        /// Capture was refused with E_ACCESSDENIED (Settings › Privacy › Microphone off for desktop apps): the input
        /// card shows <see cref="MicrophoneAccessText"/> with an "Open Settings" action.
        /// </summary>
        public bool IsMicrophoneAccessDenied =>
            (_jam.State == JamRoomState.Error && (int)_lastStartResult == AccessDeniedHResult)
            || _status.LastError == AccessDeniedHResult
            || (_jam.State == JamRoomState.Error && (_jam.ErrorMessage?.Contains("0x80070005", StringComparison.OrdinalIgnoreCase) ?? false));

        /// <summary>Header status chip: "Off", "Starting…", "Live", "Count-in", "Recording", "Error".</summary>
        public string StatusText => _jam.State switch
        {
            JamRoomState.Starting => "Starting…",
            JamRoomState.Live => "Live",
            JamRoomState.Recording => IsCountingIn ? "Count-in" : "Recording",
            JamRoomState.Error => "Error",
            _ => "Off",
        };

        /// <summary>Material Symbols glyph of the status chip.</summary>
        public string StatusGlyph => _jam.State switch
        {
            JamRoomState.Starting => JamGlyphs.HourglassEmpty,
            JamRoomState.Live => JamGlyphs.GraphicEq,
            JamRoomState.Recording => JamGlyphs.FiberManualRecord,
            JamRoomState.Error => JamGlyphs.Error,
            _ => JamGlyphs.PowerSettingsNew,
        };

        /// <summary>Narrator text of the status chip ("Jam Room live").</summary>
        public string StatusAutomationText => "Jam Room " + StatusText.TrimEnd('…').ToLowerInvariant();

        /// <summary>Main button text.</summary>
        public string RunButtonText => _jam.IsActive ? "Stop" : "Start jamming";

        /// <summary>Main button glyph (play / stop).</summary>
        public string RunButtonGlyph => _jam.IsActive ? JamGlyphs.Stop : JamGlyphs.PlayArrow;

        /// <summary>Starts the room. Returns the engine result (failure → <see cref="ErrorMessage"/>).</summary>
        public EngineResult Start()
        {
            if (_disposed) return EngineResult.NotInitialized;
            var r = _jam.Start();
            _lastStartResult = r;
            if (_viewCount > 0) _jam.PollNow();
            RaiseError();
            return r;
        }

        public void Stop()
        {
            _lastStartResult = EngineResult.Ok;
            _jam.Stop();
            RaiseError();
        }

        private void ToggleRun()
        {
            if (_jam.CanStop) Stop();
            else Start();
        }

        // ================================================================== metronome

        public IRelayCommand IncreaseBpmCommand { get; }

        public IRelayCommand DecreaseBpmCommand { get; }

        public IRelayCommand TapTempoCommand { get; }

        public bool MetronomeEnabled
        {
            get => _s.MetronomeEnabled;
            set { if (value != _s.MetronomeEnabled) UpdateSettings(s => s.MetronomeEnabled = value); }
        }

        public int MinBpm => JamRoomSettings.MinBpm;

        public int MaxBpm => JamRoomSettings.MaxBpm;

        public int Bpm
        {
            get => _s.MetronomeBpm;
            set
            {
                int v = Math.Clamp(value, JamRoomSettings.MinBpm, JamRoomSettings.MaxBpm);
                if (v != _s.MetronomeBpm) UpdateSettings(s => s.MetronomeBpm = v);
            }
        }

        public string BpmText => _s.MetronomeBpm.ToString(Inv);

        public bool CanIncreaseBpm => _s.MetronomeBpm < JamRoomSettings.MaxBpm;

        public bool CanDecreaseBpm => _s.MetronomeBpm > JamRoomSettings.MinBpm;

        /// <summary>+/− buttons (1 BPM); PageUp / PageDown in the view use ±10.</summary>
        public void StepBpm(int delta) => Bpm = _s.MetronomeBpm + delta;

        /// <summary>Tap tempo: returns the BPM once two taps fall within 2 s.</summary>
        public double? TapTempo()
        {
            if (_disposed) return null;
            var bpm = _jam.Tap();
            OnPropertyChanged(nameof(TapCount));
            return bpm;
        }

        public int TapCount => _jam.TapTempo.TapCount;

        public IReadOnlyList<TimeSignature> TimeSignatures => TimeSignatureExtensions.All;

        /// <summary>Index into <see cref="TimeSignatures"/> (2/4, 3/4, 4/4, 6/8).</summary>
        public int TimeSignatureIndex
        {
            get => IndexOfSignature(_s.TimeSignature);
            set
            {
                if (value < 0 || value >= TimeSignatureExtensions.All.Count) return;
                var ts = TimeSignatureExtensions.All[value];
                if (ts != _s.TimeSignature) UpdateSettings(s => s.TimeSignature = ts);
            }
        }

        public int BeatsPerBar => _s.TimeSignature.BeatsPerBar();

        public string TimeSignatureText => _s.TimeSignature.Label();

        public bool AccentFirstBeat
        {
            get => _s.AccentFirstBeat;
            set { if (value != _s.AccentFirstBeat) UpdateSettings(s => s.AccentFirstBeat = value); }
        }

        public double MetronomeLevelPercent
        {
            get => Math.Round(_s.MetronomeLevel * 100);
            set => SetLevel(value, _s.MetronomeLevel, (s, v) => s.MetronomeLevel = v);
        }

        public string MetronomeLevelText => JamFormat.Percent(_s.MetronomeLevel);

        /// <summary>Count-in bars before recording (0 = off, 1, 2) — also the segmented index.</summary>
        public int CountInBars
        {
            get => _s.CountInBars;
            set
            {
                int v = Math.Clamp(value, 0, JamRoomSettings.MaxCountInBars);
                if (v != _s.CountInBars) UpdateSettings(s => s.CountInBars = v);
            }
        }

        /// <summary>Beat within the bar that is sounding now (-1 = none).</summary>
        public int CurrentBeat
        {
            get => _currentBeat;
            private set => SetProperty(ref _currentBeat, value);
        }

        public bool IsCountingIn => _jam.IsCountingIn;

        public int CountInBeatsRemaining => _jam.CountInBeatsRemaining;

        /// <summary>"Count-in · 3" while the engine counts in.</summary>
        public string CountInText => IsCountingIn ? "Count-in · " + Math.Max(1, _jam.CountInBeatsRemaining).ToString(Inv) : string.Empty;

        // ================================================================== tuner

        public IRelayCommand IncreaseA4Command { get; }

        public IRelayCommand DecreaseA4Command { get; }

        public bool TunerEnabled
        {
            get => _s.TunerEnabled;
            set { if (value != _s.TunerEnabled) UpdateSettings(s => s.TunerEnabled = value); }
        }

        /// <summary>A pitch with enough confidence is detected.</summary>
        public bool HasPitch => IsLive && _s.TunerEnabled && _status.HasPitch;

        public string NoteName => HasPitch ? TunerMath.NoteName(_status.TunerNote) : "–";

        public string OctaveText => HasPitch ? TunerMath.Octave(_status.TunerNote).ToString(Inv) : string.Empty;

        /// <summary>Needle position −50…+50 cents (0 without pitch, so the needle springs back to centre).</summary>
        public double Cents => HasPitch ? Math.Clamp(_status.TunerCents, -50f, 50f) : 0;

        public string CentsText
        {
            get
            {
                if (!HasPitch) return string.Empty;
                double c = Math.Round(Cents);
                if (Math.Abs(c) < 0.5) return "0 ¢";
                return (c > 0 ? "+" : "−") + Math.Abs(c).ToString("0", Inv) + " ¢";
            }
        }

        public bool IsInTune => HasPitch && TunerMath.IsInTune(_status.TunerCents);

        public bool IsFlat => HasPitch && !IsInTune && _status.TunerCents < 0;

        public bool IsSharp => HasPitch && !IsInTune && _status.TunerCents > 0;

        public string FrequencyText => HasPitch ? _status.TunerHz.ToString("0.0", Inv) + " Hz" : string.Empty;

        /// <summary>"In tune", "Flat", "Sharp", "Play a note", "Tuner off", "Start the room to tune".</summary>
        public string TunerHint
        {
            get
            {
                if (!_s.TunerEnabled) return "Tuner off";
                if (!IsLive) return "Start the room to tune";
                if (!HasPitch) return "Play a note";
                return IsInTune ? "In tune" : IsFlat ? "Flat" : "Sharp";
            }
        }

        /// <summary>Narrator summary of the tuner reading.</summary>
        public string TunerAutomationText => HasPitch
            ? string.Format(Inv, "{0}{1}, {2}, {3}", NoteName, OctaveText, CentsText.Replace("¢", "cents", StringComparison.Ordinal), TunerHint)
            : TunerHint;

        public double MinA4Hz => JamRoomSettings.MinA4Hz;

        public double MaxA4Hz => JamRoomSettings.MaxA4Hz;

        public double A4Hz
        {
            get => _s.TunerA4Hz;
            set
            {
                if (!double.IsFinite(value)) return;
                double v = Math.Round(Math.Clamp(value, JamRoomSettings.MinA4Hz, JamRoomSettings.MaxA4Hz));
                if (Math.Abs(v - _s.TunerA4Hz) < 1e-6) return;
                UpdateSettings(s => s.TunerA4Hz = v);
            }
        }

        public string A4Text => "A4 = " + _s.TunerA4Hz.ToString("0", Inv) + " Hz";

        public bool CanIncreaseA4 => _s.TunerA4Hz < JamRoomSettings.MaxA4Hz;

        public bool CanDecreaseA4 => _s.TunerA4Hz > JamRoomSettings.MinA4Hz;

        public void StepA4(int direction) => A4Hz = _s.TunerA4Hz + Math.Sign(direction) * A4Step;

        // ================================================================== recording

        public IRelayCommand ToggleRecordCommand { get; }

        public IRelayCommand OpenFolderCommand { get; }

        public IRelayCommand OpenLastRecordingCommand { get; }

        public bool IsRecording => _jam.State == JamRoomState.Recording;

        public bool CanRecord => _jam.CanRecord;

        public bool CanToggleRecord => _jam.CanRecord || IsRecording;

        /// <summary>Segmented "Input / Backing / Mix" index (= <see cref="JamRecordSource"/> value).</summary>
        public int RecordSourceIndex
        {
            get => (int)_s.RecordSource;
            set
            {
                if (value < 0 || value > 2 || value == (int)_s.RecordSource) return;
                UpdateSettings(s => s.RecordSource = (JamRecordSource)value);
            }
        }

        /// <summary>The source can't change while a file is being written.</summary>
        public bool CanChangeRecordSource => !IsRecording;

        public string ElapsedText => _recording?.ElapsedLabel ?? "00:00";

        /// <summary>Position of the wavy progress: fraction of the current minute (loops while recording).</summary>
        public double RecordProgress
        {
            get
            {
                if (_recording is null || _recording.IsCountingIn) return 0;
                double sec = Math.Max(0, _recording.Elapsed.TotalSeconds);
                return (sec % 60.0) / 60.0;
            }
        }

        public string RecordButtonLabel => IsRecording ? "Stop recording" : "Record";

        /// <summary>"Start the room to record", "Ready · Mix", "Count-in · 3", "Recording · Input", "Saved FineTune Jam … .wav".</summary>
        public string RecordStatusText
        {
            get
            {
                if (IsRecording)
                {
                    if (IsCountingIn) return CountInText;
                    return "Recording · " + SourceLabel(_s.RecordSource);
                }
                if (!IsLive) return _lastRecordingName is null ? "Start the room to record" : "Saved " + _lastRecordingName;
                return _lastRecordingName is null ? "Ready · " + SourceLabel(_s.RecordSource) : "Saved " + _lastRecordingName;
            }
        }

        public string OutputFolder => _recorder.OutputFolder;

        public bool HasLastRecording => _lastRecordingPath is not null;

        public string? LastRecordingPath => _lastRecordingPath;

        public string? LastRecordingName => _lastRecordingName;

        /// <summary>Starts (Live) or stops (Recording) a recording.</summary>
        public void ToggleRecord()
        {
            if (_disposed) return;
            if (IsRecording)
            {
                var info = _jam.StopRecording();
                if (info is not null) SetLastRecording(info.FilePath);
            }
            else if (_jam.CanRecord)
            {
                _jam.StartRecording();
            }
            RaiseRecording();
        }

        public static string SourceLabel(JamRecordSource source) => source switch
        {
            JamRecordSource.Input => "Input",
            JamRecordSource.Backing => "Backing",
            _ => "Mix",
        };

        private void OpenFolder()
        {
            string folder = _recorder.OutputFolder;
            try { Directory.CreateDirectory(folder); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            OpenFolderRequested?.Invoke(this, folder);
        }

        private void OpenLastRecording()
        {
            if (_lastRecordingPath is { } p) OpenFileRequested?.Invoke(this, p);
        }

        // ================================================================== event plumbing

        private void OnJamPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(JamRoomService.Settings):
                    Reload();
                    break;
                case nameof(JamRoomService.State):
                    if (!(_jam.State is JamRoomState.Live or JamRoomState.Recording)) _status = _jam.Status;
                    Raise(nameof(State), nameof(IsActive), nameof(IsIdle), nameof(IsStarting), nameof(IsLive), nameof(CanStart),
                        nameof(CanStop), nameof(RunButtonText), nameof(RunButtonGlyph));
                    RaiseStatusChip();
                    StartCommand.NotifyCanExecuteChanged();
                    StopCommand.NotifyCanExecuteChanged();
                    RaiseError();
                    if (!IsLive) ResetMeters();
                    RaiseRecording();
                    RaiseTuner();
                    Input.OnRoomStateChanged();
                    Backing.OnRoomStateChanged();
                    break;
                case nameof(JamRoomService.ErrorMessage):
                    RaiseError();
                    break;
                case nameof(JamRoomService.IsCountingIn):
                case nameof(JamRoomService.CountInBeatsRemaining):
                    Raise(nameof(IsCountingIn), nameof(CountInBeatsRemaining), nameof(CountInText), nameof(RecordStatusText), nameof(RecordProgress));
                    RaiseStatusChip();
                    break;
                case nameof(JamRoomService.ActiveRecording):
                    AttachRecording(_jam.ActiveRecording);
                    RaiseRecording();
                    break;
                case nameof(JamRoomService.IsLatencyHigh):
                    Input.OnLatencyChanged();
                    break;
            }
        }

        private void OnJamStatusUpdated(object? sender, JamStatus st)
        {
            if (_disposed) return;
            bool wasDenied = IsMicrophoneAccessDenied;
            bool wasPitch = HasPitch;
            int oldCountIn = CountInBeatsRemaining;
            _status = st;
            var now = Now;
            Input.OnStatus(st, now);
            Backing.OnStatus(st, now);
            if (wasDenied != IsMicrophoneAccessDenied) RaiseError();
            if (wasPitch || HasPitch) RaiseTuner();
            else OnPropertyChanged(nameof(TunerHint));
            if (oldCountIn != CountInBeatsRemaining) Raise(nameof(CountInBeatsRemaining), nameof(CountInText), nameof(RecordStatusText));
            UpdateBeat(st);
            StatusUpdated?.Invoke(this, st);
        }

        private void UpdateBeat(JamStatus st)
        {
            if (!st.IsRunning || st.BeatIndex < 0 || !_s.MetronomeEnabled)
            {
                _lastBeatIndex = -1;
                CurrentBeat = -1;
                return;
            }
            int beat = st.BeatInBar(_s.TimeSignature);
            if (st.BeatIndex == _lastBeatIndex && beat == _currentBeat) return;
            bool isNewBeat = st.BeatIndex != _lastBeatIndex;
            _lastBeatIndex = st.BeatIndex;
            CurrentBeat = beat;
            if (isNewBeat && beat >= 0)
            {
                bool countIn = st.MetronomeBar < 0 || st.CountInBeatsRemaining > 0;
                Beat?.Invoke(this, new JamBeatEventArgs(beat, BeatsPerBar, beat == 0 && _s.AccentFirstBeat, countIn));
            }
        }

        private void OnRecordingFinished(object? sender, RecordingInfo info)
        {
            if (info.Source is { } src && src.IsJam()) SetLastRecording(info.FilePath);
        }

        private void AttachRecording(RecordingSession? session)
        {
            if (ReferenceEquals(_recording, session)) return;
            if (_recording is not null) _recording.PropertyChanged -= OnRecordingPropertyChanged;
            _recording = session;
            if (_recording is not null) _recording.PropertyChanged += OnRecordingPropertyChanged;
        }

        private void OnRecordingPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(RecordingSession.Elapsed):
                case nameof(RecordingSession.ElapsedLabel):
                    Raise(nameof(ElapsedText), nameof(RecordProgress));
                    break;
                case nameof(RecordingSession.State):
                case nameof(RecordingSession.IsCountingIn):
                    Raise(nameof(IsCountingIn), nameof(CountInBeatsRemaining), nameof(CountInText), nameof(RecordStatusText), nameof(RecordProgress));
                    RaiseStatusChip();
                    break;
            }
        }

        private void SetLastRecording(string path)
        {
            _lastRecordingPath = path;
            _lastRecordingName = Path.GetFileName(path);
            Raise(nameof(HasLastRecording), nameof(LastRecordingPath), nameof(LastRecordingName), nameof(RecordStatusText));
            OpenLastRecordingCommand.NotifyCanExecuteChanged();
        }

        private void RaiseStatusChip() => Raise(nameof(StatusText), nameof(StatusGlyph), nameof(StatusAutomationText));

        private void RaiseError()
        {
            Raise(nameof(ErrorMessage), nameof(HasError), nameof(IsMicrophoneAccessDenied));
            Input.OnMicrophoneAccessChanged();
        }

        private void RaiseTuner() => Raise(nameof(HasPitch), nameof(NoteName), nameof(OctaveText), nameof(Cents), nameof(CentsText), nameof(IsInTune),
            nameof(IsFlat), nameof(IsSharp), nameof(FrequencyText), nameof(TunerHint), nameof(TunerAutomationText));

        private void RaiseRecording()
        {
            Raise(nameof(IsRecording), nameof(CanRecord), nameof(CanToggleRecord), nameof(CanChangeRecordSource), nameof(ElapsedText),
                nameof(RecordProgress), nameof(RecordButtonLabel), nameof(RecordStatusText), nameof(IsCountingIn), nameof(CountInBeatsRemaining),
                nameof(CountInText));
            RaiseStatusChip();
            ToggleRecordCommand.NotifyCanExecuteChanged();
        }

        private void ResetMeters()
        {
            Input.ResetMeters();
            Backing.ResetMeters();
            _lastBeatIndex = -1;
            CurrentBeat = -1;
        }

        // ================================================================== settings sync

        private void SetLevel(double percent, double current, Action<JamRoomSettings, double> assign)
        {
            if (!double.IsFinite(percent)) return;
            double v = Math.Round(Math.Clamp(percent, 0, 100)) / 100.0;
            if (Math.Abs(v - current) < 1e-6) return;
            UpdateSettings(s => assign(s, v));
        }

        /// <summary>Re-reads settings.jamRoom; raises PropertyChanged (here and on the cards) for every value that differs.</summary>
        private void Reload()
        {
            if (_disposed) return;
            var old = _s;
            var n = _jam.Settings;
            if (JamSettingsComparer.AreEqual(old, n)) return;
            _s = n;

            Input.OnSettingsChanged(old, n);
            Backing.OnSettingsChanged(old, n);

            if (old.MetronomeEnabled != n.MetronomeEnabled)
            {
                OnPropertyChanged(nameof(MetronomeEnabled));
                if (!n.MetronomeEnabled)
                {
                    _lastBeatIndex = -1;
                    CurrentBeat = -1;
                }
            }
            if (old.MetronomeBpm != n.MetronomeBpm)
            {
                Raise(nameof(Bpm), nameof(BpmText), nameof(CanIncreaseBpm), nameof(CanDecreaseBpm));
                IncreaseBpmCommand.NotifyCanExecuteChanged();
                DecreaseBpmCommand.NotifyCanExecuteChanged();
            }
            if (old.TimeSignature != n.TimeSignature) Raise(nameof(TimeSignatureIndex), nameof(BeatsPerBar), nameof(TimeSignatureText));
            if (old.AccentFirstBeat != n.AccentFirstBeat) OnPropertyChanged(nameof(AccentFirstBeat));
            if (old.MetronomeLevel != n.MetronomeLevel) Raise(nameof(MetronomeLevelPercent), nameof(MetronomeLevelText));
            if (old.CountInBars != n.CountInBars) OnPropertyChanged(nameof(CountInBars));
            if (old.TunerEnabled != n.TunerEnabled)
            {
                OnPropertyChanged(nameof(TunerEnabled));
                RaiseTuner();
            }
            if (old.TunerA4Hz != n.TunerA4Hz)
            {
                Raise(nameof(A4Hz), nameof(A4Text), nameof(CanIncreaseA4), nameof(CanDecreaseA4));
                IncreaseA4Command.NotifyCanExecuteChanged();
                DecreaseA4Command.NotifyCanExecuteChanged();
            }
            if (old.RecordSource != n.RecordSource) Raise(nameof(RecordSourceIndex), nameof(RecordStatusText));

            OnPropertyChanged(nameof(Settings));
            SettingsChanged?.Invoke(this, new JamSettingsChangedEventArgs(old, n));
        }

        private void Raise(params string[] names)
        {
            foreach (var name in names) OnPropertyChanged(name);
        }

        private static int IndexOfSignature(TimeSignature ts)
        {
            var all = TimeSignatureExtensions.All;
            for (int i = 0; i < all.Count; i++) if (all[i] == ts) return i;
            return 2;
        }

        /// <summary>"+3.5 dB", "0 dB", "−12 dB" (typographic minus).</summary>
        public static string FormatSignedDb(double db, string format) => JamFormat.SignedDb(db, format);

        /// <summary>"0%" … "100%" for a 0..1 value.</summary>
        public static string FormatPercent(double unit) => JamFormat.Percent(unit);
    }

    /// <summary>Material Symbols code points used by the Jam view models (mirror <c>FineTune.Material.MaterialSymbols</c>,
    /// which lives in the WinUI part of the app and is not visible to WinUI-free tests).</summary>
    public static class JamGlyphs
    {
        public const string Mic = "";
        public const string MicOff = "";
        public const string Headphones = "";
        public const string Speaker = "";
        public const string MusicNote = "";
        public const string QueueMusic = "";
        public const string GraphicEq = "";
        public const string PlayArrow = "";
        public const string Stop = "";
        public const string FiberManualRecord = "";
        public const string HourglassEmpty = "";
        public const string Error = "";
        public const string Warning = "";
        public const string PowerSettingsNew = "";
        public const string Speed = "";
        public const string VolumeUp = "";
        public const string VolumeOff = "";
    }

    /// <summary>Shared text formatting of the Jam cards (typographic minus, invariant digits).</summary>
    public static class JamFormat
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public const double MeterFloorDb = -60.0;

        /// <summary>"+3.5 dB", "0 dB", "−12 dB" (typographic minus).</summary>
        public static string SignedDb(double db, string format)
        {
            if (!double.IsFinite(db)) return "0 dB";
            double rounded = Math.Round(db, format.Contains('.', StringComparison.Ordinal) ? 1 : 0);
            if (Math.Abs(rounded) < 1e-9) return "0 dB";
            return (rounded > 0 ? "+" : "−") + Math.Abs(rounded).ToString(format, Inv) + " dB";
        }

        /// <summary>"0%" … "100%" for a 0..1 value.</summary>
        public static string Percent(double unit) => Math.Round(Math.Clamp(double.IsFinite(unit) ? unit : 0, 0, 1) * 100).ToString("0", Inv) + "%";

        /// <summary>Meter readout: "−18 dB", "0 dB", "−∞ dB" at / under the floor.</summary>
        public static string MeterDb(double db)
        {
            if (!(db > MeterFloorDb + 0.5)) return "−∞ dB";
            double r = Math.Abs(Math.Round(db));
            return r < 0.5 ? "0 dB" : "−" + r.ToString("0", Inv) + " dB";
        }

        /// <summary>dBFS → 0..1 of the −60…0 meter range.</summary>
        public static double DbToUnit(double db) => double.IsFinite(db) ? Math.Clamp((db - MeterFloorDb) / -MeterFloorDb, 0, 1) : 0;

        /// <summary>Spoken form of a formatted value ("−12 dB" → "minus 12 dB", "%" → " percent").</summary>
        public static string Spoken(string text) => text
            .Replace("−∞", "minus infinity", StringComparison.Ordinal)
            .Replace("−", "minus ", StringComparison.Ordinal)
            .Replace("+", "plus ", StringComparison.Ordinal)
            .Replace("%", " percent", StringComparison.Ordinal);

        internal static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Field-wise comparison of two settings.jamRoom snapshots.</summary>
    internal static class JamSettingsComparer
    {
        public static bool AreEqual(JamRoomSettings a, JamRoomSettings b) =>
            JamFormat.Same(a.InputDeviceUid, b.InputDeviceUid) && a.InputChannel == b.InputChannel && a.InputGainDb == b.InputGainDb &&
            a.GateEnabled == b.GateEnabled && a.GateThresholdDb == b.GateThresholdDb && Equals(a.EQ, b.EQ) &&
            a.ReverbMix == b.ReverbMix && a.ReverbRoomSize == b.ReverbRoomSize && a.ReverbDamping == b.ReverbDamping &&
            a.MonitorEnabled == b.MonitorEnabled && JamFormat.Same(a.MonitorDeviceUid, b.MonitorDeviceUid) &&
            a.MonitorLevel == b.MonitorLevel && JamFormat.Same(a.BackingAppId, b.BackingAppId) && a.BackingLevel == b.BackingLevel &&
            a.BackingMuted == b.BackingMuted && a.DuckEnabled == b.DuckEnabled && a.DuckAmountDb == b.DuckAmountDb &&
            a.MetronomeEnabled == b.MetronomeEnabled && a.MetronomeBpm == b.MetronomeBpm && a.TimeSignature == b.TimeSignature &&
            a.AccentFirstBeat == b.AccentFirstBeat && a.MetronomeLevel == b.MetronomeLevel && a.CountInBars == b.CountInBars &&
            a.TunerEnabled == b.TunerEnabled && a.TunerA4Hz == b.TunerA4Hz && a.RecordSource == b.RecordSource;
    }
}
