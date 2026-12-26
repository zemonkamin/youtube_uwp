using System;
using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using YouTube.Innertube;

namespace YouTube
{
    // "Neste vídeo": the chapters and the transcript share one sheet below the video.
    public sealed partial class Video
    {
        private List<TimedLine> _chapterLines;
        private List<TimedLine> _transcriptLines;
        private DispatcherTimer _timedLinesTimer;
        private int _transcriptRequest;
        private Subtitles.SubtitleTrack _transcriptTrack;

        private bool HasTranscript
        {
            get { return !_offlineMode && !IsLivePage && _subtitleTracks != null && _subtitleTracks.Tracks.Count > 0; }
        }

        private List<TimedLine> GetChapterLines()
        {
            if (_chapterLines != null && _chapterLines.Count == _descriptionChapterMarkers.Count) return _chapterLines;
            _chapterLines = new List<TimedLine>();
            foreach (var marker in _descriptionChapterMarkers)
                _chapterLines.Add(new TimedLine
                {
                    Start = marker.Position,
                    Text = marker.Title,
                    TimeText = FormatClock(marker.Position),
                    Picture = GetChapterPicture(marker.Position)
                });
            return _chapterLines;
        }

        private void OpenInVideoSheet(bool transcript)
        {
            InVideoTitle.Text = Localization.GetString("InThisVideo");
            TranscriptSearchBox.PlaceholderText = Localization.GetString("SearchInVideo");
            InVideoChips.Children.Clear();
            if (HasChapterList() && HasTranscript)
            {
                AddInVideoChip("Chapters", false);
                AddInVideoChip("Transcript", true);
            }
            InVideoChips.Visibility = InVideoChips.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            InVideoSheet.Height = GetSheetHeight();
            ShowInVideoPage(transcript);
            InVideoSheet.Open();
        }

        private void AddInVideoChip(string text, bool transcript)
        {
            var chip = PageChips.Create(Localization.GetString(text));
            chip.Click += (s, e) => ShowInVideoPage(transcript);
            InVideoChips.Children.Add(chip);
        }

        private void ShowInVideoPage(bool transcript)
        {
            // The focus would otherwise land on the search box, which opens the keyboard.
            InVideoSheet.IsTabStop = true;
            InVideoSheet.Focus(FocusState.Programmatic);
            PageChips.Select(InVideoChips, transcript ? 1 : 0);
            ChaptersList.Visibility = transcript ? Visibility.Collapsed : Visibility.Visible;
            TranscriptList.Visibility = transcript ? Visibility.Visible : Visibility.Collapsed;
            TranscriptSearchBox.Visibility = TranscriptList.Visibility;
            TranscriptTracksButton.Visibility = transcript && HasTranscript && _subtitleTracks.Tracks.Count > 1
                ? Visibility.Visible : Visibility.Collapsed;
            TranscriptNotice.Visibility = Visibility.Collapsed;
            if (transcript)
            {
                LoadTranscript(_transcriptTrack ?? _activeSubtitleTrack ?? PickTranscriptTrack());
                return;
            }
            _transcriptRequest++;
            TranscriptRing.IsActive = false;
            TranscriptRing.Visibility = Visibility.Collapsed;
            ChaptersList.ItemsSource = GetChapterLines();
            FollowPlayback();
        }

        private async void LoadTranscript(Subtitles.SubtitleTrack track)
        {
            var request = ++_transcriptRequest;
            _transcriptTrack = track;
            _transcriptLines = null;
            TranscriptList.ItemsSource = null;
            TranscriptSearchBox.Text = string.Empty;
            TranscriptRing.Visibility = Visibility.Visible;
            TranscriptRing.IsActive = true;
            var cues = track == null ? new List<Subtitles.SubtitleCue>() : await Subtitles.GetCuesAsync(track);
            // The other page, another language or another video moved the counter on.
            if (request != _transcriptRequest) return;

            TranscriptRing.IsActive = false;
            TranscriptRing.Visibility = Visibility.Collapsed;
            _transcriptLines = new List<TimedLine>();
            foreach (var cue in cues)
                _transcriptLines.Add(new TimedLine
                {
                    Start = cue.Start,
                    Text = cue.Text.Replace("\r", string.Empty).Replace('\n', ' '),
                    TimeText = FormatClock(cue.Start)
                });
            TranscriptList.ItemsSource = _transcriptLines;
            TranscriptNotice.Text = Localization.GetString("TranscriptUnavailable");
            TranscriptNotice.Visibility = cues.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            FollowPlayback();
        }

