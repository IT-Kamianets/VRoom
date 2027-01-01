using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The large pieces of furniture of a scanned room: what they are, where they stand and how large they are. They are known by their
    /// shape alone. Nothing of the scan is kept of them: a clean model of the catalog is put in their place, or nothing.
    /// </summary>
    public sealed partial class RoomScan
    {
        public enum ThingKind { Wardrobe, Fridge, Table, Bed, Sofa, Bedside, Cabinet, Dresser, Kitchen }

        public sealed class Thing
        {
            public ThingKind kind;
            public int wall;            // it stands with its back to this wall, or looks the way this wall does
            public bool sure;           // it is known which side is its back
            public float from, to;      // along the wall
            public float near, far;     // its back and its front, from the wall
            public float height;
            public float Width => to - from;
            public float Deep => far - near;
        }

        public readonly List<Thing> Things = new List<Thing>();

        const float Step = 0.04f;

        // The room as it is seen from one wall.
        sealed class View
        {
            public int n, deep, high;
            public float[] front;   // [along, height]: how far from the wall the front of a thing is
            public Color[] color;   // of that front
            public float[] top;     // [along, depth]: the height of the flat place there, when it is lower than a metre
        }

        void FindThings()
        {
            Things.Clear();
            var views = new View[Walls.Count];
            System.Threading.Tasks.Parallel.For(0, Walls.Count, i => views[i] = Look(i));

            var tall = new List<Thing>();
            for (int i = 0; i < Walls.Count; i++) FindTall(i, views[i], tall);
            // a wardrobe in a corner is seen from two walls: its front is where one can stand before it
            foreach (var t in tall.OrderByDescending(FreeBefore)) if (!Things.Exists(o => Shared(t, o) > 0.3f)) Things.Add(t);

            Tops();
            FindDoubles();
            FindTables();
            FindSofas();

            var beds = new List<Thing>();
            for (int i = 0; i < Walls.Count; i++) FindBeds(i, views[i], beds);
            foreach (var t in beds.OrderBy(b => Mathf.Abs(Mathf.Max(b.Width, b.Deep) - 2f))) if (!Things.Exists(o => Shared(t, o) > 0.15f)) Things.Add(t);
            FindCabinets();
            foreach (var t in Things) Note(t.kind + " wall " + t.wall + " " + t.from.ToString("F2") + ".." + t.to.ToString("F2") + " depth " + t.near.ToString("F2") + ".." + t.far.ToString("F2") + " high " + t.height.ToString("F2"));
        }

        View Look(int wall)
        {
            var w = Walls[wall];
            var v = new View { n = Mathf.CeilToInt(w.length / Step), deep = Mathf.CeilToInt(2.44f / Step), high = Mathf.CeilToInt(2.4f / Step) };
            v.front = new float[v.n * v.high];
            v.color = new Color[v.front.Length];
            v.top = new float[v.n * v.deep];
            for (int k = 0; k < Triangles; k++)
            {
                if (_part[k] != Furniture) continue;
                var middle = Plan(Centre(k));
                if (w.Depth(middle) > 3f || w.Along(middle) < -0.5f || w.Along(middle) > w.length + 0.5f) continue;
                bool flat = _n[k].y > 0.7f, front = Mathf.Abs(_n[k].y) < 0.6f && Vector2.Dot(Plan(_n[k]), w.normal) > 0.5f;
                if (!flat && !front) continue;
                var color = Color.clear;
                Spread(k, Step * 0.5f, p =>
                {
                    int s = (int)(w.Along(Plan(p)) / Step);
                    float d = w.Depth(Plan(p));
                    if (s < 0 || s >= v.n || d < 0f || p.y < 0f) return;
                    if (flat && p.y > 0.25f && p.y < 1f && d < v.deep * Step)
                    {
                        int i = s * v.deep + Mathf.Min(v.deep - 1, (int)(d / Step));
                        v.top[i] = Mathf.Max(v.top[i], p.y);
                    }

                    if (front && d > 0.25f && d < 1f && p.y < v.high * Step)
                    {
                        int i = s * v.high + Mathf.Min(v.high - 1, (int)(p.y / Step));
                        if (d <= v.front[i]) return;
                        if (color.a == 0f) color = ColorOf(k);
                        v.front[i] = d;
                        v.color[i] = color;
                    }
                });
            }

            return v;
        }

        // The colour in the middle of a triangle.
        Color ColorOf(int k)
        {
            var m = _materials[_mat[k]];
            var picture = m.image >= 0 && m.image < _pictures.Length ? _pictures[m.image] : null;
            if (picture == null) return new Color(m.color.r, m.color.g, m.color.b, 1f);
            var c = Look(picture, (_uv[_t[k * 3]] + _uv[_t[k * 3 + 1]] + _uv[_t[k * 3 + 2]]) / 3f) / 255f;
            return new Color(c.x, c.y, c.z, 1f);
        }

        Vector2 Place(Thing t, float along, float depth) => Walls[t.wall].a + Walls[t.wall].dir * along + Walls[t.wall].normal * depth;

        // What part of the smaller one of two things lies on the other one.
        float Shared(Thing a, Thing b)
        {
            if (a.Width * a.Deep > b.Width * b.Deep) (a, b) = (b, a);
            int inside = 0;
            for (int i = 0; i < 10; i++)
                for (int j = 0; j < 10; j++)
                    if (Covers(b, Place(a, a.from + a.Width * (i + 0.5f) / 10f, a.near + a.Deep * (j + 0.5f) / 10f), 0f)) inside++;
            return inside / 100f;
        }

        bool Covers(Thing t, Vector2 p, float more)
        {
            float along = Walls[t.wall].Along(p), depth = Walls[t.wall].Depth(p);
            return along > t.from - more && along < t.to + more && depth > t.near - more && depth < t.far + more;
        }

        // ---------------------------------------------------------------- wardrobes and fridges

        // How much of the half metre in front of a thing is bare floor.
        float FreeBefore(Thing t)
        {
            const int n = 12;
            var full = new bool[n * n];
            var w = Walls[t.wall];
            for (int k = 0; k < Triangles; k++)
            {
                if (_part[k] != Furniture) continue;
                var c = Centre(k);
                int i = Mathf.FloorToInt((w.Along(Plan(c)) - t.from) / t.Width * n), j = Mathf.FloorToInt((w.Depth(Plan(c)) - t.far - 0.06f) / 0.5f * n);
                if (c.y > 0.1f && c.y < 1.8f && i >= 0 && j >= 0 && i < n && j < n) full[j * n + i] = true;
            }

            int free = 0;
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                    if (!full[j * n + i] && InRoom(Place(t, t.from + t.Width * (i + 0.5f) / n, t.far + 0.06f + 0.5f * (j + 0.5f) / n))) free++;
            return (float)free / full.Length;
        }

        // An upright front that goes up from the knees to above the waist without a step.
        void FindTall(int wall, View v, List<Thing> found)
        {
            var depth = new float[v.n];   // 0 = there is no such front
            var top = new float[v.n];
            int knee = (int)(0.3f / Step), waist = (int)(1.06f / Step);
            for (int s = 0; s < v.n; s++)
            {
                var seen = new List<float>();
                for (int h = knee; h < waist; h++) if (v.front[s * v.high + h] > 0f) seen.Add(v.front[s * v.high + h]);
                if (seen.Count < (waist - knee) * 0.7f) continue;
                float m = Middle(seen);
                if (m < 0.35f || m > 0.9f || seen.Count(d => Mathf.Abs(d - m) < 0.06f) < (waist - knee) * 0.65f) continue;
                int last = waist - 1;
                for (int h = waist; h < v.high && h - last <= 4; h++) { float d = v.front[s * v.high + h]; if (d > 0f && Mathf.Abs(d - m) < 0.08f) last = h; }
                depth[s] = m;
                top[s] = (last + 1) * Step;
            }

            for (int s = 0; s < v.n; s++)
            {
                if (depth[s] == 0f) continue;
                int end = s;
                var run = new List<int> { s };
                for (int i = s + 1; i < v.n && i - end <= 3; i++)
                {
                    if (depth[i] == 0f || Mathf.Abs(depth[i] - Middle(run.Select(r => depth[r]))) > 0.06f || Mathf.Abs(top[i] - Middle(run.Select(r => top[r]))) > 0.4f) continue;   // things lie on a wardrobe, so its top is not even
                    run.Add(i);
                    end = i;
                }

                var t = new Thing { wall = wall, from = s * Step, to = Mathf.Min(Walls[wall].length, (end + 1) * Step), far = Middle(run.Select(r => depth[r])), height = run.Select(r => top[r]).OrderBy(y => y).ElementAt(run.Count / 4) };
                var colors = new List<Color>();
                foreach (int r in run) for (int h = knee; h < t.height / Step - 1; h++) if (v.front[r * v.high + h] > 0f) colors.Add(v.color[r * v.high + h]);
                Color.RGBToHSV(new Color(Middle(colors.Select(c => c.r)), Middle(colors.Select(c => c.g)), Middle(colors.Select(c => c.b))), out _, out float strong, out float light);
                Note("tall wall " + wall + " " + t.from.ToString("F2") + ".." + t.to.ToString("F2") + " depth " + t.far.ToString("F2") + " high " + t.height.ToString("F2") + " light " + light.ToString("F2") + " colour " + strong.ToString("F2") + " free " + FreeBefore(t).ToString("F2"));
                s = end;
                if (t.height < 1.1f || t.Width < 0.42f) continue;
                if (t.Width < 0.78f && t.far > 0.45f && t.far < 0.85f && t.height < 2.1f && light > 0.45f && strong < 0.28f) t.kind = ThingKind.Fridge;
                else if (t.Width >= 0.55f && t.height >= 1.6f) t.kind = ThingKind.Wardrobe;
                else continue;
                found.Add(t);
            }
        }

        // ---------------------------------------------------------------- the furniture as it is seen from above

        int _nx, _nz;
        float[] _tops, _highest;   // [x, z]: how high the flat top of a thing is there (to a metre), and how high anything is there (to 1.6 m)

        void Tops()
        {
            _nx = Mathf.CeilToInt(_size.x / Step);
            _nz = Mathf.CeilToInt(_size.y / Step);
            _tops = new float[_nx * _nz];
            _highest = new float[_nx * _nz];
            for (int k = 0; k < Triangles; k++)
            {
                if (_part[k] != Furniture) continue;
                bool flat = _n[k].y > 0.8f;
                Spread(k, Step * 0.5f, p =>
                {
                    int x = (int)((p.x - _low.x) / Step), z = (int)((p.z - _low.y) / Step), i = z * _nx + x;
                    if (x < 0 || z < 0 || x >= _nx || z >= _nz || p.y > 1.6f) return;
                    _highest[i] = Mathf.Max(_highest[i], p.y);
                    if (flat && p.y > 0.3f && p.y < 1f) _tops[i] = Mathf.Max(_tops[i], p.y);
                });
            }

            foreach (var t in Things) Clear(t);
        }

        Vector2 CellAt(int i) => _low + new Vector2(i % _nx + 0.5f, i / _nx + 0.5f) * Step;

        // What was found already is not looked for again.
        void Clear(Thing t)
        {
            for (int i = 0; i < _tops.Length; i++) if (_tops[i] > 0f && Covers(t, CellAt(i), 0.02f)) _tops[i] = 0f;
        }

        // The sides of a group of cells without what sticks out of it.
        static void Trim(List<int> cells, int nx, int nz, out int x0, out int x1, out int z0, out int z1, float least = 0.4f)
        {
            int[] columns = new int[nx], rows = new int[nz];
            foreach (int i in cells) { columns[i % nx]++; rows[i / nx]++; }
            int mostColumn = columns.Max(), mostRow = rows.Max();
            x0 = 0; x1 = nx - 1; z0 = 0; z1 = nz - 1;
            while (columns[x0] < mostColumn * least) x0++;
            while (columns[x1] < mostColumn * least) x1--;
            while (rows[z0] < mostRow * least) z0++;
            while (rows[z1] < mostRow * least) z1--;
        }

        struct Patch { public List<int> cells; public Vector2 lo, hi; public float height, full, large, small; }

        Patch PatchOf(List<int> cells)
        {
            Trim(cells, _nx, _nz, out int x0, out int x1, out int z0, out int z1);
            var p = new Patch { cells = cells, lo = _low + new Vector2(x0, z0) * Step, hi = _low + new Vector2(x1 + 1, z1 + 1) * Step, height = Middle(cells.Where(i => _tops[i] > 0f).Select(i => _tops[i])) };
            p.full = cells.Count(i => i % _nx >= x0 && i % _nx <= x1 && i / _nx >= z0 && i / _nx <= z1) / ((x1 - x0 + 1f) * (z1 - z0 + 1f));
            p.large = Mathf.Max(p.hi.x - p.lo.x, p.hi.y - p.lo.y);
            p.small = Mathf.Min(p.hi.x - p.lo.x, p.hi.y - p.lo.y);
            return p;
        }

        // The even tops: cells beside each other at the same height.
        List<Patch> Flats(float least)
        {
            const float step = 0.025f;
            var found = new List<Patch>();
            var done = new bool[_tops.Length];
            var open = new Stack<int>();
            for (int s = 0; s < _tops.Length; s++)
            {
                if (_tops[s] == 0f || done[s]) continue;
                var cells = new List<int>();
                done[s] = true;
                open.Push(s);
                while (open.Count > 0)
                {
                    int i = open.Pop(), x = i % _nx, z = i / _nx;
                    cells.Add(i);
                    for (int d = 0; d < 4; d++)
                    {
                        int a = x + (d == 0 ? 1 : d == 1 ? -1 : 0), b = z + (d == 2 ? 1 : d == 3 ? -1 : 0), j = b * _nx + a;
                        if (a < 0 || b < 0 || a >= _nx || b >= _nz || done[j] || _tops[j] == 0f || Mathf.Abs(_tops[j] - _tops[i]) > step) continue;
                        done[j] = true;
                        open.Push(j);
                    }
                }

                if (cells.Count * Step * Step >= least) found.Add(PatchOf(cells));
            }

            return found.OrderByDescending(p => p.cells.Count).ToList();
        }

        // Things apart from each other, whatever their heights: what joins them by less than `by` cells does not count.
        List<Patch> Apart(float from, float to, int by, float least)
        {
            var mask = new bool[_tops.Length];
            for (int i = 0; i < mask.Length; i++) mask[i] = _tops[i] > from && _tops[i] < to;
            mask = Grow(Grow(mask, _nx, _nz, 1, true), _nx, _nz, 1, false);   // small holes
            mask = Grow(Grow(mask, _nx, _nz, by, false), _nx, _nz, by, true);
            var open = mask.Select(m => !m).ToArray();
            var done = new bool[mask.Length];
            var found = new List<Patch>();
            for (int s = 0; s < mask.Length; s++)
            {
                if (!mask[s] || done[s]) continue;
                var cells = Region(open, done, s, _nx, _nz);
                if (cells.Count * Step * Step >= least) found.Add(PatchOf(cells));
            }

            return found;
        }

        string Said(Patch p) => ((p.lo + p.hi) * 0.5f).ToString("F2") + " size " + (p.hi - p.lo).ToString("F2") + " high " + p.height.ToString("F2") + " full " + p.full.ToString("F2");

        // ---------------------------------------------------------------- double beds and sofas, wherever they stand

        void FindDoubles()
        {
            foreach (var p in Flats(1.4f))
            {
                Note("flat " + Said(p));
                if (p.height < 0.33f || p.height > 0.8f || p.large < 1.6f || p.large > 2.4f || p.small < 1.25f || p.small > 2.2f || p.full < 0.7f) continue;
                AddBed(p);
            }

            // a bed with blankets and pillows is not even
            foreach (var p in Apart(0.35f, 0.95f, 4, 2f))
            {
                Note("heap " + Said(p));
                if (p.large < 1.8f || p.large > 2.4f || p.small < 1.3f || p.small > 2.2f || p.full < 0.85f) continue;
                if (p.cells.Count(i => _tops[i] > 0.35f && _tops[i] < 0.69f) < p.cells.Count * 0.2f) continue;   // a large table
                AddBed(p);
            }
        }

        void AddBed(Patch p)
        {
            // its head: where something stands up behind it, or the nearest wall
            bool square = p.large < p.small * 1.12f;
            var best = Vector2.zero;
            float most = float.MinValue;
            foreach (var side in Axes)
            {
                bool isLong = Mathf.Abs(side.x) > 0.5f ? p.hi.x - p.lo.x >= p.hi.y - p.lo.y : p.hi.y - p.lo.y >= p.hi.x - p.lo.x;
                if (!square && !isLong) continue;
                var across = new Vector2(-side.y, side.x);
                Vector2 middle = (p.lo + p.hi) * 0.5f, half = (p.hi - p.lo) * 0.5f;
                float deep = Mathf.Abs(Vector2.Dot(half, side)), wide = Mathf.Abs(Vector2.Dot(half, across));
                int up = 0, all = 0;
                for (float a = -wide + 0.05f; a < wide; a += Step)
                {
                    all++;
                    for (float d = deep - 0.1f; d < deep + 0.3f; d += Step)
                    {
                        var at = middle + side * d + across * a - _low;
                        int x = (int)(at.x / Step), z = (int)(at.y / Step);
                        if (x < 0 || z < 0 || x >= _nx || z >= _nz || _highest[z * _nx + x] < p.height + 0.14f) continue;
                        up++;
                        break;
                    }
                }

                float score = (float)up / Mathf.Max(1, all) + (InRoom(middle + side * (deep + 0.35f)) ? 0f : 0.5f) + (isLong ? 0.1f : 0f);
                if (score <= most) continue;
                most = score;
                best = side;
            }

            var t = Facing(p.lo, p.hi, p.height, -best);
            t.kind = ThingKind.Bed;
            Things.Add(t);
            Clear(t);
        }

        // A sofa is a low seat with a back along its long side.
        void FindSofas()
        {
            // behind the cushions of a seat the scan often has a gap, and the back stands beyond it
            foreach (var p in Flats(0.6f))
            {
                if (p.height < 0.3f || p.height > 0.5f || p.large < 1.3f || p.large > 2.5f || p.small < 0.45f || p.small > 0.72f || p.full < 0.75f) continue;
                bool alongX = p.hi.x - p.lo.x > p.hi.y - p.lo.y;
                foreach (float way in new[] { 1f, -1f })
                {
                    Vector2 side = (alongX ? new Vector2(0f, 1f) : new Vector2(1f, 0f)) * way, across = new Vector2(-side.y, side.x), middle = (p.lo + p.hi) * 0.5f;
                    var ends = new List<float>();
                    int all = 0;
                    for (float a = -p.large * 0.4f; a < p.large * 0.4f; a += Step)
                    {
                        all++;
                        float end = 0f;
                        for (float d = p.small * 0.5f; d < p.small * 0.5f + 0.42f; d += Step)
                        {
                            var at = middle + side * d + across * a;
                            int x = (int)((at.x - _low.x) / Step), z = (int)((at.y - _low.y) / Step);
                            if (x < 0 || z < 0 || x >= _nx || z >= _nz || Things.Exists(t => Covers(t, at, 0.04f))) break;
                            if (_highest[z * _nx + x] > p.height + 0.18f && _highest[z * _nx + x] < 1.1f) end = d + Step * 0.5f;
                        }

                        if (end > 0f) ends.Add(end);
                    }

                    Note("seat " + Said(p) + " back " + ends.Count + " of " + all);
                    if (ends.Count < all * 0.75f) continue;
                    var back = side * (Middle(ends) - p.small * 0.5f);
                    Vector2 first = across * -Arm(middle - across * p.large * 0.5f, -across, side, p), last = across * Arm(middle + across * p.large * 0.5f, across, side, p);
                    Vector2 lo = Vector2.Min(p.lo, p.lo + back), hi = Vector2.Max(p.hi, p.hi + back);
                    lo += Vector2.Min(Vector2.Min(first, last), Vector2.zero);
                    hi += Vector2.Max(Vector2.Max(first, last), Vector2.zero);
                    var sofa = Facing(lo, hi, p.height, -side);
                    sofa.kind = ThingKind.Sofa;
                    Things.Add(sofa);
                    Clear(sofa);
                    break;
                }
            }

            foreach (var p in Apart(0.33f, 1f, 2, 0.9f))
            {
                Note("soft heap " + Said(p));
                if (p.large < 1.3f || p.large > 2.8f || p.small < 0.65f || p.small > 1.25f || p.full < 0.7f) continue;
                bool alongX = p.hi.x - p.lo.x > p.hi.y - p.lo.y;
                float Third(bool last)
                {
                    var seen = new List<float>();
                    foreach (int i in p.cells)
                    {
                        if (_tops[i] == 0f) continue;
                        var at = CellAt(i) - p.lo;
                        float part = alongX ? at.y / (p.hi.y - p.lo.y) : at.x / (p.hi.x - p.lo.x), end = alongX ? at.x / (p.hi.x - p.lo.x) : at.y / (p.hi.y - p.lo.y);
                        if (end > 0.15f && end < 0.85f && (last ? part > 0.72f : part < 0.28f)) seen.Add(_tops[i]);   // without the arms
                    }

                    return Middle(seen);
                }

                float first = Third(false), other = Third(true);
                float back = Mathf.Max(first, other), seat = Mathf.Min(first, other);
                Note("  back " + back.ToString("F2") + " seat " + seat.ToString("F2"));
                if (back < 0.56f || seat < 0.3f || seat > 0.56f || back - seat < 0.14f) continue;
                var side = (alongX ? new Vector2(0f, 1f) : new Vector2(1f, 0f)) * (first > other ? 1f : -1f);   // where it looks
                var t = Facing(p.lo, p.hi, seat, side);
                t.kind = ThingKind.Sofa;
                Things.Add(t);
                Clear(t);
            }
        }

        // How far the arm of a sofa goes on beyond the end of its seat.
        float Arm(Vector2 from, Vector2 way, Vector2 side, Patch p)
        {
            float far = 0f;
            for (float d = Step * 0.5f; d < 0.42f; d += Step)
            {
                int on = 0, all = 0;
                for (float a = -p.small * 0.4f; a < p.small * 0.4f; a += Step)
                {
                    var at = from + way * d + side * a;
                    int x = (int)((at.x - _low.x) / Step), z = (int)((at.y - _low.y) / Step);
                    all++;
                    if (x < 0 || z < 0 || x >= _nx || z >= _nz || Things.Exists(t => Covers(t, at, 0f))) continue;
                    float y = _highest[z * _nx + x];
                    if (y > p.height - 0.08f && y < p.height + 0.5f) on++;
                }

                if (on < all * 0.6f) break;
                far = d + Step * 0.5f;
            }

            return far;
        }

        // ---------------------------------------------------------------- tables

        // A level place at the height of a table, as large as a table. What is higher there are the things on it.
        void FindTables()
        {
            var found = new List<(Patch p, float at, int level)>();
            var heights = Enumerable.Range(0, 12).Select(i => 0.69f + i * 0.01f).ToArray();
            System.Threading.Tasks.Parallel.ForEach(heights, at =>
            {
                bool Level(int i) => Mathf.Abs(_tops[i] - at) <= 0.018f;
                var mask = new bool[_tops.Length];
                for (int i = 0; i < mask.Length; i++) mask[i] = Level(i) || _tops[i] > at;
                mask = Grow(Grow(mask, _nx, _nz, 1, true), _nx, _nz, 1, false);
                mask = Grow(Grow(mask, _nx, _nz, 2, false), _nx, _nz, 2, true);
                var open = mask.Select(m => !m).ToArray();
                var done = new bool[mask.Length];
                for (int s = 0; s < mask.Length; s++)
                {
                    if (!mask[s] || done[s]) continue;
                    var cells = Region(open, done, s, _nx, _nz);
                    int level = cells.Count(Level);
                    if (level * Step * Step < 0.2f || level < cells.Count * 0.5f) continue;
                    var p = PatchOf(cells);
                    if (p.small > 1.4f || p.full < 0.72f) p = PatchOf(Largest(cells));   // an angled desk, or two in a row: the largest rectangle of it
                    lock (found) found.Add((p, at, level));
                }
            });

            var tables = new List<Thing>();
            foreach (var (p, at, level) in found.OrderByDescending(f => f.level).ThenBy(f => f.at))
            {
                if (p.small < 0.45f || p.large < 0.6f || p.small > 1.4f || p.large > 2.8f || p.full < 0.6f) continue;
                if (at < 0.725f && p.large > 1.8f && p.large < 2.15f && p.small > 0.75f && p.small < 1.05f) continue;   // a high bed
                if (tables.Exists(t => Touches(t, p))) continue;   // the same one, or the rest of an angled desk
                if (p.large < 1f && OnBed(p, at)) continue;
                Note("level " + at.ToString("F2") + " " + Said(p));
                var table = Against(p.lo, p.hi, at);
                table.kind = ThingKind.Table;
                tables.Add(table);
            }

            foreach (var t in tables) { Things.Add(t); Clear(t); }
        }

        // A heap of pillows is as high as a small table, but the bed under it goes on at one of its sides.
        bool OnBed(Patch p, float at)
        {
            bool Side(Vector2 from, Vector2 to, Vector2 way)
            {
                int on = 0, all = 0;
                for (float k = 0.05f; k < 1f; k += 0.05f)
                {
                    all++;
                    for (int d = 1; d <= 5; d++)
                    {
                        var q = Vector2.Lerp(from, to, k) + way * (d * Step) - _low;
                        int x = (int)(q.x / Step), z = (int)(q.y / Step);
                        if (x < 0 || z < 0 || x >= _nx || z >= _nz || _tops[z * _nx + x] < 0.33f || _tops[z * _nx + x] > at - 0.04f) continue;
                        on++;
                        break;
                    }
                }

                return on > all * 0.7f;
            }

            Vector2 a = p.lo, b = new Vector2(p.hi.x, p.lo.y), c = p.hi, e = new Vector2(p.lo.x, p.hi.y);
            return Side(a, b, Vector2.down) || Side(b, c, Vector2.right) || Side(c, e, Vector2.up) || Side(e, a, Vector2.left);
        }

        bool Touches(Thing t, Patch p)
        {
            int on = 0, all = 0;
            for (float x = p.lo.x; x <= p.hi.x; x += Step)
                for (float z = p.lo.y; z <= p.hi.y; z += Step)
                {
                    bool edge = x < p.lo.x + Step || x > p.hi.x - Step || z < p.lo.y + Step || z > p.hi.y - Step;
                    if (edge) { all++; if (Covers(t, new Vector2(x, z), 0.14f)) on++; }
                }

            return on > all * 0.18f;
        }

        // The largest rectangle inside a group of cells; gaps of a few cells are things that lie there.
        List<int> Largest(List<int> cells)
        {
            var mask = new bool[_tops.Length];
            foreach (int i in cells) mask[i] = true;
            mask = Grow(Grow(mask, _nx, _nz, 2, true), _nx, _nz, 2, false);
            var high = new int[_nx];
            int most = 0, bx0 = 0, bx1 = 0, bz0 = 0, bz1 = 0;
            for (int z = 0; z < _nz; z++)
            {
                for (int x = 0; x < _nx; x++) high[x] = mask[z * _nx + x] ? high[x] + 1 : 0;
                for (int x = 0; x < _nx; x++)
                {
                    int low = high[x];
                    for (int e = x; e < _nx && low > 0; e++)
                    {
                        low = Mathf.Min(low, high[e]);
                        if (low * (e - x + 1) <= most) continue;
                        most = low * (e - x + 1);
                        bx0 = x; bx1 = e; bz0 = z - low + 1; bz1 = z;
                    }
                }
            }

            var inside = cells.Where(i => i % _nx >= bx0 && i % _nx <= bx1 && i / _nx >= bz0 && i / _nx <= bz1).ToList();
            return inside.Count > 0 ? inside : cells;
        }

        // ---------------------------------------------------------------- bedside tables, low cabinets and dressers

        void FindCabinets()
        {
            foreach (var t in Things) Clear(t);
            foreach (var p in Flats(0.1f))
            {
                var t = Against(p.lo, p.hi, p.height);
                Note("top " + Said(p) + " wall " + t.wall + " " + t.from.ToString("F2") + ".." + t.to.ToString("F2") + " depth " + t.near.ToString("F2") + ".." + t.far.ToString("F2"));
                if (p.height > 0.8f && t.near > 0f && t.near < 0.5f && t.far < 0.95f && t.Width > 0.65f) { t.near = 0f; t.far = Mathf.Min(t.far, 0.6f); }   // things stand on the back of a kitchen counter
                if (t.near > 0f || t.Deep < 0.22f || t.Deep > 0.72f || p.full < 0.65f || t.Width < t.Deep * 0.8f) continue;
                bool byBed = Things.Exists(b => b.kind == ThingKind.Bed && b.wall == t.wall && b.near < 0.4f && (Mathf.Abs(b.from - t.to) < 0.35f || Mathf.Abs(t.from - b.to) < 0.35f));
                if (p.height < 0.68f && t.Width < 0.8f) { if (!byBed) continue; t.kind = ThingKind.Bedside; }   // without a bed it may be a chair
                else if (p.height < 0.76f && t.Width > 1.1f && t.Width < 2.7f) t.kind = ThingKind.Cabinet;
                else if (p.height >= 0.76f && t.Width >= 1.4f && t.Width < 6f && t.Deep > 0.4f) t.kind = ThingKind.Kitchen;
                else if (p.height >= 0.76f && t.Width > 0.65f && t.Width < 1.4f) t.kind = ThingKind.Dresser;
                else continue;
                if (Things.Exists(o => Shared(t, o) > 0.15f)) continue;
                Things.Add(t);
            }

            // around a corner a kitchen goes on
            for (bool more = true; more;)
            {
                more = false;
                foreach (var t in Things)
                {
                    if (t.kind != ThingKind.Dresser) continue;
                    var middle = Place(t, (t.from + t.to) * 0.5f, (t.near + t.far) * 0.5f);
                    if (!Things.Exists(k => k.kind == ThingKind.Kitchen && Mathf.Abs(k.height - t.height) < 0.07f && Covers(k, middle, t.Width * 0.5f + 0.6f))) continue;
                    t.kind = ThingKind.Kitchen;
                    more = true;
                }
            }
        }

        // A rectangle of the plan as a thing that looks along `way`, from the nearest wall that looks there too.
        Thing Facing(Vector2 lo, Vector2 hi, float height, Vector2 way)
        {
            Thing best = null;
            float least = float.MaxValue;
            for (int i = 0; i < Walls.Count; i++)
            {
                var w = Walls[i];
                if (Vector2.Dot(w.normal, way) < 0.9f) continue;
                Sides(w, lo, hi, out float s0, out float s1, out float d0, out float d1);
                if (d1 < 0f) continue;
                float cost = Mathf.Max(0f, d0) + Mathf.Max(0f, Mathf.Max(-s1, s0 - w.length)) * 4f;   // better a wall that it stands before
                if (cost >= least) continue;
                least = cost;
                bool at = d0 < 0.4f && s1 > 0f && s0 < w.length;
                best = new Thing { wall = i, from = at ? Mathf.Max(0f, s0) : s0, to = at ? Mathf.Min(w.length, s1) : s1, near = at ? 0f : d0, far = d1, height = height, sure = true };
            }

            return best ?? Against(lo, hi, height);
        }

        static void Sides(WallLine w, Vector2 lo, Vector2 hi, out float s0, out float s1, out float d0, out float d1)
        {
            s0 = d0 = float.MaxValue;
            s1 = d1 = float.MinValue;
            foreach (var p in new[] { lo, hi, new Vector2(lo.x, hi.y), new Vector2(hi.x, lo.y) })
            {
                s0 = Mathf.Min(s0, w.Along(p)); s1 = Mathf.Max(s1, w.Along(p));
                d0 = Mathf.Min(d0, w.Depth(p)); d1 = Mathf.Max(d1, w.Depth(p));
            }
        }

        // A rectangle of the plan as a thing at the wall it belongs to: one that stands close to it, with its long side if there are two.
        Thing Against(Vector2 lo, Vector2 hi, float height)
        {
            Thing best = null;
            float least = float.MaxValue;
            for (int i = 0; i < Walls.Count; i++)
            {
                var w = Walls[i];
                Sides(w, lo, hi, out float s0, out float s1, out float d0, out float d1);
                if (s1 < 0f || s0 > w.length || d1 < 0f) continue;
                float cost = Mathf.Max(0f, d0) + (d1 - d0 > s1 - s0 ? 0.25f : 0f);
                if (cost >= least) continue;
                least = cost;
                bool at = d0 < 0.4f;   // what lies at its back hides its edge at the wall
                best = new Thing { wall = i, from = at ? Mathf.Max(0f, s0) : s0, to = at ? Mathf.Min(w.length, s1) : s1, near = at ? 0f : d0, far = d1, height = height };
            }

            return best ?? new Thing { height = height };
        }

        // ---------------------------------------------------------------- beds and sofas at a wall

        void FindBeds(int wall, View v, List<Thing> found)
        {
            var w = Walls[wall];
            float[] level = new float[v.n], back = new float[v.n], seat = new float[v.n];
            int d0 = (int)(0.12f / Step), d1 = (int)(0.68f / Step);
            bool Free(int s, int d) { var p = w.a + w.dir * ((s + 0.5f) * Step) + w.normal * ((d + 0.5f) * Step); return !Things.Exists(t => Covers(t, p, -0.02f)); }
            for (int s = 0; s < v.n; s++)
            {
                var seen = new List<float>();
                for (int d = d0; d < d1; d++) { float y = v.top[s * v.deep + d]; if (y > 0.3f && y < 0.95f && Free(s, d)) seen.Add(y); }
                if (seen.Count < (d1 - d0) * 0.8f) continue;
                level[s] = Middle(seen);
                var behind = new List<float>();
                for (int d = 0; d < 7; d++) if (v.top[s * v.deep + d] > 0f) behind.Add(v.top[s * v.deep + d]);
                back[s] = behind.Count > 0 ? behind.Max() : 0f;
                seat[s] = Middle(seen.Skip(seen.Count / 2));
            }

            for (int s = 0; s < v.n; s++)
            {
                if (level[s] == 0f) continue;
                int end = s;
                bool Goes(int i) => i < v.n && level[i] > 0f && Mathf.Abs(level[i] - level[end]) < 0.07f;
                while (Goes(end + 1) || Goes(end + 2)) end += Goes(end + 1) ? 1 : 2;   // over a gap of one column
                var t = new Thing { wall = wall, from = s * Step, to = Mathf.Min(w.length, (end + 1) * Step), height = Middle(Enumerable.Range(s, end - s + 1).Where(i => level[i] > 0f).Select(i => level[i])) };
                int count = end - s + 1, deep = d1;
                for (; deep < v.deep; deep++)
                {
                    int on = 0;
                    for (int i = s; i <= end; i++) { float y = v.top[i * v.deep + deep]; if (y > 0f && Mathf.Abs(y - level[i]) < 0.15f && Free(i, deep)) on++; }
                    if (on < count * 0.55f) break;
                }

                t.far = deep * Step;
                float backs = Enumerable.Range(s, count).Count(i => level[i] > 0f && back[i] - seat[i] > 0.18f) / (float)count;
                Note("soft wall " + wall + " " + t.from.ToString("F2") + ".." + t.to.ToString("F2") + " deep " + t.far.ToString("F2") + " high " + t.height.ToString("F2") + " with a back " + backs.ToString("F2"));
                s = end;
                float large = Mathf.Max(t.Width, t.Deep), small = Mathf.Min(t.Width, t.Deep);
                if (backs > 0.6f && Middle(Enumerable.Range(t.from > 0f ? Mathf.RoundToInt(t.from / Step) : 0, count).Select(i => seat[i])) < 0.56f && t.Width > 1.25f && t.Width < 3f && t.Deep < 1.25f) t.kind = ThingKind.Sofa;
                else if (large > 1.7f && large < 2.35f && small > 0.66f && small < 2.15f) t.kind = ThingKind.Bed;
                else continue;
                found.Add(t);
            }
        }
    }
}
