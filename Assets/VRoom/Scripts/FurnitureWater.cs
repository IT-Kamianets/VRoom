using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The water of a tap or a shower: a stream from the mouth down to the basin, drops where it falls, and in a bath the water that
    /// rises while it runs and goes away afterwards.
    /// </summary>
    public sealed class FurnitureWater : MonoBehaviour
    {
        const int Drops = 10, Jets = 28;
        const float FillSeconds = 14f, DrainSeconds = 9f;

        static Material _stream, _pool;
        static Mesh _tube, _ball;

        readonly List<Transform> _jets = new List<Transform>(), _drops = new List<Transform>();
        readonly List<Vector3> _from = new List<Vector3>(), _speed = new List<Vector3>();
        readonly List<float> _age = new List<float>();
        Transform _moving, _bath;
        Vector3 _mouth;
        float _floor, _level, _poolLow, _poolHigh, _run;
        bool _shower;

        public bool Runs { get; private set; }

        public static FurnitureWater Toggle(GameObject piece, FurnitureUse use, Bounds local)
        {
            var water = piece.GetComponent<FurnitureWater>();
            if (water == null)
            {
                water = piece.AddComponent<FurnitureWater>();
                water.Begin(piece, use, local);
            }

            water.Runs = !water.Runs;
            water.enabled = true;
            return water;
        }

        /// <summary>No water at once (the piece is picked up).</summary>
        public void StopNow()
        {
            Runs = false;
            _run = _level = 0f;
            Place();
            enabled = false;
        }

        void Begin(GameObject piece, FurnitureUse use, Bounds local)
        {
            if (_stream == null) _stream = Paint(new Color(0.78f, 0.90f, 1f, 0.55f));
            if (_pool == null) _pool = Paint(new Color(0.55f, 0.78f, 0.90f, 0.42f));
            if (_tube == null) _tube = Tube();
            if (_ball == null) _ball = Ball();
            _shower = use.shower;
            var tap = use.tap.Value;
            _mouth = FurnitureUse.At(local, tap.x, tap.y, tap.z);
            _floor = Mathf.Max(FurnitureUse.Below(piece, _mouth + Vector3.down * 0.04f) ?? _mouth.y - 0.25f, local.min.y);

            _moving = new GameObject("Water").transform;
            _moving.SetParent(piece.transform, false);
            if (_shower)
                for (int i = 0; i < Jets; i++)
                {
                    // the holes of the head lie in a spiral
                    float r = 0.10f * Mathf.Sqrt((i + 0.5f) / Jets), a = i * 2.39996f;
                    AddJet(new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r), 0.0022f);
                }
            else AddJet(Vector3.zero, use.bath ? 0.011f : 0.0075f);

            for (int i = 0; i < Drops * (_shower ? 3 : 1); i++)
            {
                var drop = Make("Drop", _ball, _stream, _moving);
                drop.localScale = Vector3.one * Random.Range(0.005f, 0.010f);
                _drops.Add(drop);
                _from.Add(Vector3.zero);
                _speed.Add(Vector3.zero);
                _age.Add(Random.Range(-0.3f, 0f));
            }

            if (use.bath)
            {
                _poolLow = _floor + 0.004f;
                _poolHigh = Mathf.Lerp(_floor, FurnitureUse.At(local, 0f, 0.65f, 0f).y, 0.66f);
                _bath = Make("Bath water", Pool(local.size.x * 0.84f, local.size.z * 0.72f, 0.13f), _pool, piece.transform);
                _bath.localPosition = new Vector3(local.center.x, _poolLow, local.center.z);
            }

            Place();
        }

        static Material Paint(Color color)
        {
            var shader = Resources.Load<Shader>("Water");
            return shader != null ? new Material(shader) { color = color } : VrPaint.Clear(color);
        }

        void AddJet(Vector3 at, float radius)
        {
            var jet = Make("Jet", _tube, _stream, _moving);
            jet.localPosition = _mouth + at;
            jet.localScale = new Vector3(radius, 1f, radius);
            _jets.Add(jet);
        }

        static Transform Make(string name, Mesh mesh, Material material, Transform parent)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        void Update()
        {
            FramePacer.Moves();
            float dt = Time.deltaTime;
            _run = Mathf.MoveTowards(_run, Runs ? 1f : 0f, dt * 5f);
            if (_bath != null) _level = Mathf.MoveTowards(_level, Runs ? 1f : 0f, dt / (Runs ? FillSeconds : DrainSeconds));
            Place();
            if (!Runs && _run <= 0f && _level <= 0f) enabled = false;
        }

        void Place()
        {
            float surface = _bath != null ? Mathf.Max(_floor, Mathf.Lerp(_poolLow, _poolHigh, _level)) : _floor;
            _moving.gameObject.SetActive(_run > 0f);
            if (_bath != null)
            {
                _bath.gameObject.SetActive(_level > 0.001f);
                var at = _bath.localPosition;
                _bath.localPosition = new Vector3(at.x, surface + (_run > 0f ? Mathf.Sin(Time.time * 5f) * 0.0012f : 0f), at.z);
            }

            if (_run <= 0f) return;
            float fall = _mouth.y - surface;
            for (int i = 0; i < _jets.Count; i++)
            {
                // the stream starts at the mouth and trembles a little
                var s = _jets[i].localScale;
                float thick = (_shower ? 0.0022f : _bath != null ? 0.011f : 0.0075f) * (1f + 0.10f * Mathf.Sin(Time.time * 23f + i * 1.7f));
                _jets[i].localScale = new Vector3(thick, fall * _run, thick);
            }

            for (int i = 0; i < _drops.Count; i++)
            {
                _age[i] += Time.deltaTime;
                float y = _speed[i].y * _age[i] - 4.9f * _age[i] * _age[i];
                if (_age[i] >= 0f && (_speed[i] == Vector3.zero || y < 0f))
                {
                    var jet = _jets[Random.Range(0, _jets.Count)].localPosition;
                    var way = Random.insideUnitCircle * 0.35f;
                    _from[i] = new Vector3(jet.x, surface + 0.004f, jet.z);
                    _speed[i] = new Vector3(way.x, Random.Range(0.35f, 0.8f), way.y);
                    _age[i] = 0f;
                    y = 0f;
                }

                _drops[i].gameObject.SetActive(_speed[i] != Vector3.zero && _run >= 1f);
                _drops[i].localPosition = _from[i] + new Vector3(_speed[i].x * _age[i], y, _speed[i].z * _age[i]);
            }
        }

        // ---------------------------------------------------------------- shapes

        // A stream one unit long that hangs down from its origin, a little thinner at the end, as falling water is.
        static Mesh Tube()
        {
            const int Around = 10;
            var v = new Vector3[Around * 2];
            var t = new List<int>();
            for (int i = 0; i < Around; i++)
            {
                float a = i * Mathf.PI * 2f / Around;
                v[i] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                v[i + Around] = new Vector3(Mathf.Cos(a) * 0.7f, -1f, Mathf.Sin(a) * 0.7f);
                int j = (i + 1) % Around;
                t.AddRange(new[] { i, j, i + Around, j, j + Around, i + Around });
            }

            var mesh = new Mesh { name = "Stream", vertices = v, triangles = t.ToArray() };
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh Ball()
        {
            var v = new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
            for (int i = 0; i < v.Length; i++) v[i] *= 0.5f;
            var mesh = new Mesh { name = "Drop", vertices = v, triangles = new[] { 0, 4, 3, 0, 3, 5, 0, 5, 2, 0, 2, 4, 1, 3, 4, 1, 5, 3, 1, 2, 5, 1, 4, 2 } };
            mesh.RecalculateBounds();
            return mesh;
        }

        // The flat surface of the water, with round corners like the bath.
        static Mesh Pool(float wide, float deep, float round)
        {
            var v = new List<Vector3> { Vector3.zero };
            for (int c = 0; c < 4; c++)
            {
                float cx = (c == 0 || c == 3 ? 1f : -1f) * (wide * 0.5f - round), cz = (c < 2 ? 1f : -1f) * (deep * 0.5f - round);
                for (int i = 0; i <= 6; i++)
                {
                    float a = (c * 90f + i * 15f) * Mathf.Deg2Rad;
                    v.Add(new Vector3(cx + Mathf.Cos(a) * round, 0f, cz + Mathf.Sin(a) * round));
                }
            }

            var t = new List<int>();
            for (int i = 1; i < v.Count; i++) t.AddRange(new[] { 0, i + 1 < v.Count ? i + 1 : 1, i });
            var mesh = new Mesh { name = "Bath water" };
            mesh.SetVertices(v);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
