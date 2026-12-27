using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using YouTube.Innertube;

namespace YouTube
{
    // Home, Subscriptions and You stay in memory, so changing tabs shows them at once, as they
    // were left. Each page decides when its content is too old; this class knows when the pages
    // themselves must be built again.
    internal static class TabPageCache
    {
        // Set when the user subscribes to or leaves a channel.
        internal static bool SubscriptionsChanged { get; set; }
        private static int _historyVersion;
        internal static int HistoryVersion { get { return Interlocked.CompareExchange(ref _historyVersion, 0, 0); } }
        internal static event EventHandler HistoryChanged;
        internal static void MarkHistoryChanged()
        {
            Interlocked.Increment(ref _historyVersion);
            var handler = HistoryChanged;
            if (handler != null) handler(null, EventArgs.Empty);
        }

        // Content loaded for another account, language or country is never shown again.
        internal static string ContentKey
        {
            get { return PlaybackResolver.AccountKey + "|" + Config.Hl + "|" + Config.Gl; }
        }

        internal static bool IsFresh(string key, DateTime loadedUtc, bool returning, TimeSpan maxAge)
        {
            // Going back must lead to the list the user came from, however old it is.
            return key == ContentKey && (returning || DateTime.UtcNow - loadedUtc < maxAge);
        }

        // The video and history pages are always kept, so they have to be given up by name.
        private static readonly List<WeakReference> KeptPages = new List<WeakReference>();

        internal static void Keep(Page page)
        {
            page.NavigationCacheMode = NavigationCacheMode.Required;
            KeptPages.Add(new WeakReference(page));
        }

        // No page may come back with the words of the previous language.
        internal static void ForgetAll()
        {
            UiThread.Run(delegate
            {
                if (MiniPlayer.IsActive) MiniPlayer.Close();
                foreach (var kept in KeptPages)
                {
                    var page = kept.Target as Page;
                    if (page != null) page.NavigationCacheMode = NavigationCacheMode.Disabled;
                }
                KeptPages.Clear();
            });
            Forget();
        }

        internal static void WatchMemory()
        {
            MemoryManager.AppMemoryUsageIncreased += delegate
            {
                if (MemoryManager.AppMemoryUsageLevel < AppMemoryUsageLevel.High) return;
                InnertubeRequestCoordinator.TrimMemory();
                UiThread.Run(delegate
                {
                    App.TrimThemeBitmapCache();
                    var frame = Window.Current.Content as Frame;
                    for (var i = KeptPages.Count - 1; i >= 0; i--)
                    {
                        var page = KeptPages[i].Target as Page;
                        if (page == null) { KeptPages.RemoveAt(i); continue; }
                        if (frame == null || page == frame.Content || (MiniPlayer.IsActive && page is Video)) continue;
                        page.NavigationCacheMode = NavigationCacheMode.Disabled;
                        KeptPages.RemoveAt(i);
                    }
                });
                Forget();
            };
        }

        // Texts, theme and card options are fixed when a page is built. The page on the screen and
        // the ones which require their cache are not affected.
        internal static void Forget()
        {
            UiThread.Run(delegate
            {
                var frame = Window.Current.Content as Frame;
                if (frame == null) return;
                var size = frame.CacheSize;
                frame.CacheSize = 0;
                frame.CacheSize = size;
            });
        }

        // Building a whole page of cards in one go freezes a phone for a noticeable time. The
        // first cards go in now and the others between frames; stillWanted ends it early.
        internal static async Task AddGraduallyAsync<T>(
            FastObservableCollection<T> target, IList<T> items, CoreDispatcher dispatcher, Func<bool> stillWanted, int delay = 0)
        {
            if (!ResponsiveLayout.IsPhoneDevice)
            {
                target.AddRange(items);
                return;
            }

            const int first = 3;
            target.AddRange(items.Take(first));
            if (delay > 0) await Task.Delay(delay);
            for (var i = first; i < items.Count; i++)
            {
                // Without the pause every card would still land in the same frame.
                await Task.Delay(30);
                await dispatcher.RunAsync(CoreDispatcherPriority.Low, delegate { });
                if (!stillWanted()) return;
                target.Add(items[i]);
            }
        }
    }
}
