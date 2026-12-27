using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ITKamianets.Engine.Firebase;
using TMPro;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The panels the headset shows: the sign-in (a code to type at google.com/device on a phone), the account's projects,
    /// the Assetra catalog and the tools for a piece of furniture (turn, lift, move, delete). The button A opens the catalog
    /// and Y the menu (or gestures of the left hand: <see cref="VRViewer"/>). <see cref="VRViewer"/> gives the ray every frame
    /// (<see cref="Point"/>) and the presses (<see cref="Press"/>), from a controller or a pinch.
    /// </summary>
    public class VrMenu : MonoBehaviour
    {
        const float Width = 0.92f;          // metres
        const float Distance = 1.2f;        // in front of the eyes
        const float Pad = 0.05f;
        const int PageSize = 6, CatalogPageSize = 7;

        static readonly Color Bg = new Color(0.07f, 0.06f, 0.14f);
        static readonly Color ButtonC = new Color(0.20f, 0.17f, 0.36f);
        static readonly Color ButtonHi = new Color(0.49f, 0.30f, 0.94f);
        static readonly Color TextC = new Color(0.96f, 0.95f, 1f);
        static readonly Color Muted = new Color(0.70f, 0.67f, 0.82f);
        static readonly Color Accent = new Color(0.75f, 0.64f, 1f);
        static readonly Color Bad = new Color(1f, 0.55f, 0.55f);

        /// <summary>The player chose a project: its name, the editor's save of it and when that was sent.</summary>
        public event Action<string, string, string, string> ProjectChosen;   // id, name, the project's save, when it was saved
        public event Action DemoChosen;

        /// <summary>True once something is built, so the panel can be closed and opened again (Y).</summary>
        public bool HasScene { get; set; }

        public bool Visible => _panel != null && _panel.activeSelf;

        /// <summary>True while the furniture tools are on the panel (they follow the builder's state).</summary>
        public bool ShowingTools { get; private set; }

        class Button
        {
            public Transform owner;      // the panel
            public Rect rect;            // in the owner's local metres
            public Renderer back;
            public Action action;
        }

        Transform _head;
        TMP_FontAsset _font;
        GoogleDeviceSignIn.Client _client;
        ApartmentWallBuilder _builder;
        GameObject _panel;
        Transform _content;
        Renderer _back;
        readonly List<Button> _buttons = new List<Button>();
        Button _hover;
        float _y;                     // where the next element goes (from the top, negative downwards)
        int _flow;                    // bumps to stop a sign-in that waits for the phone
        int _page, _catalogPage;
        List<ProjectInfo> _projects = new List<ProjectInfo>();
        List<AssetraCatalog.Item> _catalog;
        string _catalogError;   // Assetra did not answer: only the doors of the program are listed
        bool _busy;

        public void Init(Transform head, TMP_FontAsset font, string tvClientJson, ApartmentWallBuilder builder)
        {
            _head = head;
            _font = font;
            _builder = builder;
            _client = GoogleDeviceSignIn.ReadClient(tvClientJson);

            _panel = new GameObject("VR Panel");
            _panel.transform.SetParent(transform, false);
            _back = Quad(_panel.transform, "Background", Bg).GetComponent<Renderer>();
            _content = new GameObject("Content").transform;
            _content.SetParent(_panel.transform, false);

        }

        void OnDestroy() => _flow++;

        // ---------------------------------------------------------------- the flow

        async void Start()
        {
            Show();
            Page("VRoom", "Підключення до акаунта…");
            var bootstrap = FindAnyObjectByType<FirebaseBootstrap>();
            float until = Time.realtimeSinceStartup + 15f;
            while (this != null && Time.realtimeSinceStartup < until)
            {
                var firebase = EngineFirebase.Current;
                if (firebase != null && firebase.Auth.IsSignedIn) break;
                if (firebase != null && bootstrap != null && bootstrap.LoginRequired) break;
                await Task.Yield();
            }

            if (this == null) return;
            if (SignedIn) await ShowProjects();
            else SignIn();
        }

        static bool SignedIn => EngineFirebase.Current != null && EngineFirebase.Current.Auth.IsSignedIn;

        /// <summary>Opens the panel in front of the eyes; <paramref name="aside"/> turns it to the left (the tools, so the floor stays in view).</summary>
        public void Show(bool aside = false)
        {
            _panel.SetActive(true);
            _aside = aside;
            _following = false;
            Target(out var position, out var rotation);
            _panel.transform.SetPositionAndRotation(position, rotation);
        }

        bool _aside, _following;

        // Where the panel belongs now: in front of the eyes, a little below them (or turned to the left).
        void Target(out Vector3 position, out Quaternion rotation)
        {
            var forward = Vector3.ProjectOnPlane(_head.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            forward = Quaternion.Euler(0f, _aside ? -40f : 0f, 0f) * forward.normalized;
            position = _head.position + forward * (_aside ? 0.9f : Distance) + Vector3.up * (_aside ? 0.05f : -0.05f);
            rotation = Quaternion.LookRotation(forward, Vector3.up);
        }

        // Until an apartment is built the panel is all there is, so it keeps in front of the eyes: it was placed on the
        // first frame, often before the headset knew where the head is (then it stood at the floor or behind the player),
        // and the player may turn round. Like the Meta home, it glides back once it is well out of the middle of the view.
        void LateUpdate()
        {
            if (_panel == null || !_panel.activeSelf || HasScene) { _following = false; return; }
            var toPanel = _panel.transform.position - _head.position;
            var flat = Vector3.ProjectOnPlane(toPanel, Vector3.up);
            var look = Vector3.ProjectOnPlane(_head.forward, Vector3.up);
            float wanted = _aside ? 0.9f : Distance;
            bool away = flat.magnitude > wanted * 1.6f || flat.magnitude < wanted * 0.5f || Mathf.Abs(toPanel.y) > 0.6f
                        || (look.sqrMagnitude > 0.01f && Vector3.Angle(flat, look) > (_aside ? 75f : 35f));
            if (away) _following = true;
            if (!_following) return;

            Target(out var position, out var rotation);
            float k = 1f - Mathf.Exp(-6f * Time.deltaTime);
            _panel.transform.SetPositionAndRotation(Vector3.Lerp(_panel.transform.position, position, k),
                Quaternion.Slerp(_panel.transform.rotation, rotation, k));
            if ((_panel.transform.position - position).sqrMagnitude < 0.0004f) _following = false;
        }

        public void Hide()
        {
            if (!HasScene) return;   // with nothing built the panel is all there is
            _panel.SetActive(false);
            ShowingTools = false;
            _hover = null;
        }

        /// <summary>The button A (or a short pinch of the left hand): opens the furniture catalog, or closes it.</summary>
        public void ToggleCatalog()
        {
            if (Visible && _catalogShown) { Hide(); return; }
            ShowCatalog();
        }

        bool _catalogShown;   // the panel shows the catalog (or loads it)

        /// <summary>The button Y (or a pinch of the left hand turned palm to the eyes): the projects again, or closes the panel.</summary>
        public async void Toggle()
        {
            if (Visible && !ShowingTools && !_catalogShown) { Hide(); return; }
            ShowingTools = false;
            Show();
            if (SignedIn) await ShowProjects();
            else SignIn();
        }

        async void SignIn()
        {
            ShowingTools = false;
            int flow = ++_flow;
            var firebase = EngineFirebase.Current;
            if (firebase == null)
            {
                Page("Немає зв'язку", "Не вдалося підключитися до VRoom. Перевірте, що окуляри під'єднані до Wi‑Fi.", Bad);
                Add("Спробувати ще", SignIn);
                AddDemo();
                return;
            }

            if (_client == null)
            {
                Page("Вхід недоступний", "У цій збірці немає ключа входу (google-oauth-tv-client.json). Поки можна подивитися демо-квартиру.", Bad);
                AddDemo();
                return;
            }

            Page("Увійдіть в акаунт VRoom", "Отримую код…");
            AddDemo();
            GoogleDeviceSignIn.DeviceCode code;
            try { code = await GoogleDeviceSignIn.RequestCodeAsync(_client); }
            catch (Exception e)
            {
                if (flow != _flow || this == null) return;
                Page("Не вдалося отримати код", e.Message, Bad);
                Add("Спробувати ще", SignIn);
                AddDemo();
                return;
            }

            if (flow != _flow || this == null) return;
            var url = code.verification_url.Replace("https://", "").Replace("http://", "").Replace("www.", "");
            Page("Увійдіть в акаунт VRoom", null);
            Line("1. На телефоні або комп'ютері відкрийте", 0.036f, Muted);
            Line(url, 0.07f, Accent, true);
            Line("2. Введіть код", 0.036f, Muted);
            Line(code.user_code, 0.09f, TextC, true);
            Line("3. Увійдіть тим самим Google-акаунтом, що й у VRoom на комп'ютері.", 0.032f, Muted);
            Line("Чекаю на вхід…", 0.032f, Accent);
            AddDemo();

            try
            {
                bool done = await GoogleDeviceSignIn.WaitAndSignInAsync(_client, code, firebase, () => flow != _flow || this == null);
                if (flow != _flow || this == null) return;
                if (!done)
                {
                    Page("Код застарів", "Отримайте новий код і спробуйте ще раз.", Bad);
                    Add("Новий код", SignIn);
                    AddDemo();
                    return;
                }
            }
            catch (Exception e)
            {
                if (flow != _flow || this == null) return;
                Page("Не вдалося увійти", e.Message, Bad);
                Add("Спробувати ще", SignIn);
                AddDemo();
                return;
            }

            await ShowProjects();
        }

        async Task ShowProjects()
        {
            ShowingTools = false;
            _flow++;
            Page("Ваші проєкти", "Завантаження списку…");
            try
            {
                var store = new ProjectStore(EngineFirebase.Current);
                await store.LoadAsync();
                _projects = store.Items;
            }
            catch (Exception e)
            {
                if (this == null) return;
                Page("Не вдалося завантажити проєкти", e.Message, Bad);
                Add("Спробувати ще", async () => await ShowProjects());
                AddDemo();
                AddSignOut();
                return;
            }

            if (this == null) return;
            _page = Mathf.Clamp(_page, 0, Mathf.Max(0, (_projects.Count - 1) / PageSize));
            ProjectsPage();
        }

        void ProjectsPage()
        {
            ShowingTools = false;
            Page("Ваші проєкти", _projects.Count == 0 ? "В акаунті ще немає проєктів. Створіть квартиру у VRoom на комп'ютері." : "Виберіть квартиру, щоб пройтися нею.");
            int from = _page * PageSize;
            for (int i = from; i < Mathf.Min(from + PageSize, _projects.Count); i++)
            {
                var project = _projects[i];
                Add(project.name, () => Open(project.id, project.name));
            }

            if (_projects.Count > PageSize)
            {
                int last = (_projects.Count - 1) / PageSize;
                Pair(_page > 0 ? "‹ Назад" : null, () => { _page--; ProjectsPage(); },
                     _page < last ? "Далі ›" : null, () => { _page++; ProjectsPage(); });
            }

            AddDemo();
            AddSignOut();
            if (HasScene) Add("Закрити меню", Hide);
        }

        async void Open(string id, string name)
        {
            if (_busy) return;
            _busy = true;
            Page(name, "Завантаження квартири…");
            CloudRoom room = null;
            string problem = null;
            try { room = await ApartmentWallBuilder.LoadCloudRoomAsync(id); }
            catch (Exception e) { problem = e.Message; }
            _busy = false;
            if (this == null) return;

            if (problem != null || room == null || string.IsNullOrEmpty(room.json))
            {
                Page(name, problem ?? "Цей проєкт ще не збережено для окулярів. Відкрийте його у VRoom на комп'ютері: він збережеться сам за кілька секунд.", Bad);
                Add("До списку проєктів", ProjectsPage);
                return;
            }

            ProjectChosen?.Invoke(id, name, room.json, room.savedAt);
        }

        /// <summary>The project could not be built from its save.</summary>
        public void ShowError(string title, string text)
        {
            ShowingTools = false;
            Show();
            Page(title, text, Bad);
            Add("До списку проєктів", ProjectsPage);
            AddDemo();
        }

        void AddDemo() => Add("Демо-квартира 3А", () => DemoChosen?.Invoke());

        void AddSignOut()
        {
            Add("Вийти з акаунта", () =>
            {
                EngineFirebase.Current?.Auth.SignOut();
                _projects = new List<ProjectInfo>();
                SignIn();
            });
        }

        // ---------------------------------------------------------------- furniture

        /// <summary>The Assetra catalog, as on the computer, on a panel to the left.</summary>
        public async void ShowCatalog()
        {
            if (!HasScene) return;
            ShowingTools = false;
            Show(true);   // on the left, like the tools: the room stays in view while choosing
            if (_catalog == null || _catalogError != null)
            {
                Page("Меблі з Assetra", "Завантаження каталогу…");
                _catalogShown = true;
                try
                {
                    var items = await AssetraCatalog.LoadAsync();
                    DoorCatalog.AddTo(items);
                    items.Sort((a, b) =>
                    {
                        int byCategory = string.Compare(a.Category, b.Category, StringComparison.CurrentCulture);
                        return byCategory != 0 ? byCategory : string.Compare(a.Title, b.Title, StringComparison.CurrentCulture);
                    });
                    _catalog = items;
                    _catalogError = null;
                }
                catch (Exception e)
                {
                    _catalog = new List<AssetraCatalog.Item>(DoorCatalog.Items);   // the doors come with the program
                    _catalogError = e.Message;
                }

                if (this == null) return;
            }

            CatalogPage();
        }

        void CatalogPage()
        {
            ShowingTools = false;
            int pages = Mathf.Max(1, (_catalog.Count + CatalogPageSize - 1) / CatalogPageSize);
            _catalogPage = Mathf.Clamp(_catalogPage, 0, pages - 1);
            Page("Меблі з Assetra", _catalog.Count == 0 ? "Каталог порожній." : "Виберіть модель, потім наведіть промінь на підлогу й натисніть. Сторінка " + (_catalogPage + 1) + " з " + pages + ".");
            if (_catalogError != null) Line("Меблі не завантажилися: " + _catalogError, 0.028f, Bad);
            _catalogShown = true;
            int from = _catalogPage * CatalogPageSize;
            for (int i = from; i < Mathf.Min(from + CatalogPageSize, _catalog.Count); i++)
            {
                var item = _catalog[i];
                var label = string.IsNullOrEmpty(item.Category) ? item.Title : item.Title + "  <color=#A19CB8><size=75%>" + item.Category + "</size></color>";
                Add(label, () =>
                {
                    if (DoorCatalog.IsDoor(item.Title)) _builder.UiPickDoor(DoorCatalog.StyleOf(item));
                    else _builder.VrPlace(item.Title, item.PlayUrl);
                    ShowTools();
                });
            }

            if (pages > 1)
                Pair(_catalogPage > 0 ? "‹ Назад" : null, () => { _catalogPage--; CatalogPage(); },
                     _catalogPage < pages - 1 ? "Далі ›" : null, () => { _catalogPage++; CatalogPage(); });
            if (_catalogError != null) Add("Спробувати ще", ShowCatalog);
            Add("Закрити", Hide);
        }

        /// <summary>The tools for the carried or selected piece; called again whenever the builder's state changes.</summary>
        public void ShowTools()
        {
            bool carrying = _builder.VrCarrying, selected = _builder.VrHasSelection, loading = _builder.VrLoading, door = _builder.DoorPicking;
            if (!carrying && !selected && !loading && !door)
            {
                if (ShowingTools) Hide();
                return;
            }

            if (!ShowingTools || !Visible) Show(true);
            ShowingTools = true;
            if (door)
            {
                Page(_builder.DoorPickTitle, "Наведіть промінь на двері й натисніть курок або зведіть пальці, щоб поставити.");
                if (!string.IsNullOrEmpty(_builder.VrMessage)) Line(_builder.VrMessage, 0.032f, _builder.VrMessageIsError ? Bad : Accent);
                Add("На всі двері поверху", _builder.UiDoorEverywhere);
                Add("Готово", () => { _builder.VrCancel(); Hide(); });
                return;
            }

            string hint = loading ? "Завантаження моделі…"
                : carrying ? "Наведіть промінь на підлогу й натисніть курок або зведіть пальці, щоб поставити."
                : "Натисніть на інші меблі, щоб вибрати їх, або на підлогу, щоб зняти вибір.";
            var message = _builder.VrMessage;
            Page(loading ? "Меблі" : _builder.VrSelectedName, hint);
            if (!string.IsNullOrEmpty(message) && !loading) Line(message, 0.032f, _builder.VrMessageIsError ? Bad : Accent);
            if (loading) { Add("Скасувати", () => { _builder.VrCancel(); Hide(); }); return; }

            Pair("↺ 15° вліво", () => _builder.VrRotate(-15f), "↻ 15° вправо", () => _builder.VrRotate(15f));
            Pair("▲ Вище", () => _builder.VrLift(0.05f), "▼ Нижче", () => _builder.VrLift(-0.05f));
            if (selected) Add("Перемістити", _builder.VrMoveSelected);
            Add(carrying && _builder.VrCarryingNew ? "Скасувати" : "Видалити", _builder.VrDelete);
            Add(carrying ? "Покласти назад" : "Готово", () => { _builder.VrCancel(); Hide(); });
        }

        // ---------------------------------------------------------------- building the panel

        void Page(string title, string text, Color? textColor = null)
        {
            foreach (Transform child in _content) Destroy(child.gameObject);
            _catalogShown = false;
            _buttons.Clear();
            _hover = null;
            _y = -Pad;
            Line(title, 0.055f, TextC, true);
            if (!string.IsNullOrEmpty(text)) Line(text, 0.034f, textColor ?? Muted);
            _y -= 0.015f;
            Fit();
        }

        void Line(string text, float size, Color color, bool bold = false)
        {
            var label = Label(_content, text, size, color, bold, Width - 2f * Pad);
            label.ForceMeshUpdate();
            float height = Mathf.Max(size * 1.3f, label.preferredHeight);
            label.rectTransform.sizeDelta = new Vector2(Width - 2f * Pad, height);
            label.transform.localPosition = new Vector3(0f, _y - height / 2f, -0.004f);
            _y -= height + 0.012f;
            Fit();
        }

        void Add(string text, Action action) => Pair(text, action, null, null);

        // One button across the panel, or two side by side (a null text leaves its half empty).
        void Pair(string left, Action leftAction, string right, Action rightAction)
        {
            const float height = 0.08f;
            bool two = right != null || leftAction != null && rightAction != null;
            float full = Width - 2f * Pad;
            float w = two ? (full - 0.03f) / 2f : full;
            if (left != null) _buttons.Add(MakeButton(_content, _panel.transform, left, leftAction, two ? -full / 2f + w / 2f : 0f, _y - height / 2f, w, height, 0.038f));
            if (right != null) _buttons.Add(MakeButton(_content, _panel.transform, right, rightAction, full / 2f - w / 2f, _y - height / 2f, w, height, 0.038f));
            _y -= height + 0.018f;
            Fit();
        }

        Button MakeButton(Transform parent, Transform owner, string text, Action action, float x, float y, float w, float h, float textSize)
        {
            var quad = Quad(parent, "Button " + text, ButtonC);
            quad.localPosition = new Vector3(x, y, -0.002f);
            quad.localScale = new Vector3(w, h, 1f);

            var label = Label(parent, text, textSize, TextC, false, w - 0.02f);
            label.rectTransform.sizeDelta = new Vector2(w - 0.02f, h);
            label.transform.localPosition = new Vector3(x, y, -0.005f);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;

            return new Button { owner = owner, rect = new Rect(x - w / 2f, y - h / 2f, w, h), back = quad.GetComponent<Renderer>(), action = action };
        }

        static Transform Quad(Transform parent, string name, Color color)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = name;
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(parent, false);
            VrPaint.Paint(quad.GetComponent<Renderer>(), color);   // the primitive's own material is magenta in a Quest build
            return quad.transform;
        }

        TextMeshPro Label(Transform parent, string text, float size, Color color, bool bold, float width)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            var label = go.AddComponent<TextMeshPro>();
            if (_font != null) label.font = _font;
            label.richText = true;
            label.text = text;
            label.fontSize = size * 10f;   // a TextMeshPro of font size 10 is about one unit (metre) tall
            label.color = color;
            label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.rectTransform.sizeDelta = new Vector2(width, size * 2f);
            return label;
        }

        // The background covers everything placed so far; the panel's origin is its top edge.
        void Fit()
        {
            float height = -_y + Pad;
            _back.transform.localPosition = new Vector3(0f, -height / 2f, 0f);
            _back.transform.localScale = new Vector3(Width, height, 1f);
        }

        // ---------------------------------------------------------------- pointing

        /// <summary>
        /// Highlights the button under the ray. True when the ray hits the panel; then <paramref name="distance"/> is how
        /// far, for drawing the ray.
        /// </summary>
        public bool Point(Ray? pointer, out float distance)
        {
            distance = 0f;
            Button hover = null;
            bool hit = false;
            if (pointer.HasValue && Visible && HitOwner(pointer.Value, _panel.transform, _buttons, true, _y - Pad, out var d, out var b))
            {
                hit = true; distance = d; hover = b;
            }

            if (hover != _hover)
            {
                if (_hover != null && _hover.back != null) _hover.back.material.color = ButtonC;
                if (hover != null) hover.back.material.color = ButtonHi;
                _hover = hover;
            }

            return hit;
        }

        // The ray against one flat owner (the panel: its whole area down to <paramref name="bottom"/> counts).
        static bool HitOwner(Ray ray, Transform owner, List<Button> buttons, bool wholeArea, float bottom, out float distance, out Button found)
        {
            found = null;
            var plane = new Plane(-owner.forward, owner.position);
            if (!plane.Raycast(ray, out distance) || distance <= 0f || distance > 6f) return false;
            var local = owner.InverseTransformPoint(ray.GetPoint(distance));
            foreach (var button in buttons)
                if (button.rect.Contains(new Vector2(local.x, local.y))) { found = button; break; }
            if (wholeArea) return local.x > -Width / 2f && local.x < Width / 2f && local.y < 0f && local.y > bottom;
            return found != null;
        }

        /// <summary>The trigger or a pinch: presses the highlighted button. True when it did.</summary>
        public bool Press()
        {
            if (_hover == null) return false;
            var action = _hover.action;
            action?.Invoke();
            return true;
        }
    }
}
