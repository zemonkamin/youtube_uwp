using System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using YouTube.Innertube;

namespace YouTube
{
    // Google can refuse a sign-in which the phone still holds, for some minutes or for good.
    // Every account request fails meanwhile, so the pages say it instead of staying empty.
    internal static class AccountSessionState
    {
        internal static event Action Changed;
        internal static bool WebEnded { get; private set; }
        internal static bool TvEnded { get; private set; }
        internal static bool Ended { get { return WebEnded || TvEnded; } }

        internal static void ReportWeb(bool ended)
        {
            if (WebEnded == ended) return;
            WebEnded = ended;
            Changed?.Invoke();
        }

        internal static void ReportTv(bool ended)
        {
            if (TvEnded == ended) return;
            TvEnded = ended;
            Changed?.Invoke();
        }
    }

    public sealed class SessionEndedNotice : Grid
    {
        private readonly TextBlock _text;
        private readonly Button _button;

        public SessionEndedNotice()
        {
            Margin = new Thickness(12, 0, 12, 12);
            Padding = new Thickness(12, 10, 12, 10);
            Visibility = Visibility.Collapsed;
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _text = new TextBlock
            {
                Text = Localization.GetString("SessionEnded"),
                FontFamily = AppFonts.Regular,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            _button = new Button
            {
                Content = Localization.GetString("SignInAction"),
                Style = (Style)Application.Current.Resources["CategoryChipButtonStyle"],
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            SetColumn(_button, 1);
            Children.Add(_text);
            Children.Add(_button);
            _button.Click += SignIn_Click;
            Loaded += delegate { AccountSessionState.Changed += State_Changed; Update(); };
            Unloaded += delegate { AccountSessionState.Changed -= State_Changed; };
        }

        private void State_Changed()
        {
            var ignored = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, Update);
        }

        private void Update()
        {
            Background = App.GetThemeBrush("AppSurfaceBrush");
            _text.Foreground = App.GetThemeBrush("AppPrimaryTextBrush");
            _button.Background = App.GetThemeBrush("PrimaryActionBackgroundBrush");
            _button.Foreground = App.GetThemeBrush("PrimaryActionForegroundBrush");
            Visibility = AccountSessionState.Ended ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void SignIn_Click(object sender, RoutedEventArgs e)
        {
            var frame = Window.Current.Content as Frame;
            if (frame == null) return;
            _button.IsEnabled = false;
            try
            {
                if (AccountSessionState.WebEnded)
                {
                    // Ask once more: a refusal which has passed must not cost the sign-in.
                    await WebAccountSession.RefreshBrowserContextAsync(string.Empty);
                    if (!AccountSessionState.WebEnded) return;
                    // The dead cookies would make Google answer the sign-in page with an error.
                    await WebAccountSession.SignOutAsync();
                    frame.Navigate(typeof(GoogleSignIn));
                }
                else if (AccountSessionState.TvEnded) frame.Navigate(typeof(Login), Login.SignInAgain);
            }
            finally { _button.IsEnabled = true; }
        }
    }
}
