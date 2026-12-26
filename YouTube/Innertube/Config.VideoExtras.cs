using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using YouTube.Json;
using YouTube;
using YouTube.Innertube;

namespace YouTube
{
    // What the player draws over and below a video: chapters, the most replayed part, end screens,
    // cards and the transcript.
    internal sealed class VideoChapter
    {
        public string Title { get; set; }
        public TimeSpan Start { get; set; }
        public string ThumbnailUrl { get; set; }
    }

    // How often one part of the video is played again, for the curve over the bar.
    internal sealed class HeatMarker
    {
        public TimeSpan Start { get; set; }
        public TimeSpan Duration { get; set; }
        public double Intensity { get; set; }
    }

    // Something inside the player that opens a video, playlist, channel or web page.
    internal sealed class PlayerLink
    {
        public string Title { get; set; }
        public string Detail { get; set; }
        public string ImageUrl { get; set; }
        public string VideoId { get; set; }
        public string PlaylistId { get; set; }
        public string ChannelId { get; set; }
        public string Url { get; set; }
        public TimeSpan Start { get; set; }
        public TimeSpan End { get; set; }

        // Only end screen elements are placed: fractions of the picture.
        public bool IsRound { get; set; }
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double AspectRatio { get; set; }

        public bool HasTarget
        {
            get
            {
                return !string.IsNullOrEmpty(VideoId) || !string.IsNullOrEmpty(PlaylistId)
                    || !string.IsNullOrEmpty(ChannelId) || !string.IsNullOrEmpty(Url);
            }
        }
    }

    internal sealed class VideoExtras
    {
        public readonly List<VideoChapter> Chapters = new List<VideoChapter>();
        public readonly List<HeatMarker> HeatMap = new List<HeatMarker>();
        public readonly List<PlayerLink> EndScreen = new List<PlayerLink>();
        public readonly List<PlayerLink> Cards = new List<PlayerLink>();
    }
}

// Chapters, "most replayed", end screens and cards exist only in the WEB client's answers. The
// app plays with other clients, so this asks WEB separately, anonymously, and only for those
// parts: the field masks turn several hundred kilobytes into ten to thirty.
public static partial class Config
{
    private const string ExtrasWebClientVersion = "2.20260626.01.00";

    private const string TimelineFields =
        "playerOverlays/playerOverlayRenderer/decoratedPlayerBarRenderer/decoratedPlayerBarRenderer/"
        + "playerBar/multiMarkersPlayerBarRenderer/markersMap,"
        + "frameworkUpdates/entityBatchUpdate/mutations/payload/macroMarkersListEntity";

    internal static async Task<VideoExtras> GetVideoExtrasAsync(string videoId)
    {
        var extras = new VideoExtras();
        var timeline = PostExtrasAsync("next", TimelineFields, "\"videoId\":\"" + JsonEscape(videoId) + "\"");
        var overlays = GetPlayerOverlaysAsync(videoId);

        try { ReadTimeline(await timeline.ConfigureAwait(false), extras); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Extras] Timeline failed: " + ex.Message); }

        try
        {
            var root = await overlays.ConfigureAwait(false);
            ReadEndScreen(root, extras.EndScreen);
            ReadCards(root, extras.Cards);
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Extras] End screen failed: " + ex.Message); }

        System.Diagnostics.Debug.WriteLine("[Extras] " + videoId + ": chapters=" + extras.Chapters.Count
            + " heat=" + extras.HeatMap.Count + " end=" + extras.EndScreen.Count + " cards=" + extras.Cards.Count);
        return extras;
    }

    private static async Task<JsonObject> GetPlayerOverlaysAsync(string videoId)
    {
        // Without the current player's timestamp WEB answers "reload the page" and nothing else.
        var sts = await GetSignatureTimestampAsync(false).ConfigureAwait(false);
        return await PostExtrasAsync("player", "endscreen,cards",
            "\"videoId\":\"" + JsonEscape(videoId) + "\",\"playbackContext\":{\"contentPlaybackContext\":{"
            + "\"html5Preference\":\"HTML5_PREF_WANTS\",\"signatureTimestamp\":"
            + sts.ToString(CultureInfo.InvariantCulture) + "}}").ConfigureAwait(false);
    }

