using System;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;

namespace YouTube
{
    // As on Android, the top bar leaves when the list goes down and returns when it goes up.
    internal sealed class HidingHeader
    {
        private const double TurnDistance = 24;
        private const int SlideMs = 180;

        private readonly ScrollViewer _scroller;
        private readonly FrameworkElement _header;
        private readonly TranslateTransform _position = new TranslateTransform();
        private double _turn;
        private double _last;
        private bool _hidden;

        private HidingHeader(ScrollViewer scroller, FrameworkElement header)
        {
            _scroller = scroller;
            _header = header;
            header.RenderTransform = _position;
            // The page begins below the status bar, and what leaves it at the top would still be
            // seen behind the clock: half of the bar with a cut logo.
            header.Loaded += Header_Loaded;
            scroller.ViewChanged += Scroller_ViewChanged;
        }

        // Only now has the bar a parent.
        private void Header_Loaded(object sender, RoutedEventArgs e)
        {
            _header.Loaded -= Header_Loaded;
            var page = VisualTreeHelper.GetParent(_header) as FrameworkElement;
            if (page == null) return;
            page.SizeChanged += (s, a) => ClipToSize(page);
            ClipToSize(page);
        }

        private static void ClipToSize(FrameworkElement page)
        {
            page.Clip = new RectangleGeometry { Rect = new Rect(0, 0, page.ActualWidth, page.ActualHeight) };
        }

        internal static void Attach(ScrollViewer scroller, FrameworkElement header)
        {
            // A wide window keeps the search box in its bar, and there is room for it.
            if (!ResponsiveLayout.IsPhoneDevice) return;
            var ignored = new HidingHeader(scroller, header);
        }

        private void Scroller_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            var offset = _scroller.VerticalOffset;
            // The point where the finger turned around.
            if (_hidden ? offset > _last : offset < _last) _turn = offset;
            _last = offset;
            if (offset <= _header.ActualHeight) SetHidden(false);
            else if (!_hidden && offset - _turn > TurnDistance) SetHidden(true);
            else if (_hidden && _turn - offset > TurnDistance) SetHidden(false);
        }

        private void SetHidden(bool hidden)
        {
            if (_hidden == hidden) return;
            _hidden = hidden;
            _turn = _last;
            var slide = new DoubleAnimation
            {
                To = hidden ? -_header.ActualHeight : 0,
                Duration = TimeSpan.FromMilliseconds(SlideMs),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(slide, _position);
            Storyboard.SetTargetProperty(slide, "Y");
            // Out of the page nothing of it may be left.
            var fade = new DoubleAnimation
            {
                To = hidden ? 0 : 1,
                Duration = TimeSpan.FromMilliseconds(hidden ? SlideMs : SlideMs / 3)
            };
            Storyboard.SetTarget(fade, _header);
            Storyboard.SetTargetProperty(fade, "Opacity");
            var story = new Storyboard();
            story.Children.Add(slide);
            story.Children.Add(fade);
            story.Begin();
            _header.IsHitTestVisible = !hidden;
        }
    }
}
