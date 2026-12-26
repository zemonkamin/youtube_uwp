using System;
using System.Linq;

namespace YouTube
{
    // The red marks: the number on the bell and the point on the Subscriptions tab.
    internal static class AccountNews
    {
        private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);
        private static DateTime _loadedUtc;
        private static string _key;
        private static int _seen;
        private static int _total;
        private static bool _subscriptionsSeen;

        internal static event EventHandler Changed;

        internal static int UnseenNotifications { get { return Math.Max(0, _total - _seen); } }

        internal static bool HasNewVideos { get; private set; }

        internal static async void Refresh()
        {
            var key = TabPageCache.ContentKey;
            if (_key == key && DateTime.UtcNow - _loadedUtc < MaxAge) return;
            if (_key != key)
            {
                _seen = 0;
                _total = 0;
                _subscriptionsSeen = false;
                HasNewVideos = false;
            }
            _key = key;
            _loadedUtc = DateTime.UtcNow;
            try
            {
                _total = await Config.GetUnseenNotificationCountAsync();
                if (_total < _seen) _seen = _total;
                var channels = await Config.GetGuideChannelsAsync();
                if (!_subscriptionsSeen) HasNewVideos = channels.Any(c => c.HasNewContent || c.IsLive);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[AccountNews] " + ex.Message); }
            RaiseChanged();
        }

        internal static void MarkNotificationsSeen()
        {
            _seen = _total;
            RaiseChanged();
        }

        internal static void MarkSubscriptionsSeen()
        {
            _subscriptionsSeen = true;
            HasNewVideos = false;
            RaiseChanged();
        }

        private static void RaiseChanged()
        {
            UiThread.Run(delegate
            {
                var handler = Changed;
                if (handler != null) handler(null, EventArgs.Empty);
            });
        }
    }
}
