using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    // The interactive tutorial: it shows, with a dashed frame and an arrow, what to press next and explains every field and button;
    // when the person does it, the tutorial moves on by itself (and steps back if the person undoes the work).
    // Offered once, the first time an empty project is opened; the light bulb starts it again.
    public partial class EditorShell
    {
        class CoachStep
        {
            public string text;
            public Func<Rect?> target;                  // where to point (in the local space of the canvas); null: nothing
            public Func<(Vector2, Vector2)?> drag;      // a drag to show: from one point to another
            public bool area;                           // the target is a free place of the plan: only the frame, no arrow
            public Func<bool> done;                     // null: the person presses "Далі"
            public bool state;                          // done is a state of the plan: when it stops being true, the tutorial steps back
            public bool needsEdit;                      // only works in the "Редагування" mode
            public bool needsPlan;                      // and in the 2D plan
            public Page? page;                          // and on this page
            public bool read;                           // an explanation: it goes on by itself after the time needed to read it
        }

        List<CoachStep> _coach;
        int _coachStep = -1;
        bool _coachChecked;
        int _coachReframeAt;
        int _coachRailBase;
        bool _coachRedirect;
        string _coachOwnText = "";
        string _coachShownText = "";
        bool _coachWasDone;
        float _coachStepAt, _coachReadFor;
        Vector2 _coachBubbleAt;
        bool _coachBubbleRight, _coachBubbleBelow, _coachBubbleValid;
        GUIStyle _coachBubbleStyle;
        float _coachDoneAt;
        GameObject _coachRoot, _coachOffer;
        readonly List<RectTransform> _coachDashes = new List<RectTransform>();
        readonly List<Image> _coachDashImages = new List<Image>();
        RectTransform _coachArrow;
        TMP_Text _coachCounter;
        GameObject _coachNext;

        const float CoachDock = 0f;
        static readonly Color CoachColor = new Color(1f, 0.70f, 0.08f);

        RectTransform CanvasRect => (RectTransform)Root;

        bool CoachOwn(Transform t) => (_coachRoot != null && t.IsChildOf(_coachRoot.transform)) || (_guide != null && t.IsChildOf(_guide.transform)) || (_book != null && t.IsChildOf(_book.transform));

        // a button found by its exact label, or by a part of its name
        Rect? CoachButton(string label, bool exact = true)
        {
            foreach (var b in Root.GetComponentsInChildren<Button>(false))
            {
                if (CoachOwn(b.transform)) continue;
                if (exact ? b.name == "Button " + label : b.name.Contains(label)) return CoachRect(b.GetComponent<RectTransform>());
            }

            return null;
        }

        // the i-th input field of the left panel (width, height, angle)
        Rect? CoachInput(int i)
        {
            if (_leftBody == null) return null;
            var list = new List<TMP_InputField>();
            foreach (var f in _leftBody.GetComponentsInChildren<TMP_InputField>(false)) if (!CoachOwn(f.transform)) list.Add(f);
            return i < list.Count ? CoachRect(list[i].GetComponent<RectTransform>()) : null;
        }

        Rect? CoachRect(RectTransform rt)
        {
            if (rt == null || !rt.gameObject.activeInHierarchy) return null;
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            var a = CanvasRect.InverseTransformPoint(corners[0]);
            var c = CanvasRect.InverseTransformPoint(corners[2]);
            return new Rect(a.x, a.y, c.x - a.x, c.y - a.y);
        }

        Vector2 CanvasFromGui(Vector2 gui)
        {
            float k = _canvas.scaleFactor;
            return new Vector2((gui.x - Screen.width * 0.5f) / k, ((Screen.height - gui.y) - Screen.height * 0.5f) / k);
        }

        // a point of the plan, given as a share of its box (0..1 across, 0..1 along), in the local space of the canvas
        bool CoachPlanPoint(float fx, float fy, out Vector2 point)
        {
            point = Vector2.zero;
            if (!_b.PlanBounds(out var min, out var max)) return false;
            var world = new Vector2(Mathf.Lerp(min.x, max.x, fx), Mathf.Lerp(min.y, max.y, fy));
            point = CanvasFromGui(_b.PlanGui(world));
            return true;
        }

        Rect? CoachPlanSpot(float fx, float fy)
        {
            if (!CoachPlanPoint(fx, fy, out var c)) return null;
            return new Rect(c.x - 34f, c.y - 34f, 68f, 68f);
        }

        (Vector2, Vector2)? CoachPlanDrag(float fx0, float fy0, float fx1, float fy1)
        {
            if (!CoachPlanPoint(fx0, fy0, out var a) || !CoachPlanPoint(fx1, fy1, out var b)) return null;
            return (a, b);
        }

        // the free space of the plan: everything but the bars, the left panel and the tutorial strip
        Rect? CoachPlanArea()
        {
            var r = CanvasRect.rect;
            float x0 = r.xMin + RailW + LeftW + 150f, x1 = r.xMax - CoachDock - 150f;
            float y0 = r.yMin + BottomH + 120f, y1 = r.yMax - TopH - 100f;
            return new Rect(x0, y0, x1 - x0, y1 - y0);
        }

        List<CoachStep> CoachSteps()
        {
            if (_coach != null) return _coach;
            _coach = new List<CoachStep>
            {
                /* 0 */ new CoachStep { text = "Почнімо! Натисніть на олівець — це режим «Редагування», де ми креслимо.", target = () => CoachRect(_tabButtons.Count > 1 ? _tabButtons[1].GetComponent<RectTransform>() : null), done = () => _tab == 1 },
                /* 1 */ new CoachStep { text = "Зліва — розділи. «Стіни» — це креслення квартири, його ми зараз і зробимо. Натисніть «Стіни».", target = () => CoachRect(_railButtons.Count > 2 ? _railButtons[2].GetComponent<RectTransform>() : null), done = () => _railClicks > _coachRailBase && _page == Page.EditWalls },

                // ---- the exterior walls: every field is explained for as long as it takes to read
                /* 2 */ new CoachStep { read = true, text = "Це <b>ширина</b> стіни. Її можна змінити: впишіть своє число. Вимірюється в метрах — це довжина стіни, наприклад 6 означає шість метрів.", target = () => CoachInput(0) },
                /* 3 */ new CoachStep { read = true, text = "Це <b>висота</b> стіни — від підлоги до стелі, теж у метрах. Звичайна висота в квартирі — 2,7 м, її зазвичай не змінюють.", target = () => CoachInput(1) },
                /* 4 */ new CoachStep { read = true, text = "Це <b>кут</b> повороту після стіни, у градусах. 90 — прямий кут між стінами, саме так виходять рівні кімнати. Поруч є готові кнопки 90° та 270°.", target = () => CoachInput(2) },
                /* 5 */ new CoachStep { text = "Тепер побудуйте зовнішні стіни самі. Натискайте «Побудувати стіну»: кожне натискання додає одну стіну й повертає на заданий кут. Змінюйте ширину, щоб робити стіни різної довжини.", target = () => CoachButton("+ Побудувати стіну"), done = () => _b.WallCount >= 3 || _b.Closed, state = true },
                /* 6 */ new CoachStep { text = "Коли контур майже готовий, його треба закрити: натисніть «Замкнути контур» — остання стіна з'єднається з першою.", target = () => CoachButton("Замкнути контур"), done = () => _b.Closed, state = true },

                // ---- the interior walls
                /* 7 */ new CoachStep { text = "Контур замкнено — це межа вашої квартири. Йдемо далі: натисніть «Далі: внутрішні стіни».", target = () => CoachButton("Далі: внутрішні стіни", false), done = () => _page == Page.EditWalls && _b.EditStage == 2 },
                /* 8 */ new CoachStep { text = "Крок 2. Внутрішні стіни. «Вибрати» змінює вже готові стіни, а «Малювати стіну» додає нові. Натисніть «Малювати стіну».", target = () => CoachButton("Малювати стіну"), done = () => _b.DrawingInner || _b.InnerCount >= 1 },
                /* 9 */ new CoachStep { text = "Затисніть ліву кнопку миші на одній зовнішній стіні (початок), протягніть до протилежної й відпустіть. Біжить стрілка — так і тягніть.", drag = () => CoachPlanDrag(0.5f, 0f, 0.5f, 1f), done = () => _b.InnerCount >= 1, state = true },
                /* 10 */ new CoachStep { text = "Стіна поділила квартиру на кімнати. Клацніть напис у центрі кімнати й впишіть назву, наприклад «Кухня»: за назвою програма знає, що де ставити.", target = CoachPlanArea, area = true, done = () => _b.NamedRoomCount >= 1 },
                /* 11 */ new CoachStep { text = "Далі двері та вікна. Натисніть «Далі: двері та вікна».", target = () => CoachButton("Далі: двері та вікна", false), done = () => _page == Page.EditWalls && _b.EditStage == 3 },

                // ---- doors and windows
                /* 12 */ new CoachStep { text = "Крок 3. Двері. Натисніть «Двері».", target = () => CoachButton("Двері"), done = () => _b.ActiveTool == 2 },
                /* 13 */ new CoachStep { text = "Клацніть на стіні, у позначеному місці — там з'являться двері. Їх можна перетягти вздовж стіни.", target = () => CoachPlanSpot(0.25f, 0f), done = () => _b.OpeningCount(false) >= 1, state = true },
                /* 14 */ new CoachStep { text = "Тепер вікно. Натисніть «Вікно».", target = () => CoachButton("Вікно"), done = () => _b.ActiveTool == 3 },
                /* 15 */ new CoachStep { text = "Клацніть на зовнішній стіні, у позначеному місці — там з'явиться вікно.", target = () => CoachPlanSpot(0.75f, 1f), done = () => _b.OpeningCount(true) >= 1, state = true },
                /* 16 */ new CoachStep { text = "Двері й вікна є. Натисніть «Готово: до меблів».", target = () => CoachButton("до меблів", false), done = () => _page == Page.EditFurniture },

                // ---- furniture and infrastructure
                /* 17 */ new CoachStep { read = true, text = "Тут каталог меблів: оберіть предмет і клацніть на плані, щоб його поставити; потягніть, щоб пересунути. Це можна робити й пізніше.", target = () => CoachRect(_leftBody as RectTransform) },
                /* 18 */ new CoachStep { text = "Остання частина — інфраструктура: електрика, вода, опалення, газ. Натисніть «Інфраструктура».", target = () => CoachRect(_railButtons.Count > 1 ? _railButtons[1].GetComponent<RectTransform>() : null), done = () => _page == Page.EditTech },
                /* 19 */ new CoachStep { text = "Програма сама розставить усе за планом і правилами. Натисніть «Прокласти все автоматично».", target = () => CoachButton("Прокласти", false), done = () => _b.AutoInfraOn, state = true },
                /* 20 */ new CoachStep { text = "Щоб змінити мережу вручну, оберіть секцію. Натисніть «Електрика».", target = () => CoachButton("Електрика"), done = () => _b.InfraEditNet == 0 },
                /* 21 */ new CoachStep { text = "На плані з'явилися квадратики — це розетки, вимикачі, світильники. Клацніть будь-який і потягніть: він переїде. Порушите правило — програма попередить, але дозволить.", target = CoachPlanArea, area = true, done = () => _b.InfraHasSelection },
                /* 22 */ new CoachStep { read = true, text = "Ви пройшли навчання! Помилилися — стрілка «назад» угорі поверне будь-яку зміну. Лампочка завжди під рукою, якщо захочете пройти ще раз." }
            };

            for (int i = 1; i < _coach.Count; i++)
            {
                _coach[i].needsEdit = true;
                if (i >= 2 && i <= 16) _coach[i].page = Page.EditWalls;
                else if (i == 17) _coach[i].page = Page.EditFurniture;
                else if (i >= 19 && i <= 21) _coach[i].page = Page.EditTech;
                if ((i >= 5 && i <= 16) || i == 21) _coach[i].needsPlan = true;
            }

            return _coach;
        }

        // ---------------------------------------------------------------- start, offer, stop

        void StartCoach()
        {
            if (_coachRoot != null) return;
            CloseCoachOffer();
            _coachRoot = MakeRect("Coach", Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero).gameObject;
            var cr = _coachRoot.GetComponent<RectTransform>();

            // the dashed frame: a pool of small bars, placed along the target every frame
            _coachDashes.Clear();
            _coachDashImages.Clear();
            for (int i = 0; i < 280; i++)
            {
                var d = MakeRect("Dash", cr, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                _coachDashImages.Add(Fill(d, CoachColor, false, false));
                d.gameObject.SetActive(false);
                _coachDashes.Add(d);
            }

            var arrow = MakeRect("Arrow", cr, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var img = arrow.gameObject.AddComponent<Image>();
            img.sprite = Icon("forward");
            img.color = CoachColor;
            img.raycastTarget = false;
            arrow.sizeDelta = new Vector2(84f, 84f);
            _coachArrow = arrow;

            BuildCoachCard(cr);
            _b.OverlayGui = DrawOverlays;
            EnterCoachStep(0);
            _coachReframeAt = Time.frameCount + 3;
        }

        void StopCoach()
        {
            if (_coachRoot != null) Destroy(_coachRoot);
            if (_b != null) _b.OverlayGui = DrawOverlays;   // the hints still need it
            _coachRoot = null;
            _coachStep = -1;
            _coachDashes.Clear();
            _coachDashImages.Clear();
            _coachReframeAt = Time.frameCount + 3;   // once the camera has its full size back
        }

        void CloseCoachOffer()
        {
            if (_coachOffer != null) Destroy(_coachOffer);
            _coachOffer = null;
            if (_guide == null && _warnDialog == null && _confirmDialog == null && _quitDialog == null && _accountMenu == null) _b.HideGuiOverlay = false;
        }

        // asks once, when an empty project is opened for the first time
        void ShowCoachOffer()
        {
            _b.HideGuiOverlay = true;
            var navy = new Color(0.10f, 0.10f, 0.33f);
            var dim = MakeRect("Coach Offer", Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _coachOffer = dim.gameObject;
            Fill(dim, new Color(0.10f, 0.10f, 0.25f, 0.55f), false);
            var card = MakeRect("Card", dim, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-380f, -210f), new Vector2(380f, 210f));
            Fill(card, new Color(0.95f, 0.93f, 1f), true);
            var body = Stack(card, "Body", 14f, new RectOffset(44, 44, 36, 36));
            Stretch(body);
            Text(body, "Пройти навчання?", 40f, navy, FontStyles.Bold, TextAlignmentOptions.Left, 60f);
            Text(body, "Покроково покажемо, що натискати: від першої стіни до розстановки електрики та води. Займе кілька хвилин. Лампочка угорі завжди дозволить пройти його ще раз.", 22f, new Color(0.27f, 0.28f, 0.45f), FontStyles.Normal, TextAlignmentOptions.TopLeft, 130f);
            Btn(body, "Так, показати", 64f, new Color(0.31f, 0.20f, 0.82f), Color.white, () => { CloseCoachOffer(); StartCoach(); }, 24f);
            Btn(body, "Пропустити", 56f, Color.white, navy, CloseCoachOffer, 21f);
        }

        // ---------------------------------------------------------------- the card with the text

        // a small strip in the bottom bar: where we are, skip a step, theory, leave
        void BuildCoachCard(RectTransform parent)
        {
            var navy = new Color(0.10f, 0.10f, 0.33f);
            var purple = new Color(0.31f, 0.20f, 0.82f);
            var strip = MakeRect("Strip", parent, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-700f, 8f), new Vector2(-16f, BottomH - 8f));
            Fill(strip, new Color(0.95f, 0.93f, 1f), true);
            var layout = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 8f;
            layout.padding = new RectOffset(14, 8, 4, 4);
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true; layout.childControlHeight = true;
            layout.childForceExpandWidth = false; layout.childForceExpandHeight = true;

            _coachCounter = Text(strip, "", 17f, purple, FontStyles.Bold, TextAlignmentOptions.Left);
            _coachCounter.gameObject.AddComponent<LayoutElement>().preferredWidth = 190f;
            var skipStep = Btn(strip, "Пропустити крок", 44f, Color.white, navy, () => EnterCoachStep(_coachStep + 1), 14f);
            skipStep.GetComponent<LayoutElement>().preferredWidth = 170f;
            _coachNext = skipStep.gameObject;
            var theory = Btn(strip, "Теорія", 44f, Color.white, navy, () => ShowGuide(0, true), 14f);
            theory.GetComponent<LayoutElement>().preferredWidth = 100f;
            var leave = Btn(strip, "Вийти з навчання", 44f, Color.white, navy, StopCoach, 14f);
            leave.GetComponent<LayoutElement>().preferredWidth = 170f;
        }

        void EnterCoachStep(int index)
        {
            var steps = CoachSteps();
            if (index >= steps.Count) { StopCoach(); return; }
            index = Mathf.Max(0, index);
            _coachStep = index;
            var s = steps[index];
            _coachRailBase = _railClicks;
            _coachRedirect = false;
            _coachOwnText = s.text;
            _coachShownText = s.text;
            _coachWasDone = s.done != null && s.done();   // already done before the step began: it is shown for a moment and passed
            _coachDoneAt = Time.unscaledTime + 0.9f;
            bool last = index == steps.Count - 1;
            _coachCounter.text = "Навчання: крок " + (index + 1) + " з " + steps.Count;
            _coachStepAt = Time.unscaledTime;
            _coachReadFor = s.read ? 2.5f + StripTags(s.text).Length * 0.06f : 0f;   // as long as it takes to read
            _coachNext.SetActive(!s.read);
        }

        // ---------------------------------------------------------------- every frame

        void UpdateCoach()
        {
            if (_b == null) return;
            if (_coachReframeAt > 0 && Time.frameCount >= _coachReframeAt) { _coachReframeAt = 0; _b.Reframe(); }

            if (!_coachChecked && _firstPageChosen && _b.Ready)
            {
                _coachChecked = true;
                if (_b.WallCount == 0 && !_b.CoachSeen)
                {
                    _b.MarkCoachSeen();
                    ShowCoachOffer();
                }
            }

            if (_coachRoot == null || _coachStep < 0) return;
            var steps = CoachSteps();
            var s = steps[_coachStep];

            // the person undid the work of the step before: step back to it
            if (_coachStep > 0)
            {
                var prev = steps[_coachStep - 1];
                if (prev.state && prev.done != null && !prev.done()) { EnterCoachStep(_coachStep - 1); return; }
            }

            // the person left the place this step needs: point back to it first
            Rect? redirect = null;
            string redirectText = null;
            if (s.needsEdit && _tab != 1)
            {
                redirect = CoachRect(_tabButtons.Count > 1 ? _tabButtons[1].GetComponent<RectTransform>() : null);
                redirectText = "Ви вийшли з режиму редагування. Натисніть олівець, щоб повернутися.";
            }
            else if (s.page.HasValue && _page != s.page.Value)
            {
                int railIndex = s.page.Value == Page.EditFurniture ? 0 : s.page.Value == Page.EditTech ? 1 : 2;
                redirect = CoachRect(_railButtons.Count > railIndex ? _railButtons[railIndex].GetComponent<RectTransform>() : null);
                redirectText = "Поверніться в потрібний розділ ліворуч: натисніть підсвічену кнопку.";
            }
            else if (s.needsPlan && !_b.Plan2D)
            {
                redirect = CoachButton("2D");
                redirectText = "Тут потрібен вигляд зверху. Натисніть «2D».";
            }

            bool redirecting = redirectText != null;
            if (redirecting != _coachRedirect)
            {
                _coachRedirect = redirecting;
                _coachShownText = redirecting ? redirectText : _coachOwnText;
            }

            if (redirecting) { DrawCoachFrame(redirect, false, null); return; }

            // an explanation goes on by itself once there was time to read it
            if (s.read && Time.unscaledTime - _coachStepAt >= _coachReadFor)
            {
                if (_coachStep < steps.Count - 1) EnterCoachStep(_coachStep + 1); else StopCoach();
                return;
            }

            // done: a short pause so the person sees the result, then the next step
            if (s.done != null)
            {
                bool done = s.done();
                if (done && !_coachWasDone) { _coachWasDone = true; _coachDoneAt = Time.unscaledTime + 0.7f; }
                if (_coachWasDone && Time.unscaledTime >= _coachDoneAt) { EnterCoachStep(_coachStep + 1); return; }
            }

            DrawCoachFrame(s.target?.Invoke(), s.area, s.drag?.Invoke());
        }

        static string StripTags(string t) => System.Text.RegularExpressions.Regex.Replace(t ?? "", "<.*?>", "");

        // The bubble with the explanation, beside the arrow. It is drawn in IMGUI, so that no label of the plan can cover it.
        void DrawCoachBubble()
        {
            if (_coachRoot == null || _coachStep < 0 || !_coachBubbleValid || _canvas == null) return;
            float k = _canvas.scaleFactor;
            if (_coachBubbleStyle == null)
            {
                _coachBubbleStyle = new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true, alignment = TextAnchor.UpperLeft, normal = { textColor = Color.white } };
            }

            _coachBubbleStyle.fontSize = Mathf.RoundToInt(21f * k);
            float width = 430f * k, pad = 18f * k;
            var content = new GUIContent(_coachShownText);
            float textHeight = _coachBubbleStyle.CalcHeight(content, width - pad * 2f);
            float height = pad + textHeight + 4f * k + 14f * k + 36f * k + 10f * k;

            var gui = new Vector2(_coachBubbleAt.x * k + Screen.width * 0.5f, Screen.height * 0.5f - _coachBubbleAt.y * k);
            float x = _coachBubbleBelow ? gui.x - width * 0.5f : _coachBubbleRight ? gui.x + 56f * k : gui.x - 56f * k - width;
            float y = _coachBubbleBelow ? gui.y : gui.y - height * 0.5f;

            // the free part of the screen, and the plan on it: the bubble must not cover the plan (its walls, sizes, handles)
            var view = Rect.MinMaxRect((RailW + LeftW) * k, (TopH + 8f) * k, Screen.width - 8f, Screen.height - (BottomH + 8f) * k);
            Rect plan = Rect.zero;
            if (_b.PlanBounds(out var pmin, out var pmax))
            {
                var p0 = _b.PlanGui(pmin); var p1 = _b.PlanGui(pmax);
                plan = Rect.MinMaxRect(Mathf.Min(p0.x, p1.x) - 60f * k, Mathf.Min(p0.y, p1.y) - 40f * k, Mathf.Max(p0.x, p1.x) + 60f * k, Mathf.Max(p0.y, p1.y) + 40f * k);
            }

            Rect Fit(float px, float py) => new Rect(Mathf.Clamp(px, view.xMin, Mathf.Max(view.xMin, view.xMax - width)), Mathf.Clamp(py, view.yMin, Mathf.Max(view.yMin, view.yMax - height)), width, height);
            float Overlap(Rect r)
            {
                if (plan.width <= 0f) return 0f;
                float w = Mathf.Min(r.xMax, plan.xMax) - Mathf.Max(r.xMin, plan.xMin);
                float h = Mathf.Min(r.yMax, plan.yMax) - Mathf.Max(r.yMin, plan.yMin);
                return w > 0f && h > 0f ? w * h : 0f;
            }

            var rect = Fit(x, y);
            if (Overlap(rect) > 0f)
            {
                var options = new[]
                {
                    Fit(plan.xMax + 10f * k, view.yMin + 10f * k),               // to the right of the plan
                    Fit(plan.xMin - width - 10f * k, view.yMin + 10f * k),       // to the left
                    Fit(view.center.x - width * 0.5f, plan.yMax + 10f * k),      // below
                    Fit(view.center.x - width * 0.5f, plan.yMin - height - 10f * k), // above
                    Fit(view.xMax, view.yMin),                                   // the top right corner
                    Fit(view.xMax, view.yMax)                                    // the bottom right corner
                };
                float best = Overlap(rect);
                foreach (var option in options)
                {
                    float o = Overlap(option);
                    if (o < best) { best = o; rect = option; }
                    if (best <= 0f) break;
                }
            }

            var saved = GUI.color;
            GUI.color = CoachColor;
            GUI.DrawTexture(new Rect(rect.x - 3f, rect.y - 3f, rect.width + 6f, rect.height + 6f), Texture2D.whiteTexture);
            GUI.color = new Color(0.97f, 0.95f, 1f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = new Color(0.10f, 0.10f, 0.33f);
            GUI.Label(new Rect(rect.x + pad, rect.y + pad, width - pad * 2f, textHeight), _coachShownText, _coachBubbleStyle);
            float lineY = rect.y + pad + textHeight + 4f * k;
            if (_coachReadFor > 0f)
            {
                // how long the bubble stays: a line that runs out
                float left = 1f - Mathf.Clamp01((Time.unscaledTime - _coachStepAt) / _coachReadFor);
                GUI.color = new Color(0.80f, 0.78f, 0.92f);
                GUI.DrawTexture(new Rect(rect.x + pad, lineY, width - pad * 2f, 5f * k), Texture2D.whiteTexture);
                GUI.color = CoachColor;
                GUI.DrawTexture(new Rect(rect.x + pad, lineY, (width - pad * 2f) * left, 5f * k), Texture2D.whiteTexture);
            }

            GUI.color = Color.white;
            var btn = new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(18f * k), fontStyle = FontStyle.Bold };
            if (GUI.Button(new Rect(rect.xMax - pad - 150f * k, lineY + 14f * k, 150f * k, 36f * k), "Пропустити", btn))
                EnterCoachStep(_coachStep + 1);

            GUI.color = saved;
        }

        // places the dashes along a straight piece; returns how many dashes are used so far
        int CoachDashes(int used, Vector2 p0, Vector2 p1, float phase, float alpha)
        {
            float len = Vector2.Distance(p0, p1);
            if (len < 1f) return used;
            int n = Mathf.Max(1, Mathf.RoundToInt(len / 26f));
            float step = len / n;
            float dash = step * 0.58f;
            var dir = (p1 - p0) / len;
            float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
            for (int k = 0; k < n && used < _coachDashes.Count; k++)
            {
                float pos = k * step + (phase % step);
                if (pos + dash > len) pos = Mathf.Max(0f, len - dash);
                var d = _coachDashes[used];
                if (!d.gameObject.activeSelf) d.gameObject.SetActive(true);
                d.anchoredPosition = p0 + dir * (pos + dash * 0.5f);
                d.sizeDelta = new Vector2(dash, 5f);
                d.localRotation = Quaternion.Euler(0f, 0f, angle);
                _coachDashImages[used].color = new Color(CoachColor.r, CoachColor.g, CoachColor.b, alpha);
                used++;
            }

            return used;
        }

        int CoachFrame(int used, Rect r, float phase, float alpha)
        {
            var a = new Vector2(r.xMin, r.yMax); var b = new Vector2(r.xMax, r.yMax);
            var c = new Vector2(r.xMax, r.yMin); var d = new Vector2(r.xMin, r.yMin);
            used = CoachDashes(used, a, b, phase, alpha);
            used = CoachDashes(used, b, c, phase, alpha);
            used = CoachDashes(used, c, d, phase, alpha);
            return CoachDashes(used, d, a, phase, alpha);
        }

        void DrawCoachFrame(Rect? target, bool area, (Vector2, Vector2)? drag)
        {
            float phase = (Time.unscaledTime * 36f);
            float alpha = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 5f);
            int used = 0;
            _coachBubbleValid = false;
            bool arrow = false;
            var arrowPos = Vector2.zero;
            float arrowAngle = 0f;

            if (target.HasValue)
            {
                var r = target.Value;
                r = new Rect(r.x - 8f, r.y - 8f, r.width + 16f, r.height + 16f);
                used = CoachFrame(used, r, phase, alpha);
                if (!area)
                {
                    bool fromRight = r.center.x < CanvasRect.rect.center.x;
                    float bounce = Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f)) * 14f;
                    arrow = true;
                    arrowPos = fromRight ? new Vector2(r.xMax + 54f + bounce, r.center.y) : new Vector2(r.xMin - 54f - bounce, r.center.y);
                    arrowAngle = fromRight ? 180f : 0f;
                    _coachBubbleValid = true;
                    _coachBubbleAt = arrowPos;
                    _coachBubbleRight = fromRight;
                    _coachBubbleBelow = false;
                }
                else
                {
                    _coachBubbleValid = true;
                    _coachBubbleAt = new Vector2(r.center.x, r.yMax - 20f);
                    _coachBubbleBelow = true;
                }
            }

            if (drag.HasValue)
            {
                var (a, b) = drag.Value;
                used = CoachFrame(used, new Rect(a.x - 30f, a.y - 30f, 60f, 60f), phase, alpha);
                used = CoachFrame(used, new Rect(b.x - 30f, b.y - 30f, 60f, 60f), phase, alpha);
                var dir = (b - a).normalized;
                used = CoachDashes(used, a + dir * 30f, b - dir * 30f, phase, alpha);
                // the arrow runs from the start to the end again and again
                float t = (Time.unscaledTime * 0.45f) % 1f;
                arrow = true;
                arrowPos = Vector2.Lerp(a, b, t);
                arrowAngle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
                var planArea = CoachPlanArea();
                _coachBubbleValid = planArea.HasValue;
                if (planArea.HasValue) { _coachBubbleAt = new Vector2(planArea.Value.center.x, planArea.Value.yMax - 20f); _coachBubbleBelow = true; }
            }

            for (int i = used; i < _coachDashes.Count; i++) if (_coachDashes[i].gameObject.activeSelf) _coachDashes[i].gameObject.SetActive(false);
            _coachArrow.gameObject.SetActive(arrow);
            if (arrow)
            {
                _coachArrow.anchoredPosition = arrowPos;
                _coachArrow.localRotation = Quaternion.Euler(0f, 0f, arrowAngle);
            }
        }
    }
}
