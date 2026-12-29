using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The VR version (Meta Quest 3): no windows, no mouse, no project files. The headset shows either the ready
    /// apartment 3A or one of the account's projects downloaded from the cloud (<see cref="VrOpenProject"/>), and the
    /// player walks through it; the walls stop the body like in the walking mode of the editor.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        /// <summary>True in the VR build: no IMGUI, no camera framing, no project files.</summary>
        public bool VrMode { get; set; }

        /// <summary>Where the player starts (the hall, by the entrance).</summary>
        public Vector3 VrSpawn { get; private set; }

        /// <summary>Builds the ready apartment 3A from its plan.</summary>
        public void VrOpenDemo()
        {
            _vrCloud = false;
            ClearFurnitureTools();
            _projects.Clear();
            _projects.Add(new Project { name = "Квартира 3А" });
            _camMode = CamMode.Walk;   // the ceiling and the glass above the parapets are shown; no walker is made, the headset moves the camera
            OpenProject(0, false);     // clears what the previous project left (furniture, networks)
            LoadPlanLayout();
            _undo.Clear();
            _redo.Clear();
            VrSpawn = FindSpawn(new Vector2(8.2f, 1.4f));
        }

        /// <summary>
        /// Builds a project saved by the editor on the computer (<see cref="CloudRoom.json"/>). False when the text is not
        /// a project or has no walls. <paramref name="stay"/>: it is the project that is open, changed elsewhere; the player keeps the floor.
        /// </summary>
        public bool VrOpenProject(string json, bool stay = false)
        {
            Project project;
            try { project = JsonUtility.FromJson<Project>(json); }
            catch { return false; }
            if (project == null || project.walls == null || project.walls.Count == 0) return false;

            _vrCloud = true;
            ClearFurnitureTools();
            if (stay && Ready) { StoreOpenProject(); KeepUpper(project, _projects[_cur]); }
            _projects.Clear();
            _projects.Add(project);
            _camMode = CamMode.Walk;
            _stayOnFloor = stay;
            int part = _stairPart;
            try { OpenProject(0, false); }
            finally { _stayOnFloor = false; }
            if (stay && _hasUpper) _stairPart = part;
            var pts = Points();
            var middle = Vector2.zero;
            int n = _closed && pts.Count > 1 ? pts.Count - 1 : pts.Count;
            for (int i = 0; i < n; i++) middle += pts[i];
            VrSpawn = FindSpawn(n > 0 ? middle / n : Vector2.zero);
            return true;
        }

        // The hall of the plan, else its first room, else the given point.
        Vector3 FindSpawn(Vector2 fallback)
        {
            var spawn = fallback;
            if (_rooms.Count > 0) spawn = _rooms[0].point;
            int room = 0;
            for (int i = 0; i < _rooms.Count; i++) if (KindOfRoom(_rooms[i].name) == RoomKind.Hall) { spawn = _rooms[i].point; room = i; break; }
            if (_rooms.Count > 0 && _gState != null) spawn = OffStairs(spawn, room);
            return new Vector3(spawn.x, 0f, spawn.y);
        }

        // ---------------------------------------------------------------- furniture in the headset (the same rules as on the computer)

        // Before another project is built: the changes of this one go to the account, nothing stays in the hand.
        void ClearFurnitureTools()
        {
            foreach (var job in _cloudJobs.Values) job.due = 0f;
            UiEndDoorPick();
            if (_carry != null) EndCarry(false);
            _selFurniture = null;
            _hoverFurniture = null;
        }

        /// <summary>The last message of the furniture tools ("Сюди не можна: тут стіна.").</summary>
        public string VrMessage => _message;
        public bool VrMessageIsError => _error;

        /// <summary>A model is downloading, or a piece follows the ray to be put down.</summary>
        public bool VrLoading => _loadingModel;
        public bool VrCarrying => _carry != null;
        public bool VrCarryingNew => _carry != null && !_carryExisting;
        public bool VrHasSelection => _selFurniture != null && _carry == null;
        public string VrSelectedName => _carry != null && _info.TryGetValue(_carry, out var info) ? info.Title : SelectedFurnitureName;

        /// <summary>Downloads a catalog model; it then follows the ray until <see cref="VrPress"/> puts it down.</summary>
        public void VrPlace(string title, string url) => PlaceModel(title, url);

        /// <summary>
        /// Every frame: the carried piece follows the ray over the floor (grid, flush to a wall like on the computer), or the
        /// piece under the ray is highlighted. A null ray (it points at the panel) leaves the piece where it is.
        /// </summary>
        public void VrPoint(Ray? pointer)
        {
            if (!Ready) return;
            if (_doorPick != null) TryDoor(pointer.HasValue ? DoorAtRay(pointer.Value, true) : null);
            else if (_carry != null)
            {
                if (pointer.HasValue && pointer.Value.direction.y < -1e-4f)
                {
                    var ray = pointer.Value;
                    float lift = Mathf.Min(_carryY, ray.origin.y - 0.1f);
                    var hit = ray.origin + ray.direction * ((lift - ray.origin.y) / ray.direction.y);
                    var p = SnapPoint(new Vector2(hit.x, hit.z));
                    if (!_carryManualTurn && WallSnap(_carry, p, out var snapped, out var snapYaw)) { p = snapped; _carryTurn = snapYaw; }
                    _carry.transform.position = new Vector3(p.x, _carryY, p.y);
                }
                else
                {
                    var keep = _carry.transform.position;
                    _carry.transform.position = new Vector3(keep.x, _carryY, keep.z);
                }

                _carry.transform.rotation = Quaternion.Euler(0f, _carryTurn, 0f);
                _carryValid = CanStand(_carry, out _);
                if (_carryValid) { _carryLastValid = _carry.transform.position; _carryHasValid = true; }
                else if (_carryHasValid && SlideAlongWalls()) _carryValid = true;
            }
            else
            {
                _hoverFurniture = pointer.HasValue ? PickFurniture(pointer.Value) : null;
            }

            RefreshFrames();
        }

        /// <summary>
        /// The trigger (or a pinch) with the ray on the scene: puts the carried piece down, or selects the piece under the ray.
        /// False when the press was not about furniture (the ray points at the floor and nothing is selected).
        /// </summary>
        public bool VrPress(Ray pointer)
        {
            if (!Ready) return false;
            if (_doorPick != null)
            {
                var door = DoorAtRay(pointer, true);
                if (door != null) HangDoor(door);
                return door != null;
            }

            if (_carry != null)
            {
                if (!_carryValid)
                {
                    CanStand(_carry, out var reason);
                    Fail("Сюди не можна: " + reason);
                }
                else if (_carryExisting)
                {
                    if (_carryBefore != null) PushSnapshot(_carryBefore);
                    var moved = _carry;
                    _carry = null;
                    _selFurniture = moved;
                    Save();
                    _error = false;
                    _message = "Переміщено.";
                }
                else
                {
                    var placed = _carry;
                    PushUndo();
                    AddPiece(placed);
                    _carry = null;
                    _selFurniture = placed;
                    Save();
                    _error = false;
                    _message = "«" + _info[placed].Title + "» поставлено.";
                }

                Version++;
                RefreshFrames();
                return true;
            }

            var picked = PickFurniture(pointer);
            if (picked != null) { SelectFurniture(picked); RefreshFrames(); return true; }
            if (_selFurniture != null) { SelectFurniture(null); RefreshFrames(); return true; }
            return false;
        }

        /// <summary>Picks the selected piece up: it follows the ray until the next press.</summary>
        public void VrMoveSelected()
        {
            if (_selFurniture == null || _carry != null) return;
            BeginCarry(_selFurniture, true);
            _carryManualTurn = true;   // it keeps its angle instead of turning to the nearest wall
        }

        /// <summary>Turns the carried or selected piece (positive: to the right).</summary>
        public void VrRotate(float degrees)
        {
            if (_carry != null) _carryManualTurn = true;
            UiRotateFurniture(degrees);
            RefreshFrames();
        }

        /// <summary>Lifts or lowers the carried or selected piece by this many metres (0 to 2.5 m above the floor).</summary>
        public void VrLift(float metres)
        {
            UiLiftFurniture(metres);
            if (_carry != null)
            {
                var p = _carry.transform.position;
                _carry.transform.position = new Vector3(p.x, _carryY, p.z);
            }
            RefreshFrames();
        }

        /// <summary>Removes the selected piece (or the carried one; a new one from the catalog is just dropped).</summary>
        public void VrDelete()
        {
            if (_carry != null) { if (_carryExisting) DeleteFurniture(_carry); else EndCarry(false); }
            else if (_selFurniture != null) DeleteFurniture(_selFurniture);
            RefreshFrames();
        }

        /// <summary>Puts the carried piece back (a new one is dropped) and clears the selection.</summary>
        public void VrCancel()
        {
            UiEndDoorPick();
            CancelPlacing();
            if (_carry != null) EndCarry(false);
            _selFurniture = null;
            _hoverFurniture = null;
            RefreshFrames();
        }

        /// <summary>Keeps a body at this point of the floor out of the walls.</summary>
        public Vector2 VrResolve(Vector2 position) => ResolveWalls(position);

        /// <summary>
        /// A step of the player from one place to another: like <see cref="VrResolve"/>, and the stairs carry them up and down (halfway
        /// the other floor becomes the one at zero height). Gives the place, with the height of the floor or the step under the feet in y.
        /// </summary>
        public Vector3 VrWalk(Vector2 from, Vector2 to)
        {
            var p = WalkTo(from, to, out float y);
            return new Vector3(p.x, y, p.y);
        }

        public bool VrOnStairs => _stairPart >= 0;

        /// <summary>The player was put somewhere on the floor (not on the stairs).</summary>
        public void VrLeaveStairs() => _stairPart = -1;

        /// <summary>Where a ray meets the stairs: a press there takes the player to the other floor.</summary>
        public bool VrStairsHit(Ray ray, float reach, out Vector3 at) => StairsHit(ray, reach, out at);

        /// <summary>Goes to the other floor and gives the place in front of the stairs there.</summary>
        public Vector3 VrTakeStairs()
        {
            var plan = ThePlan();
            _stairPart = -1;
            SwitchFloor();
            var (a, b) = _floorIndex == 1 ? plan.exit : plan.entry;
            var p = ResolveWalls(plan.World((a + b) * 0.5f));
            return new Vector3(p.x, 0f, p.y);
        }

        /// <summary>
        /// Inside the outer contour of the apartment (the player may not leave it: not through the front door, not by
        /// walking in the real room). True while there is no closed contour.
        /// </summary>
        public bool VrInside(Vector2 position) => !_closed || Inside(position, Points());

        /// <summary>Switches between the plain apartment and the technical networks laid out by the program.</summary>
        public bool VrToggleNetworks()
        {
            bool on = LayerView != 1;
            if (on) { SetLayerView(1); if (!AutoInfraOn || _infra.Count == 0) AutoInfrastructure(); }   // what is laid already (and moved by hand) stays
            else SetLayerView(0);
            return on;
        }
    }
}
