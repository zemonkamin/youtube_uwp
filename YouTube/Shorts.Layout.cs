using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using YouTube.Innertube;

namespace YouTube
{
    // The parts of the Shorts page that follow the Android app: the channel line with its
    // Subscribe pill, the three dots menu, and the video that makes room for an open sheet.
    public sealed partial class Shorts
    {
        private const string SubscribeParams = "CgIIAxgA";
        private const string UnsubscribeParams = "EgIIAxgA";

        private readonly Dictionary<string, ShortDetails> _details = new Dictionary<string, ShortDetails>(StringComparer.Ordinal);
        private readonly HashSet<string> _subscribedChannels = new HashSet<string>(StringComparer.Ordinal);
        private bool _subscribedChannelsLoaded;
        private Task _subscribedChannelsLoadTask;
        private readonly HashSet<string> _detailsLoading = new HashSet<string>(StringComparer.Ordinal);
        private bool _subscriptionBusy;
        private bool _swipeAttached;

        private int _shortsQualityOverride;          // 0 = follow Settings, >0 = pinned height
        private double _shortsSpeed = 1.0;
        private string _shortsAudioTrackId;          // null = default/locale
        private Subtitles.SubtitleTrack _shortsSubtitleTrack;
        private List<Config.AudioTrackInfo> _currentShortAudioTracks = new List<Config.AudioTrackInfo>();

        private static string Text(string key) { return Localization.GetString(key); }

        private ShortDetails CurrentDetails
        {
            get
            {
                ShortDetails details;
                var item = CurrentShort;
                return item != null && _details.TryGetValue(item.VideoId, out details) ? details : null;
            }
        }

        // ---- Around the video

        private async void LoadShortDetails(ShortsVideoItem item)
        {
            ShowShortDetails(item);
            if (string.IsNullOrWhiteSpace(item.VideoId) || _details.ContainsKey(item.VideoId)
                || !_detailsLoading.Add(item.VideoId)) return;
            try
            {
                // Do not start another metadata/guide request for every transient swipe frame.
                await Task.Delay(200);
                if (!_playbackActive || !ReferenceEquals(CurrentShort, item)) return;
                var channels = LoadSubscribedChannelsAsync();
                var details = await Config.GetShortDetailsAsync(item.VideoId);
                await channels;
                if (!_playbackActive || !_shorts.Contains(item)) return;
                _details[item.VideoId] = details;
                if (string.IsNullOrWhiteSpace(item.ChannelThumbnailUrl)) item.ChannelThumbnailUrl = details.ChannelPicture;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Shorts] Details failed: " + ex.GetType().Name);
            }
            finally { _detailsLoading.Remove(item.VideoId); }
            if (_playbackActive && ReferenceEquals(CurrentShort, item)) ShowShortDetails(item);
        }

        private void ShowShortDetails(ShortsVideoItem item)
        {
            ShortDetails details;
            _details.TryGetValue(item.VideoId ?? string.Empty, out details);
            ChannelNameText.Text = FirstNonEmpty(details == null ? null : details.Handle, item.ChannelName, "YouTube");
            if (details != null)
            {
                if (!string.IsNullOrEmpty(details.Likes)) item.LikeCount = details.Likes;
                if (!string.IsNullOrEmpty(details.CommentCount)) item.CommentCount = details.CommentCount;
            }
            LikeCountText.Text = string.IsNullOrWhiteSpace(item.LikeCount) ? Text("Like") : item.LikeCount;
            CommentCountText.Text = string.IsNullOrWhiteSpace(item.CommentCount) ? Text("Comments") : item.CommentCount;
            ShowChannelPicture(item.ChannelThumbnailUrl);
            ShowSubscribePill();
        }

