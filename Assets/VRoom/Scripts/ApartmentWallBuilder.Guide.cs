using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Building the interior walls of the 3A apartment by hand, with help: the plan shows where the next wall goes (a
    /// green line from point 1 to point 2), the user drags the mouse along it, roughly, and the wall is put in exactly.
    /// When the last wall is in place the rooms get their names.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        const float GuideTolerance = 0.7f;   // how far from a point the mouse may press or release, metres

        // where each wall of FlatWalls goes, in the same order
        static readonly string[] GuideTexts =
        {
            "Довга стіна під спальнями. Ведіть зліва направо.",
            "Стіна між лівим балконом і спальнею. Ведіть знизу вгору.",
            "Стіна між двома спальнями. Ведіть знизу вгору.",
            "Стіна між спальнею та кухнею. Ведіть знизу вгору.",
            "Стіна між кухнею та правим балконом. Ведіть зліва направо.",
            "Стіна вітальні. Ведіть знизу вгору.",
            "Права стіна ванної. Ведіть знизу вгору.",
            "Верхня стіна ванної. Ведіть зліва направо.",
            "Стіна між коридором і санвузлом та кухнею. Ведіть знизу вгору.",
            "Стіна між санвузлом і кухнею. Ведіть зліва направо.",
            "Стіна між спальнею та правим балконом. Ведіть знизу вгору.",
        };

        bool _guide;

        public bool Guiding => _guide && EditStage == 2 && _closed;
        public int GuideTotal => FlatWalls.Length;

        public int GuideBuilt
        {
            get
            {
                int n = 0;
                for (int i = 0; i < FlatWalls.Length; i++) if (HasGuideWall(i)) n++;
                return n;
            }
        }

        // the first wall that is not there yet (-1: all are built); it follows undo by itself
        int GuideNext
        {
            get
            {
                for (int i = 0; i < FlatWalls.Length; i++) if (!HasGuideWall(i)) return i;
                return -1;
            }
        }

        public string GuideText => GuideNext < 0 ? "" : GuideTexts[GuideNext];
        public float GuideLength => GuideNext < 0 ? 0f : Vector2.Distance(GuideStart(GuideNext), GuideEnd(GuideNext));

        static Vector2 GuideStart(int i) => new Vector2(FlatWalls[i][0], FlatWalls[i][1]);
        static Vector2 GuideEnd(int i) => new Vector2(FlatWalls[i][2], FlatWalls[i][3]);

        bool HasGuideWall(int i)
        {
            Vector2 a = GuideStart(i), b = GuideEnd(i);
            foreach (var w in _inner)
            {
                if (Vector2.Distance(new Vector2(w.x1, w.z1), a) < 0.05f && Vector2.Distance(new Vector2(w.x2, w.z2), b) < 0.05f) return true;
            }

            return false;
        }

        /// <summary>Starts from an apartment without interior walls (undo brings the old ones back).</summary>
        public void StartGuide()
        {
            if (!Ready || !_closed) return;
            SetEditStage(2);
            if (!_plan2D) SetPlan(true);
            if (_inner.Count > 0 || _roomLabels.Count > 0)
            {
                PushUndo();
                _inner = new List<Inner>();
                _roomLabels = new List<RoomLabel>();
            }

            _guide = true;
            _drawInner = true;
            _drawStart = null;
            _selInner = -1;
            _roomEdit = -1;
            _error = false;
            _message = "";
            Rebuild();
            FramePlan(Points());
        }

        public void StopGuide()
        {
            _guide = false;
            _drawInner = false;
            _drawStart = null;
            Version++;
        }

        /// <summary>Puts the next wall in without drawing it.</summary>
        public void GuidePlace()
        {
            int i = GuideNext;
            if (i < 0) return;
            PushUndo();
            var f = FlatWalls[i];
            _inner.Add(new Inner { x1 = f[0], z1 = f[1], x2 = f[2], z2 = f[3], height = InnerHeight, thickness = f[4] });
            _error = false;
            int left = FlatWalls.Length - GuideBuilt;
            if (left == 0)
            {
                _roomLabels = new List<RoomLabel>();
                foreach (var r in FlatRooms) _roomLabels.Add(new RoomLabel { x = r.x, z = r.z, name = r.name });
                _message = "Готово! Усі внутрішні стіни побудовано.";
            }
            else _message = "Правильно! Залишилося стін: " + left + ".";
            Rebuild();
        }

        // the mouse was dragged from one point to another: either direction counts
        void GuideDrop(Vector2 from, Vector2 to)
        {
            int i = GuideNext;
            if (i < 0) return;
            Vector2 a = GuideStart(i), b = GuideEnd(i);
            bool hit = (Vector2.Distance(from, a) < GuideTolerance && Vector2.Distance(to, b) < GuideTolerance)
                    || (Vector2.Distance(from, b) < GuideTolerance && Vector2.Distance(to, a) < GuideTolerance);
            if (hit) GuidePlace();
            else Fail("Трохи не туди: натисніть на точку 1, тягніть до точки 2 і відпустіть.");
        }

        void DrawGuideRepaint(Camera cam, float s)
        {
            if (!Guiding) return;
            int i = GuideNext;
            if (i < 0) return;
            var a = WorldToGui(cam, GuideStart(i));
            var b = WorldToGui(cam, GuideEnd(i));
            float pulse = 0.65f + 0.35f * Mathf.PingPong(Time.unscaledTime * 1.5f, 1f);
            var green = new Color(0.10f, 0.72f, 0.35f, pulse);

            // a dashed line along the wall to draw
            float length = Vector2.Distance(a, b);
            var dir = (b - a) / Mathf.Max(length, 0.001f);
            for (float t = 0f; t < length; t += 22f * s) Line(a + dir * t, a + dir * Mathf.Min(t + 13f * s, length), 7f * s, green);

            int saved = _planLabel.fontSize;
            _planLabel.fontSize = Mathf.RoundToInt(22f * s);
            for (int k = 0; k < 2; k++)
            {
                var p = k == 0 ? a : b;
                var r = new Rect(p.x - 19f * s, p.y - 19f * s, 38f * s, 38f * s);
                Box(r, new Color(0.06f, 0.55f, 0.28f));
                GUI.color = Color.white;
                GUI.Label(r, k == 0 ? "1" : "2", _planLabel);
            }

            _planLabel.fontSize = saved;
            GUI.color = Color.white;
        }
    }
}
