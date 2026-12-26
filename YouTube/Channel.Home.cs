using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Shapes;
using YouTube.Innertube;
using YouTube.Json;

namespace YouTube
{
    // The header, the row of tabs, the filters and the Home tab of a channel.
    public sealed partial class Channel
    {
        private const int FirstShelves = 3;
        private const int MaxShelves = 14;
        private const int ShelfRows = 4;
        private const int MaxShelfVideos = 12;
        private const int LongDescription = 110;
        private const double ShelvesAhead = 900;
        private const double BannerRatio = 352.0 / 94.0;

        private readonly Queue<ChannelShelf> _waitingShelves = new Queue<ChannelShelf>();
        private readonly Dictionary<ChannelContentTab, List<HistoryFilter>> _chips =
            new Dictionary<ChannelContentTab, List<HistoryFilter>>();
        private readonly Dictionary<ChannelContentTab, int> _selectedChips = new Dictionary<ChannelContentTab, int>();

        private sealed class ChannelLink
        {
            public string ChannelId;
            public string Title;
            public string Subscribers;
            public string Picture;
        }

        private sealed class ChannelShelf
        {
            public string Title;
            public string Subtitle;
            public string PlaylistId;
            public ChannelContentTab? Tab;
            public readonly List<VideoCardItem> Videos = new List<VideoCardItem>();
            public List<ShortsVideoItem> Shorts = new List<ShortsVideoItem>();
            public List<PlaylistItem> Playlists = new List<PlaylistItem>();
            public readonly List<ChannelLink> Channels = new List<ChannelLink>();

            // YouTube's own selection ("For you") leads nowhere and is shown as large cards.
            public bool IsSuggested { get { return PlaylistId == null && Tab == null && Videos.Count > 0; } }
            public bool IsEmpty { get { return Videos.Count + Shorts.Count + Playlists.Count + Channels.Count == 0; } }
        }

        // ------------------------------------------------------------ requests

        // The browser sign-in also knows what was watched and what to suggest.
        private async Task<string> PostChannelBrowseAsync(string browseId, string browseParams, string continuation)
        {
            await WebAccountSession.InitializeAsync();
            if (WebAccountSession.IsSignedIn)
            {
                try
                {
                    return await Config.PostWebFeedBrowseAsync(browseId, continuation,
                        string.IsNullOrEmpty(browseParams) ? null : Uri.UnescapeDataString(browseParams));
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Channel] Signed-in browse failed: " + ex.Message); }
            }

            var payload = new JsonObject();
            payload["context"] = BuildContext();
            if (!string.IsNullOrEmpty(continuation))
                payload["continuation"] = JsonValue.CreateStringValue(continuation);
            else
            {
                payload["browseId"] = JsonValue.CreateStringValue(browseId);
                if (!string.IsNullOrEmpty(browseParams)) payload["params"] = JsonValue.CreateStringValue(browseParams);
            }
            return await PostInnertubeAsync("browse", payload.Stringify());
        }

        // The header and the filters carry continuations too; only the end of the list counts.
        private static string FindListTail(JsonObject root)
        {
            var tails = new List<JsonObject>();
            FindObjectsByKey((IJsonValue)FindSelectedTab(root) ?? GetArray(root, "onResponseReceivedActions"),
                "continuationItemRenderer", tails, 0, 14);
            for (var i = tails.Count - 1; i >= 0; i--)
            {
                var token = ExtractContinuationToken(tails[i], 0, 8);
                if (!string.IsNullOrEmpty(token)) return token;
            }
            return string.Empty;
        }

        private static JsonObject FindSelectedTab(JsonObject root)
        {
            var tabs = GetArray(GetObjectPath(root, "contents", "twoColumnBrowseResultsRenderer"), "tabs");
            if (tabs == null) return null;
            for (var i = 0; i < tabs.Count; i++)
            {
                var content = GetObject(GetObject(tabs[i].GetObject(), "tabRenderer"), "content");
                if (content != null) return content;
            }
            return null;
        }

        // ------------------------------------------------------------ header

        private static void ReadHeaderExtras(JsonObject root, ChannelPageInfo info)
        {
            var header = GetObjectPath(root, "header", "pageHeaderRenderer", "content", "pageHeaderViewModel");
            var title = GetObject(header, "title");
            info.IsVerified = title != null && title.Stringify().IndexOf("CHECK_CIRCLE", StringComparison.Ordinal) >= 0;
            var links = GetObjectPath(header, "attribution", "attributionViewModel");
            info.LinksText = (GetString(GetObject(links, "text"), "content").Trim() + " "
                + GetString(GetObject(links, "suffix"), "content").Trim()).Trim();
        }

