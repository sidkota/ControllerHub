using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ControllerHub.Helpers;
using ControllerHub.Models;
using ControllerHub.Services;

namespace ControllerHub.ViewModels
{
    public sealed class ControllerSlotViewModel : ObservableObject
    {
        private readonly SettingsService _settings;
        private readonly ControllerAudioService _audio;
        private readonly Action<string, ControllerOutputCommand> _sendOutput;
        private ControllerSnapshot _snapshot;
        private CalibrationSettings _calibration;

        private int _slotNumber;
        private byte _leftMotor;
        private byte _rightMotor;
        private byte _leftTriggerMotor;
        private byte _rightTriggerMotor;
        private byte _lightbarR = 0;
        private byte _lightbarG = 112;
        private byte _lightbarB = 243;
        private DualSenseTriggerMode _leftTriggerMode = DualSenseTriggerMode.Off;
        private DualSenseTriggerMode _rightTriggerMode = DualSenseTriggerMode.Off;
        private byte _leftTriggerStart = 40;
        private byte _leftTriggerEnd = 120;
        private byte _leftTriggerForce = 220;
        private byte _leftTriggerFreq = 10;
        private byte _rightTriggerStart = 40;
        private byte _rightTriggerEnd = 120;
        private byte _rightTriggerForce = 220;
        private byte _rightTriggerFreq = 10;

        // Audio & Haptics state
        private AudioRoutingTarget _audioTarget = AudioRoutingTarget.Speaker;
        private bool _audioEnabled = true;
        private bool _hapticEnabled = true;
        private int _audioVolume = 85;
        private double _hapticGain = 1.5;
        private string _selectedAudioFile = string.Empty;
        private IReadOnlyList<AudioDeviceOption> _availableAudioDevices = Array.Empty<AudioDeviceOption>();
        private AudioDeviceOption? _selectedAudioDevice;

        // 3D Viewport state
        private bool _track3DMotion;

        // Stick trail buffers (for 120x120 radar)
        private readonly PointCollection _leftTrail = new();
        private readonly PointCollection _rightTrail = new();

        public ControllerSlotViewModel(
            ControllerSnapshot initial,
            SettingsService settings,
            ControllerAudioService audio,
            Action<string, ControllerOutputCommand> sendOutput,
            Action<ControllerSlotViewModel> enterTestMode)
        {
            _snapshot = initial;
            _settings = settings;
            _audio = audio;
            _slotNumber = initial.SlotNumber;
            _sendOutput = sendOutput;
            _calibration = _settings.GetCalibration(initial.DeviceKey);

            if (!initial.SupportsBuiltInSpeaker)
                _audioTarget = AudioRoutingTarget.Headphone;

            _audio.StateChanged += () =>
            {
                OnPropertyChanged(nameof(IsAudioPlaying));
                OnPropertyChanged(nameof(AudioStatusText));
                OnPropertyChanged(nameof(PlayPauseAudioLabel));
            };

            EnterTestModeCommand = new RelayCommand(() => enterTestMode(this));
            StopMotorsCommand = new RelayCommand(StopAllMotors);
            PulseLeftMotorCommand = new RelayCommand(() => PulseMotor(isLeft: true));
            PulseRightMotorCommand = new RelayCommand(() => PulseMotor(isLeft: false));
            ResetTriggersCommand = new RelayCommand(ResetAdaptiveTriggers);
            ResetCalibrationCommand = new RelayCommand(ResetCalibration);
            ClearTrailCommand = new RelayCommand(ClearTrails);
            BrowseAudioFileCommand = new RelayCommand(BrowseAudioFile);
            ToggleAudioPlayCommand = new RelayCommand(ToggleAudioPlayback);
            StopAudioCommand = new RelayCommand(() => _audio.StopPlayback());
            RefreshAudioDevicesCommand = new RelayCommand(RefreshAudioDevices);

            RefreshAudioDevices();
        }

