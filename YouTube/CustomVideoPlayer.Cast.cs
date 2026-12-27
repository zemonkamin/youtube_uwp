using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;

namespace YouTube
{
    // While a TV plays the video, this layer replaces the picture and the local controls.
    public sealed partial class CustomVideoPlayer
    {
        private DispatcherTimer _castTimer;
        private bool _castSliderUpdating;
        private bool _castSliderHeld;

        public bool IsCasting { get; private set; }

        internal void UpdateCastLayer()
        {
            if (CastLayer == null) return;
            IsCasting = LoungeSession.IsConnected;
            CastLayer.Visibility = IsCasting && !_isMiniMode ? Visibility.Visible : Visibility.Collapsed;
            if (!IsCasting)
            {
                if (_castTimer != null) _castTimer.Stop();
                return;
            }
            if (_castTimer == null)
            {
                _castTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _castTimer.Tick += (s, e) => ShowCastPosition();
                // The slider handles its own pointer events, so ask for the handled ones too.
                CastSlider.AddHandler(PointerPressedEvent, new PointerEventHandler((s, e) => _castSliderHeld = true), true);
                CastSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler((s, e) => ReleaseCastSlider()), true);
                CastSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((s, e) => ReleaseCastSlider()), true);
            }
            _castTimer.Start();

            CastTitleText.Text = Localization.Format("CastPlayingOn", LoungeSession.ScreenName);
            CastStopButton.Content = Localization.GetString("CastStop");
            CastHintText.Visibility = LoungeSession.ScreenIsPresent ? Visibility.Collapsed : Visibility.Visible;
            CastHintText.Text = Localization.GetString("CastOpenYouTube");
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(CastPlayButton,
                Localization.GetString(LoungeSession.IsPlaying ? "Pause" : "Play"));
            CastPlayIcon.Glyph = LoungeSession.IsPlaying ? "Pause" : "Play";
            ShowCastPosition();
        }

        private void ShowCastPosition()
        {
            if (_castSliderHeld) return;
            var duration = LoungeSession.Duration > 0 ? LoungeSession.Duration : _parsedDuration.TotalSeconds;
            var position = LoungeSession.Position;
            _castSliderUpdating = true;
            CastSlider.Maximum = Math.Max(1, duration);
            CastSlider.Value = Math.Min(CastSlider.Maximum, position.TotalSeconds);
            _castSliderUpdating = false;
            CastTimeText.Text = FormatTimeSpan(position)
                + (duration > 0 ? " / " + FormatTimeSpan(TimeSpan.FromSeconds(duration)) : string.Empty);
        }

        private void CastSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            // Keyboard changes have no pointer to wait for.
            if (!_castSliderUpdating && !_castSliderHeld) SeekOnTv(e.NewValue);
        }

        private void ReleaseCastSlider()
        {
            if (!_castSliderHeld) return;
            _castSliderHeld = false;
            SeekOnTv(CastSlider.Value);
        }

        private async void SeekOnTv(double seconds)
        {
            await LoungeSession.SeekAsync(TimeSpan.FromSeconds(seconds));
        }

        private void CastBack_Click(object sender, RoutedEventArgs e)
        {
            SeekOnTv(Math.Max(0, LoungeSession.Position.TotalSeconds - 10));
        }

        private void CastForward_Click(object sender, RoutedEventArgs e)
        {
            SeekOnTv(LoungeSession.Position.TotalSeconds + 10);
        }

        private async void CastPlay_Click(object sender, RoutedEventArgs e)
        {
            await LoungeSession.SetPlayingAsync(!LoungeSession.IsPlaying);
        }

        // Taps and drags here must not reach the controls and gestures of the hidden picture.
        private void CastLayer_PointerHandled(object sender, PointerRoutedEventArgs e)
        {
            e.Handled = true;
        }

        private void CastLayer_Tapped(object sender, TappedRoutedEventArgs e)
        {
            e.Handled = true;
        }

        private void CastLayer_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            e.Handled = true;
        }

        private void CastStop_Click(object sender, RoutedEventArgs e)
        {
            LoungeSession.Disconnect();
        }
    }
}
