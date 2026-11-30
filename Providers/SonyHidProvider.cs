using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ControllerHub.Models;
using ControllerHub.Services;
using HidSharp;

namespace ControllerHub.Providers
{
    /// <summary>
    /// Reads live input, battery, touchpad, motion, serial color, and firmware info from DualSense,
    /// DualSense Edge, and DualShock 4 over USB/Bluetooth HID, and sends output/audio/haptic reports.
    /// </summary>
    public sealed class SonyHidProvider : IDisposable
    {
        private const int SonyVendorId = 0x054C;
        private const int PidDualShockV1 = 0x05C4;
        private const int PidDualShockV2 = 0x09CC;
        private const int PidDualSense = 0x0CE6;
        private const int PidDualSenseEdge = 0x0DF2;

        private sealed class SonyDeviceSession : IDisposable
        {
            private readonly object _writeLock = new();
            private readonly object _testLock = new();
            private readonly CancellationTokenSource _cts = new();
            private byte _btSeq;

            public required string DeviceKey { get; init; }
            public required HidDevice Device { get; init; }
            public required HidStream Stream { get; init; }
            public required ControllerKind Kind { get; init; }
            public required ConnectionKind Connection { get; init; }

            public string FirmwareText { get; private set; } = string.Empty;
            public string SerialNumber { get; private set; } = string.Empty;
            public string DetectedColorKey { get; private set; } = string.Empty;
            public string BoardRevision { get; private set; } = string.Empty;
            public int? BatteryVoltageMv { get; private set; }
            public ControllerSnapshot? LatestSnapshot { get; private set; }

            public event Action<string>? Disconnected;

            public void Start()
            {
                TryEnableFullBluetoothReports();
                Task.Run(ReadLoop, _cts.Token);
                Task.Run(QueryDeviceMetadataAsync, _cts.Token);
            }

            private void TryEnableFullBluetoothReports()
            {
                if (Connection != ConnectionKind.Bluetooth)
                    return;

                try
                {
                    if (Kind is ControllerKind.DualSense or ControllerKind.DualSenseEdge)
                    {
                        var feature = new byte[Math.Max(41, Device.GetMaxFeatureReportLength())];
                        feature[0] = 0x05;
                        Stream.GetFeature(feature);
                    }
                    else
                    {
                        var feature = new byte[Math.Max(37, Device.GetMaxFeatureReportLength())];
                        feature[0] = 0x02;
                        Stream.GetFeature(feature);
                    }
                }
                catch
                {
                    // Non-fatal if device is already in full report mode.
                }
            }

            private async Task QueryDeviceMetadataAsync()
            {
                if (Kind is not (ControllerKind.DualSense or ControllerKind.DualSenseEdge))
                    return;

                try
                {
                    int len = Math.Max(64, Device.GetMaxFeatureReportLength());
                    var buf = new byte[len];
                    buf[0] = 0x20;
                    lock (_testLock)
                    {
                        Stream.GetFeature(buf);
                    }

                    if (buf[0] == 0x20 && len >= 32)
                    {
                        uint hwInfo = BitConverter.ToUInt32(buf, 24);
                        uint mainFw = BitConverter.ToUInt32(buf, 28);
                        int major = (int)((mainFw >> 24) & 0xFF);
                        int minor = (int)((mainFw >> 16) & 0xFF);
                        int patch = (int)(mainFw & 0xFFFF);
                        if (mainFw != 0)
                            FirmwareText = $"FW {major}.{minor}.{patch}";

                        bool supportsSerial = (hwInfo & 0xFFFF) >= 777 && mainFw >= 65655;
                        if (supportsSerial)
                        {
                            var serialBytes = SendTestCommand(deviceId: 1, actionId: 19, resultLength: 32);
                            if (serialBytes != null)
                            {
                                var serial = Encoding.ASCII.GetString(serialBytes).TrimEnd('\0', ' ');
                                SerialNumber = serial;
                                if (serial.Length >= 6)
                                {
                                    string colorCode = serial.Substring(4, 2);
                                    DetectedColorKey = ControllerColorCatalog.MapDualSenseSerialCodeToColorKey(colorCode) ?? string.Empty;
                                    char boardDigit = serial[1];
                                    if (boardDigit is >= '1' and <= '5')
                                        BoardRevision = $"BDM-0{boardDigit}0";
                                }
                            }
                        }

                        await PollVoltageLoopAsync();
                    }
                }
                catch
                {
                    // Metadata query is best-effort.
                }
            }

