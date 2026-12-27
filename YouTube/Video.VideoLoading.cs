using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.ApplicationModel.Core;
using YouTube.Json;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using YouTube.Innertube;

using Windows.UI.Xaml.Shapes;

namespace YouTube
{
    public sealed partial class Video
    {
        private async Task LoadVideoDetailsAsync(string videoId)
        {
            Task<InnertubeRequestCoordinator.JsonResponse> playerTask = null;
            Task warmupAndroidPlayerTask = null;
            Task sideDataTask = null;
            var commentsGeneration = -1;

            try
            {
                System.Diagnostics.Debug.WriteLine("[Video] Fast loading video details for: " + videoId);

                SetSkeletonVisibility(true);
                ResetSecondaryContentForFastLoad();
                commentsGeneration = _commentsLoadGeneration;
                CustomVideoPlayer.HideUnavailable();
                _currentChannelThumbnailUrl = string.Empty;
                if (ChannelImage != null) ChannelImage.ImageSource = null;

                // Start all independent network requests immediately. The old flow waited for
                // player -> next -> rating/subscription -> comments -> related -> playback.
                // This keeps the player path short and lets the rest fill in progressively.
                // Ordered to keep the critical path — and only it — running first: the player
                // response, then the stream URLs. Firing next/comments in parallel here added two
                // more simultaneous requests to the very moment YouTube is deciding whether this
                // looks like a bot, which made the CAPTCHA wall show up more often. Those
                // secondary requests start once YouTube has answered this one.
                playerTask = PostInnertubeJsonAsync("player", BuildPlayerPayload(videoId));

                var playerResponse = await playerTask;
                if (!IsStillCurrentVideo(videoId))
                {
                    return;
                }

                _lastPlayerJson = playerResponse.Text;
                var playerRoot = playerResponse.Root;
                RememberParsedPlayerRoot(playerResponse.Text, playerRoot);
                if (!IsStillCurrentVideo(videoId))
                {
                    return;
                }

                // PlaybackResolver has already seeded IOS visitorData and selected delivery.
                // Keep that same response for metadata, quality choices and playback.
                CaptureVisitorData(playerRoot);
                ApplyPlayerMetadata(playerRoot);

                var live = PlaybackResolver.IsLive(playerRoot);
                if (live)
                {
                    // A broadcast's proof, prefill or native decoder can take time or fail.
                    // Its page metadata and chat must load independently of that work.
                    if (_liveVideoId != videoId) { _liveVideoId = videoId; _liveWatchedFrom = DateTime.UtcNow; }
                }

                // The title and the channel are known: show the page now and fill the rest while
                // the player prepares its source. Preparing it can take seconds on a phone, and
                // the lower half used to start loading only after that.
                // Again here: a page which is just coming back to the screen ignores the first call.
                ScrollVideoPageToTop();
                SetSkeletonVisibility(false);
                // Observe actual playback before binding: source recovery can finish after
                // the first bind attempt has returned or failed.
                var historyTask = ReportWatchHistoryAsync(videoId);
                var playerReady = new TaskCompletionSource<bool>();
                sideDataTask = LoadSideDataAsync(videoId, playerReady.Task);

                try
                {
                    await BindPlayerSourceAsync(playerRoot, true);
                }
                finally
                {
                    playerReady.TrySetResult(true);
                }

                if (!IsStillCurrentVideo(videoId))
                {
                    return;
                }

                // The Android response is only a quality-menu warmup. On a phone it consumed a
                // full extra request immediately after playback became ready; fetch it lazily if
                // the user actually opens quality settings.
                warmupAndroidPlayerTask = ResponsiveLayout.IsPhoneDevice || IsLivePage
                    ? null
                    : WarmUpAndroidPlayerAsync(videoId);

                await ObserveBackgroundTaskAsync(sideDataTask, "side video data");
                await ObserveBackgroundTaskAsync(warmupAndroidPlayerTask, "Android player warmup");

                System.Diagnostics.Debug.WriteLine("[Video] Fast load completed");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Error loading video: " + ex.Message);
                System.Diagnostics.Debug.WriteLine("[Video] Stack: " + ex.StackTrace);

                SetSkeletonVisibility(false);
                if (IsStillCurrentVideo(videoId) && CustomVideoPlayer != null)
                    CustomVideoPlayer.ShowUnavailable(ReadUnavailableReason(_lastPlayerJson));
                await ObserveBackgroundTaskAsync(sideDataTask, "side video data after main load failure");
                await ObserveBackgroundTaskAsync(warmupAndroidPlayerTask, "Android player warmup after main load failure");
                if (IsStillCurrentVideo(videoId) && commentsGeneration == _commentsLoadGeneration && sideDataTask == null)
                    FailCommentsLoading();
            }
        }

