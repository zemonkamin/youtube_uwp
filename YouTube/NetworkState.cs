using System;
using System.Threading.Tasks;
using Windows.Networking.Connectivity;

namespace YouTube
{
    // Asking Windows takes a phone 30-45 ms and was done on the UI thread for every page of
    // cards. The answer is kept here and renewed when the connection changes.
    internal static class NetworkState
    {
        private static bool? _online;

        // Raised on the UI thread.
        internal static event Action Changed;

        static NetworkState()
        {
            NetworkInformation.NetworkStatusChanged += delegate
            {
                _online = Read();
                UiThread.Run(delegate { if (Changed != null) Changed(); });
            };
        }

        internal static bool IsOnline
        {
            get
            {
                if (_online == null) _online = Read();
                return _online.Value;
            }
        }

        internal static void Prepare()
        {
            var ignored = Task.Run(() => IsOnline);
        }

        private static bool Read()
        {
            try
            {
                var profile = NetworkInformation.GetInternetConnectionProfile();
                return profile != null
                    && profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