            private async Task PollVoltageLoopAsync()
            {
                while (!_cts.IsCancellationRequested)
                {
                    try
                    {
                        var voltBytes = SendTestCommand(deviceId: 4, actionId: 3, resultLength: 4);
                        if (voltBytes != null && voltBytes.Length >= 2)
                        {
                            int mv = BitConverter.ToUInt16(voltBytes, 0);
                            if (mv is > 2000 and < 6000)
                                BatteryVoltageMv = mv;
                        }
                    }
                    catch { }

                    await Task.Delay(TimeSpan.FromSeconds(15), _cts.Token);
                }
            }

            private byte[]? SendTestCommand(byte deviceId, byte actionId, int resultLength, byte[]? extraParams = null)
            {
                lock (_testLock)
                {
                    try
                    {
                        int featLen = Device.GetMaxFeatureReportLength();
                        if (featLen < 4) return null;

                        var cmd = new byte[featLen];
                        cmd[0] = 0x80;
                        cmd[1] = deviceId;
                        cmd[2] = actionId;
                        if (extraParams != null)
                            Array.Copy(extraParams, 0, cmd, 3, Math.Min(extraParams.Length, featLen - 3));

                        if (Connection == ConnectionKind.Bluetooth)
                            SonyCrc32.FillBluetoothFeatureChecksum(cmd);

                        Stream.SetFeature(cmd);
                        if (resultLength <= 0) return Array.Empty<byte>();

                        var result = new byte[resultLength];
                        var resp = new byte[featLen];
                        int page = 0;
                        var start = DateTime.UtcNow;

                        while ((DateTime.UtcNow - start).TotalMilliseconds < 900)
                        {
                            Array.Clear(resp, 0, resp.Length);
                            resp[0] = 0x81;
                            Stream.GetFeature(resp);

                            if (resp[0] == 0x81 && resp[1] == deviceId && resp[2] == actionId)
                            {
                                byte status = resp[3];
                                if (status == 2) // TEST_STATUS_COMPLETE
                                {
                                    int copyLen = Math.Min(resultLength - 56 * page, Math.Max(0, resp.Length - 4));
                                    if (copyLen > 0)
                                        Array.Copy(resp, 4, result, 56 * page, copyLen);
                                    return result;
                                }
                                if (status == 3) // TEST_STATUS_COMPLETE_2
                                {
                                    int copyLen = Math.Min(56, Math.Min(resultLength - 56 * page, Math.Max(0, resp.Length - 4)));
                                    if (copyLen > 0)
                                        Array.Copy(resp, 4, result, 56 * page, copyLen);
                                    page++;
                                    continue;
                                }
                            }

                            Thread.Sleep(10);
                        }
                    }
                    catch
                    {
                        return null;
                    }

                    return null;
                }
            }

            public void ControlWaveOut(bool enable, AudioRoutingTarget target)
            {
                if (Kind is not (ControllerKind.DualSense or ControllerKind.DualSenseEdge))
                    return;

                Task.Run(() =>
                {
                    if (enable)
                    {
                        SendOutput(new ControllerOutputCommand
                        {
                            ApplyAudioSettings = true,
                            AudioTarget = target,
                            HeadphoneVolume = target == AudioRoutingTarget.Headphone ? (byte)65 : (byte)0,
                            SpeakerVolume = target == AudioRoutingTarget.Speaker ? (byte)85 : (byte)0
                        });
                        Thread.Sleep(25);

                        var initParams = new byte[20];
                        if (target == AudioRoutingTarget.Headphone)
                        {
                            initParams[4] = 4;
                            initParams[6] = 6;
                        }
                        else
                        {
                            initParams[2] = 8;
                        }
                        SendTestCommand(deviceId: 6, actionId: 4, resultLength: 0, extraParams: initParams);
                    }

                    var ctrl = new byte[] { enable ? (byte)1 : (byte)0, 1, 0 };
                    SendTestCommand(deviceId: 6, actionId: 2, resultLength: 0, extraParams: ctrl);
                });
            }

