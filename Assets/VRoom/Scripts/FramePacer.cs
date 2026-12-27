using ITKamianets.Engine.Input;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace VRoom
{
    /// <summary>
    /// Keeps the video card from drawing more than anybody sees. Without a limit VRoom took the whole card for a picture that
    /// stands still: the computer got hot and the local model of the agent had nothing left to think with. Now it draws as often
    /// as the screen shows while the view moves (walking must be even, and so must the mirrors), 60 times a second while something
    /// else is done (the mouse, a key, the wheel), 20 when nothing happens, and 15 while the agent thinks. In a headset it steps aside: there the headset sets the pace.
    /// </summary>
    public class FramePacer : MonoBehaviour
    {
        const int Active = 60, Idle = 20, Thinking = 15;
        const float StayActive = 2f;   // seconds after the last sign of life, so that doors, pages and fades end smoothly

        /// <summary>The agent's model is answering on this video card.</summary>
        public static bool ModelThinking { get; set; }

        /// <summary>Something in the room moves by itself (a door of a cabinet, running water): it is drawn as evenly as a walk.</summary>
        public static void Moves() => _moves = Time.frameCount;
        static int _moves = -10;

        const string MapName = "Activity";

        const float StayMoving = 0.5f;

        float _activeUntil, _movingUntil;
        InputAction _any;
        Transform _view;
        Vector3 _viewPosition;
        Quaternion _viewRotation;
        int _before, _syncBefore;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Begin()
        {
            ModelThinking = false;
            _moves = -10;
            if (FindAnyObjectByType<VRViewer>() != null) return;
            var go = new GameObject("FramePacer");
            DontDestroyOnLoad(go);
            go.AddComponent<FramePacer>();
        }

        void Awake()
        {
            // one action for every sign of life: the mouse moves, a button, the wheel, a finger, any key
            var map = EngineInput.Default.Asset.FindActionMap(MapName) ?? EngineInput.Default.AddMap(MapName, m =>
            {
                var any = m.AddAction("Any", InputActionType.PassThrough);
                foreach (var path in new[] { "<Mouse>/delta", "<Mouse>/scroll", "<Mouse>/leftButton", "<Mouse>/rightButton", "<Mouse>/middleButton", "<Keyboard>/anyKey" })
                    any.AddBinding(path, groups: EngineInputActions.Groups.KeyboardMouse);
                any.AddBinding("<Touchscreen>/primaryTouch/press", groups: EngineInputActions.Groups.Touch);
                any.AddBinding("<Touchscreen>/primaryTouch/delta", groups: EngineInputActions.Groups.Touch);
            });
            _any = map.FindAction("Any", true);
            _any.performed += OnAny;
            _before = Application.targetFrameRate;
            _syncBefore = QualitySettings.vSyncCount;
            Wake();
        }

        void OnDestroy()
        {
            if (_any != null) _any.performed -= OnAny;
            Application.targetFrameRate = _before;
            QualitySettings.vSyncCount = _syncBefore;
        }

        void Wake() => _activeUntil = Time.unscaledTime + StayActive;

        void OnAny(InputAction.CallbackContext context) => Wake();

        void LateUpdate()
        {
            if (XRSettings.isDeviceActive) { Pace(_before, _syncBefore); return; }

            // the view also moves by itself: a held key, the edge of the screen, the camera flying to a room
            var cam = Camera.main;
            if (cam != null)
            {
                var t = cam.transform;
                if (t != _view || (t.position - _viewPosition).sqrMagnitude > 1e-8f || Quaternion.Angle(t.rotation, _viewRotation) > 0.01f)
                {
                    Wake();
                    _movingUntil = Time.unscaledTime + StayMoving;
                }

                _view = t;
                _viewPosition = t.position;
                _viewRotation = t.rotation;
            }

            if (Time.frameCount - _moves <= 1) _movingUntil = Mathf.Max(_movingUntil, Time.unscaledTime + 0.1f);

            if (!ModelThinking && Time.unscaledTime < _movingUntil)
            {
                // one picture for each refresh of the screen (every second one on a very fast screen): no picture stays longer than another
                int screen = Mathf.Max(Active, Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value));
                bool fast = screen > 170;
                Pace(fast ? screen / 2 : screen, fast ? 2 : 1);
                return;
            }

            Pace(ModelThinking ? Thinking : Time.unscaledTime < _activeUntil ? Active : Idle, 0);
        }

        static void Pace(int rate, int sync)
        {
            if (QualitySettings.vSyncCount != sync) QualitySettings.vSyncCount = sync;
            if (Application.targetFrameRate != rate) Application.targetFrameRate = rate;
        }
    }
}
