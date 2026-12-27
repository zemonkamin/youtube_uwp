using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using YouTube.Innertube;

namespace YouTube
{
    // One channel post, as in the official app: in a shelf of Home, in a list, or alone on its page.
    public sealed partial class PostCard : UserControl
    {
        private const int CollapsedLines = 4;
        private const double ShelfImageHeight = 180;
        private const double GalleryImageHeight = 260;
        private const double MaxImageRatio = 1.25;

        private PostItem _post;
        private double _imageRatio;
        private bool _expanded;
        private bool _busy;
        private bool _openedLink;

        // A card of a shelf has the same size whatever the post contains.
        public bool IsShelfCard { get; set; }
        // On its own page the post is complete and a tap on it leads nowhere.
        public bool IsPage { get; set; }

        public PostCard()
        {
            InitializeComponent();
            DataContextChanged += (s, e) => Show(e.NewValue as PostItem);
            Loaded += (s, e) =>
            {
                if (!IsShelfCard) return;
                SpaceRow.Height = new GridLength(1, GridUnitType.Star);
                Root.BorderThickness = new Thickness(1);
                Root.CornerRadius = new CornerRadius(12);
            };
        }

        private void Show(PostItem post)
        {
            if (post == null || ReferenceEquals(post, _post)) return;
            _post = post;
            _expanded = IsPage;

            AuthorText.Text = post.Author ?? string.Empty;
            TimeText.Text = post.PublishedText ?? string.Empty;
            AvatarBrush.ImageSource = CreateImage(post.AuthorThumbnailUrl, 36);
            ShowText();
            ShowAttachment();
            ShowLike();
            CommentsText.Text = post.CommentCount ?? string.Empty;
            CommentsPanel.Visibility = string.IsNullOrEmpty(post.DetailParams) ? Visibility.Collapsed : Visibility.Visible;
        }

        private static ImageSource CreateImage(string url, double width)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return null;
            return new BitmapImage
            {
                DecodePixelType = DecodePixelType.Logical,
                DecodePixelWidth = (int)Math.Max(1, width),
                UriSource = uri
            };
        }

        private void ShowText()
        {
            BodyText.Inlines.Clear();
            foreach (var run in _post.Text)
            {
                var text = new Run { Text = run.Text };
                if (string.IsNullOrEmpty(run.VideoId) && string.IsNullOrEmpty(run.ChannelId) && string.IsNullOrEmpty(run.Url))
                {
                    BodyText.Inlines.Add(text);
                    continue;
                }
                var link = new Hyperlink();
                link.Inlines.Add(text);
                var target = run;
                link.Click += (s, e) => OpenLink(target);
                BodyText.Inlines.Add(link);
            }

            BodyText.Visibility = _post.Text.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            // Windows 10240 cannot tell whether a text was cut, so its length decides.
            var length = _post.Text.Sum(r => r.Text.Length);
            var lines = _post.Text.Sum(r => r.Text.Count(c => c == '\n')) + 1;
            var isLong = length > 190 || lines > CollapsedLines;
            BodyText.MaxLines = _expanded ? 0 : IsShelfCard ? (HasAttachment ? 3 : 9) : CollapsedLines;
            ExpandButton.Visibility = isLong && !IsShelfCard && !IsPage ? Visibility.Visible : Visibility.Collapsed;
            ExpandText.Text = Localization.GetString(_expanded ? "ShowLess" : "ShowMore");
        }

        private bool HasAttachment
        {
            get { return _post.Images.Count > 0 || _post.Choices.Count > 0 || _post.Video != null; }
        }

        private void ShowAttachment()
        {
            AttachmentHost.Children.Clear();
            AttachmentHost.Height = double.NaN;
            _imageRatio = 0;
            AttachmentHost.Visibility = HasAttachment ? Visibility.Visible : Visibility.Collapsed;

            if (_post.Images.Count == 1 || (IsShelfCard && _post.Images.Count > 0)) ShowSingleImage();
            else if (_post.Images.Count > 1) ShowGallery();
            else if (_post.Video != null) ShowVideo();
            else if (_post.Choices.Count > 0) ShowPoll();
        }