            private void ReadLoop()
            {
                int bufSize = Math.Max(64, Device.GetMaxInputReportLength());
                var buffer = new byte[bufSize];
                Stream.ReadTimeout = 500;

                while (!_cts.IsCancellationRequested)
                {
                    try
                    {
                        int bytesRead = Stream.Read(buffer, 0, buffer.Length);
                        if (bytesRead <= 0) continue;

                        var snapshot = ParseReport(buffer.AsSpan(0, bytesRead));
                        if (snapshot != null)
                            LatestSnapshot = snapshot;
                    }
                    catch (TimeoutException)
                    {
                        // Normal idle timeout.
                    }
                    catch
                    {
                        Disconnected?.Invoke(DeviceKey);
                        break;
                    }
                }
            }

            private ControllerSnapshot? ParseReport(ReadOnlySpan<byte> buf)
            {
                return Kind switch
                {
                    ControllerKind.DualSense or ControllerKind.DualSenseEdge => ParseDualSense(buf),
                    ControllerKind.DualShock4 => ParseDualShock4(buf),
                    _ => null
                };
            }

            private ControllerSnapshot? ParseDualSense(ReadOnlySpan<byte> buf)
            {
                byte reportId = buf[0];
                int p;
                if (Connection == ConnectionKind.Usb && reportId == 0x01 && buf.Length >= 55)
                {
                    p = 1;
                }
                else if (Connection == ConnectionKind.Bluetooth && reportId == 0x31 && buf.Length >= 56)
                {
                    p = 2;
                }
                else if (reportId == 0x01 && buf.Length >= 10)
                {
                    return new ControllerSnapshot
                    {
                        DeviceKey = DeviceKey,
                        DisplayName = Kind == ControllerKind.DualSenseEdge ? "DualSense Edge" : "DualSense",
                        Kind = Kind,
                        Connection = Connection,
                        VendorId = (ushort)Device.VendorID,
                        ProductId = (ushort)Device.ProductID,
                        FirmwareText = FirmwareText,
                        DetectedColorKey = DetectedColorKey,
                        BoardRevision = BoardRevision,
                        SerialNumber = SerialNumber,
                        BatteryVoltageMv = BatteryVoltageMv,
                        BatteryTier = BatteryTier.Unknown,
                        ChargeState = ChargeState.Unknown,
                        BatterySource = "HID Short Report",
                        LeftStickX = NormalizeAxis(buf[1]),
                        LeftStickY = NormalizeAxis(buf[2]),
                        RightStickX = NormalizeAxis(buf[3]),
                        RightStickY = NormalizeAxis(buf[4]),
                        LeftTrigger = buf[8],
                        RightTrigger = buf[9],
                        West = (buf[5] & 16) != 0,
                        South = (buf[5] & 32) != 0,
                        East = (buf[5] & 64) != 0,
                        North = (buf[5] & 128) != 0,
                        DPadUp = IsDPadUp(buf[5] & 0x0F),
                        DPadRight = IsDPadRight(buf[5] & 0x0F),
                        DPadDown = IsDPadDown(buf[5] & 0x0F),
                        DPadLeft = IsDPadLeft(buf[5] & 0x0F),
                        LeftBumper = (buf[6] & 1) != 0,
                        RightBumper = (buf[6] & 2) != 0,
                        LeftTriggerDigital = (buf[6] & 4) != 0,
                        RightTriggerDigital = (buf[6] & 8) != 0,
                        ViewOrCreate = (buf[6] & 16) != 0,
                        MenuOrOptions = (buf[6] & 32) != 0,
                        LeftStickClick = (buf[6] & 64) != 0,
                        RightStickClick = (buf[6] & 128) != 0,
                        GuideOrPs = (buf[7] & 1) != 0,
                        TouchpadClick = (buf[7] & 2) != 0
                    };
                }
                else
                {
                    return null;
                }

                byte keys0 = buf[p + 7];
                byte keys1 = buf[p + 8];
                byte keys2 = buf[p + 9];
                int dpad = keys0 & 0x0F;

                int touchOffset = p + 32;
                byte tpId1 = buf[touchOffset];
                int tpX1 = ((buf[touchOffset + 2] & 0x0F) << 8) | buf[touchOffset + 1];
                int tpY1 = (buf[touchOffset + 3] << 4) | (buf[touchOffset + 2] >> 4);
                byte tpId2 = buf[touchOffset + 4];
                int tpX2 = ((buf[touchOffset + 6] & 0x0F) << 8) | buf[touchOffset + 5];
                int tpY2 = (buf[touchOffset + 7] << 4) | (buf[touchOffset + 6] >> 4);

                byte status0 = buf[p + 52];
                byte status1 = buf[p + 53];

                int chargeNibble = (status0 & 0xF0) >> 4;
                int rawLevel = status0 & 0x0F;
                var chargeState = chargeNibble switch
                {
                    0 => ChargeState.Discharging,
                    1 => ChargeState.Charging,
                    2 => ChargeState.Full,
                    10 or 11 or 15 => ChargeState.Error,
                    _ => ChargeState.Unknown
                };
                if (chargeState == ChargeState.Full)
                    rawLevel = 10;

                int? percent = rawLevel <= 10 ? (rawLevel == 10 ? 100 : rawLevel * 10 + 5) : null;
                var tier = PercentToTier(percent, Connection == ConnectionKind.Usb && chargeState == ChargeState.Full);

                return new ControllerSnapshot
                {
                    DeviceKey = DeviceKey,
                    DisplayName = Kind == ControllerKind.DualSenseEdge ? "DualSense Edge" : "DualSense",
                    Kind = Kind,
                    Connection = Connection,
                    VendorId = (ushort)Device.VendorID,
                    ProductId = (ushort)Device.ProductID,
                    FirmwareText = FirmwareText,
                    DetectedColorKey = DetectedColorKey,
                    BoardRevision = BoardRevision,
                    SerialNumber = SerialNumber,
                    BatteryVoltageMv = BatteryVoltageMv,
                    BatteryPercent = percent,
                    BatteryTier = tier,
                    ChargeState = chargeState,
                    BatterySource = Connection == ConnectionKind.Usb ? "Sony HID (USB)" : "Sony HID (BT)",
                    HeadsetConnected = (status1 & 0x01) != 0,
                    MicConnected = (status1 & 0x02) != 0,
                    LeftStickX = NormalizeAxis(buf[p + 0]),
                    LeftStickY = NormalizeAxis(buf[p + 1]),
                    RightStickX = NormalizeAxis(buf[p + 2]),
                    RightStickY = NormalizeAxis(buf[p + 3]),
                    LeftTrigger = buf[p + 4],
                    RightTrigger = buf[p + 5],
                    West = (keys0 & 16) != 0,
                    South = (keys0 & 32) != 0,
                    East = (keys0 & 64) != 0,
                    North = (keys0 & 128) != 0,
                    DPadUp = IsDPadUp(dpad),
                    DPadRight = IsDPadRight(dpad),
                    DPadDown = IsDPadDown(dpad),
                    DPadLeft = IsDPadLeft(dpad),
                    LeftBumper = (keys1 & 1) != 0,
                    RightBumper = (keys1 & 2) != 0,
                    LeftTriggerDigital = (keys1 & 4) != 0,
                    RightTriggerDigital = (keys1 & 8) != 0,
                    ViewOrCreate = (keys1 & 16) != 0,
                    MenuOrOptions = (keys1 & 32) != 0,
                    LeftStickClick = (keys1 & 64) != 0,
                    RightStickClick = (keys1 & 128) != 0,
                    GuideOrPs = (keys2 & 1) != 0,
                    TouchpadClick = (keys2 & 2) != 0,
                    MicMute = (keys2 & 4) != 0,
                    FnLeft = (keys2 & 16) != 0,
                    FnRight = (keys2 & 32) != 0,
                    PaddleLeft = (keys2 & 64) != 0,
                    PaddleRight = (keys2 & 128) != 0,
                    GyroPitch = ReadInt16Le(buf, p + 15),
                    GyroYaw = ReadInt16Le(buf, p + 17),
                    GyroRoll = ReadInt16Le(buf, p + 19),
                    AccelX = ReadInt16Le(buf, p + 21),
                    AccelY = ReadInt16Le(buf, p + 23),
                    AccelZ = ReadInt16Le(buf, p + 25),
                    Touch1Active = tpId1 < 128,
                    Touch1X = tpX1,
                    Touch1Y = tpY1,
                    Touch2Active = tpId2 < 128,
                    Touch2X = tpX2,
                    Touch2Y = tpY2
                };
            }

