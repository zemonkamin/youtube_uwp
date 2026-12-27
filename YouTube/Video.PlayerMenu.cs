using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    // The gear's menu with its sub menus, what the player's buttons do and what plays next.
    public sealed partial class Video
    {
        private enum QualityChoice { None, Highest, Saver }

        private const int SaverHeight = 360;
        private static readonly double[] SpeedChips = { 1.0, 1.25, 1.5, 2.0 };
        private const double SlowestSpeed = 0.25;
        private const double FastestSpeed = 2.0;
        private const double SpeedStep = 0.05;
        private const string LockIcon = "Lock";

        private QualityChoice _qualityChoice;
        private readonly List<KeyValuePair<string, string>> _watchedBefore = new List<KeyValuePair<string, string>>();
        private bool _goingBack;

        private static string Text(string key) { return Localization.GetString(key); }

        // ---- The menu

        private async void ShowPlayerMenu()
        {
            if (!_offlineMode && _availableAudioTracks == null) await EnsureAudioTracksLoadedAsync();
            var sheet = new ActionSheet();
            if (!_offlineMode)
                sheet.Add("Assets/player/quality.png", Text("Quality"), ShowQualityMenu, GetQualityValue());
            sheet.Add("Assets/player/speed.png", Text("PlaybackSpeed"), ShowSpeedMenu,
                currentSpeed.ToString("0.##", CultureInfo.CurrentCulture) + "x");
            if (!_offlineMode && _subtitleTracks != null && _subtitleTracks.HasAny)
                sheet.Add(CustomVideoPlayer.CaptionsOffPath, Text("Subtitles"), ShowCaptionsMenu,
                    _activeSubtitleTrack == null ? Text("Off") : _activeSubtitleTrack.DisplayName);
            if (!_offlineMode && _availableAudioTracks != null && _availableAudioTracks.Count > 1)
            {
                var track = GetCurrentAudioTrackInfo();
                sheet.Add("Assets/audio_track.png", Text("AudioTrack"), ShowAudioMenu,
                    track == null ? string.Empty : GetAudioTrackName(track));
            }
            sheet.Add(LockIcon, Text("LockScreenTitle"), CustomVideoPlayer.LockScreen);
            sheet.Add("Assets/player/settings.png", Text("MoreOptions"), ShowMoreMenu, string.Empty, true);
            sheet.Show();
        }

        private string GetQualityValue()
        {
            var effective = GetEffectiveVideoQualityTag();
            if (!string.IsNullOrWhiteSpace(effective)) return effective + "p";
            return _readyHeight > 0 ? Localization.Format("QualityAutoFormat", _readyHeight + "p") : Text("Auto");
        }

        private string GetQualityTitle()
        {
            return Text("CurrentQuality") + (_readyHeight > 0 ? "  \u2022  " + _readyHeight + "p" : string.Empty);
        }

        private void ShowQualityMenu()
        {
            var isAuto = string.IsNullOrWhiteSpace(GetEffectiveVideoQualityTag());
            new ActionSheet().AddTitle(GetQualityTitle())
                .AddOption(Text("QualityAutomatic"), Text("QualityAutomaticInfo"), isAuto,
                    () => ChooseQuality(QualityChoice.None, 0))
                .AddOption(Text("QualityHighest"), Text("QualityHighestInfo"), !isAuto && _qualityChoice == QualityChoice.Highest,
                    () => ChooseQuality(QualityChoice.Highest, int.MaxValue))
                .AddOption(Text("QualitySaver"), Text("QualitySaverInfo"), !isAuto && _qualityChoice == QualityChoice.Saver,
                    () => ChooseQuality(QualityChoice.Saver, SaverHeight))
                .AddOption(Text("QualityAdvanced"), Text("QualityAdvancedInfo"), !isAuto && _qualityChoice == QualityChoice.None,
                    ShowAdvancedQualityMenu)
                .AddSeparator().AddNote(Text("QualityNote")).Show();
        }

        // The tallest picture up to the limit; zero means automatic.
        private async void ChooseQuality(QualityChoice choice, int limit)
        {
            _qualityChoice = choice;
            if (limit == 0)
            {
                ChangeQuality("Auto");
                return;
            }
            var heights = await GetAvailableQualityTagsAsync(currentVideoId);
            if (heights.Count == 0) return;
            var best = heights.LastOrDefault(h => ParseInt(h) <= limit) ?? heights[0];
            ChangeQuality(best + "p");
        }

        private async void ShowAdvancedQualityMenu()
        {
            var sheet = new ActionSheet().AddTitle(GetQualityTitle());
            var ring = new AndroidLoadingRing
            {
                Width = 28,
                Height = 28,
                IsActive = true,
                Margin = new Thickness(0, 16, 0, 24),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            sheet.AddContent(ring);
            sheet.Show();
            var heights = await GetAvailableQualityTagsAsync(currentVideoId);
            ring.IsActive = false;
            sheet.RemoveContent(ring);
            var effective = GetEffectiveVideoQualityTag();
            for (var i = heights.Count - 1; i >= 0; i--)
            {
                var height = heights[i];
                sheet.AddOption(height + "p", null, height == effective, () =>
                {
                    _qualityChoice = QualityChoice.None;
                    ChangeQuality(height + "p");
                });
            }
            sheet.AddSeparator().AddNote(Text("QualityNote"));
        }

        // ---- Speed

        private void ShowSpeedMenu()
        {
            var value = new TextBlock
            {
                FontSize = 16,
                FontFamily = AppFonts.Medium,
                Margin = new Thickness(0, 12, 0, 8),
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
            };
            var slider = new Slider
            {
                Minimum = SlowestSpeed,
                Maximum = FastestSpeed,
                StepFrequency = SpeedStep,
                SmallChange = SpeedStep,
                Value = currentSpeed,
                IsThumbToolTipEnabled = false,
                Margin = new Thickness(12, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
            };
            Action show = () => value.Text = slider.Value.ToString("0.00", CultureInfo.CurrentCulture) + "x";
            show();
            slider.ValueChanged += (s, e) => show();

            // The new speed is applied once the finger rests: above 1x the video has to be opened again.
            var settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            settle.Tick += (s, e) =>
            {
                settle.Stop();
                var speed = Math.Round(slider.Value, 2);
                if (Math.Abs(speed - currentSpeed) > 0.001) ChangeSpeed(speed);
            };
            slider.ValueChanged += (s, e) => { settle.Stop(); settle.Start(); };

            var line = new Grid { Margin = new Thickness(12, 0, 12, 12) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var slower = CreateSheetPill("Remove", true);
            slower.Click += (s, e) => slider.Value -= SpeedStep;
            var faster = CreateSheetPill("Add", true);
            faster.Click += (s, e) => slider.Value += SpeedStep;
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(faster, 2);
            line.Children.Add(slower);
            line.Children.Add(slider);
            line.Children.Add(faster);

            var chips = new Grid { Margin = new Thickness(8, 8, 8, 4) };
            for (var i = 0; i < SpeedChips.Length; i++)
            {
                var speed = SpeedChips[i];
                chips.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var chip = CreateSheetPill(speed.ToString(speed == 1.25 ? "0.00" : "0.0", CultureInfo.CurrentCulture), false);
                chip.Click += (s, e) => slider.Value = speed;
                var column = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
                column.Children.Add(chip);
                if (speed == 1.0)
                    column.Children.Add(new TextBlock
                    {
                        Text = Text("SpeedNormal"),
                        FontSize = 10,
                        Margin = new Thickness(0, 6, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
                    });
                Grid.SetColumn(column, i);
                chips.Children.Add(column);
            }
            new ActionSheet().AddContent(value).AddContent(line).AddContent(chips).Show();
        }

        private static Button CreateSheetPill(string text, bool isIcon)
        {
            var box = new Border
            {
                Height = isIcon ? 36 : 32,
                CornerRadius = new CornerRadius(isIcon ? 18 : 16),
                Background = App.GetThemeBrush("AppInputBrush"),
                Child = isIcon ? (UIElement)new YouTubeIcon
                {
                    Glyph = text,
                    FontSize = 18,
                    Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
                } : new TextBlock
                {
                    Text = text,
                    FontSize = 12,
                    FontFamily = AppFonts.Medium,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
                }
            };
            if (isIcon) box.Width = 36;
            return new Button
            {
                Content = box,
                Margin = new Thickness(0),
                Style = (Style)Application.Current.Resources["CardButtonStyle"],
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
        }

        // ---- Captions and audio

        private void ShowCaptionsMenu()
        {
            var tracks = _subtitleTracks;
            var active = _activeSubtitleTrack;
            var translated = active != null && !string.IsNullOrEmpty(active.TranslationLanguageCode);
            var sheet = new ActionSheet().AddTitle(Text("Subtitles")).AddSeparator()
                .AddOption(Text("CaptionsTurnOff"), null, active == null, () => CustomVideoPlayer.SelectSubtitleTrack(null));
            foreach (var track in tracks.Tracks)
            {
                var chosen = track;
                sheet.AddOption(chosen.DisplayName, null,
                    active != null && !translated && active.BaseUrl == chosen.BaseUrl,
                    () => CustomVideoPlayer.SelectSubtitleTrack(chosen));
            }
            if (tracks.CanTranslate)
                sheet.AddOption(Text("CaptionsTranslate"), translated ? active.DisplayName : null, translated,
                    ShowCaptionTranslations);
            sheet.AddSeparator().AddOption(Text("SubtitleStyle"), null, false, () => OpenSettingsSheetAt(ShowSubtitleStyle));
            if (active != null)
                sheet.AddOption(Text("CaptionsSync"), CustomVideoPlayer.SubtitleOffsetDisplayText, false, ShowCaptionsSync);
            sheet.Show();
        }

        private void ShowCaptionTranslations()
        {
            var source = _subtitleTracks.TranslationSource;
            var active = _activeSubtitleTrack;
            var sheet = new ActionSheet().AddTitle(Text("CaptionsTranslate")).AddSeparator();
            foreach (var language in _subtitleTracks.TranslationLanguages)
            {
                var target = language;
                sheet.AddOption(target.Name, null, active != null && active.TranslationLanguageCode == target.LanguageCode,
                    () => CustomVideoPlayer.SelectSubtitleTrack(CustomVideoPlayer.MakeTranslatedTrack(source, target)));
            }
            sheet.Show();
        }

        private void ShowCaptionsSync()
        {
            var value = new TextBlock
            {
                Text = CustomVideoPlayer.SubtitleOffsetDisplayText,
                FontSize = 16,
                FontFamily = AppFonts.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush")
            };
            var line = new Grid { Margin = new Thickness(16, 8, 16, 16) };
            for (var i = 0; i < 3; i++)
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            var later = CreateSheetPill("Remove", true);
            later.Click += (s, e) => { CustomVideoPlayer.AdjustSubtitleOffset(-250); value.Text = CustomVideoPlayer.SubtitleOffsetDisplayText; };
            var earlier = CreateSheetPill("Add", true);
            earlier.Click += (s, e) => { CustomVideoPlayer.AdjustSubtitleOffset(250); value.Text = CustomVideoPlayer.SubtitleOffsetDisplayText; };
            Grid.SetColumn(value, 1);
            Grid.SetColumn(earlier, 2);
            line.Children.Add(later);
            line.Children.Add(value);
            line.Children.Add(earlier);
            new ActionSheet().AddTitle(Text("CaptionsSync")).AddContent(line)
                .AddOption(Text("SubtitleReset"), null, false, () => CustomVideoPlayer.SetSubtitleOffset(0)).Show();
        }

        private static string GetAudioTrackName(Config.AudioTrackInfo track)
        {
            return string.IsNullOrWhiteSpace(track.Name) ? track.Id : track.Name;
        }

        private void ShowAudioMenu()
        {
            var current = GetCurrentAudioTrackInfo();
            var sheet = new ActionSheet().AddTitle(Text("AudioTrack")).AddSeparator();
            foreach (var track in _availableAudioTracks)
            {
                var chosen = track;
                sheet.AddOption(GetAudioTrackName(chosen), null, current != null && current.Id == chosen.Id,
                    () => ApplyAudioTrack(chosen.Id));
            }
            sheet.Show();
        }

        // ---- "Mais"

        private void ShowMoreMenu()
        {
            var sheet = new ActionSheet();
            if (!IsLivePage)
                sheet.AddToggle("Repeat", Text("RepeatMode"), CustomVideoPlayer.IsRepeating,
                    on => CustomVideoPlayer.IsRepeating = on);
            sheet.AddToggle("Ambient", Text("VideoAmbientEffect"), VideoAmbientEffectController.IsEnabled(),
                VideoAmbientEffectController.SetEnabled);
            if (!IsLivePage && !_offlineMode)
                sheet.AddToggle("Volume", Text("StableVolume"), IsStableVolumeEnabled(), on => ToggleStableVolume());
            sheet.Add("Assets/theme.png", Text("SleepTimer"), ShowSleepTimerMenu, GetSleepTimerText());
            sheet.Show();
        }

        private void ShowSleepTimerMenu()
        {
            var sheet = new ActionSheet();
            AddSleepOption(sheet, Text("Off"), null, !SleepTimer.IsActive, SleepTimer.Cancel);
            foreach (var minutes in SleepTimerMinutes)
            {
                var value = minutes;
                AddSleepOption(sheet, GetMinutesText(value), null, SleepTimer.Minutes == value, () => SleepTimer.Start(value));
            }
            if (!IsLivePage)
            {
                var left = CustomVideoPlayer.ParsedDuration - CustomVideoPlayer.CurrentPlaybackPosition;
                AddSleepOption(sheet, Text("SleepTimerEndOfVideo"),
                    left > TimeSpan.Zero ? Math.Ceiling(left.TotalMinutes).ToString("0") + " min" : null,
                    SleepTimer.StopsAtEndOfVideo, SleepTimer.StartAtEndOfVideo);
            }
            sheet.Show();
        }

        private static string GetMinutesText(int minutes)
        {
            return minutes == 60 ? Text("SleepTimerHour") : Localization.Format("SleepTimerMinutes", minutes);
        }

        private void AddSleepOption(ActionSheet sheet, string title, string detail, bool isCurrent, Action apply)
        {
            sheet.AddOption(title, detail, isCurrent, () =>
            {
                apply();
                SleepTimer.Attach(CustomVideoPlayer);
                if (SleepTimer.IsActive)
                    CustomVideoPlayer.ShowPlayerMessage(Text("SleepTimer") + ": " + GetSleepTimerText(), 3);
            });
        }

        // ---- Buttons of the player

        private void AttachPlayerButtons()
        {
            CustomVideoPlayer.CastRequested += Player_CastRequested;
            CustomVideoPlayer.QuickActionRequested += Player_QuickActionRequested;
        }

        private void DetachPlayerButtons()
        {
            CustomVideoPlayer.CastRequested -= Player_CastRequested;
            CustomVideoPlayer.QuickActionRequested -= Player_QuickActionRequested;
        }

        private void Player_CastRequested(object sender, EventArgs e) { OpenSettingsSheetAt(ShowCastPanel); }

        private void Player_QuickActionRequested(object sender, string action)
        {
            switch (action)
            {
                case "like": LikeButton_Click(LikeButton, null); break;
                case "dislike": DislikeButton_Click(DislikeButton, null); break;
                case "save": CardMenu.ShowPlaylists(currentVideoId); break;
                case "share": CardMenu.Share(currentVideoId, VideoTitleText.Text, false); break;
                case "more": ShowPlayerMenu(); break;
                case "comments":
                    if (CustomVideoPlayer.IsFullscreen) CustomVideoPlayer.ToggleFullscreen();
                    ShowCommentsBottomSheet();
                    break;
            }
        }

        // ---- What plays next: the queue made by the menus, then the playlist, then the first related video.

        private RelatedVideoCardItem GetNextRelatedVideo()
        {
            if (_pageRelatedVideos == null || _offlineMode) return null;
            return _pageRelatedVideos.FirstOrDefault(v => v != null && !string.IsNullOrWhiteSpace(v.video_id)
                && string.IsNullOrWhiteSpace(v.playlist_id) && v.video_id != currentVideoId
                && _watchedBefore.All(w => w.Key != v.video_id))
                ?? _pageRelatedVideos.FirstOrDefault(v => v != null && !string.IsNullOrWhiteSpace(v.video_id)
                    && v.video_id != currentVideoId);
        }

        private bool HasNextInPlaylist
        {
            get
            {
                var index = string.IsNullOrWhiteSpace(currentPlaylistId) ? -1 : GetCurrentPlaylistIndex();
                return index >= 0 && index + 1 < _playlistQueue.Count;
            }
        }

        private bool HasPreviousInPlaylist
        {
            get { return !string.IsNullOrWhiteSpace(currentPlaylistId) && GetCurrentPlaylistIndex() > 0; }
        }

        private async Task PlayNextAsync(bool asked, string reason)
        {
            if (_offlineMode) return;
            CustomVideoPlayer.HideUpNext();
            var queued = PlayQueue.TakeNext(currentVideoId);
            if (queued != null)
            {
                await SwitchToVideoAsync(queued, null, null);
                return;
            }
            if (HasNextInPlaylist)
            {
                await SwitchPlaylistRelativeAsync(1, reason);
                return;
            }
            if (!asked && (!CustomVideoPlayer.IsAutoplayEnabled || !string.IsNullOrWhiteSpace(currentPlaylistId))) return;
            var next = GetNextRelatedVideo();
            if (next == null) return;
            if (asked)
            {
                await SwitchToVideoAsync(next.video_id, null, null);
                return;
            }
            var ended = currentVideoId;
            CustomVideoPlayer.ShowUpNext(next.title, next.author, async () =>
            {
                if (currentVideoId == ended) await SwitchToVideoAsync(next.video_id, null, null);
            });
        }

        private async Task PlayPreviousAsync()
        {
            CustomVideoPlayer.HideUpNext();
            if (HasPreviousInPlaylist)
            {
                await SwitchPlaylistRelativeAsync(-1, "previous");
                return;
            }
            if (_watchedBefore.Count == 0) return;
            var previous = _watchedBefore[_watchedBefore.Count - 1];
            _watchedBefore.RemoveAt(_watchedBefore.Count - 1);
            _goingBack = true;
            try { await SwitchToVideoAsync(previous.Key, previous.Value, null); }
            finally { _goingBack = false; }
        }

        private void RememberWatched(string nextVideoId)
        {
            if (_goingBack || string.IsNullOrWhiteSpace(currentVideoId) || currentVideoId == nextVideoId) return;
            _watchedBefore.Add(new KeyValuePair<string, string>(currentVideoId, currentPlaylistId));
            if (_watchedBefore.Count > 50) _watchedBefore.RemoveAt(0);
        }
    }
}
