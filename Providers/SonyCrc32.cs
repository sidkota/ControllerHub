using System;

namespace ControllerHub.Providers
{
    /// <summary>
    /// CRC32 checksum helpers for DualSense and DualShock 4 Bluetooth reports,
    /// ported from dualsense-tester.
    /// </summary>
    internal static class SonyCrc32
    {
        private static readonly uint[] CrcTable = BuildTable();

        private static uint[] BuildTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[n] = c;
            }
            return table;
        }

        public static uint Compute(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> payload)
        {
            uint crc = 0xFFFFFFFFu;
            foreach (byte b in prefix)
                crc = (crc >> 8) ^ CrcTable[(crc ^ b) & 0xFF];
            foreach (byte b in payload)
                crc = (crc >> 8) ^ CrcTable[(crc ^ b) & 0xFF];
            return crc ^ 0xFFFFFFFFu;
        }

        /// <summary>
        /// Writes Bluetooth output report CRC32 (prefix 0xA2) into the last 4 bytes of a report buffer
        /// whose first byte is the Report ID (e.g. 0x31, 0x36, or 0x11).
        /// </summary>
        public static void FillBluetoothOutputChecksum(byte[] fullReportWithId)
        {
            if (fullReportWithId.Length < 6) return;
            byte reportId = fullReportWithId[0];
            uint crc = Compute(
                new byte[] { 0xA2, reportId },
                new ReadOnlySpan<byte>(fullReportWithId, 1, fullReportWithId.Length - 5));

            int offset = fullReportWithId.Length - 4;
            fullReportWithId[offset] = (byte)(crc & 0xFF);
            fullReportWithId[offset + 1] = (byte)((crc >> 8) & 0xFF);
            fullReportWithId[offset + 2] = (byte)((crc >> 16) & 0xFF);
            fullReportWithId[offset + 3] = (byte)((crc >> 24) & 0xFF);
        }

        /// <summary>
        /// Writes Bluetooth feature report CRC32 (prefix 0x53) into the last 4 bytes of a feature buffer
        /// whose first byte is the Report ID (e.g. 0x80).
        /// </summary>
        public static void FillBluetoothFeatureChecksum(byte[] fullReportWithId)
        {
            if (fullReportWithId.Length < 6) return;
            byte reportId = fullReportWithId[0];
            uint crc = Compute(
                new byte[] { 0x53, reportId },
                new ReadOnlySpan<byte>(fullReportWithId, 1, fullReportWithId.Length - 5));

            int offset = fullReportWithId.Length - 4;
            fullReportWithId[offset] = (byte)(crc & 0xFF);
            fullReportWithId[offset + 1] = (byte)((crc >> 8) & 0xFF);
            fullReportWithId[offset + 2] = (byte)((crc >> 16) & 0xFF);
            fullReportWithId[offset + 3] = (byte)((crc >> 24) & 0xFF);
        }
    }
}
