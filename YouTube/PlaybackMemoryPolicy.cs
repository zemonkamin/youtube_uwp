using Windows.System;

namespace YouTube
{
    internal static class PlaybackMemoryPolicy
    {
        internal static bool IsConstrained
        {
            get
            {
                try
                {
                    var limit = MemoryManager.AppMemoryUsageLimit;
                    return limit > 0 && limit <= 256UL * 1024 * 1024;
                }
                catch { return ResponsiveLayout.IsPhoneDevice; }
            }
        }

        internal static bool UnderPressure
        {
            get
            {
                try
                {
                    var limit = MemoryManager.AppMemoryUsageLimit;
                    return MemoryManager.AppMemoryUsageLevel >= AppMemoryUsageLevel.Medium
                        || (limit > 0 && MemoryManager.AppMemoryUsage >= limit / 4 * 3);
                }
                catch { return false; }
            }
        }

        internal static bool AllowPreload { get { return !IsConstrained && !UnderPressure; } }
    }
}
