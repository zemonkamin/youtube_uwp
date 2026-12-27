using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace YouTube
{
    // Every playlist of the account, opened with the title of the row on the You page.
    public sealed partial class AllPlaylists : Page
    {
        private const int NoFilter = -1;

        private static bool _sortsByName;
        private List<PlaylistItem> _playlists;
        private int _filterIndex = NoFilter;
        private int _loadVersion;

        public AllPlaylists()
        {
            InitializeComponent();
            TitleBar.Title = Localization.GetString("Playlists");
            TitleText.Text = TitleBar.Title;
            TitleBar.ShowTitleWhenScrolled(PlaylistsList);
            NavigationCacheMode = NavigationCacheMode.Enabled;
        }

        protected async override void OnNavigatedTo(NavigationEventArgs e)
        {
            tabbar.SetActiveTab(Tabbar.ActiveTab.Account);
            SystemNavigationManager.GetForCurrentView().BackRequested += SystemBackButton_BackRequested;
            if (e.NavigationMode == NavigationMode.Back && _playlists != null) return;
            ShowSort();
            _filterIndex = NoFilter;
            var page = await LoadAsync(null);
            if (page == null) return;
            FilterChips.Children.Clear();
            for (var i = 0; i < page.Filters.Count; i++)
            {
                var index = i;
                var filter = page.Filters[i];
                var chip = PageChips.Create(filter.Title);
                chip.Click += async (s, args) =>
                {
                    // A second tap takes the filter away.
                    _filterIndex = _filterIndex == index ? NoFilter : index;
                    PageChips.Select(FilterChips, _filterIndex);
                    _playlists = null;
                    PlaylistsList.ItemsSource = null;
                    await LoadAsync(_filterIndex == NoFilter ? null : filter.Params);
                };
                FilterChips.Children.Add(chip);
            }
        }

        // Null when another request replaced this one.
        private async Task<PlaylistsPage> LoadAsync(string filter)
        {
            var version = ++_loadVersion;
            LoadingRing.IsActive = _playlists == null;
            PlaylistsPage page = null;
            try { page = await Config.GetAccountPlaylistsAsync(filter); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[AllPlaylists] " + ex.Message); }
            if (version != _loadVersion) return null;
            LoadingRing.IsActive = false;
            if (page == null) return null;
            _playlists = page.Items;
            ShowPlaylists();
            return page;
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            SystemNavigationManager.GetForCurrentView().BackRequested -= SystemBackButton_BackRequested;
        }

        private void SystemBackButton_BackRequested(object sender, BackRequestedEventArgs e)
        {
            if (e.Handled || !Frame.CanGoBack) return;
            e.Handled = true;
            Frame.GoBack();
        }

        private void ShowSort()
        {
            SortButton.Content = Localization.GetString(_sortsByName ? "SortAlphabetical" : "RecentlyAdded") + "  ˅";
        }

        private void ShowPlaylists()
        {
            if (_playlists == null) return;
            PlaylistsList.ItemsSource = _sortsByName
                ? _playlists.OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase).ToList()
                : _playlists;
        }

        private void SortButton_Click(object sender, RoutedEventArgs e)
        {
            new ActionSheet()
                .AddOption(Localization.GetString("RecentlyAdded"), null, !_sortsByName, () => SetSort(false))
                .AddOption(Localization.GetString("SortAlphabetical"), null, _sortsByName, () => SetSort(true))
                .Show();
        }

        private void SetSort(bool byName)
        {
            _sortsByName = byName;
            ShowSort();
            ShowPlaylists();
        }

        private void PlaylistsList_ItemClick(object sender, ItemClickEventArgs e)
        {
            Frame.Navigate(typeof(Playlist), e.ClickedItem);
        }

        private void MenuButton_Click(object sender, RoutedEventArgs e)
        {
            PlaylistMenu.Show((PlaylistItem)((FrameworkElement)sender).DataContext);
        }
    }
}