            private ControllerSnapshot? ParseDualShock4(ReadOnlySpan<byte> buf)
            {
                byte reportId = buf[0];
                int p;
                if (Connection == ConnectionKind.Usb && reportId == 0x01 && buf.Length >= 32)
                    p = 1;
                else if (Connection == ConnectionKind.Bluetooth && reportId == 0x11 && buf.Length >= 34)
                    p = 3;
                else if (reportId == 0x01 && buf.Length >= 10)
                    p = 1;
                else
                    return null;

                byte keys0 = buf[p + 4];
                byte keys1 = buf[p + 5];
                byte keys2 = buf[p + 6];
                int dpad = keys0 & 0x0F;

                int? percent = null;
                var chargeState = ChargeState.Unknown;
                bool mic = false;
                bool headset = false;

                if (buf.Length > p + 29)
                {
                    byte status = buf[p + 29];
                    bool cable = (status & 0x10) != 0;
                    int rawLevel = status & 0x0F;
                    if (!cable)
                    {
                        chargeState = ChargeState.Discharging;
                        percent = Math.Clamp(rawLevel * 10 + 5, 0, 100);
                    }
                    else if (rawLevel == 11)
                    {
                        chargeState = ChargeState.Full;
                        percent = 100;
                    }
                    else if (rawLevel <= 10)
                    {
                        chargeState = ChargeState.Charging;
                        percent = Math.Clamp(rawLevel * 10, 0, 100);
                    }
                    else
                    {
                        chargeState = ChargeState.Error;
                    }

                    mic = (status & 0x20) != 0;
                    headset = (status & 0x40) != 0;
                }

                bool tp1Active = false, tp2Active = false;
                int tpX1 = 0, tpY1 = 0, tpX2 = 0, tpY2 = 0;
                if (buf.Length > p + 41)
                {
                    int t = p + 34;
                    byte id1 = buf[t];
                    tp1Active = id1 < 128;
                    tpX1 = ((buf[t + 2] & 0x0F) << 8) | buf[t + 1];
                    tpY1 = (buf[t + 3] << 4) | (buf[t + 2] >> 4);
                    byte id2 = buf[t + 4];
                    tp2Active = id2 < 128;
                    tpX2 = ((buf[t + 6] & 0x0F) << 8) | buf[t + 5];
                    tpY2 = (buf[t + 7] << 4) | (buf[t + 6] >> 4);
                }

                return new ControllerSnapshot
                {
                    DeviceKey = DeviceKey,
                    DisplayName = "DualShock 4",
                    Kind = ControllerKind.DualShock4,
                    Connection = Connection,
                    VendorId = (ushort)Device.VendorID,
                    ProductId = (ushort)Device.ProductID,
                    BatteryPercent = percent,
                    BatteryTier = PercentToTier(percent, false),
                    ChargeState = chargeState,
                    BatterySource = Connection == ConnectionKind.Usb ? "Sony HID (USB)" : "Sony HID (BT)",
                    HeadsetConnected = headset,
                    MicConnected = mic,
                    LeftStickX = NormalizeAxis(buf[p + 0]),
                    LeftStickY = NormalizeAxis(buf[p + 1]),
                    RightStickX = NormalizeAxis(buf[p + 2]),
                    RightStickY = NormalizeAxis(buf[p + 3]),
                    LeftTrigger = buf[p + 7],
                    RightTrigger = buf[p + 8],
                    West = (keys0 & 16) != 0,
                    South = (keys0 & 32) != 0,
                    East = (keys0 & 64) != 0,
                    North = (keys0 & 128) != 0,
                    DPadUp = IsDPadUp(dpad),
                    DPadRight = IsDPadRight(dpad),
                    DPadDown = IsDPadDown(dpad),
                    DPadLeft = IsDPadLeft(dpad),
                    LeftBumper = (keys1 & 1) != 0,
                    RightBumper = (keys1 & 2) != 0,
                    LeftTriggerDigital = (keys1 & 4) != 0,
                    RightTriggerDigital = (keys1 & 8) != 0,
                    ViewOrCreate = (keys1 & 16) != 0,
                    MenuOrOptions = (keys1 & 32) != 0,
                    LeftStickClick = (keys1 & 64) != 0,
                    RightStickClick = (keys1 & 128) != 0,
                    GuideOrPs = (keys2 & 1) != 0,
                    TouchpadClick = (keys2 & 2) != 0,
                    GyroPitch = buf.Length > p + 17 ? ReadInt16Le(buf, p + 12) : (short)0,
                    GyroYaw = buf.Length > p + 17 ? ReadInt16Le(buf, p + 14) : (short)0,
                    GyroRoll = buf.Length > p + 17 ? ReadInt16Le(buf, p + 16) : (short)0,
                    AccelX = buf.Length > p + 23 ? ReadInt16Le(buf, p + 18) : (short)0,
                    AccelY = buf.Length > p + 23 ? ReadInt16Le(buf, p + 20) : (short)0,
                    AccelZ = buf.Length > p + 23 ? ReadInt16Le(buf, p + 22) : (short)0,
                    Touch1Active = tp1Active,
                    Touch1X = tpX1,
                    Touch1Y = tpY1,
                    Touch2Active = tp2Active,
                    Touch2X = tpX2,
                    Touch2Y = tpY2
                };
            }

