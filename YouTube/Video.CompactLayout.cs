using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Shapes;
using YouTube.Json;

namespace YouTube
{
    // The portrait arrangement of the Android app: one line of title, one line of numbers, one row
    // of plain icons next to the channel and the comments card. Landscape keeps the labelled pills.
    public sealed partial class Video
    {
        private const double CompactActionWidth = 41;

        private sealed class RelatedChip
        {
            public string Text;
            // Null for the list which came with the page.
            public string Token;
        }

        private bool _compactLayout;
        private bool _compactInitialized;
        private string _infoHandle = string.Empty;
        private string _infoViews = string.Empty;
        private string _infoDislikes = string.Empty;
        private DispatcherTimer _commentTimer;
        private int _commentSlide;
        private List<RelatedChip> _relatedChips = new List<RelatedChip>();
        private List<RelatedVideoCardItem> _pageRelatedVideos;
        private bool _chipListShown;

        private void InitializeCompactLayout()
        {
            if (_compactInitialized) return;
            _compactInitialized = true;
            InfoMoreText.Text = Localization.GetString("InfoMore");
            CommentInvitationText.Text = Localization.GetString("CommentPlaceholder");
            CommentsSheetTitle.Text = Localization.GetString("Comments");
            AddCommentSortChip("CommentsTop", false);
            AddCommentSortChip("CommentsNewest", true);
            PageChips.Select(CommentSortChips, 0);
            VideoInfoHost.SizeChanged += (s, e) => FitInfoLine();
            Loaded += (s, e) => StartCommentSlides();
            Unloaded += (s, e) => StopCommentSlides();
        }

        private void ApplyCompactLayout(bool compact)
        {
            InitializeCompactLayout();
            _compactLayout = compact;
            CustomVideoPlayer.SetCompactControls(compact);

            VideoInfoHost.Margin = compact ? new Thickness(12, 12, 12, 8) : new Thickness(16, 12, 16, 12);
            VideoTitleText.TextWrapping = compact ? TextWrapping.NoWrap : TextWrapping.Wrap;
            VideoTitleText.TextTrimming = compact ? TextTrimming.CharacterEllipsis : TextTrimming.None;
            CompactInfoLine.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;

            ChannelColumn.Width = compact ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            ActionsColumn.Width = compact ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            ChannelTextPanel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ChannelPicture.Width = ChannelPicture.Height = compact ? 32 : 40;
            ChannelAndActionsRow.Margin = compact ? new Thickness(12, 0, 0, 10) : new Thickness(16, 0, 16, 16);

            LandscapeActionsHost.Margin = new Thickness(compact ? 0 : 12, 0, 0, 0);
            LandscapeActionsHost.HorizontalAlignment = compact ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
            LandscapeActionsHost.Visibility = Visibility.Visible;

            var icon = compact ? 24.0 : 20.0;
            foreach (var image in new[] { LikeIcon, DislikeIcon, ShareActionIcon, SaveActionIcon })
                image.Width = image.Height = icon;
            foreach (var button in new[] { LikeButton, DislikeButton, ShareButton, SaveButton })
            {
                button.Width = compact ? CompactActionWidth : double.NaN;
                button.Height = compact ? 48 : double.NaN;
            }
            foreach (var container in new[] { LikeDislikeContainer, ShareActionContainer, SaveActionContainer })
                container.Margin = new Thickness(0, 0, compact ? 0 : 8, 0);
            LikeButton.Padding = compact ? new Thickness(0) : new Thickness(16, 8, 8, 8);
            DislikeButton.Padding = compact ? new Thickness(0) : new Thickness(8, 8, 16, 8);
            LikeCountText.Visibility = RatingSeparator.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            MoreActionsButton.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;

            PlaceLiveChatAction(compact);
            CommentsContainerButton.Margin = compact ? new Thickness(12, 0, 12, 16) : new Thickness(16, 0, 16, 16);
            CommentsLoadingPlaceholder.Margin = CommentsStatusPanel.Margin = CommentsContainerButton.Margin;
            SetDislikeCountText(DislikeCountText.Text);
            UpdateVideoAmbientMaterialBrushes();
            UpdateSubscriptionVisualState();
            RefreshVideoActionVisibility();
            UpdateInfoLine();
            UpdateRelatedChipsBar();
            if (compact) StartCommentSlides();
            else StopCommentSlides();
        }