        private static Border CreatePicture(string url, double width)
        {
            return new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new ImageBrush { ImageSource = CreateImage(url, width), Stretch = Stretch.UniformToFill }
            };
        }

        private static Border CreatePlaceholder()
        {
            return new Border { CornerRadius = new CornerRadius(8), Background = App.GetThemeBrush("VideoPlaceholderBrush") };
        }

        private static Border CreateBadge(string text)
        {
            return new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(8),
                Padding = new Thickness(6, 2, 6, 2),
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromArgb(204, 0, 0, 0)),
                Child = new TextBlock { Text = text, FontSize = 12, Foreground = new SolidColorBrush(Colors.White) }
            };
        }

        private static Button CreateButton(UIElement content)
        {
            return new Button
            {
                Style = Application.Current.Resources["CardButtonStyle"] as Style,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Content = content
            };
        }

        private void ShowSingleImage()
        {
            _imageRatio = Math.Min(MaxImageRatio, _post.Images[0].Ratio);
            AttachmentHost.Children.Add(CreatePlaceholder());
            AttachmentHost.Children.Add(CreatePicture(_post.Images[0].Url, IsShelfCard ? 300 : 480));
            if (_post.Images.Count > 1)
                AttachmentHost.Children.Add(CreateBadge("1/" + _post.Images.Count.ToString(CultureInfo.CurrentCulture)));
            FitAttachment();
        }

        private void ShowGallery()
        {
            var strip = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var image in _post.Images)
            {
                var width = GalleryImageHeight / Math.Max(0.5, Math.Min(MaxImageRatio, image.Ratio));
                var picture = new Grid { Width = width, Height = GalleryImageHeight, Margin = new Thickness(0, 0, 8, 0) };
                picture.Children.Add(CreatePlaceholder());
                picture.Children.Add(CreatePicture(image.Url, width));
                strip.Children.Add(picture);
            }
            AttachmentHost.Children.Add(new ScrollViewer
            {
                HorizontalScrollMode = ScrollMode.Enabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollMode = ScrollMode.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                ZoomMode = ZoomMode.Disabled,
                Content = strip
            });
        }

        private void ShowVideo()
        {
            _imageRatio = 9.0 / 16.0;
            var content = new Grid();
            content.Children.Add(CreatePlaceholder());
            content.Children.Add(CreatePicture(_post.Video.ThumbnailUrl, 360));
            content.Children.Add(new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                CornerRadius = new CornerRadius(0, 0, 8, 8),
                Padding = new Thickness(10, 6, 60, 8),
                Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)),
                Child = new TextBlock
                {
                    Text = _post.Video.Title ?? string.Empty,
                    Foreground = new SolidColorBrush(Colors.White),
                    FontSize = 13,
                    MaxLines = 2,
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            });
            if (!string.IsNullOrWhiteSpace(_post.Video.Duration)) content.Children.Add(CreateBadge(_post.Video.Duration));
            var open = CreateButton(content);
            open.Click += (s, e) => Navigate(typeof(Video), _post.Video.VideoId);
            AttachmentHost.Children.Add(open);
            FitAttachment();
        }

        private void AttachmentHost_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5) FitAttachment();
        }

        // The height is known before the picture is there, so the list does not jump.
        private void FitAttachment()
        {
            if (_imageRatio <= 0) return;
            if (IsShelfCard) AttachmentHost.Height = ShelfImageHeight;
            else if (AttachmentHost.ActualWidth > 0)
                AttachmentHost.Height = Math.Min(560, AttachmentHost.ActualWidth * _imageRatio);
        }

        private void ShowPoll()
        {
            AttachmentHost.Children.Clear();
            var panel = new StackPanel();
            var shown = IsShelfCard ? Math.Min(3, _post.Choices.Count) : _post.Choices.Count;
            for (var i = 0; i < shown; i++) panel.Children.Add(CreateChoice(i));
            panel.Children.Add(new TextBlock
            {
                Text = _post.TotalVotes ?? string.Empty,
                FontSize = 12,
                Margin = new Thickness(0, 4, 0, 0),
                Foreground = App.GetThemeBrush("AppMutedTextBrush")
            });
            AttachmentHost.Children.Add(panel);
        }

        private FrameworkElement CreateChoice(int index)
        {
            var choice = _post.Choices[index];
            var canVote = !IsShelfCard && WebAccountSession.IsSignedIn && !string.IsNullOrEmpty(choice.SelectAction);
            // As in the app, the result appears once the account has voted.
            var hasVoted = _post.VotedIndex >= 0;
            var showsShare = !_post.IsQuiz && (hasVoted || (!canVote && !IsShelfCard));
            var isMine = _post.VotedIndex == index;
            var share = Math.Max(0, Math.Min(1, isMine ? choice.RatioIfSelected : choice.RatioIfNotSelected));

            var content = new Grid { MinHeight = 44, Background = App.GetThemeBrush("AppSurfaceBrush") };
            if (showsShare)
            {
                var bar = new Grid();
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - share, GridUnitType.Star) });
                bar.Children.Add(new Border { Background = App.GetThemeBrush("AppSurfaceHoverBrush") });
                content.Children.Add(bar);
            }

            var row = new Grid { Padding = new Thickness(12, 8, 12, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (!string.IsNullOrEmpty(choice.ImageUrl))
            {
                var picture = CreatePicture(choice.ImageUrl, 56);
                picture.Width = picture.Height = 56;
                picture.Margin = new Thickness(0, 0, 10, 0);
                row.Children.Add(picture);
            }
            var label = new TextBlock
            {
                Text = choice.Text ?? string.Empty,
                FontSize = 14,
                FontWeight = isMine ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
            };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);

            var outcome = string.Empty;
            if (showsShare) outcome = isMine ? choice.PercentIfSelected : choice.PercentIfNotSelected;
            else if (hasVoted && choice.IsCorrect) outcome = "✓";
            else if (hasVoted && isMine) outcome = "✕";
            var result = new TextBlock
            {
                Text = outcome ?? string.Empty,
                FontSize = 13,
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = App.GetThemeBrush("AppSecondaryTextBrush")
            };
            Grid.SetColumn(result, 2);
            row.Children.Add(result);
            content.Children.Add(row);

            var frame = new Border
            {
                BorderBrush = App.GetThemeBrush(isMine ? "AppPrimaryTextBrush" : "AppDividerBrush"),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 6),
                Child = content
            };
            if (!canVote || (_post.IsQuiz && hasVoted)) return frame;
            var button = CreateButton(frame);
            button.Click += (s, e) => Vote(index);
            return button;
        }

        private async void Vote(int index)
        {
            if (_busy) return;
            var post = _post;
            var previous = post.VotedIndex;
            var undo = previous == index;
            post.VotedIndex = undo ? -1 : index;
            ShowPoll();
            if (await TryActionAsync(undo ? post.Choices[index].DeselectAction : post.Choices[index].SelectAction)) return;
            post.VotedIndex = previous;
            if (ReferenceEquals(post, _post)) ShowPoll();
        }

        private void ShowLike()
        {
            App.SetThemeImageSource(LikeIcon, _post.IsLiked ? "Assets/player/like_clicked.png" : "Assets/player/like.png");
            LikeText.Text = _post.LikeCount ?? string.Empty;
        }

        private async void Like_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _post == null || SignInPrompt.Stops()) return;
            var post = _post;
            var action = post.IsLiked ? post.UnlikeAction : post.LikeAction;
            if (string.IsNullOrEmpty(action) || !WebAccountSession.IsSignedIn) return;

            var count = post.LikeCount;
            post.IsLiked = !post.IsLiked;
            // A shortened count such as "1.2K" does not change with one more like.
            int number;
            if (int.TryParse(string.IsNullOrEmpty(count) ? "0" : count, NumberStyles.None, CultureInfo.InvariantCulture, out number))
            {
                number += post.IsLiked ? 1 : -1;
                post.LikeCount = number > 0 ? number.ToString(CultureInfo.InvariantCulture) : string.Empty;
            }
            ShowLike();
            if (await TryActionAsync(action)) return;
            post.IsLiked = !post.IsLiked;
            post.LikeCount = count;
            if (ReferenceEquals(post, _post)) ShowLike();
        }

        private async Task<bool> TryActionAsync(string action)
        {
            _busy = true;
            try
            {
                return await Config.PerformPostActionAsync(action);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Posts] Action failed: " + ex.Message);
                return false;
            }
            finally
            {
                _busy = false;
            }
        }

        private void Expand_Click(object sender, RoutedEventArgs e)
        {
            _expanded = !_expanded;
            ShowText();
        }

        private void Author_Click(object sender, RoutedEventArgs e)
        {
            if (_post != null && !string.IsNullOrEmpty(_post.ChannelId)) Navigate(typeof(Channel), _post.ChannelId);
        }

        private void Root_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (IsPage || _post == null || _openedLink) return;
            // Tapped also arrives for the buttons inside the card.
            for (var element = e.OriginalSource as DependencyObject; element != null && !ReferenceEquals(element, Root);
                element = VisualTreeHelper.GetParent(element))
                if (element is ButtonBase) return;
            Navigate(typeof(Post), _post);
        }

        private async void OpenLink(PostTextRun link)
        {
            // The card's own Tapped follows the click on the link.
            _openedLink = true;
            if (!string.IsNullOrEmpty(link.VideoId)) Navigate(typeof(Video), link.VideoId);
            else if (!string.IsNullOrEmpty(link.ChannelId)) Navigate(typeof(Channel), link.ChannelId);
            else await Windows.System.Launcher.LaunchUriAsync(new Uri(link.Url));
            await Task.Delay(300);
            _openedLink = false;
        }

        private static void Navigate(Type page, object parameter)
        {
            var frame = Window.Current.Content as Frame;
            if (frame != null) frame.Navigate(page, parameter);
        }
    }
}
