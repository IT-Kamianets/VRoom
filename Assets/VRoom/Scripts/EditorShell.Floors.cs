using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    /// <summary>
    /// The menu of the floors: it lies on the picture beside the side panel, stacked like the house itself. A press shows that floor
    /// alone, so its furniture is seen and arranged from above; the top button shows the whole house.
    /// </summary>
    public partial class EditorShell
    {
        const float FloorMenuW = 184f, FloorButtonH = 52f, FloorGap = 8f, FloorPad = 12f;

        RectTransform _floorMenu;
        Button _floorHouse, _floorTwo, _floorOne;

        void BuildFloorMenu()
        {
            _floorMenu = MakeRect("Floor Menu", Root, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero);
            _floorMenu.pivot = new Vector2(0f, 1f);
            Fill(_floorMenu, Panel, true);
            var body = Stack(_floorMenu, "Items", FloorGap, new RectOffset((int)FloorPad, (int)FloorPad, (int)FloorPad, (int)FloorPad));
            Stretch(body);
            _floorHouse = Btn(body, "Увесь будинок", FloorButtonH, PanelHi, TextC, () => _b.UiWholeHouse(), 18f);
            _floorTwo = Btn(body, "2 поверх", FloorButtonH, PanelHi, TextC, () => { if (_b.HasSecondFloor) GoToFloor(1); else AddSecondFloor(); }, 19f);
            _floorOne = Btn(body, "1 поверх", FloorButtonH, PanelHi, TextC, () => GoToFloor(0), 19f);
            Tip(_floorHouse, "Обидва поверхи разом, один на одному.");
            Tip(_floorTwo, "Показує тільки другий поверх. Якщо його ще немає — спершу виберіть, де будуть сходи.");
            Tip(_floorOne, "Показує тільки перший поверх зі сходами нагору.");
            RefreshFloorMenu();
        }

        void RefreshFloorMenu()
        {
            if (_floorMenu == null || _b == null) return;
            _floorMenu.gameObject.SetActive(_b.Ready);
            bool second = _b.HasSecondFloor, house = _b.WholeHouse;
            _floorHouse.gameObject.SetActive(second);
            _floorOne.gameObject.SetActive(second);
            _floorHouse.interactable = _b.LayerView == 0;   // the networks and the empty view are looked at floor by floor
            _floorTwo.GetComponentInChildren<TMPro.TMP_Text>().text = second ? "2 поверх" : "+ 2 поверх";
            Mark(_floorHouse, house);
            Mark(_floorTwo, second && !house && _b.FloorIndex == 1);
            Mark(_floorOne, second && !house && _b.FloorIndex == 0);
            int count = second ? 3 : 1;
            _floorMenu.sizeDelta = new Vector2(FloorMenuW, FloorPad * 2f + FloorButtonH * count + FloorGap * (count - 1));
        }

        void Mark(Button button, bool on) => Tint(button, on ? Accent : PanelHi, on ? Color.white : TextC);

        // Beside the side panel, whether it is open or folded away (its button stays in the corner then).
        void PlaceFloorMenu()
        {
            if (_floorMenu == null) return;
            float x = _sideHidden ? 110f : SideWidth + 20f;
            _floorMenu.anchoredPosition = new Vector2(x, -(TopH + 20f));
            _b.PlanLeftPx = _b.HasSecondFloor ? (x - SideWidth + FloorMenuW) * _canvas.scaleFactor : 0f;   // the plan stands beside the menu
        }
    }
}
