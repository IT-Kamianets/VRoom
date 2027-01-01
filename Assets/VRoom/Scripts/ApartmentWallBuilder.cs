using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Builds the exterior walls of apartments from three inputs (wall width, wall height, right corner angle).
    /// Every press of "Побудувати стіну" adds the next wall: the first one starts at the origin and runs along +x,
    /// each next wall starts where the previous one ended and turns by the previous wall's right corner angle
    /// (interior angle, 90 = right angle, 270 = the contour turns outwards), so the contour goes counter-clockwise
    /// seen from above. When the end of a wall meets the start of the first wall the contour is closed.
    /// Apartments are kept as projects: the "Проєкти" page lists them, opens, deletes and creates new ones. Everything is
    /// saved to a file after every change, so closing the window or the game loses nothing.
    /// </summary>
    public partial class ApartmentWallBuilder : MonoBehaviour
    {
        [SerializeField] float thickness = 0.3f;
        [SerializeField] Color wallColor = new Color(0.97f, 0.94f, 0.88f);
        [SerializeField] float closeTolerance = 0.15f;

        [System.Serializable] struct Wall { public float width, height, angle; public Opening[] openings; }
        // ox, oz, h0: where the first corner is on the ground and which way the first wall runs (changes when a corner is dragged in the 2D plan)
        // what one floor of the apartment is made of; the fields of the first floor lie in the project itself, as before there was a second one
        [System.Serializable] class Level { public List<Wall> walls = new List<Wall>(); public bool closed; public float ox, oz, h0; public List<Inner> inner = new List<Inner>(); public List<RoomLabel> rooms = new List<RoomLabel>(); public List<Piece> furniture = new List<Piece>(); public List<InfraItem> infra = new List<InfraItem>(); public int infraMode; public string infraSig = ""; public bool infraManual; public List<WallFinish> finWalls = new List<WallFinish>(); public int finTurn = 1; public string finFloor = "", finWall = "", finCeiling = ""; public List<RoomFinish> finRooms = new List<RoomFinish>(); }
        [System.Serializable] class Project : Level { public string name; public bool draft; public bool coachSeen; public string cloudStamp; public string id; [System.NonSerialized] public string idBefore; public long revision, createdMs; public string cloudUid = "", cloudSig = "", cloudSent = ""; public bool cloudOnly, cloudCopy; public int floors; public bool hasUpper; public Level upper = new Level(); public Stairs stairs = new Stairs(); }   // idBefore: its id in this run before it was joined to an empty project of the account; id, revision: the project in the account (vroom_projects/{id}) and the revision this computer last saw; cloudStamp: when it was last sent or taken; cloudUid: whose copy that is; cloudSig: what the account has (SigOf), cloudSent: what was sent without an answer yet; cloudOnly: listed from the account, its apartment is not downloaded; cloudCopy: made as a copy, so its first save never takes over an empty project with the same name (ApartmentWallBuilder.Cloud.cs); hasUpper, upper, stairs: the second floor and the way to it (ApartmentWallBuilder.Floors.cs)
        [System.Serializable] class SaveData { public List<Project> projects = new List<Project>(); public int current = -1; public List<GoneProject> deleted = new List<GoneProject>(); }   // deleted: gone here, still to be deleted in the account
        [System.Serializable] class LegacySave { public List<Wall> walls = new List<Wall>(); public bool closed; }

        enum Page { Projects, Editor }

        static string SavePath => System.IO.Path.Combine(Application.persistentDataPath, "apartment_projects.json");
        static string LegacyPath => System.IO.Path.Combine(Application.persistentDataPath, "apartment_walls.json");

        readonly List<Project> _projects = new List<Project>();   // of the signed-in account
        readonly List<Project> _others = new List<Project>();     // of other accounts used on this computer: kept in the file, never shown, changed or sent until their account signs in
        int _cur = -1;                         // index of the open project, -1 = none
        List<Wall> _walls = new List<Wall>();  // walls of the open project
        bool _closed;                          // is its contour closed

        Page _page = Page.Projects;
        string _width = "6", _height = "2.7", _angle = "90", _newName = "";
        string _message = "";
        bool _error;
        bool _visible = true;
        int _confirmDelete = -1;
        Vector2 _scroll;
        GameObject _wall;

        // Window size is fixed here (in "virtual" pixels, scaled to the screen); only the dragged position is remembered.
        const float WinW = 480f, WinH = 680f;
        Vector2 _pos = new Vector2(-1f, 60f); // x < 0: not placed yet, docks to the right edge
        GUIStyle _win, _label, _field, _button, _button2, _msg, _row;
        Texture2D _bg, _fieldBg, _btnBg, _btn2Bg;

        // ---------------------------------------------------------------- saving

        // The open project's working lists go into its saved record.
        void StoreOpenProject()
        {
            var project = _projects[_cur];
            StoreLevel(SavedLevel);
            project.hasUpper = _hasUpper;
            project.stairs = _hasUpper ? _stairs.Copy() : new Stairs();
            if (_hasUpper) OnOtherFloor(() => StoreLevel(SavedLevel));
            else project.upper = new Level();
        }

        // The working lists of the floor that is worked on go into its saved record.
        void StoreLevel(Level project)
        {
            project.walls = _walls;
            project.closed = _closed;
            project.ox = _origin.x;
            project.oz = _origin.y;
            project.h0 = _h0;
            project.inner = _inner;
            project.rooms = _roomLabels;
            project.infra = _infra;
            project.infraMode = _infraMode;
            project.infraSig = _infraSig; project.infraManual = _infraManual;
            project.finWalls = _finWalls; project.finTurn = _finTurn; project.finFloor = _finFloor; project.finWall = _finWall; project.finCeiling = _finCeiling; project.finRooms = _finRooms;
            if (!FurnitureLoading) project.furniture = CollectFurniture();   // while pieces are still being restored the saved list stays as it is
        }

        void Save()
        {
            if (_quiet) return;   // the other floor is only being drawn again
            if (VrMode)
            {
                // the VR version keeps no project files: a project from the account goes back to the account
                if (!_vrCloud || _cur < 0 || _cur >= _projects.Count) return;
                StoreOpenProject();
                CloudQueue(_projects[_cur]);
                return;
            }

            if (!_projectsRead) return;   // the list was not read in this run (Unity reloaded the scripts while playing): an empty list must never replace the file
            WriteProjects(true);
            if (_cur >= 0 && _cur < _projects.Count) CloudQueue(_projects[_cur]);   // the account has every change too
        }

        // Writes the list to the file; the open project as it is on the scene (store) or as it was stored last.
        void WriteProjects(bool store = false)
        {
            if (!_projectsRead) return;
            try
            {
                if (store && _cur >= 0 && _cur < _projects.Count) StoreOpenProject();
                // an empty draft ("continue without a project") is not written to the file until something is built in it
                var saved = new List<Project>();
                int savedCur = -1;
                for (int i = 0; i < _projects.Count; i++)
                {
                    if (_projects[i].draft && _projects[i].walls.Count == 0) continue;   // an empty draft is not kept
                    _projects[i].draft = false;                                          // once something is built it is a saved project
                    if (i == _cur) savedCur = saved.Count;
                    saved.Add(_projects[i]);
                }

                saved.AddRange(_others);
                WriteFile(new SaveData { projects = saved, current = savedCur, deleted = _gone });
                SaveFailed = false;
            }
            catch (System.Exception e)
            {
                SaveFailed = true;
                Debug.LogWarning("Не вдалося зберегти проєкти: " + e.Message);
            }
        }

        // Written next to the file first and swapped in, so a crash in the middle never leaves half of it; the one before stays as .bak.
        static void WriteFile(SaveData data)
        {
            string fresh = SavePath + ".new";
            System.IO.File.WriteAllText(fresh, JsonUtility.ToJson(data));
            if (System.IO.File.Exists(SavePath)) System.IO.File.Replace(fresh, SavePath, SavePath + ".bak");
            else System.IO.File.Move(fresh, SavePath);
        }

        /// <summary>The last save did not reach the disk: what was changed is only on the screen.</summary>
        public bool SaveFailed { get; private set; }

        [System.NonSerialized] bool _projectsRead;   // Save() writes only after Load() has read the file

        void Load()
        {
            try
            {
                if (System.IO.File.Exists(SavePath))
                {
                    var data = JsonUtility.FromJson<SaveData>(System.IO.File.ReadAllText(SavePath));
                    if (data != null && data.projects != null)
                    {
                        for (int i = 0; i < data.projects.Count; i++)
                        {
                            var project = data.projects[i];
                            if (OfOtherAccount(project)) { _others.Add(project); continue; }
                            if (i == data.current) _cur = _projects.Count;
                            _projects.Add(project);
                        }
                    }

                    if (data != null && data.deleted != null) foreach (var gone in data.deleted) { _gone.Add(gone); DeletedHere.Add(gone.id); }
                }
                else if (System.IO.File.Exists(LegacyPath))
                {
                    // the single apartment saved by the earlier version becomes the first project
                    var old = JsonUtility.FromJson<LegacySave>(System.IO.File.ReadAllText(LegacyPath));
                    if (old != null && old.walls != null && old.walls.Count > 0)
                    {
                        _projects.Add(new Project { name = "Квартира 1", walls = old.walls, closed = old.closed });
                        _cur = 0;
                    }
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("Не вдалося завантажити проєкти: " + e.Message);
                // a file that cannot be read is put aside, not overwritten
                try { if (System.IO.File.Exists(SavePath)) System.IO.File.Copy(SavePath, SavePath + ".broken", true); } catch (System.Exception) { }
            }

            _projectsRead = true;

            if (_cur >= 0 && _cur < _projects.Count)
            {
                OpenProject(_cur, false);
                _visible = true; // always show the window on start, so the project list is reachable without the small button
            }
            else
            {
                _cur = -1;
                _page = Page.Projects;
            }
        }

        // ---------------------------------------------------------------- projects

        void OpenProject(int index, bool saveCurrent = true)
        {
            if (saveCurrent) Save();
            StairsCancel();
            int floorWas = _floorIndex;
            if (_floorIndex != 0) Exchange();   // a project opens on its first floor
            _cur = index;
            var project = _projects[index];
            _hasUpper = project.hasUpper && project.upper != null && project.stairs != null;
            if (!_stayOnFloor) _wholeHouse = false;
            _stairs = _hasUpper ? project.stairs.Copy() : null;
            _stairPart = -1;
            LoadLevel(project);
            var upper = _hasUpper ? project.upper : new Level();
            OnOtherFloor(() => LoadLevel(upper));
            var savedFurniture = new List<Piece>(project.furniture ?? new List<Piece>());   // Rebuild() below saves the project: without the pieces on the scene it would wipe this list
            var upperFurniture = new List<Piece>(upper.furniture ?? new List<Piece>());
            _page = Page.Editor;
            _confirmDelete = -1;
            _error = false;
            _message = _closed ? "Контур замкнено: " + WallsText(_walls.Count) + "." : (_walls.Count > 0 ? "Продовжуй зі стіни №" + (_walls.Count + 1) + "." : "");
            RebuildOther();
            Rebuild();
            RestoreFurniture(savedFurniture);
            if (_hasUpper) OnOtherFloor(() => RestoreFurniture(upperFurniture));
            if (_stayOnFloor && floorWas == 1 && _hasUpper) SwitchFloor();
            if (!VrMode) { CloudPull(index); LiveFollowOpen(index); }   // the headset may have changed it since; a watching headset shows it
        }

        // Puts a saved floor on the table: its walls, rooms, networks and coverings, and the list of its furniture (which is still to be downloaded).
        void LoadLevel(Level level)
        {
            _walls = new List<Wall>(level.walls ?? new List<Wall>());
            _closed = level.closed;
            _origin = new Vector2(level.ox, level.oz);
            _h0 = level.h0;
            _inner = new List<Inner>(level.inner ?? new List<Inner>());
            _roomLabels = new List<RoomLabel>(level.rooms ?? new List<RoomLabel>());
            _infra = new List<InfraItem>(level.infra ?? new List<InfraItem>());
            _infraMode = level.infraMode;
            _infraSig = level.infraSig ?? ""; _infraManual = level.infraManual; _infraSeen = null;
            _finWalls = new List<WallFinish>(level.finWalls ?? new List<WallFinish>()); _finTurn = level.finTurn == 0 ? 1 : level.finTurn; _finFloor = level.finFloor ?? ""; _finWall = level.finWall ?? ""; _finCeiling = level.finCeiling ?? "";
            _finRooms = new List<RoomFinish>(level.finRooms ?? new List<RoomFinish>());
            FinishSetRoomQuiet(-1);
            _repairInfra = true;
            _infraNextId = 1;
            foreach (var item in _infra) _infraNextId = Mathf.Max(_infraNextId, item.id + 1);
            _infraEditNet = -1;
            _infraSel = -1;
            _infraAdding = null;
            _roomEdit = -1;
            _selInner = -1;
            _drawInner = false;
            ClearHistory();
            ClearFurniture();
            if (level.furniture != null && level.furniture.Count > 0) _restoring = new List<Piece>(level.furniture);   // while pieces are being restored Save() keeps the saved list as it is
            _selected = -1;
        }

        void CreateProject()
        {
            Save();
            string name = _newName.Trim();
            if (name == "") name = "Квартира " + (_projects.Count + 1);
            _projects.Add(new Project { name = name });
            _newName = "";
            OpenProject(_projects.Count - 1, false);
            _message = "Проєкт «" + name + "» створено. Вводь стіни.";
            Save();   // an empty project is kept at once, so it is in the list next time
        }

        /// <summary>Names of the projects saved on this computer, oldest first (read from the save file, no builder needed).</summary>
        public static List<string> SavedProjectNames()
        {
            var names = new List<string>();
            try
            {
                if (System.IO.File.Exists(SavePath))
                {
                    var data = JsonUtility.FromJson<SaveData>(System.IO.File.ReadAllText(SavePath));
                    if (data?.projects != null) foreach (var p in data.projects) if (!OfOtherAccount(p)) names.Add(p.name);
                }
            }
            catch (System.Exception) { }
            return names;
        }

        /// <summary>Renames a project in the save file (used by the start screen, when no builder is running).</summary>
        public static void RenameSavedProject(string oldName, string newName)
        {
            try
            {
                if (!System.IO.File.Exists(SavePath)) return;
                var data = JsonUtility.FromJson<SaveData>(System.IO.File.ReadAllText(SavePath));
                var project = data?.projects?.Find(p => p.name == oldName);
                if (project == null) return;
                project.name = newName;
                System.IO.File.WriteAllText(SavePath, JsonUtility.ToJson(data));
            }
            catch (System.Exception e) { Debug.LogWarning("Не вдалося перейменувати проєкт: " + e.Message); }
        }

        /// <summary>Deletes a project from the save file (used by the start screen).</summary>
        public static void DeleteSavedProject(string name)
        {
            try
            {
                if (!System.IO.File.Exists(SavePath)) return;
                var data = JsonUtility.FromJson<SaveData>(System.IO.File.ReadAllText(SavePath));
                int index = data?.projects == null ? -1 : data.projects.FindIndex(p => p.name == name);
                if (index < 0) return;
                data.projects.RemoveAt(index);
                if (data.current == index) data.current = -1;
                else if (data.current > index) data.current--;
                System.IO.File.WriteAllText(SavePath, JsonUtility.ToJson(data));
            }
            catch (System.Exception e) { Debug.LogWarning("Не вдалося видалити проєкт: " + e.Message); }
        }

        void DeleteProject(int index)
        {
            string name = _projects[index].name;
            if (index == _cur)
            {
                RemoteLeave();   // the next project takes this number: a command that is still loading must not end in it
                _cur = -1;
                StairsCancel();
                if (_floorIndex != 0) Exchange();
                DropUpper();
                _walls = new List<Wall>();
                _inner = new List<Inner>();
                _roomLabels = new List<RoomLabel>();
                _closed = false;
                ClearHistory();
                ClearFurniture();
            }
            else if (index < _cur) _cur--;
            CloudDelete(_projects[index]);   // before the list is saved below
            _projects.RemoveAt(index);
            _confirmDelete = -1;
            _error = false;
            _message = "Проєкт «" + name + "» видалено.";
            Rebuild();
        }

        // ---------------------------------------------------------------- GUI

        static Texture2D Tex(Color c)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        void InitStyles()
        {
            if (_win != null && _bg != null) return;
            _bg = Tex(new Color(0.10f, 0.12f, 0.20f, 0.96f));
            _fieldBg = Tex(Color.white);
            _btnBg = Tex(new Color(0.58f, 0.40f, 0.96f));
            _btn2Bg = Tex(new Color(0.75f, 0.78f, 0.88f));
            _win = new GUIStyle(GUI.skin.window) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperCenter, padding = new RectOffset(24, 24, 56, 20) };
            _win.normal.background = _win.onNormal.background = _bg;
            _win.normal.textColor = _win.onNormal.textColor = new Color(0.78f, 0.68f, 1f);
            _label = new GUIStyle(GUI.skin.label) { fontSize = 20, margin = new RectOffset(0, 0, 8, 2) };
            _label.normal.textColor = Color.white;
            _field = new GUIStyle(GUI.skin.textField) { fontSize = 24, alignment = TextAnchor.MiddleLeft };
            _field.normal.background = _field.focused.background = _field.hover.background = _fieldBg;
            _field.normal.textColor = _field.focused.textColor = _field.hover.textColor = Color.black;
            _button = new GUIStyle(GUI.skin.button) { fontSize = 24, fontStyle = FontStyle.Bold, margin = new RectOffset(0, 0, 14, 0) };
            _button.normal.background = _button.hover.background = _button.active.background = _btnBg;
            _button.normal.textColor = _button.hover.textColor = _button.active.textColor = Color.black;
            _button2 = new GUIStyle(_button) { fontSize = 19, margin = new RectOffset(0, 0, 6, 0) };
            _button2.normal.background = _button2.hover.background = _button2.active.background = _btn2Bg;
            _msg = new GUIStyle(_label) { wordWrap = true, fontSize = 19 };
            _row = new GUIStyle(_label) { fontSize = 19, wordWrap = true, alignment = TextAnchor.MiddleLeft, margin = new RectOffset(0, 0, 6, 6) };
        }

        void OnGUI()
        {
            if (VrMode) return;   // the headset has no window
            InitStyles();
            if (HideGuiOverlay) return;   // a dialog of the editor screen is open: nothing may be drawn over it
            NoteWorkPoint();          // where the mouse worked last: the right button turns the 3D view around it
            KeepToolEvents();         // what the stairs or the door on the cursor take does not reach the tools below
            PlacementGUI();           // a piece of furniture carried by the mouse
            if (Event.current.type != EventType.Repaint) InfraGUI();   // clicks and drags on the pieces of the networks
            if (_plan2D) PlanGUI();   // grid, sizes and corner handles of the 2D plan, drawn in screen pixels
            FinishGUI();              // a click on a room chooses it on the finishes page
            ModesGUI();               // mouse and keys of god mode and walking
            HistoryKeys();            // Ctrl+Z and Ctrl+Y
            OpeningKeys();            // Escape leaves the tool, Delete removes the selected door or window
            if (Event.current.type == EventType.Repaint) InfraGUI();   // the handles of the pieces are drawn above everything
            OverlayGui?.Invoke();   // what the editor screen draws above everything (the tutorial bubble)
            if (UseShell) return;     // the editor screen (EditorShell) replaces this window and the side bar
            float s = Screen.height / 900f;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            if (_pos.x < 0f) _pos.x = Screen.width / s - WinW - ToolW - 40f;
            DrawSideBar(s);   // the buttons at the side: window, projects, walls, 2D plan, view modes, undo and redo
            if (!_visible) return;
            bool projects = _page == Page.Projects;
            var r = GUI.Window(7421, new Rect(_pos.x, _pos.y, WinW, WinH), projects ? (GUI.WindowFunction)DrawProjects : DrawEditor,
                projects ? "Проєкти" : "Зовнішня стіна квартири", _win);
            _pos = r.position;
        }

        void DrawProjects(int id)
        {
            GUILayout.Label(_projects.Count == 0 ? "Поки що немає проєктів. Створи перший." : "Мої квартири (" + _projects.Count + ")", _label);

            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(280));
            for (int i = 0; i < _projects.Count; i++)
            {
                var p = _projects[i];
                var walls = i == _cur ? _walls : p.walls;
                bool closed = i == _cur ? _closed : p.closed;
                GUILayout.BeginHorizontal();
                GUILayout.Label((i == _cur ? "▶ " : "") + p.name + "\n" + WallsText(walls.Count) + (closed ? " · замкнено" : ""), _row, GUILayout.Width(200));
                if (GUILayout.Button("Відкрити", _button2, GUILayout.Height(44), GUILayout.Width(104))) { int idx = i; _pending = () => OpenProject(idx); }
                bool sure = _confirmDelete == i;
                if (GUILayout.Button(sure ? "Точно?" : "Видалити", _button2, GUILayout.Height(44), GUILayout.Width(104)))
                {
                    if (sure) { int idx = i; _pending = () => DeleteProject(idx); }
                    else _confirmDelete = i;
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();

            GUILayout.Label("Назва нового проєкту", _label);
            _newName = GUILayout.TextField(_newName, _field, GUILayout.Height(44));
            if (GUILayout.Button("Створити новий проєкт", _button, GUILayout.Height(54))) _pending = CreateProject;

            _msg.normal.textColor = _error ? new Color(1f, 0.45f, 0.45f) : new Color(0.6f, 0.95f, 0.6f);
            if (_message != "") GUILayout.Label(_message, _msg);
            if (GUILayout.Button("Закрити вікно", _button2, GUILayout.Height(42))) _visible = false;
            GUI.DragWindow(new Rect(0, 0, 10000, 50));
        }

        void DrawEditor(int id)
        {
            if (_plan2D) { DrawPlanPanel(); return; }
            string name = _cur >= 0 && _cur < _projects.Count ? _projects[_cur].name : "";
            GUILayout.Label(name + " · " + (_closed ? "контур замкнено" : "стіна №" + (_walls.Count + 1)), _label);

            GUI.enabled = !_closed;
            GUILayout.Label("Ширина стіни, м", _label);
            _width = GUILayout.TextField(_width, _field, GUILayout.Height(44));
            GUILayout.Label("Висота стіни, м", _label);
            _height = GUILayout.TextField(_height, _field, GUILayout.Height(44));
            GUILayout.Label("Правий кут, °", _label);
            _angle = GUILayout.TextField(_angle, _field, GUILayout.Height(44));
            if (GUILayout.Button("Побудувати стіну", _button, GUILayout.Height(54))) _pending = AddWall;
            if (GUILayout.Button("Замкнути контур", _button2, GUILayout.Height(42))) _pending = CloseNow;
            GUI.enabled = true;

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Видалити останню", _button2, GUILayout.Height(42))) _pending = Undo;
            if (GUILayout.Button("Стерти всі стіни", _button2, GUILayout.Height(42))) _pending = Reset;
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Внутрішні стіни за планом", _button2, GUILayout.Height(42))) _pending = LoadPlanLayout;

            _msg.normal.textColor = _error ? new Color(1f, 0.45f, 0.45f) : new Color(0.6f, 0.95f, 0.6f);
            if (_message != "") GUILayout.Label(_message, _msg);

            if (GUILayout.Button("Закрити вікно", _button2, GUILayout.Height(42))) _visible = false;
            GUI.DragWindow(new Rect(0, 0, 10000, 50));
        }

        // ---------------------------------------------------------------- editing

        static bool Parse(string s, out float v) =>
            float.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        void Fail(string text) { _message = text; _error = true; }

        void AddWall()
        {
            if (!Parse(_width, out var w) || !Parse(_height, out var h) || !Parse(_angle, out var a)) { Fail("Введи числа."); return; }
            if (w < 0.1f || w > 50f || h < 1f || h > 10f || a < 30f || a > 330f)
            {
                Fail("Ширина 0.1–50, висота 1–10, кут 30–330 (270 = внутрішній кут назовні).");
                return;
            }
            PushUndo();
            _walls.Add(new Wall { width = w, height = h, angle = a });

            var pts = Points();
            if (_walls.Count >= 3 && Vector2.Distance(pts[pts.Count - 1], pts[0]) < closeTolerance)
            {
                _closed = true;
                _message = "Контур замкнено: " + WallsText(_walls.Count) + ". Проєкт збережено.";
                _visible = false;
            }
            else
            {
                _message = "Стіну №" + _walls.Count + " побудовано. До початку контуру: " + Gap().ToString("0.00", CultureInfo.InvariantCulture) + " м. Вводь наступну.";
            }
            _error = false;
            Rebuild();
        }

        float Gap()
        {
            var pts = Points();
            return Vector2.Distance(pts[pts.Count - 1], pts[0]);
        }

        // Closes the contour by pulling the last corner to the start (for measurements that are a little off).
        void CloseNow()
        {
            if (_closed || _walls.Count < 3) { Fail("Для замикання потрібно щонайменше 3 стіни."); return; }
            float gap = Gap();
            if (gap > 1.5f) { Fail("До початку ще " + gap.ToString("0.00", CultureInfo.InvariantCulture) + " м: контур не замикається. Перевір довжини й кути (внутрішній кут назовні = 270)."); return; }
            PushUndo();
            _closed = true;
            _error = false;
            _message = "Контур замкнено, останній кут підтягнуто на " + gap.ToString("0.00", CultureInfo.InvariantCulture) + " м. Проєкт збережено.";
            _visible = false;
            Rebuild();
        }

        void Undo()
        {
            if (_walls.Count == 0) { if (_floor != null) Destroy(_floor); return; }
            PushUndo();
            _walls.RemoveAt(_walls.Count - 1);
            _closed = false;
            _message = "";
            Rebuild();
        }

        /// <summary>"1 стіна", "4 стіни", "5 стін".</summary>
        public static string WallsText(int n) => n + " " + (n % 10 == 1 && n % 100 != 11 ? "стіна" : n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 12 || n % 100 > 14) ? "стіни" : "стін");

        void Reset()
        {
            PushUndo();
            if (_floorIndex == 0) DropUpper();   // nothing is left for the second floor to stand on
            // the furniture, the networks and the coverings belong to the rooms: without walls they would hang in the air
            ClearFurniture();
            _infra.Clear();
            _infraSig = "";
            _infraManual = false;
            _infraSel = -1;
            _infraAdding = null;
            _infraBackup = null;
            _infraPending = null;
            _pendingRevert = null;
            _finFloor = _finWall = _finCeiling = "";
            _finTurn = 1;
            _finRooms.Clear();
            _finWalls.Clear();
            FinishSetRoomQuiet(-1);
            _walls.Clear();
            _inner.Clear();
            _roomLabels.Clear();
            _selInner = -1;
            _closed = false;
            _origin = Vector2.zero;
            _h0 = 0f;
            _selected = -1;
            _message = _floorIndex == 0 ? "Проєкт стерто: можна починати заново. Повернути — стрілкою «назад»." : "2 поверх стерто: можна починати заново. Повернути — стрілкою «назад».";
            _error = false;
            Rebuild();
        }

        /// <summary>Corner centres in plan (x, z): start of wall 0, then the end of every wall.</summary>
        List<Vector2> Points()
        {
            var pts = new List<Vector2> { _origin };
            float heading = _h0;
            foreach (var wall in _walls)
            {
                var dir = new Vector2(Mathf.Cos(heading * Mathf.Deg2Rad), Mathf.Sin(heading * Mathf.Deg2Rad));
                pts.Add(pts[pts.Count - 1] + dir * wall.width);
                heading += 180f - wall.angle;
            }
            if (_closed && pts.Count > 1) pts[pts.Count - 1] = pts[0]; // snap the last corner to the start
            return pts;
        }

        void Rebuild()
        {
            Version++;
            if (!Dragging) Save();   // while a corner is being dragged, save once when the mouse is released
            BeginFittings();
            BuildInner();
            ComputeRooms();
            if (_wall != null) Destroy(_wall);
            if (_walls.Count == 0)
            {
                // an empty project: nothing of the one that was open before may stay on the scene
                _wall = null;
                UpdateFloorAndCollider(new List<Vector2>(), null);
                BuildFittings();
                DestroyNetworks();
                DestroyFinishes();
                ApplyLayerView();
                FloorsRebuilt();
                return;
            }

            _wall = new GameObject("ExteriorWalls", typeof(MeshFilter), typeof(MeshRenderer));
            _wall.transform.SetParent(FloorRoot, false);
            var pts = Points();
            var wallMesh = BuildMesh(pts, _walls, _closed, thickness);
            _wall.GetComponent<MeshFilter>().sharedMesh = wallMesh;
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            mat.color = wallColor;
            _wall.GetComponent<MeshRenderer>().sharedMaterial = mat;
            TwoSided(mat);
            UpdateFloorAndCollider(pts, wallMesh);
            BuildFittings();
            DestroyNetworks();
            DestroyFinishes();
            ApplyLayerView();
            FloorsRebuilt();
            if (_quiet || _keepView || Dragging || VrMode) return;   // the camera stays still while dragging (and in VR the headset owns it)
            if (_plan2D) FramePlan(pts);
            else if (_camMode == CamMode.Overview) FrameCamera(pts);
            else if (_camMode == CamMode.God) FitGod(pts);
        }

        void Start()
        {
            CreateBackdrop();
            if (VrMode) return;   // VRViewer picks what to build: the demo apartment or a project from the cloud
            BeginToolInput();
            CloudBegin();
            Load();
        }

        // A backdrop that makes the light walls readable: a deep navy sky, a slate-blue ground they stand on, and a haze where the two meet.
        void CreateBackdrop()
        {
            var sky = new Color(0.045f, 0.05f, 0.12f);   // very dark navy like the site: the light walls stand out against it
            var cam = Camera.main;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = sky;
            }

            RenderSettings.fog = true;
            RenderSettings.fogColor = sky;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 45f;
            RenderSettings.fogEndDistance = 140f;

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            Destroy(ground.GetComponent<Collider>());
            ground.transform.SetParent(transform, false);
            ground.transform.position = new Vector3(0f, -0.02f, 0f);
            ground.transform.localScale = new Vector3(60f, 1f, 60f);   // 600 x 600 m
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            mat.color = new Color(0.075f, 0.09f, 0.20f);
            mat.SetFloat("_Smoothness", 0.1f);
            ground.GetComponent<Renderer>().sharedMaterial = mat;
            _groundMat = mat;
            _ground = ground.transform;
            PlaceFloors();
            if (_lightBackdrop) ApplyBackdrop(true);
        }

        Material _groundMat;
        Transform _ground;
        bool _lightBackdrop;

        /// <summary>Sky, haze and ground colours for the light or the dark theme of the editor screen.</summary>
        public void ApplyBackdrop(bool light)
        {
            _lightBackdrop = light;
            var sky = light ? new Color(0.84f, 0.84f, 0.94f) : new Color(0.045f, 0.05f, 0.12f);
            var cam = Camera.main;
            if (cam != null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = sky; }
            RenderSettings.fogColor = sky;
            if (_groundMat != null) _groundMat.color = light ? new Color(0.72f, 0.74f, 0.89f) : new Color(0.075f, 0.09f, 0.20f);
        }

        // GUI buttons only queue an action; it runs here, outside OnGUI, so the lists never change in the middle of drawing.
        System.Action _pending;

        void Update()
        {
            UpdateModes();
            UpdateUse();
            UpdateDoors();
            InfraSync();
            if (_floorsStale && !Dragging) FloorsRebuilt();
            if (_page == Page.Editor && (_cur < 0 || _cur >= _projects.Count)) { _cur = -1; _page = Page.Projects; } // never stay on the editor without a project
            var action = _pending;
            _pending = null;
            action?.Invoke();
            UpdateTools();   // after the queued action: what a click queues now runs in the next frame
            CloudTick();
        }

        void ShowProjects() { Save(); _page = Page.Projects; _confirmDelete = -1; _message = ""; }

        // ---------------------------------------------------------------- camera and mesh

        // Frames the contour in the left part of the screen so that the window on the right never covers it.
        void FrameCamera(List<Vector2> pts)
        {
            var cam = Camera.main;
            if (cam == null) return;
            float maxH = 0f;
            foreach (var wall in _walls) maxH = Mathf.Max(maxH, wall.height);

            var corners = new List<Vector3>();
            var min = pts[0]; var max = pts[0];
            foreach (var p in pts)
            {
                min = Vector2.Min(min, p); max = Vector2.Max(max, p);
                corners.Add(new Vector3(p.x, 0f, p.y));
                corners.Add(new Vector3(p.x, maxH, p.y));
            }
            var c = new Vector3((min.x + max.x) * 0.5f, maxH * 0.5f, (min.y + max.y) * 0.5f);

            float s = Screen.height / 900f;
            float freeRight = 1f - ReservedRightPx(s) / Screen.width;   // the window takes the right part of the screen
            freeRight = Mathf.Clamp(freeRight, 0.35f, 0.95f);
            const float margin = 0.04f;
            float targetX = freeRight * 0.5f;
            float availW = freeRight - 2f * margin, availH = 1f - 2f * margin;

            cam.transform.rotation = Quaternion.Euler(55f, 0f, 0f);
            float d = 6f;
            for (int step = 0; step < 60; step++)
            {
                cam.transform.position = c - cam.transform.forward * d;
                GetViewportBounds(cam, corners, out var vmin, out var vmax);
                if (vmax.x - vmin.x <= availW && vmax.y - vmin.y <= availH) break;
                d *= 1.1f;
            }
            float tanV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad), tanH = tanV * cam.aspect;
            for (int it = 0; it < 4; it++)
            {
                GetViewportBounds(cam, corners, out var vmin, out var vmax);
                var center = (vmin + vmax) * 0.5f;
                cam.transform.position += cam.transform.right * ((center.x - targetX) * 2f * d * tanH)
                                        + cam.transform.up * ((center.y - 0.5f) * 2f * d * tanV);
            }
        }

        static void GetViewportBounds(Camera cam, List<Vector3> points, out Vector2 vmin, out Vector2 vmax)
        {
            vmin = new Vector2(float.MaxValue, float.MaxValue);
            vmax = new Vector2(float.MinValue, float.MinValue);
            foreach (var p in points)
            {
                var v = cam.WorldToViewportPoint(p);
                vmin = Vector2.Min(vmin, v);
                vmax = Vector2.Max(vmax, v);
            }
        }

        // Every wall is its own set of boxes along its centre line, each end pushed out by half the thickness, so neighbouring
        // walls overlap at the corners. (Mitred corners twisted into holes and spikes at the short jogs of the balconies.)
        // Doors and windows are cut out of a wall by building it around them.
        Mesh BuildMesh(List<Vector2> pts, List<Wall> walls, bool closed, float t)
        {
            int n = walls.Count;
            float half = t * 0.5f;
            var solid = new MeshBox();
            for (int i = 0; i < n; i++)
            {
                var a = pts[i];
                var b = pts[i + 1];
                float len = Vector2.Distance(a, b);
                var dir = (b - a).normalized;
                if (dir.sqrMagnitude < 1e-6f) continue;
                WallBoxes(solid, a, dir, -half, len + half, half, walls[i].height, walls[i].openings, 1, i);
            }

            return solid.ToMesh("ExteriorWalls");
        }
    }
}