        private void ShowChannelPicture(string url)
        {
            Uri uri;
            var current = ChannelAvatarBrush.ImageSource as BitmapImage;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) ChannelAvatarBrush.ImageSource = null;
            else if (current == null || current.UriSource != uri)
                ChannelAvatarBrush.ImageSource = new BitmapImage { DecodePixelWidth = 72, UriSource = uri };
        }

        private Task LoadSubscribedChannelsAsync()
        {
            if (_subscribedChannelsLoaded || !WebAccountSession.IsSignedIn) return Task.FromResult(false);
            if (_subscribedChannelsLoadTask == null || _subscribedChannelsLoadTask.IsCompleted)
                _subscribedChannelsLoadTask = LoadSubscribedChannelsCoreAsync();
            return _subscribedChannelsLoadTask;
        }

        private async Task LoadSubscribedChannelsCoreAsync()
        {
            try
            {
                var channels = await Config.GetGuideChannelsAsync();
                if (!_playbackActive) return;
                foreach (var channel in channels)
                    if (!string.IsNullOrEmpty(channel.ChannelId)) _subscribedChannels.Add(channel.ChannelId);
                _subscribedChannelsLoaded = true;
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Shorts] Channel guide: " + ex.Message); }
        }

        // The pill is there only while it can be used: nothing is known about a channel the list
        // of subscriptions has not been compared with.
        private void ShowSubscribePill()
        {
            var details = CurrentDetails;
            var visible = details != null && !string.IsNullOrEmpty(details.ChannelId)
                && (_subscribedChannelsLoaded || string.IsNullOrWhiteSpace(Config.UserToken));
            SubscribePill.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!visible) return;
            var subscribed = _subscribedChannels.Contains(details.ChannelId);
            SubscribePillText.Text = Text(subscribed ? "Subscribed" : "Subscribe");
            SubscribePillText.Foreground = new SolidColorBrush(subscribed ? Windows.UI.Colors.White : Windows.UI.Colors.Black);
            SubscribePillShape.Fill = new SolidColorBrush(subscribed
                ? Windows.UI.Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF) : Windows.UI.Colors.White);
        }

        private async void SubscribePill_Click(object sender, RoutedEventArgs e)
        {
            var details = CurrentDetails;
            if (details == null || _subscriptionBusy || SignInPrompt.Stops()) return;
            if (_subscribedChannels.Contains(details.ChannelId))
            {
                new ActionSheet().Add("Assets/unsubscribe.png", Text("Unsubscribe"), () => SetSubscribed(details.ChannelId, false)).Show();
                return;
            }
            await Task.Yield();
            SetSubscribed(details.ChannelId, true);
        }

        private async void SetSubscribed(string channelId, bool subscribe)
        {
            if (_subscriptionBusy) return;
            _subscriptionBusy = true;
            var done = false;
            try { done = await PostSubscriptionAsync(channelId, subscribe); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Shorts] Subscription failed: " + ex.Message); }
            _subscriptionBusy = false;
            if (done)
            {
                if (subscribe) _subscribedChannels.Add(channelId);
                else _subscribedChannels.Remove(channelId);
                TabPageCache.SubscriptionsChanged = true;
            }
            else Notice.Show(Text("SubscriptionFailed"));
            ShowSubscribePill();
        }

        private async Task<bool> PostSubscriptionAsync(string channelId, bool subscribe)
        {
            var token = await GetTvAccessTokenAsync(true);
            if (string.IsNullOrWhiteSpace(token)) return false;
            using (var request = new HttpRequestMessage(HttpMethod.Post,
                BuildInnertubeUrl(subscribe ? "subscription/subscribe" : "subscription/unsubscribe")))
            {
                request.Content = new StringContent(
                    Video.BuildSubscriptionPayload(channelId, subscribe ? SubscribeParams : UnsubscribeParams, null),
                    Encoding.UTF8, "application/json");
                AddInnertubeAuthHeadersForClient(request, token, InnertubeTvClientHeaderName,
                    InnertubeTvClientVersion, InnertubeTvUserAgent);
                using (var response = await _httpClient.SendAsync(request)) return response.IsSuccessStatusCode;
            }
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentShort != null && !SignInPrompt.Stops()) CardMenu.ShowPlaylists(CurrentShort.VideoId);
        }

        private async void ShortTitleText_Tapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true;
            await ShowDescriptionBottomSheetAsync();
        }

        // ---- Three dots

        private void MoreTopButton_Click(object sender, RoutedEventArgs e)
        {
            var item = CurrentShort;
            if (item == null) return;
            var sheet = new ActionSheet();
            sheet.Add("Description", Text("Description"), async () => await ShowDescriptionBottomSheetAsync());
            sheet.Add("Captions", Text("Subtitles"), ShowSubtitlesMenu);
            if (_currentShortAudioTracks != null && _currentShortAudioTracks.Count > 1)
                sheet.Add("Assets/audio_track.png", Text("AudioTrack"), ShowAudioMenu, CurrentAudioTrackName());
            sheet.Add("Assets/player/settings.png", Text("Quality"), ShowQualityMenu,
                _shortsQualityOverride == 0 ? null : _shortsQualityOverride + "p");
            sheet.Add("Assets/player/speed.png", Text("PlaybackSpeed"), ShowSpeedMenu, FormatSpeed(_shortsSpeed));
            if (DislikeCell.Visibility != Visibility.Visible)
            {
                var disliked = item.RatingState == "dislike";
                sheet.Add(disliked ? "Assets/player/dislike_clicked.png" : "Assets/player/dislike.png",
                    Text(disliked ? "RemoveDislike" : "Dislike"), () => DislikeButton_Click(null, null));
            }
            if (item.Feedback != null)
            {
                AddFeedback(sheet, item, "F0 M12,2 A10,10 0 1 0 12,22 A10,10 0 1 0 12,2 Z M12,3.5 A8.5,8.5 0 0 1 17.5,18.5 L5.5,6.5 A8.5,8.5 0 0 1 12,3.5 Z M4.5,7.6 L16.4,19.5 A8.5,8.5 0 0 1 4.5,7.6 Z",
                    "NotInterested", item.Feedback.NotInterestedToken, "VideoRemoved");
                AddFeedback(sheet, item, "HideChannel", "DontRecommendChannel", item.Feedback.HideChannelToken, "ChannelWillNotBeRecommended");
            }
            sheet.Show();
        }

        private void AddFeedback(ActionSheet sheet, ShortsVideoItem item, string icon, string text, string token, string notice)
        {
            if (string.IsNullOrEmpty(token)) return;
            sheet.Add(icon, Text(text), async () =>
            {
                var sent = false;
                try { sent = await Config.SendFeedbackAsync(token); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Shorts] Feedback failed: " + ex.Message); }
                Notice.Show(Text(sent ? notice : "FeedbackFailed"));
                if (sent && ReferenceEquals(CurrentShort, item)) await ShowNextShortAsync();
            });
        }

        private async void ShowQualityMenu()
        {
            var item = CurrentShort;
            if (item == null) return;
            var heights = await Config.GetShortAvailableHeightsAsync(item.VideoId);
            if (!ReferenceEquals(CurrentShort, item)) return;
            var sheet = new ActionSheet().AddTitle(Text("Quality"));
            sheet.AddOption(Text("Auto"), null, _shortsQualityOverride == 0, () => SetQuality(0));
            for (var i = heights.Count - 1; i >= 0; i--)
            {
                var height = heights[i];
                sheet.AddOption(height + "p", null, _shortsQualityOverride == height, () => SetQuality(height));
            }
            sheet.Show();
        }

        private void SetQuality(int height)
        {
            _shortsQualityOverride = height;
            ReloadCurrentShort();
        }

        private static string FormatSpeed(double speed)
        {
            return speed.ToString("0.##", CultureInfo.CurrentCulture) + "x";
        }

        private void ShowSpeedMenu()
        {
            var sheet = new ActionSheet().AddTitle(Text("PlaybackSpeed"));
            foreach (var value in new[] { 0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0 })
            {
                var speed = value;
                sheet.AddOption(FormatSpeed(speed), null, Math.Abs(_shortsSpeed - speed) < 0.001, () =>
                {
                    _shortsSpeed = speed;
                    ShortsPlayer.SetPlaybackRate(speed);
                });
            }
            sheet.Show();
        }

        private string CurrentAudioTrackName()
        {
            var track = _currentShortAudioTracks.Find(IsCurrentAudioTrack);
            return track == null ? null : track.Name;
        }

        private bool IsCurrentAudioTrack(Config.AudioTrackInfo track)
        {
            return string.IsNullOrEmpty(_shortsAudioTrackId)
                ? track.IsDefault || Config.AudioTrackMatchesLocale(track.Id)
                : string.Equals(_shortsAudioTrackId, track.Id, StringComparison.Ordinal);
        }

        private void ShowAudioMenu()
        {
            var sheet = new ActionSheet().AddTitle(Text("AudioTrack"));
            foreach (var item in _currentShortAudioTracks)
            {
                var track = item;
                sheet.AddOption(track.Name, null, IsCurrentAudioTrack(track), () =>
                {
                    _shortsAudioTrackId = track.Id;
                    ReloadCurrentShort();
                });
            }
            sheet.Show();
        }

        private async void ShowSubtitlesMenu()
        {
            var item = CurrentShort;
            if (item == null) return;
            var tracks = await Config.GetShortSubtitleTracksAsync(item.VideoId);
            if (!ReferenceEquals(CurrentShort, item)) return;
            if (tracks == null || tracks.Tracks.Count == 0)
            {
                Notice.Show(Text("NoSubtitles"));
                return;
            }
            var sheet = new ActionSheet().AddTitle(Text("Subtitles"));
            sheet.AddOption(Text("Off"), null, _shortsSubtitleTrack == null, () => SetSubtitles(null));
            foreach (var entry in tracks.Tracks)
            {
                var track = entry;
                sheet.AddOption(track.DisplayName, null,
                    _shortsSubtitleTrack != null && _shortsSubtitleTrack.BaseUrl == track.BaseUrl, () => SetSubtitles(track));
            }
            sheet.Show();
        }

        private void SetSubtitles(Subtitles.SubtitleTrack track)
        {
            _shortsSubtitleTrack = track;
            if (CurrentShort != null) ApplyShortsSubtitleSelection(CurrentShort.VideoId, _showGeneration);
        }

        private async void ReloadCurrentShort()
        {
            if (_currentIndex >= 0) await ShowShortAsync(_currentIndex, 0);
        }

        // ---- The video above an open sheet

        private bool IsSmallWindow { get { return ShortsRoot.ActualWidth < 600 && ShortsRoot.ActualHeight > ShortsRoot.ActualWidth; } }

        // The sheet takes two thirds of the page; the video shrinks into what is left.
        private void PrepareTallSheet(BottomSheet sheet)
        {
            if (!IsSmallWindow)
            {
                sheet.Height = double.NaN;
                return;
            }
            var page = ShortsRoot.ActualHeight + tabbar.ActualHeight;
            sheet.Height = Math.Round(page * 0.68);
            ShortsOverlayGrid.Background = new SolidColorBrush(Windows.UI.Colors.Transparent);
            var scale = (page - sheet.Height) / ShortsRoot.ActualHeight;
            VideoScale.CenterX = ShortsRoot.ActualWidth / 2;
            AnimateVideo(scale, 0);
        }

        private void RestoreVideo()
        {
            if (VideoScale.ScaleX >= 1 && RightButtonsPanel.Opacity >= 1) return;
            AnimateVideo(1, 1);
        }

        private void AnimateVideo(double scale, double overlayOpacity)
        {
            var story = new Storyboard();
            Animate(story, VideoScale, "ScaleX", scale);
            Animate(story, VideoScale, "ScaleY", scale);
            Animate(story, RightButtonsPanel, "Opacity", overlayOpacity);
            Animate(story, MetadataOverlay, "Opacity", overlayOpacity);
            Animate(story, TopActionsPanel, "Opacity", overlayOpacity);
            story.Begin();
        }

        private static void Animate(Storyboard story, DependencyObject target, string property, double to)
        {
            var animation = new DoubleAnimation
            {
                To = to,
                Duration = TimeSpan.FromMilliseconds(250),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            story.Children.Add(animation);
        }

        private bool CloseSheets()
        {
            if (ShortsOverlayGrid.Visibility != Visibility.Visible) return false;
            if (ShareResultPopupPanel.Visibility == Visibility.Visible) HideShareResultPopup();
            if (CommentsBottomSheetPanel.Visibility == Visibility.Visible) AnimateCommentsBottomSheet(false);
            if (ShareBottomSheetPanel.Visibility == Visibility.Visible) AnimateShareBottomSheet(false);
            if (DescriptionBottomSheetPanel.Visibility == Visibility.Visible) AnimateDescriptionBottomSheet(false);
            return true;
        }

        private void SheetCloseButton_Click(object sender, RoutedEventArgs e) { CloseSheets(); }

        private void Shorts_BackRequested(object sender, BackRequestedEventArgs e)
        {
            if (e.Handled) return;
            if (CloseSheets()) e.Handled = true;
            else if (Frame != null && Frame.CanGoBack)
            {
                e.Handled = true;
                Frame.GoBack();
            }
        }

        private void CommentReadMore_Click(object sender, RoutedEventArgs e)
        {
            var comment = ((FrameworkElement)sender).DataContext as CommentItem;
            if (comment != null) comment.ShowWholeText();
        }

        // "14 de dez. de 2026" becomes two lines, as on the statistics of the official app.
        internal static void ShowDate(TextBlock day, TextBlock year, string date)
        {
            date = date ?? string.Empty;
            var split = date.Length > 4 ? date.LastIndexOf(' ') : -1;
            int number;
            if (split <= 0 || !int.TryParse(date.Substring(split + 1), out number))
            {
                day.Text = date;
                year.Text = Localization.GetString("Published");
                return;
            }
            year.Text = date.Substring(split + 1);
            date = date.Substring(0, split).TrimEnd(',');
            day.Text = date.EndsWith(" de", StringComparison.Ordinal) ? date.Substring(0, date.Length - 3) : date;
        }

        // A swipe may start on top of a button, as in the Android app.
        private void AttachSwipeToButtons()
        {
            if (_swipeAttached) return;
            _swipeAttached = true;
            AttachSwipeToButtons(MetadataOverlay);
            AttachSwipeToButtons(RightButtonsPanel);
        }

        private void AttachSwipeToButtons(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                var button = child as Button;
                if (button == null)
                {
                    AttachSwipeToButtons(child);
                    continue;
                }
                Point? start = null;
                button.AddHandler(PointerPressedEvent, new PointerEventHandler((s, e) =>
                    start = e.GetCurrentPoint(ShortsRoot).Position), true);
                button.AddHandler(PointerReleasedEvent, new PointerEventHandler((s, e) => start = null), true);
                button.AddHandler(PointerMovedEvent, new PointerEventHandler((s, e) =>
                {
                    if (start == null || _isAnimating) return;
                    var origin = start.Value;
                    var distance = Math.Abs(e.GetCurrentPoint(ShortsRoot).Position.Y - origin.Y);
                    if (distance < SwipeStartThreshold * 2) return;
                    start = null;
                    button.ReleasePointerCapture(e.Pointer);
                    _pointerStart = origin;
                    _isPointerDown = GestureLayer.CapturePointer(e.Pointer);
                }), true);
            }
        }
    }
}
