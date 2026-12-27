using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

using Windows.UI.Xaml.Shapes;
using YouTube.Innertube;

namespace YouTube
{
    public sealed partial class Me : Page
    {
        private readonly FastObservableCollection<VideoCardItem> _historyItems =
            new FastObservableCollection<VideoCardItem>();
        private readonly FastObservableCollection<PlaylistItem> _playlistItems =
            new FastObservableCollection<PlaylistItem>();
        private readonly ObservableCollection<YouTubeAccountItem> _accountItems =
            new ObservableCollection<YouTubeAccountItem>();
        private const int MaxHistoryCards = 12;
        private const int ShortsTileDecodeWidth = 160;
        private Frame _frame;
        private string _channelTarget = string.Empty;
        private string _historyAccountKey = string.Empty;
        private string _contentKey = string.Empty;
        private int _loadGeneration;
        private bool _accountsSheetOpen;
        private bool _accountsSheetIsDragging;
        private double _accountsSheetInitialY;
        private double _accountsSheetInitialTransformY;

        public Me()
        {
            this.InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Enabled;
            _frame = Window.Current.Content as Frame;

            HistoryList.ItemsSource = _historyItems;
            PlaylistsList.ItemsSource = _playlistItems;
            AccountsList.ItemsSource = _accountItems;
            AccountsButtonText.Text = Localization.GetString("SwitchAccount");
            GoogleAccountButtonText.Text = Localization.GetString("GoogleAccount");
            YourVideosText.Text = Localization.GetString("YourVideos");
            ViewChannelText.Text = "  •  " + Localization.GetString("ViewChannelShort");
            ShortsTilePictures.Children.Add(CreateTileCorners());
            AccountNews.Changed += (s, e) => ShowUnseenNotifications();
            AccountsSheetTitle.Text = Localization.GetString("SelectAccount");
            DownloadsHeaderText.Text = Localization.GetString("Downloads");
            SignedOutDownloadsText.Text = DownloadsHeaderText.Text;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (tabbar != null)
                tabbar.SetActiveTab(Tabbar.ActiveTab.Account);

            ShowUnseenNotifications();
            await LoadPageAsync();
        }

        private void ShowUnseenNotifications()
        {
            var count = AccountNews.UnseenNotifications;
            BellBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            BellBadgeText.Text = count > 9 ? "9+" : count.ToString();
        }

        private static Grid CreateTileCorners()
        {
            var corners = RoundedCorners.Create(8);
            Grid.SetColumnSpan(corners, 3);
            return corners;
        }

        private async Task LoadPageAsync()
        {
            var generation = ++_loadGeneration;
            try
            {
                await YouTube.Innertube.WebAccountSession.InitializeAsync();
                // The page opens as it was left and is refreshed underneath. The loading cover is
                // only for the first visit, or after the account changed.
                var contentKey = TabPageCache.ContentKey;
                if (_contentKey != contentKey)
                {
                    _contentKey = string.Empty;
                    ShowLoading(true);
                    EmptyText.Visibility = Visibility.Collapsed;
                }
                Config.LoadUserToken();
                var refreshToken = Config.UserToken;
                var historyOwner = YouTube.Innertube.PlaybackResolver.AccountKey;
                if (_historyAccountKey != historyOwner)
                {
                    _historyAccountKey = historyOwner;
                    _historyItems.Clear();
                }

                if (string.IsNullOrWhiteSpace(refreshToken))
                {
                    ApplySignedOutState();
                    return;
                }
                ShowSignedOut(false);

                ApplyCachedProfileImage(refreshToken);

                // Profile is deliberately refreshed here instead of using the short-lived
                // in-memory account cache. This is where avatar changes are detected.
                var profileTask = Config.GetAccountInfoFreshAsync(refreshToken);
                var historyTask = Config.GetHistoryFeedPageAsync(refreshToken, null, MaxHistoryCards);
                var playlistsTask = Config.GetAccountPlaylistsAsync();

                // Each part appears as soon as it arrives instead of with the slowest one.
                var profile = await ResultOrNullAsync(profileTask);
                if (generation != _loadGeneration) return;
                if (profile != null || _contentKey.Length == 0) ApplyProfile(profile);

                var history = await ResultOrNullAsync(historyTask);
                if (generation != _loadGeneration) return;
                if (historyOwner == YouTube.Innertube.PlaybackResolver.AccountKey) ApplyHistory(history);
                ShowLoading(false);

                var playlists = await ResultOrNullAsync(playlistsTask);
                if (generation != _loadGeneration) return;
                ApplyPlaylists(playlists == null ? null : playlists.Items);
                if (profile != null && history != null && playlists != null) _contentKey = contentKey;

                var isEmpty = _historyItems.Count == 0 && _playlistItems.Count == 0;
                if (isEmpty) EmptyText.Text = Localization.GetString("NoData");
                EmptyText.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;

                await UpdateCachedProfileImageAsync(refreshToken, profile);
            }
            finally
            {
                if (generation == _loadGeneration) ShowLoading(false);
            }
        }

