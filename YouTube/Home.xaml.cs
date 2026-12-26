using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using YouTube.Json;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Notifications;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using YouTube.Innertube;

// The Blank Page item template is documented at http://go.microsoft.com/fwlink/?LinkId=234238

using Windows.UI.Xaml.Shapes;

namespace YouTube
{
    /// <summary>
    /// An empty page that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class Home : Page
    {
        private FastObservableCollection<VideoCardItem> recommendationVideos;
        private ObservableCollection<string> trendingSuggestions;
        private ObservableCollection<object> placeholderCards;
        private List<HomeCategoryItem> homeCategories;
        private HomeCategoryItem selectedCategory;

        private const int RecommendationPageSize = 12;
        private const int InitialCategoryChipCount = 10;
        private const string AccountHintDismissedSetting = "home_web_account_hint_dismissed";
        private const double DefaultCardWidth = 360.0;
        private const double VideoThumbnailAspectRatio = 16.0 / 9.0;
        private const string ResponsiveCardTag = "ResponsiveCard";
        private static readonly Thickness PortraitCardMargin = new Thickness(0, 0, 0, 16);
        private static readonly Thickness LandscapeCardMargin = new Thickness(8, 0, 8, 16);

        private bool isLoadingMore = false;
        private int _homeFeedGeneration;
        // Changes when the list is emptied; leaving the page does not change it.
        private int _homeListVersion;
        private string _homeContentKey = string.Empty;
        private DateTime _homeLoadedUtc;
        private int recommendationRequestCount = RecommendationPageSize;
        private string recommendationsContinuationToken = string.Empty;
        private Config.HomeFeedSource recommendationsSource;
        private bool recommendationsReachedEnd = false;
        private DateTime lastLoadMoreAttemptUtc = DateTime.MinValue;
        private const int LoadMoreAttemptThrottleMs = 600;

        private const int LiveTileRecommendationCount = 5;
        private const string LiveTileFolderName = "LiveTile";
        private const string LiveTileFallbackImage = "ms-appx:///Assets/Square150x150Logo.png";
        private int _liveTileUpdateVersion;
        private int _emptyFeedRetries;
        private bool _postHomeStartupWorkScheduled;
        private bool _homeNotificationRefreshStarted;
        private int _renderedCategoryChipCount;

        public Home()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled;
            tabbar.HomeTabClicked += Tabbar_HomeTabClicked;
            recommendationVideos = new FastObservableCollection<VideoCardItem>();
            placeholderCards = new ObservableCollection<object>();
            homeCategories = new List<HomeCategoryItem>();
            InitializePlaceholderCards();

            this.Loaded += Page_Loaded;
            this.Unloaded += Page_Unloaded;
            Window.Current.SizeChanged += Window_SizeChanged;

            trendingSuggestions = new ObservableCollection<string>
            {
                Localization.GetString("TrendingMusicVideos"),
                Localization.GetString("TrendingGamingHighlights"),
                Localization.GetString("TrendingCookingRecipes"),
                Localization.GetString("TrendingTechReviews"),
                Localization.GetString("TrendingMovieTrailers"),
                Localization.GetString("TrendingSportsHighlights"),
                Localization.GetString("TrendingComedySketches"),
                Localization.GetString("TrendingDiyTutorials")
            };
            OfflineDownloadsButtonText.Text = Localization.GetString("DownloadedVideos");
            TrendingSuggestionsList.ItemsSource = trendingSuggestions;
            InitializeFeedLists();
            HidingHeader.Attach(MainScrollViewer, navbar);
            PullToRefresh.Attach(MainScrollViewer, (Grid)Content, () => !isLoadingMore, RefreshFeedAsync);
        }

        /// <summary>
        /// Invoked when this page is about to be displayed in a Frame.
        /// </summary>
        /// <param name="e">Event data that describes how this page was reached.
        /// This parameter is typically used to configure the page.</param>
        protected async override void OnNavigatedTo(NavigationEventArgs e)
        {
            // The page can be the initial frame content before its Tabbar subscribes to
            // Frame.Navigated, so publish Home from the page itself as well.
            YouTube.Discord.DiscordPresenceService.SetPage(
                Localization.GetString("DiscordStatusHome"));

            // Set Home tab as active
            tabbar?.SetActiveTab(Tabbar.ActiveTab.Home);

            if (recommendationVideos.Count > 0 && TabPageCache.IsFresh(
                _homeContentKey, _homeLoadedUtc, e.NavigationMode == NavigationMode.Back, TimeSpan.FromMinutes(30)))
            {
                // A request for more cards was dropped if the page was left meanwhile.
                CompleteHomeFeedLoad(_homeFeedGeneration);
                return;
            }

            await LoadHomeDataAsync();
        }

        // As in the official app: the tab of the open page goes to the top, then refreshes.
        private async void Tabbar_HomeTabClicked(object sender, EventArgs e)
        {
            if (Frame == null || !ReferenceEquals(Frame.Content, this)) return;
            if (MainScrollViewer.VerticalOffset > 1)
            {
                MainScrollViewer.ChangeView(null, 0, null);
                return;
            }
            if (isLoadingMore) return;
            InnertubeRequestCoordinator.InvalidateAll();
            Config.ForgetPosts();
            await LoadHomeDataAsync();
        }

        // Pulled down, as on Android: the cards stay until the new ones are here.
        private async Task RefreshFeedAsync()
        {
            InnertubeRequestCoordinator.InvalidateAll();
            Config.ForgetPosts();
            if (selectedCategory == null || selectedCategory.IsAll) await LoadHomeDataAsync(recommendationVideos.Count > 0);
            else await LoadSelectedCategoryVideosAsync();
        }

