using System;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Shapes;

namespace YouTube
{
    // The floating player of the phone, as in the Android app: it shrinks out of the video page,
    // rests only in the four corners and hides behind a side edge.
    //
    // The picture keeps the size it had on the page and is only scaled. A new size would rebuild
    // the video surface, and a scale runs on the compositor, so the movement goes on while the UI
    // thread builds the page behind it.
    internal static class PhoneMiniPlayer
    {
        private const double LongEdge = 192;
        private const double Margin = 8;
        private const double BottomBar = 52;
        private const double TabWidth = 24;
        private const double Radius = 8;
        private const double DoubleTapMilliseconds = 220;
        private const double DragStart = 8;
        private const double MoveMilliseconds = 320;
        private const double SnapMilliseconds = 260;

        private static Popup _popup;
        private static Canvas _layer;
        private static Rectangle _scrim;
        private static Grid _card;
        private static Grid _chrome;
        private static RoundedClip _cardClip;
        private static RoundedClip _progressClip;
        private static Rectangle _progress;
        private static Border _tab;
        private static TextBlock _tabArrow;
        private static Button _play;
        private static Button _close;
        private static Image _playIcon;
        private static CompositeTransform _cardTransform;
        private static CompositeTransform _chromeTransform;
        private static DispatcherTimer _timer;
        private static DispatcherTimer _tapTimer;

        private static CustomVideoPlayer _player;
        private static Action _onRestore;
        private static Action _onClosed;

        private static Rect _page;           // the player on the video page, in window coordinates
        private static double _windowWidth;
        private static double _aspect;
        private static bool _left;           // the corner, kept while the app is open
        private static bool _top;
        private static bool _hidden;
        private static bool _large;          // twice tapped: as wide as the screen
        private static bool _leaving;

        private static double _x, _y, _scale = 1;
        private static Storyboard _move;
        private static DateTime _moveStarted;
        private static double _moveLength;
        private static double _fromX, _fromY, _fromScale;

        private static bool _pressed;
        private static bool _dragging;
        private static bool _ignorePress;
        private static Point _pressPoint;
        private static double _pressX, _pressY;
        private static Point _lastPoint;
        private static ulong _lastTime;
        private static double _speedX, _speedY;

        public static bool IsUsed { get { return ResponsiveLayout.IsPhoneDevice; } }
        public static bool IsActive { get { return _player != null; } }
        public static CustomVideoPlayer ActivePlayer { get { return _player; } }

        private static double MiniWidth
        {
            get
            {
                var width = _aspect >= 1 ? LongEdge : LongEdge * _aspect;
                if (!_large) return width;
                var area = GetFreeArea();
                return Math.Max(width, Math.Min(area.Width - Margin * 2, area.Height * 0.5 * _aspect));
            }
        }
        private static double MiniHeight { get { return MiniWidth / _aspect; } }

        // Where the page's player comes to rest, for the page which drags it there.
        public static Rect GetRestingPlace(double aspect, Rect page)
        {
            _aspect = CheckAspect(aspect);
            _top = false;
            var picture = GetPictureSize(page);
            var scale = MiniWidth / picture.Width;
            var place = GetCorner(_left, _top);
            return new Rect(place.X - (page.Width - picture.Width) / 2 * scale,
                place.Y - (page.Height - picture.Height) / 2 * scale, page.Width * scale, page.Height * scale);
        }

