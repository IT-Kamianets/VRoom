using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The ruler of the wall tool. While the mouse looks for the place of a new wall it shows how far that place is:
    /// on a wall, the metres to the nearest corner or joint on both sides; inside a room, the metres to the wall on the
    /// left and to the wall below. While a wall is being drawn its length follows the mouse. The size boxes of the walls
    /// are put away meanwhile, so nothing is in the way.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        const float ShortWall = 0.8f;   // walls shorter than this show their size only when selected: their boxes pile up

        bool SizeShown(float length, bool selected) => !_drawInner && (selected || length >= ShortWall);

        static readonly Color RulerColor = new Color(0.93f, 0.40f, 0.18f);

        List<Vector2[]> WallSegments()
        {
            var list = new List<Vector2[]>();
            var pts = Points();
            for (int i = 0; i < _walls.Count && i + 1 < pts.Count; i++) list.Add(new[] { pts[i], pts[i + 1] });
            foreach (var w in _inner) list.Add(new[] { new Vector2(w.x1, w.z1), new Vector2(w.x2, w.z2) });
            return list;
        }

        void DrawRulerRepaint(Camera cam, float s, bool overWindow)
        {
            if (!_drawInner || !InnerEditable) return;
            var mouse = Event.current.mousePosition;
            if (_drawStart.HasValue)
            {
                float length = Vector2.Distance(_drawStart.Value, _drawEnd);
                RulerBox(new Vector2(mouse.x, mouse.y - 46f * s), "Стіна: " + Metres(length), s, 170f);
                return;
            }

            if (overWindow) return;
            var p = SnapWallPoint(cam, GuiToWorld(cam, mouse), null, -1, out _);
            var segments = WallSegments();
            foreach (var seg in segments)
            {
                if (DistanceToSegment(p, seg[0], seg[1]) > 0.02f) continue;
                MeasureAlong(cam, s, p, seg, segments);
                return;
            }

            MeasureTo(cam, s, p, Vector2.left, segments);
            MeasureTo(cam, s, p, Vector2.down, segments);
        }

        // On a wall: the way to the nearest corner or joint of that wall, on both sides of the point.
        void MeasureAlong(Camera cam, float s, Vector2 p, Vector2[] wall, List<Vector2[]> segments)
        {
            var dir = (wall[1] - wall[0]).normalized;
            float at = Vector2.Dot(p - wall[0], dir);
            float before = 0f, after = Vector2.Distance(wall[0], wall[1]);
            foreach (var seg in segments)
            {
                foreach (var end in seg)
                {
                    if (DistanceToSegment(end, wall[0], wall[1]) > 0.2f) continue;
                    float t = Vector2.Dot(end - wall[0], dir);
                    if (t < at - 0.02f && t > before) before = t;
                    if (t > at + 0.02f && t < after) after = t;
                }
            }

            var side = new Vector2(-dir.y, dir.x);
            // the ruler lies on the side of the wall that faces the inside of the apartment
            var pts = Points();
            if (_closed && !InsidePolygon(p + side * 0.35f, pts.GetRange(0, pts.Count - 1))) side = -side;
            foreach (float t in new[] { before, after })
            {
                float length = Mathf.Abs(at - t);
                if (length < 0.03f) continue;
                var other = wall[0] + dir * t;
                var a = WorldToGui(cam, p + side * 0.3f);
                var b = WorldToGui(cam, other + side * 0.3f);
                Line(a, b, 4f * s, RulerColor);
                Line(WorldToGui(cam, other), WorldToGui(cam, other + side * 0.42f), 3f * s, RulerColor);
                Line(WorldToGui(cam, p), WorldToGui(cam, p + side * 0.42f), 3f * s, RulerColor);
                RulerBox((a + b) * 0.5f, Metres(length), s, 96f);
            }
        }

        // In the open: the way from the point to the first wall in this direction.
        void MeasureTo(Camera cam, float s, Vector2 p, Vector2 direction, List<Vector2[]> segments)
        {
            float best = float.MaxValue;
            foreach (var seg in segments)
            {
                var e = seg[1] - seg[0];
                float denom = direction.x * e.y - direction.y * e.x;
                if (Mathf.Abs(denom) < 1e-5f) continue;
                var d = seg[0] - p;
                float t = (d.x * e.y - d.y * e.x) / denom;
                float u = (d.x * direction.y - d.y * direction.x) / denom;
                if (t > 0.02f && t < best && u >= 0f && u <= 1f) best = t;
            }

            if (best == float.MaxValue) return;
            var a = WorldToGui(cam, p);
            var b = WorldToGui(cam, p + direction * best);
            Line(a, b, 3f * s, RulerColor);
            RulerBox((a + b) * 0.5f, Metres(best), s, 96f);
        }

        static string Metres(float v) => v.ToString("0.00", CultureInfo.InvariantCulture) + " м";

        void RulerBox(Vector2 centre, string text, float s, float width)
        {
            var r = new Rect(centre.x - width * 0.5f * s, centre.y - 16f * s, width * s, 32f * s);
            Box(r, RulerColor);
            GUI.color = Color.white;
            GUI.Label(r, text, _planLabel);
        }
    }
}
