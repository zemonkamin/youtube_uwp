using System;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace YouTube
{
    // The list of subjects of the settings; each one opens this page again with only its own rows.
    public sealed partial class Settings
    {
        private const string GeneralGroup = "SettingsGeneral";
        private const string AccountGroup = "SwitchAccount";
        private const string QualityGroup = "Quality";
        private const string PlaybackGroup = "SettingsPlayback";
        private const string DataGroup = "SettingsDataSaving";
        private const string DownloadsGroup = "SettingsDownloads";
        // A gauge.
        private const string DataIcon = "F0 M12,3 A10,10 0 0 0 4,19 L5.2,18 A8.4,8.4 0 1 1 18.8,18 L20,19 A10,10 0 0 0 12,3 Z M16.5,8.5 L10.9,12.6 A1.7,1.7 0 1 0 13,14.9 Z";
        private const double RowHeight = 54;

        // Null for the list of subjects.
        private string _group;

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _group = e.Parameter as string;
            if (_group != null && !GetGroups().ContainsKey(_group)) _group = null;
            TitleBar.Actions.Children.Clear();
            TitleBar.Title = Localization.GetString(string.IsNullOrEmpty(_group) ? "Loc_Settings_Text/Text" : _group);
            SettingsRows.Visibility = string.IsNullOrEmpty(_group) ? Visibility.Collapsed : Visibility.Visible;
            GroupRows.Visibility = string.IsNullOrEmpty(_group) ? Visibility.Visible : Visibility.Collapsed;
            if (string.IsNullOrEmpty(_group)) BuildGroups();
            else ShowGroupRows(_group);
        }

        private Dictionary<string, FrameworkElement[]> GetGroups()
        {
            return new Dictionary<string, FrameworkElement[]>
            {
                { AccountGroup, new FrameworkElement[] { WebAccountButton, LogoutRow } },
                { GeneralGroup, new FrameworkElement[] { ThemeRow, LanguageRow, GlassEffectToggleButton,
                    LandscapeNavbarSearchModeToggleButton, SideTabbarToggleButton, ShortsFeatureToggleButton,
                    DiscordPresenceToggleButton, LiveTileToggleButton } },
                { QualityGroup, new FrameworkElement[] { PreferredQualityRow, PreferredShortsQualityRow } },
                { PlaybackGroup, new FrameworkElement[] { ScrubPreviewToggleButton, SponsorMarkersToggleButton,
                    AutoFullscreenLandscapeToggleButton, VideoAmbientEffectToggleButton, ShowDislikesToggleButton,
                    DesktopMiniPlayerWindowToggleButton } },
                { DataGroup, new FrameworkElement[] { ThumbnailQualityRow, ChannelIconsToggleButton } },
                { DownloadsGroup, new FrameworkElement[] { DownloadFolderButton, ClearDownloadedVideosButton } }
            };
        }

        private void ShowGroupRows(string group)
        {
            var shown = GetGroups()[group];
            foreach (FrameworkElement row in SettingsRows.Children)
                if (Array.IndexOf(shown, row) < 0) row.Visibility = Visibility.Collapsed;
            foreach (var row in shown) HideRowIcon(row as Button);
            if (!ResponsiveLayout.IsPhoneDevice) return;
            foreach (var row in new[] { DesktopMiniPlayerWindowToggleButton, DiscordPresenceToggleButton })
                row.Visibility = Visibility.Collapsed;
        }

        // Inside a subject the rows have no icons and start at the edge.
        private static void HideRowIcon(Button row)
        {
            var layout = row == null ? null : row.Content as Grid;
            if (layout == null) return;
            foreach (FrameworkElement child in layout.Children)
            {
                if (Grid.GetColumn(child) == 0 && (child is Image || child is FontIcon)) child.Visibility = Visibility.Collapsed;
                else if (Grid.GetColumn(child) == 1 && child.Margin.Left > 0)
                    child.Margin = new Thickness(0, child.Margin.Top, child.Margin.Right, child.Margin.Bottom);
            }
        }

        private void BuildGroups()
        {
            if (GroupRows.Children.Count > 0) return;
            AddSection("Loc_Account_Text/Text", false);
            AddGroup("", GeneralGroup);
            AddGroup("", AccountGroup);
            AddRow("Assets/notifications.png", "Loc_Notifications_Text/Text", () => NotificationsButton_Click(null, null));
            AddLink("", "SettingsPurchases", "https://www.youtube.com/paid_memberships");
            AddLink("", "SettingsBilling", "https://www.youtube.com/account_billing");
            AddLink("", "ManageHistory", "https://myactivity.google.com/product/youtube");
            AddLink("", "SettingsYourData", "https://myaccount.google.com/yourdata/youtube");
            AddLink("", "SettingsPrivacy", "https://www.youtube.com/account_privacy");

            AddSection("SettingsVideoAudio", true);
            AddGroup("Assets/player/quality.png", QualityGroup);
            AddGroup("", PlaybackGroup);
            AddGroup(DataIcon, DataGroup);
            AddGroup("Assets/download.png", DownloadsGroup);

            AddSection("SettingsHelpPolicy", true);
            AddLink("", "SettingsHelp", "https://support.google.com/youtube");
            AddLink("", "SettingsTerms", "https://www.youtube.com/t/terms");
            AddRow("Assets/info.png", "Loc_About_Text/Text", () => AboutButton_Click(null, null));
        }

        private void AddSection(string key, bool hasLine)
        {
            if (hasLine)
                GroupRows.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 4, 0, 16),
                    Background = App.GetThemeBrush("AppDividerBrush")
                });
            GroupRows.Children.Add(new TextBlock
            {
                Text = Localization.GetString(key),
                FontSize = 18,
                FontFamily = AppFonts.Bold,
                Margin = new Thickness(16, 12, 16, 8),
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
            });
        }

        private void AddRow(string icon, string key, Action action)
        {
            var row = ActionSheet.CreateRow(icon, Localization.GetString(key), null);
            ((FrameworkElement)row.Content).Height = RowHeight;
            row.Margin = new Thickness(0);
            row.Click += (s, e) => action();
            GroupRows.Children.Add(row);
        }

        private void AddGroup(string icon, string group)
        {
            AddRow(icon, group, () => Frame.Navigate(typeof(Settings), group));
        }

        private void AddLink(string icon, string key, string address)
        {
            AddRow(icon, key, async () => await Windows.System.Launcher.LaunchUriAsync(new Uri(address)));
        }
    }
}
