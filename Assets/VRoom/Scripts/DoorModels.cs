using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

[assembly: InternalsVisibleTo("Assembly-CSharp-Editor")]   // DoorPictures

namespace VRoom
{
    /// <summary>
    /// The models of the room doors, each cut to the doorway it hangs in. A model has three objects (see Blender/make_doors.py): the
    /// leaf, the handle and the frame. Only the middle of the leaf and of the frame is stretched, so the stiles and the mouldings keep
    /// their width; the handle keeps its size, its height and its distance to the free edge; the frame follows the thickness of the wall.
    /// The axes of a cut mesh are those of a leaf in VRoom: z runs along it away from the hinge, y is up, x is across it.
    /// </summary>
    sealed class DoorModels : IDisposable
    {
        public enum Part { Leaf, Handle, Frame }

        // the sizes of the models
        const float Length = 0.87f, Height = 2.07f, HalfWall = 0.075f;
        const float Edge = 0.16f;       // this much at every side is moved, not stretched
        const int Spare = 40;           // cut meshes kept, so moving a wall does not cut them again

        sealed class Piece { public Part part; public Mesh mesh; public Vector3[] points; public Material[] materials; }
        sealed class Model { public GLTFast.GltfImport import; public List<Piece> pieces; public readonly Dictionary<Material, Material> paint = new Dictionary<Material, Material>(); }

        public sealed class Cut
        {
            public readonly List<(Part part, Mesh mesh, Material[] materials)> pieces = new List<(Part, Mesh, Material[])>();
            public int users;           // the doors that show it now
        }

        readonly Dictionary<string, Model> _models = new Dictionary<string, Model>();
        readonly Dictionary<(string, int, int, int), Cut> _cuts = new Dictionary<(string, int, int, int), Cut>();
        bool _disposed;

        /// <summary>Grows when a model has come: the doors that wait for it can be dressed.</summary>
        public int Loaded { get; private set; }

        /// <summary>The door cut to a leaf of this length and height in a wall of this half thickness, or null while it is on its way.</summary>
        public Cut Fit(string style, float length, float height, float halfWall)
        {
            if (!_models.TryGetValue(style, out var model))
            {
                model = _models[style] = new Model();
                Load(style, model);
            }

            if (model.pieces == null) return null;
            var key = (style, Mathf.RoundToInt(length * 1000f), Mathf.RoundToInt(height * 1000f), Mathf.RoundToInt(halfWall * 1000f));
            if (_cuts.TryGetValue(key, out var cut)) return cut;
            if (_cuts.Count >= Spare) DropUnused();
            cut = new Cut();
            foreach (var piece in model.pieces)
            {
                var mesh = UnityEngine.Object.Instantiate(piece.mesh);
                mesh.name = "Door " + piece.part;
                var points = (Vector3[])piece.points.Clone();
                for (int i = 0; i < points.Length; i++) points[i] = Place(piece.part, points[i], length, height, halfWall);
                mesh.vertices = points;
                mesh.RecalculateBounds();
                cut.pieces.Add((piece.part, mesh, piece.materials));
            }

            return _cuts[key] = cut;
        }

        static Vector3 Place(Part part, Vector3 p, float length, float height, float halfWall)
        {
            if (part == Part.Handle)
            {
                p.z += length - Length;
                if (height < 1.4f) p.y *= height / Height;   // a low door: the handle goes down with it
                return p;
            }

            p.z = Stretch(p.z, Length, length);
            p.y = Stretch(p.y, Height, height);
            if (part == Part.Frame) p.x += Mathf.Sign(p.x) * (halfWall - HalfWall);
            return p;
        }

        // From a size to another one: the ends keep their shape, the middle takes the difference.
        static float Stretch(float v, float from, float to)
        {
            if (to < Edge * 2.5f) return v * to / from;
            if (v <= Edge) return v;
            if (v >= from - Edge) return v + to - from;
            return Edge + (v - Edge) * (to - Edge * 2f) / (from - Edge * 2f);
        }

        async void Load(string style, Model model)
        {
            GameObject holder = null;
            try
            {
                var import = new GLTFast.GltfImport();
                model.import = import;
                if (!await import.Load(DoorCatalog.Address(style))) throw new Exception("файл моделі не відкрився");
                if (_disposed) return;
                holder = new GameObject("Door model");
                holder.SetActive(false);
                if (!await import.InstantiateMainSceneAsync(holder.transform)) throw new Exception("модель не вдалося створити");
                if (_disposed || holder == null) return;

                var pieces = new List<Piece>();
                foreach (var filter in holder.GetComponentsInChildren<MeshFilter>(true))
                {
                    var renderer = filter.GetComponent<MeshRenderer>();
                    if (renderer == null || filter.sharedMesh == null) continue;
                    var into = holder.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                    var mesh = UnityEngine.Object.Instantiate(filter.sharedMesh);
                    var points = mesh.vertices;
                    var normals = mesh.normals;
                    for (int i = 0; i < points.Length; i++) points[i] = Turn(into.MultiplyPoint3x4(points[i]));
                    for (int i = 0; i < normals.Length; i++) normals[i] = Turn(into.MultiplyVector(normals[i])).normalized;
                    mesh.vertices = points;
                    mesh.normals = normals;
                    pieces.Add(new Piece { part = PartOf(filter.transform, holder.transform), mesh = mesh, points = points, materials = Array.ConvertAll(renderer.sharedMaterials, m => Painted(model, m)) });
                }

                if (pieces.Count == 0) throw new Exception("у моделі немає геометрії");
                model.pieces = pieces;
                Loaded++;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("Не вдалося завантажити двері «" + style + "»: " + exception.Message);   // the doorway keeps the plain door
            }
            finally
            {
                if (holder != null) UnityEngine.Object.Destroy(holder);
                if (_disposed) model.import?.Dispose();
            }
        }

        static Material Painted(Model model, Material m)
        {
            if (!model.paint.TryGetValue(m, out var paint)) model.paint[m] = paint = DoorPaint.Of(m);
            return paint;
        }

        // The model lies along -x; a leaf of VRoom runs along z.
        static Vector3 Turn(Vector3 p) => new Vector3(p.z, p.y, -p.x);

        static Part PartOf(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
            {
                if (t.name.StartsWith("Door_Handle", StringComparison.Ordinal)) return Part.Handle;
                if (t.name.StartsWith("Door_Frame", StringComparison.Ordinal)) return Part.Frame;
            }

            return Part.Leaf;
        }

        void DropUnused()
        {
            var old = new List<(string, int, int, int)>();
            foreach (var pair in _cuts) if (pair.Value.users <= 0) old.Add(pair.Key);
            foreach (var key in old)
            {
                foreach (var piece in _cuts[key].pieces) UnityEngine.Object.Destroy(piece.mesh);
                _cuts.Remove(key);
            }
        }

        public void Dispose()
        {
            _disposed = true;
            foreach (var cut in _cuts.Values) foreach (var piece in cut.pieces) UnityEngine.Object.Destroy(piece.mesh);
            _cuts.Clear();
            foreach (var model in _models.Values)
            {
                if (model.pieces == null) continue;   // still loading: it is dropped when it comes
                foreach (var piece in model.pieces) UnityEngine.Object.Destroy(piece.mesh);
                foreach (var paint in model.paint.Values) UnityEngine.Object.Destroy(paint);
                model.import.Dispose();
            }

            _models.Clear();
        }
    }
}
