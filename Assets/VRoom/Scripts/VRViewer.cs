using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using Side = UnityEngine.XR.Hands.Handedness;

namespace VRoom
{
    /// <summary>
    /// The VR version for Meta Quest 3: an apartment to walk through and furnish. First a panel signs in to the VRoom
    /// account (a code typed at google.com/device on a phone) and lists the account's projects; the chosen one (or the demo
    /// apartment 3A) is built. The hands are drawn as clear outlines, holding the controllers or bare.
    /// With controllers: the right ray and trigger press buttons, pick, move and put down furniture, and a press on the
    /// floor carries the player there; left stick walks (where the head looks), right stick turns in steps, B shows the
    /// technical networks, A opens the Assetra furniture catalog and Y the menu.
    /// Live view: «Переглянути у VR» on the computer opens that project here, and every change made on the computer shows within
    /// a couple of seconds (the account copy is checked every 1.5 s).
    /// With bare hands: the right hand points, a pinch of the thumb and the index finger presses (the floor: steps there);
    /// the left hand: a short pinch opens the catalog, a long one the menu, a pinch dragged sideways turns (the chosen piece,
    /// else the player).
    /// Walls stop the body;
    /// furniture does not.
    /// </summary>
    public class VRViewer : MonoBehaviour
    {
        const float WalkSpeed = 1.8f;
        const float SnapAngle = 45f;
        const float RayLength = 6f;

        [SerializeField] TMPro.TMP_FontAsset font;
        [Tooltip("JSON of the 'TVs and Limited Input devices' OAuth client (Assets/VRoom/Firebase/google-oauth-tv-client.json) for the sign-in with a code.")]
        [SerializeField] TextAsset googleTvClientJson;
        [Tooltip("The clear hands with an outline (Assets/VRoom/Materials/GhostHand.mat, shader VRoom/GhostHand).")]
        [SerializeField] Material handMaterial;
        [Tooltip("Flat colour for the panels, the pointer and the step target (Assets/VRoom/Materials/Flat.mat, shader VRoom/Flat): a primitive's own material is missing from a Quest build and draws magenta.")]
        [SerializeField] Material flatMaterial;

        Transform _rig, _head, _leftController, _rightController, _ray, _cursor, _target;
        ApartmentWallBuilder _builder;
        VrMenu _menu;
        VrActs _acts;
        VrHands _hands;
        InputAction _move, _turn, _toggle, _menuButton, _catalogButton, _press, _leftTracked, _rightTracked, _aimPosition, _aimRotation;
        InputAction[] Actions => new[] { _move, _turn, _toggle, _menuButton, _catalogButton, _press, _leftTracked, _rightTracked, _aimPosition, _aimRotation };
        bool _placed, _turned, _pressed, _hasInside;
        Vector2 _lastInside;   // the last place of the head inside the apartment
        int _toolsVersion = -1;
        bool _toolsCarrying, _toolsSelected, _toolsLoading;

