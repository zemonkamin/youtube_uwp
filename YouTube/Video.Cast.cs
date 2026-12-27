using System;
using System.Threading.Tasks;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace YouTube
{
    // "Cast to TV": linking a TV, choosing one, and handing the open video over to it.
    public sealed partial class Video
    {
        private string _castVideoId = string.Empty;
        private bool _castConnecting;

        private void ShowCastPanel()
        {
            ShowCastPanel(null);
        }

        private void ShowCastPanel(string message)
        {
            OpenExtraPage(Localization.GetString("CastToTv"));
            if (!string.IsNullOrEmpty(message)) ExtraOptionsPanel.Children.Add(MakeNote(message));

            if (LoungeSession.IsConnected)
            {
                ExtraOptionsPanel.Children.Add(MakeNote(Localization.Format("CastPlayingOn", LoungeSession.ScreenName)));
                ExtraOptionsPanel.Children.Add(MakeSettingsRow("Close", Localization.GetString("CastStop"),
                    string.Empty, false, () =>
                    {
                        LoungeSession.Disconnect();
                        CloseSettingsSheet();
                    }));
                UpdateSettingsBottomSheetHeight();
                return;
            }

            foreach (var saved in LoungeSession.GetSavedScreens())
            {
                var screen = saved;
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(MakeSettingsRow("Cast", screen.Name, string.Empty, false, () => ConnectToScreen(screen)));
                var forget = new Button
                {
                    Style = (Style)Application.Current.Resources["PillButtonStyle"],
                    Content = new YouTubeIcon { Glyph = "Delete", FontSize = 20, Foreground = App.GetThemeBrush("AppSecondaryTextBrush") },
                    Width = 40,
                    Height = 40,
                    MinWidth = 0,
                    Padding = new Thickness(0),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = App.GetThemeBrush("AppInputBrush"),
                    Foreground = App.GetThemeBrush("AppSecondaryTextBrush")
                };
                ToolTipService.SetToolTip(forget, Localization.GetString("CastForget"));
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(forget, Localization.GetString("CastForget"));
                forget.Click += (s, e) =>
                {
                    LoungeSession.ForgetScreen(screen.Id);
                    ShowCastPanel();
                };
                Grid.SetColumn(forget, 1);
                row.Children.Add(forget);
                ExtraOptionsPanel.Children.Add(row);
            }

            ExtraOptionsPanel.Children.Add(MakeNote(Localization.GetString("CastInstructions")));
            var code = new TextBox
            {
                Style = (Style)Application.Current.Resources["RoundedInputTextBoxStyle"],
                Background = App.GetThemeBrush("AppDividerBrush"),
                Foreground = App.GetThemeBrush("AppPrimaryTextBrush"),
                PlaceholderText = Localization.GetString("CastCode"),
                InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.Number) } },
                MaxLength = 20,
                Margin = new Thickness(0, 0, 0, 12)
            };
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(code, Localization.GetString("CastCode"));
            var connect = new Button
            {
                Style = (Style)Application.Current.Resources["PillButtonStyle"],
                Content = Localization.GetString("CastLink"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MinHeight = 40,
                Padding = new Thickness(18, 10, 18, 10),
                BorderThickness = new Thickness(0),
                Background = App.GetThemeBrush("PrimaryActionBackgroundBrush"),
                Foreground = App.GetThemeBrush("PrimaryActionForegroundBrush")
            };
            connect.Click += (s, e) => LinkScreen(code.Text);
            ExtraOptionsPanel.Children.Add(code);
            ExtraOptionsPanel.Children.Add(connect);
            // Measure the rounded controls before sizing the sheet.
            ExtraOptionsPanel.UpdateLayout();
            UpdateSettingsBottomSheetHeight();
        }

        private async void LinkScreen(string code)
        {
            if (_castConnecting) return;
            LoungeScreen screen = null;
            var failure = "CastCodeWrong";
            _castConnecting = true;
            try { screen = await LoungeSession.PairAsync(code); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Cast] Linking failed: " + ex.Message);
                failure = "CastFailed";
            }
            finally { _castConnecting = false; }
            if (screen == null) ShowCastPanel(Localization.GetString(failure));
            else ConnectToScreen(screen);
        }

        private async void ConnectToScreen(LoungeScreen screen)
        {
            if (_castConnecting) return;
            _castConnecting = true;
            try
            {
                if (await LoungeSession.ConnectAsync(screen))
                {
                    CloseSettingsSheet();
                    await CastCurrentVideoAsync(true);
                }
                else ShowCastPanel(Localization.GetString("CastFailed"));
            }
            finally { _castConnecting = false; }
        }

        // Moves the open video to the TV and keeps the local copy loaded but paused.
        private async Task CastCurrentVideoAsync(bool keepPosition)
        {
            if (!LoungeSession.IsConnected || _offlineMode || CustomVideoPlayer == null
                || string.IsNullOrWhiteSpace(currentVideoId)) return;
            var position = keepPosition && !IsLivePage ? CustomVideoPlayer.CurrentPlaybackPosition : TimeSpan.Zero;
            _castVideoId = currentVideoId;
            CustomVideoPlayer.Pause();
            UpdateCastState();
            await LoungeSession.PlayVideoAsync(currentVideoId, currentPlaylistId, position);
        }

        private async void LoungeSession_StateChanged(object sender, EventArgs e)
        {
            try { await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, UpdateCastState); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[Cast] State update failed: " + ex.Message); }
        }

        private void UpdateCastState()
        {
            if (CustomVideoPlayer == null) return;
            var wasCasting = CustomVideoPlayer.IsCasting;
            CustomVideoPlayer.UpdateCastLayer();
            if (!wasCasting || CustomVideoPlayer.IsCasting) return;
            // Back on this device: go on from where the TV stopped.
            if (_castVideoId == currentVideoId && !IsLivePage) CustomVideoPlayer.SeekTo(LoungeSession.Position);
            _castVideoId = string.Empty;
        }
    }
}
