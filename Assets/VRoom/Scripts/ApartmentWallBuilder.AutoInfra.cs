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
        public int gang;         // a socket: how many sockets in one frame (0 or 1 = single, 2 = double, 3 = triple ...)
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
            _infraSeen ??= SeenAlone();
            _infraMode = 1;
            _infraManual = false;
            _infraSig = PlanSignature();
            for (int i = 0; i < _utilities.Length; i++) _utilities[i] = true;
            _infraSel = -1;
            _infraAdding = null;
            GenerateInfra();
            InfUncoverAll();
            _infraSeen = null;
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
            if (HasWord(name, "кухн", "кухон", "студі")) return RoomKind.Kitchen;
            if (HasWord(name, "ван", "санвуз", "туалет", "душ", "wc", "убор", "вбирал", "с/в")) return RoomKind.Bath;
            if (HasWord(name, "балкон", "лоджі", "терас")) return RoomKind.Balcony;
            if (HasWord(name, "коридор", "перед", "хол", "прихож", "тамбур", "сход")) return RoomKind.Hall;
            return RoomKind.Room;
        }

        /// <summary>Does a word of the room's name begin with one of these? (Only the beginning counts: "Кімната Івана" is not a bathroom.)</summary>
        static bool HasWord(string name, params string[] stems)
        {
            foreach (var word in (name ?? "").ToLowerInvariant().Split(' ', '-', ',', '.', '+', '(', ')'))
                foreach (var stem in stems) if (word.StartsWith(stem, System.StringComparison.Ordinal)) return true;
            return false;
        }

        // A place where things are kept: light and one socket, no television.
        static bool IsStore(string name) => HasWord(name, "гардероб", "комор", "комір", "клад", "склад");

        // Pipes go up through the floors: on the second floor a riser stands over the one of the first floor when that place is in the same room.
        bool OverRiser(string kind, Vector2 p) => _floorIndex == 1 && _other.infra.Exists(i => i.kind == kind && Vector2.Distance(InfP(i), p) < 0.25f);

        static bool HasToilet(string name) => HasWord(name, "санвуз", "туалет", "wc", "убор", "вбирал", "с/в");

        // a kitchen that is a living room too: it needs sockets low on the walls as well as over the worktop
        static bool KitchenLiving(string name) => HasWord(name, "студі", "вітал", "гостин", "їдал");

        static bool IsBedroom(string name)
        {
            var n = (name ?? "").ToLowerInvariant();
            return n.Contains("спальн") || n.Contains("дитяч") || n.Contains("кабінет");
        }

        // ---------------------------------------------------------------- the networks follow the plan

        string _infraSig = "";      // the plan the networks were laid out for
        bool _infraManual;          // the person moved or added something: a changed plan no longer lays everything out again

        static string Fx(float v) => Mathf.Round(v * 1000f).ToString();

        string PlanSignature()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var w in _walls)
            {
                sb.Append(Fx(w.width)).Append(',').Append(Fx(w.height)).Append(',').Append(Fx(w.angle)).Append('[');
                if (w.openings != null) foreach (var o in w.openings) sb.Append(Fx(o.pos)).Append(',').Append(Fx(o.width)).Append(',').Append(Fx(o.sill)).Append(',').Append(Fx(o.height)).Append(o.window ? 'w' : 'd').Append(o.hingeEnd ? 'h' : '-').Append(o.swingBack ? 'b' : '-').Append(';');
                sb.Append(']');
            }

            sb.Append('|');
            foreach (var w in _inner)
            {
                sb.Append(Fx(w.x1)).Append(',').Append(Fx(w.z1)).Append(',').Append(Fx(w.x2)).Append(',').Append(Fx(w.z2)).Append(',').Append(Fx(w.thickness)).Append('[');
                if (w.openings != null) foreach (var o in w.openings) sb.Append(Fx(o.pos)).Append(',').Append(Fx(o.width)).Append(',').Append(Fx(o.sill)).Append(',').Append(Fx(o.height)).Append(o.window ? 'w' : 'd').Append(o.hingeEnd ? 'h' : '-').Append(o.swingBack ? 'b' : '-').Append(';');
                sb.Append(']');
            }

            sb.Append('|');
            foreach (var r in _rooms) sb.Append(r.name).Append('@').Append(Fx(r.area)).Append(';');
            if (_hasUpper) sb.Append("|stairs ").Append(StairsSignature());
            if (_floorIndex == 1) foreach (var i in _other.infra) if (i.kind.EndsWith("riser")) sb.Append('|').Append(i.kind).Append(Fx(i.x)).Append(',').Append(Fx(i.z));
            return sb.ToString();
        }

        bool PlanHasDoorAndWindow()
        {
            bool door = false, window = false;
            void Look(Opening[] list) { if (list == null) return; foreach (var o in list) { if (o.window) window = true; else door = true; } }
            foreach (var w in _walls) Look(w.openings);
            foreach (var w in _inner) Look(w.openings);
            return door && window;
        }

        /// <summary>The networks are built from the walls, doors and windows of the plan and the names of the rooms, and nothing else:
        /// until the plan has a door and a window there are none, and when the plan changes they are laid out again.</summary>
        void InfraSync()
        {
            if (VrMode || !Ready || !_closed || _gState == null || _rooms.Count == 0 || Dragging || _infraDrag) return;
            bool auto = _infraMode == 1 || (_infraMode == 0 && !PlanMatchesNetworks());
            if (!auto) return;
            string sig = PlanSignature();
            if (sig == _infraSig) return;
            bool first = _infraSig.Length == 0;
            _infraSig = sig;
            _infraMode = 1;
            if (!_infraManual && !first) foreach (var it in _infra) if (it.gang > 1) { _infraManual = true; break; }   // double and triple sockets were chosen by the person
            if (_infraManual && _infra.Count > 0 && !first)
            {
                _repairInfra = true;   // the person's own places stay; only what the new plan blocks is moved
                RefreshInfra(true);
                return;
            }

            _infraSel = -1;
            _infraAdding = null;
            _infraSeen ??= SeenAlone();
            if (!PlanHasDoorAndWindow())
            {
                if (_infra.Count == 0 && !first) return;
                _infra.Clear();
                _infraManual = false;
                foreach (var it in _infraSeen ?? new List<InfraItem>())   // what a scan has shown is kept, also when its door or window was not found
                    InfAdd(it.kind, InfP(it), InfN(it), it.kind == "lamp" ? InfTop() - 0.02f : -1f, it.w);
                _infraSeen = null;
                RefreshInfra(true);
                return;
            }

            _infraManual = false;
            GenerateInfra();
            InfUncoverAll();
            if (_infraSeen != null && _infraSeen.Count > 0) _infraManual = true;   // a changed plan does not send them back to the usual places
            _infraSeen = null;
            RefreshInfra(true);
        }

        // The radiators and the lamps that a scan of the room has shown: the first layout of its networks is made around them.
        List<InfraItem> _infraSeen;

        // Without a door or a window the lamps and the radiators of a scan stand alone; laid out networks always have a panel too.
        List<InfraItem> SeenAlone() => !_infraManual && _infra.Count > 0 && _infra.TrueForAll(i => i.kind == "lamp" || i.kind == "radiator") ? new List<InfraItem>(_infra) : null;

        struct InfraSpot { public Vector2 p, n; public bool corner; }

        sealed class InfraDoor
        {
            public Vector2 a, b, mid, dir, n;
            public bool window, exterior, hingeB, swingBack;   // hingeB: the hinge is at the b end of the opening; swingBack: the leaf opens against n
            public float width, sill, height;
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
                            var d = new InfraDoor { window = op.window, width = op.width, hingeB = op.hingeEnd, swingBack = op.swingBack, sill = op.window ? op.sill : 0f, height = op.window ? op.height : Mathf.Max(op.height, 2.0f), dir = dir, n = normal, exterior = wk == 1 };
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

            if (_repairInfra)
            {
                _repairInfra = false;
                if (_infraMode == 1 && InfRepair()) Version++;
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

        // How far it is to the step people walk onto the stairs from on this floor.
        float InfDStairs(Vector2 p)
        {
            if (!_hasUpper || _stairs == null) return 99f;
            var plan = ThePlan();
            var q = plan.Quad(_floorIndex == 0 ? plan.entry : plan.exit);
            return Vector2.Distance(p, (q[0] + q[2]) * 0.5f);
        }

        // The place a door leaf sweeps when it opens: a circle round the hinge as wide as the door. A socket or a switch there is hidden
        // behind the open leaf (also on the wall at right angles to the door), so such places are not used. Only the side the door opens to
        // counts: on the other side of the wall the leaf is never in the way.
        bool InfLeafZone(Vector2 p)
        {
            if (OnStairs(p, 0.05f)) return true;   // behind the stairs nobody reaches a socket
            foreach (var d in _iDoors)
            {
                if (d.window) continue;
                var hinge = d.hingeB ? d.b : d.a;
                if (Vector2.Dot(p - hinge, d.swingBack ? -d.n : d.n) < -0.02f) continue;
                if (Vector2.Distance(p, hinge) < Vector2.Distance(d.a, d.b) + 0.15f) return true;
            }

            return false;
        }

        bool _repairInfra;   // a project was just opened: pieces that stand in a bad place are moved to a good one

        /// <summary>Moves the sockets, switches and boards that stand in the doorway, where a door leaf opens or where there is no wall any more
        /// to the nearest good place of the same room. Returns true when something moved.</summary>
        bool InfRepair()
        {
            bool moved = false;
            foreach (var it in _infra)
            {
                if (it.kind == "lamp" && _floorIndex == 0 && OnStairs(InfP(it), 0.05f))
                {
                    // there is no ceiling over the stairs any more
                    int own = InfRoomOf(it);
                    var free = own >= 0 ? OffStairs(InfP(it), own) : InfP(it);
                    if (free == InfP(it)) continue;
                    it.x = free.x;
                    it.z = free.y;
                    moved = true;
                    continue;
                }

                if (it.kind != "socket" && it.kind != "switch" && it.kind != "lvpoint" && it.kind != "panel" && it.kind != "board") continue;
                var p = InfP(it);
                bool loose = !InfWallFace(p, out var face, out _) || Vector2.Distance(p, face) > 0.3f;   // its wall was moved or removed
                if (!loose && !InfLeafZone(p) && InfDDoor(p) >= 0.2f) continue;
                int room = InfRoomOf(it);
                if (loose)
                {
                    // it goes after its wall: to the nearest one that looks the same way (the room there is the one it belonged to)
                    float near = float.MaxValue;
                    for (int r = 0; r < _iSpots.Length; r++)
                        foreach (var s in _iSpots[r])
                        {
                            float far = (s.p - p).sqrMagnitude;
                            if (far >= near || Vector2.Dot(s.n, InfN(it)) < 0.9f) continue;
                            near = far;
                            room = r;
                        }
                }

                if (room < 0 || room >= _iSpots.Length) continue;
                float door = it.kind == "switch" ? 0.25f : it.kind == "panel" ? 0.45f : 0.5f;
                bool found = false;
                float best = float.MaxValue;
                InfraSpot bs = default;
                foreach (var s in _iSpots[room])
                {
                    if (!InfFree(s.p, door, 0.3f)) continue;
                    bool crowded = false;
                    foreach (var o in _infra)
                        if (o != it && o.net == it.net && InfRoomOf(o) == room && Vector2.Distance(InfP(o), s.p) < 0.4f) { crowded = true; break; }
                    if (crowded || (loose && _furniture.Exists(f => InfCovers(f, s.p, it.h)))) continue;
                    float d = (s.p - p).sqrMagnitude;
                    if (d < best) { best = d; bs = s; found = true; }
                }

                if (!found) continue;
                it.x = bs.p.x; it.z = bs.p.y; it.nx = bs.n.x; it.nz = bs.n.y;
                moved = true;
            }

            return moved;
        }


        bool InfFree(Vector2 p, float door, float win) => InfDDoor(p) >= door && InfDWin(p) >= win && !InfLeafZone(p);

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

            // in a room with a corner cut out of it one of the two ways leads across the corner, outside the walls
            Vector2 turn = new Vector2(end.x, cur.y), other = new Vector2(cur.x, end.y);
            if ((InfOutside(cur, turn) || InfOutside(turn, end)) && !InfOutside(cur, other) && !InfOutside(other, end)) turn = other;
            pts.Add(V3(turn, h));
            pts.Add(V3(end, h));
            return pts;
        }

        // does a line of the plan leave the outer walls?
        bool InfOutside(Vector2 a, Vector2 b)
        {
            if (!_closed || _walls.Count < 3) return false;
            var contour = new List<Vector2>(Points());
            contour.RemoveAt(contour.Count - 1);
            int n = Mathf.CeilToInt(Vector2.Distance(a, b) / 0.25f);
            for (int i = 1; i < n; i++) if (!InsidePolygon(Vector2.Lerp(a, b, (float)i / n), contour)) return true;
            return false;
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

        /// <summary>The real surface of the wall nearest to a point, and the direction out of it into the room. The grid spots lie up to a
        /// cell from the wall, so a fitting placed on them would hang in the air: this puts it on the wall itself.</summary>
        bool InfWallFace(Vector2 p, out Vector2 face, out Vector2 normal)
        {
            float best = float.MaxValue;
            var bestFace = p;
            var bestNormal = Vector2.zero;
            void Try(Vector2 from, Vector2 to, float half)
            {
                if ((to - from).sqrMagnitude < 1e-6f) return;
                var c = ClosestOnSegment(p, from, to);
                float gap = Vector2.Distance(p, c) - half;
                if (gap >= best) return;
                var dir = p - c;
                if (dir.sqrMagnitude < 1e-8f) return;
                best = gap;
                bestNormal = dir.normalized;
                bestFace = c + bestNormal * half;
            }

            if (_closed && _walls.Count >= 3)
            {
                var pts = Points();
                for (int i = 0; i + 1 < pts.Count; i++) Try(pts[i], pts[i + 1], thickness * 0.5f);
            }

            foreach (var w in _inner)
            {
                InnerEnds(w, out var ia, out var ib);
                Try(ia, ib, Mathf.Max(w.thickness, 0.05f) * 0.5f);
            }

            face = bestFace;
            normal = bestNormal;
            return best < 0.5f;
        }
        static Vector2 ClosestOnSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return a + ab * t;
        }

        InfraItem InfAdd(string kind, Vector2 p, Vector2 n, float h = -1f, float w = 0f)
        {
            var def = InfDef(kind);
            var it = new InfraItem { id = _infraNextId++, net = def.net, kind = kind, x = p.x, z = p.y, nx = n.x, nz = n.y, h = h >= 0f ? h : def.h, w = w };
            _infra.Add(it);
            return it;
        }

        /// <summary>The height of the ceiling: the top of the highest exterior wall. Lamps, risers, ducts and cables follow it.</summary>
        float InfTop()
        {
            float top = 0f;
            foreach (var w in _walls) top = Mathf.Max(top, w.height);
            return top < 1f ? InnerHeight : top;
        }

        const float InfOldLampH = 2.62f;   // lamps of the projects saved before the height followed the ceiling

        static bool InfOldLamp(InfraItem it) => Mathf.Abs(it.h - InfOldLampH) < 0.005f;

        float InfLampH(InfraItem it) => InfOldLamp(it) ? InfTop() - 0.02f : Mathf.Min(it.h, InfTop() - 0.02f);

        /// <summary>The room a window heats and lights: the one inside, for a window to the street and for a window to a balcony alike (-1 = none).</summary>
        int InfWindowRoom(InfraDoor d, out Vector2 inward)
        {
            inward = d.n;
            if (!d.window) return -1;
            bool a = d.ra >= 0 && _iKind[d.ra] != RoomKind.Balcony, b = d.rb >= 0 && _iKind[d.rb] != RoomKind.Balcony;
            if (a == b) return -1;   // between two rooms, or out of a balcony
            if (b) inward = -d.n;
            return a ? d.ra : d.rb;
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
            float top = InfTop();
            int nSockets = 0, nLamps = 0, nSwitches = 0, nRadiators = 0, nVents = 0, nWater = 0, nLow = 0;

            var used = new List<Vector2>[nr];
            var corners = new List<Vector2>[nr];
            for (int r = 0; r < nr; r++)
            {
                used[r] = new List<Vector2>();
                corners[r] = new List<Vector2>();
                foreach (var s in spots[r]) if (s.corner) corners[r].Add(s.p);
            }

            float DUsed(int r, Vector2 p)
            {
                float m = 3f;
                foreach (var u in used[r]) m = Mathf.Min(m, Vector2.Distance(u, p));
                return m;
            }

            float DCorner(int r, Vector2 p)
            {
                float m = 9f;
                foreach (var c in corners[r]) m = Mathf.Min(m, Vector2.Distance(c, p));
                return m;
            }

            // how much a place in a corner costs: nothing can be used there comfortably, so it is taken only when nothing else is free
            float CornerCost(int r, InfraSpot s, float free) => s.corner || DCorner(r, s.p) < free ? 2f : 0f;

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

            // the same, trying the distances one after another: the first is how it should be, the last is the least that is still allowed
            bool PickStep(int room, float[] gaps, out InfraSpot best, System.Func<InfraSpot, float, float> score)
            {
                best = default;
                foreach (float gap in gaps)
                {
                    float g = gap;
                    if (Pick(room, out best, s => score(s, g))) return true;
                }

                return false;
            }

            bool SameWall(InfraSpot a, InfraSpot b) => Vector2.Dot(a.n, b.n) > 0.9f && Mathf.Abs(Vector2.Dot(a.p - b.p, a.n)) < 0.2f;

            // ---- the radiators: under every window of a heated room; their places are known first, so nothing else is put behind them
            var rads = new List<(int room, Vector2 p, Vector2 n, float w, float h)>();
            var seen = _infraSeen ?? new List<InfraItem>();
            foreach (var it in seen)
            {
                int r = it.kind == "radiator" ? RoomNearWall(InfP(it), InfN(it)) : -1;
                if (r >= 0) rads.Add((r, InfP(it), InfN(it), it.w, -1f));
            }

            int seenRads = rads.Count;
            for (int di = 0; di < doors.Count; di++)
            {
                var d = doors[di];
                int r = InfWindowRoom(d, out var inward);
                if (r < 0 || rads.FindIndex(0, seenRads, q => q.room == r) >= 0) continue;
                float width = Mathf.Clamp(d.width * 0.75f, 0.5f, 1.6f);
                var across = new Vector2(-inward.y, inward.x) * (width * 0.5f);
                var front = d.mid + inward * 0.25f;
                if (OnStairs(front, 0.1f) || OnStairs(front - across, 0.1f) || OnStairs(front + across, 0.1f))
                {
                    // the stairs run under this window: the radiator hangs on the nearest free wall beside them
                    var by = d.mid;
                    if (Pick(r, out var aside, s => s.corner || InfDWin(s.p) < 0.42f || !InfFree(s.p, 0.5f, 0f) || OnStairs(s.p, 0.4f) ? NEG : -Vector2.Distance(s.p, by)))
                        rads.Add((r, aside.p, aside.n, 0.6f, -1f));
                    continue;
                }

                if (d.sill >= 0.68f) { rads.Add((r, d.mid + inward * 0.14f, inward, width, -1f)); continue; }

                // a window down to the floor: the radiator stands beside it, not across the glass
                var win = d;
                if (Pick(r, out var beside, s => Vector2.Dot(s.n, inward) < 0.9f || InfDWin(s.p) < 0.42f || !InfFree(s.p, 0.5f, 0f) || OnRadiator(s.p, 0.35f) ? NEG : -DistanceToSegment(s.p, win.a, win.b)))   // two low windows do not share a place
                    rads.Add((r, beside.p, beside.n, 0.6f, -1f));
                else rads.Add((r, d.mid + inward * 0.14f, inward, width, -1f));
            }

            bool OnRadiator(Vector2 p, float extra)
            {
                foreach (var q in rads)
                {
                    var d = p - q.p;
                    if (Mathf.Abs(Vector2.Dot(d, q.n)) < 0.3f && Mathf.Abs(Vector2.Dot(d, new Vector2(-q.n.y, q.n.x))) < q.w * 0.5f + extra) return true;
                }

                return false;
            }

            // ---- the entrance and the electrical panel room
            int entrance = -1, panelRoom = -1;
            bool byStairs = false;
            var stairsEnd = Vector2.zero;
            for (int di = 0; di < doors.Count; di++)
            {
                var d = doors[di];
                if (d.window || !d.exterior || (d.ra >= 0) == (d.rb >= 0)) continue;
                int r = d.ra >= 0 ? d.ra : d.rb;
                if (kind[r] == RoomKind.Balcony) continue;
                if (entrance >= 0 && kind[r] != RoomKind.Hall) continue;   // two ways out: the one of the hall is the entrance
                entrance = di;
                panelRoom = r;
                if (kind[r] == RoomKind.Hall) break;
            }

            if (panelRoom < 0 && _floorIndex == 1 && _hasUpper)
            {
                // one comes to the second floor by the stairs: its panel is in the room they lead to
                var plan = ThePlan();
                stairsEnd = plan.World((plan.exit.a + plan.exit.b) * 0.5f);
                panelRoom = RoomAtPoint(stairsEnd);
                byStairs = panelRoom >= 0;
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
            for (int r = 0; r < nr; r++)
            {
                int known = seen.FindIndex(it => it.kind == "lamp" && RoomAtPoint(InfP(it)) == r);
                lamp[r] = known >= 0 ? InfP(seen[known]) : _floorIndex == 0 ? OffStairs(_rooms[r].point, r) : _rooms[r].point;   // no lamp hangs in the stairwell
            }

            var gasAvoid = new List<Vector2>();

            // ============================================================ water: a riser in every wet room, the points around it
            var wet = new List<int>();
            bool anyToilet = false, anyWasher = false;
            for (int r = 0; r < nr; r++)
            {
                if (kind[r] == RoomKind.Bath || kind[r] == RoomKind.Kitchen) wet.Add(r);
                if (kind[r] != RoomKind.Bath) continue;
                if (HasToilet(_rooms[r].name)) anyToilet = true;
                if (HasWord(_rooms[r].name, "ван")) anyWasher = true;
            }

            bool washerGiven = false;
            var waterRiser = new Dictionary<int, InfraSpot>();
            var sinkOf = new Dictionary<int, InfraSpot>();
            foreach (int r in wet)
            {
                int room = r;
                if (!PickStep(room, new[] { 0.7f, 0.4f }, out var rs, (s, gap) =>
                {
                    if (!InfFree(s.p, gap, Mathf.Min(gap, 0.6f)) || OnRadiator(s.p, 0.15f)) return NEG;
                    float dn = 99f;
                    foreach (int o in wet) { if (o == room) continue; foreach (var t in spots[o]) dn = Mathf.Min(dn, Vector2.Distance(s.p, t.p)); }
                    if (dn >= 99f) dn = 0f;
                    return -dn + (s.corner ? 0.6f : 0f) + (OverRiser("wriser", s.p) ? 20f : 0f);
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
                if (kind[room] == RoomKind.Bath)
                {
                    string name = _rooms[room].name;
                    bool toilet = HasToilet(name) || !anyToilet;
                    if (!anyToilet) anyToilet = true;
                    bool bath = HasWord(name, "ван") || HasWord(name, "душ") || HasWord(name, "санвуз") || HasWord(name, "с/в");
                    bool washer = HasWord(name, "ван") || (bath && !anyWasher && !washerGiven && _rooms[room].area >= 4f);
                    washerGiven |= washer;
                    var fixtures = new List<string>();
                    if (toilet) fixtures.Add("toilet");
                    fixtures.Add("basin");
                    if (bath) fixtures.Add("bath");
                    if (washer) fixtures.Add("washer");
                    foreach (var f in fixtures)
                    {
                        float side = f == "toilet" || f == "basin" ? 0.28f : 0.2f;   // the axis of a toilet stands 0.4 m from the side wall (a grid corner is 0.1 m from it)
                        if (!PickStep(room, new[] { 0.8f, 0.65f }, out var fs, (s, gap) => !InfFree(s.p, 0.5f, 0f) || OnRadiator(s.p, 0.25f) || DUsed(room, s.p) < (Vector2.Distance(s.p, riserSpot.p) <= DUsed(room, s.p) + 0.001f ? 0.4f : gap) ? NEG : -Vector2.Distance(s.p, riserSpot.p) - CornerCost(room, s, side)))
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
                    // the kitchen: the sink near the riser (its drain is short), then the dishwasher on the same wall
                    if (PickStep(room, new[] { 0.7f, 0.5f }, out var sink, (s, gap) => !InfFree(s.p, gap, 0f) || OnRadiator(s.p, 0.3f) || DUsed(room, s.p) < 0.5f ? NEG
                        : -Vector2.Distance(s.p, riserSpot.p) - 0.2f * Mathf.Min(InfDWin(s.p), 3f) - CornerCost(room, s, 0.25f) + (SameWall(s, riserSpot) ? 0.3f : 0f)))
                    {
                        sinkOf[room] = sink;
                        used[room].Add(sink.p);
                        InfAdd("sink", sink.p, sink.n);
                    }
                    else warn.Add("На кухні «" + NameOf(room) + "» немає місця для мийки.");
                }
            }

            if (wet.Count == 0) warn.Add("Немає кухні чи санвузла: воду не прокладено.");

            // ============================================================ gas: only in the kitchen, away from the water, the window and the door
            int kitchens = 0;
            for (int k = 0; k < nr; k++)
            {
                if (kind[k] != RoomKind.Kitchen) continue;
                kitchens++;
                int room = k;
                bool hasWindow = false;
                foreach (var d in doors) if (d.window && (d.ra == k || d.rb == k)) hasWindow = true;
                if (!hasWindow) warn.Add("На кухні «" + NameOf(k) + "» немає вікна: для газу потрібне вікно з кватиркою.");

                bool hasSink = sinkOf.TryGetValue(k, out var sinkSpot);
                if (!PickStep(k, new[] { 1.2f, 0.9f, 0.6f }, out var cooker, (s, gap) => !InfFree(s.p, 0.8f, 0.6f) || s.corner || DCorner(room, s.p) < 0.25f || OnRadiator(s.p, 0.35f) || DUsed(room, s.p) < gap ? NEG
                    : Mathf.Min(InfDDoor(s.p), 1.5f) + Mathf.Min(InfDWin(s.p), 1.5f) - (hasSink ? 0.4f * Mathf.Abs(Vector2.Distance(s.p, sinkSpot.p) - 1.5f) : 0f) + (hasSink && SameWall(s, sinkSpot) ? 0.6f : 0f)))
                {
                    warn.Add("Для плити на кухні «" + NameOf(k) + "» немає вільної стіни: газ не прокладено.");
                }
                else
                {
                    used[k].Add(cooker.p);
                    gasAvoid.Add(cooker.p);
                    InfAdd("cooker", cooker.p, cooker.n);
                    var cookerSpot = cooker;
                    // the riser close to the cooker and on its wall when it can be: the pipe is short and does not cross a window
                    if (PickStep(k, new[] { 0.6f, 0.45f }, out var riser, (s, gap) => !InfFree(s.p, 0.5f, 0.3f) || OnRadiator(s.p, 0.15f) || DUsed(room, s.p) < gap ? NEG : -Mathf.Abs(Vector2.Distance(s.p, cookerSpot.p) - 0.7f) + (SameWall(s, cookerSpot) ? 0.8f : 0f)))
                    {
                        used[k].Add(riser.p);
                        gasAvoid.Add(riser.p);
                        InfAdd("gasriser", riser.p, riser.n);
                    }
                    else warn.Add("Для газового стояка на кухні «" + NameOf(k) + "» немає місця.");
                }

                if (hasSink && PickStep(k, new[] { 0.6f, 0.5f }, out var dish, (s, gap) => !InfFree(s.p, 0.5f, 0f) || OnRadiator(s.p, 0.3f) || DUsed(room, s.p) < gap || Vector2.Distance(s.p, sinkSpot.p) > 1.3f ? NEG
                    : -Vector2.Distance(s.p, sinkSpot.p) - CornerCost(room, s, 0.2f) + (SameWall(s, sinkSpot) ? 0.5f : 0f)))
                {
                    used[k].Add(dish.p);
                    InfAdd("dishwasher", dish.p, dish.n);
                }
            }

            if (kitchens == 0) warn.Add("Кухні немає (назвіть кімнату «Кухня»): газ не прокладено.");

            // ============================================================ the heating riser: in a bathroom, in a corner away from the bath; before the sockets, so that they go around it
            int heatRoom = -1;
            InfraSpot heat = default;
            // the wall along which the bath lies stays free of pipes from the floor to the ceiling
            bool ByBath(InfraSpot s)
            {
                foreach (var w in _infra) if (w.kind == "bath" && Mathf.Abs(Vector2.Dot(s.p - InfP(w), InfN(w))) < 0.2f && Vector2.Distance(s.p, InfP(w)) < 1.6f) return true;
                return false;
            }

            foreach (int r in wet)
            {
                if (kind[r] != RoomKind.Bath || !waterRiser.TryGetValue(r, out var wr)) continue;
                var wrSpot = wr;
                int rr = r;
                if (PickStep(r, new[] { 0.5f, 0.35f }, out heat, (s, gap) => !InfFree(s.p, 0.5f, 0.3f) || OnRadiator(s.p, 0.15f) || DUsed(rr, s.p) < gap ? NEG : -Mathf.Abs(Vector2.Distance(s.p, wrSpot.p) - 0.7f) + (s.corner ? 0.8f : 0f) - (ByBath(s) ? 2f : 0f) + (OverRiser("hriser", s.p) ? 20f : 0f))) { heatRoom = r; break; }
            }
            if (heatRoom >= 0) used[heatRoom].Add(heat.p);

            // ============================================================ electrical
            bool hasPanel = false, hasBoard = false;
            InfraSpot panel = default, board = default;
            if (panelRoom >= 0)
            {
                var entrancePoint = entrance >= 0 ? doors[entrance].mid : byStairs ? stairsEnd : _rooms[panelRoom].point;
                hasPanel = PickStep(panelRoom, new[] { 0.45f, 0.3f }, out panel, (s, gap) => !InfFree(s.p, gap, 0.5f) || OnRadiator(s.p, 0.3f) || DUsed(panelRoom, s.p) < 0.5f ? NEG : -Vector2.Distance(s.p, entrancePoint) - CornerCost(panelRoom, s, 0.15f));
            }

            if (!hasPanel) warn.Add("Для електрощита немає місця.");
            else
            {
                used[panelRoom].Add(panel.p);
                InfAdd("panel", panel.p, panel.n);
                var panelSpot = panel;
                hasBoard = PickStep(panelRoom, new[] { 0.5f, 0.45f }, out board, (s, gap) => !InfFree(s.p, 0.35f, 0.5f) || OnRadiator(s.p, 0.25f) || DUsed(panelRoom, s.p) < gap ? NEG : -Vector2.Distance(s.p, panelSpot.p) - CornerCost(panelRoom, s, 0.1f));
                if (hasBoard)
                {
                    used[panelRoom].Add(board.p);
                    InfAdd("board", board.p, board.n);
                }

                // the switches first: their places by the doors are the only right ones, the sockets go around them
                for (int r = 0; r < nr; r++)
                {
                    InfAdd("lamp", lamp[r], Vector2.zero, top - 0.02f);
                    nLamps++;
                    foreach (var it in seen)
                    {
                        if (it.kind != "lamp" || InfP(it) == lamp[r] || RoomAtPoint(InfP(it)) != r) continue;
                        InfAdd("lamp", InfP(it), Vector2.zero, top - 0.02f);
                        nLamps++;
                    }

                    // the switch: by the door, on the side of the handle (for a bathroom and a balcony: outside it)
                    var toPanel = InfChain(r, panelRoom);
                    int swDoor = -1, swRoom = r;
                    if (r == panelRoom) swDoor = entrance;
                    else if (toPanel != null && toPanel.Count > 0)
                    {
                        swDoor = toPanel[0].door;
                        if (kind[r] == RoomKind.Bath || kind[r] == RoomKind.Balcony) swRoom = toPanel[0].room;
                    }

                    if (swDoor >= 0)
                    {
                        var sd = doors[swDoor];
                        var handle = sd.hingeB ? sd.a : sd.b;
                        // The distance is measured from the middle of the wall, which alone is 0.2 m from the plate: 0.25 is 15 cm along the wall
                        // from the doorway, 0.22 (when there is no more room) is 9 cm. Less, and the plate hangs over the edge of the opening.
                        InfraSpot sw = default;
                        bool SwitchAt(float door) => Pick(swRoom, out sw, s => !InfFree(s.p, door, 0.2f) || OnRadiator(s.p, 0.05f) || DUsed(swRoom, s.p) < 0.18f ? NEG
                            : -Vector2.Distance(s.p, handle) + (Mathf.Abs(Vector2.Dot(s.n, sd.n)) > 0.9f ? 0.3f : 0f));
                        if (SwitchAt(0.25f) || SwitchAt(0.22f))
                        {
                            InfAdd("switch", sw.p, sw.n);
                            used[swRoom].Add(sw.p);
                            nSwitches++;
                        }
                        else warn.Add("Для вимикача кімнати «" + NameOf(r) + "» немає місця біля дверей.");
                    }
                    else if (r == panelRoom && byStairs)
                    {
                        // one comes into this room by the stairs, so its switch is where the last step ends
                        int r2 = r;
                        if (Pick(r, out var top2, s => !InfFree(s.p, 0.25f, 0.2f) || OnRadiator(s.p, 0.05f) || DUsed(r2, s.p) < 0.4f ? NEG : -Vector2.Distance(s.p, stairsEnd)))
                        {
                            InfAdd("switch", top2.p, top2.n);
                            used[r].Add(top2.p);
                            nSwitches++;
                        }
                        else warn.Add("Для вимикача кімнати «" + NameOf(r) + "» немає місця біля сходів.");
                    }
                    else if (r != panelRoom && toPanel == null) warn.Add("До «" + NameOf(r) + "» немає дверей: лінію не прокладено.");
                }

                for (int r = 0; r < nr; r++)
                {
                    int room = r;
                    float area = _rooms[r].area;
                    int count; float height;
                    bool living = kind[r] == RoomKind.Kitchen && KitchenLiving(_rooms[r].name);
                    switch (kind[r])
                    {
                        case RoomKind.Kitchen: count = Mathf.Clamp(Mathf.CeilToInt(area / 3f), 4, living ? 9 : 7); height = 1.1f; break;
                        case RoomKind.Bath: count = 1; height = 1.2f; break;
                        case RoomKind.Balcony: count = 1; height = 1.1f; break;
                        case RoomKind.Hall: count = 2; height = 0.3f; break;
                        default: count = IsStore(_rooms[r].name) ? 1 : Mathf.Clamp(Mathf.CeilToInt(area / 6f), 3, 8); height = 0.3f; break;
                    }

                    for (int k = 0; k < count; k++)
                    {
                        bool overBath = false;   // a socket hangs over the bath only when the room has no other place at all

                        float Place(InfraSpot s, float gap)
                        {
                            if (!overBath && kind[room] == RoomKind.Bath && ByBath(s)) return NEG;
                            if (!InfFree(s.p, 0.4f, 0.3f) || OnRadiator(s.p, 0.1f) || DUsed(room, s.p) < gap) return NEG;
                            foreach (var w in _infra) if (w.net == 1 && Vector2.Distance(s.p, InfP(w)) < (kind[room] == RoomKind.Bath ? 0.7f : 0.55f)) return NEG;   // not near water
                            foreach (var g in gasAvoid) if (Vector2.Distance(s.p, g) < 0.55f) return NEG;
                            return Mathf.Min(DUsed(room, s.p), 2.5f) - 0.5f * CornerCost(room, s, 0.25f);
                        }

                        if (!PickStep(room, new[] { 0.45f, 0.25f }, out var so, Place))
                        {
                            overBath = true;
                            if (kind[room] != RoomKind.Bath || !PickStep(room, new[] { 0.45f, 0.25f }, out so, Place)) break;
                        }

                        used[room].Add(so.p);
                        InfAdd("socket", so.p, so.n, living && k >= 4 ? 0.3f : height);
                        nSockets++;
                    }
                }
            }

            // ============================================================ heating and ventilation
            // no bathroom to take it: the riser goes to the kitchen, then a hall, then a living room, and a bedroom last of all
            for (int pass = 0; pass < 4 && heatRoom < 0; pass++)
            {
                for (int r = 0; r < nr && heatRoom < 0; r++)
                {
                    bool sleeping = IsBedroom(_rooms[r].name);
                    int rank = kind[r] == RoomKind.Kitchen ? 0 : kind[r] == RoomKind.Hall ? 1 : kind[r] == RoomKind.Room && !sleeping ? 2 : kind[r] == RoomKind.Room ? 3 : -1;
                    if (rank != pass) continue;
                    var from = hasPanel ? panel.p : _rooms[r].point;
                    int rr = r;
                    if (Pick(r, out heat, s => !InfFree(s.p, 0.5f, 0.3f) || OnRadiator(s.p, 0.15f) || DUsed(rr, s.p) < 0.45f || (hasPanel && Vector2.Distance(s.p, from) < 1f) ? NEG : -Vector2.Distance(s.p, from) + (s.corner ? 0.5f : 0f))) heatRoom = r;
                }
            }

            if (heatRoom >= 0)
            {
                used[heatRoom].Add(heat.p);
                InfAdd("hriser", heat.p, heat.n);
                foreach (var q in rads)
                {
                    InfAdd("radiator", q.p, q.n, q.h, q.w);
                    nRadiators++;
                }

                foreach (int r in wet)
                {
                    if (kind[r] != RoomKind.Bath) continue;
                    var from = r == heatRoom ? heat.p : waterRiser.TryGetValue(r, out var wr) ? wr.p : _rooms[r].point;
                    int rr = r;
                    if (PickStep(r, new[] { 0.6f, 0.4f }, out var rail, (s, gap) => !InfFree(s.p, 0.5f, 0.3f) || OnRadiator(s.p, 0.3f) || DUsed(rr, s.p) < gap ? NEG : -Vector2.Distance(s.p, from) - CornerCost(rr, s, 0.25f)))
                    {
                        used[r].Add(rail.p);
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
                if (!PickStep(room, new[] { 0.5f, 0.2f }, out var vent, (s, gap) => !InfFree(s.p, gap, 0.4f) || DUsed(room, s.p) < 0.3f ? NEG : -Vector2.Distance(s.p, near) - CornerCost(room, s, 0.1f))) { warn.Add("Для витяжки в «" + NameOf(room) + "» немає місця."); continue; }
                used[room].Add(vent.p);
                InfAdd("vent", vent.p, vent.n, Mathf.Max(2.05f, top - 0.35f));
                nVents++;
            }

            // ============================================================ low voltage: points in the living rooms and the kitchen, each next to a socket (a TV and a router need both)
            if (hasBoard)
            {
                for (int r = 0; r < nr; r++)
                {
                    if ((kind[r] != RoomKind.Room && kind[r] != RoomKind.Kitchen) || IsStore(_rooms[r].name)) continue;
                    if (InfChain(panelRoom, r) == null) continue;
                    int room = r;
                    var plugs = new List<Vector2>();
                    foreach (var it in _infra) if (it.kind == "socket" && InfRoomOf(it) == r) plugs.Add(InfP(it));
                    bool Clear(Vector2 p)
                    {
                        if (!InfFree(p, 0.4f, 0.3f) || OnRadiator(p, 0.05f)) return false;
                        foreach (var w in _infra) if ((w.net == 1 || w.net == 3) && Vector2.Distance(p, InfP(w)) < 0.5f) return false;
                        return true;
                    }

                    float ByPlug(Vector2 p)
                    {
                        float m = 9f;
                        foreach (var q in plugs) m = Mathf.Min(m, Vector2.Distance(p, q));
                        return m;
                    }

                    // the far wall is where the television goes; the point stands 15-35 cm from the socket on it
                    if (!Pick(room, out var t, s => !Clear(s.p) || ByPlug(s.p) < 0.15f || ByPlug(s.p) > 0.36f || DUsed(room, s.p) < 0.15f ? NEG : Mathf.Min(InfDDoor(s.p), 4f) - CornerCost(room, s, 0.15f))
                        && !Pick(room, out t, s => !Clear(s.p) || DUsed(room, s.p) < 0.15f ? NEG : Mathf.Min(InfDDoor(s.p), 4f) - CornerCost(room, s, 0.2f))) continue;
                    InfAdd("lvpoint", t.p, t.n, kind[r] == RoomKind.Kitchen ? 1.1f : 0.3f);
                    used[r].Add(t.p);
                    nLow++;
                }
            }

            var sb = new System.Text.StringBuilder();
            sb.Append("Прокладено за правилами: розеток ").Append(nSockets).Append(", світильників ").Append(nLamps).Append(", вимикачів ").Append(nSwitches)
              .Append("; водяних стояків ").Append(nWater).Append("; радіаторів і рушникосушок ").Append(nRadiators).Append(", витяжок ").Append(nVents)
              .Append("; слабкострумових точок ").Append(nLow).Append('.');
            foreach (var w in warn) sb.Append(' ').Append(w);
            _infraReport = sb.ToString();
        }

        string NameOf(int room) => room >= 0 && room < _rooms.Count && _rooms[room].name.Length > 0 ? _rooms[room].name : "Кімната " + (room + 1);

        // ---------------------------------------------------------------- drawing the pieces and their lines

        // ---------------------------------------------------------------- electrical fittings that look like the real thing

        Material _plateMaterial, _darkMaterial;

        Material FittingMaterial(bool dark)
        {
            ref var m = ref _plateMaterial;
            if (dark) m = ref _darkMaterial;
            if (m != null) return m;
            var shader = _networkMaterials[0] != null ? _networkMaterials[0].shader : Shader.Find("Universal Render Pipeline/Lit");
            var c = dark ? new Color(0.12f, 0.12f, 0.13f) : new Color(0.96f, 0.96f, 0.94f);
            m = new Material(shader) { color = c };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", dark ? 0.2f : 0.35f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            return m;
        }

        GameObject Part(int network, PrimitiveType type, Vector3 pos, Quaternion rot, Vector3 scale, bool dark)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_networkGroups[network].transform, false);
            go.transform.SetPositionAndRotation(pos, rot);
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = FittingMaterial(dark);
            return go;
        }

        /// <summary>A socket, a switch or a data outlet: a white plate on the wall facing into the room (n), with its socket holes or rocker.</summary>
        void WallFitting(string kind, int network, Vector3 pos, Vector2 n, int gang = 1)
        {
            gang = Mathf.Clamp(gang, 1, 5);
            const float pitch = 0.071f;   // one socket of a frame is 7.1 cm wide
            var dir = n.sqrMagnitude > 1e-6f ? new Vector3(n.x, 0f, n.y).normalized : Vector3.forward;
            var face = Quaternion.LookRotation(dir);
            var disc = face * Quaternion.Euler(90f, 0f, 0f);   // a cylinder's axis turned to point out of the wall
            Part(network, PrimitiveType.Cube, pos + dir * 0.007f, face, new Vector3(0.08f + (gang - 1) * pitch, 0.08f, 0.014f), false);
            for (int g = 0; g < gang; g++)
            {
                var at = pos + face * new Vector3((g - (gang - 1) * 0.5f) * pitch, 0f, 0f);
                if (kind == "socket")
                {
                    Part(network, PrimitiveType.Cylinder, at + dir * 0.0145f, disc, new Vector3(0.056f, 0.0015f, 0.056f), false);
                    Part(network, PrimitiveType.Cylinder, at + dir * 0.016f, disc, new Vector3(0.036f, 0.001f, 0.036f), true);
                    foreach (float s in new[] { -0.009f, 0.009f })
                        Part(network, PrimitiveType.Cylinder, at + dir * 0.0165f + face * new Vector3(s, 0f, 0f), disc, new Vector3(0.006f, 0.001f, 0.006f), false);
                }
                else if (kind == "switch")
                {
                    Part(network, PrimitiveType.Cube, at + dir * 0.0155f, face, new Vector3(0.05f, 0.058f, 0.003f), false);
                    Part(network, PrimitiveType.Cube, at + dir * 0.0172f, face, new Vector3(0.05f, 0.002f, 0.001f), true);
                }
                else
                    Part(network, PrimitiveType.Cube, at + dir * 0.0152f, face, new Vector3(0.026f, 0.02f, 0.002f), true);
            }
        }

        /// <summary>A panel radiator: a white panel on the wall with vertical ribs on its front, turned into the room (n).</summary>
        void Radiator(Vector3 centre, Vector2 n, Vector2 along, float width)
        {
            var nv = n.sqrMagnitude > 1e-6f ? new Vector3(n.x, 0f, n.y).normalized : Vector3.forward;
            var av = along.sqrMagnitude > 1e-6f ? new Vector3(along.x, 0f, along.y).normalized : Vector3.Cross(Vector3.up, nv);
            var rot = Quaternion.LookRotation(av);
            var fwd = rot * Vector3.forward;
            var wall = centre + nv * 0.03f;
            Part(2, PrimitiveType.Cube, wall + nv * 0.02f, rot, new Vector3(0.04f, 0.5f, width), false);
            int ribs = Mathf.Max(3, Mathf.RoundToInt(width / 0.07f));
            for (int i = 0; i < ribs; i++)
            {
                float t = ribs == 1 ? 0f : (i / (ribs - 1f) - 0.5f) * (width - 0.06f);
                Part(2, PrimitiveType.Cube, wall + nv * 0.055f + fwd * t, rot, new Vector3(0.03f, 0.46f, 0.035f), false);
            }

            foreach (float e in new[] { -1f, 1f })   // the pipe stubs at the bottom corners
                Part(2, PrimitiveType.Cylinder, wall + nv * 0.02f + fwd * (e * (width * 0.5f - 0.04f)) + Vector3.down * 0.27f, Quaternion.identity, new Vector3(0.025f, 0.03f, 0.025f), true);
        }

        // ---------------------------------------------------------------- bare walls: pipes that come out of the wall, ready for the fixtures

        static readonly Color ColdPipe = new Color(0.25f, 0.55f, 0.95f);
        static readonly Color HotPipe = new Color(0.92f, 0.25f, 0.22f);
        static readonly Color DrainPipe = new Color(0.62f, 0.64f, 0.68f);
        static readonly Color GasPipe = new Color(0.98f, 0.80f, 0.12f);
        readonly Dictionary<int, Material> _pipeMaterials = new Dictionary<int, Material>();

        Material PipeMaterial(Color c, float metallic = 0f)
        {
            int key = (Mathf.RoundToInt(c.r * 255f) << 16) | (Mathf.RoundToInt(c.g * 255f) << 8) | Mathf.RoundToInt(c.b * 255f) | (metallic > 0f ? 1 << 24 : 0);
            if (_pipeMaterials.TryGetValue(key, out var m) && m != null) return m;
            var shader = _networkMaterials[0] != null ? _networkMaterials[0].shader : Shader.Find("Universal Render Pipeline/Lit");
            m = new Material(shader) { color = c };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", metallic > 0f ? 0.7f : 0.4f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            _pipeMaterials[key] = m;
            return m;
        }

        GameObject PartM(int network, PrimitiveType type, Vector3 pos, Quaternion rot, Vector3 scale, Material material)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_networkGroups[network].transform, false);
            go.transform.SetPositionAndRotation(pos, rot);
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }

        static Vector3 Dir3(Vector2 n) => n.sqrMagnitude > 1e-6f ? new Vector3(n.x, 0f, n.y).normalized : Vector3.forward;

        /// <summary>A short pipe that comes out of the wall at a height, sideways from the point by offset, with a chrome ring on its end.</summary>
        void WallPipe(int network, Vector2 onWall, Vector2 n, float offset, float h, Color color, float diameter = 0.024f, float length = 0.07f)
        {
            var dir = Dir3(n);
            var side = Vector3.Cross(Vector3.up, dir);
            var start = new Vector3(onWall.x, h, onWall.y) + side * offset;
            var axis = Quaternion.LookRotation(dir) * Quaternion.Euler(90f, 0f, 0f);
            PartM(network, PrimitiveType.Cylinder, start + dir * (length * 0.5f), axis, new Vector3(diameter, length * 0.5f, diameter), PipeMaterial(color));
            PartM(network, PrimitiveType.Cylinder, start + dir * (length - 0.004f), axis, new Vector3(diameter * 1.5f, 0.005f, diameter * 1.5f), PipeMaterial(new Color(0.8f, 0.82f, 0.85f), 0.8f));
        }

        /// <summary>A pipe that goes up the wall from the floor.</summary>
        void RiserPipe(int network, Vector2 onWall, Vector2 n, float offset, float top, Color color, float diameter)
        {
            var dir = Dir3(n);
            var side = Vector3.Cross(Vector3.up, dir);
            var pos = new Vector3(onWall.x, top * 0.5f, onWall.y) + dir * (diameter * 0.5f + 0.02f) + side * offset;
            PartM(network, PrimitiveType.Cylinder, pos, Quaternion.identity, new Vector3(diameter, top * 0.5f, diameter), PipeMaterial(color));
        }

        /// <summary>A white box fixed to the wall (a panel, a board).</summary>
        void WallBox(int network, Vector2 onWall, Vector2 n, float h, Vector3 size)
        {
            var dir = Dir3(n);
            var face = Quaternion.LookRotation(dir);
            var centre = new Vector3(onWall.x, h, onWall.y) + dir * (size.z * 0.5f);
            Part(network, PrimitiveType.Cube, centre, face, size, false);
            Part(network, PrimitiveType.Cube, centre + dir * (size.z * 0.5f + 0.001f) + Vector3.up * (size.y * 0.38f), face, new Vector3(size.x * 0.8f, size.y * 0.08f, 0.003f), true);   // the label strip
            Part(network, PrimitiveType.Cube, centre + dir * (size.z * 0.5f + 0.001f) + face * new Vector3(size.x * 0.38f, -size.y * 0.1f, 0f), face, new Vector3(0.02f, size.y * 0.16f, 0.006f), true);   // the handle
        }

        /// <summary>A ceiling lamp: a flat white disc with a warm light in the middle.</summary>
        void CeilingLamp(Vector3 pos)
        {
            Part(0, PrimitiveType.Cylinder, pos, Quaternion.identity, new Vector3(0.3f, 0.02f, 0.3f), false);
            Part(0, PrimitiveType.Cylinder, pos + Vector3.down * 0.015f, Quaternion.identity, new Vector3(0.2f, 0.01f, 0.2f), false);
        }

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

        // Where a line at this height cannot run because of the stairs: over the stairwell there is no floor (upstairs) and no ceiling
        // (downstairs), and a pipe above the floor downstairs would go through the steps. In the screed under the steps a pipe may lie.
        bool LineBlocked(Vector2 p, float h, float margin)
        {
            if (!_hasUpper || _stairs == null) return false;
            var plan = ThePlan();
            var q = plan.Local(p);
            bool low = h < 0.6f;
            if (_floorIndex == 0 && low)
            {
                if (h < 0.1f) return false;
                foreach (var part in plan.parts) if (InRect(q, part.a, part.b, margin)) return true;
                return false;
            }

            if (_floorIndex == 0 != !low) return false;
            foreach (var hole in plan.holes) if (InRect(q, hole.a, hole.b, margin)) return true;
            return false;
        }

        bool LineCrosses(Vector3 a, Vector3 b)
        {
            if (Mathf.Abs(a.y - b.y) > 0.01f) return false;
            float len = Vector3.Distance(a, b);
            int n = Mathf.CeilToInt(len / 0.05f);
            for (int i = 0; i <= n; i++)
            {
                var p = Vector3.Lerp(a, b, n == 0 ? 0f : i / (float)n);
                if (LineBlocked(new Vector2(p.x, p.z), a.y, 0f)) return true;
            }

            return false;
        }

        // A line that would hang in the stairwell or go through the steps is led round the stairs, over the floor of the same room.
        List<Vector3> InfDetour(List<Vector3> pts)
        {
            if (!_hasUpper || _stairs == null || _gState == null) return pts;
            int first = -1, last = -1;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                if (!LineCrosses(pts[i], pts[i + 1])) continue;
                if (first < 0) first = i;
                last = i + 1;
            }

            if (first < 0) return pts;
            float h = pts[first].y;
            bool Hugs(Vector3 p) => LineBlocked(new Vector2(p.x, p.z), h, 0.12f);   // an elbow right at the edge: the way starts one point further
            while (first > 0 && Hugs(pts[first]) && Mathf.Abs(pts[first - 1].y - h) < 0.01f) first--;
            while (last + 1 < pts.Count && Hugs(pts[last]) && Mathf.Abs(pts[last + 1].y - h) < 0.01f) last++;
            for (int i = first; i <= last; i++) if (Mathf.Abs(pts[i].y - h) > 0.01f) return pts;
            var round = InfRound(new Vector2(pts[first].x, pts[first].z), new Vector2(pts[last].x, pts[last].z), h);
            if (round == null) return pts;
            var result = pts.GetRange(0, first + 1);
            foreach (var p in round) result.Add(V3(p, h));
            result.AddRange(pts.GetRange(last, pts.Count - last));
            return result;
        }

        // The shortest way with few turns over the cells of the rooms that keeps off the stairs; null when there is none.
        List<Vector2> InfRound(Vector2 from, Vector2 to, float h)
        {
            const float Step = 0.1f;
            int nx = Mathf.CeilToInt(_gNx * _gCell / Step), ny = Mathf.CeilToInt(_gNy * _gCell / Step);
            Vector2 At(int i, int j) => _gLo + new Vector2((i + 0.5f) * Step, (j + 0.5f) * Step);
            var open = new bool[nx * ny];
            for (int j = 0; j < ny; j++)
            {
                for (int i = 0; i < nx; i++)
                {
                    var c = At(i, j);
                    int gi = Mathf.Clamp((int)((c.x - _gLo.x) / _gCell), 0, _gNx - 1), gj = Mathf.Clamp((int)((c.y - _gLo.y) / _gCell), 0, _gNy - 1);
                    open[j * nx + i] = CellRoom(gi, gj) >= 0 && !LineBlocked(c, h, 0.07f);
                }
            }

            int Near(Vector2 p)
            {
                int best = -1;
                float bd = 0.6f * 0.6f;
                for (int k = 0; k < open.Length; k++)
                {
                    if (!open[k]) continue;
                    float d = (At(k % nx, k / nx) - p).sqrMagnitude;
                    if (d < bd) { bd = d; best = k; }
                }

                return best;
            }

            int a = Near(from), b = Near(to);
            if (a < 0 || b < 0) return null;

            // the state is a cell and the direction one came from, so that turns can cost something
            var cost = new int[open.Length * 4];
            var back = new int[open.Length * 4];
            for (int k = 0; k < cost.Length; k++) { cost[k] = int.MaxValue; back[k] = -1; }
            const int Turn = 6;
            var rings = new List<Queue<int>>();   // cells by their cost: every step costs 1 or 1 + Turn
            void Put(int state, int c)
            {
                while (rings.Count <= c) rings.Add(new Queue<int>());
                rings[c].Enqueue(state);
            }

            for (int d = 0; d < 4; d++) { cost[a * 4 + d] = 0; Put(a * 4 + d, 0); }
            int end = -1;
            for (int c = 0; c < rings.Count && end < 0; c++)
            {
                while (rings[c].Count > 0)
                {
                    int state = rings[c].Dequeue();
                    if (cost[state] != c) continue;
                    int cell = state / 4, dir = state % 4;
                    if (cell == b) { end = state; break; }
                    int ci = cell % nx, cj = cell / nx;
                    for (int d = 0; d < 4; d++)
                    {
                        int ni = ci + (d == 0 ? 1 : d == 1 ? -1 : 0), nj = cj + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (ni < 0 || nj < 0 || ni >= nx || nj >= ny || !open[nj * nx + ni]) continue;
                        int next = (nj * nx + ni) * 4 + d, nc = c + 1 + (d == dir ? 0 : Turn);
                        if (nc >= cost[next]) continue;
                        cost[next] = nc;
                        back[next] = state;
                        Put(next, nc);
                    }
                }
            }

            if (end < 0) return null;
            var way = new List<Vector2>();
            way.Add(At(b % nx, b / nx));
            for (int s = end; back[s] >= 0; s = back[s])
                if (back[s] % 4 != s % 4 || back[back[s]] < 0) way.Add(At(back[s] / 4 % nx, back[s] / 4 / nx));   // a turn, or the start

            way.Reverse();

            // the ends lie on the grid: bring the first and the last straight part onto the line they continue
            if (way.Count >= 2)
            {
                bool x0 = Mathf.Abs(way[0].x - way[1].x) < 0.01f, x1 = Mathf.Abs(way[way.Count - 1].x - way[way.Count - 2].x) < 0.01f;
                var s0 = x0 ? new Vector2(from.x, way[1].y) : new Vector2(way[1].x, from.y);
                if (way.Count > 2 && !LineBlocked(s0, h, 0.02f)) { way[1] = s0; way.RemoveAt(0); }
                int n = way.Count;
                var s1 = x1 ? new Vector2(to.x, way[n - 2].y) : new Vector2(way[n - 2].x, to.y);
                if (n > 2 && !LineBlocked(s1, h, 0.02f)) { way[n - 2] = s1; way.RemoveAt(n - 1); }
            }

            return way;
        }

        void InfDraw(int net, float thickness, List<Vector3> pts, bool hot = false)
        {
            pts = InfDetour(pts);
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
            float top = InfTop(), Ceil = top - 0.2f, Low = top - 0.3f;   // cables run under the ceiling, whatever its height is
            const float Screed = 0.04f;                                   // heating pipes lie in the floor, not across the doorways
            var panel = _infra.Find(i => i.kind == "panel");
            int panelRoom = panel != null ? InfRoomOf(panel) : -1;
            var lampOfRoom = new Dictionary<int, InfraItem>();
            foreach (var it in _infra)
            {
                if (it.kind != "lamp") continue;
                int r = InfRoomOf(it);
                if (r >= 0 && !lampOfRoom.ContainsKey(r)) lampOfRoom[r] = it;
            }

            // where a room has many lamps the cable goes on from one to the next one that is nearest
            var lampBefore = new Dictionary<InfraItem, InfraItem>();
            foreach (var pair in lampOfRoom)
            {
                var lit = new List<InfraItem> { pair.Value };
                var left = _infra.FindAll(i => i.kind == "lamp" && i != pair.Value && InfRoomOf(i) == pair.Key);
                while (left.Count > 0)
                {
                    InfraItem from = null, to = null;
                    float least = float.MaxValue;
                    foreach (var a in lit)
                        foreach (var b in left)
                        {
                            float d = Vector2.Distance(InfP(a), InfP(b));
                            if (d < least) { least = d; from = a; to = b; }
                        }

                    lampBefore[to] = from;
                    lit.Add(to);
                    left.Remove(to);
                }
            }

            // where the cable of a point of a room comes from: the nearest lamp of that room, else the panel through the doors
            bool Feed(int r, Vector2 to, out Vector2 start, out List<(int door, int room)> chain)
            {
                start = Vector2.zero;
                chain = null;
                if (lampOfRoom.TryGetValue(r, out var lamp))
                {
                    start = InfP(lamp);
                    foreach (var it in lampBefore.Keys) if (InfRoomOf(it) == r && Vector2.Distance(InfP(it), to) < Vector2.Distance(start, to)) start = InfP(it);
                    return true;
                }


                if (panel == null) return false;
                chain = InfChain(panelRoom, r);
                start = InfP(panel);
                return chain != null;
            }

            foreach (var it in _infra)
            {
                var p = InfP(it);
                var n = InfN(it);
                switch (it.kind)
                {
                    case "socket": case "switch": case "lvpoint": case "panel": case "board": case "radiator": case "towel": case "vent": case "valve":
                    case "wriser": case "hriser": case "gasriser": case "cooker":
                    case "toilet": case "basin": case "bath": case "washer": case "sink": case "dishwasher":
                        if (InfWallFace(p, out var onWall, out var outOfWall)) { p = onWall; n = outOfWall; }   // fixed to the wall itself
                        break;
                }

                var along = new Vector2(-n.y, n.x);
                int room = InfRoomOf(it);
                switch (it.kind)
                {
                    case "panel":
                        WallBox(E, p, n, it.h, new Vector3(0.45f, 0.6f, 0.12f));
                        InfDraw(E, 0.035f, new List<Vector3> { V3(p, it.h + 0.3f), V3(p, Ceil) });
                        if (lampOfRoom.TryGetValue(room, out var panelLamp)) InfDraw(E, 0.035f, InfPoly(p, null, InfP(panelLamp), Ceil));
                        break;
                    case "lamp":
                        CeilingLamp(V3(p, InfLampH(it)));
                        if (panel == null || room < 0) break;
                        if (lampBefore.TryGetValue(it, out var before)) { InfDraw(E, 0.035f, InfPoly(InfP(before), null, p, Ceil)); break; }
                        if (room == panelRoom) break;   // drawn from the panel
                        var chain = InfChain(panelRoom, room);
                        if (chain == null || chain.Count == 0) break;
                        int parent = chain.Count >= 2 ? chain[chain.Count - 2].room : panelRoom;
                        var fromPos = lampOfRoom.TryGetValue(parent, out var pl) ? InfP(pl) : InfP(panel);
                        InfDraw(E, 0.035f, InfPoly(fromPos, chain.GetRange(chain.Count - 1, 1), p, Ceil));
                        break;
                    case "switch":
                    case "socket":
                        WallFitting(it.kind, E, V3(p, it.h), n, it.gang);
                        if (room >= 0 && Feed(room, p, out var start, out var ch))
                        {
                            var feed = InfPoly(start, ch, p, Ceil);
                            feed.Add(V3(p, it.h));
                            InfDraw(E, 0.02f, feed);
                        }

                        break;
                    case "wriser":
                        RiserPipe(W, p, n, -0.04f, top, ColdPipe, 0.05f);
                        RiserPipe(W, p, n, 0.04f, top, HotPipe, 0.05f);
                        break;
                    case "toilet": case "basin": case "bath": case "washer": case "sink": case "dishwasher":
                        {
                            // the bare wall: only the pipes that wait for the fixture (cold, hot, the drain)
                            switch (it.kind)
                            {
                                case "toilet":
                                    WallPipe(W, p, n, -0.2f, it.h, ColdPipe);
                                    WallPipe(W, p, n, 0f, 0.18f, DrainPipe, 0.11f, 0.08f);
                                    break;
                                case "basin":
                                case "sink":
                                    WallPipe(W, p, n, -0.075f, it.h, HotPipe);
                                    WallPipe(W, p, n, 0.075f, it.h, ColdPipe);
                                    WallPipe(W, p, n, 0f, 0.5f, DrainPipe, 0.05f, 0.07f);
                                    break;
                                case "bath":
                                    WallPipe(W, p, n, -0.075f, it.h, HotPipe);
                                    WallPipe(W, p, n, 0.075f, it.h, ColdPipe);
                                    break;
                                default:   // washing machine, dishwasher
                                    WallPipe(W, p, n, -0.1f, it.h, ColdPipe);
                                    WallPipe(W, p, n, 0.1f, 0.55f, DrainPipe, 0.05f, 0.07f);
                                    break;
                            }

                            var riser = InfNearest("wriser", it);
                            if (riser == null) break;
                            bool hot = it.kind == "basin" || it.kind == "bath" || it.kind == "sink";
                            int rr = InfRoomOf(riser);
                            foreach (float h in hot ? new[] { 0.2f, 0.4f } : new[] { 0.2f })
                            {
                                // along the walls when the elbow lies by a wall; to the other side of the room the pipe goes in the floor
                                var elbow = InfElbow(room, InfP(riser), p);
                                bool byWall = InfWallFace((InfP(riser) + elbow) * 0.5f, out _, out _) && InfWallFace((elbow + p) * 0.5f, out _, out _);
                                float run = byWall ? h : h > 0.3f ? 0.05f : 0.02f;
                                var pipe = rr == room
                                    ? new List<Vector3> { V3(InfP(riser), h), V3(InfP(riser), run), V3(elbow, run), V3(p, run), V3(p, h) }
                                    : InfPoly(InfP(riser), InfChain(rr, room), p, h);
                                InfDraw(W, 0.05f, pipe, h > 0.3f);
                            }

                            break;
                        }
                    case "hriser":
                        RiserPipe(H, p, n, -0.035f, top, HotPipe, 0.04f);
                        RiserPipe(H, p, n, 0.035f, top, new Color(0.75f, 0.35f, 0.3f), 0.04f);
                        break;
                    case "radiator":
                    case "towel":
                        if (it.kind == "radiator") Radiator(V3(p, it.h), n, along, it.w > 0.1f ? it.w : 1f);
                        else
                        {
                            WallPipe(H, p, n, -0.25f, it.h, HotPipe);
                            WallPipe(H, p, n, 0.25f, it.h, HotPipe);
                        }

                        var hs = InfNearest("hriser", it);
                        if (hs != null)
                        {
                            var pipe = InfPoly(InfP(hs), InfChain(InfRoomOf(hs), room), p, Screed);
                            pipe.Add(V3(p, Mathf.Max(Screed, it.h - 0.25f)));
                            InfDraw(H, 0.04f, pipe);
                        }

                        break;
                    case "vent":
                        {
                            var ventAxis = Quaternion.LookRotation(Dir3(n)) * Quaternion.Euler(90f, 0f, 0f);
                            Part(H, PrimitiveType.Cylinder, V3(p, it.h) + Dir3(n) * 0.012f, ventAxis, new Vector3(0.18f, 0.012f, 0.18f), false);   // a round grille
                            Part(H, PrimitiveType.Cylinder, V3(p, it.h) + Dir3(n) * 0.026f, ventAxis, new Vector3(0.12f, 0.004f, 0.12f), true);
                        }

                        InfDraw(H, 0.12f, new List<Vector3> { V3(p, it.h), V3(p, top - 0.06f) });
                        break;
                    case "valve":
                        break;   // the supply valves over the windows are not shown
                    case "cooker":
                        WallPipe(G, p, n, 0f, it.h, GasPipe, 0.022f, 0.09f);                           // the gas pipe with its tap, ready for the cooker
                        PartM(G, PrimitiveType.Cube, V3(p, it.h) + Dir3(n) * 0.045f, Quaternion.LookRotation(Dir3(n)), new Vector3(0.06f, 0.02f, 0.02f), PipeMaterial(GasPipe));
                        var gr = InfNearest("gasriser", it);
                        if (gr != null)
                        {
                            var rp = InfP(gr);
                            int grRoom = InfRoomOf(gr);
                            var pts = grRoom == room
                                ? new List<Vector3> { V3(rp, Low), V3(InfElbow(room, rp, p), Low), V3(p, Low), V3(p, it.h) }
                                : InfPoly(rp, InfChain(grRoom, room), p, Low);
                            if (grRoom != room) pts.Add(V3(p, it.h));
                            InfDraw(G, 0.05f, pts);
                        }

                        break;
                    case "gasriser":
                        RiserPipe(G, p, n, 0f, top, GasPipe, 0.045f);
                        PartM(G, PrimitiveType.Cube, V3(p, it.h) + Dir3(n) * 0.14f, Quaternion.LookRotation(Dir3(n)), new Vector3(0.25f, 0.3f, 0.16f), PipeMaterial(new Color(0.85f, 0.85f, 0.8f)));   // the meter
                        break;
                    case "board":
                        WallBox(L, p, n, it.h, new Vector3(0.35f, 0.4f, 0.1f));
                        InfDraw(L, 0.025f, new List<Vector3> { V3(p, it.h + 0.2f), V3(p, Low) });
                        break;
                    case "lvpoint":
                        WallFitting("lvpoint", L, V3(p, it.h), n);
                        var bd = InfNearest("board", it);
                        if (bd != null)
                        {
                            var feed = InfPoly(InfP(bd), InfChain(InfRoomOf(bd), room), p, Low);
                            feed.Add(V3(p, it.h));
                            InfDraw(L, 0.025f, feed);
                        }

                        break;
                }
            }
        }
    }
}
