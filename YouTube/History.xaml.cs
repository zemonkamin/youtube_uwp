using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using YouTube.Innertube;

using Windows.UI.Xaml.Shapes;

namespace YouTube
{
    public sealed partial class History : Page
    {
        private static int PageSize
        {
            get { return ResponsiveLayout.IsPhoneDevice ? 14 : 32; }
        }
        private const double LoadMoreDistance = 420.0;

        private readonly ObservableCollection<HistoryDateSectionViewModel> _sections = new ObservableCollection<HistoryDateSectionViewModel>();
        // The sections as the list shows them: date, row of shorts, videos.
        private readonly ObservableCollection<object> _rows = new ObservableCollection<object>();
        private ScrollViewer _scroller;
        private readonly HashSet<string> _seenVideoIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _consumedCursors = new HashSet<string>(StringComparer.Ordinal);
        private Frame _frame;
        private string _refreshToken = string.Empty;
        private string _continuationToken = string.Empty;
        private bool _isLoading;
        private bool _hasMore = true;
        private bool _isActive;
        private bool _hasLoaded;
        private int _loadGeneration;
        private int _historyVersion = -1;
        private bool _historyRefreshPending;
        private string _accountKey = string.Empty;

        // What the page can be opened with.
        internal const string ShortsOnly = "shorts";
        private const string ManageHistoryUrl = "https://myactivity.google.com/product/youtube";
        private const int ShortsFilterIndex = 2;
        // The TV sign-in answers without filters, so the page sorts out these itself.
        private static readonly string[] OwnFilterKeys = { "CategoryAll", "KindVideos", "ChipShorts" };

        private readonly List<HistoryFilter> _filters = new List<HistoryFilter>();
        private int _filterIndex;
        private string _query = string.Empty;
        private bool _opensWithShorts;

        public History()
        {
            InitializeComponent();
            TitleBar.Title = Localization.GetString("WatchHistoryTitle");
            TitleBar.ShowTitleWhenScrolled(HistoryList);
            SearchBox.PlaceholderText = Localization.GetString("SearchHistory");
            var more = PageTitleBar.CreateButton("More", "MoreOptions");
            more.Click += (s, e) => new ActionSheet().Add("History", Localization.GetString("ManageHistory"),
                async () => await Windows.System.Launcher.LaunchUriAsync(new Uri(ManageHistoryUrl))).Show();
            more.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
            more.RenderTransform = new RotateTransform { Angle = 90 };
            TitleBar.Actions.Children.Add(more);
            _frame = Window.Current.Content as Frame;
            HistoryList.ItemsSource = _rows;
            TabPageCache.Keep(this);
            Loaded += History_Loaded;
            SizeChanged += History_SizeChanged;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _isActive = true;
            var generation = ++_loadGeneration;

            if (tabbar != null)
                tabbar.SetActiveTab(Tabbar.ActiveTab.None);

            var currentView = SystemNavigationManager.GetForCurrentView();
            currentView.AppViewBackButtonVisibility = _frame != null && _frame.CanGoBack
                ? AppViewBackButtonVisibility.Visible
                : AppViewBackButtonVisibility.Collapsed;
            currentView.BackRequested -= OnBackRequested;
            currentView.BackRequested += OnBackRequested;

            await WebAccountSession.InitializeAsync();
            if (!_isActive || generation != _loadGeneration) return;
            Config.LoadUserToken();
            _refreshToken = Config.UserToken;

            var owner = PlaybackResolver.AccountKey;
            if (_accountKey != owner)
            {
                _accountKey = owner;
                ResetHistory();
            }

            if (e.NavigationMode != NavigationMode.Back && (_query.Length > 0 || _filterIndex > 0))
            {
                SearchBox.Text = string.Empty;
                _query = string.Empty;
                _filterIndex = 0;
                ResetHistory();
            }
            _opensWithShorts = e.NavigationMode != NavigationMode.Back && Equals(e.Parameter, ShortsOnly);
            TabPageCache.HistoryChanged -= WatchHistory_Changed;
            TabPageCache.HistoryChanged += WatchHistory_Changed;

            // Returning from a watched video keeps the older pages and scroll position.
            if (e.NavigationMode == NavigationMode.Back && _hasLoaded)
            {
                if (_historyVersion != TabPageCache.HistoryVersion) await LoadMoreAsync(true);
                else await LoadMoreIfNeededAsync();
                return;
            }

            await LoadInitialAsync();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            _isActive = false;
            TabPageCache.HistoryChanged -= WatchHistory_Changed;
            _historyRefreshPending = false;
            _loadGeneration++;
            _isLoading = false;
            ShowInitialLoading(false);
            ShowBottomLoading(false);
            SystemNavigationManager.GetForCurrentView().BackRequested -= OnBackRequested;
        }

