using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Shapes;

namespace YouTube
{
    public sealed partial class Notifications : Page
    {
        private const double RowHeight = 94;
        private bool _systemBackRegistered;

        public Notifications()
        {
            this.InitializeComponent();
            TitleBar.Title = Localization.GetString("NotificationsTitle");
            NavigationCacheMode = NavigationCacheMode.Enabled;
        }

        protected async override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            RegisterSystemBackButton();
            tabbar.SetActiveTab(Tabbar.ActiveTab.None);
            if (e.NavigationMode == NavigationMode.Back && NotificationsPanel.Children.Count > 0) return;
            await LoadNotificationsAsync();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            UnregisterSystemBackButton();
            base.OnNavigatedFrom(e);
        }

        private void RegisterSystemBackButton()
        {
            try
            {
                var nav = SystemNavigationManager.GetForCurrentView();
                nav.AppViewBackButtonVisibility = Frame != null && Frame.CanGoBack
                    ? AppViewBackButtonVisibility.Visible
                    : AppViewBackButtonVisibility.Collapsed;

                if (!_systemBackRegistered)
                {
                    nav.BackRequested += SystemBackButton_BackRequested;
                    _systemBackRegistered = true;
                }
            }
            catch
            {
            }
        }

        private void UnregisterSystemBackButton()
        {
            try
            {
                if (_systemBackRegistered)
                {
                    SystemNavigationManager.GetForCurrentView().BackRequested -= SystemBackButton_BackRequested;
                    _systemBackRegistered = false;
                }
            }
            catch
            {
            }
        }

        private void SystemBackButton_BackRequested(object sender, BackRequestedEventArgs e)
        {
            if (e.Handled) return;
            if (Frame != null && Frame.CanGoBack)
            {
                e.Handled = true;
                Frame.GoBack();
            }
        }

