using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VRoom
{
    /// <summary>
    /// The editor screen: a dark top bar (logo, tabs, undo, save), a rail and a panel on the left (projects, walls,
    /// objects, view), the 3D view in the middle with a toolbar above it, the properties of the selected wall on the
    /// right and a bar with the project's numbers at the bottom. It is built here from code with uGUI and drives the
    /// <see cref="ApartmentWallBuilder"/> through its public API; the camera is squeezed into the middle area.
    /// </summary>
    public class EditorShell : MonoBehaviour
    {
        // sizes in reference pixels (the canvas scales from 1920 x 1080)
        const float TopH = 88f, BottomH = 70f, RailW = 120f, LeftW = 360f, RightW = 0f, ToolbarH = 0f;

        // the colours follow the theme (light by default); see ApplyColors
        static Color Bg, Panel, PanelHi, Line, Accent, AccentDim, TextC, Muted, Good, Bad, AvatarBg;
        const string ThemeKey = "VRoomLightTheme";
        static bool _light = true;

        static void ApplyColors(bool light)
        {
            _light = light;
            Accent = Hex(light ? "7C4DF0" : "9269EF");
            if (light)
            {
                Bg = Hex("F3F1FA"); Panel = Hex("FFFFFF"); PanelHi = Hex("E9E5F6"); Line = Hex("D9D3EC");
                AccentDim = Hex("E3DAFF"); TextC = Hex("1E1B33"); Muted = Hex("6B6585");
                Good = Hex("1E9E66"); Bad = Hex("D64545"); AvatarBg = Hex("DCD4F7");
            }
            else
            {
                Bg = Hex("0B0B18"); Panel = Hex("151422"); PanelHi = Hex("1F1D33"); Line = Hex("2C2A45");
                AccentDim = Hex("2A2254"); TextC = Hex("F3F1FF"); Muted = Hex("A19CB8");
                Good = Hex("66D19E"); Bad = Hex("FF7B7B"); AvatarBg = Hex("3B3664");
            }
        }

        enum Page { ViewSimple, ViewTech, ViewEmpty, EditFurniture, EditTech, EditWalls }

        ApartmentWallBuilder _b;
        TMP_FontAsset _font;
        Canvas _canvas;
        Sprite _round, _logo;
        readonly Dictionary<string, Sprite> _icons = new Dictionary<string, Sprite>();

        RectTransform _leftBody, _rightBody;
        TMP_Text _toast, _bottomName, _bottomSub, _bottomArea, _bottomWalls, _bottomUpdated;
        Button _undoButton, _redoButton;
        readonly List<Button> _tabButtons = new List<Button>();
        readonly List<Button> _railButtons = new List<Button>();
        readonly List<Button> _toolbarButtons = new List<Button>();

        Page _page = Page.EditWalls;
        int _tab = 1;
        int _lastVersion = -1;
        string _lastMessage = "";
        string _rightSignature = "";
        float _toastUntil;
        DateTime _updated = DateTime.Now;
        int _confirmDelete = -1;
        string _newProjectName = "";

        // the wall fields of the Room page are kept between refreshes, so typing is not interrupted
        string _wallWidth = "6", _wallHeight = "2.7", _wallAngle = "90";
        TMP_Text _roomStatus;
        Button _buildButton;

        // two modes, three pages each: viewing (simple / technical infrastructure / empty) and editing (furniture / technical infrastructure / walls)
        static readonly string[] TabNames = { "Перегляд", "Редагування" };
        static readonly string[] TabIcons = { "eye", "pencil" };
        static readonly Page[][] RailPages =
        {
            new[] { Page.ViewSimple, Page.ViewTech, Page.ViewEmpty },
            new[] { Page.EditFurniture, Page.EditTech, Page.EditWalls },
        };
        static readonly string[][] RailNames =
        {
            new[] { "Простий", "Інфра-структура", "Порожній" },
            new[] { "Меблі", "Інфра-структура", "Стіни" },
        };
        static readonly string[][] RailIcons =
        {
            new[] { "cube", "gear", "room" },
            new[] { "cube", "gear", "room" },
        };
        static readonly string[] UtilityNames = { "Електрика", "Сантехніка", "ОВК: опалення, вентиляція", "Газ", "Слабкострумові мережі" };

        // Makes the near-black area that touches the picture's edges transparent (a flood fill from the edges, so dark parts of the logo itself stay).
        internal static void RemoveBlackBackground(Texture2D texture)
        {
            var px = texture.GetPixels32();
            int w = texture.width, h = texture.height;
            var seen = new bool[px.Length];
            var stack = new Stack<int>();

            void Push(int x, int y)
            {
                if (x < 0 || y < 0 || x >= w || y >= h) return;
                int i = y * w + x;
                if (seen[i] || Mathf.Max(px[i].r, Mathf.Max(px[i].g, px[i].b)) >= 50) return;
                seen[i] = true;
                stack.Push(i);
            }

            for (int x = 0; x < w; x++) { Push(x, 0); Push(x, h - 1); }
            for (int y = 0; y < h; y++) { Push(0, y); Push(w - 1, y); }
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                px[i] = new Color32(0, 0, 0, 0);
                int cx = i % w, cy = i / w;
                Push(cx + 1, cy); Push(cx - 1, cy); Push(cx, cy + 1); Push(cx, cy - 1);
            }

            texture.SetPixels32(px);
            texture.Apply();
        }

        static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString("#" + hex, out var c);
            return c;
        }

        // ---------------------------------------------------------------- start

        public void Init(ApartmentWallBuilder builder, TMP_FontAsset font)
        {
            _b = builder;
            _font = font;
            _b.UseShell = true;
            _b.PointerOverUi = () => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            _b.TypingInField = () =>
            {
                var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                var input = selected != null ? selected.GetComponent<TMP_InputField>() : null;
                return input != null && input.isFocused;
            };

            _round = MakeRounded(24);
            var logoAsset = Resources.Load<TextAsset>("vroom-logo");
            if (logoAsset != null)
            {
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (texture.LoadImage(logoAsset.bytes))
                {
                    RemoveBlackBackground(texture);   // the picture has a black square around it, which shows on the light theme
                    _logo = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
                }
            }

            ApplyColors(PlayerPrefs.GetInt(ThemeKey, 1) == 1);   // light unless the player chose dark
            _b.ApplyBackdrop(_light);
            BuildUi();
        }

        // Builds the whole editor screen; called again when the theme changes.
        void BuildUi()
        {
            BuildCanvas();
            BuildTopBar();
            BuildRail();
            var left = _leftPanel = MakePanel("Left Panel", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(RailW, BottomH), new Vector2(RailW + LeftW, -TopH));
            _leftBody = Stack(left, "Left Body", 14f, new RectOffset(24, 24, 24, 24));
            Stretch(_leftBody);
            var right = MakePanel("Right Panel", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-RightW, BottomH), new Vector2(0f, -TopH));
            right.gameObject.SetActive(false);   // the properties panel is removed
            _rightBody = Stack(right, "Right Body", 14f, new RectOffset(24, 24, 24, 24));
            Stretch(_rightBody);
            BuildToolbar();
            BuildBottomBar();
            BuildToast();
            ShowPage(_page);
            RefreshAll();
        }

        void SetTheme(bool light)
        {
            if (_light == light) return;
            PlayerPrefs.SetInt(ThemeKey, light ? 1 : 0);
            PlayerPrefs.Save();
            ApplyColors(light);
            _b.ApplyBackdrop(light);

            // every colour was baked in when the screen was built, so the screen is built again
            if (_canvas != null) Destroy(_canvas.gameObject);
            _tabButtons.Clear();
            _railButtons.Clear();
            _toolbarButtons.Clear();
            _confirmDialog = _quitDialog = null;
            _furnMenu = null;
            _roomWindow = null;
            _roomWindowSignature = "";
            _furnMenuSignature = "";
            _b.HideGuiOverlay = false;
            // nothing but the colours changes: the side panel, the page and the open menu stay as they were
            bool menuWasOpen = _accountMenu != null;
            _accountMenu = null;
            BuildUi();
            ApplySide();   // the new panels start visible, so fold them again if they were folded
            if (menuWasOpen) ToggleAccountMenu();
        }

        void Update()
        {
            if (_b == null) return;
            UpdateViewport();

            if (!_firstPageChosen && Time.frameCount > 4)
            {
                _firstPageChosen = true;
                if (StartBlank) _b.CreateDraftProject();   // "continue without a project"
                else if (!string.IsNullOrEmpty(StartProjectName)) _b.OpenOrCreateProject(StartProjectName);   // a project picked or created on the start screen
                else if (!_b.Ready)
                {
                    if (_b.ProjectCount > 0) _b.OpenProjectAt(_b.ProjectCount - 1);
                    else _b.CreateDraftProject();
                }
            }

            if (_b.Version != _lastVersion)
            {
                _lastVersion = _b.Version;
                _updated = DateTime.Now;
                RefreshAll();
            }

            UpdateFurnitureMenu();
            UpdateRoomMenu();

            // a closed contour opens the interior stage; a changed tool or selection rebuilds the walls panel
            if (_b.Ready)
            {
                if (_b.Closed != _wasClosed)
                {
                    _wasClosed = _b.Closed;
                    _outerEdit = false;
                }

                string stage = _b.ActiveTool + "|" + _b.SelectionSignature + "|" + InnerStage + "|" + _b.Closed + "|" + _b.RoomSignature;
                if (stage != _stageSignature)
                {
                    _stageSignature = stage;
                    if (_page == Page.EditWalls) BuildLeft();
                }
            }

            if (_b.Message != _lastMessage)
            {
                _lastMessage = _b.Message;
                if (_lastMessage != "")
                {
                    _toast.text = _lastMessage;
                    _toast.color = _b.MessageIsError ? Bad : Good;
                    _toastUntil = Time.unscaledTime + 6f;
                }

                if (_roomStatus != null) _roomStatus.text = _lastMessage;
            }

            // the right panel is rebuilt at most a few times a second (corners may be dragged at 60 fps)
            if (Time.unscaledTime - _rightBuiltAt > 0.12f)
            {
                _rightBuiltAt = Time.unscaledTime;
                // properties panel removed
            }

            _toast.transform.parent.gameObject.SetActive(Time.unscaledTime < _toastUntil);
            if (_undoButton != null) _undoButton.interactable = _b.CanUndo;
            if (_redoButton != null) _redoButton.interactable = _b.CanRedo;
        }

        /// <summary>The name typed in "new project" on the start screen: that project is created when the editor opens.</summary>
        public string StartProjectName { get; set; }
        public bool StartBlank { get; set; }   // open an empty unsaved project

        bool _firstPageChosen;
        float _rightBuiltAt;

        void OnDestroy()
        {
            if (_b != null) _b.UseShell = false;
        }

        // The 3D view fills what is left between the bars and the panels.
        void UpdateViewport()
        {
            var cam = Camera.main;
            if (cam == null || _canvas == null) return;
            float k = _canvas.scaleFactor;
            float x0 = SideWidth * k / Screen.width;
            float x1 = 1f - RightW * k / Screen.width;
            float y0 = BottomH * k / Screen.height;
            float y1 = 1f - (TopH + ToolbarH) * k / Screen.height;
            var r = new Rect(x0, y0, Mathf.Max(0.05f, x1 - x0), Mathf.Max(0.05f, y1 - y0));
            if (cam.rect != r) cam.rect = r;
        }

        // ---------------------------------------------------------------- building blocks

        void BuildCanvas()
        {
            var go = new GameObject("Editor UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            _canvas = go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 20;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
        }

        Transform Root => _canvas.transform;

        static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = Vector2.zero;
            r.offsetMax = Vector2.zero;
        }

        RectTransform MakeRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = go.GetComponent<RectTransform>();
            r.anchorMin = anchorMin;
            r.anchorMax = anchorMax;
            r.offsetMin = offsetMin;
            r.offsetMax = offsetMax;
            return r;
        }

        Image Fill(RectTransform r, Color color, bool rounded, bool raycast = true)
        {
            var image = r.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            if (rounded)
            {
                image.sprite = _round;
                image.type = Image.Type.Sliced;
            }

            return image;
        }

        RectTransform MakePanel(string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var background = MakeRect(name + " Background", Root, anchorMin, anchorMax, offsetMin, offsetMax);
            Fill(background, Bg, false);
            var panel = MakeRect(name, background, Vector2.zero, Vector2.one, new Vector2(10f, 10f), new Vector2(-10f, -10f));
            Fill(panel, Panel, true);
            return panel;
        }

        RectTransform Stack(Transform parent, string name, float spacing, RectOffset padding)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup));
            go.transform.SetParent(parent, false);
            var layout = go.GetComponent<VerticalLayoutGroup>();
            layout.spacing = spacing;
            layout.padding = padding;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.UpperLeft;
            return go.GetComponent<RectTransform>();
        }

        RectTransform Row(Transform parent, float height, float spacing = 10f)
        {
            var go = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var layout = go.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = spacing;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = true;
            go.GetComponent<LayoutElement>().preferredHeight = height;
            return go.GetComponent<RectTransform>();
        }

        TMP_Text Text(Transform parent, string text, float size, Color color, FontStyles style = FontStyles.Normal, TextAlignmentOptions align = TextAlignmentOptions.Left, float height = -1f)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<TextMeshProUGUI>();
            t.font = _font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.fontStyle = style;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            if (height > 0f)
            {
                var le = go.AddComponent<LayoutElement>();
                le.preferredHeight = height;
                le.minHeight = height;
            }

            return t;
        }

        Button Btn(Transform parent, string text, float height, Color fill, Color textColor, Action onClick, float size = 24f, FontStyles style = FontStyles.Bold)
        {
            var go = new GameObject("Button " + text, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = _round;
            image.type = Image.Type.Sliced;
            image.color = Color.white;
            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = fill;
            colors.highlightedColor = Color.Lerp(fill, Color.white, 0.12f);
            colors.selectedColor = fill;   // after a click Unity paints the button "selected" (near white) unless told otherwise
            colors.pressedColor = Color.Lerp(fill, Color.black, 0.25f);
            colors.disabledColor = Color.Lerp(fill, Bg, 0.55f);
            colors.fadeDuration = 0.06f;
            button.colors = colors;
            if (onClick != null) button.onClick.AddListener(() => onClick());
            go.GetComponent<LayoutElement>().preferredHeight = height;
            var label = Text(go.transform, text, size, textColor, style, TextAlignmentOptions.Center);
            Stretch(label.rectTransform);
            return button;
        }

        TMP_InputField Field(Transform parent, string placeholder, string value, float height, Action<string> onChange)
        {
            var go = new GameObject("Field", typeof(RectTransform), typeof(Image), typeof(TMP_InputField), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = _round;
            image.type = Image.Type.Sliced;
            image.color = PanelHi;
            go.GetComponent<LayoutElement>().preferredHeight = height;

            var area = MakeRect("Text Area", go.transform, Vector2.zero, Vector2.one, new Vector2(16f, 6f), new Vector2(-16f, -6f));
            area.gameObject.AddComponent<RectMask2D>();
            var hint = Text(area, placeholder, 24f, Muted, FontStyles.Italic);
            var text = Text(area, value, 26f, TextC);
            foreach (var t in new[] { hint, text })
            {
                Stretch(t.rectTransform);
                t.overflowMode = TextOverflowModes.Masking;
                t.textWrappingMode = TextWrappingModes.NoWrap;
                t.alignment = TextAlignmentOptions.Left;
            }

            var field = go.GetComponent<TMP_InputField>();
            field.textViewport = area;
            field.textComponent = text;
            field.placeholder = hint;
            field.fontAsset = _font;
            field.pointSize = 26f;
            field.lineType = TMP_InputField.LineType.SingleLine;
            FieldCaret.Attach(field, area, text, height * 0.55f, TextC);   // a visible blinking cursor
            field.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.35f);
            field.text = value;
            if (onChange != null) field.onValueChanged.AddListener(v => onChange(v));
            return field;
        }

        void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) Destroy(t.GetChild(i).gameObject);
        }

        void Spacer(Transform parent, float height)
        {
            var go = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = height;
        }

        // ---------------------------------------------------------------- top bar, rail, toolbar, bottom bar

        void BuildTopBar()
        {
            var bar = MakeRect("Top Bar", Root, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -TopH), Vector2.zero);
            Fill(bar, Bg, false);
            _topBar = bar;
            var line = MakeRect("Line", bar, new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 2f));
            Fill(line, Line, false, false);

            if (_logo != null)
            {
                var logo = MakeRect("Logo", bar, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(26f, -30f), new Vector2(86f, 30f));
                var img = logo.gameObject.AddComponent<Image>();
                img.sprite = _logo;
                img.preserveAspect = true;
                img.raycastTarget = false;
            }

            var title = Text(bar, "VRoom", 40f, TextC, FontStyles.Bold, TextAlignmentOptions.Left);
            title.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            title.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            title.rectTransform.pivot = new Vector2(0f, 0.5f);
            title.rectTransform.anchoredPosition = new Vector2(100f, 0f);
            title.rectTransform.sizeDelta = new Vector2(200f, 60f);

            var tabs = MakeRect("Tabs", bar, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(330f, -30f), new Vector2(330f + TabNames.Length * 90f + (TabNames.Length - 1) * 12f, 30f));
            var layout = tabs.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 12f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = true;
            for (int i = 0; i < TabNames.Length; i++)
            {
                int index = i;
                _tabButtons.Add(IconButton(tabs, TabIcons[i], 60f, PanelHi, Muted, () => OnTab(index)));
            }

            // right side: undo and save, and the account circle
            var right = MakeRect("Right", bar, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-640f, -30f), new Vector2(-24f, 30f));
            var rl = right.gameObject.AddComponent<HorizontalLayoutGroup>();
            rl.spacing = 14f;
            rl.childAlignment = TextAnchor.MiddleRight;
            rl.childControlWidth = false;
            rl.childControlHeight = false;
            rl.childForceExpandWidth = false;
            rl.childForceExpandHeight = false;
            // no Save button: every change is saved at once
            _undoButton = IconButton(right, "back", 60f, PanelHi, TextC, () => _b.UiUndo());
            _redoButton = IconButton(right, "forward", 60f, PanelHi, TextC, () => _b.UiRedo());
            SideButton(right, "Переглянути у VR", 300f, Accent, Color.white, () => ShowToast("Перегляд у VR буде наступним етапом."));
            var avatar = MakeRect("Avatar", right, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            avatar.sizeDelta = new Vector2(60f, 60f);
            Fill(avatar, AvatarBg, true, true);
            var avatarButton = avatar.gameObject.AddComponent<Button>();
            avatarButton.targetGraphic = avatar.GetComponent<Image>();
            var avatarColors = avatarButton.colors;
            avatarColors.highlightedColor = new Color(1.2f, 1.2f, 1.2f);
            avatarColors.selectedColor = Color.white;
            avatarButton.colors = avatarColors;
            avatarButton.onClick.AddListener(ToggleAccountMenu);
            _avatarLetter = Text(avatar, "", 30f, TextC, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(_avatarLetter.rectTransform);
            var person = MakeRect("Person", avatar, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-20f, -20f), new Vector2(20f, 20f));
            _avatarPerson = person.gameObject.AddComponent<Image>();
            _avatarPerson.sprite = Icon("user");
            _avatarPerson.color = TextC;
            _avatarPerson.raycastTarget = false;
            RefreshAvatar();
            LoadUserName();
        }

        TMP_Text _avatarLetter;
        Image _avatarPerson;
        string _userName = "", _userEmail = "";

        /// <summary>Set by the start screens: sign out, and delete the account (null result = done, else a message).</summary>
        public Action OnSignOut;
        public Func<System.Threading.Tasks.Task<string>> OnDeleteAccount;

        // First letter of the signed-in name (or email); a little person for a guest.
        void RefreshAvatar()
        {
            if (_avatarLetter == null) return;
            bool has = !string.IsNullOrEmpty(_userName);
            _avatarLetter.text = has ? _userName.Substring(0, 1).ToUpperInvariant() : "";
            _avatarPerson.gameObject.SetActive(!has);
        }

        [Serializable] class LookupUser { public string displayName; public string email; }
        [Serializable] class LookupReply { public LookupUser[] users; }

        async void LoadUserName()
        {
            try
            {
                var fb = ITKamianets.Engine.Firebase.EngineFirebase.Current;
                if (fb == null || !fb.Auth.IsSignedIn) return;
                var token = await fb.Auth.GetIdTokenAsync();
                using (var req = new UnityEngine.Networking.UnityWebRequest("https://identitytoolkit.googleapis.com/v1/accounts:lookup?key=" + fb.Config.ApiKey, "POST"))
                {
                    req.uploadHandler = new UnityEngine.Networking.UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes("{\"idToken\":\"" + token + "\"}"));
                    req.downloadHandler = new UnityEngine.Networking.DownloadHandlerBuffer();
                    req.SetRequestHeader("Content-Type", "application/json");
                    var op = req.SendWebRequest();
                    while (!op.isDone) await System.Threading.Tasks.Task.Yield();
                    if (req.result != UnityEngine.Networking.UnityWebRequest.Result.Success) return;
                    var users = JsonUtility.FromJson<LookupReply>(req.downloadHandler.text)?.users;
                    if (users == null || users.Length == 0) return;
                    _userEmail = (users[0].email ?? "").Trim();
                    _userName = !string.IsNullOrWhiteSpace(users[0].displayName) ? users[0].displayName.Trim() : (users[0].email ?? "").Trim();
                    RefreshAvatar();
                }
            }
            catch (Exception) { }
        }

        Button SideButton(Transform parent, string text, float width, Color fill, Color textColor, Action click)
        {
            var b = Btn(parent, text, 60f, fill, textColor, click, 24f);
            var rt = b.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(width, 60f);
            var le = b.GetComponent<LayoutElement>();
            le.preferredWidth = width;
            le.preferredHeight = 60f;
            return b;
        }

        // Puts a drawn icon in the middle of a button.
        void AddGlyph(Button button, string icon, Color color)
        {
            var glyph = MakeRect("Icon", button.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-18f, -18f), new Vector2(18f, 18f));
            var img = glyph.gameObject.AddComponent<Image>();
            img.sprite = Icon(icon);
            img.color = color;
            img.raycastTarget = false;
        }

        // A square button with a drawn icon instead of words.
        Button IconButton(Transform parent, string icon, float size, Color fill, Color iconColor, Action click)
        {
            var b = SideButton(parent, "", size, fill, iconColor, click);
            var glyph = MakeRect("Icon", b.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-17f, -17f), new Vector2(17f, 17f));
            var img = glyph.gameObject.AddComponent<Image>();
            img.sprite = Icon(icon);
            img.color = iconColor;
            img.raycastTarget = false;
            return b;
        }

        RectTransform _railColumn;

        void BuildRail()
        {
            var rail = MakeRect("Rail", Root, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, BottomH), new Vector2(RailW, -TopH));
            Fill(rail, Bg, false);
            _railRoot = rail;
            _railColumn = Stack(rail, "Items", 10f, new RectOffset(12, 12, 84, 16));   // the top of the rail is left for the fold button
            Stretch(_railColumn);
            RebuildRail();

            // the button that folds the rail and its panel away and brings them back; it stays visible when they are folded
            var box = MakeRect("Side Toggle", Root, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(30f, -(TopH + 72f)), new Vector2(90f, -(TopH + 12f)));
            var boxLayout = box.gameObject.AddComponent<HorizontalLayoutGroup>();
            boxLayout.childControlWidth = true;
            boxLayout.childControlHeight = true;
            boxLayout.childForceExpandWidth = true;
            boxLayout.childForceExpandHeight = true;
            IconButton(box, "menu", 60f, PanelHi, TextC, ToggleSide);
        }

        // The rail lists the three pages of the current mode.
        void RebuildRail()
        {
            Clear(_railColumn);
            _railButtons.Clear();
            for (int i = 0; i < RailPages[_tab].Length; i++)
            {
                int index = i;
                var b = Btn(_railColumn, "", 128f, Bg, TextC, () => RailClick(RailPages[_tab][index]), 20f, FontStyles.Normal);
                var icon = MakeRect("Icon", b.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-22f, -64f), new Vector2(22f, -20f));
                var im = icon.gameObject.AddComponent<Image>();
                im.sprite = Icon(RailIcons[_tab][i]);
                im.raycastTarget = false;
                var label = b.GetComponentInChildren<TMP_Text>();
                label.text = RailNames[_tab][i];
                label.fontSize = 18f;
                label.alignment = TextAlignmentOptions.Bottom;
                label.rectTransform.offsetMin = new Vector2(0f, 8f);
                _railButtons.Add(b);
            }
        }

        // The view buttons (view mode, 2D, 3D) sit in the top bar; the separate tool strip is gone.
        void BuildToolbar()
        {
            var group = MakeRect("View Buttons", _topBar, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(660f, -28f), new Vector2(660f + 130f + 90f + 90f + 24f, 28f));
            var layout = group.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 12f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;
            layout.childAlignment = TextAnchor.MiddleLeft;

            _twoD = ToolbarButton(group, "2D", 90f, PanelHi, TextC, () => _b.SetPlan(true));
            _threeD = ToolbarButton(group, "3D", 90f, Accent, Color.white, () => { _b.SetPlan(false); if (_b.ViewModeIndex == 0) _b.SetViewMode(1); });   // 3D: look around, turn the apartment
        }

        RectTransform _topBar;

        Button _twoD, _threeD;

        Button ToolbarButton(Transform parent, string text, float width, Color fill, Color textColor, Action click)
        {
            var b = Btn(parent, text, 56f, fill, textColor, click, 23f);
            var le = b.GetComponent<LayoutElement>();
            le.preferredWidth = width;
            le.preferredHeight = 56f;
            return b;
        }

        void BuildBottomBar()
        {
            var bar = MakeRect("Bottom Bar", Root, new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, BottomH));
            Fill(bar, Bg, false);
            var line = MakeRect("Line", bar, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -2f), Vector2.zero);
            Fill(line, Line, false, false);

            var card = MakeRect("Project Card", bar, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(20f, -26f), new Vector2(420f, 26f));
            Fill(card, Panel, true, false);
            // the project card is a button: a click opens "rename / delete"
            var cardImage = card.GetComponent<Image>();
            cardImage.raycastTarget = true;
            var cardButton = card.gameObject.AddComponent<Button>();
            cardButton.targetGraphic = cardImage;
            cardButton.transition = Selectable.Transition.None;
            cardButton.onClick.AddListener(ToggleProjectMenu);
            if (_logo != null)
            {
                var thumb = MakeRect("Thumb", card, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(8f, -20f), new Vector2(48f, 20f));
                var im = thumb.gameObject.AddComponent<Image>();
                im.sprite = _logo;
                im.preserveAspect = true;
                im.raycastTarget = false;
            }

            _bottomName = Text(card, "", 21f, TextC, FontStyles.Bold);
            _bottomName.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            _bottomName.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            _bottomName.rectTransform.offsetMin = new Vector2(60f, 0f);
            _bottomName.rectTransform.offsetMax = new Vector2(-10f, 26f);
            _bottomSub = Text(card, "", 15f, Muted);
            _bottomSub.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            _bottomSub.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            _bottomSub.rectTransform.offsetMin = new Vector2(60f, -24f);
            _bottomSub.rectTransform.offsetMax = new Vector2(-10f, 0f);

            _bottomArea = StatText(bar, 460f, 180f);
            _bottomWalls = StatText(bar, 640f, 230f);
            _bottomUpdated = StatText(bar, 900f, 420f);

        }

        TMP_Text StatText(Transform parent, float x, float width)
        {
            var t = Text(parent, "", 19f, TextC, FontStyles.Normal, TextAlignmentOptions.Left);
            t.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            t.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            t.rectTransform.pivot = new Vector2(0f, 0.5f);
            t.rectTransform.anchoredPosition = new Vector2(x, 0f);
            t.rectTransform.sizeDelta = new Vector2(width, 44f);
            return t;
        }

        // ---------------------------------------------------------------- the small window of a piece of furniture (right click)

        GameObject _furnMenu;
        string _furnMenuSignature = "";

        void UpdateFurnitureMenu()
        {
            bool open = _b.FurnitureMenuOpen;
            string signature = open ? _b.SelectedFurnitureName + "|" + Mathf.RoundToInt(_b.SelectedFurnitureAngle) : "";
            if (signature == _furnMenuSignature) return;
            _furnMenuSignature = signature;
            if (_furnMenu != null) Destroy(_furnMenu);
            _furnMenu = null;
            if (!open) return;

            var card = MakeRect("Furniture Window", Root, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-344f, -(TopH + 324f)), new Vector2(-24f, -(TopH + 24f)));
            _furnMenu = card.gameObject;
            Fill(card, Panel, true);
            var body = Stack(card, "Body", 12f, new RectOffset(22, 22, 20, 20));
            Stretch(body);
            Text(body, _b.SelectedFurnitureName, 24f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 34f);
            Text(body, "Кут: " + Mathf.RoundToInt(_b.SelectedFurnitureAngle) + "°", 19f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 26f);
            Text(body, "Щоб повернути: затисніть ліву кнопку на меблях і тягніть убік.", 17f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 46f);
            Btn(body, "Видалити", 52f, PanelHi, Bad, () => _b.UiDeleteFurniture(), 21f);
            Btn(body, "Закрити", 46f, PanelHi, Muted, () => _b.CloseFurnitureMenu(), 18f);
        }

        // ---------------------------------------------------------------- the naming window of a room

        static readonly string[] RoomPresets = { "Кухня", "Спальня", "Вітальня", "Дитяча", "Ванна", "Санвузол", "Коридор", "Передпокій", "Балкон", "Кабінет", "Гардероб", "Їдальня" };
        GameObject _roomWindow;
        string _roomWindowSignature = "";
        string _roomCustom = "";

        void UpdateRoomMenu()
        {
            bool open = _b.RoomMenuOpen;
            string signature = open ? _b.RoomMenuIndex + "|" + _b.RoomName(_b.RoomMenuIndex) : "";
            if (signature == _roomWindowSignature) return;
            _roomWindowSignature = signature;
            if (_roomWindow != null) Destroy(_roomWindow);
            _roomWindow = null;
            if (!open) return;

            int index = _b.RoomMenuIndex;
            string current = _b.RoomName(index);
            _roomCustom = "";
            var card = MakeRect("Room Window", Root, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-384f, -(TopH + 672f)), new Vector2(-24f, -(TopH + 24f)));
            _roomWindow = card.gameObject;
            Fill(card, Panel, true);
            var body = Stack(card, "Body", 10f, new RectOffset(22, 22, 18, 18));
            Stretch(body);
            Text(body, current.Length > 0 ? current : "Назвати кімнату", 26f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 36f);
            Text(body, "Площа " + _b.RoomArea(index).ToString("0.0", CultureInfo.InvariantCulture) + " м²", 19f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 26f);
            for (int i = 0; i < RoomPresets.Length; i += 2)
            {
                var row = Row(body, 46f);
                for (int k = i; k < i + 2 && k < RoomPresets.Length; k++)
                {
                    string preset = RoomPresets[k];
                    bool on = preset == current;
                    Btn(row, preset, 46f, on ? AccentDim : PanelHi, on ? Accent : TextC, () => _b.UiNameRoom(preset), 19f);
                }
            }

            var custom = Row(body, 50f);
            Field(custom, "Своя назва", "", 50f, v => _roomCustom = v);
            Btn(custom, "OK", 50f, Accent, Color.white, () => { if (_roomCustom.Trim().Length > 0) _b.UiNameRoom(_roomCustom); }, 19f);
            var bottom = Row(body, 44f);
            if (current.Length > 0) Btn(bottom, "Прибрати назву", 44f, PanelHi, Bad, () => _b.UiNameRoom(""), 17f);
            Btn(bottom, "Закрити", 44f, PanelHi, Muted, () => _b.CloseRoomMenu(), 17f);
        }

        // ---------------------------------------------------------------- the account menu (the letter in the top bar)

        GameObject _accountMenu, _confirmDialog;

        void CloseAccountMenu()
        {
            if (_accountMenu != null) Destroy(_accountMenu);
            _accountMenu = null;
            if (_confirmDialog == null && _quitDialog == null) _b.HideGuiOverlay = false;
        }

        void ToggleAccountMenu()
        {
            if (_accountMenu != null) { CloseAccountMenu(); return; }
            _b.HideGuiOverlay = true;   // the plan numbers are drawn over everything, so they hide while a menu is open
            var catcher = MakeRect("Account Menu", Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _accountMenu = catcher.gameObject;
            Fill(catcher, new Color(0f, 0f, 0f, 0.01f), false);   // a click anywhere else closes the menu
            var closer = _accountMenu.AddComponent<Button>();
            closer.transition = Selectable.Transition.None;
            closer.onClick.AddListener(CloseAccountMenu);

            var card = MakeRect("Card", catcher, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-440f, -(TopH + 470f)), new Vector2(-24f, -(TopH - 6f)));
            Fill(card, Panel, true);
            var body = Stack(card, "Body", 12f, new RectOffset(26, 26, 24, 24));
            Stretch(body);
            bool signedIn = !string.IsNullOrEmpty(_userName);
            Text(body, signedIn ? _userName : "Гість", 28f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 40f);
            Text(body, !string.IsNullOrEmpty(_userEmail) ? _userEmail : (signedIn ? "" : "Ви не ввійшли в акаунт"), 20f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 30f);
            Spacer(body, 2f);
            Text(body, "Тема", 20f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 26f);
            var themes = Row(body, 52f);
            // the two themes are shown as pictures: a sun and a moon
            var sun = Btn(themes, "", 52f, _light ? AccentDim : PanelHi, _light ? Accent : TextC, () => SetTheme(true), 21f);
            var moon = Btn(themes, "", 52f, !_light ? AccentDim : PanelHi, !_light ? Accent : TextC, () => SetTheme(false), 21f);
            AddGlyph(sun, "sun", _light ? Accent : TextC);
            AddGlyph(moon, "moon", !_light ? Accent : TextC);
            Spacer(body, 2f);
            Btn(body, "Вийти з акаунта", 58f, Accent, Color.white, () =>
            {
                CloseAccountMenu();
                Confirm("Вийти з акаунта?", "Вам знадобиться знову ввійти, щоб продовжити роботу.", "Так, вийти", Accent, () => OnSignOut?.Invoke());
            }, 22f);
            Btn(body, "Видалити акаунт", 58f, PanelHi, Bad, () =>
            {
                CloseAccountMenu();
                Confirm("Видалити акаунт?", "Акаунт і його дані в хмарі буде видалено назавжди. Це неможливо скасувати.", "Так, видалити", Hex("D64545"), RunDeleteAccount);
            }, 22f);
            Btn(body, "Закрити застосунок", 58f, PanelHi, TextC, () => { CloseAccountMenu(); AskQuit(); }, 22f);
        }

        // ---------------------------------------------------------------- the project menu (the project card in the bottom bar)

        /// <summary>Set by the start screen so the account's project list follows renames and deletions.</summary>
        public Action<string, string> OnProjectRenamed;
        public Action<string> OnProjectDeleted;

        void ToggleProjectMenu()
        {
            if (_accountMenu != null) { CloseAccountMenu(); return; }
            if (!_b.Ready || _confirmDialog != null || _quitDialog != null) return;
            _b.HideGuiOverlay = true;
            var catcher = MakeRect("Project Menu", Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _accountMenu = catcher.gameObject;   // shares the account menu's slot, so only one menu is open
            Fill(catcher, new Color(0f, 0f, 0f, 0.01f), false);
            var closer = _accountMenu.AddComponent<Button>();
            closer.transition = Selectable.Transition.None;
            closer.onClick.AddListener(CloseAccountMenu);

            var card = MakeRect("Card", catcher, Vector2.zero, Vector2.zero, new Vector2(24f, BottomH + 8f), new Vector2(464f, BottomH + 232f));
            Fill(card, Panel, true);
            var body = Stack(card, "Body", 12f, new RectOffset(26, 26, 22, 22));
            Stretch(body);
            string name = _b.ProjectName;
            Text(body, name, 28f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 40f);
            Spacer(body, 4f);
            Btn(body, "Перейменувати", 58f, PanelHi, TextC, () => { CloseAccountMenu(); AskRename(name); }, 22f);
            Btn(body, "Видалити проєкт", 58f, PanelHi, Bad, () =>
            {
                CloseAccountMenu();
                Confirm("Видалити проєкт?", "«" + name + "» буде видалено назавжди. Це неможливо скасувати.", "Так, видалити", Hex("D64545"), () => RemoveCurrentProject(name));
            }, 22f);
        }

        void AskRename(string oldName)
        {
            if (_confirmDialog != null) return;
            _b.HideGuiOverlay = true;
            var dim = MakeRect("Rename Dialog", Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _confirmDialog = dim.gameObject;
            Fill(dim, new Color(0.02f, 0.02f, 0.06f, 0.72f), false);
            var card = MakeRect("Card", dim, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-320f, -190f), new Vector2(320f, 190f));
            Fill(card, Panel, true);
            var body = Stack(card, "Body", 16f, new RectOffset(36, 36, 32, 32));
            Stretch(body);
            Text(body, "Нова назва проєкту", 36f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 54f);
            var field = Field(body, "Назва", oldName, 64f, null);
            var error = Text(body, "", 20f, Bad, FontStyles.Normal, TextAlignmentOptions.Left, 26f);
            Action save = () =>
            {
                string n = (field.text ?? "").Trim();
                if (n.Length == 0) { error.text = "Введіть назву проєкту."; return; }
                if (n != oldName)
                {
                    for (int i = 0; i < _b.ProjectCount; i++)
                        if (_b.ProjectNameAt(i) == n) { error.text = "Проєкт з такою назвою вже є."; return; }
                    _b.RenameProjectAt(_b.CurrentProject, n);
                    OnProjectRenamed?.Invoke(oldName, n);
                }

                CloseConfirm();
            };
            field.onSubmit.AddListener(_ => save());
            Btn(body, "Зберегти", 60f, Accent, Color.white, () => save(), 24f);
            Btn(body, "Скасувати", 54f, PanelHi, TextC, CloseConfirm, 22f);
            field.onFocusSelectAll = true;   // the old name is selected: typing replaces it, Backspace erases it
            StartCoroutine(FocusLater(field));
        }

        // The click that opened a dialog may still take the selection, so the field is focused a moment later.
        System.Collections.IEnumerator FocusLater(TMP_InputField field)
        {
            yield return null;
            yield return null;
            if (field == null || !field.gameObject.activeInHierarchy) yield break;
            EventSystem.current?.SetSelectedGameObject(field.gameObject);
            field.ActivateInputField();
            field.selectionAnchorPosition = 0;
            field.selectionFocusPosition = field.text.Length;
        }

        // After the open project is deleted another one opens; if it was the only one, a fresh "Моя квартира" is made.
        void RemoveCurrentProject(string name)
        {
            _b.DeleteProjectAt(_b.CurrentProject);
            _b.SaveNow();
            if (OnProjectDeleted != null) { OnProjectDeleted(name); return; }   // the start screen takes over
            if (_b.ProjectCount > 0) _b.OpenProjectAt(0);
            else _b.CreateProjectNamed("Моя квартира");
            ShowToast("Проєкт «" + name + "» видалено.");
        }

        async void RunDeleteAccount()
        {
            if (OnDeleteAccount == null) return;
            ShowToast("Видаляємо акаунт…");
            var error = await OnDeleteAccount();
            if (error != null) ShowToast(error);   // success: the start screens take over
        }

        // A dialog with a question and two buttons.
        void Confirm(string title, string text, string yes, Color yesColor, Action onYes)
        {
            if (_confirmDialog != null) return;
            _b.HideGuiOverlay = true;
            var dim = MakeRect("Confirm Dialog", Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _confirmDialog = dim.gameObject;
            Fill(dim, new Color(0.02f, 0.02f, 0.06f, 0.72f), false);
            var card = MakeRect("Card", dim, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-320f, -170f), new Vector2(320f, 170f));
            Fill(card, Panel, true);
            var body = Stack(card, "Body", 16f, new RectOffset(36, 36, 32, 32));
            Stretch(body);
            Text(body, title, 36f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 54f);
            Text(body, text, 22f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 80f);
            Btn(body, yes, 62f, yesColor, Color.white, () => { CloseConfirm(); onYes?.Invoke(); }, 24f);
            Btn(body, "Скасувати", 56f, PanelHi, TextC, CloseConfirm, 22f);
        }

        void CloseConfirm()
        {
            if (_confirmDialog != null) Destroy(_confirmDialog);
            _confirmDialog = null;
            if (_accountMenu == null && _quitDialog == null) _b.HideGuiOverlay = false;
        }

        GameObject _quitDialog;

        // "Are you sure?" before closing the game.
        void AskQuit()
        {
            if (_quitDialog != null) return;
            _b.HideGuiOverlay = true;
            var dim = MakeRect("Quit Dialog", Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _quitDialog = dim.gameObject;
            Fill(dim, new Color(0.02f, 0.02f, 0.06f, 0.72f), false);
            var card = MakeRect("Card", dim, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-300f, -150f), new Vector2(300f, 150f));
            Fill(card, Panel, true);
            var body = Stack(card, "Body", 16f, new RectOffset(36, 36, 32, 32));
            Stretch(body);
            Text(body, "Вийти з VRoom?", 36f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 54f);
            Text(body, "Ви впевнені, що хочете закрити програму? Усе збережене залишиться.", 22f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 60f);
            Btn(body, "Так, вийти", 62f, Accent, Color.white, () =>
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }, 24f);
            Btn(body, "Залишитись", 56f, PanelHi, TextC, () => { Destroy(_quitDialog); _quitDialog = null; _b.HideGuiOverlay = false; }, 22f);
        }

        void BuildToast()
        {
            var box = MakeRect("Toast", Root, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-460f, BottomH + 24f), new Vector2(460f, BottomH + 100f));
            Fill(box, new Color(Panel.r, Panel.g, Panel.b, 0.96f), true, false);
            _toast = Text(box, "", 24f, Good, FontStyles.Normal, TextAlignmentOptions.Center);
            _toast.rectTransform.anchorMin = Vector2.zero;
            _toast.rectTransform.anchorMax = Vector2.one;
            _toast.rectTransform.offsetMin = new Vector2(20f, 8f);
            _toast.rectTransform.offsetMax = new Vector2(-20f, -8f);
            box.gameObject.SetActive(false);
        }

        void ShowToast(string text)
        {
            _toast.text = text;
            _toast.color = TextC;
            _toastUntil = Time.unscaledTime + 4f;
        }

        // ---------------------------------------------------------------- navigation: two modes, three pages each

        static int TabOf(Page p) => p <= Page.ViewEmpty ? 0 : 1;

        Page _lastViewPage = Page.ViewSimple, _lastEditPage = Page.EditWalls;

        RectTransform _leftPanel, _toolbar;
        bool _leftOpen = true;

        RectTransform _railRoot;
        bool _sideHidden;   // the whole left side (the rail and its panel) is folded away

        float SideWidth => _sideHidden ? 0f : RailW + (_leftOpen ? LeftW : 0f);

        void ApplySide()
        {
            if (_leftPanel != null) _leftPanel.parent.gameObject.SetActive(_leftOpen && !_sideHidden);   // the parent is the dark background behind the panel
            if (_railRoot != null) _railRoot.gameObject.SetActive(!_sideHidden);
            Canvas.ForceUpdateCanvases();
            UpdateViewport();
            _b.Reframe();
        }

        void SetLeftOpen(bool open)
        {
            _leftOpen = open;
            ApplySide();
        }

        void ToggleSide()
        {
            _sideHidden = !_sideHidden;
            ApplySide();
        }

        // Pressing the page that is already open hides its panel; pressing it again (or another page) shows it.
        void RailClick(Page page)
        {
            if (page == _page) { SetLeftOpen(!_leftOpen); return; }
            SetLeftOpen(true);
            ShowPage(page);
        }

        void OnTab(int tab)
        {
            _sideHidden = false;   // the rail and its panel come back even when they were folded with the ☰ button
            SetLeftOpen(true);
            ShowPage(tab == 0 ? _lastViewPage : _lastEditPage);
        }

        void ShowPage(Page page)
        {
            int tab = TabOf(page);
            bool tabChanged = tab != _tab || _railButtons.Count == 0;
            _page = page;
            _tab = tab;
            if (tab == 0) _lastViewPage = page; else _lastEditPage = page;

            // what is drawn follows the page: the viewing pages choose the layer view, editing always shows the simple one
            _b.SetLayerView(page == Page.ViewTech ? 1 : page == Page.ViewEmpty ? 2 : 0);

            if (tabChanged) RebuildRail();
            RefreshChrome();
            BuildLeft();
        }

        void RefreshAll()
        {
            RefreshChrome();
            if (_page == Page.EditWalls) RefreshRoomStatus(); else BuildLeft();
            _rightSignature = "";   // rebuilt by Update
            RefreshBottom();
        }

        void RefreshChrome()
        {
            for (int i = 0; i < _tabButtons.Count; i++)
            {
                bool on = i == _tab;
                Tint(_tabButtons[i], on ? AccentDim : PanelHi, on ? Accent : Muted);
                var tabIcon = _tabButtons[i].transform.Find("Icon");
                if (tabIcon != null) tabIcon.GetComponent<Image>().color = on ? Accent : Muted;
            }

            for (int i = 0; i < _railButtons.Count && i < RailPages[_tab].Length; i++)
            {
                bool on = RailPages[_tab][i] == _page;
                Tint(_railButtons[i], on ? AccentDim : Bg, on ? Accent : Muted);
                var icon = _railButtons[i].transform.Find("Icon");
                if (icon != null) icon.GetComponent<Image>().color = on ? Accent : Muted;
            }

            if (_twoD != null && _b != null)
            {
                Tint(_twoD, _b.Plan2D ? Accent : PanelHi, _b.Plan2D ? Color.white : TextC);
                Tint(_threeD, _b.Plan2D ? PanelHi : Accent, _b.Plan2D ? TextC : Color.white);
            }
        }

        static void Tint(Button b, Color fill, Color text)
        {
            var colors = b.colors;
            colors.normalColor = fill;
            colors.highlightedColor = Color.Lerp(fill, Color.white, 0.12f);
            colors.selectedColor = fill;   // after a click Unity paints the button "selected" (near white) unless told otherwise
            colors.pressedColor = Color.Lerp(fill, Color.black, 0.25f);
            colors.disabledColor = Color.Lerp(fill, Bg, 0.55f);
            b.colors = colors;
            var label = b.GetComponentInChildren<TMP_Text>();
            if (label != null) label.color = text;
        }

        // ---------------------------------------------------------------- the left panel pages

        void BuildLeft()
        {
            Clear(_leftBody);
            _roomStatus = null;
            _buildButton = null;
            switch (_page)
            {
                case Page.ViewSimple: BuildViewSimple(); break;
                case Page.ViewTech: BuildViewTech(); break;
                case Page.ViewEmpty: BuildViewEmpty(); break;
                case Page.EditFurniture: BuildObjects(); break;
                case Page.EditTech: BuildEditTech(); break;
                default: BuildRoom(); break;
            }
        }

        void Title(string text)
        {
            var title = Text(_leftBody, text, 34f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 56f);
            title.enableAutoSizing = true;   // long titles shrink instead of wrapping over the text below
            title.fontSizeMin = 20f;
            title.fontSizeMax = 34f;
            title.textWrappingMode = TextWrappingModes.NoWrap;
        }

        // Two stages on the walls page: first the exterior contour (three inputs), and once it is closed the interior walls
        // with doors and windows, drawn in the top view. "Зовнішні стіни" goes back to the first stage.
        bool _outerEdit;
        bool _wasClosed;
        string _stageSignature = "";

        bool InnerStage => _b.Ready && _b.Closed && !_outerEdit;

        void BuildRoom()
        {
            if (InnerStage) BuildInnerStage(); else BuildOuterStage();
        }

        static readonly string[] ToolNames = { "Вибір", "Стіна", "Двері", "Вікно" };

        void ToolButton(Transform row, int tool)
        {
            bool on = _b.ActiveTool == tool;
            Btn(row, ToolNames[tool], 52f, on ? AccentDim : PanelHi, on ? Accent : TextC, () => { _b.UiSetTool(tool); BuildLeft(); }, 21f);
        }

        // Two small labelled fields side by side.
        void FieldPair(string labelA, string valueA, Action<string> onA, string labelB, string valueB, Action<string> onB)
        {
            var labels = Row(_leftBody, 24f);
            Text(labels, labelA, 18f, Muted, FontStyles.Normal, TextAlignmentOptions.Left);
            Text(labels, labelB ?? "", 18f, Muted, FontStyles.Normal, TextAlignmentOptions.Left);
            var fields = Row(_leftBody, 52f);
            Field(fields, "", valueA, 52f, onA);
            if (labelB != null) Field(fields, "", valueB, 52f, onB); else Spacer(fields, 0f);
        }

        void BuildInnerStage()
        {
            Title("Внутрішні стіни");
            _roomStatus = Text(_leftBody, RoomHeadline(), 19f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 78f);

            var r1 = Row(_leftBody, 52f);
            ToolButton(r1, 0);
            ToolButton(r1, 1);
            var r2 = Row(_leftBody, 52f);
            ToolButton(r2, 2);
            ToolButton(r2, 3);

            int tool = _b.ActiveTool;
            if (tool == 2)
            {
                FieldPair("Ширина дверей, м", _b.GetPlace(0), v => _b.SetPlace(0, v), "Висота, м", _b.GetPlace(1), v => _b.SetPlace(1, v));
            }
            else if (tool == 3)
            {
                FieldPair("Ширина вікна, м", _b.GetPlace(2), v => _b.SetPlace(2, v), "Підвіконня, м", _b.GetPlace(3), v => _b.SetPlace(3, v));
                FieldPair("Висота вікна, м", _b.GetPlace(4), v => _b.SetPlace(4, v), null, null, null);
            }
            else if (_b.SelectedKind == 3)
            {
                bool window = _b.SelectedOpeningIsWindow;
                _b.OpeningFields(out var ow, out var opos, out var osill, out var oh);
                Text(_leftBody, window ? "Вікно" : "Двері", 24f, Accent, FontStyles.Bold, TextAlignmentOptions.Left, 32f);
                FieldPair("Ширина, м", ow, v => ow = v, "Від початку стіни, м", opos, v => opos = v);
                if (window) FieldPair("Підвіконня, м", osill, v => osill = v, "Висота, м", oh, v => oh = v);
                else FieldPair("Висота, м", oh, v => oh = v, null, null, null);
                Btn(_leftBody, "Застосувати", 52f, Accent, Color.white, () => _b.UiApplyOpening(ow, opos, osill, oh), 22f);
                Btn(_leftBody, window ? "Видалити вікно" : "Видалити двері", 46f, Panel, Bad, () => { _b.UiDeleteOpening(); BuildLeft(); }, 20f);
            }
            else if (_b.SelectedKind == 2)
            {
                _b.SelectedFields(out var length, out var height, out var thick);
                Text(_leftBody, "Стіна №" + _b.SelectedNumber, 24f, Accent, FontStyles.Bold, TextAlignmentOptions.Left, 32f);
                FieldPair("Довжина, м", length, v => length = v, "Висота, м", height, v => height = v);
                FieldPair("Товщина, м", thick, v => thick = v, null, null, null);
                Btn(_leftBody, "Застосувати", 52f, Accent, Color.white, () => _b.ApplySelectedFields(length, height, thick), 22f);
                Btn(_leftBody, "Видалити стіну", 46f, Panel, Bad, () => { _b.DeleteSelectedAny(); BuildLeft(); }, 20f);
            }

            if (tool == 0 && _b.SelectedKind == 0 && _b.RoomCount > 0)
            {
                // the rooms the walls have made: a click names one
                Text(_leftBody, "Кімнати", 19f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 24f);
                for (int i = 0; i < _b.RoomCount && i < 5; i++)
                {
                    int room = i;
                    bool unnamed = _b.RoomName(i).Length == 0;
                    Btn(_leftBody, _b.RoomTitle(i), 38f, unnamed ? AccentDim : PanelHi, unnamed ? Accent : TextC, () => _b.OpenRoomMenu(room), 17f);
                }
            }

            var r3 = Row(_leftBody, 50f);
            Btn(r3, "Типове планування", 50f, PanelHi, TextC, () => { if (_b.Ready) _b.UiLoadLayout(); }, 17f);
            Btn(r3, "Очистити", 50f, PanelHi, Bad, () => { if (_b.Ready) _b.UiClearInner(); }, 17f);
            Btn(_leftBody, "← Зовнішні стіни", 46f, PanelHi, TextC, () => { _outerEdit = true; _b.UiSetTool(0); BuildLeft(); }, 19f);
        }

        void BuildOuterStage()
        {
            Title("Стіни");
            _roomStatus = Text(_leftBody, _b.Ready ? RoomHeadline() : "Спочатку відкрийте проєкт: вкладка «Проєкт».", 22f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 56f);

            Text(_leftBody, "Ширина стіни, м", 20f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 28f);
            Field(_leftBody, "6", _wallWidth, 60f, v => _wallWidth = v);
            Text(_leftBody, "Висота стіни, м", 20f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 28f);
            Field(_leftBody, "2.7", _wallHeight, 60f, v => _wallHeight = v);
            Text(_leftBody, "Правий кут, °", 20f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 28f);
            Field(_leftBody, "90", _wallAngle, 60f, v => _wallAngle = v);

            _buildButton = Btn(_leftBody, "Побудувати стіну", 64f, Accent, Color.white, () => { if (_b.Ready) _b.UiAddWall(_wallWidth, _wallHeight, _wallAngle); }, 26f);
            _buildButton.interactable = _b.Ready && !_b.Closed;

            var r1 = Row(_leftBody, 56f);
            Btn(r1, "Замкнути контур", 56f, PanelHi, TextC, () => { if (_b.Ready) _b.UiCloseContour(); }, 20f);
            Btn(r1, "Видалити останню", 56f, PanelHi, TextC, () => { if (_b.Ready) _b.UiDeleteLast(); }, 20f);
            var r2 = Row(_leftBody, 56f);
            Btn(r2, "Стерти все", 56f, PanelHi, Bad, () => { if (_b.Ready) _b.UiEraseAll(); }, 20f);
            Btn(r2, "Типове планування", 56f, PanelHi, TextC, () => { if (_b.Ready) _b.UiLoadLayout(); }, 17f);
            if (_b.Ready && _b.Closed)
            {
                Btn(_leftBody, "Далі: внутрішні стіни →", 64f, Accent, Color.white, () =>
                {
                    _outerEdit = false;
                    _b.UiSetTool(0);
                    BuildLeft();
                }, 22f);
            }
            else
            {
                Text(_leftBody, "Замкніть контур, і можна будувати внутрішні стіни, двері та вікна.", 19f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 60f);
            }
        }

        string RoomHeadline()
        {
            if (InnerStage)
            {
                switch (_b.ActiveTool)
                {
                    case 1: return "Тягни від точки до точки: кінець липне до кутів і стін (зелена мітка). Esc: вийти.";
                    case 2: return "Клацни на стіну, щоб поставити двері. Esc: вийти.";
                    case 3: return "Клацни на стіну, щоб поставити вікно. Esc: вийти.";
                    default: return "Клацни стіну, двері чи вікно, щоб змінити. Кінці стін можна тягнути. Delete: видалити.";
                }
            }

            return _b.Closed ? "Контур замкнено · " + _b.WallCount + " стін" : "Стіна №" + (_b.WallCount + 1) + " · додайте наступну";
        }

        void RefreshRoomStatus()
        {
            if (_roomStatus != null && _b.Ready && _lastMessage == "") _roomStatus.text = RoomHeadline();
            if (_buildButton != null) _buildButton.interactable = _b.Ready && !_b.Closed;
        }

        // ---------------------------------------------------------------- the furniture catalog (models of Assetra)

        List<AssetraCatalog.Item> _catalog;
        bool _catalogLoading;
        string _catalogError;
        string _catalogSearch = "";
        RectTransform _catalogGrid;
        TMP_Text _catalogStatus;
        readonly Dictionary<string, Texture2D> _thumbs = new Dictionary<string, Texture2D>();

        void BuildObjects()
        {
            Title("Меблі");
            if (_b.FurnitureSelected)
            {
                Text(_leftBody, "Вибрано: " + _b.SelectedFurnitureName, 21f, Accent, FontStyles.Bold, TextAlignmentOptions.Left, 30f);
                Btn(_leftBody, "Видалити меблі", 48f, Panel, Bad, () => { _b.UiDeleteFurniture(); BuildLeft(); }, 21f);
            }
            else if (_b.FurnitureCount > 0)
            {
                Text(_leftBody, "Клацніть меблі в квартирі: вони підсвітяться, клік підніме їх, щоб перемістити; затиснута ліва кнопка і рух убік повертають.", 17f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 66f);
            }

            Field(_leftBody, "Пошук меблів...", _catalogSearch, 56f, v => { _catalogSearch = v; FillCatalog(); });
            _catalogStatus = Text(_leftBody, "", 19f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 50f);

            // a scrolling area with the cards in two columns
            var scroll = new GameObject("Catalog", typeof(RectTransform), typeof(ScrollRect), typeof(LayoutElement));
            scroll.transform.SetParent(_leftBody, false);
            scroll.GetComponent<LayoutElement>().preferredHeight = _b.FurnitureSelected ? 330f : 400f;
            var viewport = MakeRect("Viewport", scroll.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            viewport.gameObject.AddComponent<RectMask2D>();
            Fill(viewport, new Color(0f, 0f, 0f, 0.001f), false);
            _catalogGrid = MakeRect("Content", viewport, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            _catalogGrid.pivot = new Vector2(0.5f, 1f);
            var grid = _catalogGrid.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(136f, 168f);
            grid.spacing = new Vector2(10f, 10f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 2;
            _catalogGrid.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var rect = scroll.GetComponent<ScrollRect>();
            rect.viewport = viewport;
            rect.content = _catalogGrid;
            rect.horizontal = false;
            rect.scrollSensitivity = 40f;
            rect.movementType = ScrollRect.MovementType.Clamped;

            Btn(_leftBody, "Оновити каталог", 44f, PanelHi, TextC, () => { _catalog = null; _catalogError = null; LoadCatalog(); FillCatalog(); }, 18f);

            if (_catalog == null && !_catalogLoading) LoadCatalog();
            FillCatalog();
        }

        async void LoadCatalog()
        {
            _catalogLoading = true;
            try
            {
                _catalog = await AssetraCatalog.LoadAsync();
                _catalogError = null;
            }
            catch (Exception exception)
            {
                _catalog = null;
                _catalogError = exception.Message;
            }
            finally
            {
                _catalogLoading = false;
            }

            if (this != null) FillCatalog();
        }

        void FillCatalog()
        {
            if (_catalogGrid == null) return;
            Clear(_catalogGrid);
            string status;
            if (_catalogLoading) status = "Завантажуємо каталог Assetra…";
            else if (_catalogError != null) status = "Не вдалося завантажити каталог: " + _catalogError;
            else if (_catalog == null || _catalog.Count == 0) status = "У Assetra поки немає моделей для VRoom: позначте колекцію «також у VRoom» на сайті.";
            else status = "Моделі Assetra: " + _catalog.Count + ". Клацніть, щоб поставити в квартиру.";
            if (_catalogStatus != null) _catalogStatus.text = status;
            if (_catalog == null) return;

            string search = (_catalogSearch ?? "").Trim();
            foreach (var item in _catalog)
            {
                if (search.Length > 0
                    && item.Title.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) < 0
                    && item.Category.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) < 0) continue;

                var captured = item;
                var card = Btn(_catalogGrid, item.Title, 168f, PanelHi, TextC, () => _b.PlaceModel(captured.Title, captured.PlayUrl), 17f, FontStyles.Normal);
                var label = card.GetComponentInChildren<TMP_Text>();
                label.rectTransform.anchorMin = Vector2.zero;
                label.rectTransform.anchorMax = new Vector2(1f, 0f);
                label.rectTransform.offsetMin = new Vector2(6f, 6f);
                label.rectTransform.offsetMax = new Vector2(-6f, 46f);
                label.enableAutoSizing = true;
                label.fontSizeMin = 13f;
                label.fontSizeMax = 18f;

                var thumb = MakeRect("Thumb", card.transform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(8f, 50f), new Vector2(-8f, -8f));
                var image = thumb.gameObject.AddComponent<RawImage>();
                image.raycastTarget = false;
                image.color = new Color(1f, 1f, 1f, 0.08f);
                LoadThumb(image, item.ImageUrl);
            }
        }

        async void LoadThumb(RawImage image, string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            if (!_thumbs.TryGetValue(url, out var texture))
            {
                try
                {
                    using (var request = UnityEngine.Networking.UnityWebRequestTexture.GetTexture(url))
                    {
                        var operation = request.SendWebRequest();
                        while (!operation.isDone) await System.Threading.Tasks.Task.Yield();
                        if (request.result != UnityEngine.Networking.UnityWebRequest.Result.Success) return;
                        texture = UnityEngine.Networking.DownloadHandlerTexture.GetContent(request);
                        _thumbs[url] = texture;
                    }
                }
                catch (Exception)
                {
                    return;   // no picture (for example a format Unity cannot read): the card keeps its title
                }
            }

            if (image != null)
            {
                image.texture = texture;
                image.color = Color.white;
            }
        }

        // ---------------------------------------------------------------- viewing pages and the infrastructure page

        // The ways to look at the apartment, shared by the viewing pages.
        void ModeButtons()
        {
            string[] names = { "Огляд", "Ходьба всередині" };
            int[] modes = { 1, 2 };   // overview = flying around the apartment; walking inside
            for (int i = 0; i < names.Length; i++)
            {
                int mode = modes[i];
                bool on = !_b.Plan2D && (_b.ViewModeIndex == mode || (mode == 1 && _b.ViewModeIndex == 0));
                Btn(_leftBody, names[i], 60f, on ? AccentDim : PanelHi, on ? Accent : TextC, () => _b.SetViewMode(mode), 23f);
            }

            Btn(_leftBody, "2D план зверху", 60f, _b.Plan2D ? AccentDim : PanelHi, _b.Plan2D ? Accent : TextC, () => _b.SetPlan(!_b.Plan2D), 23f);
        }

        void BuildViewSimple()
        {
            Title("Простий вигляд");
            Text(_leftBody, "Квартира такою, якою вона є: стіни, підлога й, згодом, меблі.", 21f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 84f);
            ModeButtons();
        }

        void BuildViewEmpty()
        {
            Title("Порожній вигляд");
            Text(_leftBody, "Лише зовнішні стіни: без підлоги, внутрішніх стін і меблів.", 21f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 84f);
            ModeButtons();
        }

        void BuildViewTech()
        {
            Title("Інфраструктура");
            Text(_leftBody, "Увімкніть мережі, які хочете бачити. Стіни стають прозорими, щоб було видно лінії.", 21f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 84f);
            for (int i = 0; i < UtilityNames.Length; i++)
            {
                int index = i;
                bool on = _b.UtilityOn(i);
                var chip = Btn(_leftBody, UtilityNames[i], 58f, on ? AccentDim : PanelHi, on ? Accent : TextC, () => _b.ToggleUtility(index), 21f);
                var dot = MakeRect("Color", chip.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(16f, -9f), new Vector2(34f, 9f));
                Fill(dot, on ? ApartmentWallBuilder.UtilityColors[i] : Color.Lerp(ApartmentWallBuilder.UtilityColors[i], Bg, 0.65f), true, false);
                var chipLabel = chip.GetComponentInChildren<TMP_Text>();   // the text starts after the colour dot
                chipLabel.alignment = TextAlignmentOptions.Left;
                chipLabel.rectTransform.offsetMin = new Vector2(48f, chipLabel.rectTransform.offsetMin.y);
            }

            Text(_leftBody, "Схема мереж орієнтовна, за планом квартири 3А: щити, стояки, лінії й точки підключення.", 19f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 80f);
        }

        int _editUtility;

        void BuildEditTech()
        {
            Title("Інфраструктура");
            Text(_leftBody, "Оберіть мережу, яку будете прокладати у квартирі.", 21f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 60f);
            for (int i = 0; i < UtilityNames.Length; i++)
            {
                int index = i;
                bool on = _editUtility == i;
                Btn(_leftBody, UtilityNames[i], 58f, on ? AccentDim : PanelHi, on ? Accent : TextC, () =>
                {
                    _editUtility = index;
                    ShowToast("Прокладання мережі «" + UtilityNames[index] + "» буде наступним етапом.");
                    BuildLeft();
                }, 21f);
            }
        }

        // ---------------------------------------------------------------- the right panel and the bottom bar

        void BuildRight()
        {
            int kind = _b.SelectedKind;
            string signature = kind + ":" + _b.SelectedNumber + ":" + _b.Version;
            if (signature == _rightSignature) return;
            _rightSignature = signature;
            Clear(_rightBody);

            Text(_rightBody, "Властивості", 34f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 54f);
            if (kind == 0)
            {
                Text(_rightBody, "Нічого не вибрано.", 24f, TextC, FontStyles.Normal, TextAlignmentOptions.Left, 40f);
                Text(_rightBody, "Клацніть стіну на 2D плані, щоб побачити й змінити її розміри.", 21f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 80f);
                Spacer(_rightBody, 8f);
                Text(_rightBody, "Квартира", 24f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 36f);
                Text(_rightBody,
                    "Зовнішніх стін: " + _b.WallCount + "\nВнутрішніх стін: " + _b.InnerCount + "\nПлоща: " + (_b.Area > 0f ? _b.Area.ToString("0.0", CultureInfo.InvariantCulture) + " м²" : "контур не замкнено"),
                    22f, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft, 110f);
                return;
            }

            bool inner = kind == 2;
            Text(_rightBody, (inner ? "Внутрішня стіна №" : "Зовнішня стіна №") + _b.SelectedNumber, 26f, Accent, FontStyles.Bold, TextAlignmentOptions.Left, 40f);
            _b.SelectedFields(out var a, out var h, out var c);
            string[] labels = inner ? new[] { "Довжина, м", "Висота, м", "Товщина, м" } : new[] { "Ширина, м", "Висота, м", "Кут у кінці стіни, °" };
            string va = a, vb = h, vc = c;
            Text(_rightBody, labels[0], 20f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 28f);
            Field(_rightBody, "", va, 60f, v => va = v);
            Text(_rightBody, labels[1], 20f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 28f);
            Field(_rightBody, "", vb, 60f, v => vb = v);
            Text(_rightBody, labels[2], 20f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 28f);
            Field(_rightBody, "", vc, 60f, v => vc = v);
            Spacer(_rightBody, 6f);
            Btn(_rightBody, "Застосувати", 62f, Accent, Color.white, () => _b.ApplySelectedFields(va, vb, vc), 24f);
            Btn(_rightBody, "Видалити стіну", 56f, Panel, Bad, () => _b.DeleteSelectedAny(), 22f);
        }

        void RefreshBottom()
        {
            _bottomName.text = _b.Ready ? _b.ProjectName : "Немає проєкту";
            _bottomSub.text = _b.Ready ? (_b.Closed ? "Контур замкнено" : "Контур ще не замкнено") : "Відкрийте або створіть проєкт";
            _bottomArea.text = _b.Area > 0f ? _b.Area.ToString("0.0", CultureInfo.InvariantCulture) + " м²" : "— м²";
            _bottomWalls.text = _b.WallCount + " стін · " + _b.InnerCount + " внутр.";
            _bottomUpdated.text = "Оновлено: " + _updated.ToString("dd.MM.yyyy, HH:mm", CultureInfo.InvariantCulture);
        }

        // ---------------------------------------------------------------- generated sprites

        static Sprite MakeRounded(int radius)
        {
            int size = radius * 2 + 8;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(Mathf.Abs(x + 0.5f - size * 0.5f) - (size * 0.5f - radius), 0f);
                    float dy = Mathf.Max(Mathf.Abs(y + 0.5f - size * 0.5f) - (size * 0.5f - radius), 0f);
                    px[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f));
                }
            }

            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }

        // Simple line icons drawn from segments and rings (white; the Image tints them).
        Sprite Icon(string name)
        {
            if (_icons.TryGetValue(name, out var cached)) return cached;
            const int n = 96;
            var segs = new List<Vector2[]>();
            var rings = new List<Vector3>();   // x, y = centre, z = radius
            var c = new Vector2(48f, 48f);
            switch (name)
            {
                case "cube":
                    var hex = new Vector2[6];
                    for (int i = 0; i < 6; i++) { float a = Mathf.Deg2Rad * (30f + 60f * i); hex[i] = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 34f; }
                    for (int i = 0; i < 6; i++) segs.Add(new[] { hex[i], hex[(i + 1) % 6] });
                    segs.Add(new[] { c, hex[1] });
                    segs.Add(new[] { c, hex[3] });
                    segs.Add(new[] { c, hex[5] });
                    break;
                case "room":
                    segs.Add(new[] { new Vector2(20f, 20f), new Vector2(20f, 76f) });
                    segs.Add(new[] { new Vector2(20f, 76f), new Vector2(76f, 76f) });
                    segs.Add(new[] { new Vector2(76f, 76f), new Vector2(76f, 20f) });
                    segs.Add(new[] { new Vector2(76f, 20f), new Vector2(58f, 20f) });
                    segs.Add(new[] { new Vector2(38f, 20f), new Vector2(20f, 20f) });
                    break;
                case "user":
                    rings.Add(new Vector3(48f, 62f, 15f));
                    var sh = new List<Vector2>();
                    for (int i = 0; i <= 12; i++) { float a = Mathf.Deg2Rad * (180f * i / 12f); sh.Add(new Vector2(48f + Mathf.Cos(a) * 30f, 14f + Mathf.Sin(a) * 28f)); }
                    for (int i = 0; i < 12; i++) segs.Add(new[] { sh[i], sh[i + 1] });
                    segs.Add(new[] { sh[0], sh[12] });
                    break;
                case "material":
                    rings.Add(new Vector3(48f, 48f, 32f));
                    rings.Add(new Vector3(48f, 48f, 15f));
                    break;
                case "style":
                    segs.Add(new[] { new Vector2(48f, 14f), new Vector2(82f, 48f) });
                    segs.Add(new[] { new Vector2(82f, 48f), new Vector2(48f, 82f) });
                    segs.Add(new[] { new Vector2(48f, 82f), new Vector2(14f, 48f) });
                    segs.Add(new[] { new Vector2(14f, 48f), new Vector2(48f, 14f) });
                    break;
                case "back":
                case "forward":
                    float dir = name == "back" ? -1f : 1f;
                    var tip = new Vector2(48f + dir * 30f, 48f);
                    segs.Add(new[] { new Vector2(48f - dir * 30f, 48f), tip });
                    segs.Add(new[] { tip, tip + new Vector2(-dir * 20f, 20f) });
                    segs.Add(new[] { tip, tip + new Vector2(-dir * 20f, -20f) });
                    break;
                case "sun":
                    rings.Add(new Vector3(48f, 48f, 14f));
                    for (int i = 0; i < 8; i++)
                    {
                        float a = Mathf.Deg2Rad * 45f * i;
                        var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                        segs.Add(new[] { c + d * 25f, c + d * 37f });
                    }

                    break;
                case "moon":
                    // a crescent: the outer arc on the left, and an inner arc cut out of it
                    var outer = new List<Vector2>();
                    var cut = new List<Vector2>();
                    for (int i = 0; i <= 24; i++)
                    {
                        float a = Mathf.Deg2Rad * (70f + 220f * i / 24f);
                        outer.Add(new Vector2(48f + Mathf.Cos(a) * 32f, 48f + Mathf.Sin(a) * 32f));
                        float b = Mathf.Deg2Rad * (110.3f + 139.4f * i / 24f);
                        cut.Add(new Vector2(70f + Mathf.Cos(b) * 32.1f, 48f + Mathf.Sin(b) * 32.1f));
                    }

                    for (int i = 0; i < 24; i++) { segs.Add(new[] { outer[i], outer[i + 1] }); segs.Add(new[] { cut[i], cut[i + 1] }); }
                    break;
                case "menu":
                    for (int i = 0; i < 3; i++) segs.Add(new[] { new Vector2(16f, 28f + i * 20f), new Vector2(80f, 28f + i * 20f) });
                    break;
                case "eye":
                    var upper = new List<Vector2>();
                    var lower = new List<Vector2>();
                    for (int i = 0; i <= 16; i++)
                    {
                        float ex = 12f + 72f * i / 16f;
                        float eh = 24f * Mathf.Sin(Mathf.PI * i / 16f);
                        upper.Add(new Vector2(ex, 48f + eh));
                        lower.Add(new Vector2(ex, 48f - eh));
                    }

                    for (int i = 0; i < 16; i++) { segs.Add(new[] { upper[i], upper[i + 1] }); segs.Add(new[] { lower[i], lower[i + 1] }); }
                    rings.Add(new Vector3(48f, 48f, 9f));
                    break;
                case "pencil":
                    segs.Add(new[] { new Vector2(22f, 22f), new Vector2(28f, 44f) });
                    segs.Add(new[] { new Vector2(22f, 22f), new Vector2(44f, 28f) });
                    segs.Add(new[] { new Vector2(28f, 44f), new Vector2(70f, 82f) });
                    segs.Add(new[] { new Vector2(44f, 28f), new Vector2(82f, 70f) });
                    segs.Add(new[] { new Vector2(70f, 82f), new Vector2(82f, 70f) });
                    break;
                default:
                    rings.Add(new Vector3(48f, 48f, 18f));
                    for (int i = 0; i < 8; i++)
                    {
                        float a = Mathf.Deg2Rad * 45f * i;
                        var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                        segs.Add(new[] { c + d * 27f, c + d * 38f });
                    }

                    break;
            }

            var px = new Color32[n * n];
            const float half = 3.2f;
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    float d = float.MaxValue;
                    foreach (var s in segs)
                    {
                        var ab = s[1] - s[0];
                        float t = Mathf.Clamp01(Vector2.Dot(p - s[0], ab) / ab.sqrMagnitude);
                        d = Mathf.Min(d, Vector2.Distance(p, s[0] + ab * t));
                    }

                    foreach (var r in rings) d = Mathf.Min(d, Mathf.Abs(Vector2.Distance(p, new Vector2(r.x, r.y)) - r.z));
                    px[y * n + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(half - d + 0.5f));
                }
            }

            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(px);
            tex.Apply();
            var sprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            _icons[name] = sprite;
            return sprite;
        }
    }
}