        private void FollowPlayback()
        {
            var chapters = ChaptersList.Visibility == Visibility.Visible;
            var list = chapters ? ChaptersList : TranscriptList;
            var current = MarkCurrentLine(chapters ? _chapterLines : _transcriptLines);
            if (current != null)
            {
                list.UpdateLayout();
                list.ScrollIntoView(current, ScrollIntoViewAlignment.Leading);
            }
            if (_timedLinesTimer == null)
            {
                _timedLinesTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _timedLinesTimer.Tick += (s, e) =>
                    MarkCurrentLine(ChaptersList.Visibility == Visibility.Visible ? _chapterLines : _transcriptLines);
            }
            _timedLinesTimer.Start();
        }

        private TimedLine MarkCurrentLine(List<TimedLine> lines)
        {
            if (lines == null || CustomVideoPlayer == null) return null;
            var position = CustomVideoPlayer.CurrentPlaybackPosition;
            TimedLine current = null;
            foreach (var line in lines)
            {
                if (line.Start > position) break;
                current = line;
            }
            foreach (var line in lines) line.SetCurrent(ReferenceEquals(line, current));
            return current;
        }

        private void TranscriptSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_transcriptLines == null) return;
            var text = TranscriptSearchBox.Text.Trim();
            TranscriptList.ItemsSource = text.Length == 0
                ? _transcriptLines
                : _transcriptLines.FindAll(line => line.Text.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }

        private void TranscriptTracksButton_Click(object sender, RoutedEventArgs e)
        {
            var sheet = new ActionSheet();
            foreach (var item in _subtitleTracks.Tracks)
            {
                var track = item;
                sheet.AddOption(track.DisplayName, null, ReferenceEquals(track, _transcriptTrack), () => LoadTranscript(track));
            }
            sheet.Show();
        }

        private void TimedLine_ItemClick(object sender, ItemClickEventArgs e)
        {
            var line = e.ClickedItem as TimedLine;
            if (line != null && CustomVideoPlayer != null) CustomVideoPlayer.SeekTo(line.Start);
        }

        private void InVideoCloseButton_Click(object sender, RoutedEventArgs e) { InVideoSheet.Close(); }

        private void InVideoSheet_Closed(object sender, EventArgs e) { StopTimedLines(); }

        private void StopTimedLines()
        {
            _transcriptRequest++;
            if (_timedLinesTimer != null) _timedLinesTimer.Stop();
            ChaptersList.ItemsSource = null;
            TranscriptList.ItemsSource = null;
            _transcriptLines = null;
        }

        private void ResetInVideo()
        {
            if (InVideoSheet.Visibility == Visibility.Visible) InVideoSheet.CloseImmediately();
            StopTimedLines();
            _chapterLines = null;
            _transcriptTrack = null;
            DescriptionChaptersList.ItemsSource = null;
        }

        // --- Under the description

        private void UpdateDescriptionExtraButtons()
        {
            if (DescriptionChaptersPanel == null) return;
            var chapters = !_offlineMode && !IsLivePage && HasChapterList();
            DescriptionChaptersPanel.Visibility = chapters ? Visibility.Visible : Visibility.Collapsed;
            DescriptionTranscriptPanel.Visibility = HasTranscript ? Visibility.Visible : Visibility.Collapsed;
            DescriptionChaptersTitle.Text = Localization.GetString("Chapters");
            DescriptionTranscriptTitle.Text = Localization.GetString("Transcript");
            // New pictures may have arrived since the last time.
            _chapterLines = null;
            if (DescriptionBottomSheetPanel.Visibility == Visibility.Visible) FillDescriptionChapters();
        }

        // Only once the sheet opens: the pictures are not worth loading before.
        private void FillDescriptionChapters()
        {
            if (DescriptionChaptersPanel.Visibility != Visibility.Visible) return;
            var lines = GetChapterLines();
            if (!ReferenceEquals(DescriptionChaptersList.ItemsSource, lines)) DescriptionChaptersList.ItemsSource = lines;
        }

        private void DescriptionChaptersButton_Click(object sender, RoutedEventArgs e)
        {
            AnimateDescriptionBottomSheet(false);
            OpenInVideoSheet(false);
        }

        private void DescriptionTranscriptButton_Click(object sender, RoutedEventArgs e)
        {
            AnimateDescriptionBottomSheet(false);
            OpenInVideoSheet(true);
        }
    }
}