        // Plain icons have no pill behind them.
        private void ClearCompactActionPills()
        {
            if (!_compactLayout) return;
            foreach (var container in new[] { LikeDislikeContainer, ShareActionContainer, SaveActionContainer })
            {
                container.Background = null;
                container.BorderThickness = new Thickness(0);
            }
        }

        // In portrait the chat of a broadcast is a card of its own, where other videos show the comments.
        private void PlaceLiveChatAction(bool compact)
        {
            var target = compact ? (Panel)PlayerInfoPanel : VideoActionsPanel;
            if (LiveChatActionContainer.Parent != target)
            {
                var parent = LiveChatActionContainer.Parent as Panel;
                if (parent != null) parent.Children.Remove(LiveChatActionContainer);
                if (compact) target.Children.Add(LiveChatActionContainer);
                else target.Children.Insert(2, LiveChatActionContainer);
            }
            Grid.SetRow(LiveChatActionContainer, compact ? 3 : 0);
            LiveChatActionContainer.Margin = compact ? new Thickness(12, 0, 12, 16) : new Thickness(0, 0, 8, 0);
            LiveChatActionContainer.CornerRadius = new CornerRadius(compact ? 12 : 18);
            LiveChatButton.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
            LiveChatButton.HorizontalContentAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            LiveChatButton.Height = compact ? 48 : double.NaN;
        }

        private void MoreActionsButton_Click(object sender, RoutedEventArgs e)
        {
            var sheet = new ActionSheet();
            var canSave = !_offlineMode;
            if (canSave)
                sheet.Add("Assets/save.png", Localization.GetString("Save"), () => SaveButton_Click(SaveButton, null));
            if (canSave && !IsLivePage)
                sheet.Add("Assets/download.png", DownloadActionText.Text, () => DownloadButton_Click(DownloadButton, null));
            sheet.Add("Assets/player/send.png", Localization.GetString("ShareAction"), () => ShareButton_Click(ShareButton, null));
            sheet.Show();
        }

        private void UpdateInfoLine()
        {
            if (InfoHandleRun == null) return;
            InfoHandleRun.Text = string.IsNullOrEmpty(_infoHandle) ? (currentChannelName ?? string.Empty) : _infoHandle;
            var counts = string.Empty;
            if (_infoViews.Length > 0) counts += "  " + _infoViews;
            if (!string.IsNullOrWhiteSpace(LikeCountText.Text))
                counts += "  " + Localization.Format("InfoLikesFormat", LikeCountText.Text);
            if (_infoDislikes.Length > 0) counts += "  " + Localization.Format("InfoDislikesFormat", _infoDislikes);
            InfoCountsRun.Text = counts;
            FitInfoLine();
        }

        // "mais" stays in sight whatever the length of the line before it.
        private void FitInfoLine()
        {
            if (!_compactLayout || VideoInfoHost.ActualWidth <= 0) return;
            InfoLineText.MaxWidth = Math.Max(80, VideoInfoHost.ActualWidth - InfoMoreText.ActualWidth - 12);
        }

        private void CommentReadMore_Click(object sender, RoutedEventArgs e)
        {
            var comment = ((FrameworkElement)sender).DataContext as CommentItem;
            if (comment != null) comment.ShowWholeText();
        }

        // A video never opens with the sheet of the one before it.
        private void HideSheets()
        {
            CommentsBottomSheetPanel.Visibility = Visibility.Collapsed;
            ShowCommentFeed(null);
            DescriptionBottomSheetPanel.Visibility = Visibility.Collapsed;
            if (OverlayGrid.Visibility == Visibility.Visible) CloseOverlaySheets();
            ActionSheet.CloseCurrent();
        }

        private void ApplyCompactMetadata(NextMetadata metadata)
        {
            _infoHandle = metadata.Handle ?? string.Empty;
            if (!string.IsNullOrEmpty(metadata.ShortViews)) _infoViews = metadata.ShortViews;
            if (!string.IsNullOrEmpty(metadata.FullViews)) FullViewsText.Text = metadata.FullViews;
            CommentCountText.Text = metadata.CommentCount ?? string.Empty;
            UpdateInfoLine();
            ShowRelatedChips(metadata.RelatedChips);
        }

