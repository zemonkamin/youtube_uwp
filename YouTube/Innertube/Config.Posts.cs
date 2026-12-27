using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using YouTube.Json;
using YouTube;
using YouTube.Innertube;

// Posts of channels: text, pictures, polls and shared videos, and how they are asked for.
// A piece of the text; with an address it is a link.
public sealed class PostTextRun
{
    public string Text { get; set; }
    public string VideoId { get; set; }
    public string ChannelId { get; set; }
    public string Url { get; set; }
}

public sealed class PostImage
{
    public string Url { get; set; }
    // Height divided by width, known before the picture arrives.
    public double Ratio { get; set; }
}

public sealed class PostChoice
{
    public string Text { get; set; }
    public string ImageUrl { get; set; }
    public bool IsCorrect { get; set; }
    public double RatioIfSelected { get; set; }
    public double RatioIfNotSelected { get; set; }
    public string PercentIfSelected { get; set; }
    public string PercentIfNotSelected { get; set; }
    public string SelectAction { get; set; }
    public string DeselectAction { get; set; }
}

public sealed class PostItem
{
    public string PostId { get; set; }
    public string ChannelId { get; set; }
    public string Author { get; set; }
    public string AuthorThumbnailUrl { get; set; }
    public string PublishedText { get; set; }
    public double AgeHours { get; set; }
    public List<PostTextRun> Text { get; private set; }
    public List<PostImage> Images { get; private set; }
    public List<PostChoice> Choices { get; private set; }
    public bool IsQuiz { get; set; }
    public string TotalVotes { get; set; }
    public int VotedIndex { get; set; }
    public VideoCardItem Video { get; set; }
    public string LikeCount { get; set; }
    public bool IsLiked { get; set; }
    public string LikeAction { get; set; }
    public string UnlikeAction { get; set; }
    public string CommentCount { get; set; }
    public string DetailParams { get; set; }

    public PostItem()
    {
        Text = new List<PostTextRun>();
        Images = new List<PostImage>();
        Choices = new List<PostChoice>();
        VotedIndex = -1;
    }
}

// The posts of the official app. YouTube only sends a ready feed of them to its own phone apps,
// which do not accept this app's sign-in, so they are read channel by channel.
public static partial class Config
{
    private const string ChannelPostsParams = "EgVwb3N0c_IGBAoCSgA%3D";
    private const int PostImageSize = 800;
    private const int MaxCachedPostChannels = 80;
    private static readonly TimeSpan PostsCacheAge = TimeSpan.FromMinutes(30);
    private static readonly Dictionary<string, KeyValuePair<DateTime, List<PostItem>>> PostsCache =
        new Dictionary<string, KeyValuePair<DateTime, List<PostItem>>>(StringComparer.Ordinal);

    internal sealed class PostCommentsPage
    {
        internal CommentPage Comments = new CommentPage();
        internal string Continuation = string.Empty;
    }

    internal static void ForgetPosts()
    {
        lock (PostsCache) PostsCache.Clear();
    }

    // The recent posts of these channels, the newest first.
    internal static async Task<List<PostItem>> GetRecentPostsAsync(
        IEnumerable<string> channelIds, double maxAgeDays, int maxPerChannel, CancellationToken cancellation)
    {
        await WebAccountSession.InitializeAsync().ConfigureAwait(false);
        var result = new List<PostItem>();
        using (var gate = new SemaphoreSlim(4))
        {
            var work = channelIds.Select(async channelId =>
            {
                await gate.WaitAsync(cancellation).ConfigureAwait(false);
                try
                {
                    var posts = await GetChannelPostsAsync(channelId).ConfigureAwait(false);
                    lock (result)
                        result.AddRange(posts.Where(p => p.AgeHours <= maxAgeDays * 24).Take(maxPerChannel));
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("[Posts] Channel unavailable: " + ex.Message);
                }
                finally
                {
                    gate.Release();
                }
            }).ToArray();
            await Task.WhenAll(work).ConfigureAwait(false);
        }
        return result.OrderBy(p => p.AgeHours).ToList();
    }

