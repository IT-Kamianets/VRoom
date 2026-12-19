using System;
using System.Threading.Tasks;
using ITKamianets.Engine.Core;
using ITKamianets.Engine.Firebase;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Connects VRoom to its Firebase project (vroom-8ef42) on start and signs the player in with email or Google.
    /// The account saved on this device is reused; without one, a simple login window asks for email and password.
    /// Put it on one object in the first scene and assign Assets/VRoom/Firebase/google-services.json.
    /// </summary>
    public class FirebaseBootstrap : MonoBehaviour
    {
        private const string LogCategory = "VRoom.Firebase";

        [SerializeField] private TextAsset googleServicesJson;

        [Header("Google sign-in (PC)")]
        [Tooltip("JSON of a 'Desktop app' OAuth client from Google Cloud (project of vroom-8ef42): Assets/VRoom/Firebase/google-oauth-client.json. Git ignores it because it holds the client secret; ask a teammate for the file or download it from Google Cloud › Credentials.")]
        [SerializeField] private TextAsset googleOAuthClientJson;

        [Serializable]
        private class OAuthClientFile
        {
            public OAuthClient installed;
        }

        [Serializable]
        private class OAuthClient
        {
            public string client_id;
            public string client_secret;
        }

        [Header("Login")]
        [Tooltip("Show the temporary email login window (IMGUI, PC screen only).")]
        [SerializeField] private bool showEmailWindow;

        private EngineFirebase _firebase;
        private bool _showLogin;
        private bool _busy;
        private string _email = "";
        private string _password = "";
        private string _status = "";

        /// <summary>True while the player has to sign in (no saved account).</summary>
        public bool LoginRequired => _showLogin;

        /// <summary>True while a sign-in is in progress (for example waiting for the browser).</summary>
        public bool Busy => _busy;

        /// <summary>Last sign-in message to show the player, empty when there is none.</summary>
        public string Status => _status;

        public bool IsSignedIn => _firebase != null && _firebase.Auth.IsSignedIn;

        /// <summary>Opens the browser for Google sign-in (PC).</summary>
        public void SignInWithGoogle()
        {
            if (_busy || _firebase == null)
            {
                return;
            }

            var client = JsonUtility.FromJson<OAuthClientFile>(OAuthClientText() ?? "{}")?.installed;
            if (client == null || string.IsNullOrEmpty(client.client_id) || string.IsNullOrEmpty(client.client_secret))
            {
                _status = "Немає файлу Google OAuth (google-oauth-client.json).";
                return;
            }

            Run(() => _firebase.Auth.SignInWithGoogleAsync(client.client_id, client.client_secret), "");
            _status = "Завершіть вхід у браузері…";
        }

        /// <summary>Signs out of the account on this device; the sign-in screen is needed again.</summary>
        public void SignOut()
        {
            if (_firebase == null) return;
            _firebase.Auth.SignOut();
            _showLogin = true;
            _status = "";
        }

        /// <summary>
        /// Deletes the signed-in account for good: first its saved data in the database, then the account itself.
        /// Returns null when done, else a message for the player. Firebase asks for a recent sign-in before it deletes.
        /// </summary>
        public async Task<string> DeleteAccountAsync()
        {
            if (_firebase == null || !_firebase.Auth.IsSignedIn) return "Ви не ввійшли в акаунт.";
            try
            {
                var uid = _firebase.Auth.Uid;
                var token = await _firebase.Auth.GetIdTokenAsync();
                try
                {
                    foreach (var project in await VroomCloud.ListMineAsync()) await VroomCloud.DeleteAsync(project.id);   // the account's apartments go with it
                    await _firebase.Firestore.DeleteAsync(EngineFirebase.UsersCollection + "/" + uid + "/" + EngineFirebase.ProgressCollection + "/projects");
                    await _firebase.Firestore.DeleteAsync(EngineFirebase.UsersCollection + "/" + uid);
                }
                catch (Exception exception)
                {
                    EngineLog.Warning(LogCategory, $"Could not delete the saved data ({exception.Message}).", this);
                }

                using (var request = new UnityEngine.Networking.UnityWebRequest("https://identitytoolkit.googleapis.com/v1/accounts:delete?key=" + _firebase.Config.ApiKey, "POST"))
                {
                    request.uploadHandler = new UnityEngine.Networking.UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes("{\"idToken\":\"" + token + "\"}"));
                    request.downloadHandler = new UnityEngine.Networking.DownloadHandlerBuffer();
                    request.SetRequestHeader("Content-Type", "application/json");
                    var operation = request.SendWebRequest();
                    while (!operation.isDone) await Task.Yield();
                    if (request.result != UnityEngine.Networking.UnityWebRequest.Result.Success)
                    {
                        var body = request.downloadHandler.text ?? "";
                        if (body.Contains("CREDENTIAL_TOO_OLD_LOGIN_REQUIRED"))
                            return "Для видалення потрібен свіжий вхід: вийдіть з акаунта, увійдіть знову й повторіть.";
                        return "Не вдалося видалити акаунт: " + request.error;
                    }
                }

                _firebase.Auth.SignOut();
                _showLogin = true;
                _status = "";
                return null;
            }
            catch (Exception exception)
            {
                return "Не вдалося видалити акаунт: " + exception.Message;
            }
        }

        /// <summary>Email sign-in, sign-up and password reset for the sign-in screen (the Email/Password provider must be on).</summary>
        public void SignInWithEmail(string email, string password)
        {
            if (_busy || _firebase == null) return;
            Run(() => _firebase.Auth.SignInWithEmailAsync((email ?? "").Trim(), password ?? ""));
        }

        public void SignUpWithEmail(string email, string password)
        {
            if (_busy || _firebase == null) return;
            Run(() => _firebase.Auth.SignUpWithEmailAsync((email ?? "").Trim(), password ?? ""));
        }

        public void ResetPassword(string email)
        {
            if (_busy || _firebase == null) return;
            Run(() => _firebase.Auth.SendPasswordResetAsync((email ?? "").Trim()), "Лист для скидання пароля надіслано.");
        }

        // The assigned asset, or else the file itself next to google-services.json: the file is git-ignored, so its
        // asset reference in a scene only works on the machine where it was first imported.
        private string OAuthClientText()
        {
            if (googleOAuthClientJson != null)
            {
                return googleOAuthClientJson.text;
            }

            // In the installed game the build copies the file into the streaming assets (BuildWindows.cs); in the
            // editor it is read from the Firebase folder of the project.
            foreach (var path in new[]
            {
                System.IO.Path.Combine(Application.streamingAssetsPath, "google-oauth-client.json"),
                System.IO.Path.Combine(Application.dataPath, "VRoom/Firebase/google-oauth-client.json"),
            })
            {
                if (System.IO.File.Exists(path))
                {
                    return System.IO.File.ReadAllText(path);
                }
            }

            return null;
        }

        private async void Start()
        {
            if (EngineFirebase.Current != null)
            {
                return;
            }

            try
            {
                _firebase = EngineFirebase.Initialize(FirebaseConfig.FromGoogleServicesJson(googleServicesJson.text));
                _firebase.Auth.SignedIn += _ => _showLogin = false;
                if (await _firebase.Auth.TrySignInAgainAsync())
                {
                    Connected();
                }
                else
                {
                    _showLogin = true;
                }
            }
            catch (Exception exception)
            {
                EngineLog.Error(LogCategory, $"Firebase connection failed: {exception.Message}", this);
            }
        }

        private void Connected()
        {
            _showLogin = false;
            EngineLog.Info(LogCategory, $"Connected to {_firebase.Config.ProjectId} as {_firebase.Auth.Uid}.", this);
        }

        private async void Run(Func<Task> action, string doneStatus = null)
        {
            _busy = true;
            _status = "";
            try
            {
                await action();
                if (_firebase.Auth.IsSignedIn)
                {
                    Connected();
                }

                _status = doneStatus ?? "";
            }
            catch (Exception exception)
            {
                _status = exception.Message;
                EngineLog.Warning(LogCategory, $"Sign-in failed: {exception.Message}", this);
            }
            finally
            {
                _busy = false;
            }
        }

        // A temporary login window until VRoom has its own menus; it shows on the PC screen, not in the headset.
        private void OnGUI()
        {
            if (!_showLogin || !showEmailWindow)
            {
                return;
            }

            GUILayout.BeginArea(new Rect(Screen.width / 2f - 160, Screen.height / 2f - 140, 320, 280), GUI.skin.box);
            GUILayout.Label("VRoom: вхід");
            GUILayout.Label("Пошта");
            _email = GUILayout.TextField(_email);
            GUILayout.Label("Пароль");
            _password = GUILayout.PasswordField(_password, '*');

            GUI.enabled = !_busy;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Увійти"))
            {
                Run(() => _firebase.Auth.SignInWithEmailAsync(_email.Trim(), _password));
            }

            if (GUILayout.Button("Створити акаунт"))
            {
                Run(() => _firebase.Auth.SignUpWithEmailAsync(_email.Trim(), _password));
            }

            GUILayout.EndHorizontal();

            if (GUILayout.Button("Увійти через Google"))
            {
                SignInWithGoogle();
            }

            if (GUILayout.Button("Забули пароль?"))
            {
                Run(() => _firebase.Auth.SendPasswordResetAsync(_email.Trim()), "Лист для скидання пароля надіслано.");
            }

            GUI.enabled = true;
            GUILayout.Label(_status);
            GUILayout.EndArea();
        }
    }
}