    private static async Task<JsonObject> PostExtrasAsync(string endpoint, string fields, string body)
    {
        var payload = "{\"context\":{\"client\":{\"clientName\":\"WEB\",\"clientVersion\":\"" + ExtrasWebClientVersion
            + "\",\"hl\":\"" + Hl + "\",\"gl\":\"" + Gl + "\"}}," + body + "}";
        using (var request = new HttpRequestMessage(HttpMethod.Post,
            InnertubeEndpoints.Build(endpoint, true) + "&fields=" + Uri.EscapeDataString(fields)))
        {
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", "1");
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", ExtrasWebClientVersion);
            request.Headers.TryAddWithoutValidation("User-Agent", WebUserAgent);
            request.Headers.TryAddWithoutValidation("Accept-Language", Localization.AcceptLanguageHeader);
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using (var response = await httpClient.SendAsync(request).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return JsonObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            }
        }
    }

    internal static void ReadTimeline(JsonObject root, VideoExtras extras)
    {
        var markers = GetHomeArray(GetHomeObject(root, "playerOverlays", "playerOverlayRenderer",
            "decoratedPlayerBarRenderer", "decoratedPlayerBarRenderer", "playerBar",
            "multiMarkersPlayerBarRenderer"), "markersMap");
        JsonArray chapters = null;
        if (markers != null)
        {
            foreach (var value in markers)
            {
                if (value.ValueType != JsonValueType.Object) continue;
                var entry = value.GetObject();
                var list = GetHomeArray(GetObjectFromJsonObject(entry, "value"), "chapters");
                if (list == null) continue;
                // The author's own chapters win over the automatic ones.
                if (chapters == null || GetJsonString(entry, "key") == "DESCRIPTION_CHAPTERS") chapters = list;
            }
        }
        if (chapters != null)
        {
            foreach (var value in chapters)
            {
                if (value.ValueType != JsonValueType.Object) continue;
                var chapter = GetObjectFromJsonObject(value.GetObject(), "chapterRenderer");
                if (chapter == null) continue;
                extras.Chapters.Add(new VideoChapter
                {
                    Title = ExtractTextFromField(chapter, "title", string.Empty),
                    Start = TimeSpan.FromMilliseconds(ReadNumber(chapter, "timeRangeStartMillis")),
                    ThumbnailUrl = GetLargestThumbnail(GetObjectFromJsonObject(chapter, "thumbnail"))
                });
            }
        }

        var mutations = GetHomeArray(GetHomeObject(root, "frameworkUpdates", "entityBatchUpdate"), "mutations");
        if (mutations == null) return;
        foreach (var value in mutations)
        {
            if (value.ValueType != JsonValueType.Object) continue;
            var list = GetHomeObject(value.GetObject(), "payload", "macroMarkersListEntity", "markersList");
            if (list == null || GetJsonString(list, "markerType") != "MARKER_TYPE_HEATMAP") continue;
            var points = GetHomeArray(list, "markers");
            if (points == null) continue;
            foreach (var item in points)
            {
                if (item.ValueType != JsonValueType.Object) continue;
                var point = item.GetObject();
                extras.HeatMap.Add(new HeatMarker
                {
                    Start = TimeSpan.FromMilliseconds(ReadNumber(point, "startMillis")),
                    Duration = TimeSpan.FromMilliseconds(ReadNumber(point, "durationMillis")),
                    Intensity = Math.Max(0, Math.Min(1, ReadNumber(point, "intensityScoreNormalized")))
                });
            }
            return;
        }
    }

    internal static void ReadEndScreen(JsonObject root, List<PlayerLink> target)
    {
        var elements = GetHomeArray(GetHomeObject(root, "endscreen", "endscreenRenderer"), "elements");
        if (elements == null) return;
        foreach (var value in elements)
        {
            if (value.ValueType != JsonValueType.Object) continue;
            var element = GetObjectFromJsonObject(value.GetObject(), "endscreenElementRenderer");
            if (element == null) continue;
            var link = new PlayerLink
            {
                Title = ExtractTextFromField(element, "title", string.Empty),
                Detail = ExtractTextFromField(element, "metadata", string.Empty),
                ImageUrl = GetLargestThumbnail(GetObjectFromJsonObject(element, "image")),
                IsRound = GetJsonString(element, "style") == "CHANNEL",
                Left = ReadNumber(element, "left"),
                Top = ReadNumber(element, "top"),
                Width = ReadNumber(element, "width"),
                AspectRatio = ReadNumber(element, "aspectRatio"),
                Start = TimeSpan.FromMilliseconds(ReadNumber(element, "startMs")),
                End = TimeSpan.FromMilliseconds(ReadNumber(element, "endMs"))
            };
            ReadPlayerLinkTarget(GetObjectFromJsonObject(element, "endpoint"), link);
            if (link.HasTarget && link.Width > 0 && link.AspectRatio > 0 && link.End > link.Start) target.Add(link);
        }
    }

