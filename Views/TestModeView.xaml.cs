using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ControllerHub.Models;
using ControllerHub.ViewModels;

namespace ControllerHub.Views
{
    public partial class TestModeView : UserControl
    {
        public TestModeView()
        {
            InitializeComponent();
        }

        private void LightbarPreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string rgbText }) return;
            if (DataContext is not MainViewModel { SelectedController: { } slot }) return;

            var parts = rgbText.Split(',');
            if (parts.Length == 3 &&
                byte.TryParse(parts[0], out byte r) &&
                byte.TryParse(parts[1], out byte g) &&
                byte.TryParse(parts[2], out byte b))
            {
                slot.LightbarR = r;
                slot.LightbarG = g;
                slot.LightbarB = b;
            }
        }

        private void SpeakerTone_MouseDown(object sender, MouseButtonEventArgs e)
            => (DataContext as MainViewModel)?.SelectedController?.StartHardwareTone(AudioRoutingTarget.Speaker);

        private void SpeakerTone_MouseUp(object sender, MouseButtonEventArgs e)
            => (DataContext as MainViewModel)?.SelectedController?.StopHardwareTone(AudioRoutingTarget.Speaker);

        private void SpeakerTone_MouseLeave(object sender, MouseEventArgs e)
            => (DataContext as MainViewModel)?.SelectedController?.StopHardwareTone(AudioRoutingTarget.Speaker);

        private void HeadphoneTone_MouseDown(object sender, MouseButtonEventArgs e)
            => (DataContext as MainViewModel)?.SelectedController?.StartHardwareTone(AudioRoutingTarget.Headphone);

        private void HeadphoneTone_MouseUp(object sender, MouseButtonEventArgs e)
            => (DataContext as MainViewModel)?.SelectedController?.StopHardwareTone(AudioRoutingTarget.Headphone);

        private void HeadphoneTone_MouseLeave(object sender, MouseEventArgs e)
            => (DataContext as MainViewModel)?.SelectedController?.StopHardwareTone(AudioRoutingTarget.Headphone);
    }
}