        void Awake()
        {
            EmptyWorld.UseDefaultLighting();
            if (flatMaterial != null) VrPaint.Template = flatMaterial;
            foreach (var old in FindObjectsByType<Camera>()) Destroy(old.gameObject);

            _rig = new GameObject("XR Rig").transform;
            MirrorGlass.Body = _rig;   // the hands and the pointer are not seen in the mirrors

            // the head: the camera follows the headset
            var headObject = new GameObject("Head") { tag = "MainCamera" };
            headObject.SetActive(false);
            headObject.transform.SetParent(_rig, false);
            var camera = headObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.03f;
            camera.farClipPlane = 200f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            headObject.AddComponent<AudioListener>();
            var driver = headObject.AddComponent<TrackedPoseDriver>();
            driver.positionInput = new InputActionProperty(new InputAction("position", binding: "<XRHMD>/centerEyePosition"));
            driver.rotationInput = new InputActionProperty(new InputAction("rotation", binding: "<XRHMD>/centerEyeRotation"));
            headObject.SetActive(true);
            _head = headObject.transform;

            // the controllers: their poses aim the ray; a small bar shows one only when its hand is not seen
            _leftController = MakeController("Left Controller", "{LeftHand}");
            _rightController = MakeController("Right Controller", "{RightHand}");

            _hands = new GameObject("Hands").AddComponent<VrHands>();
            _hands.transform.SetParent(_rig, false);
            _hands.Init(_rig, _head, handMaterial);

            // pointing: a faint white beam only towards a panel (like the Meta home), a white dot where it lands, and a
            // disc on the floor where a press would carry the player
            _ray = Bar("Pointer Ray");
            _ray.GetComponent<Renderer>().sharedMaterial = VrPaint.Clear(new Color(1f, 1f, 1f, 0.28f));
            _cursor = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
            _cursor.name = "Pointer Dot";
            Destroy(_cursor.GetComponent<Collider>());
            VrPaint.Paint(_cursor.GetComponent<Renderer>(), Color.white);
            _cursor.localScale = Vector3.one * 0.012f;
            _cursor.gameObject.SetActive(false);
            _target = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
            _target.name = "Step Target";
            Destroy(_target.GetComponent<Collider>());
            VrPaint.Paint(_target.GetComponent<Renderer>(), new Color(0.58f, 0.40f, 0.96f));
            _target.localScale = new Vector3(0.35f, 0.005f, 0.35f);
            _target.gameObject.SetActive(false);

            _move = new InputAction("move", InputActionType.Value, "<XRController>{LeftHand}/thumbstick");
            _turn = new InputAction("turn", InputActionType.Value, "<XRController>{RightHand}/thumbstick");
            _toggle = new InputAction("networks", InputActionType.Button, "<XRController>{RightHand}/secondaryButton");
            _toggle.performed += _ => { if (_builder.Ready) _builder.VrToggleNetworks(); };
            // Y: the menu (the projects); A: the furniture catalog
            _menuButton = new InputAction("menu", InputActionType.Button, "<XRController>{LeftHand}/secondaryButton");
            _menuButton.performed += _ => _menu.Toggle();
            _catalogButton = new InputAction("catalog", InputActionType.Button, "<XRController>{RightHand}/primaryButton");
            _catalogButton.performed += _ => _menu.ToggleCatalog();
            _press = new InputAction("press", InputActionType.Button);
            _press.AddBinding("<XRController>{RightHand}/triggerPressed");
            _press.AddBinding("<XRController>{RightHand}/{TriggerButton}");
            _press.performed += _ => _pressed = true;
            _leftTracked = new InputAction("left tracked", InputActionType.Button, "<XRController>{LeftHand}/isTracked");
            _rightTracked = new InputAction("right tracked", InputActionType.Button, "<XRController>{RightHand}/isTracked");
            // the aim of the right controller (along its tip), steadier for pointing than its grip
            _aimPosition = new InputAction("aim position", InputActionType.Value, "<XRController>{RightHand}/pointerPosition");
            _aimRotation = new InputAction("aim rotation", InputActionType.Value, "<XRController>{RightHand}/pointerRotation");
            foreach (var action in Actions) action.Enable();

            _builder = new GameObject("ApartmentWallBuilder").AddComponent<ApartmentWallBuilder>();
            _builder.VrMode = true;
            _builder.UseShell = true;

            // the sign-in and the account's projects; nothing is built until the player picks something
            _menu = new GameObject("VR Menu").AddComponent<VrMenu>();
            _menu.transform.SetParent(_rig, false);
            _menu.Init(_head, font, googleTvClientJson != null ? googleTvClientJson.text : null, _builder);
            _acts = new GameObject("VR Furniture Buttons").AddComponent<VrActs>();
            _acts.Init(_head, font, _builder);
            _menu.DemoChosen += () =>
            {
                _builder.VrOpenDemo();
                _liveId = null;
                Opened();
            };
            _menu.ProjectChosen += (id, name, json, savedAt) =>
            {
                if (_builder.VrOpenProject(json)) { _liveId = id; _liveStamp = savedAt; Opened(); }
                else _menu.ShowError(name, "Цю квартиру не вдалося побудувати: у збереженні немає стін.");
            };
        }