        private async Task LoadHomeDataAsync(bool keepCards = false)
        {
            RememberSeenCards();
            var generation = ++_homeFeedGeneration;
            if (!keepCards)
            {
                ++_homeListVersion;
                PostsShelf.Visibility = Visibility.Collapsed;
                ShortsShelf.Visibility = Visibility.Collapsed;
            }
            var contentKey = TabPageCache.ContentKey;
            _homeContentKey = string.Empty;
            isLoadingMore = true;
            try
            {
                if (!IsInternetAvailable())
                {
                    if (keepCards) return;
                    recommendationVideos.Clear();
                    ShowOfflineState(true);
                    ShowCategoryPlaceholders(false);
                    return;
                }

                ShowOfflineState(false);

                ShowSkeleton(!keepCards);

                SetHomeLoading(false);
                ShowInlineCardPlaceholders(false);
                ShowCategoryPlaceholders(!keepCards);

                if (BottomLoadingPanel != null)
                {
                    BottomLoadingPanel.Visibility = Visibility.Collapsed;
                }

                if (BottomLoadingRing != null)
                {
                    BottomLoadingRing.IsActive = false;
                }

                Config.LoadUserToken();

                recommendationRequestCount = RecommendationPageSize;
                recommendationsContinuationToken = string.Empty;
                recommendationsReachedEnd = false;
                if (!keepCards) recommendationVideos.Clear();

                var isGuest = string.IsNullOrWhiteSpace(Config.UserToken);
                System.Diagnostics.Debug.WriteLine(isGuest
                    ? "[Home][Guest] Loading first page..."
                    : "[Home] Loading recommendations page...");

                // Put the only critical network request on the wire before creating dozens of
                // category Button controls. XAML construction is costly on Windows 10 Mobile.
                var pageTask = Config.GetHomeFeedPageAsync(
                    Config.UserToken, null, null, Config.HomeFeedSource.Guest);

                // With a browser account the chips arrive with the feed, as on youtube.com.
                // A visitor has them too as soon as YouTube knows what was watched here.
                // Otherwise they are fixed locally. Render only the initially visible strip now;
                // append the off-screen chips at low dispatcher priority after cards appear.
                await WebAccountSession.InitializeAsync();
                if (generation != _homeFeedGeneration) return;
                contentKey = TabPageCache.ContentKey;
                UpdateAccountHint();
                isGuest = !WebAccountSession.IsSignedIn && string.IsNullOrWhiteSpace(Config.UserToken);
                var chipsComeWithFeed = WebAccountSession.IsSignedIn || (isGuest && GuestSession.HasWatched);
                if (!chipsComeWithFeed)
                {
                    var categories = await Config.GetHomeCategoriesAsync(Config.UserToken);
                    if (generation != _homeFeedGeneration) return;
                    ShowHomeCategories(categories);
                }

                // One request returns both cards and the token for the real next page.
                var page = await pageTask;
                if (generation != _homeFeedGeneration) return;
                if (chipsComeWithFeed)
                {
                    var categories = page.Categories.Count > 0
                        ? page.Categories
                        : await Config.GetHomeCategoriesAsync(
                            page.Source == Config.HomeFeedSource.Guest ? string.Empty : Config.UserToken);
                    if (generation != _homeFeedGeneration) return;
                    ShowHomeCategories(categories);
                }

                ShowShortsShelf(page);
                var recommendations = page != null ? MoveSeenCardsToEnd(page.Videos) : null;
                if (keepCards)
                {
                    if (recommendations == null || recommendations.Count == 0) return;
                    ++_homeListVersion;
                    recommendationVideos.Clear();
                }
                recommendationsSource = page != null ? page.Source : Config.HomeFeedSource.Guest;
                recommendationsContinuationToken =
                    page != null ? (page.ContinuationToken ?? string.Empty) : string.Empty;
                recommendationsReachedEnd = string.IsNullOrWhiteSpace(recommendationsContinuationToken);

                System.Diagnostics.Debug.WriteLine(
                    "[Home] Got first page "
                    + (recommendations != null ? recommendations.Count.ToString() : "0")
                    + ", hasNext=" + (!recommendationsReachedEnd));

                var adding = AppendUniqueRecommendationsAsync(recommendations);
                BeginHomePageEnrichment(page);
                UpdateResponsiveCardLayouts();
                _homeLoadedUtc = DateTime.UtcNow;
                _homeContentKey = contentKey;

                // The feed is the only critical startup work. Hide its loader immediately after
                // the cards are in the ObservableCollection, before starting notifications or
                // any other network request. The text-only Live Tile update above is local.
                ShowSkeleton(false);
                ShowCategoryPlaceholders(false);
                ScheduleRemainingCategoryChips();

                // Notifications are intentionally fetched from Home, but only AFTER recommendations
                // are already visible.
                if (!isGuest)
                    SchedulePostHomeStartupWork();

                if (recommendations == null || recommendations.Count == 0)
                {
                    // A phone which was just unlocked reports a connection before it has one.
                    ShowOfflineState(true);
                    RetryEmptyFeed(generation);
                }
                else
                {
                    _emptyFeedRetries = 0;
                    LoadPostsShelf(generation);
                }

                var added = await adding;
                System.Diagnostics.Debug.WriteLine(
                    "[Home] Added " + added + " videos, total: " + recommendationVideos.Count);
            }
            catch (Exception ex)
            {
                if (generation != _homeFeedGeneration) return;
                System.Diagnostics.Debug.WriteLine("[Home] Exception: " + ex.Message);
                if (keepCards) return;
                recommendationVideos.Clear();

                if (!IsInternetAvailable() || IsNetworkException(ex))
                {
                    ShowOfflineState(true);
                    RetryEmptyFeed(generation);
                }

                if (homeCategories == null || homeCategories.Count == 0)
                {
                    homeCategories = new List<HomeCategoryItem>();
                    selectedCategory = null;
                    RenderCategoryChips();
                }
            }
            finally
            {
                CompleteHomeFeedLoad(generation);
            }
        }

        private async void RetryEmptyFeed(int generation)
        {
            if (_emptyFeedRetries >= 3) return;
            await Task.Delay(TimeSpan.FromSeconds(2 * ++_emptyFeedRetries));
            if (generation == _homeFeedGeneration) await LoadEmptyFeedAsync();
        }

        private async void RetryEmptyFeedNow()
        {
            _emptyFeedRetries = 0;
            await LoadEmptyFeedAsync();
        }

        private async Task LoadEmptyFeedAsync()
        {
            if (isLoadingMore || recommendationVideos.Count > 0 || !IsInternetAvailable() || !Window.Current.Visible) return;
            await LoadHomeDataAsync();
        }

        private void Window_VisibilityChanged(object sender, VisibilityChangedEventArgs e)
        {
            if (e.Visible) RetryEmptyFeedNow();
        }