            public void SendOutput(ControllerOutputCommand cmd)
            {
                lock (_writeLock)
                {
                    try
                    {
                        if (Kind is ControllerKind.DualSense or ControllerKind.DualSenseEdge)
                            SendDualSenseOutput(cmd);
                        else if (Kind == ControllerKind.DualShock4)
                            SendDualShock4Output(cmd);
                    }
                    catch
                    {
                        // Ignore transient write failures.
                    }
                }
            }

            public void SendRawReport(byte[] fullReportWithId)
            {
                lock (_writeLock)
                {
                    try
                    {
                        Stream.Write(fullReportWithId);
                    }
                    catch { }
                }
            }

            private void SendDualSenseOutput(ControllerOutputCommand cmd)
            {
                var payload = new byte[47];
                byte flag0 = 0x0F; // rumble + left/right adaptive triggers
                if (cmd.ApplyAudioSettings)
                {
                    flag0 |= 0x80 | 0x20 | 0x10; // audioControl + speakerVolume + headphoneVolume
                    payload[4] = cmd.HeadphoneVolume;
                    payload[5] = cmd.SpeakerVolume;
                    payload[7] = cmd.AudioTarget == AudioRoutingTarget.Speaker ? (byte)0x30 : (byte)0x00;
                }

                payload[0] = flag0;
                payload[1] = 0x04 | 0x02; // lightbar RGB + player LEDs
                payload[2] = cmd.RightMotor;
                payload[3] = cmd.LeftMotor;

                FillAdaptiveTrigger(payload, 10, cmd.RightTriggerMode, cmd.RightTriggerStart, cmd.RightTriggerEnd, cmd.RightTriggerForce, cmd.RightTriggerFrequency);
                FillAdaptiveTrigger(payload, 21, cmd.LeftTriggerMode, cmd.LeftTriggerStart, cmd.LeftTriggerEnd, cmd.LeftTriggerForce, cmd.LeftTriggerFrequency);

                payload[44] = cmd.LightbarR;
                payload[45] = cmd.LightbarG;
                payload[46] = cmd.LightbarB;

                if (Connection == ConnectionKind.Usb)
                {
                    int len = Math.Max(48, Device.GetMaxOutputReportLength());
                    var report = new byte[len];
                    report[0] = 0x02;
                    Array.Copy(payload, 0, report, 1, payload.Length);
                    Stream.Write(report);
                }
                else
                {
                    int len = Math.Max(78, Device.GetMaxOutputReportLength());
                    var report = new byte[len];
                    report[0] = 0x31;
                    report[1] = (byte)((_btSeq++ & 0x0F) << 4);
                    report[2] = 0x10;
                    Array.Copy(payload, 0, report, 3, payload.Length);
                    SonyCrc32.FillBluetoothOutputChecksum(report);
                    Stream.Write(report);
                }
            }

