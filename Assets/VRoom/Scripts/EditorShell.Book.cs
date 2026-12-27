using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    // The manual: a small book that is turned page by page. On the left, the contents (chapters); on the right, the page:
    // how a part of the program works, an example, and at the end the frequently asked questions (a question opens its answer).
    // It opens with the book button at the top; the light bulb next to it starts the tutorial that points at buttons.
    public partial class EditorShell
    {
        class BookPage
        {
            public int chapter;
            public string title, body;
            public string[][] faq;            // { question, answer }
            public string tryLabel;
            public Action tryIt;
        }

        static readonly string[] BookChapters =
        {
            "Початок", "Зовнішні стіни", "Внутрішні стіни", "Двері та вікна", "Меблі", "Інфраструктура", "Перегляд", "Часті запитання"
        };

        GameObject _book;
        int _bookPage;
        int _bookFaq = -1;
        List<BookPage> _bookPages;

        List<BookPage> BookPages()
        {
            if (_bookPages != null) return _bookPages;
            Action toWalls = () => { OnTab(1); ShowPage(Page.EditWalls); };
            _bookPages = new List<BookPage>
            {
                new BookPage
                {
                    chapter = 0, title = "Ласкаво просимо до VRoom",
                    body = "VRoom — програма, де ви креслите план квартири, а вона перетворює його на 3D-модель: у ній можна ходити, розставляти меблі та прокладати електрику, воду, опалення, газ і інтернет.\n\n" +
                           "Шлях такий:\n<b>1.</b> зовнішні стіни → <b>2.</b> внутрішні стіни й кімнати → <b>3.</b> двері та вікна → <b>4.</b> меблі → <b>5.</b> інфраструктура → <b>6.</b> перегляд у 3D.\n\n" +
                           "Пояснення не написані на екрані, щоб не заважати: наведіть мишку на кружечок <b>«?»</b> біля заголовка або на кнопку, і з'явиться підказка. А лампочка угорі проведе вас усім шляхом, підсвічуючи, що натиснути.",
                    tryLabel = "Пройти крок за кроком", tryIt = StartCoach
                },
                new BookPage
                {
                    chapter = 0, title = "Що де на екрані",
                    body = "<b>Угорі:</b> «Перегляд» (око) і «Редагування» (олівець); лампочка — навчання крок за кроком; книжечка — ця інструкція; стрілки «назад» і «вперед»; кнопка «Переглянути у VR».\n\n" +
                           "<b>Ліворуч:</b> розділи «Меблі», «Інфраструктура», «Стіни» і панель із кнопками поточного кроку.\n\n" +
                           "<b>У центрі:</b> сам план. Колесо миші наближає, права кнопка миші рухає вигляд. Кнопки <b>2D</b> і <b>3D</b> перемикають вигляд зверху та об'ємний.\n\n" +
                           "<b>Унизу:</b> площа, кількість стін і час останнього збереження."
                },
                new BookPage
                {
                    chapter = 1, title = "Будуємо контур",
                    body = "Контур — це межа квартири. Ідіть по ній проти годинникової стрілки й вводьте стіни по черзі: <b>ширину</b> (довжину стіни в метрах), <b>висоту</b> (зазвичай 2,7 м) і <b>поворот</b> після неї (90° — прямий кут).\n\n" +
                           "Натискайте <b>«+ Побудувати стіну»</b> для кожної. Коли остання стіна приходить у початок, натисніть <b>«Замкнути контур»</b>. Помилилися — «Прибрати останню».\n\n" +
                           "<b>Приклад.</b> Кімната 6 × 4 м: стіна 6 м, поворот 90° → стіна 4 м, 90° → стіна 6 м, 90° → стіна 4 м → «Замкнути контур».",
                    tryLabel = "Відкрити «Стіни»", tryIt = toWalls
                },
                new BookPage
                {
                    chapter = 1, title = "Перевірка й правки",
                    body = "Коли контур замкнено, перевірте розміри: тягніть кути на 2D плані або клацніть стіну чи її довжину, впишіть точне число й натисніть «Застосувати». «Видалити стіну» прибирає вибрану.\n\n" +
                           "Не хочете креслити? Кнопка <b>«Готова квартира 3А»</b> одразу будує приклад (повернути можна стрілкою «назад»). «Стерти все» очищає проєкт.\n\n" +
                           "Після замикання відкриваються кроки 2 і 3: «Кімнати» та «Двері, вікна»."
                },
                new BookPage
                {
                    chapter = 2, title = "Малюємо внутрішні стіни",
                    body = "Крок «Кімнати». Натисніть <b>«Малювати стіну»</b>, потім натисніть на початку стіни, потягніть до кінця й відпустіть: стіна сама прилипне до сусідніх. Рулетка на плані показує довжини.\n\n" +
                           "<b>«Вибрати»</b>: клацніть стіну, щоб змінити її довжину, висоту й товщину, потягніть кінці або видаліть (<b>Delete</b>). «Очистити» прибирає всі внутрішні стіни.\n\n" +
                           "Кімнати знаходяться самі, щойно простір замкнений стінами.\n\n" +
                           "Хочете потренуватися? «Навчання: стіни 3А крок за кроком» покаже зелену лінію від точки 1 до точки 2: проведіть по ній мишкою.",
                    tryLabel = "Відкрити «Стіни»", tryIt = toWalls
                },
                new BookPage
                {
                    chapter = 2, title = "Назви кімнат",
                    body = "Клацніть напис у центрі кімнати, впишіть назву й натисніть Enter. За назвою програма вирішує, що де ставити: де вода, газ і розетки.\n\n" +
                           "Розпізнаються: <b>Кухня</b>, <b>Ванна</b>, <b>Санвузол / Туалет</b>, <b>Коридор / Передпокій</b>, <b>Балкон / Лоджія</b>, а також вітальня, спальня й інші.\n\n" +
                           "<b>Приклад.</b> «Кухня» отримає газову плиту, мийку й не менше 4 розеток; «Ванна» — стояк води, умивальник, ванну й пральну машину.\n\n" +
                           "На панелі видно, скільки кімнат уже названо."
                },
                new BookPage
                {
                    chapter = 3, title = "Двері та вікна",
                    body = "Крок «Двері, вікна». Оберіть <b>«Двері»</b> або <b>«Вікно»</b>, виберіть типову ширину (чи впишіть свою) і клацніть стіну в потрібному місці. Потім об'єкт можна перетягнути вздовж стіни.\n\n" +
                           "<b>«Вибрати»</b>: клацніть двері чи вікно, щоб змінити ширину, положення, висоту (у вікна ще й підвіконня) або видалити (<b>Delete</b>).\n\n" +
                           "Типові розміри: міжкімнатні двері 0,9 м, вхідні 1 м, вікно 1,2–1,8 м. Вхідні двері роблять у зовнішній стіні: від них програма знаходить коридор і місце щита. Вікна потрібні для радіаторів.",
                    tryLabel = "Відкрити «Стіни»", tryIt = toWalls
                },
                new BookPage
                {
                    chapter = 4, title = "Меблі",
                    body = "Розділ <b>«Меблі»</b> — каталог моделей Assetra. Оберіть модель і клацніть у квартирі, щоб поставити: вона зелена там, де може стояти, і червона там, де не може. Полиці вішаються на стіну й вирівнюються по ній.\n\n" +
                           "<b>Клавіші:</b> R — повернути; Shift — ставити ще; Alt — вільно, без прилипання; Esc — скасувати.\n\n" +
                           "Клацніть меблі в квартирі, щоб підняти й перенести. Права кнопка, затиснута на них, повертає; простий клік правою відкриває вікно з висотою та «Видалити». <b>PageUp / PageDown</b> — вище й нижче, <b>Delete</b> — видалити.",
                    tryLabel = "Відкрити «Меблі»", tryIt = () => { OnTab(1); ShowPage(Page.EditFurniture); }
                },
                new BookPage
                {
                    chapter = 5, title = "П'ять мереж",
                    body = "Інфраструктура — це все приховане в стінах і під стелею. Кожна мережа має свій колір:\n" +
                           "<b>Електрика</b> — щит, світильники, вимикачі, розетки.\n<b>Сантехніка</b> — стояки, унітаз, умивальник, ванна, мийка.\n<b>ОВК</b> — опалення й вентиляція.\n<b>Газ</b> — лише кухня: плита й стояк.\n<b>Слабкострумові</b> — інтернет і ТБ.\n\n" +
                           "Натисніть <b>«Прокласти все автоматично»</b>: програма за планом, назвами кімнат і правилами сама розставить усе — щит біля вхідних дверей, розетки приблизно одна на 6 м², радіатори під вікнами.",
                    tryLabel = "Відкрити «Інфраструктуру»", tryIt = () => { OnTab(1); ShowPage(Page.EditTech); }
                },
                new BookPage
                {
                    chapter = 5, title = "Редагування й попередження",
                    body = "Оберіть секцію (наприклад, «Електрика»): на плані з'являться кольорові квадратики. <b>Клацніть</b> — вибрати, <b>потягніть</b> — перенести (елемент прилипне до стіни), <b>Нижче / Вище</b> — змінити висоту на 0,1 м, <b>Delete</b> — видалити. Щоб додати новий, оберіть тип у «Додати» й клацніть на плані.\n\n" +
                           "Якщо елемент стоїть не за правилами (норми ПУЕ й ДБН у спрощеному вигляді), з'явиться попередження з поясненням. «ОК (ігнорувати)» лишає як є, «Повернути як було» скасовує зміну. Якщо меблі закрили розетку, «Пересунути розетку» сама переносить її на вільне місце поруч. Це підказки, а не заборони."
                },
                new BookPage
                {
                    chapter = 6, title = "2D, 3D і режими перегляду",
                    body = "<b>2D</b> — вигляд зверху, зручно креслити. <b>3D</b> — об'ємна модель. У режимі «Перегляд» (око) ліворуч: «Простий вигляд» (стіни, підлога, меблі), «Порожній вигляд» (лише зовнішні стіни) та «Інфраструктура», де вмикаєте потрібні мережі, а стіни стають прозорими.\n\n" +
                           "Кнопки <b>«Огляд»</b> (політ навколо квартири) і <b>«Ходьба всередині»</b>; у русі працюють W A S D або стрілки, Shift — швидше. Підійдіть до меблів — над ними з'являться кнопки зі значками: <b>сісти</b>, <b>лягти</b> чи <b>увімкнути воду</b>, а на кожних дверцятах і шухляді — своя кнопка, що відкриває лише їх. На плиті кнопка є над кожною конфоркою: <b>запалити газ</b> чи <b>увімкнути електричну</b>, а на духовці — <b>відкрити</b>. Наведіть мишку на значок — з'явиться підказка; кнопку з фіолетовим значком (на яку ви дивитеся) натискає ще й клавіша F. «2D план зверху» повертає вигляд зверху.",
                    tryLabel = "Відкрити «Перегляд»", tryIt = () => OnTab(0)
                },
                new BookPage
                {
                    chapter = 7, title = "Часті запитання: 1 з 4",
                    faq = new[]
                    {
                        new[] { "Як скасувати останню дію?", "Стрілка «назад» угорі або Ctrl+Z. Повернути — стрілка «вперед» чи Ctrl+Y. Скасовуються стіни, двері, меблі й навіть розстановка інфраструктури." },
                        new[] { "Чи треба зберігати проєкт?", "Ні. Кожна зміна зберігається одразу, а при наступному запуску відкриється той самий проєкт." },
                        new[] { "Чому кнопка «Далі» неактивна?", "Кроки «Кімнати» та «Двері, вікна» відкриваються, коли контур замкнено. Натисніть «Замкнути контур» на першому кроці." }
                    }
                },
                new BookPage
                {
                    chapter = 7, title = "Часті запитання: 2 з 4",
                    faq = new[]
                    {
                        new[] { "Контур вийшов кривим. Що робити?", "Клацніть стіну на плані й виправте ширину чи кут, потягніть кути або натисніть «Прибрати останню» і збудуйте стіну знову. Для рівних кімнат ставте кут 90°." },
                        new[] { "Як змінити довжину стіни?", "Клацніть стіну на плані (або її довжину), впишіть число й натисніть «Застосувати». Кути зовнішніх стін можна просто тягнути." },
                        new[] { "Як видалити внутрішню стіну?", "Оберіть «Вибрати», клацніть стіну й натисніть Delete або «Видалити стіну». Усі внутрішні стіни одразу прибирає «Очистити»." }
                    }
                },
                new BookPage
                {
                    chapter = 7, title = "Часті запитання: 3 з 4",
                    faq = new[]
                    {
                        new[] { "Навіщо називати кімнати?", "За назвою програма знає, що де ставити: газ лише на кухні, вода у ванній, розетки за нормами. Без назв автоматична розстановка працює гірше." },
                        new[] { "Що таке «Готова квартира 3А»?", "Готовий приклад: стіни, двері та вікна. Зручно, щоб швидко побачити, як усе працює, і потренуватися. Те, що було накреслено, замінюється, але стрілка «назад» поверне." },
                        new[] { "Каталог меблів порожній. Що робити?", "Натисніть «Оновити каталог». Моделі беруться з Assetra: колекцію потрібно позначити «також у VRoom» на сайті." }
                    }
                },
                new BookPage
                {
                    chapter = 7, title = "Часті запитання: 4 з 4",
                    faq = new[]
                    {
                        new[] { "Що означають попередження в мережах?", "Це підказки про правила розташування, наприклад розетки встановлюють не нижче 30 см від підлоги. «ОК (ігнорувати)» лишає ваше рішення, «Повернути як було» скасовує зміну." },
                        new[] { "Як змінити висоту розетки чи світильника?", "Оберіть секцію (наприклад, «Електрика»), клацніть елемент і натискайте «Вище» чи «Нижче»: крок 0,1 м." },
                        new[] { "Як пройти навчання ще раз?", "Лампочка угорі запускає покрокове навчання, яке підсвічує, що натиснути. А в цій книжечці можна повернутися до будь-якої теми." },
                        new[] { "Що з кнопкою «Переглянути у VR»?", "Натисніть її й надягніть окуляри Meta Quest з VRoom, увійшовши тим самим акаунтом: вони відкриють цей проєкт і показуватимуть кожну зміну, зроблену на комп'ютері, за секунду-дві." }
                    }
                }
            };
            return _bookPages;
        }

        void ToggleBook() { if (_book != null) CloseBook(); else ShowBook(0, true, 0); }

        void CloseBook()
        {
            if (_book != null) Destroy(_book);
            _book = null;
            if (_guide == null && _coachOffer == null && _confirmDialog == null && _quitDialog == null && _accountMenu == null && _warnDialog == null) _b.HideGuiOverlay = false;
        }

        // first page of a chapter
        int BookChapterStart(int chapter)
        {
            var pages = BookPages();
            for (int i = 0; i < pages.Count; i++) if (pages[i].chapter == chapter) return i;
            return 0;
        }

        void ShowBook(int page, bool pop, int dir)
        {
            var pages = BookPages();
            page = Mathf.Clamp(page, 0, pages.Count - 1);
            if (page != _bookPage || pop) _bookFaq = -1;   // an opened answer belongs to its page
            _bookPage = page;
            if (_book != null) Destroy(_book);
            _b.HideGuiOverlay = true;
            var p = pages[page];
            bool last = page == pages.Count - 1;

            var navy = new Color(0.10f, 0.10f, 0.33f);
            var soft = new Color(0.27f, 0.28f, 0.45f);
            var purple = new Color(0.31f, 0.20f, 0.82f);
            var paper = new Color(0.99f, 0.97f, 0.92f);
            var paperLeft = new Color(0.95f, 0.92f, 0.85f);

            var dim = MakeRect("Book Dialog", Root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _book = dim.gameObject;
            Fill(dim, new Color(0.10f, 0.10f, 0.25f, 0.55f), false);
            var group = _book.AddComponent<CanvasGroup>();

            var card = MakeRect("Card", dim, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-650f, -390f), new Vector2(650f, 390f));
            Fill(card, paper, true);

            // ---- the left page: the contents
            var left = MakeRect("Left Page", card, new Vector2(0f, 0f), new Vector2(0.32f, 1f), new Vector2(10f, 10f), new Vector2(0f, -10f));
            Fill(left, paperLeft, true, false);
            var leftBody = Stack(left, "Body", 8f, new RectOffset(28, 22, 28, 26));
            Stretch(leftBody);
            Text(leftBody, "Зміст", 32f, navy, FontStyles.Bold, TextAlignmentOptions.Left, 48f);
            for (int i = 0; i < BookChapters.Length; i++)
            {
                int chapter = i;
                bool on = p.chapter == i;
                var b = Btn(leftBody, (i + 1) + ". " + BookChapters[i], 46f, on ? purple : new Color(1f, 1f, 1f, 0.55f), on ? Color.white : navy, () => ShowBook(BookChapterStart(chapter), false, chapter >= p.chapter ? 1 : -1), 20f);
                var label = b.GetComponentInChildren<TMP_Text>();
                label.alignment = TextAlignmentOptions.Left;
                label.rectTransform.offsetMin = new Vector2(18f, label.rectTransform.offsetMin.y);
            }

            var push = new GameObject("Push", typeof(RectTransform), typeof(LayoutElement));
            push.transform.SetParent(leftBody, false);
            push.GetComponent<LayoutElement>().flexibleHeight = 1f;
            var tour = Btn(leftBody, "Пройти крок за кроком", 56f, new Color(0.98f, 0.72f, 0.10f), navy, () => { CloseBook(); StartCoach(); }, 19f);
            Tip(tour, "Те саме навчання, що й лампочка угорі: програма підсвічує кнопку, яку треба натиснути, і йде далі, коли ви це зробили.");

            // ---- the spine
            var spine = MakeRect("Spine", card, new Vector2(0.32f, 0f), new Vector2(0.32f, 1f), new Vector2(-2f, 14f), new Vector2(2f, -14f));
            Fill(spine, new Color(0.80f, 0.76f, 0.66f), false, false);

            // ---- the right page: the text, turned with a small slide
            var right = MakeRect("Right Page", card, new Vector2(0.32f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            var rightGroup = right.gameObject.AddComponent<CanvasGroup>();
            var body = Stack(right, "Body", 12f, new RectOffset(46, 46, 30, 28));
            Stretch(body);

            var head = Row(body, 34f, 8f);
            var headLayout = head.GetComponent<HorizontalLayoutGroup>();
            headLayout.childForceExpandWidth = false;
            var chapterName = Text(head, BookChapters[p.chapter].ToUpperInvariant(), 20f, purple, FontStyles.Bold, TextAlignmentOptions.Left);
            chapterName.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            var counter = Text(head, "Сторінка " + (page + 1) + " з " + pages.Count, 19f, soft, FontStyles.Normal, TextAlignmentOptions.Right);
            var counterLayout = counter.gameObject.AddComponent<LayoutElement>();
            counterLayout.preferredWidth = 230f;
            counterLayout.minWidth = 230f;

            Text(body, p.title, 40f, navy, FontStyles.Bold, TextAlignmentOptions.Left, 60f);

            if (p.faq != null)
            {
                for (int i = 0; i < p.faq.Length; i++)
                {
                    int index = i;
                    bool open = _bookFaq == i;
                    var q = Btn(body, (open ? "–   " : "+   ") + p.faq[i][0], 58f, open ? purple : new Color(0.89f, 0.87f, 0.99f), open ? Color.white : navy, () => { _bookFaq = _bookFaq == index ? -1 : index; ShowBook(_bookPage, false, 0); }, 22f);
                    var label = q.GetComponentInChildren<TMP_Text>();
                    label.alignment = TextAlignmentOptions.Left;
                    label.rectTransform.offsetMin = new Vector2(20f, label.rectTransform.offsetMin.y);
                    if (open)
                    {
                        var answer = Text(body, p.faq[i][1], 22f, soft, FontStyles.Normal, TextAlignmentOptions.TopLeft);
                        answer.margin = new Vector4(20f, 2f, 10f, 8f);
                    }
                }

                var spare = new GameObject("Push", typeof(RectTransform), typeof(LayoutElement));
                spare.transform.SetParent(body, false);
                spare.GetComponent<LayoutElement>().flexibleHeight = 1f;
            }
            else
            {
                // the text takes the free height and shrinks a little if the page is long
                var text = Text(body, p.body, 22f, soft, FontStyles.Normal, TextAlignmentOptions.TopLeft);
                text.enableAutoSizing = true;
                text.fontSizeMax = 22f;
                text.fontSizeMin = 15f;
                var textLayout = text.gameObject.AddComponent<LayoutElement>();
                textLayout.minHeight = 120f;
                textLayout.preferredHeight = 120f;
                textLayout.flexibleHeight = 1f;
            }

            var buttons = Row(body, 60f, 14f);
            if (page > 0) Btn(buttons, "← Назад", 60f, Color.white, navy, () => ShowBook(page - 1, false, -1), 21f);
            if (p.tryIt != null) Btn(buttons, p.tryLabel, 60f, new Color(1f, 0.89f, 0.78f), new Color(0.80f, 0.30f, 0.0f), () => { var go = p.tryIt; CloseBook(); go(); }, 19f);
            Btn(buttons, last ? "Закрити" : "Далі →", 60f, purple, Color.white, () => { if (last) CloseBook(); else ShowBook(page + 1, false, 1); }, 22f);

            var cross = Btn(card, "×", 44f, new Color(1f, 1f, 1f, 0f), purple, CloseBook, 40f);
            var cr = cross.GetComponent<RectTransform>();
            cr.anchorMin = cr.anchorMax = new Vector2(1f, 1f);
            cr.pivot = new Vector2(1f, 1f);
            cr.anchoredPosition = new Vector2(-16f, -14f);
            cr.sizeDelta = new Vector2(48f, 48f);
            var crossLayout = cross.GetComponent<LayoutElement>();
            if (crossLayout != null) crossLayout.ignoreLayout = true;

            // rich text (<b>) everywhere on the pages
            foreach (var t in _book.GetComponentsInChildren<TextMeshProUGUI>(true)) t.richText = true;

            if (pop) StartCoroutine(WarnPop(group, card));
            else
            {
                group.alpha = 1f;
                if (dir != 0) StartCoroutine(BookTurn(right, rightGroup, dir));
            }
        }

        // the page slides in from the side it is turned from
        System.Collections.IEnumerator BookTurn(RectTransform page, CanvasGroup group, int dir)
        {
            group.alpha = 0f;
            for (float t = 0f; t < 1f && group != null; t += Time.unscaledDeltaTime / 0.2f)
            {
                float k = 1f - Mathf.Pow(1f - Mathf.Clamp01(t), 3f);
                group.alpha = k;
                page.anchoredPosition = new Vector2(Mathf.Lerp(dir * 40f, 0f, k), 0f);
                yield return null;
            }

            if (group != null)
            {
                group.alpha = 1f;
                page.anchoredPosition = Vector2.zero;
            }
        }
    }
}
