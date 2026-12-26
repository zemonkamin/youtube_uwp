using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using YouTube.Json;
using YouTube;
using YouTube.Innertube;

// The signed-in Home. With a browser session this is the same WEB feed, chip bar and
// pagination youtube.com serves to the account. A QR sign-in only yields a TV bearer, which
// YouTube does not accept for WEB, so those accounts get their own TV feed and TV topics.
public static partial class Config
{
    // Continuation tokens only work on the client which issued them.
    public enum HomeFeedSource
    {
        Guest,
        Tv,
        Web
    }

    private const string TvTopicPrefix = "FEtopics_";

    // Chips whose content is a server feed with a next-page cursor. The remaining (guest)
    // chips are backed by search and grow by count instead.
    internal static bool IsFeedHomeCategory(HomeCategoryItem category)
    {
        return category == null || category.IsAll || IsWebHomeChip(category) || IsGuestChip(category)
            || (category.BrowseId ?? string.Empty).StartsWith(TvTopicPrefix, StringComparison.Ordinal);
    }

    private static bool IsWebHomeChip(HomeCategoryItem category)
    {
        return category != null && category.UseWebClient && !string.IsNullOrWhiteSpace(category.ContinuationToken);
    }

    private static List<HomeCategoryItem> GetTvHomeCategories()
    {
        return new List<HomeCategoryItem>
        {
            new HomeCategoryItem { Title = Localization.GetString("CategoryAll"), CategoryId = "all", IsAll = true },
            CreateTvTopic("music", "CategoryMusic"),
            CreateTvTopic("gaming", "CategoryGaming"),
            CreateTvTopic("live", "CategoryLive"),
            CreateTvTopic("news", "CategoryNews"),
            CreateTvTopic("sports", "CategorySports"),
            CreateTvTopic("podcasts", "CategoryPodcasts"),
            CreateTvTopic("movies", "CategoryMovies")
        };
    }

    private static HomeCategoryItem CreateTvTopic(string topic, string titleKey)
    {
        return new HomeCategoryItem
        {
            Title = Localization.GetString(titleKey),
            CategoryId = topic,
            BrowseId = TvTopicPrefix + topic,
            ClientName = "TVHTML5"
        };
    }

