using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using YouTube;
using YouTube.Innertube;
using YouTube.Json;

// The playlists of the account, with the filters above them.
internal sealed class PlaylistsPage
{
    public readonly List<PlaylistItem> Items = new List<PlaylistItem>();
    // "Playlists", "Music", "Mixes"... as YouTube offers them for this account.
    public readonly List<HistoryFilter> Filters = new List<HistoryFilter>();
}

public static partial class Config
{
    // The browser sign-in knows who may see a playlist and offers filters; the TV one does not.
    internal static async Task<PlaylistsPage> GetAccountPlaylistsAsync(string filter = null)
    {
        await WebAccountSession.InitializeAsync().ConfigureAwait(false);
        if (WebAccountSession.IsSignedIn)
        {
            try
            {
                var json = await PostWebFeedBrowseAsync("FEplaylist_aggregation", null, filter).ConfigureAwait(false);
                var page = await Task.Run(() => ParseAccountPlaylists(json)).ConfigureAwait(false);
                if (page.Items.Count > 0 || !string.IsNullOrEmpty(filter)) return page;
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Playlists] WEB failed: " + ex.Message); }
        }
        var result = new PlaylistsPage();
        result.Items.AddRange(await GetMyPlaylistsAsync(UserToken, 50).ConfigureAwait(false));
        return result;
    }

    private static PlaylistsPage ParseAccountPlaylists(string json)
    {
        var page = new PlaylistsPage();
        var root = GetHistoryFeedContents(JsonValue.Parse(json));
        foreach (var obj in EnumerateObjects(root, 200000))
        {
            var chip = GetObjectFromJsonObject(obj, "chipViewModel");
            if (chip != null)
            {
                var filter = GetJsonString(GetHomeObject(chip, "tapCommand", "innertubeCommand", "browseEndpoint"), "params");
                // The first one opens the sort order, which the page has itself.
                if (!string.IsNullOrEmpty(filter))
                    page.Filters.Add(new HistoryFilter { Title = GetJsonString(chip, "text"), Params = Uri.UnescapeDataString(filter) });
                continue;
            }
            var lockup = GetObjectFromJsonObject(obj, "lockupViewModel");
            var id = GetJsonString(lockup, "contentId");
            if (string.IsNullOrEmpty(id)) continue;
            var count = string.Empty;
            foreach (var badge in EnumerateObjects(GetObjectFromJsonObject(lockup, "contentImage"), 400))
            {
                count = GetJsonString(GetObjectFromJsonObject(badge, "thumbnailBadgeViewModel"), "text");
                if (!string.IsNullOrEmpty(count)) break;
            }
            page.Items.Add(new PlaylistItem
            {
                PlaylistId = id,
                Title = GetJsonString(GetHomeObject(lockup, "metadata", "lockupMetadataViewModel", "title"), "content"),
                AuthorName = string.Empty,
                ThumbnailUrl = ExtractFirstUrlFromAnyValue(GetObjectFromJsonObject(lockup, "contentImage")),
                VideoCountText = count ?? string.Empty,
                PrivacyText = ExtractLockupMetadataPart(lockup, 0, 0),
                KindText = ExtractLockupMetadataPart(lockup, 0, 1)
            });
        }
        return page;
    }
}
