using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace YouTube
{
    // What the three dots of a video or of a Short offer, in the order of the Android app.
    internal static class CardMenu
    {
        private const string WatchLaterPlaylistId = "WL";

        // Adds the rows every card has. The page adds its own afterwards.
        internal static ActionSheet Create(string videoId, string title, bool isShort)
        {
            var sheet = new ActionSheet();
            if (string.IsNullOrWhiteSpace(videoId)) return sheet;
            if (!isShort)
            {
                sheet.Add("Queue", Localization.GetString("AddToQueue"), () =>
                {
                    PlayQueue.Add(videoId, title);
                    Notice.Show(Localization.GetString("AddedToQueue"));
                });
                sheet.Add("WatchLater", Localization.GetString("SaveToWatchLater"), () => SaveToWatchLater(videoId));
                sheet.Add("Assets/save.png", Localization.GetString("SaveToPlaylist"), () =>
                {
                    if (!SignInPrompt.Stops()) ShowPlaylists(videoId);
                });
            }
            sheet.Add("Assets/share.png", Localization.GetString("ShareAction"), () => Share(videoId, title, isShort));
            return sheet;
        }

        private static async void SaveToWatchLater(string videoId)
        {
            if (SignInPrompt.Stops()) return;
            var saved = await SetSavedAsync(WatchLaterPlaylistId, videoId, true);
            Notice.Show(saved
                ? Localization.Format("VideoAddedToPlaylistFormat", Localization.GetString("WatchLater"))
                : Localization.GetString("PlaylistUpdateFailed"));
        }

        private static async Task<bool> SetSavedAsync(string playlistId, string videoId, bool save)
        {
            try { return await Config.SetVideoSavedToPlaylistAsync(Config.UserToken, playlistId, videoId, save); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[CardMenu] Save failed: " + ex.Message);
                return false;
            }
        }

        internal static async void ShowPlaylists(string videoId)
        {
            var sheet = new ActionSheet().AddTitle(Localization.GetString("SaveVideoTo"));
            var ring = new AndroidLoadingRing
            {
                Width = 32,
                Height = 32,
                IsActive = true,
                Margin = new Thickness(0, 24, 0, 40),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            sheet.AddContent(ring);
            sheet.Show();

            List<PlaylistSaveState> states = null;
            try { states = await Config.GetSavePlaylistStatesAsync(Config.UserToken, videoId, 50); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[CardMenu] Playlists failed: " + ex.Message); }
            if (!sheet.IsOpen) return;
            sheet.RemoveContent(ring);
            ring.IsActive = false;
            if (states == null || states.Count == 0)
            {
                sheet.AddContent(ActionSheet.CreateRow(null, Localization.GetString("NoData"), null));
                return;
            }
            foreach (var state in states)
            {
                if (state == null || state.Playlist == null) continue;
                sheet.AddContent(CreatePlaylistRow(state, videoId));
            }
        }

        private static Button CreatePlaylistRow(PlaylistSaveState state, string videoId)
        {
            var row = ActionSheet.CreateRow(SavedIcon(state.ContainsVideo), state.Playlist.Title, null);
            var busy = false;
            row.Click += async (s, e) =>
            {
                if (busy) return;
                busy = true;
                var save = !state.ContainsVideo;
                if (await SetSavedAsync(state.Playlist.PlaylistId, videoId, save))
                {
                    state.ContainsVideo = save;
                    var content = (Grid)row.Content;
                    content.Children.RemoveAt(0);
                    content.Children.Insert(0, ActionSheet.CreateIcon(SavedIcon(save)));
                    Notice.Show(Localization.Format(save ? "VideoAddedToPlaylistFormat" : "VideoRemovedFromPlaylistFormat",
                        state.Playlist.Title));
                }
                else Notice.Show(Localization.GetString("PlaylistUpdateFailed"));
                busy = false;
            };
            return row;
        }

        private static string SavedIcon(bool saved)
        {
            return saved ? "Assets/save_clicked.png" : "Assets/save.png";
        }

        internal static void Share(string videoId, string title, bool isShort)
        {
            ShareLink(isShort ? "https://youtube.com/shorts/" + videoId : "https://youtu.be/" + videoId, title);
        }

        internal static void ShareLink(string link, string title)
        {
            try
            {
                var manager = DataTransferManager.GetForCurrentView();
                TypedEventHandler<DataTransferManager, DataRequestedEventArgs> handler = null;
                handler = (s, e) =>
                {
                    manager.DataRequested -= handler;
                    e.Request.Data.Properties.Title = string.IsNullOrWhiteSpace(title) ? "YouTube" : title;
                    e.Request.Data.SetWebLink(new Uri(link));
                };
                manager.DataRequested += handler;
                DataTransferManager.ShowShareUI();
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[CardMenu] Share failed: " + ex.Message); }
        }
    }

    // Videos the user put in front of what YouTube would play next.
    internal static class PlayQueue
    {
        private static readonly List<KeyValuePair<string, string>> Items = new List<KeyValuePair<string, string>>();

        internal static void Add(string videoId, string title)
        {
            Items.RemoveAll(i => i.Key == videoId);
            Items.Add(new KeyValuePair<string, string>(videoId, title));
        }

        internal static bool HasItems { get { return Items.Count > 0; } }

        internal static string TakeNext(string currentVideoId)
        {
            while (Items.Count > 0)
            {
                var next = Items[0].Key;
                Items.RemoveAt(0);
                if (next != currentVideoId) return next;
            }
            return null;
        }
    }

    // Turns a button of a card template into its three-dot menu: local:CardMenuButton.IsEnabled="True".
    public sealed class CardMenuButton : DependencyObject
    {
        public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
            "IsEnabled", typeof(bool), typeof(CardMenuButton), new PropertyMetadata(false, OnIsEnabledChanged));

        public static bool GetIsEnabled(DependencyObject target) { return (bool)target.GetValue(IsEnabledProperty); }

        public static void SetIsEnabled(DependencyObject target, bool value) { target.SetValue(IsEnabledProperty, value); }

        private static void OnIsEnabledChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
        {
            var button = target as Button;
            if (button == null) return;
            button.Click -= Button_Click;
            if ((bool)e.NewValue) button.Click += Button_Click;
        }

        private static void Button_Click(object sender, RoutedEventArgs e)
        {
            var source = ((FrameworkElement)sender).DataContext as ICardMenuSource;
            if (source != null) CardMenu.Create(source.MenuVideoId, source.MenuTitle, source.MenuIsShort).Show();
        }
    }

    // What a card model tells the three-dot menu.
    internal interface ICardMenuSource
    {
        string MenuVideoId { get; }
        string MenuTitle { get; }
        bool MenuIsShort { get; }
    }

    internal static class CardBadge
    {
        // The corner of the picture is red while the video is live.
        internal static Windows.UI.Xaml.Media.Brush GetBrush(string text)
        {
            return new Windows.UI.Xaml.Media.SolidColorBrush(IsLive(text)
                ? Windows.UI.Color.FromArgb(255, 0xCC, 0x00, 0x33)
                : Windows.UI.Color.FromArgb(0x99, 0, 0, 0));
        }

        internal static string GetText(string text)
        {
            return IsLive(text) ? "((\u2022)) " + text.Trim().ToUpper() : text;
        }

        internal static string GetMembersText(string badge)
        {
            return string.IsNullOrWhiteSpace(badge) ? string.Empty : "\u2605 " + badge.Trim();
        }

        internal static Visibility GetMembersVisibility(string badge)
        {
            return string.IsNullOrWhiteSpace(badge) ? Visibility.Collapsed : Visibility.Visible;
        }

        internal static bool IsLive(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            var value = text.Trim();
            return value.Equals("LIVE", StringComparison.OrdinalIgnoreCase)
                || value.Equals(Localization.GetString("CategoryLive"), StringComparison.CurrentCultureIgnoreCase);
        }
    }
}
