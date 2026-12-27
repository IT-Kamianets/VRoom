using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    /// <summary>
    /// The buttons that hang above the furniture while one walks: "sit", "lie down", "water"; every door and drawer has a button of its
    /// own, on its front. A click does it, and so does the key F for the one that is looked at (its sign and edge are violet). They are of matt glass and carry signs
    /// (<see cref="ActIcons"/>); the words are in the hint under the pointer.
    /// </summary>
    public partial class EditorShell
    {
        const float ActSide = 68f, FrontSide = 54f, ActGap = 10f;

        static readonly Color ActGlass = new Color(1f, 1f, 1f, 0.55f), ActEdge = new Color(1f, 1f, 1f, 0.85f),
            ActInk = new Color(0.13f, 0.12f, 0.25f), ActViolet = new Color(0.38f, 0.16f, 0.88f);

        // What moves as one: the row above the piece, or the button of one door.
        sealed class ActBody
        {
            public RectTransform rect;
            public int act;               // of a door; -1 = the row
            public Vector2 wish, at, half;
        }

        RectTransform _actBox;
        string _actSignature = "";
        int _actMain = -1;
        readonly List<ActBody> _actBodies = new List<ActBody>();
        readonly List<(Image rim, Image sign)> _actButtons = new List<(Image rim, Image sign)>();

        void LateUpdate()
        {
            if (_b == null || _canvas == null) return;
            string signature = _b.ActSignature;
            if (_actBox == null || signature != _actSignature) BuildActs(signature);
            if (_b.ActCount == 0) return;
            if (_actMain != _b.ActMain) PaintActs();

            var cam = Camera.main;
            if (cam == null) return;
            float k = _canvas.scaleFactor;
            var view = cam.pixelRect;
            float under = (_toast.transform.parent.gameObject.activeSelf ? 150f : 16f) * k;   // the message lies at the bottom
            foreach (var body in _actBodies)
            {
                body.half = body.rect.sizeDelta * (0.5f * k);
                var middle = new Vector2(view.center.x, view.yMin + view.height * 0.35f);
                if (body.act < 0 && _b.Seated) body.wish = new Vector2(view.center.x, view.yMin + 190f * k);   // "get up": out of the way
                else
                {
                    var p = cam.WorldToScreenPoint(body.act < 0 ? _b.ActAnchor : _b.ActPoint(body.act));
                    bool ahead = p.z > 0.05f;
                    body.wish = ahead ? (Vector2)p : middle;
                    if (body.act >= 0 && body.rect.gameObject.activeSelf != ahead) body.rect.gameObject.SetActive(ahead);
                }

                body.at = InView(body, view, under, body.wish);
            }

            // no button lies on another one: small drawers, or fronts that are out of the picture
            for (int round = 0; round < 12; round++)
            {
                bool moved = false;
                for (int i = 0; i < _actBodies.Count; i++)
                {
                    for (int j = i + 1; j < _actBodies.Count; j++)
                    {
                        ActBody a = _actBodies[i], b = _actBodies[j];
                        if (!a.rect.gameObject.activeSelf || !b.rect.gameObject.activeSelf) continue;
                        float gap = 6f * k;
                        float overX = a.half.x + b.half.x + gap - Mathf.Abs(a.at.x - b.at.x), overY = a.half.y + b.half.y + gap - Mathf.Abs(a.at.y - b.at.y);
                        if (overX <= 0.5f || overY <= 0.5f) continue;
                        var way = b.wish - a.wish;
                        var push = Mathf.Abs(way.x) > Mathf.Abs(way.y) ? new Vector2(way.x < 0f ? -overX : overX, 0f) : new Vector2(0f, way.y > 0f ? overY : -overY);
                        if (a.act < 0) b.at += push;   // the row stays above the piece
                        else { a.at -= push * 0.5f; b.at += push * 0.5f; }
                        a.at = InView(a, view, under, a.at);
                        b.at = InView(b, view, under, b.at);
                        moved = true;
                    }
                }

                if (!moved) break;
            }

            foreach (var body in _actBodies) body.rect.position = body.at;
        }

        static Vector2 InView(ActBody body, Rect view, float under, Vector2 at)
        {
            at.x = Mathf.Clamp(at.x, view.xMin + body.half.x + 12f, view.xMax - body.half.x - 12f);
            at.y = Mathf.Clamp(at.y, view.yMin + body.half.y + under, view.yMax - body.half.y - 16f);
            return at;
        }

        void BuildActs(string signature)
        {
            _actSignature = signature;
            if (_actBox != null) Destroy(_actBox.gameObject);
            _actBodies.Clear();
            _actButtons.Clear();
            int count = _b.ActCount;
            var middle = new Vector2(0.5f, 0.5f);
            _actBox = MakeRect("Furniture Buttons", Root, middle, middle, Vector2.zero, Vector2.zero);
            _actBox.SetAsFirstSibling();   // under the panels and the windows
            ActBody row = null;
            for (int i = 0; i < count; i++)
            {
                int index = i;
                bool front = _b.ActOnFront(i);
                float side = front ? FrontSide : ActSide;
                ActBody body = front ? null : row;
                float x = 0f;
                if (body == null)
                {
                    body = new ActBody { act = front ? i : -1, rect = MakeRect(front ? "Front" : "Row", _actBox, middle, middle, Vector2.zero, Vector2.zero) };
                    body.rect.sizeDelta = new Vector2(side, side);
                    _actBodies.Add(body);
                    if (!front) row = body;
                }
                else
                {
                    x = body.rect.sizeDelta.x + ActGap;
                    body.rect.sizeDelta = new Vector2(x + side, side);
                }

                var button = Btn(body.rect, "", side, ActGlass, TextC, () => { if (_b.ActSignature == signature) _b.DoAct(index); });   // the list may have changed since the buttons were made
                var glass = (Image)button.targetGraphic;
                glass.sprite = ActIcons.Get("glass");
                glass.type = Image.Type.Simple;
                var colors = button.colors;
                colors.highlightedColor = new Color(1f, 1f, 1f, 0.8f);
                colors.pressedColor = new Color(0.85f, 0.8f, 1f, 0.9f);
                button.colors = colors;
                button.name = "Button " + _b.ActLabel(i);
                var r = (RectTransform)button.transform;
                r.anchorMin = Vector2.zero;
                r.anchorMax = new Vector2(0f, 1f);
                r.offsetMin = new Vector2(x, 0f);
                r.offsetMax = new Vector2(x + side, 0f);
                var rim = MakeRect("Rim", r, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero).gameObject.AddComponent<Image>();
                rim.sprite = ActIcons.Get("rim");
                rim.raycastTarget = false;
                float half = side * 0.33f;
                var sign = MakeRect("Icon", r, middle, middle, new Vector2(-half, -half), new Vector2(half, half)).gameObject.AddComponent<Image>();
                sign.sprite = ActIcons.Get(_b.ActIcon(i));
                sign.raycastTarget = false;
                Tip(button, () => index < _b.ActCount ? _b.ActLabel(index) + (index == _b.ActMain ? " (клавіша F)" : "") : "");
                button.navigation = new Navigation { mode = Navigation.Mode.None };   // W A S D and Space belong to the walk
                _actButtons.Add((rim, sign));
            }

            PaintActs();
        }

        // The one the key F presses has a violet sign and edge. Only the colours change: a button that is being clicked stays the same button.
        void PaintActs()
        {
            _actMain = _b.ActMain;
            for (int i = 0; i < _actButtons.Count; i++)
            {
                var (rim, sign) = _actButtons[i];
                rim.color = i == _actMain ? ActViolet : ActEdge;
                sign.color = i == _actMain ? ActViolet : ActInk;   // the glass is light in both themes
            }
        }
    }
}
