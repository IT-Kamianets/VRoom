using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The second floor. Both floors have everything of their own: walls, rooms, doors and windows, furniture, networks, coverings
    /// and the history of changes. The floor that is worked on always lies at height 0, so every tool works on it as if it were
    /// the only one; the other floor is put aside (<see cref="FloorWork"/>), above or below it, and the two change places when
    /// the person goes to the other floor. Nothing is built again for that, so it happens at once.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        const float Slab = 0.3f;   // the thickness of the floor between the storeys

        // Everything one floor is made of, while the other floor is worked on.
        sealed class FloorWork
        {
            public List<Wall> walls = new List<Wall>();
            public bool closed;
            public Vector2 origin;
            public float h0;
            public List<Inner> inner = new List<Inner>();
            public List<RoomLabel> labels = new List<RoomLabel>();
            public List<Room> rooms = new List<Room>();

            public Vector2 gLo;
            public float gCell;
            public int gNx, gNy;
            public int[] gState, gFillRoom;

            public List<InfraItem> infra = new List<InfraItem>();
            public int infraMode, infraNextId = 1;
            public string infraSig = "", infraReport = "";
            public bool infraManual, repairInfra, infraPrepared;
            public RoomKind[] kinds;
            public List<InfraSpot>[] spots;
            public List<InfraDoor> doors;
            public List<(int door, int room)>[] adjacent;
            public List<(int item, int net, string text)> infraWarn = new List<(int item, int net, string text)>();

            public List<WallFinish> finWalls = new List<WallFinish>();
            public List<RoomFinish> finRooms = new List<RoomFinish>();
            public string finFloor = "", finWall = "", finCeiling = "";
            public int finTurn = 1;
            public float finTop = 2.7f;

            public List<Snapshot> undo = new List<Snapshot>(), redo = new List<Snapshot>();
            public FurnitureSet set = new FurnitureSet();

            public GameObject wall, innerObject, floor, ceiling, glass, fitGlass, fitWood, doorsRoot, networksRoot, finishRoot, finishCeilingRoot;
            public List<DoorSpec> doorSpecs = new List<DoorSpec>();
            public List<DoorObj> doorObjs = new List<DoorObj>();
            public GameObject[] networkGroups = new GameObject[5];
            public Material[] networkMaterials = new Material[5];
            public List<Renderer> hotRenderers = new List<Renderer>(), runRenderers = new List<Renderer>();

            public string holeSig = "";
        }

        readonly FloorWork _other = new FloorWork();
        int _floorIndex;          // the floor that is worked on: 0 = the first, 1 = the second
        bool _hasUpper;
        Stairs _stairs;           // the way from the first floor to the second, null without a second floor
        bool _quiet;              // the other floor is being drawn again: nothing is saved and the camera stays
        bool _stayOnFloor;        // the open project is read again (it was changed elsewhere): the person stays on the floor they are on
        bool _keepView;           // a change that must not move the camera
        bool _floorsStale;        // a corner was dragged: the slab and the stairs follow when it is released
        string _holeSig = "";     // the stairwell this floor was built with

        // The parent of everything that belongs to the floor that is worked on.
        Transform FloorRoot
        {
            get
            {
                if (_set.root == null) _set.root = MakeFloorRoot("Floor 1");
                return _set.root;
            }
        }

        Transform OtherRoot
        {
            get
            {
                if (_other.set.root == null) _other.set.root = MakeFloorRoot("Floor 2");
                return _other.set.root;
            }
        }

        Transform MakeFloorRoot(string name)
        {
            var root = new GameObject(name).transform;
            root.SetParent(transform, false);
            return root;
        }

        Transform LowerRoot => _floorIndex == 0 ? FloorRoot : OtherRoot;
        Transform UpperRoot => _floorIndex == 0 ? OtherRoot : FloorRoot;
        List<Wall> LowerWalls => _floorIndex == 0 ? _walls : _other.walls;

        /// <summary>The top of the ceiling of the first floor.</summary>
        float LowerTop
        {
            get
            {
                float top = 0f;
                foreach (var w in LowerWalls) top = Mathf.Max(top, w.height);
                return top < 1f ? InnerHeight : top;
            }
        }

        /// <summary>How high the second floor lies above the first one.</summary>
        float FloorHeight => LowerTop + Slab;

        // The record of the floor that is worked on in the saved project.
        Level SavedLevel
        {
            get
            {
                var project = _projects[_cur];
                if (_floorIndex == 0) return project;
                return project.upper ??= new Level();
            }
        }

        // ---------------------------------------------------------------- changing places

        static void Swap<T>(ref T a, ref T b) { var c = a; a = b; b = c; }

        // The two floors change places; what is seen and what the camera looks at is up to the caller.
        void Exchange()
        {
            var o = _other;
            var mine = FloorRoot;   // both exist before they change places
            var its = OtherRoot;
            Swap(ref _walls, ref o.walls); Swap(ref _closed, ref o.closed); Swap(ref _origin, ref o.origin); Swap(ref _h0, ref o.h0);
            Swap(ref _inner, ref o.inner); Swap(ref _roomLabels, ref o.labels); Swap(ref _rooms, ref o.rooms);
            Swap(ref _gLo, ref o.gLo); Swap(ref _gCell, ref o.gCell); Swap(ref _gNx, ref o.gNx); Swap(ref _gNy, ref o.gNy);
            Swap(ref _gState, ref o.gState); Swap(ref _gFillRoom, ref o.gFillRoom);
            Swap(ref _infra, ref o.infra); Swap(ref _infraMode, ref o.infraMode); Swap(ref _infraNextId, ref o.infraNextId);
            Swap(ref _infraSig, ref o.infraSig); Swap(ref _infraReport, ref o.infraReport); Swap(ref _infraManual, ref o.infraManual);
            Swap(ref _repairInfra, ref o.repairInfra); Swap(ref _infraPrepared, ref o.infraPrepared);
            Swap(ref _iKind, ref o.kinds); Swap(ref _iSpots, ref o.spots); Swap(ref _iDoors, ref o.doors); Swap(ref _iAdj, ref o.adjacent);
            Swap(ref _infraWarn, ref o.infraWarn);
            Swap(ref _finWalls, ref o.finWalls); Swap(ref _finRooms, ref o.finRooms); Swap(ref _finFloor, ref o.finFloor);
            Swap(ref _finWall, ref o.finWall); Swap(ref _finCeiling, ref o.finCeiling); Swap(ref _finTurn, ref o.finTurn); Swap(ref _finTop, ref o.finTop);
            Swap(ref _undo, ref o.undo); Swap(ref _redo, ref o.redo); Swap(ref _set, ref o.set);
            Swap(ref _wall, ref o.wall); Swap(ref _innerObject, ref o.innerObject); Swap(ref _floor, ref o.floor); Swap(ref _ceiling, ref o.ceiling);
            Swap(ref _glass, ref o.glass); Swap(ref _fitGlassObject, ref o.fitGlass); Swap(ref _fitWoodObject, ref o.fitWood); Swap(ref _doorsRoot, ref o.doorsRoot);
            Swap(ref _networksRoot, ref o.networksRoot); Swap(ref _finishRoot, ref o.finishRoot); Swap(ref _finishCeilingRoot, ref o.finishCeilingRoot);
            Swap(ref _doorSpecs, ref o.doorSpecs); Swap(ref _doorObjs, ref o.doorObjs);
            Swap(ref _networkGroups, ref o.networkGroups); Swap(ref _networkMaterials, ref o.networkMaterials);
            Swap(ref _hotRenderers, ref o.hotRenderers); Swap(ref _runRenderers, ref o.runRenderers);
            Swap(ref _holeSig, ref o.holeSig);
            _floorIndex = 1 - _floorIndex;
            PlaceFloors();
        }

        // Something to do on the other floor with the usual tools; this floor is back on the table afterwards.
        void OnOtherFloor(Action work)
        {
            Exchange();
            try { work(); }
            finally { Exchange(); }
        }

        void OnFloor(int floor, Action work)
        {
            if (floor == _floorIndex) work();
            else OnOtherFloor(work);
        }

        // The floor that is worked on lies at 0, the other one above or below it, and the ground under the first one.
        void PlaceFloors()
        {
            float h = FloorHeight;
            FloorRoot.localPosition = Vector3.zero;
            OtherRoot.localPosition = new Vector3(0f, _floorIndex == 0 ? h : -h, 0f);
            PlaceStairs();
            if (_ground != null) _ground.position = new Vector3(0f, (_floorIndex == 0 ? 0f : -h) - 0.02f, 0f);
        }

        // Called at the end of every rebuild of a floor.
        void FloorsRebuilt()
        {
            _holeSig = HoleSignature();
            if (_quiet) return;
            PlaceFloors();
            _floorsStale = Dragging;
            if (Dragging) return;
            if (_hasUpper && _other.holeSig != _holeSig) RebuildOther();   // the stairwell goes through both floors
            BuildStairs();
            ShowOther();
        }

        // Draws the other floor again as it looks in the simple view.
        void RebuildOther() => Plainly(() => OnOtherFloor(() => { Rebuild(); InfraSync(); }));

        // Without the marks of the page that is open: the other floor is only looked at.
        void Plainly(Action work)
        {
            bool quiet = _quiet, page = _finishPage, points = _wallPoints, edit = _wallEdit;
            int view = LayerView;
            _quiet = true;
            _finishPage = _wallPoints = _wallEdit = false;
            LayerView = 0;
            try { work(); }
            finally
            {
                _quiet = quiet;
                _finishPage = page;
                _wallPoints = points;
                _wallEdit = edit;
                LayerView = view;
            }
        }

        bool _wholeHouse;   // both floors are looked at together

        // What is seen of the other floor. From above only the chosen floor is there, with the stairs, so nothing hides it and nothing
        // distracts; the whole house shows both, and inside (on foot, in the headset) both are there too.
        void ShowOther()
        {
            if (_quiet) return;
            bool inside = _camMode == CamMode.Walk && !_plan2D;
            bool show = _hasUpper && LayerView == 0 && !_plan2D && (inside || (_wholeHouse && _floorIndex == 1));
            FloorRoot.gameObject.SetActive(true);
            OtherRoot.gameObject.SetActive(show);
            if (_ceiling != null) _ceiling.SetActive(inside);
            if (_glass != null) _glass.SetActive(inside);
            if (_other.ceiling != null) _other.ceiling.SetActive(inside || _floorIndex == 1);
            if (_other.glass != null) _other.glass.SetActive(inside);
            if (_slabObject != null) _slabObject.SetActive(LayerView == 0);
            if (_railObject != null) _railObject.SetActive(LayerView != 2);
            PlaceStairs();
            bool alone = _floorIndex == 1 && !show && _upperGround != null;
            if (_upperGround != null) _upperGround.SetActive(alone);
            if (_ground != null) _ground.gameObject.SetActive(!alone);
            if (_stairsObject != null) _stairsObject.SetActive(LayerView != 2 && !(_stairsMoving && _stairsGhost != null));
        }

        // The stairs belong to both floors: they stand where the first one is, even when it is not shown.
        void PlaceStairs()
        {
            if (_stairsObject != null) _stairsObject.transform.localPosition = LowerRoot.localPosition;
        }

        // Ends whatever was begun on this floor: typing, carrying, dragging, choosing.
        void LeaveFloor()
        {
            CommitRoomEdit();
            _editKind = 0;
            if (_infraPending != null) InfKeep();
            _infraSel = -1;
            _infraAdding = null;
            _infraBackup = null;
            _infraDrag = false;
            _infraVariantOpen = false;
            _pendingRevert = null;
            UiEndDoorPick();
            if (_placingModel) { CancelPlacing(); _message = ""; }
            if (_carry != null) EndCarry(false);
            _selFurniture = _hoverFurniture = _pressPiece = null;
            _menuOpen = false;
            RefreshFrames();
            _selected = _selInner = -1;
            _dragCorner = _dragInnerIndex = -1;
            _selOp = false;
            _drawStart = null;
            _guide = false;
            _doorPress = null;
            FinishWallSet = false;
            FinishSetRoomQuiet(-1);
        }

        // Goes to the other floor. The camera and the walker are up to the caller.
        void SwitchFloor()
        {
            LeaveFloor();
            if (LayerView != 0 || _finishPage || _wallPoints)
            {
                bool page = _finishPage;
                Plainly(() => { if (page) DestroyFinishes(); ApplyLayerView(); });
            }

            Exchange();
            if (_finishPage) DestroyFinishes();
            ApplyLayerView();
            if (VrMode && LayerView == 1 && (!AutoInfraOn || _infra.Count == 0)) AutoInfrastructure();
            Version++;
        }

        // A version that knows one floor only (an older app in the headset) saves the project without the second one: it is kept.
        static void KeepUpper(Project newer, Project mine)
        {
            if (newer.floors > 0 || newer.hasUpper || mine == null || !mine.hasUpper) return;
            newer.hasUpper = true;
            newer.upper = mine.upper;
            newer.stairs = mine.stairs;
        }

        // ---------------------------------------------------------------- the second floor itself

        // The second floor starts as a copy of the outline with its windows; the rooms, doors and everything else are made on it.
        void MakeUpper()
        {
            var level = new Level { closed = true, ox = _origin.x, oz = _origin.y, h0 = _h0, infraMode = 1 };
            foreach (var w in _walls)
            {
                var copy = w;
                copy.openings = w.openings == null ? null : Array.FindAll(w.openings, o => o.window);
                level.walls.Add(copy);
            }

            _hasUpper = true;
            OnOtherFloor(() => LoadLevel(level));
            _other.holeSig = "-";   // to be built
        }

        // Takes the second floor away with everything on it.
        void DropUpper()
        {
            if (!_hasUpper) return;
            _hasUpper = false;
            _stairs = null;
            _stairPart = -1;
            _stairsCard = false;
            OnOtherFloor(() => LoadLevel(new Level()));
            RebuildOther();
            BuildStairs();
        }

        // ---------------------------------------------------------------- the public face

        public bool HasSecondFloor => _hasUpper;

        /// <summary>The floor that is worked on: 0 = the first, 1 = the second.</summary>
        public int FloorIndex => _floorIndex;

        /// <summary>Both floors are shown together, one on the other.</summary>
        public bool WholeHouse => _hasUpper && _wholeHouse && !_plan2D && _camMode != CamMode.Walk && LayerView == 0;

        /// <summary>Shows the first (0) or the second (1) floor alone, from above or on the plan; from a walk one comes out to look from above.</summary>
        public void UiGoToFloor(int floor)
        {
            if (!Ready || !_hasUpper) return;
            if (!GoToFloor(floor)) return;
            _wholeHouse = false;
            LookFromAbove();
            _error = false;
            _message = floor == 1 ? "2 поверх. Видно тільки його; усе працює так само, як на першому." : "1 поверх. Видно тільки його і сходи нагору.";
            Version++;
        }

        /// <summary>Shows the whole house: the second floor on the first one.</summary>
        public void UiWholeHouse()
        {
            if (!Ready || !_hasUpper || !GoToFloor(1)) return;
            _wholeHouse = true;
            if (_plan2D) SetPlan(false);
            LookFromAbove();
            _error = false;
            _message = "Увесь будинок. Меблі й стіни зараз змінюються на 2 поверсі.";
            Version++;
        }

        bool GoToFloor(int floor)
        {
            if (floor == _floorIndex) return true;
            if (RemoteStatus == "working") { Fail("Зачекайте: помічник саме ставить меблі."); Version++; return false; }
            StairsCancel();
            _stairPart = -1;
            SwitchFloor();
            if (_plan2D && _walls.Count > 0) FramePlan(Points());
            return true;
        }

        void LookFromAbove()
        {
            if (!_plan2D && _camMode != CamMode.God && !VrMode) SetMode(CamMode.God);
            else ShowOther();
        }

        /// <summary>Removes the second floor with the stairs; one undo on the first floor brings them back.</summary>
        public void UiRemoveUpper()
        {
            if (!_hasUpper) return;
            StairsCancel();
            if (_floorIndex != 0) SwitchFloor();
            PushUndo();
            DropUpper();
            _keepView = true;
            try { Rebuild(); }
            finally { _keepView = false; }
            _error = false;
            _message = "2 поверх і сходи прибрано. Повернути — стрілкою «назад».";
            Version++;
        }

        /// <summary>What the second floor holds, for the question before it is removed.</summary>
        public string UpperSummary
        {
            get
            {
                if (!_hasUpper) return "";
                int inner = 0, pieces = 0;
                OnFloor(1, () => { inner = _inner.Count; pieces = WholeFurniture().Count; });
                return "внутрішніх стін " + inner.ToString(CultureInfo.InvariantCulture) + ", меблів " + pieces.ToString(CultureInfo.InvariantCulture);
            }
        }
    }
}
