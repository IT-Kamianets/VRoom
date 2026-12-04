using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Rooms and drawing help for the interior walls.
    /// Rooms: the closed contour and the interior walls cut the apartment into areas; every area is found on a small grid
    /// (flood fill between the walls) and can be named: kitchen, bedroom and so on. A name belongs to a point of the plan,
    /// so it follows the room when the walls around it move. Doorways do not join rooms, only walls do.
    /// Drawing help: the end of a new wall is drawn to corners, to the ends of other walls and onto walls, and a line that
    /// is nearly horizontal or vertical becomes exactly so.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        [System.Serializable] struct RoomLabel { public float x, z; public string name; }

        class Room
        {
            public Vector2 point;                 // where the name is written (inside the room)
            public float area;                    // square metres
            public string name = "";
            public readonly List<int> labels = new List<int>();   // indexes in _roomLabels that lie in this room
        }

        List<RoomLabel> _roomLabels = new List<RoomLabel>();
        readonly List<Room> _rooms = new List<Room>();
        int _roomMenu = -1;      // the room whose naming window is open
        bool _roomWatch;         // a wall was just drawn: if it made a new room, ask for its name
        int _drawEndKind;        // what the end of the wall being drawn snapped to (0 grid, 1 corner, 2 wall)

        // ---------------------------------------------------------------- the public face

        public int RoomCount => _rooms.Count;
        public bool RoomMenuOpen => _roomMenu >= 0 && _roomMenu < _rooms.Count && _plan2D && _closed;
        public int RoomMenuIndex => _roomMenu;
        public string RoomName(int i) => i >= 0 && i < _rooms.Count ? _rooms[i].name : "";
        public float RoomArea(int i) => i >= 0 && i < _rooms.Count ? _rooms[i].area : 0f;

        public string RoomTitle(int i)
        {
            if (i < 0 || i >= _rooms.Count) return "";
            var r = _rooms[i];
            string area = r.area.ToString("0.0", CultureInfo.InvariantCulture) + " м²";
            return r.name.Length > 0 ? r.name + " · " + area : "Кімната " + (i + 1) + " · " + area + " · назвати";
        }

        /// <summary>Changes when the rooms, their names or their sizes change (the panels are rebuilt then).</summary>
        public string RoomSignature
        {
            get
            {
                var sb = new System.Text.StringBuilder();
                foreach (var r in _rooms) sb.Append(r.name).Append(':').Append(Mathf.RoundToInt(r.area * 10f)).Append(';');
                return sb.ToString();
            }
        }

        public void OpenRoomMenu(int i)
        {
            if (i < 0 || i >= _rooms.Count) return;
            _roomMenu = i;
            Version++;
        }

        public void CloseRoomMenu()
        {
            _roomMenu = -1;
            Version++;
        }

        /// <summary>Gives the room whose window is open this name (empty: removes the name) and closes the window.</summary>
        public void UiNameRoom(string name)
        {
            if (_roomMenu < 0 || _roomMenu >= _rooms.Count) return;
            name = (name ?? "").Trim();
            if (name.Length > 24) name = name.Substring(0, 24);
            var room = _rooms[_roomMenu];
            PushUndo();
            var sorted = new List<int>(room.labels);
            sorted.Sort();
            for (int k = sorted.Count - 1; k >= 0; k--) _roomLabels.RemoveAt(sorted[k]);
            if (name.Length > 0) _roomLabels.Add(new RoomLabel { x = room.point.x, z = room.point.y, name = name });
            _roomMenu = -1;
            ComputeRooms();
            Save();
            _error = false;
            _message = name.Length > 0 ? "Кімнату названо: " + name + "." : "Назву кімнати прибрано.";
            Version++;
        }

        // ---------------------------------------------------------------- finding the rooms

        // Called after every rebuild of the walls.
        void ComputeRooms()
        {
            int before = _rooms.Count;
            _rooms.Clear();
            if (!_closed || _walls.Count < 3)
            {
                _roomMenu = -1;
                _roomWatch = false;
                return;
            }

            var pts = Points();
            var poly = pts.GetRange(0, pts.Count - 1);
            var lo = poly[0];
            var hi = poly[0];
            foreach (var p in poly) { lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
            float cell = Mathf.Max(0.1f, Mathf.Max(hi.x - lo.x, hi.y - lo.y) / 300f);
            int nx = Mathf.CeilToInt((hi.x - lo.x) / cell) + 1;
            int ny = Mathf.CeilToInt((hi.y - lo.y) / cell) + 1;
            float margin = cell * 0.55f;

            // state: -2 outside the apartment, -1 wall, >= 0 free (room number once filled)
            var state = new int[nx * ny];
            for (int j = 0; j < ny; j++)
            {
                for (int i = 0; i < nx; i++)
                {
                    var c = lo + new Vector2((i + 0.5f) * cell, (j + 0.5f) * cell);
                    state[j * nx + i] = InsidePolygon(c, poly) ? int.MinValue : -2;   // MinValue: free, not filled yet
                }
            }

            void Block(Vector2 a, Vector2 b, float half)
            {
                float r = half + margin;
                int i0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - r - lo.x) / cell));
                int i1 = Mathf.Min(nx - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x) + r - lo.x) / cell));
                int j0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.y, b.y) - r - lo.y) / cell));
                int j1 = Mathf.Min(ny - 1, Mathf.CeilToInt((Mathf.Max(a.y, b.y) + r - lo.y) / cell));
                for (int j = j0; j <= j1; j++)
                {
                    for (int i = i0; i <= i1; i++)
                    {
                        if (state[j * nx + i] == -2) continue;
                        var c = lo + new Vector2((i + 0.5f) * cell, (j + 0.5f) * cell);
                        if (DistanceToSegment(c, a, b) < r) state[j * nx + i] = -1;
                    }
                }
            }

            for (int i = 0; i + 1 < pts.Count; i++) Block(pts[i], pts[i + 1], thickness * 0.5f);
            foreach (var w in _inner)
            {
                if (new Vector2(w.x2 - w.x1, w.z2 - w.z1).sqrMagnitude < 1e-6f) continue;
                InnerEnds(w, out var a, out var b);
                Block(a, b, Mathf.Max(w.thickness, 0.05f) * 0.5f);
            }

            // flood fill: every connected free area is a room
            var roomOf = new Dictionary<int, int>();   // fill number -> index in _rooms
            var stack = new Stack<int>();
            int fill = 0;
            var sumX = new List<double>();
            var sumY = new List<double>();
            var cells = new List<int>();
            var edges = new List<int>();
            var members = new List<List<int>>();
            for (int start = 0; start < state.Length; start++)
            {
                if (state[start] != int.MinValue) continue;
                var list = new List<int>();
                double sx = 0, sy = 0;
                int edgeCount = 0;
                state[start] = fill;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int cur = stack.Pop();
                    list.Add(cur);
                    int ci = cur % nx, cj = cur / nx;
                    sx += ci;
                    sy += cj;
                    for (int d = 0; d < 4; d++)
                    {
                        int ni = ci + (d == 0 ? 1 : d == 1 ? -1 : 0), nj = cj + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (ni < 0 || nj < 0 || ni >= nx || nj >= ny) { edgeCount++; continue; }
                        int s = state[nj * nx + ni];
                        if (s == int.MinValue) { state[nj * nx + ni] = fill; stack.Push(nj * nx + ni); }
                        else if (s != fill) edgeCount++;
                    }
                }

                sumX.Add(sx);
                sumY.Add(sy);
                cells.Add(list.Count);
                edges.Add(edgeCount);
                members.Add(list);
                fill++;
            }

            for (int f = 0; f < fill; f++)
            {
                float area = cells[f] * cell * cell + edges[f] * cell * margin;
                if (area < 0.7f) continue;
                // the written name goes to the free cell nearest to the middle of the room
                double cx = sumX[f] / cells[f], cy = sumY[f] / cells[f];
                int best = members[f][0];
                double bestD = double.MaxValue;
                foreach (int m in members[f])
                {
                    double dx = m % nx - cx, dy = m / nx - cy;
                    double dd = dx * dx + dy * dy;
                    if (dd < bestD) { bestD = dd; best = m; }
                }

                roomOf[f] = _rooms.Count;
                _rooms.Add(new Room { area = area, point = lo + new Vector2((best % nx + 0.5f) * cell, (best / nx + 0.5f) * cell) });
            }

            // names: a name belongs to the room that holds its point (the first name wins when two meet in one room)
            for (int k = 0; k < _roomLabels.Count; k++)
            {
                var l = _roomLabels[k];
                int i = Mathf.FloorToInt((l.x - lo.x) / cell), j = Mathf.FloorToInt((l.z - lo.y) / cell);
                if (i < 0 || j < 0 || i >= nx || j >= ny) continue;
                int s = state[j * nx + i];
                if (s < 0 || !roomOf.TryGetValue(s, out int ri)) continue;
                _rooms[ri].labels.Add(k);
                if (_rooms[ri].name.Length == 0) _rooms[ri].name = l.name;
            }

            // a wall has just closed a new room: ask for its name (the smallest room still without one)
            if (_roomWatch)
            {
                _roomWatch = false;
                if (before > 0 && _rooms.Count > before)
                {
                    int pick = -1;
                    for (int k = 0; k < _rooms.Count; k++)
                    {
                        if (_rooms[k].name.Length == 0 && (pick < 0 || _rooms[k].area < _rooms[pick].area)) pick = k;
                    }

                    _roomMenu = pick;
                    return;
                }
            }

            if (_roomMenu >= _rooms.Count) _roomMenu = -1;
        }

        // ---------------------------------------------------------------- the plan: names on the rooms

        Rect RoomChip(Camera cam, int i, float s)
        {
            var r = _rooms[i];
            var p = WorldToGui(cam, r.point);
            if (r.name.Length == 0) return new Rect(p.x - 95f * s, p.y - 17f * s, 190f * s, 34f * s);
            float w = Mathf.Max(120f, r.name.Length * 14f + 36f) * s;
            return new Rect(p.x - w * 0.5f, p.y - 28f * s, w, 56f * s);
        }

        void DrawRoomsRepaint(Camera cam, float s, bool overWindow)
        {
            if (!_closed) return;
            var mouse = Event.current.mousePosition;
            bool quiet = _drawInner || _openTool > 0;   // while a wall or a door is being placed the names stay out of the way
            int savedSize = _planLabel.fontSize;
            for (int i = 0; i < _rooms.Count; i++)
            {
                var rect = RoomChip(cam, i, s);
                bool hover = !overWindow && !quiet && rect.Contains(mouse);
                var r = _rooms[i];
                if (r.name.Length == 0)
                {
                    Box(rect, hover ? new Color(0.66f, 0.50f, 1f, 0.95f) : new Color(0.58f, 0.40f, 0.96f, quiet ? 0.45f : 0.85f));
                    GUI.color = Color.white;
                    _planLabel.fontSize = Mathf.RoundToInt(15f * s);
                    GUI.Label(rect, "+ Назвати кімнату", _planLabel);
                }
                else
                {
                    Box(rect, hover ? new Color(0.16f, 0.18f, 0.32f, 0.92f) : new Color(0.05f, 0.07f, 0.13f, quiet ? 0.45f : 0.72f));
                    GUI.color = Color.white;
                    _planLabel.fontSize = Mathf.RoundToInt(19f * s);
                    GUI.Label(new Rect(rect.x, rect.y + 2f * s, rect.width, rect.height * 0.55f), r.name, _planLabel);
                    GUI.color = new Color(0.82f, 0.86f, 1f);
                    _planLabel.fontSize = Mathf.RoundToInt(14f * s);
                    GUI.Label(new Rect(rect.x, rect.y + rect.height * 0.52f, rect.width, rect.height * 0.42f), r.area.ToString("0.0", CultureInfo.InvariantCulture) + " м²", _planLabel);
                }
            }

            _planLabel.fontSize = savedSize;
            GUI.color = Color.white;
        }

        // A click on a room's name opens its window.
        bool HandleRoomEvents(Camera cam, float s, Event e, bool overWindow)
        {
            if (!_closed || overWindow || e.type != EventType.MouseDown || e.button != 0) return false;
            if (_drawInner || _openTool > 0 || _drawStart.HasValue || _dragInnerIndex >= 0 || _dragCorner >= 0 || _editKind != 0) return false;
            for (int i = 0; i < _rooms.Count; i++)
            {
                if (!RoomChip(cam, i, s).Contains(e.mousePosition)) continue;
                _roomMenu = i;
                _selInner = -1;
                _selected = -1;
                Version++;
                e.Use();
                return true;
            }

            return false;
        }

        // ---------------------------------------------------------------- drawing help: where a wall end lands

        /// <summary>
        /// The point a wall end lands on. From the mouse position: a nearly horizontal or vertical line from the start
        /// becomes exact; then the point is drawn to a corner or the end of a wall, or onto a wall; otherwise it goes to the 5 cm grid.
        /// kind: 0 grid, 1 corner or wall end, 2 on a wall.
        /// </summary>
        Vector2 SnapWallPoint(Camera cam, Vector2 raw, Vector2? origin, int skipInner, out int kind)
        {
            kind = 0;
            float tol = 14f * (cam.orthographicSize * 2f / Screen.height);   // 14 screen pixels, in metres
            Vector2 p = raw;
            Vector2? axis = null;
            if (origin.HasValue)
            {
                var d = raw - origin.Value;
                if (d.magnitude > 0.05f)
                {
                    float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
                    float q = Mathf.Round(ang / 90f) * 90f;
                    if (Mathf.Abs(Mathf.DeltaAngle(ang, q)) < 7f)
                    {
                        int quarter = ((Mathf.RoundToInt(q / 90f) % 4) + 4) % 4;
                        var dir = quarter == 0 ? Vector2.right : quarter == 1 ? Vector2.up : quarter == 2 ? Vector2.left : Vector2.down;
                        axis = dir;
                        p = origin.Value + dir * (Mathf.Round(Vector2.Dot(d, dir) / SnapStep) * SnapStep);
                    }
                }
            }

            if (!axis.HasValue) p = SnapPoint(p);

            // corners of the contour and ends of interior walls
            var pts = Points();
            var segs = new List<Vector2[]>();
            var verts = new List<Vector2>();
            for (int i = 0; i + 1 < pts.Count; i++) { segs.Add(new[] { pts[i], pts[i + 1] }); verts.Add(pts[i]); }
            for (int i = 0; i < _inner.Count; i++)
            {
                if (i == skipInner) continue;
                var a = new Vector2(_inner[i].x1, _inner[i].z1);
                var b = new Vector2(_inner[i].x2, _inner[i].z2);
                segs.Add(new[] { a, b });
                verts.Add(a);
                verts.Add(b);
            }

            float bestV = tol;
            Vector2? vertex = null;
            foreach (var v in verts)
            {
                if (origin.HasValue && Vector2.Distance(v, origin.Value) < 0.05f) continue;
                float dist = Vector2.Distance(v, p);
                if (axis.HasValue)
                {
                    var rel = v - origin.Value;
                    float off = Mathf.Abs(rel.x * axis.Value.y - rel.y * axis.Value.x);   // how far the corner is from the straight line
                    if (off > tol) continue;
                    dist = Mathf.Max(dist, 0f);
                }

                if (dist < bestV) { bestV = dist; vertex = v; }
            }

            if (vertex.HasValue) { kind = 1; return vertex.Value; }

            float bestS = tol;
            Vector2? onWall = null;
            foreach (var sg in segs)
            {
                Vector2 hit;
                if (axis.HasValue)
                {
                    // where the straight line from the start meets this wall
                    var e = sg[1] - sg[0];
                    float denom = axis.Value.x * e.y - axis.Value.y * e.x;
                    if (Mathf.Abs(denom) < 1e-4f) continue;
                    var dd = sg[0] - origin.Value;
                    float t = (dd.x * e.y - dd.y * e.x) / denom;    // along the line
                    float u = (dd.x * axis.Value.y - dd.y * axis.Value.x) / denom;   // along the wall
                    if (u < 0f || u > 1f || t < 0.05f) continue;
                    hit = origin.Value + axis.Value * t;
                }
                else
                {
                    var ab = sg[1] - sg[0];
                    float len2 = ab.sqrMagnitude;
                    float t = len2 < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - sg[0], ab) / len2);
                    hit = sg[0] + ab * t;
                }

                float dist = Vector2.Distance(hit, p);
                if (dist < bestS) { bestS = dist; onWall = hit; }
            }

            if (onWall.HasValue) { kind = 2; return onWall.Value; }
            return p;
        }

        // The marker that shows where the wall will start or end.
        void DrawSnapMarker(Camera cam, float s, bool overWindow)
        {
            if (!_drawInner) return;
            Vector2 world;
            int kind;
            if (_drawStart.HasValue) { world = _drawEnd; kind = _drawEndKind; }
            else
            {
                if (overWindow) return;
                world = SnapWallPoint(cam, GuiToWorld(cam, Event.current.mousePosition), null, -1, out kind);
            }

            var g = WorldToGui(cam, world);
            float size = (kind == 0 ? 9f : 20f) * s;
            var color = kind == 0 ? new Color(1f, 1f, 1f, 0.9f) : new Color(0.35f, 0.95f, 0.55f, 0.95f);
            Box(new Rect(g.x - size * 0.5f, g.y - size * 0.5f, size, size), color);
            if (kind != 0) Box(new Rect(g.x - size * 0.5f + 4f * s, g.y - size * 0.5f + 4f * s, size - 8f * s, size - 8f * s), new Color(0.05f, 0.07f, 0.13f, 0.9f));
        }
    }
}