    private static async Task<List<PostItem>> GetChannelPostsAsync(string channelId)
    {
        var key = PlaybackResolver.AccountKey + "|" + Hl + "|" + channelId;
        lock (PostsCache)
        {
            KeyValuePair<DateTime, List<PostItem>> cached;
            if (PostsCache.TryGetValue(key, out cached) && DateTime.UtcNow - cached.Key < PostsCacheAge)
                return cached.Value;
        }

        var json = await GetPostsJsonAsync(channelId, ChannelPostsParams, null).ConfigureAwait(false);
        // A channel without posts answers with another tab, which holds none.
        var posts = await Task.Run(() => ParsePosts(JsonObject.Parse(json))).ConfigureAwait(false);
        lock (PostsCache)
        {
            if (PostsCache.Count >= MaxCachedPostChannels) PostsCache.Clear();
            PostsCache[key] = new KeyValuePair<DateTime, List<PostItem>>(DateTime.UtcNow, posts);
        }
        return posts;
    }

    // The browser session adds the like and vote actions; without it posts are only readable.
    private static async Task<string> GetPostsJsonAsync(string browseId, string browseParams, string continuation)
    {
        if (WebAccountSession.IsSignedIn)
        {
            try
            {
                return await PostWebFeedBrowseAsync(browseId, continuation, browseParams).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Posts] Signed request failed: " + ex.Message);
            }
        }
        // The guest session speaks English unless told otherwise.
        var session = BuildFallbackNotificationsWebSession();
        session.Hl = Hl;
        session.Gl = Gl;
        return await PostWebBrowseAsync(null, browseId, browseParams, continuation, session).ConfigureAwait(false);
    }

    internal static List<PostItem> ParsePosts(JsonObject root)
    {
        var posts = new List<PostItem>();
        CollectPosts(root, posts, new HashSet<string>(StringComparer.Ordinal), 0);
        return posts;
    }

    private static void CollectPosts(IJsonValue value, List<PostItem> posts, HashSet<string> seen, int depth)
    {
        if (value == null || depth > 24) return;
        if (value.ValueType == JsonValueType.Array)
        {
            foreach (var child in value.GetArray()) CollectPosts(child, posts, seen, depth + 1);
            return;
        }
        if (value.ValueType != JsonValueType.Object) return;

        var obj = value.GetObject();
        var renderer = GetObjectFromJsonObject(obj, "backstagePostRenderer") ?? GetObjectFromJsonObject(obj, "postRenderer");
        if (renderer != null)
        {
            var post = ParsePost(renderer);
            if (post != null && seen.Add(post.PostId)) posts.Add(post);
            return;
        }
        foreach (var pair in obj) CollectPosts(pair.Value, posts, seen, depth + 1);
    }

    private static PostItem ParsePost(JsonObject renderer)
    {
        var buttons = GetHomeObject(renderer, "actionButtons", "commentActionButtonsRenderer");
        var like = GetHomeObject(buttons, "likeButton", "toggleButtonRenderer");
        var reply = GetHomeObject(buttons, "replyButton", "buttonRenderer");
        var published = GetPostText(renderer, "publishedTimeText");
        var detail = GetHomeObject(reply, "navigationEndpoint", "browseEndpoint")
            ?? FindPostDetailEndpoint(GetObjectFromJsonObject(renderer, "publishedTimeText"));

        var post = new PostItem
        {
            PostId = GetJsonString(renderer, "postId"),
            Author = GetPostText(renderer, "authorText"),
            AuthorThumbnailUrl = ReadPostImage(GetObjectFromJsonObject(renderer, "authorThumbnail"), 88).Url,
            ChannelId = GetJsonString(GetHomeObject(renderer, "authorEndpoint", "browseEndpoint"), "browseId"),
            PublishedText = published,
            AgeHours = EstimateAgeHours(published),
            LikeCount = GetPostText(renderer, "voteCount"),
            IsLiked = like != null && like.GetNamedBoolean("isToggled", false),
            LikeAction = ReadPostAction(like, "defaultServiceEndpoint"),
            UnlikeAction = ReadPostAction(like, "toggledServiceEndpoint"),
            CommentCount = GetPostText(reply, "text"),
            DetailParams = GetJsonString(detail, "params")
        };
        if (string.IsNullOrWhiteSpace(post.PostId)) return null;

        ReadPostText(GetObjectFromJsonObject(renderer, "contentText"), post.Text);
        ReadPostAttachment(GetObjectFromJsonObject(renderer, "backstageAttachment"), post);
        return post.Text.Count + post.Images.Count + post.Choices.Count > 0 || post.Video != null ? post : null;
    }

    private static JsonObject FindPostDetailEndpoint(JsonObject field)
    {
        var run = GetHomeObjectAt(GetHomeArray(field, "runs"), 0);
        return GetHomeObject(run, "navigationEndpoint", "browseEndpoint");
    }

    private static string ReadPostAction(JsonObject owner, string endpoint)
    {
        return GetJsonString(GetHomeObject(owner, endpoint, "performCommentActionEndpoint"), "action");
    }

    private static string GetPostText(JsonObject obj, string field)
    {
        return obj == null ? string.Empty : ExtractTextFromField(obj, field, string.Empty);
    }

    private static void ReadPostText(JsonObject text, List<PostTextRun> result)
    {
        var runs = GetHomeArray(text, "runs");
        if (runs == null)
        {
            var plain = GetJsonString(text, "simpleText");
            if (!string.IsNullOrEmpty(plain)) result.Add(new PostTextRun { Text = plain });
            return;
        }

        for (var i = 0; i < runs.Count; i++)
        {
            var run = GetHomeObjectAt(runs, i);
            var content = GetJsonString(run, "text");
            if (string.IsNullOrEmpty(content)) continue;
            var endpoint = GetObjectFromJsonObject(run, "navigationEndpoint");
            var browseId = GetJsonString(GetObjectFromJsonObject(endpoint, "browseEndpoint"), "browseId");
            result.Add(new PostTextRun
            {
                Text = content,
                VideoId = GetJsonString(GetObjectFromJsonObject(endpoint, "watchEndpoint"), "videoId"),
                ChannelId = browseId.StartsWith("UC", StringComparison.Ordinal) ? browseId : string.Empty,
                Url = ReadPostLink(GetJsonString(GetObjectFromJsonObject(endpoint, "urlEndpoint"), "url"))
            });
        }
    }

    // Links go through youtube.com/redirect?...&q=<address>.
    private static string ReadPostLink(string url)
    {
        if (string.IsNullOrEmpty(url)) return string.Empty;
        if (url.IndexOf("/redirect?", StringComparison.Ordinal) >= 0)
        {
            var start = url.IndexOf("&q=", StringComparison.Ordinal);
            if (start < 0) start = url.IndexOf("?q=", StringComparison.Ordinal);
            if (start >= 0)
            {
                var end = url.IndexOf('&', start + 3);
                url = Uri.UnescapeDataString(end < 0 ? url.Substring(start + 3) : url.Substring(start + 3, end - start - 3));
            }
        }
        Uri parsed;
        return Uri.TryCreate(url, UriKind.Absolute, out parsed) && (parsed.Scheme == "http" || parsed.Scheme == "https")
            ? url : string.Empty;
    }

    private static void ReadPostAttachment(JsonObject attachment, PostItem post)
    {
        if (attachment == null) return;

        var single = GetObjectFromJsonObject(attachment, "backstageImageRenderer");
        if (single != null) AddPostImage(single, post);

        var images = GetHomeArray(GetObjectFromJsonObject(attachment, "postMultiImageRenderer"), "images");
        for (var i = 0; images != null && i < images.Count; i++)
            AddPostImage(GetObjectFromJsonObject(GetHomeObjectAt(images, i), "backstageImageRenderer"), post);

        var video = GetObjectFromJsonObject(attachment, "videoRenderer");
        if (video != null) post.Video = ParseVideoRenderer(video);

        var quiz = GetObjectFromJsonObject(attachment, "quizRenderer");
        var poll = quiz ?? GetObjectFromJsonObject(attachment, "pollRenderer");
        if (poll == null) return;
        post.IsQuiz = quiz != null;
        post.TotalVotes = GetPostText(poll, "totalVotes");
        var choices = GetHomeArray(poll, "choices");
        for (var i = 0; choices != null && i < choices.Count; i++)
        {
            var choice = GetHomeObjectAt(choices, i);
            if (choice == null) continue;
            if (choice.GetNamedBoolean("isSelected", false)) post.VotedIndex = post.Choices.Count;
            post.Choices.Add(new PostChoice
            {
                Text = GetPostText(choice, "text"),
                ImageUrl = ReadPostImage(GetObjectFromJsonObject(choice, "image"), 176).Url,
                IsCorrect = choice.GetNamedBoolean("isCorrect", false),
                RatioIfSelected = choice.GetNamedNumber("voteRatioIfSelected", 0),
                RatioIfNotSelected = choice.GetNamedNumber("voteRatioIfNotSelected", 0),
                PercentIfSelected = GetPostText(choice, "votePercentageIfSelected"),
                PercentIfNotSelected = GetPostText(choice, "votePercentageIfNotSelected"),
                SelectAction = ReadPostAction(choice, "selectServiceEndpoint"),
                DeselectAction = ReadPostAction(choice, "deselectServiceEndpoint")
            });
        }
    }

    private static void AddPostImage(JsonObject renderer, PostItem post)
    {
        var image = ReadPostImage(GetObjectFromJsonObject(renderer, "image"), PostImageSize);
        if (image.Url.Length > 0) post.Images.Add(image);
    }

    private static PostImage ReadPostImage(JsonObject image, int size)
    {
        var sources = GetHomeArray(image, "thumbnails");
        var largest = sources == null ? null : GetHomeObjectAt(sources, sources.Count - 1);
        var url = GetJsonString(largest, "url");
        if (string.IsNullOrEmpty(url)) return new PostImage { Url = string.Empty, Ratio = 1 };
        if (url.StartsWith("//", StringComparison.Ordinal)) url = "https:" + url;

        // The part after "=" asks for WebP, which Windows 10 Mobile cannot show. With only a size
        // the server sends JPEG or PNG.
        var host = url.IndexOf("://", StringComparison.Ordinal);
        var options = url.IndexOf('=', url.IndexOf('/', host + 3) + 1);
        var isGoogleImage = url.IndexOf("ggpht.com/", StringComparison.Ordinal) > 0
            || url.IndexOf("googleusercontent.com/", StringComparison.Ordinal) > 0;
        if (isGoogleImage) url = (options > 0 ? url.Substring(0, options) : url) + "=s" + size.ToString(CultureInfo.InvariantCulture);

        var width = largest.GetNamedNumber("width", 0);
        var height = largest.GetNamedNumber("height", 0);
        return new PostImage { Url = url, Ratio = width > 0 && height > 0 ? height / width : 1 };
    }

    // "3 days ago" is the only time a post has. The app's own translations supply the word for
    // each unit; anything else is minutes or hours.
    internal static double EstimateAgeHours(string text)
    {
        double number = 0;
        var digits = new string((text ?? string.Empty).SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray());
        if (!double.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out number)) number = 1;

        var words = SplitPostWords(text);
        foreach (var unit in new[]
        {
            new KeyValuePair<string, double>("DaysAgo", 24),
            new KeyValuePair<string, double>("WeeksAgo", 24 * 7),
            new KeyValuePair<string, double>("MonthsAgo", 24 * 30),
            new KeyValuePair<string, double>("YearsAgo", 24 * 365)
        })
        {
            var name = SplitPostWords(Localization.GetString(unit.Key)).OrderByDescending(w => w.Length).FirstOrDefault();
            if (string.IsNullOrEmpty(name)) continue;
            // "mês" and "meses", "day" and "days" share their beginning.
            var stem = name.Substring(0, Math.Min(3, name.Length));
            if (words.Any(w => w.StartsWith(stem, StringComparison.Ordinal))) return number * unit.Value;
        }
        return Math.Min(number, 23);
    }

    private static List<string> SplitPostWords(string text)
    {
        var plain = new StringBuilder();
        foreach (var c in (text ?? string.Empty).ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            plain.Append(char.IsLetter(c) ? c : ' ');
        }
        return plain.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    // Without a continuation: the first page of the post's comments.
    internal static async Task<PostCommentsPage> GetPostCommentsAsync(PostItem post, string continuation)
    {
        await WebAccountSession.InitializeAsync().ConfigureAwait(false);
        return await Task.Run(async () =>
        {
            var page = new PostCommentsPage();
            if (string.IsNullOrEmpty(continuation))
            {
                if (string.IsNullOrEmpty(post.DetailParams)) return page;
                var detail = await GetPostsJsonAsync("FEpost_detail", post.DetailParams, null).ConfigureAwait(false);
                foreach (var obj in EnumerateObjects(JsonObject.Parse(detail), 200000))
                {
                    var section = GetObjectFromJsonObject(obj, "itemSectionRenderer");
                    if (GetJsonString(section, "sectionIdentifier") != "comment-item-section") continue;
                    continuation = ExtractContinuationTokenFromObject(GetObjectFromJsonObject(
                        GetHomeObjectAt(GetHomeArray(section, "contents"), 0), "continuationItemRenderer"));
                    break;
                }
                if (string.IsNullOrEmpty(continuation)) return page;
            }

            var json = await GetPostsJsonAsync(null, null, continuation).ConfigureAwait(false);
            page.Comments = VideoParser.ParseComments(json);
            page.Continuation = page.Comments.Continuation;
            return page;
        }).ConfigureAwait(false);
    }

    internal static string ReadCommentsContinuation(JsonObject root)
    {
        var actions = GetHomeArray(root, "onResponseReceivedEndpoints");
        for (var i = 0; actions != null && i < actions.Count; i++)
        {
            var action = GetHomeObjectAt(actions, i);
            var items = GetHomeArray(GetObjectFromJsonObject(action, "reloadContinuationItemsCommand")
                ?? GetObjectFromJsonObject(action, "appendContinuationItemsAction"), "continuationItems");
            if (items == null) continue;
            var next = GetObjectFromJsonObject(GetHomeObjectAt(items, items.Count - 1), "continuationItemRenderer");
            var token = ExtractContinuationTokenFromObject(next);
            // Answers come with a "show more" button instead.
            if (string.IsNullOrEmpty(token))
                token = ExtractContinuationTokenFromObject(GetObjectFromJsonObject(GetObjectFromJsonObject(
                    GetObjectFromJsonObject(next, "button"), "buttonRenderer"), "command"));
            if (!string.IsNullOrEmpty(token)) return token;
        }
        return string.Empty;
    }

    // Likes and poll votes carry a ready-made action of the signed-in account.
    internal static async Task<bool> PerformPostActionAsync(string action)
    {
        if (string.IsNullOrEmpty(action) || !WebAccountSession.IsSignedIn) return false;
        var actions = new JsonArray();
        actions.Add(JsonValue.CreateStringValue(action));
        var body = new JsonObject();
        body["context"] = BuildBrowserCommentContext("WEB");
        body["actions"] = actions;
        using (var request = CreateBrowserCommentRequest("comment/perform_comment_action", string.Empty, body))
        {
            if (request == null) return false;
            using (var response = await httpClient.SendAsync(request).ConfigureAwait(false))
            {
                System.Diagnostics.Debug.WriteLine("[Posts] Action: " + (int)response.StatusCode);
                return response.IsSuccessStatusCode;
            }
        }
    }
}