        private string ReadUnavailableReason(string json)
        {
            var root = string.IsNullOrWhiteSpace(json) ? null : ParsePlayerJsonObject(json);
            if (root == null || !root.ContainsKey("playabilityStatus")) return string.Empty;
            return GetJsonString(root.GetNamedObject("playabilityStatus"), "reason");
        }

        // The public page and, with a QR sign-in, the personal TV answer are two requests. Each
        // part of the screen waits only for the one it needs.
        private async Task LoadSideDataAsync(string videoId, Task playerReady)
        {
            var commentsGeneration = _commentsLoadGeneration;
            WatchNextRequest next;
            try
            {
                next = await StartWatchNextAsync(videoId, currentPlaylistId);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Watch page failed: " + ex.Message);
                if (IsStillCurrentVideo(videoId) && commentsGeneration == _commentsLoadGeneration) FailCommentsLoading();
                return;
            }
            if (!IsStillCurrentVideo(videoId) || commentsGeneration != _commentsLoadGeneration)
            {
                return;
            }

            var pageTask = ApplyWatchPageAsync(videoId, next.Page);
            var personalTask = ApplyPersonalWatchDataAsync(videoId, next);
            var commentsTask = ApplyCommentsWhenReadyAsync(
                videoId, LoadWatchCommentsAsync(videoId, next, playerReady));
            await ObserveBackgroundTaskAsync(pageTask, "watch page");
            await ObserveBackgroundTaskAsync(personalTask, "personal watch data");

            // Chapters, "most replayed" and end screens need two more requests. They go last so
            // that they do not compete with the part of the page the user is looking at.
            if (IsStillCurrentVideo(videoId))
            {
                LoadVideoExtras(videoId);
            }
            await ObserveBackgroundTaskAsync(commentsTask, "comments");
        }

        private async Task ApplyWatchPageAsync(
            string videoId, Task<InnertubeRequestCoordinator.JsonResponse> pageTask)
        {
            var root = (await pageTask).Root;
            // The texts sit deep inside a tree of several thousand nodes: read them off the UI thread.
            var metadata = await Task.Run(() => ReadNextMetadata(root));
            if (IsStillCurrentVideo(videoId))
            {
                ApplyNextMetadata(metadata);
            }
        }

        private async Task ApplyPersonalWatchDataAsync(string videoId, WatchNextRequest next)
        {
            Task<List<RelatedVideoCardItem>> relatedVideosTask = null;
            var stateTasks = new List<Task>();

            try
            {
                var personal = await next.Personal;
                var isPersonal = personal != null && personal.Root != null;
                var root = isPersonal ? personal.Root : (await next.Page).Root;
                if (!IsStillCurrentVideo(videoId))
                {
                    return;
                }

                ConfigureLiveChatFromNext(root);
                relatedVideosTask = ExtractRelatedVideosFromNextRootAsync(root);

                // Watch queue for the current playlist / mix (jam), if we were opened with one.
                // Mixes are personalized, so the signed-in answer is preferred: the anonymous one
                // has a generic mix built from the seed video only.
                if (isPersonal && next.PersonalIsTv)
                    ExtractPlaylistQueueFromNext(null, root);
                else
                    ExtractPlaylistQueueFromNext(root, null);
                ApplyPlaylistQueueUi();

                // These may do authenticated calls. Start both immediately; Config.RefreshAccessTokenAsync
                // already serializes token refreshes so duplicate OAuth calls are avoided.
                stateTasks.Add(LoadUserVideoRatingAsync(videoId, root, isPersonal));
                stateTasks.Add(LoadChannelSubscriptionStateAsync(videoId, root, isPersonal));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] /next side data failed: " + ex.Message);
                if (relatedVideosTask == null)
                    relatedVideosTask = LoadRelatedVideosSafeAsync(videoId);
            }

