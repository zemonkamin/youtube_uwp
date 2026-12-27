using System;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Data;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    // Every icon is a packaged PNG with matching Light and Dark artwork.
    public sealed class YouTubeIcon : ContentControl
    {
        private static readonly Dictionary<string, string> Pictures = new Dictionary<string, string>
        {
            { "Search", "Assets/search.png" },
            { "Settings", "Assets/player/settings.png" },
            { "Account", "Assets/tabbar/user-icon.png" },
            { "Downloads", "Assets/download.png" },
            { "Info", "Assets/info.png" },
            { "Play", "Assets/player/play.png" },
            { "Pause", "Assets/player/pause.png" },
            { "Refresh", "Assets/player/reload.png" },
            { "Back", "Assets/player/back.png" },
            { "Close", "Assets/close.png" },
            { "Check", "Assets/check.png" },
            { "ChevronRight", "Assets/chevron_right.png" },
            { "ChevronLeft", "Assets/chevron_left.png" },
            { "ChevronDown", "Assets/chevron_down.png" },
            { "Add", "Assets/add.png" },
            { "Remove", "Assets/remove.png" },
            { "ArrowUp", "Assets/arrow_up.png" },
            { "History", "Assets/history.png" },
            { "WatchLater", "Assets/watch_later.png" },
            { "Delete", "Assets/delete.png" },
            { "People", "Assets/people.png" },
            { "Globe", "Assets/globe.png" },
            { "Sidebar", "Assets/sidebar.png" },
            { "Playlist", "Assets/playlist.png" },
            { "Queue", "Assets/queue.png" },
            { "Error", "Assets/error.png" },
            { "Lock", "Assets/lock.png" },
            { "NotInterested", "Assets/not_interested.png" },
            { "HideChannel", "Assets/hide_channel.png" },
            { "Repeat", "Assets/repeat.png" },
            { "Ambient", "Assets/ambient.png" },
            { "Volume", "Assets/volume.png" },
            { "Purchases", "Assets/purchases.png" },
            { "Billing", "Assets/billing.png" },
            { "Privacy", "Assets/privacy.png" },
            { "Data", "Assets/data.png" },
            { "Help", "Assets/help.png" },
            { "Terms", "Assets/terms.png" },
            { "Description", "Assets/description.png" },
            { "Captions", "Assets/captions.png" },
            { "Cast", "Assets/cast.png" },
            { "More", "Assets/more_horizontal.png" },
            { "MoreVertical", "Assets/more_vertical.png" }
        };

        private readonly Image _picture = new Image { Stretch = Stretch.Uniform };
        private string _picturePath;

        public YouTubeIcon()
        {
            IsTabStop = false;
            IsHitTestVisible = false;
            Padding = new Thickness(0);
            HorizontalContentAlignment = HorizontalAlignment.Center;
            VerticalContentAlignment = VerticalAlignment.Center;
            _picture.SetBinding(WidthProperty, new Binding { Source = this, Path = new PropertyPath("FontSize") });
            _picture.SetBinding(HeightProperty, new Binding { Source = this, Path = new PropertyPath("FontSize") });
            Content = _picture;
            RegisterPropertyChangedCallback(RequestedThemeProperty, (s, p) => UpdatePictureSource());
            RegisterPropertyChangedCallback(ForegroundProperty, (s, p) => UpdatePictureSource());
            Loaded += (s, e) => { App.ThemeChanged -= OnThemeChanged; App.ThemeChanged += OnThemeChanged; UpdatePictureSource(); };
            Unloaded += (s, e) => App.ThemeChanged -= OnThemeChanged;
        }

        // Keep semantic names so selection marks can change without replacing controls.
        public string Glyph
        {
            get { return (string)GetValue(GlyphProperty); }
            set { SetValue(GlyphProperty, value); }
        }

        public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
            "Glyph", typeof(string), typeof(YouTubeIcon),
            new PropertyMetadata(string.Empty, (s, e) => ((YouTubeIcon)s).ShowPicture()));

        private void ShowPicture()
        {
            _picturePath = null;
            if (string.IsNullOrEmpty(Glyph)) { _picture.Source = null; return; }
            if (!Pictures.TryGetValue(Glyph, out _picturePath))
                throw new ArgumentException("Unknown YouTube icon: " + Glyph);
            UpdatePictureSource();
        }

        private async void OnThemeChanged(object sender, EventArgs e)
        {
            if (Dispatcher.HasThreadAccess) { UpdatePictureSource(); return; }
            // Desktop mini-player icons belong to a separate UI thread.
            try
            {
                await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, UpdatePictureSource);
            }
            catch (Exception) { } // Its window may close while the theme notification is queued.
        }

        private void UpdatePictureSource()
        {
            if (string.IsNullOrEmpty(_picturePath)) return;
            var theme = RequestedTheme;
            // Card menus over thumbnails stay white even on a light page. Foreground
            // also follows the app's primary/secondary text when the menu moves below it.
            var foreground = Foreground as SolidColorBrush;
            if (theme == ElementTheme.Default && foreground != null)
            {
                var color = foreground.Color;
                theme = color.R * 299 + color.G * 587 + color.B * 114 >= 128000
                    ? ElementTheme.Dark : ElementTheme.Light;
            }
            var path = _picturePath;
            if (theme != ElementTheme.Default)
                path = path.Replace("Assets/", theme == ElementTheme.Dark ? "Assets/Dark/" : "Assets/Light/");
            App.SetThemeImageSource(_picture, path);
        }
    }
}