        private static async Task<T> ResultOrNullAsync<T>(Task<T> task) where T : class
        {
            try
            {
                return await task;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Me] Request failed: " + ex.Message);
                return null;
            }
        }

        private async void ApplySignedOutState()
        {
            ChannelHandleText.Text = "";
            ShowChannelLink(false);
            _channelTarget = string.Empty;
            ShowShortsTile(null);
            _historyItems.Clear();
            _playlistItems.Clear();
            ShowSignedOut(true);
            try
            {
                var downloads = await DownloadManager.GetItemsAsync();
                SignedOutDownloadsButton.Visibility = downloads.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Me] Downloads: " + ex.Message); }
        }

        private void ShowSignedOut(bool show)
        {
            SignedOutView.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            MeScroller.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        }

        private void ApplyProfile(AccountInfo profile)
        {
            if (profile == null)
            {
                DisplayNameText.Text = Localization.GetString("LoadingFailed");
                ChannelHandleText.Text = "";
                ShowChannelLink(false);
                _channelTarget = string.Empty;
                return;
            }

            DisplayNameText.Text = string.IsNullOrWhiteSpace(profile.DisplayName)
                ? Localization.GetString("NoName")
                : profile.DisplayName;

            if (!string.IsNullOrWhiteSpace(profile.ChannelHandle))
            {
                ChannelHandleText.Text = profile.ChannelHandle.StartsWith("@")
                    ? profile.ChannelHandle
                    : "@" + profile.ChannelHandle;
                _channelTarget = ChannelHandleText.Text;
                ShowChannelLink(true);
            }
            else
            {
                ChannelHandleText.Text = "";
                _channelTarget = string.Empty;
                ShowChannelLink(false);
            }

            if (!string.IsNullOrWhiteSpace(profile.ThumbnailUrl) &&
                !Config.HasCachedAccountAvatar(Config.UserToken))
            {
                try
                {
                    ProfileImageBrush.ImageSource = new BitmapImage(new Uri(profile.ThumbnailUrl));
                }
                catch { }
            }
        }

        private void ShowChannelLink(bool show)
        {
            var visibility = show ? Visibility.Visible : Visibility.Collapsed;
            ViewChannelText.Visibility = visibility;
            ViewChannelArrow.Visibility = visibility;
            YourVideosButton.Visibility = visibility;
        }

        private void ApplyCachedProfileImage(string refreshToken)
        {
            var cachedUri = Config.GetCachedAccountAvatarUri(refreshToken);
            if (string.IsNullOrWhiteSpace(cachedUri))
            {
                return;
            }

            try
            {
                var bitmap = new BitmapImage();
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bitmap.UriSource = new Uri(cachedUri);
                ProfileImageBrush.ImageSource = bitmap;
            }
            catch
            {
            }
        }