        public string DeviceKey => _snapshot.DeviceKey;
        public ControllerKind Kind => _snapshot.Kind;
        public string DisplayName => _snapshot.DisplayName;
        public ConnectionKind Connection => _snapshot.Connection;
        public bool IsSony => _snapshot.IsSony;
        public bool IsDualSense => _snapshot.IsDualSense;
        public bool IsXbox => _snapshot.IsXbox;
        public bool IsProController => Kind is ControllerKind.DualSenseEdge or ControllerKind.XboxElite2;
        public bool SupportsImpulseTriggers => _snapshot.SupportsImpulseTriggers;
        public bool SupportsLightbar => _snapshot.SupportsLightbar;
        public bool SupportsAdaptiveTriggers => _snapshot.SupportsAdaptiveTriggers;
        public bool SupportsTouchpadAndMotion => _snapshot.SupportsTouchpadAndMotion;
        public bool SupportsBuiltInSpeaker => _snapshot.SupportsBuiltInSpeaker;
        public bool SupportsAudioHaptics => _snapshot.SupportsAudioHaptics;
        public bool Supports3DModel => Kind is ControllerKind.DualSense or ControllerKind.DualSenseEdge
            or ControllerKind.XboxSeries or ControllerKind.XboxElite2 or ControllerKind.XboxOne;

        public int SlotNumber
        {
            get => _slotNumber;
            set => SetProperty(ref _slotNumber, value);
        }

        public ControllerSnapshot Snapshot => _snapshot;

        // Colorway & Art
        public IReadOnlyList<ColorwayOption> AvailableColorways => ControllerColorCatalog.GetOptionsForKind(Kind);

        public ColorwayOption SelectedColorway
        {
            get
            {
                string? key = _settings.GetColorOverride(DeviceKey);
                if (string.IsNullOrWhiteSpace(key))
                    key = _snapshot.DetectedColorKey;
                return ControllerColorCatalog.ResolveOption(Kind, key);
            }
            set
            {
                if (value == null) return;
                _settings.SetColorOverride(DeviceKey, value.Key);
                OnPropertyChanged(nameof(SelectedColorway));
                OnPropertyChanged(nameof(ControllerImagePath));
                OnPropertyChanged(nameof(ColorwayName));
                OnPropertyChanged(nameof(AccentHex));
                OnPropertyChanged(nameof(ColorwayAccentBrush));
            }
        }

        public string ColorwayName => SelectedColorway.DisplayName;
        public string AccentHex => SelectedColorway.AccentHex;
        public string? ControllerImagePath => ControllerColorCatalog.ResolveImageFullPath(Kind, SelectedColorway.Key);

        public SolidColorBrush ColorwayAccentBrush
        {
            get
            {
                try
                {
                    var color = (Color)ColorConverter.ConvertFromString(SelectedColorway.AccentHex);
                    return new SolidColorBrush(color);
                }
                catch
                {
                    return new SolidColorBrush(Color.FromRgb(56, 189, 248));
                }
            }
        }

        public string ConnectionLabel => Connection switch
        {
            ConnectionKind.Usb => "USB Wired",
            ConnectionKind.Bluetooth => "Bluetooth",
            ConnectionKind.WirelessAdapter => "Wireless Adapter",
            _ => "Connected"
        };

        public string BatteryDisplayText
        {
            get
            {
                if (_snapshot.BatteryTier == BatteryTier.Wired && !_snapshot.BatteryPercent.HasValue)
                    return "Wired";
                if (_snapshot.BatteryPercent.HasValue)
                    return _snapshot.ChargeState == ChargeState.Charging
                        ? $"{_snapshot.BatteryPercent}% ⚡"
                        : $"{_snapshot.BatteryPercent}%";
                return _snapshot.BatteryTier.ToString();
            }
        }

        public string SubtitleText
        {
            get
            {
                var parts = new List<string> { ConnectionLabel, ColorwayName };
                if (!string.IsNullOrWhiteSpace(_snapshot.FirmwareText))
                    parts.Add(_snapshot.FirmwareText);
                return string.Join(" · ", parts);
            }
        }

        public bool IsCharging => _snapshot.ChargeState == ChargeState.Charging;
        public int BatteryFillRatio => _snapshot.BatteryPercent ?? _snapshot.BatteryTier switch
        {
            BatteryTier.Empty => 8,
            BatteryTier.Low => 25,
            BatteryTier.Medium => 65,
            BatteryTier.Full => 100,
            BatteryTier.Wired => 100,
            _ => 0
        };

