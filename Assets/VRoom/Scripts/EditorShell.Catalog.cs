using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    // The furniture catalog: the cards with a picture each, and a drop-down list of kinds (beds, chairs, sofas...).
    public partial class EditorShell
    {

        // the kinds in the order of the list; a kind is shown only when the catalog has something of it
        static readonly string[] CatalogKinds =
        {
            "Ліжка", "Дивани", "Крісла", "Стільці", "Столи", "Шафи та тумби", "Кухня й техніка", "Ванна й санвузол", DoorCatalog.Kind, "Освітлення", "Декор", "Інше"
        };

        // Assetra gives one wide category ("interior") to all of them, so the kind is read from the name of the model.
        // The first line that fits wins, so the more special words come first ("кухонна тумба" is a kitchen piece, not a cabinet).
        static readonly string[][] KindWords =
        {
            new[] { "Ліжка", "ліжк" },   // not "кроват": it is also in "прикроватна тумбочка"
            new[] { "Дивани", "диван", "канап", "софа" },
            new[] { "Крісла", "крісл" },
            new[] { "Стільці", "стілец", "стільц", "табурет" },
            new[] { "Ванна й санвузол", "унітаз", "умивальник", "ванн", "душ", "раковин" },
            new[] { "Кухня й техніка", "кухонн", "холодильн", "плит", "мийк", "духов", "пральн", "телевіз" },
            new[] { "Столи", "стіл", "столик" },
            new[] { "Шафи та тумби", "шаф", "тумб", "комод", "стелаж", "полиц" },
            new[] { "Освітлення", "ламп", "світильн", "торшер", "люстр" },
            new[] { "Декор", "рослин", "квіт", "ваз", "килим", "картин", "дзеркал", "годинник" }
        };

        static string KindOf(string title)
        {
            if (DoorCatalog.IsDoor(title)) return DoorCatalog.Kind;
            string t = (title ?? "").ToLowerInvariant();
            foreach (var line in KindWords)
            {
                for (int i = 1; i < line.Length; i++) if (t.Contains(line[i])) return line[0];
            }

            return "Інше";
        }

        string _catalogKind = "";
        bool _catalogKindsOpen;
        RectTransform _catalogKinds;

        // The page is built anew after every click: the list stays where it was scrolled to, unless it shows something else now.
        float _catalogPlace;
        string _catalogPlaceOf = "";

        void KeepCatalogPlace()
        {
            string shown = _catalogKind + "/" + _catalogSearch;
            _catalogPlace = _catalogGrid != null && shown == _catalogPlaceOf ? _catalogGrid.anchoredPosition.y : 0f;
            _catalogPlaceOf = shown;
        }

        void BackToCatalogPlace()
        {
            if (_catalogPlace <= 0f) return;
            Canvas.ForceUpdateCanvases();   // the cards get their places first
            _catalogGrid.anchoredPosition = new Vector2(_catalogGrid.anchoredPosition.x, _catalogPlace);
        }

        // ---------------------------------------------------------------- the drop-down of kinds

        void RebuildKinds()
        {
            if (_catalogKinds == null) return;
            Clear(_catalogKinds);

            string current = _catalogKind.Length == 0 ? "Усі" : _catalogKind;
            var button = Btn(_catalogKinds, "Вид меблів: " + current, 52f, PanelHi, TextC, () => { _catalogKindsOpen = !_catalogKindsOpen; RebuildKinds(); }, 20f, FontStyles.Normal);
            var label = button.GetComponentInChildren<TMP_Text>();
            label.alignment = TextAlignmentOptions.Left;
            label.rectTransform.offsetMin = new Vector2(18f, label.rectTransform.offsetMin.y);
            label.rectTransform.offsetMax = new Vector2(-56f, label.rectTransform.offsetMax.y);
            var chevron = MakeRect("Chevron", button.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-48f, -16f), new Vector2(-16f, 16f));
            var chevronImage = chevron.gameObject.AddComponent<Image>();
            chevronImage.sprite = Icon(_catalogKindsOpen ? "up" : "down");
            chevronImage.color = Muted;
            chevronImage.raycastTarget = false;
            Tip(button, "Оберіть вид меблів: ліжка, стільці, дивани тощо. «Усі» показує весь каталог.");
            if (!_catalogKindsOpen) return;

            // how many of each kind the catalog has
            var counts = new Dictionary<string, int>();
            if (_catalog != null) foreach (var item in _catalog) { var kind = KindOf(item.Title); counts[kind] = counts.TryGetValue(kind, out var n) ? n + 1 : 1; }

            var entries = new List<KeyValuePair<string, string>>();
            int all = _catalog != null ? _catalog.Count : 0;
            entries.Add(new KeyValuePair<string, string>("", "Усі  (" + all + ")"));
            foreach (var kind in CatalogKinds) if (counts.TryGetValue(kind, out var count)) entries.Add(new KeyValuePair<string, string>(kind, kind + "  (" + count + ")"));

            MakeScroll(_catalogKinds, "Kinds List", 60f, Mathf.Min(entries.Count * 48f, 240f), 0f, out var content);
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 6f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            foreach (var entry in entries)
            {
                string value = entry.Key;
                bool on = _catalogKind == value;
                var row = Btn(content, entry.Value, 42f, on ? AccentDim : Panel, on ? Accent : TextC, () => { _catalogKind = value; _catalogKindsOpen = false; FillCatalog(); }, 19f, FontStyles.Normal);
                var rowLabel = row.GetComponentInChildren<TMP_Text>();
                rowLabel.alignment = TextAlignmentOptions.Left;
                rowLabel.rectTransform.offsetMin = new Vector2(18f, rowLabel.rectTransform.offsetMin.y);
            }
        }

        // a scrolling area (vertical); the content goes into `content`
        RectTransform MakeScroll(Transform parent, string name, float minHeight, float preferredHeight, float flexibleHeight, out RectTransform content)
        {
            var scroll = new GameObject(name, typeof(RectTransform), typeof(ScrollRect), typeof(LayoutElement));
            scroll.transform.SetParent(parent, false);
            var element = scroll.GetComponent<LayoutElement>();
            element.minHeight = minHeight;
            element.preferredHeight = preferredHeight;
            element.flexibleHeight = flexibleHeight;
            var viewport = MakeRect("Viewport", scroll.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            viewport.gameObject.AddComponent<RectMask2D>();
            Fill(viewport, new Color(0f, 0f, 0f, 0.001f), false);
            content = MakeRect("Content", viewport, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            content.pivot = new Vector2(0.5f, 1f);
            var rect = scroll.GetComponent<ScrollRect>();
            rect.viewport = viewport;
            rect.content = content;
            rect.horizontal = false;
            rect.scrollSensitivity = 40f;
            rect.movementType = ScrollRect.MovementType.Clamped;
            return (RectTransform)scroll.transform;
        }

        // ---------------------------------------------------------------- the cards

        // A card: the picture on top (downloaded, or drawn by the program), the name under it.
        void AddCatalogCard(string title, string imageUrl, Texture2D texture, Action click)
        {
            var card = Btn(_catalogGrid, title, 190f, PanelHi, TextC, click, 17f, FontStyles.Normal);
            var label = card.GetComponentInChildren<TMP_Text>();
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = new Vector2(1f, 0f);
            label.rectTransform.offsetMin = new Vector2(6f, 6f);
            label.rectTransform.offsetMax = new Vector2(-6f, 46f);
            label.enableAutoSizing = true;
            label.fontSizeMin = 13f;
            label.fontSizeMax = 18f;

            var thumb = MakeRect("Thumb", card.transform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(8f, 50f), new Vector2(-8f, -8f));
            var image = thumb.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            if (texture != null)
            {
                image.texture = texture;
                image.color = Color.white;
            }
            else
            {
                image.color = new Color(1f, 1f, 1f, 0.08f);
                LoadThumb(image, imageUrl);
            }
        }
    }
}
