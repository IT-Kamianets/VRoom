namespace VRoom
{
    /// <summary>
    /// The three steps of building the walls: 1 the exterior contour, 2 the interior walls and the rooms, 3 doors and
    /// windows. While a step is on, the 2D plan lets only the things of that step be changed, so a wall is not moved by
    /// accident while a door is being placed. 0 = no step (the other pages): everything works.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        public int EditStage { get; private set; }

        bool OuterEditable => EditStage == 0 || EditStage == 1;
        bool InnerEditable => EditStage == 0 || EditStage == 2;
        bool RoomsEditable => EditStage == 0 || EditStage == 2;
        bool OpeningsEditable => EditStage == 0 || EditStage == 3;

        /// <summary>Switches the step; the selection and the tool of the previous step are dropped.</summary>
        public void SetEditStage(int stage)
        {
            if (EditStage == stage) return;
            EditStage = stage;
            _guide = false;
            _selected = -1;
            _selInner = -1;
            _selOp = false;
            _drawInner = false;
            _drawStart = null;
            _openTool = 0;
            CommitRoomEdit();
            _editKind = 0;
            _message = "";
            Version++;
        }

        /// <summary>The open project as an object: a different one means another apartment was opened.</summary>
        public object ProjectKey => Ready ? _projects[_cur] : null;

        public int NamedRoomCount
        {
            get
            {
                int n = 0;
                foreach (var r in _rooms) if (r.name.Length > 0) n++;
                return n;
            }
        }

        /// <summary>Removes every door and window, from the exterior and the interior walls; undo brings them back.</summary>
        public void UiClearOpenings()
        {
            if (OpeningCount(false) + OpeningCount(true) == 0) return;
            PushUndo();
            for (int kind = 1; kind <= 2; kind++)
            {
                for (int i = 0; i < WallTotal(kind); i++) SetOps(kind, i, System.Array.Empty<Opening>());
            }

            _selOp = false;
            _error = false;
            _message = "Двері та вікна прибрано.";
            Rebuild();
        }

        public int OpeningCount(bool windows)
        {
            int n = 0;
            for (int kind = 1; kind <= 2; kind++)
            {
                for (int i = 0; i < WallTotal(kind); i++)
                {
                    foreach (var op in OpsOf(kind, i)) if (op.window == windows) n++;
                }
            }

            return n;
        }
    }
}