        public SolidColorBrush BatteryAccentBrush
        {
            get
            {
                if (_snapshot.ChargeState == ChargeState.Charging)
                    return new SolidColorBrush(Color.FromRgb(56, 217, 134));
                return _snapshot.BatteryTier switch
                {
                    BatteryTier.Empty => new SolidColorBrush(Color.FromRgb(239, 68, 68)),
                    BatteryTier.Low => new SolidColorBrush(Color.FromRgb(245, 158, 11)),
                    BatteryTier.Medium => new SolidColorBrush(Color.FromRgb(59, 130, 246)),
                    BatteryTier.Full or BatteryTier.Wired => new SolidColorBrush(Color.FromRgb(34, 197, 94)),
                    _ => new SolidColorBrush(Color.FromRgb(148, 163, 184))
                };
            }
        }

        // Raw + Calibrated axes
        public double RawLeftStickX => _snapshot.LeftStickX;
        public double RawLeftStickY => _snapshot.LeftStickY;
        public double RawRightStickX => _snapshot.RightStickX;
        public double RawRightStickY => _snapshot.RightStickY;

        public double LeftStickX => CalibrationSettings.ApplyAxisCalibration(_snapshot.LeftStickX, _calibration.LeftSensitivity, _calibration.InvertLeftX, _calibration.Deadzone);
        public double LeftStickY => CalibrationSettings.ApplyAxisCalibration(_snapshot.LeftStickY, _calibration.LeftSensitivity, _calibration.InvertLeftY, _calibration.Deadzone);
        public double RightStickX => CalibrationSettings.ApplyAxisCalibration(_snapshot.RightStickX, _calibration.RightSensitivity, _calibration.InvertRightX, _calibration.Deadzone);
        public double RightStickY => CalibrationSettings.ApplyAxisCalibration(_snapshot.RightStickY, _calibration.RightSensitivity, _calibration.InvertRightY, _calibration.Deadzone);

        public byte LeftTrigger => (byte)Math.Clamp(Math.Round(CalibrationSettings.ApplyTriggerCalibration(_snapshot.LeftTrigger, _calibration.TriggerSensitivity) * 255.0), 0, 255);
        public byte RightTrigger => (byte)Math.Clamp(Math.Round(CalibrationSettings.ApplyTriggerCalibration(_snapshot.RightTrigger, _calibration.TriggerSensitivity) * 255.0), 0, 255);

        public double LeftStickMagnitudePercent => Math.Min(100, Math.Round(Math.Sqrt(LeftStickX * LeftStickX + LeftStickY * LeftStickY) * 100));
        public double RightStickMagnitudePercent => Math.Min(100, Math.Round(Math.Sqrt(RightStickX * RightStickX + RightStickY * RightStickY) * 100));

        // 120x120 radar geometry (radius = 44)
        public double DeadzoneDiameter => Math.Max(4, _calibration.Deadzone * 44.0 * 2.0);
        public double DeadzoneOffset => 60.0 - (DeadzoneDiameter / 2.0);
        public PointCollection LeftTrailPoints => _leftTrail;
        public PointCollection RightTrailPoints => _rightTrail;

        // Digital buttons
        public bool South => _snapshot.South;
        public bool East => _snapshot.East;
        public bool West => _snapshot.West;
        public bool North => _snapshot.North;
        public bool LeftBumper => _snapshot.LeftBumper;
        public bool RightBumper => _snapshot.RightBumper;
        public bool LeftTriggerDigital => _snapshot.LeftTriggerDigital;
        public bool RightTriggerDigital => _snapshot.RightTriggerDigital;
        public bool LeftStickClick => _snapshot.LeftStickClick;
        public bool RightStickClick => _snapshot.RightStickClick;
        public bool ViewOrCreate => _snapshot.ViewOrCreate;
        public bool MenuOrOptions => _snapshot.MenuOrOptions;
        public bool GuideOrPs => _snapshot.GuideOrPs;
        public bool TouchpadClick => _snapshot.TouchpadClick;
        public bool MicMute => _snapshot.MicMute;
        public bool FnLeft => _snapshot.FnLeft;
        public bool FnRight => _snapshot.FnRight;
        public bool PaddleLeft => _snapshot.PaddleLeft;
        public bool PaddleRight => _snapshot.PaddleRight;
        public bool DPadUp => _snapshot.DPadUp;
        public bool DPadDown => _snapshot.DPadDown;
        public bool DPadLeft => _snapshot.DPadLeft;
        public bool DPadRight => _snapshot.DPadRight;

