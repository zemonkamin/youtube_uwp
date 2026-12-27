using System;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;

namespace YouTube
{
    // The way from the video page to the floating player on the phone: the player follows the
    // finger and shrinks, and the rest of the page fades within the first part of the way.
    public sealed partial class Video
    {
        private const double MinimizeFadePart = 0.22;
        private const double MinimizeCommitShift = 40;
        private const double MinimizeThrowSpeed = 0.45;

        private bool _leavingToMiniPlayer;
        private bool _minimizeDragActive;
        private CompositeTransform _playerDrag;
        private TranslateTransform _detailsDrag;
        private Rect _minimizeFrom;
        private Rect _minimizeTo;
        private Storyboard _minimizeReturn;
        private Brush _minimizePageBackground;

        private Rect GetPlayerPlace()
        {
            // Without the shift of a drag, which belongs to the same element.
            var place = VideoPlayerContainer.TransformToVisual(null).TransformPoint(new Point(0, 0));
            if (_playerDrag != null) { place.X -= _playerDrag.TranslateX; place.Y -= _playerDrag.TranslateY; }
            return new Rect(place.X, place.Y, VideoPlayerContainer.ActualWidth, VideoPlayerContainer.ActualHeight);
        }

        private Rect GetDraggedPlace(Rect page)
        {
            if (_playerDrag == null) return page;
            return new Rect(page.X + _playerDrag.TranslateX, page.Y + _playerDrag.TranslateY,
                page.Width * _playerDrag.ScaleX, page.Height * _playerDrag.ScaleY);
        }

        private bool CustomVideoPlayer_MinimizeDragStarting()
        {
            if (!PhoneMiniPlayer.IsUsed || _leavingToMiniPlayer || Frame == null || !Frame.CanGoBack
                || !IsCurrentViewPortrait() || !CustomVideoPlayer.CanMinimizeToMiniPlayer) return false;

            ResetMinimizeDrag();
            _playerDrag = new CompositeTransform();
            _detailsDrag = new TranslateTransform();
            VideoPlayerContainer.RenderTransform = _playerDrag;
            DetailsScrollViewer.RenderTransform = _detailsDrag;
            RelatedChipsBar.RenderTransform = _detailsDrag;
            _minimizeFrom = GetPlayerPlace();
            _minimizeTo = PhoneMiniPlayer.GetRestingPlace(_currentVideoPlayerAspectRatio, _minimizeFrom);
            _minimizePageBackground = VideoRoot.Background;
            VideoRoot.Background = App.GetThemeBrush("AppSurfaceBrush");
            _minimizeDragActive = true;
            return true;
        }

        private double GetMinimizePart(double shift)
        {
            return Math.Max(0, Math.Min(1, shift / Math.Max(1, _minimizeTo.Y - _minimizeFrom.Y)));
        }

        private void CustomVideoPlayer_MinimizeDragMoved(double shift)
        {
            if (!_minimizeDragActive) return;
            var part = GetMinimizePart(shift);
            var scale = 1 + (_minimizeTo.Width / _minimizeFrom.Width - 1) * part;
            _playerDrag.ScaleX = scale;
            _playerDrag.ScaleY = scale;
            _playerDrag.TranslateX = (_minimizeTo.X - _minimizeFrom.X) * part;
            _playerDrag.TranslateY = (_minimizeTo.Y - _minimizeFrom.Y) * part;
            _detailsDrag.Y = _playerDrag.TranslateY;
            SetDetailsOpacity(1 - part / MinimizeFadePart);
        }

        private void CustomVideoPlayer_MinimizeDragEnded(double shift, double speed)
        {
            if (!_minimizeDragActive) return;
            _minimizeDragActive = false;
            if (speed > MinimizeThrowSpeed || (shift > MinimizeCommitShift && speed > -MinimizeThrowSpeed))
            {
                MinimizeToMiniPlayer();
                return;
            }

            var board = new Storyboard();
            AddReturn(board, _playerDrag, "ScaleX", _playerDrag.ScaleX, 1);
            AddReturn(board, _playerDrag, "ScaleY", _playerDrag.ScaleY, 1);
            AddReturn(board, _playerDrag, "TranslateX", _playerDrag.TranslateX, 0);
            AddReturn(board, _playerDrag, "TranslateY", _playerDrag.TranslateY, 0);
            AddReturn(board, _detailsDrag, "Y", _detailsDrag.Y, 0);
            AddReturn(board, DetailsScrollViewer, "Opacity", DetailsScrollViewer.Opacity, 1);
            AddReturn(board, RelatedChipsBar, "Opacity", RelatedChipsBar.Opacity, 1);
            board.Completed += delegate { if (_minimizeReturn == board) ResetMinimizeDrag(); };
            _minimizeReturn = board;
            board.Begin();
        }

        private static void AddReturn(Storyboard board, DependencyObject target, string property, double from, double to)
        {
            var animation = new DoubleAnimation
            {
                From = from,
                To = to,
                Duration = TimeSpan.FromMilliseconds(200),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            board.Children.Add(animation);
        }

        private void SetDetailsOpacity(double value)
        {
            value = Math.Max(0, Math.Min(1, value));
            DetailsScrollViewer.Opacity = value;
            RelatedChipsBar.Opacity = value;
        }

        private void ResetMinimizeDrag()
        {
            var board = _minimizeReturn;
            _minimizeReturn = null;
            if (board != null) board.Stop();
            _minimizeDragActive = false;
            if (_minimizePageBackground != null) VideoRoot.Background = _minimizePageBackground;
            _minimizePageBackground = null;
            _playerDrag = null;
            _detailsDrag = null;
            VideoPlayerContainer.RenderTransform = null;
            DetailsScrollViewer.RenderTransform = null;
            RelatedChipsBar.RenderTransform = null;
            SetDetailsOpacity(1);
        }

        private async void MinimizeToPhoneMiniPlayer()
        {
            _leavingToMiniPlayer = true;
            try
            {
                TryMinimizeToMiniPlayer();
                SetDetailsOpacity(0);
                // The movement has to be with the compositor before the page behind is built.
                if (PhoneMiniPlayer.IsActive) await PhoneMiniPlayer.StartMoveToCornerAsync();
                if (Frame != null && Frame.CanGoBack && ReferenceEquals(Frame.Content, this)) Frame.GoBack();
                if (PhoneMiniPlayer.IsActive) PhoneMiniPlayer.RevealPage();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Minimize failed: " + ex.Message);
            }
            finally { _leavingToMiniPlayer = false; }
        }

        private void ShowDetailsAfterMiniPlayer()
        {
            SetDetailsOpacity(0);
            PhoneMiniPlayer.Fade(DetailsScrollViewer, 1, 180, null);
            PhoneMiniPlayer.Fade(RelatedChipsBar, 1, 180, null);
        }
    }
}
