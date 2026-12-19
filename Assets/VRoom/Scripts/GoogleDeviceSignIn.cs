using System;
using System.Text;
using System.Threading.Tasks;
using ITKamianets.Engine.Core;
using ITKamianets.Engine.Firebase;
using UnityEngine;
using UnityEngine.Networking;

namespace VRoom
{
    /// <summary>
    /// Google sign-in for the headset, where there is no keyboard: OAuth 2.0 for TVs and limited input devices. The headset
    /// shows a short code; the player opens google.com/device on a phone or computer, types it and signs in there, and the
    /// headset gets a Google ID token, which it trades for the same Firebase account as on the computer.
    /// Needs an OAuth client of the type "TVs and Limited Input devices" in the Google Cloud project of vroom-8ef42
    /// (Assets/VRoom/Firebase/google-oauth-tv-client.json, git-ignored like the desktop one).
    /// </summary>
    public static class GoogleDeviceSignIn
    {
        private const string CodeUrl = "https://oauth2.googleapis.com/device/code";
        private const string TokenUrl = "https://oauth2.googleapis.com/token";
        // The engine's FirebaseAuth keeps the account under this key and signs back in with it (TrySignInAgainAsync).
        private const string RefreshTokenKey = "firebase.refreshToken";

        [Serializable]
        public class Client
        {
            public string client_id;
            public string client_secret;
        }

        [Serializable]
        private class ClientFile
        {
            public Client installed;
            public Client web;
        }

        /// <summary>What the headset shows: the address to open and the code to type there.</summary>
        [Serializable]
        public class DeviceCode
        {
            public string device_code;
            public string user_code;
            public string verification_url;
            public int expires_in;
            public int interval;
        }

        [Serializable]
        private class TokenAnswer
        {
            public string id_token;
            public string error;
        }

        [Serializable]
        private class FirebaseAnswer
        {
            public string refreshToken;
            public string localId;
        }

        /// <summary>The client in a JSON downloaded from Google Cloud › Credentials, or null.</summary>
        public static Client ReadClient(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                var file = JsonUtility.FromJson<ClientFile>(json);
                var client = file?.installed != null && !string.IsNullOrEmpty(file.installed.client_id) ? file.installed : file?.web;
                if (client == null || string.IsNullOrEmpty(client.client_id)) client = JsonUtility.FromJson<Client>(json);
                return client != null && !string.IsNullOrEmpty(client.client_id) ? client : null;
            }
            catch
            {
                return null;
            }
        }

        public static async Task<DeviceCode> RequestCodeAsync(Client client)
        {
            var (ok, text) = await Post(CodeUrl, "client_id=" + Uri.EscapeDataString(client.client_id) + "&scope=" + Uri.EscapeDataString("openid email profile"), false);
            if (!ok) throw new Exception("Google не видав код: " + text);
            var code = JsonUtility.FromJson<DeviceCode>(text);
            if (code.interval <= 0) code.interval = 5;
            if (string.IsNullOrEmpty(code.verification_url)) code.verification_url = "https://www.google.com/device";
            return code;
        }

        /// <summary>
        /// Waits until the player has signed in on the other device, then signs in to Firebase. False when the code ran out
        /// or <paramref name="cancelled"/> said stop; throws when the player refused or Google answered with an error.
        /// </summary>
        public static async Task<bool> WaitAndSignInAsync(Client client, DeviceCode code, EngineFirebase firebase, Func<bool> cancelled)
        {
            var interval = code.interval;
            var end = DateTime.UtcNow.AddSeconds(code.expires_in > 0 ? code.expires_in : 1800);
            var form = "client_id=" + Uri.EscapeDataString(client.client_id) +
                       "&client_secret=" + Uri.EscapeDataString(client.client_secret ?? "") +
                       "&device_code=" + Uri.EscapeDataString(code.device_code) +
                       "&grant_type=" + Uri.EscapeDataString("urn:ietf:params:oauth:grant-type:device_code");

            while (DateTime.UtcNow < end)
            {
                await Task.Delay(interval * 1000);
                if (cancelled()) return false;

                var (ok, text) = await Post(TokenUrl, form, false);
                var answer = JsonUtility.FromJson<TokenAnswer>(string.IsNullOrEmpty(text) ? "{}" : text) ?? new TokenAnswer();
                if (ok && !string.IsNullOrEmpty(answer.id_token))
                {
                    await SignInFirebaseAsync(firebase, answer.id_token);
                    return true;
                }

                switch (answer.error)
                {
                    case "authorization_pending": continue;
                    case "slow_down": interval += 5; continue;
                    case "expired_token": return false;
                    case "access_denied": throw new Exception("Вхід скасовано на телефоні.");
                    default: throw new Exception("Google: " + (answer.error ?? text));
                }
            }

            return false;
        }

        // The Google ID token becomes a Firebase account (the same one the computer gets with Google); the engine then
        // signs in with it as with any account saved on this device.
        private static async Task SignInFirebaseAsync(EngineFirebase firebase, string googleIdToken)
        {
            var body = "{\"postBody\":\"id_token=" + Uri.EscapeDataString(googleIdToken) + "&providerId=google.com\"," +
                       "\"requestUri\":\"http://localhost\",\"returnSecureToken\":true}";
            var (ok, text) = await Post("https://identitytoolkit.googleapis.com/v1/accounts:signInWithIdp?key=" + firebase.Config.ApiKey, body, true);
            var answer = ok ? JsonUtility.FromJson<FirebaseAnswer>(text) : null;
            if (answer == null || string.IsNullOrEmpty(answer.refreshToken)) throw new Exception("Firebase не прийняв вхід: " + text);

            EngineStorage.Current.SetString(RefreshTokenKey, answer.refreshToken);
            EngineStorage.Current.Save();
            if (!await firebase.Auth.TrySignInAgainAsync()) throw new Exception("Не вдалося увійти в акаунт VRoom.");
        }

        private static Task<(bool ok, string text)> Post(string url, string body, bool json)
        {
            var request = new UnityWebRequest(url, "POST")
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)),
                downloadHandler = new DownloadHandlerBuffer(),
            };
            request.SetRequestHeader("Content-Type", json ? "application/json" : "application/x-www-form-urlencoded");
            var done = new TaskCompletionSource<(bool, string)>();
            request.SendWebRequest().completed += _ =>
            {
                var text = request.downloadHandler.text;
                done.SetResult((request.result == UnityWebRequest.Result.Success, string.IsNullOrEmpty(text) ? request.error : text));
                request.Dispose();
            };
            return done.Task;
        }
    }
}
