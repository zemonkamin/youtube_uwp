using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace YouTube
{
    // The GIF of a comment. Should it fail to load, YouTube's own words take its place.
    public sealed class CommentPicture : Grid
    {
        private const double MaxPictureHeight = 160;
        private const double MaxPictureWidth = 240;
        private CommentItem _shown;
        private CommentPicturePlayer _player;
        private ImageBrush _brush;
        private bool _loaded;

        public CommentPicture()
        {
            HorizontalAlignment = HorizontalAlignment.Left;
            Visibility = Visibility.Collapsed;
            DataContextChanged += (s, e) => Show(e.NewValue as CommentItem);
            Loaded += (s, e) => { _loaded = true; Play(); };
            Unloaded += (s, e) => { _loaded = false; Stop(); };
        }

        private void Show(CommentItem comment)
        {
            if (ReferenceEquals(_shown, comment)) return;
            Stop();
            _shown = comment;
            _brush = null;
            Children.Clear();
            if (comment == null || string.IsNullOrEmpty(comment.PictureUrl))
            {
                Visibility = Visibility.Collapsed;
                return;
            }

            var aspect = comment.PictureAspect > 0 ? comment.PictureAspect : 1;
            var width = Math.Min(MaxPictureWidth, MaxPictureHeight * aspect);
            _brush = new ImageBrush { Stretch = Stretch.UniformToFill };
            for (var layer = 0; layer < 2; layer++)
                Children.Add(new Border
                {
                    Width = width,
                    Height = width / aspect,
                    Margin = new Thickness(0, 6, 0, 2),
                    CornerRadius = new CornerRadius(12),
                    Background = layer == 0 ? App.GetThemeBrush("AvatarPlaceholderBrush") : (Brush)_brush
                });
            Visibility = Visibility.Visible;
            Play();
        }

        private void Play()
        {
            if (_loaded && _brush != null && _player == null) _player = CommentPicturePlayer.Join(_shown.PictureUrl, this);
        }

        private void Stop()
        {
            if (_player != null) _player.Leave(this);
            _player = null;
        }

        internal void ShowPicture(ImageSource picture)
        {
            if (_brush == null || ReferenceEquals(_brush.ImageSource, picture)) return;
            _brush.ImageSource = picture;
            // A GIF may be transparent: nothing may shine through from below.
            Children[0].Visibility = Visibility.Collapsed;
        }

        internal void ShowNotice()
        {
            if (_shown == null) return;
            Stop();
            _brush = null;
            Children.Clear();
            Children.Add(new TextBlock
            {
                Text = _shown.PictureNotice,
                Margin = new Thickness(0, 3, 0, 0),
                FontSize = 14,
                FontFamily = (FontFamily)Application.Current.Resources["RobotoFont"],
                TextWrapping = TextWrapping.Wrap,
                Foreground = App.GetThemeBrush("AppSecondaryTextBrush")
            });
        }

        // Whether the person can see it, or could after moving by so many window heights.
        internal bool IsInSight(double windows)
        {
            if (!_loaded || Visibility != Visibility.Visible || Window.Current == null || !Window.Current.Visible) return false;
            for (DependencyObject parent = this; parent != null; parent = VisualTreeHelper.GetParent(parent))
            {
                var element = parent as UIElement;
                if (element != null && element.Visibility == Visibility.Collapsed) return false;
            }
            var window = Window.Current.Bounds.Height;
            var top = TransformToVisual(null).TransformPoint(new Point()).Y;
            return top + ActualHeight > -windows * window && top < (1 + windows) * window;
        }
    }

    // Moves one GIF for all the comments showing it: people often answer with the same ones.
    internal sealed class CommentPicturePlayer
    {
        private const int MaxKeptBytes = 12 * 1024 * 1024;
        private static readonly Dictionary<string, CommentPicturePlayer> Players = new Dictionary<string, CommentPicturePlayer>();
        private static readonly List<KeyValuePair<string, byte[]>> Kept = new List<KeyValuePair<string, byte[]>>();
        private static readonly HttpClient Client = new HttpClient
        {
            MaxResponseContentBufferSize = MaxKeptBytes,
            Timeout = TimeSpan.FromSeconds(30)
        };

        private readonly string _url;
        private readonly List<CommentPicture> _places = new List<CommentPicture>();
        private WriteableBitmap _bitmap;

        private CommentPicturePlayer(string url) { _url = url; }

        internal static CommentPicturePlayer Join(string url, CommentPicture place)
        {
            CommentPicturePlayer player;
            var starts = !Players.TryGetValue(url, out player);
            if (starts) Players[url] = player = new CommentPicturePlayer(url);
            player._places.Add(place);
            if (player._bitmap != null) place.ShowPicture(player._bitmap);
            if (starts) player.Run();
            return player;
        }

        internal void Leave(CommentPicture place) { _places.Remove(place); }

        private bool IsInSight(double windows)
        {
            foreach (var place in _places) if (place.IsInSight(windows)) return true;
            return false;
        }

        private async void Run()
        {
            try
            {
                // The rows of a list come and go in one go: an empty player waits a moment before it ends.
                await Task.Delay(50);
                while (!IsInSight(1))
                {
                    if (_places.Count == 0) return;
                    await Task.Delay(200);
                }
                var file = await LoadAsync(_url);
                var animation = await Task.Run(() => WebPAnimation.Open(file));
                if (animation == null) throw new InvalidOperationException("not a WebP picture");

                var watch = new Stopwatch();
                var looked = Stopwatch.StartNew();
                while (_places.Count > 0)
                {
                    // Looking costs the slow phones time, so not before every picture.
                    if (_bitmap != null && looked.ElapsedMilliseconds >= 300)
                    {
                        if (!IsInSight(0))
                        {
                            await Task.Delay(200);
                            continue;
                        }
                        looked.Restart();
                    }
                    watch.Restart();
                    var stays = await Task.Run(() => animation.ShowNext());
                    if (_bitmap == null) _bitmap = new WriteableBitmap(animation.Width, animation.Height);
                    animation.Pixels.CopyTo(0, _bitmap.PixelBuffer, 0, animation.Pixels.Length);
                    _bitmap.Invalidate();
                    foreach (var place in _places) place.ShowPicture(_bitmap);
                    if (animation.FrameCount == 1) stays = 1000;
                    // Browsers show very short pictures for a tenth of a second. A slow phone gets some rest too.
                    var took = (int)watch.ElapsedMilliseconds;
                    await Task.Delay(Math.Max((stays <= 10 ? 100 : stays) - took, 4 + took / 3));
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[CommentPicture] " + ex.GetType().Name + " " + ex.Message);
                foreach (var place in _places.ToArray()) place.ShowNotice();
            }
            finally
            {
                Players.Remove(_url);
            }
        }

        private static async Task<byte[]> LoadAsync(string url)
        {
            for (var i = 0; i < Kept.Count; i++)
                if (Kept[i].Key == url)
                {
                    var kept = Kept[i];
                    Kept.RemoveAt(i);
                    Kept.Add(kept);
                    return kept.Value;
                }
            var file = await Client.GetByteArrayAsync(url);
            Kept.Add(new KeyValuePair<string, byte[]>(url, file));
            var total = 0;
            foreach (var kept in Kept) total += kept.Value.Length;
            for (; total > MaxKeptBytes && Kept.Count > 1; Kept.RemoveAt(0)) total -= Kept[0].Value.Length;
            return file;
        }
    }
}
