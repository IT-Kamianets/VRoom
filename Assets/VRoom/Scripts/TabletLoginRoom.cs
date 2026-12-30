using System;
using System.Collections.Generic;
using ITKamianets.Engine.Firebase;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VRoom
{
    /// <summary>
    /// The first screens of VRoom, full screen: the sign-in ("Вітаємо знову!": Google or email) and, after it, the start
    /// screen (create a new project or open one). Choosing or creating a project opens the apartment editor
    /// (<see cref="EditorShell"/>). The class keeps its old name so the Login scene still points at it.
    /// </summary>
    public class TabletLoginRoom : MonoBehaviour
    {
        private const string ShowStartKey = "vroom.showStart";
        private const string LastProjectKey = "vroom.lastProject";   // the project to reopen on the next start

        [SerializeField] private FirebaseBootstrap bootstrap;
        [SerializeField] private TMP_FontAsset font;
        [SerializeField] private Camera viewCamera;
        [Tooltip("Seconds to wait for Firebase before the sign-in page is shown anyway.")]
        [SerializeField, Min(1f)] private float loadingTimeout = 8f;

        private enum Page { Loading, Login, Start }

        // the colours follow the theme chosen in the editor (light until the player picks dark)
        private static Color Bg, Panel, PanelHi, Line, Accent, AccentDim, TextC, Muted, Bad;
        private static bool _light = true;
        private const string ThemeKey = "VRoomLightTheme";
        private static string AccentTag = "#7C4DF0";

        private static void ApplyColors()
        {
            _light = PlayerPrefs.GetInt(ThemeKey, 1) == 1;
            AccentTag = _light ? "#7C4DF0" : "#9269EF";
            if (_light)
            {
                Bg = Hex("FAF9FE"); Panel = Hex("FFFFFF"); PanelHi = Hex("E9E5F6"); Line = Hex("CFCBE0");
                Accent = Hex("7C4DF0"); AccentDim = Hex("E3DAFF"); TextC = Hex("1A1630"); Muted = Hex("4A4560"); Bad = Hex("D64545");
            }
            else
            {
                Bg = Hex("0B0B18"); Panel = Hex("151422"); PanelHi = Hex("1F1D33"); Line = Hex("2C2A45");
                Accent = Hex("9269EF"); AccentDim = Hex("2A2254"); TextC = Hex("F3F1FF"); Muted = Hex("A19CB8"); Bad = Hex("FF7B7B");
            }
        }

        private Page _page = Page.Loading;
        private Canvas _canvas;
        private RectTransform _root;
        private GameObject _loadingPage, _loginPage, _startPage, _modal;
        private const string GoogleText = "<size=40>G</size>   Увійти через Google";
        private bool _startBlank;               // "continue without a project"
        private RemoteProject _startShared;   // a project opened by its id
        private string _startCopyName;        // the name of the copy when it is a template
        private string _startProjectName;   // the name typed in "new project"
        private Button _googleButton;
        private TMP_Text _googleLabel, _loginStatus, _modalStatus;
        private TMP_InputField _emailField, _passwordField, _nameField;
        private ProjectStore _store;
        private Sprite _round, _logo, _art, _artLight, _glow;
        private readonly Dictionary<string, Sprite> _icons = new Dictionary<string, Sprite>();
        private float _startTime;
        private bool _entered, _loadingProjects, _creating;
        private int _savedMask;
        private CameraClearFlags _savedFlags;
        private Color _savedBackground;

        // ---------------------------------------------------------------- start and flow

        private void Start()
        {
            _startTime = Time.time;
            ApplyColors();
            if (viewCamera == null)
            {
                viewCamera = Camera.main;
            }

            // the screens are a full-screen canvas: the camera just shows the background colour until the editor opens
            if (viewCamera != null)
            {
                _savedMask = viewCamera.cullingMask;
                _savedFlags = viewCamera.clearFlags;
                _savedBackground = viewCamera.backgroundColor;
                viewCamera.cullingMask = 0;
                viewCamera.clearFlags = CameraClearFlags.SolidColor;
                viewCamera.backgroundColor = Bg;
            }

            _round = MakeRounded(24);
            _logo = LoadSprite("vroom-logo");
            _art = LoadSprite("vroom-room");
            _artLight = LoadSprite("vroom-login-light");
            _glow = MakeGlow();
            BuildCanvas();
            BuildLoading();
            BuildLogin();
            BuildStart();
            UpdateWatcher.Begin();   // a newer build is downloaded quietly and installed when the program is closed
            SetPage(Page.Loading);
        }

        private void Update()
        {
            if (_entered)
            {
                return;
            }

            if (bootstrap != null && bootstrap.IsSignedIn)
            {
                if (_page != Page.Start)
                {
                    ShowStart();
                }

                return;
            }

            var wantLogin = bootstrap == null || bootstrap.LoginRequired || bootstrap.Busy || Time.time - _startTime > loadingTimeout;
            if (wantLogin && _page != Page.Login)
            {
                SetPage(Page.Login);
            }

            if (_page == Page.Login)
            {
                var busy = bootstrap != null && bootstrap.Busy;
                _googleButton.interactable = !busy && bootstrap != null;
                _googleLabel.text = busy ? "Чекаємо браузер…" : GoogleText;
                var status = bootstrap == null ? "Немає об'єкта Firebase у сцені." : bootstrap.Status;
                _loginStatus.text = status;
                if (_modalStatus != null && _modal != null && _modal.activeSelf && _emailField != null)
                {
                    _modalStatus.text = status;
                }
            }
        }

        private void SetPage(Page page)
        {
            _page = page;
            _loadingPage.SetActive(page == Page.Loading);
            _loginPage.SetActive(page == Page.Login);
            _startPage.SetActive(page == Page.Start);
            CloseModal();
        }

        private void ShowStart()
        {
            SetPage(Page.Start);
            _store = new ProjectStore(EngineFirebase.Current);
            LoadProjects();
            // the start screen is skipped: the project worked on last time opens at once (a person without projects still sees it)
            string last = PlayerPrefs.GetString(LastProjectKey, "");
            if (PlayerPrefs.GetInt(ShowStartKey, 0) == 0 && (last.Length > 0 || ApartmentWallBuilder.SavedProjectNames().Count > 0))
            {
                _startProjectName = last.Length > 0 ? last : null;   // none remembered yet: the editor opens the latest saved one
                _startBlank = false;
                EnterApartment();
            }
        }

        private async void LoadProjects()
        {
            if (_loadingProjects)
            {
                return;
            }

            _loadingProjects = true;
            try
            {
                await _store.LoadAsync();
            }
            catch (Exception)
            {
                // the list is only needed for "open"; an error is shown there
            }
            finally
            {
                _loadingProjects = false;
            }
        }

        private async void Create(string name)
        {
            if (_creating || _store == null)
            {
                return;
            }

            _creating = true;
            _modalStatus.color = Muted;
            _modalStatus.text = "Створюємо…";
            try
            {
                if ((name ?? "").Trim().Length == 0) throw new ArgumentException("Введіть назву проєкту.");
                try
                {
                    await _store.CreateAsync(name);   // saved in the account when there is one
                }
                catch (ArgumentException)
                {
                    throw;
                }
                catch (Exception)
                {
                    // no account, no connection or no access to the database: the project still works, on this computer
                }

                _startProjectName = name.Trim();
                _startBlank = false;
                EnterApartment();
            }
            catch (ArgumentException exception)
            {
                _modalStatus.color = Bad;
                _modalStatus.text = exception.Message;
            }
            finally
            {
                _creating = false;
            }
        }

        // Closes the screens and shows the apartment: the saved walls are built by ApartmentWallBuilder on start.
        private void EnterApartment()
        {
            if (_entered)
            {
                return;
            }

            _entered = true;
            if (!string.IsNullOrEmpty(_startProjectName)) PlayerPrefs.SetString(LastProjectKey, _startProjectName);
            else if (_startBlank) PlayerPrefs.DeleteKey(LastProjectKey);
            _canvas.gameObject.SetActive(false);
            if (viewCamera != null)
            {
                viewCamera.cullingMask = _savedMask;
                viewCamera.clearFlags = _savedFlags;
                viewCamera.backgroundColor = _savedBackground;
                viewCamera.fieldOfView = 60f;
                viewCamera.transform.SetPositionAndRotation(new Vector3(4.5f, 11f, -4f), Quaternion.Euler(55f, 0f, 0f));
            }

            EmptyWorld.UseDefaultLighting();
            var builder = new GameObject("ApartmentWallBuilder").AddComponent<ApartmentWallBuilder>();
            builder.UseShell = true;   // the editor screen replaces the old window
            var shell = builder.gameObject.AddComponent<EditorShell>();
            shell.StartProjectName = _startProjectName;
            shell.StartBlank = _startBlank;
            shell.StartShared = _startShared;
            shell.StartCopyName = _startCopyName;
            _startShared = null;
            _startCopyName = null;
            shell.OnCopyOpened = name => PlayerPrefs.SetString(LastProjectKey, name);   // the next start opens the copy
            shell.Init(builder, font);
            var accountProjects = _store;
            shell.OnProjectRenamed = async (oldName, newName) =>
            {
                // the next start looks for the project by its name: with the old one it would make a new, empty project
                if (PlayerPrefs.GetString(LastProjectKey, "") == oldName) PlayerPrefs.SetString(LastProjectKey, newName);
                try { if (accountProjects != null) await accountProjects.RenameByNameAsync(oldName, newName); } catch (Exception) { }
            };
            shell.OnProjectDeleted = async id =>
            {
                await builder.CloudFlushAsync();   // the account deletes it too, before its list is read again
                try { if (accountProjects != null) await accountProjects.ForgetAsync(id); } catch (Exception) { }
                ReturnToStart();   // the open project is gone: back to the start screen
            };
            shell.OnHome = () => { PlayerPrefs.DeleteKey(LastProjectKey); ReturnToStart(); };
            shell.OnSignOut = async () =>
            {
                await builder.CloudFlushAsync();   // the last changes go while the account is still known
                PlayerPrefs.DeleteKey(LastProjectKey);
                bootstrap?.SignOut();
                ReturnToLogin();
            };
            shell.OnDeleteAccount = async () =>
            {
                await builder.CloudStopAsync();   // nothing goes to an account that is being deleted
                var error = bootstrap != null ? await bootstrap.DeleteAccountAsync() : "Немає з'єднання з Firebase.";
                if (error == null) ReturnToLogin();
                else builder.CloudResume();
                return error;
            };
            FollowAccountProjects(builder);
        }

        // A project made in the OpenUnity chat is the same project: while the editor is open its name is read from the account
        // every few seconds and an empty apartment with that name is added here (the open project does not change).
        private async void FollowAccountProjects(ApartmentWallBuilder builder)
        {
            var store = _store;
            while (store != null && this != null && builder != null)
            {
                try
                {
                    await store.LoadAsync();
                    if (builder == null) break;
                    foreach (var item in store.Items.ToArray()) builder.AddAccountProject(item.id, item.name);
                }
                catch (Exception)
                {
                    // offline or no account: the apartments stay as they are
                }

                await System.Threading.Tasks.Task.Delay(8000);
            }
        }

        // After signing out or deleting the account: the editor is removed and the sign-in screen comes back.
        // Back to the start screen (new / open project) after the open project was deleted.
        private void ReturnToStart()
        {
            ReturnToLogin(Page.Start);
            _store = new ProjectStore(EngineFirebase.Current);
            LoadProjects();
        }

        private void ReturnToLogin(Page page = Page.Login)
        {
            // the theme may have been changed in the editor: the screens are built again in the colours of the current one
            ApplyColors();
            if (_canvas != null) Destroy(_canvas.gameObject);
            BuildCanvas();
            BuildLoading();
            BuildLogin();
            BuildStart();

            var builder = FindFirstObjectByType<ApartmentWallBuilder>();
            if (builder != null)
            {
                Destroy(builder.gameObject);   // the editor screen and the apartment go with it
            }

            if (viewCamera != null)
            {
                viewCamera.rect = new Rect(0f, 0f, 1f, 1f);
                viewCamera.orthographic = false;
                viewCamera.cullingMask = 0;
                viewCamera.clearFlags = CameraClearFlags.SolidColor;
                viewCamera.backgroundColor = Bg;
            }

            _store = null;
            _startProjectName = null;
            _startBlank = false;
            _entered = false;
            _canvas.gameObject.SetActive(true);
            _startTime = Time.time;
            SetPage(page);
        }

        // ---------------------------------------------------------------- the canvas and the shared parts

        private void BuildCanvas()
        {
            var go = new GameObject("Start Screens", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            _canvas = go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 50;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            _root = go.GetComponent<RectTransform>();
            var bg = NewRect("Background", _root);
            Stretch(bg);
            bg.gameObject.AddComponent<Image>().color = Bg;
        }

        private RectTransform NewPage(string name)
        {
            var page = NewRect(name, _root);
            Stretch(page);

            if (_light && _artLight != null)
            {
                // the light picture: the whole right side (the pale arc, the plan lines and the room) as one image
                var whole = NewRect("Right side", page);
                Place(whole, 806.7f, 0f, 1113.3f, 1080f);
                var wholeImage = whole.gameObject.AddComponent<Image>();
                wholeImage.sprite = _artLight;
                wholeImage.raycastTarget = false;
            }
            else
            {
                // violet glow behind the picture and the picture itself
                var glow = NewRect("Glow", page);
                Place(glow, 760f, 40f, 1260f, 1000f);
                var glowImage = glow.gameObject.AddComponent<Image>();
                glowImage.sprite = _glow;
                glowImage.color = _light ? new Color(0.55f, 0.42f, 0.98f, 0.16f) : new Color(0.45f, 0.30f, 0.95f, 0.30f);
                glowImage.raycastTarget = false;
            }

            if (_art != null && !(_light && _artLight != null))
            {
                var art = NewRect("Room", page);
                Place(art, 860f, 130f, 1020f, 793f);
                var image = art.gameObject.AddComponent<Image>();
                image.sprite = _art;
                image.raycastTarget = false;
                image.preserveAspect = true;
            }

            // close button
            if (_light) SoftShadow(page, 1832f, 36f, 56f, 56f, 28f);
            var close = MakeButton(page, "Close", 1832f, 36f, 56f, 56f, _light ? Panel : PanelHi, 28f, AskQuit);
            var closeIcon = NewRect("Icon", close.transform);
            Place(closeIcon, 14f, 14f, 28f, 28f);
            var closeImage = closeIcon.gameObject.AddComponent<Image>();
            closeImage.sprite = Icon("close");
            closeImage.color = TextC;
            closeImage.raycastTarget = false;
            return page;
        }

        // ---------------------------------------------------------------- the light theme's decoration

        private Sprite _circle;

        private static Sprite MakeCircle()
        {
            const int size = 256;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size * 0.5f, size * 0.5f));
                    pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(size * 0.5f - d));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        // A very soft violet shadow under a card or a round button (several faint layers, a little lower than the card).
        private void SoftShadow(Transform parent, float x, float y, float w, float h, float radius)
        {
            for (var k = 1; k <= 4; k++)
            {
                var grow = k * 5f;
                var rect = NewRect("Shadow", parent);
                Place(rect, x - grow, y - grow + 10f, w + grow * 2f, h + grow * 2f);
                Rounded(rect, new Color(0.42f, 0.33f, 0.78f, 0.035f), radius + grow, false);
            }
        }

        private void Strand(Transform parent, Vector2 a, Vector2 b)
        {
            var rect = NewRect("Plan line", parent);
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2((a.x + b.x) * 0.5f, -(a.y + b.y) * 0.5f);
            rect.sizeDelta = new Vector2(Vector2.Distance(a, b), 2f);
            rect.localRotation = Quaternion.Euler(0f, 0f, -Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(0.58f, 0.5f, 0.93f, 0.22f);
            image.raycastTarget = false;
        }

        // The light screens: a big pale-violet arc on the right and faint floor-plan lines behind the picture.
        private void DrawLightDecor(RectTransform page)
        {
            if (_circle == null) _circle = MakeCircle();
            var arc = NewRect("Arc", page);
            Place(arc, 905f, -250f, 2110f, 2110f);
            var arcImage = arc.gameObject.AddComponent<Image>();
            arcImage.sprite = _circle;
            arcImage.color = new Color(0.90f, 0.87f, 0.99f, 0.55f);
            arcImage.raycastTarget = false;

            // faint plan drawings, top right and bottom
            Vector2[][] lines =
            {
                new[] { new Vector2(1250f, 250f), new Vector2(1560f, 95f), new Vector2(1790f, 175f), new Vector2(1900f, 230f) },
                new[] { new Vector2(1390f, 285f), new Vector2(1600f, 175f), new Vector2(1720f, 225f) },
                new[] { new Vector2(1620f, 60f), new Vector2(1760f, 120f) },
                new[] { new Vector2(1080f, 880f), new Vector2(1190f, 830f), new Vector2(1340f, 890f), new Vector2(1250f, 940f) },
                new[] { new Vector2(1190f, 830f), new Vector2(1280f, 790f) },
            };
            foreach (var line in lines)
            {
                for (var i = 0; i + 1 < line.Length; i++) Strand(page, line[i], line[i + 1]);
            }
        }

        private void Brand(RectTransform page, float x, float y)
        {
            if (_logo != null)
            {
                var logo = NewRect("Logo", page);
                Place(logo, x, y, 112f, 112f);
                var image = logo.gameObject.AddComponent<Image>();
                image.sprite = _logo;
                image.preserveAspect = true;
                image.raycastTarget = false;
            }

            Label(page, "<color=" + AccentTag + ">V</color>Room", 84f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, x + 140f, y + 6f, 520f, 100f);
        }

        // ---------------------------------------------------------------- the loading, sign-in and start pages

        private void BuildLoading()
        {
            var page = NewPage("Loading");
            _loadingPage = page.gameObject;
            Brand(page, 190f, 110f);
            Label(page, "Завантаження…", 34f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 190f, 300f, 600f, 60f);
        }

        private void BuildLogin()
        {
            var page = NewPage("Login");
            _loginPage = page.gameObject;
            Brand(page, 190f, 110f);
            Label(page, "Вітаємо <color=" + AccentTag + ">знову</color>!", 66f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 190f, 290f, 700f, 110f);
            Label(page, "Увійдіть у свій акаунт, щоб продовжити створення 3D інтер'єрів", 32f, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft, 190f, 410f, 580f, 100f);

            // Google: a white pill with the coloured G
            // the main way in: a violet pill
            _googleButton = MakeButton(page, "Google", 190f, 540f, 580f, 86f, Accent, 43f, () => { if (bootstrap != null) bootstrap.SignInWithGoogle(); });
            _googleLabel = Label(_googleButton.transform, GoogleText, 30f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center, 0f, 14f, 580f, 58f);

            Rule(page, 210f, 666f, 160f);
            Label(page, "або", 24f, Muted, FontStyles.Normal, TextAlignmentOptions.Center, 190f + 250f, 650f, 80f, 36f);
            Rule(page, 590f, 666f, 160f);

            var email = OutlineButton(page, "Email", 190f, 700f, 580f, 86f, "mail", "Увійти за допомогою email", () => OpenEmailModal());
            email.name = "Email";

            _loginStatus = Label(page, "", 24f, Bad, FontStyles.Bold, TextAlignmentOptions.TopLeft, 190f, 800f, 580f, 70f);

            Card(page, 190f, 890f, 580f, 110f, "shield", "Ваші дані в безпеці", "Ми не передаємо вашу інформацію третім особам", false);
            Card(page, _light ? 1254f : 1260f, _light ? 908f : 886f, _light ? 608f : 600f, _light ? 111f : 110f, "vr", "Працюйте у VR", "Зануртесь у свої проєкти з Meta Quest 3", true);
        }

        private void BuildStart()
        {
            var page = NewPage("Start");
            _startPage = page.gameObject;
            Brand(page, 160f, 90f);
            Label(page, "Створюй. Дизайни.\nЖиви у <color=" + AccentTag + ">3D.</color>", 62f, TextC, FontStyles.Bold, TextAlignmentOptions.TopLeft, 160f, 250f, 860f, 170f);
            Label(page, "Кросплатформний 3D-конструктор інтер'єрів для натхнення та реальних проєктів", 30f, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft, 160f, 440f, 640f, 90f);

            string[] icons = { "cube", "vr", "cloud", "bolt" };
            string[] labels = { "Редагуй\nінтер'єри", "Працюй\nу VR", "Зберігай\nу хмарі", "Швидкий\nстарт" };
            for (var i = 0; i < 4; i++)
            {
                if (_light) SoftShadow(page, 160f + i * 152f, 548f, 138f, 136f, 22f);
                var chip = NewRect("Chip " + i, page);
                Place(chip, 160f + i * 152f, 548f, 138f, 136f);
                Rounded(chip, _light ? Panel : PanelHi, 22f);
                var icon = NewRect("Icon", chip);
                Place(icon, 41f, 14f, 56f, 56f);
                var image = icon.gameObject.AddComponent<Image>();
                image.sprite = Icon(icons[i]);
                image.color = Accent;
                image.raycastTarget = false;
                Label(chip, labels[i], 20f, Muted, FontStyles.Normal, TextAlignmentOptions.Top, 0f, 78f, 138f, 56f);
            }

            var create = MakeButton(page, "Create", 160f, 716f, 560f, 78f, Accent, 39f, () => OpenCreateModal());
            Label(create.transform, "+", 52f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center, 60f, 3f, 60f, 70f);
            Label(create.transform, "Створити новий проєкт", 26f, Color.white, FontStyles.Bold, TextAlignmentOptions.Left, 130f, 9f, 380f, 60f);
            create.GetComponentInChildren<TMP_Text>().textWrappingMode = TextWrappingModes.NoWrap;
            var chevron = NewRect("Chevron", create.transform);
            Place(chevron, 500f, 23f, 32f, 32f);
            var chevronImage = chevron.gameObject.AddComponent<Image>();
            chevronImage.sprite = Icon("chevron");
            chevronImage.color = Color.white;
            chevronImage.raycastTarget = false;

            OutlineButton(page, "Templates", 160f, 808f, 560f, 78f, "plan", "Готові проєкти", () => OpenTemplatesModal());
            OutlineButton(page, "Open", 160f, 900f, 560f, 78f, "folder", "Відкрити проєкт", () => OpenProjectsModal());

            // "show on start" check box
            var box = MakeButton(page, "ShowOnStart", 160f, 1000f, 36f, 36f, Accent, 9f, null);
            box.transition = Selectable.Transition.None;
            var boxFill = box.targetGraphic;
            var mark = NewRect("Mark", box.transform);
            Place(mark, 6f, 6f, 24f, 24f);
            var markImage = mark.gameObject.AddComponent<Image>();
            markImage.sprite = Icon("check");
            markImage.color = Color.white;
            markImage.raycastTarget = false;
            void ApplyBox()
            {
                var on = PlayerPrefs.GetInt(ShowStartKey, 0) == 1;
                markImage.enabled = on;
                box.targetGraphic.color = on ? Accent : Line;   // drawn directly, so a click shows at once
            }

            ApplyBox();
            box.onClick.AddListener(() =>
            {
                PlayerPrefs.SetInt(ShowStartKey, PlayerPrefs.GetInt(ShowStartKey, 0) == 1 ? 0 : 1);
                ApplyBox();
            });
            Label(page, "Показувати при запуску", 24f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 212f, 1000f, 420f, 36f);

            Card(page, _light ? 1254f : 1260f, _light ? 908f : 886f, _light ? 608f : 600f, _light ? 111f : 110f, "bulb", "Порада:", "Використовуйте VR для повного занурення у свій простір.", true);
        }

        // ---------------------------------------------------------------- dialogs

        private RectTransform OpenModal(string title, float height, bool quitButton = true, float width = 760f)
        {
            CloseModal();
            _modal = NewRect("Dialog", _root).gameObject;
            var dim = _modal.GetComponent<RectTransform>();
            Stretch(dim);
            var dimImage = _modal.AddComponent<Image>();
            dimImage.color = new Color(0.02f, 0.02f, 0.06f, 0.72f);

            var card = NewRect("Card", dim);
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(width, height);
            card.anchoredPosition = Vector2.zero;
            Rounded(card, Panel, 36f);
            Label(card, title, 44f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 48f, 36f, 664f, 70f);
            _modalStatus = Label(card, "", 24f, Bad, FontStyles.Bold, TextAlignmentOptions.TopLeft, 48f, height - 110f, width - 96f, 60f);
            if (quitButton)
            {
                // the cross of a small dialog only closes that dialog (the program is closed by the cross of the main screen)
                var cross = MakeButton(card, "Quit", width - 64f, 30f, 48f, 48f, PanelHi, 24f, CloseModal);
                var crossIcon = NewRect("Icon", cross.transform);
                Place(crossIcon, 12f, 12f, 24f, 24f);
                var crossImage = crossIcon.gameObject.AddComponent<Image>();
                crossImage.sprite = Icon("close");
                crossImage.color = TextC;
                crossImage.raycastTarget = false;
            }

            return card;
        }

        private void CloseModal()
        {
            if (_modal != null)
            {
                Destroy(_modal);
                _modal = null;
            }

            _emailField = _passwordField = _nameField = null;
        }

        // "Are you sure?" before closing the game.
        private void AskQuit()
        {
            var card = OpenModal("Вийти з VRoom?", 330f, false);
            Label(card, "Ви впевнені, що хочете закрити програму? Усе збережене залишиться.", 26f, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft, 48f, 120f, 664f, 80f);
            var stay = MakeButton(card, "Stay", 48f, 220f, 320f, 76f, PanelHi, 38f, CloseModal);
            Label(stay.transform, "Залишитись", 28f, TextC, FontStyles.Bold, TextAlignmentOptions.Center, 0f, 8f, 320f, 60f);
            var quit = MakeButton(card, "Quit", 392f, 220f, 320f, 76f, Accent, 38f, QuitGame);
            Label(quit.transform, "Так, вийти", 28f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center, 0f, 8f, 320f, 60f);
        }

        private static void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void OpenEmailModal()
        {
            var card = OpenModal("Вхід за допомогою email", 640f);
            Label(card, "Пошта", 22f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 48f, 130f, 300f, 30f);
            _emailField = Field(card, 48f, 164f, 664f, 72f, "name@example.com", false);
            StartCoroutine(FocusLater(_emailField));
            Label(card, "Пароль", 22f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 48f, 256f, 300f, 30f);
            _passwordField = Field(card, 48f, 290f, 664f, 72f, "", true);
            MakeButton(card, "SignIn", 48f, 392f, 320f, 76f, Accent, 38f, () => bootstrap?.SignInWithEmail(_emailField.text, _passwordField.text));
            Label(card.Find("SignIn"), "Увійти", 28f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center, 0f, 8f, 320f, 60f);
            var signUp = OutlineButton(card, "SignUp", 392f, 392f, 320f, 76f, null, "Створити акаунт", () => bootstrap?.SignUpWithEmail(_emailField.text, _passwordField.text));
            signUp.name = "SignUp";
            var forgot = MakeButton(card, "Forgot", 48f, 484f, 320f, 56f, PanelHi, 28f, () => bootstrap?.ResetPassword(_emailField.text));
            Label(forgot.transform, "Забули пароль?", 24f, Muted, FontStyles.Normal, TextAlignmentOptions.Center, 0f, 6f, 320f, 44f);
            var cancel = MakeButton(card, "Cancel", 392f, 484f, 320f, 56f, PanelHi, 28f, CloseModal);
            Label(cancel.transform, "Скасувати", 24f, Muted, FontStyles.Normal, TextAlignmentOptions.Center, 0f, 6f, 320f, 44f);
            _modalStatus.rectTransform.anchoredPosition = new Vector2(48f, -560f);
        }

        // The click that opened a dialog may still take the selection, so the field is focused a moment later.
        private System.Collections.IEnumerator FocusLater(TMP_InputField field)
        {
            yield return null;
            yield return null;
            if (field != null && field.gameObject.activeInHierarchy)
            {
                UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(field.gameObject);
                field.ActivateInputField();
            }
        }

        private void OpenCreateModal()
        {
            var card = OpenModal("Новий проєкт", 440f);
            Label(card, "Назва проєкту", 22f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 48f, 130f, 400f, 30f);
            _nameField = Field(card, 48f, 164f, 664f, 72f, "Моя квартира", false);
            _nameField.onSubmit.AddListener(_ => Create(_nameField.text));
            StartCoroutine(FocusLater(_nameField));
            var create = MakeButton(card, "Create", 48f, 262f, 320f, 76f, Accent, 38f, () => Create(_nameField.text));
            Label(create.transform, "Створити", 28f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center, 0f, 8f, 320f, 60f);
            var cancel = MakeButton(card, "Cancel", 392f, 262f, 320f, 76f, PanelHi, 38f, CloseModal);
            Label(cancel.transform, "Скасувати", 28f, TextC, FontStyles.Bold, TextAlignmentOptions.Center, 0f, 8f, 320f, 60f);
            _modalStatus.rectTransform.anchoredPosition = new Vector2(48f, -360f);
        }

        private void OpenProjectsModal()
        {
            // the account's projects plus the ones saved on this computer (e.g. "Моя квартира"), without repeats
            var names = new List<string>();
            foreach (var local in ApartmentWallBuilder.SavedProjectNames()) if (!names.Contains(local)) names.Add(local);
            if (_store != null) foreach (var info in _store.Items) if (!names.Contains(info.name)) names.Add(info.name);
            var items = names;
            var shown = Mathf.Min(items.Count, 6);
            var height = 480f + Mathf.Max(1, shown) * 84f;
            var card = OpenModal("Відкрити проєкт", height);
            if (items.Count == 0)
            {
                Label(card, _loadingProjects ? "Завантажуємо проєкти…" : "Проєктів ще немає. Створіть перший.", 28f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 48f, 130f, 664f, 60f);
            }

            for (var i = 0; i < shown; i++)
            {
                var projectName = items[items.Count - 1 - i];   // newest first
                var row = MakeButton(card, "Project " + i, 48f, 130f + i * 84f, 664f, 72f, PanelHi, 24f, () => { _startProjectName = projectName; _startBlank = false; EnterApartment(); });
                Label(row.transform, projectName, 28f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 28f, 8f, 600f, 56f);
            }

            var y = 130f + Mathf.Max(1, shown) * 84f + 20f;
            Label(card, "Або відкрийте проєкт іншої людини за його ID", 22f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 48f, y, 664f, 32f);
            var idField = Field(card, 48f, y + 40f, 480f, 64f, "ID проєкту", false);
            idField.characterLimit = 300;   // a link with the id fits too
            idField.onSubmit.AddListener(_ => OpenById(idField.text));
            var openId = MakeButton(card, "Open by id", 544f, y + 40f, 168f, 64f, PanelHi, 32f, () => OpenById(idField.text));
            Label(openId.transform, "Відкрити", 24f, TextC, FontStyles.Bold, TextAlignmentOptions.Center, 0f, 8f, 168f, 48f);
            y += 130f;
            var skip = MakeButton(card, "Skip", 48f, y, 400f, 64f, Accent, 32f, () => { _startProjectName = null; _startBlank = true; EnterApartment(); });
            Label(skip.transform, "Продовжити без проєкту", 24f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center, 0f, 8f, 400f, 48f);
            var cancel = MakeButton(card, "Cancel", 472f, y, 240f, 64f, PanelHi, 32f, CloseModal);
            Label(cancel.transform, "Закрити", 24f, TextC, FontStyles.Bold, TextAlignmentOptions.Center, 0f, 8f, 240f, 48f);
            _modalStatus.rectTransform.anchoredPosition = new Vector2(48f, -(height - 80f));
        }

        // The ready projects: everybody may take one, and it opens as a copy of their own.
        private void OpenTemplatesModal()
        {
            const float cardW = 340f, cardH = 390f, gap = 20f;
            const int columns = 3;
            var items = ProjectTemplates.Items;
            var shown = Mathf.Min(items.Count, ProjectTemplates.MaxShown);
            var rows = (shown + columns - 1) / columns;
            var height = 254f + rows * (cardH + gap);
            var card = OpenModal("Готові проєкти", height, true, 96f + columns * cardW + (columns - 1) * gap);
            Label(card, "Виберіть квартиру з меблями: відкриється ваша копія, і в ній можна змінити все.", 24f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 48f, 106f, 1060f, 36f);
            for (var i = 0; i < shown; i++)
            {
                var item = items[i];
                var tile = MakeButton(card, "Template " + i, 48f + i % columns * (cardW + gap), 166f + i / columns * (cardH + gap), cardW, cardH, PanelHi, 24f,
                    () => OpenFound("Відкриваємо «" + item.title + "»…", () => ProjectTemplates.FindAsync(item), item.title));
                var frame = NewRect("Picture", tile.transform);
                Place(frame, 12f, 12f, cardW - 24f, (cardW - 24f) / 1.2f);   // the pictures are 720 x 600
                Rounded(frame, Hex("ECEFF6"), 16f, false);
                frame.gameObject.AddComponent<Mask>();
                ShowPicture(frame, item);
                Label(tile.transform, item.title, 27f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 18f, 284f, cardW - 36f, 38f);
                Label(tile.transform, item.about, 20f, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft, 18f, 324f, cardW - 36f, 54f);
            }

            _modalStatus.rectTransform.anchoredPosition = new Vector2(48f, -(height - 74f));
            RefreshTemplates(_modal);
        }

        // The list of the website may have more templates than this version knows.
        private async void RefreshTemplates(GameObject modal)
        {
            if (await ProjectTemplates.RefreshAsync() && modal != null && modal == _modal && !_opening) OpenTemplatesModal();
        }

        private async void ShowPicture(RectTransform frame, ProjectTemplates.Item item)
        {
            var texture = await ProjectTemplates.PictureAsync(item);
            if (texture == null || frame == null) return;
            var rect = NewRect("Image", frame);
            Stretch(rect);
            var image = rect.gameObject.AddComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
        }

        private bool _opening;

        // Another person gave the id of their project: it opens here as a copy.
        private void OpenById(string text) => OpenFound("Шукаємо проєкт…", () => ApartmentWallBuilder.FindSharedAsync(text), null);

        private async void OpenFound(string wait, Func<System.Threading.Tasks.Task<(RemoteProject, string)>> find, string copyName)
        {
            if (_opening || _modalStatus == null) return;
            _opening = true;
            var status = _modalStatus;
            status.color = Muted;
            status.text = wait;
            var (project, problem) = await find();
            _opening = false;
            if (this == null || status == null || _entered) return;   // the window was closed meanwhile
            if (problem != null)
            {
                status.color = Bad;
                status.text = problem;
                return;
            }

            _startShared = project;
            _startCopyName = copyName;
            _startProjectName = null;
            _startBlank = false;
            EnterApartment();
        }

        // ---------------------------------------------------------------- UI building blocks (positions are from the top left, in 1920 x 1080)

        private static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString("#" + hex, out var color);
            return color;
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void Place(RectTransform rect, float x, float y, float w, float h)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
        }

        private Image Rounded(RectTransform rect, Color color, float radius, bool raycast = true)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = _round;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 24f / Mathf.Max(4f, radius);
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        private TMP_Text Label(Transform parent, string text, float size, Color color, FontStyles style, TextAlignmentOptions align, float x, float y, float w, float h)
        {
            var rect = NewRect("Text", parent);
            Place(rect, x, y, w, h);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = font;
            label.text = text;
            label.fontSize = size;
            label.fontStyle = style;
            label.color = color;
            label.alignment = align;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Overflow;
            label.raycastTarget = false;
            return label;
        }

        private Button MakeButton(Transform parent, string name, float x, float y, float w, float h, Color fill, float radius, Action click)
        {
            var rect = NewRect(name, parent);
            Place(rect, x, y, w, h);
            var image = Rounded(rect, Color.white, radius);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = fill;
            colors.highlightedColor = Color.Lerp(fill, Color.white, 0.12f);
            colors.selectedColor = fill;
            colors.pressedColor = Color.Lerp(fill, Color.black, 0.25f);
            colors.disabledColor = Color.Lerp(fill, Bg, 0.5f);
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            if (click != null)
            {
                button.onClick.AddListener(() => click());
            }

            return button;
        }

        // A button with only a violet-grey outline.
        private Button OutlineButton(Transform parent, string name, float x, float y, float w, float h, string icon, string label, Action click)
        {
            var button = MakeButton(parent, name, x, y, w, h, Line, h * 0.5f, click);
            var inner = NewRect("Inner", button.transform);
            Place(inner, 2f, 2f, w - 4f, h - 4f);
            Rounded(inner, _light ? Panel : Bg, h * 0.5f - 2f, false);
            var text = Label(button.transform, label, 28f, TextC, FontStyles.Normal, TextAlignmentOptions.Center, 0f, (h - 44f) * 0.5f, w, 44f);
            if (icon != null)
            {
                // the icon and the words form one group in the middle of the button
                const float iconSize = 36f, gap = 14f;
                float textWidth = text.GetPreferredValues(label).x;
                float left = (w - (iconSize + gap + textWidth)) * 0.5f;
                Place(text.rectTransform, left + iconSize + gap, (h - 44f) * 0.5f, textWidth + 8f, 44f);
                text.alignment = TextAlignmentOptions.Left;
                var iconRect = NewRect("Icon", button.transform);
                Place(iconRect, left, h * 0.5f - 18f, iconSize, iconSize);
                var image = iconRect.gameObject.AddComponent<Image>();
                image.sprite = Icon(icon);
                image.color = TextC;
                image.raycastTarget = false;
            }

            return button;
        }

        private void Rule(Transform parent, float x, float y, float w)
        {
            var rect = NewRect("Rule", parent);
            Place(rect, x, y, w, 2f);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = Line;
            image.raycastTarget = false;
        }

        // A small info card with an icon, a bold line and a muted one.
        private void Card(Transform parent, float x, float y, float w, float h, string icon, string title, string body, bool accentTitle)
        {
            if (_light) SoftShadow(parent, x, y, w, h, 28f);
            var rect = NewRect("Card " + title, parent);
            Place(rect, x, y, w, h);
            Rounded(rect, _light ? new Color(1f, 1f, 1f, 0.96f) : new Color(0.08f, 0.075f, 0.14f, 0.92f), 28f, false);
            var iconRect = NewRect("Icon", rect);
            Place(iconRect, 26f, h * 0.5f - 28f, 56f, 56f);
            var image = iconRect.gameObject.AddComponent<Image>();
            image.sprite = Icon(icon);
            image.color = Accent;
            image.raycastTarget = false;
            Label(rect, title, 26f, accentTitle ? Accent : TextC, FontStyles.Bold, TextAlignmentOptions.Left, 104f, 18f, w - 130f, 36f);
            Label(rect, body, 20f, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft, 104f, 56f, w - 130f, 50f);
        }

        private TMP_InputField Field(Transform parent, float x, float y, float w, float h, string hint, bool password)
        {
            var rect = NewRect("Field", parent);
            Place(rect, x, y, w, h);
            var image = Rounded(rect, PanelHi, 24f);
            var area = NewRect("Text Area", rect);
            Stretch(area);
            area.offsetMin = new Vector2(24f, 6f);
            area.offsetMax = new Vector2(-24f, -6f);
            area.gameObject.AddComponent<RectMask2D>();

            var placeholder = Label(area, hint, 28f, new Color(Muted.r, Muted.g, Muted.b, 0.6f), FontStyles.Italic, TextAlignmentOptions.Left, 0f, 0f, 0f, 0f);
            var text = Label(area, "", 30f, TextC, FontStyles.Normal, TextAlignmentOptions.Left, 0f, 0f, 0f, 0f);
            foreach (var t in new[] { placeholder, text })
            {
                Stretch(t.rectTransform);
                t.overflowMode = TextOverflowModes.Masking;
                t.textWrappingMode = TextWrappingModes.NoWrap;
            }

            var input = rect.gameObject.AddComponent<TMP_InputField>();
            input.targetGraphic = image;

            FieldCaret.Attach(input, area, text, h * 0.55f, TextC);   // our own blinking bar after the last letter
            input.textViewport = area;
            input.textComponent = text;
            input.placeholder = placeholder;
            input.fontAsset = font;
            input.pointSize = 30f;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.contentType = password ? TMP_InputField.ContentType.Password : TMP_InputField.ContentType.Standard;
            input.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.4f);
            return input;
        }

        // ---------------------------------------------------------------- pictures

        private static Sprite LoadSprite(string resource)
        {
            var asset = Resources.Load<TextAsset>(resource);
            if (asset == null)
            {
                return null;
            }

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            if (!texture.LoadImage(asset.bytes))
            {
                return null;
            }

            if (resource == "vroom-logo") EditorShell.RemoveBlackBackground(texture);   // no black square round the logo
            return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite MakeRounded(int radius)
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = Mathf.Max(Mathf.Abs(x + 0.5f - size * 0.5f) - (size * 0.5f - radius), 0f);
                    var dy = Mathf.Max(Mathf.Abs(y + 0.5f - size * 0.5f) - (size * 0.5f - radius), 0f);
                    var alpha = Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }

        private static Sprite MakeGlow()
        {
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var d = Vector2.Distance(new Vector2(x, y), new Vector2(size * 0.5f, size * 0.5f)) / (size * 0.5f);
                    var a = Mathf.Clamp01(1f - d);
                    a *= a;
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        // Simple line icons (white, tinted by the Image), drawn from polylines on a 96 x 96 grid.
        private Sprite Icon(string name)
        {
            if (_icons.TryGetValue(name, out var cached))
            {
                return cached;
            }

            var lines = new List<Vector2[]>();
            Vector2 P(float x, float y) => new Vector2(x, y);
            Vector2[] Arc(float cx, float cy, float r, float a0, float a1)
            {
                var pts = new Vector2[17];
                for (var i = 0; i < pts.Length; i++)
                {
                    var a = Mathf.Deg2Rad * Mathf.Lerp(a0, a1, i / 16f);
                    pts[i] = P(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r);
                }

                return pts;
            }

            switch (name)
            {
                case "close":
                    lines.Add(new[] { P(20, 20), P(76, 76) });
                    lines.Add(new[] { P(76, 20), P(20, 76) });
                    break;
                case "check":
                    lines.Add(new[] { P(18, 50), P(40, 28), P(78, 72) });
                    break;
                case "chevron":
                    lines.Add(new[] { P(34, 18), P(64, 48), P(34, 78) });
                    break;
                case "shield":
                    lines.Add(new[] { P(48, 88), P(16, 76), P(16, 48), P(48, 8), P(80, 48), P(80, 76), P(48, 88) });
                    lines.Add(new[] { P(34, 50), P(46, 38), P(64, 62) });
                    break;
                case "mail":
                    lines.Add(new[] { P(10, 24), P(86, 24), P(86, 72), P(10, 72), P(10, 24) });
                    lines.Add(new[] { P(10, 72), P(48, 44), P(86, 72) });
                    break;
                case "vr":
                    lines.Add(new[] { P(8, 32), P(88, 32), P(88, 66), P(62, 66), P(54, 54), P(42, 54), P(34, 66), P(8, 66), P(8, 32) });
                    lines.Add(Arc(26, 50, 7, 0, 360));
                    lines.Add(Arc(70, 50, 7, 0, 360));
                    break;
                case "cube":
                    {
                        var hex = new Vector2[7];
                        for (var i = 0; i <= 6; i++)
                        {
                            var a = Mathf.Deg2Rad * (30f + 60f * i);
                            hex[i] = P(48 + Mathf.Cos(a) * 38f, 48 + Mathf.Sin(a) * 38f);
                        }

                        lines.Add(hex);
                        lines.Add(new[] { P(48, 48), hex[1] });
                        lines.Add(new[] { P(48, 48), hex[3] });
                        lines.Add(new[] { P(48, 48), hex[5] });
                        break;
                    }
                case "cloud":
                    lines.Add(Arc(34, 44, 16, 90, 270));
                    lines.Add(Arc(48, 54, 24, 160, 20));
                    lines.Add(new[] { P(34, 28), P(70, 28) });
                    lines.Add(Arc(66, 46, 18, -90, 90));
                    break;
                case "bolt":
                    lines.Add(new[] { P(56, 90), P(24, 48), P(46, 48), P(38, 6), P(72, 54), P(50, 54), P(56, 90) });
                    break;
                case "plan":
                    lines.Add(new[] { P(10, 14), P(10, 82), P(86, 82), P(86, 14), P(10, 14) });
                    lines.Add(new[] { P(10, 46), P(34, 46) });
                    lines.Add(new[] { P(52, 82), P(52, 46), P(68, 46) });
                    lines.Add(new[] { P(52, 14), P(52, 28) });
                    break;
                case "folder":
                    lines.Add(new[] { P(8, 20), P(8, 76), P(38, 76), P(46, 64), P(88, 64), P(88, 20), P(8, 20) });
                    break;
                case "bulb":
                    lines.Add(Arc(48, 58, 24, 140, 400));
                    lines.Add(new[] { P(38, 34), P(58, 34) });
                    lines.Add(new[] { P(40, 26), P(56, 26) });
                    break;
            }

            const int n = 96;
            const float half = 3.2f;
            var pixels = new Color32[n * n];
            for (var y = 0; y < n; y++)
            {
                for (var x = 0; x < n; x++)
                {
                    var best = float.MaxValue;
                    var p = P(x + 0.5f, y + 0.5f);
                    foreach (var poly in lines)
                    {
                        for (var i = 0; i + 1 < poly.Length; i++)
                        {
                            best = Mathf.Min(best, SegmentDistance(p, poly[i], poly[i + 1]));
                        }
                    }

                    pixels[y * n + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(half + 0.7f - best));
                }
            }

            var texture = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply();
            var sprite = Sprite.Create(texture, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            _icons[name] = sprite;
            return sprite;
        }

        private static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var len2 = ab.sqrMagnitude;
            var t = len2 < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
            return Vector2.Distance(p, a + ab * t);
        }
    }
}
