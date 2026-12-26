using System;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    // The Android gesture: pull a list down at its top and release it to load it again. A
    // ScrollViewer reports no offset above its top, but its content does move there, so the
    // position of the content is followed while the finger is down.
    internal sealed class PullToRefresh
    {
        // The content gives way by only about a tenth of the screen, however far the finger goes.
        private const double TravelPerOverscroll = 4;
        private const double Threshold = 100;
        private const double RestingOffset = 72;
        private const double HiddenOffset = 0;

        private readonly ScrollViewer _scroller;
        private readonly Grid _host;
        private readonly Func<bool> _canRefresh;
        private readonly Func<Task> _refresh;

        private Border _indicator;
        private FontIcon _arrow;
        private RotateTransform _arrowRotation;
        private AndroidLoadingRing _ring;
        private TranslateTransform _position;
        private bool _tracking;
        private bool _refreshing;
        private DateTime _lastPastThresholdUtc;

        private PullToRefresh(ScrollViewer scroller, Grid host, Func<bool> canRefresh, Func<Task> refresh)
        {
            _scroller = scroller;
            _host = host;
            _canRefresh = canRefresh;
            _refresh = refresh;
            scroller.DirectManipulationStarted += Scroller_ManipulationStarted;
            scroller.DirectManipulationCompleted += Scroller_ManipulationCompleted;
            scroller.Unloaded += delegate { StopTracking(); };
        }

        internal static void Attach(ScrollViewer scroller, Grid host, Func<bool> canRefresh, Func<Task> refresh)
        {
            var ignored = new PullToRefresh(scroller, host, canRefresh, refresh);
        }

        private void Scroller_ManipulationStarted(object sender, object e)
        {
            // Nothing runs per frame for a gesture which only scrolls the list.
            if (_tracking || _refreshing || _scroller.VerticalOffset > 1 || !_canRefresh()) return;
            _tracking = true;
            _lastPastThresholdUtc = DateTime.MinValue;
            CompositionTarget.Rendering += FollowContent;
        }

        private void FollowContent(object sender, object e)
        {
            var content = _scroller.Content as FrameworkElement;
            if (content == null || _scroller.VerticalOffset > 1)
            {
                StopTracking();
                return;
            }

            var overscroll = content.TransformToVisual(_scroller).TransformPoint(new Point(0, 0)).Y;
            var travel = Math.Max(0, overscroll * TravelPerOverscroll);
            if (travel < 1 && _indicator == null) return;

            EnsureIndicator();
            var progress = Math.Min(1, travel / Threshold);
            _indicator.Visibility = travel < 1 ? Visibility.Collapsed : Visibility.Visible;
            _indicator.Opacity = progress;
            _position.Y = HiddenOffset + (RestingOffset - HiddenOffset) * progress;
            _arrowRotation.Angle = progress * 270;
            if (travel >= Threshold) _lastPastThresholdUtc = DateTime.UtcNow;
        }

        // Raised once the content is back in its place, shortly after the finger was lifted.
        private async void Scroller_ManipulationCompleted(object sender, object e)
        {
            if (!_tracking) return;
            StopTracking();
            if (DateTime.UtcNow - _lastPastThresholdUtc > TimeSpan.FromMilliseconds(700)) return;

            _refreshing = true;
            ShowRefreshing(true);
            try
            {
                await _refresh();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[PullToRefresh] " + ex.Message);
            }
            finally
            {
                _refreshing = false;
                ShowRefreshing(false);
            }
        }

        private void StopTracking()
        {
            if (!_tracking) return;
            _tracking = false;
            CompositionTarget.Rendering -= FollowContent;
            if (_indicator != null) _indicator.Visibility = Visibility.Collapsed;
        }

        private void ShowRefreshing(bool show)
        {
            EnsureIndicator();
            _indicator.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _indicator.Opacity = 1;
            _position.Y = RestingOffset;
            _arrow.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            _ring.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _ring.IsActive = show;
        }

        private void EnsureIndicator()
        {
            if (_indicator != null) return;

            _arrowRotation = new RotateTransform();
            _arrow = new FontIcon
            {
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Glyph = "",
                FontSize = 18,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush"),
                RenderTransform = _arrowRotation,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            _ring = new AndroidLoadingRing { Width = 22, Height = 22, Visibility = Visibility.Collapsed };
            _position = new TranslateTransform();
            var icons = new Grid();
            icons.Children.Add(_arrow);
            icons.Children.Add(_ring);
            _indicator = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(20),
                Background = App.GetThemeBrush("AppSurfaceBrush"),
                BorderBrush = App.GetThemeBrush("AppDividerBrush"),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
                Child = icons,
                RenderTransform = _position
            };
            Grid.SetColumn(_indicator, Grid.GetColumn(_scroller));
            Grid.SetRowSpan(_indicator, Math.Max(1, _host.RowDefinitions.Count));
            // Above the list and below the bar at the top, from which it slides out.
            _host.Children.Insert(_host.Children.IndexOf(_scroller) + 1, _indicator);
        }
    }
}
