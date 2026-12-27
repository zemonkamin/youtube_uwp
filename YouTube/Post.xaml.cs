using System;
using System.Threading.Tasks;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Shapes;

namespace YouTube
{
    // One post with its comments.
    public sealed partial class Post : Page
    {
        private readonly FastObservableCollection<CommentItem> _comments = new FastObservableCollection<CommentItem>();
        private PostItem _post;
        private string _continuation = string.Empty;
        private bool _loading;
        // Grows when the page is left: a late answer is dropped.
        private int _generation;

        public Post()
        {
            InitializeComponent();
            CommentsList.ItemsSource = _comments;
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            tabbar.SetActiveTab(Tabbar.ActiveTab.None);
            var navigation = SystemNavigationManager.GetForCurrentView();
            navigation.AppViewBackButtonVisibility = AppViewBackButtonVisibility.Visible;
            navigation.BackRequested -= OnBackRequested;
            navigation.BackRequested += OnBackRequested;

            _post = e.Parameter as PostItem;
            if (_post == null) return;
            Card.DataContext = _post;
            CommentsTitle.Text = Localization.GetString("Comments")
                + (string.IsNullOrEmpty(_post.CommentCount) ? string.Empty : "  " + _post.CommentCount);
            await LoadCommentsAsync();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            _generation++;
            SystemNavigationManager.GetForCurrentView().BackRequested -= OnBackRequested;
        }

        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            if (e.Handled) return;
            if (e.Handled || Frame == null || !Frame.CanGoBack) return;
            e.Handled = true;
            Frame.GoBack();
        }

        private async void PostScroll_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            if (!_loading && _continuation.Length > 0
                && PostScroll.VerticalOffset >= PostScroll.ScrollableHeight - 300) await LoadCommentsAsync();
        }

        private async Task LoadCommentsAsync()
        {
            var generation = _generation;
            _loading = true;
            LoadingRing.IsActive = true;
            LoadingRing.Visibility = Visibility.Visible;
            string message = null;
            try
            {
                var page = await Config.GetPostCommentsAsync(_post, _continuation);
                if (generation != _generation) return;
                _continuation = page.Continuation == _continuation ? string.Empty : page.Continuation;
                await TabPageCache.AddGraduallyAsync(_comments, page.Comments, Dispatcher, () => generation == _generation);
                if (_comments.Count == 0) message = "NoCommentsFound";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Post] Comments failed: " + ex.Message);
                _continuation = string.Empty;
                if (_comments.Count == 0) message = "UnableLoadComments";
            }
            finally
            {
                _loading = false;
                LoadingRing.IsActive = false;
                LoadingRing.Visibility = Visibility.Collapsed;
            }
            EmptyText.Text = message == null ? string.Empty : Localization.GetString(message);
            EmptyText.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void Replies_Click(object sender, RoutedEventArgs e)
        {
            var comment = ((FrameworkElement)sender).DataContext as CommentItem;
            if (comment == null || !comment.TryBeginLoadingReplies()) return;
            try
            {
                var page = await Config.GetPostCommentsAsync(_post, comment.ReplyContinuationToken);
                comment.FinishLoadingReplies(page.Comments, page.Comments.Count > 0);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Post] Replies failed: " + ex.Message);
                comment.FinishLoadingReplies(null, false);
            }
        }

        private void CommentAvatar_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            var comment = args.NewValue as CommentItem;
            var ellipse = sender as Ellipse;
            var brush = ellipse == null ? null : ellipse.Fill as ImageBrush;
            if (brush != null) ChannelIconController.AssignAlways(brush, comment == null ? string.Empty : comment.AuthorThumbnail);
        }
    }
}
