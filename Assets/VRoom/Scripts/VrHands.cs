using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace VRoom
{
    /// <summary>
    /// The player's hands in the headset, like the hands of the Meta Quest home: one smooth shape per hand, a dark
    /// half-clear fill and a white outline along its silhouette (shader VRoom/GhostHand). The joints come from XR Hands:
    /// with bare hands from the cameras, and with controllers in hand from the controllers (the runtime poses the fingers
    /// around them: XR_EXT_hand_tracking_data_source). Each frame the hand is rebuilt as one mesh of tapered capsules
    /// (fingers, a thick palm, the web of the thumb), so the outline runs round the whole hand and not round every bone.
    /// Also gives what the hands do: a pointing ray and a pinch of the thumb and the index finger, for playing without
    /// controllers.
    /// </summary>
    public class VrHands : MonoBehaviour
    {
        const float PinchOn = 0.02f, PinchOff = 0.035f;   // metres between the thumb tip and the index tip
        const int Sides = 12;                              // around a capsule
        const int Rings = 6;                               // from pole to pole of a joint ball (without the poles)

        // A tapered capsule between two joints: radius ra at a, rb at b. tip: b is a fingertip, pulled in by its radius
        // (XR Hands puts the tip joint on the surface of the finger end).
        struct Segment
        {
            public XRHandJointID a, b;
            public float ra, rb;
            public bool tip;
        }

        static Segment S(XRHandJointID a, XRHandJointID b, float ra, float rb, bool tip = false) =>
            new Segment { a = a, b = b, ra = ra, rb = rb, tip = tip };

        // Sizes of an adult hand, in metres.
        static readonly Segment[] Shape =
        {
            // the palm: four thick bones from the wrist to the knuckles that melt into one slab, and the heel of the hand
            S(XRHandJointID.IndexMetacarpal, XRHandJointID.IndexProximal, 0.0135f, 0.0112f),
            S(XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal, 0.0140f, 0.0115f),
            S(XRHandJointID.RingMetacarpal, XRHandJointID.RingProximal, 0.0135f, 0.0108f),
            S(XRHandJointID.LittleMetacarpal, XRHandJointID.LittleProximal, 0.0128f, 0.0100f),
            S(XRHandJointID.Wrist, XRHandJointID.MiddleMetacarpal, 0.0185f, 0.0150f),
            S(XRHandJointID.IndexMetacarpal, XRHandJointID.LittleMetacarpal, 0.0140f, 0.0130f),
            // the thumb and the web between it and the index finger
            S(XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal, 0.0150f, 0.0118f),
            S(XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal, 0.0110f, 0.0098f),
            S(XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip, 0.0098f, 0.0086f, true),
            S(XRHandJointID.ThumbMetacarpal, XRHandJointID.IndexProximal, 0.0105f, 0.0095f),
            // the fingers
            S(XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, 0.0100f, 0.0090f),
            S(XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, 0.0090f, 0.0080f),
            S(XRHandJointID.IndexDistal, XRHandJointID.IndexTip, 0.0080f, 0.0072f, true),
            S(XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, 0.0103f, 0.0092f),
            S(XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, 0.0092f, 0.0082f),
            S(XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip, 0.0082f, 0.0074f, true),
            S(XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, 0.0096f, 0.0087f),
            S(XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, 0.0087f, 0.0078f),
            S(XRHandJointID.RingDistal, XRHandJointID.RingTip, 0.0078f, 0.0070f, true),
            S(XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, 0.0086f, 0.0077f),
            S(XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, 0.0077f, 0.0069f),
            S(XRHandJointID.LittleDistal, XRHandJointID.LittleTip, 0.0069f, 0.0062f, true),
        };

        class Hand
        {
            public Handedness side;
            public GameObject root;
            public Mesh mesh;
            public Vector3[] vertices, normals;
            public readonly Dictionary<XRHandJointID, Pose> poses = new Dictionary<XRHandJointID, Pose>();
            public bool tracked, pinching, pinchStarted;
        }

        Transform _rig, _head;
        Material _material;
        XRHandSubsystem _subsystem;
        readonly Hand _left = new Hand { side = Handedness.Left };
        readonly Hand _right = new Hand { side = Handedness.Right };
        static readonly List<XRHandSubsystem> Found = new List<XRHandSubsystem>();

        // a unit ball and the triangles of the whole hand: the same for every frame
        static Vector3[] _ball;
        static int[] _triangles;
        static int _vertexCount;

        public void Init(Transform rig, Transform head, Material material)
        {
            _rig = rig;
            _head = head;
            _material = material;
            Topology();
            Build(_left);
            Build(_right);
        }

        public bool Tracked(Handedness side) => HandOf(side).tracked;

        /// <summary>True on the frame the thumb and the index finger of this hand met.</summary>
        public bool PinchStarted(Handedness side) => HandOf(side).pinchStarted;

        /// <summary>True while the thumb and the index finger of this hand are together.</summary>
        public bool Pinching(Handedness side) => HandOf(side).tracked && HandOf(side).pinching;

        /// <summary>The middle between the tips of the thumb and the index finger, in the world.</summary>
        public bool TryGetPinchPoint(Handedness side, out Vector3 point)
        {
            point = default;
            var hand = HandOf(side);
            if (!hand.tracked || !hand.poses.TryGetValue(XRHandJointID.ThumbTip, out var thumb) || !hand.poses.TryGetValue(XRHandJointID.IndexTip, out var index)) return false;
            point = (thumb.position + index.position) * 0.5f;
            return true;
        }

        /// <summary>A pointing ray from the knuckle of the index finger, along the line from the shoulder (steadier than the finger).</summary>
        public bool TryGetRay(Handedness side, out Ray ray)
        {
            ray = default;
            var hand = HandOf(side);
            if (!hand.tracked || !hand.poses.TryGetValue(XRHandJointID.IndexProximal, out var knuckle)) return false;
            var right = Vector3.ProjectOnPlane(_head.right, Vector3.up).normalized;
            var shoulder = _head.position + Vector3.down * 0.17f + right * (side == Handedness.Right ? 0.18f : -0.18f);
            var direction = knuckle.position - shoulder;
            if (direction.sqrMagnitude < 1e-4f) return false;
            ray = new Ray(knuckle.position, direction.normalized);
            return true;
        }

        /// <summary>The wrist in the world (the menu buttons hang above the left one).</summary>
        public bool TryGetWrist(Handedness side, out Pose pose)
        {
            var hand = HandOf(side);
            pose = default;
            return hand.tracked && hand.poses.TryGetValue(XRHandJointID.Wrist, out pose);
        }

        Hand HandOf(Handedness side) => side == Handedness.Left ? _left : _right;

        // ---------------------------------------------------------------- the mesh

        // Per segment: a ball at a, a ball at b and the cone side between them.
        static int BallVertices => 2 + Rings * Sides;
        static int SideVertices => 2 * Sides;
        static int SegmentVertices => 2 * BallVertices + SideVertices;

        static void Topology()
        {
            if (_triangles != null) return;

            _ball = new Vector3[BallVertices];
            _ball[0] = Vector3.up;
            _ball[1] = Vector3.down;
            for (int r = 0; r < Rings; r++)
            {
                float theta = Mathf.PI * (r + 1) / (Rings + 1);
                for (int s = 0; s < Sides; s++)
                {
                    float phi = 2f * Mathf.PI * s / Sides;
                    _ball[2 + r * Sides + s] = new Vector3(Mathf.Sin(theta) * Mathf.Cos(phi), Mathf.Cos(theta), Mathf.Sin(theta) * Mathf.Sin(phi));
                }
            }

            // clockwise seen from outside: Unity's front faces
            var ballTriangles = new List<int>();
            int last = 2 + (Rings - 1) * Sides;
            for (int s = 0; s < Sides; s++)
            {
                int n = (s + 1) % Sides;
                ballTriangles.AddRange(new[] { 0, 2 + n, 2 + s });          // the top cap
                ballTriangles.AddRange(new[] { 1, last + s, last + n });    // the bottom cap
            }

            for (int r = 0; r + 1 < Rings; r++)
                for (int s = 0; s < Sides; s++)
                {
                    int n = (s + 1) % Sides;
                    int a = 2 + r * Sides + s, b = 2 + r * Sides + n, c = 2 + (r + 1) * Sides + s, d = 2 + (r + 1) * Sides + n;
                    ballTriangles.AddRange(new[] { a, b, c, b, d, c });
                }

            var triangles = new List<int>();
            for (int i = 0; i < Shape.Length; i++)
            {
                int start = i * SegmentVertices;
                foreach (var t in ballTriangles) triangles.Add(start + t);
                foreach (var t in ballTriangles) triangles.Add(start + BallVertices + t);
                int side = start + 2 * BallVertices;   // ring at a: side + s, ring at b: side + Sides + s
                for (int s = 0; s < Sides; s++)
                {
                    int n = (s + 1) % Sides;
                    triangles.AddRange(new[] { side + s, side + Sides + s, side + n, side + n, side + Sides + s, side + Sides + n });
                }
            }

            _triangles = triangles.ToArray();
            _vertexCount = Shape.Length * SegmentVertices;
        }

        void Build(Hand hand)
        {
            hand.root = new GameObject(hand.side + " Hand");
            hand.root.transform.SetParent(transform, false);
            hand.vertices = new Vector3[_vertexCount];
            hand.normals = new Vector3[_vertexCount];
            hand.mesh = new Mesh { name = hand.side + " Hand" };
            hand.mesh.MarkDynamic();
            hand.mesh.vertices = hand.vertices;
            hand.mesh.normals = hand.normals;
            hand.mesh.triangles = _triangles;
            hand.root.AddComponent<MeshFilter>().sharedMesh = hand.mesh;
            var renderer = hand.root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            hand.root.SetActive(false);
        }

        // Fills the vertices of every capsule from the joints (in the hand object's own space). False if a joint is missing.
        bool Fill(Hand hand)
        {
            var space = hand.root.transform;
            var v = hand.vertices;
            var n = hand.normals;
            for (int i = 0; i < Shape.Length; i++)
            {
                var segment = Shape[i];
                if (!hand.poses.TryGetValue(segment.a, out var pa) || !hand.poses.TryGetValue(segment.b, out var pb)) return false;
                var a = space.InverseTransformPoint(pa.position);
                var b = space.InverseTransformPoint(pb.position);
                float ra = segment.ra, rb = segment.rb;
                var axis = b - a;
                float length = axis.magnitude;
                if (segment.tip && length > rb * 1.5f)
                {
                    b = a + axis * ((length - rb) / length);
                    axis = b - a;
                    length = axis.magnitude;
                }

                axis = length > 1e-5f ? axis / length : Vector3.up;
                var turn = Quaternion.FromToRotation(Vector3.up, axis);
                int start = i * SegmentVertices;

                for (int k = 0; k < BallVertices; k++)
                {
                    var d = turn * _ball[k];
                    v[start + k] = a + d * ra;
                    n[start + k] = d;
                    v[start + BallVertices + k] = b + d * rb;
                    n[start + BallVertices + k] = d;
                }

                // the cone side touches both balls: its normal leans by the taper
                float sin = length > 1e-5f ? Mathf.Clamp((ra - rb) / length, -0.95f, 0.95f) : 0f;
                float cos = Mathf.Sqrt(1f - sin * sin);
                int side = start + 2 * BallVertices;
                for (int s = 0; s < Sides; s++)
                {
                    float phi = 2f * Mathf.PI * s / Sides;
                    var radial = turn * new Vector3(Mathf.Cos(phi), 0f, Mathf.Sin(phi));
                    var normal = radial * cos + axis * sin;
                    v[side + s] = a + normal * ra;
                    n[side + s] = normal;
                    v[side + Sides + s] = b + normal * rb;
                    n[side + Sides + s] = normal;
                }
            }

            hand.mesh.vertices = v;
            hand.mesh.normals = n;
            hand.mesh.RecalculateBounds();
            return true;
        }

        // ---------------------------------------------------------------- reading the hands

        /// <summary>Reads the hands; called by <see cref="VRViewer"/> at the start of its frame.</summary>
        public void Tick()
        {
            if (_subsystem == null || !_subsystem.running)
            {
                _subsystem = null;
                Found.Clear();
                SubsystemManager.GetSubsystems(Found);
                foreach (var s in Found) if (s.running) { _subsystem = s; break; }
            }

            Read(_left, _subsystem != null ? _subsystem.leftHand : default, _subsystem != null);
            Read(_right, _subsystem != null ? _subsystem.rightHand : default, _subsystem != null);
        }

        void Read(Hand hand, XRHand data, bool available)
        {
            hand.pinchStarted = false;
            hand.tracked = available && data.isTracked;
            if (!hand.tracked)
            {
                hand.pinching = false;
                if (hand.root.activeSelf) hand.root.SetActive(false);
                return;
            }

            hand.poses.Clear();
            foreach (var segment in Shape) { Store(hand, data, segment.a); Store(hand, data, segment.b); }

            bool whole = Fill(hand);
            if (hand.root.activeSelf != whole) hand.root.SetActive(whole);

            if (hand.poses.TryGetValue(XRHandJointID.ThumbTip, out var thumb) && hand.poses.TryGetValue(XRHandJointID.IndexTip, out var index))
            {
                float gap = Vector3.Distance(thumb.position, index.position);
                if (!hand.pinching && gap < PinchOn) { hand.pinching = true; hand.pinchStarted = true; }
                else if (hand.pinching && gap > PinchOff) hand.pinching = false;
            }
        }

        // A joint's pose in the world: XR Hands gives it in the tracking space, which is the rig.
        void Store(Hand hand, XRHand data, XRHandJointID id)
        {
            if (hand.poses.ContainsKey(id)) return;
            if (!data.GetJoint(id).TryGetPose(out var local)) return;
            hand.poses[id] = new Pose(_rig.TransformPoint(local.position), _rig.rotation * local.rotation);
        }
    }
}
