using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    /// <summary>The window with the ready projects (opened from the project menu): the chosen one opens as a new copy.</summary>
    public partial class EditorShell
    {
        void OpenTemplates()
        {
            if (_confirmDialog != null) return;
            const int columns = 3;
            var items = ProjectTemplates.Items;
            int shown = Mathf.Min(items.Count, ProjectTemplates.MaxShown), rows = (shown + columns - 1) / columns;
            _b.HideGuiOverlay = true;
            var dim = MakeRect("Templates Dialog", Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _confirmDialog = dim.gameObject;
            Fill(dim, new Color(0.02f, 0.02f, 0.06f, 0.72f), false);
            float half = (264f + rows * 404f) * 0.5f;
            var card = MakeRect("Card", dim, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-568f, -half), new Vector2(568f, half));
            Fill(card, Panel, true);
            var body = Stack(card, "Body", 14f, new RectOffset(36, 36, 28, 28));
            Stretch(body);
            Text(body, "Готові проєкти", 36f, TextC, FontStyles.Bold, TextAlignmentOptions.Left, 48f);
            Text(body, "Виберіть квартиру з меблями: відкриється ваша нова копія. Поточний проєкт залишиться серед ваших.", 22f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 30f);
            TMP_Text status = null;
            for (int r = 0; r < rows; r++)
            {
                var row = Row(body, 390f, 20f);
                for (int c = 0; c < columns; c++)
                {
                    if (r * columns + c >= shown) { Spacer(row, 390f); continue; }   // the free places keep the cards of one width
                    var item = items[r * columns + c];
                    TemplateTile(row, item, () => TakeTemplate(item, status));
                }
            }

            status = Text(body, "", 22f, Muted, FontStyles.Bold, TextAlignmentOptions.Left, 28f);
            Btn(body, "Закрити", 54f, PanelHi, TextC, CloseConfirm, 22f);
            RefreshTemplates(_confirmDialog);
        }

        void TemplateTile(Transform row, ProjectTemplates.Item item, System.Action open)
        {
            var tile = Btn(row, "", 390f, PanelHi, TextC, open);
            Vector2 top = new Vector2(0f, 1f), right = new Vector2(1f, 1f);
            var frame = MakeRect("Picture", tile.transform, top, right, new Vector2(12f, -280f), new Vector2(-12f, -12f));
            Fill(frame, Hex("ECEFF6"), true);
            frame.GetComponent<Image>().raycastTarget = false;
            frame.gameObject.AddComponent<Mask>();
            ShowPicture(frame, item);
            var title = Text(tile.transform, item.title, 26f, TextC, FontStyles.Bold, TextAlignmentOptions.Left);
            var about = Text(tile.transform, item.about, 19f, Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            title.rectTransform.anchorMin = about.rectTransform.anchorMin = top;
            title.rectTransform.anchorMax = about.rectTransform.anchorMax = right;
            title.rectTransform.offsetMin = new Vector2(18f, -326f);
            title.rectTransform.offsetMax = new Vector2(-18f, -288f);
            about.rectTransform.offsetMin = new Vector2(18f, -382f);
            about.rectTransform.offsetMax = new Vector2(-18f, -328f);
        }

        async void ShowPicture(RectTransform frame, ProjectTemplates.Item item)
        {
            var texture = await ProjectTemplates.PictureAsync(item);
            if (texture == null || frame == null) return;
            var image = MakeRect("Image", frame, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero).gameObject.AddComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
        }

        // The list of the website may have more templates than this version knows.
        async void RefreshTemplates(GameObject dialog)
        {
            if (!await ProjectTemplates.RefreshAsync() || dialog == null || dialog != _confirmDialog || _takingTemplate) return;
            CloseConfirm();
            OpenTemplates();
        }

        bool _takingTemplate;

        async void TakeTemplate(ProjectTemplates.Item item, TMP_Text status)
        {
            if (_takingTemplate) return;
            _takingTemplate = true;
            status.color = Muted;
            status.text = "Відкриваємо «" + item.title + "»…";
            var (project, problem) = await ProjectTemplates.FindAsync(item);
            _takingTemplate = false;
            if (this == null || status == null) return;   // the window was closed meanwhile
            if (problem == null && !_b.OpenShared(project, item.title)) problem = "Цей готовий проєкт не вдалося прочитати.";
            if (problem != null)
            {
                status.color = Bad;
                status.text = problem;
                return;
            }

            CloseConfirm();
            OnCopyOpened?.Invoke(_b.ProjectName);
        }
    }
}