        // page: the player at its full size on the page. current: where the drag has left it.
        public static void Show(CustomVideoPlayer player, double aspect, Rect page, Rect current, Action onRestore, Action onClosed)
        {
            EnsureUi();
            _aspect = CheckAspect(aspect);
            _page = page;
            _windowWidth = Window.Current.Bounds.Width;
            _onRestore = onRestore;
            _onClosed = onClosed;
            _player = player;
            _hidden = false;
            _leaving = false;
            _pressed = false;
            // Out of a page it always goes down, also when it last rested at the top.
            _top = false;

            player.Width = double.NaN;
            player.Height = double.NaN;
            player.MinHeight = 0;
            player.HorizontalAlignment = HorizontalAlignment.Stretch;
            player.VerticalAlignment = VerticalAlignment.Stretch;
            try { player.SuspendNonPlaybackVisuals(); } catch { }
            player.SetMiniMode(true);

            ApplySizes();
            _layer.Width = Window.Current.Bounds.Width;
            _layer.Height = Window.Current.Bounds.Height;
            _scrim.Width = _layer.Width;
            _scrim.Height = _layer.Height;
            _scrim.Fill = App.GetThemeBrush("AppSurfaceBrush");
            _scrim.Opacity = 1;
            _scrim.Visibility = Visibility.Visible;
            _chrome.Opacity = 0;
            _chrome.IsHitTestVisible = false;
            _card.Opacity = 1;

            _tab.Visibility = Visibility.Collapsed;
            _cardClip.Content.Children.Clear();
            _cardClip.Content.Children.Add(player);
            UpdateChrome();
            var scale = current.Width / Math.Max(1, page.Width);
            SetPosition(current.X + (page.Width - _card.Width) / 2 * scale,
                current.Y + (page.Height - _card.Height) / 2 * scale, scale);
            _popup.IsOpen = true;
            Window.Current.SizeChanged -= Window_SizeChanged;
            Window.Current.SizeChanged += Window_SizeChanged;
            _timer.Start();
        }

        // Starts the way to the corner and returns when the compositor has it, so that the page
        // behind can be built without stopping the picture.
        public static async Task StartMoveToCornerAsync()
        {
            await NextFrameAsync();
            if (_player == null) return;
            var place = GetCorner(_left, _top);
            MoveTo(place.X, place.Y, MiniWidth / _card.Width, MoveMilliseconds, delegate { ShowChrome(true); });
            await NextFrameAsync();
            await NextFrameAsync();
        }

        // The page behind is there: let it appear.
        public static async void RevealPage()
        {
            await NextFrameAsync();
            await NextFrameAsync();
            if (_player == null || _leaving) return;
            Fade(_scrim, 0, 220, delegate { if (!_leaving) _scrim.Visibility = Visibility.Collapsed; });
        }

        public static void UpdateAspectRatio(double aspect)
        {
            if (_player == null) return;
            aspect = CheckAspect(aspect);
            if (Math.Abs(aspect - _aspect) < 0.001) return;
            _aspect = aspect;
            ApplySizes();
            if (_pressed || _leaving) return;
            PlaceWithoutMovement();
        }

        // Gives the living player back to its page.
        public static CustomVideoPlayer ReleasePlayerForRestore()
        {
            var player = _player;
            Hide();
            if (player != null)
            {
                try { player.SetMiniMode(false); } catch { }
                try { player.ResumeNonPlaybackVisuals(); } catch { }
            }
            return player;
        }

        public static void Close()
        {
            var player = _player;
            var onClosed = _onClosed;
            Hide();
            if (player != null)
            {
                // The page which owns the control is cached and loads the next video into it.
                try { player.SetMiniMode(false); } catch { }
                try { player.StopAndReleasePlayback(); } catch { }
            }
            if (onClosed != null)
            {
                try { onClosed(); } catch { }
            }
        }

        private static void Hide()
        {
            StopMove();
            _player = null;
            _onRestore = null;
            _onClosed = null;
            _pressed = false;
            _dragging = false;
            if (_popup == null) return;
            _timer.Stop();
            _tapTimer.Stop();
            Window.Current.SizeChanged -= Window_SizeChanged;
            _cardClip.Content.Children.Clear();
            _popup.IsOpen = false;
        }

