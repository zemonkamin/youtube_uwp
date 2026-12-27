using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.UI.Composition;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Hosting;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    public sealed partial class CustomShortsPlayer : UserControl
    {
        private readonly DispatcherTimer _progressTimer;
        // Raised once per source, when the first frame is genuinely on screen.
        public event EventHandler PlaybackStarted;
        public event EventHandler<CustomVideoPlayer.CustomVideoPlayerMediaFailedEventArgs> PlaybackFailed;
        public string MediaRequestUserAgent { get; set; }
        public int RequestedQualityHeight { get; set; }
        private int _sourceGeneration;
        private int _assignedSourceGeneration;

        public void CancelPendingSourceSetup()
        {
            Interlocked.Increment(ref _sourceGeneration);
            _pendingAutoPlay = false;
        }
        private bool _reportedPlaybackStarted;
        private bool _pendingAutoPlay;
        private bool _isDisposed;
        private readonly Windows.Media.Playback.MediaPlayer _player = new Windows.Media.Playback.MediaPlayer();
        private MediaPlayerSurface _surface;
        private CompositionSurfaceBrush _videoBrush;
        private SpriteVisual _videoVisual;

        // The calls that act on the player, one after the other and never on the UI thread: while
        // it opens or closes a video on a phone, each of them can wait for half a second.
        private readonly object _playerWorkLock = new object();
        private Task _playerWork = Task.FromResult(false);
        private MediaStreamSource _activeDemuxedSource;
        private IDisposable _activeStream;
        private bool _readingProgress;
        private MediaPlayerState _state = MediaPlayerState.Closed;
        private TimeSpan _position;
        private TimeSpan _duration;
        private bool _hasSource;
        private bool _isPlaying;
        private bool _isUserSeeking;
        private bool _wasPlayingBeforeSeek;

        public bool IsPlaying
        {
            get { return _isPlaying; }
        }

        internal YouTube.Innertube.WatchHistorySample GetHistorySample()
        {
            return new YouTube.Innertube.WatchHistorySample
            {
                Active = !_isDisposed && _hasSource,
                Playing = _state == MediaPlayerState.Playing,
                Position = _position.TotalSeconds,
                Length = _duration.TotalSeconds,
                Rate = _desiredRate
            };
        }

        public CustomShortsPlayer()
        {
            this.InitializeComponent();

            _player.AutoPlay = false;
            _player.MediaOpened += Player_MediaOpened;
            _player.MediaEnded += Player_MediaEnded;
            _player.MediaFailed += Player_MediaFailed;
            _player.CurrentStateChanged += Player_CurrentStateChanged;
            ShowVideoSurface();

            _progressTimer = new DispatcherTimer();
            _progressTimer.Interval = TimeSpan.FromMilliseconds(250);
            _progressTimer.Tick += ProgressTimer_Tick;

            this.Unloaded += CustomShortsPlayer_Unloaded;
        }

        // The demuxer and progressive range stream preserve the issuing client's headers.
        private static readonly System.Net.Http.HttpClient _demuxHttp =
            YouTube.Innertube.YouTubeHttpClient.Shared.RawClient;

        private Task<MediaStreamSource> _prepared;
        private string _preparedKey;

        public bool HasPlaybackStarted { get { return _reportedPlaybackStarted; } }

        // Opens the streams of the next short and fetches their first seconds, so that a swipe
        // finds them ready.
        public void PrepareNext(PlayerFormatModel video, PlayerFormatModel audio)
        {
            if (_isDisposed || !PlaybackMemoryPolicy.AllowPreload || video == null || audio == null) return;
            var key = video.Url + "|" + audio.Url;
            if (key == _preparedKey) return;
            DiscardPrepared();
            _preparedKey = key;
            _prepared = Task.Run(() => DashDemuxer.CreateAsync(_demuxHttp, video, audio, video.MediaUserAgent, true));
        }

        private Task<MediaStreamSource> TakePrepared(PlayerFormatModel video, PlayerFormatModel audio)
        {
            if (_prepared == null || _preparedKey != video.Url + "|" + audio.Url) return Task.FromResult<MediaStreamSource>(null);
            var prepared = _prepared;
            _prepared = null;
            _preparedKey = null;
            return prepared;
        }

        private void DiscardPrepared()
        {
            var prepared = _prepared;
            _prepared = null;
            _preparedKey = null;
            if (prepared != null) { var ignored = DiscardPreparedAsync(prepared); }
        }

        private static async Task DiscardPreparedAsync(Task<MediaStreamSource> prepared)
        {
            try { DashDemuxer.Discard(await prepared.ConfigureAwait(false)); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Shorts] Discard preload: " + ex.Message); }
        }

        public void TrimMemory() { DiscardPrepared(); }

        // Plays a short through the on-the-fly DASH demuxer (adaptive H.264 video-only + AAC),
        // which is the only way past the muxed-progressive ceiling to 1080p on this platform.
        // Returns false when the streams can't be demuxed, so the caller can fall back to the URL.
        public async Task<bool> SetDemuxedSourceAsync(PlayerFormatModel video, PlayerFormatModel audio, bool autoPlay = true)
        {
            if (_isDisposed || video == null || audio == null
                || string.IsNullOrWhiteSpace(video.Url) || string.IsNullOrWhiteSpace(audio.Url))
            {
                return false;
            }

            var generation = Interlocked.Increment(ref _sourceGeneration);
            MediaStreamSource mss = null;
            var assigned = false;
            try
            {
                ShowLoading(true);
                ErrorMessageText.Visibility = Visibility.Collapsed;
                ErrorMessageText.Text = string.Empty;
                ProgressSlider.Value = 0;
                ProgressSlider.Maximum = 100;

                mss = await TakePrepared(video, audio)
                    ?? await Task.Run(() => DashDemuxer.CreateAsync(_demuxHttp, video, audio, video.MediaUserAgent));
                if (mss == null || _isDisposed || generation != _sourceGeneration)
                {
                    return false;
                }

                _pendingAutoPlay = autoPlay;
                _isUserSeeking = false;
                _isPlaying = false;
                _reportedPlaybackStarted = false;

                SetSubtitleCues(null); // captions are per-short; the page re-applies if one is chosen
                _assignedSourceGeneration = generation;
                assigned = await AssignSourceAsync(() => MediaSource.CreateFromMediaStreamSource(mss), generation, mss);
                if (!assigned || _isDisposed || generation != _sourceGeneration) return false;
                ApplyDesiredRate();
                System.Diagnostics.Debug.WriteLine(
                    "CustomShortsPlayer: demuxed source set (" + video.Height + "p)");
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: demux error: " + ex.Message);
                return false;
            }
            finally { if (!assigned) DashDemuxer.Discard(mss); }
        }

        private Task WithPlayer(Action<Windows.Media.Playback.MediaPlayer> action)
        {
            var player = _player;
            lock (_playerWorkLock)
            {
                _playerWork = _playerWork.ContinueWith(previous => action(player), TaskScheduler.Default);
                // Fire-and-forget transport commands must still observe native player failures.
                _playerWork.ContinueWith(failed =>
                {
                    var error = failed.Exception;
                    System.Diagnostics.Debug.WriteLine("[Shorts] Player command failed: " + error);
                }, TaskContinuationOptions.OnlyOnFaulted);
                return _playerWork;
            }
        }

        private async Task<bool> AssignSourceAsync(Func<MediaSource> create, int generation = -1,
            MediaStreamSource demuxed = null, IDisposable stream = null)
        {
            _progressTimer.Stop();
            _state = MediaPlayerState.Closed;
            _position = TimeSpan.Zero;
            _duration = TimeSpan.Zero;
            var assigned = false;
            await WithPlayer(player =>
            {
                if (generation >= 0 && (_isDisposed || generation != _sourceGeneration)) return;
                var source = _isDisposed ? null : create();
                player.Pause();
                player.Source = source;
                var previousDemuxed = _activeDemuxedSource;
                var previousStream = _activeStream;
                _activeDemuxedSource = source == null ? null : demuxed;
                _activeStream = source == null ? null : stream;
                _hasSource = assigned = source != null;
                // Stop old managed fetches after the handoff. Do not dispose a MediaSource
                // still held by the native player's asynchronous close operation.
                try { if (previousDemuxed != _activeDemuxedSource) DashDemuxer.Discard(previousDemuxed); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Shorts] Old demux cleanup: " + ex.Message); }
                try { if (previousStream != _activeStream && previousStream != null) previousStream.Dispose(); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Shorts] Old stream cleanup: " + ex.Message); }
            });
            return assigned;
        }

        public async Task<bool> SetSourceFromUriAsync(Uri uri, bool autoPlay = true)
        {
            if (uri == null || _isDisposed)
            {
                return false;
            }

            var generation = Interlocked.Increment(ref _sourceGeneration);
            MediaSource source = null;
            Innertube.PlaybackMediaStream stream = null;
            var assigned = false;
            try
            {
                ShowLoading(true);
                ErrorMessageText.Visibility = Visibility.Collapsed;
                ErrorMessageText.Text = string.Empty;
                ProgressSlider.Value = 0;
                ProgressSlider.Maximum = 100;
                _pendingAutoPlay = autoPlay;
                _isUserSeeking = false;
                _isPlaying = false;
                _reportedPlaybackStarted = false;

                var agent = MediaRequestUserAgent;
                if (uri.AbsoluteUri.IndexOf(".m3u8", StringComparison.OrdinalIgnoreCase) >= 0)
                    source = await CustomVideoPlayer.CreateShortsHlsSourceAsync(uri,
                        RequestedQualityHeight.ToString(System.Globalization.CultureInfo.InvariantCulture), agent);
                else if ((uri.Scheme == "http" || uri.Scheme == "https") && !string.IsNullOrWhiteSpace(agent))
                {
                    stream = await Innertube.PlaybackMediaStream.OpenAsync(uri, agent);
                    source = MediaSource.CreateFromStream(stream.AsRandomAccessStream(), "video/mp4");
                }
                else source = MediaSource.CreateFromUri(uri);
                if (_isDisposed || generation != _sourceGeneration) return false;
                SetSubtitleCues(null);
                _pendingAutoPlay = autoPlay;
                _assignedSourceGeneration = generation;
                assigned = await AssignSourceAsync(() => source, generation, null, stream);
                if (!assigned || _isDisposed || generation != _sourceGeneration) return false;
                ApplyDesiredRate();
                return true;
            }
            catch (Exception ex)
            {
                if (!_isDisposed && generation == _sourceGeneration)
                {
                    ShowLoading(false);
                    ShowError(Localization.GetString("PlaybackFailed"));
                }
                System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: SetSource error: " + ex.Message);
                return false;
            }
            finally
            {
                if (!assigned)
                {
                    if (source != null) source.Dispose();
                    if (stream != null) stream.Dispose();
                }
            }
        }

        // A short is a ~9:16 vertical video. On a phone the surface is portrait too, so filling it
        // edge to edge only crops a sliver. In Continuum / on desktop the surface is wide, and
        // UniformToFill would blow the video up and cut off most of it — so there, switch to
        // Uniform and let the black background show as pillarbox bars.
        private const double ShortAspect = 9.0 / 16.0;

        // How much of the frame may be cropped before we letterbox instead of filling. The Shorts
        // area is never exactly 9:16 — the tab bar takes ~52px off the bottom — so the test cannot
        // be "does the aspect match". It asks how much filling would actually cut off: a few
        // percent on a phone is invisible and is what the official app does, while a wide
        // Continuum/desktop window would lose most of the frame and gets pillarbox bars instead.
        private const double MaxCropFraction = 0.25;

        public static Stretch StretchForContainer(double width, double height)
        {
            if (width <= 0 || height <= 0)
            {
                return Stretch.UniformToFill;
            }

            var containerAspect = width / height;

            // Container is taller (relative) than the video: filling crops nothing horizontally.
            if (containerAspect <= ShortAspect)
            {
                return Stretch.UniformToFill;
            }

            // Fraction of the height lost when filling a wider-than-9:16 container.
            var cropped = 1.0 - (ShortAspect / containerAspect);
            return cropped > MaxCropFraction ? Stretch.Uniform : Stretch.UniformToFill;
        }

        private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateStretchForSize(e.NewSize.Width, e.NewSize.Height);
        }

        private void UpdateStretchForSize(double width, double height)
        {
            if (_isDisposed || _videoBrush == null) return;
            _videoBrush.Stretch = StretchForContainer(width, height) == Stretch.Uniform
                ? CompositionStretch.Uniform : CompositionStretch.UniformToFill;
        }

        // Not a MediaPlayerElement: it blocks the UI thread of a phone for up to half a second
        // whenever its player gets another video, which here is every swipe.
        private void ShowVideoSurface()
        {
            var compositor = ElementCompositionPreview.GetElementVisual(VideoHost).Compositor;
            _surface = _player.GetSurface(compositor);
            _videoBrush = compositor.CreateSurfaceBrush(_surface.CompositionSurface);
            _videoBrush.Stretch = CompositionStretch.UniformToFill;
            _videoVisual = compositor.CreateSpriteVisual();
            _videoVisual.Brush = _videoBrush;
            var size = compositor.CreateExpressionAnimation("host.Size");
            size.SetReferenceParameter("host", ElementCompositionPreview.GetElementVisual(VideoHost));
            _videoVisual.StartAnimation("Size", size);
            ElementCompositionPreview.SetElementChildVisual(VideoHost, _videoVisual);
        }

        private void ReleaseVideoSurface()
        {
            try { ElementCompositionPreview.SetElementChildVisual(VideoHost, null); } catch (Exception) { }
            var visual = _videoVisual;
            var brush = _videoBrush;
            var surface = _surface;
            _videoVisual = null;
            _videoBrush = null;
            _surface = null;
            try { if (visual != null) { visual.StopAnimation("Size"); visual.Brush = null; visual.Dispose(); } } catch (Exception) { }
            try { if (brush != null) brush.Dispose(); } catch (Exception) { }
            var ignored = WithPlayer(player => { if (surface != null) surface.Dispose(); });
        }

        // --- Playback speed -------------------------------------------------------------------

        private double _desiredRate = 1.0;
        public double PlaybackRate { get { return _desiredRate; } }

        public void SetPlaybackRate(double rate)
        {
            _desiredRate = rate;
            ApplyDesiredRate();
        }

        private void ApplyDesiredRate()
        {
            try
            {
                if (Math.Abs(_desiredRate - 1.0) > 0.001)
                {
                    var rate = _desiredRate;
                    var ignored = WithPlayer(player => player.PlaybackSession.PlaybackRate = rate);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: ApplyDesiredRate failed - " + ex.Message);
            }
        }

        // --- Subtitles ------------------------------------------------------------------------

        private readonly List<Subtitles.SubtitleCue> _subtitleCues = new List<Subtitles.SubtitleCue>();
        private DispatcherTimer _subtitleTimer;
        private string _shownCueText;
        private static readonly TimeSpan SubtitleLead = TimeSpan.FromMilliseconds(250);

        public void SetSubtitleCues(IEnumerable<Subtitles.SubtitleCue> cues)
        {
            _subtitleCues.Clear();
            _shownCueText = null;

            if (cues != null)
            {
                foreach (var cue in cues)
                {
                    if (cue != null && !string.IsNullOrEmpty(cue.Text))
                    {
                        _subtitleCues.Add(cue);
                    }
                }
            }

            if (SubtitleText != null) SubtitleText.Text = string.Empty;
            if (SubtitleOverlay != null) SubtitleOverlay.Visibility = Visibility.Collapsed;

            if (_subtitleCues.Count == 0)
            {
                if (_subtitleTimer != null) _subtitleTimer.Stop();
                return;
            }

            if (_subtitleTimer == null)
            {
                _subtitleTimer = new DispatcherTimer();
                _subtitleTimer.Interval = TimeSpan.FromMilliseconds(100);
                _subtitleTimer.Tick += SubtitleTimer_Tick;
            }
            _subtitleTimer.Start();
        }

        private void SubtitleTimer_Tick(object sender, object e)
        {
            try
            {
                if (SubtitleOverlay == null || SubtitleText == null)
                {
                    return;
                }

                var position = _player.PlaybackSession.Position + SubtitleLead;
                string text = null;
                foreach (var cue in _subtitleCues)
                {
                    if (cue.Start > position) break;
                    if (position < cue.End) { text = cue.Text; break; }
                }

                if (text == _shownCueText) return;
                _shownCueText = text;
                SubtitleText.Text = text ?? string.Empty;
                SubtitleOverlay.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: subtitle tick failed - " + ex.Message);
            }
        }

        public void Play()
        {
            if (_isDisposed)
            {
                return;
            }

            try
            {
                var ignored = WithPlayer(player => player.Play());
                _isPlaying = true;
                _progressTimer.Start();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: Play error: " + ex.Message);
            }
        }

        public void Pause()
        {
            if (_isDisposed)
            {
                return;
            }

            try
            {
                var ignored = WithPlayer(player => player.Pause());
                _isPlaying = false;
                _progressTimer.Stop();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: Pause error: " + ex.Message);
            }
        }

        public void TogglePlayPause()
        {
            if (_isPlaying)
            {
                Pause();
            }
            else
            {
                Play();
            }
        }

        public void Stop()
        {
            CancelPendingSourceSetup();
            if (_isDisposed)
            {
                return;
            }

            try
            {
                _pendingAutoPlay = false;
                _progressTimer.Stop();
                _isUserSeeking = false;
                _isPlaying = false;
                var ignored = AssignSourceAsync(() => null);
                ProgressSlider.Value = 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: Stop error: " + ex.Message);
            }
        }

        private async void Player_MediaOpened(Windows.Media.Playback.MediaPlayer sender, object args)
        {
            if (_isDisposed) return;
            try
            {
                var generation = _assignedSourceGeneration;
                var session = sender.PlaybackSession;
                var duration = session.NaturalDuration;
                if (session.NaturalVideoWidth > 0 && session.NaturalVideoHeight > 0)
                    sender.SetSurfaceSize(new Windows.Foundation.Size(session.NaturalVideoWidth, session.NaturalVideoHeight));
                await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (_isDisposed || generation != _sourceGeneration)
                    {
                        return;
                    }

                    ShowLoading(false);
                    _duration = duration;
                    UpdateProgressBounds();

                    if (_pendingAutoPlay)
                    {
                        _pendingAutoPlay = false;
                        Play();
                    }
                });
            }
            catch (Exception ex)
            {
                if (!_isDisposed) System.Diagnostics.Debug.WriteLine("[Shorts] Player_MediaOpened: " + ex.Message);
            }
        }

        private async void Player_MediaEnded(Windows.Media.Playback.MediaPlayer sender, object args)
        {
            if (_isDisposed) return;
            try
            {
                await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (_isDisposed)
                    {
                        return;
                    }

                    try
                    {
                        var ignored = WithPlayer(player =>
                        {
                            player.PlaybackSession.Position = TimeSpan.Zero;
                            player.Play();
                        });
                        _isPlaying = true;
                        _progressTimer.Start();
                    }
                    catch
                    {
                    }
                });
            }
            catch (Exception ex)
            {
                if (!_isDisposed) System.Diagnostics.Debug.WriteLine("[Shorts] Player_MediaEnded: " + ex.Message);
            }
        }

        private async void Player_MediaFailed(Windows.Media.Playback.MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            if (_isDisposed) return;
            try
            {
                var generation = _sourceGeneration;
                await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (_isDisposed || generation != _sourceGeneration || generation != _assignedSourceGeneration) return;
                    System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: MediaFailed: " + args.Error + " " + args.ErrorMessage);
                    var failure = new CustomVideoPlayer.CustomVideoPlayerMediaFailedEventArgs(args);
                    var handler = PlaybackFailed;
                    if (handler != null) handler(this, failure);
                    if (failure.Handled) return;
                    ShowLoading(false);
                    ShowError(Localization.GetString("UnablePlayShort"));
                    _isPlaying = false;
                    _progressTimer.Stop();
                    System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: MediaFailed: " + args.ErrorMessage);
                });
            }
            catch (Exception ex)
            {
                if (!_isDisposed) System.Diagnostics.Debug.WriteLine("[Shorts] Player_MediaFailed: " + ex.Message);
            }
        }

        private async void Player_CurrentStateChanged(Windows.Media.Playback.MediaPlayer sender, object args)
        {
            if (_isDisposed) return;
            try
            {
                var generation = _assignedSourceGeneration;
                var state = sender.CurrentState;
                await Dispatcher.RunAsync(CoreDispatcherPriority.Low, () =>
                {
                    if (_isDisposed || generation != _sourceGeneration)
                    {
                        return;
                    }

                    _state = state;
                    _isPlaying = state == MediaPlayerState.Playing;

                    // "Playing" is the first moment a frame is actually on screen — MediaOpened fires
                    // earlier, while the surface is still blank. Whoever is covering the player with a
                    // still image needs this exact moment to uncover it.
                    if (state == MediaPlayerState.Playing && !_reportedPlaybackStarted)
                    {
                        _reportedPlaybackStarted = true;
                        var handler = PlaybackStarted;
                        if (handler != null)
                        {
                            handler(this, EventArgs.Empty);
                        }
                    }

                    if (state == MediaPlayerState.Buffering || state == MediaPlayerState.Opening)
                    {
                        ShowLoading(true);
                    }
                    else if (state == MediaPlayerState.Playing || state == MediaPlayerState.Paused)
                    {
                        ShowLoading(false);
                    }

                    if (_isPlaying)
                    {
                        _progressTimer.Start();
                    }
                    else
                    {
                        _progressTimer.Stop();
                        UpdateProgress();
                    }
                });
            }
            catch (Exception ex)
            {
                if (!_isDisposed) System.Diagnostics.Debug.WriteLine("[Shorts] Player_CurrentStateChanged: " + ex.Message);
            }
        }

        private void ProgressTimer_Tick(object sender, object e)
        {
            UpdateProgress();
        }

        private void UpdateProgressBounds()
        {
            try
            {
                if (_duration.TotalMilliseconds > 0)
                {
                    ProgressSlider.Maximum = _duration.TotalSeconds;
                }
            }
            catch
            {
            }
        }

        private async void UpdateProgress()
        {
            var player = _player;
            if (_isDisposed || _isUserSeeking || _readingProgress) return;
            var generation = _sourceGeneration;
            _readingProgress = true;
            try
            {
                var position = TimeSpan.Zero;
                var duration = TimeSpan.Zero;
                await Task.Run(delegate
                {
                    position = player.PlaybackSession.Position;
                    duration = player.PlaybackSession.NaturalDuration;
                });
                // Another short may have taken the player, or the user the slider, in the meantime.
                if (_isDisposed || _isUserSeeking || generation != _sourceGeneration) return;
                _position = position;
                _duration = duration;
                UpdateProgressBounds();
                if (ProgressSlider.Maximum > 0)
                {
                    ProgressSlider.Value = Math.Max(0, Math.Min(position.TotalSeconds, ProgressSlider.Maximum));
                }
            }
            catch
            {
            }
            finally
            {
                _readingProgress = false;
            }
        }

        private void ProgressSlider_ValueChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            // Keep the same behavior as CustomVideoPlayer: while dragging we only update
            // the visual value. The real seek is applied when manipulation/pointer ends.
        }

        private void ProgressSlider_ManipulationStarted(object sender, ManipulationStartedRoutedEventArgs e)
        {
            if (_isDisposed)
            {
                return;
            }

            _isUserSeeking = true;
            _wasPlayingBeforeSeek = _isPlaying;
            _progressTimer.Stop();
        }

        private void ProgressSlider_ManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
        {
            try
            {
                SeekToSliderValue();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: manipulation seek error: " + ex.Message);
            }
            finally
            {
                _isUserSeeking = false;
                if (_wasPlayingBeforeSeek)
                {
                    Play();
                }
                else
                {
                    UpdateProgress();
                }
            }
        }

        private void ProgressSliderTrack_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (_isDisposed || ProgressSlider == null)
            {
                return;
            }

            try
            {
                UpdateProgressBounds();
                if (ProgressSlider.ActualWidth <= 0 || ProgressSlider.Maximum <= ProgressSlider.Minimum)
                {
                    return;
                }

                var point = e.GetPosition(ProgressSlider);
                var ratio = point.X / ProgressSlider.ActualWidth;
                if (ratio < 0)
                {
                    ratio = 0;
                }
                else if (ratio > 1)
                {
                    ratio = 1;
                }

                ProgressSlider.Value = ProgressSlider.Minimum + ((ProgressSlider.Maximum - ProgressSlider.Minimum) * ratio);
                SeekToSliderValue();
                e.Handled = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: track tap seek error: " + ex.Message);
            }
        }

        private void ProgressSlider_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (_isDisposed)
            {
                return;
            }

            try
            {
                _isUserSeeking = true;
                _wasPlayingBeforeSeek = _isPlaying;
                _progressTimer.Stop();

                var element = sender as UIElement;
                if (element != null)
                {
                    element.CapturePointer(e.Pointer);
                }

                SetSliderValueFromPointer(e);

                e.Handled = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: seek pointer pressed error: " + ex.Message);
            }
        }

        private void ProgressSlider_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_isUserSeeking || _isDisposed)
            {
                return;
            }

            try
            {
                SetSliderValueFromPointer(e);
                e.Handled = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: seek pointer moved error: " + ex.Message);
            }
        }

        private void ProgressSlider_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            FinishSliderSeek(sender as UIElement, e);
        }

        private void ProgressSlider_PointerCanceled(object sender, PointerRoutedEventArgs e)
        {
            FinishSliderSeek(sender as UIElement, e);
        }

        private void ProgressSlider_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
        {
            FinishSliderSeek(sender as UIElement, e);
        }

        private void SetSliderValueFromPointer(PointerRoutedEventArgs e)
        {
            if (ProgressSlider == null)
            {
                return;
            }

            UpdateProgressBounds();

            var width = ProgressSlider.ActualWidth;
            if (width <= 0 || ProgressSlider.Maximum <= ProgressSlider.Minimum)
            {
                return;
            }

            var point = e.GetCurrentPoint(ProgressSlider).Position;
            var ratio = point.X / width;
            if (ratio < 0)
            {
                ratio = 0;
            }
            else if (ratio > 1)
            {
                ratio = 1;
            }

            ProgressSlider.Value = ProgressSlider.Minimum + ((ProgressSlider.Maximum - ProgressSlider.Minimum) * ratio);
        }

        private void FinishSliderSeek(UIElement element, PointerRoutedEventArgs e)
        {
            if (!_isUserSeeking)
            {
                return;
            }

            try
            {
                if (e != null)
                {
                    SetSliderValueFromPointer(e);
                }

                SeekToSliderValue();

                if (element != null && e != null)
                {
                    element.ReleasePointerCapture(e.Pointer);
                }

                e.Handled = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("CustomShortsPlayer: finish seek error: " + ex.Message);
            }
            finally
            {
                _isUserSeeking = false;
                if (_wasPlayingBeforeSeek)
                {
                    Play();
                }
                else
                {
                    UpdateProgress();
                }
            }
        }

        public TimeSpan Position { get { return _position; } }

        public void Seek(TimeSpan position)
        {
            if (_isDisposed) return;
            if (_duration > TimeSpan.Zero && position > _duration) position = _duration;
            _position = position;
            var ignored = WithPlayer(player => player.PlaybackSession.Position = position);
            ProgressSlider.Value = position.TotalSeconds;
        }

        private void SeekToSliderValue()
        {
            UpdateProgressBounds();
            Seek(TimeSpan.FromSeconds(Math.Max(ProgressSlider.Minimum, Math.Min(ProgressSlider.Value, ProgressSlider.Maximum))));
        }

        private void ShowLoading(bool show)
        {
            LoadingRing.IsActive = show;
            LoadingRing.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowError(string message)
        {
            ErrorMessageText.Text = message;
            ErrorMessageText.Visibility = Visibility.Visible;
        }

        private void CustomShortsPlayer_Unloaded(object sender, RoutedEventArgs e)
        {
            DisposePlayer();
        }

        public void DisposePlayer()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            CancelPendingSourceSetup();
            _isUserSeeking = false;
            _progressTimer.Stop();
            _progressTimer.Tick -= ProgressTimer_Tick;
            SetSubtitleCues(null);
            if (_subtitleTimer != null)
            {
                _subtitleTimer.Tick -= SubtitleTimer_Tick;
                _subtitleTimer = null;
            }
            DiscardPrepared();

            _player.MediaOpened -= Player_MediaOpened;
            _player.MediaEnded -= Player_MediaEnded;
            _player.MediaFailed -= Player_MediaFailed;
            _player.CurrentStateChanged -= Player_CurrentStateChanged;
            var ignored = AssignSourceAsync(() => null);
            ReleaseVideoSurface();
            var dispose = WithPlayer(player =>
            {
                try { player.Dispose(); }
                finally
                {
                    DashDemuxer.Discard(_activeDemuxedSource);
                    _activeDemuxedSource = null;
                    if (_activeStream != null) { _activeStream.Dispose(); _activeStream = null; }
                    _hasSource = false;
                }
            });
            PlaybackStarted = null;
            PlaybackFailed = null;
        }
    }
}