            await ObserveBackgroundTaskAsync(
                ApplyRelatedVideosWhenReadyAsync(videoId, relatedVideosTask), "related bind");
            await ObserveBackgroundTaskAsync(Task.WhenAll(stateTasks), "rating/subscription state");
        }

        private async Task<List<CommentItem>> LoadWatchCommentsAsync(
            string videoId, WatchNextRequest next, Task playerReady)
        {
            // A browser account keeps the page's own token: writing a comment depends on it. For
            // everyone else the first page of comments can be requested by video id, without
            // waiting for the whole watch page.
            if (!WebAccountSession.IsSignedIn && !IsLivePage)
            {
                await Task.WhenAny(playerReady, next.Page);
                if (!IsStillCurrentVideo(videoId))
                {
                    return new List<CommentItem>();
                }

                var direct = await Task.Run(() => Config.GetCommentsByVideoIdAsync(videoId));
                if (direct.Count > 0)
                {
                    return direct;
                }
            }

            JsonObject root;
            try
            {
                root = (await next.Page).Root;
            }
            catch (Exception)
            {
                return await LoadCommentsSafeAsync(videoId);
            }
            return await Task.Run(() => LoadCommentsFromNextSafeAsync(videoId, root, false));
        }

        private async Task ApplyCommentsWhenReadyAsync(string videoId, Task<List<CommentItem>> commentsTask)
        {
            var generation = _commentsLoadGeneration;
            try
            {
                var comments = await commentsTask;
                if (IsStillCurrentVideo(videoId) && generation == _commentsLoadGeneration) ApplyComments(comments);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Comments failed: " + ex.Message);
                if (IsStillCurrentVideo(videoId) && generation == _commentsLoadGeneration) FailCommentsLoading();
            }
        }

        private async Task ApplyRelatedVideosWhenReadyAsync(string videoId, Task<List<RelatedVideoCardItem>> relatedVideosTask)
        {
            List<RelatedVideoCardItem> relatedVideos = null;

            try
            {
                relatedVideos = relatedVideosTask != null ? await relatedVideosTask : new List<RelatedVideoCardItem>();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[RelatedVideos] Fast related parse failed: " + ex.Message);
            }

            // If the shared /next response did not contain parseable related cards, do one
            // fallback /next request before giving up. This keeps the fast path fast, but
            // prevents the placeholder cards from hanging forever when YouTube changes a renderer.
            if (IsStillCurrentVideo(videoId) && (relatedVideos == null || relatedVideos.Count == 0))
            {
                relatedVideos = await LoadRelatedVideosSafeAsync(videoId);
            }

            if (IsStillCurrentVideo(videoId))
            {
                ApplyRelatedVideos(relatedVideos);
            }
        }

        private static Task<JsonObject> ParseJsonObjectAsync(string json)
        {
            return Task.Run<JsonObject>(delegate
            {
                return YouTube.Json.JsonValue.Parse(json).GetObject();
            });
        }

        private async Task<List<CommentItem>> LoadCommentsSafeAsync(string videoId)
        {
            try
            {
                var comments = await Config.GetCommentsAsync(videoId).ConfigureAwait(false);
                return comments ?? new List<CommentItem>();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Comments loading failed: " + ex.Message);
                return new List<CommentItem>();
            }
        }

        private async Task<List<CommentItem>> LoadCommentsFromNextSafeAsync(
            string videoId,
            JsonObject nextRoot,
            bool authenticatedMwebContext)
        {
            try
            {
                var comments = await Config.GetCommentsFromNextAsync(
                        videoId, nextRoot, authenticatedMwebContext)
                    .ConfigureAwait(false);
                return comments ?? new List<CommentItem>();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Shared comments loading failed: " + ex.Message);
                return new List<CommentItem>();
            }
        }

        private async Task<List<RelatedVideoCardItem>> LoadRelatedVideosSafeAsync(string videoId)
        {
            try
            {
                var relatedVideos = await LoadRelatedVideosAsync(videoId).ConfigureAwait(false);
                return relatedVideos ?? new List<RelatedVideoCardItem>();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Related videos fallback failed: " + ex.Message);
                return new List<RelatedVideoCardItem>();
            }
        }

