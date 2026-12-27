using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Undo and redo for every change of the walls: adding, editing and deleting walls, dragging a corner, drawing
    /// interior walls, loading the layout. The arrows in the window and Ctrl+Z / Ctrl+Y walk through the history.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        const int HistoryLimit = 100;

        class Snapshot
        {
            public List<Wall> walls;
            public bool closed;
            public Vector2 origin;
            public float h0;
            public List<Inner> inner;
            public List<RoomLabel> rooms;
            public List<Piece> furniture;   // the pieces that are still being downloaded are in it too
            public List<InfraItem> infra;
            public int infraMode;
            public bool infraManual;
            public string infraSig;
            public string finFloor, finWall, finCeiling;
            public int finTurn;
            public List<RoomFinish> finRooms;
            public List<WallFinish> finWalls;
            public Stairs stairs;           // first floor only: the way up, null when there is no second floor
            public Snapshot upper;          // first floor only: the second floor as it was, to bring it back when it was removed
        }

        List<Snapshot> _undo = new List<Snapshot>();
        List<Snapshot> _redo = new List<Snapshot>();

        Snapshot Take()
        {
            var s = TakeFloor();
            if (_floorIndex == 0 && _hasUpper)
            {
                s.stairs = _stairs.Copy();
                OnOtherFloor(() => s.upper = TakeFloor());
            }

            return s;
        }

        Snapshot TakeFloor()
        {
            return new Snapshot { walls = new List<Wall>(_walls), closed = _closed, origin = _origin, h0 = _h0, inner = new List<Inner>(_inner), rooms = new List<RoomLabel>(_roomLabels), furniture = WholeFurniture(), infra = _infra.ConvertAll(InfClone), infraMode = _infraMode, infraManual = _infraManual, infraSig = _infraSig,
                finFloor = _finFloor, finWall = _finWall, finCeiling = _finCeiling, finTurn = _finTurn, finRooms = _finRooms.ConvertAll(CloneFinish), finWalls = _finWalls.ConvertAll(CloneFinish) };
        }

        static RoomFinish CloneFinish(RoomFinish f) => new RoomFinish { x = f.x, z = f.z, floor = f.floor, wall = f.wall, ceiling = f.ceiling, turn = f.turn };
        static WallFinish CloneFinish(WallFinish f) => new WallFinish { x = f.x, z = f.z, nx = f.nx, nz = f.nz, id = f.id };

        // Adds a snapshot taken earlier (before a change that is only known to succeed now) to the undo history.
        void PushSnapshot(Snapshot s)
        {
            _undo.Add(s);
            if (_undo.Count > HistoryLimit) _undo.RemoveAt(0);
            _redo.Clear();
        }

        // The same pieces in the same places, in any order (a piece that failed to download goes to the end of the list).
        static bool SameFurniture(List<Piece> a, List<Piece> b)
        {
            if (a.Count != b.Count) return false;
            var left = new List<Piece>(b);
            foreach (var p in a)
            {
                int at = left.FindIndex(q => SamePiece(p, q));
                if (at < 0) return false;
                left.RemoveAt(at);
            }

            return true;
        }

        static bool SamePiece(Piece a, Piece b) =>
            AssetraCatalog.ForDevice(a.url) == AssetraCatalog.ForDevice(b.url) && Mathf.Abs(a.x - b.x) <= 0.001f && Mathf.Abs(a.z - b.z) <= 0.001f
            && Mathf.Abs(a.y - b.y) <= 0.001f && Mathf.Abs(Mathf.DeltaAngle(a.angle, b.angle)) <= 0.01f;

        void Restore(Snapshot s)
        {
            StairsCancel();
            RestoreFloor(s);
            if (_floorIndex != 0) return;   // the stairs belong to the first floor and go with its history
            bool had = _hasUpper;
            if (s.stairs == null) { if (had) DropUpper(); return; }
            _stairs = s.stairs.Copy();
            _hasUpper = true;
            if (!had && s.upper != null) { OnOtherFloor(() => RestoreFloor(s.upper)); _other.holeSig = "-"; }   // the removed floor comes back; one that stands now keeps what was done on it since
        }

        void RestoreFloor(Snapshot s)
        {
            _walls = new List<Wall>(s.walls);
            _closed = s.closed;
            _origin = s.origin;
            _h0 = s.h0;
            _inner = new List<Inner>(s.inner);
            _roomLabels = new List<RoomLabel>(s.rooms ?? new List<RoomLabel>());
            _infra = (s.infra ?? new List<InfraItem>()).ConvertAll(InfClone);
            _infraMode = s.infraMode;
            _infraManual = s.infraManual;
            _infraSig = s.infraSig ?? "";
            _finFloor = s.finFloor ?? "";
            _finWall = s.finWall ?? "";
            _finCeiling = s.finCeiling ?? "";
            _finTurn = s.finTurn == 0 ? 1 : s.finTurn;
            _finRooms = s.finRooms.ConvertAll(CloneFinish);
            _finWalls = s.finWalls.ConvertAll(CloneFinish);
            _infraSel = -1;
            _infraAdding = null;
            _infraBackup = null;
            _infraPending = null;
            _infraPrepared = false;
            _roomEdit = -1;
            _selected = -1;
            _selInner = -1;
            _selOp = false;
            // the furniture is put back only when it differs (pieces are downloaded again, so not on every wall undo)
            if (s.furniture != null && !SameFurniture(s.furniture, WholeFurniture()))
            {
                ClearFurniture();
                if (_cur >= 0 && _cur < _projects.Count) SavedLevel.furniture = new List<Piece>(s.furniture);   // what Save() keeps until the pieces are on the scene
                RestoreFurniture(s.furniture);
            }
        }

        // Call this right before a change, so that the change can be undone.
        void PushUndo()
        {
            _undo.Add(Take());
            if (_undo.Count > HistoryLimit) _undo.RemoveAt(0);
            _redo.Clear();
        }

        void ClearHistory()
        {
            _undo.Clear();
            _redo.Clear();
        }

        void UndoAction()
        {
            if (_undo.Count == 0) { _message = "Більше нічого скасовувати."; _error = false; return; }
            _redo.Add(Take());
            var s = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            Restore(s);
            _error = false;
            _message = "Скасовано. Кроків назад: " + _undo.Count + ".";
            Rebuild();
        }

        void RedoAction()
        {
            if (_redo.Count == 0) { _message = "Нічого повертати."; _error = false; return; }
            _undo.Add(Take());
            var s = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            Restore(s);
            _error = false;
            _message = "Повернуто. Кроків вперед: " + _redo.Count + ".";
            Rebuild();
        }

        // The two arrows for the window; they are greyed out when there is nothing to undo or redo.
        void DrawHistoryButtons()
        {
            GUILayout.BeginHorizontal();
            GUI.enabled = _undo.Count > 0;
            if (GUILayout.Button("↶ Назад", _button2, GUILayout.Height(40))) _pending = UndoAction;
            GUI.enabled = _redo.Count > 0;
            if (GUILayout.Button("Вперед ↷", _button2, GUILayout.Height(40))) _pending = RedoAction;
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        // Ctrl+Z and Ctrl+Y (Ctrl+Shift+Z too), unless a text field is being typed in.
        void HistoryKeys()
        {
            var e = Event.current;
            if (e.type != EventType.KeyDown || !(e.control || e.command) || GUIUtility.keyboardControl != 0) return;
            if (e.keyCode == KeyCode.Z && !e.shift) { _pending = UndoAction; e.Use(); }
            else if (e.keyCode == KeyCode.Y || (e.keyCode == KeyCode.Z && e.shift)) { _pending = RedoAction; e.Use(); }
        }
    }
}
