using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using YouTube;
using YouTube.Innertube;
using YouTube.Json;

// What the side menu of youtube.com knows about the account: every subscribed channel, whether it
// has something new or is live, and how many notifications were not seen.
public static partial class Config
{
    private static readonly TimeSpan GuideCacheAge = TimeSpan.FromMinutes(10);
    private static List<SubscriptionChannel> _guideChannels;
    private static string _guideKey = string.Empty;
    private static DateTime _guideLoadedUtc;

    // Empty without a browser sign-in: only the WEB menu has the marks.
    internal static async Task<List<SubscriptionChannel>> GetGuideChannelsAsync(bool refresh = false)
    {
        if (!WebAccountSession.IsSignedIn) return new List<SubscriptionChannel>();
        var key = PlaybackResolver.AccountKey + "|" + Hl;
        if (!refresh && _guideChannels != null && key == _guideKey && DateTime.UtcNow - _guideLoadedUtc < GuideCacheAge)
            return _guideChannels;

        var channels = await Task.Run(async () =>
            ParseGuideChannels(await PostWebAccountAsync("guide").ConfigureAwait(false))).ConfigureAwait(false);
        if (channels.Count > 0)
        {
            _guideChannels = channels;
            _guideKey = key;
            _guideLoadedUtc = DateTime.UtcNow;
        }
        return channels;
    }

    // The browser account first, then the one signed in with the code.
    internal static async Task<List<SubscriptionChannel>> GetAllSubscriptionsAsync(bool refresh = false)
    {
        try
        {
            var channels = await GetGuideChannelsAsync(refresh).ConfigureAwait(false);
            if (channels.Count > 0) return channels;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Subscriptions] Guide failed: " + ex.Message); }
        return await GetSubscribedChannelsAsync(UserToken).ConfigureAwait(false);
    }

    internal static async Task<int> GetUnseenNotificationCountAsync()
    {
        if (!WebAccountSession.IsSignedIn) return 0;
        var root = await Task.Run(() => PostWebAccountAsync("notification/get_unseen_count")).ConfigureAwait(false);
        var actions = GetHomeArray(root, "actions");
        for (var i = 0; actions != null && i < actions.Count; i++)
        {
            var update = GetObjectFromJsonObject(GetHomeObjectAt(actions, i), "updateNotificationsUnseenCountAction");
            if (update == null || !update.ContainsKey("unseenCount")) continue;
            var value = update.GetNamedValue("unseenCount");
            if (value.ValueType == JsonValueType.Number) return (int)value.GetNumber();
            int count;
            if (value.ValueType == JsonValueType.String
                && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out count)) return count;
        }
        return 0;
    }

    private static async Task<JsonObject> PostWebAccountAsync(string endpoint, string extra = "", string language = null)
    {
        var version = FirstNonEmpty(WebAccountSession.ClientVersion, HomeWebClientVersion);
        var payload = "{\"context\":{\"client\":{\"clientName\":\"WEB\",\"clientVersion\":\"" + JsonEscape(version)
            + "\",\"hl\":\"" + (language ?? Hl) + "\",\"gl\":\"" + Gl + "\",\"platform\":\"DESKTOP\"}}" + extra + "}";
        using (var request = new HttpRequestMessage(HttpMethod.Post, InnertubeEndpoints.Build(endpoint, true)))
        {
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", "1");
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", version);
            request.Headers.TryAddWithoutValidation("User-Agent", WebUserAgent);
            request.Headers.TryAddWithoutValidation("Accept-Language", Localization.AcceptLanguageHeader);
            request.Headers.TryAddWithoutValidation("Referer", WebAccountSession.Origin + "/");
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            if (!WebAccountSession.ApplyHeaders(request)) return null;
            using (var response = await httpClient.SendAsync(request).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                JsonObject root;
                return JsonObject.TryParse(await response.Content.ReadAsStringAsync().ConfigureAwait(false), out root)
                    ? root : null;
            }
        }
    }

    internal static List<SubscriptionChannel> ParseGuideChannels(JsonObject root)
    {
        var channels = new List<SubscriptionChannel>();
        var sections = GetHomeArray(root, "items");
        for (var i = 0; sections != null && i < sections.Count; i++)
            ReadGuideEntries(GetHomeArray(GetObjectFromJsonObject(GetHomeObjectAt(sections, i),
                "guideSubscriptionsSectionRenderer"), "items"), channels);
        return channels;
    }

    private static void ReadGuideEntries(JsonArray items, List<SubscriptionChannel> channels)
    {
        for (var i = 0; items != null && i < items.Count; i++)
        {
            var item = GetHomeObjectAt(items, i);
            // The part behind "Show more".
            ReadGuideEntries(GetHomeArray(GetObjectFromJsonObject(item, "guideCollapsibleEntryRenderer"), "expandableItems"), channels);
            var entry = GetObjectFromJsonObject(item, "guideEntryRenderer");
            var browse = GetHomeObject(entry, "navigationEndpoint", "browseEndpoint");
            var id = GetJsonString(browse, "browseId");
            if (string.IsNullOrEmpty(id) || !id.StartsWith("UC", StringComparison.Ordinal)) continue;
            var thumbnails = GetHomeArray(GetObjectFromJsonObject(entry, "thumbnail"), "thumbnails");
            var badges = GetObjectFromJsonObject(entry, "badges");
            channels.Add(new SubscriptionChannel
            {
                ChannelId = id,
                ChannelName = ExtractTextFromField(entry, "formattedTitle", string.Empty),
                Handle = Uri.UnescapeDataString(GetJsonString(browse, "canonicalBaseUrl") ?? string.Empty).TrimStart('/'),
                ThumbnailUrl = thumbnails == null || thumbnails.Count == 0 ? string.Empty
                    : GetJsonString(GetHomeObjectAt(thumbnails, thumbnails.Count - 1), "url"),
                IsLive = badges != null && badges.GetNamedBoolean("liveBroadcasting", false),
                HasNewContent = GetJsonString(entry, "presentationStyle") == "GUIDE_ENTRY_PRESENTATION_STYLE_NEW_CONTENT"
            });
        }
    }

    // One picture of a Shorts shelf.
    internal static ShortsVideoItem ParseShortsLockup(JsonObject content)
    {
        var lockup = GetObjectFromJsonObject(content, "shortsLockupViewModel");
        if (lockup == null) return null;
        var watch = GetHomeObject(lockup, "onTap", "innertubeCommand", "reelWatchEndpoint");
        var videoId = GetJsonString(watch, "videoId");
        if (!IsValidYouTubeVideoId(videoId)) return null;
        var overlay = GetObjectFromJsonObject(lockup, "overlayMetadata");
        return new ShortsVideoItem
        {
            VideoId = videoId,
            Feedback = ReadCardFeedback(lockup),
            Title = GetJsonString(GetObjectFromJsonObject(overlay, "primaryText"), "content"),
            ViewCount = GetJsonString(GetObjectFromJsonObject(overlay, "secondaryText"), "content"),
            ThumbnailUrl = FirstNonEmpty(GetJsonString(GetHomeObjectAt(GetHomeArray(
                GetObjectFromJsonObject(watch, "thumbnail"), "thumbnails"), 0), "url"),
                "https://i.ytimg.com/vi/" + videoId + "/frame0.jpg")
        };
    }
}
