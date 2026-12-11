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
            public bool WallMounted;             // a shelf: hangs on a wall at a height instead of standing on the floor
        }

        static readonly Color FrameHover = new Color(0.85f, 0.80f, 1f);
        static readonly Color FrameSelected = new Color(0.58f, 0.40f, 0.96f);
        static readonly Color FrameValid = new Color(0.40f, 0.85f, 0.55f);
        static readonly Color FrameInvalid = new Color(1f, 0.35f, 0.35f);

        readonly Dictionary<GameObject, FurnitureInfo> _info = new Dictionary<GameObject, FurnitureInfo>();
        readonly List<GameObject> _furniture = new List<GameObject>();
        readonly List<GameObject> _framed = new List<GameObject>();
        readonly List<GLTFast.GltfImport> _imports = new List<GLTFast.GltfImport>();

        GameObject _carry;                   // the piece on the cursor
        bool _carryExisting;                 // picked up from the apartment (else new from the catalog)
        Vector3 _carryFromPosition;
        float _carryFromTurn;
        float _carryTurn;
        float _carryY;                       // how high above the floor the carried piece hangs (a wall cabinet)
        Vector3 _carryLastValid;             // the last place of the carried piece where it could stand (Shift slides along walls from it)
        bool _carryHasValid;
        int _pressButton;
        bool _carryManualTurn;               // the person turned the piece by hand: it no longer turns itself to a wall
        bool _carryValid;
        GameObject _selFurniture;
        GameObject _hoverFurniture;
        bool _loadingModel;

        /// <summary>True while a model is being downloaded or carried by the mouse.</summary>
        public bool PlacingModel => _loadingModel || _carry != null;

        void OnDestroy()
        {
            foreach (var import in _imports) import.Dispose();
            _imports.Clear();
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
            if (_carry != null) { _carryY = Mathf.Clamp(_carryY + delta, 0f, 2.5f); return; }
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

        /// <summary>Pieces that are made by the program itself (no download): shelves that hang on a wall.</summary>
        public static readonly string[][] BuiltInPieces =
        {
            new[] { "Полиця 60 см", "builtin:shelf:0.6" },
            new[] { "Полиця 90 см", "builtin:shelf:0.9" },
            new[] { "Полиця 120 см", "builtin:shelf:1.2" },
        };

        const float ShelfHeight = 1.4f;   // where a new shelf hangs, in metres above the floor

        GameObject MakeShelf(string title, string url)
        {
            float width = 0.9f;
            var parts = url.Split(':');
            if (parts.Length > 2) float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out width);
            const float depth = 0.25f, thick = 0.035f;
            var root = new GameObject("Furniture " + title);
            root.transform.SetParent(transform, false);
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var wood = new Material(shader) { color = new Color(0.72f, 0.55f, 0.36f) };
            var board = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(board.GetComponent<Collider>());
            board.name = "Board";
            board.transform.SetParent(root.transform, false);
            board.transform.localScale = new Vector3(width, thick, depth);
            board.transform.localPosition = new Vector3(0f, thick * 0.5f, 0f);
            board.GetComponent<Renderer>().sharedMaterial = wood;
            // two small brackets under the board, against the wall
            for (int i = -1; i <= 1; i += 2)
            {
                var bracket = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(bracket.GetComponent<Collider>());
                bracket.name = "Bracket";
                bracket.transform.SetParent(root.transform, false);
                bracket.transform.localScale = new Vector3(0.025f, 0.09f, depth * 0.8f);
                bracket.transform.localPosition = new Vector3(i * (width * 0.5f - 0.08f), -0.045f, -depth * 0.1f);
                bracket.GetComponent<Renderer>().sharedMaterial = wood;
            }

            var local = new Bounds(new Vector3(0f, thick * 0.5f - 0.04f, 0f), new Vector3(width, thick + 0.09f, depth));
            var info = new FurnitureInfo { Title = title, Url = url, Local = local, WallMounted = true };
            info.Frame = MakeFrame(root.transform, local, out info.FrameMaterial);
            _info[root] = info;
            return root;
        }

        public async void PlaceModel(string title, string url)
        {
            if (!Ready || _walls.Count == 0) { Fail("Спочатку побудуйте стіни квартири."); Version++; return; }
            if (_loadingModel || string.IsNullOrEmpty(url)) return;
            EndCarry(false);
            SelectFurniture(null);
            _loadingModel = true;
            _error = false;
            _message = "Завантажуємо «" + title + "»…";
            Version++;

            try
            {
                var root = await LoadPiece(title, url);
                if (this == null) return;
                BeginCarry(root, false);
                _message = "«" + title + "»: клацніть, щоб поставити. , і . повертають, Esc: закінчити.";
            }
            catch (Exception exception)
            {
                _error = true;
                _message = "Не вдалося завантажити «" + title + "»: " + exception.Message;
            }
            finally
            {
                _loadingModel = false;
                Version++;
            }
        }

        readonly Dictionary<string, GLTFast.GltfImport> _importCache = new Dictionary<string, GLTFast.GltfImport>();

        // Downloads a model (once per address) and makes a piece of furniture from it, standing at the origin.
        async System.Threading.Tasks.Task<GameObject> LoadPiece(string title, string url)
        {
            if (url != null && url.StartsWith("builtin:")) return MakeShelf(title, url);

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

        // ---------------------------------------------------------------- saving in the project

        [Serializable] class Piece { public string title, url; public float x, z, angle, y; }

        int _restoreToken;
        int _restoring;

        /// <summary>True while the saved furniture of the opened project is still being downloaded.</summary>
        bool FurnitureLoading => _restoring > 0;

        List<Piece> CollectFurniture()
        {
            var list = new List<Piece>();
            foreach (var piece in _furniture)
            {
                if (piece == null || !_info.TryGetValue(piece, out var info)) continue;
                var p = piece.transform.position;
                list.Add(new Piece { title = info.Title, url = info.Url, x = p.x, y = p.y, z = p.z, angle = piece.transform.eulerAngles.y });
            }

            list.AddRange(_failedPieces);   // pieces that could not be downloaded now (no connection) stay in the project
            return list;
        }

        readonly List<Piece> _failedPieces = new List<Piece>();

        // Removes all furniture of the project that was open (and stops restoring it).
        void ClearFurniture()
        {
            _restoreToken++;
            _restoring = 0;
            _loadingModel = false;
            _failedPieces.Clear();
            if (_carry != null) { _info.Remove(_carry); Destroy(_carry); }
            _carry = null;
            _selFurniture = null;
            _hoverFurniture = null;
            foreach (var piece in _furniture) { if (piece != null) Destroy(piece); }
            _furniture.Clear();
            _info.Clear();
            _framed.Clear();
        }

        // Puts the saved furniture back, one piece after another (the same model is downloaded once).
        async void RestoreFurniture(List<Piece> saved)
        {
            if (saved == null || saved.Count == 0) return;
            int token = ++_restoreToken;
            var pieces = new List<Piece>(saved);
            _restoring = pieces.Count;
            _loadingModel = true;
            Version++;
            int failed = 0;
            try
            {
                foreach (var piece in pieces)
                {
                    GameObject root = null;
                    try { root = await LoadPiece(piece.title, piece.url); }
                    catch (Exception exception) { failed++; _failedPieces.Add(piece); Debug.LogWarning("Не вдалося відновити «" + piece.title + "»: " + exception.Message); }
                    if (this == null) return;
                    if (token != _restoreToken) { if (root != null) { Destroy(root); } return; }
                    if (root != null)
                    {
                        root.transform.SetPositionAndRotation(new Vector3(piece.x, piece.y, piece.z), Quaternion.Euler(0f, piece.angle, 0f));
                        _furniture.Add(root);
                    }

                    _restoring--;
                    Version++;
                }
            }
            finally
            {
                if (token == _restoreToken)
                {
                    _restoring = 0;
                    _loadingModel = false;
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
            material = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default"));
            material.color = FrameSelected;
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
            var old = _info[source];
            var frame = copy.transform.Find("SelectionFrame");
            if (frame != null) Destroy(frame.gameObject);
            var info = new FurnitureInfo { Title = old.Title, Url = old.Url, Local = old.Local, WallMounted = old.WallMounted };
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

            foreach (var other in _furniture)
            {
                if (other == null || other == piece) continue;
                if ((_info[piece].WallMounted || _info[other].WallMounted) && Mathf.Abs(piece.transform.position.y - other.transform.position.y) > 0.25f) continue;   // a shelf hangs above or below the other piece
                if (Overlap(area, Footprint(other))) { reason = "Тут уже стоять інші меблі."; return false; }
            }

            return true;
        }

        // ---------------------------------------------------------------- carrying, putting down, selecting

        Snapshot _carryBefore;

        void BeginCarry(GameObject piece, bool existing)
        {
            _carry = piece;
            _carryExisting = existing;
            _carryBefore = existing ? Take() : null;   // how things were before the move, for Undo
            _carryFromPosition = piece.transform.position;
            _carryFromTurn = piece.transform.eulerAngles.y;
            _carryTurn = _carryFromTurn;
            _carryY = piece.transform.position.y;
            if (!existing && _info.TryGetValue(piece, out var carried) && carried.WallMounted) _carryY = ShelfHeight;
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
                _message = "Вибрано «" + SelectedFurnitureName + "». Клацніть, щоб перемістити. R або , . повертають на 90°; права кнопка та тягніння повертає вільно; PageUp/PageDown піднімають; Delete видаляє.";
            }

            Version++;
        }

        void DeleteFurniture(GameObject piece)
        {
            string name = _info.TryGetValue(piece, out var info) ? info.Title : "";
            if (_carry == piece && _carryExisting && _carryBefore != null) PushSnapshot(_carryBefore); else PushUndo();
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
                if (info.Local.IntersectRay(local, out float distance) && distance < bestDistance) { bestDistance = distance; best = piece; }
            }

            return best;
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
            float reach = info.WallMounted ? 4f : local.extents.z + 0.45f;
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
                if (info.WallMounted) t = len > local.size.x + 0.1f ? Mathf.Clamp(t, local.extents.x + 0.05f, len - local.extents.x - 0.05f) : len * 0.5f;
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
            if (_furniture.Count == 0 && _carry == null) return;
            var cam = Camera.main;
            if (cam == null) return;
            var e = Event.current;
            float s = Screen.height / 900f;
            bool overUi = OverUi(e.mousePosition, s);
            bool typing = _editKind != 0 || _roomEdit >= 0 || (TypingInField != null && TypingInField());
            bool canPick = ActiveTool == 0 && _editKind == 0 && _roomEdit < 0 && (_plan2D || _camMode != CamMode.Walk);

            var ray = cam.ScreenPointToRay(new Vector3(e.mousePosition.x, Screen.height - e.mousePosition.y, 0f));

            if (e.type == EventType.Repaint)
            {
                if (_carry != null)
                {
                    if (!overUi && ray.direction.y < -1e-4f)
                    {
                        var hit = ray.origin + ray.direction * (-ray.origin.y / ray.direction.y);
                        // like in The Sims: a grid, and near a wall the piece turns its back to it and stands flush; Alt places it freely
                        var p = e.alt ? new Vector2(hit.x, hit.z) : SnapPoint(new Vector2(hit.x, hit.z));
                        if (!e.alt && (!_carryManualTurn || (_info.TryGetValue(_carry, out var mounted) && mounted.WallMounted)) && WallSnap(_carry, p, out var snapped, out var snapYaw)) { p = snapped; _carryTurn = snapYaw; }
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
                    _hoverFurniture = canPick && !overUi ? PickFurniture(ray) : null;
                }

                RefreshFrames();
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
                    if (_carryBefore != null) PushSnapshot(_carryBefore);
                    _carry = null;
                    Save();
                    _error = false;
                    _message = "Переміщено.";
                    Version++;
                }
                else
                {
                    // put down: one piece per pick, nothing stays on the cursor
                    var placed = _carry;
                    PushUndo();
                    _furniture.Add(placed);
                    Save();
                    _error = false;
                    _message = "«" + _info[placed].Title + "» поставлено. Права кнопка миші на меблях: повернути або видалити.";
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
