using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;

namespace VRoom
{
    /// <summary>
    /// The simplified VR version for Meta Quest 3: the ready apartment 3A, built from its plan, to walk through.
    /// Left stick: walk (where the head looks). Right stick: turn in steps. B (right): show / hide the technical
    /// networks (electrical, plumbing, heating and ventilation, gas, low voltage). Walls stop the body.
    /// </summary>
    public class VRViewer : MonoBehaviour
    {
        const float WalkSpeed = 1.8f;
        const float SnapAngle = 45f;

        Transform _rig, _head;
        ApartmentWallBuilder _builder;
        InputAction _move, _turn, _toggle;
        bool _placed, _turned;

        void Awake()
        {
            EmptyWorld.UseDefaultLighting();
            foreach (var old in FindObjectsByType<Camera>(FindObjectsSortMode.None)) Destroy(old.gameObject);

            _rig = new GameObject("XR Rig").transform;

            // the head: the camera follows the headset
            var headObject = new GameObject("Head") { tag = "MainCamera" };
            headObject.SetActive(false);
            headObject.transform.SetParent(_rig, false);
            var camera = headObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 200f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            headObject.AddComponent<AudioListener>();
            var driver = headObject.AddComponent<TrackedPoseDriver>();
            driver.positionInput = new InputActionProperty(new InputAction("position", binding: "<XRHMD>/centerEyePosition"));
            driver.rotationInput = new InputActionProperty(new InputAction("rotation", binding: "<XRHMD>/centerEyeRotation"));
            headObject.SetActive(true);
            _head = headObject.transform;

            // the two controllers, as small bars
            MakeController("Left Controller", "{LeftHand}");
            MakeController("Right Controller", "{RightHand}");

            _move = new InputAction("move", InputActionType.Value, "<XRController>{LeftHand}/thumbstick");
            _turn = new InputAction("turn", InputActionType.Value, "<XRController>{RightHand}/thumbstick");
            _toggle = new InputAction("networks", InputActionType.Button, "<XRController>{RightHand}/secondaryButton");
            _toggle.performed += _ => _builder.VrToggleNetworks();
            _move.Enable();
            _turn.Enable();
            _toggle.Enable();

            _builder = new GameObject("ApartmentWallBuilder").AddComponent<ApartmentWallBuilder>();
            _builder.VrMode = true;
            _builder.UseShell = true;
        }

        void MakeController(string name, string hand)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_rig, false);
            go.transform.localScale = new Vector3(0.04f, 0.04f, 0.14f);
            go.GetComponent<Renderer>().material.color = new Color(0.58f, 0.40f, 0.96f);
            go.SetActive(false);
            var driver = go.AddComponent<TrackedPoseDriver>();
            driver.positionInput = new InputActionProperty(new InputAction("position", binding: "<XRController>" + hand + "/devicePosition"));
            driver.rotationInput = new InputActionProperty(new InputAction("rotation", binding: "<XRController>" + hand + "/deviceRotation"));
            go.SetActive(true);
        }

        void Start()
        {
            // the floor is the zero of height; when the runtime cannot do that, the eyes are lifted by hand
            var systems = new List<XRInputSubsystem>();
            SubsystemManager.GetSubsystems(systems);
            bool floor = false;
            foreach (var s in systems) floor |= s.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);
            if (!floor) _rig.position = new Vector3(0f, 1.6f, 0f);
        }

        void OnDestroy()
        {
            _move?.Dispose();
            _turn?.Dispose();
            _toggle?.Dispose();
        }

        void Update()
        {
            if (_builder == null || !_builder.Ready) return;

            if (!_placed)
            {
                // the first frame after the apartment is built: the head goes to the hall
                var spawn = _builder.VrSpawn;
                var local = _head.localPosition;
                _rig.position = new Vector3(spawn.x - local.x, _rig.position.y, spawn.z - local.z);
                _placed = true;
            }

            // turning in steps with the right stick
            float turn = _turn.ReadValue<Vector2>().x;
            if (!_turned && Mathf.Abs(turn) > 0.7f)
            {
                _rig.RotateAround(_head.position, Vector3.up, Mathf.Sign(turn) * SnapAngle);
                _turned = true;
            }
            else if (Mathf.Abs(turn) < 0.3f) _turned = false;

            // walking with the left stick, in the direction the head looks; walls push the body back
            var stick = _move.ReadValue<Vector2>();
            var forward = Vector3.ProjectOnPlane(_head.forward, Vector3.up).normalized;
            var right = Vector3.ProjectOnPlane(_head.right, Vector3.up).normalized;
            var delta = (forward * stick.y + right * stick.x) * (WalkSpeed * Time.deltaTime);
            var head = _head.position;
            var wanted = new Vector2(head.x + delta.x, head.z + delta.z);
            var allowed = _builder.VrResolve(wanted);
            _rig.position += new Vector3(allowed.x - head.x, 0f, allowed.y - head.z);
        }
    }
}
