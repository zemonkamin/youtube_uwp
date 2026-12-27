using System;
using System.Collections.Generic;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Shapes;

namespace YouTube
{
    // Repeat, output volume, short messages, "most replayed", end screens and cards.
    public sealed partial class CustomVideoPlayer
    {
        private static readonly TimeSpan CardTeaserDuration = TimeSpan.FromSeconds(7);
        private const double HeatMapHeight = 30.0;

        // --- Repeat and sleep -----------------------------------------------------------------

        // Applies to the open video only, like the official app.
        public bool IsRepeating { get; set; }

        // The sleep timer paused playback: the page lets the screen turn off.
        public event EventHandler SleepPaused;
        // Playback is running again after that.
        public event EventHandler SleepResumed;
        private bool _pausedForSleep;

        internal void PauseForSleepTimer()
        {
            if (_isDisposed) return;
            if (_isPlaying) Pause();
            if (LoungeSession.IsConnected) { var ignored = LoungeSession.SetPlayingAsync(false); }
            NotifySleepPaused();
        }

        private void NotifySleepPaused()
        {
            _pausedForSleep = true;
            ShowPlayerMessage(Localization.GetString("SleepTimerPaused"), 6.0);
            var handler = SleepPaused;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void CheckSleepResumed()
        {
            if (!_pausedForSleep || !_isPlaying) return;
            _pausedForSleep = false;
            var handler = SleepResumed;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        // Called before the normal end-of-video handling; true means the video started again.
        private bool TryRepeatAtEnd()
        {
            if (!IsRepeating || SleepTimer.StopsAtEndOfVideo || _isLivePlayback
                || MediaPlayer == null || MediaPlayer.MediaPlayer == null) return false;
            System.Diagnostics.Debug.WriteLine("[Player] Repeating the video");
            _videoEndHandled = false;
            _lastSkippedTo = TimeSpan.MinValue;
            MediaPlayer.MediaPlayer.PlaybackSession.Position = TimeSpan.Zero;
            _isPlaying = true;
            if (_usingSeparateAudio) StartSynchronizedSeparatePlayback(TimeSpan.Zero);
            else MediaPlayer.MediaPlayer.Play();
            if (_updateTimer != null) _updateTimer.Start();
            return true;
        }

        // --- Volume ---------------------------------------------------------------------------

        private double _outputGain = 1.0;

        // Lowers videos that YouTube measured as louder than its reference. Never raises one.
        public void SetOutputGain(double gain)
        {
            _outputGain = double.IsNaN(gain) ? 1.0 : Math.Max(0.05, Math.Min(1.0, gain));
            ApplyOutputGain();
        }

        private void ApplyOutputGain()
        {
            try
            {
                if (MediaPlayer != null && MediaPlayer.MediaPlayer != null)
                    MediaPlayer.MediaPlayer.Volume = _outputGain;
                if (_separateAudioPlayer != null) _separateAudioPlayer.Volume = _outputGain;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Player] Volume change failed: " + ex.Message);
            }
        }

        // --- Message pill ---------------------------------------------------------------------

        private DispatcherTimer _messageTimer;

        public void ShowPlayerMessage(string text, double seconds)
        {
            if (PlayerMessage == null || _isMiniMode) return;
            PlayerMessageText.Text = text ?? string.Empty;
            PlayerMessage.Visibility = Visibility.Visible;
            if (_messageTimer == null)
            {
                _messageTimer = new DispatcherTimer();
                _messageTimer.Tick += (s, e) => HidePlayerMessage();
            }
            _messageTimer.Stop();
            _messageTimer.Interval = TimeSpan.FromSeconds(seconds);
            _messageTimer.Start();
        }

        private void HidePlayerMessage()
        {
            if (_messageTimer != null) _messageTimer.Stop();
            if (PlayerMessage != null) PlayerMessage.Visibility = Visibility.Collapsed;
        }

        // --- Per-video data -------------------------------------------------------------------

        private readonly List<HeatMarker> _heatMap = new List<HeatMarker>();
        private readonly List<PlayerLink> _endScreen = new List<PlayerLink>();
        private readonly List<PlayerLink> _cards = new List<PlayerLink>();

        internal event EventHandler<PlayerLink> PlayerLinkRequested;
        // The chapter name next to the time was tapped.
        public event EventHandler ChaptersRequested;

        internal void SetVideoExtras(VideoExtras extras)
        {
            _heatMap.Clear();
            _endScreen.Clear();
            _cards.Clear();
            if (extras != null)
            {
                _heatMap.AddRange(extras.HeatMap);
                _endScreen.AddRange(extras.EndScreen);
                _cards.AddRange(extras.Cards);
            }
            HideHeatMap();
            _endScreenElements.Clear();
            if (EndScreenLayer != null) EndScreenLayer.Children.Clear();
            foreach (var link in _endScreen) _endScreenElements.Add(null);
            _activeCard = null;
            _lastTeasedCard = null;
            if (CardTeaserButton != null) CardTeaserButton.Visibility = Visibility.Collapsed;
            UpdateTimedOverlays(CurrentPlaybackPosition);
        }

        private void RaisePlayerLink(PlayerLink link)
        {
            var handler = PlayerLinkRequested;
            if (handler != null && link != null) handler(this, link);
        }

        // Runs with the player's clock.
        private void UpdateTimedOverlays(TimeSpan position)
        {
            CheckSleepResumed();
            UpdateEndScreen(false, position);
            UpdateCardTeaser(position);
        }

        // --- Most replayed --------------------------------------------------------------------

        private void ProgressHitArea_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            // if (e.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) ShowHeatMap();
        }

