using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace YouTube
{
    public sealed partial class Settings
    {
        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            HelpSectionText.Text = Localization.GetString("SettingsHelpPolicy");
            // Keep the new account and help links in the original, single settings page.
            if (AccountLinksPanel.Children.Count > 0) return;
            AddSettingsLink(AccountLinksPanel, "Purchases", "SettingsPurchases", "https://www.youtube.com/paid_memberships");
            AddSettingsLink(AccountLinksPanel, "Billing", "SettingsBilling", "https://www.youtube.com/account_billing");
            AddSettingsLink(AccountLinksPanel, "History", "ManageHistory", "https://myactivity.google.com/product/youtube");
            AddSettingsLink(AccountLinksPanel, "Data", "SettingsYourData", "https://myaccount.google.com/yourdata/youtube");
            AddSettingsLink(AccountLinksPanel, "Privacy", "SettingsPrivacy", "https://www.youtube.com/account_privacy");
            AddSettingsLink(HelpLinksPanel, "Help", "SettingsHelp", "https://support.google.com/youtube");
            AddSettingsLink(HelpLinksPanel, "Terms", "SettingsTerms", "https://www.youtube.com/t/terms");
        }

        private static void AddSettingsLink(Panel panel, string icon, string key, string address)
        {
            var layout = new Grid { Margin = new Thickness(18, 8, 18, 8), MinHeight = 36 };
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(23) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.Children.Add(new YouTubeIcon { Glyph = icon, FontSize = 23, Foreground = App.GetThemeBrush("AppPrimaryTextBrush") });
            var label = new TextBlock
            {
                Text = Localization.GetString(key), FontFamily = AppFonts.Regular, FontSize = 16,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush"), TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 8, 0)
            };
            Grid.SetColumn(label, 1);
            layout.Children.Add(label);
            var arrow = new YouTubeIcon { Glyph = "ChevronRight", FontSize = 22, Opacity = 0.8,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(arrow, 2);
            layout.Children.Add(arrow);
            var button = new Button
            {
                Content = layout, Style = (Style)Application.Current.Resources["CardButtonStyle"],
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0), Padding = new Thickness(0)
            };
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(button, label.Text);
            button.Click += async (s, e) => await Windows.System.Launcher.LaunchUriAsync(new Uri(address));
            panel.Children.Add(button);
        }
    }
}
