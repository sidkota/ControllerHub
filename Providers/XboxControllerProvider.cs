using System;
using System.Collections.Generic;
using ControllerHub.Models;
using HidSharp;
using NAudio.CoreAudioApi;
using Windows.Gaming.Input;

namespace ControllerHub.Providers
{
    /// <summary>
    /// Reads Xbox / XInput controllers using XInput, Windows.Gaming.Input (for impulse triggers,
    /// PID model classification, and WGI BatteryReport), and BleBatteryProvider (XBatteryStatus BLE GATT).
    /// </summary>
    public sealed class XboxControllerProvider
    {
        private const int MaxXInputSlots = 4;
        private readonly BleBatteryProvider _bleBattery;
        private DateTime _lastAudioEndpointCheckUtc = DateTime.MinValue;
        private bool _cachedXboxHeadsetActive;
        private DateTime _lastUsbHidCheckUtc = DateTime.MinValue;
        private bool _cachedUsbXboxHidPresent;

        public XboxControllerProvider(BleBatteryProvider bleBattery)
        {
            _bleBattery = bleBattery;
        }

        public IReadOnlyList<ControllerSnapshot> PollDevices(XboxBatteryDetectionMode batteryMode)
        {
            _bleBattery.TriggerBackgroundRefreshIfNeeded();
            var bleReadings = _bleBattery.GetConnectedReadings();
            var wgiGamepads = GetNonSonyWgiGamepads();
            bool hasActiveXboxAudioEndpoint = HasActiveXboxHeadsetAudioEndpoint();
            bool hasUsbXboxHid = HasUsbXboxHidDevice();

            var results = new List<ControllerSnapshot>();
            int wirelessSlotIndex = 0;

            for (int i = 0; i < MaxXInputSlots; i++)
            {
                int rc = XInputNative.GetStateEx(i, out var state);
                if (rc != 0)
                    rc = XInputNative.GetState(i, out state);
                if (rc != 0)
                    continue;

                int battRc = XInputNative.GetBatteryInformation(i, XInputNative.BatteryDevType.Gamepad, out var xBattery);
                if (battRc != 0)
                    xBattery = default;

                int headsetRc = XInputNative.GetBatteryInformation(i, XInputNative.BatteryDevType.Headset, out var xHeadset);
                if (headsetRc != 0)
                    xHeadset = default;

                XInputNative.GetCapabilities(i, 0, out var caps);

                var wgiMatch = i < wgiGamepads.Count ? wgiGamepads[i] : null;
                var wgiBattery = TryReadWgiBattery(wgiMatch);

                bool isWirelessHint = (caps.Flags & 0x0002) != 0 ||
                                      (battRc == 0 && xBattery.BatteryType != XInputNative.BatteryType.Wired && xBattery.BatteryType != XInputNative.BatteryType.Disconnected);

                var (kind, name, connection, vid, pid) = ClassifyXboxController(
                    i,
                    caps,
                    xBattery,
                    wgiMatch,
                    wgiBattery?.Charge,
                    bleReadings,
                    hasUsbXboxHid);

                bool isBluetooth = connection == ConnectionKind.Bluetooth;
                var (percent, tier, charge, source) = ResolveBattery(
                    batteryMode,
                    connection,
                    xBattery,
                    wgiBattery,
                    isWirelessHint || isBluetooth ? (wirelessSlotIndex < bleReadings.Count ? bleReadings[wirelessSlotIndex] : null) : null);

                if (connection != ConnectionKind.Usb && isWirelessHint)
                    wirelessSlotIndex++;

                // On Xbox One / Series / Elite 2, XInput frequently reports BatteryType.Wired even when no
                // 3.5mm headset is plugged in. Cross-check active WASAPI Xbox headset endpoints so we don't
                // show a phantom "Headset: Connected".
                bool xInputHeadsetOk = headsetRc == 0 &&
                                       xHeadset.BatteryType != XInputNative.BatteryType.Disconnected &&
                                       xHeadset.BatteryType != XInputNative.BatteryType.Unknown;
                bool headsetConnected = kind == ControllerKind.Xbox360
                    ? xInputHeadsetOk
                    : hasActiveXboxAudioEndpoint && connection != ConnectionKind.Bluetooth;

                var gp = state.Gamepad;
                var buttons = (XInputNative.XInputButtons)gp.Buttons;

                results.Add(new ControllerSnapshot
                {
                    DeviceKey = $"xinput:{i}",
                    DisplayName = name,
                    Kind = kind,
                    Connection = connection,
                    VendorId = vid,
                    ProductId = pid,
                    SupportsImpulseTriggers = wgiMatch != null && kind != ControllerKind.Xbox360,
                    BatteryPercent = percent,
                    BatteryTier = tier,
                    ChargeState = charge,
                    BatterySource = source,
                    HeadsetConnected = headsetConnected,
                    LeftStickX = NormalizeSignedAxis(gp.ThumbLX),
                    LeftStickY = -NormalizeSignedAxis(gp.ThumbLY),
                    RightStickX = NormalizeSignedAxis(gp.ThumbRX),
                    RightStickY = -NormalizeSignedAxis(gp.ThumbRY),
                    LeftTrigger = gp.LeftTrigger,
                    RightTrigger = gp.RightTrigger,
                    South = buttons.HasFlag(XInputNative.XInputButtons.A),
                    East = buttons.HasFlag(XInputNative.XInputButtons.B),
                    West = buttons.HasFlag(XInputNative.XInputButtons.X),
                    North = buttons.HasFlag(XInputNative.XInputButtons.Y),
                    LeftBumper = buttons.HasFlag(XInputNative.XInputButtons.LeftShoulder),
                    RightBumper = buttons.HasFlag(XInputNative.XInputButtons.RightShoulder),
                    LeftStickClick = buttons.HasFlag(XInputNative.XInputButtons.LeftThumb),
                    RightStickClick = buttons.HasFlag(XInputNative.XInputButtons.RightThumb),
                    ViewOrCreate = buttons.HasFlag(XInputNative.XInputButtons.Back),
                    MenuOrOptions = buttons.HasFlag(XInputNative.XInputButtons.Start),
                    GuideOrPs = buttons.HasFlag(XInputNative.XInputButtons.Guide),
                    DPadUp = buttons.HasFlag(XInputNative.XInputButtons.DPadUp),
                    DPadDown = buttons.HasFlag(XInputNative.XInputButtons.DPadDown),
                    DPadLeft = buttons.HasFlag(XInputNative.XInputButtons.DPadLeft),
                    DPadRight = buttons.HasFlag(XInputNative.XInputButtons.DPadRight),
                    LeftTriggerDigital = gp.LeftTrigger >= 30,
                    RightTriggerDigital = gp.RightTrigger >= 30
                });
            }

            return results;
        }

