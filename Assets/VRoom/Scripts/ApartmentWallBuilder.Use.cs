using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Using the furniture on foot, as in games: come up to a piece and the buttons of what can be done with it hang above it
    /// (<see cref="FurnitureUse"/>). The same list serves the computer (<c>EditorShell.Acts</c>) and the headset (<see cref="VrActs"/>).
    /// Nothing of it is saved in the project.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        enum Act { Sit, SitAtTable, Lie, Open, Water, Burner, Stand }

        const float Reach = 1.45f;      // from the eyes to the nearest side of a piece
        const float SitSeconds = 0.75f;

        // Where one sits or lies now.
        sealed class Seat
        {
            public GameObject piece;
            public Vector3 eye;
            public float yaw, pitch;
            public Vector3 place;       // of the piece then: when it is moved one gets up
        }

        struct Deed
        {
            public Act act;
            public GameObject piece;
            public string label, icon;
            public int door;            // which of the doors and drawers, or of the burners; -1 = the whole piece
        }

        readonly List<Deed> _acts = new List<Deed>();
        readonly Dictionary<string, FurnitureDoors.Cut> _cuts = new Dictionary<string, FurnitureDoors.Cut>();
        GameObject _actPiece;
        GameObject _mainPiece;          // F was pressed for it: until one looks elsewhere, F does the same part back
        Vector3 _mainLook;
        float _actNext;
        Seat _seat;
        float _seatTime;                // 0 = standing, 1 = in the seat
        bool _seatLeaving;
        bool _keyUse;                   // F is held: it repeats itself
        readonly List<GameObject> _used = new List<GameObject>();   // opened or running: tidied when the walk ends

        // ---------------------------------------------------------------- what the buttons show

        /// <summary>The buttons to show now; empty when there is nothing near.</summary>
        public int ActCount => _acts.Count;
        public string ActLabel(int i) => _acts[i].label;

        /// <summary>The sign on the button (<see cref="ActIcons"/>).</summary>
        public string ActIcon(int i) => _acts[i].icon;

        /// <summary>The one the key F does: what the person looks at.</summary>
        public int ActMain { get; private set; }

        /// <summary>Does the button lie on the front of a door or a drawer, or over a burner (<see cref="ActPoint"/>), not above the piece?</summary>
        public bool ActOnFront(int i) => _acts[i].door >= 0;

        /// <summary>Is it a button of a burner? It lies low over the hob.</summary>
        public bool ActOnHob(int i) => _acts[i].act == Act.Burner;

        /// <summary>The place of the button on a door or a drawer (it goes with it), or over a burner.</summary>
        public Vector3 ActPoint(int i)
        {
            var deed = _acts[i];
            if (deed.door < 0 || deed.piece == null || !_info.TryGetValue(deed.piece, out var info)) return ActAnchor;
            if (deed.act == Act.Burner)
            {
                var burner = UseOf(info).burners[deed.door];
                // beside the fire, not on it: behind a far burner, before a near one
                var place = FurnitureUse.At(info.Local, burner.u, burner.v, burner.d) + (burner.d < 0.5f ? new Vector3(0f, 0.12f, 0f) : new Vector3(0f, 0.01f, 0.155f));
                return deed.piece.transform.TransformPoint(place);
            }

            var doors = deed.piece.GetComponent<FurnitureDoors>();
            var at = doors != null ? doors.FrontOf(deed.door) : deed.piece.transform.TransformPoint(FurnitureDoors.FrontOf(UseOf(info), info.Local, deed.door));
            var cam = Camera.main;
            return cam != null ? Vector3.MoveTowards(at, cam.transform.position, 0.04f) : at;   // before the front, not in it
        }

        /// <summary>Changes with the list, so the buttons are made again only then.</summary>
        public string ActSignature { get; private set; } = "";

        /// <summary>The place the buttons hang at.</summary>
        public Vector3 ActAnchor { get; private set; }

        public bool Seated => _seat != null && !_seatLeaving;

        /// <summary>Where the eyes are when seated, and where they look.</summary>
        public Vector3 SeatEye => _seat != null ? _seat.eye : Vector3.zero;
        public float SeatYaw => _seat != null ? _seat.yaw : 0f;

        /// <summary>Changes every time a seat is taken.</summary>
        public int SeatNumber { get; private set; }

        public void DoAct(int i)
        {
            if (i < 0 || i >= _acts.Count) return;
            var piece = _acts[i].piece;
            if (_acts[i].act == Act.Stand) { StandUp(); return; }
            if (piece == null || !_info.TryGetValue(piece, out var info)) return;
            var use = UseOf(info);
            ActMain = i;
            _mainPiece = piece;
            if (Camera.main != null) _mainLook = Camera.main.transform.forward;
            switch (_acts[i].act)
            {
                case Act.Sit: SitOn(piece, info, use, null); break;
                case Act.SitAtTable: SitAtTable(piece, info); break;
                case Act.Lie: LieOn(piece, info, use); break;
                case Act.Open:
                    if (FurnitureDoors.Toggle(piece, use, info.Local, _cuts, info.Url, _acts[i].door) == null) Say("Цю модель відкрити не вийшло.", true);
                    else if (!_used.Contains(piece)) _used.Add(piece);
                    break;
                case Act.Water:
                    FurnitureWater.Toggle(piece, use, info.Local);
                    if (!_used.Contains(piece)) _used.Add(piece);
                    break;
                case Act.Burner:
                    FurnitureStove.Toggle(piece, use, info.Local, _acts[i].door);
                    if (!_used.Contains(piece)) _used.Add(piece);
                    break;
            }

            _actNext = 0f;
        }

        void Say(string text, bool error)
        {
            _error = error;
            _message = text;
            Version++;
        }

        static FurnitureUse UseOf(FurnitureInfo info) => info.Use ??= FurnitureUse.Of(info.Title, info.Local.size);

        // Called every frame after the walk.
        void UpdateUse()
        {
            bool walks = Ready && _camMode == CamMode.Walk && !_plan2D && LayerView != 2 && (VrMode || _walker != null);
            if (_seat != null && (!walks || _seat.piece == null || !_seat.piece.activeInHierarchy || (_seat.piece.transform.position - _seat.place).sqrMagnitude > 1e-4f)) LeaveSeatNow();
            if (!walks && _used.Count > 0)
            {
                foreach (var piece in _used) if (piece != null) Tidy(piece);   // from above everything is closed, dry and out
                _used.Clear();
            }

            if (!walks || _carry != null) { ClearActs(); return; }
            if (Time.unscaledTime < _actNext) return;
            _actNext = Time.unscaledTime + 0.1f;

            var cam = Camera.main;
            if (cam == null) { ClearActs(); return; }
            _actPiece = Nearest(cam.transform.position, cam.transform.forward);
            _acts.Clear();
            if (Seated) AddAct(Act.Stand, _seat.piece, "Встати", "stand");
            if (_actPiece != null && _info.TryGetValue(_actPiece, out var info))
            {
                AddActs(_actPiece, info);
                ActAnchor = AnchorOf(_actPiece, info, cam.transform.position);
            }

            if (_mainPiece != _actPiece || Vector3.Angle(_mainLook, cam.transform.forward) > 5f) _mainPiece = null;
            bool held = _mainPiece != null && !Seated && ActMain < _acts.Count;
            int main = held ? ActMain : 0;
            float least = float.MaxValue;
            for (int i = 0; i < _acts.Count && !Seated && !held; i++)
            {
                float angle = Vector3.Angle(cam.transform.forward, ActPoint(i) - cam.transform.position) - (i == ActMain ? 2f : 0f);
                if (angle < least - 0.01f) { least = angle; main = i; }
            }

            ActMain = main;

            string signature = "";
            foreach (var a in _acts) signature += (a.piece != null ? a.piece.GetHashCode() : 0) + a.label + a.door + "|";
            ActSignature = signature;
        }

        void ClearActs()
        {
            _acts.Clear();
            _actPiece = null;
            ActSignature = "";
        }

        void AddAct(Act act, GameObject piece, string label, string icon, int door = -1) =>
            _acts.Add(new Deed { act = act, piece = piece, label = label, icon = icon, door = door });

        void AddActs(GameObject piece, FurnitureInfo info)
        {
            var use = UseOf(info);
            if (!Seated)
            {
                if (use.seats != null || use.bed) AddAct(Act.Sit, piece, "Сісти", "sit");
                if (use.bed || use.bath) AddAct(Act.Lie, piece, "Лягти", use.bath ? "bath" : "lie");
                if (use.table) AddAct(Act.SitAtTable, piece, "Сісти за стіл", "table");
            }

            if (use.doors != null)
            {
                var doors = piece.GetComponent<FurnitureDoors>();
                for (int i = 0; i < use.doors.Length; i++)
                {
                    bool open = doors != null && doors.Opened(i);
                    if (use.doors[i].inside == FurnitureUse.Inside.Oven) AddAct(Act.Open, piece, open ? "Закрити духовку" : "Відкрити духовку", open ? "shutoven" : "oven", i);
                    else if (use.doors[i].hinge == FurnitureUse.Hinge.Drawer) AddAct(Act.Open, piece, open ? "Засунути шухляду" : "Висунути шухляду", open ? "push" : "pull", i);
                    else AddAct(Act.Open, piece, open ? "Закрити дверцята" : "Відкрити дверцята", open ? "close" : "open", i);
                }
            }

            if (use.burners != null) AddBurners(piece, use);
            if (use.tap.HasValue)
            {
                var water = piece.GetComponent<FurnitureWater>();
                bool runs = water != null && water.Runs;
                AddAct(Act.Water, piece, runs ? "Вимкнути воду" : "Увімкнути воду", runs ? "dry" : "water");
            }
        }

        void AddBurners(GameObject piece, FurnitureUse use)
        {
            var stove = piece.GetComponent<FurnitureStove>();
            for (int i = 0; i < use.burners.Length; i++)
            {
                bool on = stove != null && stove.Burns(i);
                if (use.burners[i].gas) AddAct(Act.Burner, piece, on ? "Погасити газ" : "Запалити газ", on ? "nofire" : "fire", i);
                else AddAct(Act.Burner, piece, on ? "Вимкнути конфорку" : "Увімкнути конфорку", on ? "cold" : "heat", i);
            }
        }

        // The piece one stands at and looks at.
        GameObject Nearest(Vector3 eye, Vector3 look)
        {
            var ahead = new Vector2(look.x, look.z);
            GameObject best = null;
            float bestScore = float.MaxValue;
            foreach (var piece in _furniture)
            {
                if (piece == null || !_info.TryGetValue(piece, out var info)) continue;
                var use = UseOf(info);
                if (!use.Any) continue;
                if (Seated && use.doors == null && !use.tap.HasValue && use.burners == null) continue;
                var t = piece.transform;
                var local = t.InverseTransformPoint(eye);
                var near = info.Local.ClosestPoint(local);
                float distance = new Vector2(local.x - near.x, local.z - near.z).magnitude;
                if (distance > Reach) continue;
                // the direction to the part of the piece that is nearest to where one looks
                Vector3 centre = t.TransformPoint(info.Local.center) - eye, side = t.TransformPoint(near) - eye;
                float angle = Mathf.Min(Flat(ahead, centre), distance > 0.05f ? Flat(ahead, side) : 180f);
                if (angle > 50f && distance > 0.05f) continue;
                // of two that are one above the other (a sink and a cabinet over it) it is the one at the height of the look
                float aim = Mathf.Min(Vector3.Angle(look, centre), Vector3.Angle(look, t.TransformPoint(info.Local.ClosestPoint(t.InverseTransformPoint(eye + look * centre.magnitude))) - eye));
                float score = distance + Mathf.Min(aim, 90f) / 30f - (piece == _actPiece ? 0.15f : 0f);   // the chosen one is not given up at once
                if (score >= bestScore) continue;
                var to = AnchorOf(piece, info, eye) - eye;
                if (IsHiddenByWall(new Ray(eye, to.normalized), to.magnitude)) continue;
                best = piece;
                bestScore = score;
            }

            return best;
        }

        static float Flat(Vector2 look, Vector3 to)
        {
            var way = new Vector2(to.x, to.z);
            return look.sqrMagnitude < 1e-4f || way.sqrMagnitude < 1e-4f ? 0f : Vector2.Angle(look, way);
        }

        // Above the piece; before a tall one, at the height of the eyes.
        static Vector3 AnchorOf(GameObject piece, FurnitureInfo info, Vector3 eye)
        {
            var t = piece.transform;
            var top = new Vector3(info.Local.center.x, info.Local.max.y + 0.16f, info.Local.center.z);
            var at = t.TransformPoint(top);
            if (at.y <= eye.y - 0.05f) return at;
            var local = t.InverseTransformPoint(eye);
            var near = info.Local.ClosestPoint(local);
            var front = t.TransformPoint(new Vector3(Mathf.Lerp(near.x, info.Local.center.x, 0.6f), near.y, near.z));
            front.y = Mathf.Min(at.y, eye.y - 0.05f);
            return Vector3.MoveTowards(front, new Vector3(eye.x, front.y, eye.z), 0.06f);
        }

        // ---------------------------------------------------------------- sitting and lying

        float SitEyes => PersonHeightCm * 0.0044f;   // from the seat to the eyes

        void SitOn(GameObject piece, FurnitureInfo info, FurnitureUse use, Vector3? towards)
        {
            var t = piece.transform;
            var eye = Camera.main.transform.position;
            var local = t.InverseTransformPoint(eye);
            Vector3 seat;
            float yaw = t.eulerAngles.y;
            if (use.bed)
            {
                // on the side of the bed that is nearest, with the back to it
                var b = info.Local;
                float left = Mathf.Abs(local.x - b.max.x), right = Mathf.Abs(local.x - b.min.x), foot = Mathf.Abs(local.z - b.max.z);
                if (local.z > b.max.z - 0.2f && foot <= Mathf.Max(left, right) && local.x > b.min.x && local.x < b.max.x) seat = new Vector3(Mathf.Clamp(local.x, b.min.x + 0.4f, b.max.x - 0.4f), 0f, b.max.z - 0.22f);
                else
                {
                    bool plus = left < right;
                    seat = new Vector3(plus ? b.max.x - 0.28f : b.min.x + 0.28f, 0f, Mathf.Clamp(local.z, Mathf.Lerp(b.min.z, b.max.z, 0.35f), Mathf.Lerp(b.min.z, b.max.z, 0.8f)));
                    yaw += plus ? 90f : -90f;
                }
            }
            else
            {
                float best = float.MaxValue;
                seat = info.Local.center;
                foreach (float u in use.seats)
                {
                    var at = FurnitureUse.At(info.Local, u, 0f, use.seatDepth);
                    float d = Mathf.Abs(at.x - local.x);
                    if (d < best) { best = d; seat = at; }
                }
            }

            // a cushion that leans on the back of the seat is not what one sits on
            float height = FurnitureUse.Below(piece, new Vector3(seat.x, Mathf.Min(info.Local.max.y, 0.75f), seat.z)) ?? 0.45f;
            var place = t.TransformPoint(new Vector3(seat.x, Mathf.Clamp(height, 0.3f, 0.75f) + SitEyes, seat.z));
            if (towards.HasValue)
            {
                var way = towards.Value - place;
                if (new Vector2(way.x, way.z).sqrMagnitude > 0.01f) yaw = Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;
            }

            Take(piece, place, yaw, towards.HasValue ? 14f : 4f);
        }

        void SitAtTable(GameObject table, FurnitureInfo info)
        {
            // the free chair at the table that is nearest to the person
            var eye = Camera.main.transform.position;
            GameObject chair = null;
            float best = float.MaxValue;
            foreach (var piece in _furniture)
            {
                if (piece == null || piece == table || !_info.TryGetValue(piece, out var other) || UseOf(other).seats == null) continue;
                var middle = piece.transform.TransformPoint(other.Local.center);
                var local = table.transform.InverseTransformPoint(middle);
                var near = info.Local.ClosestPoint(local);
                if (new Vector2(local.x - near.x, local.z - near.z).magnitude > 0.85f || Mathf.Abs(piece.transform.position.y - table.transform.position.y) > 0.3f) continue;
                float d = Vector2.Distance(new Vector2(middle.x, middle.z), new Vector2(eye.x, eye.z));
                if (d >= best) continue;
                // a chair of the next room may be as near, behind the wall
                var edge = table.transform.TransformPoint(near);
                var way = middle - new Vector3(edge.x, middle.y, edge.z);
                if (way.magnitude > 0.01f && IsHiddenByWall(new Ray(middle - way, way.normalized), way.magnitude)) continue;
                best = d;
                chair = piece;
            }

            if (chair == null) { Say("Біля цього столу немає стільця. Поставте його поруч — і можна буде сісти.", true); return; }
            SitOn(chair, _info[chair], UseOf(_info[chair]), table.transform.TransformPoint(info.Local.center));
        }

        void LieOn(GameObject piece, FurnitureInfo info, FurnitureUse use)
        {
            var t = piece.transform;
            var b = info.Local;
            var local = t.InverseTransformPoint(Camera.main.transform.position);
            if (use.bath)
            {
                // the head is at the end without the tap, the feet are under it
                bool wide = b.size.x >= b.size.z;
                float end = use.tap.HasValue && use.tap.Value.x < 0.5f ? 0.80f : 0.20f;
                var head = wide ? FurnitureUse.At(b, end, 0f, 0.5f) : FurnitureUse.At(b, 0.5f, 0f, 0.2f);
                float bottom = FurnitureUse.Below(piece, new Vector3(b.center.x, b.max.y, b.center.z)) ?? 0.15f;
                var feet = new Vector3(b.center.x * 2f - head.x, 0f, b.center.z * 2f - head.z);
                var way = t.TransformVector(feet - new Vector3(head.x, 0f, head.z));
                Take(piece, t.TransformPoint(new Vector3(head.x, Mathf.Max(bottom + 0.42f, 0.55f), head.z)), Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg, 6f);
                return;
            }

            float u = b.size.x < 1.3f ? 0.5f : local.x > b.center.x ? 0.28f : 0.72f;
            var pillow = FurnitureUse.At(b, u, 0f, 0.19f);
            float top = FurnitureUse.Below(piece, new Vector3(pillow.x, 1.2f, pillow.z)) ?? 0.55f;
            Take(piece, t.TransformPoint(new Vector3(pillow.x, Mathf.Clamp(top, 0.3f, 1f) + 0.16f, pillow.z)), t.eulerAngles.y, -18f);
        }

        void Take(GameObject piece, Vector3 eye, float yaw, float pitch)
        {
            _seat = new Seat { piece = piece, eye = eye, yaw = yaw, pitch = pitch, place = piece.transform.position };
            _seatLeaving = false;
            _seatTime = 0f;
            SeatNumber++;
            _keyForward = _keyBack = _keyLeft = _keyRight = false;
            _walkSpeed = _walkGain = Vector3.zero;
            _walkYaw = _seenYaw + Mathf.DeltaAngle(_seenYaw, yaw);   // the short way round
            _walkPitch = pitch;
            if (!VrMode) Say("Рухайте мишкою, щоб роздивитися. Встати — кнопка «Встати» або W A S D.", false);
        }

        /// <summary>Gets up: back to the place one came from.</summary>
        public void StandUp()
        {
            if (_seat == null || _seatLeaving) return;
            _actNext = 0f;
            if (VrMode) { _seat = null; return; }
            _seatLeaving = true;
            Say("Ходьба: W A S D, Shift — біг. Кнопка над меблями або F — скористатися ними.", false);
            if (_walkPitch < -10f) _walkPitch = 0f;
        }

        void LeaveSeatNow()
        {
            _seat = null;
            _seatLeaving = false;
            _seatTime = 0f;
            _actNext = 0f;
        }

        // The walk while one sits: any step gets up. True when there is a seat.
        bool SeatWalk()
        {
            if (_seat == null) return false;
            if (!_seatLeaving && _seatTime >= 1f && (_keyForward || _keyBack || _keyLeft || _keyRight)) StandUp();
            _seatTime = Mathf.MoveTowards(_seatTime, _seatLeaving ? 0f : 1f, Time.deltaTime / SitSeconds);
            if (_seatLeaving && _seatTime <= 0f) LeaveSeatNow();
            return true;
        }

        // The eyes on the way between the feet and the seat.
        Vector3 SeatedEyes(Vector3 standing) => _seat == null ? standing : Vector3.Lerp(standing, _seat.eye, Mathf.SmoothStep(0f, 1f, _seatTime));

        // A piece that is picked up is closed, dry and cold again.
        static void Tidy(GameObject piece)
        {
            var doors = piece.GetComponent<FurnitureDoors>();
            if (doors != null) doors.ShutNow();
            var water = piece.GetComponent<FurnitureWater>();
            if (water != null) water.StopNow();
            var stove = piece.GetComponent<FurnitureStove>();
            if (stove != null) stove.StopNow();
        }

        void DestroyCuts()
        {
            foreach (var cut in _cuts.Values)
            {
                Destroy(cut.body);
                Destroy(cut.inside);
                foreach (var material in cut.materials) Destroy(material);
                foreach (var mesh in cut.doors) Destroy(mesh);
                foreach (var mesh in cut.boxes) Destroy(mesh);
            }

            _cuts.Clear();
        }
    }
}
