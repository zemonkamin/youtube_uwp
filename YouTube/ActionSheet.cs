using System;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Shapes;

namespace YouTube
{
    // The rounded menu that rises from the bottom of the screen in the Android app. One at a time,
    // above every page; it closes with a tap outside, a swipe down or the back button.
    internal sealed class ActionSheet
    {
        private const double RowHeight = 48;
        private const double SideMargin = 8;
        private const int OpenMs = 220;
        private const int CloseMs = 160;
        private const double DismissDistance = 70;

        private static ActionSheet _current;

        private readonly Popup _popup = new Popup();
        private readonly Grid _root = new Grid();
        private readonly Border _scrim = new Border();
        private readonly Border _sheet = new Border();
        private readonly TranslateTransform _position = new TranslateTransform();
        private readonly StackPanel _rows = new StackPanel();
        private bool _closing;

        internal ActionSheet()
        {
            _scrim.Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0));
            _scrim.Tapped += (s, e) => Close();
            _root.Children.Add(_scrim);

            var handle = new Border
            {
                Width = 40,
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(0, 8, 0, 8),
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = App.GetThemeBrush("AppMutedTextBrush")
            };
            var scroller = new ScrollViewer
            {
                Content = _rows,
                VerticalScrollMode = ScrollMode.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollMode = ScrollMode.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var grip = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
            grip.Children.Add(handle);
            grip.ManipulationMode = ManipulationModes.TranslateY;
            grip.ManipulationDelta += (s, e) => { _position.Y = Math.Max(0, _position.Y + e.Delta.Translation.Y); };
            grip.ManipulationCompleted += (s, e) =>
            {
                if (_position.Y > DismissDistance || e.Velocities.Linear.Y > 0.6) Close();
                else Animate(0, OpenMs, null);
            };
            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.Children.Add(grip);
            Grid.SetRow(scroller, 1);
            layout.Children.Add(scroller);

            _sheet.Child = layout;
            _sheet.CornerRadius = new CornerRadius(12);
            _sheet.VerticalAlignment = VerticalAlignment.Bottom;
            _sheet.MaxWidth = 480;
            _sheet.Padding = new Thickness(0, 0, 0, 8);
            _sheet.Background = App.GetThemeBrush("AppSheetBrush");
            _sheet.RenderTransform = _position;
            _root.Children.Add(_sheet);
            _root.RequestedTheme = App.GetCurrentElementTheme();
            _popup.Child = _root;
        }

        // What the back button closes while a dialog of the app is open under no sheet.
        internal static Action BackInterceptor;

        internal bool IsOpen { get { return _popup.IsOpen && !_closing; } }

        // Registered before any page exists, so it answers the back button first.
        internal static void Initialize()
        {
            SystemNavigationManager.GetForCurrentView().BackRequested += (s, e) =>
            {
                if (_current == null)
                {
                    if (BackInterceptor == null) return;
                    e.Handled = true;
                    BackInterceptor();
                    return;
                }
                e.Handled = true;
                _current.Close();
            };
        }

        internal static void CloseCurrent()
        {
            if (_current != null) _current.Close();
        }

        internal ActionSheet AddTitle(string text)
        {
            _rows.Children.Add(new TextBlock
            {
                Text = text ?? string.Empty,
                Margin = new Thickness(16, 4, 16, 10),
                FontSize = 18,
                FontFamily = AppFonts.Medium,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
            });
            return this;
        }

        internal ActionSheet AddContent(UIElement content)
        {
            _rows.Children.Add(content);
            return this;
        }

        internal void RemoveContent(UIElement content)
        {
            _rows.Children.Remove(content);
        }

        // The icon is a character of the Windows icon font or the path of one of the app's pictures.
        internal ActionSheet Add(string icon, string text, Action action, string value = null, bool opensMenu = false)
        {
            var button = CreateRow(icon, text, value, opensMenu);
            button.Click += (s, e) =>
            {
                Close();
                if (action != null) action();
            };
            _rows.Children.Add(button);
            return this;
        }

