using System;
using Windows.ApplicationModel.Core;
using Windows.UI.Core;

namespace YouTube
{
    // Runs something on the UI thread, from whichever thread it is asked.
    internal static class UiThread
    {
        // XAML bindings throw when a model raises PropertyChanged from a background task. The
        // exception used to end the whole notification, so a channel picture which had already
        // arrived was neither shown nor remembered.
        public static async void Run(DispatchedHandler action)
        {
            try
            {
                var dispatcher = CoreApplication.MainView.Dispatcher;
                if (dispatcher == null || dispatcher.HasThreadAccess)
                    action();
                else
                    await dispatcher.RunAsync(CoreDispatcherPriority.Normal, action);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[UiThread] " + ex.Message);
            }
        }
    }
}
