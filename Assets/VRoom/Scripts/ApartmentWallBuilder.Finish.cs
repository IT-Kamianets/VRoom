using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Finishing of the rooms: a covering for the floor, the walls and the ceiling of every room (laminate, tiles, paint, wallpaper...). The
    /// covering of a surface is chosen for the whole apartment, and a room can have its own. It is drawn as thin pieces laid on the floor, on the
    /// wall surfaces of the room and under the ceiling, so the walls of one room can differ from the walls of the next one.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        /// <summary>A room's own coverings. The room is found by a point inside it, so the choice survives when walls are moved.</summary>
        [System.Serializable]
        public class RoomFinish
        {
            public float x, z;
            public string floor = "", wall = "", ceiling = "";
            public int turn;   // 0 = like the apartment, 1 = the pattern runs along the way in from the door, 2 = across
        }

        /// <summary>One wall of a room with a covering of its own: a point on its surface and the direction out of it into the room.</summary>
        [System.Serializable]
        public class WallFinish
        {
            public float x, z, nx, nz;
            public string id = "";
        }

        List<WallFinish> _finWalls = new List<WallFinish>();
        int _finSurfaceIdx;
        public bool FinishWallSet { get; private set; }
        Vector2 _finWallP, _finWallN;

        public void FinishSetSurface(int surface)
        {
            if (_finSurfaceIdx == surface) return;
            _finSurfaceIdx = surface;
            FinishWallSet = false;
            DestroyFinishes();
            ApplyFinishes();
            Version++;
        }

        /// <summary>Lays a covering (or "" to take it off) on the one wall that was clicked.</summary>
        public void FinishApplyWall(string id)
        {
            if (!FinishWallSet) return;
            PushUndo();
            _finWalls.RemoveAll(w => Vector2.Distance(new Vector2(w.x, w.z), _finWallP) < 0.15f && Vector2.Dot(new Vector2(w.nx, w.nz), _finWallN) > 0.9f);
            _finWalls.Add(new WallFinish { x = _finWallP.x, z = _finWallP.y, nx = _finWallN.x, nz = _finWallN.y, id = string.IsNullOrEmpty(id) ? "none" : id });
            DestroyFinishes();
            ApplyFinishes();
            Save();
            Version++;
        }

        string _finFloor = "", _finWall = "", _finCeiling = "";
        int _finTurn = 1;
        List<RoomFinish> _finRooms = new List<RoomFinish>();
        GameObject _finishRoot, _finishCeilingRoot;
        float _finTop = 2.7f;
        readonly Dictionary<string, Material> _finishMaterials = new Dictionary<string, Material>();
        readonly Dictionary<string, Material> _litCeilings = new Dictionary<string, Material>();
        bool _finishPage;
        Vector2 _finishPress;
        bool _finishPressed;

        /// <summary>The room the finish page works on (clicked in the 3D view or chosen in the list).</summary>
        public int FinishRoom { get; private set; } = -1;

        public int FinishRoomCount => _gState != null ? _rooms.Count : 0;
        public string FinishRoomName(int room) => NameOf(room);

        public void SetFinishPage(bool on)
        {
            if (_finishPage == on) return;
            _finishPage = on;
            _finishPressed = false;
            if (FinishRoom >= 0) { DestroyFinishes(); ApplyFinishes(); }   // the blue mark of the chosen room comes and goes with the page
            Version++;
        }

        public void FinishSetRoomQuiet(int room) { FinishRoom = room; }

        public void FinishSetRoom(int room)
        {
            if (room >= FinishRoomCount || room == FinishRoom) return;
            FinishRoom = room;
            if (room < 0) FinishWallSet = false;
            DestroyFinishes();
            ApplyFinishes();
            Version++;
        }

        /// <summary>How the pattern of the floor and the ceiling of a room runs: 1 along the way in from the entrance door, 2 across.</summary>
        public int FinishTurnOf(int room)
        {
            var own = room >= 0 ? FinishOverride(room) : null;
            return own != null && own.turn != 0 ? own.turn : _finTurn;
        }

        public void FinishSetTurn(int turn, int room)
        {
            PushUndo();
            if (room < 0) { _finTurn = turn; foreach (var f in _finRooms) f.turn = 0; }
            else
            {
                var f = FinishOverride(room);
                if (f == null) { f = new RoomFinish { x = _rooms[room].point.x, z = _rooms[room].point.y }; _finRooms.Add(f); }
                f.turn = turn;
            }

            DestroyFinishes();
            ApplyFinishes();
            Save();
            Version++;
        }

        // the way in from the entrance door of a room; the floor is laid along it (or across it)
        Vector2 RoomEntryDir(int room)
        {
            InfraDoor best = null;
            foreach (var d in _iDoors)
            {
                if (d.window || (d.ra != room && d.rb != room)) continue;
                if (best == null || (d.exterior && !best.exterior)) best = d;
            }

            if (best == null) return Vector2.right;
            return best.n.sqrMagnitude > 1e-6f ? best.n.normalized : Vector2.right;
        }

        Vector2 FinishUv(Vector2 p, Vector2 dir, int turn, float scale)
        {
            if (turn == 2) dir = new Vector2(-dir.y, dir.x);
            var perp = new Vector2(-dir.y, dir.x);
            return new Vector2(Vector2.Dot(p, dir), Vector2.Dot(p, perp)) / scale;
        }

        string RoomSurface(RoomFinish f, string surface) => surface == FinishCatalog.Floor ? f.floor : surface == FinishCatalog.Wall ? f.wall : f.ceiling;

        RoomFinish FinishOverride(int room)
        {
            foreach (var f in _finRooms) if (RoomAtPoint(new Vector2(f.x, f.z)) == room) return f;
            return null;
        }

        /// <summary>The covering id of a surface of a room: its own, or the one of the whole apartment ("" = none).</summary>
        public string FinishGet(int room, string surface)
        {
            var own = FinishOverride(room);
            string id = own != null ? RoomSurface(own, surface) : "";
            if (!string.IsNullOrEmpty(id)) return id;
            return surface == FinishCatalog.Floor ? _finFloor : surface == FinishCatalog.Wall ? _finWall : _finCeiling;
        }

        /// <summary>Lays a covering on a surface: in the given rooms, or (rooms == null) in the whole apartment. An empty id takes the covering off.</summary>
        public void FinishApply(string surface, string id, List<int> rooms)
        {
            id = id ?? "";
            PushUndo();
            if (surface == FinishCatalog.Wall)
            {
                if (rooms == null) _finWalls.Clear();
                else _finWalls.RemoveAll(w => rooms.Contains(RoomAtPoint(new Vector2(w.x + w.nx * 0.3f, w.z + w.nz * 0.3f))));
            }

            if (rooms == null)
            {
                if (surface == FinishCatalog.Floor) _finFloor = id;
                else if (surface == FinishCatalog.Wall) _finWall = id;
                else _finCeiling = id;
                foreach (var f in _finRooms) SetRoomSurface(f, surface, "");   // every room follows the apartment again
            }
            else
            {
                foreach (int room in rooms)
                {
                    if (room < 0 || room >= _rooms.Count) continue;
                    var f = FinishOverride(room);
                    if (f == null)
                    {
                        f = new RoomFinish { x = _rooms[room].point.x, z = _rooms[room].point.y };
                        _finRooms.Add(f);
                    }

                    SetRoomSurface(f, surface, id);
                    // an empty choice of a room means "like the apartment": a taken-off covering has to stay off, so it is kept as a marker
                    if (id.Length == 0) SetRoomSurface(f, surface, "none");
                }
            }

            _finRooms.RemoveAll(f => f.floor.Length == 0 && f.wall.Length == 0 && f.ceiling.Length == 0 && f.turn == 0);
            DestroyFinishes();
            ApplyFinishes();
            Save();
            Version++;
        }

        static void SetRoomSurface(RoomFinish f, string surface, string id)
        {
            if (surface == FinishCatalog.Floor) f.floor = id;
            else if (surface == FinishCatalog.Wall) f.wall = id;
            else f.ceiling = id;
        }

        // "none" is a room that is deliberately left bare
        FinishItem FinishItemOf(int room, string surface)
        {
            string id = FinishGet(room, surface);
            return id == "none" ? null : FinishCatalog.Find(id);
        }

        // ---------------------------------------------------------------- the mouse: a click on a room chooses it

        void FinishGUI()
        {
            if (!_finishPage) return;
            var e = Event.current;
            float s = Screen.height / 900f;
            if (e.type == EventType.MouseDown && e.button == 0 && !OverUi(e.mousePosition, s)) { _finishPress = e.mousePosition; _finishPressed = true; }
            else if (e.rawType == EventType.MouseUp && _finishPressed)
            {
                _finishPressed = false;
                if (Vector2.Distance(e.mousePosition, _finishPress) > 6f) return;   // the view was dragged, not clicked
                if (_finSurfaceIdx == 1) { PickFinishWall(e.mousePosition); return; }
                Vector3? hit = _finSurfaceIdx == 2 ? CeilingPoint(e.mousePosition) : FloorPoint(e.mousePosition);
                if (!hit.HasValue) return;
                int room = RoomAtPoint(new Vector2(hit.Value.x, hit.Value.z));
                if (room >= 0) FinishSetRoom(room);
            }
        }

        Vector3? CeilingPoint(Vector2 guiPoint)
        {
            var cam = Camera.main;
            if (cam == null) return null;
            var ray = cam.ScreenPointToRay(new Vector3(guiPoint.x, Screen.height - guiPoint.y, 0f));
            if (Mathf.Abs(ray.direction.y) < 0.02f) return null;
            float t = (_finTop - 0.03f - ray.origin.y) / ray.direction.y;
            return t > 0f ? ray.origin + ray.direction * t : (Vector3?)null;
        }

        void PickFinishWall(Vector2 guiPoint)
        {
            var cam = Camera.main;
            if (cam == null) return;
            var ray = cam.ScreenPointToRay(new Vector3(guiPoint.x, Screen.height - guiPoint.y, 0f));
            if (!Physics.Raycast(ray, out var hit, 300f)) return;
            var t = hit.collider.transform;
            bool wall = (_wall != null && t.IsChildOf(_wall.transform)) || (_innerObject != null && t.IsChildOf(_innerObject.transform));
            if (!wall) return;
            var n = new Vector2(hit.normal.x, hit.normal.z);
            if (n.sqrMagnitude < 0.25f) return;   // the top of a wall
            n.Normalize();
            if (Vector2.Dot(n, new Vector2(ray.direction.x, ray.direction.z)) > 0f) n = -n;
            var p = new Vector2(hit.point.x, hit.point.z);
            int room = RoomAtPoint(p + n * 0.3f);
            if (room < 0) return;
            FinishRoom = room;
            FinishWallSet = true;
            _finWallP = p;
            _finWallN = n;
            DestroyFinishes();
            ApplyFinishes();
            Version++;
        }

        // ---------------------------------------------------------------- drawing

        void DestroyFinishes()
        {
            if (_finishRoot != null) Destroy(_finishRoot);
            if (_finishCeilingRoot != null) Destroy(_finishCeilingRoot);
            _finishRoot = null;
            _finishCeilingRoot = null;
        }

        void ApplyFinishes()
        {
            bool show = LayerView == 0;
            if (!show)
            {
                if (_finishRoot != null) _finishRoot.SetActive(false);
                if (_finishCeilingRoot != null) _finishCeilingRoot.SetActive(false);
                return;
            }

            if (_finishRoot == null)
            {
                if (Dragging) return;   // the coverings follow the plan once the corner is released
                try { BuildFinishes(); }
                catch (System.Exception exception) { Debug.LogError("[VRoom] finishes failed: " + exception); return; }
            }

            if (_finishRoot != null) _finishRoot.SetActive(true);
            if (_finishCeilingRoot != null) _finishCeilingRoot.SetActive(true);
        }

        sealed class MeshAcc
        {
            public readonly List<Vector3> v = new List<Vector3>();
            public readonly List<Vector3> n = new List<Vector3>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<int> t = new List<int>();

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
            {
                int i = v.Count;
                v.Add(a); v.Add(b); v.Add(c); v.Add(d);
                for (int k = 0; k < 4; k++) n.Add(normal);
                uv.Add(ua); uv.Add(ub); uv.Add(uc); uv.Add(ud);
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
                t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }
        }

        // A convex piece of a floor or a ceiling with the pattern running on through it.
        void FinishFan(MeshAcc mesh, Vector2[] bit, float y, Vector3 normal, Vector2 dir, int turn, float scale)
        {
            for (int k = 1; k + 1 < bit.Length; k++)
            {
                Vector2 a = bit[0], b = bit[k], c = bit[k + 1];
                if (normal.y < 0f) Swap(ref b, ref c);   // seen from below
                mesh.Quad(new Vector3(a.x, y, a.y), new Vector3(b.x, y, b.y), new Vector3(c.x, y, c.y), new Vector3(c.x, y, c.y), normal,
                    FinishUv(a, dir, turn, scale), FinishUv(b, dir, turn, scale), FinishUv(c, dir, turn, scale), FinishUv(c, dir, turn, scale));
            }
        }

        Material FinishMaterial(FinishItem it)
        {
            if (_finishMaterials.TryGetValue(it.id, out var cached) && cached != null) return cached;
            var shader = _wall != null && _wall.GetComponent<MeshRenderer>().sharedMaterial != null ? _wall.GetComponent<MeshRenderer>().sharedMaterial.shader : Shader.Find("Universal Render Pipeline/Lit");
            var m = new Material(shader);
            var tex = FinishCatalog.TextureOf(it);
            m.color = it.plain ? it.a : Color.white;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", m.color);
            if (!it.plain)
            {
                m.mainTexture = tex;
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            }

            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", it.gloss);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            TwoSided(m);
            if (it.id.StartsWith("w-", System.StringComparison.Ordinal)) Glow(m, 0.2f);   // on the side away from the sun the same paint must not look like another colour
            _finishMaterials[it.id] = m;
            return m;
        }

        // The sun never reaches a ceiling, so a white one looked dark grey from inside: it glows a little with its own colour,
        // as the light that the walls and the floor throw back would show it.
        static Material LitFromBelow(Material m) => Glow(m, 0.5f);

        // One for every covering, not one for every time the ceilings are built.
        Material LitCeilingMaterial(FinishItem it)
        {
            if (!_litCeilings.TryGetValue(it.id, out var lit) || lit == null) _litCeilings[it.id] = lit = LitFromBelow(new Material(FinishMaterial(it)));
            return lit;
        }

        static Material Glow(Material m, float share)
        {
            if (!m.HasProperty("_EmissionColor")) return m;
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            m.SetColor("_EmissionColor", m.color * share);
            if (m.mainTexture != null) m.SetTexture("_EmissionMap", m.mainTexture);
            m.SetTextureScale("_EmissionMap", m.mainTextureScale);
            return m;
        }

        GameObject FinishObject(Transform parent, string name, MeshAcc acc, FinishItem it)
        {
            var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(acc.v);
            mesh.SetNormals(acc.n);
            mesh.SetUVs(0, acc.uv);
            mesh.SetTriangles(acc.t, 0);
            mesh.RecalculateBounds();
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            go.GetComponent<MeshRenderer>().sharedMaterial = FinishMaterial(it);
            return go;
        }

        void BuildFinishes()
        {
            if (_gState == null || _rooms.Count == 0 || !_closed) return;
            PrepareInfra();
            _finishRoot = new GameObject("Finishes");
            _finishRoot.transform.SetParent(FloorRoot, false);
            float top = 0f;
            foreach (var w in _walls) top = Mathf.Max(top, w.height);
            if (top < 1f) top = InnerHeight;
            _finTop = top;
            bool ceilTab = _finishPage && _finSurfaceIdx == 2;   // on the ceiling tab the ceiling is shown, see-through, so it can be chosen and changed
            if (_ceiling != null)
            {
                _finishCeilingRoot = new GameObject("Ceiling finishes");
                _finishCeilingRoot.transform.SetParent(_ceiling.transform, false);
            }

            int nr = _rooms.Count;
            var floors = new MeshAcc[nr];
            var ceilings = new MeshAcc[nr];
            var floorItems = new FinishItem[nr];
            var wallItems = new FinishItem[nr];
            var ceilItems = new FinishItem[nr];
            var dirs = new Vector2[nr];
            var turns = new int[nr];
            for (int r = 0; r < nr; r++) { dirs[r] = RoomEntryDir(r); turns[r] = FinishTurnOf(r); }
            for (int r = 0; r < nr; r++)
            {
                floorItems[r] = FinishItemOf(r, FinishCatalog.Floor);
                wallItems[r] = FinishItemOf(r, FinishCatalog.Wall);
                ceilItems[r] = FinishItemOf(r, FinishCatalog.Ceiling);
                if (floorItems[r] != null) floors[r] = new MeshAcc();
                if (ceilTab || (ceilItems[r] != null && _finishCeilingRoot != null)) ceilings[r] = new MeshAcc();
            }

            // floor and ceiling: the free cells of the room grid, in runs along a row
            float e = Mathf.Min(_gCell * 1.05f, 0.105f);   // over the edge and under the walls, so no gap is left along them
            for (int j = 0; j < _gNy; j++)
            {
                int i = 0;
                while (i < _gNx)
                {
                    int room = CellRoom(i, j);
                    if (room < 0) { i++; continue; }
                    int i1 = i;
                    while (i1 + 1 < _gNx && CellRoom(i1 + 1, j) == room) i1++;
                    float x0 = _gLo.x + i * _gCell - e, x1 = _gLo.x + (i1 + 1) * _gCell + e;
                    float z0 = _gLo.y + j * _gCell - e, z1 = _gLo.y + (j + 1) * _gCell + e;
                    bool hole = HoleTouches(x0, z0, x1, z1), cutFloor = hole && _floorIndex == 1, cutCeiling = hole && _floorIndex == 0;
                    if (hole)
                    {
                        // the stairwell: the covering ends exactly at its edge
                        foreach (var bit in CutHole(new[] { new Vector2(x0, z0), new Vector2(x0, z1), new Vector2(x1, z1), new Vector2(x1, z0) }))
                        {
                            if (floors[room] != null && cutFloor) FinishFan(floors[room], bit, 0.018f, Vector3.up, dirs[room], turns[room], floorItems[room].scale);
                            if (ceilings[room] != null && cutCeiling) FinishFan(ceilings[room], bit, top - 0.018f, Vector3.down, dirs[room], turns[room], ceilItems[room] != null ? ceilItems[room].scale : 1f);
                        }
                    }

                    if (floors[room] != null && !cutFloor)
                    {
                        float sc = floorItems[room].scale;
                        floors[room].Quad(new Vector3(x0, 0.018f, z0), new Vector3(x0, 0.018f, z1), new Vector3(x1, 0.018f, z1), new Vector3(x1, 0.018f, z0), Vector3.up,
                            FinishUv(new Vector2(x0, z0), dirs[room], turns[room], sc), FinishUv(new Vector2(x0, z1), dirs[room], turns[room], sc), FinishUv(new Vector2(x1, z1), dirs[room], turns[room], sc), FinishUv(new Vector2(x1, z0), dirs[room], turns[room], sc));
                    }

                    if (ceilings[room] != null && !cutCeiling)
                    {
                        float sc = ceilItems[room] != null ? ceilItems[room].scale : 1f;
                        float y = top - 0.018f;
                        ceilings[room].Quad(new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1), new Vector3(x0, y, z1), Vector3.down,
                            FinishUv(new Vector2(x0, z0), dirs[room], turns[room], sc), FinishUv(new Vector2(x1, z0), dirs[room], turns[room], sc), FinishUv(new Vector2(x1, z1), dirs[room], turns[room], sc), FinishUv(new Vector2(x0, z1), dirs[room], turns[room], sc));
                    }

                    i = i1 + 1;
                }
            }
            // the floor in the doorways: every room's covering runs to the middle of the wall
            foreach (var d in _iDoors)
            {
                if (d.window) continue;
                for (int side = 0; side < 2; side++)
                {
                    int room = side == 0 ? d.ra : d.rb;
                    if (room < 0 || floors[room] == null) continue;
                    var into = (side == 0 ? d.n : -d.n) * (d.exterior ? thickness * 0.5f + 0.04f : 0.14f);
                    var along = d.dir * (d.width * 0.5f);
                    var c = new[] { d.mid - along, d.mid - along + into, d.mid + along + into, d.mid + along };
                    float sc = floorItems[room].scale;
                    Vector3 At(int k) => new Vector3(c[k].x, 0.0195f, c[k].y);
                    Vector2 Uv(int k) => FinishUv(c[k], dirs[room], turns[room], sc);
                    floors[room].Quad(At(0), At(1), At(2), At(3), Vector3.up, Uv(0), Uv(1), Uv(2), Uv(3));
                }
            }

            for (int r = 0; r < nr; r++)
            {
                if (floors[r] != null && floors[r].v.Count > 0) FinishObject(_finishRoot.transform, "Floor " + r, floors[r], floorItems[r]);
                if (ceilings[r] != null && ceilings[r].v.Count > 0)
                {
                    if (ceilTab)
                    {
                        var shown = FinishObject(_finishRoot.transform, "Ceiling " + r, ceilings[r], ceilItems[r] ?? FinishCatalog.Find("c-p-white"));
                        var ghost = new Material(Shader.Find("Sprites/Default"));
                        var shownItem = ceilItems[r] ?? FinishCatalog.Find("c-p-white");
                        ghost.mainTexture = FinishCatalog.TextureOf(shownItem);
                        ghost.color = new Color(1f, 1f, 1f, 0.8f);
                        shown.GetComponent<MeshRenderer>().sharedMaterial = ghost;
                    }
                    else if (_finishCeilingRoot != null)
                    {
                        var made = FinishObject(_finishCeilingRoot.transform, "Ceiling " + r, ceilings[r], ceilItems[r]).GetComponent<MeshRenderer>();
                        made.sharedMaterial = LitCeilingMaterial(ceilItems[r]);
                    }
                }
            }

            float hy = ceilTab ? top - 0.03f : 0.026f;
            if (_finishPage && _finSurfaceIdx != 1 && FinishRoom >= 0 && FinishRoom < nr)
            {
                var hl = new MeshAcc();
                for (int j = 0; j < _gNy; j++)
                    for (int i = 0; i < _gNx; i++)
                        if (CellRoom(i, j) == FinishRoom)
                        {
                            float x0 = _gLo.x + i * _gCell, z0 = _gLo.y + j * _gCell;
                            hl.Quad(new Vector3(x0, hy, z0), new Vector3(x0, hy, z0 + _gCell), new Vector3(x0 + _gCell, hy, z0 + _gCell), new Vector3(x0 + _gCell, hy, z0), Vector3.up, Vector2.zero, Vector2.up, Vector2.one, Vector2.right);
                        }

                var mesh = new Mesh { name = "Selected room", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.SetVertices(hl.v); mesh.SetNormals(hl.n); mesh.SetUVs(0, hl.uv); mesh.SetTriangles(hl.t, 0); mesh.RecalculateBounds();
                var go = new GameObject("Selected room", typeof(MeshFilter), typeof(MeshRenderer));
                go.transform.SetParent(_finishRoot.transform, false);
                go.GetComponent<MeshFilter>().sharedMesh = mesh;
                var hm = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.25f, 0.6f, 1f, 0.28f) };
                go.GetComponent<MeshRenderer>().sharedMaterial = hm;
            }

            // thresholds: where the floors of two rooms differ, a strip across the doorway hides the joint; the same floor runs on without one
            Material strip = null;
            foreach (var d in _iDoors)
            {
                if (d.window) continue;
                bool entry = d.exterior && (d.ra < 0) != (d.rb < 0);   // the way in from outside: the sill covers the whole wall
                if (entry) { if (floorItems[Mathf.Max(d.ra, d.rb)] == null) continue; }
                else
                {
                    if (d.ra < 0 || d.rb < 0 || d.ra == d.rb) continue;
                    string fa = floorItems[d.ra] != null ? floorItems[d.ra].id : "", fb = floorItems[d.rb] != null ? floorItems[d.rb].id : "";
                    if (fa == fb) continue;
                }

                if (strip == null)
                {
                    strip = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")) { color = new Color(0.78f, 0.77f, 0.74f) };
                    if (strip.HasProperty("_Metallic")) strip.SetFloat("_Metallic", 0.85f);
                    if (strip.HasProperty("_Smoothness")) strip.SetFloat("_Smoothness", 0.6f);
                }

                var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bar.name = "Threshold";
                var col = bar.GetComponent<Collider>();
                if (col != null) Destroy(col);
                bar.transform.SetParent(_finishRoot.transform, false);
                var along = new Vector3(d.dir.x, 0f, d.dir.y);
                var across = new Vector3(d.n.x, 0f, d.n.y);
                float depth = entry ? thickness : 0.12f;
                bar.transform.position = new Vector3(d.mid.x, 0.015f, d.mid.y);
                bar.transform.rotation = Quaternion.LookRotation(across.sqrMagnitude > 1e-6f ? across : Vector3.forward, Vector3.up);
                bar.transform.localScale = new Vector3(Mathf.Max(0.5f, d.width), 0.03f, depth);
                bar.GetComponent<MeshRenderer>().sharedMaterial = strip;
            }

            // walls: a strip of wall surface for every grid cell that touches a wall, cut round the doors and windows;
            // the strips of one straight wall form a group, and a group can have a covering of its own
            for (int r = 0; r < nr; r++)
            {
                var faces = new List<Vector2>();
                var normals = new List<Vector2>();
                void Take(Vector2 near)
                {
                    if (InfWallFace(near, out var fc, out var nm) && nm != Vector2.zero) { faces.Add(fc); normals.Add(nm); }
                }

                foreach (var spot in _iSpots[r])
                {
                    if (spot.corner)
                    {
                        var side = new Vector2(Mathf.Sign(spot.n.x), Mathf.Sign(spot.n.y));
                        if (Mathf.Abs(spot.n.x) > 0.2f) Take(spot.p - new Vector2(side.x * _gCell, 0f));
                        if (Mathf.Abs(spot.n.y) > 0.2f) Take(spot.p - new Vector2(0f, side.y * _gCell));
                    }
                    else Take(spot.p);
                }

                int count = faces.Count;
                if (count == 0) continue;
                var group = new int[count];
                for (int i = 0; i < count; i++) group[i] = -1;
                int groups = 0;
                var stack = new Stack<int>();
                for (int i = 0; i < count; i++)
                {
                    if (group[i] >= 0) continue;
                    group[i] = groups;
                    stack.Push(i);
                    while (stack.Count > 0)
                    {
                        int k = stack.Pop();
                        var tk = new Vector2(-normals[k].y, normals[k].x);
                        for (int j = 0; j < count; j++)
                        {
                            if (group[j] >= 0 || Vector2.Dot(normals[k], normals[j]) < 0.95f) continue;
                            var diff = faces[j] - faces[k];
                            if (Mathf.Abs(Vector2.Dot(diff, normals[k])) > 0.06f || Mathf.Abs(Vector2.Dot(diff, tk)) > _gCell * 1.6f) continue;
                            group[j] = groups;
                            stack.Push(j);
                        }
                    }

                    groups++;
                }

                int Nearest(Vector2 p, Vector2 n)
                {
                    int best = -1;
                    float bd = _gCell * 3f;
                    for (int i = 0; i < count; i++)
                    {
                        if (Vector2.Dot(normals[i], n) < 0.9f || Mathf.Abs(Vector2.Dot(faces[i] - p, n)) > 0.12f) continue;
                        float d = Vector2.Distance(faces[i], p);
                        if (d < bd) { bd = d; best = i; }
                    }

                    return best;
                }

                var items = new FinishItem[groups];
                for (int g = 0; g < groups; g++) items[g] = wallItems[r];
                foreach (var w in _finWalls)
                {
                    var wn = new Vector2(w.nx, w.nz);
                    var wp = new Vector2(w.x, w.z);
                    if (RoomAtPoint(wp + wn * 0.3f) != r) continue;
                    int hitIndex = Nearest(wp, wn);
                    if (hitIndex >= 0) items[group[hitIndex]] = w.id == "none" ? null : FinishCatalog.Find(w.id);
                }

                // how far the strip goes to one side of its middle: the last strip of a wall reaches the wall in the corner
                float Side(int i, float sign)
                {
                    float plain = _gCell * 0.8f;
                    var dir = new Vector2(-normals[i].y, normals[i].x) * sign;
                    for (int j = 0; j < count; j++)
                    {
                        if (j == i || group[j] != group[i]) continue;
                        float along = Vector2.Dot(faces[j] - faces[i], dir);
                        if (along > 0.01f && along < _gCell * 1.6f) return plain;
                    }

                    var from = faces[i] + normals[i] * 0.03f;
                    for (float s = plain; s <= plain + 0.25f; s += 0.01f)
                        if (InWall(from + dir * s)) return s;
                    return plain;
                }

                var accs = new Dictionary<FinishItem, MeshAcc>();
                for (int i = 0; i < count; i++)
                {
                    var item = items[group[i]];
                    if (item == null) continue;
                    if (!accs.TryGetValue(item, out var acc)) accs[item] = acc = new MeshAcc();
                    WallStripFace(acc, faces[i], normals[i], WallTopAt(faces[i], top), item.scale, 0.004f, Side(i, -1f), Side(i, 1f));
                }

                foreach (var pair in accs) if (pair.Value.v.Count > 0) FinishObject(_finishRoot.transform, "Walls " + r, pair.Value, pair.Key);

                if (_finishPage && _finSurfaceIdx == 1 && FinishWallSet && FinishRoom == r)
                {
                    int sel = Nearest(_finWallP, _finWallN);
                    if (sel >= 0)
                    {
                        var hl = new MeshAcc();
                        for (int i = 0; i < count; i++) if (group[i] == group[sel]) WallStripFace(hl, faces[i], normals[i], WallTopAt(faces[i], top), 1f, 0.01f, Side(i, -1f), Side(i, 1f));
                        MakeHighlight(hl);
                    }
                }
            }
        }

        void MakeHighlight(MeshAcc hl)
        {
            if (hl.v.Count == 0) return;
            var mesh = new Mesh { name = "Selected", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(hl.v); mesh.SetNormals(hl.n); mesh.SetUVs(0, hl.uv); mesh.SetTriangles(hl.t, 0); mesh.RecalculateBounds();
            var go = new GameObject("Selected", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(_finishRoot.transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            go.GetComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.25f, 0.6f, 1f, 0.35f) };
        }

        int CellRoom(int i, int j)
        {
            int s = _gState[j * _gNx + i];
            return s >= 0 && s < _gFillRoom.Length ? _gFillRoom[s] : -1;
        }

        bool InWall(Vector2 p)
        {
            var pts = Points();
            for (int i = 0; i + 1 < pts.Count && i < _walls.Count; i++)
                if (DistanceToSegment(p, pts[i], pts[i + 1]) <= thickness * 0.5f) return true;
            foreach (var w in _inner)
            {
                InnerEnds(w, out var a, out var b);
                if (DistanceToSegment(p, a, b) <= w.thickness * 0.5f) return true;
            }

            return false;
        }

        // how high the wall with this surface is: a low wall (a balcony parapet, a partition) is covered only to its own top
        float WallTopAt(Vector2 face, float top)
        {
            float best = 0.05f, found = top;
            var pts = Points();
            for (int i = 0; i + 1 < pts.Count && i < _walls.Count; i++)
            {
                float d = Mathf.Abs(DistanceToSegment(face, pts[i], pts[i + 1]) - thickness * 0.5f);
                if (d < best) { best = d; found = _walls[i].height; }
            }

            foreach (var w in _inner)
            {
                float d = Mathf.Abs(DistanceToSegment(face, new Vector2(w.x1, w.z1), new Vector2(w.x2, w.z2)) - Mathf.Max(w.thickness, 0.05f) * 0.5f);
                if (d < best) { best = d; found = w.height; }
            }

            return found;
        }

        // one vertical strip on the surface of the wall nearest to a point of the room, from the floor to the top, with the openings left out
        void WallStripFace(MeshAcc acc, Vector2 face, Vector2 normal, float top, float scale, float lift, float left, float right)
        {
            var tangent = new Vector2(-normal.y, normal.x);
            var n3 = new Vector3(normal.x, 0f, normal.y);
            var origin = new Vector3(face.x, 0f, face.y) + n3 * lift;
            var t3 = new Vector3(tangent.x, 0f, tangent.y);
            float u = Vector2.Dot(face, tangent);

            // the strip is cut at the very edge of a door or a window that ends inside it
            var cuts = new List<float> { -left, right };
            foreach (var d in _iDoors)
            {
                if (Mathf.Abs(Vector2.Dot(face - d.a, d.n)) > thickness * 0.5f + 0.25f || Mathf.Abs(Vector2.Dot(d.n, normal)) < 0.9f) continue;
                foreach (var end in new[] { d.a, d.b })
                {
                    float s = Vector2.Dot(end - face, tangent);
                    if (s > -left + 0.002f && s < right - 0.002f) cuts.Add(s);
                }
            }

            cuts.Sort();
            for (int c = 0; c + 1 < cuts.Count; c++)
            {
                float s0 = cuts[c], s1 = cuts[c + 1];
                if (s1 - s0 < 0.001f) continue;
                var middle = face + tangent * ((s0 + s1) * 0.5f);
                var spans = new List<Vector2> { new Vector2(0f, top - 0.01f) };
                foreach (var d in _iDoors)
                {
                    float len = Vector2.Distance(d.a, d.b);
                    float along = Vector2.Dot(middle - d.a, d.dir);
                    float lateral = Mathf.Abs(Vector2.Dot(middle - d.a, d.n));
                    if (lateral > thickness * 0.5f + 0.25f || along < 0f || along > len) continue;
                    float lo = d.window ? d.sill : 0f, hi = d.window ? d.sill + d.height : Mathf.Max(d.height, 2f);
                    var cut = new List<Vector2>();
                    foreach (var sp in spans)
                    {
                        if (hi <= sp.x || lo >= sp.y) { cut.Add(sp); continue; }
                        if (lo > sp.x) cut.Add(new Vector2(sp.x, lo));
                        if (hi < sp.y) cut.Add(new Vector2(hi, sp.y));
                    }

                    spans = cut;
                }

                foreach (var sp in spans)
                {
                    if (sp.y - sp.x < 0.01f) continue;
                    acc.Quad(origin + t3 * s0 + Vector3.up * sp.x, origin + t3 * s1 + Vector3.up * sp.x, origin + t3 * s1 + Vector3.up * sp.y, origin + t3 * s0 + Vector3.up * sp.y, n3,
                        new Vector2(u + s0, sp.x) / scale, new Vector2(u + s1, sp.x) / scale, new Vector2(u + s1, sp.y) / scale, new Vector2(u + s0, sp.y) / scale);
                }
            }
        }
    }
}
