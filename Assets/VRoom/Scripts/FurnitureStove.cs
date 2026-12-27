using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The burners of a stove: blue tongues of gas round a burner, or the coil of an electric ring that slowly gets red-hot and slowly
    /// cools down. Every burner is lit by itself (<see cref="FurnitureUse.burners"/>).
    /// </summary>
    public sealed class FurnitureStove : MonoBehaviour
    {
        const int Tongues = 24;
        const float LightSeconds = 0.45f, OutSeconds = 0.18f, HeatSeconds = 4f, CoolSeconds = 7f;

        static readonly Dictionary<float, Mesh> Flames = new Dictionary<float, Mesh>();   // by the radius of the burner
        static Mesh _disc;
        static readonly int LevelId = Shader.PropertyToID("_Level"), HeatId = Shader.PropertyToID("_Heat");

        sealed class Burner
        {
            public bool gas, on;
            public float level;           // 0 = out or cold, 1 = burns fully or red-hot
            public GameObject root;
            public Material flame, glow;
        }

        readonly List<Burner> _burners = new List<Burner>();

        /// <summary>Is this burner on (an electric one may still be warming up)?</summary>
        public bool Burns(int i) => i < _burners.Count && _burners[i].on;

        /// <summary>Lights a burner or puts it out.</summary>
        public static void Toggle(GameObject piece, FurnitureUse use, Bounds local, int i)
        {
            var stove = piece.GetComponent<FurnitureStove>();
            if (stove == null)
            {
                stove = piece.AddComponent<FurnitureStove>();
                foreach (var burner in use.burners) stove.Add(burner, local);
            }

            stove._burners[i].on = !stove._burners[i].on;
            stove.enabled = true;
        }

        /// <summary>Everything is out and cold at once (the piece is picked up).</summary>
        public void StopNow()
        {
            foreach (var burner in _burners)
            {
                burner.on = false;
                burner.level = 0f;
                Paint(burner);
            }

            enabled = false;
        }

        void Add(FurnitureUse.Burner place, Bounds local)
        {
            var burner = new Burner { gas = place.gas, root = new GameObject(place.gas ? "Gas flame" : "Electric ring") };
            burner.root.transform.SetParent(transform, false);
            burner.root.transform.localPosition = FurnitureUse.At(local, place.u, place.v, place.d);
            if (_disc == null) _disc = Disc();
            burner.glow = new Material(Resources.Load<Shader>("Heat"));
            burner.glow.SetFloat("_Coil", place.gas ? 0f : 1f);
            burner.glow.color = place.gas ? new Color(0.10f, 0.30f, 0.95f) : new Color(1f, 0.38f, 0.10f);
            var glow = Make("Glow", _disc, burner.glow, burner.root.transform);
            glow.localScale = Vector3.one * (place.gas ? place.radius * 3f : place.radius);
            if (place.gas)
            {
                glow.localPosition = Vector3.down * 0.009f;   // on the hob, under the burner
                if (!Flames.TryGetValue(place.radius, out var mesh) || mesh == null) Flames[place.radius] = mesh = Crown(place.radius);
                burner.flame = new Material(Resources.Load<Shader>("Flame"));
                burner.flame.SetFloat("_Port", place.radius * Port);
                Make("Flame", mesh, burner.flame, burner.root.transform);
            }

            _burners.Add(burner);
            Paint(burner);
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
            bool alive = false;
            foreach (var burner in _burners)
            {
                float end = burner.on ? 1f : 0f;
                float seconds = burner.gas ? (burner.on ? LightSeconds : OutSeconds) : burner.on ? HeatSeconds : CoolSeconds;
                alive |= burner.level != end || (burner.gas && burner.on);   // gas never stands still
                burner.level = Mathf.MoveTowards(burner.level, end, Time.deltaTime / seconds);
                Paint(burner);
            }

            if (alive) FramePacer.Moves();
            else enabled = false;
        }

        static void Paint(Burner burner)
        {
            burner.root.SetActive(burner.level > 0f);
            burner.glow.SetFloat(HeatId, burner.gas ? burner.level * 0.55f : burner.level);
            if (burner.flame != null) burner.flame.SetFloat(LevelId, burner.level);
        }

        void OnDestroy()
        {
            foreach (var burner in _burners)
            {
                Destroy(burner.glow);
                if (burner.flame != null) Destroy(burner.flame);
            }
        }

        // ---------------------------------------------------------------- shapes

        const float Port = 0.72f;   // the holes are under the cap: closer to the middle than its edge

        // The tongues of one burner: out from under the cap, round its edge and up. Each has a pale core.
        static Mesh Crown(float cap)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var c = new List<Color>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            const int Rings = 8, Sides = 7;
            float port = cap * Port;
            Vector2 a = new Vector2(port, 0f), b = new Vector2(cap * 1.20f, 0.001f), e = new Vector2(cap * 1.30f, cap * 0.72f);   // x: from the middle, y: up

            void Tongue(int number, float length, float thick, Color root, Color tip)
            {
                float place = (float)number / Tongues, angle = place * Mathf.PI * 2f;
                var way = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var side = new Vector3(-way.z, 0f, way.x);
                int first = v.Count;
                for (int i = 0; i < Rings; i++)
                {
                    float s = (float)i / (Rings - 1), k = s * length;
                    var at = Vector2.Lerp(Vector2.Lerp(a, b, k), Vector2.Lerp(b, e, k), k);
                    var run = (Vector2.Lerp(b, e, k) - Vector2.Lerp(a, b, k)).normalized;
                    var ahead = way * run.x + Vector3.up * run.y;
                    var over = Vector3.Cross(side, ahead).normalized;
                    float r = thick * Mathf.Sqrt(Mathf.Max(0f, 1f - s)) * Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(s * 3.5f));   // a drop with a sharp end
                    for (int j = 0; j < Sides; j++)
                    {
                        float turn = j * Mathf.PI * 2f / Sides;
                        var off = side * Mathf.Cos(turn) + over * Mathf.Sin(turn);
                        v.Add(way * at.x + Vector3.up * at.y + off * r);
                        n.Add(off);
                        c.Add(Color.Lerp(root, tip, s * s));
                        uv.Add(new Vector2(place, k));
                        if (i == 0) continue;
                        int p = first + i * Sides + j, q = first + i * Sides + (j + 1) % Sides;
                        t.AddRange(new[] { p - Sides, p, q - Sides, q - Sides, p, q });
                    }
                }
            }

            for (int i = 0; i < Tongues; i++)
            {
                Tongue(i, 1f, cap * 0.115f, new Color(0.06f, 0.22f, 1f, 0.75f), new Color(0.22f, 0.20f, 0.95f, 0.10f));
                Tongue(i, 0.62f, cap * 0.055f, new Color(0.30f, 0.80f, 1f, 1f), new Color(0.35f, 0.75f, 1f, 0.55f));
            }

            var mesh = new Mesh { name = "Gas flame" };
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetColors(c);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(t, 0);
            mesh.bounds = new Bounds(Vector3.up * cap * 0.4f, new Vector3(cap * 3.2f, cap * 1.4f, cap * 3.2f));
            return mesh;
        }

        // A flat square, one unit from the middle to the side; the shader draws a circle on it.
        static Mesh Disc()
        {
            var mesh = new Mesh
            {
                name = "Heat",
                vertices = new[] { new Vector3(-1f, 0f, -1f), new Vector3(-1f, 0f, 1f), new Vector3(1f, 0f, 1f), new Vector3(1f, 0f, -1f) },
                uv = new[] { new Vector2(-1f, -1f), new Vector2(-1f, 1f), new Vector2(1f, 1f), new Vector2(1f, -1f) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