        private static void EnsureUi()
        {
            if (_popup != null) return;

            _scrim = new Rectangle { IsHitTestVisible = false };
            _cardTransform = new CompositeTransform();
            _cardClip = new RoundedClip();
            _cardClip.Content.Background = new SolidColorBrush(Colors.Black);
            _card = _cardClip.Root;
            _card.IsHitTestVisible = false;
            _card.RenderTransform = _cardTransform;
            _chromeTransform = new CompositeTransform();
            _chrome = new Grid
            {
                Background = new SolidColorBrush(Colors.Transparent),
                RenderTransform = _chromeTransform
            };

            _playIcon = new Image { Width = 24, Height = 24 };
            var play = _play = MiniPlayer.MakeGlyphButton(string.Empty);
            play.Content = _playIcon;
            play.HorizontalAlignment = HorizontalAlignment.Left;
            play.VerticalAlignment = VerticalAlignment.Top;
            play.Margin = new Thickness(0);
            play.Click += delegate { TogglePlay(); };
            var close = _close = MiniPlayer.MakeGlyphButton("\uE711");
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.VerticalAlignment = VerticalAlignment.Top;
            close.Margin = new Thickness(0);
            close.Click += delegate { Close(); };
            _progress = new Rectangle
            {
                Height = 2,
                Width = 0,
                Fill = new SolidColorBrush(Color.FromArgb(255, 255, 0, 51)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false
            };
            _progressClip = new RoundedClip();
            _progressClip.Root.IsHitTestVisible = false;
            // The white buttons have to be seen on a bright picture too.
            var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            shade.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x66, 0, 0, 0), Offset = 0 });
            shade.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, 0, 0, 0), Offset = 1 });
            _progressClip.Content.Children.Add(new Rectangle { Height = 56, VerticalAlignment = VerticalAlignment.Top, Fill = shade });
            _progressClip.Content.Children.Add(_progress);
            _chrome.Children.Add(_progressClip.Root);
            _chrome.Children.Add(play);
            _chrome.Children.Add(close);

            // What remains of a hidden player: a tab with an arrow at the edge of the screen.
            _tabArrow = new TextBlock
            {
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _tab = new Border { Width = TabWidth, Child = _tabArrow, Visibility = Visibility.Collapsed };
            _chrome.Children.Add(_tab);
            // A drag may begin on a button too, and buttons mark their events as handled.
            _chrome.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Chrome_PointerPressed), true);
            _chrome.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Chrome_PointerMoved), true);
            _chrome.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Chrome_PointerReleased), true);
            _chrome.PointerCanceled += Chrome_PointerReleased;
            _chrome.PointerCaptureLost += (s, e) => { if (ReferenceEquals(e.OriginalSource, _chrome)) Chrome_PointerReleased(s, e); };

            _layer = new Canvas();
            _layer.Children.Add(_scrim);
            _layer.Children.Add(_card);
            _layer.Children.Add(_chrome);
            _popup = new Popup { Child = _layer, IsLightDismissEnabled = false };

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _timer.Tick += delegate { UpdateChrome(); };
            _tapTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(DoubleTapMilliseconds) };
            _tapTimer.Tick += delegate { _tapTimer.Stop(); Expand(); };
        }

        private static void ApplySizes()
        {
            var picture = GetPictureSize(_page);
            _cardClip.SetSize(picture.Width, picture.Height, Radius * picture.Width / MiniWidth);
            // The control keeps the size of the page, bars included, and the card shows the picture.
            if (_player != null)
            {
                var x = (picture.Width - _page.Width) / 2;
                var y = (picture.Height - _page.Height) / 2;
                _player.Margin = new Thickness(x, y, x, y);
            }
            _progressClip.SetSize(MiniWidth, MiniHeight, Radius);
            _chrome.Width = MiniWidth;
            _chrome.Height = MiniHeight;
        }

        // The player of a page can have bars around the picture; the floating one has none.
        private static Size GetPictureSize(Rect page)
        {
            var width = Math.Max(1, Math.Min(page.Width, page.Height * _aspect));
            return new Size(width, width / _aspect);
        }

        // The buttons belong to the player and the tab to its hidden state.
        private static void ShowTab(bool show)
        {
            if (show)
            {
                _tab.Background = App.GetThemeBrush("AppSurfaceBrush");
                _tab.BorderBrush = App.GetThemeBrush("AppSecondaryTextBrush");
                _tabArrow.Foreground = App.GetThemeBrush("AppPrimaryTextBrush");
                _tabArrow.Text = _left ? "\uE76C" : "\uE76B";
                _tab.HorizontalAlignment = _left ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                _tab.Margin = _left ? new Thickness(0, 0, -TabWidth, 0) : new Thickness(-TabWidth, 0, 0, 0);
                _tab.CornerRadius = _left ? new CornerRadius(0, Radius, Radius, 0) : new CornerRadius(Radius, 0, 0, Radius);
                _tab.BorderThickness = _left ? new Thickness(0, 1, 1, 1) : new Thickness(1, 1, 0, 1);
                _tab.Opacity = 1;
            }
            _tab.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        private static void ShowChrome(bool show)
        {
            if (_player == null) return;
            _chrome.IsHitTestVisible = show;
            Fade(_chrome, show ? 1 : 0, 120, null);
        }

        private static void UpdateChrome()
        {
            if (_player == null) return;
            App.SetThemeImageSource(_playIcon, _player.IsPlaying ? "Assets/Dark/player/pause.png" : "Assets/Dark/player/play.png");
            var length = _player.ParsedDuration.TotalSeconds;
            var part = length > 0 ? _player.CurrentPlaybackPosition.TotalSeconds / length : 0;
            _progress.Width = MiniWidth * Math.Max(0, Math.Min(1, part));
        }

        private static void TogglePlay()
        {
            if (_player == null) return;
            try
            {
                if (_player.IsPlaying) _player.Pause();
                else _player.Play();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[MiniPlayer] Toggle failed: " + ex.Message);
            }
            UpdateChrome();
        }

        // ---- Places

        private static double CheckAspect(double aspect)
        {
            return aspect >= 0.45 && aspect <= 3.5 ? aspect : 16.0 / 9.0;
        }

        private static Rect GetFreeArea()
        {
            var area = Window.Current.Bounds;
            area.X = 0;
            area.Y = 0;
            try
            {
                var bounds = Window.Current.Bounds;
                var visible = ApplicationView.GetForCurrentView().VisibleBounds;
                if (visible.Width > 0 && visible.Height > 0)
                    area = new Rect(visible.X - bounds.X, visible.Y - bounds.Y, visible.Width, visible.Height);
            }
            catch { }
            return area;
        }

        private static Point GetCorner(bool left, bool top)
        {
            var area = GetFreeArea();
            return new Point(
                left ? area.X + Margin : area.Right - MiniWidth - Margin,
                top ? area.Y + Margin : area.Bottom - BottomBar - Margin - MiniHeight);
        }

        private static Point GetPlace()
        {
            var place = GetCorner(_left, _top);
            if (_hidden)
            {
                var area = GetFreeArea();
                place.X = _left ? area.X - MiniWidth : area.Right;
            }
            return place;
        }

        private static void Window_SizeChanged(object sender, WindowSizeChangedEventArgs e)
        {
            if (_player == null) return;
            _layer.Width = _scrim.Width = e.Size.Width;
            _layer.Height = _scrim.Height = e.Size.Height;
            if (!_leaving) PlaceWithoutMovement();
        }

        private static void PlaceWithoutMovement()
        {
            StopMove();
            var place = GetPlace();
            SetPosition(place.X, place.Y, MiniWidth / _card.Width);
            ApplySizes();
            ShowTab(_hidden);
            ShowChrome(true);
        }

        // ---- Movement

        private static void SetPosition(double x, double y, double scale)
        {
            _x = x;
            _y = y;
            _scale = scale;
            _cardTransform.TranslateX = x;
            _cardTransform.TranslateY = y;
            _cardTransform.ScaleX = scale;
            _cardTransform.ScaleY = scale;
            _chromeTransform.TranslateX = x;
            _chromeTransform.TranslateY = y;
        }

        private static void MoveTo(double x, double y, double scale, double milliseconds, Action completed)
        {
            StopMove();
            _fromX = _x;
            _fromY = _y;
            _fromScale = _scale;
            // The resting values stay underneath: they show when the storyboard is taken off.
            SetPosition(x, y, scale);

            var board = new Storyboard();
            Add(board, _cardTransform, "TranslateX", _fromX, x, milliseconds);
            Add(board, _cardTransform, "TranslateY", _fromY, y, milliseconds);
            if (Math.Abs(_fromScale - scale) > 0.0001)
            {
                Add(board, _cardTransform, "ScaleX", _fromScale, scale, milliseconds);
                Add(board, _cardTransform, "ScaleY", _fromScale, scale, milliseconds);
            }
            Add(board, _chromeTransform, "TranslateX", _fromX, x, milliseconds);
            Add(board, _chromeTransform, "TranslateY", _fromY, y, milliseconds);
            board.Completed += delegate
            {
                if (_move != board) return;
                _move = null;
                board.Stop();
                if (completed != null && _player != null) completed();
            };
            _move = board;
            _moveLength = milliseconds;
            _moveStarted = DateTime.UtcNow;
            board.Begin();
        }

        // A finger may catch the player on its way: it goes on from the place where it is seen.
        private static void StopMove()
        {
            if (_move == null) return;
            var board = _move;
            _move = null;
            var rest = 1 - Math.Max(0, Math.Min(1, (DateTime.UtcNow - _moveStarted).TotalMilliseconds / _moveLength));
            var done = 1 - rest * rest * rest;
            board.Stop();
            SetPosition(_fromX + (_x - _fromX) * done, _fromY + (_y - _fromY) * done, _fromScale + (_scale - _fromScale) * done);
        }

        private static void Add(Storyboard board, DependencyObject target, string property, double from, double to, double milliseconds)
        {
            var animation = new DoubleAnimation
            {
                From = from,
                To = to,
                Duration = TimeSpan.FromMilliseconds(milliseconds),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            board.Children.Add(animation);
        }

        internal static void Fade(UIElement element, double to, double milliseconds, Action completed)
        {
            var board = new Storyboard();
            Add(board, element, "Opacity", element.Opacity, to, milliseconds);
            board.Completed += delegate
            {
                element.Opacity = to;
                board.Stop();
                if (completed != null) completed();
            };
            board.Begin();
        }

        internal static Task NextFrameAsync()
        {
            var done = new TaskCompletionSource<bool>();
            EventHandler<object> handler = null;
            handler = delegate
            {
                CompositionTarget.Rendering -= handler;
                done.TrySetResult(true);
            };
            CompositionTarget.Rendering += handler;
            return done.Task;
        }

        // ---- The finger

        private static void Chrome_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (_player == null || _leaving || _pressed) return;
            if (_tapTimer.IsEnabled && IsButton(e.OriginalSource as DependencyObject)) _tapTimer.Stop();
            _ignorePress = IsButton(e.OriginalSource as DependencyObject) && !_hidden;
            StopMove();
            _pressed = true;
            _dragging = false;
            var point = e.GetCurrentPoint(null);
            _pressPoint = _lastPoint = point.Position;
            _lastTime = point.Timestamp;
            _speedX = _speedY = 0;
            _pressX = _x;
            _pressY = _y;
            if (!_ignorePress) _chrome.CapturePointer(e.Pointer);
        }

        private static void Chrome_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_pressed || !e.Pointer.IsInContact) return;
            var point = e.GetCurrentPoint(null);
            var dx = point.Position.X - _pressPoint.X;
            var dy = point.Position.Y - _pressPoint.Y;
            if (!_dragging)
            {
                if (Math.Abs(dx) < DragStart && Math.Abs(dy) < DragStart) return;
                _dragging = true;
                // A drag may begin on a button: the button gives the finger up.
                _chrome.CapturePointer(e.Pointer);
                ShowTab(false);
            }

            var time = (point.Timestamp - _lastTime) / 1000.0;
            if (time > 0)
            {
                _speedX = _speedX * 0.4 + (point.Position.X - _lastPoint.X) / time * 0.6;
                _speedY = _speedY * 0.4 + (point.Position.Y - _lastPoint.Y) / time * 0.6;
                _lastPoint = point.Position;
                _lastTime = point.Timestamp;
            }

            var area = GetFreeArea();
            var x = Math.Max(area.X - MiniWidth, Math.Min(area.Right, _pressX + dx));
            var y = Math.Max(area.Y, Math.Min(area.Bottom - MiniHeight, _pressY + dy));
            SetPosition(x, y, _scale);
            e.Handled = true;
        }

        private static void Chrome_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!_pressed) return;
            var wasDragging = _dragging;
            _pressed = false;
            _dragging = false;
            try { _chrome.ReleasePointerCapture(e.Pointer); } catch { }
            if (_player == null || _leaving) return;

            if (wasDragging)
            {
                // A finger which stopped before it was lifted throws nothing.
                var idle = (e.GetCurrentPoint(null).Timestamp - _lastTime) / 1000.0;
                if (idle > 80) _speedX = _speedY = 0;
                SettleAfterDrag();
                return;
            }
            if (_ignorePress) { MoveToPlace(); return; }
            if (_hidden)
            {
                _hidden = false;
                MoveToPlace();
                return;
            }
            if (_tapTimer.IsEnabled)
            {
                _tapTimer.Stop();
                Resize();
                return;
            }
            _tapTimer.Start();
        }

        private static void SettleAfterDrag()
        {
            var area = GetFreeArea();
            // Half of it behind the edge: it hides. A throw counts as the way it would still go.
            var middle = _x + MiniWidth / 2 + (Math.Abs(_speedX) > Math.Abs(_speedY) ? _speedX * 80 : 0);
            var outside = _x < area.X || _x + MiniWidth > area.Right;
            _hidden = outside && (middle < area.X || middle > area.Right);

            // Where a thrown player would come to a stop decides the corner.
            var x = _x + MiniWidth / 2 + (_hidden ? 0 : _speedX * 150);
            var y = _y + MiniHeight / 2 + _speedY * 150;
            _left = x < area.X + area.Width / 2;
            _top = y < area.Y + area.Height / 2;
            MoveToPlace();
        }

        private static void MoveToPlace()
        {
            var place = GetPlace();
            ShowTab(_hidden);
            MoveTo(place.X, place.Y, MiniWidth / _card.Width, SnapMilliseconds, null);
        }

        // Two taps: between the small size and the width of the screen.
        private static void Resize()
        {
            _large = !_large;
            _chrome.Opacity = 0;
            var place = GetPlace();
            MoveTo(place.X, place.Y, MiniWidth / _card.Width, SnapMilliseconds, delegate
            {
                ApplySizes();
                UpdateChrome();
                ShowChrome(true);
            });
        }

        private static async void Expand()
        {
            var restore = _onRestore;
            if (restore == null) return;
            _leaving = true;
            ShowChrome(false);
            if (Math.Abs(Window.Current.Bounds.Width - _windowWidth) < 1)
            {
                _scrim.Fill = App.GetThemeBrush("AppSurfaceBrush");
                _scrim.Visibility = Visibility.Visible;
                Fade(_scrim, 1, 180, null);
                MoveTo(_page.X + (_page.Width - _card.Width) / 2, _page.Y + (_page.Height - _card.Height) / 2, 1, SnapMilliseconds, null);
                // The page takes the UI thread for a moment: the cover must be closed before.
                await Task.Delay(190);
            }
            if (_player != null) restore();
        }

        private static bool IsButton(DependencyObject source)
        {
            while (source != null && source != _chrome)
            {
                if (source is ButtonBase) return true;
                source = VisualTreeHelper.GetParent(source);
            }
            return false;
        }
    }
}
