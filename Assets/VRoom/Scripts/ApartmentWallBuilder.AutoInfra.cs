using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>One piece of the technical networks: a panel, a socket, a riser, a radiator... It stands at a point of the plan
    /// (x, z) at a height h; a wall-mounted piece also knows the direction away from its wall (nx, nz). Cables and pipes are
    /// not stored: they are drawn from the pieces, so moving a piece moves its lines.</summary>
    [System.Serializable]
    public class InfraItem
    {
        public int id;
        public int net;          // 0 electrical, 1 water, 2 heating and ventilation, 3 gas, 4 low voltage
        public string kind;
        public float x, z, h;
        public float nx, nz;
        public float w;          // width of a radiator
    }

    /// <summary>
    /// Lays the networks out by itself from the plan (rooms and their names, doors, windows) and lets the user change every
    /// piece. The rules it follows (a simplified Ukrainian practice, DBN / PUE) are checked all the time: a piece that
    /// breaks a rule is still allowed, but a warning is shown.
    /// electrical: the panel in the hall by the entrance door; a lamp in the middle of every room; a switch by the door (for
    /// a bathroom: outside it); sockets about one per 6 m2, at least 4 in the kitchen, one in a bathroom, not closer than 0.5 m
    /// to a door or to the gas cooker. water: a riser in every wet room with the points grouped around it. heating: a radiator
    /// under every window of a heated room. ventilation: an exhaust grille in the kitchen and the bathrooms. gas: only in the
    /// kitchen, the cooker away from the door and the window. low voltage: the board next to the panel.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        // the grid of rooms from ComputeRooms: which room every cell belongs to
        Vector2 _gLo;
        float _gCell;
        int _gNx, _gNy;
        int[] _gState;
        int[] _gFillRoom;

        int _infraMode;            // 0 = the ready layout of the 3A plan, 1 = laid out automatically (and editable), 2 = none
        string _infraReport = "";
        List<InfraItem> _infra = new List<InfraItem>();
        int _infraNextId = 1;

        public bool AutoInfraOn => _infraMode == 1;

        struct InfraKind { public string kind, label; public int net; public float h; public bool free; }

        static readonly InfraKind[] InfraKinds =
        {
            new InfraKind { kind = "panel", label = "Електрощит", net = 0, h = 1.6f },
            new InfraKind { kind = "lamp", label = "Світильник", net = 0, h = 2.62f, free = true },
            new InfraKind { kind = "switch", label = "Вимикач", net = 0, h = 0.9f },
            new InfraKind { kind = "socket", label = "Розетка", net = 0, h = 0.3f },
            new InfraKind { kind = "wriser", label = "Стояк води", net = 1, h = 1.3f },
            new InfraKind { kind = "toilet", label = "Унітаз", net = 1, h = 0.2f },
            new InfraKind { kind = "basin", label = "Умивальник", net = 1, h = 0.85f },
            new InfraKind { kind = "bath", label = "Ванна / душ", net = 1, h = 0.25f },
            new InfraKind { kind = "washer", label = "Пральна машина", net = 1, h = 0.43f },
            new InfraKind { kind = "sink", label = "Мийка", net = 1, h = 0.88f },
            new InfraKind { kind = "dishwasher", label = "Посудомийка", net = 1, h = 0.4f },
            new InfraKind { kind = "hriser", label = "Стояк опалення", net = 2, h = 1.3f },
            new InfraKind { kind = "radiator", label = "Радіатор", net = 2, h = 0.4f },
            new InfraKind { kind = "towel", label = "Рушникосушка", net = 2, h = 1.0f },
            new InfraKind { kind = "vent", label = "Витяжка", net = 2, h = 2.35f },
            new InfraKind { kind = "valve", label = "Припливний клапан", net = 2, h = 2.4f },
            new InfraKind { kind = "cooker", label = "Газова плита", net = 3, h = 0.55f },
            new InfraKind { kind = "gasriser", label = "Газовий стояк", net = 3, h = 1.7f },
            new InfraKind { kind = "board", label = "Слабкострумовий щиток", net = 4, h = 1.6f },
            new InfraKind { kind = "lvpoint", label = "Точка ТБ / інтернету", net = 4, h = 0.4f },
        };

        static InfraKind InfDef(string kind)
        {
            foreach (var k in InfraKinds) if (k.kind == kind) return k;
            return InfraKinds[3];
        }

        /// <summary>Lays every network out from the plan and shows them. Returns what was laid and what could not be.</summary>
        public string AutoInfrastructure()
        {
            if (!_closed || _gState == null || _rooms.Count == 0) return "Спочатку накресліть замкнений контур і стіни квартири.";
            PushUndo();
            _infraMode = 1;
            for (int i = 0; i < _utilities.Length; i++) _utilities[i] = true;
            _infraSel = -1;
            _infraAdding = null;
            GenerateInfra();
            RefreshInfra(true);
            return _infraReport;
        }

        public void ClearInfrastructure()
        {
            PushUndo();
            _infraMode = 2;
            _infra.Clear();
            _infraSel = -1;
            _infraEditNet = -1;
            _infraWarn.Clear();
            DestroyNetworks();
            ApplyNetworks();
            Save();
            Version++;
        }

        enum RoomKind { Room, Hall, Kitchen, Bath, Balcony }

        static RoomKind KindOfRoom(string name)
        {
            var n = (name ?? "").ToLowerInvariant();
            if (n.Contains("кухн")) return RoomKind.Kitchen;
            if (n.Contains("ван") || n.Contains("санвуз") || n.Contains("туалет") || n.Contains("душ") || n.Contains("wc") || n.Contains("убор")) return RoomKind.Bath;
            if (n.Contains("балкон") || n.Contains("лоджі") || n.Contains("терас")) return RoomKind.Balcony;
            if (n.Contains("коридор") || n.Contains("перед") || n.Contains("хол") || n.Contains("прихож") || n.Contains("тамбур")) return RoomKind.Hall;
            return RoomKind.Room;
        }

        struct InfraSpot { public Vector2 p, n; public bool corner; }

        sealed class InfraDoor
        {
            public Vector2 a, b, mid, dir, n;
            public bool window, exterior;
            public float width;
            public int ra, rb;
        }

        // ---------------------------------------------------------------- what the plan says: rooms, wall places, doors

        bool _infraPrepared;
        RoomKind[] _iKind;
        List<InfraSpot>[] _iSpots;
        List<InfraDoor> _iDoors;
        List<(int door, int room)>[] _iAdj;

        int RoomAtPoint(Vector2 p)
        {
            if (_gState == null) return -1;
            int i = Mathf.FloorToInt((p.x - _gLo.x) / _gCell), j = Mathf.FloorToInt((p.y - _gLo.y) / _gCell);
            if (i < 0 || j < 0 || i >= _gNx || j >= _gNy) return -1;
            int s = _gState[j * _gNx + i];
            return s >= 0 && s < _gFillRoom.Length ? _gFillRoom[s] : -1;
        }

        // the room on one side of a wall at this point (the probe goes a little deeper until it leaves the wall)
        int RoomNearWall(Vector2 p, Vector2 n)
        {
            foreach (float d in new[] { 0.4f, 0.5f, 0.6f, 0.3f })
            {
                int r = RoomAtPoint(p + n * d);
                if (r >= 0) return r;
            }

            return -1;
        }

        void PrepareInfra()
        {
            if (_infraPrepared) return;
            _infraPrepared = true;
            int nr = _gState == null ? 0 : _rooms.Count;
            _iKind = new RoomKind[nr];
            for (int r = 0; r < nr; r++) _iKind[r] = KindOfRoom(_rooms[r].name);

            _iSpots = new List<InfraSpot>[nr];
            for (int r = 0; r < nr; r++) _iSpots[r] = new List<InfraSpot>();
            if (nr > 0)
            {
                for (int j = 0; j < _gNy; j++)
                {
                    for (int i = 0; i < _gNx; i++)
                    {
                        int s = _gState[j * _gNx + i];
                        if (s < 0) continue;
                        int r = _gFillRoom[s];
                        if (r < 0 || r >= nr) continue;
                        var n = Vector2.zero;
                        for (int d = 0; d < 4; d++)
                        {
                            int ni = i + (d == 0 ? 1 : d == 1 ? -1 : 0), nj = j + (d == 2 ? 1 : d == 3 ? -1 : 0);
                            bool wall = ni < 0 || nj < 0 || ni >= _gNx || nj >= _gNy || _gState[nj * _gNx + ni] < 0;
                            if (wall) n -= new Vector2(ni - i, nj - j);
                        }

                        if (n != Vector2.zero) _iSpots[r].Add(new InfraSpot { p = _gLo + new Vector2((i + 0.5f) * _gCell, (j + 0.5f) * _gCell), n = n.normalized, corner = n.sqrMagnitude > 1.5f });
                    }
                }
            }

            _iDoors = new List<InfraDoor>();
            if (nr > 0)
            {
                for (int wk = 1; wk <= 2; wk++)
                {
                    for (int w = 0; w < WallTotal(wk); w++)
                    {
                        WallLine(wk, w, out var a, out var b);
                        var dir = b - a;
                        if (dir.sqrMagnitude < 1e-6f) continue;
                        dir.Normalize();
                        var normal = new Vector2(-dir.y, dir.x);
                        foreach (var op in OpsOf(wk, w))
                        {
                            var d = new InfraDoor { window = op.window, width = op.width, dir = dir, n = normal, exterior = wk == 1 };
                            d.a = a + dir * (op.pos - op.width * 0.5f);
                            d.b = a + dir * (op.pos + op.width * 0.5f);
                            d.mid = (d.a + d.b) * 0.5f;
                            d.ra = RoomNearWall(d.mid, normal);
                            d.rb = RoomNearWall(d.mid, -normal);
                            if (d.rb == d.ra) d.rb = -1;
                            _iDoors.Add(d);
                        }
                    }
                }
            }

            _iAdj = new List<(int door, int room)>[nr];
            for (int r = 0; r < nr; r++) _iAdj[r] = new List<(int door, int room)>();
            for (int di = 0; di < _iDoors.Count; di++)
            {
                var d = _iDoors[di];
                if (d.window || d.ra < 0 || d.rb < 0) continue;
                _iAdj[d.ra].Add((di, d.rb));
                _iAdj[d.rb].Add((di, d.ra));
            }
        }

        float InfDDoor(Vector2 p)
        {
            float m = 99f;
            foreach (var d in _iDoors) if (!d.window) m = Mathf.Min(m, DistanceToSegment(p, d.a, d.b));
            return m;
        }

        float InfDWin(Vector2 p)
        {
            float m = 99f;
            foreach (var d in _iDoors) if (d.window) m = Mathf.Min(m, DistanceToSegment(p, d.a, d.b));
            return m;
        }

        bool InfFree(Vector2 p, float door, float win) => InfDDoor(p) >= door && InfDWin(p) >= win;

        List<(int door, int room)> InfChain(int from, int to)
        {
            int nr = _iKind.Length;
            if (from < 0 || to < 0 || from >= nr || to >= nr) return null;
            var res = new List<(int door, int room)>();
            if (from == to) return res;
            var prevRoom = new int[nr];
            var prevDoor = new int[nr];
            for (int i = 0; i < nr; i++) prevRoom[i] = -2;
            var queue = new Queue<int>();
            prevRoom[from] = -1;
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                int c = queue.Dequeue();
                if (c == to) break;
                foreach (var e in _iAdj[c])
                {
                    if (prevRoom[e.room] != -2) continue;
                    prevRoom[e.room] = c;
                    prevDoor[e.room] = e.door;
                    queue.Enqueue(e.room);
                }
            }

            if (prevRoom[to] == -2) return null;
            for (int c = to; c != from; c = prevRoom[c]) res.Add((prevDoor[c], c));
            res.Reverse();
            return res;
        }

        static Vector3 V3(Vector2 p, float h) => new Vector3(p.x, h, p.y);

        // a line along the plan from one point to another, through the doors of the chain (parallel to the wall, then across it)
        List<Vector3> InfPoly(Vector2 start, List<(int door, int room)> chain, Vector2 end, float h)
        {
            var pts = new List<Vector3> { V3(start, h) };
            var cur = start;
            if (chain != null)
            {
                foreach (var step in chain)
                {
                    var d = _iDoors[step.door];
                    bool alongX = Mathf.Abs(d.dir.x) >= Mathf.Abs(d.dir.y);
                    var elbow = alongX ? new Vector2(d.mid.x, cur.y) : new Vector2(cur.x, d.mid.y);
                    pts.Add(V3(elbow, h));
                    pts.Add(V3(d.mid, h));
                    var side = RoomAtPoint(d.mid + d.n * 0.45f) == step.room ? d.n : -d.n;
                    cur = d.mid + side * 0.45f;
                    pts.Add(V3(cur, h));
                }
            }

            pts.Add(V3(new Vector2(end.x, cur.y), h));
            pts.Add(V3(end, h));
            return pts;
        }

        // the corner of the two possible ones that lies nearer to the walls of the room, so pipes run along the walls
        Vector2 InfElbow(int room, Vector2 a, Vector2 b)
        {
            var e1 = new Vector2(b.x, a.y);
            var e2 = new Vector2(a.x, b.y);
            if (room < 0 || room >= _iSpots.Length) return e1;
            float d1 = 99f, d2 = 99f;
            foreach (var s in _iSpots[room])
            {
                d1 = Mathf.Min(d1, Vector2.Distance(s.p, e1));
                d2 = Mathf.Min(d2, Vector2.Distance(s.p, e2));
            }

            return d1 <= d2 ? e1 : e2;
        }

        string InfName(int room) => room >= 0 && room < _rooms.Count ? NameOf(room) : "поза приміщеннями";

        static Vector2 InfP(InfraItem it) => new Vector2(it.x, it.z);
        static Vector2 InfN(InfraItem it) => new Vector2(it.nx, it.nz);

        int InfRoomOf(InfraItem it)
        {
            var p = InfP(it);
            int r = RoomAtPoint(p);
            if (r >= 0) return r;
            var n = InfN(it);
            foreach (float d in new[] { 0.2f, 0.3f, 0.4f })
            {
                r = RoomAtPoint(p + n * d);
                if (r >= 0) return r;
            }

            return -1;
        }

        InfraItem InfAdd(string kind, Vector2 p, Vector2 n, float h = -1f, float w = 0f)
        {
            var def = InfDef(kind);
            var it = new InfraItem { id = _infraNextId++, net = def.net, kind = kind, x = p.x, z = p.y, nx = n.x, nz = n.y, h = h >= 0f ? h : def.h, w = w };
            _infra.Add(it);
            return it;
        }

        // ---------------------------------------------------------------- laying out

        void GenerateInfra()
        {
            _infraPrepared = false;
            PrepareInfra();
            _infra.Clear();
            _infraNextId = 1;
            int nr = _iKind.Length;
            var kind = _iKind;
            var spots = _iSpots;
            var doors = _iDoors;
            var warn = new List<string>();
            float NEG = float.NegativeInfinity;
            int nSockets = 0, nLamps = 0, nSwitches = 0, nRadiators = 0, nVents = 0, nWater = 0, nLow = 0;

            var used = new List<Vector2>[nr];
            for (int r = 0; r < nr; r++) used[r] = new List<Vector2>();
            float DUsed(int r, Vector2 p)
            {
                float m = 3f;
                foreach (var u in used[r]) m = Mathf.Min(m, Vector2.Distance(u, p));
                return m;
            }

            bool Pick(int room, out InfraSpot best, System.Func<InfraSpot, float> score)
            {
                best = default;
                if (room < 0 || room >= nr) return false;
                bool ok = false;
                float bv = NEG;
                foreach (var s in spots[room])
                {
                    float v = score(s);
                    if (float.IsNegativeInfinity(v)) continue;
                    if (!ok || v > bv) { ok = true; bv = v; best = s; }
                }

                return ok;
            }

            // ---- the entrance and the electrical panel room
            int entrance = -1, panelRoom = -1;
            for (int di = 0; di < doors.Count; di++)
            {
                var d = doors[di];
                if (d.window || !d.exterior || (d.ra >= 0) == (d.rb >= 0)) continue;
                entrance = di;
                panelRoom = d.ra >= 0 ? d.ra : d.rb;
                break;
            }

            if (panelRoom < 0)
            {
                for (int r = 0; r < nr && panelRoom < 0; r++) if (kind[r] == RoomKind.Hall) panelRoom = r;
                if (panelRoom < 0)
                {
                    float big = 0f;
                    for (int r = 0; r < nr; r++) if (kind[r] != RoomKind.Bath && kind[r] != RoomKind.Balcony && _rooms[r].area > big) { big = _rooms[r].area; panelRoom = r; }
                }

                warn.Add("Вхідних дверей не знайдено: щит поставлено в «" + InfName(panelRoom) + "».");
            }

            var lamp = new Vector2[nr];
            for (int r = 0; r < nr; r++) lamp[r] = _rooms[r].point;
            var gasAvoid = new List<Vector2>();

            // ============================================================ gas: only in the kitchen
            int kitchens = 0;
            for (int k = 0; k < nr; k++)
            {
                if (kind[k] != RoomKind.Kitchen) continue;
                kitchens++;
                bool hasWindow = false;
                foreach (var d in doors) if (d.window && (d.ra == k || d.rb == k) && ((d.ra >= 0) != (d.rb >= 0))) hasWindow = true;
                if (!hasWindow) warn.Add("На кухні «" + NameOf(k) + "» немає вікна: для газу потрібне вікно з кватиркою.");

                if (!Pick(k, out var cooker, s => !InfFree(s.p, 0.8f, 0.6f) || s.corner ? NEG : Mathf.Min(InfDDoor(s.p), 3f) + Mathf.Min(InfDWin(s.p), 3f)))
                {
                    warn.Add("Для плити на кухні «" + NameOf(k) + "» немає вільної стіни: газ не прокладено.");
                    continue;
                }

                var cookerSpot = cooker;
                Pick(k, out var riser, s => !InfFree(s.p, 0.5f, 0.3f) ? NEG : -Mathf.Abs(Vector2.Distance(s.p, cookerSpot.p) - 1.2f));
                InfAdd("cooker", cooker.p, cooker.n);
                InfAdd("gasriser", riser.p, riser.n);
                gasAvoid.Add(cooker.p);
                gasAvoid.Add(riser.p);
                used[k].Add(cooker.p);
                used[k].Add(riser.p);
            }

            if (kitchens == 0) warn.Add("Кухні немає (назвіть кімнату «Кухня»): газ не прокладено.");

            // ============================================================ water: a riser in every wet room, the points around it
            var wet = new List<int>();
            for (int r = 0; r < nr; r++) if (kind[r] == RoomKind.Bath || kind[r] == RoomKind.Kitchen) wet.Add(r);
            var waterRiser = new Dictionary<int, InfraSpot>();
            foreach (int r in wet)
            {
                int room = r;
                if (!Pick(room, out var rs, s =>
                {
                    if (!InfFree(s.p, 0.7f, 0.6f)) return NEG;
                    float dn = 99f;
                    foreach (int o in wet) { if (o == room) continue; foreach (var t in spots[o]) dn = Mathf.Min(dn, Vector2.Distance(s.p, t.p)); }
                    if (dn >= 99f) dn = 0f;
                    return -dn + (s.corner ? 0.6f : 0f);
                }))
                {
                    warn.Add("Для стояка в «" + NameOf(room) + "» немає місця.");
                    continue;
                }

                waterRiser[room] = rs;
                used[room].Add(rs.p);
                InfAdd("wriser", rs.p, rs.n);
                nWater++;

                var riserSpot = rs;
                string name = (_rooms[room].name ?? "").ToLowerInvariant();
                if (kind[room] == RoomKind.Bath)
                {
                    bool toilet = name.Contains("санвуз") || name.Contains("туалет") || name.Contains("wc");
                    bool bath = name.Contains("ван") || name.Contains("душ") || name.Contains("санвуз");
                    bool washer = name.Contains("ван");
                    var fixtures = new List<string>();
                    if (toilet) fixtures.Add("toilet");
                    fixtures.Add("basin");
                    if (bath) fixtures.Add("bath");
                    if (washer) fixtures.Add("washer");
                    foreach (var f in fixtures)
                    {
                        if (!Pick(room, out var fs, s => !InfFree(s.p, 0.6f, 0f) || DUsed(room, s.p) < 0.8f ? NEG : -Vector2.Distance(s.p, riserSpot.p)))
                        {
                            warn.Add("У «" + NameOf(room) + "» не вистачило місця для «" + InfDef(f).label + "».");
                            continue;
                        }

                        used[room].Add(fs.p);
                        InfAdd(f, fs.p, fs.n);
                    }
                }
                else
                {
                    // kitchen: the sink (best under the window, away from the cooker) and the dishwasher next to it
                    var cookerPoints = gasAvoid;
                    if (Pick(room, out var sink, s =>
                    {
                        if (!InfFree(s.p, 0.7f, 0f) || DUsed(room, s.p) < 1.0f) return NEG;
                        foreach (var g in cookerPoints) if (Vector2.Distance(s.p, g) < 1.0f) return NEG;
                        return -Vector2.Distance(s.p, riserSpot.p) - 0.5f * Mathf.Min(InfDWin(s.p), 3f);
                    }))
                    {
                        used[room].Add(sink.p);
                        InfAdd("sink", sink.p, sink.n);
                        var sinkSpot = sink;
                        if (Pick(room, out var dish, s => !InfFree(s.p, 0.6f, 0f) || Vector2.Distance(s.p, sinkSpot.p) < 0.6f || Vector2.Distance(s.p, sinkSpot.p) > 1.4f || DUsed(room, s.p) < 0.5f ? NEG : -Vector2.Distance(s.p, sinkSpot.p)))
                        {
                            used[room].Add(dish.p);
                            InfAdd("dishwasher", dish.p, dish.n);
                        }
                    }
                    else warn.Add("На кухні «" + NameOf(room) + "» немає місця для мийки.");
                }
            }

            if (wet.Count == 0) warn.Add("Немає кухні чи санвузла: воду не прокладено.");

            // ============================================================ electrical
            bool hasPanel = false;
            InfraSpot panel = default;
            if (panelRoom >= 0)
            {
                var entrancePoint = entrance >= 0 ? doors[entrance].mid : _rooms[panelRoom].point;
                hasPanel = Pick(panelRoom, out panel, s => !InfFree(s.p, 0.45f, 0.5f) ? NEG : -Vector2.Distance(s.p, entrancePoint));
            }

            if (!hasPanel) warn.Add("Для електрощита немає місця.");
            else
            {
                used[panelRoom].Add(panel.p);
                InfAdd("panel", panel.p, panel.n);

                for (int r = 0; r < nr; r++)
                {
                    int room = r;
                    InfAdd("lamp", lamp[r], Vector2.zero);
                    nLamps++;

                    // the switch: by the door (for a bathroom: outside it)
                    var toPanel = InfChain(r, panelRoom);
                    int swDoor = -1, swRoom = r;
                    if (r == panelRoom) swDoor = entrance;
                    else if (toPanel != null && toPanel.Count > 0)
                    {
                        swDoor = toPanel[0].door;
                        if (kind[r] == RoomKind.Bath) swRoom = toPanel[0].room;
                    }

                    if (swDoor >= 0 && kind[r] != RoomKind.Balcony)
                    {
                        var dm = doors[swDoor].mid;
                        if (Pick(swRoom, out var sw, s => !InfFree(s.p, 0.25f, 0.3f) ? NEG : -Vector2.Distance(s.p, dm)))
                        {
                            InfAdd("switch", sw.p, sw.n);
                            used[swRoom].Add(sw.p);
                            nSwitches++;
                        }
                    }
                    else if (r != panelRoom && toPanel == null) warn.Add("До «" + NameOf(r) + "» немає дверей: лінію не прокладено.");

                    // the sockets
                    float area = _rooms[r].area;
                    int count; float height;
                    switch (kind[r])
                    {
                        case RoomKind.Kitchen: count = Mathf.Clamp(Mathf.CeilToInt(area / 3f), 4, 7); height = 1.1f; break;
                        case RoomKind.Bath: count = 1; height = 1.2f; break;
                        case RoomKind.Balcony: count = 1; height = 1.1f; break;
                        case RoomKind.Hall: count = 2; height = 0.3f; break;
                        default: count = Mathf.Clamp(Mathf.CeilToInt(area / 6f), 3, 8); height = 0.3f; break;
                    }

                    for (int k = 0; k < count; k++)
                    {
                        if (!Pick(room, out var so, s =>
                        {
                            if (!InfFree(s.p, 0.5f, 0.3f)) return NEG;
                            foreach (var g in gasAvoid) if (Vector2.Distance(s.p, g) < 0.5f) return NEG;
                            return Mathf.Min(DUsed(room, s.p), 2.5f);
                        })) break;
                        used[room].Add(so.p);
                        InfAdd("socket", so.p, so.n, height);
                        nSockets++;
                    }
                }
            }

            // ============================================================ heating and ventilation
            int heatRoom = -1;
            InfraSpot heat = default;
            foreach (int r in wet)
            {
                if (kind[r] != RoomKind.Bath || !waterRiser.TryGetValue(r, out var wr)) continue;
                var wrSpot = wr;
                int rr = r;
                if (Pick(r, out heat, s => !InfFree(s.p, 0.5f, 0.3f) || DUsed(rr, s.p) < 0.4f ? NEG : -Mathf.Abs(Vector2.Distance(s.p, wrSpot.p) - 0.7f))) { heatRoom = r; break; }
            }

            if (heatRoom < 0 && panelRoom >= 0 && hasPanel)
            {
                var panelSpot = panel;
                if (Pick(panelRoom, out heat, s => !InfFree(s.p, 0.5f, 0.3f) || Vector2.Distance(s.p, panelSpot.p) < 1f || DUsed(panelRoom, s.p) < 0.5f ? NEG : -Vector2.Distance(s.p, panelSpot.p))) heatRoom = panelRoom;
            }

            if (heatRoom >= 0)
            {
                used[heatRoom].Add(heat.p);
                InfAdd("hriser", heat.p, heat.n);
                foreach (var d in doors)
                {
                    if (!d.window || (d.ra >= 0) == (d.rb >= 0)) continue;
                    int r = d.ra >= 0 ? d.ra : d.rb;
                    if (kind[r] == RoomKind.Balcony) continue;
                    var inward = d.ra >= 0 ? d.n : -d.n;
                    float width = Mathf.Clamp(d.width * 0.75f, 0.6f, 1.6f);
                    InfAdd("radiator", d.mid + inward * 0.14f, inward, -1f, width);
                    nRadiators++;
                    if (kind[r] == RoomKind.Room)
                    {
                        InfAdd("valve", d.mid + inward * 0.1f, inward);   // supply valve above the window
                        nVents++;
                    }
                }

                if (kind[heatRoom] == RoomKind.Bath)
                {
                    var heatSpot = heat;
                    int hr = heatRoom;
                    if (Pick(heatRoom, out var rail, s => !InfFree(s.p, 0.5f, 0f) || DUsed(hr, s.p) < 0.6f ? NEG : -Vector2.Distance(s.p, heatSpot.p)))
                    {
                        used[heatRoom].Add(rail.p);
                        InfAdd("towel", rail.p, rail.n);
                        nRadiators++;
                    }
                }
            }
            else warn.Add("Не вдалося поставити стояк опалення.");

            // exhaust: the kitchen and the bathrooms, near the shaft (by the water riser)
            foreach (int r in wet)
            {
                int room = r;
                var near = waterRiser.TryGetValue(room, out var wr) ? wr.p : _rooms[room].point;
                if (!Pick(room, out var vent, s => !InfFree(s.p, 0.5f, 0.4f) || DUsed(room, s.p) < 0.3f ? NEG : -Vector2.Distance(s.p, near))) continue;
                used[room].Add(vent.p);
                InfAdd("vent", vent.p, vent.n);
                nVents++;
            }

            // ============================================================ low voltage: the board by the panel, points in the living rooms and the kitchen
            if (hasPanel)
            {
                var panelSpot = panel;
                if (Pick(panelRoom, out var board, s => !InfFree(s.p, 0.35f, 0.5f) || Vector2.Distance(s.p, panelSpot.p) < 0.5f ? NEG : -Vector2.Distance(s.p, panelSpot.p)))
                {
                    used[panelRoom].Add(board.p);
                    InfAdd("board", board.p, board.n);
                    for (int r = 0; r < nr; r++)
                    {
                        if (kind[r] != RoomKind.Room && kind[r] != RoomKind.Kitchen) continue;
                        int room = r;
                        if (!Pick(room, out var t, s => !InfFree(s.p, 0.5f, 0.4f) ? NEG : InfDDoor(s.p) + 0.2f * Mathf.Min(DUsed(room, s.p), 2f))) continue;
                        if (InfChain(panelRoom, r) == null) continue;
                        InfAdd("lvpoint", t.p, t.n, kind[r] == RoomKind.Kitchen ? 1.5f : 0.4f);
                        used[r].Add(t.p);
                        nLow++;
                    }
                }
            }

            var sb = new System.Text.StringBuilder();
            sb.Append("Прокладено за правилами: ")
              .Append(nSockets).Append(" розеток, ").Append(nLamps).Append(" світильників, ").Append(nSwitches).Append(" вимикачів; ")
              .Append(nWater).Append(" водяних стояків; ").Append(nRadiators).Append(" радіаторів, ").Append(nVents).Append(" вентиляційних точок; ")
              .Append(nLow).Append(" слабкострумових точок.");
            foreach (var w in warn) sb.Append(' ').Append(w);
            _infraReport = sb.ToString();
        }

        string NameOf(int room) => room >= 0 && room < _rooms.Count && _rooms[room].name.Length > 0 ? _rooms[room].name : "Кімната " + (room + 1);

        // ---------------------------------------------------------------- drawing the pieces and their lines

        // A box turned along a direction on the plan: size = across, height, along.
        void OBox(int network, Vector3 center, Vector3 size, Vector2 along)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_networkGroups[network].transform, false);
            go.transform.position = center;
            if (along.sqrMagnitude > 1e-6f) go.transform.rotation = Quaternion.LookRotation(new Vector3(along.x, 0f, along.y));
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = _networkMaterials[network];
        }

        void BuildAutoNetworks()
        {
            CreateNetworkRoot();
            PrepareInfra();
            CheckInfra();
            RenderInfra();
            foreach (var r in _hotRenderers) if (r != null) r.sharedMaterial = HotMaterial(HotColor);
            _hotRenderers.Clear();
        }

        void InfDraw(int net, float thickness, List<Vector3> pts, bool hot = false)
        {
            var args = new List<object>();
            foreach (var p in pts) args.Add(p);
            if (hot) args.Add(HotColor);
            Line(net, thickness, args.ToArray());
        }

        InfraItem InfNearest(string kind, InfraItem from)
        {
            InfraItem best = null;
            float bd = float.MaxValue;
            int room = InfRoomOf(from);
            foreach (var it in _infra)
            {
                if (it.kind != kind) continue;
                float d = Vector2.Distance(InfP(it), InfP(from)) + (InfRoomOf(it) == room ? 0f : 100f);
                if (d < bd) { bd = d; best = it; }
            }

            return best;
        }

        void RenderInfra()
        {
            const int E = 0, W = 1, H = 2, G = 3, L = 4;
            const float Ceil = 2.5f;
            var panel = _infra.Find(i => i.kind == "panel");
            int panelRoom = panel != null ? InfRoomOf(panel) : -1;
            var lampOfRoom = new Dictionary<int, InfraItem>();
            foreach (var it in _infra)
            {
                if (it.kind != "lamp") continue;
                int r = InfRoomOf(it);
                if (r >= 0 && !lampOfRoom.ContainsKey(r)) lampOfRoom[r] = it;
            }

            // where the cable of a point of a room comes from: the lamp of that room, else the panel through the doors
            bool Feed(int r, out Vector2 start, out List<(int door, int room)> chain)
            {
                start = Vector2.zero;
                chain = null;
                if (lampOfRoom.TryGetValue(r, out var lamp)) { start = InfP(lamp); return true; }
                if (panel == null) return false;
                chain = InfChain(panelRoom, r);
                start = InfP(panel);
                return chain != null;
            }

            foreach (var it in _infra)
            {
                var p = InfP(it);
                var n = InfN(it);
                var along = new Vector2(-n.y, n.x);
                int room = InfRoomOf(it);
                switch (it.kind)
                {
                    case "panel":
                        OBox(E, V3(p, it.h), new Vector3(0.12f, 0.6f, 0.45f), along);
                        InfDraw(E, 0.035f, new List<Vector3> { V3(p, it.h + 0.3f), V3(p, Ceil) });
                        if (lampOfRoom.TryGetValue(room, out var panelLamp)) InfDraw(E, 0.035f, InfPoly(p, null, InfP(panelLamp), Ceil));
                        break;
                    case "lamp":
                        Box(E, V3(p, it.h), new Vector3(0.3f, 0.06f, 0.3f));
                        if (panel == null || room < 0) break;
                        if (lampOfRoom.TryGetValue(room, out var first) && first != it) { InfDraw(E, 0.035f, InfPoly(InfP(first), null, p, Ceil)); break; }
                        if (room == panelRoom) break;   // drawn from the panel
                        var chain = InfChain(panelRoom, room);
                        if (chain == null || chain.Count == 0) break;
                        int parent = chain.Count >= 2 ? chain[chain.Count - 2].room : panelRoom;
                        var fromPos = lampOfRoom.TryGetValue(parent, out var pl) ? InfP(pl) : InfP(panel);
                        InfDraw(E, 0.035f, InfPoly(fromPos, chain.GetRange(chain.Count - 1, 1), p, Ceil));
                        break;
                    case "switch":
                    case "socket":
                        OBox(E, V3(p, it.h), it.kind == "switch" ? new Vector3(0.04f, 0.08f, 0.08f) : new Vector3(0.05f, 0.1f, 0.1f), along);
                        if (room >= 0 && Feed(room, out var start, out var ch))
                        {
                            var feed = InfPoly(start, ch, p, Ceil);
                            feed.Add(V3(p, it.h));
                            InfDraw(E, 0.02f, feed);
                        }

                        break;
                    case "wriser":
                        OBox(W, V3(p, 1.3f), new Vector3(0.22f, 2.6f, 0.22f), along);
                        break;
                    case "toilet": case "basin": case "bath": case "washer": case "sink": case "dishwasher":
                        {
                            Vector3 size; Vector3 centre = V3(p, it.h);
                            switch (it.kind)
                            {
                                case "toilet": size = new Vector3(0.35f, 0.4f, 0.35f); break;
                                case "basin": size = new Vector3(0.5f, 0.2f, 0.45f); break;
                                case "bath": size = new Vector3(0.6f, 0.45f, 1.2f); centre += V3(n * 0.25f, 0f); break;
                                case "washer": size = new Vector3(0.55f, 0.85f, 0.55f); break;
                                case "sink": size = new Vector3(0.5f, 0.1f, 0.6f); centre += V3(n * 0.25f, 0f); break;
                                default: size = new Vector3(0.5f, 0.8f, 0.5f); centre += V3(n * 0.25f, 0f); break;
                            }

                            OBox(W, centre, size, along);
                            var riser = InfNearest("wriser", it);
                            if (riser == null) break;
                            bool hot = it.kind == "basin" || it.kind == "bath" || it.kind == "sink";
                            int rr = InfRoomOf(riser);
                            foreach (float h in hot ? new[] { 0.2f, 0.4f } : new[] { 0.2f })
                            {
                                var pipe = rr == room
                                    ? new List<Vector3> { V3(InfP(riser), h), V3(InfElbow(room, InfP(riser), p), h), V3(p, h) }
                                    : InfPoly(InfP(riser), InfChain(rr, room), p, h);
                                InfDraw(W, 0.05f, pipe, h > 0.3f);
                            }

                            break;
                        }
                    case "hriser":
                        OBox(H, V3(p, 1.3f), new Vector3(0.2f, 2.6f, 0.2f), along);
                        break;
                    case "radiator":
                    case "towel":
                        OBox(H, V3(p, it.h), it.kind == "radiator" ? new Vector3(0.1f, 0.5f, it.w > 0.1f ? it.w : 1f) : new Vector3(0.06f, 0.8f, 0.5f), along);
                        var hs = InfNearest("hriser", it);
                        if (hs != null) InfDraw(H, 0.04f, InfPoly(InfP(hs), InfChain(InfRoomOf(hs), room), p, 0.15f));
                        break;
                    case "vent":
                        OBox(H, V3(p, it.h), new Vector3(0.1f, 0.2f, 0.3f), along);
                        InfDraw(H, 0.12f, new List<Vector3> { V3(p, it.h), V3(p, 2.8f) });
                        break;
                    case "valve":
                        OBox(H, V3(p, it.h), new Vector3(0.1f, 0.05f, 0.25f), along);
                        break;
                    case "cooker":
                        OBox(G, V3(p + n * 0.25f, 0.9f), new Vector3(0.5f, 0.05f, 0.5f), along);   // the hob
                        Box(G, V3(p, it.h), new Vector3(0.1f, 0.1f, 0.1f));                          // the tap
                        var gr = InfNearest("gasriser", it);
                        if (gr != null)
                        {
                            var rp = InfP(gr);
                            int grRoom = InfRoomOf(gr);
                            var pts = grRoom == room
                                ? new List<Vector3> { V3(rp, 2.2f), V3(InfElbow(room, rp, p), 2.2f), V3(p, 2.2f), V3(p, it.h) }
                                : InfPoly(rp, InfChain(grRoom, room), p, 2.2f);
                            if (grRoom != room) pts.Add(V3(p, it.h));
                            InfDraw(G, 0.05f, pts);
                        }

                        break;
                    case "gasriser":
                        InfDraw(G, 0.05f, new List<Vector3> { V3(p, 0.1f), V3(p, 2.2f) });
                        Box(G, V3(p, it.h), new Vector3(0.25f, 0.3f, 0.2f));                          // the meter
                        break;
                    case "board":
                        OBox(L, V3(p, it.h), new Vector3(0.1f, 0.4f, 0.35f), along);
                        InfDraw(L, 0.025f, new List<Vector3> { V3(p, it.h + 0.2f), V3(p, 2.4f) });
                        break;
                    case "lvpoint":
                        OBox(L, V3(p, it.h), new Vector3(0.05f, 0.1f, 0.1f), along);
                        var bd = InfNearest("board", it);
                        if (bd != null)
                        {
                            var feed = InfPoly(InfP(bd), InfChain(InfRoomOf(bd), room), p, 2.4f);
                            feed.Add(V3(p, it.h));
                            InfDraw(L, 0.025f, feed);
                        }

                        break;
                }
            }
        }
    }
}