        private static string OneLine(string text)
        {
            return string.Join(" ", (text ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        }

        private void ChannelBannerSection_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (ResponsiveLayout.WidthChanged(e)) ChannelBannerSection.Height = Math.Round(e.NewSize.Width / BannerRatio);
        }

        private void AddTitleBarMenu()
        {
            TitleBar.ShowsTitle = false;
            var more = PageTitleBar.CreateButton("", "MoreOptions");
            more.RenderTransformOrigin = new Point(0.5, 0.5);
            more.RenderTransform = new RotateTransform { Angle = 90 };
            more.Click += (s, e) =>
            {
                var sheet = new ActionSheet();
                sheet.Add("Assets/share.png", Localization.GetString("Share"), () =>
                    CardMenu.ShareLink("https://www.youtube.com/channel/" + _currentChannelId, ChannelTitle.Text));
                sheet.Show();
            };
            TitleBar.Actions.Children.Add(more);
        }

        private static string ReadShortViews(JsonObject lockup)
        {
            var parts = GetArray(GetObjectPath(lockup, "overlayMetadata", "secondRow"), "metadataParts");
            return parts == null || parts.Count == 0 ? string.Empty : GetString(GetObject(parts[0].GetObject(), "text"), "content");
        }

        private void PlaylistMenuButton_Click(object sender, RoutedEventArgs e)
        {
            PlaylistMenu.Show((PlaylistItem)((FrameworkElement)sender).DataContext);
        }

        // ------------------------------------------------------------ tabs

        private void ApplyAvailableChannelTabs()
        {
            BuildTabs();
        }

        private void BuildTabs()
        {
            ChannelTabsPanel.Children.Clear();
            foreach (var tab in _tabOrder)
            {
                if (tab == ChannelContentTab.Shorts && !ShortsFeatureController.IsEnabled()) continue;
                ChannelTabsPanel.Children.Add(CreateTab(tab, _tabEndpoints[tab].Title));
            }
            SelectTabButton();
        }

        private Button CreateTab(ChannelContentTab tab, string title)
        {
            var area = new Grid { Height = 48, Background = new SolidColorBrush(Colors.Transparent) };
            area.Children.Add(new TextBlock
            {
                Text = title ?? string.Empty,
                FontFamily = AppFonts.Medium,
                FontSize = 16,
                VerticalAlignment = VerticalAlignment.Center
            });
            area.Children.Add(new Border { Height = 2, VerticalAlignment = VerticalAlignment.Bottom });
            var button = new Button
            {
                Style = (Style)Application.Current.Resources["CardButtonStyle"],
                Content = area,
                Tag = tab,
                Margin = new Thickness(12, 0, 12, 0),
                Padding = new Thickness(0)
            };
            AutomationProperties.SetName(button, title ?? string.Empty);
            button.Click += async (s, e) => await SwitchChannelTabAsync(tab);
            return button;
        }

        private void SelectTabButton()
        {
            foreach (var button in ChannelTabsPanel.Children.OfType<Button>())
            {
                var selected = (ChannelContentTab)button.Tag == _activeTab;
                var area = (Grid)button.Content;
                ((TextBlock)area.Children[0]).Foreground =
                    App.GetThemeBrush(selected ? "AppPrimaryTextBrush" : "AppSecondaryTextBrush");
                ((Border)area.Children[1]).Background = selected ? App.GetThemeBrush("AppPrimaryTextBrush") : null;
                if (!selected || button.ActualWidth <= 0) continue;
                var left = button.TransformToVisual(ChannelTabsPanel).TransformPoint(new Point()).X;
                ChannelTabsScrollViewer.ChangeView(
                    Math.Max(0, left - (ChannelTabsScrollViewer.ViewportWidth - button.ActualWidth) / 2), null, null);
            }
        }

        private double GetTabsTop()
        {
            return TabsPlace.TransformToVisual((UIElement)MainContent.Content).TransformPoint(new Point()).Y;
        }

        // The tabs stay under the title bar while the content scrolls.
        private void PlaceTabs()
        {
            var isSticky = MainContent.VerticalOffset >= GetTabsTop();
            var place = isSticky ? StickyTabsPlace : TabsPlace;
            if (!ReferenceEquals(TabsRow.Parent, place))
            {
                ((Panel)TabsRow.Parent).Children.Remove(TabsRow);
                place.Children.Add(TabsRow);
            }
            TitleBar.ShowsTitle = isSticky || MainContent.VerticalOffset
                > ChannelTitle.TransformToVisual((UIElement)MainContent.Content).TransformPoint(new Point()).Y;
        }

        private void ShowTabFromTop()
        {
            var top = GetTabsTop();
            if (MainContent.VerticalOffset > top) MainContent.ChangeView(null, top, null, true);
        }

        // ------------------------------------------------------------ filters

        private void RememberChips(ChannelContentTab tab, JsonObject root)
        {
            var found = new List<JsonObject>();
            FindObjectsByKey(FindSelectedTab(root), "chipViewModel", found, 0, 10);
            var chips = new List<HistoryFilter>();
            foreach (var chip in found)
            {
                var token = GetString(GetObjectPath(chip, "tapCommand", "innertubeCommand", "continuationCommand"), "token");
                if (!string.IsNullOrEmpty(token)) chips.Add(new HistoryFilter { Title = GetString(chip, "text"), Params = token });
            }
            _chips[tab] = chips;
            _selectedChips[tab] = 0;
        }

        private void ShowChips()
        {
            List<HistoryFilter> chips;
            var tab = _activeTab;
            ChannelChips.Children.Clear();
            var any = _chips.TryGetValue(tab, out chips) && chips.Count > 1;
            ChipsRow.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            PlaylistsItemsControl.Margin = new Thickness(0, any ? 0 : 20, 0, 0);
            ChipsRow.Margin = new Thickness(0, 24, 0, tab == ChannelContentTab.Shorts ? 8 : 18);
            if (!any) return;
            for (var i = 0; i < chips.Count; i++)
            {
                var index = i;
                var button = PageChips.Create(chips[i].Title);
                button.Click += async (s, e) => await SelectChipAsync(tab, index);
                ChannelChips.Children.Add(button);
            }
            PageChips.Select(ChannelChips, _selectedChips[tab]);
        }

        private async Task SelectChipAsync(ChannelContentTab tab, int index)
        {
            if (_isLoadingTab || _selectedChips[tab] == index) return;
            _selectedChips[tab] = index;
            PageChips.Select(ChannelChips, index);
            _isLoadingTab = true;
            SetTabLoading(true);
            try { ApplyTabPage(tab, await FetchChannelTabPageAsync(tab, _chips[tab][index].Params), true); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Channel] Filter failed: " + ex.Message); }
            finally
            {
                _isLoadingTab = false;
                SetTabLoading(false);
                UpdateResponsiveCardLayouts();
            }
        }

        // ------------------------------------------------------------ Home tab

        private static List<ChannelShelf> ReadShelves(JsonObject root)
        {
            var shelves = new List<ChannelShelf>();
            var sections = GetArray(GetObject(FindSelectedTab(root), "sectionListRenderer"), "contents");
            if (sections == null) return shelves;
            for (var i = 0; i < sections.Count && shelves.Count < MaxShelves; i++)
            {
                var contents = GetArray(GetObject(sections[i].GetObject(), "itemSectionRenderer"), "contents");
                for (var k = 0; contents != null && k < contents.Count; k++)
                {
                    var section = contents[k].GetObject();
                    var renderer = GetObject(section, "shelfRenderer") ?? GetObject(section, "reelShelfRenderer");
                    var shelf = renderer == null ? null : ReadShelf(renderer);
                    if (shelf != null && !shelf.IsEmpty) shelves.Add(shelf);
                }
            }
            return shelves;
        }

        private static ChannelShelf ReadShelf(JsonObject renderer)
        {
            var title = GetObject(renderer, "title");
            var shelf = new ChannelShelf { Title = ExtractText(title), Subtitle = ExtractText(GetObject(renderer, "subtitle")) };
            ReadShelfTarget(title, shelf);

            var content = (IJsonValue)GetObject(renderer, "content") ?? GetArray(renderer, "items");
            var lockups = new List<JsonObject>();
            FindObjectsByKey(content, "lockupViewModel", lockups, 0, 8);
            foreach (var lockup in lockups)
            {
                if (shelf.Videos.Count >= MaxShelfVideos) break;
                var channel = Config.ExtractLockupMetadataPart(lockup, 0, 0);
                var video = ParseLockupVideo(lockup, channel);
                if (video == null) continue;
                // With a single row there is no channel in it.
                if (Config.ExtractLockupMetadataPart(lockup, 1, 0).Length == 0) video.ChannelTitle = string.Empty;
                shelf.Videos.Add(video);
            }
            shelf.Shorts = ParseChannelShorts(content, MaxShelfVideos / 2);
            if (shelf.Videos.Count == 0 && shelf.Shorts.Count == 0)
                shelf.Playlists = ParseChannelPlaylists(content, MaxShelfVideos, string.Empty);

            var channels = new List<JsonObject>();
            FindObjectsByKey(content, "gridChannelRenderer", channels, 0, 8);
            foreach (var channel in channels)
                shelf.Channels.Add(new ChannelLink
                {
                    ChannelId = GetString(channel, "channelId"),
                    Title = ExtractText(GetObject(channel, "title")),
                    Subscribers = ExtractText(GetObject(channel, "subscriberCountText")),
                    Picture = NormalizeImageUrl(ExtractThumbnailUrl(GetObject(channel, "thumbnail")))
                });
            return shelf;
        }

        private static void ReadShelfTarget(JsonObject title, ChannelShelf shelf)
        {
            var runs = GetArray(title, "runs");
            var endpoint = runs == null || runs.Count == 0 ? null : GetObject(runs[0].GetObject(), "navigationEndpoint");
            if (endpoint == null) return;
            var url = GetString(GetObjectPath(endpoint, "commandMetadata", "webCommandMetadata"), "url");
            var list = url.IndexOf("list=", StringComparison.Ordinal);
            if (list >= 0)
            {
                shelf.PlaylistId = url.Substring(list + 5).Split('&')[0];
                return;
            }
            ChannelContentTab tab;
            // "Created playlists" opens a panel on the web; the Playlists tab holds the same.
            shelf.Tab = TryMapChannelTab(string.Empty, url.Split('?')[0], out tab) ? tab : ChannelContentTab.Playlists;
        }

        private void ResetHome()
        {
            _waitingShelves.Clear();
            _chips.Clear();
            _selectedChips.Clear();
            HomeShelves.Children.Clear();
        }

        private void ShowHome(List<ChannelShelf> shelves)
        {
            foreach (var shelf in shelves)
                if (shelf.Shorts.Count == 0 || ShortsFeatureController.IsEnabled()) _waitingShelves.Enqueue(shelf);
            for (var i = 0; i < FirstShelves && _waitingShelves.Count > 0; i++)
                HomeShelves.Children.Add(CreateShelf(_waitingShelves.Dequeue()));
        }

        private void ShowNextShelves()
        {
            if (_activeTab != ChannelContentTab.Home || _waitingShelves.Count == 0
                || MainContent.VerticalOffset < MainContent.ScrollableHeight - ShelvesAhead) return;
            HomeShelves.Children.Add(CreateShelf(_waitingShelves.Dequeue()));
        }

        private UIElement CreateShelf(ChannelShelf shelf)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 13, 0, 12) };
            panel.Children.Add(CreateShelfTitle(shelf));
            if (shelf.IsSuggested) panel.Children.Add(CreateStrip(shelf.Videos, "LargeVideoTemplate"));
            else if (shelf.Videos.Count > 0) AddRows(panel, shelf.Videos.Cast<object>().ToList(), "ChannelRowTemplate");
            else if (shelf.Playlists.Count > 0) AddRows(panel, shelf.Playlists.Cast<object>().ToList(), "PlaylistRowTemplate");
            else if (shelf.Shorts.Count > 0)
            {
                var tiles = new ShortsGrid { Columns = 3, ShowsViews = true, Margin = new Thickness(16, 0, 16, 0) };
                tiles.ItemClick += item => Frame.Navigate(typeof(Shorts), item.VideoId);
                tiles.SetItems(shelf.Shorts);
                panel.Children.Add(tiles);
            }
            else panel.Children.Add(CreateChannelStrip(shelf.Channels));
            return panel;
        }

        private FrameworkElement CreateShelfTitle(ChannelShelf shelf)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock
            {
                Text = shelf.Title ?? string.Empty,
                FontFamily = AppFonts.Bold,
                FontSize = 18,
                MaxWidth = Math.Max(200, Window.Current.Bounds.Width - 64),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
            });
            var texts = new StackPanel { Background = new SolidColorBrush(Colors.Transparent), Padding = new Thickness(16, 0, 16, 14) };
            texts.Children.Add(line);
            if (!string.IsNullOrWhiteSpace(shelf.Subtitle))
                texts.Children.Add(new TextBlock
                {
                    Text = shelf.Subtitle,
                    FontFamily = AppFonts.Regular,
                    FontSize = 12,
                    Margin = new Thickness(0, 4, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = App.GetThemeBrush("AppSecondaryTextBrush")
                });
            if (shelf.PlaylistId == null && shelf.Tab == null) return texts;

            line.Children.Add(new FontIcon
            {
                Glyph = "",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 14,
                Margin = new Thickness(8, 3, 0, 0),
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
            });
            var open = new Button
            {
                Style = (Style)Application.Current.Resources["CardButtonStyle"],
                Content = texts,
                Margin = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(open, shelf.Title ?? string.Empty);
            open.Click += async (s, e) =>
            {
                if (shelf.PlaylistId != null)
                    Frame.Navigate(typeof(Playlist), new PlaylistItem { PlaylistId = shelf.PlaylistId, Title = shelf.Title });
                else if (_tabEndpoints.ContainsKey(shelf.Tab.Value))
                    await SwitchChannelTabAsync(shelf.Tab.Value);
            };
            return open;
        }

        // A few rows and an arrow that shows the rest.
        private void AddRows(Panel panel, List<object> items, string template)
        {
            panel.Children.Add(CreateRows(items.Take(ShelfRows), template));
            if (items.Count <= ShelfRows) return;
            var more = PageTitleBar.CreateButton("", "ShowMore");
            more.HorizontalAlignment = HorizontalAlignment.Stretch;
            more.Width = double.NaN;
            more.Click += (s, e) =>
            {
                panel.Children.Remove(more);
                panel.Children.Add(CreateRows(items.Skip(ShelfRows), template));
            };
            panel.Children.Add(more);
        }

        private ItemsControl CreateRows(IEnumerable<object> items, string template)
        {
            return new ItemsControl
            {
                ItemTemplate = (DataTemplate)Resources[template],
                ItemsSource = items.ToList(),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
        }

        private static ScrollViewer CreateScroller(UIElement content)
        {
            return new ScrollViewer
            {
                HorizontalScrollMode = ScrollMode.Enabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollMode = ScrollMode.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                ZoomMode = ZoomMode.Disabled,
                Content = content
            };
        }

        private UIElement CreateStrip(IEnumerable<VideoCardItem> videos, string template)
        {
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Padding = new Thickness(16, 0, 4, 0) };
            foreach (var video in videos)
                strip.Children.Add(new ContentPresenter
                {
                    Content = video,
                    ContentTemplate = (DataTemplate)Resources[template],
                    VerticalAlignment = VerticalAlignment.Top
                });
            return CreateScroller(strip);
        }

        private UIElement CreateChannelStrip(IEnumerable<ChannelLink> channels)
        {
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Padding = new Thickness(8, 0, 8, 0) };
            foreach (var channel in channels)
            {
                var link = channel;
                var picture = new Ellipse { Width = 88, Height = 88, Fill = App.GetThemeBrush("AvatarPlaceholderBrush") };
                Uri uri;
                if (Uri.TryCreate(link.Picture, UriKind.Absolute, out uri))
                    picture.Fill = new ImageBrush { ImageSource = new BitmapImage(uri) { DecodePixelWidth = 176 }, Stretch = Stretch.UniformToFill };
                var card = new StackPanel { Width = 120, Background = new SolidColorBrush(Colors.Transparent) };
                card.Children.Add(picture);
                card.Children.Add(CreateCentered(link.Title, 14, AppFonts.Medium, "AppPrimaryTextBrush", 8));
                card.Children.Add(CreateCentered(link.Subscribers, 12, AppFonts.Regular, "AppSecondaryTextBrush", 2));
                var open = new Button
                {
                    Style = (Style)Application.Current.Resources["CardButtonStyle"],
                    Content = card,
                    Margin = new Thickness(0),
                    Padding = new Thickness(0)
                };
                AutomationProperties.SetName(open, link.Title ?? string.Empty);
                open.Click += (s, e) => Frame.Navigate(typeof(Channel), link.ChannelId);
                strip.Children.Add(open);
            }
            return CreateScroller(strip);
        }

        private static TextBlock CreateCentered(string text, double size, FontFamily font, string brush, double top)
        {
            return new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = size,
                FontFamily = font,
                Margin = new Thickness(6, top, 6, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = App.GetThemeBrush(brush)
            };
        }
    }
}
