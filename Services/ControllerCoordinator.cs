using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using ControllerHub.Models;
using ControllerHub.Providers;
using ControllerHub.ViewModels;

namespace ControllerHub.Services
{
    public sealed class ControllerCoordinator : IDisposable
    {
        private readonly SettingsService _settings;
        private readonly BleBatteryProvider _bleBattery = new();
        private readonly SonyHidProvider _sonyProvider = new();
        private readonly XboxControllerProvider _xboxProvider;
        private readonly DispatcherTimer _timer;

        private bool _isHighRateMode = true;

        public ControllerAudioService AudioService { get; }
        public ObservableCollection<ControllerSlotViewModel> Controllers { get; } = new();

        public event Action<ControllerSlotViewModel>? TestModeRequested;
        public event Action<IReadOnlyList<ControllerSnapshot>>? SnapshotsUpdated;

        public ControllerCoordinator(SettingsService settings)
        {
            _settings = settings;
            _xboxProvider = new XboxControllerProvider(_bleBattery);
            AudioService = new ControllerAudioService(_sonyProvider);

            _timer = new DispatcherTimer(DispatcherPriority.Normal, Application.Current.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.Current.PollingIntervalMs, 10, 200))
            };
            _timer.Tick += (_, _) => PollAll();

            _settings.SettingsChanged += (_, _) => UpdateTimerInterval();
        }

        public void Start()
        {
            PollAll();
            _timer.Start();
        }

        public void SetHighRateMode(bool highRate)
        {
            _isHighRateMode = highRate;
            UpdateTimerInterval();
        }

        public void SendOutput(string deviceKey, ControllerOutputCommand command)
        {
            if (deviceKey.StartsWith("sony:", StringComparison.Ordinal))
                _sonyProvider.SendOutput(deviceKey, command);
            else if (deviceKey.StartsWith("xinput:", StringComparison.Ordinal))
                _xboxProvider.SendOutput(deviceKey, command);
        }

        private void UpdateTimerInterval()
        {
            int intervalMs = _isHighRateMode
                ? Math.Clamp(_settings.Current.PollingIntervalMs, 10, 200)
                : 1000;
            _timer.Interval = TimeSpan.FromMilliseconds(intervalMs);
        }

        private void PollAll()
        {
            var combined = new List<ControllerSnapshot>();
            combined.AddRange(_xboxProvider.PollDevices(_settings.Current.XboxBatteryMode));
            combined.AddRange(_sonyProvider.PollDevices());

            for (int i = 0; i < combined.Count; i++)
                combined[i].SlotNumber = i + 1;

            var activeKeys = new HashSet<string>(combined.Select(c => c.DeviceKey));

            for (int i = Controllers.Count - 1; i >= 0; i--)
            {
                if (!activeKeys.Contains(Controllers[i].DeviceKey))
                {
                    Controllers[i].StopAllMotors();
                    Controllers.RemoveAt(i);
                }
            }

            for (int i = 0; i < combined.Count; i++)
            {
                var snap = combined[i];
                var existing = Controllers.FirstOrDefault(c => c.DeviceKey == snap.DeviceKey);
                if (existing != null)
                {
                    existing.ApplySnapshot(snap);
                    int oldIndex = Controllers.IndexOf(existing);
                    if (oldIndex != i)
                        Controllers.Move(oldIndex, i);
                }
                else
                {
                    var vm = new ControllerSlotViewModel(
                        snap,
                        _settings,
                        AudioService,
                        SendOutput,
                        slot => TestModeRequested?.Invoke(slot));
                    Controllers.Insert(Math.Min(i, Controllers.Count), vm);
                }
            }

            SnapshotsUpdated?.Invoke(combined);
        }

        public void Dispose()
        {
            _timer.Stop();
            AudioService.Dispose();
            foreach (var c in Controllers)
                c.StopAllMotors();
            _sonyProvider.Dispose();
            _bleBattery.Dispose();
        }
    }
}