        private void WatchHistory_Changed(object sender, EventArgs e)
        {
            try
            {
                var ignored = Dispatcher.RunAsync(CoreDispatcherPriority.Low, async () =>
                {
                    if (!_isActive || _accountKey != PlaybackResolver.AccountKey || _historyVersion == TabPageCache.HistoryVersion) return;
                    if (_isLoading) { _historyRefreshPending = true; return; }
                    await LoadMoreAsync(true);
                });
            }
            catch { }
        }

        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            if (e.Handled) return;
            if (_frame != null && _frame.CanGoBack)
            {
                e.Handled = true;
                _frame.GoBack();
            }
        }

        private async Task LoadInitialAsync()
        {
            if (string.IsNullOrWhiteSpace(_refreshToken) && !WebAccountSession.IsSignedIn)
            {
                ResetHistory();
                EmptyText.Text = Localization.GetString("HistorySignIn");
                EmptyText.Visibility = Visibility.Visible;
                return;
            }

            var generation = _loadGeneration;
            EmptyText.Visibility = Visibility.Collapsed;
            ShowInitialLoading(_sections.Count == 0);
            try
            {
                await LoadMoreAsync(true);
            }
            finally
            {
                if (generation == _loadGeneration) ShowInitialLoading(false);
            }
            if (_opensWithShorts && generation == _loadGeneration && FilterChips.Children.Count > ShortsFilterIndex)
            {
                _opensWithShorts = false;
                await ChooseFilterAsync(ShortsFilterIndex);
            }
        }

        // --- Filters and search

        private void ShowFilters(List<HistoryFilter> filters)
        {
            // Only the unfiltered page lists every filter.
            if (FilterChips.Children.Count > 0 && (_filterIndex > 0 || _query.Length > 0)) return;
            if (filters.Count == 0)
                foreach (var key in OwnFilterKeys) filters.Add(new HistoryFilter { Title = Localization.GetString(key) });
            _filters.Clear();
            _filters.AddRange(filters);
            FilterChips.Children.Clear();
            for (var i = 0; i < _filters.Count; i++)
            {
                var index = i;
                var chip = PageChips.Create(_filters[i].Title);
                chip.Click += async (s, e) => await ChooseFilterAsync(index);
                FilterChips.Children.Add(chip);
            }
            PageChips.Select(FilterChips, _filterIndex);
        }

        private bool UsesOwnFilters { get { return !WebAccountSession.IsSignedIn; } }

        private async Task ChooseFilterAsync(int index)
        {
            if (index == _filterIndex) return;
            _filterIndex = index;
            PageChips.Select(FilterChips, index);
            if (UsesOwnFilters)
            {
                ShowRows();
                await LoadMoreIfNeededAsync();
            }
            else await ReloadAsync();
        }

        private async Task SearchAsync(string query)
        {
            if (query == _query) return;
            _query = query;
            if (UsesOwnFilters)
            {
                ShowRows();
                await LoadMoreIfNeededAsync();
                return;
            }
            // YouTube searches the whole history, so a chip would not mean anything there.
            _filterIndex = 0;
            PageChips.Select(FilterChips, 0);
            await ReloadAsync();
        }

        private async Task ReloadAsync()
        {
            _loadGeneration++;
            _isLoading = false;
            ResetHistory();
            await LoadInitialAsync();
        }

        private async void SearchBox_KeyDown(object sender, Windows.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            HistoryList.Focus(FocusState.Programmatic);
            await SearchAsync(SearchBox.Text.Trim());
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ClearSearchButton.Visibility = SearchBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void ClearSearchButton_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.Text = string.Empty;
            await SearchAsync(string.Empty);
        }