        private async Task UpdateCachedProfileImageAsync(string refreshToken, AccountInfo profile)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.ThumbnailUrl))
            {
                return;
            }

            await Config.UpdateCachedAccountAvatarAsync(refreshToken, profile.ThumbnailUrl);

            // Re-read through ms-appdata with IgnoreImageCache so an overwritten file is
            // visible immediately on this profile and on this page's tabbar.
            ApplyCachedProfileImage(refreshToken);
            if (tabbar != null)
            {
                tabbar.RefreshAccountIconFromCache();
            }
        }

        private void ApplyHistory(HistoryFeedPage history)
        {
            if (history == null)
                return;

            ShowShortsTile(history.Groups.FirstOrDefault(g => g.Shorts.Count > 0));
            var items = history.Groups.SelectMany(g => g.Videos)
                .Where(item => item != null && !string.IsNullOrWhiteSpace(item.VideoId)).Take(MaxHistoryCards).ToList();
            // An unchanged list keeps its cards: building them again blinks and blocks the page.
            if (items.Select(item => item.VideoId).SequenceEqual(_historyItems.Select(item => item.VideoId)))
            {
                for (var i = 0; i < items.Count; i++)
                    _historyItems[i].WatchedPercent = items[i].WatchedPercent;
                return;
            }

            _historyItems.Clear();
            var generation = _loadGeneration;
            var ignored = TabPageCache.AddGraduallyAsync(
                _historyItems, items, Dispatcher, () => generation == _loadGeneration);
        }

        // The Shorts of the last day they were watched share one card.
        private void ShowShortsTile(HistoryDateGroup group)
        {
            ShortsTile.Visibility = group == null ? Visibility.Collapsed : Visibility.Visible;
            if (group == null) return;
            ShortsTileCount.Text = Localization.Format("WatchedCountFormat", group.Shorts.Count);
            var pictures = ShortsTilePictures.Children.OfType<Image>().ToList();
            for (var i = 0; i < pictures.Count; i++)
            {
                var item = i < group.Shorts.Count ? group.Shorts[i] : null;
                if (item == null) pictures[i].Source = null;
                else ThumbnailImageLoader.AssignCandidates(pictures[i], ShortsGrid.GetPictures(item.VideoId, item.ThumbnailUrl),
                    ShortsTileDecodeWidth);
            }
        }

        private void ApplyPlaylists(List<PlaylistItem> playlists)
        {
            if (playlists == null)
                return;

            var items = playlists.Where(item => item != null && !string.IsNullOrWhiteSpace(item.PlaylistId)).ToList();
            if (items.Select(PlaylistCardKey).SequenceEqual(_playlistItems.Select(PlaylistCardKey)))
                return;

            _playlistItems.Clear();
            var generation = _loadGeneration;
            var ignored = TabPageCache.AddGraduallyAsync(
                _playlistItems, items, Dispatcher, () => generation == _loadGeneration);
        }

        private static string PlaylistCardKey(PlaylistItem item)
        {
            // Picture addresses are signed again on every request.
            var picture = (item.ThumbnailUrl ?? string.Empty).Split('?')[0];
            return item.PlaylistId + "|" + item.Title + "|" + picture + "|" + item.VideoCountText;
        }

        private void ShowLoading(bool isLoading)
        {
            if (LoadingOverlay != null)
                LoadingOverlay.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;

            if (LoadingRing != null)
                LoadingRing.IsActive = isLoading;
        }

        private void SearchButton_Click(object sender, RoutedEventArgs e)
        {
            _frame?.Navigate(typeof(Searching));
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            _frame?.Navigate(typeof(Settings));
        }

        private void DownloadsHeader_Click(object sender, RoutedEventArgs e)
        {
            _frame?.Navigate(typeof(Downloads));
        }

        private async void AccountsButton_Click(object sender, RoutedEventArgs e)
        {
            Config.LoadUserToken();
            if (string.IsNullOrWhiteSpace(Config.UserToken))
            {
                _frame?.Navigate(typeof(Login));
                return;
            }

            SetAccountsSheetVisibility(true);
            _accountItems.Clear();
            AccountsEmptyText.Visibility = Visibility.Collapsed;
            AccountsLoadingRing.Visibility = Visibility.Visible;
            AccountsLoadingRing.IsActive = true;

            try
            {
                var accounts = await Config.GetYouTubeAccountsAsync(Config.UserToken);
                if (!_accountsSheetOpen)
                {
                    return;
                }

                foreach (var account in accounts)
                {
                    if (account != null)
                    {
                        _accountItems.Add(account);
                    }
                }

                if (_accountItems.Count == 0)
                {
                    AccountsEmptyText.Text = Localization.GetString("AccountsLoadFailed");
                    AccountsEmptyText.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Accounts] UI load failed: " + ex.Message);
                AccountsEmptyText.Text = Localization.GetString("AccountsLoadFailed");
                AccountsEmptyText.Visibility = Visibility.Visible;
            }
            finally
            {
                AccountsLoadingRing.IsActive = false;
                AccountsLoadingRing.Visibility = Visibility.Collapsed;
            }
        }

        private void SetAccountsSheetVisibility(bool show)
        {
            _accountsSheetOpen = show;
            AccountsOverlay.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            AccountsSheet.Visibility = Visibility.Visible;

            var hiddenY = AccountsSheet.DismissDistance;
            var animation = new DoubleAnimation
            {
                From = AccountsSheetTransform.Y,
                To = show ? 0 : hiddenY,
                Duration = new Duration(TimeSpan.FromMilliseconds(220)),
                EnableDependentAnimation = true,
                EasingFunction = new CubicEase
                {
                    EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn
                }
            };

            var storyboard = new Storyboard();
            storyboard.Children.Add(animation);
            Storyboard.SetTarget(animation, AccountsSheetTransform);
            Storyboard.SetTargetProperty(animation, "Y");
            storyboard.Completed += delegate
            {
                if (!show)
                {
                    AccountsSheet.Visibility = Visibility.Collapsed;
                    AccountsOverlay.Visibility = Visibility.Collapsed;
                }
            };
            storyboard.Begin();
        }

        private void AccountsOverlay_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (_accountsSheetOpen)
            {
                SetAccountsSheetVisibility(false);
            }
            e.Handled = true;
        }

        private void AccountsDragArea_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            var element = sender as UIElement;
            if (element != null && element.CapturePointer(e.Pointer))
            {
                _accountsSheetInitialY = e.GetCurrentPoint(element).Position.Y;
                _accountsSheetInitialTransformY = AccountsSheetTransform.Y;
                _accountsSheetIsDragging = true;
                e.Handled = true;
            }
        }

        private void AccountsDragArea_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_accountsSheetIsDragging)
            {
                return;
            }

            var element = sender as UIElement;
            if (element == null)
            {
                return;
            }

            var currentY = e.GetCurrentPoint(element).Position.Y;
            var deltaY = currentY - _accountsSheetInitialY;
            AccountsSheetTransform.Y = AccountsSheet.ClampDragOffset(_accountsSheetInitialTransformY + deltaY);
            e.Handled = true;
        }

        private void AccountsDragArea_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!_accountsSheetIsDragging)
            {
                return;
            }

            _accountsSheetIsDragging = false;
            var element = sender as UIElement;
            if (element != null)
            {
                element.ReleasePointerCapture(e.Pointer);
            }

            SetAccountsSheetVisibility(AccountsSheetTransform.Y <= AccountsSheet.DragDismissThreshold);
            e.Handled = true;
        }

        private async void AccountItem_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var account = button != null ? button.DataContext as YouTubeAccountItem : null;
            if (account == null)
            {
                return;
            }

            if (account.IsSelected)
            {
                SetAccountsSheetVisibility(false);
                return;
            }

            Config.SelectYouTubeAccount(account);
            TabPageCache.Forget();
            _playlistItems.Clear();
            SetAccountsSheetVisibility(false);
            ProfileImageBrush.ImageSource = null;
            await LoadPageAsync();
        }

        private void GoToChannelButton_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(_channelTarget))
                _frame?.Navigate(typeof(Channel), _channelTarget);
        }

        private void HistoryHeader_Click(object sender, RoutedEventArgs e)
        {
            if (_frame == null)
                return;

            var historyPageType = Type.GetType("YouTube.History, YouTube");
            if (historyPageType != null)
            {
                _frame.Navigate(historyPageType);
            }
        }

        private void HistoryThumbnail_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            var image = sender as Image;
            var item = args.NewValue as VideoCardItem;
            if (image == null || item == null)
                return;

            VideoThumbnailController.Assign(image, item.VideoId, item.ThumbnailUrl, 180);
        }

        private void VideoCard_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var item = button != null ? button.DataContext as VideoCardItem : null;

            if (item != null && !string.IsNullOrWhiteSpace(item.VideoId))
                _frame?.Navigate(typeof(Video), item.VideoId);
        }

        private void BellButton_Click(object sender, RoutedEventArgs e)
        {
            _frame?.Navigate(typeof(Notifications));
        }

        private async void GoogleAccountButton_Click(object sender, RoutedEventArgs e)
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri("https://myaccount.google.com/"));
        }

        private void ShortsTile_Click(object sender, RoutedEventArgs e)
        {
            _frame?.Navigate(typeof(History), History.ShortsOnly);
        }

        private void HistoryMenuButton_Click(object sender, RoutedEventArgs e)
        {
            var item = (VideoCardItem)((FrameworkElement)sender).DataContext;
            History.CreateMenu(item, () => _historyItems.Remove(item)).Show();
        }

        private void PlaylistsHeader_Click(object sender, RoutedEventArgs e)
        {
            _frame?.Navigate(typeof(AllPlaylists));
        }

        private async void NewPlaylistButton_Click(object sender, RoutedEventArgs e)
        {
            if (await NewPlaylistDialog.ShowAsync()) await LoadPageAsync();
        }

        private void PlaylistMenuButton_Click(object sender, RoutedEventArgs e)
        {
            PlaylistMenu.Show((PlaylistItem)((FrameworkElement)sender).DataContext);
        }

        private void PlaylistCard_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var item = button != null ? button.DataContext as PlaylistItem : null;

            if (item == null || string.IsNullOrWhiteSpace(item.PlaylistId) || _frame == null)
                return;

            var playlistPageType = Type.GetType("YouTube.Playlist, YouTube");
            if (playlistPageType != null)
            {
                _frame.Navigate(playlistPageType, item);
            }
        }
    }
}