    public static async Task<HomeRecommendationsPage> GetHomeFeedPageAsync(
        string refreshToken, HomeCategoryItem category, string continuationToken, HomeFeedSource source)
    {
        await WebAccountSession.InitializeAsync().ConfigureAwait(false);
        var isNextPage = !string.IsNullOrWhiteSpace(continuationToken);
        if (IsGuestChip(category) || (isNextPage && continuationToken.StartsWith(GuestTokenPrefix, StringComparison.Ordinal)))
            return await GetGuestHomePageAsync(category, continuationToken).ConfigureAwait(false);

        if (category != null && !category.IsAll)
        {
            return IsWebHomeChip(category)
                ? await GetWebHomePageAsync(isNextPage ? continuationToken : category.ContinuationToken).ConfigureAwait(false)
                : await GetTvTopicPageAsync(refreshToken, category.BrowseId, continuationToken).ConfigureAwait(false);
        }

        if (isNextPage)
        {
            if (source == HomeFeedSource.Web) return await GetWebHomePageAsync(continuationToken).ConfigureAwait(false);
            if (source == HomeFeedSource.Tv)
                return await GetRecommendationsPageAsync(refreshToken, continuationToken, 0).ConfigureAwait(false);
            return await GetGuestHomePageAsync(null, continuationToken).ConfigureAwait(false);
        }

        if (WebAccountSession.IsSignedIn)
        {
            // YouTube repeats the same answer to this API request for a long time. Its page
            // brings a new selection each time, as a reload in the browser does.
            var fresh = await Task.Run(() => GetWebHomePageFromSiteAsync()).ConfigureAwait(false);
            if (fresh != null && fresh.Videos.Count > 0) return fresh;

            try
            {
                var page = await GetWebHomePageAsync(null).ConfigureAwait(false);
                // An account with watch history turned off has no WEB feed at all.
                if (page.Videos.Count > 0) return page;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Home][Web] Feed unavailable: " + ex.Message);
            }
        }

        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            var page = await GetRecommendationsPageAsync(refreshToken, null, 0).ConfigureAwait(false);
            if (!AccountSessionState.TvEnded || (page != null && page.Videos.Count > 0)) return page;
        }
        return await GetGuestHomePageAsync(null, null).ConfigureAwait(false);
    }

    private static async Task<HomeRecommendationsPage> GetWebHomePageFromSiteAsync()
    {
        var root = await WebAccountSession.GetSignedPageDataAsync(string.Empty).ConfigureAwait(false);
        return root == null ? null : ParseWebHomePage(root);
    }

    private static async Task<HomeRecommendationsPage> GetWebHomePageAsync(string continuationToken)
    {
        var page = ParseWebHomePage(await GetWebFeedAsync("FEwhat_to_watch", continuationToken).ConfigureAwait(false));
        System.Diagnostics.Debug.WriteLine("[Home][Web] Parsed " + page.Videos.Count + " videos, "
            + page.Categories.Count + " chips; hasNext=" + !string.IsNullOrWhiteSpace(page.ContinuationToken));
        return page;
    }

    private static async Task<JsonObject> GetWebFeedAsync(string browseId, string continuationToken)
    {
        var owner = WebAccountSession.CacheKey;
        JsonObject root = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var key = browseId + ":web:" + owner + ":" + Hl + ":" + Gl + ":" + (continuationToken ?? string.Empty);
            var response = await InnertubeRequestCoordinator.GetJsonAsync(
                key,
                delegate { return PostWebFeedBrowseAsync(browseId, continuationToken); },
                string.IsNullOrWhiteSpace(continuationToken)
                    ? TimeSpan.FromMinutes(2)
                    : TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            if (owner != WebAccountSession.CacheKey) throw new OperationCanceledException("Feed account changed.");

            root = response.Root;
            if (!root.ContainsKey("error") && (!WebAccountSession.IsSignedIn || !IsHistoryResponseSignedOut(root)))
            {
                if (WebAccountSession.IsSignedIn) AccountSessionState.ReportWeb(false);
                // A page of subscriptions is several times larger than one of Home.
                if (browseId != "FEwhat_to_watch") InnertubeRequestCoordinator.Invalidate(key);
                return root;
            }

            // YouTube answers 200 with a guest feed when the cookies went stale. Never show it
            // as the account's feed: refresh the session once, then give up.
            InnertubeRequestCoordinator.Invalidate(key);
            if (attempt > 0) throw new InvalidOperationException("Feed browser session rejected.");
            await WebAccountSession.RefreshBrowserContextAsync(string.Empty).ConfigureAwait(false);
        }
        return root;
    }

    internal static async Task<string> PostWebFeedBrowseAsync(string browseId, string continuationToken, string browseParams = null)
    {
        var version = FirstNonEmpty(WebAccountSession.ClientVersion, HomeWebClientVersion);
        var guest = WebAccountSession.IsSignedIn ? string.Empty : GuestSession.Visitor;
        var payload = "{\"context\":{\"client\":{\"clientName\":\"WEB\",\"clientVersion\":\"" + JsonEscape(version)
            + "\",\"hl\":\"" + Hl + "\",\"gl\":\"" + Gl + "\",\"platform\":\"DESKTOP\""
            + (guest.Length > 0 ? ",\"visitorData\":\"" + JsonEscape(guest) + "\"" : string.Empty) + "}},"
            + (string.IsNullOrWhiteSpace(continuationToken)
                ? "\"browseId\":\"" + browseId + "\""
                    + (string.IsNullOrEmpty(browseParams) ? "}" : ",\"params\":\"" + JsonEscape(browseParams) + "\"}")
                : "\"continuation\":\"" + JsonEscape(continuationToken) + "\"}");

        using (var request = new HttpRequestMessage(HttpMethod.Post, InnertubeEndpoints.Build("browse", true)))
        {
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", "1");
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", version);
            request.Headers.TryAddWithoutValidation("User-Agent", WebUserAgent);
            request.Headers.TryAddWithoutValidation("Accept-Language", Localization.AcceptLanguageHeader);
            request.Headers.TryAddWithoutValidation("Referer", WebAccountSession.Origin + "/");
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            // The signature also makes the shared transport add the account and visitor context.
            if (guest.Length > 0) request.Headers.TryAddWithoutValidation("X-Goog-Visitor-Id", guest);
            else if (!WebAccountSession.ApplyHeaders(request))
                throw new InvalidOperationException("Feed browser session unavailable.");

            using (var response = await httpClient.SendAsync(request).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }
    }

    // Reads only the grid's own items, in order. The generic card scan stops at 5000 JSON
    // objects, while one WEB Home page holds about 8000, and it would also pick up ads' videos.
    internal static HomeRecommendationsPage ParseWebHomePage(JsonObject root)
    {
        return ParseWebFeedPage(root, int.MaxValue);
    }

    private static HomeRecommendationsPage ParseWebFeedPage(JsonObject root, int maxShelfCards)
    {
        var page = new HomeRecommendationsPage { Source = HomeFeedSource.Web };
        var seen = new HashSet<string>(StringComparer.Ordinal);

        var grid = FindWebHomeGrid(root);
        if (grid != null)
        {
            ReadWebHomeChips(grid, page.Categories);
            AddWebHomeItems(GetHomeArray(grid, "contents"), page, seen, int.MaxValue, maxShelfCards);
            return page;
        }

        foreach (var key in new[] { "onResponseReceivedActions", "onResponseReceivedEndpoints" })
        {
            var actions = GetHomeArray(root, key);
            if (actions == null) continue;
            foreach (var action in actions)
            {
                if (action.ValueType != JsonValueType.Object) continue;
                var command = GetObjectFromJsonObject(action.GetObject(), "appendContinuationItemsAction")
                    ?? GetObjectFromJsonObject(action.GetObject(), "reloadContinuationItemsCommand");
                AddWebHomeItems(GetHomeArray(command, "continuationItems"), page, seen, int.MaxValue, maxShelfCards);
            }
        }
        return page;
    }

    private static JsonObject FindWebHomeGrid(JsonObject root)
    {
        var tabs = GetHomeArray(GetHomeObject(root, "contents", "twoColumnBrowseResultsRenderer"), "tabs");
        if (tabs == null) return null;
        foreach (var value in tabs)
        {
            if (value.ValueType != JsonValueType.Object) continue;
            var grid = GetHomeObject(value.GetObject(), "tabRenderer", "content", "richGridRenderer");
            if (grid != null) return grid;
        }
        return null;
    }

    private static void ReadWebHomeChips(JsonObject grid, List<HomeCategoryItem> categories)
    {
        var chips = GetHomeArray(GetHomeObject(grid, "header", "feedFilterChipBarRenderer"), "contents");
        if (chips == null) return;
        foreach (var value in chips)
        {
            if (value.ValueType != JsonValueType.Object) continue;
            var chip = GetObjectFromJsonObject(value.GetObject(), "chipCloudChipRenderer");
            var title = chip == null ? string.Empty : ExtractTextFromField(chip, "text", string.Empty);
            if (string.IsNullOrWhiteSpace(title)) continue;

            // The preselected chip ("All") is the feed itself and carries no token.
            var isAll = chip.GetNamedBoolean("isSelected", false);
            var token = ExtractContinuationTokenFromObject(GetObjectFromJsonObject(chip, "navigationEndpoint"));
            if (!isAll && string.IsNullOrWhiteSpace(token)) continue;
            categories.Add(new HomeCategoryItem
            {
                Title = title,
                CategoryId = isAll ? "all" : "web:" + title,
                IsAll = isAll,
                ContinuationToken = isAll ? string.Empty : token,
                UseWebClient = true,
                ClientName = "WEB"
            });
        }
    }

    // youtube.com shows one row of a collapsed shelf and keeps the rest behind "Show more".
    private const int CollapsedShelfCardCount = 3;

    private static void AddWebHomeItems(JsonArray items, HomeRecommendationsPage page, HashSet<string> seen,
        int maxCards, int maxShelfCards)
    {
        if (items == null || maxCards <= 0) return;
        var added = 0;
        foreach (var value in items)
        {
            if (added >= maxCards) return;
            if (value.ValueType != JsonValueType.Object) continue;
            var item = value.GetObject();

            var continuation = GetObjectFromJsonObject(item, "continuationItemRenderer");
            if (continuation != null)
            {
                page.ContinuationToken = ExtractContinuationTokenFromObject(continuation);
                continue;
            }

            // Shelves such as "Breaking news" hold ordinary cards, and one holds Shorts.
            var shelf = GetHomeObject(item, "richSectionRenderer", "content", "richShelfRenderer");
            if (shelf != null)
            {
                ReadShortsShelf(GetHomeArray(shelf, "contents"), page.Shorts);
                // Listing a whole shelf would fill the category with a single game or topic.
                var isCollapsed = GetObjectFromJsonObject(shelf, "showMoreButton") != null;
                AddWebHomeItems(GetHomeArray(shelf, "contents"), page, seen,
                    Math.Min(maxShelfCards, isCollapsed ? CollapsedShelfCardCount : int.MaxValue), maxShelfCards);
                continue;
            }

            var card = ParseWebHomeCard(GetHomeObject(item, "richItemRenderer", "content"));
            if (card == null || IsHomeVideoDismissed(card.VideoId) || !seen.Add(card.VideoId + "|" + card.PlaylistId)) continue;
            page.Videos.Add(card);
            added++;
        }
    }

    private static void ReadShortsShelf(JsonArray items, List<ShortsVideoItem> shorts)
    {
        for (var i = 0; items != null && i < items.Count; i++)
        {
            var item = ParseShortsLockup(GetHomeObject(GetHomeObjectAt(items, i), "richItemRenderer", "content"));
            if (item != null && !IsHomeVideoDismissed(item.VideoId)) shorts.Add(item);
        }
    }

    internal static VideoCardItem ParseWebHomeCard(JsonObject content)
    {
        var video = GetObjectFromJsonObject(content, "videoRenderer");
        if (video != null)
        {
            var card = ParseVideoRenderer(video);
            if (card != null) card.Feedback = ReadCardFeedback(GetObjectFromJsonObject(video, "menu"));
            return card;
        }

        // Read exact paths. Searching a lockup for "a title" or "a url" also finds its menu
        // labels ("Add to queue") and the channel avatar.
        var lockup = GetObjectFromJsonObject(content, "lockupViewModel");
        var type = GetJsonString(lockup, "contentType");
        var isPlaylist = type.EndsWith("_PLAYLIST", StringComparison.Ordinal);
        if (!isPlaylist && !type.EndsWith("_VIDEO", StringComparison.Ordinal)) return null;

        // Mixes and playlists open their first video together with the queue. YouTube also
        // attaches a mix to the watch link of an ordinary music video.
        var watch = GetHomeObject(lockup, "rendererContext", "commandContext", "onTap", "innertubeCommand", "watchEndpoint");
        var contentId = GetJsonString(lockup, "contentId");
        var videoId = isPlaylist ? GetJsonString(watch, "videoId") : contentId;
        if (!IsValidYouTubeVideoId(videoId)) return null;

        var metadata = GetHomeObject(lockup, "metadata", "lockupMetadataViewModel");
        var avatar = GetHomeObject(metadata, "image", "decoratedAvatarViewModel");
        // Collaborations show a stack of avatars instead of one.
        var avatarImage = GetHomeObject(avatar, "avatar", "avatarViewModel")
            ?? GetObjectFromJsonObject(GetHomeObjectAt(GetHomeArray(
                GetHomeObject(metadata, "image", "avatarStackViewModel"), "avatars"), 0), "avatarViewModel");
        var image = GetObjectFromJsonObject(lockup, "contentImage");
        var thumbnail = GetObjectFromJsonObject(image, "thumbnailViewModel")
            ?? GetHomeObject(image, "collectionThumbnailViewModel", "primaryThumbnail", "thumbnailViewModel");

        var item = new VideoCardItem
        {
            VideoId = videoId,
            PlaylistId = isPlaylist ? contentId : GetJsonString(watch, "playlistId"),
            Title = FirstNonEmpty(GetJsonString(GetObjectFromJsonObject(metadata, "title"), "content"),
                Localization.GetString("Untitled")),
            ChannelTitle = GetWebHomeMetadata(metadata, 0, 0),
            ChannelId = GetJsonString(GetHomeObject(avatar, "rendererContext", "commandContext", "onTap",
                "innertubeCommand", "browseEndpoint"), "browseId"),
            ChannelThumbnailUrl = GetWebHomeImage(avatarImage),
            ViewCount = GetWebHomeMetadata(metadata, 1, 0),
            PublishedText = GetWebHomeMetadata(metadata, 1, 1),
            Duration = GetWebHomeBadge(thumbnail),
            ThumbnailUrl = FirstNonEmpty(GetWebHomeImage(thumbnail), BuildMqThumbnailUrl(videoId)),
            WatchedPercent = ExtractWatchedPercent(thumbnail),
            MembersBadge = ReadMembersBadge(lockup),
            Feedback = ReadCardFeedback(GetHomeObject(metadata, "menuButton", "buttonViewModel"))
        };
        ReadSingleRowMetadata(metadata, item);
        return item;
    }

    // The newer cards put everything in one row: channel, collaborators, views, time. The views
    // are an icon with "483"; only their accessibility label is a complete text.
    private static void ReadSingleRowMetadata(JsonObject metadata, VideoCardItem card)
    {
        var rows = GetHomeArray(GetHomeObject(metadata, "metadata", "contentMetadataViewModel"), "metadataRows");
        if (rows == null || GetHomeArray(GetHomeObjectAt(rows, 1), "metadataParts") != null) return;
        var parts = GetHomeArray(GetHomeObjectAt(rows, 0), "metadataParts");
        if (parts == null) return;
        for (var i = 1; i < parts.Count; i++)
        {
            var part = GetHomeObjectAt(parts, i);
            if (GetObjectFromJsonObject(part, "leadingIcon") != null)
                card.ViewCount = GetJsonString(part, "accessibilityLabel");
            else if (i == parts.Count - 1) card.PublishedText = GetJsonString(GetObjectFromJsonObject(part, "text"), "content");
        }
    }

    private static string GetWebHomeMetadata(JsonObject metadata, int row, int part)
    {
        var rows = GetHomeArray(GetHomeObject(metadata, "metadata", "contentMetadataViewModel"), "metadataRows");
        var parts = GetHomeArray(GetHomeObjectAt(rows, row), "metadataParts");
        return GetJsonString(GetObjectFromJsonObject(GetHomeObjectAt(parts, part), "text"), "content");
    }

    private static string GetWebHomeImage(JsonObject viewModel)
    {
        // Sources are listed from the smallest to the largest.
        var sources = GetHomeArray(GetObjectFromJsonObject(viewModel, "image"), "sources");
        return sources == null ? string.Empty : GetJsonString(GetHomeObjectAt(sources, sources.Count - 1), "url");
    }

    // The thumbnail corner: a duration, "LIVE" or "Mix".
    private static string GetWebHomeBadge(JsonObject thumbnail)
    {
        foreach (var obj in EnumerateObjects(GetHomeArray(thumbnail, "overlays"), 200))
        {
            var text = GetJsonString(GetObjectFromJsonObject(obj, "thumbnailBadgeViewModel"), "text");
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }
        return string.Empty;
    }

    private static JsonObject GetHomeObject(JsonObject obj, params string[] path)
    {
        foreach (var key in path) obj = GetObjectFromJsonObject(obj, key);
        return obj;
    }

    private static JsonObject GetHomeObjectAt(JsonArray array, int index)
    {
        return array != null && index >= 0 && index < array.Count && array[index].ValueType == JsonValueType.Object
            ? array[index].GetObject()
            : null;
    }

    private static JsonArray GetHomeArray(JsonObject obj, string key)
    {
        IJsonValue value;
        return obj != null && obj.TryGetValue(key, out value) && value.ValueType == JsonValueType.Array
            ? value.GetArray()
            : null;
    }
}
