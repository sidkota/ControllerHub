using System.Collections.Generic;

namespace ControllerHub.Models
{
    public sealed class AppSettings
    {
        public XboxBatteryDetectionMode XboxBatteryMode { get; set; } = XboxBatteryDetectionMode.Auto;
        public int LowBatteryThresholdPercent { get; set; } = 15;
        public bool EnableLowBatteryNotifications { get; set; } = true;
        public bool EnableLowBatterySound { get; set; } = false;
        public bool LoopLowBatterySound { get; set; } = false;
        public string CustomWavPath { get; set; } = string.Empty;
        public bool StartWithWindows { get; set; } = false;
        public bool MinimizeToTrayOnClose { get; set; } = true;
        public int PollingIntervalMs { get; set; } = 16;

        public Dictionary<string, string> ControllerColorOverrides { get; set; } = new();
        public Dictionary<string, CalibrationSettings> ControllerCalibrations { get; set; } = new();
    }
}