        private void ShowHomeCategories(List<HomeCategoryItem> categories)
        {
            homeCategories = categories ?? new List<HomeCategoryItem>();
            selectedCategory = FindAllCategory(homeCategories);
            RenderCategoryChips(InitialCategoryChipCount);
        }

        private void CompleteHomeFeedLoad(int generation)
        {
            // A slower response from another category must not change the current loader.
            if (generation != _homeFeedGeneration) return;
            isLoadingMore = false;
            ShowSkeleton(false);
            if (BottomLoadingPanel != null) BottomLoadingPanel.Visibility = Visibility.Collapsed;
            if (BottomLoadingRing != null) BottomLoadingRing.IsActive = false;
            SetHomeLoading(false);
            ShowInlineCardPlaceholders(false);
        }

        private async void ScrollViewer_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            if (!e.IsIntermediate) RememberSeenCards();
            if (isLoadingMore) return;

            var scrollViewer = sender as ScrollViewer;
            if (scrollViewer == null || scrollViewer.ScrollableHeight <= 0) return;

            // Same trigger style as Search: start loading when the user is close to the bottom.
            if (scrollViewer.VerticalOffset >= scrollViewer.ScrollableHeight - 100)
            {
                await LoadMoreRecommendations();
            }
        }

        private async Task LoadMoreRecommendations()
        {
            if (isLoadingMore || !IsInternetAvailable()) return;

            // The main feed and the account's chips follow the server's next-page cursor.
            var category = selectedCategory;
            var isFeed = Config.IsFeedHomeCategory(category);
            if (isFeed && recommendationsReachedEnd)
            {
                return;
            }

            Config.LoadUserToken();

            var nowUtc = DateTime.UtcNow;
            if ((nowUtc - lastLoadMoreAttemptUtc).TotalMilliseconds < LoadMoreAttemptThrottleMs)
            {
                return;
            }
            lastLoadMoreAttemptUtc = nowUtc;

            isLoadingMore = true;
            var generation = _homeFeedGeneration;

            if (BottomLoadingPanel != null)
            {
                BottomLoadingPanel.Visibility = Visibility.Visible;
            }

            if (BottomLoadingRing != null)
            {
                BottomLoadingRing.IsActive = true;
            }

            try
            {
                int added;

                if (isFeed)
                {
                    var tokenUsed = recommendationsContinuationToken;
                    var page = await Config.GetHomeFeedPageAsync(
                        Config.UserToken, category, tokenUsed, recommendationsSource);
                    if (generation != _homeFeedGeneration) return;

                    var moreRecommendations = page != null ? page.Videos : null;
                    recommendationsContinuationToken =
                        page != null ? (page.ContinuationToken ?? string.Empty) : string.Empty;
                    recommendationsReachedEnd =
                        string.IsNullOrWhiteSpace(recommendationsContinuationToken)
                        || string.Equals(tokenUsed, recommendationsContinuationToken, StringComparison.Ordinal);

                    BeginHomePageEnrichment(page);
                    added = await AppendUniqueRecommendationsAsync(moreRecommendations);

                    System.Diagnostics.Debug.WriteLine(
                        "[Home] Continuation page added " + added
                        + ", total=" + recommendationVideos.Count
                        + ", hasNext=" + (!recommendationsReachedEnd));
                }
                else
                {
                    // Search-backed chips retain their existing count-growth behavior.
                    var nextRequestCount = recommendationRequestCount + RecommendationPageSize;
                    var moreRecommendations =
                        await Config.GetHomeCategoryVideosAsync(Config.UserToken, category, nextRequestCount);
                    if (generation != _homeFeedGeneration) return;
                    added = await AppendUniqueRecommendationsAsync(moreRecommendations);
                    recommendationRequestCount = nextRequestCount;
                }

                // Do not refresh Live Tile during pagination. Each refresh downloads several
                // thumbnails and used to compete with the next continuation request. The deferred
                // startup update is enough; another Home visit can refresh it later.
            }
            catch (Exception ex)
            {
                if (generation != _homeFeedGeneration) return;
                System.Diagnostics.Debug.WriteLine("[Home] Load more error: " + ex.Message);
            }
            finally
            {
                CompleteHomeFeedLoad(generation);
            }
        }

        // The first cards are in the list when this returns its task; see AddGraduallyAsync.
        private async Task<int> AppendUniqueRecommendationsAsync(IEnumerable<VideoCardItem> videos)
        {
            if (videos == null)
            {
                return 0;
            }

            // A mix starts with a video which may also be recommended on its own.
            var existingIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var existing in recommendationVideos)
            {
                if (existing != null && !string.IsNullOrWhiteSpace(existing.VideoId))
                {
                    existingIds.Add(existing.VideoId + "|" + existing.PlaylistId);
                }
            }

            var pending = new List<VideoCardItem>();
            foreach (var video in videos)
            {
                if (video == null || string.IsNullOrWhiteSpace(video.VideoId))
                {
                    continue;
                }

                if (existingIds.Add(video.VideoId + "|" + video.PlaylistId))
                {
                    pending.Add(video);
                }
            }

            var listVersion = _homeListVersion;
            await TabPageCache.AddGraduallyAsync(
                recommendationVideos, pending, Dispatcher, () => listVersion == _homeListVersion);
            return pending.Count;
        }

        private async void CategoryChip_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var category = button != null ? button.Tag as HomeCategoryItem : null;
            if (category == null)
            {
                return;
            }

            if (selectedCategory != null && string.Equals(selectedCategory.Key, category.Key, StringComparison.Ordinal))
            {
                return;
            }

            selectedCategory = category;
            RenderCategoryChips();
            await LoadSelectedCategoryVideosAsync();
        }

        private async Task LoadSelectedCategoryVideosAsync()
        {
            var category = selectedCategory;
            if (category == null)
            {
                return;
            }

            var generation = ++_homeFeedGeneration;
            ++_homeListVersion;
            PostsShelf.Visibility = Visibility.Collapsed;
            ShortsShelf.Visibility = Visibility.Collapsed;
            ShowSkeleton(false);
            if (BottomLoadingPanel != null) BottomLoadingPanel.Visibility = Visibility.Collapsed;
            if (BottomLoadingRing != null) BottomLoadingRing.IsActive = false;
            ShowCategoryPlaceholders(false);

            if (!IsInternetAvailable())
            {
                recommendationVideos.Clear();
                CompleteHomeFeedLoad(generation);
                ShowOfflineState(true);
                return;
            }

            ShowOfflineState(false);

            Config.LoadUserToken();

            isLoadingMore = true;
            recommendationRequestCount = RecommendationPageSize;
            recommendationsContinuationToken = string.Empty;
            recommendationsReachedEnd = false;
            recommendationVideos.Clear();
            SetHomeLoading(false);
            ShowInlineCardPlaceholders(true);

            try
            {
                List<VideoCardItem> videos;
                if (Config.IsFeedHomeCategory(category))
                {
                    var page = await Config.GetHomeFeedPageAsync(
                        Config.UserToken, category, null, recommendationsSource);
                    if (generation != _homeFeedGeneration) return;
                    videos = page != null ? page.Videos : null;
                    if (page != null) recommendationsSource = page.Source;
                    // Returning to "All" renews the chips: their tokens belong to that response.
                    if (page != null && page.Categories.Count > 0)
                    {
                        ShowShortsShelf(page);
                        LoadPostsShelf(generation);
                        ShowHomeCategories(page.Categories);
                        ScheduleRemainingCategoryChips();
                    }
                    recommendationsContinuationToken = page != null
                        ? (page.ContinuationToken ?? string.Empty)
                        : string.Empty;
                    recommendationsReachedEnd = string.IsNullOrWhiteSpace(
                        recommendationsContinuationToken);
                    BeginHomePageEnrichment(page);
                }
                else
                {
                    videos = await Config.GetHomeCategoryVideosAsync(
                        Config.UserToken, category, recommendationRequestCount);
                    if (generation != _homeFeedGeneration) return;
                }
                var adding = AppendUniqueRecommendationsAsync(videos);
                ShowInlineCardPlaceholders(false);
                UpdateResponsiveCardLayouts();
                await adding;
                if (generation != _homeFeedGeneration) return;
                UpdateLiveTileFromLoadedRecommendations();

                // Category cards should become interactive immediately; Live Tile is non-critical.
                if (!string.IsNullOrWhiteSpace(Config.UserToken))
                    SchedulePostHomeStartupWork();
            }
            catch (Exception ex)
            {
                if (generation != _homeFeedGeneration) return;
                System.Diagnostics.Debug.WriteLine("[Home] Category load error: " + ex.Message);
                if (!IsInternetAvailable() || IsNetworkException(ex))
                {
                    recommendationVideos.Clear();
                    ShowInlineCardPlaceholders(false);
                    ShowOfflineState(true);
                }
            }
            finally
            {
                CompleteHomeFeedLoad(generation);
            }
        }

        // A QR sign-in cannot open the WEB feed, so point those users at the browser sign-in.
        private void UpdateAccountHint()
        {
            var hidden = WebAccountSession.IsSignedIn
                || string.IsNullOrWhiteSpace(Config.UserToken)
                || ApplicationData.Current.LocalSettings.Values.ContainsKey(AccountHintDismissedSetting);
            AccountHintText.Text = Localization.GetString("HomeWebAccountHint");
            AccountHintButton.Content = Localization.GetString("WebAccountSignIn");
            AccountHintPanel.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
        }

        private void AccountHintButton_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(GoogleSignIn));
        }

        private void AccountHintDismiss_Click(object sender, RoutedEventArgs e)
        {
            ApplicationData.Current.LocalSettings.Values[AccountHintDismissedSetting] = true;
            AccountHintPanel.Visibility = Visibility.Collapsed;
        }

        private async void BeginHomePageEnrichment(Config.HomeRecommendationsPage page)
        {
            if (page == null || page.DeferredEnrichment == null)
                return;

            try
            {
                await page.DeferredEnrichment;
                // VideoCardItem now notifies the realized avatar Image directly. Replacing every
                // collection item made ItemsWrapGrid rebuild and jump the outer ScrollViewer up.
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Home] Deferred enrichment failed: " + ex.Message);
            }
        }

        private void RenderCategoryChips(int maxCount = int.MaxValue)
        {
            if (CategoryChipsPanel == null)
            {
                return;
            }

            CategoryChipsPanel.Children.Clear();
            _renderedCategoryChipCount = 0;

            if (homeCategories == null || homeCategories.Count == 0)
            {
                ShowCategoryPlaceholders(true);
                return;
            }

            if (selectedCategory == null)
            {
                selectedCategory = FindAllCategory(homeCategories);
            }

            var limit = Math.Min(homeCategories.Count, Math.Max(0, maxCount));
            for (int i = 0; i < limit; i++)
            {
                var category = homeCategories[i];
                if (category == null || string.IsNullOrWhiteSpace(category.Title))
                {
                    continue;
                }

                var button = CreateCategoryButton(category);
                CategoryChipsPanel.Children.Add(button);
            }

            _renderedCategoryChipCount = limit;

            ShowCategoryPlaceholders(false);
        }

        private async void ScheduleRemainingCategoryChips()
        {
            if (CategoryChipsPanel == null
                || homeCategories == null
                || _renderedCategoryChipCount >= homeCategories.Count)
            {
                return;
            }

            try
            {
                await Dispatcher.RunAsync(CoreDispatcherPriority.Low, delegate
                {
                    if (CategoryChipsPanel == null || homeCategories == null)
                    {
                        return;
                    }

                    for (var i = _renderedCategoryChipCount; i < homeCategories.Count; i++)
                    {
                        var category = homeCategories[i];
                        if (category == null || string.IsNullOrWhiteSpace(category.Title))
                        {
                            continue;
                        }

                        CategoryChipsPanel.Children.Add(CreateCategoryButton(category));
                    }

                    _renderedCategoryChipCount = homeCategories.Count;
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    "[Home] Deferred category chips failed: " + ex.Message);
            }
        }

        private Button CreateCategoryButton(HomeCategoryItem category)
        {
            var isSelected = selectedCategory != null && string.Equals(selectedCategory.Key, category.Key, StringComparison.Ordinal);

            var button = new Button
            {
                Content = category.Title,
                Tag = category,
                Style = Application.Current.Resources["CategoryChipButtonStyle"] as Style,
                Background = isSelected
                    ? (App.GetThemeBrush("PrimaryActionBackgroundBrush") ?? new SolidColorBrush(Windows.UI.Colors.White))
                    : (App.GetThemeBrush("AppSurfaceBrush") ?? new SolidColorBrush(Windows.UI.Color.FromArgb(255, 39, 39, 39))),
                Foreground = isSelected
                    ? (App.GetThemeBrush("PrimaryActionForegroundBrush") ?? new SolidColorBrush(Windows.UI.Colors.Black))
                    : (App.GetThemeBrush("AppPrimaryTextBrush") ?? new SolidColorBrush(Windows.UI.Colors.White)),
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 14,
                FontFamily = AppFonts.Medium
            };

            button.Click += CategoryChip_Click;
            return button;
        }

        private static HomeCategoryItem FindAllCategory(IEnumerable<HomeCategoryItem> categories)
        {
            if (categories != null)
            {
                foreach (var category in categories)
                {
                    if (category != null && category.IsAll)
                    {
                        return category;
                    }
                }
            }

            return new HomeCategoryItem
            {
                Title = Localization.GetString("HomeAll"),
                IsAll = true
            };
        }

        private void ShowCategoryPlaceholders(bool show)
        {
            if (CategoryPlaceholderScrollViewer != null)
            {
                CategoryPlaceholderScrollViewer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }

            if (CategoryScrollViewer != null)
            {
                CategoryScrollViewer.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        // Hidden placeholders still cost time whenever the page enters the window again.
        private void ShowSkeleton(bool show)
        {
            if (SkeletonLoader == null) return;
            SkeletonCardsList.ItemsSource = show ? placeholderCards : null;
            SkeletonLoader.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowInlineCardPlaceholders(bool show)
        {
            if (InlineSkeletonCardsList != null)
            {
                InlineSkeletonCardsList.ItemsSource = show ? placeholderCards : null;
                InlineSkeletonCardsList.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }

            RecommendationsList.Visibility = show ? Visibility.Collapsed : Visibility.Visible;

            if (show)
            {
                UpdateResponsiveCardLayouts();
            }
        }

        private void SetHomeLoading(bool isActive)
        {
            if (HomeLoadingRing != null)
            {
                HomeLoadingRing.IsActive = isActive;
                HomeLoadingRing.Visibility = isActive ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void ShowOfflineState(bool show)
        {
            // Without the account there can be no cards and still a connection; the notice says so.
            if (show && AccountSessionState.Ended && IsInternetAvailable()) show = false;
            if (OfflinePanel != null)
            {
                OfflinePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }

            if (show)
            {
                ShowSkeleton(false);

                SetHomeLoading(false);
                ShowInlineCardPlaceholders(false);

                if (BottomLoadingPanel != null)
                {
                    BottomLoadingPanel.Visibility = Visibility.Collapsed;
                }

                if (BottomLoadingRing != null)
                {
                    BottomLoadingRing.IsActive = false;
                }

                if (SuggestionsSection != null)
                {
                    SuggestionsSection.Visibility = Visibility.Collapsed;
                }
            }
        }

        private static bool IsInternetAvailable()
        {
            return NetworkState.IsOnline;
        }

        private static bool IsNetworkException(Exception ex)
        {
            if (ex == null)
            {
                return false;
            }

            if (ex is HttpRequestException)
            {
                return true;
            }

            var message = ex.Message;
            if (!string.IsNullOrWhiteSpace(message))
            {
                var lower = message.ToLowerInvariant();
                if (lower.Contains("network")
                    || lower.Contains("internet")
                    || lower.Contains("host")
                    || lower.Contains("connection")
                    || lower.Contains("resolve"))
                {
                    return true;
                }
            }

            return IsNetworkException(ex.InnerException);
        }

        private void SchedulePostHomeStartupWork()
        {
            if (_postHomeStartupWorkScheduled)
            {
                return;
            }

            _postHomeStartupWorkScheduled = true;

            // Give the UI and thumbnail requests a moment to start before optional Home work
            // opens more HTTP connections. This task is deliberately fire-and-forget.
            var ignored = RunPostHomeStartupWorkAsync();
        }

        private async Task RunPostHomeStartupWorkAsync()
        {
            try
            {
                await Task.Delay(1500);
                AccountNews.Refresh();

                // Fetch notifications on Home as requested. It is no longer part of App startup,
                // so it cannot hold up the first recommendations response.
                if (!_homeNotificationRefreshStarted)
                {
                    _homeNotificationRefreshStarted = true;
                    try
                    {
                        await YouTubeNotificationService.RefreshAndShowNewVideoNotificationsAsync(
                            "home-after-feed");
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            "[Home] Notification refresh failed: " + ex.Message);
                    }
                }

                // Tile artwork downloads are useful but never part of the Home first-paint path.
                UpdateLiveTileFromLoadedRecommendations();

            }
            finally
            {
                // Keep notification refresh one-shot per Home instance, but permit a later Home
                // reload to schedule Live Tile work again.
                _postHomeStartupWorkScheduled = false;
            }
        }

        private sealed class LiveTileRecommendationItem
        {
            public string VideoId { get; set; }
            public string Title { get; set; }
            public string Author { get; set; }
            public string ViewCount { get; set; }
            public string ImageSource { get; set; }
        }

        private async void UpdateLiveTileFromLoadedRecommendations()
        {
            if (!App.IsLiveTileEnabled())
            {
                return;
            }

            if (recommendationVideos == null || recommendationVideos.Count == 0)
            {
                return;
            }

            var updateVersion = ++_liveTileUpdateVersion;
            var sourceItems = recommendationVideos
                .Where(video => video != null
                    && !string.IsNullOrWhiteSpace(video.VideoId)
                    && !string.IsNullOrWhiteSpace(video.Title))
                .Take(LiveTileRecommendationCount)
                .ToList();

            // Files, XML and the tile service: nothing here needs the page.
            await Task.Run(() => UpdateLiveTileAsync(sourceItems, updateVersion));
        }

        private async Task UpdateLiveTileAsync(List<VideoCardItem> sourceItems, int updateVersion)
        {
            var tileItems = new List<LiveTileRecommendationItem>();
            foreach (var video in sourceItems)
            {
                var imageSource = await GetLiveTileThumbnailAsync(video);
                if (updateVersion != _liveTileUpdateVersion || !App.IsLiveTileEnabled())
                {
                    return;
                }

                tileItems.Add(new LiveTileRecommendationItem
                {
                    VideoId = video.VideoId,
                    Title = video.Title,
                    Author = video.ChannelTitle,
                    ViewCount = video.ViewCount,
                    ImageSource = imageSource
                });
            }

            if (tileItems.Count == 0 || updateVersion != _liveTileUpdateVersion)
            {
                return;
            }

            try
            {
                var updater = TileUpdateManager.CreateTileUpdaterForApplication();
                ResetLiveTileSchedule(updater);

                // A peek template has a real front (thumbnail) and back (video details), so it
                // animates even when only one recommendation is available. The queue additionally
                // rotates through up to five different recommendations while the app is suspended.
                updater.EnableNotificationQueue(true);
                var expiration = DateTimeOffset.Now.AddDays(1);
                for (var index = 0; index < tileItems.Count; index++)
                {
                    var document = new XmlDocument();
                    document.LoadXml(BuildRecommendationPeekTileXml(tileItems[index]));
                    var notification = new TileNotification(document)
                    {
                        Tag = "video" + index,
                        ExpirationTime = expiration
                    };
                    updater.Update(notification);
                }

                System.Diagnostics.Debug.WriteLine(
                    "[LiveTile] Queued " + tileItems.Count + " animated peek tile(s)");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[LiveTile] Peek tile update failed: " + ex.Message);
            }
        }

        private async Task<string> GetLiveTileThumbnailAsync(VideoCardItem video)
        {
            if (video == null || string.IsNullOrWhiteSpace(video.VideoId))
            {
                return LiveTileFallbackImage;
            }

            var videoId = video.VideoId.Trim();
            var maxResolutionUrl = YouTubeImageClient.GetMaxResolutionThumbnailUrl(videoId);
            var fallbackThumbnailUrl = NormalizeLiveTileImageUrl(video.ThumbnailUrl);

            try
            {
                var folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync(LiveTileFolderName, CreationCollisionOption.OpenIfExists);
                // Use a new cache name so tiles created before this change cannot keep a lower-resolution thumbnail.
                var safeFileName = MakeSafeFileName(videoId) + "_maxres.jpg";
                var file = await folder.CreateFileAsync(safeFileName, CreationCollisionOption.OpenIfExists);

                var properties = await file.GetBasicPropertiesAsync();
                if (properties != null && properties.Size > 0)
                {
                    return "ms-appdata:///local/" + LiveTileFolderName + "/" + safeFileName;
                }

                byte[] bytes = null;
                try
                {
                    bytes = await YouTubeImageClient.DownloadAsync(maxResolutionUrl);
                }
                catch (Exception maxResException)
                {
                    System.Diagnostics.Debug.WriteLine("[LiveTile] maxresdefault unavailable: " + maxResException.Message);
                }

                // Some older or low-resolution YouTube videos do not expose maxresdefault.jpg.
                // Keep the tile functional by falling back only when the requested max-res image is unavailable.
                if ((bytes == null || bytes.Length == 0) && !string.IsNullOrWhiteSpace(fallbackThumbnailUrl))
                {
                    try
                    {
                        bytes = await YouTubeImageClient.DownloadAsync(fallbackThumbnailUrl);
                    }
                    catch (Exception fallbackException)
                    {
                        System.Diagnostics.Debug.WriteLine("[LiveTile] Fallback thumbnail unavailable: " + fallbackException.Message);
                    }
                }

                if (bytes == null || bytes.Length == 0)
                {
                    return LiveTileFallbackImage;
                }

                await FileIO.WriteBytesAsync(file, bytes);
                return "ms-appdata:///local/" + LiveTileFolderName + "/" + safeFileName;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[LiveTile] Thumbnail cache error: " + ex.Message);
                return LiveTileFallbackImage;
            }
        }

        private static string NormalizeLiveTileImageUrl(string imageUrl)
        {
            if (string.IsNullOrWhiteSpace(imageUrl))
            {
                return string.Empty;
            }

            var value = imageUrl.Trim();
            if (value.StartsWith("//", StringComparison.Ordinal))
            {
                return "https:" + value;
            }

            return value;
        }

        private static void ResetLiveTileSchedule(TileUpdater updater)
        {
            if (updater == null)
            {
                return;
            }

            try
            {
                var scheduled = updater.GetScheduledTileNotifications();
                if (scheduled != null)
                {
                    foreach (var notification in scheduled.ToList())
                    {
                        updater.RemoveFromSchedule(notification);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[LiveTile] Could not clear old schedule: " + ex.Message);
            }

            try
            {
                updater.StopPeriodicUpdate();
            }
            catch
            {
            }

            updater.Clear();
        }

        private static string BuildRecommendationPeekTileXml(LiveTileRecommendationItem item)
        {
            var title = EscapeTileXml(TrimForTile(FirstNonEmpty(item.Title, Localization.GetString("RecommendedVideo")), 90));
            var author = TrimForTile(FirstNonEmpty(item.Author, "YouTube"), 42);
            var views = TrimForTile(FirstNonEmpty(item.ViewCount, string.Empty), 34);
            var image = EscapeTileXml(FirstNonEmpty(item.ImageSource, LiveTileFallbackImage));
            var launch = EscapeTileXml("youtubehandler:https://www.youtube.com/watch?v=" + FirstNonEmpty(item.VideoId, string.Empty));
            var details = author;
            if (!string.IsNullOrWhiteSpace(views))
            {
                details += " • " + views;
            }
            details = EscapeTileXml(TrimForTile(details, 72));

            return "<tile launch=\"" + launch + "\">"
                + "<visual version=\"2\" branding=\"none\">"
                + "<binding template=\"TileSquare150x150PeekImageAndText02\" fallback=\"TileSquarePeekImageAndText02\" branding=\"none\">"
                + "<image id=\"1\" src=\"" + image + "\" alt=\"" + title + "\"/>"
                + "<text id=\"1\">" + title + "</text>"
                + "<text id=\"2\">" + details + "</text>"
                + "</binding>"
                + "<binding template=\"TileWide310x150PeekImageAndText01\" fallback=\"TileWidePeekImageAndText01\" branding=\"none\">"
                + "<image id=\"1\" src=\"" + image + "\" alt=\"" + title + "\"/>"
                + "<text id=\"1\">" + title + "\n" + details + "</text>"
                + "</binding>"
                + "</visual>"
                + "</tile>";
        }

        private static string EscapeTileXml(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;")
                .Replace("\"", "&quot;")
                .Replace("'", "&apos;");
        }

        private static string TrimForTile(string value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var trimmed = value.Trim();
            if (trimmed.Length <= maxLength)
            {
                return trimmed;
            }

            return trimmed.Substring(0, Math.Max(0, maxLength - 1)).TrimEnd() + "…";
        }

        private static string MakeSafeFileName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return Guid.NewGuid().ToString("N");
            }

            var builder = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if ((c >= 'a' && c <= 'z') ||
                    (c >= 'A' && c <= 'Z') ||
                    (c >= '0' && c <= '9') ||
                    c == '_' || c == '-')
                {
                    builder.Append(c);
                }
            }

            return builder.Length > 0 ? builder.ToString() : Guid.NewGuid().ToString("N");
        }

        private static string FirstNonEmpty(params string[] values)
        {
            if (values == null)
            {
                return string.Empty;
            }

            for (int i = 0; i < values.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(values[i]))
                {
                    return values[i];
                }
            }

            return string.Empty;
        }

        private void VideoCard_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button == null) return;

            var item = button.DataContext as VideoCardItem;
            if (item == null || string.IsNullOrWhiteSpace(item.VideoId)) return;

            System.Diagnostics.Debug.WriteLine("[PlaylistQueue] Home card tapped: video=" + item.VideoId
                + ", playlist=" + (string.IsNullOrWhiteSpace(item.PlaylistId) ? "(none)" : item.PlaylistId));

            // Navigate to Video page. A mix / "jam" card carries a playlist — pass it along so
            // the video page requests /next with the playlist and shows its queue.
            if (!string.IsNullOrWhiteSpace(item.PlaylistId))
            {
                Frame.Navigate(typeof(Video), new VideoNavigationArgs
                {
                    VideoId = item.VideoId,
                    PlaylistId = item.PlaylistId
                });
            }
            else
            {
                Frame.Navigate(typeof(Video), item.VideoId);
            }
        }

        private async void RetryButton_Click(object sender, RoutedEventArgs e)
        {
            await LoadHomeDataAsync();
        }

        private void OfflineDownloadsButton_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(Downloads));
        }

        private void TrendingItem_Click(object sender, ItemClickEventArgs e)
        {
            var query = e.ClickedItem as string;
            if (!string.IsNullOrWhiteSpace(query))
            {
                Frame.Navigate(typeof(Search), query);
            }
        }

        private void InitializePlaceholderCards()
        {
            if (placeholderCards == null)
            {
                placeholderCards = new ObservableCollection<object>();
            }

            placeholderCards.Clear();
            for (int i = 0; i < 5; i++)
            {
                placeholderCards.Add(new object());
            }
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            Window.Current.SizeChanged -= Window_SizeChanged;
            Window.Current.SizeChanged += Window_SizeChanged;
            Window.Current.VisibilityChanged -= Window_VisibilityChanged;
            Window.Current.VisibilityChanged += Window_VisibilityChanged;
            NetworkState.Changed -= RetryEmptyFeedNow;
            NetworkState.Changed += RetryEmptyFeedNow;
            UpdateResponsiveCardLayouts();
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            RememberSeenCards();
            ++_homeFeedGeneration;
            isLoadingMore = false;
            Window.Current.SizeChanged -= Window_SizeChanged;
            Window.Current.VisibilityChanged -= Window_VisibilityChanged;
            NetworkState.Changed -= RetryEmptyFeedNow;
        }

        private void Window_SizeChanged(object sender, Windows.UI.Core.WindowSizeChangedEventArgs e)
        {
            UpdateResponsiveCardLayouts();
        }

        private void CardsItemsControl_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!ResponsiveLayout.WidthChanged(e)) return;
            UpdateResponsiveCardLayouts();
        }

        // Card thumbnails are decoded at the card's on-screen width, not the source's native
        // 1280x720. In this non-virtualizing list every card stays alive, and decoding dozens of
        // full-size maxres frames at once overran the image pipeline — which showed up as cards
        // wearing each other's thumbnails while scrolling. Assigning the source per-item here
        // (rather than a Source binding to a get-only property) keeps it tied to the right item.
        private void CardThumbnail_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            var image = sender as Image;
            if (image == null)
            {
                return;
            }

            var item = image.DataContext as VideoCardItem;
            if (item == null || string.IsNullOrWhiteSpace(item.LargeThumbnailUrl))
            {
                image.Source = null;
                return;
            }

            VideoThumbnailController.Assign(image, item.VideoId, item.ThumbnailUrl, 360);
        }

        private void ChannelIcon_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            var image = sender as Image;
            var item = args.NewValue as VideoCardItem;
            ChannelIconController.Assign(image, item == null ? string.Empty : item.ChannelThumbnailUrl);
        }

        private void ChannelIcon_Loaded(object sender, RoutedEventArgs e)
        {
            var image = sender as Image;
            var item = image == null ? null : image.DataContext as VideoCardItem;
            ChannelIconController.Assign(image, item == null ? string.Empty : item.ChannelThumbnailUrl);
        }

        private void VideoThumbnailHost_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            var host = sender as FrameworkElement;
            if (host == null)
            {
                return;
            }

            var width = e.NewSize.Width;
            if (width <= 0 || double.IsNaN(width) || double.IsInfinity(width))
            {
                return;
            }

            var targetHeight = System.Math.Round(width / VideoThumbnailAspectRatio);
            if (double.IsNaN(host.Height) || System.Math.Abs(host.Height - targetHeight) > 0.5)
            {
                host.Height = targetHeight;
            }
        }

        private void PlaceholderCardHost_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            var host = sender as FrameworkElement;
            ApplyResponsiveCardMargin(host);
            UpdatePlaceholderCardHostHeight(host);
        }

        private void PlaceholderCard_ImageOpened(object sender, RoutedEventArgs e)
        {
            var image = sender as Image;
            if (image == null)
            {
                return;
            }

            UpdatePlaceholderCardHostHeight(image.Parent as FrameworkElement);
        }

        private void UpdatePlaceholderCardHostHeight(FrameworkElement host)
        {
            if (host == null)
            {
                return;
            }

            var width = host.ActualWidth;
            if (width <= 0 || double.IsNaN(width) || double.IsInfinity(width))
            {
                return;
            }

            var image = FindDescendant<Image>(host);
            var bitmap = image != null ? image.Source as BitmapImage : null;
            var aspect = 0.82;

            if (bitmap != null && bitmap.PixelWidth > 0 && bitmap.PixelHeight > 0)
            {
                aspect = (double)bitmap.PixelHeight / bitmap.PixelWidth;
            }

            var targetHeight = System.Math.Round(width * aspect);
            if (double.IsNaN(host.Height) || System.Math.Abs(host.Height - targetHeight) > 0.5)
            {
                host.Height = targetHeight;
            }
        }

        private void ResponsiveCard_Loaded(object sender, RoutedEventArgs e)
        {
            ApplyResponsiveCardMargin(sender as FrameworkElement);
        }

        private void ResponsiveCard_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!ResponsiveLayout.WidthChanged(e)) return;
            ApplyResponsiveCardMargin(sender as FrameworkElement);
        }

        private void ApplyResponsiveCardMargin(FrameworkElement element)
        {
            if (element == null)
            {
                return;
            }

            var targetMargin = IsPortraitOrientation()
                ? PortraitCardMargin
                : LandscapeCardMargin;

            if (Math.Abs(element.Margin.Left - targetMargin.Left) > 0.5 ||
                Math.Abs(element.Margin.Top - targetMargin.Top) > 0.5 ||
                Math.Abs(element.Margin.Right - targetMargin.Right) > 0.5 ||
                Math.Abs(element.Margin.Bottom - targetMargin.Bottom) > 0.5)
            {
                element.Margin = targetMargin;
            }

            VideoCardController.ApplyResponsiveLayout(element, IsPortraitOrientation());
        }

        private void UpdateResponsiveCardMargins(DependencyObject root)
        {
            if (root == null)
            {
                return;
            }

            var element = root as FrameworkElement;
            if (element != null && IsResponsiveCardElement(element))
            {
                ApplyResponsiveCardMargin(element);
                return;
            }

            int childCount = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < childCount; i++)
            {
                UpdateResponsiveCardMargins(VisualTreeHelper.GetChild(root, i));
            }
        }

        private static bool IsResponsiveCardElement(FrameworkElement element)
        {
            if (element == null)
            {
                return false;
            }

            if (element is Button)
            {
                return true;
            }

            return string.Equals(element.Tag as string, ResponsiveCardTag, StringComparison.Ordinal);
        }

        private static bool IsPortraitOrientation()
        {
            return Window.Current.Bounds.Height > Window.Current.Bounds.Width;
        }

        private void UpdateResponsiveCardLayouts()
        {
            bool isPortrait = IsPortraitOrientation();
            ResponsiveLayout.ShowInRegularLayout(
                CategoriesHost,
                !ResponsiveLayout.IsCompactLandscape);

            SetItemsControlPadding(RecommendationsTopList, isPortrait, new Thickness(0, 8, 0, 0));
            SetItemsControlPadding(RecommendationsList, isPortrait, new Thickness(8, 0, 8, 16));
            SetItemsControlPadding(SkeletonCardsList, isPortrait, new Thickness(8, 8, 8, 16));
            SetItemsControlPadding(InlineSkeletonCardsList, isPortrait, new Thickness(8, 8, 8, 16));

            double baseWidth = GetItemsControlContentWidth(RecommendationsList, Window.Current.Bounds.Width);
            var itemWidth = isPortrait
                ? System.Math.Max(0, baseWidth)
                : DefaultCardWidth;
            var maxColumns = isPortrait ? 1 : 3;

            UpdateItemsWrapGrid(RecommendationsTopList, itemWidth, maxColumns);
            UpdateItemsWrapGrid(RecommendationsList, itemWidth, maxColumns);
            UpdateItemsWrapGrid(SkeletonCardsList, itemWidth, maxColumns);
            UpdateItemsWrapGrid(InlineSkeletonCardsList, itemWidth, maxColumns);
            UpdateResponsiveCardMargins(RecommendationsTopList);
            UpdateResponsiveCardMargins(RecommendationsList);
            UpdateResponsiveCardMargins(SkeletonCardsList);
            UpdateResponsiveCardMargins(InlineSkeletonCardsList);
        }

        private static void SetItemsControlPadding(Control control, bool isPortrait, Thickness landscapePadding)
        {
            if (control == null)
            {
                return;
            }

            control.Padding = isPortrait
                ? new Thickness(0, landscapePadding.Top, 0, landscapePadding.Bottom)
                : landscapePadding;
        }

        private static double GetItemsControlContentWidth(Control control, double fallbackWidth)
        {
            double width = control != null && control.ActualWidth > 0
                ? control.ActualWidth
                : fallbackWidth;

            if (control != null)
            {
                width -= control.Padding.Left + control.Padding.Right;
            }

            if (width <= 0 || double.IsNaN(width) || double.IsInfinity(width))
            {
                width = fallbackWidth;
            }

            return System.Math.Max(0, width);
        }

        private static void UpdateItemsWrapGrid(DependencyObject root, double itemWidth, int maxColumns)
        {
            if (root == null)
            {
                return;
            }

            var wrapGrid = FindDescendant<ItemsWrapGrid>(root);
            if (wrapGrid != null)
            {
                wrapGrid.ItemWidth = itemWidth;
                wrapGrid.MaximumRowsOrColumns = maxColumns;
                return;
            }

            var plainGrid = FindDescendant<VariableSizedWrapGrid>(root);
            if (plainGrid != null)
            {
                plainGrid.ItemWidth = itemWidth;
                plainGrid.MaximumRowsOrColumns = maxColumns;
            }
        }

        private static T FindDescendant<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null)
            {
                return null;
            }

            int childCount = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < childCount; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                var typedChild = child as T;
                if (typedChild != null)
                {
                    return typedChild;
                }

                var descendant = FindDescendant<T>(child);
                if (descendant != null)
                {
                    return descendant;
                }
            }

            return null;
        }

    }
}
