using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    // Shared presentation rules for the reusable video cards. This keeps portrait/mobile
    // behavior identical across Home, Search, Subscriptions, Playlist and Channel pages.
    internal static class VideoCardController
    {
        public const string ThumbnailChromeTag = "VideoCardThumbnailChrome";
        public const string MetadataTag = "VideoCardMetadata";
        private const string RoundingTextureTag = "VideoCardRoundingTexture";

        private static readonly DependencyProperty AppliedLayoutProperty =
            DependencyProperty.RegisterAttached("AppliedLayout", typeof(int), typeof(VideoCardController), new PropertyMetadata(0));

        public static void ApplyResponsiveLayout(DependencyObject root, bool isPortrait)
        {
            ApplyResponsiveLayout(root, isPortrait, true);
        }

        public static void ApplyResponsiveLayout(
            DependencyObject root,
            bool isPortrait,
            bool useRoundingTexture)
        {
            if (root == null)
                return;

            // A card keeps its look when its page comes back or its content changes.
            var isCard = root is Button;
            var layout = (isPortrait ? 1 : 2) + (useRoundingTexture ? 4 : 0);
            if (isCard && (int)root.GetValue(AppliedLayoutProperty) == layout)
                return;

            var element = root as FrameworkElement;
            if (element != null)
            {
                var tag = element.Tag as string;
                if (string.Equals(tag, ThumbnailChromeTag, StringComparison.Ordinal))
                {
                    var border = element as Border;
                    if (border != null)
                    {
                        // UWP's Border clipping is inconsistent on the older mobile compositor.
                        // The landscape cards use the same alpha-mask texture on every page.
                        border.CornerRadius = new CornerRadius(0);
                    }

                    var thumbnailGrid = element as Grid;
                    if (thumbnailGrid != null)
                    {
                        var isRounded = !isPortrait && useRoundingTexture;
                        var texture = GetRoundingTexture(thumbnailGrid, isRounded);
                        if (texture != null)
                            texture.Visibility = isRounded ? Visibility.Visible : Visibility.Collapsed;
                    }

                }
                else if (string.Equals(tag, MetadataTag, StringComparison.Ordinal))
                {
                    element.Margin = isPortrait
                        ? new Thickness(8, 12, 8, 0)
                        : new Thickness(0, 12, 0, 0);
                }
            }

            var childCount = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < childCount; i++)
                ApplyResponsiveLayout(
                    VisualTreeHelper.GetChild(root, i),
                    isPortrait,
                    useRoundingTexture);

            if (isCard && childCount > 0)
                root.SetValue(AppliedLayoutProperty, layout);
        }

        private static Image GetRoundingTexture(Grid thumbnailGrid, bool create)
        {
            for (var i = 0; i < thumbnailGrid.Children.Count; i++)
            {
                var existing = thumbnailGrid.Children[i] as Image;
                if (existing != null
                    && string.Equals(existing.Tag as string, RoundingTextureTag, StringComparison.Ordinal))
                {
                    return existing;
                }
            }

            if (!create)
                return null;

            var texture = new Image
            {
                Tag = RoundingTextureTag,
                Stretch = Stretch.Fill,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                IsHitTestVisible = false
            };
            App.SetThemeImageSource(texture, "Assets/video_rounding.png");
            Canvas.SetZIndex(texture, 1000);
            thumbnailGrid.Children.Add(texture);
            return texture;
        }
    }
}
