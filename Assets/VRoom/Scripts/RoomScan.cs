using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Measures a room from a 3D scan. A scan is one torn skin: what the camera did not see is a hole, and the walls, the floor and the
    /// furniture are one piece. Only the geometry is taken from it: the outline and the height of the room, its doors and windows
    /// (RoomScan.Openings.cs), where its radiators and lamps are (RoomScan.Fixtures.cs) and where the large pieces of furniture stand
    /// (RoomScan.Things.cs). Its photos and its models are left behind. Plain numbers only, so it runs beside the main thread.
    /// </summary>
    public sealed partial class RoomScan
    {
        /// <summary>A wall of the room as it was measured: the inner surface from a to b, the room on the left side.</summary>
        public sealed class WallLine
        {
            public Vector2 a, b;          // corners of the room
            public Vector2 dir, normal;   // along the wall, and out of it into the room
            public float length;
            // the surface of the scan itself: it may lean a little from the straightened wall
            public Vector2 realNormal;
            public float realOffset;

            /// <summary>How far a point is from the surface of the wall: positive in the room, negative behind the wall.</summary>
            public float Depth(Vector2 p) => Vector2.Dot(realNormal, p) - realOffset;
            public float Along(Vector2 p) => Vector2.Dot(p - a, dir);
        }

        public sealed class Hole
        {
            public int wall;
            public float from, to, bottom, top;
            public bool window;
            public float score;
            public Color color;       // of a door, as the scan shows it
            public bool hingeAtEnd;   // a door: its handle is on the side of `from`
            public bool inward = true;   // a door: it opens into the room
            public bool open;            // a door: the scan shows only its hole, not its leaf
        }

        public readonly List<WallLine> Walls = new List<WallLine>();
        public readonly List<Hole> Openings = new List<Hole>();
        /// <summary>The mirrors on the walls: a scan has the room behind them.</summary>
        public readonly List<Hole> Mirrors = new List<Hole>();
        /// <summary>The posts that stand in the room from the floor to the ceiling or to a beam: two opposite corners of each.</summary>
        public readonly List<(Vector2 lo, Vector2 hi)> Columns = new List<(Vector2 lo, Vector2 hi)>();
        public float Height { get; private set; }

        // the scan, turned so that its walls run along the axes, with the floor at zero
        Vector3[] _v;
        Vector2[] _uv;
        int[] _t, _mat;
        Vector3[] _n;       // of every triangle
        float[] _area;
        List<ScanFile.Material> _materials;

        // what a triangle belongs to
        const int Gone = -1, Furniture = 0, Floor = 1, Ceiling = 2, FirstWall = 3;
        int[] _part;

        /// <summary>A picture of the scan. Its first pixel is the lower left one.</summary>
        public sealed class Picture
        {
            public int w, h;
            public Color32[] px;
        }

        Picture[] _pictures;

        /// <summary>Said while the work goes on.</summary>
        public Action<string> Progress;
        void Say(string text) => Progress?.Invoke(text);

        public RoomScan(ScanFile file, Picture[] pictures)
        {
            _v = file.V.ToArray();
            _uv = file.Uv.ToArray();
            _t = file.T.ToArray();
            _mat = file.TriangleMaterial.ToArray();
            _materials = file.Materials;
            _pictures = pictures;
        }

        /// <summary>The whole work. <see cref="ScanException"/> says what is wrong with the scan.</summary>
        public void Run()
        {
            Say("Вимірюю кімнату…");
            Normals();
            Straighten();
            FloorAndCeiling();
            Shape();
            Sort();
            Say("Шукаю двері та вікна…");
            Project();
            FindOpenings();
            Say("Шукаю батареї, світильники і меблі…");
            FindRadiators();
            FindThings();
            FindColumns();
            FindLamps();
        }

        int Triangles => _t.Length / 3;
        Vector3 Centre(int k) => (_v[_t[k * 3]] + _v[_t[k * 3 + 1]] + _v[_t[k * 3 + 2]]) / 3f;
        static Vector2 Plan(Vector3 p) => new Vector2(p.x, p.z);

        void Normals()
        {
            _n = new Vector3[Triangles];
            _area = new float[Triangles];
            for (int k = 0; k < Triangles; k++)
            {
                var a = _v[_t[k * 3]];
                var cross = Vector3.Cross(_v[_t[k * 3 + 1]] - a, _v[_t[k * 3 + 2]] - a);
                float length = cross.magnitude;
                _area[k] = length * 0.5f;
                _n[k] = length > 1e-12f ? cross / length : Vector3.up;
            }
        }

        // ---------------------------------------------------------------- where the walls, the floor and the ceiling are

        // Turns the scan so that most of its upright surface looks along an axis.
        void Straighten()
        {
            const int bins = 360;   // a quarter of a turn
            var found = new float[bins];
            for (int k = 0; k < Triangles; k++)
            {
                if (Mathf.Abs(_n[k].y) > 0.3f) continue;
                float at = Mathf.Repeat(Mathf.Atan2(_n[k].z, _n[k].x) * Mathf.Rad2Deg, 90f);
                found[Mathf.Min(bins - 1, (int)(at * bins / 90f))] += _area[k];
            }

            int best = 0;
            float most = -1f;
            for (int i = 0; i < bins; i++)
            {
                float sum = 0f;
                for (int d = -6; d <= 6; d++) sum += found[(i + d + bins) % bins] * (7 - Mathf.Abs(d));
                if (sum > most) { most = sum; best = i; }
            }

            float turn = (best + 0.5f) * 90f / bins;
            float shift = 0f, weight = 0f;
            for (int k = 0; k < Triangles; k++)
            {
                if (Mathf.Abs(_n[k].y) > 0.3f) continue;
                float off = Mathf.DeltaAngle(turn * 4f, Mathf.Atan2(_n[k].z, _n[k].x) * Mathf.Rad2Deg * 4f) / 4f;
                if (Mathf.Abs(off) > 4f) continue;
                shift += off * _area[k];
                weight += _area[k];
            }

            if (weight > 0f) turn += shift / weight;
            if (turn > 45f) turn -= 90f;
            float cos = Mathf.Cos(turn * Mathf.Deg2Rad), sin = Mathf.Sin(turn * Mathf.Deg2Rad);
            Vector3 Turned(Vector3 p) => new Vector3(p.x * cos + p.z * sin, p.y, -p.x * sin + p.z * cos);
            for (int i = 0; i < _v.Length; i++) _v[i] = Turned(_v[i]);
            for (int k = 0; k < _n.Length; k++) _n[k] = Turned(_n[k]);
        }

        bool _ceilingSeen;

        void FloorAndCeiling()
        {
            float low = float.MaxValue, high = float.MinValue;
            foreach (var p in _v) { low = Mathf.Min(low, p.y); high = Mathf.Max(high, p.y); }
            if (high - low < 0.5f || high - low > 12f) throw new ScanException("Це не схоже на скан кімнати: висота " + (high - low).ToString("0.0") + " м.");

            const float step = 0.02f;
            int bins = Mathf.CeilToInt((high - low) / step) + 1;
            float[] up = new float[bins], down = new float[bins];
            float side = 0f;
            for (int k = 0; k < Triangles; k++)
            {
                int i = Mathf.Clamp((int)((Centre(k).y - low) / step), 0, bins - 1);
                if (_n[k].y > 0.85f) up[i] += _area[k];
                else if (_n[k].y < -0.85f) down[i] += _area[k];
                else if (Mathf.Abs(_n[k].y) < 0.3f) side += _area[k];
            }

            float At(float[] a, int i) { float s = 0f; for (int d = -2; d <= 2; d++) if (i + d >= 0 && i + d < bins) s += a[i + d]; return s; }
            float mostUp = 0f, mostDown = 0f;
            int ceilingFrom = Mathf.CeilToInt(1.7f / step);
            for (int i = 0; i < bins; i++) mostUp = Mathf.Max(mostUp, At(up, i));
            if (mostUp < 0.3f || side < 2f) throw new ScanException("Це не схоже на скан кімнати: не видно підлоги або стін.");
            int floor = 0;
            while (At(up, floor) < mostUp * 0.3f) floor++;
            while (floor + 1 < bins && At(up, floor + 1) > At(up, floor)) floor++;
            float floorY = Mean(low + (floor + 0.5f) * step, true);

            int ceiling = -1;
            for (int i = floor + ceilingFrom; i < bins; i++) mostDown = Mathf.Max(mostDown, At(down, i));
            if (mostDown > 0.6f)
            {
                ceiling = bins - 1;
                while (At(down, ceiling) < mostDown * 0.4f) ceiling--;
                while (ceiling - 1 >= 0 && At(down, ceiling - 1) > At(down, ceiling)) ceiling--;
            }

            _ceilingSeen = ceiling >= 0;
            if (_ceilingSeen) Height = Mean(low + (ceiling + 0.5f) * step, false) - floorY;
            else
            {
                // scanned without a ceiling: the walls end where most of their surface ends, whether they are of two triangles or of thousands
                var surface = new float[bins];
                int points = 0;
                float part = 0f;
                Action<Vector3> count = p => points++, add = p => surface[Mathf.Clamp((int)((p.y - low) / step), 0, bins - 1)] += part;
                for (int k = 0; k < Triangles; k++)
                {
                    if (Mathf.Abs(_n[k].y) >= 0.3f) continue;
                    points = 0;
                    Spread(k, 0.05f, count);
                    part = _area[k] / points;
                    Spread(k, 0.05f, add);
                }

                float left = side * 0.985f;
                int at = 0;
                while (at < bins - 1 && (left -= surface[at]) > 0f) at++;
                Height = Mathf.Clamp(low + (at + 0.5f) * step - floorY, 2.2f, 4f);
            }

            Height = Mathf.Clamp(Height, 1.8f, 8f);
            for (int i = 0; i < _v.Length; i++) _v[i].y -= floorY;

            float Mean(float about, bool floorSide)
            {
                float sum = 0f, weight = 0f;
                for (int k = 0; k < Triangles; k++)
                {
                    if (floorSide ? _n[k].y < 0.85f : _n[k].y > -0.85f) continue;
                    float y = Centre(k).y;
                    if (Mathf.Abs(y - about) > 0.05f) continue;
                    sum += y * _area[k];
                    weight += _area[k];
                }

                return weight > 0f ? sum / weight : about;
            }
        }

        // ---------------------------------------------------------------- the outline of the room

        const float Cell = 0.05f;

        // Calls with points that lie on a triangle not further than `step` from each other.
        void Spread(int k, float step, Action<Vector3> point)
        {
            Vector3 a = _v[_t[k * 3]], b = _v[_t[k * 3 + 1]], c = _v[_t[k * 3 + 2]];
            float longest = Mathf.Sqrt(Mathf.Max((b - a).sqrMagnitude, (c - b).sqrMagnitude, (a - c).sqrMagnitude));
            int n = Mathf.Clamp(Mathf.CeilToInt(longest / step), 1, 400);
            for (int i = 0; i <= n; i++)
                for (int j = 0; j <= n - i; j++) point(a + (b - a) * ((float)i / n) + (c - a) * ((float)j / n));
        }

        // The ceiling shows the room best: nothing stands in front of it. The floor adds what the ceiling lacks.
        void Shape()
        {
            Vector2 lo = new Vector2(float.MaxValue, float.MaxValue), hi = -lo;
            foreach (var p in _v) { lo = Vector2.Min(lo, Plan(p)); hi = Vector2.Max(hi, Plan(p)); }
            if (hi.x - lo.x > 60f || hi.y - lo.y > 60f) throw new ScanException("Скан завеликий: " + (hi.x - lo.x).ToString("0") + " × " + (hi.y - lo.y).ToString("0") + " м. Потрібен скан однієї кімнати.");
            const float margin = 1f;
            lo -= Vector2.one * margin;
            int nx = Mathf.CeilToInt((hi.x - lo.x + margin) / Cell), nz = Mathf.CeilToInt((hi.y - lo.y + margin) / Cell);
            var mask = new bool[nx * nz];
            float seen = 0f;
            for (int k = 0; k < Triangles; k++)
            {
                float y = Centre(k).y;
                bool take = _ceilingSeen && _n[k].y < -0.5f && Mathf.Abs(y - Height) < 0.1f;   // the top of a window niche is lower
                if (take) seen += _area[k];
                take |= _n[k].y > 0.5f && y < 0.12f;
                take |= !_ceilingSeen && _n[k].y > 0.5f && y < 0.78f;   // without a ceiling the tops of the furniture stand for it; window sills are higher
                if (!take) continue;
                Spread(k, Cell * 0.5f, p => mask[Mathf.Clamp((int)((p.z - lo.y) / Cell), 0, nz - 1) * nx + Mathf.Clamp((int)((p.x - lo.x) / Cell), 0, nx - 1)] = true);
            }

            mask = Grow(mask, nx, nz, 5, true);
            mask = Grow(mask, nx, nz, 5, false);
            FillInside(mask, nx, nz);
            mask = Grow(mask, nx, nz, 4, false);   // narrow tongues (a window niche) are not the room
            mask = Grow(mask, nx, nz, 4, true);
            int size = Largest(mask, nx, nz);
            if (size * Cell * Cell < 1.5f) throw new ScanException("Не вдалося розпізнати кімнату: на скані замало підлоги та стелі.");

            TakeCorners(mask, nx, nz, lo);
            var outline = Outline(mask, nx, nz);
            for (int i = 0; i < outline.Count; i++) outline[i] = lo + outline[i] * Cell;
            var corners = Simplify(outline, 0.13f);
            MakeWalls(corners);
        }

        // A curtain or a cupboard can hide a corner of the ceiling and of the floor. When things stand in the missing corner, it is a part of
        // the room; the place of a column or of a neighbour's room is empty, for the scan never looks inside them.
        void TakeCorners(bool[] mask, int nx, int nz, Vector2 lo)
        {
            int x0 = nx, x1 = -1, z0 = nz, z1 = -1;
            for (int i = 0; i < mask.Length; i++)
                if (mask[i]) { x0 = Mathf.Min(x0, i % nx); x1 = Mathf.Max(x1, i % nx); z0 = Mathf.Min(z0, i / nx); z1 = Mathf.Max(z1, i / nx); }
            var things = new bool[mask.Length];
            for (int k = 0; k < Triangles; k++)
                Spread(k, Cell * 0.5f, p => { int x = (int)((p.x - lo.x) / Cell), z = (int)((p.z - lo.y) / Cell); if (x >= 0 && z >= 0 && x < nx && z < nz) things[z * nx + x] = true; });

            var near = Grow(mask, nx, nz, 2, true);
            var done = new bool[mask.Length];
            var open = new Stack<int>();
            int whole = (x1 - x0 + 1) * (z1 - z0 + 1);
            for (int s = 0; s < mask.Length; s++)
            {
                if (mask[s] || done[s] || s % nx < x0 || s % nx > x1 || s / nx < z0 || s / nx > z1) continue;
                var corner = new List<int>();
                int free = 0, filled = 0;
                done[s] = true;
                open.Push(s);
                while (open.Count > 0)
                {
                    int i = open.Pop(), x = i % nx, z = i / nx;
                    corner.Add(i);
                    if (!near[i]) { free++; if (things[i]) filled++; }
                    void Go(int a, int b)
                    {
                        if (a < x0 || b < z0 || a > x1 || b > z1) return;
                        int j = b * nx + a;
                        if (mask[j] || done[j]) return;
                        done[j] = true;
                        open.Push(j);
                    }

                    Go(x + 1, z); Go(x - 1, z); Go(x, z + 1); Go(x, z - 1);
                }

                if (corner.Count < whole * 0.2f && (free == 0 || filled > free * 0.3f)) foreach (int i in corner) mask[i] = true;
            }
        }

        static bool[] Grow(bool[] mask, int nx, int nz, int by, bool value)
        {
            // a square is grown in two passes, along x and along z
            var pass = new bool[mask.Length];
            var result = new bool[mask.Length];
            for (int i = 0; i < mask.Length; i++) { pass[i] = !value; result[i] = !value; }
            for (int z = 0; z < nz; z++)
                for (int x = 0; x < nx; x++)
                    if (mask[z * nx + x] == value)
                        for (int d = Mathf.Max(0, x - by); d <= Mathf.Min(nx - 1, x + by); d++) pass[z * nx + d] = value;
            for (int z = 0; z < nz; z++)
                for (int x = 0; x < nx; x++)
                    if (pass[z * nx + x] == value)
                        for (int d = Mathf.Max(0, z - by); d <= Mathf.Min(nz - 1, z + by); d++) result[d * nx + x] = value;
            return result;
        }

        static void FillInside(bool[] mask, int nx, int nz)
        {
            var outside = new bool[mask.Length];
            var open = new Stack<int>();
            open.Push(0);   // the margin is always empty
            outside[0] = true;
            while (open.Count > 0)
            {
                int i = open.Pop(), x = i % nx, z = i / nx;
                void Go(int a, int b)
                {
                    if (a < 0 || b < 0 || a >= nx || b >= nz) return;
                    int j = b * nx + a;
                    if (mask[j] || outside[j]) return;
                    outside[j] = true;
                    open.Push(j);
                }

                Go(x + 1, z); Go(x - 1, z); Go(x, z + 1); Go(x, z - 1);
            }

            for (int i = 0; i < mask.Length; i++) mask[i] = !outside[i];
        }

        static int Largest(bool[] mask, int nx, int nz)
        {
            var mark = new int[mask.Length];
            int best = 0, most = 0, next = 0;
            var open = new Stack<int>();
            for (int s = 0; s < mask.Length; s++)
            {
                if (!mask[s] || mark[s] != 0) continue;
                int count = 0;
                mark[s] = ++next;
                open.Push(s);
                while (open.Count > 0)
                {
                    int i = open.Pop(), x = i % nx, z = i / nx;
                    count++;
                    void Go(int a, int b)
                    {
                        if (a < 0 || b < 0 || a >= nx || b >= nz) return;
                        int j = b * nx + a;
                        if (!mask[j] || mark[j] != 0) return;
                        mark[j] = next;
                        open.Push(j);
                    }

                    Go(x + 1, z); Go(x - 1, z); Go(x, z + 1); Go(x, z - 1);
                }

                if (count > most) { most = count; best = next; }
            }

            for (int i = 0; i < mask.Length; i++) mask[i] = mask[i] && mark[i] == best;
            return most;
        }

        // The border of the mask as corners of its cells, the mask on the left side (counter-clockwise).
        static List<Vector2> Outline(bool[] mask, int nx, int nz)
        {
            bool In(int x, int z) => x >= 0 && z >= 0 && x < nx && z < nz && mask[z * nx + x];
            int sx = -1, sz = -1;
            for (int z = 0; z < nz && sx < 0; z++) for (int x = 0; x < nx; x++) if (mask[z * nx + x]) { sx = x; sz = z; break; }
            var points = new List<Vector2>();
            // the lowest left cell: the walk starts at its lower left corner and goes right
            int px = sx, pz = sz, dx = 1, dz = 0;
            for (int guard = 0; guard < nx * nz * 4; guard++)
            {
                points.Add(new Vector2(px, pz));
                px += dx;
                pz += dz;
                if (px == sx && pz == sz) break;
                // the cells ahead: on the left and on the right side of the way
                bool left = In(dx == 1 ? px : dx == -1 ? px - 1 : dz == 1 ? px - 1 : px, dx == 1 ? pz : dx == -1 ? pz - 1 : dz == 1 ? pz : pz - 1);
                bool right = In(dx == 1 ? px : dx == -1 ? px - 1 : dz == 1 ? px : px - 1, dx == 1 ? pz - 1 : dx == -1 ? pz : dz == 1 ? pz : pz - 1);
                int ox = dx, oz = dz;
                if (right) { dx = oz; dz = -ox; }        // the room goes on to the right
                else if (!left) { dx = -oz; dz = ox; }   // the corner of the room: turn left
            }

            return points;
        }

        static List<Vector2> Simplify(List<Vector2> loop, float tolerance)
        {
            int a = 0, b = 0;
            float far = -1f;
            for (int i = 0; i < loop.Count; i++) { float d = (loop[i] - loop[0]).sqrMagnitude; if (d > far) { far = d; a = i; } }
            far = -1f;
            for (int i = 0; i < loop.Count; i++) { float d = (loop[i] - loop[a]).sqrMagnitude; if (d > far) { far = d; b = i; } }
            if (a > b) (a, b) = (b, a);
            var keep = new SortedSet<int> { a, b };
            void Split(int from, int to)
            {
                int worst = -1;
                float most = tolerance;
                Vector2 p = loop[from], q = loop[to % loop.Count];
                for (int i = from + 1; i < to; i++)
                {
                    float d = Off(loop[i % loop.Count], p, q);
                    if (d > most) { most = d; worst = i; }
                }

                if (worst < 0) return;
                keep.Add(worst % loop.Count);
                Split(from, worst);
                Split2(worst, to);
            }

            void Split2(int from, int to)
            {
                if (from < loop.Count) { Split(from, to); return; }
                Split(from - loop.Count, to - loop.Count);
            }

            Split(a, b);
            Split(b, a + loop.Count);
            return keep.Select(i => loop[i]).ToList();
        }

        static float Off(Vector2 p, Vector2 a, Vector2 b)
        {
            var d = b - a;
            float t = d.sqrMagnitude > 1e-9f ? Mathf.Clamp01(Vector2.Dot(p - a, d) / d.sqrMagnitude) : 0f;
            return Vector2.Distance(p, a + d * t);
        }

        sealed class Edge
        {
            public Vector2 dir, normal, from, to;   // the normal looks into the room
            public float offset;
        }

        static readonly Vector2[] Axes = { new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(-1f, 0f), new Vector2(0f, -1f) };

        void MakeWalls(List<Vector2> corners)
        {
            var edges = new List<Edge>();
            for (int i = 0; i < corners.Count; i++)
            {
                Vector2 a = corners[i], b = corners[(i + 1) % corners.Count];
                float length = Vector2.Distance(a, b);
                if (length < 0.02f) continue;
                var dir = (b - a) / length;
                var axis = Axes.OrderByDescending(x => Vector2.Dot(x, dir)).First();
                // a wall runs along an axis; only a long one that clearly does not is a slanted wall
                if (Vector2.Dot(axis, dir) > Mathf.Cos(18f * Mathf.Deg2Rad) || length < 0.5f) dir = axis;
                var normal = new Vector2(-dir.y, dir.x);
                edges.Add(new Edge { dir = dir, normal = normal, from = a, to = b, offset = Vector2.Dot(normal, (a + b) * 0.5f) });
            }

            Join(edges, 0.1f);
            foreach (var e in edges) e.offset = WallNear(e, out _, out _);
            Join(edges, 0.1f);
            for (int guard = 0; guard < 40 && edges.Count > 4; guard++)
            {
                // steps of a few centimetres (a door case, a curtain) are not walls
                var points = Cornered(edges);
                int shortest = -1;
                float least = 0.16f;
                for (int i = 0; i < edges.Count; i++)
                {
                    float length = Vector2.Dot(points[(i + 1) % edges.Count] - points[i], edges[i].dir);
                    if (length < least) { least = length; shortest = i; }
                }

                if (shortest < 0) break;
                edges.RemoveAt(shortest);
                Join(edges, 0.2f);
            }

            if (edges.Count < 3) throw new ScanException("Не вдалося розпізнати стіни кімнати.");
            var at = Cornered(edges);
            Walls.Clear();
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                Vector2 a = at[i], b = at[(i + 1) % edges.Count];
                e.from = a;
                e.to = b;
                WallNear(e, out var realNormal, out float realOffset);
                Walls.Add(new WallLine { a = a, b = b, dir = e.dir, normal = e.normal, length = Vector2.Distance(a, b), realNormal = realNormal, realOffset = realOffset });
            }
        }

        // Neighbours that run the same way become one wall.
        static void Join(List<Edge> edges, float tolerance)
        {
            for (int i = 0; i < edges.Count && edges.Count > 3;)
            {
                var a = edges[i];
                var b = edges[(i + 1) % edges.Count];
                if (Vector2.Dot(a.dir, b.dir) > 0.985f && Mathf.Abs(a.offset - b.offset) < tolerance)
                {
                    float la = Vector2.Distance(a.from, a.to), lb = Vector2.Distance(b.from, b.to);
                    a.offset = (a.offset * la + b.offset * lb) / Mathf.Max(la + lb, 1e-6f);
                    a.to = b.to;
                    edges.RemoveAt((i + 1) % edges.Count);
                    if (i >= edges.Count) i = edges.Count - 1;
                    continue;
                }

                i++;
            }

            // two parallel walls one after another with a step between them: the step is a short wall across
            for (int i = 0; i < edges.Count; i++)
            {
                var a = edges[i];
                var b = edges[(i + 1) % edges.Count];
                if (Vector2.Dot(a.dir, b.dir) < 0.985f) continue;
                float step = b.offset - a.offset;
                var dir = a.normal * Mathf.Sign(step);
                var middle = (a.to + b.from) * 0.5f;
                var normal = new Vector2(-dir.y, dir.x);
                edges.Insert(i + 1, new Edge { dir = dir, normal = normal, from = middle, to = middle, offset = Vector2.Dot(normal, middle) });
                i++;
            }
        }

        // Where every wall meets the one before it.
        static List<Vector2> Cornered(List<Edge> edges)
        {
            var points = new List<Vector2>();
            for (int i = 0; i < edges.Count; i++)
            {
                var a = edges[(i + edges.Count - 1) % edges.Count];
                var b = edges[i];
                float det = a.normal.x * b.normal.y - a.normal.y * b.normal.x;
                points.Add(Mathf.Abs(det) < 0.05f ? (a.to + b.from) * 0.5f
                    : new Vector2(a.offset * b.normal.y - a.normal.y * b.offset, a.normal.x * b.offset - a.offset * b.normal.x) / det);
            }

            return points;
        }

        // The place of the wall itself near an edge of the outline: where most of the surface that looks out of this wall lies.
        float WallNear(Edge e, out Vector2 realNormal, out float realOffset)
        {
            realNormal = e.normal;
            realOffset = e.offset;
            float from = Vector2.Dot(e.from, e.dir), to = Vector2.Dot(e.to, e.dir);
            if (to < from) (from, to) = (to, from);
            const float reach = 0.3f, step = 0.01f;
            var bins = new float[(int)(reach * 2f / step) + 1];
            var near = new List<(float along, float depth, float area)>();
            for (int k = 0; k < Triangles; k++)
            {
                if (Vector2.Dot(Plan(_n[k]), e.normal) < 0.85f) continue;
                var c = Plan(Centre(k));
                float depth = Vector2.Dot(c, e.normal) - e.offset, along = Vector2.Dot(c, e.dir);
                if (Mathf.Abs(depth) >= reach || along < from - 0.05f || along > to + 0.05f) continue;
                bins[(int)((depth + reach) / step)] += _area[k];
                near.Add((along, depth, _area[k]));
            }

            int best = -1;
            float most = 0.05f;
            for (int i = 2; i + 2 < bins.Length; i++)
            {
                float sum = bins[i - 2] + 2f * bins[i - 1] + 3f * bins[i] + 2f * bins[i + 1] + bins[i + 2];
                if (sum > most) { most = sum; best = i; }
            }

            if (best < 0) return e.offset;
            float middle = (best + 0.5f) * step - reach;

            // the line through that surface: the walls of an old house are not quite square
            double sw = 0, sx = 0, sy = 0, sxx = 0, sxy = 0;
            for (int pass = 0; pass < 3; pass++)
            {
                double slope = 0, at = middle;
                if (pass > 0 && sw > 0)
                {
                    double det = sw * sxx - sx * sx;
                    if (det > 1e-9 && to - from > 0.8f) slope = Math.Max(-0.06, Math.Min(0.06, (sw * sxy - sx * sy) / det));
                    at = (sy - slope * sx) / sw;
                }

                sw = sx = sy = sxx = sxy = 0;
                foreach (var p in near)
                {
                    if (Math.Abs(p.depth - (at + slope * p.along)) > (pass == 0 ? 0.06 : 0.035)) continue;
                    sw += p.area; sx += p.area * p.along; sy += p.area * p.depth; sxx += p.area * p.along * p.along; sxy += p.area * p.along * p.depth;
                }

                if (sw <= 0) break;
            }

            if (sw <= 0) return e.offset + middle;
            {
                double det = sw * sxx - sx * sx, slope = 0;
                if (det > 1e-9 && to - from > 0.8f) slope = Math.Max(-0.06, Math.Min(0.06, (sw * sxy - sx * sy) / det));
                double at = (sy - slope * sx) / sw;
                // depth = at + slope * along  →  a line with its own normal
                var n = (e.normal - e.dir * (float)slope).normalized;
                float k = Vector2.Dot(n, e.normal);
                realNormal = n;
                realOffset = (float)(e.offset + at) * k;
                return (float)(e.offset + sy / sw);
            }
        }

        // ---------------------------------------------------------------- what every triangle is

        public bool InRoom(Vector2 p)
        {
            bool inside = false;
            foreach (var w in Walls)
                if (w.a.y > p.y != w.b.y > p.y && p.x < (w.b.x - w.a.x) * (p.y - w.a.y) / (w.b.y - w.a.y) + w.a.x) inside = !inside;
            return inside;
        }

        void Sort()
        {
            _part = new int[Triangles];
            for (int k = 0; k < Triangles; k++) _part[k] = PartOf(k);
            KeepWhole();
        }

        // A curtain hangs partly flat on the wall. What stands out of the wall and goes on as a thing in the room belongs to that thing.
        void KeepWhole()
        {
            var sides = Neighbours();
            var open = new Queue<(int k, float far)>();
            var far = new float[Triangles];
            for (int k = 0; k < Triangles; k++) { far[k] = float.MaxValue; if (_part[k] == Furniture) { far[k] = 0f; open.Enqueue((k, 0f)); } }
            while (open.Count > 0)
            {
                var (k, d) = open.Dequeue();
                if (d > far[k]) continue;
                for (int e = 0; e < 3; e++)
                {
                    int j = sides[k * 3 + e];
                    if (j < 0 || _part[j] < FirstWall) continue;
                    float depth = Walls[_part[j] - FirstWall].Depth(Plan(Centre(j)));
                    float facing = Vector2.Dot(Plan(_n[j]), Walls[_part[j] - FirstWall].normal);
                    if (depth < (facing < 0.85f ? 0.015f : 0.03f)) continue;
                    float next = d + Vector3.Distance(Centre(k), Centre(j));
                    if (next > 0.35f || next >= far[j]) continue;
                    far[j] = next;
                    open.Enqueue((j, next));
                }
            }

            for (int k = 0; k < Triangles; k++) if (far[k] < float.MaxValue) _part[k] = Furniture;
        }

        int[] _point;   // corners in one place have one number

        void Weld()
        {
            if (_point != null) return;
            _point = new int[_v.Length];
            var known = new Dictionary<(int, int, int), int>();
            for (int i = 0; i < _v.Length; i++)
            {
                var key = (Mathf.RoundToInt(_v[i].x * 2000f), Mathf.RoundToInt(_v[i].y * 2000f), Mathf.RoundToInt(_v[i].z * 2000f));
                if (!known.TryGetValue(key, out int p)) known[key] = p = i;
                _point[i] = p;
            }
        }

        // The triangle on the other side of every edge (-1 = the edge of a hole).
        int[] Neighbours()
        {
            Weld();
            var result = new int[_t.Length];
            var edges = new Dictionary<(int, int), int>();
            for (int i = 0; i < result.Length; i++) result[i] = -1;
            for (int k = 0; k < Triangles; k++)
                for (int e = 0; e < 3; e++)
                {
                    int a = _point[_t[k * 3 + e]], b = _point[_t[k * 3 + (e + 1) % 3]], side = k * 3 + e;
                    var key = a < b ? (a, b) : (b, a);
                    if (!edges.TryGetValue(key, out int other)) { edges[key] = side; continue; }
                    if (other < 0 || result[other] >= 0) continue;
                    result[other] = k;
                    result[side] = other / 3;
                }

            return result;
        }

        int PartOf(int k)
        {
            var c = Centre(k);
            var n = _n[k];
            var p = Plan(c);
            for (int i = 0; i < Walls.Count; i++)   // the wall goes on up to the ceiling and down to the floor
                if (Mathf.Abs(Walls[i].Depth(p)) < 0.05f && Vector2.Dot(Plan(n), Walls[i].normal) > 0.75f && c.y > -0.02f && c.y < Height + 0.02f && Walls[i].Along(p) > -0.03f && Walls[i].Along(p) < Walls[i].length + 0.03f) return FirstWall + i;
            if (c.y < 0.06f && n.y > 0.6f || c.y < 0.015f) return InRoom(p) ? Floor : Gone;
            if (c.y > Height - 0.12f && n.y < -0.5f || c.y > Height - 0.04f) return InRoom(p) ? Ceiling : Gone;
            int wall = -1;
            float best = float.MaxValue;
            for (int i = 0; i < Walls.Count; i++)
            {
                var w = Walls[i];
                float along = w.Along(p);
                if (along < -0.03f || along > w.length + 0.03f) continue;
                float depth = w.Depth(p), facing = Vector2.Dot(Plan(n), w.normal);
                // flat on the wall: its surface, pictures and sockets; a shelf or a blanket that only touches the wall stays
                bool flat = depth > -0.13f && depth < 0.075f && facing > 0.6f || Mathf.Abs(depth) < 0.015f;
                if (flat && Mathf.Abs(depth) < best) { best = Mathf.Abs(depth); wall = i; }
            }

            if (wall >= 0) return FirstWall + wall;
            if (InRoom(p)) return Furniture;

            // behind a wall: a niche with a radiator, a window, the room in a mirror. It is drawn on the wall where there is no opening
            best = 1.2f;
            for (int i = 0; i < Walls.Count; i++)
            {
                float along = Walls[i].Along(p), depth = -Walls[i].Depth(p);
                if (along < 0f || along > Walls[i].length || depth < 0f || depth >= best) continue;
                best = depth;
                wall = i;
            }

            return wall >= 0 ? FirstWall + wall : Gone;
        }
    }
}
