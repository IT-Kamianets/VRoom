using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Keeps the installed game on the newest build without asking or showing anything: while the game runs it looks for a
    /// newer release every few minutes and downloads its installer in the background; the installer runs when the game is
    /// closed, so the next start is already the new version and nobody is interrupted.
    /// </summary>
    public class UpdateWatcher : MonoBehaviour
    {
        const float CheckEvery = 600f;
        const string TriedKey = "update.tried", CountKey = "update.tries", TimeKey = "update.time";
        const int TriesInARow = 2;
        const long RestHours = 24;

        static UpdateWatcher _instance;

        float _nextCheck;
        bool _busy;
        AppUpdater.Info _ready;   // its installer is on the disk

        /// <summary>Only the installed Windows game updates itself: the editor runs the project, the headset gets its builds another way.</summary>
        public static void Begin()
        {
            if (_instance != null || Application.platform != RuntimePlatform.WindowsPlayer) return;
            var go = new GameObject("UpdateWatcher");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<UpdateWatcher>();
        }

        void Awake()
        {
            if (PlayerPrefs.GetString(TriedKey, "") == AppUpdater.CurrentVersion)   // the last update went well
            {
                AppUpdater.RemoveInstaller();
                PlayerPrefs.DeleteKey(TriedKey);
                PlayerPrefs.DeleteKey(CountKey);
                PlayerPrefs.DeleteKey(TimeKey);
            }

            Application.quitting += InstallNow;
        }

        void OnDestroy()
        {
            Application.quitting -= InstallNow;
        }

        void Update()
        {
            if (!_busy && Time.unscaledTime >= _nextCheck) Look();
        }

        async void Look()
        {
            _busy = true;
            try
            {
                var info = await AppUpdater.CheckAsync();
                if (info != null && info.Version != _ready?.Version)
                {
                    _ready = null;   // its installer is being replaced
                    if (await AppUpdater.DownloadAsync(info)) _ready = info;
                }
            }
            finally
            {
                _busy = false;
                _nextCheck = Time.unscaledTime + CheckEvery;
            }
        }

        // The game is closing and everything is saved.
        void InstallNow()
        {
            if (_ready == null || WindowsIsShuttingDown()) return;   // an installer cut off by the shutdown would leave half a game: it goes next time
            bool again = PlayerPrefs.GetString(TriedKey, "") == _ready.Version;
            int tries = again ? PlayerPrefs.GetInt(CountKey, 0) : 0;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (tries >= TriesInARow)
            {
                // it does not install (for example, Windows asks for permission and gets a "no"): not at every closing
                if (long.TryParse(PlayerPrefs.GetString(TimeKey, "0"), out long last) && now - last < RestHours * 3600) return;
                tries = 0;
            }

            PlayerPrefs.SetString(TriedKey, _ready.Version);
            PlayerPrefs.SetInt(CountKey, tries + 1);
            PlayerPrefs.SetString(TimeKey, now.ToString());
            PlayerPrefs.Save();
            AppUpdater.Install();
        }

        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

        static bool WindowsIsShuttingDown()
        {
            const int ShuttingDown = 0x2000;   // SM_SHUTTINGDOWN
            return GetSystemMetrics(ShuttingDown) != 0;
        }
    }
}
