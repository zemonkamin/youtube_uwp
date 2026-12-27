using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace YouTube
{
    // The shelf of posts between the first cards of Home and the others, and the memory of which
    // cards were on the screen.
    public sealed partial class Home
    {
        private static int ShortsShelfCount { get { return ResponsiveLayout.IsPhoneDevice ? 4 : 6; } }
        private const int PostsShelfDelayMs = 3000;
        private const double PostsShelfMaxAgeDays = 14;
        private const string SeenCardsSetting = "home_seen_videos";
        private const int MaxSeenCards = 300;

        private readonly FastObservableCollection<VideoCardItem> _topVideos = new FastObservableCollection<VideoCardItem>();
        private readonly FastObservableCollection<VideoCardItem> _otherVideos = new FastObservableCollection<VideoCardItem>();
        private int _seenCards;

        // A whole row in every layout: one column upright, up to three otherwise.
        private static int TopVideoCount
        {
            get { return ResponsiveLayout.IsPhoneDevice ? 3 : 6; }
        }

        private void InitializeFeedLists()
        {
            RecommendationsTopList.ItemsSource = _topVideos;
            RecommendationsList.ItemsSource = _otherVideos;
            recommendationVideos.CollectionChanged += SplitFeed;
            ShortsShelf.ItemClick += item => Frame.Navigate(typeof(Shorts), item.VideoId);
            ShortsShelf.MenuExtra = AddShortFeedback;
        }

        // The page works with one list. These two only show it.
        private void SplitFeed(object sender, NotifyCollectionChangedEventArgs e)
        {
            var top = TopVideoCount;
            if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems.Count == 1)
            {
                var index = e.NewStartingIndex;
                var card = (VideoCardItem)e.NewItems[0];
                if (index >= top)
                {
                    _otherVideos.Insert(index - top, card);
                    return;
                }
                _topVideos.Insert(index, card);
                if (_topVideos.Count <= top) return;
                _otherVideos.Insert(0, _topVideos[top]);
                _topVideos.RemoveAt(top);
            }
            else if (e.Action == NotifyCollectionChangedAction.Remove && e.OldItems.Count == 1)
            {
                var index = e.OldStartingIndex;
                if (index >= top)
                {
                    _otherVideos.RemoveAt(index - top);
                    return;
                }
                _topVideos.RemoveAt(index);
                if (_otherVideos.Count == 0) return;
                _topVideos.Add(_otherVideos[0]);
                _otherVideos.RemoveAt(0);
            }
            else
            {
                _seenCards = 0;
                _topVideos.Clear();
                _otherVideos.Clear();
                _topVideos.AddRange(recommendationVideos.Take(top));
                _otherVideos.AddRange(recommendationVideos.Skip(top));
            }
        }

        private void ShowShortsShelf(Config.HomeRecommendationsPage page)
        {
            var shorts = page == null || !ShortsFeatureController.IsEnabled()
                ? new List<ShortsVideoItem>()
                : page.Shorts.Take(ShortsShelfCount).ToList();
            ShortsShelf.SetItems(shorts);
            ShortsShelf.Visibility = shorts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void LoadPostsShelf(int generation)
        {
            // The cards and their pictures come first.
            await Task.Delay(PostsShelfDelayMs);
            if (generation != _homeFeedGeneration) return;
            RememberSeenCards();
            try
            {
                var channels = recommendationVideos.Select(v => v.ChannelId)
                    .Where(id => !string.IsNullOrEmpty(id) && id.StartsWith("UC", StringComparison.Ordinal))
                    .Distinct().Take(ResponsiveLayout.IsPhoneDevice ? 10 : 16).ToList();
                var posts = await Config.GetRecentPostsAsync(channels, PostsShelfMaxAgeDays, 2, CancellationToken.None);
                System.Diagnostics.Debug.WriteLine("[Home] Posts: " + posts.Count + " from " + channels.Count + " channels");
                if (generation != _homeFeedGeneration) return;
                PostsShelfList.ItemsSource = posts;
                PostsShelf.Visibility = posts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Home] Posts failed: " + ex.Message);
            }
        }

        // YouTube's own apps report every card they show, so a reload starts with others. This app
        // reports nothing and would get the same first cards again and again.
        private void RememberSeenCards()
        {
            if (recommendationVideos.Count == 0 || (selectedCategory != null && !selectedCategory.IsAll)) return;
            var seen = CountSeenCards();
            if (seen <= _seenCards) return;

            var ids = ReadSeenCards();
            for (var i = _seenCards; i < seen; i++)
            {
                ids.Remove(recommendationVideos[i].VideoId);
                ids.Add(recommendationVideos[i].VideoId);
            }
            _seenCards = seen;
            ApplicationData.Current.LocalSettings.Values[SeenCardsSetting] =
                string.Join(",", ids.Skip(Math.Max(0, ids.Count - MaxSeenCards)));
        }

        private static List<string> ReadSeenCards()
        {
            var saved = ApplicationData.Current.LocalSettings.Values[SeenCardsSetting] as string;
            return (saved ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        private int CountSeenCards()
        {
            var columns = IsPortraitOrientation() ? 1 : 3;
            var seen = 0;
            foreach (var list in new[] { RecommendationsTopList, RecommendationsList })
            {
                var count = list.Items.Count;
                var panel = list.ItemsPanelRoot;
                if (count == 0 || panel == null || panel.ActualHeight <= 0) break;
                var top = panel.TransformToVisual(MainScrollViewer).TransformPoint(new Point(0, 0)).Y;
                var visible = MainScrollViewer.ActualHeight - tabbar.ActualHeight - top;
                if (visible <= 0) break;
                var rowHeight = panel.ActualHeight / Math.Ceiling((double)count / columns);
                // Half a card is enough to have seen it.
                seen += Math.Min(count, (int)(visible / rowHeight + 0.5) * columns);
            }
            return Math.Min(seen, recommendationVideos.Count);
        }

        private static List<VideoCardItem> MoveSeenCardsToEnd(List<VideoCardItem> videos)
        {
            if (videos == null) return null;
            var seen = new HashSet<string>(ReadSeenCards(), StringComparer.Ordinal);
            return videos.OrderBy(v => v != null && v.VideoId != null && seen.Contains(v.VideoId)).ToList();
        }
    }
}
