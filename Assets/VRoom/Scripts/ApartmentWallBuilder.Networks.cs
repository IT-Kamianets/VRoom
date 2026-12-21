using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The technical networks of the apartment (electrical, plumbing, heating and ventilation, gas, low voltage), drawn
    /// for the "technical infrastructure" viewing page. They follow the layout of the 3A apartment plan (the same
    /// coordinates as <see cref="FlatWalls"/>): panels and risers, lines and the points where they end. Each network
    /// is its own group, switched on and off from the page.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        // electrical, plumbing, heating and ventilation, gas, low voltage
        public static readonly Color[] UtilityColors =
        {
            new Color(1.00f, 0.89f, 0.37f),
            new Color(0.24f, 0.65f, 1.00f),
            new Color(0.43f, 0.91f, 0.66f),
            new Color(1.00f, 0.54f, 0.24f),
            new Color(0.71f, 0.55f, 1.00f),
        };

        // deeper colours for the light theme, where the bright ones disappear on the pale plan
        static readonly Color[] UtilityColorsLight =
        {
            new Color(0.82f, 0.52f, 0.00f),
            new Color(0.05f, 0.22f, 0.78f),
            new Color(0.00f, 0.52f, 0.24f),
            new Color(0.92f, 0.30f, 0.00f),
            new Color(0.50f, 0.10f, 0.78f),
        };
        static readonly Color HotColor = new Color(1.00f, 0.36f, 0.36f);
        static readonly Color HotColorLight = new Color(0.82f, 0.05f, 0.12f);

        static bool LightTheme => PlayerPrefs.GetInt("VRoomLightTheme", 1) == 1;
        public static Color UtilityColor(int i) => LightTheme ? UtilityColorsLight[i] : UtilityColors[i];

        // the materials follow the theme at every refresh, so a switch shows at once
        void ApplyNetworkTheme()
        {
            bool light = LightTheme;
            for (int i = 0; i < _networkMaterials.Length; i++) PaintGlow(_networkMaterials[i], light ? UtilityColorsLight[i] : UtilityColors[i], light);
            PaintGlow(_hotMaterial, light ? HotColorLight : HotColor, light);
        }

        static void PaintGlow(Material m, Color color, bool light)
        {
            if (m == null) return;
            m.color = color;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            m.SetColor("_EmissionColor", color * (light ? 0.35f : 0.9f));
        }

        readonly GameObject[] _networkGroups = new GameObject[5];
        readonly Material[] _networkMaterials = new Material[5];
        GameObject _networksRoot;

        void DestroyNetworks()
        {
            if (_networksRoot != null) Destroy(_networksRoot);
            _runRenderers.Clear();
            _networksRoot = null;
            for (int i = 0; i < _networkGroups.Length; i++) _networkGroups[i] = null;
        }

        // The networks are drawn for the plan the layout was measured from; any other contour has none.
        bool PlanMatchesNetworks()
        {
            if (!_closed || _walls.Count < 3) return false;
            var pts = Points();
            var min = pts[0];
            var max = pts[0];
            foreach (var p in pts) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
            return Mathf.Abs(min.x + 0.91f) < 0.4f && Mathf.Abs(max.x - 12.91f) < 0.4f && Mathf.Abs(min.y) < 0.4f && Mathf.Abs(max.y - 8.1f) < 0.4f;
        }

        void ApplyNetworks()
        {
            // _infraMode: 0 = the ready layout of the 3A plan (when the plan matches it), 1 = laid out automatically, 2 = none
            bool show = (LayerView == 1 || _wallPoints) && (_infraMode == 1 ? _gState != null : _infraMode == 0 && PlanMatchesNetworks());
            if (!show)
            {
                if (_networksRoot != null) _networksRoot.SetActive(false);
                return;
            }

            if (_networksRoot == null)
            {
                if (_infraMode == 1 && Dragging) return;   // the networks follow the plan once the corner is released
                try { if (_infraMode == 1) BuildAutoNetworks(); else BuildNetworks(); }
                catch (System.Exception exception) { Debug.LogError("[VRoom] networks failed: " + exception); return; }
            }

            ApplyNetworkTheme();
            _networksRoot.SetActive(true);
            for (int i = 0; i < _networkGroups.Length; i++) _networkGroups[i].SetActive(_utilities[i]);
            foreach (var run in _runRenderers) if (run != null) run.enabled = LayerView == 1;   // on the walls page only the places are shown, not the cables and pipes
        }

        void BuildNetworks()
        {
            CreateNetworkRoot();
            BuildReadyNetworks();
        }

        void CreateNetworkRoot()
        {
            _networksRoot = new GameObject("Networks");
            _networksRoot.transform.SetParent(transform, false);
            // the shader of the walls: it is always inside the installed game (an Unlit shader found by name is left out of builds)
            var shader = _wall != null && _wall.GetComponent<MeshRenderer>().sharedMaterial != null ? _wall.GetComponent<MeshRenderer>().sharedMaterial.shader : Shader.Find("Universal Render Pipeline/Lit");
            for (int i = 0; i < _networkGroups.Length; i++)
            {
                _networkGroups[i] = new GameObject("Network " + i);
                _networkGroups[i].transform.SetParent(_networksRoot.transform, false);
                _networkMaterials[i] = GlowMaterial(shader, UtilityColors[i]);
            }
        }

        void BuildReadyNetworks()
        {
            // everything stays inside the walls of the contour (the layout was drawn by hand, a few points stuck out)
            Vector3 P(float x, float h, float z) => new Vector3(Mathf.Clamp(x, -0.75f, 12.3f), h, Mathf.Clamp(z, 0.12f, 7.35f));

            // ---- electrical: the panel in the hall, ceiling lines to every room, sockets and switches
            const int E = 0;
            Box(E, P(8.6f, 1.6f, 0.12f), new Vector3(0.45f, 0.6f, 0.12f));                       // the panel
            Line(E, 0.035f, P(8.6f, 1.6f, 0.12f), P(8.6f, 2.5f, 0.12f), P(8.6f, 2.5f, 3.9f));    // up and along the hall
            Line(E, 0.035f, P(8.6f, 2.5f, 3.9f), P(2.6f, 2.5f, 3.9f), P(2.6f, 2.5f, 3.3f));      // living room
            Line(E, 0.035f, P(5.7f, 2.5f, 3.9f), P(5.7f, 2.5f, 6.0f), P(1.5f, 2.5f, 6.0f));      // bedroom 1, through its door
            Line(E, 0.035f, P(8.8f, 2.5f, 3.9f), P(8.8f, 2.5f, 6.0f), P(7.3f, 2.5f, 6.0f));      // bedroom 2
            Line(E, 0.035f, P(8.6f, 2.5f, 3.0f), P(11.2f, 2.5f, 3.0f), P(11.2f, 2.5f, 5.5f));    // kitchen
            Line(E, 0.035f, P(6.0f, 2.5f, 3.9f), P(6.0f, 2.5f, 1.6f));                           // bathroom
            Line(E, 0.035f, P(9.0f, 2.5f, 1.0f), P(11.0f, 2.5f, 1.0f));                          // WC
            Line(E, 0.035f, P(8.6f, 2.5f, 0.12f), P(9.0f, 2.5f, 1.0f));
            float[][] sockets =
            {
                new[] { 0.2f, 2.0f }, new[] { 0.2f, 0.6f }, new[] { 3.0f, 0.2f }, new[] { 5.0f, 3.9f },       // living room
                new[] { -0.7f, 6.0f }, new[] { 2.0f, 8.0f }, new[] { 5.9f, 7.0f },                            // bedroom 1
                new[] { 6.4f, 5.0f }, new[] { 9.8f, 6.0f }, new[] { 8.0f, 8.0f },                             // bedroom 2
                new[] { 10.2f, 5.5f }, new[] { 12.7f, 5.0f }, new[] { 12.7f, 3.2f }, new[] { 11.0f, 7.9f },   // kitchen
                new[] { 6.9f, 1.8f }, new[] { 11.0f, 0.3f }, new[] { 7.0f, 3.5f },                            // bathroom, WC, hall
            };
            foreach (var s in sockets)
            {
                Line(E, 0.025f, P(s[0], 2.5f, s[1]), P(s[0], 0.35f, s[1]));
                Box(E, P(s[0], 0.3f, s[1]), new Vector3(0.1f, 0.1f, 0.06f));
            }

            float[][] lamps = { new[] { 2.6f, 3.3f }, new[] { 1.5f, 6.0f }, new[] { 7.3f, 6.0f }, new[] { 11.2f, 5.5f }, new[] { 6.0f, 1.6f }, new[] { 11.0f, 1.0f }, new[] { 7.5f, 3.9f } };
            foreach (var l in lamps) Box(E, P(l[0], 2.62f, l[1]), new Vector3(0.3f, 0.06f, 0.3f));

            // ---- plumbing: cold (blue) and hot (red) from the risers to the bathroom, the WC and the kitchen
            const int W = 1;
            var hot = HotColor;
            Box(W, P(7.0f, 1.3f, 2.6f), new Vector3(0.25f, 2.6f, 0.25f));                          // riser behind the bathroom
            Line(W, 0.05f, P(7.0f, 0.2f, 2.6f), P(7.0f, 0.2f, 0.4f), P(5.5f, 0.2f, 0.4f));         // bath
            Line(W, 0.05f, P(7.0f, 0.2f, 2.6f), P(7.0f, 0.2f, 1.3f), P(6.4f, 0.2f, 1.3f));         // wash basin
            Line(W, 0.05f, P(7.0f, 0.4f, 2.6f), P(7.0f, 0.4f, 0.4f), P(5.5f, 0.4f, 0.4f), hot);    // hot to the bath
            Box(W, P(10.1f, 1.3f, 1.6f), new Vector3(0.25f, 2.6f, 0.25f));                          // riser at the WC
            Line(W, 0.05f, P(10.1f, 0.2f, 1.6f), P(10.1f, 0.2f, 0.4f), P(11.5f, 0.2f, 0.4f));      // toilet
            Line(W, 0.05f, P(10.1f, 0.2f, 1.6f), P(11.8f, 0.2f, 1.6f), P(11.8f, 0.2f, 1.0f));      // basin
            Line(W, 0.05f, P(10.1f, 0.2f, 1.9f), P(12.6f, 0.2f, 1.9f), P(12.6f, 0.2f, 5.9f));      // kitchen: cold to the sink
            Line(W, 0.05f, P(10.1f, 0.4f, 1.9f), P(12.6f, 0.4f, 1.9f), P(12.6f, 0.4f, 5.9f), hot);
            Box(W, P(12.6f, 0.9f, 6.2f), new Vector3(0.6f, 0.1f, 0.5f));                            // the sink

            // ---- heating (radiators and pipes) and ventilation (ducts and grilles)
            const int H = 2;
            float[][] radiators = { new[] { 2.5f, 0.18f }, new[] { 3.0f, 7.9f }, new[] { 7.8f, 7.9f }, new[] { 11.2f, 7.9f }, new[] { 6.8f, 3.9f } };
            foreach (var r in radiators) Radiator(P(r[0], 0.4f, r[1]), new Vector2(0f, r[1] > 4.5f ? -1f : 1f), Vector2.right, 1.0f);
            Line(H, 0.04f, P(2.5f, 0.15f, 0.18f), P(5.0f, 0.15f, 0.18f), P(5.0f, 0.15f, 3.9f), P(6.8f, 0.15f, 3.9f));
            Line(H, 0.04f, P(6.8f, 0.15f, 3.9f), P(6.8f, 0.15f, 4.3f), P(5.9f, 0.15f, 4.3f), P(5.9f, 0.15f, 7.9f), P(3.0f, 0.15f, 7.9f));
            Line(H, 0.04f, P(5.9f, 0.15f, 7.9f), P(7.8f, 0.15f, 7.9f), P(9.0f, 0.15f, 7.9f), P(9.0f, 0.15f, 7.0f), P(11.2f, 0.15f, 7.0f), P(11.2f, 0.15f, 7.9f));
            Line(H, 0.12f, P(7.0f, 2.8f, 2.6f), P(7.0f, 2.8f, 3.6f), P(10.0f, 2.8f, 3.6f), P(10.0f, 2.8f, 1.7f));   // ventilation ducts to the shafts
            Box(H, P(6.2f, 2.7f, 1.4f), new Vector3(0.3f, 0.05f, 0.3f));                            // grilles: bathroom, WC, kitchen
            Box(H, P(11.2f, 2.7f, 1.0f), new Vector3(0.3f, 0.05f, 0.3f));
            Box(H, P(12.3f, 2.2f, 3.6f), new Vector3(0.6f, 0.4f, 0.4f));

            // ---- gas: the riser at the kitchen to the cooker
            const int G = 3;
            Line(G, 0.05f, P(12.55f, 2.2f, 2.2f), P(12.55f, 2.2f, 3.2f), P(12.55f, 0.55f, 3.2f));
            Box(G, P(12.55f, 1.7f, 2.2f), new Vector3(0.25f, 0.3f, 0.2f));                          // the meter
            Box(G, P(12.4f, 0.45f, 3.2f), new Vector3(0.1f, 0.1f, 0.1f));                           // the tap

            // ---- low voltage: the board next to the panel and cables to the rooms (internet, TV)
            const int L = 4;
            Box(L, P(9.4f, 1.6f, 0.12f), new Vector3(0.35f, 0.4f, 0.1f));
            Line(L, 0.025f, P(9.4f, 1.6f, 0.12f), P(9.4f, 2.4f, 0.12f), P(9.4f, 2.4f, 3.7f));
            Line(L, 0.025f, P(9.4f, 2.4f, 3.7f), P(2.0f, 2.4f, 3.7f), P(2.0f, 0.4f, 3.7f));      // living room
            Line(L, 0.025f, P(5.9f, 2.4f, 3.7f), P(5.9f, 2.4f, 6.4f), P(3.0f, 2.4f, 6.4f), P(3.0f, 0.4f, 6.4f));
            Line(L, 0.025f, P(9.0f, 2.4f, 3.7f), P(9.0f, 2.4f, 6.4f), P(7.8f, 2.4f, 6.4f), P(7.8f, 0.4f, 6.4f));
            Line(L, 0.025f, P(9.4f, 2.4f, 3.7f), P(11.0f, 2.4f, 3.7f), P(11.0f, 2.4f, 5.0f), P(11.0f, 0.4f, 5.0f));
            float[][] ends = { new[] { 2.0f, 3.7f }, new[] { 3.0f, 6.4f }, new[] { 7.8f, 6.4f }, new[] { 11.0f, 5.0f } };
            foreach (var e in ends) Box(L, P(e[0], 0.4f, e[1]), new Vector3(0.1f, 0.1f, 0.06f));

            // the hot water pipes are red
            foreach (var r in _hotRenderers) if (r != null) r.sharedMaterial = HotMaterial(hot);
            _hotRenderers.Clear();
        }

        // A flat bright material that does not depend on the lights.
        static Material GlowMaterial(Shader shader, Color color)
        {
            var m = new Material(shader) { color = color };
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 0f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", color * 0.9f);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            return m;
        }

        readonly List<Renderer> _hotRenderers = new List<Renderer>();
        readonly List<Renderer> _runRenderers = new List<Renderer>();
        bool _wallPoints;

        bool _wallEdit;

        /// <summary>On the walls and furniture pages the points where lamps, sockets, radiators, fixtures... are fixed are drawn (without the lines); on the walls page sockets can also be moved.</summary>
        public void SetWallPoints(bool show, bool edit)
        {
            if (_wallPoints == show && _wallEdit == edit) return;
            _wallPoints = show;
            _wallEdit = show && edit;
            if (!_wallEdit) { _infraSel = -1; _infraVariantOpen = false; }
            ApplyNetworks();
            Version++;
        }
        Material _hotMaterial;

        Material HotMaterial(Color color)
        {
            if (_hotMaterial == null) _hotMaterial = GlowMaterial(_networkMaterials[0].shader, color);
            return _hotMaterial;
        }

        // A thick polyline made of boxes; the last argument may be a colour for the hot water pipes.
        void Line(int network, float thickness, params object[] args)
        {
            var points = new List<Vector3>();
            bool isHot = false;
            foreach (var a in args)
            {
                if (a is Vector3 v) points.Add(v);
                else if (a is Color) isHot = true;
            }

            for (int i = 0; i + 1 < points.Count; i++)
            {
                var a = points[i];
                var b = points[i + 1];
                var d = b - a;
                if (d.sqrMagnitude < 1e-6f) continue;
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(_networkGroups[network].transform, false);
                go.transform.position = (a + b) * 0.5f;
                go.transform.rotation = Quaternion.LookRotation(d.normalized);
                var t = thickness * 2f;   // a little thicker, so the lines read from the overview distance
                go.transform.localScale = new Vector3(t, t, d.magnitude + t);
                var renderer = go.GetComponent<Renderer>();
                renderer.sharedMaterial = _networkMaterials[network];
                if (isHot) _hotRenderers.Add(renderer);
                _runRenderers.Add(renderer);
            }
        }

        void Box(int network, Vector3 center, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_networkGroups[network].transform, false);
            go.transform.position = center;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = _networkMaterials[network];
        }
    }
}
