using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace YouTube.Innertube
{
    // Without an account YouTube recommends by "visitor": a number it gives this installation once.
    // What is watched is reported under it, and from then on Home is made of it, as in the official app.
    internal static class GuestSession
    {
        private const string VisitorSetting = "GuestVisitorData";
        private const string WatchedSetting = "GuestHasWatched";
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        private static string _visitor;
        private static bool? _hasWatched;

        internal static string Visitor
        {
            get
            {
                if (_visitor == null) _visitor = Read(VisitorSetting) as string ?? string.Empty;
                return _visitor;
            }
        }

        internal static bool HasWatched
        {
            get
            {
                if (!_hasWatched.HasValue) _hasWatched = Read(WatchedSetting) is bool && Visitor.Length > 0;
                return _hasWatched.Value;
            }
        }

        internal static void RememberWatched()
        {
            if (HasWatched) return;
            _hasWatched = true;
            Write(WatchedSetting, true);
        }

        internal static async Task<string> GetVisitorAsync()
        {
            if (Visitor.Length > 0) return Visitor;
            await Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Visitor.Length > 0) return Visitor;
                var payload = "{\"context\":{\"client\":{\"clientName\":\"WEB\",\"clientVersion\":\"" + Config.GuestWebClientVersion
                    + "\",\"hl\":\"" + Config.Hl + "\",\"gl\":\"" + Config.Gl + "\"}}}";
                using (var request = new HttpRequestMessage(HttpMethod.Post, InnertubeEndpoints.Build("visitor_id", true)))
                {
                    request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                    using (var response = await YouTubeHttpClient.Shared.SendAsync(request).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        var visitor = Config.ReadVisitorData(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                        if (string.IsNullOrEmpty(visitor)) return string.Empty;
                        Write(VisitorSetting, visitor);
                        _visitor = visitor;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Guest] Visitor unavailable: " + ex.Message);
            }
            finally { Gate.Release(); }
            return Visitor;
        }

        private static object Read(string name)
        {
            try
            {
                object value;
                return ApplicationData.Current.LocalSettings.Values.TryGetValue(name, out value) ? value : null;
            }
            catch (Exception) { return null; }
        }

        private static void Write(string name, object value)
        {
            try { ApplicationData.Current.LocalSettings.Values[name] = value; }
            catch (Exception) { }
        }
    }
}
