using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using YouTube.Json;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using YouTube.Innertube;

// The Blank Page item template is documented at http://go.microsoft.com/fwlink/?LinkId=234238

namespace YouTube
{
    /// <summary>
    /// An empty page that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class Login : Page
    {
        private const string DeviceCodeScope = "http://gdata.youtube.com https://www.googleapis.com/auth/youtube-paid-content";
        private const string DeviceModel = "ytlr:samsung:smarttv";

        private CancellationTokenSource authCancellation;

        public Login()
        {
            this.InitializeComponent();
            TabPageCache.Forget();
            ChoiceTitle.Text = Localization.GetString("LoginChoiceTitle");
            ChoiceSubtitle.Text = Localization.GetString("LoginChoiceText");
            RecommendedText.Text = Localization.GetString("LoginRecommended");
            EmailTitle.Text = Localization.GetString("LoginEmailTitle");
            EmailText.Text = Localization.GetString("LoginEmailText");
            EmailButton.Content = CreateButtonText("LoginEmailButton");
            EmailNote.Text = Localization.GetString("LoginEmailNote");
            QrTitle.Text = Localization.GetString("QrCode");
            QrText.Text = Localization.GetString("LoginQrText");
            foreach (var key in new[] { "LoginQrLimitFeed", "LoginQrLimitComments", "LoginQrLimitNotifications" })
                QrLimits.Children.Add(CreateLimit(Localization.GetString(key)));
            QrButton.Content = CreateButtonText("LoginQrButton");
            ActivateText.Text = Localization.GetString("LoginActivateHint");
            OtherWayButton.Content = CreateButtonText("LoginOtherWay");
            Loaded += (s, e) => ApplyTheme();
        }

        private static TextBlock CreateButtonText(string key)
        {
            return new TextBlock { Text = Localization.GetString(key), FontFamily = AppFonts.Medium, FontSize = 14,
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        }

        private static Grid CreateLimit(string text)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var dot = new TextBlock { Text = "\u2022", FontSize = 14 };
            var line = new TextBlock { Text = text, FontFamily = AppFonts.Regular, FontSize = 14, LineHeight = 20, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(line, 1);
            row.Children.Add(dot);
            row.Children.Add(line);
            return row;
        }

        private void ApplyTheme()
        {
            SignInPromo.PaintAccentButton(EmailButton);
            EmailCard.BorderBrush = EmailButton.Background;
            var ink = App.GetThemeColor("AppPrimaryTextColor", App.IsDarkTheme ? Windows.UI.Colors.White : Windows.UI.Colors.Black);
            QrButton.Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0x1E, ink.R, ink.G, ink.B));
            RecommendedBadge.Background = EmailButton.Background;
            RecommendedText.Foreground = ((TextBlock)EmailButton.Content).Foreground;
            foreach (Grid row in QrLimits.Children)
                foreach (TextBlock text in row.Children) text.Foreground = App.GetThemeBrush("AppSecondaryTextBrush");
        }