        private void ResetCompactMetadata()
        {
            _infoHandle = _infoViews = _infoDislikes = string.Empty;
            if (CommentCountText != null) CommentCountText.Text = string.Empty;
            if (FullViewsText != null) FullViewsText.Text = string.Empty;
            _pageRelatedVideos = null;
            _chipListShown = false;
            ShowRelatedChips(null);
            StopCommentSlides();
            if (RepliesPage != null)
            {
                HideSheets();
                ResetInVideo();
                _qualityChoice = QualityChoice.None;
                ShowCommentsPage(false);
            }
            if (CommentSortChips != null) PageChips.Select(CommentSortChips, 0);
        }

        // What the watch page says about the video besides the player's own data.
        private static void ReadCompactMetadata(JsonObject root, NextMetadata target)
        {
            try
            {
                var results = GetObjectPath(root, "contents", "twoColumnWatchNextResults", "results", "results");
                foreach (var item in ObjectsOf(results, "contents"))
                {
                    var views = GetObjectPath(item, "videoPrimaryInfoRenderer", "viewCount", "videoViewCountRenderer");
                    if (views != null)
                    {
                        target.ShortViews = TextOf(views, "shortViewCount");
                        var full = TextOf(views, "viewCount");
                        if (string.IsNullOrEmpty(target.ShortViews)) target.ShortViews = full;
                        var end = full.IndexOf(' ');
                        target.FullViews = end > 0 ? full.Substring(0, end) : full;
                    }
                    var browse = GetObjectPath(item, "videoSecondaryInfoRenderer", "owner", "videoOwnerRenderer",
                        "navigationEndpoint", "browseEndpoint");
                    var link = browse == null ? null : GetJsonString(browse, "canonicalBaseUrl");
                    if (link != null && link.StartsWith("/@", StringComparison.Ordinal))
                        target.Handle = Uri.UnescapeDataString(link.Substring(1));
                }

                foreach (var panel in ObjectsOf(root, "engagementPanels"))
                {
                    var section = GetObjectPath(panel, "engagementPanelSectionListRenderer");
                    if (section == null || GetJsonString(section, "panelIdentifier") != "engagement-panel-comments-section")
                        continue;
                    var header = GetObjectPath(section, "header", "engagementPanelTitleHeaderRenderer");
                    if (header != null) target.CommentCount = TextOf(header, "contextualInfo");
                }

                var related = GetObjectPath(root, "contents", "twoColumnWatchNextResults",
                    "secondaryResults", "secondaryResults");
                foreach (var section in ObjectsOf(related, "results"))
                {
                    var cloud = GetObjectPath(section, "itemSectionRenderer", "header", "relatedChipCloudRenderer",
                        "content", "chipCloudRenderer");
                    if (cloud == null) continue;
                    foreach (var entry in ObjectsOf(cloud, "chips"))
                    {
                        var chip = GetObjectPath(entry, "chipCloudChipRenderer");
                        if (chip == null) continue;
                        var command = GetObjectPath(chip, "navigationEndpoint", "continuationCommand");
                        var text = TextOf(chip, "text");
                        if (text.Length > 0 && (command != null || target.RelatedChips.Count == 0))
                            target.RelatedChips.Add(new RelatedChip
                            {
                                Text = text,
                                Token = command == null ? null : GetJsonString(command, "token")
                            });
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Page details failed: " + ex.Message);
            }
        }

        private static IEnumerable<JsonObject> ObjectsOf(JsonObject parent, string key)
        {
            IJsonValue value;
            if (parent == null || !parent.TryGetValue(key, out value) || value.ValueType != JsonValueType.Array)
                yield break;
            foreach (var item in value.GetArray())
                if (item != null && item.ValueType == JsonValueType.Object) yield return item.GetObject();
        }

        private static string TextOf(JsonObject parent, string key)
        {
            IJsonValue value;
            return parent.TryGetValue(key, out value) && value != null
                ? (ExtractTextFromRunsOrSimpleText(value) ?? string.Empty).Trim() : string.Empty;
        }

        // ---- Comments card: the invitation and the first comments take turns, as on Android.

        private bool CanInviteComment
        {
            get { return !_offlineMode && SheetCommentComposer != null && SheetCommentComposer.CanCompose; }
        }

        private int CommentSlideCount
        {
            get { return (CanInviteComment ? 1 : 0) + Math.Min(2, _currentComments == null ? 0 : _currentComments.Count); }
        }

        private void StartCommentSlides()
        {
            if (!_compactLayout || CommentDots == null) return;
            _commentSlide = 0;
            ShowCommentSlide(false);
            if (CommentSlideCount < 2) { StopCommentSlides(); return; }
            if (_commentTimer == null)
            {
                _commentTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                _commentTimer.Tick += (s, e) => NextCommentSlide();
            }
            _commentTimer.Start();
        }

        private void StopCommentSlides()
        {
            if (_commentTimer != null) _commentTimer.Stop();
        }

        private void NextCommentSlide()
        {
            // Nobody sees the card: the page is covered, scrolled away or behind the mini player.
            if (!Window.Current.Visible || CommentsContainerButton.Visibility != Visibility.Visible
                || MainScrollViewer.VerticalOffset > VideoPlayerContainer.ActualHeight + 240
                || CommentsBottomSheetPanel.Visibility == Visibility.Visible
                || CommentSlideCount == 0) return;
            _commentSlide = (_commentSlide + 1) % CommentSlideCount;
            ShowCommentSlide(true);
        }

        private void ShowCommentSlide(bool animate)
        {
            var count = CommentSlideCount;
            var invite = CanInviteComment;
            var showsInvitation = invite && _commentSlide == 0;
            CommentInvitation.Visibility = showsInvitation ? Visibility.Visible : Visibility.Collapsed;
            CommentPreview.Visibility = showsInvitation || count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (showsInvitation) ShowOwnAvatar();
            else if (count > 0)
            {
                var comment = _currentComments[Math.Min(_currentComments.Count - 1, _commentSlide - (invite ? 1 : 0))];
                LastCommentText.Text = comment.PreviewText.Replace("\r", "").Replace("\n", " ");
                ChannelIconController.AssignAlways(LastCommentAuthorImage.Fill as ImageBrush, comment.AuthorThumbnail);
            }

            CommentDots.Children.Clear();
            for (var i = 0; count > 1 && i < count; i++)
                CommentDots.Children.Add(new Rectangle
                {
                    Width = i == _commentSlide ? 12 : 6,
                    Height = 6,
                    RadiusX = 3,
                    RadiusY = 3,
                    Margin = new Thickness(5, 0, 0, 0),
                    Fill = App.GetThemeBrush(i == _commentSlide ? "AppPrimaryTextBrush" : "AppMutedTextBrush"),
                    Opacity = i == _commentSlide ? 1 : 0.5
                });

            if (!animate || showsInvitation) return;
            Slide(CommentPreviewShift, "Y", 20, 0, 250);
        }

        private static void Slide(TranslateTransform target, string property, double from, double to, int milliseconds,
            Action completed = null)
        {
            var move = new DoubleAnimation
            {
                From = from,
                To = to,
                Duration = TimeSpan.FromMilliseconds(milliseconds),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(move, target);
            Storyboard.SetTargetProperty(move, property);
            var story = new Storyboard();
            story.Children.Add(move);
            if (completed != null) story.Completed += (s, e) => completed();
            story.Begin();
        }

        private void ShowOwnAvatar()
        {
            var brush = OwnAvatar.Fill as ImageBrush;
            if (brush == null || brush.ImageSource != null) return;
            var avatar = global::Config.GetCachedAccountAvatarUri(global::Config.UserToken);
            if (string.IsNullOrWhiteSpace(avatar)) return;
            brush.ImageSource = new BitmapImage
            {
                DecodePixelWidth = ChannelIconController.DecodeSize,
                UriSource = new Uri(avatar)
            };
        }

        // ---- Comments sheet

        private void AddCommentSortChip(string textKey, bool newestFirst)
        {
            var chip = PageChips.Create(Localization.GetString(textKey));
            var index = CommentSortChips.Children.Count;
            chip.Click += async (s, e) =>
            {
                PageChips.Select(CommentSortChips, index);
                await SortCommentsAsync(newestFirst);
            };
            CommentSortChips.Children.Add(chip);
        }

        private async Task SortCommentsAsync(bool newestFirst)
        {
            var videoId = currentVideoId;
            if (!newestFirst)
            {
                ShowCommentFeed(_currentComments);
                return;
            }
            ShowCommentFeed(null);
            CommentsLoadingRing.Visibility = Visibility.Visible;
            CommentsLoadingRing.IsActive = true;
            var newest = await Task.Run(() => global::Config.GetCommentsByVideoIdAsync(videoId, true));
            CommentsLoadingRing.IsActive = false;
            CommentsLoadingRing.Visibility = Visibility.Collapsed;
            if (!IsStillCurrentVideo(videoId) || !PageChips.IsSelected(CommentSortChips, 1)
                || CommentsBottomSheetPanel.Visibility != Visibility.Visible) return;
            ShowCommentFeed(new CommentFeed(videoId, newest));
        }

        // The list exists only while the sheet is open, and loads more by itself near its end.
        private void ShowCommentFeed(CommentFeed feed)
        {
            if (CommentsItemsControl == null) return;
            if (feed != null) feed.AllowRetry();
            CommentsItemsControl.ItemsSource = feed;
            CommentsMoreRing.DataContext = feed;
            if (feed != null && feed.Count > 0) CommentsItemsControl.ScrollIntoView(feed[0]);
        }

        // In landscape the comments are part of the page, which scrolls as a whole.
        private async void MainScrollViewer_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            UpdateRelatedChipsBar();
            if (LandscapeCommentsPanel == null || LandscapeCommentsPanel.Visibility != Visibility.Visible
                || !_currentComments.HasMoreItems || _currentComments.IsLoading) return;
            var end = LandscapeCommentsList.TransformToVisual(MainScrollViewer)
                .TransformPoint(new Windows.Foundation.Point(0, LandscapeCommentsList.ActualHeight)).Y;
            if (end < MainScrollViewer.ViewportHeight + 600) await _currentComments.LoadMoreAsync();
        }

        private void CommentsCloseButton_Click(object sender, RoutedEventArgs e)
        {
            AnimateCommentsBottomSheet(false);
        }

        private void RepliesBackButton_Click(object sender, RoutedEventArgs e)
        {
            CloseReplies();
        }

        private async void OpenRepliesButton_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var comment = button == null ? null : button.DataContext as CommentItem;
            if (comment == null) return;

            RepliesParent.Content = comment;
            RepliesList.ItemsSource = comment.Replies;
            RepliesPage.ChangeView(null, 0, null, true);
            ShowCommentsPage(true);
            Slide(RepliesPageShift, "X", CommentsBottomSheetPanel.ActualWidth, 0, 250);
            if (comment.Replies.Count == 0) await LoadMoreRepliesAsync();
        }

        private async void RepliesPage_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            await LoadMoreRepliesAsync();
        }

