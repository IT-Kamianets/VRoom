using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace VRoom
{
    /// <summary>
    /// Looks for a newer VRoom on GitHub (the latest release of the repository) and, when the player agrees, downloads its
    /// installer and runs it: the installer replaces the installed game in place and starts it again.
    /// </summary>
    public static class AppUpdater
    {
        const string Repository = "IT-Kamianets/VRoom";
        const string InstallerName = "VRoom-Setup.exe";

        [Serializable] class Asset { public string name; public string browser_download_url; }
        [Serializable] class Release { public string tag_name; public Asset[] assets; }

        /// <summary>The installed build number: written into the build by the pipeline (the editor and local builds fall back to the player version).</summary>
        public static string CurrentVersion
        {
            get
            {
                var file = Resources.Load<TextAsset>("vroom-version");
                var text = file != null ? file.text.Trim() : "";
                return string.IsNullOrEmpty(text) ? Application.version : text;
            }
        }

        public class Info
        {
            public string Version;
            public string Url;
        }

        /// <summary>The newer release, or null when this is the latest one (or the check could not be made).</summary>
        public static async Task<Info> CheckAsync()
        {
            try
            {
                using (var request = UnityWebRequest.Get("https://api.github.com/repos/" + Repository + "/releases/latest"))
                {
                    request.SetRequestHeader("User-Agent", "VRoom");
                    request.SetRequestHeader("Accept", "application/vnd.github+json");
                    request.timeout = 10;
                    var op = request.SendWebRequest();
                    while (!op.isDone) await Task.Yield();
                    if (request.result != UnityWebRequest.Result.Success) return null;

                    var release = JsonUtility.FromJson<Release>(request.downloadHandler.text);
                    if (release == null || string.IsNullOrEmpty(release.tag_name) || release.assets == null) return null;
                    var latest = release.tag_name.TrimStart('v', 'V');
                    if (!IsNewer(latest, CurrentVersion)) return null;
                    foreach (var asset in release.assets)
                    {
                        if (asset.name == InstallerName) return new Info { Version = latest, Url = asset.browser_download_url };
                    }
                }
            }
            catch (Exception)
            {
                // no network or an unexpected answer: just no update offer
            }

            return null;
        }

        static bool IsNewer(string latest, string current)
        {
            return Version.TryParse(latest, out var a) && Version.TryParse(current, out var b) && a > b;
        }

        /// <summary>Downloads the installer (reporting progress 0..1), runs it quietly and quits the game so it can be replaced.</summary>
        public static async Task<string> InstallAsync(Info info, Action<float> progress)
        {
            try
            {
                var path = System.IO.Path.Combine(Application.temporaryCachePath, InstallerName);
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
                using (var request = new UnityWebRequest(info.Url))
                {
                    request.downloadHandler = new DownloadHandlerFile(path);
                    var op = request.SendWebRequest();
                    while (!op.isDone)
                    {
                        progress?.Invoke(op.progress);
                        await Task.Yield();
                    }

                    if (request.result != UnityWebRequest.Result.Success) return "Не вдалося завантажити оновлення: " + request.error;
                }

                await ApartmentWallBuilder.FlushOpenAsync();   // the last changes go to the account first: then the program closes at once
                System.Diagnostics.Process.Start(path, "/SILENT /CLOSEAPPLICATIONS");
                Application.Quit();
                return null;
            }
            catch (Exception exception)
            {
                return "Не вдалося запустити оновлення: " + exception.Message;
            }
        }
    }
}