        private void ProgressHitArea_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            if (!IsSeekInteractionActive()) HideHeatMap();
        }

        private void ShowHeatMap()
        {
            // Disabled by request: keep the seek preview, without the most-replayed graph.
            HideHeatMap();
            /*
            if (HeatMapOverlay == null || _heatMap.Count < 3 || _isLivePlayback || _timelineSegmentVisuals.Count == 0)
                return;
            if (HeatMapOverlay.Visibility == Visibility.Visible) return;
            HeatMapOverlay.Children.Clear();

            var figure = new PathFigure { IsClosed = true };
            var first = TimelineX(0);
            var previous = new Point(first, -_heatMap[0].Intensity * HeatMapHeight);
            figure.StartPoint = new Point(first, 0);
            figure.Segments.Add(new LineSegment { Point = previous });
            var last = first;
            foreach (var marker in _heatMap)
            {
                var point = new Point(TimelineX((marker.Start + TimeSpan.FromTicks(marker.Duration.Ticks / 2)).TotalSeconds),
                    -marker.Intensity * HeatMapHeight);
                var middle = (previous.X + point.X) / 2.0;
                figure.Segments.Add(new BezierSegment
                {
                    Point1 = new Point(middle, previous.Y),
                    Point2 = new Point(middle, point.Y),
                    Point3 = point
                });
                previous = point;
                last = TimelineX((marker.Start + marker.Duration).TotalSeconds);
            }
            figure.Segments.Add(new LineSegment { Point = new Point(last, previous.Y) });
            figure.Segments.Add(new LineSegment { Point = new Point(last, 0) });
            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            HeatMapOverlay.Children.Add(new Path
            {
                Data = geometry,
                Fill = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255))
            });
            HeatMapOverlay.Visibility = Visibility.Visible;
            */
        }

        private void HideHeatMap()
        {
            if (HeatMapOverlay != null) HeatMapOverlay.Visibility = Visibility.Collapsed;
        }

        private bool IsMostReplayed(double seconds)
        {
            foreach (var marker in _heatMap)
                if (marker.Intensity >= 0.999 && seconds >= marker.Start.TotalSeconds
                    && seconds <= (marker.Start + marker.Duration).TotalSeconds) return true;
            return false;
        }

        // The seek bar has a gap between chapters, so time does not map straight onto its width.
        private double TimelineX(double seconds)
        {
            var x = 0.0;
            foreach (var visual in _timelineSegmentVisuals)
            {
                if (visual.Container == null || visual.Container.ActualWidth <= 0) continue;
                var left = visual.Container.TransformToVisual(HeatMapOverlay).TransformPoint(new Point(0, 0)).X;
                var span = visual.EndSeconds - visual.StartSeconds;
                if (seconds <= visual.StartSeconds) return left;
                x = left + visual.Container.ActualWidth;
                if (seconds <= visual.EndSeconds && span > 0)
                    return left + (seconds - visual.StartSeconds) / span * visual.Container.ActualWidth;
            }
            return x;
        }

        // --- End screen -----------------------------------------------------------------------

        private readonly List<Button> _endScreenElements = new List<Button>();
        private Brush _controlsOverlayBackground;

        private void UpdateEndScreen(bool layoutChanged)
        {
            UpdateEndScreen(layoutChanged, CurrentPlaybackPosition);
        }

        private void UpdateEndScreen(bool layoutChanged, TimeSpan position)
        {
            if (EndScreenLayer == null || _endScreen.Count == 0)
            {
                SetEndScreenActive(false);
                return;
            }

            var active = false;
            var allowed = !_isMiniMode && !_isLivePlayback && !IsZoomed && !_desktopMiniPlayerActive;
            for (var i = 0; i < _endScreen.Count; i++)
            {
                var link = _endScreen[i];
                // The last element often ends a few milliseconds after the video: keep it up then.
                var visible = allowed && position >= link.Start && (position < link.End || _videoEndHandled);
                var element = _endScreenElements[i];
                if (visible && element == null)
                {
                    element = CreateEndScreenElement(link);
                    _endScreenElements[i] = element;
                    EndScreenLayer.Children.Add(element);
                    layoutChanged = true;
                }
                if (element != null) element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                active |= visible;
            }
            if (active && layoutChanged) PlaceEndScreenElements();
            SetEndScreenActive(active);
        }

