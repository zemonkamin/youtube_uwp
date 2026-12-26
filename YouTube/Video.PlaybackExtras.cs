using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace YouTube
{
    // One chapter or one transcript line.
    public sealed class TimedLine : INotifyPropertyChanged
    {
        private static readonly Brush CurrentBrush = new SolidColorBrush(Color.FromArgb(56, 128, 128, 128));
        private bool _isCurrent;

        public event PropertyChangedEventHandler PropertyChanged;

        public TimeSpan Start { get; set; }
        public string Text { get; set; }
        public string TimeText { get; set; }
        public ImageSource Picture { get; set; }

        public Visibility PictureVisibility
        {
            get { return Picture == null ? Visibility.Collapsed : Visibility.Visible; }
        }

        public Brush RowBackground
        {
            get { return _isCurrent ? CurrentBrush : null; }
        }

        internal void SetCurrent(bool value)
        {
            if (_isCurrent == value) return;
            _isCurrent = value;
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs("RowBackground"));
        }
    }

    // Stable volume, sleep timer, chapters, transcript, caption style.
    public sealed partial class Video
    {
        private const string StableVolumeSettingKey = "StableVolumeEnabled";
        private static readonly int[] SleepTimerMinutes = { 10, 15, 20, 30, 45, 60 };

        private VideoExtras _videoExtras;
        private bool _stableVolumeAvailable;
        private double _currentLoudnessDb;

        // --- Loading --------------------------------------------------------------------------

        private void ResetVideoExtras()
        {
            _videoExtras = null;
            UpdateDescriptionExtraButtons();
            if (CustomVideoPlayer != null) CustomVideoPlayer.SetVideoExtras(null);
        }

        private async void LoadVideoExtras(string videoId)
        {
            if (string.IsNullOrWhiteSpace(videoId) || _offlineMode) return;

            try
            {
                var extras = await Task.Run(() => Config.GetVideoExtrasAsync(videoId));
                if (CustomVideoPlayer == null || CustomVideoPlayer.IsLivePlayback
                    || !string.Equals(currentVideoId, videoId, StringComparison.Ordinal)) return;
                _videoExtras = extras;
                CustomVideoPlayer.SetVideoExtras(extras);
                if (extras.Chapters.Count > 1)
                {
                    // YouTube's list also covers videos whose description has no time codes.
                    _descriptionChapterMarkers.Clear();
                    foreach (var chapter in extras.Chapters)
                        _descriptionChapterMarkers.Add(new CustomVideoPlayer.VideoChapterMarker
                        {
                            Position = chapter.Start,
                            Title = chapter.Title
                        });
                    CustomVideoPlayer.SetChapters(_descriptionChapterMarkers);
                }
                UpdateDescriptionExtraButtons();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Video] Extras failed: " + ex.Message);
            }
        }

        private void AttachPlayerExtras()
        {
            AttachPlayerButtons();
            CustomVideoPlayer.PlayerLinkRequested += CustomVideoPlayer_PlayerLinkRequested;
            CustomVideoPlayer.ChaptersRequested += CustomVideoPlayer_ChaptersRequested;
            CustomVideoPlayer.SleepPaused += CustomVideoPlayer_SleepPaused;
            CustomVideoPlayer.SleepResumed += CustomVideoPlayer_SleepResumed;
            LoungeSession.StateChanged += LoungeSession_StateChanged;
            UpdateCastState();
        }

        private void DetachPlayerExtras()
        {
            DetachPlayerButtons();
            CustomVideoPlayer.PlayerLinkRequested -= CustomVideoPlayer_PlayerLinkRequested;
            CustomVideoPlayer.ChaptersRequested -= CustomVideoPlayer_ChaptersRequested;
            CustomVideoPlayer.SleepPaused -= CustomVideoPlayer_SleepPaused;
            CustomVideoPlayer.SleepResumed -= CustomVideoPlayer_SleepResumed;
            LoungeSession.StateChanged -= LoungeSession_StateChanged;
        }

        private async void CustomVideoPlayer_PlayerLinkRequested(object sender, PlayerLink link)
        {
            if (link == null) return;
            if (!string.IsNullOrEmpty(link.Url))
            {
                Uri uri;
                if (Uri.TryCreate(link.Url, UriKind.Absolute, out uri)
                    && (uri.Scheme == "https" || uri.Scheme == "http"))
                {
                    if (CustomVideoPlayer.IsPlaying) CustomVideoPlayer.Pause();
                    await Launcher.LaunchUriAsync(uri);
                }
                return;
            }
            if (!string.IsNullOrEmpty(link.ChannelId)) Frame.Navigate(typeof(Channel), link.ChannelId);
            else if (!string.IsNullOrEmpty(link.VideoId))
                await SwitchToVideoAsync(link.VideoId, link.PlaylistId, null);
            else if (!string.IsNullOrEmpty(link.PlaylistId)) Frame.Navigate(typeof(Playlist), link.PlaylistId);
        }

        private void CustomVideoPlayer_SleepPaused(object sender, EventArgs e)
        {
            // Otherwise the paused video would keep the screen on all night.
            ReleaseDisplayRequest();
        }

        private void CustomVideoPlayer_SleepResumed(object sender, EventArgs e)
        {
            ActivateDisplayRequest();
        }

        // --- Rows of the sheet -----------------------------------------------------------------

        private Button MakeSettingsRow(string glyph, string title, string value, bool opensPage, Action onClick)
        {
            var primary = App.GetThemeBrush("AppPrimaryTextBrush") ?? new SolidColorBrush(Colors.White);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (!string.IsNullOrEmpty(glyph))
                grid.Children.Add(new FontIcon
                {
                    Glyph = glyph,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 20,
                    Width = 24,
                    Height = 24,
                    Margin = new Thickness(0, 0, 16, 0),
                    Foreground = primary
                });

            var label = new TextBlock
            {
                Text = title,
                FontSize = 16,
                Foreground = primary,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);

            var valueText = new TextBlock
            {
                Text = value ?? string.Empty,
                FontSize = 14,
                Margin = new Thickness(8, 0, 0, 0),
                MaxWidth = 150,
                Foreground = App.GetThemeBrush("AppSecondaryTextBrush") ?? primary,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(valueText, 2);
            grid.Children.Add(valueText);

            if (opensPage)
            {
                var arrow = new Image { Width = 16, Height = 16, Margin = new Thickness(14, 0, 0, 0), Opacity = 0.6 };
                App.SetThemeImageSource(arrow, "Assets/player/skip.png");
                Grid.SetColumn(arrow, 3);
                grid.Children.Add(arrow);
            }

            var button = new Button
            {
                Background = new SolidColorBrush(Colors.Transparent),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(0, 4, 0, 4),
                MinHeight = 44,
                Margin = new Thickness(0, 0, 0, 4),
                Content = grid
            };
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(button, title);
            button.Click += (s, e) => onClick();
            return button;
        }

        // --- The shared second page -----------------------------------------------------------

        // Shows the second page with a title; callers then fill ExtraOptionsPanel or the list.
        private void OpenExtraPage(string title)
        {
            KeepFocusInSheet();
            ExtraTitleText.Text = title;
            ExtraOptionsPanel.Children.Clear();
            ExtraOptionsScroll.Visibility = Visibility.Visible;
            ExtraSettingsPanel.Visibility = Visibility.Visible;
        }

        // The tapped row is about to be removed. Its focus would land on the search box, which
        // opens the keyboard on a phone.
        private void KeepFocusInSheet()
        {
            SettingsBottomSheetPanel.IsTabStop = true;
            SettingsBottomSheetPanel.Focus(FocusState.Programmatic);
        }

        private void CloseSettingsSheet()
        {
            AnimateSettingsBottomSheet(false);
            if (OverlayGrid != null) OverlayGrid.Visibility = Visibility.Collapsed;
        }

        // Opens the sheet directly on a page, for the player's chapter name and the description.
        private void OpenSettingsSheetAt(Action showPage)
        {
            ShowSettingsBottomSheet();
            showPage();
        }

        // --- Stable volume --------------------------------------------------------------------

        // On by default, like the official app.
        private static bool IsStableVolumeEnabled()
        {
            object value;
            return !ApplicationData.Current.LocalSettings.Values.TryGetValue(StableVolumeSettingKey, out value)
                || !(value is bool) || (bool)value;
        }

        // YouTube offers some videos a second audio track with the loud and quiet parts evened
        // out. Use it when asked for, and never by accident otherwise.
        private static List<PlayerFormatModel> FilterStableVolume(List<PlayerFormatModel> pool)
        {
            var wanted = IsStableVolumeEnabled();
            var matching = pool.FindAll(f => f.IsStableVolume == wanted);
            return matching.Count > 0 ? matching : pool;
        }

        private void ApplyStableVolume(PlayerFormatModel audio)
        {
            _stableVolumeAvailable = false;
            _currentLoudnessDb = audio == null ? 0 : audio.LoudnessDb;
            foreach (var format in availableFormats)
            {
                _stableVolumeAvailable |= format.IsStableVolume;
                if (audio == null && format.HasAudio && !format.IsStableVolume && format.LoudnessDb != 0)
                    _currentLoudnessDb = format.LoudnessDb;
            }
            UpdateOutputGain();
        }

        private void UpdateOutputGain()
        {
            if (CustomVideoPlayer == null) return;
            CustomVideoPlayer.SetOutputGain(IsStableVolumeEnabled() && _currentLoudnessDb > 0
                ? Math.Pow(10, -_currentLoudnessDb / 20.0) : 1.0);
        }

        private async void ToggleStableVolume()
        {
            ApplicationData.Current.LocalSettings.Values[StableVolumeSettingKey] = !IsStableVolumeEnabled();
            UpdateOutputGain();
            // Only a video with both tracks has to be opened again.
            if (!_stableVolumeAvailable) return;
            var quality = GetEffectiveVideoQualityTag();
            await ChangeQualityAsync(string.IsNullOrWhiteSpace(quality) ? "Auto" : quality + "p");
        }

        // --- Repeat and sleep timer -----------------------------------------------------------

        private static string GetSleepTimerText()
        {
            if (SleepTimer.StopsAtEndOfVideo) return Localization.GetString("SleepTimerEndOfVideo");
            if (SleepTimer.Minutes <= 0) return Localization.GetString("Off");
            var left = Math.Max(1, (int)Math.Ceiling((SleepTimer.DueTime - DateTimeOffset.UtcNow).TotalMinutes));
            return GetMinutesText(left);
        }

        // --- Chapters and transcript ----------------------------------------------------------

        private bool HasChapterList()
        {
            return _descriptionChapterMarkers.Count > 1;
        }

        private void CustomVideoPlayer_ChaptersRequested(object sender, EventArgs e)
        {
            if (HasChapterList()) OpenInVideoSheet(false);
        }

        private ImageSource GetChapterPicture(TimeSpan start)
        {
            if (_videoExtras == null) return null;
            foreach (var chapter in _videoExtras.Chapters)
            {
                Uri uri;
                if (chapter.Start == start && Uri.TryCreate(chapter.ThumbnailUrl, UriKind.Absolute, out uri))
                {
                    var picture = new BitmapImage { DecodePixelWidth = 320 };
                    picture.ImageFailed += (s, e) => System.Diagnostics.Debug.WriteLine("[Extras] Picture failed: " + e.ErrorMessage);
                    picture.UriSource = uri;
                    return picture;
                }
            }
            return null;
        }

        // The app's language, then captions written by a person, then whatever exists.
        private Subtitles.SubtitleTrack PickTranscriptTrack()
        {
            Subtitles.SubtitleTrack best = null;
            var bestScore = -1;
            var language = (Config.Hl ?? string.Empty).Split('-')[0];
            foreach (var track in _subtitleTracks.Tracks)
            {
                var score = (track.IsAutoGenerated ? 0 : 1)
                    + ((track.LanguageCode ?? string.Empty).Split('-')[0] == language ? 2 : 0);
                if (score <= bestScore) continue;
                best = track;
                bestScore = score;
            }
            return best;
        }

        private TextBlock MakeNote(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
                Foreground = App.GetThemeBrush("AppSecondaryTextBrush")
            };
        }

        private static string FormatClock(TimeSpan time)
        {
            return time.TotalHours >= 1
                ? ((int)time.TotalHours).ToString(CultureInfo.InvariantCulture) + time.ToString(@"\:mm\:ss")
                : time.ToString(@"m\:ss");
        }

        // --- Caption style --------------------------------------------------------------------

        private void ShowSubtitleStyle()
        {
            OpenExtraPage(Localization.GetString("SubtitleStyle"));
            AddStyleRow("SubtitleStyleSize", SubtitleStyle.SizeKey, MakePercentChoices(SubtitleStyle.Sizes));
            AddStyleRow("SubtitleStyleFont", SubtitleStyle.FontKey, SubtitleStyle.Fonts);
            AddStyleRow("SubtitleStyleColor", SubtitleStyle.ColorKey, SubtitleStyle.ColorChoices);
            AddStyleRow("SubtitleStyleBackColor", SubtitleStyle.BackColorKey, SubtitleStyle.ColorChoices);
            AddStyleRow("SubtitleStyleBackOpacity", SubtitleStyle.BackOpacityKey,
                MakePercentChoices(SubtitleStyle.Opacities));
            ExtraOptionsPanel.Children.Add(MakeSettingsRow(null, Localization.GetString("SubtitleStyleReset"),
                string.Empty, false, () =>
                {
                    SubtitleStyle.Reset();
                    CustomVideoPlayer.RefreshSubtitleStyle();
                    ShowSubtitleStyle();
                }));
            UpdateSettingsBottomSheetHeight();
        }

        private static SubtitleStyle.Choice[] MakePercentChoices(string[] values)
        {
            var choices = new SubtitleStyle.Choice[values.Length];
            for (var i = 0; i < values.Length; i++) choices[i] = new SubtitleStyle.Choice { Value = values[i] };
            return choices;
        }

        private static string GetChoiceTitle(SubtitleStyle.Choice choice)
        {
            return choice.TitleKey == null ? choice.Value + "%" : Localization.GetString(choice.TitleKey);
        }

        private void AddStyleRow(string titleKey, string settingKey, SubtitleStyle.Choice[] choices)
        {
            var current = SubtitleStyle.Get(settingKey);
            var selected = string.Empty;
            foreach (var choice in choices)
                if (choice.Value == current) selected = GetChoiceTitle(choice);
            ExtraOptionsPanel.Children.Add(MakeSettingsRow(null, Localization.GetString(titleKey), selected, true, () =>
            {
                OpenExtraPage(Localization.GetString(titleKey));
                foreach (var choice in choices)
                {
                    var value = choice.Value;
                    ExtraOptionsPanel.Children.Add(MakeCheckableOptionButton(GetChoiceTitle(choice),
                        value == current, () =>
                        {
                            SubtitleStyle.Set(settingKey, value);
                            CustomVideoPlayer.RefreshSubtitleStyle();
                            ShowSubtitleStyle();
                        }));
                }
                UpdateSettingsBottomSheetHeight();
            }));
        }
    }
}