        private Task<List<RelatedVideoCardItem>> ExtractRelatedVideosFromNextRootAsync(JsonObject nextRoot)
        {
            return Task.Run<List<RelatedVideoCardItem>>(delegate
            {
                var relatedVideos = new List<RelatedVideoCardItem>();
                ExtractRelatedVideosFromJson(nextRoot, relatedVideos);
                return relatedVideos;
            });
        }

        private async Task WarmUpAndroidPlayerAsync(string videoId)
        {
            try
            {
                await PostAndroidPlayerAsync(videoId).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Android player warmup failed: " + ex.Message);
            }
        }

        private async Task ObserveBackgroundTaskAsync(Task task, string name)
        {
            if (task == null)
            {
                return;
            }

            try
            {
                await task;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Background task failed (" + name + "): " + ex.Message);
            }
        }

        private bool IsStillCurrentVideo(string videoId)
        {
            return string.Equals(videoId, currentVideoId, StringComparison.Ordinal);
        }

        private void SetSkeletonVisibility(bool visible)
        {
            if (SkeletonLoader != null)
            {
                SkeletonLoader.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            }
            if (!visible) UpdateLandscapeDetailsVisibility(IsCurrentViewPortrait());
        }

        private void ResetSecondaryContentForFastLoad()
        {
            _commentsLoadGeneration++;
            _commentsLoading = true;
            _commentsLoadFailed = false;
            ClearDislikeCount();
            ResetCompactMetadata();
            ResetLivePage();
            if (CustomVideoPlayer != null)
                CustomVideoPlayer.SetRelatedVideos(null);

            if (CommentsContainerButton != null)
            {
                CommentsContainerButton.Visibility = Visibility.Collapsed;
            }
            if (CommentsList != null)
            {
                CommentsList.ItemsSource = null;
            }
            _currentComments = new CommentFeed(null, null);
            if (LandscapeCommentsList != null)
                LandscapeCommentsList.ItemsSource = null;
            if (LandscapeCommentsPanel != null)
                LandscapeCommentsPanel.Visibility = Visibility.Collapsed;

            // During fast loading, keep the related-video area visually filled with
            // placeholder cards. The real related cards replace these in ShowRelatedVideos().
            _currentRelatedVideos = new FastObservableCollection<RelatedVideoCardItem>();
            _relatedFallbackVisible = true;
            ApplyRelatedContentForOrientation(IsCurrentViewPortrait());
            if (RelatedVideosLoadingRing != null)
            {
                RelatedVideosLoadingRing.IsActive = false;
                RelatedVideosLoadingRing.Visibility = Visibility.Collapsed;
            }
            if (RelatedVideosLoadingRingVertical != null)
            {
                RelatedVideosLoadingRingVertical.IsActive = false;
                RelatedVideosLoadingRingVertical.Visibility = Visibility.Collapsed;
            }
            UpdateLandscapeDetailsVisibility(IsCurrentViewPortrait());
        }

        private void UpdateSystemMediaMetadataForCurrentVideo()
        {
            try
            {
                if (CustomVideoPlayer == null)
                {
                    return;
                }

                var title = VideoTitleText != null ? VideoTitleText.Text : string.Empty;
                var author = !string.IsNullOrWhiteSpace(currentChannelName)
                    ? currentChannelName
                    : (VideoAuthorText != null ? VideoAuthorText.Text : string.Empty);

                CustomVideoPlayer.SetSystemMediaMetadata(currentVideoId, title, author);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Failed to update system media metadata: " + ex.Message);
            }
        }

