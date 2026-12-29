using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Furniture from the Assetra library, handled the way The Sims' build mode does it:
    /// - a model chosen in the catalog follows the cursor over the floor; it is green where it may stand and red where it
    ///   may not (outside the apartment, in a wall, in another piece of furniture); a click puts it down and the next copy
    ///   is ready at once; Esc or the right button ends it;
    /// - a piece under the cursor is highlighted; a click picks it up to move it, another click puts it down, Esc puts it back;
    /// - while carrying (or with a piece selected) , and . turn it by 90 degrees, Q and E by 15, R by 90; the panel has the
    ///   angle too; Delete (or the button) removes it.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        sealed class FurnitureInfo
        {
            public string Title, Url;
            public Bounds Local;                 // the footprint and height of the model in its own space
            public GameObject Frame;
            public Material FrameMaterial;
            public FurnitureUse Use;             // what one can do with it on foot
        }

        static readonly Color FrameHover = new Color(0.85f, 0.80f, 1f);
        static readonly Color FrameSelected = new Color(0.58f, 0.40f, 0.96f);
        static readonly Color FrameValid = new Color(0.40f, 0.85f, 0.55f);
        static readonly Color FrameInvalid = new Color(1f, 0.35f, 0.35f);

        readonly Dictionary<GameObject, FurnitureInfo> _info = new Dictionary<GameObject, FurnitureInfo>();
        List<GameObject> _furniture => _set.pieces;
        readonly List<GameObject> _framed = new List<GameObject>();
        readonly List<GLTFast.GltfImport> _imports = new List<GLTFast.GltfImport>();

        GameObject _carry;                   // the piece on the cursor
        bool _carryExisting;                 // picked up from the apartment (else new from the catalog)
        Vector3 _carryFromPosition;
        float _carryFromTurn;
        float _carryTurn;
        bool _ctrlHeld;
        float _carryYFree;                   // the height the mouse asked for, before it clings to the level of a neighbour
        float _liftMouseY = -1f;             // Ctrl held while carrying: where the mouse was, to lift by its movement
        float _carryY;                       // how high above the floor the carried piece hangs (a wall cabinet)
        Vector3 _carryLastValid;             // the last place of the carried piece where it could stand (Shift slides along walls from it)
        bool _carryHasValid;
        int _pressButton;
        bool _carryManualTurn;               // the person turned the piece by hand: it no longer turns itself to a wall
        bool _carryValid;
        GameObject _selFurniture;
        GameObject _hoverFurniture;
        bool _placingModel;                  // a model chosen in the catalog is being downloaded
        bool _loadingModel => _placingModel || FurnitureLoading;

        /// <summary>True while a model is being downloaded or carried by the mouse.</summary>
        public bool PlacingModel => _loadingModel || _carry != null;

        void OnDestroy()
        {
            CloudEnd();
            foreach (var import in _imports) import.Dispose();
            _imports.Clear();
            EndToolInput();
            _doorModels?.Dispose();
            DestroyCuts();
        }

        // ---------------------------------------------------------------- the public face

        bool _menuOpen;
        GameObject _pressPiece;
        Vector2 _pressMouse;
        float _pressAngle, _turnValidAngle;
        bool _pressTurning;
        Snapshot _pressBefore;

        /// <summary>True after a right click on a piece: the shell shows its small window (turn, delete).</summary>
        public bool FurnitureMenuOpen => _menuOpen && _selFurniture != null && _carry == null;
        public void CloseFurnitureMenu() { _menuOpen = false; Version++; }

        public bool FurnitureSelected => _selFurniture != null;
        public string SelectedFurnitureName => _selFurniture != null && _info.TryGetValue(_selFurniture, out var info) ? info.Title : "";
        public int FurnitureCount => _furniture.Count;
        public float SelectedFurnitureAngle => _selFurniture != null ? Mathf.Repeat(_selFurniture.transform.eulerAngles.y, 360f) : 0f;

        public float SelectedFurnitureHeight => _selFurniture != null ? _selFurniture.transform.position.y : 0f;

        /// <summary>Lifts the carried or selected piece (a cabinet hangs on a wall) by this many metres, 0 to 2.5 m above the floor.</summary>
        public void UiLiftFurniture(float delta)
        {
            if (_carry != null) { _carryY = Mathf.Clamp(_carryY + delta, 0f, 2.5f); _carryYFree = _carryY; return; }
            if (_selFurniture == null) return;
            var snapshot = Take();
            var pos = _selFurniture.transform.position;
            pos.y = Mathf.Clamp(Mathf.Round((pos.y + delta) * 100f) / 100f, 0f, 2.5f);
            _selFurniture.transform.position = pos;
            PushSnapshot(snapshot);
            Save();
            _error = false;
            _message = "Висота над підлогою: " + pos.y.ToString("0.00", CultureInfo.InvariantCulture) + " м.";
            Version++;
        }

        public void UiDeleteFurniture()
        {
            if (_selFurniture == null) return;
            DeleteFurniture(_selFurniture);
        }

        public void UiRotateFurniture(float degrees)
        {
            if (_carry != null) { _carryTurn = Mathf.Repeat(_carryTurn + degrees, 360f); return; }
            if (_selFurniture != null) TurnPlaced(_selFurniture, SelectedFurnitureAngle + degrees);
        }

        public void UiSetFurnitureAngle(string text)
        {
            if (_selFurniture == null) return;
            if (!Parse(text, out var angle)) { Fail("Введіть кут числом."); Version++; return; }
            TurnPlaced(_selFurniture, angle);
        }

        // ---------------------------------------------------------------- downloading a model

        int _placingRun;   // the download that is awaited; an older one that comes later is thrown away

        // The model that is being downloaded is not wanted any more: another floor, another project, a door instead of it.
        void CancelPlacing()
        {
            _placingRun++;
            _placingModel = false;
        }

        public async void PlaceModel(string title, string url)
        {
            if (!Ready || _walls.Count == 0) { Fail("Спочатку побудуйте стіни квартири."); Version++; return; }
            if (_loadingModel || string.IsNullOrEmpty(url)) return;
            UiEndDoorPick();
            EndCarry(false);
            SelectFurniture(null);
            _placingModel = true;
            int run = ++_placingRun;
            _error = false;
            _message = "Завантажуємо «" + title + "»…";
            Version++;

            try
            {
                var root = await LoadPiece(title, url);
                if (this == null) return;
                if (run != _placingRun) { _info.Remove(root); Destroy(root); return; }
                BeginCarry(root, false);
                _message = "«" + title + "»: клацніть, щоб поставити. R — повернути, Esc — закінчити.";
            }
            catch (Exception exception)
            {
                if (run != _placingRun) return;
                _error = true;
                _message = "Не вдалося завантажити «" + title + "»: " + exception.Message;
            }
            finally
            {
                if (run == _placingRun) _placingModel = false;
                Version++;
            }
        }

        readonly Dictionary<string, GLTFast.GltfImport> _importCache = new Dictionary<string, GLTFast.GltfImport>();

        // Downloads a model (once per address) and makes a piece of furniture from it, standing at the origin.
        async System.Threading.Tasks.Task<GameObject> LoadPiece(string title, string url)
        {
            if (!_importCache.TryGetValue(url, out var import))
            {
                import = new GLTFast.GltfImport();
                if (!await import.Load(url)) throw new Exception("файл моделі не відкрився");
                if (this == null) { import.Dispose(); return null; }
                _imports.Add(import);
                _importCache[url] = import;
            }

            var root = new GameObject("Furniture " + title);
            try
            {
                root.transform.SetParent(transform, false);
                var holder = new GameObject("Model");
                holder.transform.SetParent(root.transform, false);
                if (!await import.InstantiateMainSceneAsync(holder.transform)) throw new Exception("модель не вдалося створити");
                if (this == null) return null;

                var renderers = holder.GetComponentsInChildren<Renderer>();
                if (renderers.Length == 0) throw new Exception("у моделі немає геометрії");
                var bounds = renderers[0].bounds;
                foreach (var r in renderers) bounds.Encapsulate(r.bounds);

                // the model stands on the floor with its middle at the origin of the piece
                holder.transform.localPosition = -root.transform.InverseTransformPoint(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z));
                bounds = renderers[0].bounds;
                foreach (var r in renderers) bounds.Encapsulate(r.bounds);
                var local = new Bounds(root.transform.InverseTransformPoint(bounds.center), bounds.size);

                if (IsMirror(title, local.size.z)) MirrorGlass.AddTo(root, _mirrorGlass, url);   // before the frame: only the model itself is searched

                var info = new FurnitureInfo { Title = title, Url = url, Local = local };
                info.Frame = MakeFrame(root.transform, local, out info.FrameMaterial);
                _info[root] = info;
                return root;
            }
            catch
            {
                if (root != null) Destroy(root);
                throw;
            }
        }

        readonly Dictionary<string, Mesh> _mirrorGlass = new Dictionary<string, Mesh>();   // the glass of a mirror's model, by its address

        // A thin piece called a mirror reflects the room.
        bool IsMirror(string title, float deep)
        {
            string name = title.ToLowerInvariant();
            if (deep > 0.25f || !(name.Contains("дзеркал") || name.Contains("зеркал") || name.Contains("mirror"))) return false;
            MirrorGlass.HiddenByWall = IsHiddenByWall;
            return true;
        }

        // ---------------------------------------------------------------- saving in the project

        [Serializable] class Piece { public string title, url; public float x, z, angle, y; }

        // The furniture of one floor. A floor keeps its own while the other one is worked on, and goes on downloading it.
        sealed class FurnitureSet
        {
            public readonly List<GameObject> pieces = new List<GameObject>();
            public List<Piece> restoring = new List<Piece>();   // the saved pieces that are not on the scene yet
            public readonly List<Piece> failed = new List<Piece>();
            public int token;
            public Transform root;
        }

        FurnitureSet _set = new FurnitureSet();
        object _restoreRun;   // the floor that downloads its furniture now: the other one waits, so no model is downloaded twice
        List<Piece> _restoring { get => _set.restoring; set => _set.restoring = value; }

        /// <summary>True while the saved furniture of the opened project is still being downloaded.</summary>
        bool FurnitureLoading => _restoring.Count > 0;

        List<Piece> CollectFurniture()
        {
            var list = new List<Piece>();
            foreach (var piece in _furniture)
            {
                if (piece == null || !_info.TryGetValue(piece, out var info)) continue;
                var p = piece.transform.localPosition;
                list.Add(new Piece { title = info.Title, url = info.Url, x = p.x, y = p.y, z = p.z, angle = piece.transform.localEulerAngles.y });
            }

            list.AddRange(_failedPieces);   // pieces that could not be downloaded now (no connection) stay in the project
            return list;
        }

        /// <summary>All furniture of the open project: what stands on the scene and what is still being downloaded.</summary>
        List<Piece> WholeFurniture()
        {
            var list = CollectFurniture();
            list.AddRange(_restoring);
            return list;
        }

        List<Piece> _failedPieces => _set.failed;

        // A new piece of the floor that is worked on.
        void AddPiece(GameObject piece)
        {
            piece.transform.SetParent(FloorRoot, true);
            _furniture.Add(piece);
        }

        // Removes all furniture of the project that was open (and stops restoring it).
        void ClearFurniture()
        {
            _set.token++;
            _restoring = new List<Piece>();
            CancelPlacing();
            _failedPieces.Clear();
            if (_carry != null) { _info.Remove(_carry); Destroy(_carry); }
            _carry = null;
            _selFurniture = null;
            _hoverFurniture = null;
            foreach (var piece in _furniture) { if (piece == null) continue; _info.Remove(piece); _framed.Remove(piece); Destroy(piece); }
            _furniture.Clear();
        }

        // Puts the saved furniture back, one piece after another (the same model is downloaded once).
        async void RestoreFurniture(List<Piece> saved)
        {
            if (saved == null || saved.Count == 0) return;
            var set = _set;   // the floor may be left while its pieces are still coming
            int token = ++set.token;
            var pieces = new List<Piece>(saved);
            set.restoring = new List<Piece>(pieces);
            Version++;
            int failed = 0;
            var run = new object();
            try
            {
                while (_restoreRun != null)
                {
                    await System.Threading.Tasks.Task.Yield();
                    if (this == null || token != set.token) return;
                }

                _restoreRun = run;
                if (!AssetraCatalog.DeviceUrlsKnown)
                {
                    try { await AssetraCatalog.LoadAsync(); } catch (Exception) { }   // so a piece saved with the light file plays the full one on a computer
                }

                foreach (var piece in pieces)
                {
                    GameObject root = null;
                    try { root = await LoadPiece(piece.title, AssetraCatalog.ForDevice(piece.url)); }
                    catch (Exception exception) { Debug.LogWarning("Не вдалося відновити «" + piece.title + "»: " + exception.Message); }
                    if (this == null) return;
                    if (token != set.token) { if (root != null) { _info.Remove(root); Destroy(root); } return; }
                    if (root == null) { failed++; set.failed.Add(piece); }   // only of the restoring that still counts, or the piece would be saved twice
                    else
                    {
                        root.transform.SetParent(set.root, false);
                        root.transform.localPosition = new Vector3(piece.x, piece.y, piece.z);
                        root.transform.localRotation = Quaternion.Euler(0f, piece.angle, 0f);
                        set.pieces.Add(root);
                        if (set == _set) ShowPiece(root);
                    }

                    set.restoring.RemoveAt(0);
                    Version++;
                }
            }
            finally
            {
                if (_restoreRun == run) _restoreRun = null;
                if (token == set.token)
                {
                    set.restoring.Clear();
                    if (failed > 0) { _error = true; _message = "Не вдалося відновити меблів: " + failed + "."; }
                    Save();   // the restored furniture (e.g. after Undo) is what the project keeps
                    Version++;
                }
            }
        }

        // A bright frame on the floor around the footprint of a piece, a child of the piece so it moves and turns with it.
        GameObject MakeFrame(Transform parent, Bounds local, out Material material)
        {
            var frame = new GameObject("SelectionFrame");
            frame.transform.SetParent(parent, false);
            material = VrPaint.Solid(FrameSelected);   // a shader found only by name is missing from a Quest build
            const float margin = 0.04f, width = 0.06f, y = 0.04f;
            float x0 = local.min.x - margin, x1 = local.max.x + margin, z0 = local.min.z - margin, z1 = local.max.z + margin;
            var shared = material;

            void Bar(Vector3 centre, Vector3 size)
            {
                var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(bar.GetComponent<Collider>());
                bar.transform.SetParent(frame.transform, false);
                bar.transform.localPosition = centre;
                bar.transform.localScale = size;
                bar.GetComponent<Renderer>().sharedMaterial = shared;
            }

            Bar(new Vector3((x0 + x1) * 0.5f, y, z0), new Vector3(x1 - x0 + width, 0.03f, width));
            Bar(new Vector3((x0 + x1) * 0.5f, y, z1), new Vector3(x1 - x0 + width, 0.03f, width));
            Bar(new Vector3(x0, y, (z0 + z1) * 0.5f), new Vector3(width, 0.03f, z1 - z0 + width));
            Bar(new Vector3(x1, y, (z0 + z1) * 0.5f), new Vector3(width, 0.03f, z1 - z0 + width));
            frame.SetActive(false);
            return frame;
        }

        GameObject CopyOf(GameObject source)
        {
            var copy = Instantiate(source);
            copy.name = source.name;
            copy.transform.SetParent(transform, true);
            MirrorGlass.Renew(copy);
            var old = _info[source];
            var frame = copy.transform.Find("SelectionFrame");
            if (frame != null) Destroy(frame.gameObject);
            var info = new FurnitureInfo { Title = old.Title, Url = old.Url, Local = old.Local };
            info.Frame = MakeFrame(copy.transform, old.Local, out info.FrameMaterial);
            _info[copy] = info;
            return copy;
        }

        // ---------------------------------------------------------------- the rules of the floor

        Vector2[] Footprint(GameObject piece)
        {
            var b = _info[piece].Local;
            var t = piece.transform;
            Vector2 P(float x, float z) { var w = t.TransformPoint(new Vector3(x, 0f, z)); return new Vector2(w.x, w.z); }
            return new[] { P(b.min.x, b.min.z), P(b.max.x, b.min.z), P(b.max.x, b.max.z), P(b.min.x, b.max.z) };
        }

        static Vector2[] WallBox(Vector2 a, Vector2 b, float half)
        {
            var dir = (b - a).normalized;
            if (dir.sqrMagnitude < 1e-6f) return null;
            var side = new Vector2(-dir.y, dir.x) * half;
            a -= dir * half;
            b += dir * half;
            return new[] { a + side, b + side, b - side, a - side };
        }

        static void ProjectOnAxis(Vector2[] polygon, Vector2 axis, out float min, out float max)
        {
            min = float.MaxValue;
            max = float.MinValue;
            foreach (var p in polygon)
            {
                float d = Vector2.Dot(p, axis);
                min = Mathf.Min(min, d);
                max = Mathf.Max(max, d);
            }
        }

        // Two convex polygons overlap (touching does not count).
        static bool Overlap(Vector2[] a, Vector2[] b)
        {
            foreach (var polygon in new[] { a, b })
            {
                for (int i = 0; i < polygon.Length; i++)
                {
                    var p = polygon[i];
                    var q = polygon[(i + 1) % polygon.Length];
                    var axis = new Vector2(-(q.y - p.y), q.x - p.x);
                    if (axis.sqrMagnitude < 1e-9f) continue;
                    axis.Normalize();
                    ProjectOnAxis(a, axis, out var min1, out var max1);
                    ProjectOnAxis(b, axis, out var min2, out var max2);
                    if (max1 <= min2 + 0.005f || max2 <= min1 + 0.005f) return false;
                }
            }

            return true;
        }

        static bool InsidePolygon(Vector2 p, List<Vector2> polygon)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var a = polygon[i];
                var b = polygon[j];
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }

            return inside;
        }

        // Near the level of another hung piece the height clings to it (3 cm), so two cabinets can be put on one line.
        float MagnetHeight(GameObject piece, float y)
        {
            float best = 0.03f, result = y;
            foreach (var other in _furniture)
            {
                if (other == null || other == piece || other.transform.position.y < 0.05f) continue;
                float level = other.transform.position.y;
                if (Mathf.Abs(level - y) < best) { best = Mathf.Abs(level - y); result = level; }
            }

            return Mathf.Round(result * 100f) / 100f;
        }

        static Vector2 ToGui(Camera cam, Vector3 world)
        {
            var s = cam.WorldToScreenPoint(world);
            return new Vector2(s.x, Screen.height - s.y);
        }

        // A spirit level for hung pieces: a line along the bottom edge of the carried or selected piece and of every other hung piece,
        // so it is clear at a glance whether they hang at one height (green) or not (white), with the height written next to it.
        void DrawLevelGuides(Camera cam, Event e)
        {
            var main = _carry != null ? _carry : _selFurniture;
            if (main == null || !_info.TryGetValue(main, out var mi)) return;
            float myY = main.transform.position.y;
            if (myY < 0.05f && _carryY < 0.05f) return;
            if (_levelStyle == null) _levelStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            float s = Screen.height / 900f;
            bool anyMatch = false;
            foreach (var piece in _furniture)
            {
                if (piece == null || piece == main || piece.transform.position.y < 0.05f) continue;
                if (Mathf.Abs(piece.transform.position.y - myY) < 0.015f) { anyMatch = true; break; }
            }

            void Level(GameObject piece, FurnitureInfo info, Color color, float width, bool label)
            {
                float y = piece.transform.position.y;
                float half = info.Local.extents.x + 0.8f;
                var a = piece.transform.TransformPoint(new Vector3(info.Local.center.x - half, 0f, info.Local.min.z));
                var b = piece.transform.TransformPoint(new Vector3(info.Local.center.x + half, 0f, info.Local.min.z));
                a.y = b.y = y;
                var ga = ToGui(cam, a);
                var gb = ToGui(cam, b);
                Line(ga, gb, width * s, color);
                if (label) GUI.Label(new Rect((ga.x + gb.x) * 0.5f - 60f * s, Mathf.Min(ga.y, gb.y) - 24f * s, 160f * s, 22f * s), y.ToString("0.00", CultureInfo.InvariantCulture) + " м", _levelStyle);
            }

            foreach (var piece in _furniture)
            {
                if (piece == null || piece == main || piece.transform.position.y < 0.05f || !_info.TryGetValue(piece, out var info)) continue;
                bool same = Mathf.Abs(piece.transform.position.y - myY) < 0.015f;
                Level(piece, info, same ? new Color(0.25f, 0.9f, 0.45f, 0.9f) : new Color(1f, 1f, 1f, 0.45f), same ? 3f : 2f, false);
            }

            Level(main, mi, anyMatch ? new Color(0.25f, 0.9f, 0.45f, 1f) : new Color(0.75f, 0.6f, 1f, 1f), 3f, true);
            GUI.color = Color.white;
        }

        GUIStyle _levelStyle;

        // Do two pieces share some height above the floor? (Only then can they be in each other's way.)
        bool SameHeight(GameObject a, GameObject b)
        {
            if (!_info.TryGetValue(a, out var ia) || !_info.TryGetValue(b, out var ib)) return true;
            float a0 = a.transform.position.y, a1 = a0 + ia.Local.size.y;
            float b0 = b.transform.position.y, b1 = b0 + ib.Local.size.y;
            return a0 < b1 - 0.02f && b0 < a1 - 0.02f;
        }

        /// <summary>True when the selected piece hangs above the floor (on a wall).</summary>
        public bool SelectedFurnitureHung => _selFurniture != null && _selFurniture.transform.position.y > 0.05f;

        /// <summary>
        /// Hangs the selected piece on the nearest wall (flush against it, back to the wall, at 1.4 m or as high as it fits),
        /// or takes a hung piece down to the floor again.
        /// </summary>
        public void UiHangOnWall()
        {
            if (_selFurniture == null || !_info.TryGetValue(_selFurniture, out var info)) return;
            var piece = _selFurniture;
            var before = piece.transform.position;
            var yawBefore = piece.transform.eulerAngles.y;
            var snapshot = Take();
            string reason;
            if (before.y > 0.05f)
            {
                piece.transform.position = new Vector3(before.x, 0f, before.z);
                if (!CanStand(piece, out reason))
                {
                    piece.transform.position = before;
                    Fail("Не опустити: " + reason);
                }
                else
                {
                    PushSnapshot(snapshot);
                    Save();
                    _error = false;
                    _message = "Знято зі стіни.";
                }

                Version++;
                return;
            }

            if (!WallSnap(piece, new Vector2(before.x, before.z), out var spot, out var yaw))
            {
                Fail("Підсуньте меблі ближче до стіни, щоб їх повісити.");
                Version++;
                return;
            }

            float height = Mathf.Clamp(1.4f, 0f, Mathf.Max(0f, 2.5f - info.Local.size.y));
            piece.transform.SetPositionAndRotation(new Vector3(spot.x, height, spot.y), Quaternion.Euler(0f, yaw, 0f));
            if (!CanStand(piece, out reason))
            {
                piece.transform.SetPositionAndRotation(before, Quaternion.Euler(0f, yawBefore, 0f));
                Fail("Так не повісити: " + reason);
            }
            else
            {
                PushSnapshot(snapshot);
                Save();
                _error = false;
                _message = "Повішено на стіну на висоті " + height.ToString("0.00", CultureInfo.InvariantCulture) + " м. Кнопки «Нижче» і «Вище» змінюють висоту.";
            }

            Version++;
        }

        const string PieceInTheWay = "Тут уже стоять інші меблі.";

        // May this piece stand where it is: inside the apartment, clear of the walls, clear of other furniture.
        bool CanStand(GameObject piece, out string reason)
        {
            reason = "";
            var area = Footprint(piece);
            var pts = Points();
            if (_closed && pts.Count > 3)
            {
                var polygon = new List<Vector2>(pts);
                polygon.RemoveAt(polygon.Count - 1);
                foreach (var corner in area)
                {
                    if (!InsidePolygon(corner, polygon)) { reason = "Меблі виходять за межі квартири."; return false; }
                }
            }

            for (int i = 0; i < _walls.Count && i + 1 < pts.Count; i++)
            {
                var wall = WallBox(pts[i], pts[i + 1], thickness * 0.5f);
                if (wall != null && Overlap(area, wall)) { reason = "Тут стіна."; return false; }
            }

            foreach (var w in _inner)
            {
                InnerEnds(w, out var a, out var b);
                var wall = WallBox(a, b, w.thickness * 0.5f);
                if (wall != null && Overlap(area, wall)) { reason = "Тут стіна."; return false; }
            }

            if (StairsForbid(area)) { reason = _floorIndex == 0 ? "Тут сходи на 2 поверх." : "Тут сходи вниз."; return false; }

            foreach (var other in _furniture)
            {
                if (other == null || other == piece) continue;
                if (!SameHeight(piece, other)) continue;   // a piece hung high on a wall passes over the low ones, and the other way round
                if (Overlap(area, Footprint(other))) { reason = PieceInTheWay; return false; }
            }

            return true;
        }

        // ---------------------------------------------------------------- carrying, putting down, selecting

        Snapshot _carryBefore;

        void BeginCarry(GameObject piece, bool existing)
        {
            _carry = piece;
            Tidy(piece);
            if (!existing) piece.transform.SetParent(FloorRoot, true);
            _carryExisting = existing;
            _carryBefore = existing ? Take() : null;   // how things were before the move, for Undo
            _carryFromPosition = piece.transform.position;
            _carryFromTurn = piece.transform.eulerAngles.y;
            _carryTurn = _carryFromTurn;
            _carryY = piece.transform.position.y;
            _carryYFree = _carryY;
            _carryManualTurn = false;
            _carryLastValid = piece.transform.position;
            _carryHasValid = existing;
            _selFurniture = existing ? piece : null;
            _menuOpen = false;
            _hoverFurniture = null;
            Version++;
        }

        // Ends the carrying: a piece picked up from the apartment goes back where it was, a new one is dropped.
        void EndCarry(bool message = true)
        {
            if (_carry == null) return;
            bool existing = _carryExisting;
            if (existing)
            {
                _carry.transform.position = _carryFromPosition;
                _carry.transform.rotation = Quaternion.Euler(0f, _carryFromTurn, 0f);
            }
            else
            {
                _info.Remove(_carry);
                Destroy(_carry);
            }

            _carry = null;
            if (message) { _message = existing ? "Повернуто на місце." : "Готово."; _error = false; }
            Version++;
        }

        void SelectFurniture(GameObject piece)
        {
            if (_selFurniture == piece) return;
            _selFurniture = piece;
            if (piece != null)
            {
                _selected = -1;
                _selInner = -1;
                _selOp = false;
                _error = false;
                _message = "Вибрано «" + SelectedFurnitureName + "». Клацніть, щоб перемістити.\nR — повернути на 90°, права кнопка й тягніння — вільно.\nCtrl і мишка вгору-вниз — підняти чи опустити, Delete — видалити.";
            }

            Version++;
        }

        /// <param name="remember">false for the second and later pieces of one command, so that one undo brings them all back.</param>
        void DeleteFurniture(GameObject piece, bool remember = true)
        {
            string name = _info.TryGetValue(piece, out var info) ? info.Title : "";
            if (remember) { if (_carry == piece && _carryExisting && _carryBefore != null) PushSnapshot(_carryBefore); else PushUndo(); }
            if (_carry == piece) _carry = null;
            if (_selFurniture == piece) _selFurniture = null;
            if (_hoverFurniture == piece) _hoverFurniture = null;
            _furniture.Remove(piece);
            _info.Remove(piece);
            Destroy(piece);
            Save();
            _error = false;
            _message = "«" + name + "» видалено.";
            Version++;
        }

        void TurnPlaced(GameObject piece, float angle)
        {
            float before = piece.transform.eulerAngles.y;
            var snapshot = Take();
            piece.transform.rotation = Quaternion.Euler(0f, angle, 0f);
            if (!CanStand(piece, out var reason))
            {
                piece.transform.rotation = Quaternion.Euler(0f, before, 0f);
                Fail("Так не повернути: " + reason);
            }
            else
            {
                PushSnapshot(snapshot);
                Save();
                _error = false;
                _message = "Кут: " + Mathf.Repeat(angle, 360f).ToString("0", CultureInfo.InvariantCulture) + "°.";
            }

            Version++;
        }

        GameObject PickFurniture(Ray ray)
        {
            GameObject best = null;
            float bestDistance = float.MaxValue;
            foreach (var piece in _furniture)
            {
                if (piece == null || !_info.TryGetValue(piece, out var info)) continue;
                var local = new Ray(piece.transform.InverseTransformPoint(ray.origin), piece.transform.InverseTransformDirection(ray.direction));
                if (!info.Local.IntersectRay(local, out float distance)) continue;
                // the distance along the real ray, so it can be compared with the walls
                float world = Vector3.Distance(ray.origin, piece.transform.TransformPoint(local.GetPoint(distance)));
                if (IsHiddenByWall(ray, world)) continue;   // a piece that cannot be seen behind a wall cannot be taken either
                if (world < bestDistance) { bestDistance = world; best = piece; }
            }

            return best;
        }

        // True when a wall stands between the camera and the point at this distance along the ray.
        bool IsHiddenByWall(Ray ray, float distance)
        {
            if (LayerView == 1) return false;   // the walls are see-through there
            foreach (var hit in Physics.RaycastAll(ray, distance - 0.02f))
            {
                var t = hit.collider.transform;
                if ((_wall != null && t.IsChildOf(_wall.transform)) || (_innerObject != null && t.IsChildOf(_innerObject.transform))) return true;
            }

            return false;
        }

        // ---------------------------------------------------------------- frames

        void ShowFrame(GameObject piece, Color color)
        {
            if (piece == null || !_info.TryGetValue(piece, out var info)) return;
            info.FrameMaterial.color = color;
            info.Frame.SetActive(true);
            _framed.Add(piece);
        }

        void RefreshFrames()
        {
            foreach (var piece in _framed)
            {
                if (piece != null && _info.TryGetValue(piece, out var info)) info.Frame.SetActive(false);
            }

            _framed.Clear();
            if (_carry != null) { ShowFrame(_carry, _carryValid ? FrameValid : FrameInvalid); return; }
            if (_selFurniture != null) ShowFrame(_selFurniture, FrameSelected);
            if (_hoverFurniture != null && _hoverFurniture != _selFurniture) ShowFrame(_hoverFurniture, FrameHover);
        }

        // ---------------------------------------------------------------- the mouse and the keys (called first in OnGUI)

        // The Sims way: near a wall the piece turns its back to it, its front looks into the room, and it stands flush.
        bool WallSnap(GameObject piece, Vector2 cursor, out Vector2 position, out float yaw)
        {
            position = cursor;
            yaw = 0f;
            if (!_info.TryGetValue(piece, out var info)) return false;
            var local = info.Local;
            float reach = local.extents.z + 0.45f;
            float best = float.MaxValue;
            Vector2 bestA = default, bestDir = default, bestNormal = default;
            float bestT = 0f, bestHalf = 0f;

            void Consider(Vector2 a, Vector2 b, float half)
            {
                var dir = b - a;
                float len = dir.magnitude;
                if (len < 0.3f) return;
                dir /= len;
                float t = Vector2.Dot(cursor - a, dir);
                if (t < 0f || t > len) return;
                var q = a + dir * t;
                var offset = cursor - q;
                float gap = offset.magnitude - half;
                if (gap > reach || gap >= best) return;
                var normal = new Vector2(-dir.y, dir.x);
                if (Vector2.Dot(normal, offset) < 0f) normal = -normal;
                best = gap; bestA = a; bestDir = dir; bestT = t; bestHalf = half; bestNormal = normal;
            }

            var pts = Points();
            for (int i = 0; i < _walls.Count && i + 1 < pts.Count; i++) Consider(pts[i], pts[i + 1], thickness * 0.5f);
            foreach (var w in _inner) { InnerEnds(w, out var a, out var b); Consider(a, b, w.thickness * 0.5f); }
            if (best == float.MaxValue) return false;

            var n = bestNormal;
            var tangent = new Vector2(n.y, -n.x);
            var surface = bestA + bestDir * bestT + n * (bestHalf + 0.01f);
            position = surface - tangent * local.center.x - n * local.min.z;
            yaw = Mathf.Atan2(n.x, n.y) * Mathf.Rad2Deg;
            return true;
        }

        // Shift: the piece cannot go through a wall, it slides along it. Looks for the nearest standing place between the last good one and the mouse.
        bool SlideAlongWalls()
        {
            var t = _carry.transform;
            var target = t.position;
            var from = _carryLastValid;
            Vector3 best = from;
            float bestDistance = (target - from).sqrMagnitude;
            bool found = false;

            void Try(Vector3 candidate)
            {
                t.position = candidate;
                if (!CanStand(_carry, out _)) return;
                float d = (target - candidate).sqrMagnitude;
                if (!found || d < bestDistance) { best = candidate; bestDistance = d; found = true; }
            }

            Try(new Vector3(target.x, target.y, from.z));   // keep moving along one axis
            Try(new Vector3(from.x, target.y, target.z));   // or along the other
            float lo = 0f, hi = 1f;                          // or stop at the wall on the straight line
            for (int i = 0; i < 10; i++)
            {
                float mid = (lo + hi) * 0.5f;
                t.position = Vector3.Lerp(from, target, mid);
                if (CanStand(_carry, out _)) lo = mid; else hi = mid;
            }

            Try(Vector3.Lerp(from, target, lo));
            t.position = found ? best : from;
            if (found) _carryLastValid = best;
            return found;
        }

        void PlacementGUI()
        {
            if (_doorPick != null || (_furniture.Count == 0 && _carry == null)) return;   // while a door is being hung the furniture waits
            var cam = Camera.main;
            if (cam == null) return;
            var e = Event.current;
            float s = Screen.height / 900f;
            bool overUi = OverUi(e.mousePosition, s);
            bool typing = _editKind != 0 || _roomEdit >= 0 || (TypingInField != null && TypingInField());
            bool canPick = ActiveTool == 0 && _editKind == 0 && _roomEdit < 0 && (_plan2D || _camMode != CamMode.Walk);

            var ray = cam.ScreenPointToRay(new Vector3(e.mousePosition.x, Screen.height - e.mousePosition.y, 0f));

            // Ctrl is followed by its own key events: a repaint does not always tell the modifiers
            if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.LeftControl || e.keyCode == KeyCode.RightControl)) _ctrlHeld = true;
            else if (e.type == EventType.KeyUp && (e.keyCode == KeyCode.LeftControl || e.keyCode == KeyCode.RightControl)) _ctrlHeld = false;
            else if (e.type != EventType.Repaint && e.type != EventType.Layout) _ctrlHeld = e.control;

            if (e.type == EventType.Repaint)
            {
                if (_carry != null)
                {
                    if (_ctrlHeld)
                    {
                        // Ctrl: the mouse moves the piece up and down instead of across the floor
                        if (_liftMouseY >= 0f)
                        {
                            _carryYFree = Mathf.Clamp(_carryYFree + (_liftMouseY - e.mousePosition.y) * 0.004f, 0f, 2.5f);   // not rounded here: a slow mouse moves less than a centimetre a frame
                            _carryY = MagnetHeight(_carry, _carryYFree);
                        }
                        _liftMouseY = e.mousePosition.y;
                        var held = _carry.transform.position;
                        _carry.transform.position = new Vector3(held.x, _carryY, held.z);
                    }
                    else if (!overUi && ray.direction.y < -1e-4f)
                    {
                        _liftMouseY = -1f;
                        // the piece follows the cursor at its own height: a hung piece lands where it is pointed at, not behind it
                        float lift = Mathf.Min(_carryY, ray.origin.y - 0.1f);
                        var hit = ray.origin + ray.direction * ((lift - ray.origin.y) / ray.direction.y);
                        // like in The Sims: a grid, and near a wall the piece turns its back to it and stands flush; Alt places it freely
                        var p = e.alt ? new Vector2(hit.x, hit.z) : SnapPoint(new Vector2(hit.x, hit.z));
                        if (!e.alt && !_carryManualTurn && WallSnap(_carry, p, out var snapped, out var snapYaw)) { p = snapped; _carryTurn = snapYaw; }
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
                    _hoverFurniture = canPick && !overUi && !InfTakesClick(cam, e.mousePosition, s) ? PickFurniture(ray) : null;
                }

                RefreshFrames();
                DrawLevelGuides(cam, e);
            }

            if (e.type == EventType.KeyDown && !typing)
            {
                if (_carry != null && e.keyCode == KeyCode.Escape) { EndCarry(); e.Use(); return; }
                if ((e.keyCode == KeyCode.R || e.keyCode == KeyCode.Period || e.keyCode == KeyCode.Comma) && (_carry != null || _selFurniture != null))
                {
                    float step = e.keyCode == KeyCode.Comma ? -90f : 90f;
                    if (_carry != null) _carryManualTurn = true;
                    UiRotateFurniture(step);
                    e.Use();
                    return;
                }

                if (e.keyCode == KeyCode.PageUp && (_carry != null || _selFurniture != null)) { UiLiftFurniture(0.1f); e.Use(); return; }
                if (e.keyCode == KeyCode.PageDown && (_carry != null || _selFurniture != null)) { UiLiftFurniture(-0.1f); e.Use(); return; }
                if (_carry != null && e.keyCode == KeyCode.Delete)
                {
                    if (_carryExisting) DeleteFurniture(_carry); else EndCarry();
                    e.Use();
                    return;
                }
            }

            if (_pressPiece != null)
            {
                // the right button is held on a piece: dragging sideways turns it; the left button only picks it up
                if (e.type == EventType.MouseDrag && e.button == _pressButton)
                {
                    if (_pressButton == 1)
                    {
                        if (!_pressTurning && Mathf.Abs(e.mousePosition.x - _pressMouse.x) > 6f) { _pressTurning = true; _pressBefore = Take(); }
                        if (_pressTurning)
                        {
                            float a = Mathf.Round((_pressAngle - (e.mousePosition.x - _pressMouse.x) * 0.7f) / 5f) * 5f;
                            _pressPiece.transform.rotation = Quaternion.Euler(0f, a, 0f);
                            if (CanStand(_pressPiece, out _)) _turnValidAngle = a;
                            else _pressPiece.transform.rotation = Quaternion.Euler(0f, _turnValidAngle, 0f);
                        }
                    }

                    e.Use();
                    return;
                }

                if (e.rawType == EventType.MouseUp && e.button == _pressButton)
                {
                    var piece = _pressPiece;
                    _pressPiece = null;
                    if (_pressButton == 1)
                    {
                        if (_pressTurning)
                        {
                            PushSnapshot(_pressBefore);
                            Save();
                            _error = false;
                            _message = "Кут: " + Mathf.Repeat(piece.transform.eulerAngles.y, 360f).ToString("0", CultureInfo.InvariantCulture) + "°.";
                        }
                        else _menuOpen = true;   // a plain right click opens its small window

                        Version++;
                    }
                    else BeginCarry(piece, true);

                    e.Use();
                    return;
                }
            }

            if (e.type != EventType.MouseDown || overUi) return;

            if (_carry != null)
            {
                if (e.button == 1) { EndCarry(); e.Use(); return; }
                if (e.button != 0) return;
                if (!_carryValid)
                {
                    CanStand(_carry, out var reason);
                    _error = true;
                    _message = "Сюди не можна: " + reason;
                    Version++;
                }
                else if (_carryExisting)
                {
                    var moved = _carry;
                    if (_carryBefore != null) PushSnapshot(_carryBefore);
                    _carry = null;
                    Save();
                    _error = false;
                    _message = "Переміщено.";
                    FurnitureObstruction(moved);
                    Version++;
                }
                else
                {
                    // put down: one piece per pick, nothing stays on the cursor
                    var placed = _carry;
                    PushUndo();
                    AddPiece(placed);
                    Save();
                    _error = false;
                    _message = "«" + _info[placed].Title + "» поставлено. Права кнопка миші на меблях: повернути або видалити.";
                    FurnitureObstruction(placed);
                    _carry = null;
                    if (e.shift)
                    {
                        // Shift: one more of the same stays on the cursor, as in The Sims
                        BeginCarry(CopyOf(placed), false);
                        _message = "«" + _info[placed].Title + "» поставлено. Тримайте Shift, щоб ставити ще такі самі; Esc закінчує.";
                    }

                    Version++;
                }

                e.Use();
                return;
            }

            if (e.button == 1 && canPick)
            {
                // right button on a piece: hold and drag to turn it; a plain click opens its small window (height, delete)
                var rightPicked = PickFurniture(ray);
                if (rightPicked == null) { _menuOpen = false; Version++; return; }
                SelectFurniture(rightPicked);
                _pressPiece = rightPicked;
                _pressButton = 1;
                _pressMouse = e.mousePosition;
                _pressAngle = rightPicked.transform.eulerAngles.y;
                _turnValidAngle = _pressAngle;
                _pressTurning = false;
                e.Use();
                return;
            }

            if (e.button != 0 || !canPick) return;
            if (InfTakesClick(cam, e.mousePosition, s))
            {
                if (_selFurniture != null) SelectFurniture(null);
                return;   // InfraGUI takes it
            }

            var picked = PickFurniture(ray);
            if (picked != null)
            {
                SelectFurniture(picked);
                _pressPiece = picked;
                _pressButton = 0;
                _pressMouse = e.mousePosition;
                _pressAngle = picked.transform.eulerAngles.y;
                _turnValidAngle = _pressAngle;
                _pressTurning = false;
                e.Use();
            }
            else if (_selFurniture != null)
            {
                SelectFurniture(null);
            }
        }
    }
}
