using System;
using System.Collections.Generic;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    // Touch gestures over the picture: pinch to zoom (then drag to look around), swipe up for
    // fullscreen, swipe down to leave fullscreen or to go to the mini-player.
    public sealed partial class CustomVideoPlayer
    {
        private const double MaximumVideoZoom = 8.0;
        private const double SwipeActionDistance = 56.0;

        private readonly Dictionary<uint, Point> _touchPoints = new Dictionary<uint, Point>();
        private CompositeTransform _zoomTransform;
        private double _zoomScale = 1.0;
        private bool _pinching;
        private double _pinchStartDistance;
        private double _pinchStartScale;
        private Point _pinchContentAnchor;
        private bool _zoomPanTracking;
        private uint _zoomPanPointer;
        private Point _zoomPanStart;
        private Point _zoomPanStartOffset;
        private bool _swipeTracking;
        private uint _swipePointer;
        private Point _swipeStart;

        // A downward drag which the page follows: shift and speed (per ms) in window coordinates.
        internal event Func<bool> MinimizeDragStarting;
        internal event Action<double> MinimizeDragMoved;
        internal event Action<double, double> MinimizeDragEnded;
        private const double MinimizeDragStart = 10.0;
        private bool _minimizeDragging;
        private bool _swipeFromButton;
        private double _minimizeDragStartY;
        private double _minimizeDragY;
        private double _minimizeDragSpeed;
        private ulong _minimizeDragTime;

        private bool IsZoomed
        {
            get { return _zoomScale > 1.001; }
        }

        // Returns true when the gesture is fully owned here and the older handlers must not run.
        private bool BeginPlayerGesture(PointerRoutedEventArgs e)
        {
            if (_isMiniMode || _desktopMiniPlayerActive || PlayerGrid == null || _fullscreenRelatedPanelOpen)
                return false;

            var point = e.GetCurrentPoint(PlayerGrid).Position;
            var type = e.Pointer.PointerDeviceType;
            if (type == PointerDeviceType.Touch)
            {
                _touchPoints[e.Pointer.PointerId] = point;
                if (_touchPoints.Count == 2)
                {
                    BeginPinch(e);
                    return true;
                }
                if (_touchPoints.Count > 2) return true;
            }

            if (!IsGestureSurface(e.OriginalSource as DependencyObject)) return false;

            if (IsZoomed)
            {
                _zoomPanTracking = true;
                _zoomPanPointer = e.Pointer.PointerId;
                _zoomPanStart = point;
                _zoomPanStartOffset = new Point(_zoomTransform.TranslateX, _zoomTransform.TranslateY);
                return true;
            }

            // A mouse has buttons for all of this, and its drags over the video mean nothing.
            if (type != PointerDeviceType.Mouse)
            {
                _swipeTracking = true;
                _swipeFromButton = false;
                _swipePointer = e.Pointer.PointerId;
                _swipeStart = point;
            }
            return false;
        }

        // A button keeps its press to itself, but a downward drag may begin on it as well.
        private void PlayerGrid_ButtonPressed(object sender, PointerRoutedEventArgs e)
        {
            if (!e.Handled || _isFullscreen || _isMiniMode || !PhoneMiniPlayer.IsUsed || IsZoomed) return;
            var current = e.OriginalSource as DependencyObject;
            while (current != null && !ReferenceEquals(current, PlayerGrid))
            {
                if (current is Slider || ReferenceEquals(current, ProgressSliderHitArea)) return;
                if (current is ButtonBase)
                {
                    _swipeTracking = true;
                    _swipeFromButton = true;
                    _swipePointer = e.Pointer.PointerId;
                    _swipeStart = e.GetCurrentPoint(PlayerGrid).Position;
                    return;
                }
                current = VisualTreeHelper.GetParent(current);
            }
        }

        private bool ContinuePlayerGesture(PointerRoutedEventArgs e)
        {
            if (PlayerGrid == null) return false;
            var id = e.Pointer.PointerId;
            var point = e.GetCurrentPoint(PlayerGrid).Position;
            if (_touchPoints.ContainsKey(id)) _touchPoints[id] = point;

            if (_pinching)
            {
                UpdatePinch();
                e.Handled = true;
                return true;
            }

            if (_zoomPanTracking && id == _zoomPanPointer)
            {
                if (!e.Pointer.IsInContact) { _zoomPanTracking = false; return false; }
                ApplyZoom(_zoomScale,
                    _zoomPanStartOffset.X + point.X - _zoomPanStart.X,
                    _zoomPanStartOffset.Y + point.Y - _zoomPanStart.Y);
                return true;
            }

            if (_minimizeDragging && id == _swipePointer)
            {
                ContinueMinimizeDrag(e);
                return true;
            }

            if (!_swipeTracking || id != _swipePointer || _subtitleDragTracking) return false;

            var dy = point.Y - _swipeStart.Y;
            var dx = Math.Abs(point.X - _swipeStart.X);
            if (!_isFullscreen && dy >= MinimizeDragStart && dy > dx * 1.2 && BeginMinimizeDrag(e)) return true;
            if (_swipeFromButton) return false;
            if (Math.Abs(dy) < SwipeActionDistance || Math.Abs(dy) < dx * 1.5) return false;

            // In fullscreen an upward swipe belongs to the related videos panel.
            if (_isFullscreen && dy < 0) return false;

            CancelPlayerGestures();
            _minimizeSwipeTracking = false;
            _fullscreenRelatedGestureTracking = false;
            e.Handled = true;
            if (_isFullscreen || dy < 0) ToggleFullscreen();
            else RaiseMinimizeRequested();
            return true;
        }

        private void EndPlayerGesture(PointerRoutedEventArgs e)
        {
            if (e == null || e.Pointer == null) return;
            var id = e.Pointer.PointerId;
            _touchPoints.Remove(id);
            if (id == _swipePointer) _swipeTracking = false;
            if (_minimizeDragging && id == _swipePointer) EndMinimizeDrag(e);
            if (id == _zoomPanPointer) _zoomPanTracking = false;

            if (_pinching && _touchPoints.Count < 2)
            {
                _pinching = false;
                HidePlayerMessage();
                if (_zoomScale < 1.05) ResetVideoZoom();
            }
        }

        private bool BeginMinimizeDrag(PointerRoutedEventArgs e)
        {
            var starting = MinimizeDragStarting;
            if (starting == null || !starting()) return false;

            var pointer = e.Pointer.PointerId;
            CancelPlayerGestures();
            _swipePointer = pointer;
            _minimizeSwipeTracking = false;
            _minimizeDragging = true;
            // The player itself moves under the finger, so only the window can measure the way.
            var point = e.GetCurrentPoint(null);
            _minimizeDragStartY = _minimizeDragY = point.Position.Y;
            _minimizeDragTime = point.Timestamp;
            _minimizeDragSpeed = 0;
            if (_autoHideTimer != null) _autoHideTimer.Stop();
            ControlsOverlay.Visibility = Visibility.Collapsed;
            try { PlayerGrid.CapturePointer(e.Pointer); } catch { }
            e.Handled = true;
            return true;
        }

        private void ContinueMinimizeDrag(PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(null);
            var time = (point.Timestamp - _minimizeDragTime) / 1000.0;
            if (time > 0)
            {
                _minimizeDragSpeed = _minimizeDragSpeed * 0.4 + (point.Position.Y - _minimizeDragY) / time * 0.6;
                _minimizeDragY = point.Position.Y;
                _minimizeDragTime = point.Timestamp;
            }
            var moved = MinimizeDragMoved;
            if (moved != null) moved(point.Position.Y - _minimizeDragStartY);
            e.Handled = true;
        }

        private void EndMinimizeDrag(PointerRoutedEventArgs e)
        {
            _minimizeDragging = false;
            var point = e.GetCurrentPoint(null);
            // A finger which stopped before it was lifted throws nothing.
            if ((point.Timestamp - _minimizeDragTime) / 1000.0 > 80) _minimizeDragSpeed = 0;
            try { PlayerGrid.ReleasePointerCapture(e.Pointer); } catch { }
            ControlsOverlay.Visibility = Visibility.Visible;
            e.Handled = true;
            var ended = MinimizeDragEnded;
            if (ended != null) ended(_minimizeDragY - _minimizeDragStartY, _minimizeDragSpeed);
        }

        private void PlayerGrid_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            if (_minimizeDragging) return;
            if (_pinching || PlayerGrid == null || !_touchPoints.ContainsKey(e.Pointer.PointerId)) return;
            var point = e.GetCurrentPoint(PlayerGrid).Position;
            // The event also arrives when the finger moves between two children of the grid.
            if (e.Pointer.IsInContact && point.X >= 0 && point.Y >= 0
                && point.X < PlayerGrid.ActualWidth && point.Y < PlayerGrid.ActualHeight) return;
            EndPlayerGesture(e);
        }

        // Ctrl + wheel is also what Windows sends for a pinch on a touchpad.
        private void PlayerGrid_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
        {
            if (_isMiniMode || PlayerGrid == null || (e.KeyModifiers & VirtualKeyModifiers.Control) == 0) return;
            var point = e.GetCurrentPoint(PlayerGrid);
            var factor = Math.Pow(1.2, point.Properties.MouseWheelDelta / 120.0);
            ZoomAround(point.Position, _zoomScale * factor);
            ShowZoomLabel();
            e.Handled = true;
        }

        private void CancelPlayerGestures()
        {
            _touchPoints.Clear();
            _pinching = false;
            _zoomPanTracking = false;
            _swipeTracking = false;
        }

        private bool IsGestureSurface(DependencyObject source)
        {
            var current = source;
            while (current != null && !ReferenceEquals(current, PlayerGrid))
            {
                if (current is ButtonBase || current is Slider || current is ScrollViewer || current is TextBox
                    || ReferenceEquals(current, ProgressSliderHitArea)
                    || ReferenceEquals(current, BottomControlsPanel))
                    return false;
                current = VisualTreeHelper.GetParent(current);
            }
            return true;
        }

        private void BeginPinch(PointerRoutedEventArgs e)
        {
            _swipeTracking = false;
            _zoomPanTracking = false;
            _minimizeSwipeTracking = false;
            _subtitleDragTracking = false;
            if (!_fullscreenRelatedGestureActive) _fullscreenRelatedGestureTracking = false;

            var points = new List<Point>(_touchPoints.Values);
            _pinchStartDistance = Math.Max(1.0, Distance(points[0], points[1]));
            _pinchStartScale = _zoomScale;
            EnsureZoomTransform();
            var middle = Middle(points[0], points[1]);
            _pinchContentAnchor = new Point(
                (middle.X - _zoomTransform.TranslateX) / _zoomScale,
                (middle.Y - _zoomTransform.TranslateY) / _zoomScale);
            _pinching = true;
            try { PlayerGrid.CapturePointer(e.Pointer); } catch { }
            e.Handled = true;
        }

        private void UpdatePinch()
        {
            if (_touchPoints.Count < 2) return;
            var points = new List<Point>(_touchPoints.Values);
            var scale = ClampZoom(_pinchStartScale * Distance(points[0], points[1]) / _pinchStartDistance);
            var middle = Middle(points[0], points[1]);
            ApplyZoom(scale,
                middle.X - _pinchContentAnchor.X * scale,
                middle.Y - _pinchContentAnchor.Y * scale);
            ShowZoomLabel();
        }

        private void ZoomAround(Point point, double scale)
        {
            EnsureZoomTransform();
            scale = ClampZoom(scale);
            var contentX = (point.X - _zoomTransform.TranslateX) / _zoomScale;
            var contentY = (point.Y - _zoomTransform.TranslateY) / _zoomScale;
            ApplyZoom(scale, point.X - contentX * scale, point.Y - contentY * scale);
            if (_zoomScale < 1.05) ResetVideoZoom();
        }

        private void ShowZoomLabel()
        {
            ShowPlayerMessage(_zoomScale.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + "x", 1.0);
        }

        private void EnsureZoomTransform()
        {
            if (_zoomTransform != null) return;
            _zoomTransform = new CompositeTransform();
            MediaPlayer.RenderTransform = _zoomTransform;
        }

        // Scales the sharp picture only. The controls, the captions and the seek bar stay put.
        private void ApplyZoom(double scale, double x, double y)
        {
            EnsureZoomTransform();
            var width = PlayerGrid.ActualWidth;
            var height = PlayerGrid.ActualHeight;
            _zoomScale = scale;
            _zoomTransform.ScaleX = scale;
            _zoomTransform.ScaleY = scale;
            // Never drag the picture away from the edges of the player.
            _zoomTransform.TranslateX = Math.Min(0, Math.Max(width - width * scale, x));
            _zoomTransform.TranslateY = Math.Min(0, Math.Max(height - height * scale, y));

            var zoomed = IsZoomed;
            PlayerGrid.Clip = zoomed ? new RectangleGeometry { Rect = new Rect(0, 0, width, height) } : null;
            // The ambient bars are painted over the letterbox, where the zoomed picture now is.
            var bars = zoomed ? Visibility.Collapsed : Visibility.Visible;
            AmbientTopBarHost.Visibility = bars;
            AmbientBottomBarHost.Visibility = bars;
            AmbientLeftBarHost.Visibility = bars;
            AmbientRightBarHost.Visibility = bars;
            UpdateEndScreen(true);
        }

        private void ResetVideoZoom()
        {
            if (_zoomTransform == null || PlayerGrid == null) return;
            ApplyZoom(1.0, 0, 0);
        }

        private static double ClampZoom(double scale)
        {
            return Math.Max(1.0, Math.Min(MaximumVideoZoom, scale));
        }

        private static double Distance(Point a, Point b)
        {
            var dx = a.X - b.X;
            var dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static Point Middle(Point a, Point b)
        {
            return new Point((a.X + b.X) / 2.0, (a.Y + b.Y) / 2.0);
        }
    }
}
