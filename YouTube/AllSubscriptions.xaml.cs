using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace YouTube
{
    // Every channel of the account, opened with "All" next to the row of channels.
    public sealed partial class AllSubscriptions : Page
    {
        private const string CheckedIcon = "Check";
        private const string NoIcon = " ";

        private static bool _sortsByActivity;
        private List<SubscriptionChannel> _channels;

        public AllSubscriptions()
        {
            InitializeComponent();
            TitleBar.Title = Localization.GetString("AllSubscriptions");
        }

        protected async override void OnNavigatedTo(NavigationEventArgs e)
        {
            tabbar.SetActiveTab(Tabbar.ActiveTab.Subscriptions);
            SystemNavigationManager.GetForCurrentView().BackRequested += SystemBackButton_BackRequested;
            ShowSort();
            LoadingRing.IsActive = true;
            try { _channels = await Config.GetAllSubscriptionsAsync(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[AllSubscriptions] " + ex.Message); }
            LoadingRing.IsActive = false;
            ShowChannels();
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
            SortButton.Content = Localization.GetString(_sortsByActivity ? "SortNewActivity" : "SortAlphabetical") + "  ˅";
        }

        private void ShowChannels()
        {
            if (_channels == null) return;
            var sorted = _channels.OrderBy(c => c.ChannelName, StringComparer.CurrentCultureIgnoreCase);
            ChannelsList.ItemsSource = (_sortsByActivity
                ? sorted.OrderByDescending(c => c.IsLive).ThenByDescending(c => c.HasNewContent)
                : sorted).ToList();
        }

        private void SortButton_Click(object sender, RoutedEventArgs e)
        {
            new ActionSheet()
                .Add(_sortsByActivity ? NoIcon : CheckedIcon, Localization.GetString("SortAlphabetical"), () => SetSort(false))
                .Add(_sortsByActivity ? CheckedIcon : NoIcon, Localization.GetString("SortNewActivity"), () => SetSort(true))
                .Show();
        }

        private void SetSort(bool byActivity)
        {
            _sortsByActivity = byActivity;
            ShowSort();
            ShowChannels();
        }

        private void ChannelsList_ItemClick(object sender, ItemClickEventArgs e)
        {
            var channel = e.ClickedItem as SubscriptionChannel;
            if (channel != null) Frame.Navigate(typeof(Channel), channel.ChannelId);
        }

        private void ChannelIcon_Loaded(object sender, RoutedEventArgs e)
        {
            ShowIcon((Image)sender);
        }

        private void ChannelIcon_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            ((Image)sender).Source = null;
            ShowIcon((Image)sender);
        }

        private static void ShowIcon(Image image)
        {
            var channel = image.DataContext as SubscriptionChannel;
            if (channel != null)
                ChannelIconController.AssignAlways(image, channel.ThumbnailUrl, ChannelIconController.SubscriptionStripDecodeSize);
        }
    }
}
