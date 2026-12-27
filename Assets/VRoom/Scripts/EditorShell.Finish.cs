using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    // The finishes page: pick a covering for the floor, the walls or the ceiling from cards with a picture each, and lay it on the
    // current room, on the rooms ticked in the list, or on the whole apartment.
    public partial class EditorShell
    {
        int _finWallScope;                     // walls: 0 only the clicked wall, 1 every wall of the room
        int _finSurface;                       // 0 floor, 1 walls, 2 ceiling
        string _finCategory = "";              // "" = all
        string _finPick = "";                  // the id of the card chosen
        RectTransform _finGrid;
        TMP_Text _finStatus, _finCurrentLabel;

        string FinSurface => FinishCatalog.Surfaces[_finSurface];

        void BuildFinish()
        {
            _finGrid = null;
            Title("Оздоблення",
                "Оберіть, що покласти: підлога, стіни чи стеля, потім картку з покриттям. Для всіх кімнат є кнопка «Застосувати для всієї квартири» (коли є 2 поверх — «для всього поверху»). " +
                "Спершу клацніть по підлозі кімнати в квартирі: вона підсвітиться, і вибране покриття ляже на неї одразу. Видно в 3D на «Простому» перегляді.");

            var surfaces = Row(_leftBody, 52f, 8f);
            for (int i = 0; i < FinishCatalog.SurfaceNames.Length; i++)
            {
                int index = i;
                bool on = i == _finSurface;
                Btn(surfaces, FinishCatalog.SurfaceNames[i], 52f, on ? Accent : PanelHi, on ? Color.white : TextC, () => { _finSurface = index; _finCategory = ""; _finPick = ""; _b.FinishSetSurface(index); BuildLeft(); }, 21f);
            }

            // categories
            var cats = FinishCatalog.Categories(FinSurface);
            var grid = new GameObject("Categories", typeof(RectTransform), typeof(GridLayoutGroup), typeof(LayoutElement));
            grid.transform.SetParent(_leftBody, false);
            var gl = grid.GetComponent<GridLayoutGroup>();
            gl.cellSize = new Vector2(104f, 38f);
            gl.spacing = new Vector2(6f, 6f);
            int perRow = 5;
            int rows = Mathf.CeilToInt((cats.Count + 1) / (float)perRow);
            var le = grid.GetComponent<LayoutElement>();
            le.preferredHeight = rows * 44f;
            le.minHeight = rows * 44f;
            AddChip(grid.transform, "Усе", _finCategory.Length == 0, () => { _finCategory = ""; BuildLeft(); });
            foreach (var cat in cats)
            {
                string c = cat;
                AddChip(grid.transform, c, _finCategory == c, () => { _finCategory = c; BuildLeft(); });
            }

            _finStatus = Text(_leftBody, "", 19f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 30f);

            // the cards
            var scroll = new GameObject("Finishes", typeof(RectTransform), typeof(ScrollRect), typeof(LayoutElement));
            scroll.transform.SetParent(_leftBody, false);
            var sl = scroll.GetComponent<LayoutElement>();
            sl.minHeight = 220f;
            sl.preferredHeight = 300f;
            sl.flexibleHeight = 1f;
            var viewport = MakeRect("Viewport", scroll.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            viewport.gameObject.AddComponent<RectMask2D>();
            Fill(viewport, new Color(0f, 0f, 0f, 0.001f), false);
            _finGrid = MakeRect("Content", viewport, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            _finGrid.pivot = new Vector2(0.5f, 1f);
            var cards = _finGrid.gameObject.AddComponent<GridLayoutGroup>();
            cards.cellSize = new Vector2(166f, 170f);
            cards.spacing = new Vector2(10f, 10f);
            cards.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            cards.constraintCount = 3;
            _finGrid.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var rect = scroll.GetComponent<ScrollRect>();
            rect.viewport = viewport;
            rect.content = _finGrid;
            rect.horizontal = false;
            rect.scrollSensitivity = 40f;
            rect.movementType = ScrollRect.MovementType.Clamped;
            FillFinishCards();

            if (_finSurface == 1)
            {
                var scope = Row(_leftBody, 44f, 8f);
                Btn(scope, "Тільки ця стіна", 44f, _finWallScope == 0 ? AccentDim : PanelHi, _finWallScope == 0 ? Accent : TextC, () => { _finWallScope = 0; BuildLeft(); }, 18f);
                Btn(scope, "Усі стіни кімнати", 44f, _finWallScope == 1 ? AccentDim : PanelHi, _finWallScope == 1 ? Accent : TextC, () => { _finWallScope = 1; BuildLeft(); }, 18f);
            }
            else
            {
                var turn = Row(_leftBody, 44f, 8f);
                int now = _b.FinishTurnOf(_b.FinishRoom);
                Btn(turn, "Вздовж від дверей", 44f, now == 1 ? AccentDim : PanelHi, now == 1 ? Accent : TextC, () => { _b.FinishSetTurn(1, _b.FinishRoom); BuildLeft(); }, 18f);
                Btn(turn, "Впоперек", 44f, now == 2 ? AccentDim : PanelHi, now == 2 ? Accent : TextC, () => { _b.FinishSetTurn(2, _b.FinishRoom); BuildLeft(); }, 18f);
            }

            // apply: a card chosen with a room selected is laid at once
            var current = Btn(_leftBody, "", 50f, Accent, Color.white, () => { ApplyFinish(false); if (FinishCatalog.Find(_finPick) != null) _b.FinishSetRoom(-1); }, 20f);
            _finCurrentLabel = current.GetComponentInChildren<TMP_Text>();
            Btn(_leftBody, _b.HasSecondFloor ? "Застосувати для всього поверху" : "Застосувати для всієї квартири", 50f, PanelHi, TextC, () => { ApplyFinish(true); _b.FinishSetRoom(-1); }, 20f);
            Btn(_leftBody, _finSurface == 1 && _finWallScope == 0 ? "Зняти покриття з вибраної стіни" : "Зняти покриття з вибраної кімнати", 40f, Panel, Bad, () => { if (_finSurface == 1 && _finWallScope == 0) _b.FinishApplyWall(""); else if (_b.FinishRoom >= 0) _b.FinishApply(FinSurface, "", new List<int> { _b.FinishRoom }); }, 17f);
            RefreshFinishRooms();
        }

        void AddChip(Transform parent, string text, bool on, Action click)
        {
            var b = Btn(parent, text, 38f, on ? AccentDim : PanelHi, on ? Accent : TextC, click, 16f, FontStyles.Normal);
            var label = b.GetComponentInChildren<TMP_Text>();
            label.enableAutoSizing = true;
            label.fontSizeMin = 11f;
            label.fontSizeMax = 16f;
        }

        void FillFinishCards()
        {
            if (_finGrid == null) return;
            Clear(_finGrid);
            var items = FinishCatalog.Of(FinSurface, _finCategory);
            if (_finStatus != null)
            {
                var pick = FinishCatalog.Find(_finPick);
                _finStatus.text = pick != null ? "Вибрано: " + pick.title + " (" + pick.category.ToLowerInvariant() + ")" : "Оберіть покриття: " + items.Count;
            }

            foreach (var it in items)
            {
                var item = it;
                bool on = item.id == _finPick;
                var card = Btn(_finGrid, item.title, 170f, on ? AccentDim : PanelHi, TextC, () => { _finPick = item.id; FillFinishCards(); if (HasFinishTarget) ApplyFinish(false); }, 17f, FontStyles.Normal);
                var label = card.GetComponentInChildren<TMP_Text>();
                label.rectTransform.anchorMin = Vector2.zero;
                label.rectTransform.anchorMax = new Vector2(1f, 0f);
                label.rectTransform.offsetMin = new Vector2(6f, 4f);
                label.rectTransform.offsetMax = new Vector2(-6f, 38f);
                label.enableAutoSizing = true;
                label.fontSizeMin = 12f;
                label.fontSizeMax = 17f;
                var thumb = MakeRect("Thumb", card.transform, Vector2.zero, Vector2.one, new Vector2(8f, 42f), new Vector2(-8f, -8f));
                var image = thumb.gameObject.AddComponent<RawImage>();
                image.raycastTarget = false;
                image.texture = FinishCatalog.TextureOf(item, 96);
                image.color = Color.white;
                if (!item.plain) image.uvRect = new Rect(0f, 0f, 1f, 1f);
            }
        }

        // the room is chosen by a click on its floor in the apartment; here only the labels follow it
        bool WallOnly => _finSurface == 1 && _finWallScope == 0;
        bool HasFinishTarget => WallOnly ? _b.FinishWallSet : _b.FinishRoom >= 0;

        void RefreshFinishRooms()
        {
            if (_finCurrentLabel == null) return;
            if (_b.FinishRoom < 0 || (WallOnly && !_b.FinishWallSet))
                _finCurrentLabel.text = _finSurface == 1 ? "Клацніть по стіні в квартирі" : _finSurface == 2 ? "Клацніть по стелі кімнати в квартирі" : "Клацніть по підлозі кімнати в квартирі";
            else
                _finCurrentLabel.text = WallOnly ? "Застосувати: вибрана стіна (" + _b.FinishRoomName(_b.FinishRoom) + ")" : "Застосувати для кімнати: " + _b.FinishRoomName(_b.FinishRoom);
        }

        void ApplyFinish(bool whole)
        {
            if (FinishCatalog.Find(_finPick) == null) { ShowToast("Спочатку оберіть покриття в каталозі."); return; }
            if (whole) { _b.FinishApply(FinSurface, _finPick, null); ShowToast(_b.HasSecondFloor ? "Покриття покладено на всьому " + (_b.FloorIndex + 1) + " поверсі." : "Покриття покладено в усій квартирі."); return; }
            if (!HasFinishTarget) { ShowToast(_finSurface == 1 ? "Клацніть по стіні в квартирі." : _finSurface == 2 ? "Клацніть по стелі кімнати в квартирі." : "Клацніть по підлозі кімнати в квартирі."); return; }
            if (WallOnly) _b.FinishApplyWall(_finPick);
            else _b.FinishApply(FinSurface, _finPick, new List<int> { _b.FinishRoom });
        }
    }
}
