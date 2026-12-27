using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The 3D ways to look at the apartment: the automatic overview, "god mode" (fly around the apartment: drag to
    /// turn, wheel to zoom) and walking inside it (WASD, drag to look around, walls stop you). Input comes through the
    /// GUI events, like the rest of this window.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        enum CamMode { Overview, God, Walk }

        float _heightCm = -1f;
        /// <summary>The walker's own height in cm (asked before every walk, remembered between runs); the eyes are at 93% of it.</summary>
        public float PersonHeightCm { get { if (_heightCm < 0f) _heightCm = PlayerPrefs.GetFloat("vroom.height", 160f); return _heightCm; } set { _heightCm = Mathf.Clamp(value, 100f, 220f); PlayerPrefs.SetFloat("vroom.height", _heightCm); } }
        /// <summary>Set by the shell: shows a full-screen question for the height, then calls the action.</summary>
        public System.Action<System.Action> AskHeight;
        float EyeHeight => PersonHeightCm * 0.0093f;
        public void RequestWalk() { if (AskHeight != null) AskHeight(() => { SetMode(CamMode.Walk); if (_camMode == CamMode.Walk) _visible = false; Version++; }); else SetMode(CamMode.Walk); }
        const float WalkSpeed = 2.2f;
        const float RunSpeed = 4.5f;

        CamMode _camMode = CamMode.Overview;
        float _godYaw = 25f, _godPitch = 50f, _godDistance = 20f;
        Vector3 _godTarget;
        float _walkYaw, _walkPitch;                    // where the person wants to look
        float _seenYaw, _seenPitch;                    // where the eyes look now: they follow softly
        float _seenYawSpeed, _seenPitchSpeed;
        Vector3 _walkSpeed, _walkGain;                 // the speed now and how it changes: a step gathers and fades, it does not jump
        GameObject _walker;
        CharacterController _controller;
        GameObject _floor, _ceiling;
        bool _keyForward, _keyBack, _keyLeft, _keyRight, _keyRun, _looking;
        int _lookButton;
        DoorObj _doorPress;       // the door under the mouse when the button went down: a click without a drag opens or closes it
        Vector2 _pressPos;
        bool _keyTurnLeft, _keyTurnRight;   // Q and E turn the view like in The Sims 4
        float _topViewBackPitch = -1f;      // T: look from above, T again: back
        Vector2 _mouseGui;
        bool _mouseKnown;
        Vector3 _godPivot;      // where the mouse last worked: the right button turns the view around it
        bool _godPivotSet;

        // ---------------------------------------------------------------- switching

        void SetMode(CamMode mode)
        {
            var cam = Camera.main;
            if (cam == null) return;
            if (_plan2D) TogglePlan();   // back to the perspective camera first

            if (_camMode == CamMode.Walk && _walker != null)
            {
                Destroy(_walker);
                _walker = null;
                _controller = null;
            }

            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.3f;
            _camMode = mode;
            if (_ceiling != null) _ceiling.SetActive(mode == CamMode.Walk);
            if (_glass != null) _glass.SetActive(mode == CamMode.Walk);
            _looking = false;
            _keyForward = _keyBack = _keyLeft = _keyRight = _keyRun = _keyTurnLeft = _keyTurnRight = _keyUse = false;
            _topViewBackPitch = -1f;
            _error = false;

            switch (mode)
            {
                case CamMode.Overview:
                    FrameCamera(Points());
                    _message = "";
                    break;
                case CamMode.God:
                    FitGod(Points());
                    _message = "Ліва кнопка миші або W A S D — посунути вид, права або Q і E — повернути.\nКоліщатко — ближче чи далі, T — вид зверху.";
                    break;
                case CamMode.Walk:
                    if (!StartWalking()) _camMode = CamMode.Overview;
                    break;
            }

            ShowOther();
        }

        // ---------------------------------------------------------------- god mode

        void FitGod(List<Vector2> pts)
        {
            var min = pts[0];
            var max = pts[0];
            foreach (var p in pts)
            {
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }

            var c = (min + max) * 0.5f;
            _godTarget = new Vector3(c.x, 0.5f, c.y);
            _godPivotSet = false;
            _godDistance = Mathf.Max(Mathf.Max(max.x - min.x, max.y - min.y), 6f) * 1.4f;
            ApplyGod();
        }

        void ApplyGod()
        {
            var cam = Camera.main;
            if (cam == null) return;
            cam.orthographic = false;
            cam.transform.position = _godTarget + Quaternion.Euler(_godPitch, _godYaw, 0f) * (Vector3.back * _godDistance);
            cam.transform.LookAt(_godTarget);
        }

        // ---------------------------------------------------------------- walking

        // Room for a person at this point: not in an inner wall and not in a piece of furniture.
        bool RoomToStand(Vector2 p)
        {
            if (OnStairs(p, 0.35f)) return false;
            foreach (var w in _inner)
            {
                InnerEnds(w, out var a, out var b);
                if (DistanceToSegment(p, a, b) < w.thickness * 0.5f + 0.35f) return false;
            }

            const float half = 0.3f;
            var body = new[] { p + new Vector2(-half, -half), p + new Vector2(half, -half), p + new Vector2(half, half), p + new Vector2(-half, half) };
            foreach (var piece in _furniture)
                if (piece != null && Overlap(body, Footprint(piece))) return false;
            return true;
        }

        // Which way to look at the start: where the view is the longest, not into a wall.
        static float OpenYaw(Vector3 eye)
        {
            Physics.SyncTransforms();
            float best = -1f, yaw = 0f;
            for (int i = 0; i < 16; i++)
            {
                float angle = i * 22.5f;
                float reach = Physics.Raycast(eye, Quaternion.Euler(0f, angle, 0f) * Vector3.forward, out var hit, 12f) ? hit.distance : 12f;
                if (reach > best + 0.05f) { best = reach; yaw = angle; }
            }

            return yaw;
        }

        // A point inside the contour to start from: the free grid point nearest to the centre that is inside every wall.
        bool StartWalking()
        {
            if (!_closed || _walls.Count < 3)
            {
                Fail("Щоб ходити всередині, спочатку замкни контур.");
                return false;
            }

            var pts = Points();
            pts.RemoveAt(pts.Count - 1);
            var min = pts[0];
            var max = pts[0];
            foreach (var p in pts)
            {
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }

            var centre = (min + max) * 0.5f;
            Vector2? best = null, crowded = null;   // crowded: inside, but furniture or an inner wall is close; only when nothing better is left
            float bestDistance = float.MaxValue, crowdedDistance = float.MaxValue;
            for (float x = min.x; x <= max.x; x += 0.25f)
            {
                for (float z = min.y; z <= max.y; z += 0.25f)
                {
                    var q = new Vector2(x, z);
                    if (!Inside(q, pts) || DistanceToContour(q, pts) < 0.6f) continue;
                    float d = (q - centre).sqrMagnitude;
                    if (d < crowdedDistance) { crowdedDistance = d; crowded = q; }
                    if (d < bestDistance && RoomToStand(q)) { bestDistance = d; best = q; }
                }
            }

            best = best ?? crowded;
            if (best == null)
            {
                Fail("Не знайшов місця всередині квартири.");
                return false;
            }

            _walkYaw = OpenYaw(new Vector3(best.Value.x, 1.2f, best.Value.y));
            _walker = new GameObject("Walker", typeof(CharacterController));
            _walker.transform.SetParent(transform, false);
            _walker.transform.position = new Vector3(best.Value.x, 0f, best.Value.y);
            _controller = _walker.GetComponent<CharacterController>();
            _controller.height = PersonHeightCm * 0.01f;
            _controller.radius = 0.2f;
            _controller.center = new Vector3(0f, PersonHeightCm * 0.005f, 0f);

            _walkPitch = 0f;
            _stairPart = -1;
            var cam = Camera.main;
            cam.orthographic = false;
            cam.fieldOfView = 70f;
            cam.nearClipPlane = 0.05f;
            ApplyWalk();
            _message = "Ходьба: W A S D, Shift — біг. Затисни ліву кнопку миші й рухай, щоб дивитися навколо. Кнопка над меблями або F — скористатися ними.";
            return true;
        }

        // Stands and looks there at once.
        void ApplyWalk()
        {
            _seenYaw = _walkYaw;
            _seenPitch = _walkPitch;
            _seenYawSpeed = _seenPitchSpeed = 0f;
            _walkSpeed = _walkGain = Vector3.zero;
            LeaveSeatNow();
            PlaceEyes();
        }

        // The mouse comes in uneven steps; the view glides over them.
        void FollowLook()
        {
            const float Soft = 0.045f;
            _seenYaw = Mathf.SmoothDamp(_seenYaw, _walkYaw, ref _seenYawSpeed, Soft);
            _seenPitch = Mathf.SmoothDamp(_seenPitch, _walkPitch, ref _seenPitchSpeed, Soft);
            PlaceEyes();
        }

        void PlaceEyes()
        {
            var cam = Camera.main;
            if (cam == null || _walker == null) return;
            cam.transform.position = SeatedEyes(_walker.transform.position + Vector3.up * EyeHeight);
            cam.transform.rotation = Quaternion.Euler(_seenPitch, _seenYaw, 0f);
        }

        static bool Inside(Vector2 p, List<Vector2> poly)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                if ((poly[i].y > p.y) != (poly[j].y > p.y) &&
                    p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        static float DistanceToContour(Vector2 p, List<Vector2> poly)
        {
            float best = float.MaxValue;
            for (int i = 0; i < poly.Count; i++)
            {
                best = Mathf.Min(best, DistanceToSegment(p, poly[i], poly[(i + 1) % poly.Count]));
            }

            return best;
        }

        // ---------------------------------------------------------------- input (GUI events) and per-frame update

        void ModesGUI()
        {
            if (_plan2D || _camMode == CamMode.Overview) return;
            var e = Event.current;
            if (e.isMouse) { _mouseGui = e.mousePosition; _mouseKnown = true; }

            if (e.type == EventType.KeyDown || e.type == EventType.KeyUp)
            {
                bool down = e.type == EventType.KeyDown;
                bool typing = GUIUtility.keyboardControl != 0;
                if (down && typing) return;
                switch (e.keyCode)
                {
                    case KeyCode.W: case KeyCode.UpArrow: _keyForward = down; break;
                    case KeyCode.S: case KeyCode.DownArrow: _keyBack = down; break;
                    case KeyCode.A: case KeyCode.LeftArrow: _keyLeft = down; break;
                    case KeyCode.D: case KeyCode.RightArrow: _keyRight = down; break;
                    case KeyCode.LeftShift: case KeyCode.RightShift: _keyRun = down; break;
                    case KeyCode.Q: _keyTurnLeft = down; break;
                    case KeyCode.E:
                        _keyTurnRight = down;
                        if (down && _camMode == CamMode.Walk) ToggleNearestDoor();   // in the walk E opens and closes the door nearby
                        break;
                    case KeyCode.F:
                        if (down && !_keyUse) DoAct(ActMain);   // the violet button of the furniture
                        _keyUse = down;
                        break;
                    case KeyCode.T:
                        if (down && _camMode == CamMode.God) ToggleTopView();
                        break;
                }

                return;
            }

            float s = Screen.height / 900f;
            var windowRect = _visible
                ? new Rect(_pos.x * s, _pos.y * s, WinW * s, WinH * s)
                : Rect.zero;

            if (e.type == EventType.MouseDown && !OverUi(e.mousePosition, s))
            {
                _looking = true;
                _lookButton = e.button;
                _doorPress = e.button == 0 ? PickDoor(e.mousePosition) : null;
                _pressPos = e.mousePosition;
                GUI.FocusControl(null);   // clicking the scene leaves the text fields, so W A S D move again
            }
            else if (e.rawType == EventType.MouseUp)
            {
                if (_doorPress != null && _lookButton == 0 && Vector2.Distance(e.mousePosition, _pressPos) < 5f)
                {
                    ToggleDoor(_doorPress.spec.kind, _doorPress.spec.wall, _doorPress.spec.idx);
                }

                _doorPress = null;
                _looking = false;
            }
            else if (e.type == EventType.MouseDrag && _looking)
            {
                float k = 0.12f * (1440f / Screen.height);
                if (_camMode == CamMode.God)
                {
                    // like The Sims: the left button drags the view over the floor, the right one turns it around the place where the work was
                    if (_lookButton == 1) OrbitGod(e.delta.x * k, e.delta.y * k);
                    else PanGod(e.mousePosition, e.delta);
                }
                else
                {
                    _walkYaw += e.delta.x * k;
                    _walkPitch = Mathf.Clamp(_walkPitch + e.delta.y * k, -80f, 80f);   // FollowLook turns the view there
                }

                e.Use();
            }
            else if (e.type == EventType.ScrollWheel && _camMode == CamMode.God && !OverUi(e.mousePosition, s))
            {
                _godDistance = Mathf.Clamp(_godDistance * (1f + e.delta.y * 0.06f), 2f, 200f);
                KeepGod();
                ApplyGod();
                e.Use();
            }
        }

        // Where the mouse points on the floor (y = 0), or null when the ray does not reach it.
        Vector3? FloorPoint(Vector2 guiPoint)
        {
            var cam = Camera.main;
            if (cam == null) return null;
            var ray = cam.ScreenPointToRay(new Vector3(guiPoint.x, Screen.height - guiPoint.y, 0f));
            if (ray.direction.y > -0.02f) return null;
            float t = -ray.origin.y / ray.direction.y;
            if (t <= 0f || t > _godDistance * 6f) return null;
            return ray.origin + ray.direction * t;
        }

        // Called for every mouse press of the scene before anything else takes it: remembers where the work happens.
        void NoteWorkPoint()
        {
            var e = Event.current;
            if (e.type != EventType.MouseDown || _plan2D || _camMode != CamMode.God) return;
            float s = Screen.height / 900f;
            if (OverUi(e.mousePosition, s)) return;
            var p = FloorPoint(e.mousePosition);
            if (!p.HasValue || _walls.Count == 0) { _godPivotSet = false; return; }

            // a press on the empty ground: the view turns around the nearest place of the apartment, not around nothing
            PlanBox(out var lo, out var hi);
            _godPivot = new Vector3(Mathf.Clamp(p.Value.x, lo.x, hi.x), 0f, Mathf.Clamp(p.Value.z, lo.y, hi.y));
            _godPivotSet = true;
        }

        void PlanBox(out Vector2 lo, out Vector2 hi)
        {
            var pts = Points();
            lo = hi = pts[0];
            foreach (var p in pts) { lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
        }

        // The point of the floor under the mouse follows the mouse, so the apartment is moved by hand.
        void PanGod(Vector2 mouse, Vector2 delta)
        {
            var before = FloorPoint(mouse - delta);
            var now = FloorPoint(mouse);
            Vector3 move;
            if (before.HasValue && now.HasValue) move = before.Value - now.Value;
            else
            {
                // the mouse is over the sky or far beyond the floor: the view goes as far as it would in the middle of the screen
                var cam = Camera.main;
                if (cam == null) return;
                float metre = 2f * _godDistance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;
                move = Quaternion.Euler(0f, _godYaw, 0f) * new Vector3(-delta.x * metre, 0f, delta.y * metre / Mathf.Max(Mathf.Sin(_godPitch * Mathf.Deg2Rad), 0.25f));
            }

            move.y = 0f;
            _godTarget += move;
            KeepGod();
            ApplyGod();
        }

        // Turns the whole view as one piece around the place where the mouse worked last (or around the view centre).
        void OrbitGod(float dYaw, float dPitch)
        {
            _godYaw += dYaw;
            _godPitch = Mathf.Clamp(_godPitch + dPitch, 5f, 89f);
            var pivot = _godPivot;
            if (!_godPivotSet)
            {
                pivot = _godTarget;
                if (_walls.Count > 0)
                {
                    PlanBox(out var lo, out var hi);
                    pivot = new Vector3(Mathf.Clamp(pivot.x, lo.x, hi.x), pivot.y, Mathf.Clamp(pivot.z, lo.y, hi.y));
                }
            }

            // round the pivot only sideways: tilting round it would lift the point the camera looks at off the floor, and then the zoom would
            // go to an empty place in the air and the mouse would find no floor to drag
            _godTarget = pivot + Quaternion.Euler(0f, dYaw, 0f) * (_godTarget - pivot);
            KeepGod();
            ApplyGod();
        }

        // The camera looks at a place on the floor by the apartment, the nearer the closer it is: the apartment cannot be lost out of sight.
        void KeepGod()
        {
            _godTarget.y = 0.5f;
            if (_walls.Count == 0) return;
            PlanBox(out var lo, out var hi);
            float around = 1f + _godDistance * 0.5f;
            _godTarget.x = Mathf.Clamp(_godTarget.x, lo.x - around, hi.x + around);
            _godTarget.z = Mathf.Clamp(_godTarget.z, lo.y - around, hi.y + around);
        }

        // T like in The Sims 4 build mode: straight down on the plan, once more: back to the angle it was.
        void ToggleTopView()
        {
            if (_topViewBackPitch < 0f) { _topViewBackPitch = _godPitch; _godPitch = 89f; }
            else { _godPitch = _topViewBackPitch; _topViewBackPitch = -1f; }
            ApplyGod();
        }


        void UpdateModes()
        {
            if (_camMode == CamMode.God && !_plan2D)
            {
                if (_keyTurnLeft != _keyTurnRight)
                {
                    OrbitGod((_keyTurnRight ? 1f : -1f) * 70f * Time.deltaTime, 0f);   // Q and E
                }

                // the view itself moves: W and S forward and back, A and D sideways, Shift is faster (not only the zoom to the centre)
                var ahead = Quaternion.Euler(0f, _godYaw, 0f) * Vector3.forward;
                var side = Quaternion.Euler(0f, _godYaw, 0f) * Vector3.right;
                var step = Vector3.zero;
                if (_keyForward) step += ahead;
                if (_keyBack) step -= ahead;
                if (_keyRight) step += side;
                if (_keyLeft) step -= side;
                if (step.sqrMagnitude > 0f)
                {
                    _godTarget += step.normalized * (_godDistance * 0.6f * (_keyRun ? 2.5f : 1f)) * Time.deltaTime;
                    KeepGod();
                    ApplyGod();
                }

                return;
            }

            if (_camMode != CamMode.Walk || _walker == null || _controller == null) return;
            if (SeatWalk()) { FollowLook(); return; }
            var forward = Quaternion.Euler(0f, _walkYaw, 0f) * Vector3.forward;
            var right = Quaternion.Euler(0f, _walkYaw, 0f) * Vector3.right;
            var move = Vector3.zero;
            if (_keyForward) move += forward;
            if (_keyBack) move -= forward;
            if (_keyRight) move += right;
            if (_keyLeft) move -= right;
            var wantedSpeed = move.sqrMagnitude > 0.01f ? move.normalized * (_keyRun ? RunSpeed : WalkSpeed) : Vector3.zero;
            _walkSpeed = Vector3.SmoothDamp(_walkSpeed, wantedSpeed, ref _walkGain, wantedSpeed == Vector3.zero ? 0.07f : 0.1f);
            if (wantedSpeed == Vector3.zero && _walkSpeed.sqrMagnitude < 0.0004f) _walkSpeed = _walkGain = Vector3.zero;
            move = _walkSpeed;
            if (move.sqrMagnitude > 0f)
            {
                var from = new Vector2(_walker.transform.position.x, _walker.transform.position.z);
                var to = from + new Vector2(move.x, move.z) * Time.deltaTime;
                if (_stairPart < 0)
                {
                    _controller.Move(move * Time.deltaTime);
                    to = new Vector2(_walker.transform.position.x, _walker.transform.position.z);
                }

                var flat = WalkTo(from, to, out float y);   // the floor is flat, the stairs lead up and down (and to the other floor)
                _walker.transform.position = new Vector3(flat.x, y, flat.y);
            }

            FollowLook();
        }

        // Walls and floors are drawn from both sides, so no face is ever missing whichever way a corner or a wall end happens to be wound.
        static void TwoSided(Material m)
        {
            if (m != null && m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
        }

        // Low walls (balcony parapets) get glass above them up to the ceiling, so there is no gap to the outside while walking.
        GameObject _glass;

        void BuildGlass(List<Vector2> pts, float top)
        {
            if (_glass != null) Destroy(_glass);
            _glass = null;
            var verts = new List<Vector3>();
            var tris = new List<int>();

            void Strip(Vector2 a, Vector2 b, float from)
            {
                if (from >= top - 0.01f) return;
                int i = verts.Count;
                verts.Add(new Vector3(a.x, from, a.y)); verts.Add(new Vector3(b.x, from, b.y));
                verts.Add(new Vector3(b.x, top, b.y)); verts.Add(new Vector3(a.x, top, a.y));
                tris.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }

            for (int i = 0; i < _walls.Count && i + 1 < pts.Count; i++) Strip(pts[i], pts[i + 1], _walls[i].height);
            foreach (var w in _inner) Strip(new Vector2(w.x1, w.z1), new Vector2(w.x2, w.z2), w.height);
            if (verts.Count == 0) return;

            var mesh = new Mesh { name = "Glass" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            _glass = new GameObject("Glass", typeof(MeshFilter), typeof(MeshRenderer));
            _glass.transform.SetParent(FloorRoot, false);
            _glass.GetComponent<MeshFilter>().sharedMesh = mesh;
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            m.color = new Color(0.65f, 0.80f, 0.95f, 0.22f);
            if (m.HasProperty("_Surface"))
            {
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
                m.renderQueue = 3000;
            }

            TwoSided(m);
            _glass.GetComponent<MeshRenderer>().sharedMaterial = m;
            _glass.SetActive(_camMode == CamMode.Walk);
        }

        // Pushes the walker out of every wall (exterior and interior), by plan geometry, so no wall can be walked through
        // whatever the physics colliders do.
        Vector2 ResolveWalls(Vector2 pos)
        {
            const float body = 0.2f, exteriorHalf = 0.12f;   // slim enough to fit through the doorways (the narrowest is about 0.85 m)
            var contour = Points();
            for (int pass = 0; pass < 4; pass++)
            {
                for (int i = 0; i + 1 < contour.Count && i < _walls.Count; i++)
                {
                    var dir = (contour[i + 1] - contour[i]).normalized;
                    if (dir.sqrMagnitude < 1e-6f) continue;
                    pos = PushOutOfWall(pos, contour[i], dir, 0f, Vector2.Distance(contour[i], contour[i + 1]), body + exteriorHalf, _walls[i].openings);
                }

                foreach (var w in _inner)
                {
                    var rawA = new Vector2(w.x1, w.z1);
                    var dir = (new Vector2(w.x2, w.z2) - rawA).normalized;
                    if (dir.sqrMagnitude < 1e-6f) continue;
                    InnerEnds(w, out var ia, out var ib);
                    pos = PushOutOfWall(pos, rawA, dir, Vector2.Dot(ia - rawA, dir), Vector2.Dot(ib - rawA, dir), body + w.thickness * 0.5f, w.openings);
                }
            }

            return pos;
        }

        static Vector2 PushOut(Vector2 p, Vector2 a, Vector2 b, float radius)
        {
            var ab = b - a;
            float len2 = ab.sqrMagnitude;
            float t = len2 < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
            var q = a + ab * t;
            var d = p - q;
            float dist = d.magnitude;
            if (dist >= radius) return p;
            var n = dist > 1e-4f ? d / dist : new Vector2(-ab.y, ab.x).normalized;
            return q + n * radius;
        }

        // ---------------------------------------------------------------- floor and wall collider

        // A light floor inside a closed contour (ear clipping of the corner polygon) and a collider on the walls.
        void UpdateFloorAndCollider(List<Vector2> pts, Mesh wallMesh)
        {
            if (_glass != null) Destroy(_glass);
            _glass = null;
            if (_ceiling != null) Destroy(_ceiling);
            _ceiling = null;
            if (_floor != null) Destroy(_floor);
            _floor = null;

            if (_wall != null && wallMesh != null)
            {
                var collider = _wall.AddComponent<MeshCollider>();
                collider.sharedMesh = wallMesh;
            }

            int n = _walls.Count;
            if (!_closed || n < 3) return;

            var poly = new List<Vector2>(pts);
            poly.RemoveAt(poly.Count - 1);
            var triangles = Triangulate(poly);
            if (triangles.Count < 3) return;

            var vertices = new List<Vector3>();
            foreach (var p in poly) vertices.Add(new Vector3(p.x, 0.01f, p.y));
            // the polygon runs counter-clockwise seen from above; Unity wants the front faces clockwise, so the order is reversed
            var order = new List<int>();
            for (int i = 0; i < triangles.Count; i += 3)
            {
                order.Add(triangles[i]);
                order.Add(triangles[i + 2]);
                order.Add(triangles[i + 1]);
            }

            if (_hasUpper && _floorIndex == 1) CutFlat(vertices, order);   // the stairwell
            var mesh = new Mesh { name = "Floor" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(order, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            _floor = new GameObject("Floor", typeof(MeshFilter), typeof(MeshRenderer));
            _floor.transform.SetParent(FloorRoot, false);
            _floor.GetComponent<MeshFilter>().sharedMesh = mesh;
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            material.color = new Color(0.90f, 0.76f, 0.57f);
            material.SetFloat("_Smoothness", 0.3f);
            _floor.GetComponent<MeshRenderer>().sharedMaterial = material;
            TwoSided(material);

            // a ceiling, shown only while walking inside
            float top = 0f;
            foreach (var w in _walls) top = Mathf.Max(top, w.height);
            var ceilingVertices = new List<Vector3>();
            foreach (var p in poly) ceilingVertices.Add(new Vector3(p.x, top, p.y));
            if (_hasUpper && _floorIndex == 0) CutFlat(ceilingVertices, triangles);
            var ceilingMesh = new Mesh { name = "Ceiling" };
            ceilingMesh.SetVertices(ceilingVertices);
            ceilingMesh.SetTriangles(triangles, 0);   // the floor order reversed: faces down
            ceilingMesh.RecalculateNormals();
            ceilingMesh.RecalculateBounds();
            _ceiling = new GameObject("Ceiling", typeof(MeshFilter), typeof(MeshRenderer));
            _ceiling.transform.SetParent(FloorRoot, false);
            _ceiling.GetComponent<MeshFilter>().sharedMesh = ceilingMesh;
            var ceilingMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            ceilingMaterial.color = new Color(0.97f, 0.96f, 0.93f);
            ceilingMaterial.SetFloat("_Smoothness", 0.1f);
            _ceiling.GetComponent<MeshRenderer>().sharedMaterial = LitFromBelow(ceilingMaterial);
            TwoSided(ceilingMaterial);
            _ceiling.SetActive(_camMode == CamMode.Walk);
            BuildGlass(pts, top);
        }

        // ---------------------------------------------------------------- the buttons at the side

        const float ToolW = 160f;      // width of the side bar, in the window's "virtual" pixels
        const float SideTop = 150f;
        const int SideItems = 9;

        Rect SideBarRect(float s) => new Rect((Screen.width / s - ToolW - 16f) * s, SideTop * s, ToolW * s, SideItems * 54f * s);

        static bool Tool(GUIStyle style, string text, bool active) =>
            GUILayout.Button((active ? "● " : "") + text, style, GUILayout.Height(48));

        // Everything that is not about typing wall numbers lives here, as separate buttons: the window, the projects
        // list, the 2D plan, the ways to look at the apartment, and the undo and redo arrows.
        void DrawSideBar(float s)
        {
            GUILayout.BeginArea(new Rect(Screen.width / s - ToolW - 16f, SideTop, ToolW, SideItems * 54f));

            if (Tool(_button2, "Вікно", _visible)) _visible = !_visible;

            if (Tool(_button2, "Проєкти", _visible && _page == Page.Projects))
            {
                _pending = () => { if (_plan2D) TogglePlan(); ShowProjects(); _visible = true; };
            }

            if (Tool(_button2, "Стіни", _visible && _page == Page.Editor && !_plan2D))
            {
                _pending = () => OpenWalls(false);
            }

            if (Tool(_button2, "2D план", _plan2D))
            {
                _pending = () => OpenWalls(!_plan2D);
            }

            if (Tool(_button2, "Огляд", !_plan2D && _camMode == CamMode.Overview)) _pending = () => SetMode(CamMode.Overview);
            if (Tool(_button2, "Режим бога", !_plan2D && _camMode == CamMode.God)) _pending = () => SetMode(CamMode.God);
            if (Tool(_button2, "Ходьба", !_plan2D && _camMode == CamMode.Walk))
            {
                _pending = RequestWalk;
            }

            GUI.enabled = _undo.Count > 0;
            if (Tool(_button2, "↶ Назад", false)) _pending = UndoAction;
            GUI.enabled = _redo.Count > 0;
            if (Tool(_button2, "Вперед ↷", false)) _pending = RedoAction;
            GUI.enabled = true;

            GUILayout.EndArea();
        }

        // "Стіни" opens the wall window, "2D план" switches the plan on or off; both need an open project.
        void OpenWalls(bool plan)
        {
            if (_cur < 0 || _cur >= _projects.Count)
            {
                _page = Page.Projects;
                _visible = true;
                Fail("Спочатку відкрий або створи проєкт.");
                return;
            }

            _page = Page.Editor;
            _visible = true;
            if (plan != _plan2D) TogglePlan();
        }

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
            bool negative = d1 < 0f || d2 < 0f || d3 < 0f;
            bool positive = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(negative && positive);
        }

        // Ear clipping for a counter-clockwise polygon.
        static List<int> Triangulate(List<Vector2> poly)
        {
            var indices = new List<int>();
            for (int i = 0; i < poly.Count; i++) indices.Add(i);
            var triangles = new List<int>();
            int guard = 0;
            while (indices.Count > 3 && guard++ < 2000)
            {
                bool clipped = false;
                for (int i = 0; i < indices.Count; i++)
                {
                    int i0 = indices[(i + indices.Count - 1) % indices.Count], i1 = indices[i], i2 = indices[(i + 1) % indices.Count];
                    Vector2 a = poly[i0], b = poly[i1], c = poly[i2];
                    if (Cross(b - a, c - b) <= 1e-6f) continue;   // reflex or flat corner
                    bool blocked = false;
                    foreach (int j in indices)
                    {
                        if (j == i0 || j == i1 || j == i2) continue;
                        if (InTriangle(poly[j], a, b, c)) { blocked = true; break; }
                    }

                    if (blocked) continue;
                    triangles.Add(i0);
                    triangles.Add(i1);
                    triangles.Add(i2);
                    indices.RemoveAt(i);
                    clipped = true;
                    break;
                }

                if (!clipped) break;
            }

            if (indices.Count == 3)
            {
                triangles.Add(indices[0]);
                triangles.Add(indices[1]);
                triangles.Add(indices[2]);
            }

            return triangles;
        }
    }
}
