using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Media;
using System.Windows.Forms;
using ControllerHub.Models;
using Microsoft.Win32;

namespace ControllerHub.Services
{
    public sealed class TrayIconService : IDisposable
    {
        private const string ThemeRegKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private const string ThemeRegValueName = "SystemUsesLightTheme";

        private readonly SettingsService _settings;
        private readonly NotifyIcon _notifyIcon;
        private readonly HashSet<string> _notifiedLowKeys = new();
        private readonly Dictionary<string, Icon> _iconCache = new(StringComparer.OrdinalIgnoreCase);

        private int _cycleIndex;
        private DateTime _lastCycleUtc = DateTime.MinValue;
        private DateTime _lastSoundUtc = DateTime.MinValue;
        private SoundPlayer? _soundPlayer;
        private string _currentIconName = string.Empty;

        public event Action? OpenDashboardRequested;
        public event Action? OpenSettingsRequested;
        public event Action? ExitRequested;

        public TrayIconService(SettingsService settings)
        {
            _settings = settings;
            _settings.SettingsChanged += (_, _) => ReloadSound();
            ReloadSound();

            var menu = new ContextMenuStrip();
            menu.Items.Add("Open Controller Hub", null, (_, _) => OpenDashboardRequested?.Invoke());
            menu.Items.Add("Settings", null, (_, _) => OpenSettingsRequested?.Invoke());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke());

            _notifyIcon = new NotifyIcon
            {
                Visible = true,
                Text = "Controller Hub · Waiting for controller...",
                ContextMenuStrip = menu
            };
            _notifyIcon.DoubleClick += (_, _) => OpenDashboardRequested?.Invoke();

            SetIconByFileName(GetThemedFallbackIcon());
        }

        public void UpdateFromSnapshots(IReadOnlyList<ControllerSnapshot> snapshots)
        {
            if (snapshots.Count == 0)
            {
                _notifiedLowKeys.Clear();
                _notifyIcon.Text = "Controller Hub · No controller connected";
                SetIconByFileName(GetThemedFallbackIcon());
                return;
            }

            CheckLowBatteryAlerts(snapshots);

            var now = DateTime.UtcNow;
            if ((now - _lastCycleUtc).TotalSeconds >= 4 || _cycleIndex >= snapshots.Count)
            {
                _cycleIndex = snapshots.Count == 0 ? 0 : (_cycleIndex + 1) % snapshots.Count;
                _lastCycleUtc = now;
            }

            var active = snapshots[_cycleIndex];
            string batteryPart = active.BatteryPercent.HasValue
                ? $"{active.BatteryPercent}%{(active.ChargeState == ChargeState.Charging ? " ⚡" : "")}"
                : active.BatteryTier.ToString();

            string tooltip = $"[{active.SlotNumber}/{snapshots.Count}] {active.DisplayName}: {batteryPart}";
            _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;

            SetIconByFileName(SelectIconForSnapshot(active));
        }

        private void CheckLowBatteryAlerts(IReadOnlyList<ControllerSnapshot> snapshots)
        {
            int threshold = _settings.Current.LowBatteryThresholdPercent;

            foreach (var snap in snapshots)
            {
                if (snap.BatteryTier == BatteryTier.Wired || snap.ChargeState is ChargeState.Charging or ChargeState.Wired)
                {
                    _notifiedLowKeys.Remove(snap.DeviceKey);
                    continue;
                }

                bool isLow = snap.BatteryPercent.HasValue
                    ? snap.BatteryPercent.Value <= threshold
                    : snap.BatteryTier == BatteryTier.Empty;

                if (!isLow)
                {
                    _notifiedLowKeys.Remove(snap.DeviceKey);
                    continue;
                }

                if (_settings.Current.EnableLowBatteryNotifications && !_notifiedLowKeys.Contains(snap.DeviceKey))
                {
                    _notifiedLowKeys.Add(snap.DeviceKey);
                    string pct = snap.BatteryPercent.HasValue ? $"{snap.BatteryPercent}%" : snap.BatteryTier.ToString();
                    _notifyIcon.ShowBalloonTip(
                        5000,
                        "Low Controller Battery",
                        $"{snap.DisplayName} (Slot {snap.SlotNumber}) is at {pct}.",
                        ToolTipIcon.Warning);
                }

                if (_settings.Current.EnableLowBatterySound && _soundPlayer != null)
                {
                    bool shouldPlay = _settings.Current.LoopLowBatterySound
                        ? (DateTime.UtcNow - _lastSoundUtc).TotalSeconds >= 10
                        : _lastSoundUtc == DateTime.MinValue;

                    if (shouldPlay)
                    {
                        try
                        {
                            _soundPlayer.Play();
                            _lastSoundUtc = DateTime.UtcNow;
                        }
                        catch { }
                    }
                }
            }
        }

        private string SelectIconForSnapshot(ControllerSnapshot snap)
        {
            if (snap.BatteryPercent.HasValue)
            {
                int p = snap.BatteryPercent.Value;
                int bucket = (int)(Math.Round(p / 10.0) * 10);
                bucket = Math.Clamp(bucket, 0, 100);
                string candidate = $"icon{bucket:00}.ico";
                if (bucket == 100) candidate = "icon100.ico";
                if (IconExists(candidate)) return candidate;
            }

            string slotWord = snap.SlotNumber switch
            {
                1 => "one",
                2 => "two",
                3 => "three",
                _ => "four"
            };
            string tierWord = snap.BatteryTier switch
            {
                BatteryTier.Wired => "wired",
                BatteryTier.Empty => "empty",
                BatteryTier.Low => "low",
                BatteryTier.Medium => "medium",
                BatteryTier.Full => "full",
                _ => "disconnected"
            };
            string suffix = IsLightTaskbar() ? "-black" : "";
            string file = $"battery_{tierWord}_{slotWord}{suffix}.ico";
            return IconExists(file) ? file : GetThemedFallbackIcon();
        }

        private string GetThemedFallbackIcon()
            => IsLightTaskbar() ? "battery_unknown-black.ico" : "battery_unknown.ico";

        private static bool IsLightTaskbar()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(ThemeRegKeyPath);
                if (key?.GetValue(ThemeRegValueName) is int val)
                    return val > 0;
            }
            catch { }
            return false;
        }

        private void ReloadSound()
        {
            var wav = _settings.Current.CustomWavPath;
            _soundPlayer = !string.IsNullOrWhiteSpace(wav) && File.Exists(wav) ? new SoundPlayer(wav) : null;
            _lastSoundUtc = DateTime.MinValue;
        }

        private static string GetIconPath(string fileName)
            => Path.Combine(AppContext.BaseDirectory, "Resources", "Icons", fileName);

        private static bool IconExists(string fileName) => File.Exists(GetIconPath(fileName));

        private void SetIconByFileName(string fileName)
        {
            if (string.Equals(_currentIconName, fileName, StringComparison.OrdinalIgnoreCase))
                return;

            var path = GetIconPath(fileName);
            if (!File.Exists(path)) return;

            if (!_iconCache.TryGetValue(path, out var icon))
            {
                icon = new Icon(path);
                _iconCache[path] = icon;
            }

            _notifyIcon.Icon = icon;
            _currentIconName = fileName;
        }

        public void Dispose()
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            foreach (var icon in _iconCache.Values)
                icon.Dispose();
            _iconCache.Clear();
            _soundPlayer?.Dispose();
        }
    }
}
