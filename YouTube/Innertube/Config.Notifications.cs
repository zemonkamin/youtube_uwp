using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using YouTube;
using YouTube.Innertube;
using YouTube.Json;

// The notifications behind the bell.
public static partial class Config
{
    // "<channel> uploaded: <title>" in the languages of the app; other texts are shown whole.
    private static readonly Regex UploadText = new Regex(
        @"^(?<who>.+?) (?:enviou o v\u00EDdeo|carregou o v\u00EDdeo|enviou|carregou|uploaded:) (?<title>.+)$");
    private static readonly Regex LiveText = new Regex(
        @"^(?<who>.+?) (?<what>est\u00E1 ao vivo|is live|est\u00E1 a transmitir em direto)(?<title>.*)$");

    // What the bell shows. Only the browser sign-in may read it; empty otherwise.
    internal static async Task<List<NotificationItem>> GetBellNotificationsAsync()
    {
        var items = new List<NotificationItem>();
        if (!WebAccountSession.IsSignedIn) return items;
        // "2 hours ago" can be told apart in English only, so other languages ask for that text as well.
        var english = Hl.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var times = english ? null : ReadNotificationTimesAsync();
        var root = await ReadNotificationMenuAsync(null).ConfigureAwait(false);
        var englishTimes = times == null ? null : await times.ConfigureAwait(false);
        foreach (var obj in EnumerateObjects(root, 60000))
        {
            var renderer = GetObjectFromJsonObject(obj, "notificationRenderer");
            if (renderer == null) continue;
            var text = ExtractTextFromField(renderer, "shortMessage", string.Empty);
            if (text.Length == 0) continue;
            var endpoint = GetObjectFromJsonObject(renderer, "navigationEndpoint");
            var watch = GetObjectFromJsonObject(endpoint, "watchEndpoint");
            var reel = GetObjectFromJsonObject(endpoint, "reelWatchEndpoint");
            var item = new NotificationItem
            {
                Message = text,
                TimeText = ExtractTextFromField(renderer, "sentTimeText", string.Empty),
                Section = GetNotificationSection(englishTimes == null
                    ? ExtractTextFromField(renderer, "sentTimeText", string.Empty)
                    : FindNotificationTime(englishTimes, GetJsonString(renderer, "notificationId"))),
                AvatarUrl = GetLargestThumbnail(GetObjectFromJsonObject(renderer, "thumbnail")),
                ThumbnailUrl = GetLargestThumbnail(GetObjectFromJsonObject(renderer, "videoThumbnail")),
                VideoId = GetJsonString(watch ?? reel, "videoId"),
                IsShort = reel != null,
                IsRead = GetJsonBool(renderer, "read", false)
            };
            var upload = UploadText.Match(text);
            var live = LiveText.Match(text);
            if (upload.Success)
            {
                item.Title = upload.Groups["who"].Value;
                item.VideoTitle = upload.Groups["title"].Value;
                item.Message = Localization.Format("SentVideoFormat", item.VideoTitle);
            }
            else if (live.Success)
            {
                item.Title = live.Groups["who"].Value;
                item.Message = char.ToUpper(live.Groups["what"].Value[0]) + live.Groups["what"].Value.Substring(1)
                    + live.Groups["title"].Value;
            }
            items.Add(item);
        }
        return items;
    }

    private static Task<JsonObject> ReadNotificationMenuAsync(string language)
    {
        return Task.Run(() => PostWebAccountAsync("notification/get_notification_menu",
            ",\"notificationsMenuRequestType\":\"NOTIFICATIONS_MENU_REQUEST_TYPE_INBOX\"", language));
    }

    private static async Task<Dictionary<string, string>> ReadNotificationTimesAsync()
    {
        var times = new Dictionary<string, string>();
        try
        {
            foreach (var obj in EnumerateObjects(await ReadNotificationMenuAsync("en").ConfigureAwait(false), 60000))
            {
                var renderer = GetObjectFromJsonObject(obj, "notificationRenderer");
                var id = renderer == null ? null : GetJsonString(renderer, "notificationId");
                if (!string.IsNullOrEmpty(id)) times[id] = ExtractTextFromField(renderer, "sentTimeText", string.Empty);
            }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Notifications] Times: " + ex.Message); }
        return times;
    }

    private static string FindNotificationTime(Dictionary<string, string> times, string id)
    {
        string time;
        return !string.IsNullOrEmpty(id) && times.TryGetValue(id, out time) ? time : string.Empty;
    }

    // The heading above the notification, from a text like "2 hours ago".
    private static string GetNotificationSection(string time)
    {
        if (string.IsNullOrEmpty(time)) return null;
        if (Regex.IsMatch(time, @"\b(seconds?|minutes?|hours?)\b", RegexOptions.IgnoreCase)) return "Today";
        if (Regex.IsMatch(time, @"\b1 day\b", RegexOptions.IgnoreCase)) return "Yesterday";
        return Regex.IsMatch(time, @"\b[2-7] days\b", RegexOptions.IgnoreCase) ? "ThisWeek" : "Older";
    }
}
