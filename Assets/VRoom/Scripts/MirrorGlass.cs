using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace VRoom
{
    /// <summary>
    /// The glass of a mirror that really reflects. The eye is mirrored to the other side of the wall and a second camera looks from there
    /// into the room through the glass as through a window: what it sees is exactly what the mirror shows, so the picture moves with the
    /// view. The person has no figure in the room, so nobody is seen in it.
    /// Only the mirrors one can see are drawn, the biggest on the screen first.
    /// </summary>
    public sealed class MirrorGlass : MonoBehaviour
    {
        static readonly List<MirrorGlass> All = new List<MirrorGlass>();
        static readonly int LeftTex = Shader.PropertyToID("_LeftTex"), RightTex = Shader.PropertyToID("_RightTex");
        static readonly int LeftEye = Shader.PropertyToID("_LeftEye"), RightEye = Shader.PropertyToID("_RightEye"), Near = Shader.PropertyToID("_Near"), HowMuch = Shader.PropertyToID("_Shown");
        static readonly Plane[] Frustum = new Plane[6];

        /// <summary>Is a place hidden behind a wall (the ray from the eye, the distance)? Such a mirror is not drawn.</summary>
        public static Func<Ray, float, bool> HiddenByWall;
        /// <summary>What the person wears in VR (hands, controllers, pointer): a mirror does not show it.</summary>
        public static Transform Body;

        sealed class Eye
        {
            public Camera camera;
            public RenderTexture picture;
        }

        readonly Eye[] _eyes = { new Eye(), new Eye() };
        Material _material;
        Vector3 _centre;     // the middle of the glass, in the piece's own axes
        Vector2 _half;       // half of its width and height
        Renderer _renderer;
        const float Far = 0.015f;   // a glass smaller than this on the screen is not worth drawing the room again
        float _size;         // how much of the screen it takes now

        // ---------------------------------------------------------------- making the glass out of a model

        /// <summary>
        /// Finds the glass of a mirror's model (its largest flat part that looks forward) and puts a reflecting surface on it.
        /// False when the model has none; it stays as it is then.
        /// </summary>
        public static bool AddTo(GameObject piece, Dictionary<string, Mesh> known, string key)
        {
            if (!known.TryGetValue(key, out var glass))
            {
                glass = FindGlass(piece);
                known[key] = glass;   // null too: a model without a glass is not searched again
            }

            var shader = glass != null ? Resources.Load<Shader>("Mirror") : null;
            if (shader == null || !shader.isSupported) return false;
            var go = new GameObject("Mirror Glass", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(piece.transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = glass;
            go.AddComponent<MirrorGlass>().Begin(glass, shader);
            return true;
        }

        /// <summary>
        /// Call this for a copy of a piece (Instantiate): a copied glass knows neither its size nor its surface, shares the material of
        /// the first mirror and brings along copies of its cameras. It gets everything of its own.
        /// </summary>
        public static void Renew(GameObject copy)
        {
            foreach (var mirror in copy.GetComponentsInChildren<MirrorGlass>(true))
            {
                foreach (var camera in mirror.GetComponentsInChildren<Camera>(true))
                {
                    camera.enabled = false;
                    camera.targetTexture = null;   // it is the picture of the first mirror
                    Destroy(camera.gameObject);
                }

                mirror.Begin(mirror.GetComponent<MeshFilter>().sharedMesh, mirror.GetComponent<MeshRenderer>().sharedMaterial.shader);
            }
        }

        void Begin(Mesh glass, Shader shader)
        {
            _centre = glass.bounds.center;
            _half = glass.bounds.extents;
            _material = new Material(shader);
            _renderer = GetComponent<MeshRenderer>();
            _renderer.sharedMaterial = _material;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
        }

        static Mesh FindGlass(GameObject piece)
        {
            const float Layer = 0.002f;   // triangles this close in depth belong to one flat part
            var corners = new List<Vector3>();
            var areas = new Dictionary<int, float>();
            float all = 0f;
            foreach (var filter in piece.GetComponentsInChildren<MeshFilter>())
            {
                var mesh = filter.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                var toPiece = piece.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                var vertices = mesh.vertices;
                for (int i = 0; i < vertices.Length; i++) vertices[i] = toPiece.MultiplyPoint3x4(vertices[i]);
                bool turned = toPiece.determinant < 0f;
                var triangles = mesh.triangles;
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                    if (turned) (b, c) = (c, b);
                    var normal = Vector3.Cross(b - a, c - a);
                    float area = normal.magnitude * 0.5f;
                    if (area < 1e-10f || normal.z < area * 2f * 0.995f) continue;   // it looks forward, into the room
                    corners.Add(a); corners.Add(b); corners.Add(c);
                    int layer = Mathf.RoundToInt((a.z + b.z + c.z) / 3f / Layer);
                    areas.TryGetValue(layer, out float sum);
                    areas[layer] = sum + area;
                    all += area;
                }
            }

            int best = 0;
            float most = 0f;
            foreach (var pair in areas)
            {
                // the glass may lie on the border of two layers
                areas.TryGetValue(pair.Key - 1, out float under);
                areas.TryGetValue(pair.Key + 1, out float over);
                float sum = pair.Value + under + over;
                if (sum > most) { most = sum; best = pair.Key; }
            }

            if (most < 0.02f || most < all * 0.4f) return null;   // no flat part worth calling a glass
            float depth = best * Layer, front = float.MinValue;
            var points = new List<Vector3>();
            for (int i = 0; i < corners.Count; i += 3)
            {
                if (Mathf.Abs((corners[i].z + corners[i + 1].z + corners[i + 2].z) / 3f - depth) > Layer * 1.5f) continue;
                for (int k = 0; k < 3; k++) { points.Add(corners[i + k]); front = Mathf.Max(front, corners[i + k].z); }
            }

            Vector2 lo = points[0], hi = points[0];
            foreach (var p in points) { lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
            var uv = new Vector2[points.Count];
            var order = new int[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                uv[i] = new Vector2((points[i].x - lo.x) / Mathf.Max(hi.x - lo.x, 1e-4f), (points[i].y - lo.y) / Mathf.Max(hi.y - lo.y, 1e-4f));
                points[i] = new Vector3(points[i].x, points[i].y, front + 0.0005f);   // perfectly flat, a hair in front of the model's own surface
                order[i] = i;
            }

            var glass = new Mesh { name = "Mirror Glass", indexFormat = IndexFormat.UInt32 };
            glass.SetVertices(points);
            glass.uv = uv;
            glass.triangles = order;
            glass.RecalculateBounds();
            return glass;
        }

        // ---------------------------------------------------------------- drawing the reflections

        void OnEnable()
        {
            if (All.Count == 0)
            {
                Application.onBeforeRender += Prepare;
                RenderPipelineManager.beginCameraRendering += HideBody;
                RenderPipelineManager.endCameraRendering += ShowBody;
            }

            All.Add(this);
        }

        void OnDisable()
        {
            All.Remove(this);
            Rest();
            if (All.Count > 0) return;
            Application.onBeforeRender -= Prepare;
            RenderPipelineManager.beginCameraRendering -= HideBody;
            RenderPipelineManager.endCameraRendering -= ShowBody;
        }

        void OnDestroy()
        {
            foreach (var eye in _eyes)
            {
                if (eye.camera != null) Destroy(eye.camera.gameObject);
                Release(eye);
            }

            if (_material != null) Destroy(_material);
        }

        static void Release(Eye eye)
        {
            if (eye.picture == null) return;
            if (eye.camera != null) eye.camera.targetTexture = null;
            eye.picture.Release();
            Destroy(eye.picture);
            eye.picture = null;
        }

        void Rest()
        {
            foreach (var eye in _eyes) if (eye.camera != null) eye.camera.enabled = false;
        }

        // Right before the frame is drawn, when the camera stands where it will be drawn from.
        [BeforeRenderOrder(20000)]
        static void Prepare()
        {
            var view = Camera.main;
            if (view == null || !view.isActiveAndEnabled || view.orthographic || view.cullingMask == 0)
            {
                foreach (var mirror in All) mirror.Rest();   // the plan from above shows no mirror
                return;
            }

            GeometryUtility.CalculateFrustumPlanes(view, Frustum);
            var from = view.transform.position;
            foreach (var mirror in All) mirror._size = mirror.SizeOnScreen(view, from);
            int left = view.stereoEnabled ? 1 : 2;   // every reflection draws the room once more (in VR once for each eye)
            All.Sort((a, b) => b._size.CompareTo(a._size));
            foreach (var mirror in All)
            {
                if (left > 0 && mirror._size > 0f && !mirror.Hidden(from)) { left--; mirror.Draw(view); }
                else mirror.Rest();
            }
        }

        // How high the glass is on the screen, from 0 to 1 and more; 0 when it cannot be seen.
        float SizeOnScreen(Camera view, Vector3 from)
        {
            var middle = transform.TransformPoint(_centre);
            if (Vector3.Dot(from - middle, transform.forward) < 0.01f || !_renderer.enabled || !GeometryUtility.TestPlanesAABB(Frustum, _renderer.bounds)) return 0f;
            float away = Mathf.Max(Vector3.Distance(from, middle) - Mathf.Min(_half.x, _half.y), 0.15f);
            float size = _half.y / (away * Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad));
            return size < Far ? 0f : size;
        }

        bool Hidden(Vector3 from)
        {
            if (HiddenByWall == null) return false;
            for (int i = 0; i < 5; i++)
            {
                var at = _centre + new Vector3(i == 1 ? -_half.x : i == 2 ? _half.x : 0f, i == 3 ? -_half.y : i == 4 ? _half.y : 0f, 0f) * 0.7f;
                var way = transform.TransformPoint(at + Vector3.forward * 0.03f) - from;
                if (!HiddenByWall(new Ray(from, way.normalized), way.magnitude)) return false;
            }

            return true;
        }

        void Draw(Camera view)
        {
            _material.SetFloat(HowMuch, Mathf.SmoothStep(0f, 1f, (_size - Far) / Far));   // from afar the picture comes out of the silver softly
            bool two = view.stereoEnabled;
            for (int i = 0; i < 2; i++)
            {
                if (i == 1 && !two) { if (_eyes[1].camera != null) _eyes[1].camera.enabled = false; break; }
                var from = two ? (Vector3)view.GetStereoViewMatrix(i == 0 ? Camera.StereoscopicEye.Left : Camera.StereoscopicEye.Right).inverse.GetColumn(3) : view.transform.position;
                Look(_eyes[i], view, from, two);
                _material.SetTexture(i == 0 ? LeftTex : RightTex, _eyes[i].picture);
                _material.SetVector(i == 0 ? LeftEye : RightEye, from);
            }

            _material.SetFloat(Near, two ? 0.15f : 0.02f);   // a headset may correct the pose a little after this
        }

        void Look(Eye eye, Camera view, Vector3 from, bool vr)
        {
            // The picture keeps one size from near and from far: a change of its sharpness on the way would be seen as a jump. Its
            // smaller copies (mipmaps) keep it calm from afar.
            int most = vr ? 1024 : Mathf.Clamp(Screen.height, 720, 1440);
            float longer = Mathf.Max(_half.x, _half.y, 0.01f);
            int high = Mathf.Max(64, Mathf.RoundToInt(most * _half.y / longer)), wide = Mathf.Max(64, Mathf.RoundToInt(most * _half.x / longer));
            if (eye.picture == null || eye.picture.height != high || eye.picture.width != wide || !eye.picture.IsCreated())
            {
                Release(eye);
                bool bright = view.allowHDR && UniversalRenderPipeline.asset != null && UniversalRenderPipeline.asset.supportsHDR;
                eye.picture = new RenderTexture(wide, high, 24, bright ? RenderTextureFormat.DefaultHDR : RenderTextureFormat.Default)
                {
                    name = "Mirror Picture", antiAliasing = 4, useMipMap = true, autoGenerateMips = true, filterMode = FilterMode.Trilinear, anisoLevel = 4, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave
                };
            }

            if (eye.camera == null)
            {
                var go = new GameObject("Mirror Camera") { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(transform, false);
                eye.camera = go.AddComponent<Camera>();
                var data = eye.camera.GetUniversalAdditionalCameraData();
                data.allowXRRendering = false;
                data.renderPostProcessing = false;   // the main camera does it, over the picture too
                data.renderShadows = !vr;
            }

            var camera = eye.camera;
            camera.targetTexture = eye.picture;
            camera.depth = view.depth - 10f;   // before the view that shows the picture
            camera.clearFlags = view.clearFlags;
            camera.backgroundColor = view.backgroundColor;
            camera.cullingMask = view.cullingMask;
            camera.allowHDR = view.allowHDR;

            // the eye on the other side of the glass, looking straight through it; the glass is the window of the view
            var into = transform.forward;
            var middle = transform.TransformPoint(_centre);
            float away = Mathf.Max(Vector3.Dot(from - middle, into), 0.01f);
            var behind = from - into * (2f * away);
            camera.transform.SetPositionAndRotation(behind, Quaternion.LookRotation(into, transform.up));
            var at = camera.transform.InverseTransformPoint(middle);
            float near = away + 0.001f, far = near + view.farClipPlane, k = near / away;
            camera.nearClipPlane = near;
            camera.farClipPlane = far;
            camera.projectionMatrix = Matrix4x4.Frustum((at.x - _half.x) * k, (at.x + _half.x) * k, (at.y - _half.y) * k, (at.y + _half.y) * k, near, far);
            camera.enabled = true;
        }

        // ---------------------------------------------------------------- nobody in the mirror

        static readonly List<Renderer> Shown = new List<Renderer>();

        static bool IsMirror(Camera camera)
        {
            foreach (var mirror in All) foreach (var eye in mirror._eyes) if (eye.camera == camera) return true;
            return false;
        }

        static void HideBody(ScriptableRenderContext context, Camera camera)
        {
            if (Body == null || !IsMirror(camera)) return;
            foreach (var part in Body.GetComponentsInChildren<Renderer>())
            {
                if (part.forceRenderingOff) continue;
                part.forceRenderingOff = true;
                Shown.Add(part);
            }
        }

        static void ShowBody(ScriptableRenderContext context, Camera camera)
        {
            foreach (var part in Shown) if (part != null) part.forceRenderingOff = false;
            Shown.Clear();
        }
    }
}
