using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ControllerHub.Models;
using Microsoft.Win32;

namespace ControllerHub.Services
{
    public sealed class SettingsService
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRunValueName = "ControllerHub";

        private static readonly string SettingsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ControllerHub");

        private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true
        };

        public AppSettings Current { get; private set; }

        public event EventHandler? SettingsChanged;

        public SettingsService()
        {
            Current = Load();
        }

        private static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath);
                    var parsed = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                    if (parsed != null)
                    {
                        parsed.ControllerColorOverrides ??= new();
                        parsed.ControllerCalibrations ??= new();
                        return parsed;
                    }
                }
            }
            catch
            {
                // Fall back to defaults.
            }

            return new AppSettings();
        }

        public string? GetColorOverride(string deviceKey)
            => Current.ControllerColorOverrides.TryGetValue(deviceKey, out var color) ? color : null;

        public void SetColorOverride(string deviceKey, string colorKey)
        {
            Current.ControllerColorOverrides[deviceKey] = colorKey;
            Save();
        }

        public CalibrationSettings GetCalibration(string deviceKey)
        {
            if (Current.ControllerCalibrations.TryGetValue(deviceKey, out var cal))
                return cal.Clone();
            return new CalibrationSettings();
        }

        public void SetCalibration(string deviceKey, CalibrationSettings settings)
        {
            Current.ControllerCalibrations[deviceKey] = settings.Clone();
            Save();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(SettingsDir);
                var json = JsonSerializer.Serialize(Current, JsonOptions);
                File.WriteAllText(SettingsPath, json);
                ApplyAutoStart(Current.StartWithWindows);
            }
            catch
            {
                // Ignore restricted profile failures.
            }

            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }

        private static void ApplyAutoStart(bool enabled)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
                if (key == null) return;

                if (enabled)
                {
                    var exePath = Process.GetCurrentProcess().MainModule?.FileName;
                    if (!string.IsNullOrEmpty(exePath))
                        key.SetValue(AppRunValueName, $"\"{exePath}\"");
                }
                else
                {
                    key.DeleteValue(AppRunValueName, throwOnMissingValue: false);
                }
            }
            catch { }
        }
    }
}
