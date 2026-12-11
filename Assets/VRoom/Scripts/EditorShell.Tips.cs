using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VRoom
{
    /// <summary>Put on any element of the interface: while the pointer rests on it, a hint appears next to the pointer.</summary>
    public class HoverTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerMoveHandler, IPointerClickHandler
    {
        public Func<string> Text;
        public Action<HoverTip, Vector2> Entered, Moved;
        public Action<HoverTip> Left, Clicked;

        public void OnPointerEnter(PointerEventData e) => Entered?.Invoke(this, e.position);
        public void OnPointerMove(PointerEventData e) => Moved?.Invoke(this, e.position);
        public void OnPointerExit(PointerEventData e) => Left?.Invoke(this);
        public void OnPointerClick(PointerEventData e) => Clicked?.Invoke(this);
        void OnDisable() => Left?.Invoke(this);
    }

    // The explanations are not written on the screens: they live in hints. A small round "?" next to a title, or a button
    // itself, shows its hint when the pointer rests on it (a click shows it at once, for a touch screen or a controller ray).
    public partial class EditorShell
    {
        const float TipDelay = 0.35f;

        GameObject _tip;
        RectTransform _tipRect;
        TMP_Text _tipLabel;
        HoverTip _tipOwner;
        Vector2 _tipPointer;
        float _tipSince;

        HoverTip Tip(Component target, string text) => Tip(target, () => text);

        // The text is asked every time the hint is shown, so a hint can follow the state of the page.
        HoverTip Tip(Component target, Func<string> text)
        {
            if (target == null) return null;
            var tip = target.GetComponent<HoverTip>();
            if (tip == null) tip = target.gameObject.AddComponent<HoverTip>();
            tip.Text = text;
            tip.Entered = TipEnter;
            tip.Moved = TipMove;
            tip.Left = TipLeave;
            tip.Clicked = TipClick;
            return tip;
        }

        void TipEnter(HoverTip tip, Vector2 pointer)
        {
            _tipOwner = tip;
            _tipPointer = pointer;
            _tipSince = Time.unscaledTime;
        }

        void TipMove(HoverTip tip, Vector2 pointer)
        {
            if (_tipOwner == tip) _tipPointer = pointer;
        }

        void TipLeave(HoverTip tip)
        {
            if (this == null || _tipOwner != tip) return;
            HideTip();
        }

        void TipClick(HoverTip tip)
        {
            if (_tipOwner != tip) { _tipOwner = tip; _tipPointer = Vector2.zero; }
            _tipSince = -TipDelay * 2f;   // the pause is over: show it now
        }

        void HideTip()
        {
            _tipOwner = null;
            if (_tip != null && _tip.activeSelf) _tip.SetActive(false);
        }

        void EnsureTip()
        {
            if (_tip != null) return;
            var card = MakeRect("Tooltip", Root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            card.pivot = new Vector2(0f, 1f);
            card.sizeDelta = new Vector2(480f, 40f);
            Fill(card, new Color(0.10f, 0.10f, 0.30f, 0.97f), true, false);   // dark in both themes: white text reads on it
            var layout = card.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(18, 18, 12, 14);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            card.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _tipLabel = Text(card, "", 20f, Color.white, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            _tipLabel.richText = true;
            _tip = card.gameObject;
            _tipRect = card;
            _tip.SetActive(false);
        }

        // every frame: a hint of an element that is gone (the panel was rebuilt) disappears with it
        void UpdateTips()
        {
            if (_b != null && _b.OverlayGui == null) _b.OverlayGui = DrawOverlays;
            if (_tipOwner != null && !_tipOwner.isActiveAndEnabled) HideTip();

            // The plan is drawn by IMGUI, which is above every canvas: over the plan the hint is drawn by IMGUI too (DrawTip),
            // so that no wall or label covers it. Only when a dialog hides the plan is the hint a part of the canvas.
            if (_tipOwner == null || _b == null || !_b.HideGuiOverlay)
            {
                if (_tip != null && _tip.activeSelf) _tip.SetActive(false);
                return;
            }

            if (Time.unscaledTime - _tipSince < TipDelay) return;

            string text = _tipOwner.Text != null ? _tipOwner.Text() : null;
            if (string.IsNullOrEmpty(text)) { HideTip(); return; }

            EnsureTip();
            if (!_tip.activeSelf) _tip.SetActive(true);
            _tip.transform.SetAsLastSibling();
            if (_tipLabel.text != text)
            {
                _tipLabel.text = text;
                LayoutRebuilder.ForceRebuildLayoutImmediate(_tipRect);
            }

            RectTransformUtility.ScreenPointToLocalPointInRectangle(CanvasRect, _tipPointer, null, out var local);
            var view = CanvasRect.rect;
            float width = _tipRect.rect.width, height = _tipRect.rect.height;
            float x = local.x + 18f, y = local.y - 22f;
            if (x + width > view.xMax - 8f) x = local.x - width - 14f;   // no room on the right: to the left of the pointer
            if (y - height < view.yMin + 8f) y = local.y + height + 14f; // no room below: above the pointer
            x = Mathf.Clamp(x, view.xMin + 8f, Mathf.Max(view.xMin + 8f, view.xMax - width - 8f));
            y = Mathf.Clamp(y, view.yMin + height + 8f, view.yMax - 8f);
            _tipRect.anchoredPosition = new Vector2(x, y);
        }

        // what is drawn above the plan: the bubble of the tutorial and the hint
        void DrawOverlays()
        {
            DrawCoachBubble();
            DrawTip();
        }

        GUIStyle _tipStyle;

        void DrawTip()
        {
            if (Event.current.type != EventType.Repaint || _tipOwner == null || _canvas == null) return;
            if (!_tipOwner.isActiveAndEnabled || Time.unscaledTime - _tipSince < TipDelay) return;
            string text = _tipOwner.Text != null ? _tipOwner.Text() : null;
            if (string.IsNullOrEmpty(text)) return;

            float k = _canvas.scaleFactor;
            if (_tipStyle == null) _tipStyle = new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true, alignment = TextAnchor.UpperLeft, normal = { textColor = Color.white } };
            _tipStyle.fontSize = Mathf.RoundToInt(20f * k);
            float width = Mathf.Min(480f * k, Screen.width - 16f), pad = 16f * k;
            float textHeight = _tipStyle.CalcHeight(new GUIContent(text), width - pad * 2f);
            float height = textHeight + pad * 2f;

            var pointer = new Vector2(_tipPointer.x, Screen.height - _tipPointer.y);
            float x = pointer.x + 18f * k, y = pointer.y + 22f * k;
            if (x + width > Screen.width - 8f) x = pointer.x - width - 14f * k;    // no room on the right: to the left of the pointer
            if (y + height > Screen.height - 8f) y = pointer.y - height - 14f * k; // no room below: above the pointer
            x = Mathf.Clamp(x, 8f, Mathf.Max(8f, Screen.width - width - 8f));
            y = Mathf.Clamp(y, 8f, Mathf.Max(8f, Screen.height - height - 8f));

            var saved = GUI.color;
            GUI.color = new Color(0.31f, 0.20f, 0.82f);
            GUI.DrawTexture(new Rect(x - 2f, y - 2f, width + 4f, height + 4f), Texture2D.whiteTexture);
            GUI.color = new Color(0.10f, 0.10f, 0.30f);
            GUI.DrawTexture(new Rect(x, y, width, height), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(x + pad, y + pad, width - pad * 2f, textHeight), text, _tipStyle);
            GUI.color = saved;
        }

        // A small round "?" with a hint behind it.
        Button HelpBadge(Transform parent, Func<string> text)
        {
            var badge = Btn(parent, "?", 44f, AccentDim, Accent, null, 24f);
            var element = badge.GetComponent<LayoutElement>();
            element.preferredWidth = 44f;
            element.minWidth = 44f;
            element.flexibleWidth = 0f;
            Tip(badge, text);
            return badge;
        }

        // A heading with the "?" at its end when it has a hint.
        void Heading(Transform parent, string text, float size, Color color, Func<string> tip, float height, bool shrink)
        {
            var row = Row(parent, height, 8f);
            var layout = row.GetComponent<HorizontalLayoutGroup>();
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            var title = Text(row, text, size, color, FontStyles.Bold, TextAlignmentOptions.Left, height);
            title.GetComponent<LayoutElement>().flexibleWidth = 1f;
            if (shrink)
            {
                title.enableAutoSizing = true;   // long titles shrink instead of wrapping over the text below
                title.fontSizeMin = Mathf.Min(20f, size);
                title.fontSizeMax = size;
                title.textWrappingMode = TextWrappingModes.NoWrap;
            }

            if (tip != null) HelpBadge(row, tip);
        }

        void Title(string text, string tip) => Title(text, tip == null ? null : (Func<string>)(() => tip));

        void Title(string text, Func<string> tip) => Heading(_leftBody, text, 34f, TextC, tip, 56f, true);
    }
}
