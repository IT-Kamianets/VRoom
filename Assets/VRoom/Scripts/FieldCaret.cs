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
            var textWidth = Input.text.Length == 0 ? 0f : Text.GetPreferredValues(Input.text).x;
            var limit = Mathf.Max(0f, Area.rect.width - 4f);
            Bar.anchoredPosition = new Vector2(Mathf.Min(textWidth + 2f, limit), 0f);
        }
    }
}
