using System;
using System.Threading.Tasks;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Markup;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace YouTube
{
    // What the official app shows in the tabs that need an account: a picture, what is missing and
    // a button to sign in. The texts are YouTube's own.
    public sealed class SignInPromo : Grid
    {
        private const string LibraryIcon = "M10,4H4C2.9,4 2,4.9 2,6V18C2,19.1 2.9,20 4,20H20C21.1,20 22,19.1 22,18V8C22,6.9 21.1,6 20,6H12Z";
        private const string SubscriptionsIcon = "M20,8H4V6H20V8M18,2H6V4H18V2M22,12V20C22,21.1 21.1,22 20,22H4C2.9,22 2,21.1 2,20V12C2,10.9 2.9,10 4,10H20C21.1,10 22,10.9 22,12M16,16L10,12.73V19.26L16,16Z";
        private const string NotificationsIcon = "M12,22C13.1,22 14,21.1 14,20H10C10,21.1 10.9,22 12,22M18,16V11C18,7.93 16.37,5.36 13.5,4.68V4C13.5,3.17 12.83,2.5 12,2.5C11.17,2.5 10.5,3.17 10.5,4V4.68C7.64,5.36 6,7.92 6,11V16L4,18V19H20V18L18,16Z";

        private readonly Path _icon = new Path { Stretch = Stretch.Uniform, Width = 90, Height = 80, HorizontalAlignment = HorizontalAlignment.Center };
        private readonly TextBlock _title = CreateText(AppFonts.Bold, 20);
        private readonly TextBlock _text = CreateText(AppFonts.Regular, 14);
        private readonly Button _button;
        private readonly StackPanel _content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 440 };

        public SignInPromo()
        {
            _button = CreateAccentButton(Localization.GetString("SignInAction"));
            _button.HorizontalAlignment = HorizontalAlignment.Center;
            _button.Margin = new Thickness(0, 20, 0, 0);
            _button.Click += (s, e) => OpenSignIn();

            _title.Margin = new Thickness(0, 32, 0, 0);
            _text.Margin = new Thickness(0, 14, 0, 0);
            _content.Margin = new Thickness(28, 24, 28, 24);
            _content.Children.Add(_icon);
            _content.Children.Add(_title);
            _content.Children.Add(_text);
            _content.Children.Add(_button);
            // A finite viewport keeps wrapped text inside the screen. The host fills short
            // pages to center the whole promo, and grows naturally on a short landscape view.
            var host = new Grid();
            host.Children.Add(_content);
            var scroller = new ScrollViewer
            {
                Content = host,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollMode = ScrollMode.Auto,
                HorizontalScrollMode = ScrollMode.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                ZoomMode = ZoomMode.Disabled
            };
            scroller.SizeChanged += (s, e) => host.MinHeight = e.NewSize.Height;
            Children.Add(scroller);
            SetKind("Library");
            Loaded += (s, e) => { App.ThemeChanged += ThemeChanged; ApplyTheme(); };
            Unloaded += (s, e) => App.ThemeChanged -= ThemeChanged;
        }

        // "Library", "Subscriptions" or "Notifications".
        public string Kind
        {
            get { return (string)GetValue(KindProperty); }
            set { SetValue(KindProperty, value); }
        }

        public static readonly DependencyProperty KindProperty = DependencyProperty.Register("Kind", typeof(string),
            typeof(SignInPromo), new PropertyMetadata("Library", (s, e) => ((SignInPromo)s).SetKind((string)e.NewValue)));

        internal static void OpenSignIn()
        {
            var frame = Window.Current.Content as Frame;
            if (frame != null && !(frame.Content is Login)) frame.Navigate(typeof(Login));
        }

        internal static Button CreateAccentButton(string text)
        {
            return new Button
            {
                Style = (Style)Application.Current.Resources["PillButtonStyle"],
                Content = new TextBlock
                {
                    Text = text,
                    FontFamily = AppFonts.Medium,
                    FontSize = 14,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center
                }
            };
        }

        internal static void PaintAccentButton(Button button)
        {
            // The official blue: light with dark text on the dark theme, the other way round on the light one.
            var dark = App.IsDarkTheme;
            button.Background = new SolidColorBrush(dark ? Color.FromArgb(255, 0x3E, 0xA6, 0xFF) : Color.FromArgb(255, 0x06, 0x5F, 0xD4));
            button.BorderThickness = new Thickness(0);
            var text = button.Content as TextBlock;
            if (text != null) text.Foreground = new SolidColorBrush(dark ? Color.FromArgb(255, 0x0F, 0x0F, 0x0F) : Colors.White);
        }

        private void SetKind(string kind)
        {
            _icon.Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry),
                kind == "Subscriptions" ? SubscriptionsIcon : kind == "Notifications" ? NotificationsIcon : LibraryIcon);
            _title.Text = Localization.GetString(kind == "Notifications" ? "Loc_Notifications_Text/Text" : "Promo" + kind + "Title");
            _text.Text = Localization.GetString(kind == "Notifications" ? "NotificationsSignIn" : "Promo" + kind + "Text");
        }

        private void ApplyTheme()
        {
            Background = App.GetThemeBrush("AppBackgroundBrush");
            _icon.Fill = new SolidColorBrush(App.IsDarkTheme ? Color.FromArgb(255, 0x60, 0x60, 0x60) : Color.FromArgb(255, 0xB8, 0xB8, 0xB8));
            _title.Foreground = App.GetThemeBrush("AppPrimaryTextBrush");
            _text.Foreground = App.GetThemeBrush("AppSecondaryTextBrush");
            PaintAccentButton(_button);
        }

        private void ThemeChanged(object sender, EventArgs e) { ApplyTheme(); }

        private static TextBlock CreateText(FontFamily font, double size)
        {
            return new TextBlock
            {
                FontFamily = font,
                FontSize = size,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
        }
    }

    // For a button which only works with an account.
    internal static class SignInPrompt
    {
        // True when nobody is signed in: the person is asked to sign in and the action ends there.
        internal static bool Stops()
        {
            Config.LoadUserToken();
            if (!string.IsNullOrWhiteSpace(Config.UserToken)) return false;
            var ignored = ShowAsync();
            return true;
        }

        internal static async Task ShowAsync()
        {
            try
            {
                var dialog = new ContentDialog
                {
                    Title = Localization.GetString("SignInRequired"),
                    Content = new TextBlock { Text = Localization.GetString("SignInForFeature"), TextWrapping = TextWrapping.Wrap },
                    PrimaryButtonText = Localization.GetString("SignInAction"),
                    SecondaryButtonText = Localization.GetString("Cancel")
                };
                if (await dialog.ShowAsync() == ContentDialogResult.Primary) SignInPromo.OpenSignIn();
            }
            catch (Exception ex)
            {
                // Another dialog is open already.
                System.Diagnostics.Debug.WriteLine("[SignIn] Prompt: " + ex.Message);
            }
        }
    }
}