        private async Task LoadNotificationsAsync()
        {
            ShowLoading();

            try
            {
                Config.LoadUserToken();
                if (string.IsNullOrWhiteSpace(Config.UserToken))
                {
                    HideLoading();
                    if (MainScrollViewer != null) MainScrollViewer.Visibility = Visibility.Collapsed;
                    SignedOutView.Visibility = Visibility.Visible;
                    return;
                }

                SignedOutView.Visibility = Visibility.Collapsed;
                List<NotificationItem> items = null;
                try { items = await Config.GetBellNotificationsAsync(); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Notifications] Bell failed: " + ex.Message); }
                if (items == null || items.Count == 0) items = await Config.GetNotificationsAsync(Config.UserToken, 60);
                if (items == null || items.Count == 0)
                {
                    ShowEmpty(Localization.GetString("NoNotifications"), Localization.GetString("NotificationsNewUpdates"));
                    return;
                }

                AccountNews.MarkNotificationsSeen();
                RenderNotifications(items);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Notifications] Load error: " + ex.Message);
                ShowEmpty(Localization.GetString("CouldNotLoadNotifications"), Localization.GetString("NotificationsTryLater"));
            }
        }

        private void ShowLoading()
        {
            if (MainScrollViewer != null)
                MainScrollViewer.Visibility = Visibility.Collapsed;

            if (EmptyPanel != null)
                EmptyPanel.Visibility = Visibility.Collapsed;

            if (LoadingGrid != null)
                LoadingGrid.Visibility = Visibility.Visible;

            if (LoadingRing != null)
                LoadingRing.IsActive = true;
        }

        private void HideLoading()
        {
            if (LoadingRing != null)
                LoadingRing.IsActive = false;

            if (LoadingGrid != null)
                LoadingGrid.Visibility = Visibility.Collapsed;
        }

        private void ShowEmpty(string title, string subtitle)
        {
            HideLoading();

            if (NotificationsPanel != null)
                NotificationsPanel.Children.Clear();

            if (MainScrollViewer != null)
                MainScrollViewer.Visibility = Visibility.Collapsed;

            if (EmptyTitleText != null)
                EmptyTitleText.Text = string.IsNullOrWhiteSpace(title) ? Localization.GetString("NoNotifications") : title;

            if (EmptySubtitleText != null)
                EmptySubtitleText.Text = string.IsNullOrWhiteSpace(subtitle) ? string.Empty : subtitle;

            if (EmptyPanel != null)
                EmptyPanel.Visibility = Visibility.Visible;
        }

        private void RenderNotifications(List<NotificationItem> items)
        {
            HideLoading();
            NotificationsPanel.Children.Clear();
            string section = null;
            foreach (var item in items)
            {
                if (item == null) continue;
                var itemSection = item.Section;
                if (itemSection != null && itemSection != section)
                {
                    section = itemSection;
                    NotificationsPanel.Children.Add(CreateText(Localization.GetString(section), 14, 1, AppFonts.Medium,
                        "AppSecondaryTextBrush", new Thickness(16, 12, 16, 20)));
                }
                NotificationsPanel.Children.Add(CreateNotificationRow(item));
            }
            MainScrollViewer.Visibility = Visibility.Visible;
            EmptyPanel.Visibility = Visibility.Collapsed;
        }

        private static TextBlock CreateText(string text, double size, int lines, FontFamily font, string brush, Thickness margin)
        {
            return new TextBlock
            {
                Text = text ?? string.Empty,
                FontFamily = font,
                FontSize = size,
                LineHeight = Math.Round(size * 1.27),
                MaxLines = lines,
                Margin = margin,
                TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = App.GetThemeBrush(brush)
            };
        }

        private FrameworkElement CreateNotificationRow(NotificationItem item)
        {
            var row = new Grid { Height = RowHeight, Background = new SolidColorBrush(Windows.UI.Colors.Transparent) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(115) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });

            if (!item.IsRead)
                row.Children.Add(new Ellipse
                {
                    Width = 4,
                    Height = 4,
                    Margin = new Thickness(6, 18, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x3E, 0xA6, 0xFF))
                });

            var avatar = new Image { Stretch = Stretch.UniformToFill };
            ChannelIconController.AssignAlways(avatar, item.AvatarUrl, ChannelIconController.SubscriptionStripDecodeSize);
            row.Children.Add(CreatePicture(avatar, 36, 36, 18, new Thickness(20, 2, 0, 0)));

            var texts = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            if (!string.IsNullOrEmpty(item.Title))
                texts.Children.Add(CreateText(item.Title, 14, 1, AppFonts.Medium, "AppPrimaryTextBrush", new Thickness(0)));
            texts.Children.Add(CreateText(item.Message, 14, string.IsNullOrEmpty(item.Title) ? 3 : 2, AppFonts.Regular,
                "AppPrimaryTextBrush", new Thickness(0)));
            texts.Children.Add(CreateText(item.TimeText, 12, 1, AppFonts.Regular, "AppSecondaryTextBrush", new Thickness(0, 1, 0, 0)));
            Grid.SetColumn(texts, 1);
            row.Children.Add(texts);

            if (!string.IsNullOrEmpty(item.ThumbnailUrl))
            {
                var picture = new Image { Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Center };
                ThumbnailImageLoader.Assign(picture, item.ThumbnailUrl, null, 240);
                var card = CreatePicture(picture, 115, 64, 8, new Thickness(0));
                Grid.SetColumn(card, 2);
                row.Children.Add(card);
            }

            var open = new Button
            {
                Style = (Style)Application.Current.Resources["CardButtonStyle"],
                Content = row,
                Margin = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Tag = item
            };
            open.Click += NotificationRow_Click;
            var root = new Grid();
            root.Children.Add(open);
            if (!string.IsNullOrEmpty(item.VideoId))
            {
                var menu = new Button
                {
                    Style = (Style)Application.Current.Resources["CardMenuButtonStyle"],
                    Margin = new Thickness(0, -10, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                menu.Click += (s, e) => CardMenu.Create(item.VideoId, item.VideoTitle ?? item.Message, item.IsShort).Show();
                root.Children.Add(menu);
            }
            return root;
        }

        private static Grid CreatePicture(Image image, double width, double height, double corner, Thickness margin)
        {
            var grid = new Grid
            {
                Width = width,
                Height = height,
                Margin = margin,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Background = App.GetThemeBrush("VideoPlaceholderBrush")
            };
            grid.Children.Add(image);
            grid.Children.Add(RoundedCorners.Create(corner));
            return grid;
        }

        private void NotificationRow_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var item = button == null ? null : button.Tag as NotificationItem;
            if (item == null || string.IsNullOrWhiteSpace(item.VideoId))
            {
                return;
            }

            Frame.Navigate(item.IsShort ? typeof(Shorts) : typeof(Video), item.VideoId);
        }
    }
}