        private bool Matches(VideoCardItem item, bool isShort)
        {
            if (!UsesOwnFilters) return true;
            if (_filterIndex > 0 && isShort != (_filterIndex == ShortsFilterIndex)) return false;
            return _query.Length == 0
                || (item.Title ?? string.Empty).IndexOf(_query, StringComparison.CurrentCultureIgnoreCase) >= 0
                || (item.ChannelTitle ?? string.Empty).IndexOf(_query, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        // --- Three dots

        // The menu of a watched video, used by the You page too.
        internal static ActionSheet CreateMenu(VideoCardItem item, Action removed, bool isShort = false)
        {
            var sheet = CardMenu.Create(item.VideoId, item.Title, isShort);
            var token = item.Feedback == null ? null : item.Feedback.RemoveFromHistoryToken;
            if (string.IsNullOrEmpty(token)) return sheet;
            return sheet.Add("Delete", Localization.GetString("RemoveFromHistory"), async () =>
            {
                var done = false;
                try { done = await Config.SendFeedbackAsync(token); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[History] Remove failed: " + ex.Message); }
                if (done) removed();
                Notice.Show(Localization.GetString(done ? "RemovedFromHistory" : "FeedbackFailed"));
            });
        }

        private void VideoMenuButton_Click(object sender, RoutedEventArgs e) { ShowMenu(sender, false); }

        private void ShortMenuButton_Click(object sender, RoutedEventArgs e) { ShowMenu(sender, true); }

        private void ShowMenu(object sender, bool isShort)
        {
            var item = (VideoCardItem)((FrameworkElement)sender).DataContext;
            CreateMenu(item, () =>
            {
                foreach (var section in _sections) (isShort ? section.Shorts : section.Videos).Remove(item);
                ShowRows();
            }, isShort).Show();
        }

        private void ResetHistory()
        {
            _sections.Clear();
            _rows.Clear();
            _seenVideoIds.Clear();
            _consumedCursors.Clear();
            _continuationToken = string.Empty;
            _hasMore = true;
            _hasLoaded = false;
        }

        private async Task LoadMoreAsync(bool refresh = false)
        {
            if (!_isActive || _isLoading || (!refresh && !_hasMore))
                return;

            var generation = _loadGeneration;
            var owner = _accountKey;
            var historyVersion = TabPageCache.HistoryVersion;
            _isLoading = true;
            ShowBottomLoading(_sections.Count > 0);

            try
            {
                do
                {
                    var cursor = refresh ? string.Empty : _continuationToken;
                    var result = await Config.GetHistoryFeedPageAsync(_refreshToken, cursor, PageSize,
                        _filterIndex > 0 && _filterIndex < _filters.Count ? _filters[_filterIndex].Params : null, _query);
                    if (!_isActive || generation != _loadGeneration || owner != PlaybackResolver.AccountKey) return;
                    if (result == null) throw new InvalidOperationException("History response unavailable.");

                    // Refresh the head without discarding older pages or their continuation.
                    // Only a new/empty account snapshot needs its paging state initialized.
                    if (cursor.Length == 0) ShowFilters(result.Filters);
                    var keepOlderPages = refresh && _hasLoaded && _seenVideoIds.Count > 0;
                    if (refresh && !keepOlderPages) ResetHistory();
                    refresh = false;
                    MergeHistoryResult(result, keepOlderPages);
                    if (cursor.Length == 0) _historyVersion = historyVersion;
                    _hasLoaded = true;
                    if (!keepOlderPages)
                    {
                        _consumedCursors.Add(cursor);
                        _continuationToken = result.ContinuationToken ?? string.Empty;
                        _hasMore = !string.IsNullOrWhiteSpace(_continuationToken)
                            && !_consumedCursors.Contains(_continuationToken);
                    }
                    EmptyText.Text = Localization.GetString("NoHistoryYet");
                    EmptyText.Visibility = _sections.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

                    // Short/empty pages also need their continuation consumed. Let XAML arrange
                    // the appended items before checking whether the viewport is filled.
                    await Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => HistoryList.UpdateLayout());
                    if (!_isActive || generation != _loadGeneration) return;
                } while (_hasMore && IsNearHistoryBottom());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[History] LoadMore error: " + ex.Message);
                if (_isActive && generation == _loadGeneration && _sections.Count == 0)
                {
                    EmptyText.Text = Localization.GetString("HistoryLoadFailed");
                    EmptyText.Visibility = Visibility.Visible;
                }
            }
            finally
            {
                if (generation == _loadGeneration)
                {
                    ShowBottomLoading(false);
                    _isLoading = false;
                    if (_historyRefreshPending && _isActive)
                    {
                        _historyRefreshPending = false;
                        if (_historyVersion != TabPageCache.HistoryVersion)
                        {
                            var ignored = LoadMoreAsync(true);
                        }
                    }
                }
            }
        }

        private void MergeHistoryResult(HistoryFeedPage result, bool prepend = false)
        {
            if (result.Groups == null)
                return;
            var refreshed = prepend ? new HashSet<string>(StringComparer.Ordinal) : null;

            for (var groupIndex = 0; groupIndex < result.Groups.Count; groupIndex++)
            {
                var group = result.Groups[prepend ? result.Groups.Count - 1 - groupIndex : groupIndex];
                if (group == null ||
                    ((group.Videos == null || group.Videos.Count == 0) &&
                     (group.Shorts == null || group.Shorts.Count == 0)))
                    continue;

                var title = string.IsNullOrWhiteSpace(group.DateTitle) ? Localization.GetString("Older") : group.DateTitle;
                var target = GetOrCreateSection(title, prepend);

                if (group.Shorts != null)
                {
                    var pendingShorts = new List<VideoCardItem>();
                    foreach (var shortVideo in group.Shorts)
                    {
                        if (shortVideo == null || string.IsNullOrWhiteSpace(shortVideo.VideoId))
                            continue;

                        if (prepend && !refreshed.Add(shortVideo.VideoId)) continue;
                        if (_seenVideoIds.Contains(shortVideo.VideoId))
                        {
                            if (!prepend) continue;
                            RemoveKnownHistoryItem(shortVideo.VideoId);
                        }

                        _seenVideoIds.Add(shortVideo.VideoId);
                        pendingShorts.Add(shortVideo);
                    }
                    AddHistoryItems(target.Shorts, pendingShorts, prepend);
                }

                if (group.Videos != null)
                {
                    var pendingVideos = new List<VideoCardItem>();
                    foreach (var video in group.Videos)
                    {
                        if (video == null || string.IsNullOrWhiteSpace(video.VideoId))
                            continue;

                        if (prepend && !refreshed.Add(video.VideoId)) continue;
                        if (_seenVideoIds.Contains(video.VideoId))
                        {
                            if (!prepend) continue;
                            RemoveKnownHistoryItem(video.VideoId);
                        }

                        _seenVideoIds.Add(video.VideoId);
                        pendingVideos.Add(video);
                    }
                    AddHistoryItems(target.Videos, pendingVideos, prepend);
                }
            }

            for (var i = _sections.Count - 1; i >= 0; i--)
            {
                if (_sections[i].Videos.Count == 0 && _sections[i].Shorts.Count == 0)
                    _sections.RemoveAt(i);
            }
            ShowRows();
        }

        private void RemoveKnownHistoryItem(string videoId)
        {
            foreach (var section in _sections)
            {
                for (var i = section.Videos.Count - 1; i >= 0; i--)
                    if (section.Videos[i].VideoId == videoId) section.Videos.RemoveAt(i);
                for (var i = section.Shorts.Count - 1; i >= 0; i--)
                    if (section.Shorts[i].VideoId == videoId) section.Shorts.RemoveAt(i);
            }
            _seenVideoIds.Remove(videoId);
        }

        // Only the rows between the unchanged first and last ones are replaced.
        private void ShowRows()
        {
            var rows = new List<object>();
            foreach (var section in _sections)
            {
                var shorts = section.Shorts.Any(item => Matches(item, true));
                var videos = section.Videos.Where(item => Matches(item, false)).ToList();
                if (section.DateTitleVisibility == Visibility.Visible && (shorts || videos.Count > 0)) rows.Add(section);
                if (shorts) rows.Add(section.ShortsRow);
                rows.AddRange(videos);
            }

            var first = 0;
            while (first < rows.Count && first < _rows.Count && ReferenceEquals(rows[first], _rows[first])) first++;
            var last = 0;
            while (last < rows.Count - first && last < _rows.Count - first
                && ReferenceEquals(rows[rows.Count - 1 - last], _rows[_rows.Count - 1 - last])) last++;

            for (var i = _rows.Count - last - 1; i >= first; i--) _rows.RemoveAt(i);
            for (var i = first; i < rows.Count - last; i++) _rows.Insert(i, rows[i]);
        }

        private static void AddHistoryItems(ObservableCollection<VideoCardItem> target,
            List<VideoCardItem> items, bool prepend)
        {
            if (prepend)
            {
                for (var i = items.Count - 1; i >= 0; i--) target.Insert(0, items[i]);
            }
            else
            {
                foreach (var item in items) target.Add(item);
            }
        }

        private HistoryDateSectionViewModel GetOrCreateSection(string title, bool prepend)
        {
            for (var i = 0; i < _sections.Count; i++)
            {
                if (string.Equals(_sections[i].DateTitle, title, StringComparison.OrdinalIgnoreCase))
                    return _sections[i];
            }

            var section = new HistoryDateSectionViewModel
            {
                DateTitle = title,
                DateTitleVisibility = string.Equals(
                    title,
                    Localization.GetString("Older"),
                    StringComparison.OrdinalIgnoreCase)
                    ? Visibility.Collapsed
                    : Visibility.Visible
            };
            if (prepend) _sections.Insert(0, section);
            else _sections.Add(section);
            return section;
        }

        private static ScrollViewer FindScroller(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                var scroller = child as ScrollViewer ?? FindScroller(child);
                if (scroller != null) return scroller;
            }
            return null;
        }

        private async void HistoryScroll_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            if (!e.IsIntermediate) await LoadMoreIfNeededAsync();
        }

