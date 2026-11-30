using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace ControllerHub.Controls
{
    public partial class ControllerArtControl : UserControl
    {
        public static readonly DependencyProperty ImagePathProperty =
            DependencyProperty.Register(
                nameof(ImagePath),
                typeof(string),
                typeof(ControllerArtControl),
                new PropertyMetadata(null, OnImagePathChanged));

        public string? ImagePath
        {
            get => (string?)GetValue(ImagePathProperty);
            set => SetValue(ImagePathProperty, value);
        }

        public ControllerArtControl()
        {
            InitializeComponent();
            UpdateImage();
        }

        private static void OnImagePathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is ControllerArtControl ctrl)
                ctrl.UpdateImage();
        }

        private void UpdateImage()
        {
            if (!string.IsNullOrWhiteSpace(ImagePath) && File.Exists(ImagePath))
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(ImagePath, UriKind.Absolute);
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    bmp.Freeze();

                    RenderImage.Source = bmp;
                    RenderImage.Visibility = Visibility.Visible;
                    FallbackVector.Visibility = Visibility.Collapsed;
                    return;
                }
                catch { }
            }

            RenderImage.Source = null;
            RenderImage.Visibility = Visibility.Collapsed;
            FallbackVector.Visibility = Visibility.Visible;
        }
    }
}
