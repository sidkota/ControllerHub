using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using ControllerHub.Helpers;
using ControllerHub.Models;
using ControllerHub.Services;

namespace ControllerHub.ViewModels
{
    public enum AppPage
    {
        Dashboard,
        TestMode,
        Settings
    }

    public sealed class MainViewModel : ObservableObject
    {
        private readonly ControllerCoordinator _coordinator;
        private readonly SettingsService _settingsService;

        private AppPage _currentPage = AppPage.Dashboard;
        private ControllerSlotViewModel? _selectedController;

        public MainViewModel(ControllerCoordinator coordinator, SettingsService settingsService)
        {
            _coordinator = coordinator;
            _settingsService = settingsService;

            _coordinator.TestModeRequested += OpenTestMode;
            _coordinator.Controllers.CollectionChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(ConnectedCount));
                OnPropertyChanged(nameof(HasControllers));
                OnPropertyChanged(nameof(HasNoControllers));
                OnPropertyChanged(nameof(IsSingleController));
                if (_selectedController != null && !_coordinator.Controllers.Contains(_selectedController))
                {
                    SelectedController = null;
                    CurrentPage = AppPage.Dashboard;
                }
            };

            ShowDashboardCommand = new RelayCommand(ShowDashboard);
            ShowSettingsCommand = new RelayCommand(ShowSettings);
            BrowseWavCommand = new RelayCommand(BrowseWavFile);
            SaveSettingsCommand = new RelayCommand(() => _settingsService.Save());
            OpenUrlCommand = new RelayCommand(OpenUrl);
        }

        public ObservableCollection<ControllerSlotViewModel> Controllers => _coordinator.Controllers;
        public int ConnectedCount => _coordinator.Controllers.Count;
        public bool HasControllers => _coordinator.Controllers.Count > 0;
        public bool HasNoControllers => _coordinator.Controllers.Count == 0;
        public bool IsSingleController => _coordinator.Controllers.Count == 1;

        public AppPage CurrentPage
        {
            get => _currentPage;
            set
            {
                if (SetProperty(ref _currentPage, value))
                {
                    OnPropertyChanged(nameof(IsDashboardActive));
                    OnPropertyChanged(nameof(IsTestModeActive));
                    OnPropertyChanged(nameof(IsSettingsActive));
                    _coordinator.SetHighRateMode(value == AppPage.TestMode);
                }
            }
        }

        public bool IsDashboardActive => CurrentPage == AppPage.Dashboard;
        public bool IsTestModeActive => CurrentPage == AppPage.TestMode;
        public bool IsSettingsActive => CurrentPage == AppPage.Settings;

        public ControllerSlotViewModel? SelectedController
        {
            get => _selectedController;
            set => SetProperty(ref _selectedController, value);
        }

        public XboxBatteryDetectionMode XboxBatteryMode
        {
            get => _settingsService.Current.XboxBatteryMode;
            set
            {
                if (_settingsService.Current.XboxBatteryMode != value)
                {
                    _settingsService.Current.XboxBatteryMode = value;
                    OnPropertyChanged();
                    _settingsService.Save();
                }
            }
        }

        public int LowBatteryThresholdPercent
        {
            get => _settingsService.Current.LowBatteryThresholdPercent;
            set
            {
                if (_settingsService.Current.LowBatteryThresholdPercent != value)
                {
                    _settingsService.Current.LowBatteryThresholdPercent = value;
                    OnPropertyChanged();
                    _settingsService.Save();
                }
            }
        }

        public bool EnableLowBatteryNotifications
        {
            get => _settingsService.Current.EnableLowBatteryNotifications;
            set
            {
                if (_settingsService.Current.EnableLowBatteryNotifications != value)
                {
                    _settingsService.Current.EnableLowBatteryNotifications = value;
                    OnPropertyChanged();
                    _settingsService.Save();
                }
            }
        }

        public bool EnableLowBatterySound
        {
            get => _settingsService.Current.EnableLowBatterySound;
            set
            {
                if (_settingsService.Current.EnableLowBatterySound != value)
                {
                    _settingsService.Current.EnableLowBatterySound = value;
                    OnPropertyChanged();
                    _settingsService.Save();
                }
            }
        }

        public bool LoopLowBatterySound
        {
            get => _settingsService.Current.LoopLowBatterySound;
            set
            {
                if (_settingsService.Current.LoopLowBatterySound != value)
                {
                    _settingsService.Current.LoopLowBatterySound = value;
                    OnPropertyChanged();
                    _settingsService.Save();
                }
            }
        }

        public string CustomWavPath
        {
            get => _settingsService.Current.CustomWavPath;
            set
            {
                if (_settingsService.Current.CustomWavPath != value)
                {
                    _settingsService.Current.CustomWavPath = value;
                    OnPropertyChanged();
                    _settingsService.Save();
                }
            }
        }

        public bool StartWithWindows
        {
            get => _settingsService.Current.StartWithWindows;
            set
            {
                if (_settingsService.Current.StartWithWindows != value)
                {
                    _settingsService.Current.StartWithWindows = value;
                    OnPropertyChanged();
                    _settingsService.Save();
                }
            }
        }

        public bool MinimizeToTrayOnClose
        {
            get => _settingsService.Current.MinimizeToTrayOnClose;
            set
            {
                if (_settingsService.Current.MinimizeToTrayOnClose != value)
                {
                    _settingsService.Current.MinimizeToTrayOnClose = value;
                    OnPropertyChanged();
                    _settingsService.Save();
                }
            }
        }

        public int PollingIntervalMs
        {
            get => _settingsService.Current.PollingIntervalMs;
            set
            {
                if (_settingsService.Current.PollingIntervalMs != value)
                {
                    _settingsService.Current.PollingIntervalMs = value;
                    OnPropertyChanged();
                    _settingsService.Save();
                }
            }
        }

        public ICommand ShowDashboardCommand { get; }
        public ICommand ShowSettingsCommand { get; }
        public ICommand BrowseWavCommand { get; }
        public ICommand SaveSettingsCommand { get; }
        public ICommand OpenUrlCommand { get; }

        public void OpenTestMode(ControllerSlotViewModel controller)
        {
            SelectedController = controller;
            CurrentPage = AppPage.TestMode;
        }

        public void ShowDashboard()
        {
            _coordinator.AudioService.StopPlayback();
            SelectedController?.StopAllMotors();
            CurrentPage = AppPage.Dashboard;
        }

        public void ShowSettings()
        {
            _coordinator.AudioService.StopPlayback();
            SelectedController?.StopAllMotors();
            CurrentPage = AppPage.Settings;
        }

        private void BrowseWavFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "WAV Audio (*.wav)|*.wav",
                InitialDirectory = @"C:\Windows\Media"
            };
            if (dlg.ShowDialog() == true)
                CustomWavPath = dlg.FileName;
        }

        private static void OpenUrl(object? param)
        {
            if (param is not string url || string.IsNullOrWhiteSpace(url)) return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }
    }
}
