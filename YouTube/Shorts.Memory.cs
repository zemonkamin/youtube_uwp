using System;
using System.Collections.Generic;
using System.Linq;
using Windows.System;
using Windows.UI.Core;

namespace YouTube
{
    public sealed partial class Shorts
    {
        private void TrimShortMemory(bool pressure = false)
        {
            // Keep a small back window and the entire not-yet-watched feed batch.
            var backWindow = PlaybackMemoryPolicy.IsConstrained ? 4 : 12;
            var remove = Math.Max(0, _currentIndex - backWindow);
            if (remove > 0)
            {
                _shorts.RemoveRange(0, remove);
                _currentIndex -= remove;
                _seenVideoIds.Clear();
                foreach (var item in _shorts) _seenVideoIds.Add(item.VideoId);
            }

            var retained = new HashSet<string>(_shorts.Select(item => item.VideoId), StringComparer.OrdinalIgnoreCase);
            var nearby = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < _shorts.Count; i++)
            {
                if (Math.Abs(i - _currentIndex) <= (pressure ? 0 : 1)) nearby.Add(_shorts[i].VideoId);
                else
                {
                    // Raw player responses are much larger than the card metadata. Resolve
                    // these again on back navigation instead of retaining every response.
                    _shorts[i].PlayerJson = string.Empty;
                    _shorts[i].VideoUrl = string.Empty;
                }
            }
            TrimShortDictionary(_details, retained);
            TrimShortDictionary(_commentsCache, nearby);
            TrimShortDictionary(_commentsAuthenticatedMwebContext, nearby);
            TrimShortDictionary(_descriptionCache, nearby);
            if (_playbackRetries.Count > 64) _playbackRetries.Clear();
            if (pressure)
            {
                ShortsPlayer.TrimMemory();
                ClearShortPreview(PrevPreviewImage);
                ClearShortPreview(NextPreviewImage);
            }
        }

        private static void TrimShortDictionary<T>(Dictionary<string, T> cache, HashSet<string> retained)
        {
            foreach (var key in cache.Keys.Where(key => !retained.Contains(key)).ToList()) cache.Remove(key);
        }

        private static void ClearShortPreview(Windows.UI.Xaml.Controls.Image image)
        {
            if (image == null) return;
            image.Tag = null;
            image.Source = null;
        }

        private async void Shorts_MemoryUsageIncreased(object sender, object args)
        {
            if (!PlaybackMemoryPolicy.UnderPressure) return;
            try
            {
                await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (_playbackActive) TrimShortMemory(true);
                });
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Shorts] Memory trim: " + ex.Message); }
        }
    }
}
