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
    public partial class EditorShell : MonoBehaviour
    {
        // sizes in reference pixels (the canvas scales from 1920 x 1080)
        const float TopH = 88f, BottomH = 70f, RailW = 120f, RightW = 0f, ToolbarH = 0f;

        // the left panel is wider on the furniture page: the catalog shows three cards in a row
        float LeftW => _page == Page.EditFurniture || _page == Page.EditFinish ? 600f : _page == Page.Chat ? 520f : 360f;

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

        enum Page { ViewSimple, ViewTech, ViewEmpty, EditFurniture, EditTech, EditWalls, EditFinish, Chat }

        ApartmentWallBuilder _b;
        TMP_FontAsset _font;
        Canvas _canvas;
        Sprite _round, _logo;
        readonly Dictionary<string, Sprite> _icons = new Dictionary<string, Sprite>();

        RectTransform _leftBody, _rightBody;
        TMP_Text _toast, _bottomName, _bottomSub, _bottomArea, _bottomWalls, _bottomUpdated, _bottomCloud;
        Button _undoButton, _redoButton;
        readonly List<Button> _tabButtons = new List<Button>();
        int _railClicks;   // how many times a rail button was pressed (the tutorial waits for a press)
        readonly List<Button> _railButtons = new List<Button>();
        readonly List<Button> _toolbarButtons = new List<Button>();

        Page _page = Page.EditWalls;
        int _tab = 1;
        int _lastVersion = -1;
        string _lastMessage = "";
        string _rightSignature = "";
        float _toastUntil;
        readonly Vector3[] _toastCorners = new Vector3[4];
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
            new[] { Page.EditFurniture, Page.EditTech, Page.EditWalls, Page.EditFinish, Page.Chat },
        };
        static readonly string[][] RailNames =
        {
            new[] { "Простий", "Інфра-структура", "Порожній" },
            new[] { "Меблі", "Інфра-структура", "Стіни", "Оздоблення", "Чат" },
        };
        static readonly string[][] RailIcons =
        {
            new[] { "cube", "gear", "room" },
            new[] { "cube", "gear", "room", "paint", "chat" },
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
            _b.AskHeight = AskHeight;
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
            BuildFloorMenu();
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
            _furnMenuSignature = "";
            _stairsMenu = null;
            _stairsMenuSignature = "";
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
                if (StartShared != null)   // found by its id on the start screen
                {
                    if (!_b.OpenShared(StartShared, StartCopyName)) _b.CreateDraftProject();
                    else if (StartCopyName != null) OnCopyOpened?.Invoke(_b.ProjectName);
                    StartShared = null;
                }
                else if (StartBlank) _b.CreateDraftProject();   // "continue without a project"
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
            UpdateStairsMenu();
            UpdateWarnDialog();
            UpdateCoach();
            UpdateTips();
            ChatTick();

            if (_b.Ready)
            {
                SyncStep();
                string stage = WallsSignature();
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
                    _toastUntil = Time.unscaledTime + ToastSeconds(_lastMessage);
                    FitToast();
                }
            }

            // the right panel is rebuilt at most a few times a second (corners may be dragged at 60 fps)
            if (Time.unscaledTime - _rightBuiltAt > 0.12f)
            {
                _rightBuiltAt = Time.unscaledTime;
                // properties panel removed
            }

            PlaceFloorMenu();
            var toastBox = (RectTransform)_toast.transform.parent;
            toastBox.gameObject.SetActive(Time.unscaledTime < _toastUntil);
            toastBox.anchoredPosition = new Vector2(SideWidth * 0.5f, toastBox.anchoredPosition.y);   // in the middle of the apartment view, never over the panel
            if (toastBox.gameObject.activeSelf)
            {
                toastBox.GetWorldCorners(_toastCorners);   // the canvas is an overlay: these are screen pixels
                _b.MessageArea = new Rect(_toastCorners[0].x, Screen.height - _toastCorners[2].y, _toastCorners[2].x - _toastCorners[0].x, _toastCorners[2].y - _toastCorners[0].y);
            }
            else _b.MessageArea = Rect.zero;
            if (_b.CloudState != _cloudShown) ShowCloudState();
            if (_undoButton != null) _undoButton.interactable = _b.CanUndo;
            if (_redoButton != null) _redoButton.interactable = _b.CanRedo;
        }

        /// <summary>The name typed in "new project" on the start screen: that project is created when the editor opens.</summary>
        public string StartProjectName { get; set; }
        public RemoteProject StartShared { get; set; }   // a project opened by its id
        public string StartCopyName { get; set; }        // the name of the copy when it is a template
        public Action<string> OnCopyOpened;              // a copy of a template was opened: its name
        public bool StartBlank { get; set; }   // open an empty unsaved project

        bool _firstPageChosen;
        float _rightBuiltAt;

        void OnDestroy()
        {
            VoiceStopSafe();
            FramePacer.ModelThinking = false;
            if (_b != null) _b.UseShell = false;
        }

        // The 3D view fills what is left between the bars and the panels.
        void UpdateViewport()
        {
            var cam = Camera.main;
            if (cam == null || _canvas == null) return;
            float k = _canvas.scaleFactor;
            float x0 = SideWidth * k / Screen.width;
            // in the 2D plan the furniture window takes its own strip, so it never lies over the numbers of the plan
            float furn = (_furnMenu != null || _stairsMenu != null) && _b != null && _b.Plan2D ? 352f : 0f;
            if (furn > 0f && _dock == null)
            {
                // the strip beside the plan has no picture of its own: without a cover the last frame would stay there
                var dock = MakeRect("Window Strip", Root, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-furn, BottomH), new Vector2(0f, -TopH));
                dock.SetAsFirstSibling();
                Fill(dock, Bg, false);
                _dock = dock.gameObject;
            }

            if (_dock != null) _dock.SetActive(furn > 0f);
            float x1 = 1f - (RightW + (_coachRoot != null ? CoachDock : 0f) + furn) * k / Screen.width;
            float y0 = BottomH * k / Screen.height;
            float y1 = 1f - (TopH + ToolbarH) * k / Screen.height;
            var r = new Rect(x0, y0, Mathf.Max(0.05f, x1 - x0), Mathf.Max(0.05f, y1 - y0));
            if (cam.rect != r)
            {
                cam.rect = r;
                if (_b != null && _b.Plan2D) _b.Reframe();   // the plan fits the strip that is left
            }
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
            var element = go.GetComponent<LayoutElement>();
            element.preferredHeight = height;
            element.flexibleHeight = 0f;   // a row keeps its height instead of stretching over the free space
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
            // the logo and the name lead back to the project list
            var home = MakeRect("Home", bar, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(20f, -32f), new Vector2(310f, 32f));
            var homeImg = home.gameObject.AddComponent<Image>();
            homeImg.color = new Color(0f, 0f, 0f, 0f);
            home.gameObject.AddComponent<Button>().onClick.AddListener(() => OnHome?.Invoke());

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

            // the light bulb: a step-by-step guide to the program
            var bulbButton = IconButton(bar, "bulb", 60f, new Color(1f, 0.90f, 0.55f), new Color(0.55f, 0.35f, 0f), () => { if (_coachRoot != null) StopCoach(); else StartCoach(); });
            var bulbRect = bulbButton.GetComponent<RectTransform>();
            bulbRect.anchorMin = bulbRect.anchorMax = new Vector2(0f, 0.5f);
            bulbRect.pivot = new Vector2(0f, 0.5f);
            bulbRect.anchoredPosition = new Vector2(540f, 0f);
            bulbRect.sizeDelta = new Vector2(60f, 60f);
            Tip(bulbButton, "Навчання крок за кроком: програма підсвічує, що натиснути, і йде далі, коли ви це зробили.");

            // the book: the manual with the chapters and the frequently asked questions
            var bookButton = IconButton(bar, "book", 60f, new Color(0.89f, 0.87f, 0.99f), new Color(0.31f, 0.20f, 0.82f), ToggleBook);
            var bookRect = bookButton.GetComponent<RectTransform>();
            bookRect.anchorMin = bookRect.anchorMax = new Vector2(0f, 0.5f);
            bookRect.pivot = new Vector2(0f, 0.5f);
            bookRect.anchoredPosition = new Vector2(612f, 0f);
            bookRect.sizeDelta = new Vector2(60f, 60f);
            Tip(bookButton, "Інструкція: книжечка з розділами, прикладами та частими запитаннями.");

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
            SideButton(right, "Переглянути у VR", 300f, Accent, Color.white, () => ShowToast(_b.StartVrLive()));   // the headset opens this project and follows its changes live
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
        public Action OnHome;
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
                var b = Btn(_railColumn, "", 128f, Bg, TextC, () => { _railClicks++; RailClick(RailPages[_tab][index]); }, 20f, FontStyles.Normal);
                var icon = MakeRect("Icon", b.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-22f, -64f), new Vector2(22f, -20f));
                var im = icon.gameObject.AddComponent<Image>();
                im.sprite = Icon(RailIcons[_tab][i]);
                im.raycastTarget = false;
                var label = b.GetComponentInChildren<TMP_Text>();
                label.text = RailNames[_tab][i];
                label.fontSize = label.text.Length >= 10 && label.text.IndexOf('-') < 0 ? 16f : 18f;   // a long word has to fit without a break
                label.alignment = TextAlignmentOptions.Bottom;
                label.rectTransform.offsetMin = new Vector2(0f, 8f);
                _railButtons.Add(b);
            }
        }

        // The view buttons (view mode, 2D, 3D) sit in the top bar; the separate tool strip is gone.
        void BuildToolbar()
        {
            // right of the light bulb (540) and the book (612 to 672)
            const float viewX = 696f;
            var group = MakeRect("View Buttons", _topBar, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(viewX, -28f), new Vector2(viewX + 130f + 90f + 90f + 24f, 28f));
            var layout = group.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 12f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;
            layout.childAlignment = TextAnchor.MiddleLeft;

            _twoD = ToolbarButton(group, "2D", 90f, PanelHi, TextC, () => _b.SetPlan(true));
            _threeD = ToolbarButton(group, "3D", 90f, Accent, Color.white, () => { bool again = !_b.Plan2D && _b.ViewModeIndex == 1; _b.SetPlan(false); if (_b.ViewModeIndex == 0 || again) _b.SetViewMode(1); });   // pressed again: the apartment comes back to the middle.   // 3D: look around, turn the apartment

        }

        // The second floor starts with the outer walls of the first one, so the work there begins with its rooms.
        void GoToFloor(int floor)
        {
            _b.UiGoToFloor(floor);
            if (_b.FloorIndex != 1 || _b.InnerCount > 0 || _page != Page.EditWalls || _step != 1) return;
            GoToStep(2);
            _b.Tell("Зовнішні стіни й вікна тут такі, як на 1 поверсі. Намалюйте внутрішні стіни: протягніть мишкою від стіни до стіни.");
        }

        // The place of the stairs is chosen on the walls page, on the plan.
        void AddSecondFloor()
        {
            if (!_b.Ready) return;
            if (_page != Page.EditWalls) ShowPage(Page.EditWalls);
            GoToStep(1);
            _b.UiAddUpper();
        }

        // ---------------------------------------------------------------- the window of the stairs

        GameObject _stairsMenu, _dock;
        bool _stairsAsked;
        string _stairsProblem = "";
        string _stairsMenuSignature = "";

        void UpdateStairsMenu()
        {
            if (_b.StairsAsk != "" && _confirmDialog == null && !_stairsAsked)
            {
                _stairsAsked = true;
                Confirm("Пересунути меблі?", "Сходам тут заважають: " + _b.StairsAsk + ". Програма пересуне їх у тій самій кімнаті, а що не вміститься, прибере. Повернути все можна стрілкою «назад».", "Пересунути й поставити", Accent, () => _b.UiStairsAnswer(true));
            }
            else if (_stairsAsked && _confirmDialog == null)
            {
                _stairsAsked = false;
                if (_b.StairsAsk != "") _b.UiStairsAnswer(false);   // closed without a yes
            }

            // the plan was changed so that the stairs do not fit any more: their window opens and says why
            string problem = _b.Ready ? _b.StairsProblem : "";
            if (problem != _stairsProblem && !_b.StairsPlacing)
            {
                _stairsProblem = problem;
                if (problem != "") _b.UiStairsShow();
            }

            string signature = _b.Ready ? _b.StairsCardSignature : "";
            if (signature == _stairsMenuSignature) return;
            _stairsMenuSignature = signature;
            if (_stairsMenu != null) Destroy(_stairsMenu);
            _stairsMenu = null;
            if (signature == "") { UpdateViewport(); return; }

            bool placing = _b.StairsPlacing;
            string wrong = placing ? _b.StairsPlaceReason : _b.StairsProblem;
            var card = MakeRect("Stairs Window", Root, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-344f, -(TopH + 634f)), new Vector2(-24f, -(TopH + 24f)));
            _stairsMenu = card.gameObject;
            UpdateViewport();
            Fill(card, Panel, true);
            var body = Stack(card, "Body", 10f, new RectOffset(22, 22, 20, 20));
            Stretch(body);
            Heading(body, "Сходи", 24f, TextC, () => "Виберіть форму й ширину, наведіть сходи на місце й клацніть. Зелені — поміщаються, червоні — ні. R повертає, біля стіни сходи стають упритул. Меблі й розетки на сходах і перед ними не ставляться.", 34f, false);
            Text(body, wrong != "" ? char.ToUpper(wrong[0]) + wrong.Substring(1) : placing ? "Тут поміщаються" : "Сходи стоять правильно", 17f, wrong == "" ? Good : placing && _b.StairsPlaceIsGood ? Hex("C77A0A") : Bad, FontStyles.Bold, TextAlignmentOptions.Left, 46f);
            Text(body, "Форма", 17f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 22f);
            var shapes = Row(body, 44f, 8f);
            string[] names = { "Прямі", "Кутові", "Подвійні" };
            string[] tips = { "Один прямий марш.", "Два марші з поворотом на 90° (буква Г).", "Два марші поруч, з розворотом (буква П): найкоротші." };
            for (int i = 0; i < 3; i++)
            {
                int shape = i;
                bool on = _b.StairsShape == i;
                Tip(Btn(shapes, names[i], 44f, on ? AccentDim : PanelHi, on ? Accent : TextC, () => _b.UiStairsShape(shape), 15f), tips[i]);
            }

            Text(body, "Ширина маршу, м", 17f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 22f);
            var widths = Row(body, 44f, 8f);
            foreach (float width in new[] { 0.8f, 0.9f, 1f, 1.2f })
            {
                float w = width;
                bool on = Mathf.Abs(_b.StairsWidth - w) < 0.01f;
                Btn(widths, w.ToString("0.0", CultureInfo.InvariantCulture), 44f, on ? AccentDim : PanelHi, on ? Accent : TextC, () => _b.UiStairsWidth(w), 17f);
            }

            var turns = Row(body, 44f, 8f);
            Tip(Btn(turns, "Повернути", 44f, PanelHi, TextC, () => _b.UiStairsTurn(), 16f), "Повертає сходи на 90° (клавіша R).");
            Tip(Btn(turns, "Віддзеркалити", 44f, PanelHi, TextC, () => _b.UiStairsMirror(), 16f), "Поворот сходів — в інший бік.");
            if (placing)
            {
                Tip(Btn(body, "Знайти місце", 46f, PanelHi, TextC, () => _b.UiStairsFind(), 18f), "Програма сама знайде вільне місце біля стіни.");
                Btn(body, "Поставити тут", 52f, Accent, Color.white, () => _b.UiStairsPut(), 20f).interactable = _b.StairsPlaceIsGood;
                Btn(body, "Скасувати", 46f, PanelHi, Muted, () => _b.UiStairsClose(), 18f);
            }
            else
            {
                bool below = _b.FloorIndex == 0;
                Btn(body, below ? "Перейти на 2 поверх →" : "← Перейти на 1 поверх", 52f, Accent, Color.white, () => GoToFloor(below ? 1 : 0), 18f);
                Tip(Btn(body, "Перенести", 46f, PanelHi, TextC, () => { if (_page != Page.EditWalls) ShowPage(Page.EditWalls); _b.UiStairsMove(); }, 18f), "Сходи знову стануть на курсор: клацніть нове місце.");
                Btn(body, "Прибрати 2 поверх", 46f, PanelHi, Bad, AskRemoveUpper, 18f);
                Btn(body, "Закрити", 46f, PanelHi, Muted, () => _b.UiStairsClose(), 18f);
            }
        }

        void AskRemoveUpper() =>
            Confirm("Прибрати 2 поверх?", "Разом зі сходами зникне все, що на ньому є: " + _b.UpperSummary + ". Повернути можна стрілкою «назад» на 1 поверсі.", "Так, прибрати", Hex("D64545"), () => _b.UiRemoveUpper());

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
            _bottomUpdated = StatText(bar, 900f, 340f);
            _bottomCloud = StatText(bar, 1250f, 620f);
            ShowCloudState();
        }

        CloudState _cloudShown;

        // Is the open project in the account? Always in sight, so nobody closes the program with a change that is only here.
        void ShowCloudState()
        {
            _cloudShown = _b.CloudState;
            switch (_cloudShown)
            {
                case CloudState.Saved: _bottomCloud.text = "Збережено в акаунті"; _bottomCloud.color = Good; break;
                case CloudState.Saving: _bottomCloud.text = "Зберігаємо в акаунт…"; _bottomCloud.color = Muted; break;
                case CloudState.Waiting: _bottomCloud.text = "Ще не в акаунті: спробуємо знову протягом хвилини"; _bottomCloud.color = Bad; break;
                case CloudState.NotSignedIn: _bottomCloud.text = "Лише на цьому комп'ютері: ви не ввійшли в акаунт"; _bottomCloud.color = Bad; break;
                default: _bottomCloud.text = ""; break;
            }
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
            string signature = open ? _b.SelectedFurnitureName + "|" + Mathf.RoundToInt(_b.SelectedFurnitureAngle) + "|" + Mathf.RoundToInt(_b.SelectedFurnitureHeight * 100f) : "";
            if (signature == _furnMenuSignature) return;
            _furnMenuSignature = signature;
            if (_furnMenu != null) Destroy(_furnMenu);
            _furnMenu = null;
            if (!open) { UpdateViewport(); return; }

            var card = MakeRect("Furniture Window", Root, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-344f, -(TopH + 590f)), new Vector2(-24f, -(TopH + 24f)));
            _furnMenu = card.gameObject;
            UpdateViewport();
            Fill(card, Panel, true);
            var body = Stack(card, "Body", 12f, new RectOffset(22, 22, 20, 20));
            Stretch(body);
            Heading(body, _b.SelectedFurnitureName, 22f, TextC, () => "Щоб повернути: затисніть праву кнопку миші на меблях і тягніть убік. Також , і . повертають на 90°, Q і E на 15°, R на 90°. PageUp і PageDown змінюють висоту.", 84f, false);
            Text(body, "Кут: " + Mathf.RoundToInt(_b.SelectedFurnitureAngle) + "°", 19f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 26f);
            Text(body, "Висота над підлогою: " + _b.SelectedFurnitureHeight.ToString("0.00", CultureInfo.InvariantCulture) + " м", 19f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 30f);
            var lift = Row(body, 46f, 10f);
            Btn(lift, "Нижче", 46f, PanelHi, TextC, () => _b.UiLiftFurniture(-0.1f), 18f);
            Btn(lift, "Вище", 46f, PanelHi, TextC, () => _b.UiLiftFurniture(0.1f), 18f);
            Tip(Btn(body, _b.SelectedFurnitureHung ? "Зняти зі стіни" : "Повісити на стіну", 46f, PanelHi, TextC, () => _b.UiHangOnWall(), 18f), "Притискає меблі до найближчої стіни й піднімає їх на 1,4 м. Меблі мають стояти поруч зі стіною. Повторне натискання опускає їх на підлогу.");
            Btn(body, "Видалити", 52f, PanelHi, Bad, () => _b.UiDeleteFurniture(), 21f);
            Btn(body, "Закрити", 46f, PanelHi, Muted, () => _b.CloseFurnitureMenu(), 18f);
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
        public Action<string> OnProjectDeleted;   // the id of the project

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

            var card = MakeRect("Card", catcher, Vector2.zero, Vector2.zero, new Vector2(24f, BottomH + 8f), new Vector2(464f, BottomH + 302f));
            Fill(card, Panel, true);
            var body = Stack(card, "Body", 12f, new RectOffset(26, 26, 22, 22));
            Stretch(body);
            string name = _b.ProjectName;
            Text(body, name, 28f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 40f);
            Spacer(body, 4f);
            Btn(body, "Назва та ID проєкту", 58f, PanelHi, TextC, () => { CloseAccountMenu(); AskRename(name); }, 22f);
            Btn(body, "Готові проєкти", 58f, PanelHi, TextC, () => { CloseAccountMenu(); OpenTemplates(); }, 22f);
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
            var card = MakeRect("Card", dim, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-340f, -302f), new Vector2(340f, 302f));
            Fill(card, Panel, true);
            var body = Stack(card, "Body", 14f, new RectOffset(36, 36, 28, 28));
            Stretch(body);
            Text(body, "Назва та ID проєкту", 36f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 54f);
            var field = Field(body, "Назва", oldName, 64f, null);
            var error = Text(body, "", 20f, Bad, FontStyles.Normal, TextAlignmentOptions.Left, 26f);
            ProjectIdBlock(body);
            var shown = _b.FollowOpenProject();   // the agent may open another project while the window is open
            Action save = () =>
            {
                string n = (field.text ?? "").Trim();
                if (n.Length == 0) { error.text = "Введіть назву проєкту."; return; }
                if (n != oldName)
                {
                    for (int i = 0; i < _b.ProjectCount; i++)
                        if (_b.ProjectNameAt(i) == n) { error.text = "Проєкт з такою назвою вже є."; return; }
                    int renamed = shown();
                    if (renamed < 0) { error.text = "Цього проєкту вже немає у списку."; return; }
                    _b.RenameProjectAt(renamed, n);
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
            string id = _b.ProjectId;
            _b.DeleteProjectAt(_b.CurrentProject);
            _b.SaveNow();
            if (OnProjectDeleted != null) { OnProjectDeleted(id); return; }   // the start screen takes over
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

        // Full-screen question before a walk: the walker's height, so the camera sits at the right eye level.
        void AskHeight(Action go)
        {
            if (_confirmDialog != null) return;
            _b.HideGuiOverlay = true;
            var dim = MakeRect("Height Dialog", Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _confirmDialog = dim.gameObject;
            Fill(dim, new Color(0.06f, 0.05f, 0.14f, 0.97f), false);
            var card = MakeRect("Card", dim, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-380f, -250f), new Vector2(380f, 250f));
            var body = Stack(card, "Body", 18f, new RectOffset(36, 36, 20, 20));
            Stretch(body);
            Text(body, "Ваш зріст", 48f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center, 70f);
            Text(body, "Камера підлаштується під нього, щоб ви бачили квартиру на своєму рівні очей.", 24f, new Color(0.8f, 0.8f, 0.9f), FontStyles.Normal, TextAlignmentOptions.Center, 76f);
            string typed = ((int)_b.PersonHeightCm).ToString();
            var field = Field(body, "Зріст, см", typed, 72f, v => typed = v);
            var error = Text(body, "", 22f, Hex("FF8A8A"), FontStyles.Normal, TextAlignmentOptions.Center, 30f);
            Action start = () =>
            {
                if (!float.TryParse(typed.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var cm) || cm < 100f || cm > 220f)
                {
                    error.text = "Введіть зріст у сантиметрах: від 100 до 220.";
                    return;
                }

                _b.PersonHeightCm = cm;
                CloseConfirm();
                if (!_sideHidden) { _sideHidden = true; ApplySide(); }   // the left side folds away for the walk
                go?.Invoke();
            };
            field.onSubmit.AddListener(_ => start());
            Btn(body, "Ок", 64f, Accent, Color.white, () => start(), 26f);
            Btn(body, "Скасувати", 54f, PanelHi, TextC, CloseConfirm, 22f);
            field.onFocusSelectAll = true;
            StartCoroutine(FocusLater(field));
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
            _toast.rectTransform.offsetMin = new Vector2(28f, 14f);
            _toast.rectTransform.offsetMax = new Vector2(-28f, -14f);
            box.gameObject.SetActive(false);
        }

        void ShowToast(string text)
        {
            _toast.text = text;
            _toast.color = TextC;
            _toastUntil = Time.unscaledTime + Mathf.Max(4f, ToastSeconds(text) - 2f);
            FitToast();
        }

        // a long text stays long enough to be read
        static float ToastSeconds(string text) => Mathf.Clamp(3f + text.Length / 16f, 6f, 16f);

        // The box is as high as its text needs and never wider than the apartment view beside the panel; it grows upwards.
        void FitToast()
        {
            var box = (RectTransform)_toast.transform.parent;
            float width = Mathf.Min(920f, ((RectTransform)Root).rect.width - SideWidth - 48f);
            float height = Mathf.Max(76f, _toast.GetPreferredValues(_toast.text, width - 56f, 0f).y + 32f);
            box.offsetMin = new Vector2(-width * 0.5f, BottomH + 24f);
            box.offsetMax = new Vector2(width * 0.5f, BottomH + 24f + height);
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

        float _leftWidthApplied = -1f;

        // widens or narrows the left panel for the page (the 3D view and the plan follow it)
        void ApplyLeftWidth()
        {
            if (_leftPanel == null) return;
            float width = LeftW;
            if (Mathf.Approximately(width, _leftWidthApplied)) return;
            bool first = _leftWidthApplied < 0f;
            _leftWidthApplied = width;
            var background = (RectTransform)_leftPanel.parent;
            background.offsetMax = new Vector2(RailW + width, background.offsetMax.y);
            if (first || _b == null) return;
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
            ApplyLeftWidth();
            if (tab == 0) _lastViewPage = page; else _lastEditPage = page;

            // what is drawn follows the page: the viewing pages choose the layer view, editing always shows the simple one
            _b.SetWallPoints(page == Page.EditWalls || page == Page.EditFurniture, page == Page.EditWalls);
            _b.SetFinishPage(page == Page.EditFinish);
            _b.SetLayerView(page == Page.ViewTech || page == Page.EditTech ? 1 : page == Page.ViewEmpty ? 2 : 0);
            if (page != Page.EditTech) _b.InfraSetEditNet(-1);
            if (page != Page.EditFurniture) _b.UiEndDoorPick();

            if (_b.Ready && _stepProject != null) _b.SetEditStage(page == Page.EditWalls ? _step : 0);

            if (tabChanged) RebuildRail();
            RefreshChrome();
            BuildLeft();
        }

        void RefreshAll()
        {
            RefreshChrome();
            if (_page == Page.EditWalls) RefreshRoomStatus(); else if (_page == Page.EditFinish) RefreshFinishRooms(); else if (_page != Page.Chat) BuildLeft();   // the chat page keeps what was typed and the stream that is coming in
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
                RefreshFloorMenu();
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
                case Page.EditFinish: BuildFinish(); break;
                case Page.Chat: BuildChat(); break;
                default: BuildRoom(); break;
            }
        }

        void Title(string text) => Title(text, (Func<string>)null);

        // The walls page goes in three steps: 1 the exterior contour, 2 the interior walls and the rooms, 3 doors and
        // windows. Steps 2 and 3 open once the contour is closed; each has its own tools and "back / next" at the bottom.
        int _step = 1;
        object _stepProject;
        string _stageSignature = "";

        static readonly string[] StepNames = { "Контур", "Кімнати", "Двері, вікна" };
        static readonly string[] StepTitles = { "Зовнішні стіни", "Внутрішні стіни", "Двері та вікна" };

        // Keeps the step in line with the project: another apartment starts where it was left off, an opened contour goes back to step 1.
        void SyncStep()
        {
            if (_b.ProjectKey != _stepProject)
            {
                _stepProject = _b.ProjectKey;
                _step = _b.Closed ? 2 : 1;
                _b.SetEditStage(0);
                if (_page == Page.EditWalls) EnterStep(_step);
                return;
            }

            if (!_b.Closed && _step != 1) _step = 1;
            _b.SetEditStage(_page == Page.EditWalls ? _step : 0);
        }

        void GoToStep(int step)
        {
            if (!_b.Ready || (step > 1 && !_b.Closed)) return;
            _step = step;
            EnterStep(step);
            BuildLeft();
        }

        // A step starts in the top view with the tool that is most likely wanted.
        void EnterStep(int step)
        {
            _b.SetEditStage(step);
            _b.SetPlan(true);
            if (step == 2) _b.UiSetTool(_b.InnerCount == 0 ? 1 : 0);
            else if (step == 3) _b.UiSetTool(2);
            _lastMessage = _b.Message;   // the panel already says what to do, no pop-up for it
        }

        // Changes whenever something shown on the walls panel changes.
        string WallsSignature()
        {
            string fields = "";
            if (_b.SelectedKind == 1 || _b.SelectedKind == 2)
            {
                _b.SelectedFields(out var a, out var h, out var c);
                fields = a + "," + h + "," + c;
            }

            return _step + "|" + _b.Guiding + "|" + _b.ActiveTool + "|" + _b.SelectionSignature + "|" + fields + "|" + _b.Closed + "|" + _b.WallCount + "|" +
                   _b.InnerCount + "|" + _b.HasSecondFloor + _b.FloorIndex + "|" + _b.OpeningCount(false) + "|" + _b.OpeningCount(true) + "|" + _b.RoomSignature;
        }

        void BuildRoom()
        {
            if (!_b.Ready)
            {
                Title("Стіни");
                Text(_leftBody, "Спочатку відкрийте проєкт.", 22f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 56f);
                return;
            }

            BuildStepper();
            // what to do now is not written on the page: it is the hint behind the "?" (it follows the step and the tool)
            Title(StepTitles[_step - 1], _b.Guiding ? null : (Func<string>)RoomHeadline);
            if (_step == 1) BuildContourStep();
            else if (_step == 2) BuildInnerStep();
            else BuildOpeningStep();
        }

        // The three numbered steps at the top: the current one is filled, the ones that cannot be opened yet are grey.
        void BuildStepper()
        {
            var row = Row(_leftBody, 66f, 8f);
            for (int i = 1; i <= 3; i++)
            {
                int step = i;
                bool on = _step == i, open = i == 1 || _b.Closed;
                var b = Btn(row, "<size=24>" + i + "</size>\n" + StepNames[i - 1], 66f, on ? Accent : open ? AccentDim : PanelHi, on ? Color.white : open ? Accent : Muted, () => GoToStep(step), 14f);
                b.interactable = open;
                b.GetComponent<LayoutElement>().preferredWidth = 0f;
                b.GetComponent<LayoutElement>().flexibleWidth = 1f;
            }
        }

        // Pushes what follows to the bottom of the panel.
        void PushDown()
        {
            var go = new GameObject("Push", typeof(RectTransform), typeof(LayoutElement));
            go.transform.SetParent(_leftBody, false);
            go.GetComponent<LayoutElement>().flexibleHeight = 1f;
        }

        void StepFooter(int back, string nextText, Action next, bool nextOn)
        {
            PushDown();
            var b = Btn(_leftBody, nextText, 60f, nextOn ? Accent : PanelHi, nextOn ? Color.white : Muted, next, 20f);
            b.interactable = nextOn;
            if (back > 0) Btn(_leftBody, "← Назад: " + StepTitles[back - 1].ToLowerInvariant(), 44f, PanelHi, TextC, () => GoToStep(back), 17f);
        }

        void ToolButton(Transform row, int tool, string name, string tip = null)
        {
            bool on = _b.ActiveTool == tool;
            var button = Btn(row, name, 56f, on ? Accent : PanelHi, on ? Color.white : TextC, () => { _b.UiSetTool(tool); BuildLeft(); }, 19f);
            if (tip != null) Tip(button, tip);
        }

        void Label(string text) => Text(_leftBody, text, 18f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 24f);

        // Two small labelled fields side by side.
        void FieldPair(string labelA, string valueA, Action<string> onA, string labelB, string valueB, Action<string> onB)
        {
            var labels = Row(_leftBody, 24f);
            Text(labels, labelA, 17f, Muted, FontStyles.Normal, TextAlignmentOptions.Left);
            Text(labels, labelB ?? "", 17f, Muted, FontStyles.Normal, TextAlignmentOptions.Left);
            var fields = Row(_leftBody, 50f);
            Field(fields, "", valueA, 50f, onA);
            if (labelB != null) Field(fields, "", valueB, 50f, onB); else Spacer(fields, 0f);
        }

        // ---- step 1: the exterior contour

        void BuildContourStep()
        {
            if (_b.SelectedKind == 1)
            {
                _b.SelectedFields(out var width, out var height, out var angle);
                Text(_leftBody, "Стіна №" + _b.SelectedNumber, 24f, Accent, FontStyles.Bold, TextAlignmentOptions.Left, 32f);
                FieldPair("Ширина, м", width, v => width = v, "Висота, м", height, v => height = v);
                FieldPair("Кут у кінці стіни, °", angle, v => angle = v, null, null, null);
                Btn(_leftBody, "Застосувати", 52f, Accent, Color.white, () => _b.ApplySelectedFields(width, height, angle), 22f);
                Btn(_leftBody, "Видалити стіну", 46f, PanelHi, Bad, () => { _b.DeleteSelectedAny(); BuildLeft(); }, 20f);
            }
            else if (!_b.Closed)
            {
                FieldPair("Ширина, м", _wallWidth, v => _wallWidth = v, "Висота, м", _wallHeight, v => _wallHeight = v);
                Label("Поворот після стіни, °");
                var angles = Row(_leftBody, 50f);
                Field(angles, "90", _wallAngle, 50f, v => _wallAngle = v);
                foreach (var preset in new[] { "90", "270" })
                {
                    string value = preset;
                    Btn(angles, value + "°", 50f, _wallAngle == value ? AccentDim : PanelHi, _wallAngle == value ? Accent : TextC, () => { _wallAngle = value; BuildLeft(); }, 19f);
                }

                _buildButton = Btn(_leftBody, "+ Побудувати стіну", 64f, Accent, Color.white, () => _b.UiAddWall(_wallWidth, _wallHeight, _wallAngle), 24f);
                Tip(_buildButton, "Додає стіну із заданою шириною й повертає на заданий кут. Вводьте стіни по черзі, проти годинникової стрілки.");
                var r1 = Row(_leftBody, 50f);
                Tip(Btn(r1, "Замкнути контур", 50f, PanelHi, TextC, () => _b.UiCloseContour(), 17f), "З'єднує останню стіну з першою. Після цього відкриваються наступні кроки: внутрішні стіни, двері та вікна.");
                Tip(Btn(r1, "Прибрати останню", 50f, PanelHi, TextC, () => _b.UiDeleteLast(), 17f), "Прибирає останню збудовану стіну.");
            }
            else
            {
                Text(_leftBody, "Контур замкнено: " + ApartmentWallBuilder.WallsText(_b.WallCount) + ", " + _b.Area.ToString("0.0", CultureInfo.InvariantCulture) + " м²", 20f, Good, FontStyles.Bold, TextAlignmentOptions.Left, 56f);
                Btn(_leftBody, "Прибрати останню стіну", 46f, PanelHi, TextC, () => _b.UiDeleteLast(), 17f);
                Tip(Btn(_leftBody, _b.HasSecondFloor ? "Сходи й 2 поверх" : "+ 2 поверх і сходи", 56f, AccentDim, Accent, AddSecondFloor, 19f),
                    _b.HasSecondFloor ? "Перенести сходи, змінити їхню форму чи ширину, прибрати 2 поверх." : "Додає 2 поверх із таким самим контуром. Спершу виберіть, де будуть сходи.");
            }

            Tip(Btn(_leftBody, "Готова квартира 3А: все одразу", 56f, AccentDim, Accent, AskReadyFlat, 17f), "Одразу будує приклад квартири (стіни, двері та вікна), щоб побачити, як усе працює. Те, що вже накреслено, буде замінено; повернути можна стрілкою «назад».");
            if (_b.WallCount > 0) Tip(Btn(_leftBody, "Стерти все", 44f, PanelHi, Bad, () => _b.UiEraseAll(), 17f), "Стирає весь проєкт: стіни, меблі, мережі та оздоблення. Повернути можна стрілкою «назад» угорі.");
            StepFooter(0, _b.Closed ? "Далі: внутрішні стіни →" : "Спочатку замкніть контур", () => GoToStep(2), _b.Closed);
        }

        // One click builds the whole apartment of the plan; what is already drawn is replaced, so it asks first.
        void AskReadyFlat()
        {
            Action build = () => { _b.UiLoadLayout(); GoToStep(2); _b.UiSetTool(0); BuildLeft(); };
            if (_b.WallCount == 0) build();
            else Confirm("Побудувати квартиру 3А?", "Стіни, двері та вікна цього проєкту буде замінено. Повернути можна стрілкою «назад».", "Так, побудувати", Accent, build);
        }

        // ---- step 2: interior walls and rooms

        void BuildInnerStep()
        {
            if (_b.Guiding) { BuildGuide(); return; }
            Tip(Btn(_leftBody, "Навчання: стіни 3А крок за кроком", 56f, AccentDim, Accent, AskGuide, 17f), "На плані з'являється зелена лінія від точки 1 до точки 2: проведіть по ній мишкою, і стіна стане на місце. Так по черзі всі стіни квартири 3А.");
            var tools = Row(_leftBody, 56f);
            ToolButton(tools, 1, "Малювати стіну", "Натисніть на початку стіни, потягніть до кінця й відпустіть: стіна сама прилипне до сусідніх. Щоб назвати кімнату, клацніть її напис на плані й введіть назву.");
            ToolButton(tools, 0, "Вибрати", "Клацніть стіну, щоб змінити її; кінці можна тягнути, Delete видаляє. Клацніть напис кімнати, щоб вписати назву.");

            if (_b.ActiveTool == 0 && _b.SelectedKind == 2)
            {
                _b.SelectedFields(out var length, out var height, out var thick);
                Text(_leftBody, "Стіна №" + _b.SelectedNumber, 24f, Accent, FontStyles.Bold, TextAlignmentOptions.Left, 32f);
                FieldPair("Довжина, м", length, v => length = v, "Висота, м", height, v => height = v);
                FieldPair("Товщина, м", thick, v => thick = v, null, null, null);
                Btn(_leftBody, "Застосувати", 52f, Accent, Color.white, () => _b.ApplySelectedFields(length, height, thick), 22f);
                Btn(_leftBody, "Видалити стіну", 46f, PanelHi, Bad, () => { _b.DeleteSelectedAny(); BuildLeft(); }, 20f);
            }
            else
            {
                Text(_leftBody, "Кімнати: названо " + _b.NamedRoomCount + " з " + _b.RoomCount, 20f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 30f);
                const int shown = 5;
                for (int i = 0; i < _b.RoomCount && i < shown; i++)
                {
                    int room = i;
                    bool unnamed = _b.RoomName(i).Length == 0;
                    Btn(_leftBody, _b.RoomTitle(i), 38f, unnamed ? AccentDim : PanelHi, unnamed ? Accent : TextC, () => { _b.SetPlan(true); _b.UiEditRoom(room); EventSystem.current.SetSelectedGameObject(null); }, 16f);
                }

                if (_b.RoomCount > shown) Label("Ще " + (_b.RoomCount - shown) + " на плані");
            }

            var extra = Row(_leftBody, 44f);
            Tip(Btn(extra, "Квартира 3А", 44f, PanelHi, TextC, AskReadyFlat, 15f), "Будує приклад квартири 3А. Те, що вже накреслено, буде замінено; повернути можна стрілкою «назад».");
            Tip(Btn(extra, "Очистити", 44f, PanelHi, Bad, () => _b.UiClearInner(), 15f), "Прибирає всі внутрішні стіни. Повернути можна стрілкою «назад».");
            StepFooter(1, "Далі: двері та вікна →", () => GoToStep(3), true);
        }

        // The interior walls of 3A drawn by hand, one at a time, along the green line on the plan.
        void AskGuide()
        {
            Action start = () => { _b.StartGuide(); BuildLeft(); };
            if (_b.InnerCount == 0) start();
            else Confirm("Почати навчання?", "Внутрішні стіни буде прибрано, щоб ви побудували їх самі. Повернути можна стрілкою «назад».", "Так, почати", Accent, start);
        }

        void BuildGuide()
        {
            int built = _b.GuideBuilt, total = _b.GuideTotal;
            if (built < total)
            {
                Heading(_leftBody, "Стіна " + (built + 1) + " з " + total, 28f, Accent, () =>
                    _b.GuideText + "\nДовжина " + _b.GuideLength.ToString("0.00", CultureInfo.InvariantCulture) + " м.\n\n" +
                    "1. Наведіть мишку на зелену точку 1.\n2. Затисніть ліву кнопку.\n3. Протягніть до точки 2.\n4. Відпустіть.", 40f, false);
                Tip(Btn(_leftBody, "Не виходить: поставити за мене", 48f, PanelHi, TextC, () => _b.GuidePlace(), 16f), "Програма сама поставить цю стіну, і навчання піде далі.");
            }
            else
            {
                Text(_leftBody, "Усі стіни побудовано: " + total + "!", 26f, Good, FontStyles.Bold, TextAlignmentOptions.Left, 80f);
            }

            Btn(_leftBody, "Закінчити навчання", 44f, PanelHi, Muted, () => { _b.StopGuide(); _b.UiSetTool(0); BuildLeft(); }, 16f);
            StepFooter(1, "Далі: двері та вікна →", () => GoToStep(3), built == total);
        }

        // ---- step 3: doors and windows

        void BuildOpeningStep()
        {
            var tools = Row(_leftBody, 56f);
            ToolButton(tools, 2, "Двері", "Оберіть ширину та клацніть стіну там, де мають бути двері. Їх можна перетягнути вздовж стіни.");
            ToolButton(tools, 3, "Вікно", "Оберіть ширину та клацніть стіну там, де має бути вікно. Його можна перетягнути вздовж стіни.");
            ToolButton(tools, 0, "Вибрати", "Клацніть двері чи вікно на плані, щоб змінити або видалити (Delete).");

            int tool = _b.ActiveTool;
            if (tool == 2)
            {
                WidthPresets(0, "0.7", "0.8", "0.9", "1.2");
                FieldPair("Ширина, м", _b.GetPlace(0), v => _b.SetPlace(0, v), "Висота, м", _b.GetPlace(1), v => _b.SetPlace(1, v));
                Tip(Btn(_leftBody, "Петлі з іншого боку", 44f, PanelHi, TextC, () => { _b.FlipPlaceHinge(); BuildLeft(); }, 18f), "На плані біла дуга показує, як відкриватимуться двері. Ця кнопка переставляє петлі на інший край отвору.");
                Tip(Btn(_leftBody, "Відкривати в інший бік", 44f, PanelHi, TextC, () => { _b.FlipPlaceSwing(); BuildLeft(); }, 18f), "Двері відкриватимуться в кімнату з другого боку стіни. Бачите це по білій дузі біля курсору.");
            }
            else if (tool == 3)
            {
                WidthPresets(2, "0.9", "1.2", "1.5", "1.8");
                FieldPair("Ширина, м", _b.GetPlace(2), v => _b.SetPlace(2, v), "Висота, м", _b.GetPlace(4), v => _b.SetPlace(4, v));
                FieldPair("Підвіконня, м", _b.GetPlace(3), v => _b.SetPlace(3, v), null, null, null);
            }
            else if (_b.SelectedKind == 3)
            {
                bool window = _b.SelectedOpeningIsWindow;
                _b.OpeningFields(out var ow, out var opos, out var osill, out var oh);
                Text(_leftBody, window ? "Вікно" : "Двері", 24f, Accent, FontStyles.Bold, TextAlignmentOptions.Left, 32f);
                FieldPair("Ширина, м", ow, v => ow = v, "Від початку стіни, м", opos, v => opos = v);
                if (window) FieldPair("Підвіконня, м", osill, v => osill = v, "Висота, м", oh, v => oh = v);
                else FieldPair("Висота, м", oh, v => oh = v, null, null, null);
                if (!window)
                {
                    Tip(Btn(_leftBody, "Модель: " + _b.SelectedDoorModel, 44f, PanelHi, TextC, () => { _catalogKind = DoorCatalog.Kind; _catalogSearch = ""; ShowPage(Page.EditFurniture); }, 17f), "Модель цих дверей. Натисніть, щоб вибрати іншу в каталозі.");
                    Tip(Btn(_leftBody, _b.SelectedDoorClosed ? "Відчинити двері" : "Зачинити двері", 46f, Accent, Color.white, () => { _b.UiToggleSelectedDoor(); BuildLeft(); }, 19f), "Відчиняє чи зачиняє двері. У 3D те саме робить клацання по дверях, а в режимі ходьби клавіша E.");
                    Tip(Btn(_leftBody, "Петлі з іншого боку", 44f, PanelHi, TextC, () => { _b.UiFlipSelectedHinge(); BuildLeft(); }, 18f), "Переставляє петлі на інший край отвору.");
                    Tip(Btn(_leftBody, "Відкривати в інший бік", 44f, PanelHi, TextC, () => { _b.UiFlipSelectedSwing(); BuildLeft(); }, 18f), "Двері відкриватимуться в кімнату з другого боку стіни.");
                }

                Btn(_leftBody, "Застосувати", 52f, Accent, Color.white, () => _b.UiApplyOpening(ow, opos, osill, oh), 22f);
                Btn(_leftBody, window ? "Видалити вікно" : "Видалити двері", 46f, PanelHi, Bad, () => { _b.UiDeleteOpening(); BuildLeft(); }, 20f);
            }

            Text(_leftBody, "Дверей: " + _b.OpeningCount(false) + "  ·  вікон: " + _b.OpeningCount(true), 19f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 30f);
            var clear = Btn(_leftBody, "Очистити двері та вікна", 44f, PanelHi, Bad, () => { _b.UiClearOpenings(); BuildLeft(); }, 17f);
            clear.interactable = _b.OpeningCount(false) + _b.OpeningCount(true) > 0;
            StepFooter(2, "Готово: до меблів →", () => ShowPage(Page.EditFurniture), true);
        }

        // Ready-made widths: one click instead of typing.
        void WidthPresets(int place, params string[] widths)
        {
            Label("Типова ширина, м");
            var row = Row(_leftBody, 46f, 8f);
            foreach (var width in widths)
            {
                string value = width;
                bool on = _b.GetPlace(place) == value;
                Btn(row, value, 46f, on ? AccentDim : PanelHi, on ? Accent : TextC, () => { _b.SetPlace(place, value); BuildLeft(); }, 18f);
            }
        }

        string RoomHeadline()
        {
            int tool = _b.ActiveTool;
            if (_step == 1)
            {
                if (_b.Closed) return "Перевірте розміри: тягніть кути на 2D плані або клацніть стіну чи її довжину.";
                return "Вводьте стіни по черзі, проти годинникової стрілки. Зараз стіна №" + (_b.WallCount + 1) + ".";
            }

            if (_step == 2)
            {
                return tool == 1
                    ? "Натисніть, потягніть і відпустіть. Щоб назвати кімнату, клацніть її напис і введіть назву."
                    : "Клацніть стіну, щоб змінити її; кінці можна тягнути. Клацніть напис кімнати, щоб вписати назву.";
            }

            if (tool == 2) return "Оберіть ширину та клацніть стіну там, де мають бути двері.";
            if (tool == 3) return "Оберіть ширину та клацніть стіну там, де має бути вікно.";
            return "Клацніть двері чи вікно на плані, щоб змінити або видалити.";
        }

        void RefreshRoomStatus()
        {
            if (_roomStatus != null && _b.Ready) _roomStatus.text = RoomHeadline();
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
            Title("Меблі",
                "Оберіть модель у каталозі й клацніть у квартирі, щоб поставити: вона зелена там, де може стояти, і червона там, де не може.\n" +
                "R: повернути; Shift: ставити ще; Alt: вільно, без прилипання; Esc: скасувати.\n\n" +
                "Клацніть меблі в квартирі: вони підсвітяться, клік підніме їх, щоб перемістити. " +
                "Права кнопка миші, затиснута на меблях, і рух убік повертають їх; простий клік правою відкриває маленьке вікно (висота, видалення).");
            KeepCatalogPlace();
            if (_b.FurnitureSelected)
            {
                Text(_leftBody, "Вибрано: " + _b.SelectedFurnitureName, 21f, Accent, FontStyles.Bold, TextAlignmentOptions.Left, 30f);
                Btn(_leftBody, "Видалити меблі", 48f, Panel, Bad, () => { _b.UiDeleteFurniture(); BuildLeft(); }, 21f);
            }

            if (_b.DoorPicking)
            {
                Text(_leftBody, _b.DoorPickTitle, 21f, Accent, FontStyles.Bold, TextAlignmentOptions.Left, 30f);
                var row = Row(_leftBody, 48f, 8f);
                Tip(Btn(row, "На всі двері", 48f, PanelHi, TextC, () => { _b.UiDoorEverywhere(); BuildLeft(); }, 19f), "Ставить ці двері в усі дверні отвори поверху. Щоб змінити одні двері, клацніть на них у квартирі.");
                Btn(row, "Готово", 48f, Accent, Color.white, () => { _b.UiEndDoorPick(); BuildLeft(); }, 19f);
            }

            Field(_leftBody, "Пошук меблів...", _catalogSearch, 56f, v => { _catalogSearch = v; FillCatalog(); });
            _catalogKinds = Stack(_leftBody, "Kinds", 6f, new RectOffset(0, 0, 0, 0));   // the drop-down of kinds: beds, chairs, sofas...
            _catalogStatus = Text(_leftBody, "", 19f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 30f);

            // a scrolling area with the cards in three columns; it takes all the free height of the panel
            var scroll = new GameObject("Catalog", typeof(RectTransform), typeof(ScrollRect), typeof(LayoutElement));
            scroll.transform.SetParent(_leftBody, false);
            var scrollLayout = scroll.GetComponent<LayoutElement>();
            scrollLayout.minHeight = 300f;
            scrollLayout.preferredHeight = 300f;
            scrollLayout.flexibleHeight = 1f;
            var viewport = MakeRect("Viewport", scroll.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            viewport.gameObject.AddComponent<RectMask2D>();
            Fill(viewport, new Color(0f, 0f, 0f, 0.001f), false);
            _catalogGrid = MakeRect("Content", viewport, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            _catalogGrid.pivot = new Vector2(0.5f, 1f);
            var grid = _catalogGrid.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(166f, 190f);
            grid.spacing = new Vector2(10f, 10f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 3;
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
            BackToCatalogPlace();
        }

        async void LoadCatalog()
        {
            _catalogLoading = true;
            try
            {
                _catalog = await AssetraCatalog.LoadAsync();
                DoorCatalog.AddTo(_catalog);
                _catalogError = null;
            }
            catch (Exception exception)
            {
                _catalog = new List<AssetraCatalog.Item>(DoorCatalog.Items);   // the doors come with the program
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
            else if (_catalog == null || _catalog.Count <= DoorCatalog.Items.Count) status = "У Assetra поки немає моделей для VRoom: позначте колекцію «також у VRoom» на сайті.";
            else status = "Моделі Assetra: " + (_catalog.Count - DoorCatalog.Items.Count) + "  ·  двері: " + DoorCatalog.Items.Count;   // how to place them is in the hint of the title
            if (_catalogStatus != null) _catalogStatus.text = status;
            RebuildKinds();
            string search = (_catalogSearch ?? "").Trim();

            if (_catalog == null) return;

            int found = 0;
            foreach (var item in _catalog)
            {
                if (search.Length > 0
                    && item.Title.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) < 0
                    && item.Category.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) < 0) continue;

                if (_catalogKind.Length > 0 && KindOf(item.Title) != _catalogKind) continue;
                var captured = item;
                found++;
                AddCatalogCard(item.Title, item.ImageUrl, null, () =>
                {
                    if (DoorCatalog.IsDoor(captured.Title)) _b.UiPickDoor(DoorCatalog.StyleOf(captured));
                    else _b.PlaceModel(captured.Title, captured.PlayUrl);
                });
            }

            if (_catalogStatus != null && _catalog.Count > 0 && !_catalogLoading && _catalogError == null && (search.Length > 0 || _catalogKind.Length > 0))
                _catalogStatus.text = found == 0 ? "Нічого не знайдено. Спробуйте інше слово або вид «Усі»." : "Знайдено: " + found + " з " + _catalog.Count;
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
            Title("Простий вигляд", "Квартира такою, якою вона є: стіни, підлога й, згодом, меблі.");
            ModeButtons();
        }

        void BuildViewEmpty()
        {
            Title("Порожній вигляд", "Лише зовнішні стіни: без підлоги, внутрішніх стін і меблів.");
            ModeButtons();
        }

        void BuildViewTech()
        {
            Title("Інфраструктура",
                "Увімкніть мережі, які хочете бачити. Стіни стають прозорими, щоб було видно лінії.\n\n" +
                "Схема мереж орієнтовна, за планом квартири 3А: щити, стояки, лінії й точки підключення.");
            for (int i = 0; i < UtilityNames.Length; i++)
            {
                int index = i;
                bool on = _b.UtilityOn(i);
                var chip = Btn(_leftBody, UtilityNames[i], 58f, on ? AccentDim : PanelHi, on ? Accent : TextC, () => _b.ToggleUtility(index), 21f);
                var dot = MakeRect("Color", chip.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(16f, -9f), new Vector2(34f, 9f));
                Fill(dot, on ? ApartmentWallBuilder.UtilityColor(i) : Color.Lerp(ApartmentWallBuilder.UtilityColor(i), Bg, 0.65f), true, false);
                var chipLabel = chip.GetComponentInChildren<TMP_Text>();   // the text starts after the colour dot
                chipLabel.alignment = TextAlignmentOptions.Left;
                chipLabel.rectTransform.offsetMin = new Vector2(48f, chipLabel.rectTransform.offsetMin.y);
            }
        }

        int _editUtility;

        void BuildEditTech()
        {
            Title("Інфраструктура", "Усі мережі за один клік — за планом, назвами кімнат і правилами. Далі кожну можна змінити вручну.");
            Btn(_leftBody, _b.AutoInfraOn ? "Прокласти заново" : "Прокласти все автоматично", 56f, Accent, Color.white, () =>
            {
                ShowToast(_b.AutoInfrastructure());
                BuildLeft();
            }, 20f);
            if (_b.AutoInfraOn) Btn(_leftBody, "Прибрати мережі", 40f, PanelHi, TextC, () => { _b.ClearInfrastructure(); BuildLeft(); }, 17f);

            Text(_leftBody, "Редагувати секцію:", 18f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 28f);
            for (int i = 0; i < UtilityNames.Length; i++)
            {
                int index = i;
                bool on = _b.InfraEditNet == i;
                var netColor = ApartmentWallBuilder.UtilityColor(i);
                Btn(_leftBody, UtilityNames[i], 42f, on ? netColor : Color.Lerp(PanelHi, netColor, 0.35f), on ? Color.white : TextC, () =>
                {
                    if (!_b.AutoInfraOn) { ShowToast("Спочатку натисніть «Прокласти все автоматично»."); return; }
                    _b.InfraSetEditNet(_b.InfraEditNet == index ? -1 : index);
                }, 17f);
            }

            int net = _b.InfraEditNet;
            if (net < 0 || !_b.AutoInfraOn) return;

            // adding a piece: the kinds of the section, two in a row
            Heading(_leftBody, "Додати:", 18f, Muted, () =>
                _b.InfraAddingLabel.Length > 0
                    ? "Клацніть на плані або в 3D, щоб поставити: " + _b.InfraAddingLabel + ". Esc — скасувати."
                    : "Оберіть, що додати, і клацніть на плані. Або клацніть на позначку, щоб вибрати й перетягнути; висоту можна змінити кнопками.", 30f, false);
            var kinds = _b.InfraKindsOf(net);
            for (int k = 0; k < kinds.Count; k += 2)
            {
                var row = Row(_leftBody, 38f, 8f);
                for (int j = k; j < k + 2 && j < kinds.Count; j++)
                {
                    string kind = kinds[j].kind;
                    bool adding = _b.InfraAddingLabel == kinds[j].label;
                    Btn(row, kinds[j].label, 38f, adding ? AccentDim : PanelHi, adding ? Accent : TextC, () => _b.InfraBeginAdd(kind), 14f);
                }
            }

            if (_b.InfraAddingLabel.Length == 0 && _b.InfraHasSelection)
            {
                Text(_leftBody, _b.InfraSelLabel + " · " + _b.InfraSelRoom, 19f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 30f);
                var hrow = Row(_leftBody, 40f, 8f);
                Btn(hrow, "Нижче", 40f, PanelHi, TextC, () => _b.InfraAdjustHeight(-0.1f), 15f);
                Text(hrow, _b.InfraSelHeight.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " м", 18f, TextC, FontStyles.Bold, TextAlignmentOptions.Center, 40f);
                Btn(hrow, "Вище", 40f, PanelHi, TextC, () => _b.InfraAdjustHeight(0.1f), 15f);
                Btn(_leftBody, "Видалити", 38f, PanelHi, Bad, () => _b.InfraDeleteSelected(), 16f);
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
            _bottomSub.text = _b.Ready ? (_b.HasSecondFloor ? (_b.FloorIndex + 1) + " поверх із 2 · " : "") + (_b.Closed ? "Контур замкнено" : "Контур ще не замкнено") : "Відкрийте або створіть проєкт";
            _bottomArea.text = _b.Area > 0f ? _b.Area.ToString("0.0", CultureInfo.InvariantCulture) + " м²" : "— м²";
            _bottomWalls.text = ApartmentWallBuilder.WallsText(_b.WallCount) + " · " + _b.InnerCount + " внутр.";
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
                case "paint":
                    segs.Add(new[] { new Vector2(18f, 80f), new Vector2(72f, 80f) });
                    segs.Add(new[] { new Vector2(72f, 80f), new Vector2(72f, 56f) });
                    segs.Add(new[] { new Vector2(72f, 56f), new Vector2(18f, 56f) });
                    segs.Add(new[] { new Vector2(18f, 56f), new Vector2(18f, 80f) });
                    segs.Add(new[] { new Vector2(72f, 68f), new Vector2(82f, 68f) });
                    segs.Add(new[] { new Vector2(82f, 68f), new Vector2(82f, 46f) });
                    segs.Add(new[] { new Vector2(82f, 46f), new Vector2(46f, 46f) });
                    segs.Add(new[] { new Vector2(46f, 46f), new Vector2(46f, 30f) });
                    segs.Add(new[] { new Vector2(40f, 30f), new Vector2(52f, 30f) });
                    segs.Add(new[] { new Vector2(40f, 30f), new Vector2(40f, 14f) });
                    segs.Add(new[] { new Vector2(52f, 30f), new Vector2(52f, 14f) });
                    segs.Add(new[] { new Vector2(40f, 14f), new Vector2(52f, 14f) });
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
                case "bulb":
                    rings.Add(new Vector3(48f, 58f, 22f));
                    segs.Add(new[] { new Vector2(38f, 36f), new Vector2(38f, 24f) });
                    segs.Add(new[] { new Vector2(58f, 36f), new Vector2(58f, 24f) });
                    segs.Add(new[] { new Vector2(36f, 24f), new Vector2(60f, 24f) });
                    segs.Add(new[] { new Vector2(40f, 15f), new Vector2(56f, 15f) });
                    segs.Add(new[] { new Vector2(44f, 7f), new Vector2(52f, 7f) });
                    break;
                case "down":
                case "up":
                    float tipY = name == "down" ? 36f : 60f, baseY = name == "down" ? 60f : 36f;
                    segs.Add(new[] { new Vector2(26f, baseY), new Vector2(48f, tipY) });
                    segs.Add(new[] { new Vector2(48f, tipY), new Vector2(70f, baseY) });
                    break;
                case "clip":
                {
                    // a paper clip: a long loop with a shorter one inside it
                    var line = new List<Vector2>();
                    void Turn(float x, float y, float r, bool over) { for (int i = 0; i <= 10; i++) { float a = Mathf.PI * i / 10f; line.Add(new Vector2(x + Mathf.Cos(a) * r, y + (over ? 1f : -1f) * Mathf.Sin(a) * r)); } }
                    line.Add(new Vector2(66f, 28f));
                    Turn(48f, 64f, 18f, true);
                    line.Add(new Vector2(30f, 30f));
                    for (int i = 0; i <= 10; i++) { float a = Mathf.PI * i / 10f; line.Add(new Vector2(42f - Mathf.Cos(a) * 12f, 26f - Mathf.Sin(a) * 12f)); }
                    line.Add(new Vector2(54f, 58f));
                    Turn(48f, 60f, 6f, true);
                    line.Add(new Vector2(42f, 34f));
                    for (int i = 0; i + 1 < line.Count; i++) segs.Add(new[] { line[i], line[i + 1] });
                    break;
                }

                case "mic":
                    // a microphone: a capsule, the holder around it and a stand
                    for (int i = 0; i < 12; i++)
                    {
                        float a0 = Mathf.PI * i / 12f, a1 = Mathf.PI * (i + 1) / 12f;
                        segs.Add(new[] { new Vector2(48f + Mathf.Cos(a0) * 9f, 66f + Mathf.Sin(a0) * 9f), new Vector2(48f + Mathf.Cos(a1) * 9f, 66f + Mathf.Sin(a1) * 9f) });
                        segs.Add(new[] { new Vector2(48f - Mathf.Cos(a0) * 9f, 48f - Mathf.Sin(a0) * 9f), new Vector2(48f - Mathf.Cos(a1) * 9f, 48f - Mathf.Sin(a1) * 9f) });
                        segs.Add(new[] { new Vector2(48f - Mathf.Cos(a0) * 20f, 50f - Mathf.Sin(a0) * 20f), new Vector2(48f - Mathf.Cos(a1) * 20f, 50f - Mathf.Sin(a1) * 20f) });
                    }

                    segs.Add(new[] { new Vector2(39f, 48f), new Vector2(39f, 66f) });
                    segs.Add(new[] { new Vector2(57f, 48f), new Vector2(57f, 66f) });
                    segs.Add(new[] { new Vector2(28f, 50f), new Vector2(28f, 54f) });
                    segs.Add(new[] { new Vector2(68f, 50f), new Vector2(68f, 54f) });
                    segs.Add(new[] { new Vector2(48f, 30f), new Vector2(48f, 18f) });
                    segs.Add(new[] { new Vector2(36f, 18f), new Vector2(60f, 18f) });
                    break;
                case "chat":
                    // a speech bubble with a tail and two lines of text
                    segs.Add(new[] { new Vector2(16f, 34f), new Vector2(28f, 34f) });
                    segs.Add(new[] { new Vector2(28f, 34f), new Vector2(24f, 16f) });
                    segs.Add(new[] { new Vector2(24f, 16f), new Vector2(46f, 34f) });
                    segs.Add(new[] { new Vector2(46f, 34f), new Vector2(80f, 34f) });
                    segs.Add(new[] { new Vector2(80f, 34f), new Vector2(80f, 80f) });
                    segs.Add(new[] { new Vector2(80f, 80f), new Vector2(16f, 80f) });
                    segs.Add(new[] { new Vector2(16f, 80f), new Vector2(16f, 34f) });
                    segs.Add(new[] { new Vector2(28f, 64f), new Vector2(68f, 64f) });
                    segs.Add(new[] { new Vector2(28f, 50f), new Vector2(56f, 50f) });
                    break;
                case "book":
                    // an open book: two pages meeting at the spine, with a few lines of text
                    segs.Add(new[] { new Vector2(12f, 30f), new Vector2(12f, 80f) });
                    segs.Add(new[] { new Vector2(12f, 80f), new Vector2(46f, 74f) });
                    segs.Add(new[] { new Vector2(46f, 74f), new Vector2(46f, 24f) });
                    segs.Add(new[] { new Vector2(46f, 24f), new Vector2(12f, 30f) });
                    segs.Add(new[] { new Vector2(84f, 30f), new Vector2(84f, 80f) });
                    segs.Add(new[] { new Vector2(84f, 80f), new Vector2(50f, 74f) });
                    segs.Add(new[] { new Vector2(50f, 74f), new Vector2(50f, 24f) });
                    segs.Add(new[] { new Vector2(50f, 24f), new Vector2(84f, 30f) });
                    segs.Add(new[] { new Vector2(20f, 60f), new Vector2(38f, 57f) });
                    segs.Add(new[] { new Vector2(20f, 48f), new Vector2(38f, 45f) });
                    segs.Add(new[] { new Vector2(58f, 57f), new Vector2(76f, 60f) });
                    segs.Add(new[] { new Vector2(58f, 45f), new Vector2(76f, 48f) });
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
