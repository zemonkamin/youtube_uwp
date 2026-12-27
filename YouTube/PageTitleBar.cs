using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    // The top bar of an inner page: back, the name of the page and the search.
    public sealed class PageTitleBar : Grid
    {
        private const double BarHeight = 48;
        private const double LargeTitleHeight = 44;
        private readonly TextBlock _title;

        public PageTitleBar()
        {
            Height = BarHeight;
            VerticalAlignment = VerticalAlignment.Top;
            Background = App.GetThemeBrush("AppBackgroundBrush");
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var back = CreateButton("Back", "PageBack");
            back.Click += (s, e) =>
            {
                var frame = Window.Current.Content as Frame;
                if (frame != null && frame.CanGoBack) frame.GoBack();
            };
            Children.Add(back);

            _title = new TextBlock
            {
                FontFamily = AppFonts.Medium,
                FontSize = 20,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
            };
            SetColumn(_title, 1);
            Children.Add(_title);

            Actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 4, 0) };
            SetColumn(Actions, 2);
            Children.Add(Actions);

            var search = CreateButton("Assets/search.png", "PageSearch");
            search.Click += (s, e) =>
            {
                var frame = Window.Current.Content as Frame;
                if (frame != null) frame.Navigate(typeof(Searching));
            };
            Actions.Children.Add(search);
        }

        public StackPanel Actions { get; private set; }

        public string Title
        {
            get { return _title.Text; }
            set { _title.Text = value ?? string.Empty; }
        }

        internal bool ShowsTitle { set { _title.Opacity = value ? 1 : 0; } }

        // For pages that carry their name in large letters at the top of the list.
        internal void ShowTitleWhenScrolled(FrameworkElement list)
        {
            _title.Opacity = 0;
            RoutedEventHandler attach = null;
            attach = (s, e) =>
            {
                var scroller = FindScroller(list);
                if (scroller == null) return;
                list.Loaded -= attach;
                scroller.ViewChanged += (sender, args) => _title.Opacity = scroller.VerticalOffset > LargeTitleHeight ? 1 : 0;
            };
            list.Loaded += attach;
        }

        private static ScrollViewer FindScroller(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                var scroller = child as ScrollViewer ?? FindScroller(child);
                if (scroller != null) return scroller;
            }
            return null;
        }

        internal static Button CreateButton(string glyph, string name)
        {
            var area = new Grid { Width = 48, Height = BarHeight, Background = new SolidColorBrush(Colors.Transparent) };
            var icon = ActionSheet.CreateIcon(glyph);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            area.Children.Add(icon);
            var button = new Button
            {
                Style = (Style)Application.Current.Resources["CardButtonStyle"],
                Width = 48,
                Height = BarHeight,
                Content = area
            };
            AutomationProperties.SetName(button, Localization.GetString(name));
            return button;
        }
    }

    // The row of filters under the title of a page.
    internal static class PageChips
    {
        internal static Button Create(string text)
        {
            return new Button
            {
                Style = (Style)Application.Current.Resources["CategoryChipButtonStyle"],
                Content = text,
                Height = 32,
                Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(0, 0, 8, 0)
            };
        }

        internal static void Select(Panel chips, int selected)
        {
            for (var i = 0; i < chips.Children.Count; i++)
            {
                var chip = (Button)chips.Children[i];
                chip.Tag = i == selected;
                chip.Background = App.GetThemeBrush(i == selected ? "AppPrimaryTextBrush" : "AppSurfaceBrush");
                chip.Foreground = App.GetThemeBrush(i == selected ? "AppBackgroundBrush" : "AppPrimaryTextBrush");
            }
        }

        internal static bool IsSelected(Panel chips, int index)
        {
            return index < chips.Children.Count && Equals(((Button)chips.Children[index]).Tag, true);
        }
    }
}
