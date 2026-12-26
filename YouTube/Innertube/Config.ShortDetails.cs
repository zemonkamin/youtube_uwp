using System;
using System.Threading.Tasks;
using YouTube.Json;

namespace YouTube.Innertube
{
    // What the Shorts page shows around the video and the feed does not carry.
    internal sealed class ShortDetails
    {
        public string ChannelId { get; set; }
        public string Handle { get; set; }
        public string ChannelPicture { get; set; }
        public string Likes { get; set; }
        public string Views { get; set; }
        public string Date { get; set; }
        public string Description { get; set; }
        public string CommentCount { get; set; }
    }
}

public static partial class Config
{
    private const string ShortDetailsFields =
        "contents/twoColumnWatchNextResults/results/results/contents("
        + "videoPrimaryInfoRenderer(viewCount,dateText,videoActions/menuRenderer/topLevelButtons/"
        + "segmentedLikeDislikeButtonViewModel/likeButtonViewModel/likeButtonViewModel/toggleButtonViewModel/"
        + "toggleButtonViewModel/defaultButtonViewModel/buttonViewModel(title)),"
        + "videoSecondaryInfoRenderer(owner/videoOwnerRenderer(thumbnail,navigationEndpoint/browseEndpoint),"
        + "attributedDescription/content)),"
        + "engagementPanels/engagementPanelSectionListRenderer(panelIdentifier,"
        + "header/engagementPanelTitleHeaderRenderer/contextualInfo)";

    // A few kilobytes: the field mask leaves out everything the page does not show.
    internal static async Task<YouTube.Innertube.ShortDetails> GetShortDetailsAsync(string videoId)
    {
        var root = await PostExtrasAsync("next", ShortDetailsFields,
            "\"videoId\":\"" + JsonEscape(videoId) + "\"").ConfigureAwait(false);
        return ReadShortDetails(root);
    }

    internal static YouTube.Innertube.ShortDetails ReadShortDetails(JsonObject root)
    {
        var details = new YouTube.Innertube.ShortDetails();
        var contents = GetHomeArray(GetHomeObject(root, "contents", "twoColumnWatchNextResults", "results", "results"), "contents");
        for (var i = 0; contents != null && i < contents.Count; i++)
        {
            var item = GetHomeObjectAt(contents, i);
            var primary = GetObjectFromJsonObject(item, "videoPrimaryInfoRenderer");
            if (primary != null)
            {
                var views = ExtractTextFromField(GetHomeObject(primary, "viewCount", "videoViewCountRenderer"), "viewCount", string.Empty);
                var end = views.IndexOf(' ');
                details.Views = end > 0 ? views.Substring(0, end) : views;
                details.Date = ExtractTextFromField(primary, "dateText", string.Empty);
                var buttons = GetHomeArray(GetHomeObject(primary, "videoActions", "menuRenderer"), "topLevelButtons");
                for (var j = 0; buttons != null && j < buttons.Count; j++)
                {
                    var like = GetHomeObject(GetHomeObjectAt(buttons, j), "segmentedLikeDislikeButtonViewModel",
                        "likeButtonViewModel", "likeButtonViewModel", "toggleButtonViewModel", "toggleButtonViewModel",
                        "defaultButtonViewModel", "buttonViewModel");
                    if (like != null) details.Likes = GetJsonString(like, "title");
                }
            }

            var secondary = GetObjectFromJsonObject(item, "videoSecondaryInfoRenderer");
            if (secondary == null) continue;
            details.Description = GetJsonString(GetObjectFromJsonObject(secondary, "attributedDescription"), "content");
            var owner = GetHomeObject(secondary, "owner", "videoOwnerRenderer");
            if (owner == null) continue;
            details.ChannelPicture = GetLargestThumbnail(GetObjectFromJsonObject(owner, "thumbnail"));
            var browse = GetHomeObject(owner, "navigationEndpoint", "browseEndpoint");
            details.ChannelId = GetJsonString(browse, "browseId");
            var link = GetJsonString(browse, "canonicalBaseUrl") ?? string.Empty;
            if (link.StartsWith("/@", StringComparison.Ordinal)) details.Handle = Uri.UnescapeDataString(link.Substring(1));
        }

        var panels = GetHomeArray(root, "engagementPanels");
        for (var i = 0; panels != null && i < panels.Count; i++)
        {
            var panel = GetObjectFromJsonObject(GetHomeObjectAt(panels, i), "engagementPanelSectionListRenderer");
            if (panel == null || GetJsonString(panel, "panelIdentifier") != "engagement-panel-comments-section") continue;
            details.CommentCount = ExtractTextFromField(GetHomeObject(panel, "header", "engagementPanelTitleHeaderRenderer"),
                "contextualInfo", string.Empty);
        }
        return details;
    }
}
