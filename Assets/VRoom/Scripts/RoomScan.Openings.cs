using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The doors and the windows of a scanned room. A window, an open door or a door in a thick wall is a place where the scan goes on
    /// behind the wall. Another closed door lies in the wall, so it is found by its lines: two upright ones from the floor and one across at
    /// the height of a door.
    /// </summary>
    public sealed partial class RoomScan
    {
        void FindOpenings()
        {
            Openings.Clear();
            Mirrors.Clear();
            for (int i = 0; i < Walls.Count; i++)
            {
                FindGaps(i, _faces[i]);
                FindRound(i, _faces[i]);
            }

            // A closed door that lies in its wall: the clearest one when no way in was found yet, and every other that is as clear as a door.
            var closed = new Hole[Walls.Count];
            _before = new Canvas[Walls.Count];
            System.Threading.Tasks.Parallel.For(0, Walls.Count, i =>
            {
                closed[i] = FindClosedDoor(i, _faces[i]);
                if (closed[i] != null && closed[i].score > SureDoor) return;
                // a door that is a little open, or a wall that leans: the leaf stands out of the wall and was taken for a thing before it
                var w = Walls[i];
                _before[i] = Draw(new Vector2(w.length, Height), k => _part[k] == FirstWall + i || _part[k] == Furniture && Vector2.Dot(Plan(_n[k]), w.normal) > 0.9f && w.Depth(Plan(Centre(k))) < 0.2f,
                    p => new Vector3(w.Along(Plan(p)), p.y, w.Depth(Plan(p))), 125f);
                var other = FindClosedDoor(i, _before[i]);
                if (other != null && (closed[i] == null || other.score > closed[i].score + 5f)) closed[i] = other; else _before[i] = null;
            });
            foreach (var door in closed.Where(d => d != null).OrderByDescending(d => d.score))
            {
                if (Openings.Exists(o => o.wall == door.wall && o.from < door.to + 0.1f && o.to > door.from - 0.1f)) continue;
                if (!Openings.Exists(o => !o.window) || door.score > SureDoor && door.top > 1.93f) Openings.Add(door);   // a tall mirror is a little lower than a door
            }

            foreach (var o in Openings)
            {
                if (o.window || o.open) continue;
                var face = closed[o.wall] == o && _before[o.wall] != null ? _before[o.wall] : _faces[o.wall];
                o.color = ColorOf(o, face);
                Hinge(o, face);
            }
        }

        Canvas[] _before;   // a wall with what stands close to it, where a door was found on that picture

        // The handle and the lock are spots of another colour near one edge of a door, at the height of a hand: the hinges are at the other
        // edge. A door that lies even with the wall opens into the room, one that lies deep in the wall opens the other way.
        void Hinge(Hole door, Canvas c)
        {
            float length = Walls[door.wall].length, lightOf = Light(new Vector3(door.color.r, door.color.g, door.color.b) * 255f);
            var depths = new List<float>();
            float Spots(float from, float to)
            {
                int spots = 0, seen = 0;
                for (float y = 0.85f; y < 1.3f; y += Dot)
                    for (float x = from; x < to; x += Dot)
                    {
                        int o = Mathf.Min(c.h - 1, (int)(y * c.h / Height)) * c.w + Mathf.Clamp((int)(x * c.w / length), 0, c.w - 1);
                        if (!c.ok[o]) continue;
                        seen++;
                        depths.Add(c.depth[o]);
                        if (Mathf.Abs(Light(c.px[o]) - lightOf) > 45f) spots++;
                    }

                return seen < 200 ? 0f : (float)spots / seen;
            }

            float edge = (door.to - door.from) * 0.07f, wide = 0.13f;
            float first = Spots(door.from + edge, door.from + edge + wide), last = Spots(door.to - edge - wide, door.to - edge);
            door.hingeAtEnd = first > last;
            if (depths.Count > 0) door.inward = Middle(depths) > -0.05f;
            Note("door handle: spots " + first.ToString("F3") + " / " + last.ToString("F3") + " depth " + Middle(depths).ToString("F3"));
        }

        // The colour that most of a door has: the middle one, so bags on its hooks do not count.
        Color ColorOf(Hole door, Canvas c)
        {
            var seen = new List<Vector3>();
            float length = Walls[door.wall].length, wide = (door.to - door.from) * 0.15f;
            for (float y = door.bottom + 0.15f; y < door.top - 0.15f; y += Square)
                for (float x = door.from + wide; x < door.to - wide; x += Square)
                {
                    int o = Mathf.Min(c.h - 1, (int)(y * c.h / Height)) * c.w + Mathf.Min(c.w - 1, (int)(x * c.w / length));
                    if (c.ok[o]) seen.Add(c.px[o]);
                }

            if (seen.Count == 0) return Color.black;
            float Middle(Func<Vector3, float> of) { var all = seen.Select(of).OrderBy(v => v).ToList(); return all[all.Count / 2] / 255f; }
            return new Color(Middle(v => v.x), Middle(v => v.y), Middle(v => v.z));
        }

        const float Square = 0.02f;   // the cells in which a wall is looked through
        const float SureDoor = 170f;  // the lines of a door that is surely one

        // A long wall is never quite straight: how deep its own surface lies at every column. Above and below a window there is wall too.
        static float[] Surface(float[] depth, bool[] unseen, int nw, int nh)
        {
            var at = new float[nw];
            for (int x = 0; x < nw; x++)
            {
                var seen = new List<float>();
                for (int y = 0; y < nh; y++) { int i = y * nw + x; if (!unseen[i] && depth[i] > -0.15f && depth[i] < 0.06f) seen.Add(depth[i]); }
                seen.Sort();
                at[x] = seen.Count < 8 ? float.NaN : seen[seen.Count * 4 / 5];
            }

            const int around = 40;
            var even = new float[nw];
            for (int x = 0; x < nw; x++) even[x] = Mathf.Clamp(Middle(Enumerable.Range(x - around, around * 2 + 1).Where(i => i >= 0 && i < nw && !float.IsNaN(at[i])).Select(i => at[i])), -0.15f, 0f);
            return even;
        }

        // Windows and open doors.
        void FindGaps(int wall, Canvas c)
        {
            var line = Walls[wall];
            int nw = Mathf.Max(1, (int)(line.length / Square)), nh = Mathf.Max(1, (int)(Height / Square));
            var deep = new bool[nw * nh];
            var unseen = new bool[nw * nh];
            var depth = new float[nw * nh];
            float wallLight = 0f;
            int wallCount = 0;
            var light = new float[nw * nh];
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    int o = Mathf.Min(c.h - 1, (int)((y + 0.5f) * Square * c.h / Height)) * c.w + Mathf.Min(c.w - 1, (int)((x + 0.5f) * Square * c.w / line.length));
                    if (!c.ok[o]) { unseen[y * nw + x] = true; continue; }
                    depth[y * nw + x] = c.depth[o];
                    light[y * nw + x] = Light(c.px[o]);
                }

            var surface = Surface(depth, unseen, nw, nh);
            for (int i = 0; i < depth.Length; i++)
            {
                if (unseen[i]) continue;
                depth[i] -= surface[i % nw];
                if (depth[i] < -0.1f) deep[i] = true;
                else { wallLight += light[i]; wallCount++; }
            }

            wallLight /= Mathf.Max(1, wallCount);
            FindDoorway(wall, deep, unseen, nw, nh);
            var closed = new bool[deep.Length];
            for (int i = 0; i < closed.Length; i++) closed[i] = !deep[i];
            var done = new bool[deep.Length];
            for (int s = 0; s < deep.Length; s++)
            {
                if (!deep[s] || done[s]) continue;
                var cells = Region(closed, done, s, nw, nh);
                if (cells.Count * Square * Square < 0.2f) continue;
                int[] columns = new int[nw], rows = new int[nh];
                foreach (int i in cells) { columns[i % nw]++; rows[i / nw]++; }
                int mostColumn = columns.Max(), mostRow = rows.Max();
                int x0 = 0, x1 = nw - 1, y0 = 0, y1 = nh - 1;
                while (columns[x0] < mostColumn * 0.5f) x0++;
                while (columns[x1] < mostColumn * 0.5f) x1--;
                while (rows[y0] < mostRow * 0.5f) y0++;
                while (rows[y1] < mostRow * 0.5f) y1--;
                var hole = new Hole { wall = wall, from = x0 * Square, to = (x1 + 1) * Square, bottom = y0 * Square, top = (y1 + 1) * Square };
                float wide = hole.to - hole.from, high = hole.top - hole.bottom;
                int inside = cells.Count(i => i % nw >= x0 && i % nw <= x1 && i / nw >= y0 && i / nw <= y1);
                Note("deep wall " + wall + " " + hole.from.ToString("F2") + ".." + hole.to.ToString("F2") + " h " + hole.bottom.ToString("F2") + ".." + hole.top.ToString("F2") + " cells " + cells.Count + " inside " + inside);
                if (inside < (x1 - x0 + 1) * (y1 - y0 + 1) * 0.6f) continue;

                var depths = cells.Select(i => -depth[i]).ToList();
                depths.Sort();
                float middle = depths[depths.Count / 2];
                float uneven = depths[depths.Count * 9 / 10] - depths[depths.Count / 10];   // a door and the back of a niche are flat, the room in a mirror is not
                // a closed door deep in a thick wall, often with a step before it
                if (high > 1.85f && high < 2.4f && wide > 0.6f && wide < 1.2f && hole.bottom < 0.4f && uneven < 0.1f && middle < 0.8f)
                {
                    hole.score = 1f;
                    Note("deep door wall " + wall + " " + hole.from.ToString("F2") + ".." + hole.to.ToString("F2") + " depth " + middle.ToString("F2"));
                    Openings.Add(hole);
                    continue;
                }

                if (hole.bottom < 0.12f && hole.top > 1.75f && wide > 0.55f && wide < 3f)
                {
                    hole.bottom = 0f;
                    hole.score = 1f;
                    hole.open = true;
                    Openings.Add(hole);
                    continue;
                }

                if (wide < 0.25f || high < 0.4f || hole.top < 1.3f) continue;   // the niche of a radiator, a shelf in the wall
                // A mirror looks like a hole in the wall too: the room in it goes on behind the wall. A window has straight sides, a sill and a top.
                float sides = 0f, reach = Mathf.Clamp(middle, 0.1f, 0.35f);
                for (int k = 0; k < Triangles; k++)
                {
                    if (_part[k] != FirstWall + wall) continue;
                    var p = Centre(k);
                    float along = line.Along(Plan(p)), d = surface[Mathf.Clamp((int)(along / Square), 0, nw - 1)] - line.Depth(Plan(p));
                    if (d < 0.03f || d > reach + 0.02f) continue;
                    float sideways = Vector2.Dot(Plan(_n[k]), line.dir), up = _n[k].y;
                    bool left = sideways > 0.8f && Mathf.Abs(along - hole.from) < 0.1f, right = sideways < -0.8f && Mathf.Abs(along - hole.to) < 0.1f;
                    bool low = up > 0.8f && Mathf.Abs(p.y - hole.bottom) < 0.1f, high2 = up < -0.8f && Mathf.Abs(p.y - hole.top) < 0.1f;
                    if (left || right || low || high2) sides += _area[k];
                }

                float straight = sides / ((wide + high) * 2f * reach);
                float bright = cells.Average(i => light[i]) / Mathf.Max(1f, wallLight);
                hole.score = straight + Mathf.Clamp(bright - 0.8f, -0.4f, 0.6f);
                if (uneven < 0.09f && wide > 0.8f && wide > high * 0.7f && high > 0.7f) hole.score += 0.25f;   // as large and as flat as a window
                hole.window = true;
                Note("gap wall " + wall + " " + hole.from.ToString("F2") + ".." + hole.to.ToString("F2") + " h " + hole.bottom.ToString("F2") + ".." + hole.top.ToString("F2") + " depth " + middle.ToString("F2") + " straight " + straight.ToString("F2") + " bright " + bright.ToString("F2") + " uneven " + uneven.ToString("F2"));
                if (wide >= 0.4f && hole.score >= 0.45f) Openings.Add(hole);
                else if ((uneven > 0.09f || straight < 0.3f) && wide < 1.6f && high > 0.5f && hole.bottom > 0.15f)
                {
                    // at the frame the glass is close to the wall
                    bool Behind(int x, int y) { int o = y * nw + x; return depth[o] < -0.025f; }
                    int Count(int a0, int a1, int b0, int b1) { int n = 0; for (int y = b0; y <= b1; y++) for (int x = a0; x <= a1; x++) if (Behind(x, y)) n++; return n; }
                    for (int step = 0; step < 12 && x0 > 1 && Count(x0 - 1, x0 - 1, y0, y1) > (y1 - y0) * 0.5f; step++) x0--;
                    for (int step = 0; step < 12 && x1 < nw - 2 && Count(x1 + 1, x1 + 1, y0, y1) > (y1 - y0) * 0.5f; step++) x1++;
                    for (int step = 0; step < 12 && y0 > 1 && Count(x0, x1, y0 - 1, y0 - 1) > (x1 - x0) * 0.5f; step++) y0--;
                    for (int step = 0; step < 12 && y1 < nh - 2 && Count(x0, x1, y1 + 1, y1 + 1) > (x1 - x0) * 0.5f; step++) y1++;
                    Mirrors.Add(new Hole { wall = wall, from = x0 * Square, to = (x1 + 1) * Square, bottom = y0 * Square, top = (y1 + 1) * Square });
                }
            }
        }

        // A circle on an even wall that is larger than a clock is a mirror: its edge is another colour than the wall all the way around.
        void FindRound(int wall, Canvas c)
        {
            const int angles = 48;
            const float step = 0.03f;
            float length = Walls[wall].length;
            var ways = Enumerable.Range(0, angles).Select(i => new Vector2(Mathf.Cos(i * Mathf.PI * 2f / angles), Mathf.Sin(i * Mathf.PI * 2f / angles))).ToArray();
            bool At(Vector2 p, out Vector3 color)
            {
                color = default;
                if (p.x < 0f || p.y < 0f || p.x >= length || p.y >= Height) return false;
                int o = Mathf.Min(c.h - 1, (int)(p.y / Height * c.h)) * c.w + Mathf.Min(c.w - 1, (int)(p.x / length * c.w));
                color = c.px[o];
                return c.ok[o];
            }

            var found = new List<(float score, Vector2 middle, float r)>();
            System.Threading.Tasks.Parallel.For(0, Mathf.Max(0, (int)((Height - 1f) / step)), row =>
            {
                float y = 0.75f + row * step;
                for (float x = 0.25f; x < length - 0.25f; x += step)
                    for (float r = 0.24f; r < 0.62f && y - r > 0.5f && y + r < Height; r += 0.02f)
                    {
                        int edge = 0, even = 0, seen = 0;
                        float sum = 0f;
                        for (int i = 0; i < angles && seen - edge < angles / 6; i++)
                        {
                            var p = new Vector2(x, y);
                            if (!At(p + ways[i] * (r - 0.03f), out var inner) || !At(p + ways[i] * (r + 0.03f), out var outer)) continue;
                            seen++;
                            float change = (inner - outer).magnitude;
                            sum += Mathf.Min(change, 80f);
                            if (change > 30f) edge++;
                            if (At(p + ways[i] * (r + 0.07f), out var further) && (further - outer).magnitude < 30f) even++;
                        }

                        if (seen < angles * 0.75f || edge < seen * 0.85f || even < seen * 0.75f || y - r > 1.5f) continue;   // one looks into a mirror: higher up it is something else
                        lock (found) found.Add((sum / seen, new Vector2(x, y), r));
                    }
            });

            foreach (var (score, middle, r) in found.OrderByDescending(f => f.score))
            {
                if (Mirrors.Exists(m => m.wall == wall && middle.x + r > m.from && middle.x - r < m.to && middle.y + r > m.bottom && middle.y - r < m.top)) continue;
                Note("round wall " + wall + " " + middle.ToString("F2") + " r " + r.ToString("F2") + " change " + score.ToString("F0"));
                Mirrors.Add(new Hole { wall = wall, from = middle.x - r, to = middle.x + r, bottom = middle.y - r, top = middle.y + r });
            }
        }

        // An open door with nothing of the next room in the scan: a hole from the floor to the height of a door, with the wall above it. Where
        // furniture hides a wall there is a hole too, so the place before it must be free.
        void FindDoorway(int wall, bool[] deep, bool[] unseen, int nw, int nh)
        {
            var line = Walls[wall];
            var closed = new bool[deep.Length];
            for (int i = 0; i < closed.Length; i++) closed[i] = !deep[i] && !unseen[i];
            var done = new bool[deep.Length];
            for (int s = 0; s < deep.Length; s++)
            {
                if (closed[s] || done[s]) continue;
                var cells = Region(closed, done, s, nw, nh);
                if (cells.Count * Square * Square < 0.9f || cells.Count(i => unseen[i]) < cells.Count * 0.3f) continue;
                int[] columns = new int[nw], rows = new int[nh];
                foreach (int i in cells) { columns[i % nw]++; rows[i / nw]++; }
                int x0 = 0, x1 = nw - 1, y1 = nh - 1;
                while (columns[x0] < columns.Max() * 0.5f) x0++;
                while (columns[x1] < columns.Max() * 0.5f) x1--;
                while (rows[y1] < rows.Max() * 0.5f) y1--;
                var hole = new Hole { wall = wall, from = x0 * Square, to = (x1 + 1) * Square, top = (y1 + 1) * Square, open = true, score = 1f };
                float wide = hole.to - hole.from;
                int inside = cells.Count(i => i % nw >= x0 && i % nw <= x1 && i / nw <= y1);
                if (wide < 0.6f || wide > 1.7f || hole.top < 1.85f || hole.top > 2.35f || hole.top > Height - 0.1f || inside < (x1 - x0 + 1) * (y1 + 1) * 0.88f || cells.Count > inside * 1.15f) continue;
                const int n = 12;
                var full = new bool[n * n];
                for (int k = 0; k < Triangles; k++)
                {
                    if (_part[k] != Furniture) continue;
                    var p = Centre(k);
                    float along = (line.Along(Plan(p)) - hole.from) / wide, depth = line.Depth(Plan(p));
                    if (along > 0f && along < 1f && depth > 0f && depth < 0.7f && p.y > 0.15f && p.y < 1.8f) full[(int)(p.y / 1.8f * n) * n + (int)(along * n)] = true;
                }

                int before = full.Count(q => q);
                Note("doorway wall " + wall + " " + hole.from.ToString("F2") + ".." + hole.to.ToString("F2") + " top " + hole.top.ToString("F2") + " inside " + inside + " of " + cells.Count + " before " + before);
                if (before > n * n / 5) continue;
                Openings.Add(hole);
                foreach (int i in cells) deep[i] = false;
            }
        }

        readonly List<string> _notes = new List<string>();
        void Note(string text) { lock (_notes) _notes.Add(text); }   // some of the work is done on several threads
        /// <summary>What was weighed up on the way, for checking.</summary>
        public IReadOnlyList<string> Notes => _notes;

        const float Dot = 0.01f;

        // The lines of a closed door on the picture of a wall.
        Hole FindClosedDoor(int wall, Canvas c)
        {
            var line = Walls[wall];
            int nw = (int)(line.length / Dot), nh = (int)(Mathf.Min(Height, 2.45f) / Dot);
            if (nw < 70 || nh < 190) return null;
            var color = new Vector3[nw * nh];
            var ok = new bool[nw * nh];
            float kx = c.w / line.length * Dot, ky = c.h / Height * Dot;
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    var sum = Vector3.zero;
                    int count = 0;
                    for (int j = 0; j < 3; j++)
                        for (int i = 0; i < 3; i++)
                        {
                            int o = Mathf.Min(c.h - 1, (int)((y + (j + 0.5f) / 3f) * ky)) * c.w + Mathf.Min(c.w - 1, (int)((x + (i + 0.5f) / 3f) * kx));
                            if (!c.ok[o] || c.depth[o] < -0.13f) continue;
                            sum += c.px[o];
                            count++;
                        }

                    if (count < 5) continue;
                    ok[y * nw + x] = true;
                    color[y * nw + x] = sum / count;
                }

            // nothing stands in front of a door: the wall is seen down to the floor
            var open = new float[nw];
            for (int x = 0; x < nw; x++)
            {
                int seen = 0;
                for (int y = 8; y < 60; y++) if (ok[y * nw + x]) seen++;
                open[x] = seen / 52f;
            }

            // how clear a line is: the change of colour across it, the same way all along (the middle of ten pieces)
            float Line(Vector3[] steps, int count)
            {
                if (count < 30) return 0f;
                var parts = new List<float>();
                int size = count / 10;
                for (int p = 0; p < 10; p++)
                {
                    var sum = Vector3.zero;
                    for (int i = 0; i < size; i++) sum += steps[p * size + i];
                    parts.Add((sum / size).magnitude);
                }

                parts.Sort();
                return (parts[3] + parts[4] + parts[5]) / 3f;
            }

            var row = new Vector3[Mathf.Max(nw, nh)];
            var upright = new float[nw];
            for (int x = 3; x + 3 < nw; x++)
            {
                int count = 0, tall = 0;
                for (int y = 8; y < 185; y++)
                {
                    tall++;
                    int o = y * nw + x;
                    if (ok[o - 2] && ok[o + 2]) row[count++] = color[o + 2] - color[o - 2];
                }

                upright[x] = count > tall * 0.45f ? Line(row, count) : 0f;
            }

            // the usual colour of a column, and of a few columns or rows beside an edge
            var usual = new Vector3[nw];
            for (int x = 0; x < nw; x++)
            {
                var seen = new List<Vector3>();
                for (int y = 8; y < 185; y += 3) if (ok[y * nw + x]) seen.Add(color[y * nw + x]);
                usual[x] = new Vector3(Middle(seen.Select(c1 => c1.x)), Middle(seen.Select(c1 => c1.y)), Middle(seen.Select(c1 => c1.z)));
            }

            // the middle one of five, so that a dark gap beside the edge does not count
            Vector3 Five(Func<int, Vector3> at)
            {
                var five = new[] { at(2), at(3), at(4), at(5), at(6) };
                return new Vector3(Middle(five.Select(q => q.x)), Middle(five.Select(q => q.y)), Middle(five.Select(q => q.z)));
            }

            Vector3 Beside(int x, int side) => Five(i => usual[Mathf.Clamp(x + side * i, 0, nw - 1)]);

            Vector3 Level(int a, int b, int y, int side) => Five(i =>
            {
                var sum = Vector3.zero;
                int count = 0, r = Mathf.Min(y + side * i, nh - 1) * nw;
                for (int x = a + 4; x < b - 3; x += 6)
                {
                    if (!ok[r + x]) continue;
                    sum += color[r + x];
                    count++;
                }

                return sum / Mathf.Max(1, count);
            });

            // an upright edge of a door goes up to its top, the edge of a thing beside the door ends lower
            float Corner(int at, int y)
            {
                float most = 0f;
                for (int x = at - 1; x <= at + 1; x++)
                {
                    var sum = Vector3.zero;
                    int count = 0;
                    for (int r = y - 24; r < y - 2; r++)
                    {
                        int o = r * nw + x;
                        if (!ok[o - 2] || !ok[o + 2]) continue;
                        sum += color[o + 2] - color[o - 2];
                        count++;
                    }

                    if (count >= 8) most = Mathf.Max(most, sum.magnitude / count);
                }

                return Mathf.Min(most, 30f);
            }

            float Across(int a, int b, int y)
            {
                int count = 0;
                for (int x = a + 2; x < b - 1; x++)
                {
                    int o = y * nw + x;
                    if (ok[o - 2 * nw] && ok[o + 2 * nw]) row[count++] = color[o + 2 * nw] - color[o - 2 * nw];
                }

                return count > (b - a) * 0.6f ? Line(row, count) : 0f;
            }

            Hole best = null;
            for (int a = 3; a + 62 < nw; a++)
            {
                if (upright[a] < 6f || upright[a] < upright[a - 1] || upright[a] < upright[a + 1]) continue;
                for (int b = a + 62; b <= a + 115 && b + 3 < nw; b++)
                {
                    if (upright[b] < 6f || upright[b] < upright[b - 1] || upright[b] < upright[b + 1]) continue;
                    float free = 0f;
                    for (int x = a; x <= b; x++) free += open[x];
                    if (free / (b - a + 1) < 0.75f) continue;
                    for (int y = 186; y + 3 < Mathf.Min(nh, 232); y++)
                    {
                        float across = Across(a, b, y);
                        if (across < 6f) continue;
                        // The case of the door rather than the leaf in it: outside is the wall, and the case has one colour all around.
                        Vector3 left = Beside(a, 1), right = Beside(b, -1), high = Level(a, b, y, -1);
                        float wallAround = Mathf.Min((Beside(a, -1) - left).magnitude, 60f) + Mathf.Min((Beside(b, 1) - right).magnitude, 60f) + Mathf.Min((Level(a, b, y, 1) - high).magnitude, 60f);
                        float mixed = Mathf.Min((left - right).magnitude, 60f) + Mathf.Min((left - high).magnitude, 60f) + Mathf.Min((right - high).magnitude, 60f);
                        float score = Mathf.Min(upright[a], 30f) + Mathf.Min(upright[b], 30f) + Mathf.Min(across, 30f) + (b - a) * 0.12f + Corner(a, y) + Corner(b, y) + wallAround * 0.5f - mixed * 0.3f;
                        if (best == null || score > best.score) best = new Hole { wall = wall, from = a * Dot, to = b * Dot, top = y * Dot, score = score };
                    }
                }
            }

            if (best != null)
            {
                // the lines that were clearest may be of the leaf: its case is a few centimetres wider on that side
                int a = Mathf.RoundToInt(best.from / Dot), b = Mathf.RoundToInt(best.to / Dot), y = Mathf.RoundToInt(best.top / Dot);
                int Outer(int at, int side)
                {
                    for (int d = 12; d >= 4; d--)
                    {
                        int x = at + side * d;
                        if (x >= 3 && x + 3 < nw && upright[x] >= 15f && upright[x] >= upright[x - 1] && upright[x] >= upright[x + 1] && Corner(x, y) >= 15f) return x;
                    }

                    return at;
                }

                int a1 = Outer(a, -1), b1 = Outer(b, 1);
                for (int d = 12; d >= 4; d--)
                {
                    if (y + d + 3 >= nh || Across(a1, b1, y + d) < 15f || Across(a1, b1, y + d) < Across(a1, b1, y + d - 1) || Across(a1, b1, y + d) < Across(a1, b1, y + d + 1)) continue;
                    y += d;
                    break;
                }

                best.from = a1 * Dot;
                best.to = b1 * Dot;
                best.top = y * Dot;
            }

            if (best != null) Note("door wall " + wall + " " + best.from.ToString("F2") + ".." + best.to.ToString("F2") + " top " + best.top.ToString("F2") + " lines " + best.score.ToString("F1"));
            return best;
        }
    }
}
