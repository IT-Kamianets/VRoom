using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Editing the technical networks by hand, in the 2D plan and in the 3D view: pick a section (electrical, water, ...),
    /// click a piece, drag it (it sticks to the walls), change its height, delete it, or add a new one. Nothing is forbidden:
    /// a piece that breaks a rule of placing is kept, and an official warning is shown for it.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        int _infraEditNet = -1;      // the section being edited, -1 = none
        int _infraSel = -1;          // id of the selected piece
        string _infraAdding;         // the kind of a piece that the next click puts on the plan
        bool _infraDrag;
        float _infraRebuildAt;
        readonly List<(int item, int net, string text)> _infraWarn = new List<(int item, int net, string text)>();
        GUIStyle _infraLabel;
        Snapshot _infraSnap;
        InfraItem _infraBackup;     // the piece as it was before the last change, to go back to
        bool _infraBackupNew;
        string _infraPending;       // the warning shown in the middle of the screen, waiting for OK or Back
        string _infraPendingHint = "";
        int _infraPendingNet;

        // the warning is shown by the editor screen: what it says, for which section, and the two answers
        public string InfraPending => _infraPending;
        public string InfraPendingHint => _infraPendingHint;
        public int InfraPendingNet => _infraPendingNet;
        public void InfraKeep() => InfKeep();
        public void InfraRevert() => InfRevert();
        GUIStyle _infraTitleStyle, _infraTextStyle, _infraBtnStyle;

        static InfraItem InfClone(InfraItem a) => new InfraItem { id = a.id, net = a.net, kind = a.kind, x = a.x, z = a.z, h = a.h, nx = a.nx, nz = a.nz, w = a.w };

        // after a change: if the piece breaks a rule, the warning appears in the middle of the screen
        void InfAfterChange()
        {
            var it = InfSelected();
            var texts = new List<string>();
            foreach (var w in _infraWarn) if (it != null && w.item == it.id) texts.Add(w.text.Replace("ПОПЕРЕДЖЕННЯ. ", ""));
            if (texts.Count == 0) { _infraBackup = null; return; }
            _infraPending = texts[0];
            _infraPendingHint = texts.Count > 1 ? texts[1] : "Елемент можна залишити як є, але його розташування не відповідає рекомендованим нормам.";
            _infraPendingNet = it.net;
            Version++;
        }

        void InfRevert()
        {
            if (_infraBackup != null)
            {
                if (_infraBackupNew) _infra.RemoveAll(i => i.id == _infraBackup.id);
                else { int ix = _infra.FindIndex(i => i.id == _infraBackup.id); if (ix >= 0) _infra[ix] = _infraBackup; }
            }

            if (_infraBackupNew) _infraSel = -1;
            _infraBackup = null;
            if (_undo.Count > 0) _undo.RemoveAt(_undo.Count - 1);   // the change is taken back, so it is not a step of the history either
            _infraPending = null;
            RefreshInfra(false);
        }

        void InfKeep()
        {
            _infraBackup = null;
            _infraPending = null;
            Version++;
        }

        Rect InfModalRect(float s) => new Rect(Screen.width * 0.5f - 330f * s, Screen.height * 0.5f - 160f * s, 660f * s, 320f * s);
        Rect InfOkRect(float s) { var r = InfModalRect(s); return new Rect(r.x + 40f * s, r.yMax - 80f * s, 270f * s, 52f * s); }
        Rect InfBackRect(float s) { var r = InfModalRect(s); return new Rect(r.xMax - 310f * s, r.yMax - 80f * s, 270f * s, 52f * s); }

        // ---------------------------------------------------------------- the public face (for the editor screen)

        public int InfraEditNet => _infraEditNet;
        public bool InfraHasItems => _infra.Count > 0;

        public void InfraSetEditNet(int net)
        {
            if (net == _infraEditNet) return;
            _infraEditNet = net;
            _infraSel = -1;
            _infraAdding = null;
            _infraDrag = false;
            Version++;
        }

        /// <summary>The kinds of pieces of a section, to add: (kind, name).</summary>
        public List<(string kind, string label)> InfraKindsOf(int net)
        {
            var list = new List<(string kind, string label)>();
            foreach (var k in InfraKinds) if (k.net == net) list.Add((k.kind, k.label));
            return list;
        }

        public void InfraBeginAdd(string kind)
        {
            _infraAdding = _infraAdding == kind ? null : kind;
            _infraSel = -1;
            Version++;
        }

        public string InfraAddingLabel => _infraAdding == null ? "" : InfDef(_infraAdding).label;

        InfraItem InfSelected() => _infra.Find(i => i.id == _infraSel);

        public bool InfraHasSelection => InfSelected() != null;
        public string InfraSelLabel { get { var it = InfSelected(); return it == null ? "" : InfDef(it.kind).label; } }
        public float InfraSelHeight { get { var it = InfSelected(); return it == null ? 0f : it.h; } }

        /// <summary>Where the selected piece stands: the room it is in.</summary>
        public string InfraSelRoom { get { var it = InfSelected(); return it == null ? "" : InfName(InfRoomOf(it)); } }

        public void InfraAdjustHeight(float delta)
        {
            var it = InfSelected();
            if (it == null) return;
            if (_infraPending != null) return;
            PushUndo();
            _infraBackup = InfClone(it);
            _infraBackupNew = false;
            it.h = Mathf.Clamp(Mathf.Round((it.h + delta) * 100f) / 100f, 0f, 3f);
            RefreshInfra(false);
            InfAfterChange();
        }

        public void InfraDeleteSelected()
        {
            var it = InfSelected();
            if (it == null) return;
            PushUndo();
            _infra.Remove(it);
            _infraSel = -1;
            RefreshInfra(false);
        }

        /// <summary>The warnings of a section (a negative number: all sections).</summary>
        public List<string> InfraWarnings(int net)
        {
            var list = new List<string>();
            foreach (var w in _infraWarn) if (net < 0 || w.net == net) list.Add(w.text);
            return list;
        }

        public string InfraSignature => _infraEditNet + "|" + _infraSel + "|" + (InfSelected() != null ? InfSelected().h.ToString("0.00", CultureInfo.InvariantCulture) : "") + "|" + _infraWarn.Count + "|" + _infra.Count + "|" + _infraAdding;

        // After a change: lines are drawn again, the rules are checked, the project is saved.
        void RefreshInfra(bool full)
        {
            if (full) _infraPrepared = false;
            CheckInfra();
            DestroyNetworks();
            ApplyNetworks();
            if (!_infraDrag) Save();
            Version++;
        }

        // ---------------------------------------------------------------- the rules: warnings, never bans

        static string InfMetres(float v) => v.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',') + " м";

        void CheckInfra()
        {
            _infraWarn.Clear();
            if (_gState == null) return;
            PrepareInfra();
            if (_infraMode != 1) return;

            void Warn(InfraItem it, string text) => _infraWarn.Add((it == null ? -1 : it.id, it == null ? -1 : it.net, "ПОПЕРЕДЖЕННЯ. " + text));

            var water = new List<InfraItem>();
            var gas = new List<InfraItem>();
            var socketsOf = new Dictionary<int, int>();
            foreach (var it in _infra)
            {
                if (it.kind == "bath" || it.kind == "basin" || it.kind == "sink" || it.kind == "toilet") water.Add(it);
                if (it.kind == "cooker" || it.kind == "gasriser") gas.Add(it);
            }

            foreach (var it in _infra)
            {
                var p = InfP(it);
                int r = InfRoomOf(it);
                string room = "«" + InfName(r) + "»";
                var rk = r >= 0 && r < _iKind.Length ? _iKind[r] : RoomKind.Room;
                string label = InfDef(it.kind).label;

                if (r < 0)
                {
                    Warn(it, label + " розташовано поза приміщеннями квартири. Обладнання слід встановлювати всередині приміщень.");
                    continue;
                }

                switch (it.kind)
                {
                    case "socket":
                        socketsOf[r] = socketsOf.TryGetValue(r, out var cnt) ? cnt + 1 : 1;
                        if (it.h < 0.3f - 1e-3f) Warn(it, "Розетку в приміщенні " + room + " встановлено надто низько: " + InfMetres(it.h) + " від підлоги. Згідно з ПУЕ розетки розміщують на висоті не менше ніж 0,3 м.");
                        if (it.h > 1.6f) Warn(it, "Розетку в приміщенні " + room + " встановлено надто високо: " + InfMetres(it.h) + ". Звичайна висота розеток — до 1,6 м від підлоги.");
                        if (rk == RoomKind.Kitchen && (it.h < 0.9f || it.h > 1.3f) && it.h >= 0.3f) Warn(it, "Розетку на кухні (" + InfMetres(it.h) + ") рекомендовано встановлювати над стільницею, на висоті 1,0–1,2 м.");
                        if (rk == RoomKind.Bath)
                        {
                            if (it.h < 1.0f) Warn(it, "У санвузлі розетку (" + InfMetres(it.h) + ") слід встановлювати не нижче ніж 1,0 м від підлоги, у вологозахищеному виконанні (IP44) та через пристрій захисного відключення.");
                            foreach (var w in water) if (Vector2.Distance(p, InfP(w)) < 0.6f) { Warn(it, "Розетку в санвузлі розташовано ближче ніж 0,6 м до водопровідної точки («" + InfDef(w.kind).label + "»)."); break; }
                        }

                        if (InfDDoor(p) < 0.3f) Warn(it, "Розетку в приміщенні " + room + " розташовано ближче ніж 0,3 м до дверного отвору.");
                        foreach (var g in gas) if (Vector2.Distance(p, InfP(g)) < 0.5f) { Warn(it, "Розетку в приміщенні " + room + " розташовано ближче ніж 0,5 м до газового обладнання. Мінімальна відстань за ДБН — 0,5 м."); break; }
                        break;
                    case "switch":
                        if (it.h < 0.8f || it.h > 1.1f) Warn(it, "Вимикач у приміщенні " + room + " встановлено на висоті " + InfMetres(it.h) + ". Звичайна висота вимикачів — 0,8–1,1 м від підлоги.");
                        if (rk == RoomKind.Bath) Warn(it, "Вимикач розміщено всередині санвузла. Вимикачі для вологих приміщень слід виносити за його межі.");
                        if (InfDDoor(p) > 1.2f) Warn(it, "Вимикач у приміщенні " + room + " розташовано далеко від дверей (" + InfMetres(InfDDoor(p)) + "). Його слід встановлювати біля дверного отвору.");
                        break;
                    case "panel":
                        if (it.h < 1.4f || it.h > 1.8f) Warn(it, "Електрощит встановлено на висоті " + InfMetres(it.h) + ". Рекомендована висота — 1,4–1,8 м від підлоги.");
                        if (rk == RoomKind.Bath || rk == RoomKind.Kitchen) Warn(it, "Електрощит розміщено в приміщенні " + room + ". Щит не слід встановлювати у санвузлі або на кухні.");
                        break;
                    case "wriser": case "toilet": case "basin": case "bath": case "washer": case "sink": case "dishwasher":
                        if (rk != RoomKind.Bath && rk != RoomKind.Kitchen && !(it.kind == "washer" && rk == RoomKind.Hall))
                            Warn(it, label + " розташовано в приміщенні " + room + ". Водопровідні точки слід розміщувати в санвузлі або на кухні.");
                        break;
                    case "radiator":
                        if (rk == RoomKind.Balcony) Warn(it, "Радіатор розміщено на балконі " + room + ". Балкони й лоджії не опалюють.");
                        if (InfDWin(p) > 0.6f) Warn(it, "Радіатор у приміщенні " + room + " розташовано на відстані " + InfMetres(InfDWin(p)) + " від вікна. Радіатори встановлюють під вікнами.");
                        if (it.h < 0.1f) Warn(it, "Радіатор встановлено надто низько (" + InfMetres(it.h) + "): відстань до підлоги має бути не менше 0,1 м.");
                        break;
                    case "vent":
                        if (rk != RoomKind.Bath && rk != RoomKind.Kitchen) Warn(it, "Витяжну решітку розташовано в приміщенні " + room + ". Витяжку влаштовують на кухні та в санвузлах.");
                        if (it.h < 2.0f) Warn(it, "Витяжну решітку встановлено на висоті " + InfMetres(it.h) + ". Її розташовують під стелею, не нижче ніж 2,0 м.");
                        break;
                    case "cooker":
                        if (rk != RoomKind.Kitchen) Warn(it, "Газову плиту розміщено в приміщенні " + room + ". Згідно з ДБН В.2.5-20 газові прилади встановлюють лише на кухні.");
                        if (InfDWin(p) < 0.5f) Warn(it, "Газову плиту розташовано ближче ніж 0,5 м до вікна.");
                        if (InfDDoor(p) < 0.8f) Warn(it, "Газову плиту розташовано ближче ніж 0,8 м до дверей.");
                        break;
                    case "gasriser":
                        if (rk != RoomKind.Kitchen) Warn(it, "Газовий стояк розміщено в приміщенні " + room + ". Газові мережі прокладають лише до кухні.");
                        break;
                    case "board":
                        if (rk == RoomKind.Bath) Warn(it, "Слабкострумовий щиток розміщено у санвузлі.");
                        break;
                    case "lvpoint":
                        if (it.h < 0.3f - 1e-3f) Warn(it, "Точку підключення (ТБ, інтернет) в приміщенні " + room + " встановлено надто низько: " + InfMetres(it.h) + ".");
                        break;
                }
            }

            // per room: enough sockets
            for (int r = 0; r < _iKind.Length; r++)
            {
                if (_iKind[r] == RoomKind.Bath || _iKind[r] == RoomKind.Balcony) continue;
                int have = socketsOf.TryGetValue(r, out var c) ? c : 0;
                int need = _iKind[r] == RoomKind.Kitchen ? 4 : _iKind[r] == RoomKind.Hall ? 1 : Mathf.Max(2, Mathf.CeilToInt(_rooms[r].area / 6f));
                if (have < need) Warn(null, "У приміщенні «" + NameOf(r) + "» " + have + " розеток із " + need + " рекомендованих (орієнтовно одна на 6 м², на кухні не менше 4).");
            }

            if (!_infra.Exists(i => i.kind == "panel")) Warn(null, "Електрощит відсутній: електромережа не має джерела живлення.");
            foreach (var kw in new[] { ("cooker", "Газова плита") })
            {
                bool kitchen = false;
                for (int r = 0; r < _iKind.Length; r++) if (_iKind[r] == RoomKind.Kitchen) kitchen = true;
                if (kitchen && !_infra.Exists(i => i.kind == kw.Item1)) _infraWarn.Add((-1, 3, "ПОПЕРЕДЖЕННЯ. На кухні немає газового обладнання (" + kw.Item2 + ")."));
            }
        }

        // ---------------------------------------------------------------- mouse: pick, drag, place (2D plan and 3D view)

        // where a piece is on the screen (2D plan: from above; 3D: perspective), in GUI pixels
        bool InfScreen(Camera cam, InfraItem it, out Vector2 gui)
        {
            gui = Vector2.zero;
            var pr = cam.pixelRect;
            var view = new Rect(pr.x, Screen.height - pr.yMax, pr.width, pr.height);
            if (_plan2D)
            {
                gui = WorldToGui(cam, new Vector2(it.x, it.z));
                return view.Contains(gui);
            }

            var sp = cam.WorldToScreenPoint(new Vector3(it.x, it.h, it.z));
            if (sp.z <= 0f) return false;
            gui = new Vector2(sp.x, Screen.height - sp.y);
            return view.Contains(gui);
        }

        // the point of the floor plan under the mouse, on the plane at a height (the 2D plan looks straight down)
        Vector2 InfMouseWorld(Camera cam, Vector2 mouse, float height)
        {
            var ray = cam.ScreenPointToRay(new Vector3(mouse.x, Screen.height - mouse.y, 0f));
            float t = Mathf.Abs(ray.direction.y) < 1e-5f ? 0f : (height - ray.origin.y) / ray.direction.y;
            var hit = ray.origin + ray.direction * Mathf.Max(t, 0f);
            return new Vector2(hit.x, hit.z);
        }

        // A piece on a wall sticks to the nearest place along the walls; a lamp is free.
        void InfSnap(InfraItem it, Vector2 p)
        {
            PrepareInfra();
            if (InfDef(it.kind).free)
            {
                it.x = Mathf.Round(p.x * 20f) / 20f;
                it.z = Mathf.Round(p.y * 20f) / 20f;
                return;
            }

            bool found = false;
            float best = float.MaxValue;
            InfraSpot bs = default;
            for (int r = 0; r < _iSpots.Length; r++)
            {
                foreach (var s in _iSpots[r])
                {
                    float d = (s.p - p).sqrMagnitude;
                    if (d < best) { best = d; bs = s; found = true; }
                }
            }

            if (!found) return;
            it.x = bs.p.x;
            it.z = bs.p.y;
            it.nx = bs.n.x;
            it.nz = bs.n.y;
        }

        void InfraGUI()
        {
            if (_infraEditNet < 0 || _infraMode != 1 || LayerView != 1) return;
            var cam = Camera.main;
            if (cam == null) return;
            var e = Event.current;
            float s = Screen.height / 900f;
            bool overUi = OverUi(e.mousePosition, s);

            if (_infraPending != null)
            {
                if (e.type == EventType.Repaint) { DrawInfraHandles(cam, s); return; }
                if (e.type == EventType.MouseDown && e.button == 0)
                {
                    if (InfOkRect(s).Contains(e.mousePosition)) InfKeep();
                    else if (InfBackRect(s).Contains(e.mousePosition)) InfRevert();
                }
                else if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) InfRevert();
                else if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)) InfKeep();
                if (e.type != EventType.Layout && e.type != EventType.Repaint) e.Use();
                return;
            }

            if (e.type == EventType.Repaint)
            {
                DrawInfraHandles(cam, s);
                return;
            }

            if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Delete || e.keyCode == KeyCode.Backspace) && _infraSel >= 0 && GUIUtility.keyboardControl == 0)
            {
                InfraDeleteSelected();
                e.Use();
                return;
            }

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && (_infraAdding != null || _infraSel >= 0))
            {
                _infraAdding = null;
                _infraSel = -1;
                Version++;
                e.Use();
                return;
            }

            if (e.type == EventType.MouseDown && e.button == 0 && !overUi)
            {
                if (_infraAdding != null)
                {
                    var def = InfDef(_infraAdding);
                    PushUndo();
                    var it = InfAdd(_infraAdding, InfMouseWorld(cam, e.mousePosition, def.h), Vector2.zero);
                    InfSnap(it, new Vector2(it.x, it.z));
                    if (it.kind == "radiator") it.w = 1f;
                    _infraBackup = InfClone(it);
                    _infraBackupNew = true;
                    _infraSel = it.id;
                    _infraAdding = null;
                    RefreshInfra(false);
                    InfAfterChange();
                    e.Use();
                    return;
                }

                InfraItem hit = null;
                float best = 18f * s;
                foreach (var it in _infra)
                {
                    if (it.net != _infraEditNet || !InfScreen(cam, it, out var g)) continue;
                    float d = Vector2.Distance(g, e.mousePosition);
                    if (d < best) { best = d; hit = it; }
                }

                if (hit != null)
                {
                    _infraSel = hit.id;
                    _infraBackup = InfClone(hit);
                    _infraSnap = Take();
                    _infraBackupNew = false;
                    _infraDrag = true;
                    Version++;
                    e.Use();
                }
                else if (_infraSel >= 0)
                {
                    _infraSel = -1;
                    Version++;
                }
            }
            else if (e.type == EventType.MouseDrag && _infraDrag)
            {
                var it = InfSelected();
                if (it != null)
                {
                    InfSnap(it, InfMouseWorld(cam, e.mousePosition, it.h));
                    if (Time.unscaledTime >= _infraRebuildAt)
                    {
                        _infraRebuildAt = Time.unscaledTime + 0.08f;
                        CheckInfra();
                        DestroyNetworks();
                        ApplyNetworks();
                    }
                }

                e.Use();
            }
            else if (e.rawType == EventType.MouseUp && _infraDrag)
            {
                _infraDrag = false;
                var moved = InfSelected();
                bool changed = moved != null && _infraBackup != null && (Mathf.Abs(moved.x - _infraBackup.x) > 1e-4f || Mathf.Abs(moved.z - _infraBackup.z) > 1e-4f);
                if (changed) PushSnapshot(_infraSnap);
                else _infraBackup = null;
                _infraSnap = null;
                RefreshInfra(false);
                if (changed) InfAfterChange();
                e.Use();
            }
        }

        void DrawInfraModal(float s)
        {
            if (_infraTitleStyle == null)
            {
                _infraTitleStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, normal = { textColor = new Color(0.85f, 0.15f, 0.15f) } };
                _infraTextStyle = new GUIStyle(GUI.skin.label) { wordWrap = true, alignment = TextAnchor.UpperLeft, normal = { textColor = Color.white } };
                _infraBtnStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
            }

            var saved = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.35f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            var r = InfModalRect(s);
            GUI.color = new Color(0.85f, 0.15f, 0.15f);
            GUI.DrawTexture(new Rect(r.x - 3f, r.y - 3f, r.width + 6f, r.height + 6f), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            _infraTitleStyle.fontSize = Mathf.RoundToInt(26f * s);
            _infraTextStyle.fontSize = Mathf.RoundToInt(17f * s);
            _infraBtnStyle.fontSize = Mathf.RoundToInt(17f * s);
            GUI.Label(new Rect(r.x + 30f * s, r.y + 14f * s, r.width - 60f * s, 44f * s), "ПОПЕРЕДЖЕННЯ", _infraTitleStyle);
            GUI.color = new Color(0.08f, 0.1f, 0.18f);
            GUI.Label(new Rect(r.x + 30f * s, r.y + 66f * s, r.width - 60f * s, r.height - 150f * s), _infraPending, _infraTextStyle);
            GUI.color = new Color(0.58f, 0.40f, 0.96f);
            GUI.DrawTexture(InfOkRect(s), Texture2D.whiteTexture);
            GUI.color = new Color(0.35f, 0.38f, 0.5f);
            GUI.DrawTexture(InfBackRect(s), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(InfOkRect(s), "ОК (ігнорувати)", _infraBtnStyle);
            GUI.Label(InfBackRect(s), "Повернути як було", _infraBtnStyle);
            GUI.color = saved;
        }

        void DrawInfraHandles(Camera cam, float s)
        {
            if (_infraLabel == null) _infraLabel = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, normal = { textColor = Color.white } };
            var saved = GUI.color;
            var warned = new HashSet<int>();
            foreach (var w in _infraWarn) if (w.item >= 0) warned.Add(w.item);

            foreach (var it in _infra)
            {
                if (it.net != _infraEditNet || !InfScreen(cam, it, out var g)) continue;
                bool sel = it.id == _infraSel;
                float size = (sel ? 20f : 14f) * s;
                var color = UtilityColor(it.net);
                GUI.color = sel ? new Color(0.58f, 0.40f, 0.96f) : warned.Contains(it.id) ? new Color(0.9f, 0.15f, 0.15f) : Color.white;
                GUI.DrawTexture(new Rect(g.x - size * 0.5f - 3f, g.y - size * 0.5f - 3f, size + 6f, size + 6f), Texture2D.whiteTexture);
                GUI.color = color;
                GUI.DrawTexture(new Rect(g.x - size * 0.5f, g.y - size * 0.5f, size, size), Texture2D.whiteTexture);
                if (sel)
                {
                    string text = InfDef(it.kind).label + ", " + InfMetres(it.h);
                    var r = new Rect(g.x + size, g.y - 14f * s, 12f * s * text.Length * 0.62f + 16f, 28f * s);
                    GUI.color = new Color(0.05f, 0.07f, 0.13f, 0.9f);
                    GUI.DrawTexture(r, Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    GUI.Label(new Rect(r.x + 8f, r.y, r.width, r.height), text, _infraLabel);
                }
            }

            GUI.color = saved;
        }
    }
}
