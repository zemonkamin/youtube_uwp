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

        // Pictures per row on a phone held upright; a wide window gets more.
        public int Columns
        {
            get { return _columns; }
            set { _columns = value; }
        }

        public bool ShowsViews { get; set; }

        // The Shorts tab of a channel: pictures almost touching, with the views and no title.
        public bool IsPlain { get; set; }

        private double Gap { get { return IsPlain ? 1 : 8; } }

        internal event Action<ShortsVideoItem> ItemClick;

        // What the page adds to the three-dot menu of a picture.
        internal Action<ActionSheet, ShortsVideoItem> MenuExtra { get; set; }

        internal int Count { get { return Children.Count; } }

        internal void SetItems(IEnumerable<ShortsVideoItem> items)
        {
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
            if (tile != null) Children.Remove(tile);
        }

        private FrameworkElement CreateTile(ShortsVideoItem item)
        {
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
            var columns = GetColumnCount(width);
            var tile = GetTileSize(width, columns);
            foreach (var child in Children) child.Measure(tile);
            var rows = (Children.Count + columns - 1) / columns;
            return new Size(width, rows * tile.Height + (rows - 1) * Gap);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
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
