using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The buttons of the furniture in the headset: the ray and the trigger (or a pinch) press them. They hang above the piece, and on
    /// the front of every door and drawer, turned to the eyes, and carry signs (<see cref="ActIcons"/>); the word shows under the one the
    /// ray is on. <see cref="VRViewer"/> gives the ray and the presses.
    /// </summary>
    public sealed class VrActs : MonoBehaviour
    {
        const float Side = 0.12f, FrontSide = 0.08f, Gap = 0.02f;

        // matt glass, like on the computer; the one under the ray is denser and violet
        static readonly Color Back = new Color(0.20f, 0.17f, 0.36f), Glass = new Color(1f, 1f, 1f, 0.55f), GlassHover = new Color(1f, 1f, 1f, 0.85f),
            Edge = new Color(1f, 1f, 1f, 0.85f), Ink = new Color(0.13f, 0.12f, 0.25f), Violet = new Color(0.38f, 0.16f, 0.88f);

        sealed class Item
        {
            public Transform root;
            public SpriteRenderer glass, rim, sign;
            public float side, shift;   // shift: along the row above the piece
            public bool front;
        }

        readonly List<Item> _items = new List<Item>();
        Transform _head, _box, _caption;
        TextMeshPro _word;
        Renderer _plate;            // dark, behind the word: the walls may be white
        Material _ink;
        TMP_FontAsset _font;
        ApartmentWallBuilder _builder;
        string _signature = "";
        int _hover = -1;

        public void Init(Transform head, TMP_FontAsset font, ApartmentWallBuilder builder)
        {
            _head = head;
            _font = font;
            _builder = builder;
        }

        /// <summary>Every frame: places the buttons and finds the one under the ray. True when the ray is on a button.</summary>
        public bool Point(Ray? pointer, out float distance)
        {
            distance = 0f;
            if (_builder.ActSignature != _signature) Build();
            _hover = -1;
            if (_items.Count == 0) return false;

            var row = _builder.Seated
                ? _head.position + Vector3.ProjectOnPlane(_head.forward, Vector3.up).normalized * 0.75f + Vector3.down * 0.38f   // "get up": low before the person
                : _builder.ActAnchor;
            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                // its corners do not sink into the front, nor the word under it into the hob
                var at = item.front ? Vector3.MoveTowards(_builder.ActPoint(i), _head.position, _builder.ActOnHob(i) ? 0.18f : 0.06f) : row;
                var way = at - _head.position;
                if (way.sqrMagnitude > 1e-4f) item.root.rotation = Quaternion.LookRotation(way, _head.up);   // upright to the eyes also when one looks down at a drawer
                item.root.position = at + item.root.right * item.shift;
                if (!pointer.HasValue) continue;
                var plane = new Plane(-item.root.forward, item.root.position);
                if (!plane.Raycast(pointer.Value, out float d) || d <= 0f || d >= 4f || (_hover >= 0 && d >= distance)) continue;
                var p = item.root.InverseTransformPoint(pointer.Value.GetPoint(d));
                if (Mathf.Abs(p.x) <= item.side * 0.5f && Mathf.Abs(p.y) <= item.side * 0.5f) { _hover = i; distance = d; }
            }

            for (int i = 0; i < _items.Count; i++)
            {
                _items[i].glass.color = i == _hover ? GlassHover : Glass;
                _items[i].rim.color = i == _hover ? Violet : Edge;
                _items[i].sign.color = i == _hover ? Violet : Ink;
            }

            _caption.gameObject.SetActive(_hover >= 0);
            if (_hover >= 0)
            {
                var item = _items[_hover];
                _word.text = _builder.ActLabel(_hover);
                _plate.transform.localScale = new Vector3(_word.preferredWidth + 0.03f, 0.045f, 1f);
                _caption.rotation = item.root.rotation;
                _caption.position = item.root.TransformPoint(new Vector3(0f, -item.side * 0.5f - 0.035f, -0.006f));   // before the button of a drawer under it
            }

            return _hover >= 0;
        }

        public void Press()
        {
            if (_hover >= 0 && _builder.ActSignature == _signature) _builder.DoAct(_hover);
        }

        void Build()
        {
            _signature = _builder.ActSignature;
            if (_box != null) Clear();
            if (_ink == null) _ink = new Material(Shader.Find("Sprites/Default"));
            _box = new GameObject("Furniture Buttons").transform;
            _box.SetParent(transform, false);
            int count = _builder.ActCount, inRow = 0, place = 0;
            for (int i = 0; i < count; i++) if (!_builder.ActOnFront(i)) inRow++;
            for (int i = 0; i < count; i++)
            {
                bool front = _builder.ActOnFront(i);
                var item = new Item { front = front, side = front ? FrontSide : Side, shift = front ? 0f : (place++ - (inRow - 1) * 0.5f) * (Side + Gap) };
                item.root = new GameObject(_builder.ActLabel(i)).transform;
                item.root.SetParent(_box, false);
                item.glass = Layer(item.root, "glass", item.side, 1);
                item.rim = Layer(item.root, "rim", item.side, 2);
                item.sign = Layer(item.root, _builder.ActIcon(i), item.side * 0.66f, 3);
                _items.Add(item);
            }

            _caption = new GameObject("Caption").transform;
            _caption.SetParent(_box, false);
            _plate = Quad(_caption, "Plate");
            var go = new GameObject("Text");
            go.transform.SetParent(_caption, false);
            go.transform.localPosition = Vector3.back * 0.003f;
            _word = go.AddComponent<TextMeshPro>();
            if (_font != null) _word.font = _font;
            _word.text = "";
            _word.fontSize = 0.3f;
            _word.color = Color.white;
            _word.fontStyle = FontStyles.Bold;
            _word.alignment = TextAlignmentOptions.Center;
            _word.rectTransform.sizeDelta = new Vector2(0.4f, 0.05f);
            _word.sortingOrder = 5;
            _caption.gameObject.SetActive(false);
        }

        SpriteRenderer Layer(Transform root, string icon, float size, int order)
        {
            var layer = new GameObject(icon).AddComponent<SpriteRenderer>();
            layer.transform.SetParent(root, false);
            layer.transform.localPosition = new Vector3(0f, 0f, -0.001f * order);
            layer.transform.localScale = Vector3.one * size;
            layer.sharedMaterial = _ink;
            layer.sprite = ActIcons.Get(icon);
            layer.sortingOrder = order;
            return layer;
        }

        static Renderer Quad(Transform parent, string name)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = name;
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(parent, false);
            var renderer = quad.GetComponent<Renderer>();
            VrPaint.Paint(renderer, Back);
            return renderer;
        }

        void Clear()
        {
            _items.Clear();
            if (_plate != null) Destroy(_plate.sharedMaterial);
            Destroy(_box.gameObject);
            _box = null;
        }

        void OnDestroy()
        {
            if (_box != null) Clear();
            if (_ink != null) Destroy(_ink);
        }
    }
}
