using System;
using System.Text.RegularExpressions;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace YouTube
{
    // The cover of a playlist: the edge of a second card behind it and the number of videos.
    public sealed class PlaylistPicture : Grid
    {
        private const double EdgeHeight = 5;
        private const int DecodeWidth = 240;

        private readonly Image _cover = new Image { Stretch = Stretch.UniformToFill };
        private readonly Border _edge = new Border { CornerRadius = new CornerRadius(8, 8, 0, 0), Opacity = 0.8 };
        private readonly Grid _shade = new Grid { Background = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)) };
        private readonly FontIcon _personalGlyph = CreateGlyph(22);
        private readonly Image _personalImage = new Image { Width = 24, Height = 24, Margin = new Thickness(0, 0, 0, 2) };
        private readonly TextBlock _personalCount = CreateCount();
        private readonly Border _badge = new Border();
        private readonly TextBlock _badgeCount = CreateCount();

        public PlaylistPicture()
        {
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(EdgeHeight) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _edge.Margin = new Thickness(8, 0, 8, 1);
            Children.Add(_edge);

            var card = new Grid { Background = App.GetThemeBrush("VideoPlaceholderBrush") };
            SetRow(card, 1);
            Children.Add(card);
            card.Children.Add(_cover);

            var personal = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            personal.Children.Add(_personalImage);
            personal.Children.Add(_personalGlyph);
            personal.Children.Add(_personalCount);
            _personalCount.HorizontalAlignment = HorizontalAlignment.Center;
            _shade.Children.Add(personal);
            card.Children.Add(_shade);

            var label = new StackPanel { Orientation = Orientation.Horizontal };
            var list = CreateGlyph(11);
            list.Glyph = "\uE142";
            list.Margin = new Thickness(0, 0, 4, 0);
            label.Children.Add(list);
            label.Children.Add(_badgeCount);
            _badge.Child = label;
            _badge.Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0));
            _badge.CornerRadius = new CornerRadius(4);
            _badge.Padding = new Thickness(5, 2, 5, 2);
            _badge.Margin = new Thickness(0, 0, 6, 6);
            _badge.HorizontalAlignment = HorizontalAlignment.Right;
            _badge.VerticalAlignment = VerticalAlignment.Bottom;
            card.Children.Add(_badge);
            card.Children.Add(RoundedCorners.Create(8));

            DataContextChanged += (s, e) => Show(e.NewValue as PlaylistItem);
        }

        private static FontIcon CreateGlyph(double size)
        {
            return new FontIcon
            {
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = size,
                Foreground = new SolidColorBrush(Colors.White)
            };
        }

        private static TextBlock CreateCount()
        {
            return new TextBlock
            {
                FontFamily = AppFonts.Medium,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Colors.White)
            };
        }

        private void Show(PlaylistItem item)
        {
            if (item == null) return;
            ThumbnailImageLoader.AssignCandidates(_cover,
                VideoThumbnailController.GetCoverCandidateUrls(item.ThumbnailUrl), DecodeWidth);
            _edge.Background = item.AccentFrontColor;

            // "70 vídeos" -> "70"
            var count = Regex.Match(item.VideoCountText ?? string.Empty, @"\d[\d.,]*").Value;
            var isLiked = !string.IsNullOrEmpty(item.OverlayIconSource);
            _shade.Visibility = item.IsPersonal ? Visibility.Visible : Visibility.Collapsed;
            _personalCount.Text = count;
            _personalCount.Visibility = count.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _personalImage.Visibility = isLiked ? Visibility.Visible : Visibility.Collapsed;
            _personalGlyph.Visibility = isLiked ? Visibility.Collapsed : Visibility.Visible;
            if (isLiked) _personalImage.Source = new BitmapImage(new System.Uri(item.OverlayIconSource));
            else _personalGlyph.Glyph = item.OverlayIconGlyph;
            _badgeCount.Text = count;
            _badge.Visibility = !item.IsPersonal && count.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // The three dots of a playlist.
    internal static class PlaylistMenu
    {
        internal static void Show(PlaylistItem item)
        {
            var id = item.PlaylistId.StartsWith("VL") ? item.PlaylistId.Substring(2) : item.PlaylistId;
            new ActionSheet()
                .Add("Assets/share.png", Localization.GetString("ShareAction"),
                    () => CardMenu.ShareLink("https://youtube.com/playlist?list=" + id, item.Title))
                .Show();
        }
    }

    internal static class NewPlaylistDialog
    {
        private static readonly string[] PrivacyValues = { "PRIVATE", "UNLISTED", "PUBLIC" };
        private static readonly string[] PrivacyNames = { "PrivacyPrivate", "PrivacyUnlisted", "PrivacyPublic" };

        // True when the playlist exists afterwards.
        internal static async System.Threading.Tasks.Task<bool> ShowAsync()
        {
            var name = new TextBox { PlaceholderText = Localization.GetString("PlaylistNameHint"), MaxLength = 150 };
            var privacy = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 12, 0, 0) };
            foreach (var text in PrivacyNames) privacy.Items.Add(Localization.GetString(text));
            privacy.SelectedIndex = 0;
            var content = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            content.Children.Add(name);
            content.Children.Add(privacy);
            var dialog = new ContentDialog
            {
                Title = Localization.GetString("NewPlaylist"),
                Content = content,
                PrimaryButtonText = Localization.GetString("CreateAction"),
                SecondaryButtonText = Localization.GetString("Cancel"),
                IsPrimaryButtonEnabled = false
            };
            name.TextChanged += (s, e) => dialog.IsPrimaryButtonEnabled = name.Text.Trim().Length > 0;
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;

            var created = false;
            try { created = await Config.CreatePlaylistAsync(name.Text.Trim(), PrivacyValues[privacy.SelectedIndex]); }
            catch (System.Exception ex) { System.Diagnostics.Debug.WriteLine("[NewPlaylist] " + ex.Message); }
            Notice.Show(Localization.GetString(created ? "PlaylistCreated" : "PlaylistCreateFailed"));
            return created;
        }
    }
}
