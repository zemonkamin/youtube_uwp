using System;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace YouTube
{
    // The three-dot menu of a Home card and the notice with "Undo" that follows it.
    public sealed partial class Home
    {
        private const int FeedbackNoticeSeconds = 8;
        private const string NotInterestedIcon = "NotInterested";
        private const string HideChannelIcon = "HideChannel";

        private DispatcherTimer _feedbackNoticeTimer;
        private VideoCardItem _dismissedCard;
        private int _dismissedIndex;
        private string _dismissedUndoToken;

        private void CardMenuButton_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var card = button == null ? null : button.DataContext as VideoCardItem;
            if (card == null) return;

            var menu = CardMenu.Create(card.VideoId, card.Title, false);
            var feedback = card.Feedback;
            if (feedback != null)
            {
                AddFeedbackItem(menu, NotInterestedIcon, "NotInterested", card, feedback.NotInterestedToken,
                    feedback.NotInterestedUndoToken, "VideoRemoved");
                AddFeedbackItem(menu, HideChannelIcon, "DontRecommendChannel", card, feedback.HideChannelToken,
                    feedback.HideChannelUndoToken, "ChannelWillNotBeRecommended");
            }
            menu.Show();
        }

        private void AddFeedbackItem(ActionSheet menu, string icon, string titleKey, VideoCardItem card, string token,
            string undoToken, string noticeKey)
        {
            if (string.IsNullOrEmpty(token)) return;
            menu.Add(icon, Localization.GetString(titleKey),
                async () => await DismissCardAsync(card, token, undoToken, noticeKey));
        }

        private void AddShortFeedback(ActionSheet menu, ShortsVideoItem item)
        {
            if (item.Feedback == null) return;
            AddShortFeedbackItem(menu, NotInterestedIcon, "NotInterested", item, item.Feedback.NotInterestedToken,
                "VideoRemoved");
            AddShortFeedbackItem(menu, HideChannelIcon, "DontRecommendChannel", item, item.Feedback.HideChannelToken,
                "ChannelWillNotBeRecommended");
        }

        private void AddShortFeedbackItem(ActionSheet menu, string icon, string titleKey, ShortsVideoItem item,
            string token, string noticeKey)
        {
            if (string.IsNullOrEmpty(token)) return;
            menu.Add(icon, Localization.GetString(titleKey), async () =>
            {
                var sent = await SendFeedbackSafelyAsync(token);
                if (sent)
                {
                    Config.SetHomeVideoDismissed(item.VideoId, true);
                    ShortsShelf.Remove(item);
                    if (ShortsShelf.Count == 0) ShortsShelf.Visibility = Windows.UI.Xaml.Visibility.Collapsed;
                }
                ShowFeedbackNotice(Localization.GetString(sent ? noticeKey : "FeedbackFailed"), false);
            });
        }

        private async Task DismissCardAsync(VideoCardItem card, string token, string undoToken, string noticeKey)
        {
            var index = recommendationVideos.IndexOf(card);
            if (index < 0) return;
            recommendationVideos.RemoveAt(index);
            Config.SetHomeVideoDismissed(card.VideoId, true);
            _dismissedCard = card;
            _dismissedIndex = index;
            _dismissedUndoToken = undoToken;
            // Undo must not overtake the feedback it takes back, so it appears after the answer.
            ShowFeedbackNotice(Localization.GetString(noticeKey), false);

            var sent = await SendFeedbackSafelyAsync(token);
            if (!ReferenceEquals(_dismissedCard, card))
            {
                if (!sent) RestoreCard(card, index);
                return;
            }
            if (sent)
            {
                ShowFeedbackNotice(Localization.GetString(noticeKey), !string.IsNullOrEmpty(undoToken));
                return;
            }
            _dismissedCard = null;
            RestoreCard(card, index);
            ShowFeedbackNotice(Localization.GetString("FeedbackFailed"), false);
        }

        private async void FeedbackUndoButton_Click(object sender, RoutedEventArgs e)
        {
            var card = _dismissedCard;
            if (card == null) return;
            FeedbackUndoButton.Visibility = Visibility.Collapsed;
            if (await SendFeedbackSafelyAsync(_dismissedUndoToken))
            {
                RestoreCard(card, _dismissedIndex);
                _dismissedCard = null;
                HideFeedbackNotice();
            }
            else ShowFeedbackNotice(Localization.GetString("FeedbackFailed"), true);
        }

        private static async Task<bool> SendFeedbackSafelyAsync(string token)
        {
            try { return await Config.SendFeedbackAsync(token); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Home] Feedback failed: " + ex.Message);
                return false;
            }
        }

        private void RestoreCard(VideoCardItem card, int index)
        {
            Config.SetHomeVideoDismissed(card.VideoId, false);
            // Another category may have replaced the list meanwhile; then there is no place for it.
            if (index <= recommendationVideos.Count && recommendationVideos.Count > 0
                && !recommendationVideos.Contains(card)) recommendationVideos.Insert(index, card);
        }

        private void ShowFeedbackNotice(string text, bool canUndo)
        {
            FeedbackNoticeText.Text = text;
            FeedbackUndoButton.Content = Localization.GetString("Undo");
            FeedbackUndoButton.Visibility = canUndo ? Visibility.Visible : Visibility.Collapsed;
            FeedbackNotice.Visibility = Visibility.Visible;
            if (_feedbackNoticeTimer == null)
            {
                _feedbackNoticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(FeedbackNoticeSeconds) };
                _feedbackNoticeTimer.Tick += (s, e) => HideFeedbackNotice();
            }
            _feedbackNoticeTimer.Stop();
            _feedbackNoticeTimer.Start();
        }

        private void HideFeedbackNotice()
        {
            if (_feedbackNoticeTimer != null) _feedbackNoticeTimer.Stop();
            FeedbackNotice.Visibility = Visibility.Collapsed;
        }
    }
}