        private void EmailButton_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(GoogleSignIn));
        }

        private async void QrButton_Click(object sender, RoutedEventArgs e)
        {
            ShowCode(true);
            await BeginAuthFlowAsync();
        }

        private void OtherWayButton_Click(object sender, RoutedEventArgs e)
        {
            StopAuthFlow();
            ShowCode(false);
        }

        private void ShowCode(bool show)
        {
            QrView.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            ChoiceView.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>
        /// Invoked when this page is about to be displayed in a Frame.
        /// </summary>
        /// <param name="e">Event data that describes how this page was reached.
        /// This parameter is typically used to configure the page.</param>
        internal const string SignInAgain = "again";

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            SystemNavigationManager.GetForCurrentView().BackRequested += BackRequested;
            // Came back from a sign-in which is done, or one that ended and needs its code again.
            Config.LoadUserToken();
            if (SignInAgain.Equals(e.Parameter))
            {
                ShowCode(true);
                var ignored = BeginAuthFlowAsync();
            }
            else if (!string.IsNullOrEmpty(Config.UserToken)) OpenHome();
        }

        private void BackRequested(object sender, BackRequestedEventArgs e)
        {
            if (e.Handled || QrView.Visibility != Visibility.Visible) return;
            e.Handled = true;
            StopAuthFlow();
            ShowCode(false);
        }

        // The sign-in pages must not be there on the way back.
        internal static void OpenHome()
        {
            var frame = Window.Current.Content as Frame;
            if (frame == null) return;
            frame.Navigate(typeof(Home));
            for (var i = frame.BackStack.Count - 1; i >= 0; i--)
                if (frame.BackStack[i].SourcePageType == typeof(Login) || frame.BackStack[i].SourcePageType == typeof(GoogleSignIn))
                    frame.BackStack.RemoveAt(i);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            SystemNavigationManager.GetForCurrentView().BackRequested -= BackRequested;
            StopAuthFlow();
        }

        private void StopAuthFlow()
        {
            if (authCancellation != null)
            {
                authCancellation.Cancel();
                authCancellation.Dispose();
                authCancellation = null;
            }
        }

        private async void RefreshButton_OnClick(object sender, RoutedEventArgs e)
        {
            await BeginAuthFlowAsync();
        }

        private async Task BeginAuthFlowAsync()
        {
            if (authCancellation != null)
            {
                authCancellation.Cancel();
                authCancellation.Dispose();
            }

            authCancellation = new CancellationTokenSource();
            var token = authCancellation.Token;
            QrImage.Source = null;
            StatusText.Text = Localization.GetString("LoginLoadingQr");

            try
            {
                var flowState = await StartDeviceFlowAsync(token);
                if (flowState == null || string.IsNullOrWhiteSpace(flowState.QrBase64))
                {
                    StatusText.Text = Localization.GetString("LoginQrFailed");
                    return;
                }

                await SetQrImageAsync(flowState.QrBase64);
                UserCodeText.Text = flowState.UserCode ?? "";
                StatusText.Text = Localization.GetString("LoginScanQr");
                await PollTokenAsync(flowState, token);
            }
            catch (OperationCanceledException)
            {
                // Navigation away cancels polling.
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Login error: " + ex.Message);
                StatusText.Text = Localization.Format("ErrorFormat", ex.Message);
            }
        }

        private async Task PollTokenAsync(DeviceFlowState flowState, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                var response = await CheckDeviceTokenAsync(flowState.DeviceCode, token);
                if (!string.IsNullOrWhiteSpace(response.Error))
                {
                    if (string.Equals(response.Error, "authorization_pending", StringComparison.OrdinalIgnoreCase))
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Max(3, flowState.IntervalSeconds)), token);
                        continue;
                    }

                    throw new InvalidOperationException("Sign-in error: " + response.Error);
                }

                if (!string.IsNullOrWhiteSpace(response.RefreshToken) || !string.IsNullOrWhiteSpace(response.AccessToken))
                {
                    var refreshToken = !string.IsNullOrWhiteSpace(response.RefreshToken)
                        ? response.RefreshToken
                        : response.AccessToken;
                    
                    // Save token using Config
                    Config.SetUserToken(refreshToken);
                    
                    StatusText.Text = Localization.GetString("LoginSuccess");
                    
                    OpenHome();
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(Math.Max(3, flowState.IntervalSeconds)), token);
            }
        }

        private async Task<DeviceFlowState> StartDeviceFlowAsync(CancellationToken token)
        {
            var deviceCodeResponse = await GetDeviceCodeAsync(token);
            var qrBase64 = await GetTvQrBase64Async(deviceCodeResponse.UserCode, token);

            return new DeviceFlowState
            {
                DeviceCode = deviceCodeResponse.DeviceCode,
                UserCode = deviceCodeResponse.UserCode,
                QrBase64 = qrBase64,
                IntervalSeconds = deviceCodeResponse.IntervalSeconds
            };
        }

        private async Task<DeviceCodeResponse> GetDeviceCodeAsync(CancellationToken token)
        {
            var response = await OAuthClient.RequestDeviceCodeAsync(
                DeviceCodeScope,
                DeviceModel,
                token);
            return new DeviceCodeResponse
            {
                DeviceCode = response.DeviceCode,
                UserCode = response.UserCode,
                IntervalSeconds = response.IntervalSeconds
            };
        }

        private async Task<string> GetTvQrBase64Async(string userCode, CancellationToken token)
        {
            return await TvSignInClient.GetQrBase64Async(
                userCode,
                Config.Hl,
                Config.Gl,
                token);
        }

        /// <summary>
        /// Безопасно извлекает вложенное строковое значение из JsonObject по цепочке ключей
        /// </summary>
        private static string GetNestedString(JsonObject root, params string[] path)
        {
            if (root == null || path == null || path.Length == 0)
                return null;

            JsonObject current = root;

            for (int i = 0; i < path.Length - 1; i++)
            {
                if (current == null || !current.ContainsKey(path[i]))
                    return null;

                var value = current.GetNamedValue(path[i]);
                if (value?.ValueType != JsonValueType.Object)
                    return null;

                current = value.GetObject();
            }

            // Последний элемент — строка
            if (current == null || !current.ContainsKey(path[path.Length - 1]))
                return null;

            var lastValue = current.GetNamedValue(path[path.Length - 1]);
            return lastValue?.ValueType == JsonValueType.String ? lastValue.GetString() : null;
        }

        private async Task<DeviceTokenResponse> CheckDeviceTokenAsync(string deviceCode, CancellationToken token)
        {
            var response = await OAuthClient.PollDeviceTokenAsync(deviceCode, token);
            return new DeviceTokenResponse
            {
                AccessToken = response.AccessToken,
                RefreshToken = response.RefreshToken,
                Error = response.Error
            };
        }

        private static string GetJsonString(JsonObject obj, string key)
        {
            if (obj == null || !obj.ContainsKey(key))
            {
                return string.Empty;
            }

            var value = obj.GetNamedValue(key);
            return value != null && value.ValueType == JsonValueType.String ? value.GetString() : string.Empty;
        }

        private static int GetJsonNumberAsInt(JsonObject obj, string key, int fallback)
        {
            if (obj == null || !obj.ContainsKey(key))
            {
                return fallback;
            }

            var value = obj.GetNamedValue(key);
            if (value == null || value.ValueType != JsonValueType.Number)
            {
                return fallback;
            }

            return (int)value.GetNumber();
        }

        private static string JsonEscape(string value)
        {
            return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private async Task SetQrImageAsync(string base64)
        {
            if (string.IsNullOrWhiteSpace(base64))
                return;

            try
            {
                var bytes = Convert.FromBase64String(base64);
                var bitmap = new BitmapImage();

                using (var stream = new InMemoryRandomAccessStream())
                {
                    await stream.WriteAsync(bytes.AsBuffer());
                    stream.Seek(0);
                    await bitmap.SetSourceAsync(stream);
                }

                QrImage.Source = bitmap;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("SetQrImage error: " + ex.Message);
                StatusText.Text = Localization.Format("QrDisplayErrorFormat", ex.Message);
            }
        }

        private sealed class DeviceFlowState
        {
            public string DeviceCode { get; set; }
            public string UserCode { get; set; }
            public string QrBase64 { get; set; }
            public int IntervalSeconds { get; set; }
        }

        private sealed class DeviceCodeResponse
        {
            public string DeviceCode { get; set; }
            public string UserCode { get; set; }
            public int IntervalSeconds { get; set; }
        }

        private sealed class DeviceTokenResponse
        {
            public string AccessToken { get; set; }
            public string RefreshToken { get; set; }
            public string Error { get; set; }
        }
    }
}