        // Touchpad & Motion (matches 190x96 canvas with 14px dot)
        private double TouchMaxY => Kind == ControllerKind.DualShock4 ? 942.0 : 1080.0;
        public bool Touch1Active => _snapshot.Touch1Active;
        public double Touch1CanvasX => Math.Clamp((_snapshot.Touch1X / 1920.0) * 190.0 - 7.0, 0.0, 176.0);
        public double Touch1CanvasY => Math.Clamp((_snapshot.Touch1Y / TouchMaxY) * 96.0 - 7.0, 0.0, 82.0);
        public bool Touch2Active => _snapshot.Touch2Active;
        public double Touch2CanvasX => Math.Clamp((_snapshot.Touch2X / 1920.0) * 190.0 - 7.0, 0.0, 176.0);
        public double Touch2CanvasY => Math.Clamp((_snapshot.Touch2Y / TouchMaxY) * 96.0 - 7.0, 0.0, 82.0);
        public string TouchSummary => Touch1Active || Touch2Active
            ? $"P1: ({_snapshot.Touch1X}, {_snapshot.Touch1Y})  P2: ({_snapshot.Touch2X}, {_snapshot.Touch2Y})"
            : "Touchpad idle";

        public short GyroPitch => _snapshot.GyroPitch;
        public short GyroYaw => _snapshot.GyroYaw;
        public short GyroRoll => _snapshot.GyroRoll;
        public short AccelX => _snapshot.AccelX;
        public short AccelY => _snapshot.AccelY;
        public short AccelZ => _snapshot.AccelZ;
        public string AudioJackSummary => $"Headset: {(_snapshot.HeadsetConnected ? "Connected" : "None")} · Mic: {(_snapshot.MicConnected ? "Connected" : "None")}";

        // Hardware Info strings
        public string BatterySourceText => string.IsNullOrWhiteSpace(_snapshot.BatterySource) ? "Unknown" : _snapshot.BatterySource;
        public string FirmwareDisplayText => string.IsNullOrWhiteSpace(_snapshot.FirmwareText) ? "Not reported" : _snapshot.FirmwareText;
        public string BoardRevisionText => string.IsNullOrWhiteSpace(_snapshot.BoardRevision) ? "N/A" : _snapshot.BoardRevision;
        public string SerialNumberText => string.IsNullOrWhiteSpace(_snapshot.SerialNumber) ? "N/A" : _snapshot.SerialNumber;
        public string BatteryVoltageText => _snapshot.BatteryVoltageMv.HasValue ? $"{_snapshot.BatteryVoltageMv.Value / 1000.0:F2} V ({_snapshot.BatteryVoltageMv.Value} mV)" : "N/A";
        public string HardwareIdsText => $"VID 0x{_snapshot.VendorId:X4} · PID 0x{_snapshot.ProductId:X4}";

        // Calibration bindings
        public double Deadzone
        {
            get => _calibration.Deadzone;
            set { _calibration.Deadzone = Math.Round(value, 2); SaveCalibration(); OnPropertyChanged(); OnPropertyChanged(nameof(DeadzoneDiameter)); OnPropertyChanged(nameof(DeadzoneOffset)); }
        }
        public double LeftSensitivity
        {
            get => _calibration.LeftSensitivity;
            set { _calibration.LeftSensitivity = Math.Round(value, 2); SaveCalibration(); OnPropertyChanged(); }
        }
        public double RightSensitivity
        {
            get => _calibration.RightSensitivity;
            set { _calibration.RightSensitivity = Math.Round(value, 2); SaveCalibration(); OnPropertyChanged(); }
        }
        public double TriggerSensitivity
        {
            get => _calibration.TriggerSensitivity;
            set { _calibration.TriggerSensitivity = Math.Round(value, 2); SaveCalibration(); OnPropertyChanged(); }
        }
        public bool InvertLeftX { get => _calibration.InvertLeftX; set { _calibration.InvertLeftX = value; SaveCalibration(); OnPropertyChanged(); } }
        public bool InvertLeftY { get => _calibration.InvertLeftY; set { _calibration.InvertLeftY = value; SaveCalibration(); OnPropertyChanged(); } }
        public bool InvertRightX { get => _calibration.InvertRightX; set { _calibration.InvertRightX = value; SaveCalibration(); OnPropertyChanged(); } }
        public bool InvertRightY { get => _calibration.InvertRightY; set { _calibration.InvertRightY = value; SaveCalibration(); OnPropertyChanged(); } }
        public bool ShowStickTrail
        {
            get => _calibration.ShowStickTrail;
            set
            {
                _calibration.ShowStickTrail = value;
                if (!value) ClearTrails();
                SaveCalibration();
                OnPropertyChanged();
            }
        }