        // A choice: the mark stands where the other rows have their picture.
        internal ActionSheet AddOption(string text, string detail, bool isChosen, Action action)
        {
            var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 0, 8) };
            lines.Children.Add(CreateText(text, 16, "AppPrimaryTextBrush"));
            if (!string.IsNullOrEmpty(detail))
            {
                var second = CreateText(detail, 12, "AppSecondaryTextBrush");
                second.TextWrapping = TextWrapping.Wrap;
                second.Margin = new Thickness(0, 2, 0, 0);
                lines.Children.Add(second);
            }
            var button = CreateRow(isChosen ? "\uE73E" : null, null, null);
            var row = (Grid)button.Content;
            row.Height = double.NaN;
            row.MinHeight = RowHeight;
            row.ColumnDefinitions[0].Width = new GridLength(48);
            Grid.SetColumn(lines, 1);
            row.Children.Add(lines);
            AutomationProperties.SetName(button, text ?? string.Empty);
            button.Click += (s, e) =>
            {
                Close();
                if (action != null) action();
            };
            _rows.Children.Add(button);
            return this;
        }

        // A switch; the menu stays open.
        internal ActionSheet AddToggle(string icon, string text, bool isOn, Action<bool> changed)
        {
            var track = new Border { Width = 36, Height = 22, CornerRadius = new CornerRadius(11) };
            var knob = new Ellipse { Width = 16, Height = 16, Margin = new Thickness(3, 0, 3, 0) };
            track.Child = knob;
            Action show = () =>
            {
                track.Background = App.GetThemeBrush(isOn ? "AppPrimaryTextBrush" : "AppMutedTextBrush");
                knob.Fill = App.GetThemeBrush("AppSheetBrush");
                knob.HorizontalAlignment = isOn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            };
            show();
            var button = CreateRow(icon, text, null);
            Grid.SetColumn(track, 2);
            ((Grid)button.Content).Children.Add(track);
            button.Click += (s, e) =>
            {
                isOn = !isOn;
                show();
                changed(isOn);
            };
            _rows.Children.Add(button);
            return this;
        }

        internal ActionSheet AddSeparator()
        {
            _rows.Children.Add(new Border
            {
                Height = 1,
                Margin = new Thickness(12, 4, 12, 4),
                Background = App.GetThemeBrush("AppMutedTextBrush"),
                Opacity = 0.4
            });
            return this;
        }

        internal ActionSheet AddNote(string text)
        {
            var note = CreateText(text, 14, "AppPrimaryTextBrush");
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(12, 6, 12, 10);
            _rows.Children.Add(note);
            return this;
        }

        private static TextBlock CreateText(string text, double size, string brush)
        {
            return new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = size,
                FontFamily = AppFonts.Regular,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = App.GetThemeBrush(brush)
            };
        }

        internal static Button CreateRow(string icon, string text, string value, bool opensMenu = false)
        {
            var row = new Grid { Height = RowHeight, Padding = new Thickness(16, 0, 16, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(string.IsNullOrEmpty(icon) ? 0 : 48) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (!string.IsNullOrEmpty(icon)) row.Children.Add(CreateIcon(icon));

            var label = new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = 16,
                FontFamily = AppFonts.Regular,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
            };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);

            if (opensMenu || !string.IsNullOrEmpty(value))
            {
                var detail = new TextBlock
                {
                    Text = value ?? string.Empty,
                    FontSize = 14,
                    MaxWidth = 170,
                    Margin = new Thickness(8, 0, 18, 0),
                    FontFamily = AppFonts.Regular,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = App.GetThemeBrush("AppSecondaryTextBrush")
                };
                Grid.SetColumn(detail, 2);
                row.Children.Add(detail);
                var arrow = new Image { Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Right };
                App.SetThemeImageSource(arrow, "Assets/player/skip.png");
                Grid.SetColumn(arrow, 2);
                row.Children.Add(arrow);
            }

            var button = new Button
            {
                Content = row,
                Style = (Style)Application.Current.Resources["CardButtonStyle"],
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            row.Background = new SolidColorBrush(Colors.Transparent);
            AutomationProperties.SetName(button, text ?? string.Empty);
            return button;
        }

        internal static FrameworkElement CreateIcon(string icon, double size = 24)
        {
            if (icon.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                var image = new Image
                {
                    Width = size,
                    Height = size,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center
                };
                App.SetThemeImageSource(image, icon);
                return image;
            }
            if (icon.StartsWith("F0 ", StringComparison.Ordinal))
                return new Viewbox
                {
                    Width = size,
                    Height = size,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new Canvas
                    {
                        Width = 24,
                        Height = 24,
                        Children = { new Path { Data = CustomVideoPlayer.ParsePath(icon), Fill = App.GetThemeBrush("AppPrimaryTextBrush") } }
                    }
                };
            return new FontIcon
            {
                Glyph = icon,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = size - 4,
                Width = size,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
            };
        }

        internal void Show()
        {
            if (_current != null) _current.CloseNow();
            _current = this;
            Resize();
            Window.Current.SizeChanged += Window_SizeChanged;
            _scrim.Opacity = 0;
            _popup.IsOpen = true;
            _sheet.UpdateLayout();
            _position.Y = Math.Max(120, _sheet.ActualHeight);
            Animate(0, OpenMs, null);
            Fade(1, OpenMs);
        }

        private void Window_SizeChanged(object sender, WindowSizeChangedEventArgs e) { Resize(); }

        private void Resize()
        {
            var bounds = Window.Current.Bounds;
            _root.Width = bounds.Width;
            _root.Height = bounds.Height;
            var bottom = 0.0;
            try
            {
                // With the software buttons on the screen the window reaches below them.
                var visible = ApplicationView.GetForCurrentView().VisibleBounds;
                bottom = Math.Max(0, bounds.Bottom - visible.Bottom);
            }
            catch (Exception) { }
            _sheet.Margin = new Thickness(SideMargin, 24, SideMargin, SideMargin + bottom);
            _sheet.MaxHeight = Math.Max(160, bounds.Height * 0.8);
        }

        internal void Close()
        {
            if (_closing) return;
            _closing = true;
            if (ReferenceEquals(_current, this)) _current = null;
            Fade(0, CloseMs);
            Animate(_sheet.ActualHeight + 40, CloseMs, CloseNow);
        }

        private void CloseNow()
        {
            _closing = true;
            if (ReferenceEquals(_current, this)) _current = null;
            Window.Current.SizeChanged -= Window_SizeChanged;
            _popup.IsOpen = false;
        }

        private void Animate(double to, int milliseconds, Action done)
        {
            var move = new DoubleAnimation
            {
                To = to,
                Duration = TimeSpan.FromMilliseconds(milliseconds),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(move, _position);
            Storyboard.SetTargetProperty(move, "Y");
            var story = new Storyboard();
            story.Children.Add(move);
            if (done != null) story.Completed += (s, e) => done();
            story.Begin();
        }

        private void Fade(double to, int milliseconds)
        {
            var fade = new DoubleAnimation { To = to, Duration = TimeSpan.FromMilliseconds(milliseconds) };
            Storyboard.SetTarget(fade, _scrim);
            Storyboard.SetTargetProperty(fade, "Opacity");
            var story = new Storyboard();
            story.Children.Add(fade);
            story.Begin();
        }
    }
}