        private async Task LoadMoreRepliesAsync()
        {
            var comment = RepliesParent.Content as CommentItem;
            while (comment != null && ReferenceEquals(RepliesParent.Content, comment) && !comment.RepliesLoadingActive
                && !string.IsNullOrEmpty(comment.ReplyContinuationToken)
                && RepliesPage.VerticalOffset >= RepliesPage.ScrollableHeight - 400)
            {
                var before = comment.Replies.Count;
                RepliesLoadingRing.Visibility = Visibility.Visible;
                RepliesLoadingRing.IsActive = true;
                await LoadRepliesAsync(comment);
                if (!ReferenceEquals(RepliesParent.Content, comment)) return;
                RepliesLoadingRing.IsActive = false;
                RepliesLoadingRing.Visibility = Visibility.Collapsed;
                if (comment.Replies.Count == before) return;
                RepliesPage.UpdateLayout();
            }
        }

        private void CloseReplies()
        {
            if (RepliesPage.Visibility != Visibility.Visible) return;
            Slide(RepliesPageShift, "X", 0, CommentsBottomSheetPanel.ActualWidth, 200, () => ShowCommentsPage(false));
        }

        private void ShowCommentsPage(bool replies)
        {
            RepliesPage.Visibility = replies ? Visibility.Visible : Visibility.Collapsed;
            RepliesBackButton.Visibility = RepliesPage.Visibility;
            CommentsSheetTitle.Text = Localization.GetString(replies ? "RepliesTitle" : "Comments");
            if (replies) return;
            RepliesParent.Content = null;
            RepliesLoadingRing.IsActive = false;
            RepliesLoadingRing.Visibility = Visibility.Collapsed;
            RepliesList.ItemsSource = null;
        }

