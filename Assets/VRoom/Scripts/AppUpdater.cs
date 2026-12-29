using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace VRoom
{
    /// <summary>
    /// Looks for a newer VRoom on GitHub (the latest release of the repository), downloads its installer in the background
    /// and runs it without a window: the installer replaces the installed game in place. <see cref="UpdateWatcher"/> says when.
    /// </summary>
    public static class AppUpdater
    {
        const string Repository = "IT-Kamianets/VRoom";
        const string InstallerName = "VRoom-Setup.exe";

        [Serializable] class Asset { public string name; public string browser_download_url; public long size; public string digest; }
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
            public long Size;
            public string Digest;   // "sha256:…", as GitHub gives it
        }

        static string InstallerPath => Path.Combine(Application.temporaryCachePath, InstallerName);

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
                        if (asset.name == InstallerName) return new Info { Version = latest, Url = asset.browser_download_url, Size = asset.size, Digest = asset.digest };
                    }
                }
            }
            catch (Exception)
            {
                // no network or an unexpected answer: the next check comes later
            }

            return null;
        }

        static bool IsNewer(string latest, string current)
        {
            return Version.TryParse(latest, out var a) && Version.TryParse(current, out var b) && a > b;
        }

        /// <summary>Has the installer of this release ready on the disk, downloading it when it is not there yet. False: not this time.</summary>
        public static async Task<bool> DownloadAsync(Info info)
        {
            var path = InstallerPath;
            var part = path + ".part";   // a download that was cut off never looks like an installer
            try
            {
                if (await Task.Run(() => IsWhole(path, info))) return true;   // downloaded in an earlier run
                using (var request = new UnityWebRequest(info.Url))
                {
                    request.downloadHandler = new DownloadHandlerFile(part) { removeFileOnAbort = true };
                    var op = request.SendWebRequest();
                    while (!op.isDone) await Task.Yield();
                    if (request.result != UnityWebRequest.Result.Success) throw new Exception(request.error);
                }

                if (!await Task.Run(() => IsWhole(part, info))) throw new Exception("файл завантажився не повністю");
                if (File.Exists(path)) File.Delete(path);
                File.Move(part, path);
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[VRoom] Оновлення " + info.Version + " не завантажено, буде ще спроба: " + exception.Message);
                return false;
            }
        }

        static bool IsWhole(string path, Info info)
        {
            if (!File.Exists(path) || info.Size > 0 && new FileInfo(path).Length != info.Size) return false;
            const string Sha = "sha256:";
            if (string.IsNullOrEmpty(info.Digest) || !info.Digest.StartsWith(Sha)) return info.Size > 0;
            using (var sha = SHA256.Create())
            using (var file = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").Equals(info.Digest.Substring(Sha.Length), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Starts the downloaded installer without any window. It waits until this program has closed and does not open it again (see Tools/installer/VRoom.iss).</summary>
        public static bool Install()
        {
            try
            {
                System.Diagnostics.Process.Start(InstallerPath, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCLOSEAPPLICATIONS /QUIETUPDATE=1");
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[VRoom] Оновлення не запустилося: " + exception.Message);
                return false;
            }
        }

        /// <summary>The installer of a finished update is not needed any more.</summary>
        public static void RemoveInstaller()
        {
            try { File.Delete(InstallerPath); }
            catch (Exception) { }   // still open somewhere: the next download replaces it
        }
    }
}
