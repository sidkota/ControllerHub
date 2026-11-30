using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ControllerHub.ViewModels;
using Microsoft.Web.WebView2.Core;

namespace ControllerHub.Controls
{
    public partial class Controller3DViewport : UserControl
    {
        public static readonly DependencyProperty SlotProperty =
            DependencyProperty.Register(
                nameof(Slot),
                typeof(ControllerSlotViewModel),
                typeof(Controller3DViewport),
                new PropertyMetadata(null, OnSlotChanged));

        private readonly DispatcherTimer _pushTimer;
        private bool _initialized;

        public ControllerSlotViewModel? Slot
        {
            get => (ControllerSlotViewModel?)GetValue(SlotProperty);
            set => SetValue(SlotProperty, value);
        }

        public Controller3DViewport()
        {
            InitializeComponent();
            _pushTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _pushTimer.Tick += (_, _) => PushTelemetry();

            Loaded += OnLoaded;
            IsVisibleChanged += (_, _) => UpdateTimerState();
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_initialized) return;
            _initialized = true;

            try
            {
                string userData = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ControllerHub", "WebView2");
                var env = await CoreWebView2Environment.CreateAsync(null, userData);
                await WebView.EnsureCoreWebView2Async(env);

                string assetsDir = Path.Combine(AppContext.BaseDirectory, "Assets");
                WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "appassets.controllerhub.local",
                    assetsDir,
                    CoreWebView2HostResourceAccessKind.Allow);

                WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                WebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
                WebView.CoreWebView2.Navigate("https://appassets.controllerhub.local/Viewer3D/index.html");
                UpdateTimerState();
            }
            catch
            {
                WebView.Visibility = Visibility.Collapsed;
                FallbackBanner.Visibility = Visibility.Visible;
            }
        }

        private static void OnSlotChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is Controller3DViewport vp)
                vp.SyncSlotControls();
        }

        private void SyncSlotControls()
        {
            bool showMotion = Slot?.SupportsTouchpadAndMotion == true;
            MotionToggle.Visibility = showMotion ? Visibility.Visible : Visibility.Collapsed;
            RecenterBtn.Visibility = showMotion && (Slot?.Track3DMotion == true) ? Visibility.Visible : Visibility.Collapsed;
            if (Slot != null)
                MotionToggle.IsChecked = Slot.Track3DMotion;
            UpdateTimerState();
        }

        private void UpdateTimerState()
        {
            if (IsVisible && Slot != null && WebView.CoreWebView2 != null)
                _pushTimer.Start();
            else
                _pushTimer.Stop();
        }

        private void PushTelemetry()
        {
            if (Slot == null || WebView.CoreWebView2 == null) return;
            try
            {
                WebView.CoreWebView2.PostWebMessageAsJson(Slot.ToWebViewTelemetryJson());
            }
            catch { }
        }

        private void MotionToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (Slot == null) return;
            Slot.Track3DMotion = MotionToggle.IsChecked == true;
            RecenterBtn.Visibility = Slot.Track3DMotion ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ResetCamera_Click(object sender, RoutedEventArgs e)
        {
            try { WebView.CoreWebView2?.PostWebMessageAsJson("{\"command\":\"resetCamera\"}"); } catch { }
        }

        private void Recenter_Click(object sender, RoutedEventArgs e)
        {
            try { WebView.CoreWebView2?.PostWebMessageAsJson("{\"command\":\"recenterMotion\"}"); } catch { }
        }
    }
}
