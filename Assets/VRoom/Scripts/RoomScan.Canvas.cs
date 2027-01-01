using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The walls and the ceiling of a scan as flat pictures with a depth: doors, windows, radiators and lamps are looked for on them.
    /// The pictures live only while the scan is read; nothing of them gets into the project.
    /// </summary>
    public sealed partial class RoomScan
    {
        sealed class Canvas
        {
            public int w, h;
            public float ppm;             // pixels in a metre
            public Vector3[] px;          // colours 0..255
            public float[] depth;
            public bool[] ok;
        }

        Canvas[] _faces;      // of every wall: along it, and up
        Canvas _ceiling;      // x and z from _low; its depth is how far down from the ceiling a place is
        Vector2 _low, _size;

        const float FinePpm = 250f, MostPixels = 4e6f, MostSide = 4096f;

        void Project()
        {
            _low = Walls[0].a;
            var hi = _low;
            foreach (var w in Walls) { _low = Vector2.Min(_low, w.a); hi = Vector2.Max(hi, w.a); }
            _size = hi - _low;
            _faces = new Canvas[Walls.Count];
            System.Threading.Tasks.Parallel.For(-1, Walls.Count, i =>
            {
                if (i < 0) { _ceiling = Draw(_size, k => _part[k] == Ceiling, p => new Vector3(p.x - _low.x, p.z - _low.y, Height - p.y), 100f); return; }
                var w = Walls[i];
                _faces[i] = Draw(new Vector2(w.length, Height), k => _part[k] == FirstWall + i, p => new Vector3(w.Along(Plan(p)), p.y, w.Depth(Plan(p))));
            });
        }

        Canvas Draw(Vector2 size, Func<int, bool> take, Func<Vector3, Vector3> place, float finest = FinePpm)
        {
            float ppm = Mathf.Min(finest, Mathf.Sqrt(MostPixels / Mathf.Max(size.x * size.y, 0.01f)), MostSide / Mathf.Max(size.x, size.y));
            var c = new Canvas { ppm = ppm, w = Mathf.Max(8, Mathf.RoundToInt(size.x * ppm)), h = Mathf.Max(8, Mathf.RoundToInt(size.y * ppm)) };
            c.px = new Vector3[c.w * c.h];
            c.depth = new float[c.px.Length];
            c.ok = new bool[c.px.Length];
            float kx = c.w / size.x, ky = c.h / size.y;
            for (int k = 0; k < Triangles; k++)
            {
                if (!take(k)) continue;
                int i0 = _t[k * 3], i1 = _t[k * 3 + 1], i2 = _t[k * 3 + 2];
                Vector3 a = place(_v[i0]), b = place(_v[i1]), d = place(_v[i2]);
                a.x *= kx; b.x *= kx; d.x *= kx;
                a.y *= ky; b.y *= ky; d.y *= ky;
                Fill(c, a, b, d, _uv[i0], _uv[i1], _uv[i2], _mat[k]);
            }

            return c;
        }

        // One triangle on a canvas (z is towards the room: the nearest surface wins).
        void Fill(Canvas c, Vector3 a, Vector3 b, Vector3 d, Vector2 ua, Vector2 ub, Vector2 ud, int material)
        {
            float det = (b.x - a.x) * (d.y - a.y) - (b.y - a.y) * (d.x - a.x);
            if (Mathf.Abs(det) < 1e-4f) return;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x, d.x) - 0.5f)), x1 = Mathf.Min(c.w - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x, d.x)));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y, d.y) - 0.5f)), y1 = Mathf.Min(c.h - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y, d.y)));
            var m = _materials[material];
            var picture = m.image >= 0 && m.image < _pictures.Length ? _pictures[m.image] : null;
            Vector2 ux = Vector2.zero, uy = Vector2.zero;   // how the place on the picture moves with a pixel to the right and up
            int fine = 1;
            if (picture != null)
            {
                ux = ((ub - ua) * (d.y - a.y) - (ud - ua) * (b.y - a.y)) / det;
                uy = ((ud - ua) * (b.x - a.x) - (ub - ua) * (d.x - a.x)) / det;
                float texels = Mathf.Sqrt(Mathf.Abs(ux.x * uy.y - ux.y * uy.x) * picture.w * picture.h);
                fine = Mathf.Clamp(Mathf.RoundToInt(texels), 1, 4);
            }

            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f - a.x, py = y + 0.5f - a.y;
                    float s = (px * (d.y - a.y) - py * (d.x - a.x)) / det, t = (py * (b.x - a.x) - px * (b.y - a.y)) / det;
                    if (s < -1e-4f || t < -1e-4f || s + t > 1.0002f) continue;
                    int o = y * c.w + x;
                    float z = a.z + (b.z - a.z) * s + (d.z - a.z) * t;
                    if (c.ok[o] && z <= c.depth[o]) continue;
                    c.ok[o] = true;
                    c.depth[o] = z;
                    if (picture == null) { c.px[o] = new Vector3(m.color.r, m.color.g, m.color.b) * 255f; continue; }
                    var uv = ua + (ub - ua) * s + (ud - ua) * t;
                    var sum = Vector3.zero;
                    for (int j = 0; j < fine; j++)
                        for (int i = 0; i < fine; i++) sum += Look(picture, uv + ux * ((i + 0.5f) / fine - 0.5f) + uy * ((j + 0.5f) / fine - 0.5f));
                    c.px[o] = sum / (fine * fine);
                }
        }

        static Vector3 Look(Picture p, Vector2 uv)
        {
            float x = Mathf.Clamp(uv.x * p.w - 0.5f, 0f, p.w - 1.001f), y = Mathf.Clamp(uv.y * p.h - 0.5f, 0f, p.h - 1.001f);
            int ix = (int)x, iy = (int)y;
            float fx = x - ix, fy = y - iy;
            int o = iy * p.w + ix, r = p.w > 1 ? 1 : 0, u = p.h > 1 ? p.w : 0;
            Color32 a = p.px[o], b = p.px[o + r], c = p.px[o + u], d = p.px[o + u + r];
            float ka = (1f - fx) * (1f - fy), kb = fx * (1f - fy), kc = (1f - fx) * fy, kd = fx * fy;
            return new Vector3(a.r * ka + b.r * kb + c.r * kc + d.r * kd, a.g * ka + b.g * kb + c.g * kc + d.g * kd, a.b * ka + b.b * kb + c.b * kc + d.b * kd);
        }

        static float Light(Vector3 c) => c.x * 0.3f + c.y * 0.59f + c.z * 0.11f;

        // The places around this one that are not ok, as far as they go on without a break.
        static List<int> Region(bool[] ok, bool[] done, int start, int nw, int nh)
        {
            var found = new List<int>();
            var open = new Stack<int>();
            done[start] = true;
            open.Push(start);
            while (open.Count > 0)
            {
                int i = open.Pop(), x = i % nw, y = i / nw;
                found.Add(i);
                for (int d = 0; d < 4; d++)
                {
                    int a = x + (d == 0 ? 1 : d == 1 ? -1 : 0), b = y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (a < 0 || b < 0 || a >= nw || b >= nh) continue;
                    int j = b * nw + a;
                    if (ok[j] || done[j]) continue;
                    done[j] = true;
                    open.Push(j);
                }
            }

            return found;
        }

        static float Middle(IEnumerable<float> values)
        {
            var all = values.ToList();
            if (all.Count == 0) return 0f;
            all.Sort();
            return all[all.Count / 2];
        }
    }
}
