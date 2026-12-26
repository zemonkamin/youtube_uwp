using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using YouTube.Json;
using Windows.Storage;

namespace YouTube
{
    // A linked TV.
    internal sealed class LoungeScreen
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }

    // Remote control for YouTube on a TV, through the same service the official apps use. A TV is
    // linked once with the code it shows ("Link with TV code") and remembered afterwards.
    // StateChanged may be raised on any thread.
    internal static class LoungeSession
    {
        private const string Root = "https://www.youtube.com/api/lounge/";
        private const string ScreensSettingKey = "CastScreens";
        private const string DeviceIdSettingKey = "CastDeviceId";
        private const int MaximumSavedScreens = 8;

        private static readonly HttpClient Client = CreateClient();
        private static readonly SemaphoreSlim CommandGate = new SemaphoreSlim(1, 1);
        private static readonly object StateGate = new object();

        private static CancellationTokenSource _connection;
        private static LoungeScreen _screen;
        private static string _token;
        private static string _sessionId;
        private static string _serverSessionId;
        private static int _lastEvent;
        private static int _requestId;
        private static int _commandOffset;

        private static double _position;
        private static DateTimeOffset _positionTime;
        private static bool _screenSeen;

        public static event EventHandler StateChanged;

        public static bool IsConnected { get; private set; }
        public static bool IsPlaying { get; private set; }
        public static bool ScreenIsPresent { get; private set; }
        public static double Duration { get; private set; }

        public static string ScreenName
        {
            get { return _screen == null ? string.Empty : _screen.Name; }
        }

        public static TimeSpan Position
        {
            get
            {
                lock (StateGate)
                {
                    var seconds = _position + (IsPlaying ? (DateTimeOffset.UtcNow - _positionTime).TotalSeconds : 0);
                    if (Duration > 0) seconds = Math.Min(seconds, Duration);
                    return TimeSpan.FromSeconds(Math.Max(0, seconds));
                }
            }
        }

        // --- Linked TVs -----------------------------------------------------------------------

        public static List<LoungeScreen> GetSavedScreens()
        {
            var screens = new List<LoungeScreen>();
            object raw;
            JsonArray saved;
            if (!ApplicationData.Current.LocalSettings.Values.TryGetValue(ScreensSettingKey, out raw)
                || !JsonArray.TryParse(raw as string ?? string.Empty, out saved)) return screens;
            foreach (var value in saved)
            {
                if (value.ValueType != JsonValueType.Object) continue;
                var screen = value.GetObject();
                screens.Add(new LoungeScreen { Id = Read(screen, "id"), Name = Read(screen, "name") });
            }
            return screens;
        }

        public static void ForgetScreen(string id)
        {
            SaveScreens(GetSavedScreens().FindAll(screen => screen.Id != id));
        }

        private static void RememberScreen(LoungeScreen screen)
        {
            var screens = GetSavedScreens().FindAll(saved => saved.Id != screen.Id);
            screens.Insert(0, screen);
            if (screens.Count > MaximumSavedScreens) screens.RemoveRange(MaximumSavedScreens, screens.Count - MaximumSavedScreens);
            SaveScreens(screens);
        }

        private static void SaveScreens(List<LoungeScreen> screens)
        {
            var saved = new JsonArray();
            foreach (var screen in screens)
            {
                var item = new JsonObject();
                item["id"] = JsonValue.CreateStringValue(screen.Id);
                item["name"] = JsonValue.CreateStringValue(screen.Name ?? string.Empty);
                saved.Add(item);
            }
            ApplicationData.Current.LocalSettings.Values[ScreensSettingKey] = saved.Stringify();
        }

        // Returns null when the TV does not recognise the code.
        public static async Task<LoungeScreen> PairAsync(string code)
        {
            var digits = new StringBuilder();
            foreach (var character in code ?? string.Empty)
                if (char.IsDigit(character)) digits.Append(character);
            if (digits.Length != 12) return null;

            using (var response = await Client.PostAsync(Root + "pairing/get_screen",
                Form("pairing_code", digits.ToString())).ConfigureAwait(false))
            {
                if (response.StatusCode == HttpStatusCode.NotFound || response.StatusCode == HttpStatusCode.BadRequest)
                    return null;
                response.EnsureSuccessStatusCode();
                var root = JsonObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                var found = root.GetNamedObject("screen", null);
                var id = Read(found, "screenId");
                if (string.IsNullOrEmpty(id)) return null;
                var name = Read(found, "name");
                var screen = new LoungeScreen { Id = id, Name = string.IsNullOrWhiteSpace(name) ? "YouTube TV" : name };
                RememberScreen(screen);
                return screen;
            }
        }

        // --- Connection -----------------------------------------------------------------------

        public static async Task<bool> ConnectAsync(LoungeScreen screen)
        {
            Disconnect();
            try
            {
                _screen = screen;
                await OpenAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Cast] Connect failed: " + ex.Message);
                _screen = null;
                return false;
            }
            var connection = new CancellationTokenSource();
            _connection = connection;
            IsConnected = true;
            RememberScreen(screen);
            var ignored = Task.Run(() => ListenAsync(connection.Token));
            RaiseStateChanged();
            return true;
        }

        public static void Disconnect()
        {
            var connection = _connection;
            _connection = null;
            if (connection == null) return;
            connection.Cancel();
            var url = BuildUrl("terminate") + "&TYPE=terminate";
            // Keep the point the TV had reached, so that this device can go on from there.
            var reached = Position.TotalSeconds;
            lock (StateGate) { _position = reached; IsPlaying = false; }
            IsConnected = false;
            ScreenIsPresent = false;
            _screen = null;
            var ignored = SendQuietlyAsync(url);
            RaiseStateChanged();
        }

        // The short-lived token is asked for every time; only the TV's id is kept.
        private static async Task OpenAsync()
        {
            using (var response = await Client.PostAsync(Root + "pairing/get_lounge_token_batch",
                Form("screen_ids", _screen.Id)).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var root = JsonObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                _token = Read(root.GetNamedArray("screens").GetObjectAt(0), "loungeToken");
            }

            _sessionId = null;
            _serverSessionId = null;
            _lastEvent = 0;
            _commandOffset = 0;
            _requestId = 1;
            _screenSeen = false;
            using (var response = await Client.PostAsync(BuildUrl("1"), Form("count", "0")).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                using (var reader = new StreamReader(await response.Content.ReadAsStreamAsync().ConfigureAwait(false)))
                    await ReadEventsAsync(reader, CancellationToken.None).ConfigureAwait(false);
            }
            if (string.IsNullOrEmpty(_sessionId)) throw new InvalidOperationException("The TV service opened no session.");
        }

        private static string BuildUrl(string requestId)
        {
            var url = new StringBuilder(Root + "bc/bind?device=REMOTE_CONTROL&app=youtube-desktop&mdx-version=3&VER=8&v=2&CVER=1");
            url.Append("&name=").Append(Uri.EscapeDataString("YouTube (Windows)"));
            url.Append("&id=").Append(GetDeviceId());
            url.Append("&loungeIdToken=").Append(Uri.EscapeDataString(_token ?? string.Empty));
            url.Append("&RID=").Append(requestId);
            if (!string.IsNullOrEmpty(_sessionId))
            {
                url.Append("&SID=").Append(Uri.EscapeDataString(_sessionId));
                url.Append("&gsessionid=").Append(Uri.EscapeDataString(_serverSessionId ?? string.Empty));
                url.Append("&AID=").Append(_lastEvent.ToString(CultureInfo.InvariantCulture));
            }
            return url.ToString();
        }

        private static string GetDeviceId()
        {
            var values = ApplicationData.Current.LocalSettings.Values;
            object id;
            if (values.TryGetValue(DeviceIdSettingKey, out id) && id is string) return (string)id;
            var created = Guid.NewGuid().ToString();
            values[DeviceIdSettingKey] = created;
            return created;
        }

        // The TV reports through one long answer that YouTube closes every few minutes.
        private static async Task ListenAsync(CancellationToken cancellation)
        {
            var failures = 0;
            while (!cancellation.IsCancellationRequested)
            {
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Get, BuildUrl("rpc") + "&CI=0&TYPE=xmlhttp"))
                    using (var response = await Client.SendAsync(request,
                        HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            // The session or its token expired: open a new one for the same TV.
                            await Task.Delay(1000, cancellation).ConfigureAwait(false);
                            await CommandGate.WaitAsync(cancellation).ConfigureAwait(false);
                            try { await OpenAsync().ConfigureAwait(false); }
                            finally { CommandGate.Release(); }
                            failures++;
                        }
                        else
                        {
                            using (cancellation.Register(response.Dispose))
                            using (var reader = new StreamReader(
                                await response.Content.ReadAsStreamAsync().ConfigureAwait(false)))
                                await ReadEventsAsync(reader, cancellation).ConfigureAwait(false);
                            failures = 0;
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (cancellation.IsCancellationRequested) return;
                    failures++;
                    System.Diagnostics.Debug.WriteLine("[Cast] Listening failed: " + ex.Message);
                    try { await Task.Delay(2000, cancellation).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                }
                if (failures >= 5)
                {
                    Disconnect();
                    return;
                }
            }
        }

        // Blocks of "<number of characters>\n<JSON array of [number, [name, arguments...]]>".
        private static async Task ReadEventsAsync(StreamReader reader, CancellationToken cancellation)
        {
            while (!cancellation.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync().ConfigureAwait(false);
                if (line == null) return;
                int length;
                if (!int.TryParse(line.Trim(), out length) || length <= 0) continue;
                var buffer = new char[length];
                var read = await reader.ReadBlockAsync(buffer, 0, length).ConfigureAwait(false);
                JsonArray events;
                if (read < length || !JsonArray.TryParse(new string(buffer), out events)) return;
                foreach (var item in events)
                {
                    if (item.ValueType != JsonValueType.Array) continue;
                    var pair = item.GetArray();
                    if (pair.Count < 2 || pair[1].ValueType != JsonValueType.Array) continue;
                    _lastEvent = (int)pair.GetNumberAt(0);
                    HandleEvent(pair.GetArrayAt(1));
                }
            }
        }

        private static void HandleEvent(JsonArray message)
        {
            if (message.Count == 0 || message[0].ValueType != JsonValueType.String) return;
            var name = message.GetStringAt(0);
            if (name == "c") { _sessionId = message.GetStringAt(1); return; }
            if (name == "S") { _serverSessionId = message.GetStringAt(1); return; }
            var arguments = message.Count > 1 && message[1].ValueType == JsonValueType.Object
                ? message.GetObjectAt(1) : null;

            switch (name)
            {
                case "loungeStatus":
                    // The TV is one of the devices in the room only while YouTube is open on it.
                    ScreenIsPresent = Read(arguments, "devices").IndexOf("LOUNGE_SCREEN", StringComparison.Ordinal) >= 0;
                    _screenSeen |= ScreenIsPresent;
                    break;
                case "loungeScreenDisconnected":
                    ScreenIsPresent = false;
                    break;
                case "nowPlaying":
                case "onStateChange":
                    ScreenIsPresent = true;
                    ReadPlaybackState(arguments);
                    break;
                default:
                    return;
            }
            RaiseStateChanged();
        }

        private static void ReadPlaybackState(JsonObject state)
        {
            lock (StateGate)
            {
                double number;
                if (TryReadNumber(state, "currentTime", out number))
                {
                    _position = number;
                    _positionTime = DateTimeOffset.UtcNow;
                }
                if (TryReadNumber(state, "duration", out number) && number > 0) Duration = number;
                var value = Read(state, "state");
                if (value.Length > 0) IsPlaying = value == "1";
            }
        }

        // --- Commands -------------------------------------------------------------------------

        public static Task PlayVideoAsync(string videoId, string playlistId, TimeSpan position)
        {
            lock (StateGate)
            {
                _position = position.TotalSeconds;
                _positionTime = DateTimeOffset.UtcNow;
                Duration = 0;
            }
            var arguments = new Dictionary<string, string>
            {
                { "videoId", videoId },
                { "currentTime", ((int)position.TotalSeconds).ToString(CultureInfo.InvariantCulture) },
                { "currentIndex", "0" }
            };
            // With the list the TV goes on to the next video even when this app is closed.
            if (string.IsNullOrEmpty(playlistId)) arguments["videoIds"] = videoId;
            else arguments["listId"] = playlistId;
            return SendCommandAsync("setPlaylist", arguments);
        }

        public static Task SetPlayingAsync(bool play)
        {
            return SendCommandAsync(play ? "play" : "pause", null);
        }

        public static Task SeekAsync(TimeSpan position)
        {
            lock (StateGate)
            {
                _position = Math.Max(0, position.TotalSeconds);
                _positionTime = DateTimeOffset.UtcNow;
            }
            return SendCommandAsync("seekTo", new Dictionary<string, string>
            {
                { "newTime", ((int)Math.Max(0, position.TotalSeconds)).ToString(CultureInfo.InvariantCulture) }
            });
        }

        private static async Task SendCommandAsync(string name, Dictionary<string, string> arguments)
        {
            if (!IsConnected) return;
            await CommandGate.WaitAsync().ConfigureAwait(false);
            try
            {
                for (var attempt = 0; attempt < 2 && IsConnected; attempt++)
                {
                    var form = new List<KeyValuePair<string, string>>
                    {
                        new KeyValuePair<string, string>("count", "1"),
                        new KeyValuePair<string, string>("ofs", _commandOffset.ToString(CultureInfo.InvariantCulture)),
                        new KeyValuePair<string, string>("req0__sc", name)
                    };
                    if (arguments != null)
                        foreach (var argument in arguments)
                            form.Add(new KeyValuePair<string, string>("req0_" + argument.Key, argument.Value));

                    _requestId++;
                    using (var response = await Client.PostAsync(
                        BuildUrl(_requestId.ToString(CultureInfo.InvariantCulture)),
                        new FormUrlEncodedContent(form)).ConfigureAwait(false))
                    {
                        if (response.IsSuccessStatusCode)
                        {
                            _commandOffset++;
                            return;
                        }
                        System.Diagnostics.Debug.WriteLine("[Cast] " + name + " returned " + (int)response.StatusCode);
                    }
                    if (attempt == 0) await OpenAsync().ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Cast] " + name + " failed: " + ex.Message);
            }
            finally
            {
                CommandGate.Release();
            }
        }

        private static async Task SendQuietlyAsync(string url)
        {
            try { using (await Client.PostAsync(url, Form("count", "0")).ConfigureAwait(false)) { } }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Cast] Goodbye failed: " + ex.Message); }
        }

        // --- Helpers --------------------------------------------------------------------------

        private static HttpClient CreateClient()
        {
            // No cookies: linking a TV must not depend on, or reveal, the signed-in account.
            var client = new HttpClient(new HttpClientHandler { UseCookies = false })
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
            client.DefaultRequestHeaders.TryAddWithoutValidation("Origin", "https://www.youtube.com");
            return client;
        }

        private static FormUrlEncodedContent Form(string key, string value)
        {
            return new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>(key, value) });
        }

        private static string Read(JsonObject obj, string key)
        {
            IJsonValue value;
            if (obj == null || !obj.TryGetValue(key, out value)) return string.Empty;
            if (value.ValueType == JsonValueType.String) return value.GetString();
            return value.ValueType == JsonValueType.Number
                ? value.GetNumber().ToString(CultureInfo.InvariantCulture) : string.Empty;
        }

        private static bool TryReadNumber(JsonObject obj, string key, out double number)
        {
            return double.TryParse(Read(obj, key), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }

        private static void RaiseStateChanged()
        {
            var handler = StateChanged;
            if (handler != null) handler(null, EventArgs.Empty);
        }
    }
}