    internal static void ReadCards(JsonObject root, List<PlayerLink> target)
    {
        var cards = GetHomeArray(GetHomeObject(root, "cards", "cardCollectionRenderer"), "cards");
        if (cards == null) return;
        foreach (var value in cards)
        {
            if (value.ValueType != JsonValueType.Object) continue;
            var card = GetObjectFromJsonObject(value.GetObject(), "cardRenderer");
            var cue = GetHomeObjectAt(GetHomeArray(card, "cueRanges"), 0);
            var content = GetObjectFromJsonObject(card, "content");
            if (cue == null || content == null) continue;

            var link = new PlayerLink
            {
                Start = TimeSpan.FromMilliseconds(ReadNumber(cue, "startCardActiveMs")),
                End = TimeSpan.FromMilliseconds(ReadNumber(cue, "endCardActiveMs"))
            };
            // videoInfoCardContentRenderer, playlistInfoCardContentRenderer and so on share
            // these names and differ only in where the link leads.
            foreach (var name in content.Keys)
            {
                var renderer = GetObjectFromJsonObject(content, name);
                if (renderer == null) continue;
                link.Title = FirstNonEmpty(ExtractTextFromField(renderer, "videoTitle", string.Empty),
                    ExtractTextFromField(renderer, "playlistTitle", string.Empty),
                    ExtractTextFromField(renderer, "title", string.Empty));
                link.Detail = FirstNonEmpty(ExtractTextFromField(renderer, "channelName", string.Empty),
                    ExtractTextFromField(renderer, "displayDomain", string.Empty));
                foreach (var key in new[] { "action", "endpoint", "command", "navigationEndpoint" })
                    ReadPlayerLinkTarget(GetObjectFromJsonObject(renderer, key), link);
            }
            var message = ExtractTextFromField(
                GetHomeObject(card, "teaser", "simpleCardTeaserRenderer"), "message", string.Empty);
            if (!string.IsNullOrWhiteSpace(message)) link.Title = message;
            if (link.HasTarget && link.End > link.Start) target.Add(link);
        }
    }

    private static void ReadPlayerLinkTarget(JsonObject endpoint, PlayerLink link)
    {
        if (endpoint == null) return;
        var watch = GetObjectFromJsonObject(endpoint, "watchEndpoint");
        if (watch != null)
        {
            link.VideoId = GetJsonString(watch, "videoId");
            link.PlaylistId = GetJsonString(watch, "playlistId");
        }
        var browse = GetJsonString(GetObjectFromJsonObject(endpoint, "browseEndpoint"), "browseId");
        if (browse.StartsWith("UC", StringComparison.Ordinal)) link.ChannelId = browse;
        else if (browse.StartsWith("VL", StringComparison.Ordinal)) link.PlaylistId = browse.Substring(2);
        var url = GetJsonString(GetObjectFromJsonObject(endpoint, "urlEndpoint"), "url");
        if (!string.IsNullOrEmpty(url)) link.Url = UnwrapRedirect(url);
    }

    // youtube.com/redirect?...&q=<target>
    private static string UnwrapRedirect(string url)
    {
        var index = url.IndexOf("/redirect?", StringComparison.Ordinal);
        if (index < 0) return url;
        foreach (var part in url.Substring(index + 10).Split('&'))
            if (part.StartsWith("q=", StringComparison.Ordinal)) return Uri.UnescapeDataString(part.Substring(2));
        return url;
    }

    private static string GetLargestThumbnail(JsonObject image)
    {
        var sources = GetHomeArray(image, "thumbnails");
        var url = sources == null ? string.Empty : GetJsonString(GetHomeObjectAt(sources, sources.Count - 1), "url");
        return url.StartsWith("//", StringComparison.Ordinal) ? "https:" + url : url;
    }

    // YouTube sends milliseconds as strings in some places and as numbers in others.
    private static double ReadNumber(JsonObject obj, string key)
    {
        IJsonValue value;
        if (obj == null || !obj.TryGetValue(key, out value)) return 0;
        if (value.ValueType == JsonValueType.Number) return value.GetNumber();
        double parsed;
        return value.ValueType == JsonValueType.String && double.TryParse(value.GetString(),
            NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ? parsed : 0;
    }
}
