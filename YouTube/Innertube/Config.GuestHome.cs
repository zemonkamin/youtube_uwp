using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using YouTube;
using YouTube.Innertube;
using YouTube.Json;

// Home without an account. After the first watched video it is YouTube's own feed for this visitor.
// Until then YouTube answers with "search for something" and nothing else, so the page is made of what
// is new this week about several subjects, in the language and for the country of the user.
public static partial class Config
{
    internal const string GuestWebClientVersion = HomeWebClientVersion;
    private const string GuestTokenPrefix = "guest|";
    private const int GuestPageSize = 20;
    private const int GuestFirstTopics = 3;
    private const int GuestMaxFailures = 2;
    private const string SearchThisWeek = "EgQIAxAB";
    private const string SearchAnyTime = "EgIQAQ==";
    private const string SearchLiveNow = "EgJAAQ==";

    private static readonly object GuestFeedGate = new object();
    private static readonly List<GuestFeed> GuestFeeds = new List<GuestFeed>();
    private static int _guestFeedCount;

    private sealed class GuestTopic
    {
        internal string Query;
        internal readonly Queue<string> Filters = new Queue<string>();
        internal readonly Queue<VideoCardItem> Cards = new Queue<VideoCardItem>();
        internal string Filter;
        internal string Continuation;
        internal bool Opened;
        internal bool Ended;
        internal int Failures;
        internal Exception Failure;
    }