            private static void FillAdaptiveTrigger(
                byte[] payload,
                int startIndex,
                DualSenseTriggerMode mode,
                byte startPos,
                byte endPos,
                byte force,
                byte frequency)
            {
                payload[startIndex] = (byte)mode;
                switch (mode)
                {
                    case DualSenseTriggerMode.Resistance:
                        payload[startIndex + 1] = startPos;
                        payload[startIndex + 2] = force;
                        break;
                    case DualSenseTriggerMode.WeaponTrigger:
                        payload[startIndex + 1] = startPos;
                        payload[startIndex + 2] = endPos;
                        payload[startIndex + 3] = force;
                        break;
                    case DualSenseTriggerMode.AutoVibration:
                        payload[startIndex + 1] = frequency;
                        payload[startIndex + 2] = force;
                        payload[startIndex + 3] = startPos;
                        break;
                }
            }

            private void SendDualShock4Output(ControllerOutputCommand cmd)
            {
                if (Connection == ConnectionKind.Usb)
                {
                    int len = Math.Max(32, Device.GetMaxOutputReportLength());
                    var report = new byte[len];
                    report[0] = 0x05;
                    report[1] = 0xFF;
                    report[2] = 0x04;
                    report[4] = cmd.RightMotor;
                    report[5] = cmd.LeftMotor;
                    report[6] = cmd.LightbarR;
                    report[7] = cmd.LightbarG;
                    report[8] = cmd.LightbarB;
                    Stream.Write(report);
                }
                else
                {
                    int len = Math.Max(78, Device.GetMaxOutputReportLength());
                    var report = new byte[len];
                    report[0] = 0x11;
                    report[1] = 0xC0;
                    report[2] = 0x20;
                    report[3] = 0xF3;
                    report[4] = 0x04;
                    report[6] = cmd.RightMotor;
                    report[7] = cmd.LeftMotor;
                    report[8] = cmd.LightbarR;
                    report[9] = cmd.LightbarG;
                    report[10] = cmd.LightbarB;
                    SonyCrc32.FillBluetoothOutputChecksum(report);
                    Stream.Write(report);
                }
            }

