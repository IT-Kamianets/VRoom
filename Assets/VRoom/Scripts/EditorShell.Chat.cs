using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace VRoom
{
    // The chat with the openUnity agent inside VRoom: the "Чат" button in the rail opens it in the left panel.
    // It talks to the agent that runs on this computer (open-unity --serve) the same way the OpenUnity site does,
    // so the agent places, moves and straightens the furniture of the project that is open here.
    public partial class EditorShell
    {
        const string AgentUrl = "http://127.0.0.1:53013";

        class ChatMsg
        {
            public bool user;
            public string id = "";
            public long createdAt;
            public string text = "";
            public readonly List<string> tools = new List<string>();
            public TMP_Text textView, toolsView;
        }

        class ChatApproval
        {
            public string callId, summary;
        }

        // Reads the Server-Sent Events the agent streams: one JSON event per "data:" line, events split by a blank line.
        class ChatSse : DownloadHandlerScript
        {
            readonly Action<string> _onData;
            readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
            readonly StringBuilder _buffer = new StringBuilder();
            readonly List<string> _data = new List<string>();

            public ChatSse(Action<string> onData) : base(new byte[4096]) { _onData = onData; }

            protected override bool ReceiveData(byte[] data, int length)
            {
                if (data == null || length <= 0) return true;
                var chars = new char[length + 4];
                int n = _decoder.GetChars(data, 0, length, chars, 0);
                _buffer.Append(chars, 0, n);
                while (true)
                {
                    string all = _buffer.ToString();
                    int nl = all.IndexOf('\n');
                    if (nl < 0) break;
                    string line = all.Substring(0, nl).TrimEnd('\r');
                    _buffer.Remove(0, nl + 1);
                    if (line.Length == 0)
                    {
                        if (_data.Count > 0) { _onData(string.Join("\n", _data)); _data.Clear(); }
                        continue;
                    }

                    if (line[0] == ':' || !line.StartsWith("data:")) continue;
                    string value = line.Substring(5);
                    if (value.StartsWith(" ")) value = value.Substring(1);
                    _data.Add(value);
                }

                return true;
            }
        }

        readonly List<ChatMsg> _chatMsgs = new List<ChatMsg>();
        string _chatProject = "", _chatSession = "", _chatDraft = "", _chatToken;
        bool _chatBusy, _chatDirty;
        ChatApproval _chatApproval;
        UnityWebRequest _chatRequest;
        RectTransform _chatContent, _chatControls;
        ScrollRect _chatScroll;
        TMP_InputField _chatField;
        Button _chatSend;
        string _chatControlsSignature = "";

        // ---------------------------------------------------------------- dictation (Windows speech recognition)

        // What the microphone is doing, for the line above the input.
        string _voiceNote = "";
        bool _voiceNoteBad;
        Button _chatMic;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        UnityEngine.Windows.Speech.DictationRecognizer _dictation;
        string _voicePrefix = "", _voiceFinal = "";
#endif

        bool VoiceAvailable => true;

        // true while the microphone is open (the button is red)
        bool VoiceListening
        {
            get
            {
                if (_voiceRecording) return true;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                return _dictation != null && _dictation.Status == UnityEngine.Windows.Speech.SpeechSystemStatus.Running;
#else
                return false;
#endif
            }
        }

        // ---- Whisper: the microphone is recorded here and the speech recogniser that starts with the agent turns it into text.

        const string SttUrl = "http://127.0.0.1:53014";
        const int VoiceRate = 16000, VoiceMaxSeconds = 30;
        bool _voiceRecording, _voiceWorking, _voicePreviewBusy;
        string _voiceRecordPrefix = "";
        float _voiceStart, _voiceLastPreview, _voicePeak, _voiceLevel;
        int _voiceSession;
        float[] _voiceBuffer;
        UnityWebRequest _voicePreviewRequest;
        Image _voiceDot;
        TMP_Text _voiceTime;
        RectTransform _voiceMeter;

        // the field is read-only while the microphone writes into it
        void ChatLockField(bool locked)
        {
            if (_chatField != null) _chatField.readOnly = locked;
        }

        // Every frame while recording: the timer, the level bar, the automatic stop, and a rolling preview of the words so far.
        void VoiceTick()
        {
            if (!_voiceRecording) return;
            float elapsed = Time.unscaledTime - _voiceStart;
            int position = Microphone.GetPosition(null);
            if (_voiceClip != null && position >= 1024)
            {
                if (_voiceBuffer == null) _voiceBuffer = new float[1024];
                _voiceClip.GetData(_voiceBuffer, position - 1024);
                float sum = 0f, peak = 0f;
                for (int i = 0; i < _voiceBuffer.Length; i++)
                {
                    float v = Mathf.Abs(_voiceBuffer[i]);
                    sum += v * v;
                    if (v > peak) peak = v;
                }

                _voicePeak = Mathf.Max(_voicePeak, peak);
                _voiceLevel = Mathf.Lerp(_voiceLevel, Mathf.Clamp01(Mathf.Sqrt(sum / _voiceBuffer.Length) * 9f), 0.35f);
            }

            if (_voiceMeter != null) _voiceMeter.anchorMax = new Vector2(Mathf.Max(0.02f, _voiceLevel), 1f);
            if (_voiceTime != null) _voiceTime.text = "Запис " + (int)elapsed / 60 + ":" + ((int)elapsed % 60).ToString("00");
            if (_voiceDot != null) { var c = Bad; c.a = 0.35f + 0.65f * Mathf.PingPong(Time.unscaledTime * 1.6f, 1f); _voiceDot.color = c; }

            if (elapsed >= VoiceMaxSeconds - 0.6f) { StartCoroutine(VoiceFinish()); return; }
            if (!_voicePreviewBusy && _voicePeak > VoiceQuiet && elapsed > 2f && Time.unscaledTime - _voiceLastPreview > 2f)
                StartCoroutine(VoicePreview(_voiceSession));
        }

        // Below this the microphone heard only silence: nothing is sent, so the recogniser cannot invent words.
        const float VoiceQuiet = 0.05f;

        // The words so far, shown in the field while the recording goes on.
        IEnumerator VoicePreview(int session)
        {
            _voicePreviewBusy = true;
            var clip = _voiceClip;
            int position = Microphone.GetPosition(null);
            if (clip == null || position < clip.frequency) { _voicePreviewBusy = false; yield break; }
            var data = new float[position * clip.channels];
            clip.GetData(data, 0);
            byte[] wav = VoiceWav(data, clip.channels, clip.frequency);
            using (var request = SttRequest("POST", "/transcribe?lang=uk", wav))
            {
                request.timeout = 60;
                _voicePreviewRequest = request;
                yield return request.SendWebRequest();
                _voicePreviewRequest = null;
                if (_voiceRecording && session == _voiceSession && request.result == UnityWebRequest.Result.Success)
                {
                    string text = null;
                    try { text = ((string)JObject.Parse(request.downloadHandler.text)["text"] ?? "").Trim(); } catch { /* the final answer will say what went wrong */ }
                    if (!string.IsNullOrEmpty(text))
                    {
                        _chatDraft = _voiceRecordPrefix + text;
                        if (_chatField != null) { _chatField.text = _chatDraft; ChatCaretToEnd(_chatField); }
                    }
                }
            }

            _voiceLastPreview = Time.unscaledTime;
            _voicePreviewBusy = false;
        }

        // The microphone button: press to speak, press again to stop; the words then appear in the field after what was typed.
        void ChatToggleVoice()
        {
            if (_voiceRecording) { StartCoroutine(VoiceFinish()); return; }
            if (_voiceWorking || _chatBusy) return;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (_dictation != null) { VoiceStop(); return; }
#endif
            StartCoroutine(VoiceBegin());
        }

        UnityWebRequest SttRequest(string method, string path, byte[] body)
        {
            var request = new UnityWebRequest(SttUrl + path, method) { downloadHandler = new DownloadHandlerBuffer() };
            if (body != null)
            {
                request.uploadHandler = new UploadHandlerRaw(body);
                request.SetRequestHeader("Content-Type", "audio/wav");
            }

            string token = ChatToken();
            if (token.Length > 0) request.SetRequestHeader("Authorization", "Bearer " + token);
            return request;
        }

        IEnumerator VoiceBegin()
        {
            _voiceWorking = true;
            bool reachable;
            using (var health = SttRequest("GET", "/health", null))
            {
                health.timeout = 3;
                yield return health.SendWebRequest();
                reachable = health.result == UnityWebRequest.Result.Success;
            }

            _voiceWorking = false;
            if (!reachable)
            {
                // no recogniser beside the agent: the speech recognition of Windows, where it exists
                VoiceDictate();
                yield break;
            }

            if (Microphone.devices.Length == 0)
            {
                VoiceNote("Мікрофон не знайдено. Підключіть його й спробуйте ще раз.", true);
                yield break;
            }

            _voiceRecordPrefix = string.IsNullOrWhiteSpace(_chatDraft) ? "" : _chatDraft.TrimEnd() + " ";
            _voiceClip = Microphone.Start(null, false, VoiceMaxSeconds, VoiceRate);
            _voiceRecording = true;
            _voiceSession++;
            _voiceStart = _voiceLastPreview = Time.unscaledTime;
            _voicePeak = _voiceLevel = 0f;
            ChatLockField(true);
            VoiceNote("", false);   // the recording bar above the field shows that the microphone is on
        }

        AudioClip _voiceClip;

        IEnumerator VoiceFinish()
        {
            if (!_voiceRecording) yield break;
            _voiceRecording = false;
            _voiceWorking = true;
            ChatLockField(false);
            try { _voicePreviewRequest?.Abort(); } catch { /* it had already finished */ }   // the final text must not wait behind a preview
            int length = Mathf.Min(Microphone.GetPosition(null), _voiceClip != null ? _voiceClip.samples : 0);
            Microphone.End(null);
            if (_voiceClip == null || length < _voiceClip.frequency / 5)
            {
                _voiceWorking = false;
                VoiceNote("Нічого не записано. Спробуйте ще раз.", true);
                yield break;
            }

            var data = new float[length * _voiceClip.channels];
            _voiceClip.GetData(data, 0);
            float peak = 0f;
            for (int i = 0; i < data.Length; i++) peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            if (peak < VoiceQuiet)
            {
                _voiceWorking = false;
                VoiceNote("Не чути голосу. Перевірте мікрофон і говоріть ближче до нього.", true);
                yield break;
            }

            byte[] wav = VoiceWav(data, _voiceClip.channels, _voiceClip.frequency);
            VoiceNote("Розпізнаю…", false);
            string text = null, failure = null;
            using (var request = SttRequest("POST", "/transcribe?lang=uk", wav))
            {
                request.timeout = 180;   // the first time the model is loaded, which takes a while
                yield return request.SendWebRequest();
                if (request.result == UnityWebRequest.Result.Success)
                {
                    try { text = ((string)JObject.Parse(request.downloadHandler.text)["text"] ?? "").Trim(); }
                    catch { failure = "Розпізнавач відповів незрозуміло."; }
                }
                else if (request.responseCode == 0) failure = "Розпізнавач голосу не відповідає. Перезапустіть агента.";
                else if (request.responseCode == 401) failure = "Розпізнавач не прийняв токен. Перезапустіть агента.";
                else failure = "Не вдалося розпізнати: " + request.downloadHandler.text;
            }

            _voiceWorking = false;
            if (failure != null) { VoiceNote(failure, true); yield break; }
            if (string.IsNullOrEmpty(text)) { VoiceNote("Не вдалося розібрати слова. Говоріть чіткіше й ближче до мікрофона.", true); yield break; }
            _chatDraft = _voiceRecordPrefix + text;
            if (_chatField != null) { _chatField.text = _chatDraft; StartCoroutine(ChatFocusEnd(_chatField)); }
            VoiceNote("", false);
        }

        // Focuses the field with the cursor after the last letter, so Backspace erases what was just dictated.
        IEnumerator ChatFocusEnd(TMP_InputField field)
        {
            yield return null;
            yield return null;
            if (field == null || !field.gameObject.activeInHierarchy) yield break;
            EventSystem.current?.SetSelectedGameObject(field.gameObject);
            field.ActivateInputField();
            ChatCaretToEnd(field);
        }

        static void ChatCaretToEnd(TMP_InputField field)
        {
            int end = field.text.Length;
            field.caretPosition = end;
            field.selectionAnchorPosition = end;
            field.selectionFocusPosition = end;
        }

        // 16 kHz mono 16 bit WAV, the format the recogniser wants (other microphone rates are converted).
        static byte[] VoiceWav(float[] data, int channels, int rate)
        {
            int frames = data.Length / channels;
            int count = Mathf.Max(1, (int)((long)frames * VoiceRate / rate));
            var pcm = new short[count];
            for (int i = 0; i < count; i++)
            {
                float position = (float)i * rate / VoiceRate;
                int a = Mathf.Min((int)position, frames - 1), b = Mathf.Min(a + 1, frames - 1);
                float fraction = position - a;
                float sa = 0f, sb = 0f;
                for (int c = 0; c < channels; c++) { sa += data[a * channels + c]; sb += data[b * channels + c]; }
                float value = Mathf.Lerp(sa, sb, fraction) / channels;
                pcm[i] = (short)Mathf.Clamp(Mathf.RoundToInt(value * 32767f), short.MinValue, short.MaxValue);
            }

            using (var stream = new MemoryStream(44 + count * 2))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + count * 2);
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)1);
                writer.Write(VoiceRate);
                writer.Write(VoiceRate * 2);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(count * 2);
                foreach (short sample in pcm) writer.Write(sample);
                return stream.ToArray();
            }
        }

        // The speech recognition of Windows (Settings, Time and language, Speech): works only where Windows has it.
        void VoiceDictate()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (_dictation != null)
            {
                VoiceStop();
                return;
            }

            if (_chatBusy) return;
            try
            {
                _voicePrefix = string.IsNullOrWhiteSpace(_chatDraft) ? "" : _chatDraft.TrimEnd() + " ";
                _voiceFinal = "";
                var dictation = new UnityEngine.Windows.Speech.DictationRecognizer(UnityEngine.Windows.Speech.DictationTopicConstraint.Dictation)
                {
                    InitialSilenceTimeoutSeconds = 8f,
                    AutoSilenceTimeoutSeconds = 15f,
                };
                dictation.DictationHypothesis += text => VoiceShow(text);
                dictation.DictationResult += (text, confidence) => { _voiceFinal += text + " "; VoiceShow(""); };
                dictation.DictationError += (error, hresult) => VoiceFail("Голос не розпізнається: " + error);
                dictation.DictationComplete += cause =>
                {
                    if (cause == UnityEngine.Windows.Speech.DictationCompletionCause.TimeoutExceeded) VoiceNote("Не чути голосу. Натисніть мікрофон і говоріть.", true);
                    else if (cause != UnityEngine.Windows.Speech.DictationCompletionCause.Complete && cause != UnityEngine.Windows.Speech.DictationCompletionCause.Canceled)
                        VoiceNote("Розпізнавання зупинилось: " + cause + ". Перевірте мікрофон і «Онлайн-розпізнавання мовлення» у налаштуваннях Windows.", true);
                    VoiceDispose();
                };
                _dictation = dictation;
                dictation.Start();
                VoiceNote("Слухаю… говоріть.", false);
            }
            catch (Exception e)
            {
                VoiceFail(e.Message.Contains("not supported")
                    ? "Голос не працює: запустіть агента (він вмикає розпізнавач голосу) або ввімкніть розпізнавання мови в Windows."
                    : "Не вдалося увімкнути мікрофон: " + e.Message);
            }
