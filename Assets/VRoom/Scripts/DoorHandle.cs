using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The lever handle of a room door, on both faces of the leaf: a round plate, a neck and a lever that points to the hinge.
    /// One mesh and one material serve every door. The axes are those of the leaf: z runs along it away from the hinge, y is up,
    /// x is across it; the zero is the middle of the leaf where the handle turns.
    /// </summary>
    static class DoorHandle
    {
        const float LeafHalf = 0.02f;       // half of the thickness of a leaf
        const float FromFloor = 1f;         // the usual height of a handle
        const float FromEdge = 0.06f;       // from the edge of the leaf to the middle of the plate
        const float Lever = 0.12f;          // from the neck to the end of the lever
        const float Reach = 0.045f;         // how far the lever stands off the leaf
        const float Thick = 0.009f;         // half of the thickness of the neck and the lever
        const float Bend = 0.016f;
        const int Round = 16;

        static Mesh _mesh;

        /// <summary>Puts a handle on a leaf of this length and height that hangs on this hinge.</summary>
        public static void Add(Transform hinge, float length, float height)
        {
            if (length < 0.3f || height < 0.5f) return;   // a hatch, not a door
            var go = new GameObject("Handle", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(hinge, false);
            go.transform.localPosition = new Vector3(0f, Mathf.Min(FromFloor, height * 0.5f), length - FromEdge);
            go.GetComponent<MeshFilter>().sharedMesh = Shape();
            go.GetComponent<MeshRenderer>().sharedMaterial = DoorPaint.Steel;
        }

        static Mesh Shape()
        {
            if (_mesh != null) return _mesh;
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var t = new List<int>();

            // A ring of points round a line, and the skin between it and the ring before it.
            void Ring(Vector3 at, Vector3 u, Vector3 w, float r, Vector3 along, float lean, bool join)
            {
                int first = v.Count;
                for (int i = 0; i <= Round; i++)
                {
                    float a = Mathf.PI * 2f * i / Round;
                    var o = u * Mathf.Cos(a) + w * Mathf.Sin(a);
                    v.Add(at + o * r);
                    n.Add((o * (1f - Mathf.Abs(lean)) + along * lean).normalized);
                }

                if (!join) return;
                for (int i = 0; i < Round; i++)
                {
                    int a = first - Round - 1 + i, b = first + i;
                    Triangle(a, a + 1, b + 1);
                    Triangle(a, b + 1, b);
                }
            }

            // The side that is seen is the one the normals point to.
            void Triangle(int a, int b, int c)
            {
                bool front = Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), n[a] + n[b] + n[c]) >= 0f;
                t.Add(a); t.Add(front ? b : c); t.Add(front ? c : b);
            }

            foreach (float face in new[] { 1f, -1f })
            {
                Vector3 outward = Vector3.right * face, up = Vector3.up, back = Vector3.back;

                // the plate, with a soft edge
                Ring(outward * LeafHalf, up, back, 0.026f, outward, 0f, false);
                Ring(outward * (LeafHalf + 0.006f), up, back, 0.026f, outward, 0f, true);
                Ring(outward * (LeafHalf + 0.006f), up, back, 0.026f, outward, 0.3f, false);
                Ring(outward * (LeafHalf + 0.009f), up, back, 0.023f, outward, 0.7f, true);
                Ring(outward * (LeafHalf + 0.009f), up, back, 0.023f, outward, 1f, false);
                Ring(outward * (LeafHalf + 0.009f), up, back, 0.001f, outward, 1f, true);

                // the neck goes out, bends towards the hinge and becomes the lever, which ends round
                float far = LeafHalf + Reach;
                Ring(outward * (LeafHalf + 0.008f), up, back, Thick, outward, 0f, false);
                for (int i = 0; i <= 6; i++)
                {
                    float a = Mathf.PI * 0.5f * i / 6f;
                    var at = outward * (far - Bend + Bend * Mathf.Sin(a)) + back * (Bend - Bend * Mathf.Cos(a));
                    var side = back * Mathf.Cos(a) - outward * Mathf.Sin(a);
                    Ring(at, up, side, Thick, back, 0f, true);
                }

                for (int i = 0; i <= 5; i++)
                {
                    float a = Mathf.PI * 0.5f * i / 5f;
                    Ring(outward * far + back * (Lever - Thick + Thick * Mathf.Sin(a)), up, -outward, Mathf.Max(0.0005f, Thick * Mathf.Cos(a)), back, Mathf.Sin(a), true);
                }
            }

            _mesh = new Mesh { name = "Door handle" };
            _mesh.SetVertices(v);
            _mesh.SetNormals(n);
            _mesh.SetTriangles(t, 0);
            _mesh.RecalculateBounds();
            return _mesh;
        }
    }
}