        // ---------------------------------------------------------------- live view: what the computer does, the headset shows

        const int LiveEveryMs = 1500;
        const double LiveFreshMinutes = 30;   // a "Переглянути у VR" pressed this long before the headset started still counts

        string _liveId, _liveStamp;   // the account project on the scene and the copy of it that was built

        // Asks the account every 1.5 s: did the computer press "Переглянути у VR" (another project to show), and did the
        // open project change (the computer moved furniture, drew a wall)? Then rebuilds it where the player stands.
        async void LiveLoop()
        {
            string seen = null;
            bool first = true;
            while (this != null)
            {
                await System.Threading.Tasks.Task.Delay(LiveEveryMs);
                if (this == null) return;
                var firebase = ITKamianets.Engine.Firebase.EngineFirebase.Current;
                if (firebase == null || !firebase.Auth.IsSignedIn) continue;

                try
                {
                    var target = await firebase.LoadProgressAsync<VrLiveTarget>(ApartmentWallBuilder.VrLiveKey, null);
                    if (this == null) return;
                    if (target != null && !string.IsNullOrEmpty(target.at) && target.at != seen)
                    {
                        bool fresh = !first || (System.DateTime.TryParse(target.at, null, System.Globalization.DateTimeStyles.RoundtripKind, out var at)
                                                && (System.DateTime.UtcNow - at.ToUniversalTime()).TotalMinutes < LiveFreshMinutes);
                        if (!fresh || string.IsNullOrEmpty(target.id)) seen = target.at;   // an old press: not news
                        else if (!_builder.VrEditing)
                        {
                            // the computer sends the project and the press at the same moment: until the project's copy
                            // is in the account, the press is tried again on the next round
                            var room = await ApartmentWallBuilder.LoadCloudRoomAsync(target.id);
                            if (this == null) return;
                            if (room != null && !string.IsNullOrEmpty(room.json) && _builder.VrOpenProject(room.json, target.id == _liveId))
                            {
                                seen = target.at;
                                bool same = target.id == _liveId;
                                _liveId = target.id;
                                _liveStamp = room.savedAt;
                                if (same) _menu.HasScene = true;   // the same project again: the player stays where they are
                                else Opened();
                            }
                        }
                    }

                    first = false;

                    if (_liveId != null && _builder.Ready && !_builder.VrEditing)
                    {
                        var room = await ApartmentWallBuilder.LoadCloudRoomAsync(_liveId);
                        if (this == null) return;
                        var known = Newer(_liveStamp, _builder.VrCloudStamp);
                        if (room != null && !string.IsNullOrEmpty(room.json) && string.CompareOrdinal(room.savedAt ?? "", known ?? "") > 0 && !_builder.VrEditing)
                        {
                            _liveStamp = room.savedAt;
                            _builder.VrOpenProject(room.json, true);   // rebuilt; the player keeps their place
                        }
                    }
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning("[VRoom] Живий перегляд: " + e.Message);
                }
            }
        }

        static string Newer(string a, string b) => string.CompareOrdinal(a ?? "", b ?? "") >= 0 ? a : b;

        // A project is built: the head goes to its hall and the panel steps aside (Y brings it back).
        void Opened()
        {
            _placed = false;
            _hasInside = false;
            _menu.HasScene = true;
            _menu.Hide();
        }

