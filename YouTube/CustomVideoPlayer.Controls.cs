using System;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Markup;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace YouTube
{
    // The buttons over the video, arranged as in the Android app.
    public sealed partial class CustomVideoPlayer
    {
        private const string AutoplaySettingKey = "AutoplayNext";
        private const double ControlsFadeSeconds = 0.2;
        private const int UpNextSeconds = 5;
        private const double BottomRowHeight = 56;

        private const string CastPath = "M21,3 L3,3 C1.9,3 1,3.9 1,5 L1,8 L3,8 L3,5 L21,5 L21,19 L14,19 L14,21 L21,21 C22.1,21 23,20.1 23,19 L23,5 C23,3.9 22.1,3 21,3 Z M1,18 L1,21 L4,21 C4,19.34 2.66,18 1,18 Z M1,14 L1,16 C3.76,16 6,18.24 6,21 L8,21 C8,17.13 4.87,14 1,14 Z M1,10 L1,12 C5.97,12 10,16.03 10,21 L12,21 C12,14.92 7.07,10 1,10 Z";
        private const string LettersPath = " M11,11 L9.5,11 L9.5,10.5 L7.5,10.5 L7.5,13.5 L9.5,13.5 L9.5,13 L11,13 L11,14 C11,14.55 10.55,15 10,15 L7,15 C6.45,15 6,14.55 6,14 L6,10 C6,9.45 6.45,9 7,9 L10,9 C10.55,9 11,9.45 11,10 Z M18,11 L16.5,11 L16.5,10.5 L14.5,10.5 L14.5,13.5 L16.5,13.5 L16.5,13 L18,13 L18,14 C18,14.55 17.55,15 17,15 L14,15 C13.45,15 13,14.55 13,14 L13,10 C13,9.45 13.45,9 14,9 L17,9 C17.55,9 18,9.45 18,10 Z";
        private const string BoxPath = "M19,4 L5,4 C3.89,4 3,4.9 3,6 L3,18 C3,19.1 3.89,20 5,20 L19,20 C20.1,20 21,19.1 21,18 L21,6 C21,4.9 20.1,4 19,4 Z";
        internal const string CaptionsOnPath = "F0 " + BoxPath + LettersPath;
        internal const string CaptionsOffPath = "F0 " + BoxPath + " M4.6,5.6 L19.4,5.6 L19.4,18.4 L4.6,18.4 Z" + LettersPath;

        private bool _compactControls;
        private bool _captionsIconFilled;
        private DispatcherTimer _upNextTimer;
        private DispatcherTimer _unlockTimer;
        private int _upNextLeft;
        private Action _upNextPlay;

        internal event EventHandler CastRequested;
        // "like", "dislike", "comments", "save", "share", "more" from the full screen row.
        internal event EventHandler<string> QuickActionRequested;

        internal static bool IsAutoplayEnabled
        {
            get
            {
                object value;
                return !ApplicationData.Current.LocalSettings.Values.TryGetValue(AutoplaySettingKey, out value)
                    || !(value is bool) || (bool)value;
            }
            private set { ApplicationData.Current.LocalSettings.Values[AutoplaySettingKey] = value; }
        }

        internal static Geometry ParsePath(string data)
        {
            return (Geometry)XamlReader.Load(
                "<Geometry xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" + data + "</Geometry>");
        }

        private void InitializeControls()
        {
            CastIcon.Data = ParsePath(CastPath);
            CaptionsIcon.Data = ParsePath(CaptionsOffPath);
            MoreVideosText.Text = Localization.GetString("MoreVideos");
            UnlockText.Text = Localization.GetString("UnlockScreen");
            UpNextCancelText.Text = Localization.GetString("Cancel");
            UpNextPlayText.Text = Localization.GetString("PlayNow");
            SetSpokenName(AutoplayButton, "Autoplay");
            SetSpokenName(CastButton, "CastToTv");
            SetSpokenName(CaptionsButton, "Subtitles");
            SetSpokenName(SettingsButton, "Settings");
            SetSpokenName(PreviousButton, "PreviousVideo");
            SetSpokenName(NextButton, "NextVideo");
            SetSpokenName(MinimizeButton, "Minimize");
            SetSpokenName(FullscreenButton, "Fullscreen");
            ShowAutoplayState();
            UpdateCaptionsButton();
            ShowNavigation(false, false);
            UpdateControlsPlacement();
        }

        private static void SetSpokenName(DependencyObject button, string key)
        {
            AutomationProperties.SetName(button, Localization.GetString(key));
        }

        // On a portrait page the line of time belongs to the lower edge of the video and stays
        // there when the buttons fade. Elsewhere it is one of the controls.
        internal void SetCompactControls(bool compact)
        {
            _compactControls = compact;
            UpdateControlsPlacement();
        }

        private void UpdateControlsPlacement()
        {
            if (TimelinePanel == null || QuickActionsPanel == null) return;
            var edge = _compactControls && !_isFullscreen;
            var timelineBottom = edge ? -9 : _isFullscreen ? 66 : 4;
            TimelinePanel.Margin = new Thickness(edge ? 0 : 12, 0, edge ? 0 : 12, timelineBottom);
            BottomControlsPanel.Margin = edge ? new Thickness(0)
                : new Thickness(6, 0, 6, _isFullscreen ? 76 : 14);
            QuickActionsPanel.Visibility = _isFullscreen ? Visibility.Visible : Visibility.Collapsed;
            PreviousButton.Margin = new Thickness(0, 0, _isFullscreen ? 256 : 224, 0);
            NextButton.Margin = new Thickness(_isFullscreen ? 256 : 224, 0, 0, 0);
            PlayPauseButton.Width = PlayPauseButton.Height = ReplayButton.Width = ReplayButton.Height = _isFullscreen ? 80 : 64;
            PlayPauseIcon.Width = PlayPauseIcon.Height = ReplayIcon.Width = ReplayIcon.Height = _isFullscreen ? 56 : 44;
            PreviousButton.Width = PreviousButton.Height = NextButton.Width = NextButton.Height = _isFullscreen ? 56 : 48;
            ScrubPreviewPanel.Margin = new Thickness(0, 0, 0, _isFullscreen ? 100 : edge ? 22 : 34);
            TimelinePanel.Opacity = edge || _controlsVisible ? 1 : 0;
            ProgressSlider.Opacity = _controlsVisible ? 1 : 0;
            if (_isFullscreen) ShowMoreVideosPicture();
        }

        private void FadeControlsLayer(bool show)
        {
            var target = show ? 1.0 : 0.0;
            AnimateOpacity(ControlsLayer, ControlsLayer.Opacity, target, ControlsFadeSeconds);
            AnimateOpacity(ProgressSlider, ProgressSlider.Opacity, target, ControlsFadeSeconds);
            if (!_compactControls || _isFullscreen)
                AnimateOpacity(TimelinePanel, TimelinePanel.Opacity, target, ControlsFadeSeconds);
        }

        // ---- Time and chapter

        private void ShowTime(TimeSpan position, TimeSpan duration)
        {
            TimeDisplayText.Text = FormatTimeSpan(position);
            TotalTimeText.Text = " / " + FormatTimeSpan(duration);
            var chapter = GetChapterTitleAt(position);
            var title = string.IsNullOrWhiteSpace(chapter) ? string.Empty : chapter.Trim();
            if (ChapterTitleText.Text != title) ChapterTitleText.Text = title;
            var shown = title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (ChapterButton.Visibility != shown) ChapterButton.Visibility = shown;
        }

        private void ChapterButton_Click(object sender, RoutedEventArgs e)
        {
            ResetAutoHideTimer();
            ChaptersRequested?.Invoke(this, EventArgs.Empty);
        }

        // ---- Row at the top

        private void AutoplayButton_Click(object sender, RoutedEventArgs e)
        {
            IsAutoplayEnabled = !IsAutoplayEnabled;
            ShowAutoplayState();
            ResetAutoHideTimer();
            ShowPlayerMessage(Localization.GetString(IsAutoplayEnabled ? "AutoplayOn" : "AutoplayOff"), 2);
        }

        private void ShowAutoplayState()
        {
            var on = IsAutoplayEnabled;
            AutoplayKnob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            AutoplayKnobFill.Fill = new SolidColorBrush(on ? Colors.White : Color.FromArgb(255, 112, 112, 112));
            AutoplayOnMark.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            AutoplayOffMark.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        }

        private void CastButton_Click(object sender, RoutedEventArgs e)
        {
            ResetAutoHideTimer();
            CastRequested?.Invoke(this, EventArgs.Empty);
        }

        private void CaptionsButton_Click(object sender, RoutedEventArgs e)
        {
            ResetAutoHideTimer();
            if (_activeSubtitleTrack != null)
            {
                SelectSubtitleTrack(null);
                ShowPlayerMessage(Localization.GetString("CaptionsOff"), 2);
                return;
            }
            var tracks = _subtitleTracks == null ? null : _subtitleTracks.Tracks;
            if (tracks == null || tracks.Count == 0) return;
            var language = Windows.System.UserProfile.GlobalizationPreferences.Languages;
            var wanted = language.Count > 0 ? language[0].Split('-')[0] : string.Empty;
            var track = tracks.Find(t => (t.LanguageCode ?? string.Empty).Split('-')[0] == wanted) ?? tracks[0];
            SelectSubtitleTrack(track);
            ShowPlayerMessage(Localization.Format("CaptionsOnFormat", track.DisplayName), 2);
        }

        private void UpdateCaptionsButton()
        {
            if (CaptionsButton == null) return;
            var available = _subtitleTracks != null && _subtitleTracks.HasAny;
            CaptionsButton.IsHitTestVisible = available;
            CaptionsButton.Opacity = available ? 1 : 0.4;
            var filled = _activeSubtitleTrack != null;
            if (filled == _captionsIconFilled) return;
            _captionsIconFilled = filled;
            CaptionsIcon.Data = ParsePath(filled ? CaptionsOnPath : CaptionsOffPath);
        }

        // ---- Previous and next

        private void ShowNavigation(bool previous, bool next)
        {
            if (PreviousButton == null || NextButton == null) return;
            PreviousButton.IsHitTestVisible = previous;
            PreviousButton.Opacity = previous ? 1 : 0.4;
            NextButton.IsHitTestVisible = next;
            NextButton.Opacity = next ? 1 : 0.4;
        }

        private void PreviousButton_Click(object sender, RoutedEventArgs e)
        {
            PreviousRequested?.Invoke(this, null);
        }

        private void NextButton_Click(object sender, RoutedEventArgs e)
        {
            NextRequested?.Invoke(this, null);
        }

        // ---- Full screen row

        private void QuickAction_Click(object sender, RoutedEventArgs e)
        {
            ResetAutoHideTimer();
            QuickActionRequested?.Invoke(this, (string)((FrameworkElement)sender).Tag);
        }

        private void MoreVideosButton_Click(object sender, RoutedEventArgs e)
        {
            AnimateFullscreenRelatedPanel(true);
        }

        private void ShowMoreVideosPicture()
        {
            MoreVideosButton.Visibility = _fullscreenRelatedVideos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Uri uri;
            MoreVideosPicture.ImageSource = _fullscreenRelatedVideos.Count > 0
                && Uri.TryCreate(_fullscreenRelatedVideos[0].ThumbnailUrl, UriKind.Absolute, out uri)
                    ? new BitmapImage { DecodePixelWidth = 160, UriSource = uri } : null;
        }

        internal void ShowRating(bool liked, bool disliked)
        {
            App.SetThemeImageSource(QuickLikeIcon, "Assets/Dark/player/" + (liked ? "like_clicked.png" : "like.png"));
            App.SetThemeImageSource(QuickDislikeIcon,
                "Assets/Dark/player/" + (disliked ? "dislike_clicked.png" : "dislike.png"));
        }

        internal void SetQuickActions(bool rating, bool comments, bool save)
        {
            QuickLikeButton.Visibility = QuickDislikeButton.Visibility = rating ? Visibility.Visible : Visibility.Collapsed;
            QuickCommentsButton.Visibility = comments ? Visibility.Visible : Visibility.Collapsed;
            QuickSaveButton.Visibility = save ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---- Screen lock

        internal void LockScreen()
        {
            FadeOutControls();
            LockLayer.Visibility = Visibility.Visible;
            ShowUnlockButton();
        }

        private void ShowUnlockButton()
        {
            UnlockButton.Visibility = Visibility.Visible;
            if (_unlockTimer == null)
            {
                _unlockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                _unlockTimer.Tick += (s, e) =>
                {
                    _unlockTimer.Stop();
                    UnlockButton.Visibility = Visibility.Collapsed;
                };
            }
            _unlockTimer.Stop();
            _unlockTimer.Start();
        }

        private void LockLayer_Tapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true;
            ShowUnlockButton();
        }

        // ---- A video that cannot be played

        internal void ShowUnavailable(string reason)
        {
            var title = Localization.GetString("VideoUnavailable");
            UnavailableTitle.Text = title;
            UnavailableReason.Text = reason == title ? string.Empty : reason ?? string.Empty;
            UnavailableLayer.Visibility = Visibility.Visible;
            FadeInControls();
        }

        internal void HideUnavailable()
        {
            UnavailableLayer.Visibility = Visibility.Collapsed;
        }

        private void UnlockButton_Click(object sender, RoutedEventArgs e) { UnlockScreen(); }

        // Back works as the pill does, so nobody is caught in a locked full screen.
        internal bool UnlockScreen()
        {
            if (LockLayer.Visibility != Visibility.Visible) return false;
            _unlockTimer.Stop();
            LockLayer.Visibility = Visibility.Collapsed;
            FadeInControls();
            return true;
        }

        // ---- What plays next

        internal void ShowUpNext(string title, string author, Action play)
        {
            HideUpNext();
            if (_isMiniMode || _desktopMiniPlayerActive)
            {
                play();
                return;
            }
            _upNextPlay = play;
            _upNextLeft = UpNextSeconds;
            UpNextTitleText.Text = title ?? string.Empty;
            UpNextAuthorText.Text = author ?? string.Empty;
            UpNextCountText.Text = Localization.Format("UpNextInFormat", _upNextLeft);
            UpNextLayer.Visibility = Visibility.Visible;
            if (_upNextTimer == null)
            {
                _upNextTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _upNextTimer.Tick += (s, e) =>
                {
                    _upNextLeft--;
                    if (_upNextLeft <= 0) PlayUpNext();
                    else UpNextCountText.Text = Localization.Format("UpNextInFormat", _upNextLeft);
                };
            }
            _upNextTimer.Start();
        }

        private void PlayUpNext()
        {
            var play = _upNextPlay;
            HideUpNext();
            if (play != null) play();
        }

        internal void HideUpNext()
        {
            _upNextPlay = null;
            if (_upNextTimer != null) _upNextTimer.Stop();
            if (UpNextLayer != null) UpNextLayer.Visibility = Visibility.Collapsed;
        }

        private void UpNextCancelButton_Click(object sender, RoutedEventArgs e) { HideUpNext(); }

        private void UpNextPlayButton_Click(object sender, RoutedEventArgs e) { PlayUpNext(); }
    }
}
