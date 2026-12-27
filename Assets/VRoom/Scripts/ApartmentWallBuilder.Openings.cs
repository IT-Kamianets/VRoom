using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Doors and windows in walls (exterior and interior). In the 2D plan the "Двері" / "Вікно" tool puts an opening
    /// where the mouse points on a wall; an opening can be selected, resized, moved along the wall and deleted. In 3D a
    /// wall is built from boxes around its openings (a door is an empty passage with an open leaf, a window has a sill,
    /// a lintel, a frame and glass), and walking goes through the doors.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        /// <summary>pos = centre of the opening along the wall from the wall's start, sill = height of the bottom edge.</summary>
        [System.Serializable] struct Opening { public float pos, width, sill, height; public bool window; public bool closed, hingeEnd, swingBack; public string style; }   // a door: closed or open, hinge at the end of the opening, swings to the other side of the wall, its look (DoorCatalog)

        const float DoorWidth = 0.9f, DoorHeight = 2.1f;
        const float WindowWidth = 1.2f, WindowSill = 0.9f, WindowHeight = 1.4f;

        // what the next opening will be: door width, door height, window width, window sill, window height (as typed)
        readonly string[] _place = { "0.9", "2.1", "1.2", "0.9", "1.4" };

        int _openTool;                     // 0 = none, 1 = door, 2 = window
        bool _placeHingeEnd, _placeSwingBack;   // how the next door is hung: hinge side and the side it swings to
        bool _selOp;                       // an opening is selected
        int _selOpKind, _selOpWall, _selOpIdx;   // wall kind (1 exterior, 2 interior), its index, index of the opening in it
        string _opW = "", _opPos = "", _opSill = "", _opH = "";

        static readonly Color DoorColor = new Color(1f, 0.62f, 0.22f);
        static readonly Color WindowColor = new Color(0.35f, 0.85f, 1f);

        // ---------------------------------------------------------------- reading and writing the openings of a wall

        static Opening[] OpsOrEmpty(Opening[] a) => a ?? System.Array.Empty<Opening>();

        int WallTotal(int kind) => kind == 2 ? _inner.Count : _walls.Count;

        Opening[] OpsOf(int kind, int i) => OpsOrEmpty(kind == 2 ? _inner[i].openings : _walls[i].openings);

        void SetOps(int kind, int i, Opening[] ops)
        {
            if (kind == 2) { var w = _inner[i]; w.openings = ops; _inner[i] = w; }
            else { var w = _walls[i]; w.openings = ops; _walls[i] = w; }
        }

        float HeightOf(int kind, int i) => kind == 2 ? _inner[i].height : _walls[i].height;

        void WallLine(int kind, int i, out Vector2 a, out Vector2 b)
        {
            if (kind == 2)
            {
                var w = _inner[i];
                a = new Vector2(w.x1, w.z1);
                b = new Vector2(w.x2, w.z2);
            }
            else
            {
                var p = Points();
                a = p[i];
                b = p[i + 1];
            }
        }

        float WallLength(int kind, int i)
        {
            WallLine(kind, i, out var a, out var b);
            return Vector2.Distance(a, b);
        }

        // The opening's two ends on the wall, and the unit direction of the wall.
        void OpeningSpan(int kind, int i, Opening op, out Vector2 p0, out Vector2 p1, out Vector2 dir)
        {
            WallLine(kind, i, out var a, out var b);
            dir = (b - a).normalized;
            p0 = a + dir * (op.pos - op.width * 0.5f);
            p1 = a + dir * (op.pos + op.width * 0.5f);
        }

        // The openings that still fit in a wall that was resized to this length.
        static Opening[] FitOpenings(Opening[] ops, float length)
        {
            var kept = new List<Opening>();
            foreach (var op in OpsOrEmpty(ops))
            {
                if (op.pos - op.width * 0.5f >= 0.05f && op.pos + op.width * 0.5f <= length - 0.05f) kept.Add(op);
            }

            return kept.ToArray();
        }

        bool OverlapsOthers(int kind, int i, float pos, float width, int skip)
        {
            var ops = OpsOf(kind, i);
            for (int k = 0; k < ops.Length; k++)
            {
                if (k == skip) continue;
                if (Mathf.Abs(ops[k].pos - pos) < (ops[k].width + width) * 0.5f - 0.001f) return true;
            }

            return false;
        }

        // ---------------------------------------------------------------- the mesh: a wall made of boxes around its openings

        sealed class MeshBox
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<int> T = new List<int>();
            public bool Empty => V.Count == 0;

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int i = V.Count;
                V.Add(a); V.Add(b); V.Add(c); V.Add(d);
                T.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(V);
                mesh.SetTriangles(T, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        MeshBox _fitGlass = new MeshBox();    // window panes
        MeshBox _fitWood = new MeshBox();     // door leaves and window frames
        GameObject _fitGlassObject, _fitWoodObject;

        // One box along a line: from t0 to t1 on the line that starts at o and runs along dir, half thick, from y0 to y1.
        static void AddBox(MeshBox m, Vector2 o, Vector2 dir, float t0, float t1, float half, float y0, float y1)
        {
            if (t1 - t0 < 1e-4f || y1 - y0 < 1e-4f) return;
            var side = new Vector2(-dir.y, dir.x) * half;
            var a = o + dir * t0;
            var b = o + dir * t1;
            Vector2[] c = { a + side, b + side, b - side, a - side };
            Vector3 P(Vector2 p, float y) => new Vector3(p.x, y, p.y);
            m.Quad(P(c[0], y1), P(c[1], y1), P(c[2], y1), P(c[3], y1));
            if (y0 > 0.001f) m.Quad(P(c[3], y0), P(c[2], y0), P(c[1], y0), P(c[0], y0));
            for (int k = 0; k < 4; k++)
            {
                var p = c[k];
                var q = c[(k + 1) % 4];
                m.Quad(P(p, y0), P(q, y0), P(q, y1), P(p, y1));
            }
        }

        /// <summary>
        /// A wall from t0 to t1 along the line that starts at o: solid boxes between the openings, below and above each of
        /// them, and for every opening its fittings (a door leaf, or a window frame and glass).
        /// </summary>
        void WallBoxes(MeshBox solid, Vector2 o, Vector2 dir, float t0, float t1, float half, float h, Opening[] ops, int kind = 0, int wall = -1)
        {
            var src = OpsOrEmpty(ops);
            var order = new List<int>();
            for (int k = 0; k < src.Length; k++) order.Add(k);
            order.Sort((x, y) => src[x].pos.CompareTo(src[y].pos));
            float cursor = t0;
            foreach (int opIndex in order)
            {
                var op = src[opIndex];
                float lo = Mathf.Max(op.pos - op.width * 0.5f, t0);
                float hi = Mathf.Min(op.pos + op.width * 0.5f, t1);
                if (hi - lo < 0.1f || lo < cursor - 1e-4f) continue;
                float sill = Mathf.Clamp(op.sill, 0f, h - 0.1f);
                float top = Mathf.Clamp(sill + op.height, sill + 0.1f, h);
                AddBox(solid, o, dir, cursor, lo, half, 0f, h);
                AddBox(solid, o, dir, lo, hi, half, 0f, sill);
                AddBox(solid, o, dir, lo, hi, half, top, h);
                if (op.window)
                {
                    AddBox(_fitGlass, o, dir, lo, hi, 0.01f, sill, top);
                    const float bar = 0.05f;
                    float fh = half * 0.8f;
                    AddBox(_fitWood, o, dir, lo, hi, fh, sill, sill + bar);
                    AddBox(_fitWood, o, dir, lo, hi, fh, top - bar, top);
                    AddBox(_fitWood, o, dir, lo, lo + bar, fh, sill, top);
                    AddBox(_fitWood, o, dir, hi - bar, hi, fh, sill, top);
                    if (hi - lo > 1.0f) AddBox(_fitWood, o, dir, (lo + hi) * 0.5f - bar * 0.5f, (lo + hi) * 0.5f + bar * 0.5f, fh, sill, top);
                }
                else
                {
                    // the door leaf is an object of its own (it turns on its hinge when the door is opened or closed)
                    _doorSpecs.Add(new DoorSpec { kind = kind, wall = wall, idx = opIndex, o = o, dir = dir, lo = lo, hi = hi, half = half, height = Mathf.Max(0.2f, top - 0.03f), op = op });
                }

                cursor = hi;
            }

            AddBox(solid, o, dir, cursor, t1, half, 0f, h);
        }

        sealed class DoorSpec { public int kind, wall, idx; public Vector2 o, dir; public float lo, hi, half, height; public Opening op; }

        sealed class DoorObj
        {
            public DoorSpec spec;
            public Transform pivot;
            public float angle, target;
            public GameObject look, frame;   // the leaf with its handle, and the frame in the wall when the model has one
            public DoorModels.Cut cut;
            public Mesh plain;               // the leaf made for this door alone, when it has no model
            public float inset;              // from the side of the opening to the leaf
        }

        const float DoorOpenAngle = 88f;
        List<DoorSpec> _doorSpecs = new List<DoorSpec>();
        List<DoorObj> _doorObjs = new List<DoorObj>();
        GameObject _doorsRoot;

        void BeginFittings()
        {
            _fitGlass = new MeshBox();
            _fitWood = new MeshBox();
            _doorSpecs.Clear();
        }

        // The direction (in the plan) of the leaf of a door that is open by this angle.
        static Vector2 DoorLeafDir(Opening op, Vector2 dir, float angleDeg)
        {
            var closedDir = op.hingeEnd ? -dir : dir;
            var n = new Vector2(-dir.y, dir.x) * (op.swingBack ? -1f : 1f);
            float a = angleDeg * Mathf.Deg2Rad;
            return closedDir * Mathf.Cos(a) + n * Mathf.Sin(a);
        }

        static Vector2 DoorHinge(DoorSpec d) => d.o + d.dir * (d.op.hingeEnd ? d.hi : d.lo);

        void PoseDoor(DoorObj d)
        {
            var hinge = DoorHinge(d.spec);
            var l = DoorLeafDir(d.spec.op, d.spec.dir, d.angle);
            if (d.inset > 0f) hinge += DoorLeafDir(d.spec.op, d.spec.dir, 0f) * d.inset;
            d.pivot.localPosition = new Vector3(hinge.x, 0f, hinge.y);
            d.pivot.localRotation = Quaternion.LookRotation(new Vector3(l.x, 0f, l.y));
        }

        void BuildDoors()
        {
            foreach (var d in _doorObjs) UndressDoor(d);
            _doorTry = null;
            if (_doorsRoot != null) Destroy(_doorsRoot);
            _doorsRoot = null;
            _doorObjs.Clear();
            if (_doorSpecs.Count == 0) return;
            _doorsRoot = new GameObject("Doors");
            _doorsRoot.transform.SetParent(FloorRoot, false);
            foreach (var spec in _doorSpecs)
            {
                var go = new GameObject("Door");
                go.transform.SetParent(_doorsRoot.transform, false);
                var d = new DoorObj { spec = spec, pivot = go.transform, target = spec.op.closed ? 0f : DoorOpenAngle };
                d.angle = d.target;
                DressDoor(d, spec.op.style);
                _doorObjs.Add(d);
            }
        }

        // Every frame: the doors turn towards open or closed.
        void UpdateDoors()
        {
            DressWaitingDoors();
            foreach (var d in _doorObjs)
            {
                if (Mathf.Approximately(d.angle, d.target)) continue;
                d.angle = Mathf.MoveTowards(d.angle, d.target, 260f * Time.deltaTime);
                PoseDoor(d);
            }
        }

        DoorObj DoorOf(int kind, int wall, int idx)
        {
            foreach (var d in _doorObjs) if (d.spec.kind == kind && d.spec.wall == wall && d.spec.idx == idx) return d;
            return null;
        }

        // Opens a door that is closed and closes one that is open.
        void ToggleDoor(int kind, int wall, int idx)
        {
            var ops = OpsOf(kind, wall);
            if (idx < 0 || idx >= ops.Length || ops[idx].window) return;
            var copy = (Opening[])ops.Clone();
            copy[idx].closed = !copy[idx].closed;
            SetOps(kind, wall, copy);
            var d = DoorOf(kind, wall, idx);
            if (d != null) { d.spec.op = copy[idx]; d.target = copy[idx].closed ? 0f : DoorOpenAngle; }
            Save();
            _error = false;
            _message = copy[idx].closed ? "Двері зачинено." : "Двері відчинено.";
            Version++;
        }

        // The door the mouse points at in the 3D view (its leaf, as it stands now), or null.
        DoorObj PickDoor(Vector2 guiPoint)
        {
            var cam = Camera.main;
            return cam == null ? null : DoorAtRay(cam.ScreenPointToRay(new Vector3(guiPoint.x, Screen.height - guiPoint.y, 0f)), false);
        }

        // The nearest door on a ray: its leaf, and (doorway) also the opening an open leaf has left.
        DoorObj DoorAtRay(Ray ray, bool doorway)
        {
            DoorObj best = null;
            float bestT = float.MaxValue;
            for (int i = 0; i < _doorObjs.Count * (doorway ? 2 : 1); i++)
            {
                var d = _doorObjs[i % _doorObjs.Count];
                var hinge = DoorHinge(d.spec);
                var l = DoorLeafDir(d.spec.op, d.spec.dir, i < _doorObjs.Count ? d.angle : 0f);
                var h3 = new Vector3(hinge.x, 0f, hinge.y);
                var l3 = new Vector3(l.x, 0f, l.y);
                var n3 = new Vector3(-l.y, 0f, l.x);
                float denom = Vector3.Dot(ray.direction, n3);
                if (Mathf.Abs(denom) < 1e-4f) continue;
                float t = Vector3.Dot(h3 - ray.origin, n3) / denom;
                if (t <= 0f || t > 60f) continue;
                var p = ray.origin + ray.direction * t;
                float u = Vector3.Dot(p - h3, l3);
                float len = d.spec.hi - d.spec.lo;
                if (u < -0.12f || u > len + 0.12f || p.y < -0.05f || p.y > d.spec.height + 0.1f) continue;
                if (t < bestT) { bestT = t; best = d; }
            }

            return best;
        }

        // In the walk: the nearest door within reach is opened or closed (the E key).
        void ToggleNearestDoor()
        {
            var cam = Camera.main;
            if (cam == null) return;
            var me = new Vector2(cam.transform.position.x, cam.transform.position.z);
            DoorObj best = null;
            float bestD = 2.2f;
            foreach (var d in _doorObjs)
            {
                var mid = d.spec.o + d.spec.dir * ((d.spec.lo + d.spec.hi) * 0.5f);
                float dist = Vector2.Distance(me, mid);
                if (dist < bestD) { bestD = dist; best = d; }
            }

            if (best != null) ToggleDoor(best.spec.kind, best.spec.wall, best.spec.idx);
        }

        // Makes the objects for the door leaves, the window frames and the panes, after the walls were built.
        void BuildFittings()
        {
            BuildDoors();
            if (_fitGlassObject != null) Destroy(_fitGlassObject);
            if (_fitWoodObject != null) Destroy(_fitWoodObject);
            _fitGlassObject = null;
            _fitWoodObject = null;

            if (!_fitWood.Empty)
            {
                _fitWoodObject = new GameObject("DoorsAndFrames", typeof(MeshFilter), typeof(MeshRenderer));
                _fitWoodObject.transform.SetParent(FloorRoot, false);
                _fitWoodObject.GetComponent<MeshFilter>().sharedMesh = _fitWood.ToMesh("DoorsAndFrames");
                var m = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                m.color = new Color(0.55f, 0.38f, 0.24f);
                TwoSided(m);
                _fitWoodObject.GetComponent<MeshRenderer>().sharedMaterial = m;
            }

            if (!_fitGlass.Empty)
            {
                _fitGlassObject = new GameObject("WindowGlass", typeof(MeshFilter), typeof(MeshRenderer));
                _fitGlassObject.transform.SetParent(FloorRoot, false);
                _fitGlassObject.GetComponent<MeshFilter>().sharedMesh = _fitGlass.ToMesh("WindowGlass");
                var m = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                SetSurface(m, true, new Color(0.65f, 0.82f, 0.97f, 0.28f));
                TwoSided(m);
                _fitGlassObject.GetComponent<MeshRenderer>().sharedMaterial = m;
            }
        }

        void ShowFittings(bool on)
        {
            if (_fitGlassObject != null) _fitGlassObject.SetActive(on);
            if (_fitWoodObject != null) _fitWoodObject.SetActive(on);
            if (_doorsRoot != null) _doorsRoot.SetActive(on);
        }

        // ---------------------------------------------------------------- walking: doors are passages

        // Pushes the walker out of one wall, except where a door is.
        Vector2 PushOutOfWall(Vector2 p, Vector2 o, Vector2 dir, float t0, float t1, float radius, Opening[] ops)
        {
            var gaps = new List<Vector2>();
            foreach (var op in OpsOrEmpty(ops))
            {
                if (!op.window && !op.closed && op.sill < 0.15f) gaps.Add(new Vector2(op.pos - op.width * 0.5f, op.pos + op.width * 0.5f));
            }

            gaps.Sort((x, y) => x.x.CompareTo(y.x));
            float cursor = t0;
            foreach (var g in gaps)
            {
                float end = Mathf.Min(g.x, t1);
                if (end > cursor) p = PushOut(p, o + dir * cursor, o + dir * end, radius);
                cursor = Mathf.Max(cursor, g.y);
            }

            if (cursor < t1) p = PushOut(p, o + dir * cursor, o + dir * t1, radius);
            return p;
        }

        // ---------------------------------------------------------------- tools and selection

        void SetOpeningTool(int tool)
        {
            _openTool = tool;
            if (tool > 0) { _drawInner = false; _drawStart = null; }
            _selOp = false;
        }

        void SelectOpening(int kind, int wall, int idx)
        {
            _selOp = true;
            _selOpKind = kind;
            _selOpWall = wall;
            _selOpIdx = idx;
            _selected = -1;
            _selInner = -1;
            var op = OpsOf(kind, wall)[idx];
            _opW = op.width.ToString("0.00", CultureInfo.InvariantCulture);
            _opPos = op.pos.ToString("0.00", CultureInfo.InvariantCulture);
            _opSill = op.sill.ToString("0.00", CultureInfo.InvariantCulture);
            _opH = op.height.ToString("0.00", CultureInfo.InvariantCulture);
            Version++;
        }

        bool OpeningValid() =>
            _selOp && _selOpWall >= 0 && _selOpWall < WallTotal(_selOpKind) && _selOpIdx >= 0 && _selOpIdx < OpsOf(_selOpKind, _selOpWall).Length;

        // ---------------------------------------------------------------- placing

        string DoorAtStairsText => _floorIndex == 1 ? "За цими дверима проріз сходів: поставте двері далі від нього." : "Ці двері закриють сходи: поставте двері далі від них.";

        bool TryPlacement(int kind, int index, float t, bool window, out Opening op, out string error)
        {
            op = default;
            error = "";
            float sill = 0f;
            if (!Parse(window ? _place[2] : _place[0], out var w) || !Parse(window ? _place[4] : _place[1], out var h) || (window && !Parse(_place[3], out sill)))
            {
                error = "Введи розміри отвору числами.";
                return false;
            }

            if (!window) sill = 0f;
            float wallH = HeightOf(kind, index);
            if (w < 0.3f || w > 6f) { error = "Ширина отвору 0.3–6 м."; return false; }
            if (sill < 0f || h < 0.3f || sill + h > wallH + 0.001f)
            {
                error = "Отвір не вміщується по висоті: стіна " + wallH.ToString("0.0", CultureInfo.InvariantCulture) + " м.";
                return false;
            }

            float len = WallLength(kind, index);
            if (w > len - 0.1f) { error = "Стіна закоротка для такого отвору."; return false; }
            float pos = Mathf.Clamp(Mathf.Round(t / SnapStep) * SnapStep, w * 0.5f + 0.05f, len - w * 0.5f - 0.05f);
            if (OverlapsOthers(kind, index, pos, w, -1)) { error = "Тут уже є отвір."; return false; }
            op = new Opening { pos = pos, width = w, sill = sill, height = h, window = window, hingeEnd = !window && _placeHingeEnd, swingBack = !window && _placeSwingBack };
            if (!window && DoorAtStairs(kind, index, op))
            {
                error = DoorAtStairsText;
                return false;
            }

            return true;
        }

        // The wall under the mouse (interior first), and how far along the wall the mouse is.
        bool PickWall(Camera cam, Vector2 mouse, float s, out int kind, out int index, out float t)
        {
            kind = 0;
            index = -1;
            t = 0f;
            float best = WallPick * s * 1.6f;
            var pts = Points();
            for (int i = 0; i < _inner.Count; i++)
            {
                WallLine(2, i, out var a, out var b);
                float d = DistanceToSegment(mouse, WorldToGui(cam, a), WorldToGui(cam, b));
                if (d < best) { best = d; kind = 2; index = i; }
            }

            for (int i = 0; i < _walls.Count && i + 1 < pts.Count; i++)
            {
                float d = DistanceToSegment(mouse, WorldToGui(cam, pts[i]), WorldToGui(cam, pts[i + 1]));
                if (d < best) { best = d; kind = 1; index = i; }
            }

            if (kind == 0) return false;
            WallLine(kind, index, out var wa, out var wb);
            var world = GuiToWorld(cam, mouse);
            var dir = (wb - wa).normalized;
            t = Vector2.Dot(world - wa, dir);
            return true;
        }

        void PlaceOpening(int kind, int index, Opening op)
        {
            PushUndo();
            var old = OpsOf(kind, index);
            var ops = new Opening[old.Length + 1];
            System.Array.Copy(old, ops, old.Length);
            ops[old.Length] = op;
            SetOps(kind, index, ops);
            _error = false;
            _message = (op.window ? "Вікно" : "Двері") + " додано: " + op.width.ToString("0.00", CultureInfo.InvariantCulture) + " м.";
            Rebuild();
            _openTool = op.window ? 2 : 1;
        }

        // ---------------------------------------------------------------- the 2D plan

        void DrawOpeningsRepaint(Camera cam, float s, Event e, bool overWindow)
        {
            for (int kind = 1; kind <= 2; kind++)
            {
                for (int i = 0; i < WallTotal(kind); i++)
                {
                    var ops = OpsOf(kind, i);
                    for (int k = 0; k < ops.Length; k++)
                    {
                        var op = ops[k];
                        OpeningSpan(kind, i, op, out var p0, out var p1, out var dir);
                        bool sel = _selOp && _selOpKind == kind && _selOpWall == i && _selOpIdx == k;
                        var color = sel ? new Color(0.78f, 0.68f, 1f) : (op.window ? WindowColor : DoorColor);
                        var g0 = WorldToGui(cam, p0);
                        var g1 = WorldToGui(cam, p1);
                        Line(g0, g1, (sel ? 11f : 8f) * s, color);
                        if (!op.window) DrawDoorSwing(cam, p0, p1, dir, op, s, color);
                    }
                }
            }

            if (_openTool == 0 || overWindow || !PickWall(cam, e.mousePosition, s, out var kindHit, out var idx, out var t)) return;
            bool window = _openTool == 2;
            bool ok = TryPlacement(kindHit, idx, t, window, out var ghost, out _);
            if (!ok)
            {
                // show where it would go even when it does not fit, in red
                float w = 0.9f;
                Parse(window ? _place[2] : _place[0], out w);
                ghost = new Opening { pos = t, width = Mathf.Max(0.3f, w), window = window };
            }

            OpeningSpan(kindHit, idx, ghost, out var q0, out var q1, out var qdir);
            Line(WorldToGui(cam, q0), WorldToGui(cam, q1), 11f * s, ok ? new Color(1f, 1f, 1f, 0.75f) : new Color(1f, 0.35f, 0.35f, 0.8f));
            if (!window)
            {
                ghost.hingeEnd = _placeHingeEnd;
                ghost.swingBack = _placeSwingBack;
                DrawDoorSwing(cam, q0, q1, qdir, ghost, s, new Color(1f, 1f, 1f, 0.9f));
            }
        }

        // A door in the plan: the leaf (open or closed) from the hinge, and the quarter circle it sweeps.
        void DrawDoorSwing(Camera cam, Vector2 p0, Vector2 p1, Vector2 dir, Opening op, float s, Color color)
        {
            var hinge = op.hingeEnd ? p1 : p0;
            float len = Vector2.Distance(p0, p1);
            var faint = new Color(color.r, color.g, color.b, 0.5f);
            var prev = WorldToGui(cam, hinge + DoorLeafDir(op, dir, 0f) * len);
            for (int i = 1; i <= 12; i++)
            {
                var q = WorldToGui(cam, hinge + DoorLeafDir(op, dir, 90f * i / 12f) * len);
                Line(prev, q, 1.5f * s, faint);
                prev = q;
            }

            Line(WorldToGui(cam, hinge), WorldToGui(cam, hinge + DoorLeafDir(op, dir, op.closed ? 0f : 90f) * len), 3f * s, color);
        }

        // Returns true when the event was used by an opening tool or by selecting an opening.
        bool HandleOpeningEvents(Camera cam, float s, Event e, bool overWindow)
        {
            if (_dragInnerIndex >= 0 || _drawStart.HasValue || _dragCorner >= 0) return false;
            if (!OpeningsEditable || overWindow || e.type != EventType.MouseDown || e.button != 0) return false;

            if (_openTool > 0)
            {
                if (PickWall(cam, e.mousePosition, s, out var kind, out var index, out var t))
                {
                    bool window = _openTool == 2;
                    if (TryPlacement(kind, index, t, window, out var op, out var error)) PlaceOpening(kind, index, op);
                    else Fail(error);
                }

                e.Use();   // a tool is on: a click never selects or drags anything else
                return true;
            }

            if (_drawInner) return false;

            // the handles of the wall ends have priority over an opening near them
            var pts = Points();
            foreach (var p in pts)
            {
                if (OuterEditable && Vector2.Distance(WorldToGui(cam, p), e.mousePosition) <= PickRadius * s) return false;
            }

            foreach (var w in _inner)
            {
                if (!InnerEditable) break;
                if (Vector2.Distance(WorldToGui(cam, new Vector2(w.x1, w.z1)), e.mousePosition) <= PickRadius * s) return false;
                if (Vector2.Distance(WorldToGui(cam, new Vector2(w.x2, w.z2)), e.mousePosition) <= PickRadius * s) return false;
            }

            float best = 12f * s;
            int bestKind = 0, bestWall = -1, bestIdx = -1;
            for (int kind = 1; kind <= 2; kind++)
            {
                for (int i = 0; i < WallTotal(kind); i++)
                {
                    var ops = OpsOf(kind, i);
                    for (int k = 0; k < ops.Length; k++)
                    {
                        OpeningSpan(kind, i, ops[k], out var p0, out var p1, out _);
                        float d = DistanceToSegment(e.mousePosition, WorldToGui(cam, p0), WorldToGui(cam, p1));
                        if (d < best) { best = d; bestKind = kind; bestWall = i; bestIdx = k; }
                    }
                }
            }

            if (bestKind == 0) return false;
            SelectOpening(bestKind, bestWall, bestIdx);
            e.Use();
            return true;
        }

        // Escape leaves the tool; Delete removes the selected opening (not while typing in a field).
        void OpeningKeys()
        {
            var e = Event.current;
            if (e.type != EventType.KeyDown) return;
            bool typing = _editKind != 0 || _roomEdit >= 0 || (TypingInField != null && TypingInField());
            if (typing) return;
            if (e.keyCode == KeyCode.Escape && (_openTool > 0 || _drawInner))
            {
                _drawInner = false;
                _drawStart = null;
                _openTool = 0;
                Version++;
                e.Use();
            }
            else if (e.keyCode == KeyCode.Delete && OpeningValid())
            {
                _pending = DeleteSelectedOpening;
                e.Use();
            }
            else if (e.keyCode == KeyCode.Delete && EditStage == 2 && _selInner >= 0)
            {
                _pending = DeleteSelectedInner;
                e.Use();
            }
            else if (e.keyCode == KeyCode.Delete && _selFurniture != null)
            {
                _pending = UiDeleteFurniture;
                e.Use();
            }
        }

        // ---------------------------------------------------------------- editing the selected opening

        void ApplySelectedOpening()
        {
            if (!OpeningValid()) return;
            var ops = OpsOf(_selOpKind, _selOpWall);
            var old = ops[_selOpIdx];
            float sill = old.sill;
            if (!Parse(_opW, out var w) || !Parse(_opPos, out var pos) || !Parse(_opH, out var h) || (old.window && !Parse(_opSill, out sill)))
            {
                Fail("Введи числа.");
                return;
            }

            if (!old.window) sill = 0f;
            float wallH = HeightOf(_selOpKind, _selOpWall);
            float len = WallLength(_selOpKind, _selOpWall);
            if (w < 0.3f || w > 6f) { Fail("Ширина отвору 0.3–6 м."); return; }
            if (sill < 0f || h < 0.3f || sill + h > wallH + 0.001f) { Fail("Отвір не вміщується по висоті: стіна " + wallH.ToString("0.0", CultureInfo.InvariantCulture) + " м."); return; }
            if (pos - w * 0.5f < 0.05f || pos + w * 0.5f > len - 0.05f) { Fail("Отвір виходить за стіну: довжина " + len.ToString("0.00", CultureInfo.InvariantCulture) + " м."); return; }
            if (OverlapsOthers(_selOpKind, _selOpWall, pos, w, _selOpIdx)) { Fail("Тут уже є інший отвір."); return; }

            var edited = new Opening { pos = pos, width = w, sill = sill, height = h, window = old.window, closed = old.closed, hingeEnd = old.hingeEnd, swingBack = old.swingBack, style = old.style };
            if (!edited.window && DoorAtStairs(_selOpKind, _selOpWall, edited)) { Fail(DoorAtStairsText); return; }

            PushUndo();
            var copy = (Opening[])ops.Clone();
            copy[_selOpIdx] = edited;
            SetOps(_selOpKind, _selOpWall, copy);
            _error = false;
            _message = (old.window ? "Вікно" : "Двері") + " змінено.";
            Rebuild();
        }

        void DeleteSelectedOpening()
        {
            if (!OpeningValid()) return;
            PushUndo();
            var ops = OpsOf(_selOpKind, _selOpWall);
            var copy = new List<Opening>(ops);
            bool window = copy[_selOpIdx].window;
            copy.RemoveAt(_selOpIdx);
            SetOps(_selOpKind, _selOpWall, copy.ToArray());
            _selOp = false;
            _error = false;
            _message = (window ? "Вікно" : "Двері") + " видалено.";
            Rebuild();
        }

        // ---------------------------------------------------------------- the public face, for the editor screen

        /// <summary>The shell tells whether a text field is being typed in, so keys such as Delete do not reach the plan.</summary>
        public System.Func<bool> TypingInField;

        /// <summary>0 = select, 1 = draw an interior wall, 2 = door, 3 = window.</summary>
        public int ActiveTool => _openTool == 1 ? 2 : _openTool == 2 ? 3 : _drawInner ? 1 : 0;

        public void UiSetTool(int tool)
        {
            if (!Ready) return;
            if (!_plan2D) SetPlan(true);
            _drawStart = null;
            _drawInner = tool == 1;
            SetOpeningTool(tool == 2 ? 1 : tool == 3 ? 2 : 0);
            _message = tool == 1 ? "Натисни, потягни і відпусти, щоб намалювати стіну."
                : tool == 2 ? "Клацни на стіну, щоб поставити двері."
                : tool == 3 ? "Клацни на стіну, щоб поставити вікно."
                : "Клацни стіну або отвір, щоб змінити його.";
            _error = false;
            Version++;
        }

        // how the next door is hung (while the door tool is on)
        public bool PlaceHingeEnd => _placeHingeEnd;
        public bool PlaceSwingBack => _placeSwingBack;
        public void FlipPlaceHinge() { _placeHingeEnd = !_placeHingeEnd; Version++; }
        public void FlipPlaceSwing() { _placeSwingBack = !_placeSwingBack; Version++; }

        // the selected door: how it is hung now, and changing it
        public bool SelectedDoorClosed => OpeningValid() && OpsOf(_selOpKind, _selOpWall)[_selOpIdx].closed;
        public void UiToggleSelectedDoor() { if (OpeningValid()) ToggleDoor(_selOpKind, _selOpWall, _selOpIdx); }
        public void UiFlipSelectedHinge() => ChangeSelectedDoor(false);
        public void UiFlipSelectedSwing() => ChangeSelectedDoor(true);

        void ChangeSelectedDoor(bool swing)
        {
            if (!OpeningValid()) return;
            var ops = OpsOf(_selOpKind, _selOpWall);
            if (ops[_selOpIdx].window) return;
            PushUndo();
            var copy = (Opening[])ops.Clone();
            if (swing) copy[_selOpIdx].swingBack = !copy[_selOpIdx].swingBack;
            else copy[_selOpIdx].hingeEnd = !copy[_selOpIdx].hingeEnd;
            SetOps(_selOpKind, _selOpWall, copy);
            _error = false;
            _message = swing ? "Двері тепер відкриваються в інший бік." : "Петлі переставлено на інший бік.";
            Rebuild();
        }

        public string GetPlace(int i) => _place[i];
        public void SetPlace(int i, string value) => _place[i] = value;

        /// <summary>Changes on every selection and tool change, so the shell knows when to rebuild its panel.</summary>
        public string SelectionSignature =>
            ActiveTool + ":" + SelectedKind + ":" + SelectedNumber + ":" + (_selOp ? _selOpKind + "." + _selOpWall + "." + _selOpIdx : "-");

        public bool SelectedOpeningIsWindow => OpeningValid() && OpsOf(_selOpKind, _selOpWall)[_selOpIdx].window;

        public void OpeningFields(out string width, out string position, out string sill, out string height)
        {
            width = _opW;
            position = _opPos;
            sill = _opSill;
            height = _opH;
        }

        public void UiApplyOpening(string width, string position, string sill, string height)
        {
            _opW = width;
            _opPos = position;
            _opSill = sill;
            _opH = height;
            ApplySelectedOpening();
        }

        public void UiDeleteOpening() => DeleteSelectedOpening();
        public void UiClearInner() => ClearInner();
    }
}