        private void ApplyPlayerMetadata(JsonObject playerRoot)
        {
            // Extract video details from player response
            if (playerRoot.ContainsKey("videoDetails"))
            {
                var videoDetails = playerRoot.GetNamedObject("videoDetails");

                // Title
                if (VideoTitleText != null && videoDetails.ContainsKey("title"))
                {
                    VideoTitleText.Text = ReadPlayerMetadataText(videoDetails, "title");
                    System.Diagnostics.Debug.WriteLine("[Video] Title: " + VideoTitleText.Text);
                }

                // Author/Channel
                if (videoDetails.ContainsKey("author"))
                {
                    currentChannelName = ReadPlayerMetadataText(videoDetails, "author");
                    if (VideoAuthorText != null)
                    {
                        VideoAuthorText.Text = currentChannelName;
                    }
                    System.Diagnostics.Debug.WriteLine("[Video] Author: " + currentChannelName);
                }

                if (videoDetails.ContainsKey("thumbnail"))
                {
                    _currentVideoThumbnailUrl = ExtractLastThumbnailUrl(
                        videoDetails.GetNamedObject("thumbnail", null));
                }
                if (string.IsNullOrWhiteSpace(_currentVideoThumbnailUrl))
                    _currentVideoThumbnailUrl = "https://i.ytimg.com/vi/" + currentVideoId + "/hqdefault.jpg";

                // View count
                if (videoDetails.ContainsKey("viewCount"))
                {
                    var viewCount = ReadPlayerMetadataText(videoDetails, "viewCount");
                    if (VideoViewsText != null)
                    {
                        VideoViewsText.Text = FormatCount(viewCount);
                        ulong exactViews;
                        FullViewsText.Text = ulong.TryParse(viewCount, out exactViews) ? CompactNumber.FormatFull(exactViews) : viewCount;
                    }
                    System.Diagnostics.Debug.WriteLine("[Video] Views: " + FormatCount(viewCount));
                }

                // Hand the title/author to the player for its fullscreen top-left overlay.
                if (CustomVideoPlayer != null)
                {
                    CustomVideoPlayer.SetVideoInfo(
                        VideoTitleText != null ? VideoTitleText.Text : string.Empty,
                        currentChannelName);
                }

                YouTube.Discord.DiscordPresenceService.SetVideo(
                    currentVideoId,
                    VideoTitleText != null ? VideoTitleText.Text : string.Empty,
                    currentChannelName,
                    _currentVideoThumbnailUrl);

                // Duration
                if (CustomVideoPlayer != null)
                {
                    if (PlaybackResolver.IsLive(playerRoot)) CustomVideoPlayer.ParsedDuration = TimeSpan.Zero;
                    else if (videoDetails.ContainsKey("lengthSeconds"))
                    {
                        long lengthSeconds;
                        if (long.TryParse(ReadPlayerMetadataText(videoDetails, "lengthSeconds"), out lengthSeconds) && lengthSeconds > 0)
                        {
                            CustomVideoPlayer.ParsedDuration = TimeSpan.FromSeconds(lengthSeconds);
                            System.Diagnostics.Debug.WriteLine("[Video] Duration seconds: " + lengthSeconds);
                        }
                        else
                        {
                            CustomVideoPlayer.ParsedDuration = TimeSpan.Zero;
                        }
                    }
                    else
                    {
                        CustomVideoPlayer.ParsedDuration = TimeSpan.Zero;
                    }
                }

                // Description
                if (videoDetails.ContainsKey("shortDescription"))
                {
                    _currentVideoDescription = ReadPlayerMetadataText(videoDetails, "shortDescription");
                    System.Diagnostics.Debug.WriteLine("[Video] Description length: " + _currentVideoDescription.Length);
                }
                else
                {
                    _currentVideoDescription = string.Empty;
                    System.Diagnostics.Debug.WriteLine("[Video] No description in player response");
                }
                UpdateDescriptionChaptersFromDescription();
                UpdateLandscapeDescriptionText();
                var ignoredDownloadState = UpdateDownloadButtonAsync();
                LoadSponsorBlockSegments(currentVideoId);
                RefreshDislikeCount();
                LoadSubtitleTracks(playerRoot);
                ResetVideoExtras();
                if (_castVideoId != currentVideoId) { var ignoredCast = CastCurrentVideoAsync(true); }

                // Audio-track choice does not carry across videos.
                _selectedAudioTrackId = null;
                _availableAudioTracks = new List<Config.AudioTrackInfo>();

                // Get publish date from microformat if available
                if (playerRoot.ContainsKey("microformat"))
                {
                    var microformat = playerRoot.GetNamedObject("microformat");
                    if (microformat.ContainsKey("playerMicroformatRenderer"))
                    {
                        var renderer = microformat.GetNamedObject("playerMicroformatRenderer");
                        if (renderer.ContainsKey("publishDate"))
                        {
                            var publishDate = renderer.GetNamedString("publishDate");
                            if (VideoUploadDateText != null)
                            {
                                VideoUploadDateText.Text = FormatPublishDate(publishDate);
                            }
                            System.Diagnostics.Debug.WriteLine("[Video] PublishDate: " + publishDate);
                        }
                    }
                }

                // Channel thumbnail from player response (fallback)
                if (videoDetails.ContainsKey("channelId"))
                {
                    currentChannelId = ReadPlayerMetadataText(videoDetails, "channelId");
                    System.Diagnostics.Debug.WriteLine("[Video] Channel ID: " + currentChannelId);
                    ShowChannelPictureAsync(currentVideoId, currentChannelId, currentChannelName);
                }

                UpdateSystemMediaMetadataForCurrentVideo();
            }
            else
            {
                System.Diagnostics.Debug.WriteLine("[Video] WARNING: No videoDetails in player response");
            }
        }

