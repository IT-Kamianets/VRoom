using UnityEngine;
using UnityEngine.XR;

namespace VRoom
{
    /// <summary>
    /// Keeps the video card from drawing more than anybody sees. Without a limit VRoom took the whole card for a picture that
    /// stands still: the computer got hot and the local model of the agent had nothing left to think with. Now it draws 60 times a
    /// second while something is done (the mouse, a key, the wheel, the view moves), 20 when nothing happens, and 15 while the
    /// agent thinks. In a headset it steps aside: there the headset sets the pace.
    /// </summary>
    public class FramePacer : MonoBehaviour
    {
        const int Active = 60, Idle = 20, Thinking = 15;
        const float StayActive = 2f;   // seconds after the last sign of life, so that doors, pages and fades end smoothly

        /// <summary>The agent's model is answering on this video card.</summary>
        public static bool ModelThinking { get; set; }

        float _activeUntil;
        Vector2 _mouse;
        Transform _view;
        Vector3 _viewPosition;
        Quaternion _viewRotation;
        int _before;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Begin()
        {
            ModelThinking = false;
            if (FindAnyObjectByType<VRViewer>() != null) return;
            var go = new GameObject("FramePacer");
            DontDestroyOnLoad(go);
            go.AddComponent<FramePacer>();
        }

        void Awake()
        {
            useGUILayout = false;   // OnGUI only listens here, it draws nothing
            _before = Application.targetFrameRate;
            Wake();
        }

        void OnDestroy() => Application.targetFrameRate = _before;

        void Wake() => _activeUntil = Time.unscaledTime + StayActive;

        void OnGUI()
        {
            var e = Event.current;
            if (e.isMouse || e.isKey || e.isScrollWheel || (e.mousePosition - _mouse).sqrMagnitude > 1f) Wake();
            _mouse = e.mousePosition;
        }

        void LateUpdate()
        {
            if (XRSettings.isDeviceActive) { Pace(_before); return; }

            // the view also moves by itself: a held key, the edge of the screen, the camera flying to a room
            var cam = Camera.main;
            if (cam != null)
            {
                var t = cam.transform;
                if (t != _view || (t.position - _viewPosition).sqrMagnitude > 1e-8f || Quaternion.Angle(t.rotation, _viewRotation) > 0.01f) Wake();
                _view = t;
                _viewPosition = t.position;
                _viewRotation = t.rotation;
            }

            Pace(ModelThinking ? Thinking : Time.unscaledTime < _activeUntil ? Active : Idle);
        }

        static void Pace(int rate)
        {
            if (Application.targetFrameRate != rate) Application.targetFrameRate = rate;
        }
    }
}