            private static double NormalizeAxis(byte value) => (2.0 * value / 255.0) - 1.0;

            private static short ReadInt16Le(ReadOnlySpan<byte> buf, int offset)
                => (short)(buf[offset] | (buf[offset + 1] << 8));

            private static bool IsDPadUp(int d) => d is 0 or 1 or 7;
            private static bool IsDPadRight(int d) => d is 1 or 2 or 3;
            private static bool IsDPadDown(int d) => d is 3 or 4 or 5;
            private static bool IsDPadLeft(int d) => d is 5 or 6 or 7;

            private static BatteryTier PercentToTier(int? percent, bool wired)
            {
                if (wired && percent == null) return BatteryTier.Wired;
                if (!percent.HasValue) return BatteryTier.Unknown;
                return percent.Value switch
                {
                    <= 10 => BatteryTier.Empty,
                    <= 35 => BatteryTier.Low,
                    <= 75 => BatteryTier.Medium,
                    _ => BatteryTier.Full
                };
            }

            public void Dispose()
            {
                _cts.Cancel();
                Stream.Dispose();
                _cts.Dispose();
            }
        }

        private readonly ConcurrentDictionary<string, SonyDeviceSession> _sessions = new();
        private DateTime _lastEnumerateUtc = DateTime.MinValue;
        private bool _disposed;

