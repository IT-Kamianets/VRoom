using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The length written on a wall in the 2D plan (exterior and interior) is a field: a click on it opens a text box with
    /// a blinking cursor, the number can be erased or typed again, Enter (or a click elsewhere) applies it, Esc cancels.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        int _editKind;               // 0 = nothing is edited, 1 = exterior wall, 2 = interior wall
        int _editIndex;
        string _editText = "", _editOriginal = "";
        bool _editFocus;
        GUIStyle _editStyle;

        // ---------------------------------------------------------------- where the labels are

        Rect ExteriorLabel(Camera cam, List<Vector2> pts, int i, float s)
        {
            var a = WorldToGui(cam, pts[i]);
            var b = WorldToGui(cam, pts[i + 1]);
            var dir = pts[i + 1] - pts[i];
            var outward = dir.sqrMagnitude < 1e-6f ? Vector2.zero : new Vector2(dir.y, dir.x).normalized * 36f * s;
            var mid = (a + b) * 0.5f + outward;
            return new Rect(mid.x - 50f * s, mid.y - 17f * s, 100f * s, 34f * s);
        }

        Rect InnerLabel(Camera cam, int i, float s)
        {
            var w = _inner[i];
            var a = WorldToGui(cam, new Vector2(w.x1, w.z1));
            var b = WorldToGui(cam, new Vector2(w.x2, w.z2));
            var dir = new Vector2(w.x2 - w.x1, w.z2 - w.z1);
            var mid = (a + b) * 0.5f;
            if (dir.sqrMagnitude > 1e-6f) mid += new Vector2(dir.y, dir.x).normalized * 24f * s;
            return new Rect(mid.x - 44f * s, mid.y - 14f * s, 88f * s, 28f * s);
        }

        bool EditRect(Camera cam, float s, out Rect rect)
        {
            rect = default;
            if (_editKind == 2 && _editIndex < _inner.Count) { rect = InnerLabel(cam, _editIndex, s); return true; }
            if (_editKind == 1 && _editIndex < _walls.Count)
            {
                var pts = Points();
                if (_editIndex + 1 < pts.Count) { rect = ExteriorLabel(cam, pts, _editIndex, s); return true; }
            }

            return false;
        }

        // ---------------------------------------------------------------- starting and finishing

        void StartLabelEdit(int kind, int index)
        {
            _editKind = kind;
            _editIndex = index;
            _editOriginal = WallLength(kind, index).ToString("0.00", CultureInfo.InvariantCulture);
            _editText = _editOriginal;
            _editFocus = true;
        }

        void CommitLabelEdit()
        {
            int kind = _editKind, i = _editIndex;
            string text = _editText.Trim();
            _editKind = 0;
            if (text == "" || text == _editOriginal) return;
            if (kind == 2 && i < _inner.Count)
            {
                _selInner = i;
                _selected = -1;
                FillSelectedInner();
                _inLen = text;
                ApplySelectedInner();
            }
            else if (kind == 1 && i < _walls.Count)
            {
                _selected = i;
                _selInner = -1;
                FillSelected();
                _selW = text;
                ApplySelected();
            }
        }

        // ---------------------------------------------------------------- the mouse

        // Returns true when the event belongs to the label box (a click on a label, or inside the open box).
        bool HandleLabelEvents(Camera cam, float s, Event e, bool overWindow)
        {
            if (e.type != EventType.MouseDown || e.button != 0) return false;

            if (_editKind != 0)
            {
                if (!overWindow && EditRect(cam, s, out var open) && open.Contains(e.mousePosition)) return true;   // the text box takes the click itself
                CommitLabelEdit();
                return false;
            }

            if (overWindow || _dragCorner >= 0 || _dragInnerIndex >= 0 || _drawStart.HasValue || _openTool > 0 || _drawInner) return false;

            for (int i = 0; InnerEditable && i < _inner.Count; i++)
            {
                if (SizeShown(WallLength(2, i), i == _selInner) && InnerLabel(cam, i, s).Contains(e.mousePosition)) { StartLabelEdit(2, i); e.Use(); return true; }
            }

            var pts = Points();
            for (int i = 0; OuterEditable && i < _walls.Count && i + 1 < pts.Count; i++)
            {
                if (SizeShown(WallLength(1, i), i == _selected) && ExteriorLabel(cam, pts, i, s).Contains(e.mousePosition)) { StartLabelEdit(1, i); e.Use(); return true; }
            }

            return false;
        }

        // ---------------------------------------------------------------- the text box

        // The look of the boxes typed into on the plan (lengths of walls, names of rooms).
        void PrepareEditStyle(float s)
        {
            if (_editStyle == null)
            {
                _editStyle = new GUIStyle(GUI.skin.textField) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                _editStyle.normal.background = _editStyle.focused.background = _editStyle.hover.background = _editStyle.active.background = _px;
            }

            _editStyle.fontSize = Mathf.RoundToInt(18f * s);
            _editStyle.normal.textColor = _editStyle.focused.textColor = _editStyle.hover.textColor = _editStyle.active.textColor = Color.black;
            GUI.skin.settings.cursorColor = new Color(0.35f, 0.15f, 0.85f);
            GUI.skin.settings.cursorFlashSpeed = 1.6f;
        }

        void DrawLabelEditor(Camera cam, float s, Event e)
        {
            if (_editKind == 0) return;
            if (!EditRect(cam, s, out var rect)) { _editKind = 0; return; }

            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { CommitLabelEdit(); e.Use(); GUIUtility.keyboardControl = 0; return; }
                if (e.keyCode == KeyCode.Escape) { _editKind = 0; e.Use(); GUIUtility.keyboardControl = 0; return; }
            }

            PrepareEditStyle(s);

            var border = new Rect(rect.x - 3f * s, rect.y - 3f * s, rect.width + 6f * s, rect.height + 6f * s);
            Box(border, new Color(0.58f, 0.40f, 0.96f));
            GUI.color = Color.white;
            GUI.SetNextControlName("PlanLabelEdit");
            _editText = GUI.TextField(rect, _editText, 8, _editStyle);

            if (_editFocus)
            {
                GUI.FocusControl("PlanLabelEdit");
                if (e.type == EventType.Repaint && GUIUtility.keyboardControl != 0)
                {
                    // the cursor goes to the end of the number, so it is visible at once and Backspace erases digits
                    if (GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl) is TextEditor editor) editor.MoveTextEnd();
                    _editFocus = false;
                }
            }
        }
    }
}
