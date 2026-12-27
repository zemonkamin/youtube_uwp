using System;
using Windows.System.Threading;
using Windows.UI.Core;

namespace YouTube
{
    // One timer for the whole app, so it survives opening another video and the mini-player.
    // It only knows the player that opened a source last; that is the one it pauses.
    internal static class SleepTimer
    {
        private static readonly object Gate = new object();
        private static ThreadPoolTimer _timer;
        private static WeakReference<CustomVideoPlayer> _player;

        public static int Minutes { get; private set; }
        public static DateTimeOffset DueTime { get; private set; }
        public static bool StopsAtEndOfVideo { get; private set; }

        public static bool IsActive
        {
            get { return StopsAtEndOfVideo || Minutes > 0; }
        }

        public static void Attach(CustomVideoPlayer player)
        {
            lock (Gate) _player = player == null ? null : new WeakReference<CustomVideoPlayer>(player);
        }

        public static void Cancel()
        {
            lock (Gate)
            {
                if (_timer != null) _timer.Cancel();
                _timer = null;
                Minutes = 0;
                StopsAtEndOfVideo = false;
            }
        }

        public static void Start(int minutes)
        {
            Cancel();
            if (minutes <= 0) return;
            lock (Gate)
            {
                Minutes = minutes;
                DueTime = DateTimeOffset.UtcNow.AddMinutes(minutes);
                _timer = ThreadPoolTimer.CreateTimer(Timer_Elapsed, TimeSpan.FromMinutes(minutes));
            }
        }

        public static void StartAtEndOfVideo()
        {
            Cancel();
            lock (Gate) StopsAtEndOfVideo = true;
        }

        // True once when the video that just ended must be the last one.
        public static bool ConsumeEndOfVideo()
        {
            lock (Gate)
            {
                if (!StopsAtEndOfVideo) return false;
                StopsAtEndOfVideo = false;
                return true;
            }
        }

        private static async void Timer_Elapsed(ThreadPoolTimer timer)
        {
            CustomVideoPlayer player = null;
            lock (Gate)
            {
                // A newer timer replaced this one while its callback was already queued.
                if (!ReferenceEquals(timer, _timer)) return;
                _timer = null;
                Minutes = 0;
                if (_player != null) _player.TryGetTarget(out player);
            }
            if (player == null) return;

            try
            {
                await player.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, player.PauseForSleepTimer);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[SleepTimer] Pause failed: " + ex.Message);
            }
        }
    }
}
