using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VRoom
{
    /// <summary>Where the radiators and the lamps of a scanned room are.</summary>
    public sealed partial class RoomScan
    {
        public readonly List<Hole> Radiators = new List<Hole>();
        /// <summary>Points of the plan under the lamps of the ceiling.</summary>
        public readonly List<Vector2> Lamps = new List<Vector2>();

        // ---------------------------------------------------------------- radiators

        // A radiator is a row of equal upright ribs low at a wall. Folds of a curtain are upright too, but they go on far above it.
        void FindRadiators()
        {
            Radiators.Clear();
            var found = new List<Hole>[Walls.Count];
            System.Threading.Tasks.Parallel.For(0, Walls.Count, i => found[i] = RibsAt(i));
            foreach (var list in found) Radiators.AddRange(list);
        }

        List<Hole> RibsAt(int wall)
        {
            const float cell = 0.01f, tall = 1.4f, reach = 0.35f;
            var found = new List<Hole>();
            var line = Walls[wall];
            int n = (int)(line.length / cell);
            if (n < 50) return found;
            var c = Draw(new Vector2(line.length, tall), k =>
            {
                if (_part[k] != Furniture && _part[k] != FirstWall + wall) return false;
                float depth = line.Depth(Plan(Centre(k)));
                return depth > -reach && depth < reach && Vector2.Dot(Plan(_n[k]), line.normal) > 0.1f;
            }, p => new Vector3(line.Along(Plan(p)), p.y, line.Depth(Plan(p))));

            // how much lighter or darker than its neighbours a column is, in a band of heights
            float[] Band(float from, float to)
            {
                var sum = new float[n];
                int rows = 0;
                for (float y = from; y < to; y += 0.02f, rows++)
                {
                    int row = Mathf.Min(c.h - 1, (int)(y / tall * c.h)) * c.w;
                    var light = new float[n];
                    var ok = new bool[n];
                    for (int x = 0; x < n; x++)
                    {
                        int o = row + Mathf.Min(c.w - 1, (int)((x + 0.5f) * cell / line.length * c.w));
                        ok[x] = c.ok[o];
                        if (ok[x]) light[x] = Light(c.px[o]);
                    }

                    for (int x = 0; x < n; x++)
                    {
                        if (!ok[x]) continue;
                        float around = 0f;
                        int count = 0;
                        for (int d = -8; d <= 8; d++) if (x + d >= 0 && x + d < n && ok[x + d]) { around += light[x + d]; count++; }
                        sum[x] += light[x] - around / count;
                    }
                }

                for (int x = 0; x < n; x++) sum[x] /= Mathf.Max(1, rows);
                return sum;
            }

            float Alike(float[] a, int a0, float[] b, int b0, int count)
            {
                float ab = 0f, aa = 0f, bb = 0f;
                for (int i = 0; i < count; i++) { ab += a[a0 + i] * b[b0 + i]; aa += a[a0 + i] * a[a0 + i]; bb += b[b0 + i] * b[b0 + i]; }
                return aa < 1e-3f || bb < 1e-3f ? 0f : ab / Mathf.Sqrt(aa * bb);
            }

            float[] low = Band(0.16f, 0.32f), high = Band(0.32f, 0.48f), above = Band(0.95f, 1.25f);
            const int wide = 40;
            var ribs = new float[n];   // how clear the ribs are in the piece that begins here
            for (int x = 0; x + wide <= n; x += 2)
            {
                if (Alike(low, x, high, x, wide) < 0.55f || Alike(high, x, above, x, wide) > 0.45f) continue;
                float strong = 0f;
                for (int i = 0; i < wide; i++) strong += high[x + i] * high[x + i] + low[x + i] * low[x + i];
                if (Mathf.Sqrt(strong / (2 * wide)) < 4f) continue;
                float best = 0f;
                int period = 0;
                for (int p = 3; p <= 12; p++)
                {
                    float same = Mathf.Min(Alike(low, x, low, x + p, wide - p), Alike(high, x, high, x + p, wide - p));
                    float between = Mathf.Max(Alike(low, x, low, x + p / 2, wide - p / 2), Alike(high, x, high, x + p / 2, wide - p / 2));   // half a step further a rib meets a gap
                    if (same - Mathf.Max(0f, between) > best) { best = same - Mathf.Max(0f, between); period = p; }
                }

                if (best < 0.4f) continue;
                ribs[x] = best;
            }

            // how far from the wall the front of a column is
            var front = new float[n];
            for (int x = 0; x < n; x++)
            {
                var depths = new List<float>();
                for (float y = 0.2f; y < 0.56f; y += 0.02f)
                {
                    int o = Mathf.Min(c.h - 1, (int)(y / tall * c.h)) * c.w + Mathf.Min(c.w - 1, (int)((x + 0.5f) * cell / line.length * c.w));
                    if (c.ok[o]) depths.Add(c.depth[o]);
                }

                front[x] = depths.Count > 9 ? Middle(depths) : float.NaN;
            }

            // from the clearest piece to both sides, as far as the front stays flat: a curtain or the wall beside it lies at another depth
            while (true)
            {
                int seed = 0;
                for (int x = 1; x < n; x++) if (ribs[x] > ribs[seed]) seed = x;
                if (ribs[seed] == 0f) return found;
                var here = front.Skip(seed).Take(wide).Where(d => !float.IsNaN(d)).OrderBy(d => d).ToList();
                if (here.Count < wide / 2) { ribs[seed] = 0f; continue; }
                float flat = here[here.Count * 3 / 4];   // the ribs themselves, not the gaps between them
                bool On(int x) => x >= 0 && x < n && Mathf.Abs(front[x] - flat) < 0.035f;
                int from = seed + wide / 2, to = from;
                for (int x = from, gap = 0; x >= 0 && gap < 7; x--) if (On(x)) { from = x; gap = 0; } else gap++;
                for (int x = to, gap = 0; x < n && gap < 7; x++) if (On(x)) { to = x; gap = 0; } else gap++;
                Note("ribs wall " + wall + " at " + (seed * cell).ToString("F2") + " same " + ribs[seed].ToString("F2") + " depth " + flat.ToString("F2") + " " + (from * cell).ToString("F2") + ".." + ((to + 1) * cell).ToString("F2"));
                if (to - from > 30 && to - from < 260) found.Add(new Hole { wall = wall, from = from * cell, to = (to + 1) * cell, bottom = 0.1f, top = 0.65f });
                for (int x = Mathf.Max(0, Mathf.Min(from, seed) - wide); x <= Mathf.Min(n - 1, Mathf.Max(to, seed + wide)); x++) ribs[x] = 0f;
            }
        }

        // ---------------------------------------------------------------- lamps

        void FindLamps()
        {
            Lamps.Clear();
            if (!_ceilingSeen) return;
            const float cell = 0.02f;
            int nx = Mathf.CeilToInt(_size.x / cell), nz = Mathf.CeilToInt(_size.y / cell);
            var down = new float[nx * nz];   // how far under the ceiling the lowest thing is that hangs there
            var light = new float[nx * nz];
            var ok = new bool[nx * nz];
            for (int z = 0; z < nz; z++)
                for (int x = 0; x < nx; x++)
                {
                    int o = Mathf.Min(_ceiling.h - 1, (int)((z + 0.5f) * cell / _size.y * _ceiling.h)) * _ceiling.w + Mathf.Min(_ceiling.w - 1, (int)((x + 0.5f) * cell / _size.x * _ceiling.w));
                    if (!_ceiling.ok[o]) continue;
                    ok[z * nx + x] = true;
                    down[z * nx + x] = _ceiling.depth[o];
                    light[z * nx + x] = Light(_ceiling.px[o]);
                }

            float usual = Middle(Enumerable.Range(0, light.Length / 7).Select(i => i * 7).Where(i => ok[i]).Select(i => light[i]));
            FindLit(light, ok, nx, nz, cell, Mathf.Max(238f, usual + 35f));
            if (Lamps.Count > 2) FindLit(light, ok, nx, nz, cell, Mathf.Max(215f, usual + 35f));   // weaker ones among them
            if (Lamps.Count > 1) return;   // the lamps were on: what else stands out of the ceiling is not a lamp
            Lamps.Clear();

            // a ceiling of a scan is wavy: a lamp stands out of the ceiling around it
            var stands = new bool[down.Length];
            const int around = 15, step = 3;
            System.Threading.Tasks.Parallel.For(0, nz, z =>
            {
                var near = new List<float>();
                for (int x = 0; x < nx; x++)
                {
                    int i = z * nx + x;
                    if (!ok[i]) continue;
                    near.Clear();
                    for (int b = -around; b <= around; b += step)
                        for (int a = -around; a <= around; a += step)
                            if (x + a >= 0 && z + b >= 0 && x + a < nx && z + b < nz && ok[(z + b) * nx + x + a]) near.Add(down[(z + b) * nx + x + a]);
                    if (near.Count <= 20) continue;
                    near.Sort();
                    if (down[i] - near[near.Count / 2] > 0.015f) stands[i] = true;
                }
            });

            // what hangs lower, unless it goes on down to the floor as a wardrobe or a curtain does
            bool[] hangs = new bool[down.Length], stood = new bool[down.Length];
            for (int k = 0; k < Triangles; k++)
            {
                if (_part[k] != Furniture && _part[k] != Ceiling) continue;
                Spread(k, cell, p =>
                {
                    int x = (int)((p.x - _low.x) / cell), z = (int)((p.z - _low.y) / cell);
                    if (x < 0 || z < 0 || x >= nx || z >= nz) return;
                    if (p.y > 1.6f && p.y < Height - 0.12f) hangs[z * nx + x] = true;
                    else if (p.y > 1.1f && p.y <= 1.6f) stood[z * nx + x] = true;
                });
            }

            for (int i = 0; i < stands.Length; i++)
            {
                var p = _low + new Vector2(i % nx + 0.5f, i / nx + 0.5f) * cell;
                stands[i] = (stands[i] || hangs[i]) && !stood[i] && !Things.Exists(t => (t.kind == ThingKind.Wardrobe || t.kind == ThingKind.Fridge) && Covers(t, p, 0.1f));
            }

            var closed = new bool[stands.Length];
            for (int i = 0; i < closed.Length; i++) closed[i] = !stands[i];
            var done = new bool[stands.Length];
            for (int s = 0; s < stands.Length; s++)
            {
                if (!stands[s] || done[s]) continue;
                var spot = Region(closed, done, s, nx, nz);
                int x0 = spot.Min(i => i % nx), x1 = spot.Max(i => i % nx), z0 = spot.Min(i => i / nx), z1 = spot.Max(i => i / nx);
                float wide = (x1 - x0 + 1) * cell, deep = (z1 - z0 + 1) * cell, area = spot.Count * cell * cell;
                var middle = _low + new Vector2((x0 + x1 + 1) * 0.5f, (z0 + z1 + 1) * 0.5f) * cell;
                float wall = InRoom(middle) ? Walls.Min(w => Mathf.Abs(w.Depth(middle))) : 0f;
                Note("ceiling spot " + middle.x.ToString("F2") + " " + middle.y.ToString("F2") + " size " + wide.ToString("F2") + " x " + deep.ToString("F2") + " area " + area.ToString("F3") + " from wall " + wall.ToString("F2"));
                if (area < 0.002f || wide > 1.5f || deep > 1.5f || wall < 0.35f) continue;
                if (area < wide * deep * 0.35f) continue;   // a wire or a garland
                if (Lamps.Exists(l => Vector2.Distance(l, middle) < 0.5f)) continue;
                Lamps.Add(middle);
            }
        }

        // Lamps that were on are white on the picture of the ceiling. One lamp can be in the scan in two pieces, a little apart.
        void FindLit(float[] light, bool[] ok, int nx, int nz, float cell, float bright)
        {
            var known = Lamps.ToArray();
            var dark = new bool[light.Length];
            for (int i = 0; i < dark.Length; i++) dark[i] = !ok[i] || light[i] < bright;
            var done = new bool[light.Length];
            var spots = new List<(Vector2 lo, Vector2 hi)>();
            for (int s = 0; s < light.Length; s++)
            {
                if (dark[s] || done[s]) continue;
                var spot = Region(dark, done, s, nx, nz);
                if (spot.Count * cell * cell < 0.008f) continue;
                Vector2 lo = _low + new Vector2(spot.Min(i => i % nx), spot.Min(i => i / nx)) * cell, hi = _low + new Vector2(spot.Max(i => i % nx) + 1, spot.Max(i => i / nx) + 1) * cell;
                spots.Add((lo, hi));
            }

            for (int i = 0; i < spots.Count; i++)
                for (int j = i + 1; j < spots.Count; j++)
                {
                    var (a, b) = (spots[i], spots[j]);
                    Vector2 lo = Vector2.Min(a.lo, b.lo), hi = Vector2.Max(a.hi, b.hi), gap = Vector2.Max(Vector2.Max(a.lo - b.hi, b.lo - a.hi), Vector2.zero);
                    if (gap.magnitude > 0.35f || Mathf.Max(hi.x - lo.x, hi.y - lo.y) > 1.9f) continue;
                    spots[i] = (lo, hi);
                    spots.RemoveAt(j);
                    i = -1;   // the joined one may reach another
                    break;
                }

            foreach (var (lo, hi) in spots)
            {
                Vector2 size = hi - lo, middle = (lo + hi) * 0.5f;
                Note("lit " + middle.ToString("F2") + " size " + size.ToString("F2"));
                if (Mathf.Max(size.x, size.y) < 0.12f || Mathf.Max(size.x, size.y) > 2.6f || Mathf.Min(size.x, size.y) > 0.9f || !InRoom(middle)) continue;
                if (known.Length > 0 && (Mathf.Max(size.x, size.y) < 0.6f || Mathf.Max(size.x, size.y) < Mathf.Min(size.x, size.y) * 1.8f || known.Any(l => (l - middle).magnitude < 0.9f))) continue;
                Lamps.Add(middle);
            }
        }

        // ---------------------------------------------------------------- columns

        // A post stands away from the walls and is seen all the way up from above the furniture to the ceiling or to the beam on it.
        void FindColumns()
        {
            Columns.Clear();
            const float cell = 0.04f, from = 1.6f;
            const int edge = 6;
            int bins = Mathf.FloorToInt((Mathf.Min(2.3f, Height - 0.35f) - from) / 0.1f);
            if (bins < 3) return;
            int nx = Mathf.CeilToInt(_size.x / cell) + edge * 2, nz = Mathf.CeilToInt(_size.y / cell) + edge * 2;
            var seen = new int[nx * nz];
            for (int k = 0; k < Triangles; k++)
            {
                if (_part[k] != Furniture || Mathf.Abs(_n[k].y) > 0.5f || Centre(k).y < from - 0.5f) continue;
                Spread(k, 0.03f, p =>
                {
                    int x = (int)((p.x - _low.x) / cell) + edge, z = (int)((p.z - _low.y) / cell) + edge, y = Mathf.FloorToInt((p.y - from) / 0.1f);
                    if (x >= edge && z >= edge && x < nx - edge && z < nz - edge && y >= 0 && y < bins) seen[z * nx + x] |= 1 << y;
                });
            }

            // the surface of a post may run from one cell into the next one on its way up
            var mask = new bool[seen.Length];
            for (int i = nx + 1; i < seen.Length - nx - 1; i++)
            {
                if (seen[i] == 0) continue;
                int all = seen[i] | seen[i - 1] | seen[i + 1] | seen[i - nx] | seen[i + nx], count = 0;
                for (int b = 0; b < bins; b++) count += all >> b & 1;
                mask[i] = count >= bins * 0.8f;
            }

            mask = Grow(Grow(mask, nx, nz, 2, true), nx, nz, 2, false);
            FillInside(mask, nx, nz);
            var open = mask.Select(m => !m).ToArray();
            var done = new bool[mask.Length];
            for (int s = 0; s < mask.Length; s++)
            {
                if (!mask[s] || done[s]) continue;
                var post = Region(open, done, s, nx, nz);
                if (post.Count < 12) continue;
                Trim(post, nx, nz, out int x0, out int x1, out int z0, out int z1);
                Vector2 lo = _low + new Vector2(x0 - edge, z0 - edge) * cell, hi = _low + new Vector2(x1 + 1 - edge, z1 + 1 - edge) * cell, size = hi - lo, middle = (lo + hi) * 0.5f;
                float full = post.Count / ((x1 - x0 + 1f) * (z1 - z0 + 1f)), wall = InRoom(middle) ? Walls.Min(w => OffWall(w, middle)) - Mathf.Max(size.x, size.y) * 0.5f : 0f;
                Note("post " + middle.ToString("F2") + " size " + size.ToString("F2") + " full " + full.ToString("F2") + " from wall " + wall.ToString("F2"));
                if (Mathf.Min(size.x, size.y) < 0.18f || Mathf.Max(size.x, size.y) > 0.9f || full < 0.6f || wall < 0.25f) continue;
                if (Things.Exists(t => (t.kind == ThingKind.Wardrobe || t.kind == ThingKind.Fridge) && Covers(t, middle, 0.05f))) continue;
                Columns.Add((lo, hi));
            }
        }

        static float OffWall(WallLine w, Vector2 p) => Vector2.Distance(p, w.a + w.dir * Mathf.Clamp(w.Along(p), 0f, w.length));
    }
}