    private sealed class GuestFeed
    {
        internal int Id;
        internal int Pages;
        internal readonly List<GuestTopic> Topics = new List<GuestTopic>();
        internal readonly HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal);
        internal readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
    }

    internal static string ReadVisitorData(string json)
    {
        JsonObject root;
        return JsonObject.TryParse(json, out root)
            ? GetJsonString(GetObjectFromJsonObject(root, "responseContext"), "visitorData") : string.Empty;
    }

    private static List<HomeCategoryItem> GetGuestHomeCategories()
    {
        var result = new List<HomeCategoryItem>
        {
            new HomeCategoryItem { Title = Localization.GetString("CategoryAll"), CategoryId = "all", IsAll = true }
        };
        foreach (var key in new[] { "CategoryMusic", "CategoryGaming", "CategoryLive", "CategoryNews", "CategorySports",
            "CategoryComedy", "CategoryTrailers", "CategoryPodcasts", "CategoryScienceTechnology", "CategoryHowtoStyle",
            "CategoryTravelEvents", "CategoryPetsAnimals", "CategoryAutosVehicles", "CategoryEducation" })
            result.Add(new HomeCategoryItem
            {
                Title = Localization.GetString(key),
                CategoryId = GuestTokenPrefix + key,
                SearchQuery = Localization.GetString(key),
                Params = key == "CategoryLive" ? SearchLiveNow : null
            });
        return result;
    }

    private static bool IsGuestChip(HomeCategoryItem category)
    {
        return category != null && (category.CategoryId ?? string.Empty).StartsWith(GuestTokenPrefix, StringComparison.Ordinal);
    }

    private static async Task<HomeRecommendationsPage> GetGuestHomePageAsync(HomeCategoryItem category, string continuationToken)
    {
        if (!string.IsNullOrEmpty(continuationToken))
        {
            var parts = continuationToken.Split('|');
            int id;
            GuestFeed feed = null;
            if (parts.Length > 1 && int.TryParse(parts[1], out id))
                lock (GuestFeedGate) feed = GuestFeeds.FirstOrDefault(item => item.Id == id);
            if (feed != null) return await Task.Run(() => ReadGuestFeedAsync(feed)).ConfigureAwait(false);
        }

        if (category == null || category.IsAll)
        {
            if (GuestSession.HasWatched)
            {
                try
                {
                    var page = await GetWebHomePageAsync(null).ConfigureAwait(false);
                    if (page.Videos.Count > 0) return page;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Home][Guest] Feed unavailable: " + ex.Message); }
            }
            return await Task.Run(() => ReadGuestFeedAsync(OpenGuestFeed(GetGuestTopics()))).ConfigureAwait(false);
        }
        return await Task.Run(() => ReadGuestFeedAsync(OpenGuestFeed(
            new[] { CreateGuestTopic(category.SearchQuery, category.Params) }))).ConfigureAwait(false);
    }

    // A new order each time: pulling the page down brings other videos to the top.
    private static IEnumerable<GuestTopic> GetGuestTopics()
    {
        var random = new Random();
        return new[] { "TrendingMusicVideos", "TrendingSportsHighlights", "TrendingGamingHighlights", "TrendingComedySketches",
            "TrendingCookingRecipes", "TrendingMovieTrailers", "TrendingTechReviews", "TrendingDiyTutorials", "CategoryNews",
            "CategoryPodcasts", "CategoryTravelEvents", "CategoryPetsAnimals" }
            .OrderBy(key => random.Next()).Select(key => CreateGuestTopic(Localization.GetString(key), null)).ToList();
    }

    private static GuestTopic CreateGuestTopic(string query, string filter)
    {
        var topic = new GuestTopic { Query = query };
        topic.Filters.Enqueue(filter ?? SearchThisWeek);
        if (filter == null) topic.Filters.Enqueue(SearchAnyTime);
        topic.Filter = topic.Filters.Dequeue();
        return topic;
    }

    private static GuestFeed OpenGuestFeed(IEnumerable<GuestTopic> topics)
    {
        var feed = new GuestFeed { Id = Interlocked.Increment(ref _guestFeedCount) };
        feed.Topics.AddRange(topics);
        lock (GuestFeedGate)
        {
            if (GuestFeeds.Count >= 3) GuestFeeds.RemoveAt(0);
            GuestFeeds.Add(feed);
        }
        return feed;
    }

    private static async Task<HomeRecommendationsPage> ReadGuestFeedAsync(GuestFeed feed)
    {
        var page = new HomeRecommendationsPage { Source = HomeFeedSource.Guest };
        await feed.Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            // The first page waits for a few subjects only, and every following one adds another.
            var unopened = feed.Topics.Where(topic => !topic.Opened).Take(feed.Pages == 0 ? GuestFirstTopics : 1).ToList();
            foreach (var topic in unopened) topic.Opened = true;
            await Task.WhenAll(unopened.Select(FillGuestTopicAsync)).ConfigureAwait(false);

            for (var round = 0; round < GuestPageSize * 2 && page.Videos.Count < GuestPageSize; round++)
            {
                var active = feed.Topics.Where(topic => topic.Opened && !(topic.Ended && topic.Cards.Count == 0)).ToList();
                if (active.Count == 0)
                {
                    var next = feed.Topics.FirstOrDefault(topic => !topic.Opened);
                    if (next == null) break;
                    next.Opened = true;
                    active.Add(next);
                }
                foreach (var topic in active)
                {
                    if (topic.Cards.Count == 0 && topic.Failures < GuestMaxFailures) await FillGuestTopicAsync(topic).ConfigureAwait(false);
                    while (topic.Cards.Count > 0)
                    {
                        var card = topic.Cards.Dequeue();
                        if (!feed.Seen.Add(card.VideoId)) continue;
                        page.Videos.Add(card);
                        break;
                    }
                }
            }
            // Without a connection the subjects stay: the next attempt asks them again.
            var failure = feed.Topics.Where(topic => topic.Failures > 0).Select(topic => topic.Failure).FirstOrDefault();
            foreach (var topic in feed.Topics) topic.Failures = 0;
            if (page.Videos.Count == 0 && failure != null) throw failure;
            feed.Pages++;
            if (feed.Topics.Any(topic => !topic.Opened || !topic.Ended || topic.Cards.Count > 0))
                page.ContinuationToken = GuestTokenPrefix + feed.Id + "|" + feed.Pages;
        }
        finally { feed.Gate.Release(); }
        System.Diagnostics.Debug.WriteLine("[Home][Guest] Page with " + page.Videos.Count + " videos, next="
            + !string.IsNullOrEmpty(page.ContinuationToken));
        return page;
    }

    private static async Task FillGuestTopicAsync(GuestTopic topic)
    {
        if (topic.Ended) return;
        try
        {
            var root = await SearchAsGuestAsync(topic).ConfigureAwait(false);
            foreach (var card in ParseVideoCards(root, 40))
                if (!string.IsNullOrEmpty(card.VideoId) && !IsHomeVideoDismissed(card.VideoId)) topic.Cards.Enqueue(card);
            topic.Continuation = ReadSearchContinuation(root);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("[Home][Guest] Subject failed: " + ex.Message);
            topic.Failures++;
            topic.Failure = ex;
            return;
        }
        if (!string.IsNullOrEmpty(topic.Continuation)) return;
        if (topic.Filters.Count == 0) topic.Ended = true;
        else topic.Filter = topic.Filters.Dequeue();
    }

    private static async Task<JsonObject> SearchAsGuestAsync(GuestTopic topic)
    {
        var visitor = GuestSession.Visitor;
        var payload = "{\"context\":{\"client\":{\"clientName\":\"WEB\",\"clientVersion\":\"" + HomeWebClientVersion
            + "\",\"hl\":\"" + Hl + "\",\"gl\":\"" + Gl + "\""
            + (visitor.Length > 0 ? ",\"visitorData\":\"" + JsonEscape(visitor) + "\"" : string.Empty) + "}},"
            + (string.IsNullOrEmpty(topic.Continuation)
                ? "\"query\":\"" + JsonEscape(topic.Query) + "\",\"params\":\"" + topic.Filter + "\"}"
                : "\"continuation\":\"" + JsonEscape(topic.Continuation) + "\"}");
        using (var request = new HttpRequestMessage(HttpMethod.Post, InnertubeEndpoints.Build("search", true)))
        {
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", "1");
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", HomeWebClientVersion);
            request.Headers.TryAddWithoutValidation("User-Agent", WebUserAgent);
            request.Headers.TryAddWithoutValidation("Accept-Language", Localization.AcceptLanguageHeader);
            if (visitor.Length > 0) request.Headers.TryAddWithoutValidation("X-Goog-Visitor-Id", visitor);
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using (var response = await httpClient.SendAsync(request).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return JsonObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            }
        }
    }

    private static string ReadSearchContinuation(JsonObject root)
    {
        foreach (var obj in EnumerateObjects(root, 60000))
        {
            var token = ExtractContinuationTokenFromObject(GetObjectFromJsonObject(obj, "continuationItemRenderer"));
            if (!string.IsNullOrEmpty(token)) return token;
        }
        return string.Empty;
    }

    // ---- What a visitor watches ----

    private static async Task<WatchHistorySession> CreateGuestWatchSessionAsync(string videoId)
    {
        var visitor = await GuestSession.GetVisitorAsync().ConfigureAwait(false);
        if (string.IsNullOrEmpty(visitor)) return null;
        var owner = PlaybackResolver.AccountKey;
        var cpn = GenerateCpn();
        var payload = "{\"context\":{\"client\":{\"clientName\":\"ANDROID_VR\",\"clientVersion\":\"1.65.10\",\"deviceMake\":\"Oculus\","
            + "\"deviceModel\":\"Quest 3\",\"androidSdkVersion\":32,\"osName\":\"Android\",\"osVersion\":\"12L\",\"hl\":\"" + Hl
            + "\",\"gl\":\"" + Gl + "\",\"visitorData\":\"" + JsonEscape(visitor) + "\"}},\"videoId\":\"" + JsonEscape(videoId)
            + "\",\"cpn\":\"" + cpn + "\",\"contentCheckOk\":true,\"racyCheckOk\":true}";
        using (var request = new HttpRequestMessage(HttpMethod.Post, InnertubeEndpoints.Build("player", true)))
        {
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", "28");
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", "1.65.10");
            request.Headers.TryAddWithoutValidation("User-Agent", PlaybackResolver.VrUserAgent);
            request.Headers.TryAddWithoutValidation("X-Goog-Visitor-Id", visitor);
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using (var response = await httpClient.SendAsync(request).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var root = JsonObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                var tracking = GetObjectFromJsonObject(root, "playbackTracking");
                if (tracking == null || owner != PlaybackResolver.AccountKey) return null;
                double length;
                double.TryParse(GetJsonString(GetObjectFromJsonObject(root, "videoDetails"), "lengthSeconds"),
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out length);
                return new WatchHistorySession
                {
                    Owner = owner, Visitor = visitor, Version = "1.65.10", Cpn = cpn, Length = length,
                    PlaybackUrl = GetTrackingBaseUrl(tracking, "videostatsPlaybackUrl"),
                    WatchtimeUrl = GetTrackingBaseUrl(tracking, "videostatsWatchtimeUrl")
                };
            }
        }
    }

    private static async Task<bool> SendGuestStatsPingAsync(string url, WatchHistorySession session)
    {
        using (var request = new HttpRequestMessage(HttpMethod.Get, url))
        {
            request.Headers.TryAddWithoutValidation("User-Agent", PlaybackResolver.VrUserAgent);
            request.Headers.TryAddWithoutValidation("X-Goog-Visitor-Id", session.Visitor);
            using (var response = await httpClient.SendAsync(request).ConfigureAwait(false))
            {
                if (response.IsSuccessStatusCode) GuestSession.RememberWatched();
                return response.IsSuccessStatusCode;
            }
        }
    }
}
