using System.Threading.Tasks;

// Makes a new playlist in the account.
public static partial class Config
{
    internal static async Task<bool> CreatePlaylistAsync(string title, string privacy)
    {
        var accessToken = await RefreshAccessTokenAsync(UserToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(accessToken)) return false;
        var payload = "{\"context\":{" + BuildSavePlaylistTvClientJson() + "},\"title\":\"" + JsonEscape(title)
            + "\",\"privacyStatus\":\"" + privacy + "\"}";
        var json = await PostSavePlaylistTvJsonAsync("playlist/create", payload, accessToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json)) return false;
        InvalidatePlaylistCaches(string.Empty);
        return true;
    }
}