#else
            VoiceNote("Голос не працює: запустіть агента на комп'ютері (він вмикає розпізнавач голосу).", true);
#endif
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        void VoiceShow(string hypothesis)
        {
            string text = (_voicePrefix + _voiceFinal + hypothesis).TrimEnd();
            _chatDraft = text;
            if (_chatField != null) { _chatField.text = text; ChatCaretToEnd(_chatField); }
        }

        void VoiceStop()
        {
            try { _dictation?.Stop(); } catch { /* already stopped */ }
            VoiceDispose();
        }

        void VoiceFail(string note)
        {
            VoiceNote(note, true);
            VoiceDispose();
        }

        void VoiceDispose()
        {
            var dictation = _dictation;
            _dictation = null;
            if (!_voiceNoteBad) _voiceNote = "";
            if (dictation != null)
            {
                try { dictation.Dispose(); } catch { /* the system may have closed it already */ }
            }

            _chatDirty = true;
        }
#endif

        void VoiceNote(string note, bool bad)
        {
            _voiceNote = note;
            _voiceNoteBad = bad;
            _chatDirty = true;
        }

        void VoiceStopSafe()
        {
            if (_voiceRecording) { _voiceRecording = false; Microphone.End(null); ChatLockField(false); _chatDirty = true; }
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (_dictation != null) VoiceStop();
#endif
        }

        // ---------------------------------------------------------------- the page

        void BuildChat()
        {
            Title("Чат");
            if (!_b.Ready)
            {
                Text(_leftBody, "Спочатку відкрийте проєкт.", 22f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 56f);
                ChatBuildScanStart();
                return;
            }

            if (_chatProject != _b.ProjectName && !_scanBusy)   // a scan that is being worked on brings its two messages along
            {
                // another apartment: a fresh conversation
                _chatProject = _b.ProjectName;
                _chatMsgs.Clear();
                _chatSession = PlayerPrefs.GetString("VRoomChatSession." + _chatProject, "");
                _chatApproval = null;
                _chatCloudSignature = "";
                _chatCloudAt = -100f;
            }

            ChatCloudLoad();
            Text(_leftBody, "Напишіть, що зробити з меблями у цій квартирі.", 18f, Muted, FontStyles.Normal, TextAlignmentOptions.Left, 28f);
            AiBuild();

            // the conversation: a scrolling list that takes the free height
            var scrollGo = new GameObject("Chat Scroll", typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(LayoutElement));
            scrollGo.transform.SetParent(_leftBody, false);
            var scrollImage = scrollGo.GetComponent<Image>();
            scrollImage.sprite = _round;
            scrollImage.type = Image.Type.Sliced;
            scrollImage.color = Bg;
            var element = scrollGo.GetComponent<LayoutElement>();
            element.flexibleHeight = 1f;
            element.minHeight = 240f;
            var viewport = MakeRect("Viewport", scrollGo.transform, Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -6f));
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = MakeRect("Content", viewport, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            content.pivot = new Vector2(0.5f, 1f);
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 10f;
            layout.padding = new RectOffset(6, 6, 6, 6);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _chatScroll = scrollGo.GetComponent<ScrollRect>();
            _chatScroll.viewport = viewport;
            _chatScroll.content = content;
            _chatScroll.horizontal = false;
            _chatScroll.movementType = ScrollRect.MovementType.Clamped;
            _chatScroll.scrollSensitivity = 40f;
            _chatContent = content;

            if (_chatMsgs.Count == 0)
                Text(content, "Наприклад: «постав ліжко біля вікна» або «вирівняй меблі»." + (ScanFiles ? " Скріпка завантажує скан кімнати з Polycam (GLB чи GLTF)." : ""), 18f, Muted, FontStyles.Normal, TextAlignmentOptions.Left);
            foreach (var m in _chatMsgs) ChatBuildBubble(m);

            // the question buttons and the permission asked by the agent
            _chatControls = Stack(_leftBody, "Chat Controls", 8f, new RectOffset(0, 0, 0, 0));
            _chatControlsSignature = "";
            ChatBuildControls();

            // the input row
            var row = Row(_leftBody, 64f, 10f);
            var rowLayout = row.GetComponent<HorizontalLayoutGroup>();
            rowLayout.childForceExpandWidth = false;    // the field takes what is left, the buttons keep their small size
            rowLayout.childForceExpandHeight = false;   // the buttons stay 64 high at the bottom while the field grows upwards
            rowLayout.childAlignment = TextAnchor.LowerLeft;
            _chatField = Field(row, "Повідомлення", _chatDraft, 64f, v => _chatDraft = v);
            ChatMakeFieldGrow(_chatField);
            _chatField.onSubmit.AddListener(_ => ChatSendDraft());
            ChatBuildClip(row);
            _chatMic = null;
            if (VoiceAvailable)
            {
                _chatMic = Btn(row, "", 64f, PanelHi, TextC, ChatToggleVoice, 15f);
                var mic = MakeRect("Icon", _chatMic.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-17f, -17f), new Vector2(17f, 17f));
                var micImage = mic.gameObject.AddComponent<Image>();
                micImage.sprite = Icon("mic");
                micImage.color = TextC;
                micImage.raycastTarget = false;
                var micElement = _chatMic.GetComponent<LayoutElement>();
                micElement.flexibleWidth = 0f;
                micElement.minWidth = 64f;
                micElement.preferredWidth = 64f;
                ChatPaintMic();
            }

            _chatField.GetComponent<LayoutElement>().flexibleWidth = 1f;
            _chatField.GetComponent<LayoutElement>().minWidth = 160f;
            // calmer type than the other fields: the message line is long, the send button is a small arrow
            _chatField.textComponent.fontSize = 18f;
            _chatField.pointSize = 18f;
            if (_chatField.placeholder is TMP_Text hint) { hint.fontSize = 18f; hint.fontStyle = FontStyles.Normal; }
            _chatSend = Btn(row, "", 64f, _chatBusy ? PanelHi : Accent, _chatBusy ? Bad : Color.white, () => { if (_chatBusy) ChatStop(); else ChatSendDraft(); }, 15f);
            var arrow = MakeRect("Icon", _chatSend.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-16f, -16f), new Vector2(16f, 16f));
            var arrowImage = arrow.gameObject.AddComponent<Image>();
            arrowImage.sprite = Icon("forward");
            arrowImage.color = Color.white;
            arrowImage.raycastTarget = false;
            arrow.gameObject.SetActive(!_chatBusy);
            _chatSend.GetComponentInChildren<TMP_Text>().text = _chatBusy ? "Стоп" : "";
            var sendElement = _chatSend.GetComponent<LayoutElement>();
            sendElement.flexibleWidth = 0f;
            sendElement.minWidth = 64f;
            sendElement.preferredWidth = 64f;
            _chatField.GetComponent<LayoutElement>().flexibleWidth = 1000f;
            _chatField.readOnly = _voiceRecording;
            _chatFitText = null;
            _chatDirty = true;
        }

        // ---- the message field: several lines, taller as the text grows (Enter sends, Shift+Enter starts a new line)

        const float ChatFieldPad = 20f, ChatFieldMin = 64f, ChatFieldMax = 260f;
        string _chatFitText;
        float _chatFitWidth;

        void ChatMakeFieldGrow(TMP_InputField field)
        {
            field.lineType = TMP_InputField.LineType.MultiLineSubmit;
            field.richText = false;
            foreach (var t in new TMP_Text[] { field.textComponent, field.placeholder as TMP_Text })
            {
                if (t == null) continue;
                t.textWrappingMode = TextWrappingModes.Normal;
                t.overflowMode = TextOverflowModes.Overflow;
                t.alignment = TextAlignmentOptions.TopLeft;
            }

            field.textViewport.offsetMin = new Vector2(16f, ChatFieldPad);
            field.textViewport.offsetMax = new Vector2(-16f, -ChatFieldPad);

            // The field is wired up after it is created, so TextMeshPro never made the layer that paints the selection:
            // switching it off and on makes it, and the selected words show highlighted.
            field.enabled = false;
            field.enabled = true;
        }

        // keeps the field exactly as tall as its text (not lower than the buttons, not taller than a part of the panel)
        void ChatFitField()
        {
            var field = _chatField;
            if (field == null || field.textViewport == null) return;
            float width = field.textViewport.rect.width;
            if (width < 20f || (field.text == _chatFitText && Mathf.Approximately(width, _chatFitWidth))) return;
            _chatFitText = field.text;
            _chatFitWidth = width;
            float textHeight = field.textComponent.GetPreferredValues(field.text + "i", width, 0f).y;
            float height = Mathf.Clamp(textHeight + ChatFieldPad * 2f, ChatFieldMin, ChatFieldMax);
            field.GetComponent<LayoutElement>().preferredHeight = height;
            var row = field.transform.parent != null ? field.transform.parent.GetComponent<LayoutElement>() : null;
            if (row != null) row.preferredHeight = height;
        }

        // the bar above the field while the microphone is on: a blinking dot, the time, the level of the voice
        void ChatBuildRecordingBar()
        {
            var row = Row(_chatControls, 36f, 12f);
            var layout = row.GetComponent<HorizontalLayoutGroup>();
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.MiddleLeft;

            var dot = new GameObject("Dot", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            dot.transform.SetParent(row, false);
            _voiceDot = dot.GetComponent<Image>();
            _voiceDot.sprite = _round;
            _voiceDot.type = Image.Type.Sliced;
            _voiceDot.color = Bad;
            _voiceDot.raycastTarget = false;
            var dotElement = dot.GetComponent<LayoutElement>();
            dotElement.minWidth = dotElement.preferredWidth = 18f;
            dotElement.minHeight = dotElement.preferredHeight = 18f;

            _voiceTime = Text(row, "Запис 0:00", 19f, Bad, FontStyles.Bold, TextAlignmentOptions.Left);
            var timeElement = _voiceTime.gameObject.AddComponent<LayoutElement>();
            timeElement.minWidth = timeElement.preferredWidth = 120f;

            var meter = new GameObject("Level", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            meter.transform.SetParent(row, false);
            var back = meter.GetComponent<Image>();
            back.sprite = _round;
            back.type = Image.Type.Sliced;
            back.color = PanelHi;
            back.raycastTarget = false;
            var meterElement = meter.GetComponent<LayoutElement>();
            meterElement.flexibleWidth = 1f;
            meterElement.minHeight = meterElement.preferredHeight = 12f;
            _voiceMeter = MakeRect("Fill", meter.transform, Vector2.zero, new Vector2(0.02f, 1f), Vector2.zero, Vector2.zero);
            var fill = _voiceMeter.gameObject.AddComponent<Image>();
            fill.sprite = _round;
            fill.type = Image.Type.Sliced;
            fill.color = Accent;
            fill.raycastTarget = false;

            Text(_chatControls, "Говоріть, а потім натисніть мікрофон ще раз. Слова з'являються в полі, їх можна буде виправити.", 16f, Muted, FontStyles.Normal, TextAlignmentOptions.Left);
        }

        void ChatBuildBubble(ChatMsg m)
        {
            var box = Stack(_chatContent, m.user ? "You" : "Agent", 4f, new RectOffset(14, 14, 10, 10));
            Fill(box, m.user ? AccentDim : PanelHi, true, false);
            Text(box, m.user ? "Ви" : "Агент", 15f, m.user ? Accent : Muted, FontStyles.Bold, TextAlignmentOptions.Left);
            m.toolsView = Text(box, "", 15f, Muted, FontStyles.Italic, TextAlignmentOptions.Left);
            m.textView = Text(box, "", 20f, TextC, FontStyles.Normal, TextAlignmentOptions.Left);
            ChatRefreshBubble(m);
        }

        void ChatRefreshBubble(ChatMsg m)
        {
            if (m.textView == null) return;
            // A local model needs half a minute for the first word: an empty bubble looks as if the chat hung.
            bool waiting = _chatBusy && !m.user && m.text.Length == 0 && m == _chatMsgs[_chatMsgs.Count - 1];
            m.textView.text = waiting ? _agentStarting ? "Запускаю агента…" : "Думаю…" : ChatFormat(m.text);
            m.textView.gameObject.SetActive(m.text.Length > 0 || m.user || waiting);
            m.toolsView.text = m.tools.Count > 0 ? "• " + string.Join("  • ", m.tools) : "";
            m.toolsView.gameObject.SetActive(m.tools.Count > 0);
        }

        // markdown bold only; "<" is made harmless so the model's text can never be read as a rich-text tag
        static string ChatFormat(string text)
        {
            string safe = (text ?? "").Replace("<", "‹");
            return Regex.Replace(safe, @"\*\*(.+?)\*\*", "<b>$1</b>");
        }

        bool ChatAsking()
        {
            if (_chatBusy || _scanBusy || _chatMsgs.Count == 0) return false;
            var last = _chatMsgs[_chatMsgs.Count - 1];
            // The question is the last thing said; a small model likes to add «Так» або «Ні» after it.
            return !last.user && Regex.IsMatch(last.text, @"\?[\s\W]*((так|ні|або|чи|yes|no|or)[\s\W]*)*$", RegexOptions.IgnoreCase);
        }

        // the microphone is red while it listens
        void ChatPaintMic()
        {
            if (_chatMic == null) return;
            bool on = VoiceListening;
            Tint(_chatMic, on ? Bad : PanelHi, on ? Color.white : TextC);
            var icon = _chatMic.transform.Find("Icon");
            if (icon != null) icon.GetComponent<Image>().color = on ? Color.white : TextC;
        }

        void ChatBuildControls()
        {
            if (_chatControls == null) return;
            ChatPaintMic();
            string signature = (_chatApproval != null ? "a" + _chatApproval.callId : "") + (ChatAsking() ? "q" + _chatMsgs.Count : "") + (_chatBusy ? "b" : "") + (_voiceRecording ? "r" : "") + "v" + _voiceNote;
            if (signature == _chatControlsSignature) return;
            _chatControlsSignature = signature;
            Clear(_chatControls);
            _voiceDot = null; _voiceTime = null; _voiceMeter = null;
            if (_voiceRecording) ChatBuildRecordingBar();
            if (_voiceNote.Length > 0) Text(_chatControls, _voiceNote, 17f, _voiceNoteBad ? Bad : Accent, FontStyles.Normal, TextAlignmentOptions.Left);
            if (_chatApproval != null)
            {
                Text(_chatControls, "Агент просить дозволу: " + _chatApproval.summary, 18f, TextC, FontStyles.Bold, TextAlignmentOptions.Left);
                var r = Row(_chatControls, 50f, 10f);
                Btn(r, "Дозволити", 50f, Accent, Color.white, () => StartCoroutine(ChatAnswer(true)), 19f);
                Btn(r, "Відмовити", 50f, PanelHi, Bad, () => StartCoroutine(ChatAnswer(false)), 19f);
            }
            else if (ChatAsking())
            {
                var r = Row(_chatControls, 50f, 10f);
                Btn(r, "Так", 50f, Accent, Color.white, () => ChatSend("Так"), 21f);
                Btn(r, "Ні", 50f, PanelHi, TextC, () => ChatSend("Ні"), 21f);
            }
        }

        // called from Update while the chat page is open: shows what the stream brought, without rebuilding the page
        void ChatTick()
        {
            AgentEnsureOnce();
            VoiceTick();
            ScanTick();
            FramePacer.ModelThinking = _chatBusy && !AiIsClaude;   // the model on this computer needs the video card more than the picture does
            if (_page != Page.Chat || _chatContent == null) return;
            AiTick();
            ChatFitField();
            if (!_chatDirty) return;
            _chatDirty = false;
            if (_chatMsgs.Count > 0) ChatRefreshBubble(_chatMsgs[_chatMsgs.Count - 1]);
            ChatBuildControls();
            if (_chatSend != null)
            {
                _chatSend.GetComponentInChildren<TMP_Text>().text = _chatBusy ? "Стоп" : "";
                var arrow = _chatSend.transform.Find("Icon");
                if (arrow != null) arrow.gameObject.SetActive(!_chatBusy);
                Tint(_chatSend, _chatBusy ? PanelHi : Accent, _chatBusy ? Bad : Color.white);
            }

            Canvas.ForceUpdateCanvases();
            if (_chatScroll != null) _chatScroll.verticalNormalizedPosition = 0f;
        }

        // ---------------------------------------------------------------- talking to the agent

        void ChatSendDraft()
        {
            string text = (_chatDraft ?? "").Trim();
            if (text.Length == 0 || _chatBusy) return;
            if (_scanBusy) { ShowToast("Зачекайте, поки скан обробиться."); return; }
            VoiceStopSafe();
            _voiceNote = "";
            _chatDraft = "";
            if (_chatField != null)
            {
                _chatField.text = "";
                StartCoroutine(FocusLater(_chatField));
            }

            string scan = ScanPathIn(text);
            if (scan != null) { ChatTakeScan(scan); return; }
            ChatSend(text);
        }

        void ChatSend(string text)
        {
            if (_chatBusy || _scanBusy || string.IsNullOrWhiteSpace(text) || !_b.Ready) return;
            _b.RemoteHear(text);
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var question = new ChatMsg { user = true, text = text, id = "v" + Guid.NewGuid().ToString("N").Substring(0, 12), createdAt = now };
            var reply = new ChatMsg { id = "v" + Guid.NewGuid().ToString("N").Substring(0, 12), createdAt = now + 1 };
            _chatMsgs.Add(question);
            _chatMsgs.Add(reply);
            if (_chatContent != null)
            {
                foreach (Transform child in _chatContent)
                    if (child.name == "Text") Destroy(child.gameObject);   // the hint shown while the chat was empty
                ChatBuildBubble(question);
                ChatBuildBubble(reply);
            }

            _chatBusy = true;
            _chatDirty = true;
            _chatAfterTool = false;
            StartCoroutine(ChatRun(text, reply));
        }

        string ChatToken()
        {
            // read every time: the agent may have been restarted with another token since the last message
            string env = Environment.GetEnvironmentVariable("OPEN_UNITY_TOKEN");
            if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
            string saved = (string)AgentConfig()?["env"]?["OPEN_UNITY_TOKEN"];   // the token the agent was started with
            if (!string.IsNullOrWhiteSpace(saved)) return saved.Trim();
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".open-unity", "token");
                if (File.Exists(path)) return File.ReadAllText(path).Trim();
            }
            catch { /* no token: the agent will refuse and the chat says so */ }

            return "";
        }

        UnityWebRequest ChatRequest(string method, string path, string body, bool stream, ChatSse sse)
        {
            var request = new UnityWebRequest(AgentUrl + path, method);
            request.downloadHandler = sse ?? (DownloadHandler)new DownloadHandlerBuffer();
            if (body != null)
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                request.SetRequestHeader("Content-Type", "application/json");
            }

            request.SetRequestHeader("Accept", stream ? "text/event-stream" : "application/json");
            string token = ChatToken();
            if (token.Length > 0) request.SetRequestHeader("Authorization", "Bearer " + token);
            return request;
        }

        IEnumerator ChatRun(string text, ChatMsg reply)
        {
            string project = _b.ProjectName;
            string failure = null;
            AgentLink.Announce();   // the furniture is moved in the VRoom this message came from
            yield return AgentEnsure();

            for (int attempt = 0; attempt < 2 && !_chatStopped; attempt++)
            {
                bool forgotten = false;
                // the agent session of this project: made once, remembered between runs
                if (string.IsNullOrEmpty(_chatSession))
                {
                    using (var create = ChatRequest("POST", "/v1/sessions", new JObject { ["title"] = project }.ToString(), false, null))
                    {
                        create.timeout = 10;
                        yield return create.SendWebRequest();
                        if (create.result == UnityWebRequest.Result.Success)
                        {
                            try { _chatSession = (string)JObject.Parse(create.downloadHandler.text)["id"]; PlayerPrefs.SetString("VRoomChatSession." + project, _chatSession); }
                            catch { failure = "Агент відповів незрозуміло."; }
                        }
                        else failure = ChatFailure(create);
                    }

                    if (_chatStopped) { failure = null; break; }   // stopped while the session was being made
                }

                if (failure == null)
                {
                    string body = new JObject { ["text"] = "[VRoom project: " + project + "]\n" + text }.ToString();
                    bool finished = false;
                    var sse = new ChatSse(json => { ChatOnEvent(reply, json, ref finished); _chatDirty = true; });
                    _chatRequest = ChatRequest("POST", "/v1/sessions/" + _chatSession + "/messages", body, true, sse);
                    _chatRequest.timeout = 0;
                    yield return _chatRequest.SendWebRequest();
                    if (_chatRequest.result != UnityWebRequest.Result.Success && !_chatStopped)
                    {
                        // the agent forgot this session (a new data folder): the message is sent once more in a fresh one
                        if (_chatRequest.responseCode == 404) { _chatSession = ""; PlayerPrefs.DeleteKey("VRoomChatSession." + project); forgotten = attempt == 0; }
                        if (!forgotten) failure = ChatFailure(_chatRequest);
                    }

                    _chatRequest.Dispose();
                    _chatRequest = null;
                }

                if (!forgotten) break;
            }

            if (failure != null) reply.text += (reply.text.Length > 0 ? "\n" : "") + failure;
            if (_chatStopped) reply.text += (reply.text.Length > 0 ? "\n" : "") + "Зупинено.";
            _chatStopped = false;
            _chatBusy = false;
            _chatApproval = null;
            _chatDirty = true;
            int at = _chatMsgs.IndexOf(reply);
            if (at > 0) ChatCloudSave(_chatMsgs[at - 1], reply);
        }

        // ---------------------------------------------------------------- the same conversation on the site and on the phone

        string _chatCloudId, _chatCloudFor, _chatCloudSignature = "";
        bool _chatCloudBusy;
        int _chatCloudSaving;
        float _chatCloudAt = -100f;

        static JArray ChatBlocks(ChatMsg m)
        {
            var blocks = new JArray();
            for (int i = 0; i < m.tools.Count; i++)
                blocks.Add(new JObject { ["kind"] = "tool", ["id"] = m.id + "t" + i, ["tool"] = m.tools[i], ["target"] = "", ["status"] = "done", ["lines"] = new JArray() });
            if (m.user || m.text.Length > 0) blocks.Add(new JObject { ["kind"] = "text", ["text"] = m.text });
            return blocks;
        }

        static ChatMsg ChatFromCloud(JObject data)
        {
            var m = new ChatMsg { user = (string)data["role"] == "user", id = (string)data["id"] ?? "", createdAt = data["createdAt"] != null && data["createdAt"].Type == JTokenType.Integer ? (long)data["createdAt"] : 0 };
            var text = new StringBuilder();
            foreach (var block in (data["blocks"] as JArray) ?? new JArray())
            {
                if ((string)block["kind"] == "tool")
                {
                    string target = (string)block["target"];
                    m.tools.Add((string)block["tool"] + (string.IsNullOrEmpty(target) ? "" : "(" + target + ")"));
                }
                else text.Append((string)block["text"]);
            }

            m.text = text.ToString();
            return m;
        }

        // both messages of a turn are stored when the reply is over
        async void ChatCloudSave(ChatMsg question, ChatMsg reply)
        {
            if (!VroomCloud.Ready || _b == null || !_b.Ready) return;
            string vroomId = _b.ProjectId;
            _chatCloudSaving++;
            try
            {
                if (string.IsNullOrEmpty(_chatCloudId) || _chatCloudFor != vroomId)
                {
                    _chatCloudId = await VroomCloud.ChatProjectIdAsync(vroomId);
                    _chatCloudFor = vroomId;
                }

                if (string.IsNullOrEmpty(_chatCloudId)) return;   // this apartment has no project on the OpenUnity site (yet)
                await VroomCloud.ChatSaveAsync(_chatCloudId, question.id, "user", ChatBlocks(question), question.createdAt);
                await VroomCloud.ChatSaveAsync(_chatCloudId, reply.id, "assistant", ChatBlocks(reply), reply.createdAt);
                _chatCloudSignature = _chatMsgs.Count + ":" + reply.id;
            }
            catch (Exception e)
            {
                Debug.LogWarning("VRoom chat: the conversation was not saved to the account: " + e.Message);
            }
            finally
            {
                _chatCloudSaving--;
            }
        }

        // opens the page: shows what was written here, on the site or on the phone before
        async void ChatCloudLoad()
        {
            if (_chatCloudBusy || _chatBusy || _scanBusy || _chatCloudSaving > 0 || !VroomCloud.Ready || _b == null || !_b.Ready) return;
            if (Time.unscaledTime - _chatCloudAt < 4f) return;
            _chatCloudAt = Time.unscaledTime;
            string vroomId = _b.ProjectId, project = _b.ProjectName;
            if (string.IsNullOrEmpty(vroomId)) return;
            _chatCloudBusy = true;
            try
            {
                if (string.IsNullOrEmpty(_chatCloudId) || _chatCloudFor != vroomId)
                {
                    _chatCloudId = await VroomCloud.ChatProjectIdAsync(vroomId);
                    _chatCloudFor = vroomId;
                }

                if (string.IsNullOrEmpty(_chatCloudId)) return;
                var docs = await VroomCloud.ChatLoadAsync(_chatCloudId);
                if (this == null || _chatBusy || _scanBusy || _chatCloudSaving > 0 || _chatProject != project) return;
                var loaded = new List<ChatMsg>();
                foreach (var doc in docs) loaded.Add(ChatFromCloud(doc));
                string signature = loaded.Count + ":" + (loaded.Count > 0 ? loaded[loaded.Count - 1].id : "");
                if (signature == _chatCloudSignature) return;
                _chatCloudSignature = signature;
                _chatMsgs.Clear();
                _chatMsgs.AddRange(loaded);
                if (_page == Page.Chat) BuildLeft();
            }
            catch (Exception e)
            {
                Debug.LogWarning("VRoom chat: the saved conversation was not loaded: " + e.Message);
            }
            finally
            {
                _chatCloudBusy = false;
            }
        }

        bool _chatStopped;

        string ChatFailure(UnityWebRequest request)
        {
            if (request.responseCode == 401) return "Агент не прийняв токен. Запустіть ярлик «OpenUnity + VRoom» (він задає токен) або перевірте файл .open-unity/token.";
            if (request.responseCode == 0 && AgentFolder() == null) return "Агент openUnity на цьому комп'ютері ще не встановлений або жодного разу не запускався, тому чат не може відповісти. Встановіть агента та запустіть його один раз — далі VRoom вмикатиме його сам.";
            if (request.responseCode == 0 && AgentGone()) return "Агент openUnity не запустився. Перевірте, що на комп'ютері встановлено Node.js, і надішліть повідомлення ще раз.";
            if (request.responseCode == 0) return "Агент не відповідає на " + AgentUrl + ". Надішліть повідомлення ще раз або запустіть ярлик «OpenUnity + VRoom».";
            if (request.responseCode < 300) return "Зв'язок з агентом обірвався. Надішліть повідомлення ще раз.";   // the answer had begun, then the agent was closed
            return "Агент відповів помилкою " + request.responseCode + ".";
        }

        bool _chatAfterTool;

        void ChatOnEvent(ChatMsg reply, string json, ref bool finished)
        {
            JObject e;
            try { e = JObject.Parse(json); }
            catch { return; }

            switch ((string)e["type"])
            {
                case "text":
                    if (_chatAfterTool && reply.text.Length > 0 && !reply.text.EndsWith("\n")) reply.text += "\n";   // what is said after an action is a new line
                    _chatAfterTool = false;
                    reply.text += (string)e["delta"];
                    break;
                case "tool_call":
                    _chatAfterTool = true;
                    reply.tools.Add(ChatToolName((string)e["tool"]));
                    break;
                case "tool_result":
                    if ((bool?)e["isError"] == true) reply.tools.Add("помилка");
                    break;
                case "approval_request":
                    _chatApproval = new ChatApproval { callId = (string)e["callId"], summary = (string)e["summary"] };
                    break;
                case "error":
                    reply.text += (reply.text.Length > 0 ? "\n" : "") + (string)e["message"];
                    break;
                case "done":
                    finished = true;
                    if ((string)e["stopReason"] == "max_steps") reply.text += "\n\nЯ зупинився після багатьох кроків. Підкажіть, як продовжити.";
                    break;
            }
        }

        static string ChatToolName(string tool)
        {
            switch (tool)
            {
                case "vroom.furniture.place": return "ставлю меблі";
                case "vroom.furniture.move": return "переміщую";
                case "vroom.furniture.remove": return "видаляю";
                case "vroom.furniture.tidy": return "вирівнюю";
                case "vroom.catalog.list": return "дивлюся каталог";
                case "vroom.furniture.list": return "дивлюся меблі";
                case "vroom.furniture.rotate": return "повертаю";
                default: return tool;
            }
        }

        IEnumerator ChatAnswer(bool approved)
        {
            var approval = _chatApproval;
            if (approval == null || string.IsNullOrEmpty(_chatSession)) yield break;
            _chatApproval = null;
            _chatDirty = true;
            var body = new JObject { ["callId"] = approval.callId, ["approved"] = approved };
            if (!approved) body["reason"] = "Refused by the user.";
            using (var request = ChatRequest("POST", "/v1/sessions/" + _chatSession + "/approvals", body.ToString(), false, null))
            {
                request.timeout = 10;
                yield return request.SendWebRequest();
            }
        }

        void ChatStop()
        {
            if (!_chatBusy) return;
            _chatStopped = true;
            if (!string.IsNullOrEmpty(_chatSession)) StartCoroutine(ChatCancel(_chatSession));
            if (_chatRequest != null) _chatRequest.Abort();
        }

        IEnumerator ChatCancel(string session)
        {
            using (var request = ChatRequest("POST", "/v1/sessions/" + session + "/cancel", null, false, null))
            {
                request.timeout = 10;
                yield return request.SendWebRequest();
            }
        }
    }
}
