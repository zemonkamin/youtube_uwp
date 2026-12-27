using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    // Upright Shorts pictures with the title on them, side by side, as in the Android app.
    public sealed class ShortsGrid : Panel
    {
        private const double PictureRatio = 263.0 / 176.0;
        private const double PlainPictureRatio = 230.0 / 139.0;
        private const double MaxTileWidth = 240;
        private const double CornerSize = 12;
        private const int DecodeWidth = 320;

        private int _columns = 2;
        private readonly Dictionary<FrameworkElement, ShelfTile> _shelfTiles = new Dictionary<FrameworkElement, ShelfTile>();

        private sealed class ShelfTile
        {
            internal Grid Root;
            internal Grid Preview;
            internal Grid Corners;
            internal Border Shade;
            internal StackPanel Overlay;
            internal StackPanel Caption;
            internal TextBlock Title;
            internal TextBlock Detail;
            internal Button Menu;
            internal RectangleGeometry Crop = new RectangleGeometry();
            internal bool? HasCaption;
        }

        private sealed class ShelfLayout
        {
            internal bool Wide;
            internal int Columns;
            internal int VisibleCount;
            internal double Gap;
            internal double Left;
            internal Size TileSize;
        }

        public ShortsGrid()
        {
            Loaded += (s, e) => { if (IsShelf) { App.ThemeChanged += ShelfThemeChanged; RefreshShelfPalette(); } };
            Unloaded += (s, e) => App.ThemeChanged -= ShelfThemeChanged;
        }

        // Pictures per row on a phone held upright; a wide window gets more.
        public int Columns
        {
            get { return _columns; }
            set { _columns = value; }
        }

        public bool ShowsViews { get; set; }

        // The Shorts tab of a channel: pictures almost touching, with the views and no title.
        public bool IsPlain { get; set; }
        public bool IsShelf { get; set; }

        private double Gap { get { return IsPlain ? 1 : 8; } }

        internal event Action<ShortsVideoItem> ItemClick;

        // What the page adds to the three-dot menu of a picture.
        internal Action<ActionSheet, ShortsVideoItem> MenuExtra { get; set; }

        internal int Count { get { return Children.Count; } }

        internal void SetItems(IEnumerable<ShortsVideoItem> items)
        {
            _shelfTiles.Clear();
            Children.Clear();
            AddItems(items);
        }

        internal void AddItems(IEnumerable<ShortsVideoItem> items)
        {
            foreach (var item in items) Children.Add(CreateTile(item));
        }

        internal void Remove(ShortsVideoItem item)
        {
            var tile = Children.OfType<FrameworkElement>().FirstOrDefault(c => ReferenceEquals(c.Tag, item));
            if (tile != null)
            {
                _shelfTiles.Remove(tile);
                Children.Remove(tile);
            }
        }

        private FrameworkElement CreateTile(ShortsVideoItem item)
        {
            if (IsShelf) return CreateShelfTile(item);
            var picture = new Image
            {
                Stretch = Stretch.UniformToFill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            ThumbnailImageLoader.AssignCandidates(picture, GetPictures(item.VideoId, item.ThumbnailUrl), DecodeWidth);

            var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            gradient.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, 0, 0, 0), Offset = 0 });
            gradient.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0xB0, 0, 0, 0), Offset = 1 });

            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 8, 8) };
            if (!IsPlain && !string.IsNullOrEmpty(item.Title))
                texts.Children.Add(CreateText(item.Title, _columns > 2 ? 12 : 14, 2, AppFonts.Medium));
            if (ShowsViews && !string.IsNullOrEmpty(item.ViewCount))
                texts.Children.Add(CreateText(item.ViewCount, 12, 1, AppFonts.Regular));

            var layers = new Grid { Background = App.GetThemeBrush("VideoPlaceholderBrush") };
            layers.Children.Add(picture);
            layers.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Bottom, Height = 96, Background = gradient });
            layers.Children.Add(texts);
            if (!IsPlain) layers.Children.Add(RoundedCorners.Create(CornerSize));

            var open = new Button
            {
                Style = (Style)Application.Current.Resources["CardButtonStyle"],
                Content = layers,
                Padding = new Thickness(0),
                Margin = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch
            };
            AutomationProperties.SetName(open, item.Title ?? string.Empty);
            open.Click += (s, e) =>
            {
                var handler = ItemClick;
                if (handler != null) handler(item);
            };

            var tile = new Grid { Tag = item };
            tile.Children.Add(open);
            if (_columns <= 2 || IsPlain) tile.Children.Add(CreateMenuButton(item));
            return tile;
        }

        private FrameworkElement CreateShelfTile(ShortsVideoItem item)
        {
            var picture = new Image { Stretch = Stretch.UniformToFill };
            ThumbnailImageLoader.AssignCandidates(picture, GetPictures(item.VideoId, item.ThumbnailUrl), DecodeWidth);
            var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            gradient.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, 0, 0, 0), Offset = 0 });
            gradient.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0xD9, 0, 0, 0), Offset = 1 });
            var shade = new Border { Height = 96, VerticalAlignment = VerticalAlignment.Bottom, Background = gradient };
            var overlay = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 10) };
            var overlayTitle = CreateText(item.Title ?? string.Empty, 14, 2, AppFonts.Medium);
            overlayTitle.LineHeight = 18;
            overlayTitle.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            overlayTitle.MaxHeight = 36;
            overlay.Children.Add(overlayTitle);
            if (ShowsViews && !string.IsNullOrEmpty(item.ViewCount))
                overlay.Children.Add(CreateText(item.ViewCount, 12, 1, AppFonts.Regular));
            var preview = new Grid();
            preview.Children.Add(picture);
            preview.Children.Add(shade);
            preview.Children.Add(overlay);
            var corners = RoundedCorners.Create(CornerSize);
            preview.Children.Add(corners);

            var title = CreateText(item.Title ?? string.Empty, 14, 2, AppFonts.Medium);
            title.LineHeight = 18;
            title.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            title.Height = 36;
            var detail = CreateText(!string.IsNullOrEmpty(item.ViewCount) ? item.ViewCount : item.ChannelName ?? string.Empty,
                12, 1, AppFonts.Regular);
            detail.Margin = new Thickness(0, 2, 0, 0);
            var caption = new StackPanel { Height = 64, Padding = new Thickness(0, 8, 36, 0), Visibility = Visibility.Collapsed };
            caption.Children.Add(title);
            caption.Children.Add(detail);
            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.Children.Add(preview);
            Grid.SetRow(caption, 1);
            content.Children.Add(caption);
            var open = new Button
            {
                Style = (Style)Application.Current.Resources["CardButtonStyle"], Content = content,
                Margin = new Thickness(0), Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch
            };
            AutomationProperties.SetName(open, item.Title ?? string.Empty);
            open.Click += (s, e) => { var handler = ItemClick; if (handler != null) handler(item); };
            var menu = CreateMenuButton(item);
            menu.VerticalAlignment = VerticalAlignment.Top;
            var tile = new Grid { Tag = item };
            tile.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            tile.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });
            Grid.SetRowSpan(open, 2);
            tile.Children.Add(open);
            tile.Children.Add(menu);
            var state = new ShelfTile
            {
                Root = tile, Preview = preview, Corners = corners, Shade = shade, Overlay = overlay,
                Caption = caption, Title = title, Detail = detail, Menu = menu
            };
            preview.Clip = state.Crop;
            preview.SizeChanged += (s, e) =>
            {
                if (e.NewSize.Width > 0 && e.NewSize.Height > 0)
                    state.Crop.Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
            };
            _shelfTiles.Add(tile, state);
            return tile;
        }

        private ShelfLayout GetShelfLayout(double width)
        {
            var wide = width >= 640;
            var gap = wide ? 16.0 : Gap;
            var columns = wide ? Math.Max(1, Math.Min(6, (int)Math.Floor((width + gap) / (160 + gap)))) : GetColumnCount(width);
            var count = Math.Min(Children.Count, wide ? columns : 4);
            if (wide) columns = Math.Max(1, Math.Min(columns, count));
            var tileWidth = Math.Max(1, (width - gap * (columns - 1)) / columns);
            // A short shelf with fewer results must not make its pictures enormous.
            if (wide) tileWidth = Math.Min(MaxTileWidth, tileWidth);
            var pictureHeight = tileWidth * PictureRatio;
            return new ShelfLayout
            {
                Wide = wide, Columns = columns, VisibleCount = count, Gap = gap,
                Left = Math.Max(0, (width - columns * tileWidth - (columns - 1) * gap) / 2),
                TileSize = new Size(tileWidth, pictureHeight + (wide ? 64 : 0))
            };
        }

        private void PresentShelfTile(FrameworkElement tile, ShelfLayout layout)
        {
            ShelfTile state;
            if (!_shelfTiles.TryGetValue(tile, out state)) return;
            if (state.HasCaption != layout.Wide)
            {
                state.HasCaption = layout.Wide;
                state.Caption.Visibility = layout.Wide ? Visibility.Visible : Visibility.Collapsed;
                state.Overlay.Visibility = state.Shade.Visibility = layout.Wide ? Visibility.Collapsed : Visibility.Visible;
                state.Root.RowDefinitions[1].Height = new GridLength(layout.Wide ? 64 : 0);
                Grid.SetRow(state.Menu, layout.Wide ? 1 : 0);
                state.Menu.Margin = new Thickness(0, layout.Wide ? 4 : 0, 0, 0);
                PaintShelfTile(state);
            }
        }

        private void ShelfThemeChanged(object sender, EventArgs e) { RefreshShelfPalette(); }

        private void RefreshShelfPalette()
        {
            foreach (var state in _shelfTiles.Values) PaintShelfTile(state);
        }

        private static void PaintShelfTile(ShelfTile state)
        {
            state.Preview.Background = App.GetThemeBrush("VideoPlaceholderBrush");
            state.Title.Foreground = App.GetThemeBrush("AppPrimaryTextBrush");
            state.Detail.Foreground = App.GetThemeBrush("AppSecondaryTextBrush");
            state.Menu.Foreground = state.HasCaption == true ? App.GetThemeBrush("AppPrimaryTextBrush") : new SolidColorBrush(Colors.White);
            foreach (var corner in state.Corners.Children.OfType<Windows.UI.Xaml.Shapes.Path>())
                corner.Fill = App.GetThemeBrush("AppBackgroundBrush");
        }

        // Where the upright picture of a Short may be, the best first.
        internal static List<string> GetPictures(string videoId, string url)
        {
            var root = "https://i.ytimg.com/vi/" + videoId + "/";
            var pictures = new List<string> { root + "oardefault.jpg", root + "hqdefault.jpg" };
            // "frame0" is whatever the first picture of the video happens to be.
            if (!string.IsNullOrEmpty(url) && url.IndexOf("/frame0", StringComparison.Ordinal) < 0
                && url.IndexOf("/mqdefault", StringComparison.Ordinal) < 0) pictures.Insert(0, url);
            return pictures;
        }

        private static TextBlock CreateText(string text, double size, int lines, FontFamily font)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = font,
                FontSize = size,
                MaxLines = lines,
                TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = new SolidColorBrush(Colors.White)
            };
        }

        private Button CreateMenuButton(ShortsVideoItem item)
        {
            var menu = new Button
            {
                Style = (Style)Application.Current.Resources["CardMenuButtonStyle"],
                // Not RequestedTheme: the app's brushes are shared, and a dark corner on a light
                // page would recolour the text of every other page.
                Foreground = new SolidColorBrush(Colors.White),
                Margin = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            menu.Click += (s, e) =>
            {
                var sheet = CardMenu.Create(item.VideoId, item.Title, true);
                if (MenuExtra != null) MenuExtra(sheet, item);
                sheet.Show();
            };
            return menu;
        }

        private int GetColumnCount(double width)
        {
            return Math.Max(_columns, (int)Math.Ceiling(width / (MaxTileWidth * 2 / _columns + Gap)));
        }

        private Size GetTileSize(double width, int columns)
        {
            var tile = Math.Max(1, (width - Gap * (columns - 1)) / columns);
            return new Size(tile, tile * (IsPlain ? PlainPictureRatio : PictureRatio));
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsInfinity(availableSize.Width) ? Window.Current.Bounds.Width : availableSize.Width;
            if (Children.Count == 0) return new Size(width, 0);
            if (IsShelf)
            {
                var shelf = GetShelfLayout(width);
                for (var i = 0; i < Children.Count; i++)
                {
                    var child = (FrameworkElement)Children[i];
                    child.Visibility = i < shelf.VisibleCount ? Visibility.Visible : Visibility.Collapsed;
                    if (i < shelf.VisibleCount) PresentShelfTile(child, shelf);
                    child.Measure(i < shelf.VisibleCount ? shelf.TileSize : new Size(0, 0));
                }
                var shelfRows = (shelf.VisibleCount + shelf.Columns - 1) / shelf.Columns;
                return new Size(width, shelfRows * shelf.TileSize.Height + Math.Max(0, shelfRows - 1) * shelf.Gap);
            }
            var columns = GetColumnCount(width);
            var tile = GetTileSize(width, columns);
            foreach (var child in Children) child.Measure(tile);
            var rows = (Children.Count + columns - 1) / columns;
            return new Size(width, rows * tile.Height + (rows - 1) * Gap);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            if (IsShelf)
            {
                var shelf = GetShelfLayout(finalSize.Width);
                for (var i = 0; i < Children.Count; i++)
                    if (i < shelf.VisibleCount)
                        Children[i].Arrange(new Rect(shelf.Left + i % shelf.Columns * (shelf.TileSize.Width + shelf.Gap),
                            i / shelf.Columns * (shelf.TileSize.Height + shelf.Gap), shelf.TileSize.Width, shelf.TileSize.Height));
                return finalSize;
            }
            var columns = GetColumnCount(finalSize.Width);
            var tile = GetTileSize(finalSize.Width, columns);
            for (var i = 0; i < Children.Count; i++)
                Children[i].Arrange(new Rect(
                    new Point(i % columns * (tile.Width + Gap), i / columns * (tile.Height + Gap)), tile));
            return finalSize;
        }
    }

    // This Windows version cannot clip a picture to rounded corners, so four pieces in the colour
    // of the page cover them.
    internal static class RoundedCorners
    {
        internal static Grid Create(double size, Brush fill = null)
        {
            var corners = new Grid { IsHitTestVisible = false };
            for (var i = 0; i < 4; i++)
            {
                corners.Children.Add(new Windows.UI.Xaml.Shapes.Path
                {
                    Data = CreatePiece(size),
                    Fill = fill ?? App.GetThemeBrush("AppBackgroundBrush"),
                    Width = size,
                    Height = size,
                    HorizontalAlignment = i == 1 || i == 2 ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                    VerticalAlignment = i >= 2 ? VerticalAlignment.Bottom : VerticalAlignment.Top,
                    RenderTransform = new RotateTransform { Angle = i * 90, CenterX = size / 2, CenterY = size / 2 }
                });
            }
            return corners;
        }

        private static Geometry CreatePiece(double size)
        {
            var figure = new PathFigure { StartPoint = new Point(0, 0), IsClosed = true };
            figure.Segments.Add(new LineSegment { Point = new Point(size, 0) });
            figure.Segments.Add(new ArcSegment
            {
                Point = new Point(0, size),
                Size = new Size(size, size),
                SweepDirection = SweepDirection.Counterclockwise
            });
            var path = new PathGeometry();
            path.Figures.Add(figure);
            return path;
        }
    }
}