        private static string ReadPlayerMetadataText(JsonObject details, string key)
        {
            IJsonValue value;
            if (details == null || !details.TryGetValue(key, out value)) return string.Empty;
            if (value.ValueType == JsonValueType.String) return value.GetString();
            // TV responses can encode live counters as numbers instead of WEB's strings.
            return value.ValueType == JsonValueType.Number
                ? value.GetNumber().ToString(CultureInfo.InvariantCulture) : string.Empty;
        }

        // The picture comes from the cards seen before, or from a request of half a kilobyte, well
        // before the watch page which also carries it.
        private async void ShowChannelPictureAsync(string videoId, string channelId, string channelName)
        {
            try
            {
                var url = await Config.GetChannelAvatarAsync(channelId, channelName);
                if (IsStillCurrentVideo(videoId) && string.IsNullOrEmpty(_currentChannelThumbnailUrl))
                {
                    ApplyChannelPicture(url);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Channel picture lookup failed: " + ex.Message);
            }
        }

        private void ApplyChannelPicture(string url)
        {
            if (string.IsNullOrWhiteSpace(url) || ChannelImage == null)
            {
                return;
            }

            // The same picture arrives with different size suffixes; do not load it twice.
            var isSamePicture = ChannelImage.ImageSource != null
                && string.Equals(url.Split('=')[0], (_currentChannelThumbnailUrl ?? string.Empty).Split('=')[0],
                    StringComparison.Ordinal);
            _currentChannelThumbnailUrl = url;
            if (isSamePicture)
            {
                return;
            }

            try
            {
                ChannelImage.ImageSource = new BitmapImage(new Uri(ChannelIconController.NormalizeUrl(url, 176)));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Error loading channel avatar: " + ex.Message);
            }
        }

        private sealed class NextMetadata
        {
            public string PublishDate { get; set; }
            public string ChannelAvatarUrl { get; set; }
            public string LikeCount { get; set; }
            public string SubscriberCount { get; set; }
            public string Handle { get; set; }
            public string ShortViews { get; set; }
            public string FullViews { get; set; }
            public string CommentCount { get; set; }
            public List<RelatedChip> RelatedChips { get; } = new List<RelatedChip>();
        }

        private static NextMetadata ReadNextMetadata(JsonObject nextRoot)
        {
            var metadata = new NextMetadata
            {
                PublishDate = ExtractPublishDateFromNext(nextRoot),
                ChannelAvatarUrl = ExtractChannelAvatarFromNext(nextRoot),
                LikeCount = ExtractLikeCountFromNext(nextRoot),
                SubscriberCount = Regex
                    .Replace(ExtractSubscriberCountFromNext(nextRoot) ?? string.Empty,
                        @"subscribers?", "", RegexOptions.IgnoreCase)
                    .Trim()
            };
            ReadCompactMetadata(nextRoot, metadata);
            return metadata;
        }

        private void ApplyNextMetadata(NextMetadata metadata)
        {
            // The /next date is preferred; it is shown in the description sheet.
            if (!string.IsNullOrEmpty(metadata.PublishDate) && VideoUploadDateText != null)
            {
                VideoUploadDateText.Text = metadata.PublishDate;
            }

            ApplyChannelPicture(metadata.ChannelAvatarUrl);
            Config.RememberChannelAvatar(currentChannelId, currentChannelName, metadata.ChannelAvatarUrl);

            if (!string.IsNullOrEmpty(metadata.LikeCount) && LikeCountText != null)
            {
                LikeCountText.Text = metadata.LikeCount;
            }

            if (!string.IsNullOrEmpty(metadata.SubscriberCount) && SubscriberCountText != null)
            {
                SubscriberCountText.Text = metadata.SubscriberCount;
            }
            ApplyCompactMetadata(metadata);
        }

        private static async void LoadRelatedChannelPictures(List<RelatedVideoCardItem> relatedVideos)
        {
            var lookups = new List<VideoCardItem>();
            foreach (var related in relatedVideos.Where(v => string.IsNullOrWhiteSpace(v.channel_thumbnail)))
            {
                var target = related;
                var lookup = new VideoCardItem
                {
                    VideoId = target.video_id,
                    ChannelTitle = target.author,
                    PlaylistId = target.playlist_id
                };
                lookup.PropertyChanged += (s, e) => target.channel_thumbnail = lookup.ChannelThumbnailUrl;
                lookups.Add(lookup);
            }

            try { await Config.HydrateMissingChannelThumbnailsAsync(lookups, string.Empty); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[RelatedVideos] Channel pictures failed: " + ex.Message);
            }
        }

        private void ApplyRelatedVideos(List<RelatedVideoCardItem> relatedVideos)
        {
            if (CustomVideoPlayer != null)
                CustomVideoPlayer.SetRelatedVideos(relatedVideos);

            _pageRelatedVideos = relatedVideos;
            UpdatePlaylistTransportControls();
            if (CustomVideoPlayer != null)
                CustomVideoPlayer.SetQuickActions(WebAccountSession.IsSignedIn && !_offlineMode, !_offlineMode && !IsLivePage,
                    WebAccountSession.IsSignedIn && !_offlineMode);
            // The user may have chosen a filter before the list of the page arrived.
            if (_chipListShown) return;

            if (relatedVideos != null && relatedVideos.Count > 0)
            {
                // Pictures known from the feeds are already there when the cards are built.
                LoadRelatedChannelPictures(relatedVideos);
                ShowRelatedVideos(relatedVideos);
                System.Diagnostics.Debug.WriteLine("[Video] Related videos bound to related video containers: " + relatedVideos.Count);
            }
            else
            {
                HideRelatedVideosLoadingPlaceholders();
                System.Diagnostics.Debug.WriteLine("[Video] Related videos unavailable after fallback; hiding loading placeholders");
            }
        }

        private async void CustomVideoPlayer_RelatedVideoRequested(
            object sender,
            CustomVideoPlayer.FullscreenRelatedVideoRequestedEventArgs e)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.VideoId))
                return;

            await SwitchToVideoAsync(e.VideoId, e.PlaylistId, null);
        }

        private void ApplyComments(List<CommentItem> comments)
        {
            var feed = new CommentFeed(currentVideoId, comments);
            // A slower initial load must not erase a comment that was just posted.
            for (var i = _postedComments.Count - 1; i >= 0; i--)
                if (!feed.Any(item => item.IsSameComment(_postedComments[i]))) feed.Insert(0, _postedComments[i]);
            _currentComments = feed;
            if (CommentsBottomSheetPanel != null && CommentsBottomSheetPanel.Visibility == Visibility.Visible)
                ShowCommentFeed(feed);
            System.Diagnostics.Debug.WriteLine("[Video] Loaded " + feed.Count + " comments");
            ShowCommentsOnPage();
        }

        private void ShowCommentsOnPage()
        {
            _commentsLoading = false;
            _commentsLoadFailed = false;
            if (LandscapeCommentComposer != null) LandscapeCommentComposer.Refresh();
            if (SheetCommentComposer != null) SheetCommentComposer.Refresh();
            UpdateLandscapeDetailsVisibility(IsCurrentViewPortrait());
            StartCommentSlides();
        }

    }
}