        Transform MakeController(string name, string hand)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_rig, false);
            go.transform.localScale = new Vector3(0.04f, 0.04f, 0.14f);
            VrPaint.Paint(go.GetComponent<Renderer>(), new Color(0.58f, 0.40f, 0.96f));
            go.SetActive(false);
            var driver = go.AddComponent<TrackedPoseDriver>();
            driver.positionInput = new InputActionProperty(new InputAction("position", binding: "<XRController>" + hand + "/devicePosition"));
            driver.rotationInput = new InputActionProperty(new InputAction("rotation", binding: "<XRController>" + hand + "/deviceRotation"));
            go.SetActive(true);
            return go.transform;
        }

        Transform Bar(string name)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_rig, false);
            go.SetActive(false);
            return go.transform;
        }

        void Start()
        {
            // the floor is the zero of height; when the runtime cannot do that, the eyes are lifted by hand
            var systems = new List<XRInputSubsystem>();
            SubsystemManager.GetSubsystems(systems);
            bool floor = false;
            foreach (var s in systems) floor |= s.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);
            if (!floor) _rig.position = new Vector3(0f, 1.6f, 0f);
            _rigY = _rig.position.y;
            LiveLoop();
        }

        void OnDestroy()
        {
            foreach (var action in Actions) action?.Dispose();
        }

        void Update()
        {
            _hands.Tick();
            bool leftController = ControllerTracked(_leftTracked, XRNode.LeftHand);
            bool rightController = ControllerTracked(_rightTracked, XRNode.RightHand);
            _leftController.gameObject.SetActive(leftController && !_hands.Tracked(Side.Left));
            _rightController.gameObject.SetActive(rightController && !_hands.Tracked(Side.Right));

            // the ray and the press: the right controller (its aim, else its grip), or else the right bare hand and its pinch
            Ray? pointer = null;
            bool press = _pressed;
            _pressed = false;
            if (rightController) pointer = ControllerRay();
            else if (_hands.TryGetRay(Side.Right, out var handRay))
            {
                pointer = handRay;
                press |= _hands.PinchStarted(Side.Right);
            }

            if (!leftController) LeftHandGestures();
            else _gesture = Gesture.None;

            bool onMenu = _menu.Point(pointer, out float menuDistance);
            bool onAct = _acts.Point(onMenu ? null : pointer, out float actDistance);
            bool onPanel = onMenu || onAct;
            float length = onMenu ? menuDistance : onAct ? actDistance : RayLength;
            bool stepTarget = false, stairsTarget = false;
            Vector3 step = default;

            if (_builder.Ready)
            {
                _builder.VrPoint(onPanel ? (Ray?)null : pointer);
                if (!onPanel && !_builder.Seated && pointer.HasValue && pointer.Value.direction.y < -0.05f && !_builder.VrCarrying)
                {
                    // where a press on the floor would carry the player
                    var ray = pointer.Value;
                    float distance = -ray.origin.y / ray.direction.y;
                    if (_builder.VrStairsHit(ray, RayLength, out var onStairs))
                    {
                        step = onStairs;   // a press on the stairs leads to the other floor
                        length = Vector3.Distance(ray.origin, onStairs);
                        stairsTarget = true;
                    }
                    else if (distance > 0f && distance < RayLength)
                    {
                        step = ray.GetPoint(distance);
                        length = distance;
                        var allowed = _builder.VrResolve(new Vector2(step.x, step.z));
                        stepTarget = (allowed - new Vector2(step.x, step.z)).sqrMagnitude < 0.01f && _builder.VrInside(allowed);
                    }
                }
            }

            if (press && pointer.HasValue)
            {
                if (onMenu) _menu.Press();
                else if (onAct) _acts.Press();
                else if (_builder.Ready && !_builder.VrPress(pointer.Value))
                {
                    if (stairsTarget) StepTo(_builder.VrTakeStairs());
                    else if (stepTarget) StepTo(step);
                }
            }

            SyncTools();
            DrawRay(onPanel ? pointer : null, length, (stepTarget || stairsTarget) && !onPanel ? step : (Vector3?)null);
            if (_builder.Ready && !Sit()) Walk();
        }

        // The panel shows the furniture tools while a piece is carried or selected, and follows their changes.
        void SyncTools()
        {
            if (!_builder.Ready) return;
            bool carrying = _builder.VrCarrying, selected = _builder.VrHasSelection || _builder.DoorPicking, loading = _builder.VrLoading;
            bool changed = carrying != _toolsCarrying || selected != _toolsSelected || loading != _toolsLoading;
            bool refresh = _menu.ShowingTools && _builder.Version != _toolsVersion;   // a new message, a new angle
            if (!changed && !refresh) return;
            _toolsCarrying = carrying;
            _toolsSelected = selected;
            _toolsLoading = loading;
            _toolsVersion = _builder.Version;
            if (carrying || selected || loading || _menu.ShowingTools) _menu.ShowTools();
        }

        // A controller counts as in hand when the Input System or the XR device list says it is tracked (either can lag
        // behind on the headset).
        static bool ControllerTracked(InputAction tracked, XRNode node)
        {
            if (tracked.IsPressed()) return true;
            var device = InputDevices.GetDeviceAtXRNode(node);
            return device.isValid && device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool on) && on;
        }

        Ray ControllerRay()
        {
            var rotation = _aimRotation.ReadValue<Quaternion>();
            if (Mathf.Abs(rotation.x) + Mathf.Abs(rotation.y) + Mathf.Abs(rotation.z) + Mathf.Abs(rotation.w) > 0.5f)
            {
                var position = _rig.TransformPoint(_aimPosition.ReadValue<Vector3>());
                return new Ray(position, _rig.rotation * rotation * Vector3.forward);
            }

            return new Ray(_rightController.position, _rightController.forward);
        }

        // ---------------------------------------------------------------- the left bare hand

        const float GestureTap = 0.5f;       // a pinch released sooner, without a drag: the catalog (like A)
        const float GestureHold = 0.8f;      // a pinch held this long, without a drag: the menu (like Y)
        const float GestureDrag = 0.025f;    // metres sideways that make a pinch a turn
        const float TurnStep = 0.06f;        // metres sideways per step of turning

        enum Gesture { None, Pinch, Turn, Held }

        Gesture _gesture;
        float _gestureStart;
        Vector3 _gestureFrom;   // where the pinch was at the last step

        // Without the left controller the left hand does what A, Y and the right stick do: a short pinch opens the
        // furniture catalog, a long one the menu, and a pinch dragged sideways turns: the piece in hand or chosen
        // (15° a step), otherwise the player (45° a step, round the head).
        void LeftHandGestures()
        {
            if (!_hands.Pinching(Side.Left) || !_hands.TryGetPinchPoint(Side.Left, out var point))
            {
                if (_gesture == Gesture.Pinch && Time.time - _gestureStart < GestureTap) _menu.ToggleCatalog();
                _gesture = Gesture.None;
                return;
            }

            if (_gesture == Gesture.None)
            {
                _gesture = Gesture.Pinch;
                _gestureStart = Time.time;
                _gestureFrom = point;
                return;
            }

            var right = Vector3.ProjectOnPlane(_head.right, Vector3.up).normalized;
            float sideways = Vector3.Dot(point - _gestureFrom, right);
            if (_gesture == Gesture.Pinch && Mathf.Abs(sideways) > GestureDrag) _gesture = Gesture.Turn;

            if (_gesture == Gesture.Turn)
            {
                if (Mathf.Abs(sideways) < TurnStep) return;
                float direction = Mathf.Sign(sideways);
                _gestureFrom += right * (direction * TurnStep);
                if (_builder.Ready && (_builder.VrCarrying || _builder.VrHasSelection)) _builder.VrRotate(direction * 15f);
                else if (_builder.Ready) _rig.RotateAround(_head.position, Vector3.up, direction * SnapAngle);
                return;
            }

            if (_gesture == Gesture.Pinch && Time.time - _gestureStart >= GestureHold)
            {
                _gesture = Gesture.Held;
                _menu.Toggle();
            }
        }

        // The beam and its dot show only while the pointer is on a panel; elsewhere the furniture frame or the floor disc
        // shows what a press would do.
        void DrawRay(Ray? pointer, float length, Vector3? target)
        {
            _ray.gameObject.SetActive(pointer.HasValue);
            _cursor.gameObject.SetActive(pointer.HasValue);
            if (pointer.HasValue)
            {
                var ray = pointer.Value;
                _ray.position = ray.origin + ray.direction * (length / 2f);
                _ray.rotation = Quaternion.LookRotation(ray.direction);
                _ray.localScale = new Vector3(0.002f, 0.002f, length);
                _cursor.position = ray.GetPoint(length - 0.004f);
            }

            _target.gameObject.SetActive(target.HasValue);
            if (target.HasValue) _target.position = target.Value + Vector3.up * 0.01f;
        }

        // A press on the floor: the head goes above that point (the body keeps its own steps in the room).
        void StepTo(Vector3 point)
        {
            var head = _head.position;
            _rig.position = new Vector3(_rig.position.x + point.x - head.x, _rigY, _rig.position.z + point.z - head.z);
            _builder.VrLeaveStairs();
            _lastHead = _lastInside = new Vector2(point.x, point.z);
            _hasInside = true;
        }

        int _seat;                    // the seat that is taken (ApartmentWallBuilder.SeatNumber), 0 = on foot
        Vector3 _seatFromPosition;    // where the rig was before
        Quaternion _seatFromTurn;

        // In a chair or on a bed: the room comes to the eyes of the player, who may sit or stand in the real one. The left stick gets up.
        bool Sit()
        {
            if (_builder.Seated && _placed && _move.ReadValue<Vector2>().magnitude > 0.7f) _builder.StandUp();
            if (!_builder.Seated || !_placed)
            {
                if (_seat == 0) return false;
                _seat = 0;
                if (!_placed) return false;   // another project: the player starts in its hall
                _rig.SetPositionAndRotation(_seatFromPosition, _seatFromTurn);
                _lastHead = new Vector2(_head.position.x, _head.position.z);
                return false;
            }

            if (_seat != _builder.SeatNumber)
            {
                if (_seat == 0) { _seatFromPosition = _rig.position; _seatFromTurn = _rig.rotation; }
                _seat = _builder.SeatNumber;
                _rig.RotateAround(_head.position, Vector3.up, Mathf.DeltaAngle(_head.eulerAngles.y, _builder.SeatYaw));
                _rig.position += _builder.SeatEye - _head.position;
            }

            return true;
        }

        float _rigY;          // the height of the rig when the player stands on a floor
        Vector2 _lastHead;    // where the head was after the last step

        void Walk()
        {
            if (!_placed)
            {
                // the first frame after the apartment is built: the head goes to the hall
                var spawn = _builder.VrSpawn;
                var local = _head.localPosition;
                _rig.position = new Vector3(spawn.x - local.x, _rigY, spawn.z - local.z);
                _builder.VrLeaveStairs();
                _lastHead = new Vector2(_head.position.x, _head.position.z);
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

            // walking with the left stick, in the direction the head looks; walls push the body back, furniture does not
            var stick = _move.ReadValue<Vector2>();
            var forward = Vector3.ProjectOnPlane(_head.forward, Vector3.up).normalized;
            var right = Vector3.ProjectOnPlane(_head.right, Vector3.up).normalized;
            var delta = (forward * stick.y + right * stick.x) * (WalkSpeed * Time.deltaTime);
            var head = _head.position;
            var wanted = new Vector2(head.x + delta.x, head.z + delta.z);
            var walked = _builder.VrWalk(_lastHead, wanted);   // the stairs lift the player
            var allowed = new Vector2(walked.x, walked.z);
            if (!_builder.VrOnStairs && !_builder.VrInside(allowed)) allowed = new Vector2(head.x, head.z);   // the outer contour is the edge of the world
            _rig.position = new Vector3(_rig.position.x + allowed.x - head.x, _rigY + walked.y, _rig.position.z + allowed.y - head.z);
            _lastHead = allowed;

            // walking in the real room may carry the head out too: then the apartment slides back under it
            var now = new Vector2(_head.position.x, _head.position.z);
            if (_builder.VrInside(now)) { _lastInside = now; _hasInside = true; }
            else if (_hasInside) _rig.position += new Vector3(_lastInside.x - now.x, 0f, _lastInside.y - now.y);
        }
    }
}
