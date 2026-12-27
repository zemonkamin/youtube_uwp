using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Data;

namespace YouTube
{
    // The comments of one video in one order. YouTube hands them out twenty at a time; the list
    // showing them asks for the next ones when it gets close to its end.
    public sealed class CommentFeed : ObservableCollection<CommentItem>, ISupportIncrementalLoading
    {
        private const int MaxFailures = 3;
        private readonly string _videoId;
        private CommentPage _last;
        private bool _loading;
        private int _failures;

        internal CommentFeed(string videoId, List<CommentItem> first)
        {
            _videoId = videoId;
            _last = first as CommentPage;
            if (first != null) foreach (var comment in first) Items.Add(comment);
        }

        public bool HasMoreItems
        {
            get { return _last != null && !string.IsNullOrEmpty(_last.Continuation) && _failures < MaxFailures; }
        }

        public bool IsLoading { get { return _loading; } }

        public Visibility LoadingVisibility
        {
            get { return _loading ? Visibility.Visible : Visibility.Collapsed; }
        }

        // Without a connection the list gives up after a few attempts; opening it again tries anew.
        internal void AllowRetry()
        {
            _failures = 0;
        }

        public IAsyncOperation<LoadMoreItemsResult> LoadMoreItemsAsync(uint count)
        {
            return AsyncInfo.Run(async cancel => new LoadMoreItemsResult { Count = await LoadMoreAsync() });
        }

        internal async Task<uint> LoadMoreAsync()
        {
            if (_loading || !HasMoreItems) return 0;
            SetLoading(true);
            uint added = 0;
            try
            {
                var previous = _last;
                var page = await Task.Run(() => global::Config.GetNextCommentsAsync(_videoId, previous));
                if (page.Failed)
                {
                    _failures++;
                    if (HasMoreItems) await Task.Delay(1500);
                    return 0;
                }
                _failures = 0;
                if (page.Continuation == previous.Continuation) page.Continuation = string.Empty;
                _last = page;
                foreach (var comment in page)
                {
                    if (this.Any(shown => shown.IsSameComment(comment))) continue;
                    Add(comment);
                    added++;
                }
                System.Diagnostics.Debug.WriteLine("[Comments] Next page: +" + added + ", shown=" + Count + ", more=" + HasMoreItems);
            }
            finally
            {
                SetLoading(false);
            }
            return added;
        }

        private void SetLoading(bool loading)
        {
            _loading = loading;
            OnPropertyChanged(new PropertyChangedEventArgs("IsLoading"));
            OnPropertyChanged(new PropertyChangedEventArgs("LoadingVisibility"));
        }
    }
}
