using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The public face of the wall builder for the editor screen (<see cref="EditorShell"/>): reading the state of the open
    /// project, and running every action that the old IMGUI window used to run.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        /// <summary>When true, the old IMGUI window and side bar are not drawn: <see cref="EditorShell"/> is the interface.</summary>
        public bool UseShell { get; set; }

        /// <summary>While a dialog is open the plan numbers and handles (drawn on top of everything) are hidden.</summary>
        public bool HideGuiOverlay { get; set; }

        /// <summary>Drawn last, above the plan and its labels (the editor screen puts the tutorial bubble here).</summary>
        public System.Action OverlayGui;

        /// <summary>The shell tells whether the pointer is over one of its panels, so clicks do not reach the scene behind them.</summary>
        public System.Func<bool> PointerOverUi;

        /// <summary>Goes up on every change of the walls, so the shell knows when to refresh.</summary>
        public int Version { get; private set; }

        float ReservedRightPx(float s) => UseShell ? 0f : (WinW + 60f + ToolW) * s;

        /// <summary>Where the editor screen shows its message now (screen pixels from the top), or an empty rectangle: no size or name is drawn over it.</summary>
        public Rect MessageArea { get; set; }
        bool UnderMessage(Rect r) => MessageArea.width > 0f && MessageArea.Overlaps(r);

        bool OverUi(Vector2 mouse, float s)
        {
            if (UseShell) return PointerOverUi != null && PointerOverUi();
            var windowRect = _visible ? new Rect(_pos.x * s, _pos.y * s, WinW * s, WinH * s) : Rect.zero;
            return windowRect.Contains(mouse) || SideBarRect(s).Contains(mouse);
        }

        // ---------------------------------------------------------------- reading the state

        /// <summary>True once the tutorial was offered for the open project (it is offered once per project, the first time it is opened empty).</summary>
        public bool CoachSeen => Ready && _projects[_cur].coachSeen;
        public void MarkCoachSeen() { if (!Ready) return; _projects[_cur].coachSeen = true; Save(); }
        /// <summary>The corners of the box around the plan (world, x and z), for the tutorial to point at places of the plan.</summary>
        public bool PlanBounds(out Vector2 min, out Vector2 max)
        {
            min = max = Vector2.zero;
            if (_walls.Count == 0) return false;
            var pts = Points();
            min = max = pts[0];
            foreach (var p in pts) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
            return true;
        }

        /// <summary>Where a point of the plan is on the screen, in pixels from the top left (the 2D plan, the main camera).</summary>
        public Vector2 PlanGui(Vector2 world) => Camera.main != null ? WorldToGui(Camera.main, world) : Vector2.zero;

        public bool Ready => _cur >= 0 && _cur < _projects.Count;
        public string ProjectName => Ready ? _projects[_cur].name : "";
        public string ProjectId => Ready ? (_projects[_cur].id ?? "") : "";
        public int ProjectCount => _projects.Count;
        public int CurrentProject => _cur;
        public string ProjectNameAt(int i) => _projects[i].name;
        public int WallsIn(int i) => i == _cur ? LowerWalls.Count : _projects[i].walls.Count;
        public bool ClosedIn(int i) => i == _cur ? (_floorIndex == 0 ? _closed : _other.closed) : _projects[i].closed;
        public int WallCount => _walls.Count;
        public int InnerCount => _inner.Count;
        public bool Closed => _closed;
        public bool Plan2D => _plan2D;
        public bool DrawingInner => _drawInner;
        public int ViewModeIndex => (int)_camMode;
        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;
        public string Message => _message;
        public bool MessageIsError => _error;

        /// <summary>Shows a hint of the shell in the same place as the messages of the plan.</summary>
        public void Tell(string text) { _message = text; _error = false; Version++; }

        /// <summary>The area inside a closed contour, in square metres (0 while it is open).</summary>
        public float Area
        {
            get
            {
                if (!_closed || _walls.Count < 3) return 0f;
                var pts = Points();
                float sum = 0f;
                for (int i = 0; i < pts.Count - 1; i++) sum += pts[i].x * pts[i + 1].y - pts[i + 1].x * pts[i].y;
                return Mathf.Abs(sum) * 0.5f;
            }
        }

        // ---------------------------------------------------------------- projects

        public void OpenProjectAt(int i) { if (i >= 0 && i < _projects.Count) OpenProject(i); }
        public void CreateProjectNamed(string name) { _newName = name ?? ""; CreateProject(); }
        /// <summary>Opens the saved project with this name, or creates (and saves) it when there is none yet.</summary>
        public void OpenOrCreateProject(string name)
        {
            name = (name ?? "").Trim();
            int i = _projects.FindIndex(p => p.name == name);
            if (i >= 0) { OpenProject(i); return; }
            if (CloudReady) OpenFromAccountOrCreate(name); else CreateProjectNamed(name);
        }

        // Not on this computer: the account may have it (another computer, the headset, the web editor), else it is new.
        async void OpenFromAccountOrCreate(string name)
        {
            if (!await OpenFromAccount(name) && this != null) CreateProjectNamed(name);
        }
        /// <summary>Adds an empty apartment with this name when there is none (spelling forgiven), without opening it: a project made in the chat appears here.</summary>
        public bool AddProjectIfMissing(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || FindProjectIndex(name) >= 0) return false;
            _projects.Add(new Project { name = name });
            Save();
            CloudQueue(_projects[_projects.Count - 1]);
            Version++;
            return true;
        }

        /// <summary>True while the open project is an unnamed draft that is not saved yet.</summary>
        public bool IsDraft => Ready && _projects[_cur].draft;

        /// <summary>"Continue without a project": an empty, unsaved project to build in; naming it saves it.</summary>
        public void CreateDraftProject()
        {
            Save();
            string name = "Без назви";
            for (int n = 2; _projects.Exists(p => p.name == name); n++) name = "Без назви " + n;
            _projects.Add(new Project { name = name, draft = true });
            OpenProject(_projects.Count - 1, false);
            _message = "Нова порожня квартира. Вводь стіни; назву можна змінити, натиснувши на картку внизу.";
        }

        public void RenameProjectAt(int i, string name)
        {
            if (i < 0 || i >= _projects.Count || string.IsNullOrWhiteSpace(name)) return;
            _projects[i].name = name.Trim();
            _projects[i].draft = false;   // a named project is saved
            Save();
            CloudQueue(_projects[i], 0f);
            Version++;
        }
        public void DeleteProjectAt(int i) { if (i >= 0 && i < _projects.Count) DeleteProject(i); }
        public void SaveNow() { Save(); _message = "Збережено."; _error = false; Version++; }

        // ---------------------------------------------------------------- views

        /// <summary>Fits the view again after the area it is drawn in changed size.</summary>
        public void Reframe()
        {
            if (!Ready || _walls.Count == 0) return;
            if (_plan2D) FramePlan(Points());
            else if (_camMode == CamMode.Overview) FrameCamera(Points());
        }

        public void SetPlan(bool on) { if (Ready && on != _plan2D) TogglePlan(); Version++; }
        public void SetViewMode(int mode) { if (Ready) { if ((CamMode)mode == CamMode.Walk && !_plan2D) { RequestWalk(); return; } SetMode((CamMode)mode); } Version++; }

        // ---------------------------------------------------------------- history and walls

        public void UiUndo() => UndoAction();
        public void UiRedo() => RedoAction();
        public void UiAddWall(string width, string height, string angle) { _width = width; _height = height; _angle = angle; AddWall(); }
        public void UiCloseContour() => CloseNow();
        public void UiLoadLayout() => LoadPlanLayout();
        public void UiDeleteLast() => Undo();
        public void UiEraseAll() => Reset();
        public void UiToggleDrawInner() { _drawInner = !_drawInner; _drawStart = null; }

        // ---------------------------------------------------------------- the selected wall (properties panel)

        /// <summary>0 = nothing selected, 1 = an exterior wall, 2 = an interior wall.</summary>
        public int SelectedKind => _selOp ? 3 : _selInner >= 0 && _selInner < _inner.Count ? 2 : (_selected >= 0 && _selected < _walls.Count ? 1 : 0);
        public int SelectedNumber => SelectedKind == 2 ? _selInner + 1 : _selected + 1;

        public void SelectedFields(out string a, out string b, out string c)
        {
            if (SelectedKind == 2) { a = _inLen; b = _inH; c = _inT; }
            else { a = _selW; b = _selH; c = _selA; }
        }

        public void ApplySelectedFields(string a, string b, string c)
        {
            if (SelectedKind == 2) { _inLen = a; _inH = b; _inT = c; ApplySelectedInner(); }
            else if (SelectedKind == 1) { _selW = a; _selH = b; _selA = c; ApplySelected(); }
        }

        public void DeleteSelectedAny()
        {
            if (SelectedKind == 2) DeleteSelectedInner();
            else if (SelectedKind == 1) DeleteSelected();
        }

        // ---------------------------------------------------------------- layer views (viewing pages)

        readonly bool[] _utilities = { true, true, true, true, true };   // electrical, plumbing, HVAC, gas, low voltage

        /// <summary>0 = simple, 1 = technical infrastructure, 2 = empty.</summary>
        public int LayerView { get; private set; }

        public bool UtilityOn(int i) => _utilities[i];
        public void ToggleUtility(int i) { _utilities[i] = !_utilities[i]; ApplyNetworks(); Version++; }

        public void SetLayerView(int view)
        {
            if (view == LayerView) return;
            LayerView = view;
            ApplyLayerView();
            Version++;
        }

        // Simple: everything. Technical: walls dimmed and the floor hidden, to show the networks later. Empty: only the exterior walls.
        void ApplyLayerView()
        {
            bool technical = LayerView == 1, empty = LayerView == 2;
            if (_floor != null) _floor.SetActive(LayerView == 0);
            ShowFittings(!empty);
            foreach (var piece in _furniture) ShowPiece(piece);
            if (_innerObject != null)
            {
                _innerObject.SetActive(!empty);
                var r = _innerObject.GetComponent<MeshRenderer>();
                if (r != null) SetSurface(r.sharedMaterial, technical, technical ? new Color(0.50f, 0.55f, 0.85f, 0.28f) : new Color(0.93f, 0.89f, 0.82f, 1f));
            }

            if (_wall != null)
            {
                var r = _wall.GetComponent<MeshRenderer>();
                if (r != null) SetSurface(r.sharedMaterial, technical, technical ? new Color(0.58f, 0.62f, 0.90f, 0.30f) : wallColor);
            }

            ApplyNetworks();
            ApplyFinishes();
            ShowOther();
        }

        // The empty view has no furniture. Only the pictures are switched off, so the pieces stay in the project as they are.
        void ShowPiece(GameObject piece)
        {
            if (piece == null) return;
            foreach (var r in piece.GetComponentsInChildren<Renderer>(true)) r.enabled = LayerView != 2;
        }

        // Walls turn see-through in the technical view, so the networks inside the rooms can be seen through them.
        static void SetSurface(Material m, bool transparent, Color color)
        {
            if (m == null) return;
            m.color = color;
            if (!m.HasProperty("_Surface")) return;
            if (transparent)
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
            else
            {
                m.SetFloat("_Surface", 0f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
                m.SetFloat("_ZWrite", 1f);
                m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Opaque");
                m.renderQueue = -1;
            }
        }
    }
}
