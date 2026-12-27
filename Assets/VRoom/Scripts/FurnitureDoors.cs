using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace VRoom
{
    /// <summary>
    /// The doors and drawers of a piece of furniture. The model is one solid mesh: when it is opened for the first time its front is
    /// cut out along the doors, every door gets a back and a hinge, and the empty shelves behind are built. A closed piece shows the
    /// untouched model, so nothing changes until someone opens it.
    /// </summary>
    public sealed class FurnitureDoors : MonoBehaviour
    {
        const float Thick = 0.018f;      // of a door and of the walls inside
        const float Seconds = 0.65f;

        /// <summary>The cut model: made once for all the pieces of one model.</summary>
        public sealed class Cut
        {
            public Mesh body, inside;
            public List<Mesh> doors = new List<Mesh>(), boxes = new List<Mesh>();
            public List<Vector3> pivots = new List<Vector3>();
            public List<float> slides = new List<float>();
            public Material[] insideSkin;
            public List<Material[]> boxSkins = new List<Material[]>();
            public List<Material> materials = new List<Material>();
        }

        FurnitureUse _use;
        MeshFilter _model;
        Mesh _whole;
        Cut _cut;
        System.Threading.Tasks.Task _cutting;   // the model is being cut on another thread
        System.Action _finish;
        GameObject _parts;
        readonly List<Transform> _doors = new List<Transform>();
        Bounds _local;
        bool[] _open;       // of every door and drawer
        float[] _time;      // seconds from closed

        /// <summary>Is anything open?</summary>
        public bool IsOpen => _open != null && System.Array.IndexOf(_open, true) >= 0;

        public bool Opened(int door) => _open != null && _open[door];

        /// <summary>The middle of a door's front now, in the world: it goes with the door.</summary>
        public Vector3 FrontOf(int door)
        {
            var closed = FrontOf(_use, _local, door);
            return _cut != null ? _doors[door].TransformPoint(closed - _cut.pivots[door]) : transform.TransformPoint(closed);
        }

        /// <summary>The middle of the front of a closed door, in the piece's own axes.</summary>
        public static Vector3 FrontOf(FurnitureUse use, Bounds local, int door)
        {
            var d = use.doors[door];
            return FurnitureUse.At(local, (d.u0 + d.u1) * 0.5f, (d.v0 + d.v1) * 0.5f, 1f);
        }

        /// <summary>Opens or closes one door or drawer; null when the model cannot be cut.</summary>
        public static FurnitureDoors Toggle(GameObject piece, FurnitureUse use, Bounds local, Dictionary<string, Cut> known, string key, int door)
        {
            var doors = piece.GetComponent<FurnitureDoors>();
            if (doors == null)
            {
                var model = FurnitureUse.ModelOf(piece);
                if (model == null || use.doors == null) return null;
                doors = piece.AddComponent<FurnitureDoors>();
                doors._use = use;
                doors._local = local;
                doors._open = new bool[use.doors.Length];
                doors._time = new float[use.doors.Length];
                if (known.TryGetValue(key, out var cut)) doors.Begin(piece, model, use, cut);
                else
                {
                    // a big model takes up to half a second: the picture does not stop for it
                    var work = new Work(piece, model, use, local);
                    doors._cutting = System.Threading.Tasks.Task.Run(work.Cut);
                    doors._finish = () =>
                    {
                        if (!known.TryGetValue(key, out var made)) known[key] = made = work.Finish();
                        doors.Begin(piece, model, use, made);
                    };
                }
            }

            doors._open[door] = !doors._open[door];
            doors.enabled = true;
            if (doors._cut != null) doors.Show(true);
            return doors;
        }

        /// <summary>Shuts everything at once (the piece is picked up).</summary>
        public void ShutNow()
        {
            CloseAll();
            for (int i = 0; i < _doors.Count; i++)
            {
                // the buttons hang where the doors are
                _doors[i].localPosition = _cut.pivots[i];
                _doors[i].localRotation = Quaternion.identity;
            }

            if (_cut != null) Show(false);
            enabled = false;
        }

        void CloseAll()
        {
            System.Array.Clear(_open, 0, _open.Length);
            System.Array.Clear(_time, 0, _time.Length);
        }

        void Begin(GameObject piece, MeshFilter model, FurnitureUse use, Cut cut)
        {
            _model = model;
            _whole = model.sharedMesh;
            _cut = cut;
            var skin = model.GetComponent<MeshRenderer>().sharedMaterial;
            _parts = new GameObject("Doors");
            _parts.transform.SetParent(piece.transform, false);
            Part(_parts.transform, "Inside", cut.inside, cut.insideSkin);
            for (int i = 0; i < use.doors.Length; i++)
            {
                var door = new GameObject("Door " + (i + 1)).transform;
                door.SetParent(_parts.transform, false);
                door.localPosition = cut.pivots[i];
                Part(door, "Front", cut.doors[i], skin);
                Part(door, "Back", cut.boxes[i], cut.boxSkins[i]);
                _doors.Add(door);
            }
        }

        static void Part(Transform parent, string name, Mesh mesh, params Material[] skin)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            go.GetComponent<MeshRenderer>().sharedMaterials = skin;
        }

        void Show(bool parts)
        {
            if (_model != null) _model.sharedMesh = parts ? _cut.body : _whole;
            if (_parts != null) _parts.SetActive(parts);
        }

        void Update()
        {
            if (_cut == null)
            {
                if (!_cutting.IsCompleted) return;
                if (_cutting.IsFaulted) { Debug.LogException(_cutting.Exception); CloseAll(); enabled = false; return; }
                if (!IsOpen) { enabled = false; return; }   // closed again before it was ready
                _finish();
                _finish = null;
                Show(true);
            }

            FramePacer.Moves();
            bool moves = false, shut = true;
            for (int i = 0; i < _doors.Count; i++)
            {
                float end = _open[i] ? Seconds : 0f;
                _time[i] = Mathf.MoveTowards(_time[i], end, Time.deltaTime);
                moves |= _time[i] != end;
                shut &= _time[i] <= 0f && !_open[i];
                float t = Mathf.SmoothStep(0f, 1f, _time[i] / Seconds);
                switch (_use.doors[i].hinge)
                {
                    case FurnitureUse.Hinge.Left: _doors[i].localRotation = Quaternion.Euler(0f, 100f * t, 0f); break;
                    case FurnitureUse.Hinge.Right: _doors[i].localRotation = Quaternion.Euler(0f, -100f * t, 0f); break;
                    case FurnitureUse.Hinge.Bottom: _doors[i].localRotation = Quaternion.Euler(88f * t, 0f, 0f); break;
                    case FurnitureUse.Hinge.Top: _doors[i].localRotation = Quaternion.Euler(-85f * t, 0f, 0f); break;
                    default: _doors[i].localPosition = _cut.pivots[i] + Vector3.forward * (_cut.slides[i] * t); break;
                }
            }

            if (shut) Show(false);   // the untouched model again
            if (!moves) enabled = false;
        }

        // ---------------------------------------------------------------- cutting

        struct Corner
        {
            public Vector3 q;    // in the piece's own axes
            public Vector3 p, n; // as in the model
            public Vector4 t;
            public Vector2 uv;

            public static Corner Mix(in Corner a, in Corner b, float k) => new Corner
            {
                q = Vector3.Lerp(a.q, b.q, k), p = Vector3.Lerp(a.p, b.p, k), n = Vector3.Lerp(a.n, b.n, k).normalized,
                t = new Vector4(Mathf.Lerp(a.t.x, b.t.x, k), Mathf.Lerp(a.t.y, b.t.y, k), Mathf.Lerp(a.t.z, b.t.z, k), a.t.w), uv = Vector2.Lerp(a.uv, b.uv, k)
            };
        }

        // A part of the model that is being gathered.
        sealed class Piece
        {
            readonly List<Corner> _corners = new List<Corner>();
            readonly List<int> _triangles = new List<int>();
            int[] _known;           // the corner of the model -> the corner here, plus one

            public Piece(int corners) { _known = new int[corners]; }

            public void Add(int index, in Corner corner)
            {
                int at = _known[index] - 1;
                if (at < 0)
                {
                    at = _corners.Count;
                    _corners.Add(corner);
                    _known[index] = at + 1;
                }

                _triangles.Add(at);
            }

            public void Add(List<Corner> polygon)
            {
                int first = _corners.Count;
                _corners.AddRange(polygon);
                for (int i = 1; i + 1 < polygon.Count; i++) { _triangles.Add(first); _triangles.Add(first + i); _triangles.Add(first + i + 1); }
            }

            Vector3[] _p, _n;
            Vector4[] _t;
            Vector2[] _uv;

            // With a matrix the part leaves the model's axes for the piece's own ones, round its hinge.
            public void Fill(Matrix4x4? toPiece, Vector3 pivot)
            {
                _known = null;
                int n = _corners.Count;
                var p = new Vector3[n];
                var nn = new Vector3[n];
                var t = new Vector4[n];
                var uv = new Vector2[n];
                for (int i = 0; i < n; i++)
                {
                    var c = _corners[i];
                    uv[i] = c.uv;
                    if (toPiece.HasValue)
                    {
                        p[i] = c.q - pivot;
                        nn[i] = toPiece.Value.MultiplyVector(c.n).normalized;
                        var side = toPiece.Value.MultiplyVector(c.t).normalized;
                        t[i] = new Vector4(side.x, side.y, side.z, c.t.w);
                    }
                    else { p[i] = c.p; nn[i] = c.n; t[i] = c.t; }
                }

                if (toPiece.HasValue && toPiece.Value.determinant < 0f)
                    for (int i = 0; i + 2 < _triangles.Count; i += 3) (_triangles[i], _triangles[i + 1]) = (_triangles[i + 1], _triangles[i]);
                _p = p;
                _n = nn;
                _t = t;
                _uv = uv;
            }

            public Mesh ToMesh(string name, bool tangents)
            {
                var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32, vertices = _p, normals = _n, uv = _uv };
                if (tangents) mesh.tangents = _t;
                mesh.SetTriangles(_triangles, 0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        // A box that is cut out of the model.
        struct Region
        {
            public Vector3 lo, hi;

            public bool Apart(in Vector3 a, in Vector3 b, in Vector3 c)
            {
                for (int k = 0; k < 3; k++)
                    if ((a[k] <= lo[k] && b[k] <= lo[k] && c[k] <= lo[k]) || (a[k] >= hi[k] && b[k] >= hi[k] && c[k] >= hi[k])) return true;
                return false;
            }

            public bool Holds(in Vector3 a)
            {
                for (int k = 0; k < 3; k++) if (a[k] < lo[k] || a[k] > hi[k]) return false;
                return true;
            }

            // What of the polygon is in the box; the rest goes to the list.
            public List<Corner> Take(List<Corner> polygon, List<List<Corner>> rest)
            {
                for (int k = 0; k < 3 && polygon != null; k++)
                {
                    polygon = Split(polygon, k, lo[k], 1f, rest);
                    if (polygon != null) polygon = Split(polygon, k, hi[k], -1f, rest);
                }

                return polygon;
            }

            static List<Corner> Split(List<Corner> polygon, int axis, float at, float sign, List<List<Corner>> rest)
            {
                List<Corner> kept = new List<Corner>(), off = new List<Corner>();
                for (int i = 0; i < polygon.Count; i++)
                {
                    Corner a = polygon[i], b = polygon[(i + 1) % polygon.Count];
                    float da = (a.q[axis] - at) * sign, db = (b.q[axis] - at) * sign;
                    if (da >= 0f) kept.Add(a);
                    if (da <= 0f) off.Add(a);
                    if ((da > 0f && db < 0f) || (da < 0f && db > 0f))
                    {
                        var m = Corner.Mix(a, b, da / (da - db));
                        kept.Add(m);
                        off.Add(m);
                    }
                }

                if (off.Count >= 3) rest.Add(off);
                return kept.Count >= 3 ? kept : null;
            }
        }

        // Cutting one model: what it needs is read on the main thread, the work runs on another one, the meshes are made on the main one.
        sealed class Work
        {
            readonly FurnitureUse use;
            readonly Bounds local;
            readonly Material skin;
            readonly Matrix4x4 toPiece;
            readonly Vector3[] p, n;
            readonly Vector4[] t;
            readonly Vector2[] uv;
            readonly int[] triangles;
            Piece body;
            Piece[] doors;
            readonly Boxes inside = new Boxes();
            readonly List<Boxes> backs = new List<Boxes>();
            readonly List<Vector3> pivots = new List<Vector3>();
            readonly List<float> slides = new List<float>();

            public Work(GameObject piece, MeshFilter model, FurnitureUse use, Bounds local)
            {
                this.use = use;
                this.local = local;
                skin = model.GetComponent<MeshRenderer>().sharedMaterial;
                toPiece = piece.transform.worldToLocalMatrix * model.transform.localToWorldMatrix;
                var mesh = model.sharedMesh;
                p = mesh.vertices;
                n = mesh.normals;
                t = mesh.tangents;
                uv = mesh.uv;
                triangles = mesh.triangles;
            }

            public void Cut()
            {
                var all = new Corner[p.Length];
                for (int i = 0; i < p.Length; i++)
                    all[i] = new Corner { p = p[i], q = toPiece.MultiplyPoint3x4(p[i]), n = i < n.Length ? n[i] : Vector3.up, t = i < t.Length ? t[i] : new Vector4(1f, 0f, 0f, 1f), uv = i < uv.Length ? uv[i] : Vector2.zero };
                float flip = toPiece.determinant < 0f ? -1f : 1f;

                int count = use.doors.Length;
                var fronts = new Region[count];
                var holes = new Region[count];
                var faces = new float[count];
                for (int d = 0; d < count; d++)
                {
                    var door = use.doors[d];
                    Vector3 a = FurnitureUse.At(local, door.u1, door.v0, 0f), b = FurnitureUse.At(local, door.u0, door.v1, 1f);
                    faces[d] = FaceOf(all, triangles, a, b, flip);
                    // the edge of the piece itself belongs to the door
                    float x0 = door.u1 > 0.995f ? a.x - 0.01f : a.x, x1 = door.u0 < 0.005f ? b.x + 0.01f : b.x, y1 = door.v1 > 0.995f ? b.y + 0.01f : b.y;
                    fronts[d] = new Region { lo = new Vector3(x0, a.y, faces[d] - Thick), hi = new Vector3(x1, y1, local.max.z + 0.05f) };
                    // a refrigerator and an oven have thick walls
                    float wall = door.inside == FurnitureUse.Inside.Shelves ? Thick : door.inside == FurnitureUse.Inside.Oven ? 0.052f : 0.036f;
                    float rear = door.inside == FurnitureUse.Inside.Shelves ? 0.02f : door.inside == FurnitureUse.Inside.Oven ? 0.12f : 0.06f;
                    holes[d] = new Region { lo = new Vector3(a.x + wall, a.y + wall, local.min.z + rear), hi = new Vector3(b.x - wall, b.y - wall, faces[d] - Thick) };
                }

                body = new Piece(all.Length);
                doors = new Piece[count];
                for (int d = 0; d < count; d++) doors[d] = new Piece(all.Length);
                List<List<Corner>> rest = new List<List<Corner>>(), next = new List<List<Corner>>();
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    int ia = triangles[i], ib = triangles[i + 1], ic = triangles[i + 2];
                    Vector3 a = all[ia].q, b = all[ib].q, c = all[ic].q;
                    bool touched = false, done = false;
                    for (int d = 0; d < count && !done; d++)
                    {
                        if (!fronts[d].Apart(a, b, c))
                        {
                            touched = true;
                            if (fronts[d].Holds(a) && fronts[d].Holds(b) && fronts[d].Holds(c))
                            {
                                doors[d].Add(ia, all[ia]); doors[d].Add(ib, all[ib]); doors[d].Add(ic, all[ic]);
                                done = true;
                            }
                        }
                        else if (!use.basin && !holes[d].Apart(a, b, c)) touched = true;
                    }

                    if (done) continue;
                    if (!touched) { body.Add(ia, all[ia]); body.Add(ib, all[ib]); body.Add(ic, all[ic]); continue; }

                    rest.Clear();
                    rest.Add(new List<Corner> { all[ia], all[ib], all[ic] });
                    for (int d = 0; d < count; d++)
                    {
                        next.Clear();
                        foreach (var polygon in rest) { var taken = fronts[d].Take(polygon, next); if (taken != null) doors[d].Add(taken); }
                        (rest, next) = (next, rest);
                        if (use.basin) continue;
                        next.Clear();
                        foreach (var polygon in rest) holes[d].Take(polygon, next);   // what fills the inside of the model goes away
                        (rest, next) = (next, rest);
                    }

                    foreach (var polygon in rest) body.Add(polygon);
                }

                body.Fill(null, Vector3.zero);
                for (int d = 0; d < count; d++)
                {
                    var door = use.doors[d];
                    Region f = fronts[d], h = holes[d];
                    float face = faces[d];
                    float left = Mathf.Min(f.hi.x, local.max.x), right = Mathf.Max(f.lo.x, local.min.x), top = Mathf.Min(f.hi.y, local.max.y), bottom = f.lo.y;
                    var pivot = door.hinge == FurnitureUse.Hinge.Left ? new Vector3(left, 0f, face)
                        : door.hinge == FurnitureUse.Hinge.Right ? new Vector3(right, 0f, face)
                        : door.hinge == FurnitureUse.Hinge.Top ? new Vector3(0f, top, face)
                        : door.hinge == FurnitureUse.Hinge.Bottom ? new Vector3(0f, bottom, face) : Vector3.zero;
                    pivots.Add(pivot);
                    doors[d].Fill(toPiece, pivot);

                    // the back of the door, and the box of a drawer
                    const float Hair = 0.0015f;
                    bool oven = door.inside == FurnitureUse.Inside.Oven, cold = !oven && door.inside != FurnitureUse.Inside.Shelves;
                    var walls = oven ? Skin.Enamel : cold ? Skin.White : Skin.Plain;
                    var back = new Boxes { offset = -pivot, skin = walls };
                    back.Box(new Vector3(right + Hair, bottom + Hair, face - Thick), new Vector3(left - Hair, top - Hair, face - Hair * 1.5f), front: false);
                    float depth = face - Thick - h.lo.z, slide = 0f;
                    if (door.hinge == FurnitureUse.Hinge.Drawer)
                    {
                        slide = Mathf.Min(depth * 0.75f, 0.42f);
                        const float Wall = 0.012f, Play = 0.008f;
                        float x0 = h.lo.x + Play, x1 = h.hi.x - Play, y0 = h.lo.y + Play, z0 = h.lo.z + Play, z1 = face - Thick;
                        float y1 = door.flat ? y0 + 0.04f : Mathf.Min(y0 + (h.hi.y - h.lo.y) * 0.72f, y0 + 0.24f);
                        back.Box(new Vector3(x0, y0, z0), new Vector3(x1, y0 + Wall, z1));
                        back.Box(new Vector3(x0, y0, z0), new Vector3(x0 + Wall, y1, z1));
                        back.Box(new Vector3(x1 - Wall, y0, z0), new Vector3(x1, y1, z1));
                        back.Box(new Vector3(x0, y0, z0), new Vector3(x1, y1, z0 + Wall));
                    }

                    if (cold) FridgeInside.Door(back, h.lo, h.hi, door.inside);
                    if (oven) OvenInside.Door(back, h.lo, h.hi);
                    slides.Add(slide);
                    backs.Add(back);

                    // the empty room behind the door, seen from the front, and the edge round it
                    inside.skin = walls;
                    inside.Room(h.lo, h.hi);
                    inside.Frame(new Vector2(right + Hair, bottom + Hair), new Vector2(left - Hair, top - Hair), h.lo, h.hi, face - Thick);
                    if (cold) FridgeInside.Room(inside, h.lo, h.hi, door.inside);
                    else if (oven) OvenInside.Room(inside, h.lo, h.hi);
                    else if (door.hinge != FurnitureUse.Hinge.Drawer) Shelves(inside, h, use, d);
                }

            }

            public FurnitureDoors.Cut Finish()
            {
                var cut = new FurnitureDoors.Cut { body = body.ToMesh("Opened body", t.Length > 0), inside = inside.ToMesh("Inside"), pivots = pivots, slides = slides };
                foreach (var door in doors) cut.doors.Add(door.ToMesh("Door front", t.Length > 0));
                foreach (var back in backs) cut.boxes.Add(back.ToMesh("Door back"));

                var plain = new List<Mesh>();   // the shelves take the colour of their own doors
                for (int d = 0; d < doors.Length; d++) if (use.doors[d].inside == FurnitureUse.Inside.Shelves) plain.Add(cut.doors[d]);
                var made = new Dictionary<Skin, Material>();
                Material[] Of(Boxes boxes)
                {
                    var list = new List<Material>();
                    foreach (var kind in boxes.Skins)
                    {
                        if (!made.TryGetValue(kind, out var material))
                        {
                            made[kind] = material = kind == Skin.Plain ? InsideMaterial(skin, plain) : kind >= Skin.Enamel ? OvenInside.Material(kind) : FridgeInside.Material(kind);
                            cut.materials.Add(material);
                        }

                        list.Add(material);
                    }

                    return list.ToArray();
                }

                cut.insideSkin = Of(inside);
                foreach (var back in backs) cut.boxSkins.Add(Of(back));
                return cut;
            }
        }

        static void Shelves(Boxes inside, Region h, FurnitureUse use, int index)
        {
            float height = h.hi.y - h.lo.y, z1 = h.hi.z - 0.025f;
            void Shelf(float y) => inside.Box(new Vector3(h.lo.x, y - Thick * 0.5f, h.lo.z), new Vector3(h.hi.x, y + Thick * 0.5f, z1));
            if (height > 1.5f && index == 0)
            {
                // the first door of a wardrobe: a shelf above and a rail for the hangers
                float y = h.hi.y - 0.32f, z = (h.lo.z + z1) * 0.5f;
                Shelf(y);
                Shelf(h.lo.y + 0.28f);
                inside.Box(new Vector3(h.lo.x, y - 0.085f, z - 0.0125f), new Vector3(h.hi.x, y - 0.06f, z + 0.0125f));
                return;
            }

            int rooms = Mathf.Max(1, Mathf.RoundToInt(height / 0.36f));
            if (use.basin) rooms = Mathf.Min(rooms, 2);   // the basin hangs into the upper half
            for (int i = 1; i < rooms; i++) Shelf(h.lo.y + height * (use.basin ? 0.36f : (float)i / rooms));
        }

        // The plane of a door: the depth where most of its front lies.
        static float FaceOf(Corner[] all, int[] triangles, Vector3 lo, Vector3 hi, float flip)
        {
            const float Layer = 0.003f;
            var areas = new Dictionary<int, float>();
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                Vector3 a = all[triangles[i]].q, b = all[triangles[i + 1]].q, c = all[triangles[i + 2]].q, m = (a + b + c) / 3f;
                if (m.x < lo.x || m.x > hi.x || m.y < lo.y || m.y > hi.y || m.z < (lo.z + hi.z) * 0.5f) continue;
                var normal = Vector3.Cross(b - a, c - a) * flip;
                float area = normal.magnitude;
                if (area < 1e-12f || normal.z < area * 0.9f) continue;
                int layer = Mathf.RoundToInt(m.z / Layer);
                areas.TryGetValue(layer, out float sum);
                areas[layer] = sum + area;
            }

            int best = Mathf.RoundToInt(hi.z / Layer);
            float most = 0f;
            foreach (var pair in areas)
            {
                areas.TryGetValue(pair.Key - 1, out float under);
                areas.TryGetValue(pair.Key + 1, out float over);
                if (pair.Value + under + over > most) { most = pair.Value + under + over; best = pair.Key; }
            }

            return best * Layer;
        }

        // The colour inside is the middle colour of the doors, a little lighter.
        static Material InsideMaterial(Material skin, List<Mesh> doors)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            var colour = new Color(0.86f, 0.84f, 0.81f);
            var texture = (skin.HasProperty("baseColorTexture") ? skin.GetTexture("baseColorTexture") : null) ?? (skin.HasProperty("_BaseMap") ? skin.GetTexture("_BaseMap") : null);
            if (texture != null)
            {
                const int Side = 128;
                var small = RenderTexture.GetTemporary(Side, Side, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var before = RenderTexture.active;
                Graphics.Blit(texture, small);
                RenderTexture.active = small;
                var read = new Texture2D(Side, Side, TextureFormat.RGBA32, false);
                read.ReadPixels(new Rect(0f, 0f, Side, Side), 0, 0);
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(small);
                Vector3 sum = Vector3.zero;
                int n = 0;
                foreach (var door in doors)
                {
                    var uv = door.uv;
                    for (int i = 0; i < uv.Length; i += Mathf.Max(1, uv.Length / 400))
                    {
                        // glTF keeps the picture upside down
                        var c = read.GetPixelBilinear(uv[i].x, skin.HasProperty("baseColorTexture") ? 1f - uv[i].y : uv[i].y);
                        sum += new Vector3(c.r, c.g, c.b);
                        n++;
                    }
                }

                Destroy(read);
                if (n > 0) { sum /= n; colour = Color.Lerp(new Color(sum.x, sum.y, sum.z), Color.white, 0.12f); }
            }

            material.color = colour;
            material.SetFloat("_Smoothness", 0.2f);
            return material;
        }

        /// <summary>What a box inside is made of.</summary>
        public enum Skin { Plain, White, Panel, Trim, Lamp, Glass, Enamel, Steel, Tray, Pane, Bulb }

        // Plain boxes with flat sides.
        public sealed class Boxes
        {
            public Vector3 offset;
            public Skin skin;           // of the boxes that are added next
            readonly SortedDictionary<Skin, List<int>> _parts = new SortedDictionary<Skin, List<int>>();
            readonly List<Vector3> _v = new List<Vector3>(), _n = new List<Vector3>();

            /// <summary>The materials that are used, in the order of the parts of the mesh.</summary>
            public IEnumerable<Skin> Skins => _parts.Keys;

            void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 look)
            {
                int i = _v.Count;
                _v.Add(a + offset); _v.Add(b + offset); _v.Add(c + offset); _v.Add(d + offset);
                for (int k = 0; k < 4; k++) _n.Add(look);
                bool right = Vector3.Dot(Vector3.Cross(b - a, c - a), look) > 0f;
                if (!_parts.TryGetValue(skin, out var triangles)) _parts[skin] = triangles = new List<int>();
                triangles.AddRange(right ? new[] { i, i + 1, i + 2, i, i + 2, i + 3 } : new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
            }

            void Sides(Vector3 lo, Vector3 hi, float way, bool front)
            {
                Vector3 P(int x, int y, int z) => new Vector3(x == 0 ? lo.x : hi.x, y == 0 ? lo.y : hi.y, z == 0 ? lo.z : hi.z);
                Face(P(0, 0, 0), P(0, 1, 0), P(0, 1, 1), P(0, 0, 1), Vector3.left * way);
                Face(P(1, 0, 0), P(1, 1, 0), P(1, 1, 1), P(1, 0, 1), Vector3.right * way);
                Face(P(0, 0, 0), P(1, 0, 0), P(1, 0, 1), P(0, 0, 1), Vector3.down * way);
                Face(P(0, 1, 0), P(1, 1, 0), P(1, 1, 1), P(0, 1, 1), Vector3.up * way);
                Face(P(0, 0, 0), P(1, 0, 0), P(1, 1, 0), P(0, 1, 0), Vector3.back * way);
                if (front) Face(P(0, 0, 1), P(1, 0, 1), P(1, 1, 1), P(0, 1, 1), Vector3.forward * way);
            }

            public void Box(Vector3 lo, Vector3 hi, bool front = true) => Sides(lo, hi, 1f, front);

            /// <summary>A straight wire from one point to another; r is half of its width.</summary>
            public void Rod(Vector3 a, Vector3 b, float r)
            {
                var along = (b - a).normalized;
                var side = Vector3.Cross(along, Mathf.Abs(along.y) < 0.9f ? Vector3.up : Vector3.right).normalized * r;
                var up = Vector3.Cross(side, along).normalized * r;
                Face(a + side + up, b + side + up, b + side - up, a + side - up, side / r);
                Face(a - side + up, b - side + up, b - side - up, a - side - up, -side / r);
                Face(a + side + up, b + side + up, b - side + up, a - side + up, up / r);
                Face(a + side - up, b + side - up, b - side - up, a - side - up, -up / r);
                Face(a + side + up, a - side + up, a - side - up, a + side - up, -along);
                Face(b + side + up, b - side + up, b - side - up, b + side - up, along);
            }

            /// <summary>A box seen from within, open to the front.</summary>
            public void Room(Vector3 lo, Vector3 hi) => Sides(lo, hi, -1f, false);

            /// <summary>The flat edge between the outline of a door and the room behind it.</summary>
            public void Frame(Vector2 lo, Vector2 hi, Vector3 inLo, Vector3 inHi, float z)
            {
                void Bar(float x0, float y0, float x1, float y1)
                {
                    if (x1 > x0 && y1 > y0) Face(new Vector3(x0, y0, z), new Vector3(x1, y0, z), new Vector3(x1, y1, z), new Vector3(x0, y1, z), Vector3.forward);
                }

                Bar(lo.x, lo.y, hi.x, inLo.y);
                Bar(lo.x, inHi.y, hi.x, hi.y);
                Bar(lo.x, inLo.y, inLo.x, inHi.y);
                Bar(inHi.x, inLo.y, hi.x, inHi.y);
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(_v);
                mesh.SetNormals(_n);
                mesh.subMeshCount = _parts.Count;
                int part = 0;
                foreach (var triangles in _parts.Values) mesh.SetTriangles(triangles, part++);
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
