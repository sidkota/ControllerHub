using System;
using System.ComponentModel;
using System.Windows;
using ControllerHub.Services;
using ControllerHub.ViewModels;

namespace ControllerHub
{
    public partial class MainWindow : Window
    {
        private readonly SettingsService _settings;
        private readonly Action _shutdownApp;
        private bool _forceClose;

        public MainWindow(MainViewModel viewModel, SettingsService settings, Action shutdownApp)
        {
            InitializeComponent();
            DataContext = viewModel;
            _settings = settings;
            _shutdownApp = shutdownApp;
        }

        public void ForceClose()
        {
            _forceClose = true;
            Close();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_forceClose)
            {
                base.OnClosing(e);
                return;
            }

            if (_settings.Current.MinimizeToTrayOnClose)
            {
                e.Cancel = true;
                Hide();
                return;
            }

            _forceClose = true;
            base.OnClosing(e);
            _shutdownApp();
        }
    }
}