        public IReadOnlyList<ControllerSnapshot> PollDevices()
        {
            if (_disposed) return Array.Empty<ControllerSnapshot>();

            var now = DateTime.UtcNow;
            if ((now - _lastEnumerateUtc).TotalSeconds >= 2)
            {
                _lastEnumerateUtc = now;
                RefreshConnectedSessions();
            }

            return _sessions.Values
                .Select(s => s.LatestSnapshot)
                .Where(s => s != null)
                .Cast<ControllerSnapshot>()
                .OrderBy(s => s.DeviceKey, StringComparer.Ordinal)
                .ToList();
        }

        public void SendOutput(string deviceKey, ControllerOutputCommand command)
        {
            if (_sessions.TryGetValue(deviceKey, out var session))
                session.SendOutput(command);
        }

        public void SendRawReport(string deviceKey, byte[] reportWithId)
        {
            if (_sessions.TryGetValue(deviceKey, out var session))
                session.SendRawReport(reportWithId);
        }

        public void ControlWaveOut(string deviceKey, bool enable, AudioRoutingTarget target)
        {
            if (_sessions.TryGetValue(deviceKey, out var session))
                session.ControlWaveOut(enable, target);
        }

        private void RefreshConnectedSessions()
        {
            try
            {
                var devices = DeviceList.Local.GetHidDevices(SonyVendorId);
                foreach (var dev in devices)
                {
                    ControllerKind? kind = dev.ProductID switch
                    {
                        PidDualSense => ControllerKind.DualSense,
                        PidDualSenseEdge => ControllerKind.DualSenseEdge,
                        PidDualShockV1 or PidDualShockV2 => ControllerKind.DualShock4,
                        _ => null
                    };
                    if (kind == null) continue;

                    int maxInput = dev.GetMaxInputReportLength();
                    if (maxInput < 32) continue;

                    string key = $"sony:{dev.DevicePath}";
                    if (_sessions.ContainsKey(key)) continue;

                    if (dev.TryOpen(out var stream))
                    {
                        var conn = maxInput <= 64 ? ConnectionKind.Usb : ConnectionKind.Bluetooth;
                        var session = new SonyDeviceSession
                        {
                            DeviceKey = key,
                            Device = dev,
                            Stream = stream,
                            Kind = kind.Value,
                            Connection = conn
                        };
                        session.Disconnected += k =>
                        {
                            if (_sessions.TryRemove(k, out var dead))
                                dead.Dispose();
                        };

                        if (_sessions.TryAdd(key, session))
                            session.Start();
                        else
                            session.Dispose();
                    }
                }
            }
            catch
            {
                // Ignore HID enumeration errors.
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var session in _sessions.Values)
                session.Dispose();
            _sessions.Clear();
        }
    }
}
