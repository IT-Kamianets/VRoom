using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    // The warning about a piece of a network that breaks a rule: a card with a picture of its section,
    // a badge, the text, a hint, and two answers: OK (ignore) and go back to how it was.
    public partial class EditorShell
    {
        GameObject _warnDialog;
        RectTransform _warnArt;
        static readonly string[] WarnArt = { "warn_electric", "warn_water", "warn_hvac", "warn_gas", "warn_low", "" };
        static readonly string[] WarnBadge = { "Електрика", "Сантехніка", "ОВК", "Газ", "Слабкострумові мережі", "Меблі та двері" };
        static readonly string[] WarnTitles =
        {
            "Порушення правил електромереж", "Порушення правил сантехніки", "Порушення правил ОВК",
            "Порушення правил для газових мереж", "Порушення правил слабкострумових мереж", "Меблі заважають дверям"
        };

        void UpdateWarnDialog()
        {
            bool pending = !string.IsNullOrEmpty(_b.InfraPending);
            if (pending && _warnDialog == null) ShowWarnDialog(Mathf.Clamp(_b.InfraPendingNet, 0, 5), _b.InfraPending, _b.InfraPendingHint);
            else if (!pending && _warnDialog != null) CloseWarnDialog();
            if (_warnArt != null) _warnArt.anchoredPosition = new Vector2(0f, Mathf.Sin(Time.unscaledTime * 2.2f) * 7f);
        }

        void CloseWarnDialog()
        {
            if (_warnDialog != null) Destroy(_warnDialog);
            _warnDialog = null;
            _warnArt = null;
            if (_confirmDialog == null && _quitDialog == null && _accountMenu == null) _b.HideGuiOverlay = false;
        }

        void ShowWarnDialog(int net, string text, string hint)
        {
            _b.HideGuiOverlay = true;
            var navy = new Color(0.10f, 0.10f, 0.33f);
            var soft = new Color(0.33f, 0.34f, 0.50f);
            var purple = new Color(0.31f, 0.20f, 0.82f);
            var orange = new Color(0.93f, 0.40f, 0.05f);

            var dim = MakeRect("Warning Dialog", Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _warnDialog = dim.gameObject;
            Fill(dim, new Color(0.10f, 0.10f, 0.25f, 0.55f), false);
            var group = _warnDialog.AddComponent<CanvasGroup>();
            group.alpha = 0f;

            var card = MakeRect("Card", dim, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-520f, _b.InfraPendingFix != "" ? -268f : -230f), new Vector2(520f, _b.InfraPendingFix != "" ? 268f : 230f));
            Fill(card, new Color(0.95f, 0.93f, 1f), true);

            // the picture of the section, floating gently
            var slot = MakeRect("Picture Slot", card, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(34f, -170f), new Vector2(374f, 170f));
            var art = MakeRect("Picture", slot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-170f, -170f), new Vector2(170f, 170f));
            var tex = WarnArt[net].Length > 0 ? Resources.Load<Texture2D>("Warn/" + WarnArt[net]) : null;
            if (tex == null)
            {
                var img = art.gameObject.AddComponent<Image>();
                img.sprite = Icon(RailIcons[1][0]);
                img.color = purple;
                img.preserveAspect = true;
                img.raycastTarget = false;
                art.localScale = Vector3.one * 0.6f;
            }
            else
            {
                var img = art.gameObject.AddComponent<Image>();
                img.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                img.preserveAspect = true;
                img.raycastTarget = false;
            }

            _warnArt = art;

            var line = MakeRect("Line", card, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(392f, -170f), new Vector2(394f, 170f));
            Fill(line, new Color(0.80f, 0.78f, 0.92f), false, false);

            var column = MakeRect("Column", card, Vector2.zero, Vector2.one, new Vector2(420f, 0f), Vector2.zero);
            var body = Stack(column, "Body", 14f, new RectOffset(0, 40, 34, 34));
            Stretch(body);

            // the badge: the section name in an orange pill
            var badgeRow = Row(body, 46f, 0f);
            var badge = MakeRect("Badge", badgeRow, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Fill(badge, new Color(1f, 0.89f, 0.78f), true, false);
            var badgeLayout = badge.gameObject.AddComponent<LayoutElement>();
            badgeLayout.preferredWidth = 64f + WarnBadge[net].Length * 13f;
            badgeLayout.flexibleWidth = 0f;
            var dot = MakeRect("Dot", badge, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, -16f), new Vector2(42f, 16f));
            Fill(dot, orange, true, false);
            var bang = Text(dot, "!", 24f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(bang.rectTransform);
            var label = Text(badge, WarnBadge[net], 22f, orange, FontStyles.Bold, TextAlignmentOptions.Left);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = new Vector2(52f, 0f);
            label.rectTransform.offsetMax = new Vector2(-8f, 0f);
            var gap = new GameObject("Gap", typeof(RectTransform), typeof(LayoutElement));
            gap.transform.SetParent(badgeRow, false);
            gap.GetComponent<LayoutElement>().flexibleWidth = 1f;

            Text(body, WarnTitles[net], 34f, navy, FontStyles.Bold, TextAlignmentOptions.Left, 84f);
            Text(body, text, 21f, soft, FontStyles.Normal, TextAlignmentOptions.TopLeft, 92f);

            // the hint in a soft box with an "i"
            var box = MakeRect("Hint", body, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Fill(box, new Color(0.89f, 0.87f, 0.99f), true, false);
            var boxLayout = box.gameObject.AddComponent<LayoutElement>();
            boxLayout.preferredHeight = 70f;
            boxLayout.minHeight = 70f;
            var info = MakeRect("Info", box, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, -18f), new Vector2(50f, 18f));
            Fill(info, new Color(0.45f, 0.32f, 0.92f), true, false);
            var i = Text(info, "i", 22f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(i.rectTransform);
            var hintText = Text(box, hint, 17f, navy, FontStyles.Normal, TextAlignmentOptions.Left);
            hintText.rectTransform.anchorMin = Vector2.zero;
            hintText.rectTransform.anchorMax = Vector2.one;
            hintText.rectTransform.offsetMin = new Vector2(64f, 4f);
            hintText.rectTransform.offsetMax = new Vector2(-12f, -4f);

            bool fix = _b.InfraPendingFix != "";
            if (fix) Btn(body, _b.InfraPendingFix, 62f, purple, Color.white, () => _b.InfraFix(), 22f);
            var buttons = Row(body, 62f, 18f);
            Btn(buttons, fix ? "Залишити як є" : "ОК (ігнорувати)", 62f, fix ? Color.white : purple, fix ? navy : Color.white, () => _b.InfraKeep(), 22f);
            Btn(buttons, "Повернути як було", 62f, Color.white, navy, () => _b.InfraRevert(), 21f);

            // the cross = go back
            var cross = Btn(card, "×", 44f, new Color(1f, 1f, 1f, 0f), purple, () => _b.InfraRevert(), 40f);
            var cr = cross.GetComponent<RectTransform>();
            cr.anchorMin = cr.anchorMax = new Vector2(1f, 1f);
            cr.pivot = new Vector2(1f, 1f);
            cr.anchoredPosition = new Vector2(-16f, -14f);
            cr.sizeDelta = new Vector2(48f, 48f);
            var crossLayout = cross.GetComponent<LayoutElement>();
            if (crossLayout != null) crossLayout.ignoreLayout = true;

            StartCoroutine(WarnPop(group, card));
        }

        System.Collections.IEnumerator WarnPop(CanvasGroup group, RectTransform card)
        {
            for (float t = 0f; t < 1f && group != null; t += Time.unscaledDeltaTime / 0.28f)
            {
                float k = Mathf.Clamp01(t);
                float back = 1f + 2.2f * Mathf.Pow(k - 1f, 3f) + 1.2f * Mathf.Pow(k - 1f, 2f);   // a soft overshoot
                group.alpha = k;
                card.localScale = Vector3.one * Mathf.Lerp(0.82f, 1f, back);
                yield return null;
            }

            if (group != null) { group.alpha = 1f; card.localScale = Vector3.one; }
        }
    }
}
