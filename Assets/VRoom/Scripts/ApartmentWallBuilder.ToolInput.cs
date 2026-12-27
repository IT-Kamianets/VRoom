using ITKamianets.Engine.Input;
using UnityEngine;
using UnityEngine.InputSystem;

namespace VRoom
{
    /// <summary>
    /// The mouse and the keys of what is on the cursor: the stairs that look for a place and the door that is being hung. They come from
    /// the actions of 3d-unity-input, not from the GUI events.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        const string ToolMap = "Placing";

        InputAction _pointAction, _putAction, _leaveAction, _turnAction, _freeAction;

        // what was done since the last frame
        Vector2 _toolMouse;          // GUI pixels, from the top left; in the frame of a click it is the place of the click
        bool _toolPut, _toolLeave, _toolCancel, _toolTurn, _toolFree;

        Vector2 _pointed, _pressedAt;
        bool _pointKnown, _pressed;
        double _pressTime;
        bool _toolsRested, _wasTyping, _stairsClickable;   // as it was at the end of the last frame, see UpdateTools

        void BeginToolInput()
        {
            var input = EngineInput.Default;
            var map = input.Asset.FindActionMap(ToolMap) ?? input.AddMap(ToolMap, m =>
            {
                const string kbm = EngineInputActions.Groups.KeyboardMouse, touch = EngineInputActions.Groups.Touch;
                var point = m.AddAction("Point", InputActionType.PassThrough, expectedControlLayout: "Vector2");
                point.AddBinding("<Mouse>/position", groups: kbm);
                point.AddBinding("<Touchscreen>/primaryTouch/position", groups: touch);
                var put = m.AddAction("Put", InputActionType.Button);
                put.AddBinding("<Mouse>/leftButton", groups: kbm);
                put.AddBinding("<Touchscreen>/primaryTouch/press", groups: touch);
                m.AddAction("Leave", InputActionType.Button).AddBinding("<Mouse>/rightButton", groups: kbm);
                m.AddAction("Turn", InputActionType.Button).AddBinding("<Keyboard>/r", groups: kbm);
                m.AddAction("Free", InputActionType.Button).AddBinding("<Keyboard>/alt", groups: kbm);
            });
            _pointAction = map.FindAction("Point", true);
            _putAction = map.FindAction("Put", true);
            _leaveAction = map.FindAction("Leave", true);
            _turnAction = map.FindAction("Turn", true);
            _freeAction = map.FindAction("Free", true);
            _pointAction.performed += OnToolPoint;
            _putAction.performed += OnToolPut;
        }

        void EndToolInput()
        {
            if (_pointAction != null) _pointAction.performed -= OnToolPoint;
            if (_putAction != null) _putAction.performed -= OnToolPut;
        }

        void OnToolPoint(InputAction.CallbackContext context)
        {
            _pointed = context.ReadValue<Vector2>();
            _pointKnown = true;
            if (_pressed && context.time == _pressTime) _pressedAt = _pointed;   // the button and the place came together, the button first
        }

        // A click counts where it was made, not where the mouse is by the end of a long frame.
        void OnToolPut(InputAction.CallbackContext context)
        {
            _pressed = true;
            _pressedAt = _pointed;
            _pressTime = context.time;
        }

        static Ray GuiRay(Camera cam, Vector2 mouse) => cam.ScreenPointToRay(new Vector3(mouse.x, Screen.height - mouse.y, 0f));

        bool ToolsRest => VrMode || HideGuiOverlay || !Ready;
        bool TypingNow => _editKind != 0 || _roomEdit >= 0 || (TypingInField != null && TypingInField());   // the keys belong to the text, the mouse does not

        // The GUI events and the text fields come before Update: an Escape that has just closed a field or a dialog, or a click that has
        // just put a piece of furniture down, must not count here once more. So the state of the last frame is asked too.
        void UpdateTools()
        {
            bool rested = _toolsRested, typing = _wasTyping || TypingNow, clickable = _stairsClickable;
            var cam = Camera.main;
            if (_pointAction != null && _pointKnown && cam != null && !rested && !ToolsRest)
            {
                _toolPut = _pressed;
                _toolLeave = _leaveAction.WasPressedThisFrame();
                _toolCancel = !typing && EngineInput.Default.UI.Cancel.WasPressedThisFrame();
                _toolTurn = !typing && _turnAction.WasPressedThisFrame();
                _toolFree = _freeAction.IsPressed();
                var at = _pressed ? _pressedAt : _pointed;
                _toolMouse = new Vector2(at.x, Screen.height - at.y);

                float s = Screen.height / 900f;
                bool overUi = OverUi(_toolMouse, s);
                if (_stairsGhost != null) StairsTool(cam, overUi);
                else if (_doorPick != null) DoorTool(cam, s, overUi);
                else if (_toolPut && clickable && StairsCanOpen && !overUi && StairsUnder(cam, _toolMouse)) OpenStairsCard();
            }

            _pressed = false;
            _toolsRested = ToolsRest;
            _wasTyping = TypingNow;
            _stairsClickable = StairsCanOpen;
        }

        // The other tools still live on the GUI events. This does nothing by itself: it only keeps from them the events that belong to
        // the stairs or the door on the cursor, the rest (moving the view) goes on.
        void KeepToolEvents()
        {
            var e = Event.current;
            var cam = Camera.main;
            if (cam == null || _toolsRested || ToolsRest || (e.type != EventType.MouseDown && e.type != EventType.KeyDown)) return;
            bool stairs = _stairsGhost != null, door = !stairs && _doorPick != null, mine;
            if (e.type == EventType.KeyDown) mine = !_wasTyping && !TypingNow && (((stairs || door) && e.keyCode == KeyCode.Escape) || (stairs && e.keyCode == KeyCode.R));
            else
            {
                float s = Screen.height / 900f;
                if (OverUi(e.mousePosition, s)) return;
                if (stairs) mine = e.button == 0;
                else if (door) mine = _plan2D ? e.button <= 1 : e.button == 0 && DoorUnder(cam, e.mousePosition, s) != null;   // in 3D a drag past the doors moves the view
                else mine = e.button == 0 && _stairsClickable && StairsCanOpen && StairsUnder(cam, e.mousePosition);
            }

            if (mine) e.Use();
        }
    }
}
