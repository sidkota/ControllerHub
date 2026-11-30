using System;

namespace ControllerHub.Models
{
    /// <summary>
    /// Stick and trigger calibration settings ported from Online-Controller-Tester.
    /// </summary>
    public sealed class CalibrationSettings
    {
        public double Deadzone { get; set; } = 0.08;
        public double LeftSensitivity { get; set; } = 1.0;
        public double RightSensitivity { get; set; } = 1.0;
        public double TriggerSensitivity { get; set; } = 1.0;
        public bool InvertLeftX { get; set; }
        public bool InvertLeftY { get; set; }
        public bool InvertRightX { get; set; }
        public bool InvertRightY { get; set; }
        public bool ShowStickTrail { get; set; }

        public CalibrationSettings Clone() => (CalibrationSettings)MemberwiseClone();

        public static double ApplyAxisCalibration(double value, double sensitivity, bool invert, double deadzone)
        {
            double next = invert ? -value : value;
            if (Math.Abs(next) < deadzone)
                next = 0.0;
            next *= sensitivity;
            return Math.Clamp(next, -1.0, 1.0);
        }

        public static double ApplyTriggerCalibration(byte raw, double sensitivity)
            => Math.Clamp((raw / 255.0) * sensitivity, 0.0, 1.0);
    }
}
