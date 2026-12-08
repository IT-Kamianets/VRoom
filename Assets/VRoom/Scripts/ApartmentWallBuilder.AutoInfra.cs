using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Lays out all the technical networks by itself, from the plan: where the rooms are, what they are called, where the
    /// doors and windows are. The rules it follows (a simplified Ukrainian practice, DBN / PUE):
    /// electrical: the panel in the hall by the entrance door; a lamp in the middle of every room; a switch by the door on the
    /// side of the handle (for a bathroom: outside it); sockets about one per 6 m2, at least 4 in the kitchen, one in a
    /// bathroom, never closer than 0.5 m to a door or to the gas cooker.
    /// water: a riser in every wet room (kitchen, bathroom, WC), on the wall shared with another wet room; every point
    /// (bath, basin, toilet, washing machine, sink) is grouped around the riser; cold and hot pipes run along the walls.
    /// heating: a radiator under every window of a heated room (not on a balcony); the pipes run along the floor from the
    /// riser; a towel rail in the bathroom. ventilation: an exhaust grille in the kitchen and the bathrooms near the shaft,
    /// a supply valve above the windows of the living rooms. gas: only in the kitchen: the cooker away from the door and
    /// from the window, the meter and the tap on the riser, the pipe under the ceiling and never through other rooms.
    /// low voltage: the board next to the panel, cables to the living rooms and the kitchen.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        // the grid of rooms from ComputeRooms: which room every cell belongs to
        Vector2 _gLo;
        float _gCell;
        int _gNx, _gNy;
        int[] _gState;
        int[] _gFillRoom;

        int _infraMode;            // 0 = the ready layout of the 3A plan, 1 = automatic, 2 = none
        string _infraReport = "";

        public bool AutoInfraOn => _infraMode == 1;

        /// <summary>Lays every network out from the plan and shows them. Returns what was laid and what could not be.</summary>
        public string AutoInfrastructure()
        {
            if (!_closed || _gState == null || _rooms.Count == 0) return "Спочатку накресліть замкнений контур і стіни квартири.";
            _infraMode = 1;
            for (int i = 0; i < _utilities.Length; i++) _utilities[i] = true;
            DestroyNetworks();
            _infraReport = "";
            ApplyNetworks();
            Version++;
            return _infraReport.Length > 0 ? _infraReport : "Мережі прокладено.";
        }

        public void ClearInfrastructure()
        {
            _infraMode = 2;
            DestroyNetworks();
            ApplyNetworks();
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
            int nr = _rooms.Count;
            const int E = 0, W = 1, H = 2, G = 3, L = 4;
            const float Ceil = 2.5f;
            float NEG = float.NegativeInfinity;
            var warn = new List<string>();
            int nSockets = 0, nLamps = 0, nSwitches = 0, nRadiators = 0, nVents = 0, nWater = 0, nLow = 0;

            Vector3 V(Vector2 p, float h) => new Vector3(p.x, h, p.y);
            Vector2 Along(InfraSpot s) => new Vector2(-s.n.y, s.n.x);

            // ---- rooms, their kinds and the places along their walls
            var kind = new RoomKind[nr];
            for (int r = 0; r < nr; r++) kind[r] = KindOfRoom(_rooms[r].name);

            var spots = new List<InfraSpot>[nr];
            for (int r = 0; r < nr; r++) spots[r] = new List<InfraSpot>();
            for (int j = 0; j < _gNy; j++)
            {
                for (int i = 0; i < _gNx; i++)
                {
                    int s = _gState[j * _gNx + i];
                    if (s < 0) continue;
                    int r = _gFillRoom[s];
                    if (r < 0) continue;
                    var n = Vector2.zero;
                    for (int d = 0; d < 4; d++)
                    {
                        int ni = i + (d == 0 ? 1 : d == 1 ? -1 : 0), nj = j + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        bool wall = ni < 0 || nj < 0 || ni >= _gNx || nj >= _gNy || _gState[nj * _gNx + ni] < 0;
                        if (wall) n -= new Vector2(ni - i, nj - j);
                    }

                    if (n != Vector2.zero) spots[r].Add(new InfraSpot { p = _gLo + new Vector2((i + 0.5f) * _gCell, (j + 0.5f) * _gCell), n = n.normalized, corner = n.sqrMagnitude > 1.5f });
                }
            }

            // ---- doors and windows with the rooms on their sides
            var doors = new List<InfraDoor>();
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
                        doors.Add(d);
                    }
                }
            }

            var adj = new List<(int door, int room)>[nr];
            for (int r = 0; r < nr; r++) adj[r] = new List<(int door, int room)>();
            for (int di = 0; di < doors.Count; di++)
            {
                var d = doors[di];
                if (d.window || d.ra < 0 || d.rb < 0) continue;
                adj[d.ra].Add((di, d.rb));
                adj[d.rb].Add((di, d.ra));
            }

            // ---- helpers
            float DDoor(Vector2 p)
            {
                float m = 99f;
                foreach (var d in doors) if (!d.window) m = Mathf.Min(m, DistanceToSegment(p, d.a, d.b));
                return m;
            }

            float DWin(Vector2 p)
            {
                float m = 99f;
                foreach (var d in doors) if (d.window) m = Mathf.Min(m, DistanceToSegment(p, d.a, d.b));
                return m;
            }

            bool Free(Vector2 p, float door, float win) => DDoor(p) >= door && DWin(p) >= win;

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
                if (room < 0) return false;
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

            List<(int door, int room)> Chain(int from, int to)
            {
                if (from < 0 || to < 0) return null;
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
                    foreach (var e in adj[c])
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

            // a line along the plan from one point to another, through the doors of the chain (parallel to the wall, then across it)
            List<Vector3> Poly(Vector2 start, List<(int door, int room)> chain, Vector2 end, float h)
            {
                var pts = new List<Vector3> { V(start, h) };
                var cur = start;
                if (chain != null)
                {
                    foreach (var step in chain)
                    {
                        var d = doors[step.door];
                        bool alongX = Mathf.Abs(d.dir.x) >= Mathf.Abs(d.dir.y);
                        var elbow = alongX ? new Vector2(d.mid.x, cur.y) : new Vector2(cur.x, d.mid.y);
                        pts.Add(V(elbow, h));
                        pts.Add(V(d.mid, h));
                        var side = RoomAtPoint(d.mid + d.n * 0.45f) == step.room ? d.n : -d.n;
                        cur = d.mid + side * 0.45f;
                        pts.Add(V(cur, h));
                    }
                }

                pts.Add(V(new Vector2(end.x, cur.y), h));
                pts.Add(V(end, h));
                return pts;
            }

            void Draw(int net, float thickness, List<Vector3> pts, bool hot = false)
            {
                var args = new List<object>();
                foreach (var p in pts) args.Add(p);
                if (hot) args.Add(HotColor);
                Line(net, thickness, args.ToArray());
            }

            // along the walls: the corner of two walls that lies nearer to the wall places than the opposite one
            Vector2 Elbow(int room, Vector2 a, Vector2 b)
            {
                var e1 = new Vector2(b.x, a.y);
                var e2 = new Vector2(a.x, b.y);
                float d1 = 99f, d2 = 99f;
                foreach (var s in spots[room])
                {
                    d1 = Mathf.Min(d1, Vector2.Distance(s.p, e1));
                    d2 = Mathf.Min(d2, Vector2.Distance(s.p, e2));
                }

                return d1 <= d2 ? e1 : e2;
            }

            List<Vector3> Pipe(int room, Vector2 a, Vector2 b, float h) => new List<Vector3> { V(a, h), V(Elbow(room, a, b), h), V(b, h) };

            // ---- the entrance and the electrical panel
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

                warn.Add("Вхідних дверей не знайдено: щит поставлено в «" + (panelRoom >= 0 ? NameOf(panelRoom) : "—") + "».");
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

                if (!Pick(k, out var cooker, s => !Free(s.p, 0.8f, 0.6f) || s.corner ? NEG : Mathf.Min(DDoor(s.p), 3f) + Mathf.Min(DWin(s.p), 3f)))
                {
                    warn.Add("Для плити на кухні «" + NameOf(k) + "» немає вільної стіни: газ не прокладено.");
                    continue;
                }

                var cookerSpot = cooker;
                Pick(k, out var riser, s => !Free(s.p, 0.5f, 0.3f) ? NEG : -Mathf.Abs(Vector2.Distance(s.p, cookerSpot.p) - 1.2f));
                OBox(G, V(cooker.p + cooker.n * 0.25f, 0.9f), new Vector3(0.5f, 0.05f, 0.5f), Along(cooker));   // the hob
                Draw(G, 0.05f, new List<Vector3> { V(riser.p, 0.1f), V(riser.p, 2.2f) });                          // the riser
                Draw(G, 0.05f, new List<Vector3> { V(riser.p, 2.2f), V(Elbow(k, riser.p, cooker.p), 2.2f), V(cooker.p, 2.2f), V(cooker.p, 0.55f) });
                Box(G, V(riser.p, 1.7f), new Vector3(0.25f, 0.3f, 0.2f));                                           // the meter
                Box(G, V(cooker.p, 0.45f), new Vector3(0.1f, 0.1f, 0.1f));                                          // the tap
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
                    if (!Free(s.p, 0.7f, 0.6f)) return NEG;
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
                OBox(W, V(rs.p, 1.3f), new Vector3(0.22f, 2.6f, 0.22f), Along(rs));
                nWater++;

                var riserSpot = rs;
                string name = (_rooms[room].name ?? "").ToLowerInvariant();
                if (kind[room] == RoomKind.Bath)
                {
                    bool toilet = name.Contains("санвуз") || name.Contains("туалет") || name.Contains("wc");
                    bool bath = name.Contains("ван") || name.Contains("душ") || name.Contains("санвуз");
                    bool washer = name.Contains("ван");
                    var fixtures = new List<(string what, bool hot, Vector3 size, float h)>();
                    if (toilet) fixtures.Add(("toilet", false, new Vector3(0.35f, 0.4f, 0.35f), 0.2f));
                    fixtures.Add(("basin", true, new Vector3(0.5f, 0.2f, 0.45f), 0.85f));
                    if (bath) fixtures.Add(("bath", true, name.Contains("ван") ? new Vector3(0.6f, 0.45f, 1.2f) : new Vector3(0.8f, 1.0f, 0.8f), name.Contains("ван") ? 0.25f : 0.5f));
                    if (washer) fixtures.Add(("washer", false, new Vector3(0.55f, 0.85f, 0.55f), 0.43f));
                    foreach (var f in fixtures)
                    {
                        if (!Pick(room, out var fs, s => !Free(s.p, 0.6f, 0f) || DUsed(room, s.p) < 0.8f ? NEG : -Vector2.Distance(s.p, riserSpot.p)))
                        {
                            warn.Add("У «" + NameOf(room) + "» не вистачило місця для «" + f.what + "».");
                            continue;
                        }

                        used[room].Add(fs.p);
                        OBox(W, V(fs.p + fs.n * (f.size.x * 0.5f - 0.05f), f.h), f.size, Along(fs));
                        Draw(W, 0.05f, Pipe(room, riserSpot.p, fs.p, 0.2f));
                        if (f.hot) Draw(W, 0.05f, Pipe(room, riserSpot.p, fs.p, 0.4f), true);
                    }
                }
                else
                {
                    // kitchen: the sink (best under the window, away from the cooker) and the dishwasher next to it
                    var cookerPoints = gasAvoid;
                    if (Pick(room, out var sink, s =>
                    {
                        if (!Free(s.p, 0.7f, 0f) || DUsed(room, s.p) < 1.0f) return NEG;
                        foreach (var g in cookerPoints) if (Vector2.Distance(s.p, g) < 1.0f) return NEG;
                        return -Vector2.Distance(s.p, riserSpot.p) - 0.5f * Mathf.Min(DWin(s.p), 3f);
                    }))
                    {
                        used[room].Add(sink.p);
                        OBox(W, V(sink.p + sink.n * 0.25f, 0.88f), new Vector3(0.5f, 0.1f, 0.6f), Along(sink));
                        Draw(W, 0.05f, Pipe(room, riserSpot.p, sink.p, 0.2f));
                        Draw(W, 0.05f, Pipe(room, riserSpot.p, sink.p, 0.4f), true);
                        var sinkSpot = sink;
                        if (Pick(room, out var dish, s => !Free(s.p, 0.6f, 0f) || Vector2.Distance(s.p, sinkSpot.p) < 0.6f || Vector2.Distance(s.p, sinkSpot.p) > 1.4f || DUsed(room, s.p) < 0.5f ? NEG : -Vector2.Distance(s.p, sinkSpot.p)))
                        {
                            used[room].Add(dish.p);
                            OBox(W, V(dish.p + dish.n * 0.25f, 0.4f), new Vector3(0.5f, 0.8f, 0.5f), Along(dish));
                            Draw(W, 0.05f, Pipe(room, sink.p, dish.p, 0.2f));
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
                hasPanel = Pick(panelRoom, out panel, s => !Free(s.p, 0.45f, 0.5f) ? NEG : -Vector2.Distance(s.p, entrancePoint));
            }

            if (!hasPanel) warn.Add("Для електрощита немає місця.");
            else
            {
                used[panelRoom].Add(panel.p);
                OBox(E, V(panel.p, 1.6f), new Vector3(0.12f, 0.6f, 0.45f), Along(panel));
                Draw(E, 0.035f, new List<Vector3> { V(panel.p, 1.9f), V(panel.p, Ceil) });
                Draw(E, 0.035f, Poly(panel.p, null, lamp[panelRoom], Ceil));

                // ceiling lines from room to room through the doors
                for (int r = 0; r < nr; r++)
                {
                    if (r == panelRoom) continue;
                    var chain = Chain(panelRoom, r);
                    if (chain == null || chain.Count == 0) { warn.Add("До «" + NameOf(r) + "» немає дверей: лінію не прокладено."); continue; }
                    int parent = chain.Count >= 2 ? chain[chain.Count - 2].room : panelRoom;
                    Draw(E, 0.035f, Poly(lamp[parent], chain.GetRange(chain.Count - 1, 1), lamp[r], Ceil));
                }

                for (int r = 0; r < nr; r++)
                {
                    int room = r;
                    // the lamp
                    Box(E, V(lamp[r], 2.62f), new Vector3(0.3f, 0.06f, 0.3f));
                    nLamps++;

                    // the switch: by the door (for a bathroom: outside it)
                    var toPanel = Chain(r, panelRoom);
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
                        if (Pick(swRoom, out var sw, s => !Free(s.p, 0.25f, 0.3f) ? NEG : -Vector2.Distance(s.p, dm)))
                        {
                            var feed = Poly(lamp[r], swRoom == r ? null : toPanel.GetRange(0, 1), sw.p, Ceil);
                            feed.Add(V(sw.p, 0.9f));
                            Draw(E, 0.025f, feed);
                            Box(E, V(sw.p, 0.9f), new Vector3(0.08f, 0.08f, 0.08f));
                            used[swRoom].Add(sw.p);
                            nSwitches++;
                        }
                    }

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
                            if (!Free(s.p, 0.5f, 0.3f)) return NEG;
                            foreach (var g in gasAvoid) if (Vector2.Distance(s.p, g) < 0.5f) return NEG;
                            return Mathf.Min(DUsed(room, s.p), 2.5f);
                        })) break;
                        used[room].Add(so.p);
                        var feed = Poly(lamp[room], null, so.p, Ceil);
                        feed.Add(V(so.p, height));
                        Draw(E, 0.02f, feed);
                        OBox(E, V(so.p, height), new Vector3(0.05f, 0.1f, 0.1f), Along(so));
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
                if (Pick(r, out heat, s => !Free(s.p, 0.5f, 0.3f) || DUsed(r, s.p) < 0.4f ? NEG : -Mathf.Abs(Vector2.Distance(s.p, wrSpot.p) - 0.7f))) { heatRoom = r; break; }
            }

            if (heatRoom < 0 && panelRoom >= 0 && hasPanel)
            {
                var panelSpot = panel;
                if (Pick(panelRoom, out heat, s => !Free(s.p, 0.5f, 0.3f) || Vector2.Distance(s.p, panelSpot.p) < 1f || DUsed(panelRoom, s.p) < 0.5f ? NEG : -Vector2.Distance(s.p, panelSpot.p))) heatRoom = panelRoom;
            }

            if (heatRoom >= 0)
            {
                used[heatRoom].Add(heat.p);
                OBox(H, V(heat.p, 1.3f), new Vector3(0.2f, 2.6f, 0.2f), Along(heat));
                foreach (var d in doors)
                {
                    if (!d.window || (d.ra >= 0) == (d.rb >= 0)) continue;
                    int r = d.ra >= 0 ? d.ra : d.rb;
                    if (kind[r] == RoomKind.Balcony) continue;
                    var inward = d.ra >= 0 ? d.n : -d.n;
                    var c = d.mid + inward * 0.14f;
                    float width = Mathf.Clamp(d.width * 0.75f, 0.6f, 1.6f);
                    OBox(H, V(c, 0.4f), new Vector3(0.1f, 0.5f, width), d.dir);
                    var chain = Chain(heatRoom, r);
                    if (chain == null) continue;
                    var pts = Poly(heat.p, chain, c, 0.15f);
                    Draw(H, 0.04f, pts);
                    nRadiators++;
                    if (kind[r] == RoomKind.Room)
                    {
                        OBox(H, V(d.mid + inward * 0.1f, 2.4f), new Vector3(0.1f, 0.05f, 0.25f), d.dir);   // supply valve above the window
                        nVents++;
                    }
                }

                if (kind[heatRoom] == RoomKind.Bath)
                {
                    var heatSpot = heat;
                    if (Pick(heatRoom, out var rail, s => !Free(s.p, 0.5f, 0f) || DUsed(heatRoom, s.p) < 0.6f ? NEG : -Vector2.Distance(s.p, heatSpot.p)))
                    {
                        used[heatRoom].Add(rail.p);
                        OBox(H, V(rail.p, 1.0f), new Vector3(0.06f, 0.8f, 0.5f), Along(rail));   // the towel rail
                        Draw(H, 0.04f, Pipe(heatRoom, heat.p, rail.p, 0.15f));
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
                if (!Pick(room, out var vent, s => !Free(s.p, 0.5f, 0.4f) || DUsed(room, s.p) < 0.3f ? NEG : -Vector2.Distance(s.p, near))) continue;
                used[room].Add(vent.p);
                OBox(H, V(vent.p, 2.35f), new Vector3(0.1f, 0.2f, 0.3f), Along(vent));
                Draw(H, 0.12f, new List<Vector3> { V(vent.p, 2.35f), V(vent.p, 2.8f) });
                nVents++;
            }

            // ============================================================ low voltage: the board by the panel, cables to the living rooms and the kitchen
            if (hasPanel)
            {
                var panelSpot = panel;
                if (Pick(panelRoom, out var board, s => !Free(s.p, 0.35f, 0.5f) || Vector2.Distance(s.p, panelSpot.p) < 0.5f ? NEG : -Vector2.Distance(s.p, panelSpot.p)))
                {
                    used[panelRoom].Add(board.p);
                    OBox(L, V(board.p, 1.6f), new Vector3(0.1f, 0.4f, 0.35f), Along(board));
                    Draw(L, 0.025f, new List<Vector3> { V(board.p, 1.8f), V(board.p, 2.4f) });
                    for (int r = 0; r < nr; r++)
                    {
                        if (kind[r] != RoomKind.Room && kind[r] != RoomKind.Kitchen) continue;
                        int room = r;
                        if (!Pick(room, out var t, s => !Free(s.p, 0.5f, 0.4f) ? NEG : DDoor(s.p) + 0.2f * Mathf.Min(DUsed(room, s.p), 2f))) continue;
                        var chain = Chain(panelRoom, r);
                        if (chain == null) continue;
                        float h = kind[r] == RoomKind.Kitchen ? 1.5f : 0.4f;
                        var pts = Poly(board.p, chain, t.p, 2.4f);
                        pts.Add(V(t.p, h));
                        Draw(L, 0.025f, pts);
                        OBox(L, V(t.p, h), new Vector3(0.05f, 0.1f, 0.1f), Along(t));
                        used[r].Add(t.p);
                        nLow++;
                    }
                }
            }

            foreach (var r in _hotRenderers) if (r != null) r.sharedMaterial = HotMaterial(HotColor);
            _hotRenderers.Clear();

            var sb = new System.Text.StringBuilder();
            sb.Append("Прокладено за правилами: ")
              .Append(nSockets).Append(" розеток, ").Append(nLamps).Append(" світильників, ").Append(nSwitches).Append(" вимикачів; ")
              .Append(nWater).Append(" водяних стояків; ").Append(nRadiators).Append(" радіаторів, ").Append(nVents).Append(" вентиляційних точок; ")
              .Append(nLow).Append(" слабкострумових точок.");
            foreach (var w in warn) sb.Append(' ').Append(w);
            _infraReport = sb.ToString();
        }

        string NameOf(int room) => _rooms[room].name.Length > 0 ? _rooms[room].name : "Кімната " + (room + 1);
    }
}