        public bool Track3DMotion
        {
            get => _track3DMotion;
            set => SetProperty(ref _track3DMotion, value);
        }

        // Vibration & Lightbar & Triggers
        public byte LeftMotor { get => _leftMotor; set { if (SetProperty(ref _leftMotor, value)) PushOutput(); } }
        public byte RightMotor { get => _rightMotor; set { if (SetProperty(ref _rightMotor, value)) PushOutput(); } }
        public byte LeftTriggerMotor { get => _leftTriggerMotor; set { if (SetProperty(ref _leftTriggerMotor, value)) PushOutput(); } }
        public byte RightTriggerMotor { get => _rightTriggerMotor; set { if (SetProperty(ref _rightTriggerMotor, value)) PushOutput(); } }

        public byte LightbarR { get => _lightbarR; set { if (SetProperty(ref _lightbarR, value)) { OnPropertyChanged(nameof(LightbarPreviewBrush)); PushOutput(); } } }
        public byte LightbarG { get => _lightbarG; set { if (SetProperty(ref _lightbarG, value)) { OnPropertyChanged(nameof(LightbarPreviewBrush)); PushOutput(); } } }
        public byte LightbarB { get => _lightbarB; set { if (SetProperty(ref _lightbarB, value)) { OnPropertyChanged(nameof(LightbarPreviewBrush)); PushOutput(); } } }
        public SolidColorBrush LightbarPreviewBrush => new(Color.FromRgb(_lightbarR, _lightbarG, _lightbarB));

        public DualSenseTriggerMode LeftTriggerMode { get => _leftTriggerMode; set { if (SetProperty(ref _leftTriggerMode, value)) PushOutput(); } }
        public DualSenseTriggerMode RightTriggerMode { get => _rightTriggerMode; set { if (SetProperty(ref _rightTriggerMode, value)) PushOutput(); } }
        public byte LeftTriggerStart { get => _leftTriggerStart; set { if (SetProperty(ref _leftTriggerStart, value)) PushOutput(); } }
        public byte LeftTriggerEnd { get => _leftTriggerEnd; set { if (SetProperty(ref _leftTriggerEnd, value)) PushOutput(); } }
        public byte LeftTriggerForce { get => _leftTriggerForce; set { if (SetProperty(ref _leftTriggerForce, value)) PushOutput(); } }
        public byte LeftTriggerFrequency { get => _leftTriggerFreq; set { if (SetProperty(ref _leftTriggerFreq, value)) PushOutput(); } }
        public byte RightTriggerStart { get => _rightTriggerStart; set { if (SetProperty(ref _rightTriggerStart, value)) PushOutput(); } }
        public byte RightTriggerEnd { get => _rightTriggerEnd; set { if (SetProperty(ref _rightTriggerEnd, value)) PushOutput(); } }
        public byte RightTriggerForce { get => _rightTriggerForce; set { if (SetProperty(ref _rightTriggerForce, value)) PushOutput(); } }
        public byte RightTriggerFrequency { get => _rightTriggerFreq; set { if (SetProperty(ref _rightTriggerFreq, value)) PushOutput(); } }

        // Audio & Haptics bindings
        public AudioRoutingTarget AudioTarget
        {
            get => _audioTarget;
            set { if (SetProperty(ref _audioTarget, value)) { OnPropertyChanged(nameof(IsSpeakerTarget)); OnPropertyChanged(nameof(IsHeadphoneTarget)); } }
        }
        public bool IsSpeakerTarget
        {
            get => _audioTarget == AudioRoutingTarget.Speaker;
            set { if (value) AudioTarget = AudioRoutingTarget.Speaker; }
        }
        public bool IsHeadphoneTarget
        {
            get => _audioTarget == AudioRoutingTarget.Headphone;
            set { if (value) AudioTarget = AudioRoutingTarget.Headphone; }
        }

