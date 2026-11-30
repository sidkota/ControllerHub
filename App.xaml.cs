using System.Windows;
using ControllerHub.Services;
using ControllerHub.ViewModels;

namespace ControllerHub
{
    public partial class App : Application
    {
        private SettingsService? _settingsService;
        private ControllerCoordinator? _coordinator;
        private TrayIconService? _trayService;
        private MainViewModel? _mainViewModel;
        private MainWindow? _mainWindow;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _settingsService = new SettingsService();
            _coordinator = new ControllerCoordinator(_settingsService);
            _trayService = new TrayIconService(_settingsService);
            _mainViewModel = new MainViewModel(_coordinator, _settingsService);

            _coordinator.SnapshotsUpdated += snapshots => _trayService.UpdateFromSnapshots(snapshots);

            _mainWindow = new MainWindow(_mainViewModel, _settingsService, ShutdownApp);

            _trayService.OpenDashboardRequested += () =>
            {
                _mainViewModel.ShowDashboard();
                ShowMainWindow();
            };

            _trayService.OpenSettingsRequested += () =>
            {
                _mainViewModel.ShowSettings();
                ShowMainWindow();
            };

            _trayService.ExitRequested += ShutdownApp;

            _coordinator.Start();
            ShowMainWindow();
        }

        private void ShowMainWindow()
        {
            if (_mainWindow == null) return;
            if (!_mainWindow.IsVisible)
                _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
                _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
        }

        public void ShutdownApp()
        {
            _coordinator?.Dispose();
            _trayService?.Dispose();
            _mainWindow?.ForceClose();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _coordinator?.Dispose();
            _trayService?.Dispose();
            base.OnExit(e);
        }
    }
}
