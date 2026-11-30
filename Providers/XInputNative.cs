using System;
using System.Runtime.InteropServices;

namespace ControllerHub.Providers
{
    internal static class XInputNative
    {
        private const string DllName = "xinput1_4.dll";

        [Flags]
        public enum XInputButtons : ushort
        {
            DPadUp = 0x0001,
            DPadDown = 0x0002,
            DPadLeft = 0x0004,
            DPadRight = 0x0008,
            Start = 0x0010,
            Back = 0x0020,
            LeftThumb = 0x0040,
            RightThumb = 0x0080,
            LeftShoulder = 0x0100,
            RightShoulder = 0x0200,
            Guide = 0x0400, // Undocumented guide bit when using XInputGetStateEx if needed
            A = 0x1000,
            B = 0x2000,
            X = 0x4000,
            Y = 0x8000
        }

        public enum BatteryDevType : byte
        {
            Gamepad = 0x00,
            Headset = 0x01
        }

        public enum BatteryType : byte
        {
            Disconnected = 0x00,
            Wired = 0x01,
            Alkaline = 0x02,
            Nimh = 0x03,
            Unknown = 0xFF
        }

        public enum BatteryLevelByte : byte
        {
            Empty = 0x00,
            Low = 0x01,
            Medium = 0x02,
            Full = 0x03
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XInputGamepad
        {
            public ushort Buttons;
            public byte LeftTrigger;
            public byte RightTrigger;
            public short ThumbLX;
            public short ThumbLY;
            public short ThumbRX;
            public short ThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XInputState
        {
            public uint PacketNumber;
            public XInputGamepad Gamepad;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XInputVibration
        {
            public ushort LeftMotorSpeed;
            public ushort RightMotorSpeed;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XInputBatteryInformation
        {
            public BatteryType BatteryType;
            public BatteryLevelByte BatteryLevel;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XInputCapabilities
        {
            public byte Type;
            public byte SubType;
            public ushort Flags;
            public XInputGamepad Gamepad;
            public XInputVibration Vibration;
        }

        [DllImport(DllName, EntryPoint = "XInputGetState")]
        public static extern int GetState(int dwUserIndex, out XInputState pState);

        // Ordinal 100 in xinput1_4.dll also reads the Xbox Guide button.
        [DllImport(DllName, EntryPoint = "#100")]
        public static extern int GetStateEx(int dwUserIndex, out XInputState pState);

        [DllImport(DllName, EntryPoint = "XInputSetState")]
        public static extern int SetState(int dwUserIndex, ref XInputVibration pVibration);

        [DllImport(DllName, EntryPoint = "XInputGetBatteryInformation")]
        public static extern int GetBatteryInformation(int dwUserIndex, BatteryDevType devType, out XInputBatteryInformation pBatteryInformation);

        [DllImport(DllName, EntryPoint = "XInputGetCapabilities")]
        public static extern int GetCapabilities(int dwUserIndex, uint dwFlags, out XInputCapabilities pCapabilities);
    }
}