        public bool AudioEnabled { get => _audioEnabled; set => SetProperty(ref _audioEnabled, value); }
        public bool HapticEnabled { get => _hapticEnabled; set => SetProperty(ref _hapticEnabled, value); }
        public int AudioVolume { get => _audioVolume; set => SetProperty(ref _audioVolume, value); }
        public double HapticGain { get => _hapticGain; set => SetProperty(ref _hapticGain, Math.Round(value, 2)); }

        public string SelectedAudioFile
        {
            get => _selectedAudioFile;
            set { if (SetProperty(ref _selectedAudioFile, value)) OnPropertyChanged(nameof(AudioFileName)); }
        }
        public string AudioFileName => string.IsNullOrWhiteSpace(_selectedAudioFile)
            ? "Built-in Test Sweep (or browse MP3 / WAV)"
            : System.IO.Path.GetFileName(_selectedAudioFile);

        public IReadOnlyList<AudioDeviceOption> AvailableAudioDevices
        {
            get => _availableAudioDevices;
            private set => SetProperty(ref _availableAudioDevices, value);
        }
        public AudioDeviceOption? SelectedAudioDevice
        {
            get => _selectedAudioDevice;
            set => SetProperty(ref _selectedAudioDevice, value);
        }

        public bool IsAudioPlaying => _audio.IsPlaying;
        public string PlayPauseAudioLabel => _audio.IsPlaying ? "Stop Playback" : "Play to Controller";
        public string AudioStatusText => _audio.StatusText;
        public bool CanPlayControllerAudio => !(IsXbox && Connection == ConnectionKind.Bluetooth);
        public bool ShowXboxBluetoothAudioWarning => IsXbox && Connection == ConnectionKind.Bluetooth;

        public ICommand EnterTestModeCommand { get; }
        public ICommand StopMotorsCommand { get; }
        public ICommand PulseLeftMotorCommand { get; }
        public ICommand PulseRightMotorCommand { get; }
        public ICommand ResetTriggersCommand { get; }
        public ICommand ResetCalibrationCommand { get; }
        public ICommand ClearTrailCommand { get; }
        public ICommand BrowseAudioFileCommand { get; }
        public ICommand ToggleAudioPlayCommand { get; }
        public ICommand StopAudioCommand { get; }
        public ICommand RefreshAudioDevicesCommand { get; }

        public void ApplySnapshot(ControllerSnapshot next)
        {
            _snapshot = next;
            SlotNumber = next.SlotNumber;

            if (_calibration.ShowStickTrail)
            {
                AppendTrail(_leftTrail, LeftStickX, LeftStickY);
                AppendTrail(_rightTrail, RightStickX, RightStickY);
            }

            OnPropertyChanged(string.Empty);
        }

        private static void AppendTrail(PointCollection trail, double normX, double normY)
        {
            double px = 60.0 + normX * 44.0;
            double py = 60.0 + normY * 44.0;
            if (trail.Count > 0)
            {
                var last = trail[^1];
                if (Math.Abs(last.X - px) < 0.7 && Math.Abs(last.Y - py) < 0.7)
                    return;
            }
            trail.Add(new Point(px, py));
            if (trail.Count > 180)
                trail.RemoveAt(0);
        }

        public void StartHardwareTone(AudioRoutingTarget target) => _audio.StartHardwareTone(_snapshot, target);
        public void StopHardwareTone(AudioRoutingTarget target) => _audio.StopHardwareTone(_snapshot, target);

        private async void ToggleAudioPlayback()
        {
            if (_audio.IsPlaying)
            {
                _audio.StopPlayback();
                return;
            }

            await _audio.StartPlaybackAsync(
                _snapshot,
                _selectedAudioFile,
                _selectedAudioDevice?.Id,
                _audioTarget,
                _audioEnabled,
                _hapticEnabled,
                _audioVolume,
                _hapticGain,
                BuildOutputCommand());
        }

        private void BrowseAudioFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Audio Files (*.mp3;*.wav;*.m4a;*.flac)|*.mp3;*.wav;*.m4a;*.flac|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
                SelectedAudioFile = dlg.FileName;
        }

