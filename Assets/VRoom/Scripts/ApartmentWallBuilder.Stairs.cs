using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The stairs between the floors: the person chooses the shape and the place, and sees on the cursor (green or red) whether
    /// they fit there. From the stairs follow the stairwell in the ceiling and in the floor above, the railings, where no
    /// furniture and no sockets may be, and how one walks up and down.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        /// <summary>Shape (0 straight, 1 with a turn, 2 there and back), the middle on the plan, the direction of the first step, the width.</summary>
        [Serializable]
        public class Stairs
        {
            public int shape = 2;
            public float x, z, angle, width = 0.9f;
            public bool mirror;
            public bool steep;             // higher and shorter steps, where the usual ones have no room
            public Stairs Copy() => (Stairs)MemberwiseClone();
        }

        const float RiserMost = 0.175f;    // a step is not higher than this
        const float RiserSteep = 0.2f;     // of the steep ones: with a tread of 0.25 the most the norms allow inside a home (1 : 1.25)
        const float StairGap = 0.1f;       // between the two flights that run side by side
        const float StairFree = 0.8f;      // free floor before the first step and after the last one
        const float StairBody = 0.2f;      // how near to the edge a walker comes

        // A flight or a landing, in the stairs' own axes (x to the right, y forward, the middle at zero).
        sealed class StairPart
        {
            public Vector2 a, b;           // the lowest and the highest corner
            public bool landing;
            public Vector2 dir, start;     // a flight: which way up, and the middle of its lower edge
            public float length, y0, y1;
            public int risers;
        }

        sealed class StairPlan
        {
            public float height, tread;
            public readonly List<StairPart> parts = new List<StairPart>();
            public readonly List<(Vector2 a, Vector2 b)> holes = new List<(Vector2 a, Vector2 b)>();
            public (Vector2 a, Vector2 b) entry, exit;
            public Vector2 half;           // half of the whole size
            public Vector2 centre, right, forward;

            public Vector2 World(Vector2 p) => centre + right * p.x + forward * p.y;
            public Vector2 WorldDir(Vector2 d) => right * d.x + forward * d.y;
            public Vector2 Local(Vector2 w) => new Vector2(Vector2.Dot(w - centre, right), Vector2.Dot(w - centre, forward));
            public Vector2[] Quad((Vector2 a, Vector2 b) r) => new[] { World(r.a), World(new Vector2(r.b.x, r.a.y)), World(r.b), World(new Vector2(r.a.x, r.b.y)) };
        }

        static (Vector2, Vector2) Rect2(float x0, float y0, float x1, float y1) =>
            (new Vector2(Mathf.Min(x0, x1), Mathf.Min(y0, y1)), new Vector2(Mathf.Max(x0, x1), Mathf.Max(y0, y1)));

        static StairPart Flight(Vector2 start, Vector2 dir, float width, float length, float y0, float y1, int risers)
        {
            var side = new Vector2(Mathf.Abs(dir.y), Mathf.Abs(dir.x)) * (width * 0.5f);
            var end = start + dir * length;
            return new StairPart { a = Vector2.Min(start, end) - side, b = Vector2.Max(start, end) + side, dir = dir, start = start, length = length, y0 = y0, y1 = y1, risers = risers };
        }

        // The stairs for this height between the floors.
        static StairPlan PlanStairs(Stairs s, float height)
        {
            var plan = new StairPlan { height = height };
            int n = Mathf.Max(6, Mathf.CeilToInt(height / (s.steep ? RiserSteep : RiserMost) - 0.001f));
            float rise = height / n;
            float t = Mathf.Clamp(0.62f - 2f * rise, 0.25f, 0.30f);   // two rises and a tread make a step of a person
            plan.tread = t;
            float w = s.width, h = w * 0.5f;
            var up = new Vector2(0f, 1f);
            plan.entry = Rect2(-h, -StairFree, h, 0f);
            if (s.shape == 0)
            {
                float length = (n - 1) * t;
                plan.parts.Add(Flight(Vector2.zero, up, w, length, 0f, height, n));
                plan.exit = Rect2(-h, length, h, length + StairFree);
                plan.holes.Add(Rect2(-h, 0f, h, length));
            }
            else
            {
                int n1 = (n + 1) / 2, n2 = n - n1;
                float l1 = (n1 - 1) * t, l2 = (n2 - 1) * t, mid = n1 * rise;
                plan.parts.Add(Flight(Vector2.zero, up, w, l1, 0f, mid, n1));
                if (s.shape == 1)
                {
                    plan.parts.Add(new StairPart { a = new Vector2(-h, l1), b = new Vector2(h, l1 + w), landing = true, y0 = mid, y1 = mid });
                    plan.parts.Add(Flight(new Vector2(h, l1 + h), new Vector2(1f, 0f), w, l2, mid, height, n2));
                    plan.exit = Rect2(h + l2, l1, h + l2 + StairFree, l1 + w);
                    plan.holes.Add(Rect2(-h, 0f, h, l1 + w));
                    plan.holes.Add(Rect2(h, l1, h + l2, l1 + w));
                }
                else
                {
                    float x1 = h + StairGap + w;
                    plan.parts.Add(new StairPart { a = new Vector2(-h, l1), b = new Vector2(x1, l1 + w), landing = true, y0 = mid, y1 = mid });
                    plan.parts.Add(Flight(new Vector2(h + StairGap + h, l1), new Vector2(0f, -1f), w, l2, mid, height, n2));
                    plan.exit = Rect2(h + StairGap, l1 - l2 - StairFree, x1, l1 - l2);
                    plan.holes.Add(Rect2(-h, 0f, h + StairGap, l1 + w));
                    plan.holes.Add(Rect2(h + StairGap, l1 - l2, x1, l1 + w));
                }
            }

            // the middle of the whole goes to zero, and a mirrored one turns to the other side
            Vector2 lo = plan.parts[0].a, hi = plan.parts[0].b;
            foreach (var p in plan.parts) { lo = Vector2.Min(lo, p.a); hi = Vector2.Max(hi, p.b); }
            var c = (lo + hi) * 0.5f;
            plan.half = (hi - lo) * 0.5f;
            float m = s.mirror ? -1f : 1f;
            Vector2 V(Vector2 v) => new Vector2((v.x - c.x) * m, v.y - c.y);
            (Vector2 a, Vector2 b) R((Vector2 a, Vector2 b) r) { var p = V(r.a); var q = V(r.b); return (Vector2.Min(p, q), Vector2.Max(p, q)); }
            foreach (var p in plan.parts)
            {
                (p.a, p.b) = R((p.a, p.b));
                p.start = V(p.start);
                p.dir = new Vector2(p.dir.x * m, p.dir.y);
            }

            for (int i = 0; i < plan.holes.Count; i++) plan.holes[i] = R(plan.holes[i]);
            plan.entry = R(plan.entry);
            plan.exit = R(plan.exit);
            float rad = s.angle * Mathf.Deg2Rad;
            plan.centre = new Vector2(s.x, s.z);
            plan.forward = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            plan.right = new Vector2(plan.forward.y, -plan.forward.x);
            return plan;
        }

        StairPlan _plan;
        string _planOf = "";

        // The stairs as they stand now.
        StairPlan ThePlan()
        {
            string key = HoleSignature();
            if (_plan == null || key != _planOf) { _plan = PlanStairs(_stairs, FloorHeight); _planOf = key; }
            return _plan;
        }

        string StairsSignature() => _stairs == null ? "" :
            _stairs.shape + "," + Fx(_stairs.x) + "," + Fx(_stairs.z) + "," + Fx(_stairs.angle) + "," + Fx(_stairs.width) + (_stairs.mirror ? ",m" : "") + (_stairs.steep ? ",s" : "");

        string HoleSignature() => _hasUpper ? StairsSignature() + "/" + Fx(FloorHeight) : "";

        // ---------------------------------------------------------------- what the stairs take from the floors

        static bool InRect(Vector2 p, Vector2 a, Vector2 b, float margin) =>
            p.x > a.x - margin && p.x < b.x + margin && p.y > a.y - margin && p.y < b.y + margin;

        // On the first floor: on or by the stairs. On the second: over or by the stairwell.
        bool OnStairs(Vector2 p, float margin)
        {
            if (!_hasUpper) return false;
            var plan = ThePlan();
            var q = plan.Local(p);
            if (_floorIndex == 1) { foreach (var h in plan.holes) if (InRect(q, h.a, h.b, margin)) return true; }
            else foreach (var part in plan.parts) if (InRect(q, part.a, part.b, margin)) return true;
            return false;
        }

        // The nearest place of the room that is not over the stairs (for a lamp).
        Vector2 OffStairs(Vector2 p, int room)
        {
            if (!OnStairs(p, 0.35f)) return p;
            var best = p;
            float bestD = float.MaxValue;
            for (int j = 0; j < _gNy; j += 2)
            {
                for (int i = 0; i < _gNx; i += 2)
                {
                    if (CellRoom(i, j) != room) continue;
                    var c = _gLo + new Vector2((i + 0.5f) * _gCell, (j + 0.5f) * _gCell);
                    float d = (c - p).sqrMagnitude;
                    if (d < bestD && !OnStairs(c, 0.35f)) { bestD = d; best = c; }
                }
            }

            return best;
        }

        // Would a piece with this outline stand on the stairs, over the stairwell or in the way of those who use them?
        bool StairsForbid(Vector2[] area)
        {
            if (!_hasUpper) return false;
            var plan = ThePlan();
            if (_floorIndex == 0)
            {
                foreach (var p in plan.parts) if (Overlap(area, plan.Quad((p.a, p.b)))) return true;
                return Overlap(area, plan.Quad(plan.entry));
            }

            foreach (var h in plan.holes) if (Overlap(area, plan.Quad(h))) return true;
            return Overlap(area, plan.Quad(plan.exit));
        }

        bool HoleTouches(float x0, float z0, float x1, float z1)
        {
            if (!_hasUpper) return false;
            var plan = ThePlan();
            var cell = new[] { new Vector2(x0, z0), new Vector2(x1, z0), new Vector2(x1, z1), new Vector2(x0, z1) };
            foreach (var h in plan.holes) if (Overlap(cell, plan.Quad(h))) return true;
            return false;
        }

        // What is left of a convex piece of floor when the stairwell is cut out of it.
        List<Vector2[]> CutHole(Vector2[] piece)
        {
            var left = new List<Vector2[]> { piece };
            var plan = ThePlan();
            foreach (var h in plan.holes)
            {
                var quad = plan.Quad(h);
                var next = new List<Vector2[]>();
                foreach (var poly in left)
                {
                    if (!Overlap(poly, quad)) { next.Add(poly); continue; }
                    var rest = poly;
                    for (int k = 0; k < 4 && rest.Length >= 3; k++)
                    {
                        // the part outside this edge stays, the part inside goes on to the next edge
                        Vector2 a = quad[k], b = quad[(k + 1) % 4], inward = (quad[(k + 2) % 4] - b).normalized;
                        var outside = Clip(rest, a, -inward);
                        if (outside.Length >= 3) next.Add(outside);
                        rest = Clip(rest, a, inward);
                    }
                }

                left = next;
            }

            return left;
        }

        // The part of a convex polygon on the side of the line through p that n points to.
        static Vector2[] Clip(Vector2[] poly, Vector2 p, Vector2 n)
        {
            var kept = new List<Vector2>();
            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Length];
                float da = Vector2.Dot(a - p, n), db = Vector2.Dot(b - p, n);
                if (da >= 0f) kept.Add(a);
                if ((da > 1e-5f && db < -1e-5f) || (da < -1e-5f && db > 1e-5f)) kept.Add(a + (b - a) * (da / (da - db)));
            }

            float area = 0f;
            for (int i = 0; i < kept.Count; i++) area += Cross(kept[i], kept[(i + 1) % kept.Count]);
            return Mathf.Abs(area) < 1e-6f ? Array.Empty<Vector2>() : kept.ToArray();
        }

        // Cuts the stairwell out of a flat floor or ceiling.
        void CutFlat(List<Vector3> vertices, List<int> triangles)
        {
            var v = new List<Vector3>();
            var t = new List<int>();
            for (int i = 0; i < triangles.Count; i += 3)
            {
                Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                foreach (var bit in CutHole(new[] { new Vector2(a.x, a.z), new Vector2(b.x, b.z), new Vector2(c.x, c.z) }))
                {
                    int first = v.Count;
                    foreach (var p in bit) v.Add(new Vector3(p.x, a.y, p.y));
                    for (int k = 1; k + 1 < bit.Length; k++) { t.Add(first); t.Add(first + k); t.Add(first + k + 1); }
                }
            }

            vertices.Clear(); vertices.AddRange(v);
            triangles.Clear(); triangles.AddRange(t);
        }

        // ---------------------------------------------------------------- how they look

        GameObject _stairsObject, _slabObject, _railObject;
        GameObject _upperGround;   // the ground right under the second floor while it is looked at alone

        // The second floor alone stands on the ground like the first one: nothing hangs out from under it, and the stairs go down
        // through an opening.
        void BuildUpperGround(List<Vector2> a, List<Vector2> b)
        {
            if (a.Count == 0 || _groundMat == null) return;
            const float Far = 200f, Y = -Slab - 0.012f;
            Vector2 lo = a[0], hi = a[0];
            foreach (var list in new[] { a, b }) foreach (var p in list) { lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
            var mesh = new MeshBox();
            void Part(float x0, float z0, float x1, float z1) =>
                mesh.Quad(new Vector3(x0, Y, z0), new Vector3(x0, Y, z1), new Vector3(x1, Y, z1), new Vector3(x1, Y, z0));
            Part(-Far, -Far, lo.x, Far);
            Part(hi.x, -Far, Far, Far);
            Part(lo.x, -Far, hi.x, lo.y);
            Part(lo.x, hi.y, hi.x, Far);
            _upperGround = MeshObject("Ground under the second floor", transform, mesh, _groundMat);
        }
        Material _stairBase, _stairWood, _stairRail, _stairSlab;

        static Material StairMaterial(Color color, float smooth)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")) { color = color };
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            TwoSided(m);
            return m;
        }

        static GameObject MeshObject(string name, Transform parent, MeshBox mesh, Material material)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            var made = mesh.ToMesh(name);
            go.GetComponent<MeshFilter>().sharedMesh = made;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        // A straight bar between two points (a handrail).
        static void AddBeam(MeshBox m, Vector3 a, Vector3 b, float half)
        {
            var dir = (b - a).normalized;
            if (dir.sqrMagnitude < 0.5f) return;
            var side = Vector3.Cross(Vector3.up, dir).normalized * half;
            if (side.sqrMagnitude < 1e-9f) side = Vector3.right * half;
            var up = Vector3.Cross(dir, side).normalized * half;
            Vector3[] p = { a + side + up, a - side + up, a - side - up, a + side - up };
            Vector3[] q = { b + side + up, b - side + up, b - side - up, b + side - up };
            for (int k = 0; k < 4; k++) m.Quad(p[k], q[k], q[(k + 1) % 4], p[(k + 1) % 4]);
            m.Quad(p[3], p[2], p[1], p[0]);
            m.Quad(q[0], q[1], q[2], q[3]);
        }

        static void AddPost(MeshBox m, Vector2 at, float half, float y0, float y1) => AddBox(m, at - new Vector2(half, 0f), new Vector2(1f, 0f), 0f, half * 2f, half, y0, y1);

        // Steps, landings and their handrails. sideFree says at which edge a handrail is needed (not by a wall).
        static void StairMeshes(StairPlan plan, Func<Vector2, bool> sideFree, MeshBox body, MeshBox wood, MeshBox rail)
        {
            const float board = 0.04f, railY = 0.9f;
            foreach (var part in plan.parts)
            {
                if (part.landing)
                {
                    var o = plan.World(new Vector2((part.a.x + part.b.x) * 0.5f, part.a.y));
                    float deep = part.b.y - part.a.y, half = (part.b.x - part.a.x) * 0.5f;
                    AddBox(body, o, plan.forward, 0f, deep, half, part.y0 - 0.2f, part.y0 - board);
                    AddBox(wood, o, plan.forward, 0f, deep, half, part.y0 - board, part.y0);
                    foreach (float x in new[] { part.a.x + 0.06f, part.b.x - 0.06f }) AddPost(body, plan.World(new Vector2(x, part.b.y - 0.06f)), 0.05f, 0f, part.y0 - 0.2f);
                    continue;
                }

                var from = plan.World(part.start);
                var dir = plan.WorldDir(part.dir);
                var across = new Vector2(-dir.y, dir.x);
                float width = Mathf.Abs(Vector2.Dot(part.b - part.a, new Vector2(part.dir.y, part.dir.x)));
                float rise = (part.y1 - part.y0) / part.risers;
                Vector3 Side(float d, float y, float way) { var p = from + dir * d + across * (way * (width * 0.5f - 0.01f)); return new Vector3(p.x, y, p.y); }
                float Under(float d) => Mathf.Max(0f, part.y0 + d * rise / plan.tread - 0.16f);   // from below the flight is one smooth slope
                for (int i = 0; i < part.risers - 1; i++)
                {
                    float top = part.y0 + (i + 1) * rise, d0 = i * plan.tread, d1 = d0 + plan.tread, s0 = d0 + 0.02f, s1 = d1 + 0.02f, y = top - board;
                    foreach (float way in new[] { -1f, 1f }) body.Quad(Side(s0, Under(s0), way), Side(s1, Under(s1), way), Side(s1, y, way), Side(s0, y, way));
                    body.Quad(Side(s0, Under(s0), -1f), Side(s0, Under(s0), 1f), Side(s1, Under(s1), 1f), Side(s1, Under(s1), -1f));
                    body.Quad(Side(s0, Mathf.Max(Under(s0), y - rise), -1f), Side(s0, Mathf.Max(Under(s0), y - rise), 1f), Side(s0, y, 1f), Side(s0, y, -1f));
                    if (i == part.risers - 2) body.Quad(Side(s1, Under(s1), -1f), Side(s1, Under(s1), 1f), Side(s1, y, 1f), Side(s1, y, -1f));
                    AddBox(wood, from, dir, d0 - 0.01f, d1, width * 0.5f, top - board, top);
                }

                for (int side = -1; side <= 1; side += 2)
                {
                    var edge = from + across * (side * (width * 0.5f - 0.03f));
                    if (!sideFree(edge + dir * (part.length * 0.5f) + across * (side * 0.08f))) continue;
                    Vector3 At(float d, float y) { var p = edge + dir * d; return new Vector3(p.x, y, p.y); }
                    AddBeam(rail, At(0f, part.y0 + rise + railY), At(part.length, part.y1 + railY), 0.025f);
                    for (int i = 0; i < part.risers - 1; i++)
                    {
                        float d = (i + 0.5f) * plan.tread, top = part.y0 + (i + 1) * rise;
                        float hand = Mathf.Lerp(part.y0 + rise, part.y1, d / part.length) + railY;
                        AddPost(rail, edge + dir * d, i == 0 || i == part.risers - 2 ? 0.02f : 0.008f, top, hand);
                    }
                }
            }
        }

        // The edges of the stairwell in short bits: the middle, the direction, the way out of the hole, and is it where one steps off.
        static List<(Vector2 a, Vector2 b, Vector2 outward, bool exit)> HoleEdges(StairPlan plan)
        {
            var edges = new List<(Vector2 a, Vector2 b, Vector2 outward, bool exit)>();
            for (int h = 0; h < plan.holes.Count; h++)
            {
                var (lo, hi) = plan.holes[h];
                Vector2[] c = { lo, new Vector2(hi.x, lo.y), hi, new Vector2(lo.x, hi.y) };
                for (int k = 0; k < 4; k++)
                {
                    Vector2 a = c[k], b = c[(k + 1) % 4], along = (b - a).normalized, outward = new Vector2(along.y, -along.x);
                    int bits = Mathf.Max(1, Mathf.RoundToInt(Vector2.Distance(a, b) / 0.05f));
                    for (int i = 0; i < bits; i++)
                    {
                        Vector2 p = Vector2.Lerp(a, b, i / (float)bits), q = Vector2.Lerp(a, b, (i + 1) / (float)bits), mid = (p + q) * 0.5f + outward * 0.02f;
                        bool inside = false;
                        for (int o = 0; o < plan.holes.Count; o++) if (o != h && InRect(mid, plan.holes[o].a, plan.holes[o].b, 0f)) inside = true;
                        if (inside) continue;
                        bool exit = InRect(mid, plan.exit.a, plan.exit.b, 0.001f);
                        int last = edges.Count - 1;
                        if (last >= 0 && edges[last].exit == exit && edges[last].outward == outward && (edges[last].b - p).sqrMagnitude < 1e-6f) edges[last] = (edges[last].a, q, outward, exit);
                        else edges.Add((p, q, outward, exit));
                    }
                }
            }

            return edges;
        }

        // Is there a wall of this floor at the point?
        bool WallNear(Vector2 p, float margin)
        {
            var pts = Points();
            for (int i = 0; i < _walls.Count && i + 1 < pts.Count; i++) if (DistanceToSegment(p, pts[i], pts[i + 1]) < thickness * 0.5f + margin) return true;
            foreach (var w in _inner) { InnerEnds(w, out var a, out var b); if (DistanceToSegment(p, a, b) < w.thickness * 0.5f + margin) return true; }
            return false;
        }

        // The stairs, the floor between the storeys with the edges of the stairwell, and the railing around it.
        void BuildStairs()
        {
            if (_stairsObject != null) Destroy(_stairsObject);
            if (_slabObject != null) Destroy(_slabObject);
            if (_railObject != null) Destroy(_railObject);
            if (_upperGround != null) Destroy(_upperGround);
            _stairsObject = _slabObject = _railObject = _upperGround = null;
            if (!_hasUpper || _stairs == null) return;
            if (_stairBase == null)
            {
                _stairBase = StairMaterial(new Color(0.93f, 0.91f, 0.86f), 0.2f);
                _stairWood = StairMaterial(new Color(0.60f, 0.42f, 0.27f), 0.35f);
                _stairRail = StairMaterial(new Color(0.20f, 0.21f, 0.25f), 0.5f);
                _stairSlab = StairMaterial(wallColor, 0.1f);
            }

            var plan = ThePlan();
            MeshBox body = new MeshBox(), wood = new MeshBox(), rail = new MeshBox();
            OnFloor(0, () => StairMeshes(plan, p => !WallNear(p, 0.1f), body, wood, rail));
            _stairsObject = new GameObject("Stairs");
            _stairsObject.transform.SetParent(transform, false);
            PlaceStairs();
            MeshObject("Steps", _stairsObject.transform, body, _stairBase);
            MeshObject("Treads", _stairsObject.transform, wood, _stairWood);
            if (!rail.Empty) MeshObject("Handrails", _stairsObject.transform, rail, _stairRail);

            MeshBox slab = new MeshBox(), fence = new MeshBox();
            var edges = HoleEdges(plan);
            Vector3 P(Vector2 p, float y) => new Vector3(p.x, y, p.y);
            foreach (var e in edges)
            {
                Vector2 a = plan.World(e.a), b = plan.World(e.b);
                slab.Quad(P(a, -Slab), P(b, -Slab), P(b, 0.018f), P(a, 0.018f));   // the cut edge of the floor
            }

            OnFloor(1, () =>
            {
                // the outer edge of the floor carries on the walls, and from outside its underside is seen where it hangs over
                var pts = Points();
                for (int i = 0; i < _walls.Count && i + 1 < pts.Count; i++)
                {
                    var dir = (pts[i + 1] - pts[i]).normalized;
                    if (dir.sqrMagnitude > 1e-6f) AddBox(slab, pts[i], dir, -thickness * 0.5f, Vector2.Distance(pts[i], pts[i + 1]) + thickness * 0.5f, thickness * 0.5f, -Slab, 0f);
                }

                if (_closed && _walls.Count >= 3)
                {
                    var poly = pts.GetRange(0, pts.Count - 1);
                    var flat = poly.ConvertAll(p => P(p, 0.004f - Slab));
                    var tris = Triangulate(poly);
                    CutFlat(flat, tris);
                    for (int i = 0; i < tris.Count; i += 3) slab.Quad(flat[tris[i]], flat[tris[i + 1]], flat[tris[i + 2]], flat[tris[i + 2]]);
                }

                foreach (var e in edges)
                {
                    if (e.exit) continue;
                    var out3 = plan.WorldDir(e.outward) * 0.03f;
                    AddFence(fence, plan.World(e.a) + out3, plan.World(e.b) + out3);
                }
            });
            _slabObject = MeshObject("Floor between the storeys", UpperRoot, slab, _stairSlab);
            BuildUpperGround(edges.ConvertAll(e => plan.World(e.a)), edges.ConvertAll(e => plan.World(e.b)));
            _railObject = new GameObject("Railing");
            _railObject.transform.SetParent(UpperRoot, false);
            if (!fence.Empty) MeshObject("Railing", _railObject.transform, fence, _stairRail);
        }

        // A railing from a to b, without the bits that a wall already closes.
        void AddFence(MeshBox m, Vector2 a, Vector2 b)
        {
            const float height = 0.95f, step = 0.1f;
            float len = Vector2.Distance(a, b);
            if (len < 0.05f) return;
            var dir = (b - a) / len;
            int n = Mathf.Max(1, Mathf.RoundToInt(len / step));
            float from = -1f;
            for (int i = 0; i <= n; i++)
            {
                float d0 = len * i / n, d1 = len * (i + 1) / n;
                bool free = i < n && !WallNear(a + dir * ((d0 + d1) * 0.5f), 0.12f);
                if (free && from < 0f) from = d0;
                if (free || from < 0f) continue;
                Vector2 p = a + dir * from, q = a + dir * d0;
                AddBeam(m, new Vector3(p.x, height, p.y), new Vector3(q.x, height, q.y), 0.025f);
                AddBeam(m, new Vector3(p.x, 0.08f, p.y), new Vector3(q.x, 0.08f, q.y), 0.012f);
                int posts = Mathf.Max(1, Mathf.RoundToInt((d0 - from) / 0.12f));
                for (int k = 0; k <= posts; k++) AddPost(m, Vector2.Lerp(p, q, k / (float)posts), k == 0 || k == posts || k % 8 == 0 ? 0.02f : 0.008f, 0f, height);
                from = -1f;
            }
        }

        // ---------------------------------------------------------------- where they fit

        // May the stairs stand like this? The reason says what is in the way.
        bool StairsFit(Stairs s, out string reason)
        {
            var plan = PlanStairs(s, FloorHeight);
            string why = null;
            var lower = plan.parts.ConvertAll(p => plan.Quad((p.a, p.b)));
            OnFloor(0, () => why = FloorConflict(lower, plan.Quad(plan.entry), true, true));
            if (why == null)
            {
                var upper = plan.holes.ConvertAll(plan.Quad);
                var exit = plan.Quad(plan.exit);
                if (_hasUpper)
                {
                    OnFloor(1, () => why = _closed && _walls.Count >= 3 ? FloorConflict(upper, exit, false, true) : null);
                    if (why != null) why = "на 2 поверсі " + why;
                }
                else
                {
                    why = FloorConflict(upper, exit, false, false);   // the floor to be made has the same outline
                    if (why != null) why = "нагорі " + why;
                }
            }

            reason = why ?? "";
            return why == null;
        }

        // The floor a person steps on right before and behind a door.
        static Vector2[] DoorWay(Vector2 a, Vector2 b)
        {
            var dir = (b - a).normalized;
            var across = new Vector2(-dir.y, dir.x) * RemoteDoorClear;
            return new[] { a - across, b - across, b + across, a + across };
        }

        // Would a door here open onto the steps, or upstairs into the stairwell?
        bool DoorAtStairs(int kind, int index, Opening op)
        {
            if (!_hasUpper || _stairs == null) return false;
            OpeningSpan(kind, index, op, out var a, out var b, out _);
            var way = DoorWay(a, b);
            var plan = ThePlan();
            if (_floorIndex == 1) return plan.holes.Exists(h => Overlap(plan.Quad(h), way));
            return plan.parts.Exists(p => Overlap(plan.Quad((p.a, p.b)), way));
        }

        bool _throughFurniture;   // the furniture of the first floor does not count: it can be taken away

        // The furniture of the first floor that stands where the stairs go.
        List<GameObject> StairsBlockers(Stairs s)
        {
            var found = new List<GameObject>();
            var plan = PlanStairs(s, FloorHeight);
            var all = plan.parts.ConvertAll(p => plan.Quad((p.a, p.b)));
            all.Add(plan.Quad(plan.entry));
            OnFloor(0, () =>
            {
                foreach (var piece in _furniture)
                {
                    if (piece == null || !_info.ContainsKey(piece)) continue;
                    var area = Footprint(piece);
                    if (all.Exists(quad => Overlap(quad, area))) found.Add(piece);
                }
            });
            return found;
        }

        bool StairsFitWithoutFurniture(Stairs s, out string reason)
        {
            _throughFurniture = true;
            try { return StairsFit(s, out reason); }
            finally { _throughFurniture = false; }
        }

        string FloorConflict(List<Vector2[]> taken, Vector2[] free, bool lower, bool inner)
        {
            var pts = Points();
            if (!_closed || pts.Count < 4) return "контур стін ще не замкнено.";
            var polygon = pts.GetRange(0, pts.Count - 1);
            var all = new List<Vector2[]>(taken) { free };
            foreach (var quad in all) foreach (var c in quad) if (!InsidePolygon(c, polygon)) return "сходи виходять за межі квартири.";

            string Wall(Vector2[] box)
            {
                if (box == null) return null;
                foreach (var quad in taken) if (Overlap(quad, box)) return "сходи впираються в стіну.";
                return Overlap(free, box) ? (lower ? "перед першою сходинкою стіна." : "після останньої сходинки стіна.") : null;
            }

            for (int i = 0; i < _walls.Count && i + 1 < pts.Count; i++)
            {
                var hit = Wall(WallBox(pts[i], pts[i + 1], thickness * 0.5f));
                if (hit != null) return hit;
            }

            if (!inner) return null;
            foreach (var w in _inner)
            {
                InnerEnds(w, out var a, out var b);
                var hit = Wall(WallBox(a, b, w.thickness * 0.5f));
                if (hit != null) return hit;
            }

            PrepareInfra();
            if (_iDoors != null)
            {
                foreach (var d in _iDoors)
                {
                    if (d.window) continue;
                    var zone = DoorWay(d.a, d.b);
                    foreach (var quad in taken) if (Overlap(quad, zone)) return "сходи закривають двері.";
                }
            }

            foreach (var piece in _furniture)
            {
                if (lower && _throughFurniture) break;
                if (piece == null || !_info.TryGetValue(piece, out var info)) continue;
                if (!lower && piece.transform.localPosition.y > 1f) continue;   // a shelf over the railing is in nobody's way
                var area = Footprint(piece);
                foreach (var quad in all) if (Overlap(quad, area)) return "заважають меблі «" + info.Title + "».";
            }

            return null;
        }

        // Near a wall the stairs stand flush to it (along both of their axes).
        void SnapStairs(Stairs s)
        {
            var plan = PlanStairs(s, FloorHeight);
            var bestShift = Vector2.zero;
            var best = new Vector2(0.35f, 0.35f);

            void Consider(Vector2 a, Vector2 b, float half)
            {
                var dir = (b - a).normalized;
                Vector2 la = plan.Local(a), lb = plan.Local(b);
                for (int axis = 0; axis < 2; axis++)
                {
                    // the wall runs along the other axis
                    if (Mathf.Abs(Vector2.Dot(dir, axis == 0 ? plan.right : plan.forward)) > 0.03f) continue;
                    int other = 1 - axis;
                    if (Mathf.Max(la[other], lb[other]) < -plan.half[other] || Mathf.Min(la[other], lb[other]) > plan.half[other]) continue;
                    float at = (la[axis] + lb[axis]) * 0.5f, gap = Mathf.Abs(at) - half - plan.half[axis] - 0.01f;
                    if (Mathf.Abs(gap) >= best[axis]) continue;
                    best[axis] = Mathf.Abs(gap);
                    bestShift[axis] = Mathf.Sign(at) * gap;
                }
            }

            var pts = Points();
            for (int i = 0; i < _walls.Count && i + 1 < pts.Count; i++) Consider(pts[i], pts[i + 1], thickness * 0.5f);
            foreach (var w in _inner) { InnerEnds(w, out var a, out var b); Consider(a, b, w.thickness * 0.5f); }
            var to = plan.World(bestShift);
            s.x = to.x;
            s.z = to.y;
        }

        // Looks for a good place: by the walls, best of all in the hall. Null when the stairs of this shape fit nowhere.
        Stairs FindStairsPlace(Stairs like, bool overFurniture = false)
        {
            var pts = Points();
            if (!_closed || pts.Count < 4) return null;
            Vector2 lo = pts[0], hi = pts[0];
            foreach (var p in pts) { lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
            PrepareInfra();
            Stairs best = null;
            float bestScore = float.MinValue;
            var seen = new HashSet<string>();
            for (int turn = 0; turn < (like.shape == 0 ? 4 : 8); turn++)
            {
                for (float x = lo.x + 0.5f; x < hi.x; x += 0.5f)
                {
                    for (float z = lo.y + 0.5f; z < hi.y; z += 0.5f)
                    {
                        var s = like.Copy();
                        s.angle = Mathf.Repeat(_h0 + turn % 4 * 90f, 360f);
                        s.mirror = turn >= 4;
                        s.x = x;
                        s.z = z;
                        SnapStairs(s);
                        if (!seen.Add(turn + "," + Mathf.RoundToInt(s.x * 20f) + "," + Mathf.RoundToInt(s.z * 20f))) continue;
                        if (overFurniture ? !StairsFitWithoutFurniture(s, out _) : !StairsFit(s, out _)) continue;
                        var plan = PlanStairs(s, FloorHeight);
                        float score = overFurniture ? -4f * StairsBlockers(s).Count : 0f;
                        foreach (var side in new[] { new Vector2(plan.half.x + 0.1f, 0f), new Vector2(-plan.half.x - 0.1f, 0f), new Vector2(0f, plan.half.y + 0.1f), new Vector2(0f, -plan.half.y - 0.1f) })
                            if (WallNear(plan.World(side), 0.05f)) score += 1f;
                        int room = RoomAtPoint(new Vector2(s.x, s.z));
                        if (room >= 0 && _iKind != null && room < _iKind.Length) score += _iKind[room] == RoomKind.Hall ? 3f : _iKind[room] == RoomKind.Room ? 1f : -2f;
                        if (score > bestScore) { bestScore = score; best = s; }
                    }
                }
            }

            return best;
        }

        // ---------------------------------------------------------------- choosing the place

        Stairs _stairsGhost;         // the stairs on the cursor
        Stairs _stairsRest;          // where they wait while the mouse is over a panel: without it the way to "Put here" would drag them off the place found
        bool _stairsMoving;          // they stand already and are being moved
        bool _stairsCard;            // the small window of the stairs is open
        bool _ghostFits;
        readonly List<GameObject> _ghostBlockers = new List<GameObject>();   // only this furniture is in the way: it may be taken away
        string _ghostReason = "", _ghostOf = "";
        GameObject _ghostObject;
        Material _ghostMaterial;

        public bool StairsPlacing => _stairsGhost != null;
        public bool StairsCardOpen => _stairsGhost != null || (_stairsCard && _hasUpper && (_camMode != CamMode.Walk || _plan2D));

        /// <summary>Opens the window of the stairs.</summary>
        public void UiStairsShow() { if (_hasUpper) _stairsCard = true; Version++; }
        public bool StairsPlaceIsGood => _stairsGhost != null && (_ghostFits || _ghostBlockers.Count > 0);

        /// <summary>The furniture that has to go for the stairs, while the person is asked about it; else an empty text.</summary>
        public string StairsAsk { get; private set; } = "";
        public string StairsPlaceReason => _stairsGhost != null && !_ghostFits ? _ghostReason : "";
        public int StairsShape => (_stairsGhost ?? _stairs)?.shape ?? 2;
        public float StairsWidth => (_stairsGhost ?? _stairs)?.width ?? 0.9f;

        /// <summary>Changes whenever something shown in the window of the stairs changes.</summary>
        public string StairsCardSignature => !StairsCardOpen ? "" : (StairsPlacing ? "p" + (_ghostFits ? "+" : "-" + _ghostReason) : "s") + StairsShape + "|" + StairsWidth.ToString("0.00", CultureInfo.InvariantCulture) + "|" + _hasUpper + _floorIndex + "|" + StairsProblem;

        string _problem = "";
        int _problemOf = -1;

        /// <summary>What is wrong with the stairs that stand now (a wall drawn across them later), or an empty text.</summary>
        public string StairsProblem
        {
            get
            {
                if (!_hasUpper || StairsPlacing) return "";
                if (_problemOf == Version) return _problem;
                _problemOf = Version;
                return _problem = StairsFit(_stairs, out var reason) ? "" : reason;
            }
        }

        /// <summary>Begins the second floor: the stairs follow the cursor until their place is clicked.</summary>
        public void UiAddUpper()
        {
            if (!Ready) return;
            if (_hasUpper) { _stairsCard = true; Version++; return; }
            if (!_closed || _walls.Count < 3) { Fail("Спершу замкніть контур стін: 2 поверх стоятиме на них."); Version++; return; }
            Stairs found = null;
            foreach (bool over in new[] { false, true })
            {
                foreach (int shape in new[] { 2, 1, 0 })
                {
                    found = FindStairsPlace(new Stairs { shape = shape }, over);
                    if (found != null) break;
                }

                if (found != null) break;
            }

            var middle = Middle();
            StairsHold(found ?? new Stairs { shape = 2, x = middle.x, z = middle.y, angle = _h0 }, false);
            _error = false;
            _message = found != null && _ghostBlockers.Count > 0 ? "Зовсім вільного місця немає. Тут заважає найменше меблів: програма їх пересуне. Можна клацнути й інше місце." : found != null ? "Клацніть там, де мають бути сходи на 2 поверх. R — повернути, Esc — скасувати." : "Наведіть сходи на вільне місце: вони стануть зеленими там, де поміщаються.";
            Version++;
        }

        // Puts the stairs on the cursor.
        void StairsHold(Stairs s, bool moving)
        {
            if (_floorIndex != 0) SwitchFloor();   // the place is chosen on the first floor
            if (_camMode == CamMode.Walk && !_plan2D) SetMode(CamMode.Overview);
            LeaveFloor();
            _openTool = 0;
            _drawInner = false;
            _stairsGhost = s;
            _stairsRest = s.Copy();
            _stairsMoving = moving;
            _stairsCard = true;
            _ghostOf = "";
            GhostCheck();
            ShowOther();
        }

        void StairsCancel()
        {
            if (_stairsGhost == null) return;
            _stairsGhost = _stairsRest = null;
            _ghostBlockers.Clear();
            StairsAsk = "";
            _stairsMoving = false;
            if (!_hasUpper) _stairsCard = false;
            if (_ghostObject != null) Destroy(_ghostObject);
            _ghostObject = null;
            ShowOther();
            Version++;
        }

        public void UiStairsClose()
        {
            StairsCancel();
            _stairsCard = false;
            Version++;
        }

        public void UiStairsMove()
        {
            if (!_hasUpper || StairsPlacing) return;
            StairsHold(_stairs.Copy(), true);
            _error = false;
            _message = "Клацніть нове місце для сходів. R — повернути, Esc — лишити як було.";
            Version++;
        }

        public void UiStairsShape(int shape)
        {
            bool resting = _stairsGhost == null || _stairsRest != null && _stairsGhost.x == _stairsRest.x && _stairsGhost.z == _stairsRest.z;
            StairsChange(s => { s.shape = shape; s.steep = false; });
            if (resting && StairsPlacing && !StairsPlaceIsGood) UiStairsFind();   // another shape needs another place: it is looked for at once
        }


        public void UiStairsWidth(float width) => StairsChange(s => s.width = Mathf.Clamp(width, 0.7f, 1.6f));
        public void UiStairsTurn() => StairsChange(s => s.angle = Mathf.Repeat(s.angle + 90f, 360f));
        public void UiStairsMirror() => StairsChange(s => s.mirror = !s.mirror);

        // On the cursor the change is only shown. Stairs that stand are changed at once when they fit, else they go to the cursor.
        void StairsChange(Action<Stairs> change)
        {
            if (!StairsCardOpen) return;
            var s = (_stairsGhost ?? _stairs).Copy();
            change(s);
            if (!StairsPlacing)
            {
                var by = s.Copy();
                if (_floorIndex == 0) SnapStairs(by);
                if (StairsFit(by, out _)) { StairsCommit(by); return; }
                if (StairsFit(s, out var reason)) { StairsCommit(s); return; }
                StairsHold(s, true);
                Fail("Так сходи тут не поміщаються: " + reason + " Виберіть інше місце.");
                Version++;
                return;
            }

            _stairsGhost = s;
            if (_stairsRest != null) change(_stairsRest);
            GhostCheck();
            if (_error && StairsPlaceIsGood) { _error = false; _message = "Клацніть там, де мають бути сходи, або «Поставити тут»."; }
            Version++;
        }

        /// <summary>Moves the stairs on the cursor to a good free place found by the program.</summary>
        public void UiStairsFind()
        {
            if (_stairsGhost == null) return;
            var usual = _stairsGhost.Copy();
            usual.steep = false;
            var steep = usual.Copy();
            steep.steep = true;
            var found = FindStairsPlace(usual) ?? FindStairsPlace(steep) ?? FindStairsPlace(usual, true) ?? FindStairsPlace(steep, true);
            if (found == null) Fail("Для сходів такої форми й ширини вільного місця немає. Спробуйте іншу форму.");
            else
            {
                _stairsGhost = found;
                _stairsRest = found.Copy();
                GhostCheck();
                _error = false;
                _message = _ghostFits ? "Місце знайдено. «Поставити тут» або клацніть інше." : "Зовсім вільного місця немає. Тут заважає найменше меблів: програма їх пересуне.";
                if (found.steep) _message += " Пологі сходи тут не вміщаються, тож ці крутіші: сходинка близько 20 см.";
            }

            Version++;
        }

        /// <summary>Puts the stairs where they are shown now.</summary>
        public void UiStairsPut()
        {
            if (_stairsGhost == null) return;
            _stairsRest = _stairsGhost.Copy();   // the place that was clicked stays, so the buttons can turn or change the stairs there
            GhostCheck();
            if (_ghostBlockers.Count > 0)
            {
                StairsAsk = string.Join(", ", _ghostBlockers.ConvertAll(p => "«" + _info[p].Title + "»"));
                Version++;
                return;
            }

            if (!_ghostFits) { Fail("Сходи тут не поміщаються: " + _ghostReason); Version++; return; }
            StairsCommit(_stairsGhost.Copy());
        }

        /// <summary>The answer to <see cref="StairsAsk"/>: yes moves that furniture aside (away when there is no place for it) and puts the stairs.</summary>
        public void UiStairsAnswer(bool yes)
        {
            StairsAsk = "";
            Version++;
            if (!yes || _stairsGhost == null || _ghostBlockers.Count == 0) return;
            var s = _stairsGhost.Copy();
            StairsCommit(s, StairsBlockers(s));
        }

        void StairsCommit(Stairs s, List<GameObject> away = null)
        {
            bool first = !_hasUpper;
            StairsCancel();
            int back = _floorIndex;
            if (_floorIndex != 0) SwitchFloor();
            PushUndo();
            _stairs = s;
            if (first) MakeUpper();
            string moved = "";
            if (away != null)
            {
                PrepareInfra();
                var aside = new List<string>();
                var gone = new List<string>();
                foreach (var piece in away)
                {
                    string title = "«" + _info[piece].Title + "»";
                    if (MoveAside(piece)) { aside.Add(title); continue; }
                    gone.Add(title);
                    _furniture.Remove(piece);
                    _info.Remove(piece);
                    _framed.Remove(piece);
                    Destroy(piece);
                }

                if (aside.Count > 0) moved += " Пересунуто: " + string.Join(", ", aside) + ".";
                if (gone.Count > 0) moved += " Прибрано, бо не вміщається: " + string.Join(", ", gone) + ".";
            }

            _keepView = true;
            try { Rebuild(); }
            finally { _keepView = false; }
            if (back == 1) SwitchFloor();
            _stairsCard = true;
            _error = false;
            _message = (first ? "2 поверх додано. Перейти на нього: кнопка «2 поверх» угорі." : "Сходи змінено.") + moved;
            Version++;
        }

        // Is this place on the stairs or closer to them than the margin?
        static bool StairsNear(StairPlan plan, Vector2 p, float margin)
        {
            var d = plan.Local(p);
            return Mathf.Abs(d.x) < plan.half.x + margin && Mathf.Abs(d.y) < plan.half.y + margin;
        }

        // Finds the nearest free place of the same room for a piece the stairs need the place of. A piece with its back to a wall gets a
        // wall again. False = there is none, the piece is where it was.
        bool MoveAside(GameObject piece)
        {
            var was = piece.transform.position;
            var turn = piece.transform.rotation;
            if (was.y > 0.05f) return false;   // it hangs on a wall
            var at = new Vector2(was.x, was.z);
            int room = RoomAtPoint(at);
            bool wall = WallNear(at - new Vector2(piece.transform.forward.x, piece.transform.forward.z) * (_info[piece].Local.extents.z + 0.1f), 0.12f);
            if (wall)
            {
                for (int ring = 1; ring <= 24; ring++)
                {
                    for (int i = 0; i < ring * 8; i++)
                    {
                        float a = Mathf.PI * 2f * i / (ring * 8);
                        var p = at + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (ring * 0.25f);
                        if (RoomAtPoint(p) != room || !WallSnap(piece, p, out var flush, out float yaw)) continue;
                        piece.transform.SetPositionAndRotation(new Vector3(flush.x, 0f, flush.y), Quaternion.Euler(0f, yaw, 0f));
                        if (RoomAtPoint(flush) == room && CanStand(piece, out _) && ClearOfOpenings(piece, out _)) return true;
                    }
                }
            }

            if (FindSpot(piece, at, turn.eulerAngles.y, out _, room, 24)) return true;
            piece.transform.SetPositionAndRotation(was, turn);
            return false;
        }

        // Does the place under the cursor suit, and how the stairs look there.
        void GhostCheck()
        {
            var s = _stairsGhost;
            string key = s.shape + "," + s.x + "," + s.z + "," + s.angle + "," + s.width + s.mirror + s.steep + Version;
            if (key == _ghostOf) return;
            bool was = _ghostFits;
            string wasReason = _ghostReason;
            _ghostFits = StairsFit(s, out _ghostReason);
            _ghostBlockers.Clear();
            if (!_ghostFits && StairsFitWithoutFurniture(s, out _))
            {
                _ghostBlockers.AddRange(StairsBlockers(s));
                _ghostReason = "заважають меблі: " + string.Join(", ", _ghostBlockers.ConvertAll(p => _info[p].Title)) + ".";
            }

            if (was != _ghostFits || wasReason != _ghostReason) Version++;
            _ghostOf = s.shape + "," + s.x + "," + s.z + "," + s.angle + "," + s.width + s.mirror + s.steep + Version;
            if (_ghostObject != null) Destroy(_ghostObject);
            var mesh = new MeshBox();
            StairMeshes(PlanStairs(s, FloorHeight), p => true, mesh, mesh, mesh);
            if (_ghostMaterial == null)
            {
                _ghostMaterial = StairMaterial(Color.white, 0f);
            }

            SetSurface(_ghostMaterial, true, _ghostFits ? new Color(0.25f, 0.80f, 0.40f, 0.55f) : _ghostBlockers.Count > 0 ? new Color(0.98f, 0.66f, 0.18f, 0.55f) : new Color(0.95f, 0.30f, 0.30f, 0.55f));
            _ghostObject = MeshObject("Stairs on the cursor", FloorRoot, mesh, _ghostMaterial);
        }

        void StairsGUI()
        {
            var cam = Camera.main;
            var e = Event.current;
            if (cam == null || !Ready) return;
            float s = Screen.height / 900f;
            bool overUi = OverUi(e.mousePosition, s);
            if (_stairsGhost == null)
            {
                // a click on the stairs opens their window
                if (!_hasUpper || !_wallPoints || LayerView != 0 || ActiveTool != 0 || _carry != null || overUi || e.type != EventType.MouseDown || e.button != 0) return;
                if (!_plan2D && _camMode == CamMode.Walk) return;
                var ray = cam.ScreenPointToRay(new Vector3(e.mousePosition.x, Screen.height - e.mousePosition.y, 0f));
                if (!StairsHit(ray, 200f, out var at) || PickFurniture(ray) != null || IsHiddenByWall(ray, Vector3.Distance(ray.origin, at))) return;
                SelectFurniture(null);
                _stairsCard = true;
                Version++;
                e.Use();
                return;
            }

            if (e.type == EventType.Repaint && overUi && StairsAsk == "" && _stairsRest != null && (_stairsGhost.x != _stairsRest.x || _stairsGhost.z != _stairsRest.z))
            {
                _stairsGhost = _stairsRest.Copy();
                GhostCheck();
            }

            if ((e.type == EventType.Repaint || e.type == EventType.MouseDown) && !overUi && StairsAsk == "")   // a click counts where it was made, not where the last picture had the cursor
            {
                var ray = cam.ScreenPointToRay(new Vector3(e.mousePosition.x, Screen.height - e.mousePosition.y, 0f));
                if (ray.direction.y < -1e-4f)
                {
                    var hit = ray.origin + ray.direction * (-ray.origin.y / ray.direction.y);
                    var p = SnapPoint(new Vector2(hit.x, hit.z));
                    var next = _stairsGhost.Copy();

                    // the cursor may leave the apartment, the stairs do not
                    var pts = Points();
                    Vector2 lo = pts[0], hi = pts[0];
                    foreach (var q in pts) { lo = Vector2.Min(lo, q); hi = Vector2.Max(hi, q); }
                    var size = PlanStairs(next, FloorHeight);
                    var room = new Vector2(Mathf.Abs(size.right.x) * size.half.x + Mathf.Abs(size.forward.x) * size.half.y, Mathf.Abs(size.right.y) * size.half.x + Mathf.Abs(size.forward.y) * size.half.y);
                    room = Vector2.Min(room, (hi - lo) * 0.5f);
                    p = Vector2.Min(Vector2.Max(p, lo + room), hi - room);
                    next.x = p.x;
                    next.z = p.y;
                    if (!e.alt) SnapStairs(next);
                    if (next.x != _stairsGhost.x || next.z != _stairsGhost.z) { _stairsGhost = next; GhostCheck(); }
                }
            }

            if (e.type == EventType.KeyDown && (TypingInField == null || !TypingInField()))
            {
                if (e.keyCode == KeyCode.Escape) { _pending = () => { StairsCancel(); _error = false; _message = _hasUpper ? "Сходи лишилися на місці." : "2 поверх не додано."; }; e.Use(); }
                else if (e.keyCode == KeyCode.R) { UiStairsTurn(); e.Use(); }
            }
            else if (e.type == EventType.MouseDown && e.button == 0 && !overUi && StairsAsk == "") { _pending = UiStairsPut; e.Use(); }
        }

        // ---------------------------------------------------------------- on the plan

        void DrawQuad(Camera cam, Vector2[] quad, float width, Color color)
        {
            for (int k = 0; k < quad.Length; k++) Line(WorldToGui(cam, quad[k]), WorldToGui(cam, quad[(k + 1) % quad.Length]), width, color);
        }

        // The stairs as on a building plan: the outline, the steps and an arrow that shows the way up.
        void DrawStairsPlan(Camera cam, float s)
        {
            if (_stairsGhost != null) DrawStairs(cam, s, PlanStairs(_stairsGhost, FloorHeight), _ghostFits ? new Color(0.10f, 0.62f, 0.28f) : _ghostBlockers.Count > 0 ? new Color(0.88f, 0.52f, 0.05f) : new Color(0.86f, 0.16f, 0.16f), true);
            else if (_hasUpper) DrawStairs(cam, s, ThePlan(), new Color(0.35f, 0.22f, 0.70f), _floorIndex == 0);
        }

        void DrawStairs(Camera cam, float s, StairPlan plan, Color color, bool up)
        {
            foreach (var part in plan.parts)
            {
                DrawQuad(cam, plan.Quad((part.a, part.b)), 2.5f * s, color);
                if (part.landing) continue;
                Vector2 from = plan.World(part.start), dir = plan.WorldDir(part.dir), side = new Vector2(-dir.y, dir.x) * (StairsWide(part) * 0.5f);
                for (int i = 1; i < part.risers - 1; i++)
                {
                    var p = from + dir * (i * plan.tread);
                    Line(WorldToGui(cam, p - side), WorldToGui(cam, p + side), 1.2f * s, new Color(color.r, color.g, color.b, 0.6f));
                }
            }

            // the way of a person, from the first step to the last
            var way = new List<Vector2>();
            foreach (var part in plan.parts)
            {
                if (part.landing) way.Add(new Vector2(plan.parts[0].start.x, (part.a.y + part.b.y) * 0.5f));
                else { way.Add(part.start); way.Add(part.start + part.dir * part.length); }
            }

            if (plan.parts.Count == 3 && Mathf.Abs(plan.parts[2].dir.x) < 0.5f) way.Insert(3, new Vector2(plan.parts[2].start.x, way[2].y));
            for (int i = 0; i + 1 < way.Count; i++) Line(WorldToGui(cam, plan.World(way[i])), WorldToGui(cam, plan.World(way[i + 1])), 2.5f * s, color);
            Vector2 tip = plan.World(way[way.Count - 1]), back = (plan.World(way[way.Count - 2]) - tip).normalized * 0.28f, wing = new Vector2(-back.y, back.x) * 0.6f;
            Line(WorldToGui(cam, tip), WorldToGui(cam, tip + back + wing), 2.5f * s, color);
            Line(WorldToGui(cam, tip), WorldToGui(cam, tip + back - wing), 2.5f * s, color);

            // "up" is written on the first step, "down" on the one people step on upstairs
            var last = plan.parts[plan.parts.Count - 1];
            var at = WorldToGui(cam, plan.World(up ? plan.parts[0].start + plan.parts[0].dir * 0.45f : last.start + last.dir * (last.length - 0.85f)));
            var box = new Rect(at.x - 42f * s, at.y - 11f * s, 84f * s, 22f * s);
            if (UnderMessage(box)) return;
            Box(box, new Color(color.r, color.g, color.b, 0.9f));
            GUI.color = Color.white;
            GUI.Label(box, up ? "Вгору" : "Униз", _planLabel);
        }

        static float StairsWide(StairPart part) => Mathf.Abs(Vector2.Dot(part.b - part.a, new Vector2(part.dir.y, part.dir.x)));

        // Under the plan of the second floor the walls of the first one show through, so the walls can be put over them.
        void DrawFloorBelow(Camera cam, float s)
        {
            if (_floorIndex == 0 || !_hasUpper) return;
            var color = new Color(0.45f, 0.50f, 0.68f, 0.45f);
            var pts = new List<Vector2>();
            var inner = new List<(Vector2 a, Vector2 b)>();
            OnOtherFloor(() =>
            {
                pts = Points();
                foreach (var w in _inner) { InnerEnds(w, out var a, out var b); inner.Add((a, b)); }
            });
            for (int i = 0; i + 1 < pts.Count; i++) Line(WorldToGui(cam, pts[i]), WorldToGui(cam, pts[i + 1]), 6f * s, color);
            foreach (var w in inner) Line(WorldToGui(cam, w.a), WorldToGui(cam, w.b), 3f * s, color);
        }

        // ---------------------------------------------------------------- walking up and down

        int _stairPart = -1;   // the flight or landing the walker is on, -1 = on a floor

        static float StairHeight(StairPart part, Vector2 q) =>
            part.landing ? part.y0 : Mathf.Lerp(part.y0, part.y1, Vector2.Dot(q - part.start, part.dir) / part.length);

        // A step of the walker from one place to another: walls stop it, the stairs carry it up or down, halfway the other floor
        // becomes the one that is walked on. Gives the height of the feet.
        Vector2 WalkTo(Vector2 from, Vector2 wanted, out float y)
        {
            y = 0f;
            if (_stairPart < 0) wanted = ResolveWalls(wanted);
            if (!_hasUpper) { _stairPart = -1; return wanted; }
            var plan = ThePlan();
            int steps = Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(from, wanted) / 0.08f), 1, 60);
            Vector2 q = plan.Local(from), delta = (plan.Local(wanted) - q) / steps;
            for (int i = 0; i < steps; i++)
            {
                q = StairStep(plan, q, q + delta);
                if (_stairPart < 0) continue;
                float h = StairHeight(plan.parts[_stairPart], q);
                if (_floorIndex == 0 ? h > plan.height * 0.55f : h < plan.height * 0.45f) SwitchFloor();
            }

            var p = plan.World(q);
            if (_stairPart >= 0)
            {
                y = StairHeight(plan.parts[_stairPart], q) - (_floorIndex == 1 ? plan.height : 0f);
                return p;
            }

            if ((p - wanted).sqrMagnitude > 1e-6f)
            {
                p = ResolveWalls(p);
                if (OnStairs(p, StairBody - 0.05f)) p = from;   // between the stairs and a wall there is no way
            }

            return p;
        }

        // One short step in the axes of the stairs.
        Vector2 StairStep(StairPlan plan, Vector2 from, Vector2 q)
        {
            int last = plan.parts.Count - 1;
            if (_stairPart < 0)
            {
                // on a floor: the stairs are entered only over their first (from above: last) step, elsewhere they are in the way
                var gate = plan.parts[_floorIndex == 0 ? 0 : last];
                float d = Vector2.Dot(q - gate.start, gate.dir), side = SideOf(gate, q), way = Vector2.Dot(q - from, gate.dir);
                if (Mathf.Abs(side) < StairsWide(gate) * 0.5f - 0.05f)
                {
                    if (_floorIndex == 0 ? d > -StairBody - 0.02f && d < 0.4f && way > 0f : d < gate.length + StairBody + 0.02f && d > gate.length - 0.4f && way < 0f)
                    {
                        _stairPart = _floorIndex == 0 ? 0 : last;
                        return KeepInFlight(gate, q);
                    }
                }

                for (int pass = 0; pass < 2; pass++)
                {
                    if (_floorIndex == 0) foreach (var p in plan.parts) q = PushFromRect(q, p.a, p.b);
                    else foreach (var h in plan.holes) q = PushFromRect(q, h.a, h.b);
                }

                return q;
            }

            _stairPart = Mathf.Min(_stairPart, last);
            var part = plan.parts[_stairPart];
            if (!part.landing)
            {
                float d = Vector2.Dot(q - part.start, part.dir);
                if (d < (_stairPart == 0 ? -StairBody - 0.1f : 0f)) _stairPart--;
                else if (d > part.length + (_stairPart == last ? StairBody + 0.1f : 0f)) _stairPart = _stairPart == last ? -1 : _stairPart + 1;
                return KeepInFlight(part, q);
            }

            // a landing: away from its edges, but free towards the two flights
            var inset = new Vector2(StairBody, StairBody);
            Vector2 lo = part.a + inset, hi = part.b - inset, kept = Vector2.Min(Vector2.Max(q, lo), hi);
            var prev = plan.parts[_stairPart - 1];
            var next = plan.parts[_stairPart + 1];
            float before = Vector2.Dot(q - prev.start, prev.dir) - prev.length, after = -Vector2.Dot(q - next.start, next.dir);
            if (before < StairBody && Mathf.Abs(SideOf(prev, q)) <= StairsWide(prev) * 0.5f - StairBody + 0.01f)
            {
                if (before <= 0f) { _stairPart--; return KeepInFlight(prev, q); }
                kept += prev.dir * Vector2.Dot(q - kept, prev.dir);
            }
            else if (after < StairBody && Mathf.Abs(SideOf(next, q)) <= StairsWide(next) * 0.5f - StairBody + 0.01f)
            {
                if (after <= 0f) { _stairPart++; return KeepInFlight(next, q); }
                kept += next.dir * Vector2.Dot(q - kept, next.dir);
            }

            return kept;
        }

        static float SideOf(StairPart flight, Vector2 q) => Vector2.Dot(q - flight.start, new Vector2(-flight.dir.y, flight.dir.x));

        static Vector2 KeepInFlight(StairPart flight, Vector2 q)
        {
            var across = new Vector2(-flight.dir.y, flight.dir.x);
            float side = SideOf(flight, q), most = StairsWide(flight) * 0.5f - StairBody;
            return q + across * (Mathf.Clamp(side, -most, most) - side);
        }

        static Vector2 PushFromRect(Vector2 p, Vector2 a, Vector2 b)
        {
            float l = p.x - (a.x - StairBody), r = b.x + StairBody - p.x, d = p.y - (a.y - StairBody), u = b.y + StairBody - p.y;
            if (l <= 0f || r <= 0f || d <= 0f || u <= 0f) return p;
            float least = Mathf.Min(Mathf.Min(l, r), Mathf.Min(d, u));
            if (least == l) p.x -= l; else if (least == r) p.x += r; else if (least == d) p.y -= d; else p.y += u;
            return p;
        }

        // Where a ray meets the stairs (from the second floor: through the stairwell).
        bool StairsHit(Ray ray, float reach, out Vector3 at)
        {
            at = default;
            if (!_hasUpper) return false;
            var plan = ThePlan();
            float lift = _floorIndex == 1 ? plan.height : 0f;
            float from = 0f;
            if (ray.direction.y < -1e-4f) from = Mathf.Max(0f, (ray.origin.y + lift - plan.height) / -ray.direction.y - 0.1f);   // nothing of the stairs is higher
            for (float t = from; t < reach; t += 0.04f)
            {
                var p = ray.GetPoint(t);
                float h = p.y + lift;
                if (h < 0f) return false;
                if (h > plan.height + 0.05f) continue;
                var q = plan.Local(new Vector2(p.x, p.z));
                if (_floorIndex == 1 && h < plan.height)
                {
                    bool open = false;
                    foreach (var hole in plan.holes) if (InRect(q, hole.a, hole.b, 0.02f)) open = true;
                    if (!open) return false;   // the floor is in between
                }

                foreach (var part in plan.parts)
                {
                    if (!InRect(q, part.a, part.b, 0f)) continue;
                    float top = StairHeight(part, q);
                    if (h <= top + 0.05f && h > top - 0.5f) { at = p; return true; }
                }
            }

            return false;
        }
    }
}
