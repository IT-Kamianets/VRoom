using System.Collections;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;

namespace VRoom
{
    // Which AI answers in the chat: the free model on this computer, or the person's own Claude (their paid subscription).
    // The openUnity agent does the work: it runs the official Claude Code, and the person signs in on Claude's own page in the browser.
    // VRoom only shows the state and passes on the choice; it never sees a Claude password or token.
    public partial class EditorShell
    {
        const string AiUrl = "http://127.0.0.1:53015";

        JObject _ai;            // what the agent said last; null while it is off or is an older one without this choice
        bool _aiOpen;           // the panel under the "ШІ" button
        bool _aiWantsClaude;    // "Мій Claude" was pressed, but something is still needed before it can answer
        int _aiRun;             // only the answer to the last question counts
        float _aiNext;          // when to ask the agent again
        RectTransform _aiBox;
        string _aiText = "";    // the answer as it came: the panel is drawn again only when it changes
        bool _aiDirty;

        bool AiIsClaude => (string)_ai?["use"] == "claude";
        string AiClaudeState => (string)_ai?["claude"]?["state"] ?? "";
        string AiClaudeText(string key) => ((string)_ai?["claude"]?[key] ?? "").Replace("<", "‹");

        // the place for it on the chat page, between the title and the conversation
        void AiBuild()
        {
            _aiBox = Stack(_leftBody, "AI", 8f, new RectOffset(0, 0, 0, 0));
            _aiNext = 0f;
            AiPaint();
        }

        // every frame while the chat page is open
        void AiTick()
        {
            if (_aiBox == null) return;
            if (Time.unscaledTime >= _aiNext) StartCoroutine(AiAsk("GET", "/v1/ai", null));
            if (_aiDirty) AiPaint();
        }

        IEnumerator AiAsk(string method, string path, JObject body)
        {
            int run = ++_aiRun;
            bool done;
            _aiNext = float.MaxValue;
            _aiDirty = true;   // what was pressed shows at once
            using (var request = new UnityWebRequest(AiUrl + path, method) { downloadHandler = new DownloadHandlerBuffer(), timeout = 40 })
            {
                if (body != null)
                {
                    request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body.ToString()));
                    request.SetRequestHeader("Content-Type", "application/json");
                }

                string token = ChatToken();
                if (token.Length > 0) request.SetRequestHeader("Authorization", "Bearer " + token);
                yield return request.SendWebRequest();
                if (run != _aiRun) yield break;   // something was pressed meanwhile: its answer is the newer one

                done = request.result == UnityWebRequest.Result.Success;
                string answer = done ? request.downloadHandler.text : request.responseCode == 409 || request.responseCode == 500 ? _aiText : "";
                if (answer != _aiText)
                {
                    try { _ai = answer.Length > 0 ? JObject.Parse(answer) : null; }
                    catch (JsonException) { _ai = null; }
                    _aiText = answer;
                    _aiDirty = true;
                }
            }

