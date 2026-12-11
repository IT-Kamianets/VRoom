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
        const string ShelfKind = "Полиці на стіну";   // the pieces made by the program itself

        // the kinds in the order of the list; a kind is shown only when the catalog has something of it
        static readonly string[] CatalogKinds =
        {
            "Ліжка", "Дивани", "Крісла", "Стільці", "Столи", "Шафи та тумби", "Кухня й техніка", "Ванна й санвузол", "Освітлення", "Декор", "Інше"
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
        readonly Dictionary<string, Texture2D> _shelfThumbs = new Dictionary<string, Texture2D>();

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
            int all = ApartmentWallBuilder.BuiltInPieces.Length + (_catalog != null ? _catalog.Count : 0);
            entries.Add(new KeyValuePair<string, string>("", "Усі  (" + all + ")"));
            entries.Add(new KeyValuePair<string, string>(ShelfKind, ShelfKind + "  (" + ApartmentWallBuilder.BuiltInPieces.Length + ")"));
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

        // The wall shelves are made by the program and have no photo, so their picture is drawn here: a board on two brackets
        // (as long as the shelf) with books and a flower pot on it.
        Texture2D ShelfThumb(string url)
        {
            if (_shelfThumbs.TryGetValue(url, out var cached) && cached != null) return cached;
            float width = 0.9f;
            var parts = url.Split(':');
            if (parts.Length > 2) float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out width);

            const int w = 256, h = 224;
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                var wall = Color.Lerp(new Color(0.95f, 0.95f, 0.98f), new Color(0.86f, 0.87f, 0.94f), y / (float)h);
                for (int x = 0; x < w; x++) px[y * w + x] = wall;
            }

            void Box(int x0, int y0, int bw, int bh, Color c)
            {
                for (int y = Mathf.Max(0, y0); y < Mathf.Min(h, y0 + bh); y++)
                    for (int x = Mathf.Max(0, x0); x < Mathf.Min(w, x0 + bw); x++) px[y * w + x] = c;
            }

            void Disc(int cx, int cy, int r, Color c)
            {
                for (int y = cy - r; y <= cy + r; y++)
                    for (int x = cx - r; x <= cx + r; x++)
                        if (x >= 0 && x < w && y >= 0 && y < h && (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r) px[y * w + x] = c;
            }

            int length = Mathf.RoundToInt(Mathf.Lerp(110f, 220f, Mathf.InverseLerp(0.6f, 1.2f, width)));
            int left = (w - length) / 2, boardY = 84, boardH = 16;
            var shadow = new Color(0.70f, 0.71f, 0.80f);
            var wood = new Color(0.78f, 0.58f, 0.36f);
            var steel = new Color(0.45f, 0.47f, 0.55f);

            Box(left + 4, boardY - 12, length, 8, shadow);                                  // the shadow on the wall
            Box(left + 14, boardY - 34, 7, 34, steel);                                      // the brackets
            Box(left + length - 21, boardY - 34, 7, 34, steel);
            Box(left, boardY, length, boardH, wood);                                        // the board
            Box(left, boardY + boardH - 3, length, 3, new Color(0.88f, 0.70f, 0.48f));      // its lit edge
            Box(left, boardY, length, 3, new Color(0.62f, 0.44f, 0.26f));

            // books standing on the left, a flower pot on the right
            var bookColors = new[] { new Color(0.31f, 0.20f, 0.82f), new Color(0.95f, 0.62f, 0.12f), new Color(0.18f, 0.64f, 0.52f), new Color(0.84f, 0.30f, 0.36f), new Color(0.25f, 0.45f, 0.85f) };
            int bx = left + 12;
            for (int i = 0; i < 5 && bx < left + length - 70; i++)
            {
                int bw = 12 + (i * 5) % 9, bh = 38 + (i * 13) % 26;
                Box(bx, boardY + boardH, bw, bh, bookColors[i]);
                bx += bw + 2;
            }

            int potX = left + length - 46;
            Box(potX, boardY + boardH, 30, 22, new Color(0.80f, 0.42f, 0.30f));
            Box(potX - 3, boardY + boardH + 19, 36, 6, new Color(0.72f, 0.36f, 0.25f));
            Disc(potX + 15, boardY + boardH + 40, 16, new Color(0.30f, 0.66f, 0.38f));
            Disc(potX + 6, boardY + boardH + 32, 9, new Color(0.36f, 0.74f, 0.44f));
            Disc(potX + 24, boardY + boardH + 34, 10, new Color(0.26f, 0.58f, 0.34f));

            var texture = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(px);
            texture.Apply();
            _shelfThumbs[url] = texture;
            return texture;
        }
    }
}
