using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    // The step-by-step guide behind the light bulb at the top: theory, an example and a "try it" button for every step,
    // a progress bar like in a game, and a reward at the end.
    public partial class EditorShell
    {
        class GuideStep
        {
            public string title, theory, example;
            public string tryLabel;
            public Action tryIt;
        }

        GameObject _guide;
        int _guideStep;
        GuideStep[] _guideSteps;

        GuideStep[] GuideSteps()
        {
            if (_guideSteps != null) return _guideSteps;
            _guideSteps = new[]
            {
                new GuideStep
                {
                    title = "Вітаємо у VRoom!",
                    theory = "VRoom — це програма, де ви креслите план квартири, а вона сама перетворює його на 3D-модель, у якій можна ходити, розставляти меблі та розкладати комунікації: електрику, воду, опалення, газ і інтернет.\n\nНічого складного: усе робиться кроками, зліва завжди видно, що робити зараз. Цей посібник пройде з вами весь шлях — від першої стіни до готової квартири.",
                    example = "Шлях такий: <b>1.</b> зовнішні стіни → <b>2.</b> внутрішні стіни й кімнати → <b>3.</b> двері та вікна → <b>4.</b> меблі → <b>5.</b> інфраструктура → <b>6.</b> перегляд у 3D і VR."
                },
                new GuideStep
                {
                    title = "Знайомство з екраном",
                    theory = "<b>Угорі:</b> перемикач «Перегляд» (око) і «Редагування» (олівець), кнопки 2D і 3D, стрілки назад і вперед, а також ця лампочка з посібником.\n<b>Ліворуч:</b> смужка розділів (Меблі, Інфраструктура, Стіни) і панель з кнопками поточного кроку.\n<b>У центрі:</b> сам план. Колесо миші наближає, права кнопка миші рухає вигляд.",
                    example = "Хочете побачити квартиру ззовні — натисніть <b>3D</b>. Хочете креслити — перейдіть в <b>Редагування</b> (олівець) і виберіть розділ «Стіни».",
                    tryLabel = "Відкрити Редагування", tryIt = () => { OnTab(1); }
                },
                new GuideStep
                {
                    title = "Крок 1. Зовнішні стіни",
                    theory = "Контур — це межа квартири. Ви йдете по ній проти годинникової стрілки і вводите по черзі кожну стіну: довжину (ширину), висоту й поворот після неї.\n\nПісля цього натисніть «Побудувати стіну». Коли остання стіна приходить у початок, натисніть <b>«Замкнути контур»</b>. Помилилися — «Прибрати останню».",
                    example = "Кімната 6 × 4 м: стіна 6 м, поворот 90° → стіна 4 м, поворот 90° → стіна 6 м, поворот 90° → стіна 4 м → «Замкнути контур». Висота зазвичай 2,7 м.\nНе хочете вводити — кнопка <b>«Готова квартира 3А»</b> одразу завантажить приклад.",
                    tryLabel = "Перейти до стін", tryIt = () => { OnTab(1); ShowPage(Page.EditWalls); }
                },
                new GuideStep
                {
                    title = "Крок 2. Внутрішні стіни",
                    theory = "Коли контур замкнено, він відкриває другий крок — «Кімнати». Тут ви ділите квартиру внутрішніми стінами.\n\n<b>«Малювати стіну»</b>: клацніть у початку стіни, потім у кінці. Стіна сама «прилипає» до сусідніх стін.\n<b>«Вибрати»</b>: клацніть стіну, щоб змінити її, потягніть кінці або видаліть. Рулетка на плані показує довжини в метрах.",
                    example = "Проведіть стіну від зовнішньої стіни вглиб — вийшло дві кімнати. Ще одна впоперек — три. Кімнати знаходяться автоматично, як тільки простір замкнений стінами."
                },
                new GuideStep
                {
                    title = "Назви кімнат — це важливо",
                    theory = "Клацніть напис у центрі кімнати й впишіть назву. Програма розуміє слова і саме за ними вирішує, де що розміщувати: де гаряча вода, де газ, де розетки в ванній.\n\nРозпізнаються: <b>Кухня</b>, <b>Ванна</b>, <b>Санвузол / Туалет</b>, <b>Коридор / Передпокій</b>, <b>Балкон / Лоджія</b>, а також вітальня, спальня й інші кімнати.",
                    example = "Назвали кімнату «Кухня» — з'явиться газова плита, мийка, не менше 4 розеток. Назвали «Ванна» — стояк води, умивальник, ванна, пральна машина. Без назв автоматичне прокладання працює гірше."
                },
                new GuideStep
                {
                    title = "Крок 3. Двері та вікна",
                    theory = "На кроці «Двері, вікна» клацніть стіну і виберіть, що поставити: двері чи вікно. Потім перетягніть їх уздовж стіни й задайте ширину.\n\nВхідні двері роблять у зовнішній стіні: від них програма знаходить, де «коридор» і де ставити електрощит. Вікна потрібні для радіаторів і газу — їх ставлять під вікнами.",
                    example = "Стандартні розміри: міжкімнатні двері 0,9 м, вхідні 1 м, вікно 1,2–1,8 м. Балкон від кімнати відділяє балконні двері.",
                    tryLabel = "Перейти до стін", tryIt = () => { OnTab(1); ShowPage(Page.EditWalls); }
                },
                new GuideStep
                {
                    title = "Крок 4. Меблі",
                    theory = "У розділі «Меблі» оберіть предмет із каталогу і поставте на плані. Потім його можна взяти мишкою й перетягнути, повернути й видалити через правий клік.\n\nМеблі допомагають уявити квартиру, а також показують, де лишиться вільне місце для розеток і радіаторів.",
                    example = "Поставте ліжко у спальню, диван у вітальню, шафу в коридор. Повертайте предмет, потягнувши його за ріг.",
                    tryLabel = "Відкрити Меблі", tryIt = () => { OnTab(1); ShowPage(Page.EditFurniture); }
                },
                new GuideStep
                {
                    title = "Крок 5. Інфраструктура: теорія",
                    theory = "Інфраструктура — це все приховане в стінах і під стелею. У VRoom п'ять мереж, кожна має свій колір:\n<b>Електрика</b> — щит, світильники, вимикачі, розетки.\n<b>Сантехніка</b> — стояки, унітаз, умивальник, ванна, мийка.\n<b>ОВК</b> — опалення, вентиляція: радіатори, рушникосушка, витяжки.\n<b>Газ</b> — лише кухня: плита й стояк.\n<b>Слабкострумові</b> — інтернет і телебачення.",
                    example = "Натисніть <b>«Прокласти все автоматично»</b> — і програма за планом, назвами кімнат та правилами сама розставить усе: щит біля вхідних дверей, розетки приблизно одна на 6 м², радіатори під вікнами, газ тільки на кухні.",
                    tryLabel = "Відкрити Інфраструктуру", tryIt = () => { OnTab(1); ShowPage(Page.EditTech); }
                },
                new GuideStep
                {
                    title = "Редагування інфраструктури",
                    theory = "Після автоматичної розстановки оберіть секцію у списку «Редагувати секцію». На плані й у 3D з'являться кольорові квадратики — це її елементи.\n\n<b>Клацніть</b> квадратик, щоб вибрати. <b>Потягніть</b> — елемент переїде й сам «прилипне» до стіни. Кнопками «Нижче» і «Вище» змініть висоту. <b>Delete</b> видаляє. Щоб додати новий — оберіть тип у списку й клацніть на плані.",
                    example = "Розетку на кухні хочете вище? Оберіть «Електрика», клацніть розетку, натисніть «Вище» кілька разів — висота зросте з кроком 0,1 м. Усе можна повернути стрілкою «Назад»."
                },
                new GuideStep
                {
                    title = "Попередження — це підказки, не заборони",
                    theory = "Програма знає правила розташування (за нормами ПУЕ й ДБН у спрощеному вигляді). Якщо ви ставите елемент не за правилами, з'являється вікно з попередженням і поясненням, що саме не так.\n\n<b>«ОК (ігнорувати)»</b> — лишити як є: це ваше рішення. <b>«Повернути як було»</b> — скасувати саме цю зміну.",
                    example = "Поставили розетку на висоті 10 см від підлоги — програма скаже, що розетки встановлюють не нижче 30 см. Газову плиту ближче 50 см до вікна — теж попередить."
                },
                new GuideStep
                {
                    title = "Назад і вперед, збереження",
                    theory = "Стрілки угорі повертають будь-яку вашу зміну: стіни, двері, меблі й навіть розстановку інфраструктури. Те саме робить <b>Ctrl+Z</b> (назад) і <b>Ctrl+Y</b> (вперед).\n\nЗберігати нічого не треба: проєкт зберігається автоматично, а при наступному запуску відкриється той самий.",
                    example = "Випадково прибрали стіну? Одне натискання «назад» — стіна на місці. Не бійтеся пробувати: усе повертається."
                },
                new GuideStep
                {
                    title = "Перегляд: 2D, 3D і VR",
                    theory = "<b>2D</b> — вигляд зверху, зручно креслити. <b>3D</b> — об'ємна модель: обертайте правою кнопкою миші, наближайте колесом. У режимі «Перегляд» можна вмикати шари: звичайний, технічний (з мережами) і порожній.\n\nКнопка <b>«Переглянути у VR»</b> дає змогу пройтися квартирою в окулярах Meta Quest.",
                    example = "Хочете показати клієнтові — перейдіть у 3D, увімкніть технічний шар і покажіть, куди йдуть труби й проводи.",
                    tryLabel = "Відкрити Перегляд", tryIt = () => { OnTab(0); }
                },
                new GuideStep
                {
                    title = "Ви пройшли навчання!",
                    theory = "Тепер ви знаєте весь шлях: контур → внутрішні стіни й кімнати → двері та вікна → меблі → інфраструктура → перегляд.\n\nПорада: почніть із кнопки «Готова квартира 3А», потім спробуйте змінити її — переставте стіну, додайте розетку, подивіться попередження. Так найшвидше розібратися.",
                    example = "Посібник завжди під рукою: лампочка угорі поруч із кнопками режимів. Успіхів у проєктуванні!"
                }
            };
            return _guideSteps;
        }

        void ToggleGuide() { if (_guide != null) CloseGuide(); else ShowGuide(0, true); }

        void CloseGuide()
        {
            if (_guide != null) Destroy(_guide);
            _guide = null;
            if (_confirmDialog == null && _quitDialog == null && _accountMenu == null && _warnDialog == null) _b.HideGuiOverlay = false;
        }

        void ShowGuide(int step, bool pop)
        {
            var steps = GuideSteps();
            step = Mathf.Clamp(step, 0, steps.Length - 1);
            _guideStep = step;
            if (_guide != null) Destroy(_guide);
            _b.HideGuiOverlay = true;
            var s = steps[step];
            bool last = step == steps.Length - 1;

            var navy = new Color(0.10f, 0.10f, 0.33f);
            var soft = new Color(0.27f, 0.28f, 0.45f);
            var purple = new Color(0.31f, 0.20f, 0.82f);
            var amber = new Color(0.98f, 0.72f, 0.10f);

            var dim = MakeRect("Guide Dialog", Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _guide = dim.gameObject;
            Fill(dim, new Color(0.10f, 0.10f, 0.25f, 0.55f), false);
            var group = _guide.AddComponent<CanvasGroup>();

            var card = MakeRect("Card", dim, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-560f, -340f), new Vector2(560f, 340f));
            Fill(card, new Color(0.95f, 0.93f, 1f), true);
            var body = Stack(card, "Body", 12f, new RectOffset(44, 44, 30, 30));
            Stretch(body);

            // header: the bulb, the step counter, the close cross
            var head = MakeRect("Head", body, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var headLayout = head.gameObject.AddComponent<LayoutElement>();
            headLayout.preferredHeight = 52f; headLayout.minHeight = 52f;
            var bulb = MakeRect("Bulb", head, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, -26f), new Vector2(52f, 26f));
            Fill(bulb, amber, true, false);
            var bulbIcon = MakeRect("Icon", bulb, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-18f, -18f), new Vector2(18f, 18f));
            var bi = bulbIcon.gameObject.AddComponent<Image>();
            bi.sprite = Icon("bulb");
            bi.color = navy;
            bi.raycastTarget = false;
            var counter = Text(head, "Теорія · частина " + (step + 1) + " з " + steps.Length, 22f, purple, FontStyles.Bold, TextAlignmentOptions.Left);
            counter.rectTransform.anchorMin = Vector2.zero;
            counter.rectTransform.anchorMax = Vector2.one;
            counter.rectTransform.offsetMin = new Vector2(66f, 0f);
            counter.rectTransform.offsetMax = Vector2.zero;

            // progress: one segment per step, filled up to the current one; a click jumps to that step
            var bar = Row(body, 12f, 6f);
            for (int i = 0; i < steps.Length; i++)
            {
                int index = i;
                var seg = MakeRect("Seg", bar, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                Fill(seg, i <= step ? purple : new Color(0.80f, 0.78f, 0.92f), true);
                var b = seg.gameObject.AddComponent<Button>();
                b.targetGraphic = seg.GetComponent<Image>();
                b.onClick.AddListener(() => ShowGuide(index, false));
            }

            Spacer(body, 4f);
            Text(body, s.title, 38f, navy, FontStyles.Bold, TextAlignmentOptions.Left, 56f);
            Text(body, s.theory, 22f, soft, FontStyles.Normal, TextAlignmentOptions.TopLeft, 280f);

            // the example in a soft box
            var box = MakeRect("Example", body, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Fill(box, new Color(0.89f, 0.87f, 0.99f), true, false);
            var boxLayout = box.gameObject.AddComponent<LayoutElement>();
            boxLayout.preferredHeight = 104f; boxLayout.minHeight = 104f;
            var tag = MakeRect("Tag", box, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, -22f), new Vector2(58f, 22f));
            Fill(tag, new Color(0.45f, 0.32f, 0.92f), true, false);
            var tagText = Text(tag, last ? "!" : "i", 24f, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(tagText.rectTransform);
            var exText = Text(box, s.example, 19f, navy, FontStyles.Normal, TextAlignmentOptions.Left);
            exText.rectTransform.anchorMin = Vector2.zero;
            exText.rectTransform.anchorMax = Vector2.one;
            exText.rectTransform.offsetMin = new Vector2(74f, 6f);
            exText.rectTransform.offsetMax = new Vector2(-14f, -6f);

            // the buttons: back, try it, next
            var buttons = Row(body, 60f, 14f);
            if (step > 0) Btn(buttons, "← Назад", 60f, Color.white, navy, () => ShowGuide(step - 1, false), 21f);
            if (s.tryIt != null) Btn(buttons, s.tryLabel, 60f, new Color(1f, 0.89f, 0.78f), new Color(0.80f, 0.30f, 0.0f), () => { var go = s.tryIt; CloseGuide(); go(); }, 20f);
            Btn(buttons, last ? "Готово" : "Далі →", 60f, purple, Color.white, () => { if (last) CloseGuide(); else ShowGuide(step + 1, false); }, 22f);

            var cross = Btn(card, "×", 44f, new Color(1f, 1f, 1f, 0f), purple, CloseGuide, 40f);
            var cr = cross.GetComponent<RectTransform>();
            cr.anchorMin = cr.anchorMax = new Vector2(1f, 1f);
            cr.pivot = new Vector2(1f, 1f);
            cr.anchoredPosition = new Vector2(-16f, -14f);
            cr.sizeDelta = new Vector2(48f, 48f);
            var crossLayout = cross.GetComponent<LayoutElement>();
            if (crossLayout != null) crossLayout.ignoreLayout = true;

            // rich text in the texts (<b>)
            foreach (var t in _guide.GetComponentsInChildren<TextMeshProUGUI>()) t.richText = true;

            if (pop) StartCoroutine(WarnPop(group, card)); else group.alpha = 1f;
        }
    }
}
