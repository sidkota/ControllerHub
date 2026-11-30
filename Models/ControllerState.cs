using System;

namespace ControllerHub.Models
{
    public sealed class ControllerSnapshot
    {
        public string DeviceKey { get; init; } = string.Empty;
        public int SlotNumber { get; set; }
        public string DisplayName { get; init; } = "Controller";
        public ControllerKind Kind { get; init; }
        public ConnectionKind Connection { get; init; }

        public ushort VendorId { get; init; }
        public ushort ProductId { get; init; }

        public bool IsSony => Kind is ControllerKind.DualSense or ControllerKind.DualSenseEdge or ControllerKind.DualShock4;
        public bool IsDualSense => Kind is ControllerKind.DualSense or ControllerKind.DualSenseEdge;
        public bool IsXbox => Kind is ControllerKind.XboxSeries or ControllerKind.XboxElite2 or ControllerKind.XboxOne or ControllerKind.Xbox360 or ControllerKind.GenericXInput;

        public bool SupportsImpulseTriggers { get; init; }
        public bool SupportsLightbar => IsSony;
        public bool SupportsAdaptiveTriggers => IsDualSense;
        public bool SupportsTouchpadAndMotion => IsSony;
        public bool SupportsBuiltInSpeaker => IsDualSense;
        public bool SupportsAudioHaptics => IsDualSense;

        // Detected hardware metadata & colorway
        public string DetectedColorKey { get; init; } = string.Empty;
        public string BoardRevision { get; init; } = string.Empty;
        public string SerialNumber { get; init; } = string.Empty;
        public int? BatteryVoltageMv { get; init; }

        // Battery & telemetry
        public int? BatteryPercent { get; init; }
        public BatteryTier BatteryTier { get; init; } = BatteryTier.Unknown;
        public ChargeState ChargeState { get; init; } = ChargeState.Unknown;
        public string BatterySource { get; init; } = string.Empty;
        public string FirmwareText { get; init; } = string.Empty;
        public bool MicConnected { get; init; }
        public bool HeadsetConnected { get; init; }

        // Normalized axes (-1.0 to +1.0) & triggers (0 to 255)
        public double LeftStickX { get; init; }
        public double LeftStickY { get; init; }
        public double RightStickX { get; init; }
        public double RightStickY { get; init; }
        public byte LeftTrigger { get; init; }
        public byte RightTrigger { get; init; }

        // Digital buttons
        public bool South { get; init; }     // A / Cross
        public bool East { get; init; }      // B / Circle
        public bool West { get; init; }      // X / Square
        public bool North { get; init; }     // Y / Triangle
        public bool LeftBumper { get; init; }   // LB / L1
        public bool RightBumper { get; init; }  // RB / R1
        public bool LeftTriggerDigital { get; init; }
        public bool RightTriggerDigital { get; init; }
        public bool LeftStickClick { get; init; }   // LS / L3
        public bool RightStickClick { get; init; }  // RS / R3
        public bool ViewOrCreate { get; init; }     // View / Create / Share
        public bool MenuOrOptions { get; init; }    // Menu / Options
        public bool GuideOrPs { get; init; }        // Xbox / PS
        public bool TouchpadClick { get; init; }    // Sony Touchpad click
        public bool MicMute { get; init; }          // DualSense Mic mute
        public bool FnLeft { get; init; }           // DualSense Edge FnL
        public bool FnRight { get; init; }          // DualSense Edge FnR
        public bool PaddleLeft { get; init; }       // DualSense Edge LB paddle
        public bool PaddleRight { get; init; }      // DualSense Edge RB paddle

        public bool DPadUp { get; init; }
        public bool DPadDown { get; init; }
        public bool DPadLeft { get; init; }
        public bool DPadRight { get; init; }

        // Sony Touchpad (0..1920 x 0..1080)
        public bool Touch1Active { get; init; }
        public int Touch1X { get; init; }
        public int Touch1Y { get; init; }
        public bool Touch2Active { get; init; }
        public int Touch2X { get; init; }
        public int Touch2Y { get; init; }

        // Sony Motion (raw signed 16-bit)
        public short GyroPitch { get; init; }
        public short GyroYaw { get; init; }
        public short GyroRoll { get; init; }
        public short AccelX { get; init; }
        public short AccelY { get; init; }
        public short AccelZ { get; init; }

        public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
    }

    public sealed class ControllerOutputCommand
    {
        public byte LeftMotor { get; init; }
        public byte RightMotor { get; init; }
        public byte LeftTriggerMotor { get; init; }
        public byte RightTriggerMotor { get; init; }

        // DualSense / DS4 Lightbar
        public byte LightbarR { get; init; } = 0;
        public byte LightbarG { get; init; } = 112;
        public byte LightbarB { get; init; } = 243;

        // DualSense Audio Routing & Volume (USB HID)
        public bool ApplyAudioSettings { get; init; }
        public byte SpeakerVolume { get; init; } = 100;
        public byte HeadphoneVolume { get; init; } = 100;
        public AudioRoutingTarget AudioTarget { get; init; } = AudioRoutingTarget.Speaker;

        // DualSense Adaptive Triggers
        public DualSenseTriggerMode LeftTriggerMode { get; init; } = DualSenseTriggerMode.Off;
        public byte LeftTriggerStart { get; init; } = 40;
        public byte LeftTriggerEnd { get; init; } = 120;
        public byte LeftTriggerForce { get; init; } = 220;
        public byte LeftTriggerFrequency { get; init; } = 10;

        public DualSenseTriggerMode RightTriggerMode { get; init; } = DualSenseTriggerMode.Off;
        public byte RightTriggerStart { get; init; } = 40;
        public byte RightTriggerEnd { get; init; } = 120;
        public byte RightTriggerForce { get; init; } = 220;
        public byte RightTriggerFrequency { get; init; } = 10;
    }
}
