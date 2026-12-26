using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace YouTube
{
    // The chips above the list and the channel chosen in the row of channels.
    public sealed partial class Subscriptions
    {
        private enum FeedFilter { All, Today, Videos, Shorts, Live, Posts }

        private const int MinFilteredCards = 4;
        private const int MaxPagesPerFilter = 5;

        private readonly Dictionary<FeedFilter, Button> _chips = new Dictionary<FeedFilter, Button>();
        // Everything the feed brought; the list on the screen shows what the chip lets through.
        private readonly List<VideoCardItem> _feed = new List<VideoCardItem>();
        private readonly List<ShortsVideoItem> _shorts = new List<ShortsVideoItem>();
        private FeedFilter _filter;
        private SubscriptionChannel _selectedChannel;

        private void InitializeChips()
        {
            AddChip(FeedFilter.All, "CategoryAll");
            AddChip(FeedFilter.Today, "ChipToday");
            AddChip(FeedFilter.Videos, "ChipVideos");
            if (ShortsFeatureController.IsEnabled()) AddChip(FeedFilter.Shorts, "ChipShorts");
            AddChip(FeedFilter.Live, "ChipLive");
            AddChip(FeedFilter.Posts, "ChipPosts");
            AllChannelsButton.Content = Localization.GetString("AllChannels");
            OpenChannelButton.Content = Localization.GetString("VisitChannel");
            ShortsList.ItemClick += item => Frame.Navigate(typeof(Shorts), item.VideoId);
            ShowFilter(FeedFilter.All);
        }

        private void AddChip(FeedFilter filter, string textKey)
        {
            var chip = new Button
            {
                Style = (Style)Application.Current.Resources["CategoryChipButtonStyle"],
                Content = Localization.GetString(textKey),
                Margin = new Thickness(0, 0, 8, 0)
            };
            chip.Click += async (s, e) => await ChooseFilterAsync(filter);
            _chips[filter] = chip;
            FeedChips.Children.Add(chip);
        }

        private async Task ChooseFilterAsync(FeedFilter filter)
        {
            if (filter == _filter) return;
            ShowFilter(filter);
            if (filter == FeedFilter.Posts)
            {
                if (_posts.Count == 0) await LoadMorePostsAsync();
                return;
            }
            if (filter != FeedFilter.Shorts) ShowFeed();
            await FillFilteredListAsync();
        }

        private void ShowFeed()
        {
            ++_listVersion;
            subscriptionVideos.Clear();
            FillVideosAsync(_feed.Where(MatchesFilter).ToList());
        }

        private void ShowFilter(FeedFilter filter)
        {
            _filter = filter;
            PostsList.Visibility = filter == FeedFilter.Posts ? Visibility.Visible : Visibility.Collapsed;
            ShortsList.Visibility = filter == FeedFilter.Shorts ? Visibility.Visible : Visibility.Collapsed;
            VideosHost.Visibility = filter == FeedFilter.Posts || filter == FeedFilter.Shorts
                ? Visibility.Collapsed : Visibility.Visible;
            if (filter != FeedFilter.Posts || !_isLoadingPosts) HideBottomLoadingIndicator();
            foreach (var chip in _chips) PaintChip(chip.Value, chip.Key == filter);
        }

        private static void PaintChip(Button chip, bool selected)
        {
            chip.Background = App.GetThemeBrush(selected ? "PrimaryActionBackgroundBrush" : "AppSurfaceBrush");
            chip.Foreground = App.GetThemeBrush(selected ? "PrimaryActionForegroundBrush" : "AppPrimaryTextBrush");
        }

        private bool MatchesFilter(VideoCardItem video)
        {
            switch (_filter)
            {
                case FeedFilter.Today: return IsFromToday(video);
                case FeedFilter.Videos: return !CardBadge.IsLive(video.Duration);
                case FeedFilter.Live: return CardBadge.IsLive(video.Duration);
                default: return true;
            }
        }

        private static bool IsFromToday(VideoCardItem video)
        {
            return CardBadge.IsLive(video.Duration)
                || (!string.IsNullOrEmpty(video.PublishedText) && Config.EstimateAgeHours(video.PublishedText) < 24);
        }

        // A chip can let through so little of a page that there is nothing to scroll.
        private async Task FillFilteredListAsync()
        {
            var filter = _filter;
            for (var page = 0; page < MaxPagesPerFilter; page++)
            {
                if (filter != _filter || _subscriptionsReachedEnd || _selectedChannel != null) return;
                var count = filter == FeedFilter.Shorts ? _shorts.Count : _feed.Count(MatchesFilter);
                if (count >= MinFilteredCards) return;
                // The feed starts with the newest.
                if (filter == FeedFilter.Today && _feed.Count > 0 && !IsFromToday(_feed[_feed.Count - 1])) return;
                await Task.Delay(LoadMoreAttemptThrottleMs + 50);
                while (_isLoadingMore) await Task.Delay(100);
                if (filter != _filter) return;
                await LoadMoreSubscriptionsAsync();
            }
        }

        private void AddShorts(Config.SubscriptionsFeedPage page)
        {
            if (page == null || page.Shorts.Count == 0) return;
            var known = new HashSet<string>(_shorts.Select(s => s.VideoId));
            var added = page.Shorts.Where(s => known.Add(s.VideoId)).ToList();
            _shorts.AddRange(added);
            ShortsList.AddItems(added);
        }

        private void ClearFeed()
        {
            _feed.Clear();
            _shorts.Clear();
            ShortsList.SetItems(_shorts);
        }

        // As in the Android app: who published last comes first, then who has something new.
        private List<SubscriptionChannel> SortChannels(List<SubscriptionChannel> channels)
        {
            var order = new Dictionary<string, int>();
            foreach (var video in _feed)
                if (!string.IsNullOrEmpty(video.ChannelId) && !order.ContainsKey(video.ChannelId))
                    order[video.ChannelId] = order.Count;
            return channels.OrderByDescending(c => c.IsLive)
                .ThenBy(c => c.ChannelId != null && order.ContainsKey(c.ChannelId) ? order[c.ChannelId] : int.MaxValue)
                .ThenByDescending(c => c.HasNewContent).ToList();
        }

        private async void SubscriptionButton_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var channel = button == null ? null : button.Tag as SubscriptionChannel;
            if (channel == null || string.IsNullOrEmpty(channel.ChannelId)) return;
            if (ReferenceEquals(channel, _selectedChannel))
            {
                await LeaveChannelAsync();
                return;
            }
            SelectChannel(channel);
            ShowFilter(FeedFilter.All);
            await LoadChannelVideosAsync(channel);
        }

        private void SelectChannel(SubscriptionChannel channel)
        {
            if (_selectedChannel != null) _selectedChannel.IsSelected = false;
            _selectedChannel = channel;
            if (channel != null)
            {
                channel.IsSelected = true;
                channel.HasNewContent = false;
            }
            ChipsScroller.Visibility = channel == null ? Visibility.Visible : Visibility.Collapsed;
            OpenChannelButton.Visibility = channel == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private async Task LeaveChannelAsync()
        {
            SelectChannel(null);
            ShowFilter(FeedFilter.All);
            if (_feed.Count == 0)
            {
                await LoadSubscriptionsAsync();
                return;
            }
            _isGeneralFeedActive = true;
            _subscriptionsContinuationToken = _feedContinuationToken;
            _subscriptionsReachedEnd = string.IsNullOrWhiteSpace(_feedContinuationToken);
            ShowFeed();
        }

        private void OpenChannelButton_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedChannel != null) Frame.Navigate(typeof(Channel), _selectedChannel.ChannelId);
        }

        private void AllChannelsButton_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(AllSubscriptions));
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            SystemNavigationManager.GetForCurrentView().BackRequested -= SystemBackButton_BackRequested;
        }

        private async void SystemBackButton_BackRequested(object sender, BackRequestedEventArgs e)
        {
            if (e.Handled || _selectedChannel == null) return;
            e.Handled = true;
            await LeaveChannelAsync();
        }
    }
}