        public void SendOutput(string deviceKey, ControllerOutputCommand cmd)
        {
            if (!deviceKey.StartsWith("xinput:", StringComparison.Ordinal) ||
                !int.TryParse(deviceKey.AsSpan(7), out int userIndex))
                return;

            var wgiGamepads = GetNonSonyWgiGamepads();
            var wgiMatch = userIndex >= 0 && userIndex < wgiGamepads.Count ? wgiGamepads[userIndex] : null;

            if (wgiMatch != null)
            {
                wgiMatch.Vibration = new GamepadVibration
                {
                    LeftMotor = cmd.LeftMotor / 255.0,
                    RightMotor = cmd.RightMotor / 255.0,
                    LeftTrigger = cmd.LeftTriggerMotor / 255.0,
                    RightTrigger = cmd.RightTriggerMotor / 255.0
                };
            }
            else
            {
                var vib = new XInputNative.XInputVibration
                {
                    LeftMotorSpeed = (ushort)(cmd.LeftMotor * 257),
                    RightMotorSpeed = (ushort)(cmd.RightMotor * 257)
                };
                XInputNative.SetState(userIndex, ref vib);
            }
        }

        private static List<Gamepad> GetNonSonyWgiGamepads()
        {
            var list = new List<Gamepad>();
            try
            {
                foreach (var gp in Gamepad.Gamepads)
                {
                    var raw = RawGameController.FromGameController(gp);
                    if (raw != null && raw.HardwareVendorId == 0x054C)
                        continue;
                    list.Add(gp);
                }
            }
            catch { }
            return list;
        }