        // Every sheet covers exactly the part of the page below the video.
        private double GetSheetHeight()
        {
            var player = VideoPlayerContainer.ActualHeight;
            var page = MainScrollViewer.ActualHeight;
            return page - player > 200 ? page - player : Math.Max(300, page * 0.6);
        }

        // Back closes what lies over the page before it leaves the page.
        private bool CloseTopSheet()
        {
            if (CommentsBottomSheetPanel.Visibility == Visibility.Visible)
            {
                if (RepliesPage.Visibility == Visibility.Visible) CloseReplies();
                else AnimateCommentsBottomSheet(false);
                return true;
            }
            if (DescriptionBottomSheetPanel.Visibility == Visibility.Visible)
            {
                AnimateDescriptionBottomSheet(false);
                return true;
            }
            if (InVideoSheet.IsOpen)
            {
                InVideoSheet.Close();
                return true;
            }
            if (LiveChatWindow.IsOpen)
            {
                CloseLiveChat();
                return true;
            }
            if (OverlayGrid.Visibility == Visibility.Visible)
            {
                CloseOverlaySheets();
                return true;
            }
            return false;
        }

        // ---- Filters of the related videos

        private void ShowRelatedChips(List<RelatedChip> chips)
        {
            if (RelatedChips == null) return;
            _relatedChips = chips ?? new List<RelatedChip>();
            RelatedChips.Children.Clear();
            for (var i = 0; i < _relatedChips.Count; i++)
            {
                var index = i;
                var chip = PageChips.Create(_relatedChips[i].Text);
                chip.Click += async (s, e) => await ChooseRelatedChipAsync(index);
                RelatedChips.Children.Add(chip);
            }
            PageChips.Select(RelatedChips, 0);
            UpdateRelatedChipsBar();
        }

