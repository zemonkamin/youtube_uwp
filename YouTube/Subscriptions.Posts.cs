using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using YouTube.Innertube;

namespace YouTube
{
    // The "Posts" chip: what the subscribed channels wrote lately.
    public sealed partial class Subscriptions
    {
        private const int PostChannelsPerPage = 16;
        private const double PostsMaxAgeDays = 60;

        private readonly FastObservableCollection<PostItem> _posts = new FastObservableCollection<PostItem>();
        private List<string> _postChannels;
        private int _nextPostChannel;
        private bool _isLoadingPosts;
        // Changes when the list starts again; an answer for the old one is dropped.
        private int _postsVersion;

        private async Task RefreshFeedAsync()
        {
            InnertubeRequestCoordinator.InvalidateAll();
            Config.ForgetPosts();
            ClearPosts();
            _refreshChannels = true;
            if (_filter == FeedFilter.Posts) await LoadMorePostsAsync();
            else
            {
                await LoadSubscriptionsAsync();
                await FillFilteredListAsync();
            }
        }

        private void ClearPosts()
        {
            _postsVersion++;
            _isLoadingPosts = false;
            _postChannels = null;
            _nextPostChannel = 0;
            _posts.Clear();
        }

        private async Task LoadMorePostsAsync()
        {
            if (_isLoadingPosts) return;
            var version = _postsVersion;
            _isLoadingPosts = true;
            ShowBottomLoadingIndicator();
            try
            {
                if (_postChannels == null)
                {
                    var subscribed = await Config.GetAllSubscriptionsAsync();
                    if (version != _postsVersion) return;
                    // The channels with the latest videos are the ones most likely to have written.
                    _postChannels = _feed.Select(v => v.ChannelId)
                        .Concat(subscribed.Select(c => c.ChannelId))
                        .Where(id => !string.IsNullOrEmpty(id)).Distinct().ToList();
                }

                // Many channels never post, so one page of channels can bring nothing.
                var added = 0;
                while (added < 4 && _nextPostChannel < _postChannels.Count)
                {
                    var channels = _postChannels.Skip(_nextPostChannel).Take(PostChannelsPerPage).ToList();
                    _nextPostChannel += channels.Count;
                    var posts = await Config.GetRecentPostsAsync(channels, PostsMaxAgeDays, 3, CancellationToken.None);
                    if (version != _postsVersion) return;
                    added += posts.Count;
                    await TabPageCache.AddGraduallyAsync(_posts, posts, Dispatcher, () => version == _postsVersion);
                    if (version != _postsVersion) return;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Subscriptions] Posts failed: " + ex.Message);
            }
            finally
            {
                if (version == _postsVersion)
                {
                    _isLoadingPosts = false;
                    HideBottomLoadingIndicator();
                }
            }
        }
    }
}
