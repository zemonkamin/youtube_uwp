using System;
using System.Collections.Generic;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    // What the user asked of the search, in YouTube's own numbers.
    internal sealed class SearchFilters
    {
        private const byte FieldDate = 0x08, FieldType = 0x10, FieldDuration = 0x18;

        internal const int ThisWeek = 3;
        internal const int Live = 8;

        internal int Type;
        internal int Duration;
        internal int Date;
        internal bool IsPopular;
        internal readonly HashSet<int> Features = new HashSet<int>();

        internal SearchFilters Clone()
        {
            var copy = new SearchFilters { Type = Type, Duration = Duration, Date = Date, IsPopular = IsPopular };
            copy.Features.UnionWith(Features);
            return copy;
        }

        internal bool IsSameAs(SearchFilters other)
        {
            return Encode(Type) == other.Encode(other.Type);
        }

        // The "sp" value of a search address: the order, then one message with all the filters.
        internal string Encode(int typeCode)
        {
            var filters = new List<byte>();
            AddField(filters, FieldDate, Date);
            AddField(filters, FieldType, typeCode);
            AddField(filters, FieldDuration, Duration);
            foreach (var feature in Features)
            {
                var tag = feature * 8;
                if (tag < 128) filters.Add((byte)tag);
                else
                {
                    filters.Add((byte)(tag % 128 + 128));
                    filters.Add((byte)(tag / 128));
                }
                filters.Add(1);
            }
            var message = new List<byte>();
            if (IsPopular) AddField(message, 0x08, 3);
            if (filters.Count > 0)
            {
                message.Add(0x12);
                message.Add((byte)filters.Count);
                message.AddRange(filters);
            }
            return message.Count == 0 ? string.Empty : Convert.ToBase64String(message.ToArray());
        }

        private static void AddField(List<byte> target, byte tag, int value)
        {
            if (value == 0) return;
            target.Add(tag);
            target.Add((byte)value);
        }
    }

    // "Search filters", as in the Android app.
    internal sealed class SearchFilterDialog
    {
        private const double DialogWidth = 312;
        private static readonly Color Accent = Color.FromArgb(255, 0x3E, 0xA6, 0xFF);

        // Text key and YouTube's number of each choice; the first is the default.
        private static readonly KeyValuePair<string, int>[] Types =
        {
            Pair("SfAll", 0), Pair("SfVideos", 1), Pair("Shorts", 2), Pair("SfChannels", 3), Pair("SfPlaylists", 4)
        };
        private static readonly KeyValuePair<string, int>[] Durations =
        {
            Pair("SfAny", 0), Pair("SfUnder3", 4), Pair("Sf3To20", 5), Pair("SfOver20", 2)
        };
        private static readonly KeyValuePair<string, int>[] Dates =
        {
            Pair("SfAnyDate", 0), Pair("SfToday", 2), Pair("SfThisWeek", SearchFilters.ThisWeek), Pair("SfThisMonth", 4), Pair("SfThisYear", 5)
        };
        private static readonly KeyValuePair<string, int>[] Orders = { Pair("SfRelevance", 0), Pair("SfPopularity", 1) };
        private static readonly KeyValuePair<string, int>[] FeatureList =
        {
            Pair("SfLive", SearchFilters.Live), Pair("Sf4K", 14), Pair("SfHd", 4), Pair("SfCaptions", 5), Pair("SfCreativeCommons", 6),
            Pair("Sf360", 15), Pair("SfVr180", 26), Pair("Sf3D", 7), Pair("SfHdr", 25), Pair("SfLocation", 23), Pair("SfPurchased", 9)
        };

        private readonly SearchFilters _filters;
        private readonly Action<SearchFilters> _apply;
        private readonly Popup _popup = new Popup();
        private readonly Grid _root = new Grid();

        private SearchFilterDialog(SearchFilters filters, Action<SearchFilters> apply)
        {
            _filters = filters.Clone();
            _apply = apply;
        }

        internal static void Show(SearchFilters filters, Action<SearchFilters> apply)
        {
            new SearchFilterDialog(filters, apply).Open();
        }

        private static KeyValuePair<string, int> Pair(string key, int value)
        {
            return new KeyValuePair<string, int>(key, value);
        }

        private void Open()
        {
            var scrim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)) };
            scrim.Tapped += (s, e) => Close();
            _root.Children.Add(scrim);
            _root.Children.Add(new Border
            {
                Width = DialogWidth,
                Background = App.GetThemeBrush("AppSheetBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = CreateContent()
            });
            _root.RequestedTheme = App.GetCurrentElementTheme();
            _popup.Child = _root;
            Resize(null, null);
            Window.Current.SizeChanged += Resize;
            ActionSheet.BackInterceptor = Close;
            _popup.IsOpen = true;
        }

        private void Resize(object sender, Windows.UI.Core.WindowSizeChangedEventArgs e)
        {
            _root.Width = Window.Current.Bounds.Width;
            _root.Height = Window.Current.Bounds.Height;
        }

        private void Close()
        {
            Window.Current.SizeChanged -= Resize;
            ActionSheet.BackInterceptor = null;
            _popup.IsOpen = false;
        }

        private UIElement CreateContent()
        {
            var rows = new StackPanel { Padding = new Thickness(24, 20, 16, 12) };
            rows.Children.Add(CreateText(Localization.GetString("SfTitle"), 18, AppFonts.Medium, "AppPrimaryTextBrush",
                new Thickness(0, 4, 0, 16)));
            rows.Children.Add(CreateChoice("SfType", Types, _filters.Type, v => _filters.Type = v));
            rows.Children.Add(CreateChoice("SfDuration", Durations, _filters.Duration, v => _filters.Duration = v));
            rows.Children.Add(CreateChoice("SfUploadDate", Dates, _filters.Date, v => _filters.Date = v));
            rows.Children.Add(CreateChoice("SfPriority", Orders, _filters.IsPopular ? 1 : 0, v => _filters.IsPopular = v == 1));
            rows.Children.Add(CreateText(Localization.GetString("SfFeatures"), 14, AppFonts.Regular, "AppSecondaryTextBrush",
                new Thickness(0, 18, 0, 10)));
            var cloud = new FlowPanel();
            foreach (var feature in FeatureList) cloud.Children.Add(CreateFeature(feature));
            rows.Children.Add(cloud);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 4, 8, 4)
            };
            buttons.Children.Add(CreateAction("Cancel", Close));
            buttons.Children.Add(CreateAction("SfApply", () =>
            {
                Close();
                _apply(_filters);
            }));

            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var line = new Border { Height = 1, Background = App.GetThemeBrush("AppDividerBrush") };
            Grid.SetRow(line, 1);
            layout.Children.Add(line);
            Grid.SetRow(buttons, 2);
            layout.Children.Add(buttons);
            return layout;
        }

        private static TextBlock CreateText(string text, double size, FontFamily font, string brush, Thickness margin)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                FontFamily = font,
                Margin = margin,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Foreground = App.GetThemeBrush(brush)
            };
        }

        private static Button CreatePlainButton(string name, UIElement content)
        {
            var button = new Button
            {
                Style = (Style)Application.Current.Resources["CardButtonStyle"],
                Content = content,
                Margin = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(button, name);
            return button;
        }

        private static UIElement CreateChoice(string label, KeyValuePair<string, int>[] choices, int current, Action<int> changed)
        {
            var row = new Grid { Height = 48, Background = new SolidColorBrush(Colors.Transparent) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.Children.Add(CreateText(Localization.GetString(label), 14, AppFonts.Regular, "AppSecondaryTextBrush", new Thickness(0)));
            var value = CreateText(string.Empty, 16, AppFonts.Regular, "AppPrimaryTextBrush", new Thickness(0));
            value.TextWrapping = TextWrapping.NoWrap;
            value.TextTrimming = TextTrimming.CharacterEllipsis;
            foreach (var choice in choices)
                if (choice.Value == current) value.Text = Localization.GetString(choice.Key);
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            var arrow = new FontIcon
            {
                Glyph = "",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 12,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
            };
            Grid.SetColumn(arrow, 2);
            row.Children.Add(arrow);

            var button = CreatePlainButton(Localization.GetString(label), row);
            button.Click += (s, e) =>
            {
                var sheet = new ActionSheet().AddTitle(Localization.GetString(label));
                foreach (var choice in choices)
                {
                    if (choice.Key == "Shorts" && !ShortsFeatureController.IsEnabled()) continue;
                    var picked = choice;
                    var text = Localization.GetString(choice.Key);
                    sheet.AddOption(text, null, text == value.Text, () =>
                    {
                        value.Text = text;
                        changed(picked.Value);
                    });
                }
                sheet.Show();
            };
            return button;
        }

        private UIElement CreateFeature(KeyValuePair<string, int> feature)
        {
            var text = new TextBlock
            {
                Text = Localization.GetString(feature.Key),
                FontSize = 14,
                FontFamily = AppFonts.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            var pill = new Border
            {
                Height = 32,
                Padding = new Thickness(12, 0, 12, 0),
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Accent),
                Child = text
            };
            Action show = () =>
            {
                var isOn = _filters.Features.Contains(feature.Value);
                pill.Background = new SolidColorBrush(isOn ? Accent : Colors.Transparent);
                text.Foreground = new SolidColorBrush(isOn ? Color.FromArgb(255, 0x0F, 0x0F, 0x0F) : Accent);
            };
            show();
            var button = CreatePlainButton(text.Text, pill);
            button.Click += (s, e) =>
            {
                if (!_filters.Features.Remove(feature.Value)) _filters.Features.Add(feature.Value);
                show();
            };
            return button;
        }

        private static UIElement CreateAction(string key, Action action)
        {
            var area = new Grid { Height = 48, Padding = new Thickness(14, 0, 14, 0), Background = new SolidColorBrush(Colors.Transparent) };
            area.Children.Add(new TextBlock
            {
                Text = Localization.GetString(key),
                FontSize = 14,
                FontFamily = AppFonts.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Accent)
            });
            var button = CreatePlainButton(Localization.GetString(key), area);
            button.Click += (s, e) => action();
            return button;
        }
    }

    // Children in lines, as many as fit in each.
    internal sealed class FlowPanel : Panel
    {
        private const double Gap = 8;

        protected override Size MeasureOverride(Size availableSize)
        {
            foreach (var child in Children) child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            return new Size(availableSize.Width, Place(availableSize.Width, false));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            Place(finalSize.Width, true);
            return finalSize;
        }

        private double Place(double width, bool arrange)
        {
            double x = 0, y = 0, line = 0;
            foreach (var child in Children)
            {
                var size = child.DesiredSize;
                if (x > 0 && x + size.Width > width)
                {
                    x = 0;
                    y += line + Gap;
                    line = 0;
                }
                if (arrange) child.Arrange(new Rect(x, y, size.Width, size.Height));
                x += size.Width + Gap;
                line = Math.Max(line, size.Height);
            }
            return y + line;
        }
    }
}