        private async Task ChooseRelatedChipAsync(int index)
        {
            if (index >= _relatedChips.Count || PageChips.IsSelected(RelatedChips, index)) return;
            PageChips.Select(RelatedChips, index);
            var chip = _relatedChips[index];
            var videoId = currentVideoId;
            MainScrollViewer.ChangeView(null, RelatedTop, null, true);
            if (chip.Token == null)
            {
                _chipListShown = false;
                ShowRelatedVideos(_pageRelatedVideos);
                return;
            }

            _chipListShown = true;
            ShowRelatedVideosFallback();
            List<RelatedVideoCardItem> videos = null;
            try
            {
                var payload = JsonObject.Parse(BuildNextPayload(videoId));
                payload.Remove("videoId");
                payload["continuation"] = JsonValue.CreateStringValue(chip.Token);
                var answer = await PostInnertubeJsonAsync("next", payload.Stringify());
                videos = await ExtractRelatedVideosFromNextRootAsync(answer.Root);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[RelatedVideos] Chip failed: " + ex.Message);
            }
            if (!IsStillCurrentVideo(videoId) || !PageChips.IsSelected(RelatedChips, index)) return;
            if (videos == null || videos.Count == 0)
            {
                PageChips.Select(RelatedChips, 0);
                _chipListShown = false;
                ShowRelatedVideos(_pageRelatedVideos);
                return;
            }
            LoadRelatedChannelPictures(videos);
            ShowRelatedVideos(videos);
        }

        // The list of related videos is the last row of the page.
        private double RelatedTop
        {
            get { return VideoPlayerContainer.ActualHeight + Math.Max(0, PlayerInfoPanel.ActualHeight - RelatedPanelVertical.ActualHeight); }
        }

        private void UpdateRelatedChipsBar()
        {
            if (RelatedChipsBar == null) return;
            var show = _compactLayout && _relatedChips.Count > 1 && !_offlineMode
                && MainScrollViewer.VerticalOffset > 0
                && MainScrollViewer.VerticalOffset >= RelatedTop - 8;
            var wanted = show ? Visibility.Visible : Visibility.Collapsed;
            if (RelatedChipsBar.Visibility != wanted) RelatedChipsBar.Visibility = wanted;
        }
    }
}