        private void RefreshAudioDevices()
        {
            var devs = ControllerAudioService.GetActiveRenderDevices();
            AvailableAudioDevices = devs;
            var matched = ControllerAudioService.FindMatchingControllerAudioDevice(_snapshot);
            SelectedAudioDevice = matched != null
                ? devs.FirstOrDefault(d => d.Id == matched.Id)
                : devs.FirstOrDefault();
        }

        private void ResetCalibration()
        {
            _calibration = new CalibrationSettings();
            ClearTrails();
            SaveCalibration();
            OnPropertyChanged(string.Empty);
        }

        private void ClearTrails()
        {
            _leftTrail.Clear();
            _rightTrail.Clear();
            OnPropertyChanged(nameof(LeftTrailPoints));
            OnPropertyChanged(nameof(RightTrailPoints));
        }

        private void SaveCalibration() => _settings.SetCalibration(DeviceKey, _calibration);

        public void StopAllMotors()
        {
            _leftMotor = 0;
            _rightMotor = 0;
            _leftTriggerMotor = 0;
            _rightTriggerMotor = 0;
            OnPropertyChanged(nameof(LeftMotor));
            OnPropertyChanged(nameof(RightMotor));
            OnPropertyChanged(nameof(LeftTriggerMotor));
            OnPropertyChanged(nameof(RightTriggerMotor));
            PushOutput();
        }

        private async void PulseMotor(bool isLeft)
        {
            if (isLeft) { LeftMotor = 220; RightMotor = 0; }
            else { LeftMotor = 0; RightMotor = 220; }

            await System.Threading.Tasks.Task.Delay(450);
            StopAllMotors();
        }

        private void ResetAdaptiveTriggers()
        {
            _leftTriggerMode = DualSenseTriggerMode.Off;
            _rightTriggerMode = DualSenseTriggerMode.Off;
            OnPropertyChanged(nameof(LeftTriggerMode));
            OnPropertyChanged(nameof(RightTriggerMode));
            PushOutput();
        }

        private void PushOutput() => _sendOutput(DeviceKey, BuildOutputCommand());

        private ControllerOutputCommand BuildOutputCommand() => new()
        {
            LeftMotor = _leftMotor,
            RightMotor = _rightMotor,
            LeftTriggerMotor = _leftTriggerMotor,
            RightTriggerMotor = _rightTriggerMotor,
            LightbarR = _lightbarR,
            LightbarG = _lightbarG,
            LightbarB = _lightbarB,
            LeftTriggerMode = _leftTriggerMode,
            LeftTriggerStart = _leftTriggerStart,
            LeftTriggerEnd = _leftTriggerEnd,
            LeftTriggerForce = _leftTriggerForce,
            LeftTriggerFrequency = _leftTriggerFreq,
            RightTriggerMode = _rightTriggerMode,
            RightTriggerStart = _rightTriggerStart,
            RightTriggerEnd = _rightTriggerEnd,
            RightTriggerForce = _rightTriggerForce,
            RightTriggerFrequency = _rightTriggerFreq
        };

        public string ToWebViewTelemetryJson()
        {
            var payload = new
            {
                model = IsSony ? "dualsense" : "xbox",
                tintHex = AccentHex,
                trackMotion = _track3DMotion && SupportsTouchpadAndMotion,
                axes = new[] { LeftStickX, LeftStickY, RightStickX, RightStickY },
                triggers = new[] { LeftTrigger / 255.0, RightTrigger / 255.0 },
                gyro = new { x = GyroPitch / 16.0, y = GyroYaw / 16.0, z = GyroRoll / 16.0 },
                accel = new { x = AccelX / 8192.0, y = AccelY / 8192.0, z = AccelZ / 8192.0 },
                buttons = new
                {
                    south = South,
                    east = East,
                    west = West,
                    north = North,
                    lb = LeftBumper,
                    rb = RightBumper,
                    lt = LeftTriggerDigital || LeftTrigger > 25,
                    rt = RightTriggerDigital || RightTrigger > 25,
                    view = ViewOrCreate,
                    menu = MenuOrOptions,
                    ls = LeftStickClick,
                    rs = RightStickClick,
                    up = DPadUp,
                    down = DPadDown,
                    left = DPadLeft,
                    right = DPadRight,
                    guide = GuideOrPs,
                    touchpad = TouchpadClick
                }
            };
            return JsonSerializer.Serialize(payload);
        }
    }
}