        private static (ControllerKind Kind, string Name, ConnectionKind Connection, ushort Vid, ushort Pid) ClassifyXboxController(
            int slotIndex,
            XInputNative.XInputCapabilities caps,
            XInputNative.XInputBatteryInformation xBattery,
            Gamepad? wgiMatch,
            ChargeState? wgiCharge,
            IReadOnlyList<BleBatteryReading> bleReadings,
            bool hasUsbXboxHid)
        {
            string name = "Xbox Wireless Controller";
            ushort vid = 0x045E;
            ushort pid = 0;
            string nonRoamableId = string.Empty;

            if (wgiMatch != null)
            {
                try
                {
                    var raw = RawGameController.FromGameController(wgiMatch);
                    if (raw != null)
                    {
                        vid = raw.HardwareVendorId;
                        pid = raw.HardwareProductId;
                        nonRoamableId = raw.NonRoamableId ?? string.Empty;
                        if (!string.IsNullOrWhiteSpace(raw.DisplayName))
                            name = raw.DisplayName;
                    }
                }
                catch { }
            }

            ControllerKind kind;
            if (caps.SubType != 1 && caps.SubType != 0)
            {
                kind = ControllerKind.GenericXInput;
            }
            else if (pid is 0x028E or 0x028F or 0x0291 || name.Contains("360", StringComparison.OrdinalIgnoreCase))
            {
                kind = ControllerKind.Xbox360;
            }
            else if (pid is 0x0B00 or 0x0B05 or 0x0B22 || name.Contains("Elite", StringComparison.OrdinalIgnoreCase))
            {
                kind = ControllerKind.XboxElite2;
                if (name == "Xbox Wireless Controller")
                    name = "Xbox Elite Series 2";
            }
            else if (pid is 0x02D1 or 0x02DD or 0x02E3 or 0x02EA or 0x02FD || name.Contains("Xbox One", StringComparison.OrdinalIgnoreCase))
            {
                kind = ControllerKind.XboxOne;
            }
            else
            {
                kind = ControllerKind.XboxSeries;
            }

            bool isBluetoothId = nonRoamableId.Contains("BTH", StringComparison.OrdinalIgnoreCase) ||
                                 nonRoamableId.Contains("00001124", StringComparison.OrdinalIgnoreCase) ||
                                 nonRoamableId.Contains("00001812", StringComparison.OrdinalIgnoreCase) ||
                                 pid is 0x02E0 or 0x02FD or 0x0B05 or 0x0B13 or 0x0B22;

            bool isAdapterId = nonRoamableId.Contains("XGIP", StringComparison.OrdinalIgnoreCase) ||
                               nonRoamableId.Contains("PID_02E6", StringComparison.OrdinalIgnoreCase) ||
                               nonRoamableId.Contains("PID_02FE", StringComparison.OrdinalIgnoreCase);

            bool isUsbId = !isAdapterId && !isBluetoothId &&
                           (nonRoamableId.Contains("USB", StringComparison.OrdinalIgnoreCase) ||
                            ((caps.Flags & 0x0002) == 0 && hasUsbXboxHid));

            ConnectionKind conn;
            if (xBattery.BatteryType == XInputNative.BatteryType.Wired ||
                wgiCharge == ChargeState.Charging ||
                isUsbId ||
                (!isBluetoothId && !isAdapterId && (caps.Flags & 0x0002) == 0 && hasUsbXboxHid))
            {
                conn = ConnectionKind.Usb;
            }
            else if (isBluetoothId || (bleReadings.Count > 0 && slotIndex < bleReadings.Count))
            {
                conn = ConnectionKind.Bluetooth;
            }
            else
            {
                conn = ConnectionKind.WirelessAdapter;
            }

            return (kind, name, conn, vid, pid);
        }

        private bool HasActiveXboxHeadsetAudioEndpoint()
        {
            var now = DateTime.UtcNow;
            if ((now - _lastAudioEndpointCheckUtc).TotalSeconds < 2)
                return _cachedXboxHeadsetActive;

            _lastAudioEndpointCheckUtc = now;
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                foreach (var dev in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                {
                    string friendly = dev.FriendlyName ?? string.Empty;
                    if (friendly.Contains("Xbox", StringComparison.OrdinalIgnoreCase) ||
                        friendly.Contains("Headset Earphone", StringComparison.OrdinalIgnoreCase))
                    {
                        _cachedXboxHeadsetActive = true;
                        return true;
                    }
                }
            }
            catch { }

            _cachedXboxHeadsetActive = false;
            return false;
        }

        private bool HasUsbXboxHidDevice()
        {
            var now = DateTime.UtcNow;
            if ((now - _lastUsbHidCheckUtc).TotalSeconds < 2)
                return _cachedUsbXboxHidPresent;

            _lastUsbHidCheckUtc = now;
            try
            {
                foreach (var dev in DeviceList.Local.GetHidDevices(0x045E))
                {
                    string path = dev.DevicePath ?? string.Empty;
                    if (!path.Contains("bth", StringComparison.OrdinalIgnoreCase) &&
                        !path.Contains("xgip", StringComparison.OrdinalIgnoreCase) &&
                        dev.ProductID is 0x02D1 or 0x02DD or 0x02E3 or 0x02EA or 0x0B00 or 0x0B12 or 0x0B20)
                    {
                        _cachedUsbXboxHidPresent = true;
                        return true;
                    }
                }
            }
            catch { }

            _cachedUsbXboxHidPresent = false;
            return false;
        }

