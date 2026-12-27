using System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    // The fonts of the app for controls made in code.
    internal static class AppFonts
    {
        internal static readonly FontFamily Regular = (FontFamily)Application.Current.Resources["RobotoFont"];
        internal static readonly FontFamily Medium = (FontFamily)Application.Current.Resources["RobotoMediumFont"];
        internal static readonly FontFamily Bold = (FontFamily)Application.Current.Resources["RobotoBoldFont"];
    }

    // The short message above the tab bar that says what a menu did.
    internal static class Notice
    {
        private const double BottomGap = 64;
        private static Popup _popup;
        private static TextBlock _text;
        private static Border _box;
        private static DispatcherTimer _timer;

        internal static void Show(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            if (_popup == null) Create();
            _text.Text = message;
            var bounds = Window.Current.Bounds;
            _box.Width = Math.Min(480, bounds.Width - 16);
            _popup.IsOpen = true;
            _box.UpdateLayout();
            _popup.HorizontalOffset = (bounds.Width - _box.Width) / 2;
            _popup.VerticalOffset = bounds.Height - _box.ActualHeight - BottomGap;
            _timer.Stop();
            _timer.Start();
        }

        private static void Create()
        {
            _text = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromArgb(255, 15, 15, 15)),
                FontFamily = AppFonts.Regular,
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap
            };
            _box = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(255, 241, 241, 241)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 14, 16, 14),
                Child = _text
            };
            _popup = new Popup { Child = _box };
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _timer.Tick += (s, e) => { _timer.Stop(); _popup.IsOpen = false; };
        }
    }
}
