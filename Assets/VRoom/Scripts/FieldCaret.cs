using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    /// <summary>
    /// A blinking text cursor for every text field: a bar after the last typed letter, shown while the field is focused.
    /// (TextMeshPro's own caret is hidden: it is easy to miss and often does not show at all.)
    /// </summary>
    public class FieldCaret : MonoBehaviour
    {
        public TMP_InputField Input;
        public TMP_Text Text;
        public RectTransform Bar, Area;

        private string _last = "";
        private float _typed;

        /// <summary>Gives the field a visible blinking cursor. Call after the field's text area and text are set up.</summary>
        public static void Attach(TMP_InputField input, RectTransform area, TMP_Text text, float barHeight, Color? barColor = null)
        {
            var barObject = new GameObject("Caret", typeof(RectTransform), typeof(Image));
            barObject.transform.SetParent(area, false);
            var bar = barObject.GetComponent<RectTransform>();
            bar.anchorMin = bar.anchorMax = new Vector2(0f, 0.5f);
            bar.pivot = new Vector2(0f, 0.5f);
            bar.sizeDelta = new Vector2(3f, barHeight);
            var image = barObject.GetComponent<Image>();
            image.color = barColor ?? Color.white;
            image.raycastTarget = false;

            var caret = input.gameObject.AddComponent<FieldCaret>();
            caret.Input = input;
            caret.Text = text;
            caret.Bar = bar;
            caret.Area = area;

            input.customCaretColor = true;
            input.caretColor = new Color(1f, 1f, 1f, 0f);   // the built-in caret is hidden: this bar is drawn instead
            input.caretWidth = 1;
            input.onFocusSelectAll = false;                  // the cursor appears where the field is clicked
        }

        private void Update()
        {
            if (Input != null && Input.text != _last) { _last = Input.text; _typed = Time.unscaledTime; }
            var show = Input != null && Input.isFocused && ((int)(Time.unscaledTime * 1.8f) % 2 == 0 || Input.text.Length > 0 && Time.unscaledTime - _typed < 0.5f);
            Bar.gameObject.SetActive(show);
            if (!show) return;
            if (Input.lineType != TMP_InputField.LineType.SingleLine)
            {
                PlaceInWrappedText();
                return;
            }

            var textWidth = Input.text.Length == 0 ? 0f : Text.GetPreferredValues(Input.text).x;
            var limit = Mathf.Max(0f, Area.rect.width - 4f);
            Bar.anchoredPosition = new Vector2(Mathf.Min(textWidth + 2f, limit), 0f);
        }

        // A field with several lines: the bar goes after the letter before the cursor, on that letter's line.
        private void PlaceInWrappedText()
        {
            Text.ForceMeshUpdate();
            var info = Text.textInfo;
            int count = info.characterCount;
            float lineHeight = Mathf.Max(12f, Text.fontSize * 1.2f);
            Bar.sizeDelta = new Vector2(Bar.sizeDelta.x, lineHeight);

            Vector3 local;
            int at = Mathf.Clamp(Input.caretPosition, 0, count);
            if (count == 0)
            {
                local = new Vector3(Text.rectTransform.rect.xMin, Text.rectTransform.rect.yMax - lineHeight * 0.5f, 0f);
            }
            else if (at == 0)
            {
                var first = info.characterInfo[0];
                local = new Vector3(first.origin, (first.ascender + first.descender) * 0.5f, 0f);
            }
            else
            {
                var before = info.characterInfo[at - 1];
                if (before.character == '\n' || before.character == 0x0D)
                    local = new Vector3(Text.rectTransform.rect.xMin, (before.ascender + before.descender) * 0.5f - lineHeight, 0f);
                else
                    local = new Vector3(before.xAdvance, (before.ascender + before.descender) * 0.5f, 0f);
            }

            var inArea = Area.InverseTransformPoint(Text.transform.TransformPoint(local));
            float x = inArea.x - Area.rect.xMin + 1f;
            float y = inArea.y - Area.rect.center.y;
            Bar.anchoredPosition = new Vector2(Mathf.Clamp(x, 0f, Mathf.Max(0f, Area.rect.width - 2f)), y);
        }
    }
}