            if (AiIsClaude && _aiWantsClaude) { _aiWantsClaude = false; _aiDirty = true; }
            bool waiting = AiClaudeState == "installing" || AiClaudeState == "signing_in";
            _aiNext = Time.unscaledTime + (_ai == null || !done ? 3f : waiting ? 1f : 30f);
            if (_aiWantsClaude && method == "GET" && AiClaudeState == "ready") AiPickClaude();   // installed, and the sign-in was there from before
        }

        void AiPaint()
        {
            _aiDirty = false;
            Clear(_aiBox);
            _aiBox.gameObject.SetActive(_ai != null);
            if (_ai == null) return;

            Btn(_aiBox, "ШІ: " + (AiIsClaude ? "мій Claude" : "безплатний на комп'ютері") + (_aiOpen ? " · згорнути" : " · змінити"), 42f, PanelHi, TextC, () =>
            {
                _aiOpen = !_aiOpen;
                _aiWantsClaude = false;
                _aiDirty = true;
                if (_aiOpen) StartCoroutine(AiAsk("GET", "/v1/ai?fresh=1", null));
            }, 17f);
            if (!_aiOpen) return;

            bool claude = AiIsClaude || _aiWantsClaude;
            var row = Row(_aiBox, 50f, 10f);
            Btn(row, "Безплатний", 50f, claude ? PanelHi : Accent, claude ? TextC : Color.white, AiPickLocal, 18f);
            Btn(row, "Мій Claude", 50f, claude ? Accent : PanelHi, claude ? Color.white : TextC, AiPickClaude, 18f);
            if (claude) AiPaintClaude();
            else AiNote("Відповідає безплатна модель на вашому комп'ютері.");
        }

        // what is still needed before the person's own Claude answers, one step at a time
        void AiPaintClaude()
        {
            switch (AiClaudeState)
            {
                case "not_installed":
                    AiNote("Потрібна програма Claude Code від Anthropic. Вона завантажиться з npm і займе близько 330 МБ на диску.");
                    Btn(_aiBox, "Завантажити Claude Code", 48f, Accent, Color.white, () => StartCoroutine(AiAsk("POST", "/v1/ai/claude/install", null)), 18f);
                    break;
                case "installing":
                    AiNote("Завантажую Claude Code… Це може тривати кілька хвилин.");
                    break;
                case "signed_out":
                    AiNote("Увійдіть у свій акаунт Claude (Pro, Max або Team). Відкриється сторінка Claude у браузері: VRoom не бачить вашого пароля.");
                    Btn(_aiBox, "Увійти в Claude", 48f, Accent, Color.white, () => StartCoroutine(AiAsk("POST", "/v1/ai/claude/login", null)), 18f);
                    break;
                case "signing_in":
                    AiNote("Увійдіть на сторінці Claude, що відкрилася в браузері, і поверніться сюди. Якщо її не видно, натисніть Alt+Tab.");
                    Btn(_aiBox, "Скасувати вхід", 44f, PanelHi, Bad, () => StartCoroutine(AiAsk("DELETE", "/v1/ai/claude/login", null)), 17f);
                    break;
                case "ready" when !AiIsClaude:
                    AiNote("Перемикаю на ваш Claude…");
                    break;
                case "ready":
                    string plan = AiClaudeText("plan"), who = AiClaudeText("email");
                    if (plan.Length > 0) plan = char.ToUpperInvariant(plan[0]) + plan.Substring(1);
                    string account = who.Length > 0 && plan.Length > 0 ? who + ", " + plan : who + plan;
                    AiNote("Відповідає Claude з вашої підписки" + (account.Length > 0 ? " (" + account + ")" : "") + ". Витрачаються її ліміти, а ваші повідомлення й назви меблів надсилаються в Claude.");
                    Btn(_aiBox, "Вийти з Claude", 40f, PanelHi, Muted, () => StartCoroutine(AiAsk("POST", "/v1/ai/claude/logout", null)), 16f);
                    break;
            }

            if (AiClaudeText("problem").Length > 0) Text(_aiBox, "Не вдалося: " + AiClaudeText("problem"), 16f, Bad, FontStyles.Normal, TextAlignmentOptions.Left);
        }

        void AiNote(string note) => Text(_aiBox, note, 16f, Muted, FontStyles.Normal, TextAlignmentOptions.Left);

        void AiPickLocal()
        {
            _aiWantsClaude = false;
            _aiDirty = true;
            if (AiClaudeState == "signing_in") StartCoroutine(AiAsk("DELETE", "/v1/ai/claude/login", null));   // the page in the browser must not switch it back
            else if (AiIsClaude) StartCoroutine(AiAsk("POST", "/v1/ai", new JObject { ["use"] = "local" }));
        }

        void AiPickClaude()
        {
            if (AiIsClaude) return;
            _aiWantsClaude = true;
            _aiDirty = true;
            if (AiClaudeState == "ready") StartCoroutine(AiAsk("POST", "/v1/ai", new JObject { ["use"] = "claude" }));
        }
    }
}
