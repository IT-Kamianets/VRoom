using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Interior walls: straight segments inside the exterior contour. They are drawn in the 2D plan (the "Малювати стіну"
    /// tool: press, drag, release), their end points can be dragged, a selected one can be resized or deleted, and the
    /// layout of the apartment plan can be loaded with one button. They get a mesh and a collider, like the exterior walls.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        [System.Serializable] struct Inner { public float x1, z1, x2, z2, height, thickness; public Opening[] openings; }

        const float InnerHeight = 2.7f;
        const float InnerThickness = 0.15f;

        List<Inner> _inner = new List<Inner>();
        int _selInner = -1;
        int _dragInnerIndex = -1;
        int _dragInnerEnd;
        bool _drawInner;
        Vector2? _drawStart;
        Vector2 _drawEnd;
        string _inLen = "", _inH = "", _inT = "";
        GameObject _innerObject;

        bool Dragging => _dragCorner >= 0 || _dragInnerIndex >= 0;

        // ---------------------------------------------------------------- the ready apartment from the plan

        // The 3A apartment by the sizes written on its plan (metres; wall centre lines, from the bottom left corner).
        // The clear sizes of the rooms come out as on the plan: living room 4.79 x 3.90, bedrooms 5.01 and 3.52 x 3.22,
        // kitchen 2.55 x 4.43, bathroom 1.74 x 2.48, hall 2.61 wide, balconies 1.68 x 3.31 and 3.16 x 1.38.
        // Exterior contour, counter-clockwise: width, height (1.1 = balcony parapet), corner angle at the end.
        static readonly float[][] FlatContour =
        {
            new[] { 12.46f, 2.7f, 90f }, new[] { 6.43f, 2.7f, 270f }, new[] { 0.40f, 1.1f, 90f }, new[] { 1.68f, 1.1f, 90f },
            new[] { 3.15f, 1.1f, 90f }, new[] { 0.57f, 1.1f, 270f }, new[] { 8.83f, 2.7f, 180f }, new[] { 1.98f, 1.1f, 90f },
            new[] { 3.43f, 1.1f, 90f }, new[] { 1.10f, 1.1f, 270f }, new[] { 4.11f, 2.7f, 90f },
        };

        // Interior walls, whole (doors are cut into them below): x1, z1, x2, z2, thickness.
        static readonly float[][] FlatWalls =
        {
            new[] { 0.00f, 4.11f, 9.71f, 4.11f, 0.15f },    // 0: under the bedrooms
            new[] { 0.88f, 4.11f, 0.88f, 7.54f, 0.30f },    // 1: bedroom / left balcony
            new[] { 6.09f, 4.11f, 6.09f, 7.54f, 0.15f },    // 2: between the bedrooms
            new[] { 9.71f, 4.11f, 9.71f, 6.43f, 0.15f },    // 3: bedroom / kitchen (one line and one thickness with wall 8)
            new[] { 9.71f, 6.43f, 12.46f, 6.43f, 0.30f },   // 4: kitchen / right balcony
            new[] { 4.99f, 0.00f, 4.99f, 4.11f, 0.15f },    // 5: living room / bathroom and hall
            new[] { 6.87f, 0.00f, 6.87f, 2.68f, 0.15f },    // 6: bathroom / hall
            new[] { 4.99f, 2.68f, 6.87f, 2.68f, 0.15f },    // 7: top of the bathroom
            new[] { 9.71f, 0.00f, 9.71f, 4.11f, 0.15f },    // 8: hall / WC and kitchen
            new[] { 9.71f, 1.75f, 12.46f, 1.75f, 0.15f },   // 9: WC / kitchen
            new[] { 9.71f, 6.43f, 9.71f, 7.54f, 0.30f },    // 10: bedroom / right balcony (as thick as the balcony parapet it continues into)
        };

        // Doors and windows: wall kind (1 exterior, 2 interior), wall index, centre from the wall's start, width, window (1) or door (0).
        static readonly float[][] FlatOpenings =
        {
            new[] { 1f, 0f, 8.60f, 0.90f, 0f },     // entrance
            new[] { 2f, 5f, 3.40f, 0.90f, 0f },     // living room
            new[] { 2f, 7f, 0.70f, 0.80f, 0f },     // bathroom
            new[] { 2f, 0f, 5.50f, 0.90f, 0f },     // left bedroom
            new[] { 2f, 0f, 8.65f, 0.90f, 0f },     // right bedroom
            new[] { 2f, 8f, 0.90f, 0.70f, 0f },     // WC
            new[] { 2f, 8f, 2.95f, 1.20f, 0f },     // kitchen
            new[] { 2f, 1f, 1.55f, 0.80f, 0f },     // left balcony
            new[] { 2f, 4f, 0.50f, 0.75f, 0f },     // right balcony
            new[] { 1f, 10f, 1.65f, 1.20f, 1f },    // living room window
            new[] { 1f, 6f, 7.11f, 1.30f, 1f },     // left bedroom window
            new[] { 1f, 6f, 1.41f, 1.80f, 1f },     // right bedroom window
            new[] { 1f, 1f, 4.60f, 1.20f, 1f },     // kitchen window
            new[] { 2f, 1f, 0.65f, 0.90f, 1f },     // window to the left balcony
            new[] { 2f, 4f, 1.30f, 0.70f, 1f },     // window to the right balcony
        };

        static readonly (float x, float z, string name)[] FlatRooms =
        {
            (2.5f, 2.0f, "Вітальня"), (3.5f, 5.8f, "Спальня"), (7.9f, 5.8f, "Спальня"), (5.9f, 1.3f, "Ванна"), (8.2f, 1.4f, "Коридор"),
            (11.0f, 0.9f, "Санвузол"), (11.0f, 4.0f, "Кухня"), (-0.1f, 5.8f, "Балкон"), (11.4f, 7.3f, "Балкон"),
        };

        // The whole apartment at once: contour, interior walls, doors, windows and room names.
        void LoadPlanLayout()
        {
            PushUndo();
            _walls = new List<Wall>();
            foreach (var w in FlatContour) _walls.Add(new Wall { width = w[0], height = w[1], angle = w[2] });
            _closed = true;
            _origin = Vector2.zero;
            _h0 = 0f;
            _inner = new List<Inner>();
            foreach (var w in FlatWalls) _inner.Add(new Inner { x1 = w[0], z1 = w[1], x2 = w[2], z2 = w[3], height = InnerHeight, thickness = w[4] });
            foreach (var o in FlatOpenings)
            {
                int kind = (int)o[0], wall = (int)o[1];
                bool window = o[4] > 0.5f;
                var ops = new List<Opening>(OpsOf(kind, wall));
                ops.Add(new Opening { pos = o[2], width = o[3], sill = window ? WindowSill : 0f, height = window ? WindowHeight : DoorHeight, window = window });
                SetOps(kind, wall, ops.ToArray());
            }

            _roomLabels = new List<RoomLabel>();
            foreach (var r in FlatRooms) _roomLabels.Add(new RoomLabel { x = r.x, z = r.z, name = r.name });
            _selected = -1;
            _selInner = -1;
            _selOp = false;
            _roomEdit = -1;
            _error = false;
            _message = "Квартиру 3А побудовано: стіни, двері, вікна й назви кімнат.";
            Rebuild();
            if (_plan2D) FramePlan(Points());
        }

        void ClearInner()
        {
            if (_inner.Count == 0) return;
            PushUndo();
            _inner.Clear();
            _selInner = -1;
            _message = "Внутрішні стіни прибрано.";
            _error = false;
            Rebuild();
        }

        // ---------------------------------------------------------------- the mesh

        // The two ends of an interior wall as they are built: an end that stops short of an exterior wall is extended
        // straight along the wall (up to 1.3 m) until it meets that wall, so no gap is left between them.
        void InnerEnds(Inner w, out Vector2 a, out Vector2 b)
        {
            a = new Vector2(w.x1, w.z1);
            b = new Vector2(w.x2, w.z2);
            var dir = (b - a).normalized;
            if (dir.sqrMagnitude < 1e-6f || !_closed || _walls.Count < 3) return;
            var pts = Points();
            var newA = ExtendToOuterWall(a, -dir, pts, _walls, w.height);
            var newB = ExtendToOuterWall(b, dir, pts, _walls, w.height);
            a = newA;
            b = newB;
        }

        static Vector2 ExtendToOuterWall(Vector2 end, Vector2 dir, List<Vector2> pts, List<Wall> walls, float height)
        {
            float best = 1.3f;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                if (i < walls.Count && walls[i].height < height - 0.01f) continue;   // a low parapet is not a wall to run into: the wall would stick out over the balcony
                var c = pts[i];
                var e = pts[i + 1] - c;
                float denom = dir.x * e.y - dir.y * e.x;
                if (Mathf.Abs(denom) < 1e-5f) continue;   // parallel
                var d = c - end;
                float t = (d.x * e.y - d.y * e.x) / denom;       // along the wall
                float u = (d.x * dir.y - d.y * dir.x) / denom;   // along the exterior segment
                if (t >= 0f && t < best && u >= 0f && u <= 1f) best = t;
            }

            return best < 1.3f ? end + dir * best : end;
        }

        // How far past its end point an interior wall is built: half the thickness of the wall it ends on (an exterior or
        // another interior one), so it stops flush with that wall's far face. A free end is not extended.
        float EndReach(Vector2 p, int self)
        {
            float reach = 0f;
            for (int i = 0; i < _inner.Count; i++)
            {
                if (i == self) continue;
                var o = _inner[i];
                if (DistanceToSegment(p, new Vector2(o.x1, o.z1), new Vector2(o.x2, o.z2)) < 0.03f) reach = Mathf.Max(reach, o.thickness * 0.5f);
            }

            var pts = Points();
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                if (DistanceToSegment(p, pts[i], pts[i + 1]) < 0.03f) reach = Mathf.Max(reach, thickness * 0.5f);
            }

            return reach;
        }

        void BuildInner()
        {
            if (_innerObject != null) Destroy(_innerObject);
            _innerObject = null;
            if (_inner.Count == 0) return;

            var solid = new MeshBox();
            int innerIndex = -1;
            foreach (var w in _inner)
            {
                innerIndex++;
                var rawA = new Vector2(w.x1, w.z1);
                var dir = (new Vector2(w.x2, w.z2) - rawA).normalized;
                if (dir.sqrMagnitude < 1e-6f) continue;
                InnerEnds(w, out var a, out var b);
                float half = w.thickness * 0.5f;
                // An end goes as far as the far face of the wall it meets (not by its own half thickness, which stuck out of a
                // thinner wall); the openings are measured from the wall's own start.
                WallBoxes(solid, rawA, dir, Vector2.Dot(a - rawA, dir) - EndReach(a, innerIndex), Vector2.Dot(b - rawA, dir) + EndReach(b, innerIndex), half, w.height, w.openings, 2, innerIndex);
            }

            var mesh = solid.ToMesh("InteriorWalls");

            _innerObject = new GameObject("InteriorWalls", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
            _innerObject.transform.SetParent(transform, false);
            _innerObject.GetComponent<MeshFilter>().sharedMesh = mesh;
            _innerObject.GetComponent<MeshCollider>().sharedMesh = mesh;
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            material.color = new Color(0.93f, 0.89f, 0.82f);
            _innerObject.GetComponent<MeshRenderer>().sharedMaterial = material;
            TwoSided(material);
        }

        // ---------------------------------------------------------------- the 2D plan: drawing, picking, dragging

        static Vector2 SnapPoint(Vector2 p) => new Vector2(Mathf.Round(p.x / SnapStep) * SnapStep, Mathf.Round(p.y / SnapStep) * SnapStep);

        // A line that is nearly horizontal or vertical becomes exactly so.
        static Vector2 AxisSnap(Vector2 start, Vector2 end)
        {
            if (Mathf.Abs(end.x - start.x) < 0.15f) end.x = start.x;
            if (Mathf.Abs(end.y - start.y) < 0.15f) end.y = start.y;
            return end;
        }

        void DrawInnerRepaint(Camera cam, float s, bool overWindow)
        {
            for (int i = 0; i < _inner.Count; i++)
            {
                var w = _inner[i];
                var a = WorldToGui(cam, new Vector2(w.x1, w.z1));
                var b = WorldToGui(cam, new Vector2(w.x2, w.z2));
                bool sel = i == _selInner;
                // interior walls: a dark line with a white halo, a little thinner than the exterior contour
                Line(a, b, (sel ? 10f : 8f) * s, new Color(1f, 1f, 1f, 0.9f));
                Line(a, b, (sel ? 6f : 4.5f) * s, sel ? new Color(0.58f, 0.40f, 0.96f) : new Color(0.22f, 0.26f, 0.45f));

                var dir = new Vector2(w.x2 - w.x1, w.z2 - w.z1);
                var mid = (a + b) * 0.5f;
                if (dir.sqrMagnitude > 1e-6f) mid += new Vector2(dir.y, dir.x).normalized * 24f * s;
                if (!InnerEditable || !SizeShown(dir.magnitude, sel)) continue;   // other steps only show the walls
                var lr = InnerLabel(cam, i, s);
                if (!UnderMessage(lr))
                {
                    Box(lr, new Color(0.05f, 0.07f, 0.13f, 0.8f));
                    GUI.color = sel ? new Color(0.78f, 0.68f, 1f) : new Color(0.85f, 0.88f, 1f);
                    GUI.Label(lr, dir.magnitude.ToString("0.00", CultureInfo.InvariantCulture), _planLabel);
                }

                float es = 12f * s;
                foreach (var p in new[] { a, b })
                {
                    Box(new Rect(p.x - es * 0.5f, p.y - es * 0.5f, es, es), new Color(0.45f, 0.70f, 1f));
                }
            }

            DrawSnapMarker(cam, s, overWindow);
            if (_drawStart.HasValue)
            {
                Line(WorldToGui(cam, _drawStart.Value), WorldToGui(cam, _drawEnd), 4f * s, new Color(1f, 1f, 1f, 0.85f));
            }
        }

        // Returns true when the event was used by interior walls (drawing, dragging an end, selecting a wall).
        bool HandleInnerEvents(Camera cam, float s, Event e, bool overWindow)
        {
            if (!InnerEditable) return false;
            if (Guiding) _drawInner = true;   // with help on, the mouse always draws
            if (_dragInnerIndex >= 0)
            {
                if (e.type == EventType.MouseDrag)
                {
                    MoveInnerEnd(_dragInnerIndex, _dragInnerEnd, SnapWallPoint(cam, GuiToWorld(cam, e.mousePosition), InnerOtherEnd(_dragInnerIndex, _dragInnerEnd), _dragInnerIndex, out _));
                    e.Use();
                }
                else if (e.rawType == EventType.MouseUp)
                {
                    _dragInnerIndex = -1;
                    Save();
                    _message = "Зміни збережено.";
                    _error = false;
                    e.Use();
                }

                return true;
            }

            if (_drawStart.HasValue)
            {
                if (e.type == EventType.MouseDrag)
                {
                    _drawEnd = SnapWallPoint(cam, GuiToWorld(cam, e.mousePosition), _drawStart.Value, -1, out _drawEndKind);
                    e.Use();
                }
                else if (e.rawType == EventType.MouseUp)
                {
                    var start = _drawStart.Value;
                    var end = _drawEnd;
                    _drawStart = null;
                    if (Guiding)
                    {
                        if (Vector2.Distance(start, end) >= 0.2f) GuideDrop(start, end);
                    }
                    else if (Vector2.Distance(start, end) >= 0.2f)
                    {
                        PushUndo();
                        _inner.Add(new Inner { x1 = start.x, z1 = start.y, x2 = end.x, z2 = end.y, height = InfTop(), thickness = InnerThickness });
                        _selInner = _inner.Count - 1;
                        _selected = -1;
                        FillSelectedInner();
                        _message = "Стіну додано: " + Vector2.Distance(start, end).ToString("0.00", CultureInfo.InvariantCulture) + " м.";
                        _error = false;
                        Rebuild();
                    }

                    e.Use();
                }

                return true;
            }

            if (overWindow || e.type != EventType.MouseDown || e.button != 0) return false;

            if (_drawInner)
            {
                _drawStart = SnapWallPoint(cam, GuiToWorld(cam, e.mousePosition), null, -1, out _drawEndKind);
                _drawEnd = _drawStart.Value;
                e.Use();
                return true;
            }

            for (int i = 0; i < _inner.Count; i++)
            {
                for (int end = 0; end < 2; end++)
                {
                    var p = end == 0 ? new Vector2(_inner[i].x1, _inner[i].z1) : new Vector2(_inner[i].x2, _inner[i].z2);
                    if (Vector2.Distance(WorldToGui(cam, p), e.mousePosition) <= PickRadius * s)
                    {
                        PushUndo();
                        _dragInnerIndex = i;
                        _dragInnerEnd = end;
                        _selInner = i;
                        _selected = -1;
                        FillSelectedInner();
                        e.Use();
                        return true;
                    }
                }
            }

            int pick = -1;
            float best = WallPick * s;
            for (int i = 0; i < _inner.Count; i++)
            {
                float d = DistanceToSegment(e.mousePosition, WorldToGui(cam, new Vector2(_inner[i].x1, _inner[i].z1)), WorldToGui(cam, new Vector2(_inner[i].x2, _inner[i].z2)));
                if (d < best) { best = d; pick = i; }
            }

            if (pick >= 0)
            {
                _selInner = pick;
                _selected = -1;
                FillSelectedInner();
                e.Use();
                return true;
            }

            return false;
        }

        Vector2 InnerOtherEnd(int index, int end) => end == 0 ? new Vector2(_inner[index].x2, _inner[index].z2) : new Vector2(_inner[index].x1, _inner[index].z1);

        void MoveInnerEnd(int index, int end, Vector2 p)
        {
            if (index < 0 || index >= _inner.Count) return;
            var w = _inner[index];
            var other = end == 0 ? new Vector2(w.x2, w.z2) : new Vector2(w.x1, w.z1);
            if (Vector2.Distance(p, other) < 0.2f) return;
            if (end == 0) { w.x1 = p.x; w.z1 = p.y; }
            else { w.x2 = p.x; w.z2 = p.y; }
            _inner[index] = w;
            Rebuild();
            FillSelectedInner();
        }

        // ---------------------------------------------------------------- the panel of the selected interior wall

        void FillSelectedInner()
        {
            _selOp = false;
            if (_selInner < 0 || _selInner >= _inner.Count) { _selInner = -1; return; }
            var w = _inner[_selInner];
            _inLen = new Vector2(w.x2 - w.x1, w.z2 - w.z1).magnitude.ToString("0.00", CultureInfo.InvariantCulture);
            _inH = w.height.ToString("0.00", CultureInfo.InvariantCulture);
            _inT = w.thickness.ToString("0.00", CultureInfo.InvariantCulture);
        }

        void ApplySelectedInner()
        {
            if (_selInner < 0 || _selInner >= _inner.Count) return;
            if (!Parse(_inLen, out var len) || !Parse(_inH, out var h) || !Parse(_inT, out var t)) { Fail("Введи числа."); return; }
            if (len < 0.2f || len > 50f || h < 1f || h > 10f || t < 0.05f || t > 1f)
            {
                Fail("Довжина 0.2–50, висота 1–10, товщина 0.05–1.");
                return;
            }

            PushUndo();
            var w = _inner[_selInner];
            var a = new Vector2(w.x1, w.z1);
            var dir = (new Vector2(w.x2, w.z2) - a).normalized;
            var b = a + dir * len;
            _inner[_selInner] = new Inner { x1 = a.x, z1 = a.y, x2 = b.x, z2 = b.y, height = h, thickness = t, openings = FitOpenings(w.openings, len) };
            _error = false;
            _message = "Стіну змінено.";
            Rebuild();
        }

        void DeleteSelectedInner()
        {
            if (_selInner < 0 || _selInner >= _inner.Count) return;
            PushUndo();
            _inner.RemoveAt(_selInner);
            _selInner = -1;
            _message = "Стіну видалено.";
            _error = false;
            Rebuild();
        }
    }
}