        // The controls lie over the whole picture and would take every tap. A null background
        // lets taps between the buttons through to the elements, and the rest to the video.
        private void SetEndScreenActive(bool active)
        {
            if (EndScreenLayer == null || ControlsOverlay == null) return;
            var visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (EndScreenLayer.Visibility == visibility) return;
            EndScreenLayer.Visibility = visibility;
            if (active)
            {
                _controlsOverlayBackground = ControlsOverlay.Background;
                ControlsOverlay.Background = null;
            }
            else ControlsOverlay.Background = _controlsOverlayBackground;
        }

        private void PlaceEndScreenElements()
        {
            var picture = GetPictureRect();
            for (var i = 0; i < _endScreenElements.Count; i++)
            {
                var element = _endScreenElements[i];
                if (element == null) continue;
                var link = _endScreen[i];
                element.Width = Math.Max(1, link.Width * picture.Width);
                element.Height = Math.Max(1, element.Width / link.AspectRatio);
                Canvas.SetLeft(element, picture.X + link.Left * picture.Width);
                Canvas.SetTop(element, picture.Y + link.Top * picture.Height);
            }
        }

        private Rect GetPictureRect()
        {
            var width = PlayerGrid.ActualWidth;
            var height = PlayerGrid.ActualHeight;
            var aspect = 16.0 / 9.0;
            try
            {
                var session = MediaPlayer.MediaPlayer.PlaybackSession;
                if (session.NaturalVideoWidth > 0 && session.NaturalVideoHeight > 0)
                    aspect = (double)session.NaturalVideoWidth / session.NaturalVideoHeight;
            }
            catch { }
            var pictureWidth = Math.Min(width, height * aspect);
            var pictureHeight = pictureWidth / aspect;
            return new Rect((width - pictureWidth) / 2, (height - pictureHeight) / 2, pictureWidth, pictureHeight);
        }

        private Button CreateEndScreenElement(PlayerLink link)
        {
            var content = new Grid();
            var picture = CreatePicture(link.ImageUrl, 400);
            if (link.IsRound)
            {
                content.Children.Add(new Ellipse
                {
                    Fill = picture == null
                        ? (Brush)new SolidColorBrush(Color.FromArgb(255, 60, 60, 60))
                        : new ImageBrush { ImageSource = picture, Stretch = Stretch.UniformToFill }
                });
            }
            else
            {
                content.Background = new SolidColorBrush(Color.FromArgb(255, 40, 40, 40));
                if (picture != null) content.Children.Add(new Image { Source = picture, Stretch = Stretch.UniformToFill });
                var caption = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Top,
                    Padding = new Thickness(6, 3, 6, 4),
                    Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0))
                };
                caption.Children.Add(CreateCaption(link.Title, 12, Colors.White));
                if (!string.IsNullOrWhiteSpace(link.Detail))
                    caption.Children.Add(CreateCaption(link.Detail, 10, Color.FromArgb(255, 210, 210, 210)));
                content.Children.Add(caption);
            }

            var button = new Button
            {
                Style = (Style)Resources["EndScreenElementStyle"],
                Content = content,
                IsDoubleTapEnabled = false
            };
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(button, link.Title ?? string.Empty);
            button.Click += (s, e) => RaisePlayerLink(link);
            return button;
        }

        private static TextBlock CreateCaption(string text, double size, Color color)
        {
            return new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = size,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(color),
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap
            };
        }

        private static BitmapImage CreatePicture(string url, int decodeWidth)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return null;
            return new BitmapImage { DecodePixelWidth = decodeWidth, UriSource = uri };
        }

        // --- Cards ----------------------------------------------------------------------------

        private PlayerLink _activeCard;
        private PlayerLink _lastTeasedCard;

        // As on youtube.com: a line of text for a few seconds when the card starts, then only
        // the "i" while the controls are up.
        private void UpdateCardTeaser(TimeSpan position)
        {
            if (CardTeaserButton == null || _cards.Count == 0) return;
            PlayerLink current = null;
            if (!_isMiniMode && !_isLivePlayback && !_desktopMiniPlayerActive)
                foreach (var card in _cards)
                    if (position >= card.Start && position < card.End) current = card;

            _activeCard = current;
            if (current == null)
            {
                CardTeaserButton.Visibility = Visibility.Collapsed;
                return;
            }
            var teasing = position - current.Start < CardTeaserDuration;
            if (!ReferenceEquals(_lastTeasedCard, current))
            {
                _lastTeasedCard = current;
                CardTeaserText.Text = current.Title ?? string.Empty;
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(CardTeaserButton, CardTeaserText.Text);
            }
            CardTeaserText.Visibility = teasing ? Visibility.Visible : Visibility.Collapsed;
            CardTeaserButton.Visibility = teasing || _controlsVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        private void CardTeaserButton_Click(object sender, RoutedEventArgs e)
        {
            RaisePlayerLink(_activeCard);
        }
    }
}
