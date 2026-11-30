namespace ControllerHub.Models
{
    public enum ControllerKind
    {
        XboxSeries,
        XboxElite2,
        XboxOne,
        Xbox360,
        DualSense,
        DualSenseEdge,
        DualShock4,
        GenericXInput
    }

    public enum ConnectionKind
    {
        Unknown,
        Usb,
        Bluetooth,
        WirelessAdapter
    }

    public enum BatteryTier
    {
        Unknown,
        Empty,
        Low,
        Medium,
        Full,
        Wired
    }

    public enum ChargeState
    {
        Unknown,
        Discharging,
        Charging,
        Full,
        Wired,
        Error
    }

    public enum XboxBatteryDetectionMode
    {
        Auto,
        BleGatt,
        WindowsGamingInput,
        XInput
    }

    public enum DualSenseTriggerMode : byte
    {
        Off = 0x00,
        Resistance = 0x01,
        WeaponTrigger = 0x02,
        AutoVibration = 0x06
    }

    public enum AudioRoutingTarget
    {
        Speaker,
        Headphone
    }
}
