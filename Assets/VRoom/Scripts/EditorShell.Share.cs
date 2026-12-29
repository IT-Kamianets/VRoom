using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    /// <summary>The project id in the window with the project's name: copy it and give it to another person.</summary>
    public partial class EditorShell
    {
        void ProjectIdBlock(RectTransform body)
        {
            string id = _b.ProjectId;
            Text(body, "ID проєкту", 22f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 30f);
            if (id.Length == 0)
            {
                Text(body, "ID з'явиться, коли проєкт буде збережено в акаунті.", 18f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 26f);
                return;
            }

            var row = Row(body, 54f);
            var box = new GameObject("Project Id", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            box.transform.SetParent(row, false);
            var image = box.GetComponent<Image>();
            image.sprite = _round;
            image.type = Image.Type.Sliced;
            image.color = PanelHi;
            box.GetComponent<LayoutElement>().preferredWidth = 420f;
            var label = Text(box.transform, id, 19f, TextC, FontStyles.Normal, TextAlignmentOptions.Center);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            Stretch(label.rectTransform);

            TMP_Text note = null;
            bool? shared = null;
            var copy = Btn(row, "Копіювати", 54f, Accent, Color.white, () =>
            {
                GUIUtility.systemCopyBuffer = id;
                if (note == null) return;
                note.color = shared == false ? Bad : Good;
                note.text = shared == false ? "ID скопійовано, але доступ вимкнено: інша людина проєкт не відкриє." : "ID скопійовано.";
            }, 19f);
            copy.GetComponent<LayoutElement>().preferredWidth = 140f;

            var access = Btn(body, "Перевіряємо доступ…", 50f, PanelHi, TextC, null, 19f);
            var accessText = access.GetComponentInChildren<TMP_Text>();
            note = Text(body, "", 17f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 44f);

            void Show()
            {
                if (access == null) return;   // the window was closed meanwhile
                access.interactable = true;
                accessText.text = shared == null ? "Доступ за ID: невідомо. Перевірити ще раз" : shared.Value ? "Доступ за ID: увімкнено" : "Доступ за ID: вимкнено";
                accessText.color = shared == true ? Good : TextC;
                note.color = Muted;
                note.text = shared == null ? "Щоб дати доступ, увійдіть в акаунт і перевірте інтернет."
                    : shared.Value ? "Хто має ID, бачить увесь проєкт разом із назвою. Змінювати його можете лише ви."
                    : "Натисніть, щоб інша людина або програма могла відкрити проєкт за ID.";
            }

            async void Read()
            {
                access.interactable = false;
                accessText.text = "Перевіряємо доступ…";
                var answer = await _b.SharedAsync(id);
                if (access == null) return;
                (id, shared) = answer;
                label.text = id;
                Show();
            }

            access.onClick.AddListener(async () =>
            {
                if (shared == null) { Read(); return; }
                bool on = !shared.Value;
                access.interactable = false;
                accessText.text = on ? "Вмикаємо доступ…" : "Вимикаємо доступ…";
                string problem = await _b.ShareAsync(id, on);
                if (problem == null) shared = on;
                Show();
                if (problem == null || note == null) return;
                note.color = Bad;
                note.text = problem;
            });
            Read();
        }
    }
}
