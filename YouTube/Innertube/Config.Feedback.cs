using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using YouTube.Json;
using YouTube;
using YouTube.Innertube;

// What a card's menu can tell YouTube: "not interested" and "don't recommend this channel".
// Each token belongs to one card of one account and comes with the feed itself.
public sealed class CardFeedback
{
    public string NotInterestedToken { get; set; }
    public string NotInterestedUndoToken { get; set; }
    public string HideChannelToken { get; set; }
    public string HideChannelUndoToken { get; set; }
    // Takes a video out of the watch history.
    public string RemoveFromHistoryToken { get; set; }
}

public static partial class Config
{
    // The feed is cached for a short while, so a removed card could come back from it.
    private static readonly HashSet<string> DismissedHomeVideos = new HashSet<string>(StringComparer.Ordinal);

    internal static void SetHomeVideoDismissed(string videoId, bool dismissed)
    {
        lock (DismissedHomeVideos)
        {
            if (dismissed) DismissedHomeVideos.Add(videoId);
            else DismissedHomeVideos.Remove(videoId);
        }
    }

    private static bool IsHomeVideoDismissed(string videoId)
    {
        lock (DismissedHomeVideos) return DismissedHomeVideos.Contains(videoId);
    }

    // Understands the three menus a card can have: the current WEB one (listItemViewModel), the
    // older WEB one and the TV one (menuServiceItemRenderer). The icon tells the items apart,
    // because their text is translated.
    private static CardFeedback ReadCardFeedback(JsonObject menu)
    {
        if (menu == null) return null;
        var feedback = new CardFeedback();
        foreach (var obj in EnumerateObjects(menu, 600))
        {
            string icon;
            JsonObject endpoint;
            var item = GetObjectFromJsonObject(obj, "listItemViewModel");
            if (item != null)
            {
                var sources = GetHomeArray(GetObjectFromJsonObject(item, "leadingImage"), "sources");
                icon = GetJsonString(GetObjectFromJsonObject(GetHomeObjectAt(sources, 0), "clientResource"), "imageName");
                endpoint = GetHomeObject(item, "rendererContext", "commandContext", "onTap", "innertubeCommand",
                    "feedbackEndpoint");
            }
            else
            {
                item = GetObjectFromJsonObject(obj, "menuServiceItemRenderer");
                if (item == null) continue;
                icon = GetJsonString(GetObjectFromJsonObject(item, "icon"), "iconType");
                endpoint = GetHomeObject(item, "serviceEndpoint", "feedbackEndpoint");
            }

            var token = GetJsonString(endpoint, "feedbackToken");
            if (string.IsNullOrEmpty(token)) continue;
            if (icon == "HIDE" || icon == "NOT_INTERESTED")
            {
                feedback.NotInterestedToken = token;
                feedback.NotInterestedUndoToken = ReadUndoToken(endpoint);
            }
            else if (icon == "REMOVE")
            {
                feedback.HideChannelToken = token;
                feedback.HideChannelUndoToken = ReadUndoToken(endpoint);
            }
            else if (icon == "DELETE")
            {
                feedback.RemoveFromHistoryToken = token;
            }
        }
        return feedback.NotInterestedToken == null && feedback.HideChannelToken == null
            && feedback.RemoveFromHistoryToken == null ? null : feedback;
    }

    private static string ReadUndoToken(JsonObject endpoint)
    {
        foreach (var obj in EnumerateObjects(GetHomeArray(endpoint, "actions"), 100))
        {
            var token = GetJsonString(GetObjectFromJsonObject(obj, "undoFeedbackEndpoint"), "undoToken");
            if (!string.IsNullOrEmpty(token)) return token;
        }
        return string.Empty;
    }

    // True only when YouTube confirms that it took the feedback in. An undo is sent the same way.
    internal static async Task<bool> SendFeedbackAsync(string feedbackToken)
    {
        if (string.IsNullOrEmpty(feedbackToken)) return false;
        var useWebAccount = WebAccountSession.IsSignedIn;
        var version = useWebAccount
            ? FirstNonEmpty(WebAccountSession.ClientVersion, HomeWebClientVersion)
            : TvPlayerClientVersion;
        var payload = "{\"context\":{\"client\":{\"clientName\":\"" + (useWebAccount ? "WEB" : "TVHTML5")
            + "\",\"clientVersion\":\"" + JsonEscape(version) + "\",\"hl\":\"" + Hl + "\",\"gl\":\"" + Gl
            + "\"}},\"feedbackTokens\":[\"" + JsonEscape(feedbackToken)
            + "\"],\"isFeedbackTokenUnencrypted\":false,\"shouldMerge\":false}";

        using (var request = new HttpRequestMessage(HttpMethod.Post, InnertubeEndpoints.Build("feedback", true)))
        {
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", useWebAccount ? "1" : "7");
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", version);
            request.Headers.TryAddWithoutValidation("User-Agent", useWebAccount ? WebUserAgent : TvUserAgent);
            request.Headers.TryAddWithoutValidation("Accept-Language", Localization.AcceptLanguageHeader);
            if (useWebAccount)
            {
                request.Headers.TryAddWithoutValidation("Referer", WebAccountSession.Origin + "/");
                request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                if (!WebAccountSession.ApplyHeaders(request)) return false;
            }
            else
            {
                var accessToken = await RefreshAccessTokenAsync(UserToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(accessToken)) return false;
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + accessToken);
                ApplySelectedAccountHeader(request, true);
                request.Content = new StringContent(ApplySelectedAccountContext(payload, true), Encoding.UTF8,
                    "application/json");
            }

            using (var response = await httpClient.SendAsync(request).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode) return false;
                JsonObject root;
                if (!JsonObject.TryParse(await response.Content.ReadAsStringAsync().ConfigureAwait(false), out root))
                    return false;
                var result = GetHomeObjectAt(GetHomeArray(root, "feedbackResponses"), 0);
                return result != null && result.GetNamedBoolean("isProcessed", false);
            }
        }
    }
}