        private bool IsNearHistoryBottom()
        {
            return _scroller != null && _scroller.ViewportHeight > 0
                && _scroller.ScrollableHeight - _scroller.VerticalOffset <= LoadMoreDistance;
        }

        private async Task LoadMoreIfNeededAsync()
        {
            if (_isActive && _hasLoaded && !_isLoading && _hasMore && IsNearHistoryBottom())
                await LoadMoreAsync();
        }

        private async void History_Loaded(object sender, RoutedEventArgs e)
        {
            if (_scroller == null)
            {
                _scroller = FindScroller(HistoryList);
                if (_scroller != null) _scroller.ViewChanged += HistoryScroll_ViewChanged;
            }
            await LoadMoreIfNeededAsync();
        }

        private async void History_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            await LoadMoreIfNeededAsync();
        }

        private void HistoryThumbnail_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            var image = sender as Image;
            var item = args.NewValue as VideoCardItem;
            if (image == null || item == null)
                return;

            VideoThumbnailController.Assign(image, item.VideoId, item.ThumbnailUrl, 180);
        }

        private void ShortThumbnail_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            var item = args.NewValue as VideoCardItem;
            if (item != null)
                ThumbnailImageLoader.AssignCandidates((Image)sender, ShortsGrid.GetPictures(item.VideoId, item.ThumbnailUrl), 240);
        }

        private void VideoCard_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var item = button != null ? button.DataContext as VideoCardItem : null;

            if (item != null && !string.IsNullOrWhiteSpace(item.VideoId) && _frame != null)
                _frame.Navigate(typeof(Video), item.VideoId);
        }

        private void ShortCard_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var item = button != null ? button.DataContext as VideoCardItem : null;

            if (item != null && !string.IsNullOrWhiteSpace(item.VideoId) && _frame != null)
                _frame.Navigate(typeof(Shorts), item.VideoId);
        }

        private void ShowInitialLoading(bool isLoading)
        {
            if (LoadingOverlay != null)
                LoadingOverlay.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;

            if (LoadingRing != null)
                LoadingRing.IsActive = isLoading;
        }

        private void ShowBottomLoading(bool isLoading)
        {
            if (BottomLoadingPanel != null)
                BottomLoadingPanel.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;

            if (BottomLoadingRing != null)
                BottomLoadingRing.IsActive = isLoading;
        }
    }

    public sealed class HistoryDateSectionViewModel
    {
        public string DateTitle { get; set; }
        public Visibility DateTitleVisibility { get; set; }
        public ObservableCollection<VideoCardItem> Videos { get; private set; }
        public ObservableCollection<VideoCardItem> Shorts { get; private set; }
        public HistoryShortsRow ShortsRow { get; private set; }

        public HistoryDateSectionViewModel()
        {
            DateTitleVisibility = Visibility.Visible;
            Videos = new ObservableCollection<VideoCardItem>();
            Shorts = new ObservableCollection<VideoCardItem>();
            ShortsRow = new HistoryShortsRow { Shorts = Shorts };
        }
    }

    public sealed class HistoryShortsRow
    {
        public ObservableCollection<VideoCardItem> Shorts { get; set; }
    }

    public sealed class HistoryRowTemplateSelector : DataTemplateSelector
    {
        public DataTemplate DateTemplate { get; set; }
        public DataTemplate ShortsTemplate { get; set; }
        public DataTemplate VideoTemplate { get; set; }

        protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
        {
            return item is HistoryDateSectionViewModel ? DateTemplate
                : item is HistoryShortsRow ? ShortsTemplate : VideoTemplate;
        }
    }
}