        private static (int? Percent, BatteryTier Tier, ChargeState Charge, string Source) ResolveBattery(
            XboxBatteryDetectionMode mode,
            ConnectionKind connection,
            XInputNative.XInputBatteryInformation xBattery,
            (int? Percent, BatteryTier Tier, ChargeState Charge, string Source)? wgiBattery,
            BleBatteryReading? bleReading)
        {
            if (xBattery.BatteryType == XInputNative.BatteryType.Wired && !wgiBattery.HasValue)
                return (null, BatteryTier.Wired, ChargeState.Wired, "Wired (USB)");

            if (mode == XboxBatteryDetectionMode.BleGatt)
            {
                if (bleReading != null)
                    return (bleReading.Percent, PercentToTier(bleReading.Percent), ChargeState.Discharging, "BLE GATT (XBatteryStatus)");
                if (connection == ConnectionKind.Usb)
                    return wgiBattery ?? (null, BatteryTier.Wired, ChargeState.Wired, "Wired (USB)");
                return (null, BatteryTier.Unknown, ChargeState.Unknown, "BLE GATT (Not Paired/Connected)");
            }

            if (mode == XboxBatteryDetectionMode.WindowsGamingInput)
            {
                if (wgiBattery.HasValue) return wgiBattery.Value;
                return connection == ConnectionKind.Usb
                    ? (null, BatteryTier.Wired, ChargeState.Wired, "Wired (USB)")
                    : (null, BatteryTier.Unknown, ChargeState.Unknown, "WGI (Unavailable)");
            }

            if (mode == XboxBatteryDetectionMode.XInput)
                return ReadXInputBattery(xBattery);

            if (bleReading != null && connection == ConnectionKind.Bluetooth)
                return (bleReading.Percent, PercentToTier(bleReading.Percent), ChargeState.Discharging, "Auto · BLE GATT");

            if (wgiBattery.HasValue)
                return wgiBattery.Value;

            return connection == ConnectionKind.Usb
                ? (null, BatteryTier.Wired, ChargeState.Wired, "Wired (USB)")
                : ReadXInputBattery(xBattery);
        }

        private static (int? Percent, BatteryTier Tier, ChargeState Charge, string Source)? TryReadWgiBattery(Gamepad? wgiMatch)
        {
            if (wgiMatch == null) return null;

            try
            {
                var report = wgiMatch.TryGetBatteryReport();
                if (report == null) return null;

                var charge = report.Status switch
                {
                    Windows.System.Power.BatteryStatus.Charging => ChargeState.Charging,
                    Windows.System.Power.BatteryStatus.Discharging => ChargeState.Discharging,
                    Windows.System.Power.BatteryStatus.Idle => ChargeState.Full,
                    _ => ChargeState.Unknown
                };

                if (report.FullChargeCapacityInMilliwattHours is int full and > 0 &&
                    report.RemainingCapacityInMilliwattHours is int rem)
                {
                    int pct = Math.Clamp((int)Math.Round(rem * 100.0 / full), 0, 100);
                    return (pct, PercentToTier(pct), charge, "Windows.Gaming.Input");
                }
            }
            catch { }

            return null;
        }

        private static (int? Percent, BatteryTier Tier, ChargeState Charge, string Source) ReadXInputBattery(
            XInputNative.XInputBatteryInformation xBattery)
        {
            if (xBattery.BatteryType == XInputNative.BatteryType.Wired)
                return (null, BatteryTier.Wired, ChargeState.Wired, "XInput (Wired)");

            if (xBattery.BatteryType is XInputNative.BatteryType.Disconnected or XInputNative.BatteryType.Unknown)
                return (null, BatteryTier.Unknown, ChargeState.Unknown, "XInput (Waiting)");

            return xBattery.BatteryLevel switch
            {
                XInputNative.BatteryLevelByte.Empty => (5, BatteryTier.Empty, ChargeState.Discharging, "XInput Tier"),
                XInputNative.BatteryLevelByte.Low => (25, BatteryTier.Low, ChargeState.Discharging, "XInput Tier"),
                XInputNative.BatteryLevelByte.Medium => (65, BatteryTier.Medium, ChargeState.Discharging, "XInput Tier"),
                XInputNative.BatteryLevelByte.Full => (100, BatteryTier.Full, ChargeState.Discharging, "XInput Tier"),
                _ => (null, BatteryTier.Unknown, ChargeState.Unknown, "XInput")
            };
        }

        private static BatteryTier PercentToTier(int percent) => percent switch
        {
            <= 10 => BatteryTier.Empty,
            <= 35 => BatteryTier.Low,
            <= 75 => BatteryTier.Medium,
            _ => BatteryTier.Full
        };

        private static double NormalizeSignedAxis(short value)
            => value < 0 ? value / 32768.0 : value / 32767.0;
    }
}
