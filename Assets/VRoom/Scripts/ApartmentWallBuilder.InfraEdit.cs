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
        bool _infraVariantOpen;      // the list of socket looks (single, double, triple ...) is open

        static readonly string[] GangNames = { "одинарна", "подвійна", "потрійна", "четверна", "п'ятірна" };

        // the section whose pieces the mouse can touch now: the chosen one on the infrastructure page, the electrical one on the walls page
        int InfEditNet() => LayerView == 1 ? _infraEditNet : _wallEdit ? 0 : -1;

        static bool InfOnWalls(InfraItem it) => it.kind == "socket" || it.kind == "switch" || it.kind == "lamp";
        static Rect InfVariantButton(Vector2 g, float s) => new Rect(g.x + 22f * s, g.y - 46f * s, 190f * s, 30f * s);
        static Rect InfVariantOption(Vector2 g, float s, int k) => new Rect(g.x + 22f * s + (k - 1) * 38f * s, g.y - 12f * s, 34f * s, 30f * s);
        GUIStyle _infraVarStyle;
        int _infraSel = -1;          // id of the selected piece
        string _infraAdding;         // the kind of a piece that the next click puts on the plan
        bool _infraDrag;
        float _infraRebuildAt;
        List<(int item, int net, string text)> _infraWarn = new List<(int item, int net, string text)>();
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

        static InfraItem InfClone(InfraItem a) => new InfraItem { id = a.id, net = a.net, kind = a.kind, x = a.x, z = a.z, h = a.h, nx = a.nx, nz = a.nz, w = a.w, gang = a.gang };

        // after a change: if the piece breaks a rule, the warning appears in the middle of the screen
        void InfAfterChange()
        {
            _infraManual = true;
            var it = InfSelected();
            var texts = new List<string>();
            foreach (var w in _infraWarn) if (it != null && w.item == it.id) texts.Add(w.text.Replace("ПОПЕРЕДЖЕННЯ. ", ""));
            if (texts.Count == 0) { _infraBackup = null; return; }
            _infraPending = texts[0];
            _infraPendingHint = texts.Count > 1 ? texts[1] : "Елемент можна залишити як є, але його розташування не відповідає рекомендованим нормам.";
            _infraPendingNet = it.net;
            Version++;
        }

        System.Action _pendingRevert;   // what "Повернути як було" does when the notice is about furniture, not about a piece of the networks

        System.Action _pendingFix;      // moves what the piece covers to a free place of the wall; null when that is not possible

        /// <summary>What the program offers to do itself about the notice ("Пересунути розетку"), or an empty text.</summary>
        public string InfraPendingFix { get; private set; } = "";

        public void InfraFix()
        {
            var fix = _pendingFix;
            InfKeep();
            fix?.Invoke();
        }

        void InfRevert()
        {
            _pendingFix = null;
            InfraPendingFix = "";
            if (_pendingRevert != null)
            {
                var action = _pendingRevert;
                _pendingRevert = null;
                _infraPending = null;
                _infraBackup = null;
                action();
                return;
            }

            if (_infraBackup != null)
            {
                if (_infraBackupNew) _infra.RemoveAll(i => i.id == _infraBackup.id);
                else { int ix = _infra.FindIndex(i => i.id == _infraBackup.id); if (ix >= 0) _infra[ix] = _infraBackup; }
            }

            if (_infraBackupNew) _infraSel = -1;
            _infraBackup = null;
            if (_undo.Count > 0) { _infraManual = _undo[_undo.Count - 1].infraManual; _undo.RemoveAt(_undo.Count - 1); }   // the change is taken back, so it is not a step of the history either
            _infraPending = null;
            RefreshInfra(false);
        }

        void InfKeep()
        {
            _infraBackup = null;
            _pendingRevert = null;
            _pendingFix = null;
            InfraPendingFix = "";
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
        public float InfraSelHeight { get { var it = InfSelected(); return it == null ? 0f : it.kind == "lamp" ? InfLampH(it) : it.h; } }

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
            float from = it.kind == "lamp" ? InfLampH(it) : it.h;   // a lamp of an old project hangs at the ceiling, whatever is written
            it.h = Mathf.Clamp(Mathf.Round((from + delta) * 100f) / 100f, 0f, InfTop());
            if (it.kind == "lamp" && InfOldLamp(it)) it.h += delta < 0f ? -0.01f : 0.01f;   // this very height means "at the ceiling"
            RefreshInfra(false);
            InfAfterChange();
        }

        public void InfraDeleteSelected()
        {
            var it = InfSelected();
            if (it == null) return;
            PushUndo();
            _infraManual = true;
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
                        bool lowInLiving = it.h < 0.5f && r >= 0 && r < _rooms.Count && KitchenLiving(_rooms[r].name);   // by the sofa, not over the worktop
                        if (rk == RoomKind.Kitchen && !lowInLiving && (it.h < 0.9f || it.h > 1.3f) && it.h >= 0.3f) Warn(it, "Розетку на кухні (" + InfMetres(it.h) + ") рекомендовано встановлювати над стільницею, на висоті 1,0–1,2 м.");
                        if (rk == RoomKind.Bath)
                        {
                            if (it.h < 1.0f) Warn(it, "У санвузлі розетку (" + InfMetres(it.h) + ") слід встановлювати не нижче ніж 1,0 м від підлоги, у вологозахищеному виконанні (IP44) та через пристрій захисного відключення.");
                            foreach (var w in water) if (Vector2.Distance(p, InfP(w)) < 0.6f) { Warn(it, "Розетку в санвузлі розташовано ближче ніж 0,6 м до водопровідної точки («" + InfDef(w.kind).label + "»)."); break; }
                            // the bath stands along the wall with its tap: the socket must not hang over it
                            foreach (var w in water)
                                if (w.kind == "bath" && Vector2.Distance(p, InfP(w)) >= 0.6f && Vector2.Distance(p, InfP(w)) < 1.6f && Mathf.Abs(Vector2.Dot(p - InfP(w), InfN(w))) < 0.2f)
                                { Warn(it, "Розетка в санвузлі висить над ванною. Перенесіть її на іншу стіну: до краю ванни має бути не менше ніж 0,6 м."); break; }
                        }

                        if (rk == RoomKind.Kitchen) foreach (var w in water) if (Vector2.Distance(p, InfP(w)) < 0.5f) { Warn(it, "Розетку на кухні розташовано ближче ніж 0,5 м до точки «" + InfDef(w.kind).label + "». Вода не повинна потрапляти на розетку."); break; }
                        if (OnStairs(p, 0.05f)) Warn(it, "Розетку в приміщенні " + room + " розташовано за сходами: до неї не дістатися.");
                        else if (InfDDoor(p) < 0.3f || InfLeafZone(p)) Warn(it, "Розетку в приміщенні " + room + " розташовано в дверному отворі, ближче ніж 0,3 м до нього або там, де відкривається полотно дверей.");
                        foreach (var g in gas) if (Vector2.Distance(p, InfP(g)) < 0.5f) { Warn(it, "Розетку в приміщенні " + room + " розташовано ближче ніж 0,5 м до газового обладнання. Мінімальна відстань за ДБН — 0,5 м."); break; }
                        break;
                    case "switch":
                        if (it.h < 0.8f || it.h > 1.1f) Warn(it, "Вимикач у приміщенні " + room + " встановлено на висоті " + InfMetres(it.h) + ". Звичайна висота вимикачів — 0,8–1,1 м від підлоги.");
                        if (rk == RoomKind.Bath) Warn(it, "Вимикач розміщено всередині санвузла. Вимикачі для вологих приміщень слід виносити за його межі.");
                        if (OnStairs(p, 0.05f)) Warn(it, "Вимикач у приміщенні " + room + " розташовано за сходами: до нього не дістатися.");
                        else if (InfDDoor(p) > 1.2f && InfDStairs(p) > 1.2f) Warn(it, "Вимикач у приміщенні " + room + " розташовано далеко від дверей (" + InfMetres(InfDDoor(p)) + "). Його слід встановлювати біля дверного отвору.");
                        break;
                    case "lamp":
                        if (InfDDoor(p) < 0.4f) Warn(it, "Світильник у приміщенні " + room + " розташовано ближче ніж 0,4 м до дверного отвору. Світильники слід розміщувати в межах приміщення, не над дверима.");
                        break;
                    case "panel":
                        if (it.h < 1.4f || it.h > 1.8f) Warn(it, "Електрощит встановлено на висоті " + InfMetres(it.h) + ". Рекомендована висота — 1,4–1,8 м від підлоги.");
                        if (rk == RoomKind.Bath || rk == RoomKind.Kitchen) Warn(it, "Електрощит розміщено в приміщенні " + room + ". Щит не слід встановлювати у санвузлі або на кухні.");
                        break;
                    case "wriser":
                        if (_floorIndex == 1 && _other.infra.Exists(i => i.kind == "wriser") && !OverRiser("wriser", p))
                            Warn(it, "Стояк води в приміщенні " + room + " стоїть не над стояком 1 поверху: труби доведеться вести вбік. Мокрі приміщення краще робити одне над одним.");
                        goto case "toilet";
                    case "toilet": case "basin": case "bath": case "washer": case "sink": case "dishwasher":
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

            // two pieces on the same place of a wall, and gas next to water
            for (int i = 0; i < _infra.Count; i++)
            {
                var a = _infra[i];
                if (a.kind == "lamp") continue;
                bool aGas = a.kind == "cooker" || a.kind == "gasriser", aWater = a.net == 1;
                for (int j = i + 1; j < _infra.Count; j++)
                {
                    var b = _infra[j];
                    if (b.kind == "lamp" || InfRoomOf(a) != InfRoomOf(b)) continue;
                    float d = Vector2.Distance(InfP(a), InfP(b));
                    bool bGas = b.kind == "cooker" || b.kind == "gasriser", bWater = b.net == 1;
                    if ((aGas && bWater) || (bGas && aWater))
                    {
                        if (d < 0.5f) Warn(aGas ? a : b, "«" + InfDef(a.kind).label + "» і «" + InfDef(b.kind).label + "» розташовано на відстані " + InfMetres(d) + ". Між газовим обладнанням і водопровідною точкою має бути не менше ніж 0,5 м.");
                    }
                    else if (d < 0.1f && Mathf.Abs(a.h - b.h) < 0.12f) Warn(b, "«" + InfDef(a.kind).label + "» і «" + InfDef(b.kind).label + "» займають одне місце на стіні.");
                }
            }

            // per room: enough sockets
            for (int r = 0; r < _iKind.Length; r++)
            {
                if (_iKind[r] == RoomKind.Bath || _iKind[r] == RoomKind.Balcony) continue;
                int have = socketsOf.TryGetValue(r, out var c) ? c : 0;
                int need = _iKind[r] == RoomKind.Kitchen ? 4 : _iKind[r] == RoomKind.Hall || IsStore(NameOf(r)) ? 1 : Mathf.Max(2, Mathf.CeilToInt(_rooms[r].area / 6f));
                if (have < need) Warn(null, "У приміщенні «" + NameOf(r) + "» розеток: " + have + ", а рекомендовано " + need + " (орієнтовно одна на 6 м², на кухні не менше 4).");
            }

            if (!_infra.Exists(i => i.kind == "panel")) Warn(null, "Електрощит відсутній: електромережа не має джерела живлення.");
            foreach (var kw in new[] { ("cooker", "Газова плита") })
            {
                bool kitchen = false;
                for (int r = 0; r < _iKind.Length; r++) if (_iKind[r] == RoomKind.Kitchen) kitchen = true;
                if (kitchen && !_infra.Exists(i => i.kind == kw.Item1)) _infraWarn.Add((-1, 3, "ПОПЕРЕДЖЕННЯ. На кухні немає газового обладнання (" + kw.Item2 + ")."));
            }
        }

        // ---------------------------------------------------------------- furniture that covers a socket, a switch or another point on the wall

        static bool InfCoverable(InfraItem it) =>
            it.kind == "socket" || it.kind == "switch" || it.kind == "lvpoint" || it.kind == "panel" || it.kind == "board" || it.kind == "radiator";

        // the floor a door needs: the width of the way on both sides of it, and the whole swing of the leaf on the side it opens to
        static Vector2[] DoorwayZone(InfraDoor d)
        {
            var side = d.swingBack ? -d.n : d.n;
            var along = d.dir * (d.width * 0.5f);
            var front = d.mid + side * (d.width + 0.05f);
            var back = d.mid - side * 0.55f;
            return new[] { back - along, back + along, front + along, front - along };
        }

        // Does this piece stand in front of that place of a wall?
        bool InfCovers(GameObject piece, Vector2 spot, float h)
        {
            if (piece == null || !_info.TryGetValue(piece, out var info)) return false;
            if (InfWallFace(spot, out var onWall, out _)) spot = onWall;
            // in the piece's own axes, so a piece turned at an angle covers only what is really behind it
            var own = piece.transform.InverseTransformPoint(new Vector3(spot.x, h, spot.y));
            var lo = info.Local.min;
            var hi = info.Local.max;
            return own.x >= lo.x - 0.05f && own.x <= hi.x + 0.05f && own.z >= lo.z - 0.05f && own.z <= hi.z + 0.05f && own.y >= lo.y - 0.05f && own.y <= hi.y + 0.05f;
        }

        // The nearest place on the walls of the same room that no furniture covers.
        bool InfOpenPlace(InfraItem it, out InfraSpot place)
        {
            place = default;
            int room = InfRoomOf(it);
            if (room < 0 || room >= _iSpots.Length) return false;
            float best = float.MaxValue;
            foreach (var s in _iSpots[room])
            {
                float d = (s.p - InfP(it)).sqrMagnitude;
                if (d >= best || s.corner || !InfFree(s.p, it.kind == "switch" ? 0.25f : 0.4f, it.h < 0.7f ? 0f : 0.3f)) continue;
                bool taken = false;
                foreach (var o in _infra)
                {
                    if (o == it || o.kind == "lamp") continue;
                    float near = Vector2.Distance(InfP(o), s.p);
                    if (near < (it.kind == "socket" && (o.kind == "cooker" || o.kind == "gasriser") ? 0.55f : o.net == 1 && it.kind == "socket" ? 0.6f : o.kind == "radiator" ? Mathf.Max(0.3f, o.w * 0.5f + 0.1f) : 0.25f)) { taken = true; break; }
                }

                if (taken) continue;
                foreach (var piece in _furniture) if (InfCovers(piece, s.p, it.h)) { taken = true; break; }
                if (taken) continue;
                best = d;
                place = s;
            }

            return best < float.MaxValue;
        }

        // The networks were just laid: the furniture that already stands must not cover what they need to reach.
        void InfUncoverAll()
        {
            if (_furniture.Count == 0) return;
            PrepareInfra();
            InfUncover(it => _furniture.Exists(p => InfHides(p, it)));
        }

        // A fridge, a cooker or a TV stand has its own plug behind it, so a socket there is where it should be.
        bool InfHides(GameObject piece, InfraItem it)
        {
            if (!InfCovers(piece, InfP(it), it.h)) return false;
            if (it.kind != "socket" && it.kind != "lvpoint") return true;
            string title = _info[piece].Title.ToLowerInvariant();
            foreach (var word in new[] { "холодильник", "плита", "тв-", "телевіз", "пральн", "посудомий", "духов" }) if (title.Contains(word)) return false;
            return true;
        }

        static bool InfMovable(InfraItem it) => it.kind == "socket" || it.kind == "switch" || it.kind == "lvpoint";

        // Moves the sockets, switches and internet points that this furniture covers to where one can reach them.
        bool InfUncover(System.Predicate<InfraItem> covered)
        {
            bool moved = false;
            foreach (var it in _infra)
            {
                if (!InfMovable(it) || !covered(it) || !InfOpenPlace(it, out var place)) continue;
                it.x = place.p.x; it.z = place.p.y; it.nx = place.n.x; it.nz = place.n.y;
                moved = true;
            }

            return moved;
        }

        /// <summary>After a piece of furniture is put down: if it stands in front of a socket, a switch or another point of the wall, a notice
        /// appears and the person decides: keep it so, or take the move back.</summary>
        void FurnitureObstruction(GameObject piece)
        {
            if (piece == null || !_info.TryGetValue(piece, out var info) || _infraPending != null || _gState == null) return;
            PrepareInfra();

            // a door has to open and let a person through
            var area = Footprint(piece);
            foreach (var d in _iDoors)
            {
                if (d.window || piece.transform.position.y >= d.height || !Overlap(area, DoorwayZone(d))) continue;
                _infraPending = "Перешкода. «" + info.Title + "» заважає дверям" + (d.exterior ? " на вході" : "") + ": двері не відчиняться або крізь них не пройти.";
                _infraPendingHint = "Залиште місце перед дверима вільним. Можна залишити як є або повернути меблі як було й поставити їх убік.";
                _infraPendingNet = 5;   // the card about furniture and doors
                _pendingRevert = UndoAction;
                Version++;
                return;
            }

            if (_infraMode != 1) return;
            InfraItem found = null;
            foreach (var it in _infra)
            {
                if (!InfCoverable(it)) continue;
                if (!InfHides(piece, it)) continue;
                if (found == null || !InfMovable(it)) found = it;   // what cannot be moved by itself is told about first
            }

            if (found == null) return;
            string title = info.Title;
            string what = found.kind == "socket" ? "розетку" : found.kind == "switch" ? "вимикач" : found.kind == "radiator" ? "радіатор" : found.kind == "lvpoint" ? "точку інтернету чи ТБ" : "щиток";
            _infraPending = "Перешкода. «" + title + "» закриває " + what + " в приміщенні «" + InfName(InfRoomOf(found)) + "» (висота " + InfMetres(found.h) + "). До неї буде неможливо дістатися.";
            _infraPendingHint = "Якщо вам так підходить, залиште як є. Або поверніть меблі як було й посуньте їх убік чи пересуньте розетку на сторінці «Стіни».";
            _infraPendingNet = found.net;
            _pendingRevert = UndoAction;
            if (InfMovable(found) && InfOpenPlace(found, out _))
            {
                InfraPendingFix = found.kind == "socket" ? "Пересунути розетку" : found.kind == "switch" ? "Пересунути вимикач" : "Пересунути точку інтернету";
                _infraPendingHint = "Програма може сама перенести її на вільне місце поруч. Або залиште як є чи поверніть меблі.";
                _pendingFix = () =>
                {
                    PrepareInfra();
                    InfUncover(it => InfHides(piece, it));
                    RefreshInfra(false);
                    _error = false;
                    _message = "«" + title + "» стоїть, а закрите меблями перенесено на вільне місце стіни.";
                    Version++;
                };
            }

            Version++;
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
            if (!view.Contains(gui)) return false;

            // a socket or a switch behind a wall cannot be seen, so it cannot be taken either: the drag moves the view
            var from = cam.transform.position;
            var to = new Vector3(it.x + it.nx * 0.05f, it.h, it.z + it.nz * 0.05f) - from;
            return (_infraDrag && it.id == _infraSel) || !IsHiddenByWall(new Ray(from, to.normalized), to.magnitude);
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

        // ---------------------------------------------------------------- moving a socket or a switch over the wall like a piece of furniture

        float _infraBlockUntil;
        string _infraBlockText = "";

        // Is the place of a wall fitting (a point on the wall surface, a height) taken by a door or a window? Then it cannot stand there.
        bool InfBlocked(Vector2 onWall, float h, out string why)
        {
            why = "";
            if (_iDoors == null) return false;
            foreach (var d in _iDoors)
            {
                float len = Vector2.Distance(d.a, d.b);
                float along = Vector2.Dot(onWall - d.a, d.dir);
                float across = Mathf.Abs(Vector2.Dot(onWall - d.a, d.n));
                if (along < -0.12f || along > len + 0.12f || across > thickness * 0.5f + 0.2f) continue;
                if (d.window)
                {
                    if (h > d.sill - 0.12f && h < d.sill + d.height + 0.12f) { why = "Тут вікно: розетку чи вимикач не можна ставити на вікно."; return true; }
                }
                else if (h < d.height + 0.1f) { why = "Тут дверний прохід: розетку чи вимикач не можна ставити в проході дверей."; return true; }
            }

            return false;
        }

        // The piece follows the mouse on the plane of its wall: sideways along the wall and up and down. It sticks to the walls; a window or a
        // door way is closed to it (it stays where it was), a low height is allowed and the warning follows when the mouse is released.
        void InfDragOnWall(Camera cam, Vector2 mouse, InfraItem it)
        {
            PrepareInfra();
            Vector2 target;
            float height = it.h;
            var n3 = new Vector3(it.nx, 0f, it.nz);
            bool onPlane = false;
            var hit = Vector3.zero;
            if (!_plan2D && n3.sqrMagnitude > 1e-6f)
            {
                n3.Normalize();
                InfWallFace(InfP(it), out var faceNow, out _);
                var origin = new Vector3(faceNow.x, 0f, faceNow.y);
                var ray = cam.ScreenPointToRay(new Vector3(mouse.x, Screen.height - mouse.y, 0f));
                float denom = Vector3.Dot(ray.direction, n3);
                if (Mathf.Abs(denom) > 1e-4f)
                {
                    float t = Vector3.Dot(origin - ray.origin, n3) / denom;
                    if (t > 0f) { hit = ray.origin + ray.direction * t; onPlane = true; }
                }
            }

            if (onPlane)
            {
                target = new Vector2(hit.x, hit.z);
                height = Mathf.Clamp(Mathf.Round(hit.y * 20f) / 20f, 0.05f, 2.4f);
            }
            else target = InfMouseWorld(cam, mouse, it.h);

            var trial = InfClone(it);
            InfSnap(trial, target);
            var spot = new Vector2(trial.x, trial.z);
            if (!InfWallFace(spot, out var onWall, out _)) onWall = spot;
            if (InfBlocked(onWall, height, out var why))
            {
                _infraBlockUntil = Time.unscaledTime + 1.5f;
                _infraBlockText = why;
                return;
            }

            it.x = trial.x; it.z = trial.z; it.nx = trial.nx; it.nz = trial.nz; it.h = height;
        }

        // The piece of the section being edited that is under the mouse, or null.
        InfraItem InfUnder(Camera cam, Vector2 mouse, float s)
        {
            int en = InfEditNet();
            if (en < 0 || _infraMode != 1) return null;
            bool walls = LayerView != 1;
            InfraItem hit = null;
            float best = 18f * s;
            foreach (var it in _infra)
            {
                if (it.net != en || (walls && !InfOnWalls(it)) || !InfScreen(cam, it, out var g)) continue;
                float d = Vector2.Distance(g, mouse);
                if (d < best) { best = d; hit = it; }
            }

            return hit;
        }

        // Does a left click here belong to the networks? Their pieces are drawn above the furniture, so they are taken before it: a socket
        // behind a cupboard, the choice of its look, and the place of a new piece.
        bool InfTakesClick(Camera cam, Vector2 mouse, float s)
        {
            if (InfEditNet() < 0 || _infraMode != 1) return false;
            if (_infraAdding != null) return true;
            var chosen = InfSelected();
            if (LayerView != 1 && chosen != null && chosen.kind == "socket" && InfScreen(cam, chosen, out var g))
            {
                if (InfVariantButton(g, s).Contains(mouse)) return true;
                for (int k = 1; _infraVariantOpen && k <= 5; k++) if (InfVariantOption(g, s, k).Contains(mouse)) return true;
            }

            return InfUnder(cam, mouse, s) != null;
        }

        void InfraGUI()
        {
            int en = InfEditNet();
            if (en < 0 || _infraMode != 1) return;
            bool walls = LayerView != 1;   // the walls page: only the sockets, switches and lamps can be moved, and a socket can change its look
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
                if (walls)
                {
                    var chosen = InfSelected();
                    if (chosen != null && (chosen.kind == "socket" || chosen.kind == "switch") && InfScreen(cam, chosen, out var sg))
                    {
                        if (chosen.kind == "socket" && InfVariantButton(sg, s).Contains(e.mousePosition)) { _infraVariantOpen = !_infraVariantOpen; Version++; e.Use(); return; }
                        if (_infraVariantOpen)
                        {
                            for (int k = 1; k <= 5; k++)
                            {
                                if (!InfVariantOption(sg, s, k).Contains(e.mousePosition)) continue;
                                PushUndo();
                                chosen.gang = k;
                                _infraManual = true;
                                _infraVariantOpen = false;
                                RefreshInfra(false);
                                e.Use();
                                return;
                            }
                        }
                    }
                }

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

                var hit = InfUnder(cam, e.mousePosition, s);
                if (hit != null)
                {
                    if (_infraSel != hit.id) _infraVariantOpen = false;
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
                    _infraVariantOpen = false;
                    Version++;
                }
            }
            else if (e.type == EventType.MouseDrag && _infraDrag)
            {
                var it = InfSelected();
                if (it != null)
                {
                    if (walls && it.kind != "lamp") InfDragOnWall(cam, e.mousePosition, it);
                    else InfSnap(it, InfMouseWorld(cam, e.mousePosition, it.h));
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
                bool changed = moved != null && _infraBackup != null && (Mathf.Abs(moved.x - _infraBackup.x) > 1e-4f || Mathf.Abs(moved.z - _infraBackup.z) > 1e-4f || Mathf.Abs(moved.h - _infraBackup.h) > 1e-4f);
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
            int en = InfEditNet();
            bool walls = LayerView != 1;
            var warned = new HashSet<int>();
            foreach (var w in _infraWarn) if (w.item >= 0) warned.Add(w.item);

            foreach (var it in _infra)
            {
                if (it.net != en || (walls && !InfOnWalls(it)) || !InfScreen(cam, it, out var g)) continue;
                bool sel = it.id == _infraSel;
                float size = (sel ? 20f : 14f) * s;
                var color = UtilityColor(it.net);
                if (walls)
                {
                    // the socket itself stays as it looks: only a thin frame shows on the one under the mouse or chosen
                    bool hover = Vector2.Distance(g, Event.current.mousePosition) < 16f * s;
                    if (sel || hover)
                    {
                        float f = (sel ? 24f : 20f) * s, t = 2f;
                        var frame = new Rect(g.x - f * 0.5f, g.y - f * 0.5f, f, f);
                        GUI.color = sel ? new Color(0.58f, 0.40f, 0.96f) : new Color(1f, 1f, 1f, 0.85f);
                        GUI.DrawTexture(new Rect(frame.x, frame.y, f, t), Texture2D.whiteTexture);
                        GUI.DrawTexture(new Rect(frame.x, frame.yMax - t, f, t), Texture2D.whiteTexture);
                        GUI.DrawTexture(new Rect(frame.x, frame.y, t, f), Texture2D.whiteTexture);
                        GUI.DrawTexture(new Rect(frame.xMax - t, frame.y, t, f), Texture2D.whiteTexture);
                    }
                }
                else
                {
                    GUI.color = sel ? new Color(0.58f, 0.40f, 0.96f) : warned.Contains(it.id) ? new Color(0.9f, 0.15f, 0.15f) : Color.white;
                    GUI.DrawTexture(new Rect(g.x - size * 0.5f - 3f, g.y - size * 0.5f - 3f, size + 6f, size + 6f), Texture2D.whiteTexture);
                    GUI.color = color;
                    GUI.DrawTexture(new Rect(g.x - size * 0.5f, g.y - size * 0.5f, size, size), Texture2D.whiteTexture);
                }

                if (sel && walls && (it.kind == "socket" || it.kind == "switch"))
                {
                    if (_infraVarStyle == null) _infraVarStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
                    _infraVarStyle.fontSize = Mathf.RoundToInt(15f * s);
                    var button = InfVariantButton(g, s);
                    GUI.color = new Color(0.58f, 0.40f, 0.96f);
                    if (it.kind == "socket") GUI.DrawTexture(button, Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    if (it.kind == "socket") GUI.Label(button, "Вигляд: " + GangNames[Mathf.Clamp(it.gang, 1, 5) - 1] + (_infraVariantOpen ? " ▴" : " ▾"), _infraVarStyle);
                    var hr = new Rect(g.x - 22f * s - 70f * s, g.y - 13f * s, 70f * s, 26f * s);   // the height from the floor, right by the piece
                    GUI.color = new Color(0.05f, 0.07f, 0.13f, 0.92f);
                    GUI.DrawTexture(hr, Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    GUI.Label(hr, InfMetres(it.h), _infraVarStyle);
                    if (it.kind == "socket" && _infraVariantOpen)
                    {
                        for (int k = 1; k <= 5; k++)
                        {
                            var option = InfVariantOption(g, s, k);
                            GUI.color = k == Mathf.Max(1, it.gang) ? new Color(0.58f, 0.40f, 0.96f) : new Color(0.05f, 0.07f, 0.13f, 0.92f);
                            GUI.DrawTexture(option, Texture2D.whiteTexture);
                            GUI.color = Color.white;
                            GUI.Label(option, k.ToString(), _infraVarStyle);
                        }
                    }
                }
                else if (sel)
                {
                    string text = InfDef(it.kind).label + ", " + InfMetres(it.h);
                    var r = new Rect(g.x + size, g.y - 14f * s, 12f * s * text.Length * 0.62f + 16f, 28f * s);
                    GUI.color = new Color(0.05f, 0.07f, 0.13f, 0.9f);
                    GUI.DrawTexture(r, Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    GUI.Label(new Rect(r.x + 8f, r.y, r.width, r.height), text, _infraLabel);
                }
            }

            if (Time.unscaledTime < _infraBlockUntil && _infraDrag)
            {
                var mp = Event.current.mousePosition;
                var box = new Rect(mp.x + 18f * s, mp.y + 14f * s, Mathf.Min(520f * s, _infraBlockText.Length * 8.6f * s + 24f), 30f * s);
                GUI.color = new Color(0.78f, 0.12f, 0.12f, 0.95f);
                GUI.DrawTexture(box, Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(new Rect(box.x + 8f, box.y, box.width, box.height), _infraBlockText, _infraLabel);
            }

            GUI.color = saved;
        }
    }
}
