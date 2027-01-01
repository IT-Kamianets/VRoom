using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    // A file in the chat: the paper clip opens a 3D scan of a room (Polycam: GLB or GLTF), and VRoom makes a project with the geometry of that
    // room: its outline, doors, windows, radiators and lamps. The photos and the furniture of the scan are left out; where the catalog has a
    // similar model, that one is put in. It works here, on this computer, without the agent: nothing of the scan is sent anywhere.
    public partial class EditorShell
    {
        bool _scanBusy, _scanChoosing;
        volatile string _scanStep = "";   // what is being done now; the work goes on beside the main thread
        ChatMsg _scanReply;

        static bool ScanFiles => Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor;

        // the button next to the microphone
        void ChatBuildClip(Transform row)
        {
            if (!ScanFiles) return;
            var clip = Btn(row, "", 64f, PanelHi, TextC, ChatPickFile, 15f);
            var icon = MakeRect("Icon", clip.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-17f, -17f), new Vector2(17f, 17f));
            var image = icon.gameObject.AddComponent<Image>();
            image.sprite = Icon("clip");
            image.color = TextC;
            image.raycastTarget = false;
            var element = clip.GetComponent<LayoutElement>();
            element.flexibleWidth = 0f;
            element.minWidth = 64f;
            element.preferredWidth = 64f;
            Tip(clip, "Завантажити скан кімнати (Polycam): файл GLB або GLTF.");
        }

        // the chat without an open project: a scan makes one
        void ChatBuildScanStart()
        {
            if (!ScanFiles) return;
            Text(_leftBody, "Або завантажте 3D-скан кімнати з Polycam (GLB чи GLTF): VRoom збудує з нього проєкт.", 18f, Muted, FontStyles.Normal, TextAlignmentOptions.Left);
            if (_scanBusy) { _scanStartNote = Text(_leftBody, _scanStep, 20f, TextC, FontStyles.Normal, TextAlignmentOptions.Left); return; }
            Btn(_leftBody, "Завантажити скан кімнати", 60f, Accent, Color.white, ChatPickFile, 20f);
            if (_scanFailure.Length > 0) Text(_leftBody, _scanFailure, 18f, Bad, FontStyles.Normal, TextAlignmentOptions.Left);
        }

        TMP_Text _scanStartNote;
        string _scanFailure = "";

        async void ChatPickFile()
        {
            if (_scanBusy || _scanChoosing) return;
            if (_chatBusy) { ShowToast("Зачекайте, поки агент відповість."); return; }
            _scanChoosing = true;
            string path;
            try { path = await FileDialog.OpenAsync("Оберіть скан кімнати", "3D-скан кімнати (*.glb; *.gltf)", "*.glb;*.gltf"); }
            catch (Exception e) { Debug.LogWarning("VRoom chat: the file window did not open: " + e.Message); ShowToast("Вікно вибору файлу не відкрилося."); return; }
            finally { _scanChoosing = false; }
            if (this != null && path != null) ChatTakeScan(path);
        }

        /// <summary>A message that is only the path of a scan (dragged or pasted) is a file, not a question to the agent.</summary>
        static string ScanPathIn(string text)
        {
            if (!ScanFiles) return null;
            string path = (text ?? "").Trim().Trim('"', '\'', '@').Trim('"');
            if (!Regex.IsMatch(path, @"^([a-zA-Z]:[\\/]|\\\\)") || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            if (ScanFile.IsScanName(path)) return path;
            // a folder with the scan in it
            try { return Directory.Exists(path) ? Directory.GetFiles(path).Where(ScanFile.IsScanName).OrderByDescending(f => f.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)).FirstOrDefault() : null; }
            catch (Exception) { return null; }
        }

        static ChatMsg ScanMessage(bool user, string text, long at) => new ChatMsg { user = user, text = text, id = "v" + Guid.NewGuid().ToString("N").Substring(0, 12), createdAt = at };

        /// <summary>Makes a project of a scanned room and opens it; the chat tells how it goes.</summary>
        public async void ChatTakeScan(string path)
        {
            if (_scanBusy || _chatBusy || _b == null) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var question = ScanMessage(true, "Скан кімнати: " + Path.GetFileName(path), now);
            var reply = ScanMessage(false, "", now + 1);
            _scanBusy = true;
            _scanFailure = "";
            _scanReply = reply;
            _scanStep = "Відкриваю скан…";
            _chatMsgs.Add(question);
            _chatMsgs.Add(reply);
            if (_page == Page.Chat) BuildLeft();
            try
            {
                var file = await Task.Run(() => ScanFile.Read(path));
                if (this == null) return;
                var pictures = new RoomScan.Picture[file.Images.Count];
                for (int i = 0; i < pictures.Length; i++)
                {
                    pictures[i] = ScanPicture(file.Images[i]);
                    file.Images[i] = null;
                    await Task.Yield();   // a frame for the screen between two large pictures
                    if (this == null) return;
                }

                var scan = new RoomScan(file, pictures) { Progress = step => _scanStep = step };
                await Task.Run(scan.Run);
                if (this == null) return;
                string project = _b.CreateProjectFromScan(ScanTitle(path), scan);

                // the conversation goes on in the new project
                _chatMsgs.Clear();
                _chatMsgs.Add(question);
                _chatMsgs.Add(reply);
                _chatProject = _b.ProjectName;
                _chatSession = PlayerPrefs.GetString("VRoomChatSession." + _chatProject, "");
                _chatApproval = null;
                _chatCloudSignature = "";
                _chatCloudId = null;
                _chatCloudAt = Time.unscaledTime;   // what the account has for this project (nothing yet) must not replace these two messages
                _b.Reframe();
                _scanStep = "Шукаю схожі меблі в Assetra…";
                if (_page == Page.Chat) BuildLeft();
                ApartmentWallBuilder.ScanFurniture furniture;
                try { furniture = await _b.FurnishFromScan(scan); }
                catch (Exception e) { Debug.LogException(e); furniture = new ApartmentWallBuilder.ScanFurniture { Offline = true }; }   // the room itself is ready
                if (this == null) return;
                reply.text = ScanReport(scan, project, furniture);
                if (_b.ProjectName == project) ChatCloudSave(question, reply);
            }
            catch (Exception e)
            {
                if (!(e is ScanException)) Debug.LogException(e);
                reply.text = _scanFailure = e is ScanException ? e.Message : e is OutOfMemoryException ? "Скан завеликий: забракло пам'яті. Експортуйте його з меншою деталізацією." : "Скан не вдалося обробити: " + e.Message;
            }
            finally
            {
                _scanBusy = false;
                _scanReply = null;
                _scanStep = "";
                _chatDirty = true;
                if (this != null)
                {
                    if (!_b.Ready) _chatMsgs.Clear();   // there is no conversation without a project: the page shows the failure itself
                    if (_page == Page.Chat) BuildLeft();
                    _ = Resources.UnloadUnusedAssets();   // the large pictures of the scan
                }
            }
        }

        static RoomScan.Picture ScanPicture(byte[] image)
        {
            if (image == null) return null;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!texture.LoadImage(image)) throw new ScanException("Картинку скана не вдалося відкрити: потрібні JPEG або PNG.");
                return new RoomScan.Picture { w = texture.width, h = texture.height, px = texture.GetPixels32() };
            }
            finally { Destroy(texture); }
        }

        // "05_08_2026.glb" is a date, other names are words
        static string ScanTitle(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path).Trim();
            name = Regex.IsMatch(name, @"^[\d_\-. ]+$") ? Regex.Replace(name, @"[_\- ]+", ".") : Regex.Replace(name, @"[_ ]+", " ");
            name = name.Trim('.', ' ');
            if (name.Length > 40) name = name.Substring(0, 40).Trim();
            return name.Length == 0 ? "Кімната зі скана" : "Кімната " + name;
        }

        static string ScanReport(RoomScan scan, string project, ApartmentWallBuilder.ScanFurniture furniture)
        {
            string N(float f) => ApartmentWallBuilder.ScanMetres(f);
            string Each(System.Collections.Generic.IEnumerable<string> names, string between) => string.Join(between, names.GroupBy(n => n).Select(g => g.Key + (g.Count() > 1 ? " (" + g.Count() + ")" : "")));
            string Titles(System.Collections.Generic.List<string> names) => Each(names.Select(n => "«" + n + "»"), ", ");
            string Door(Color c) => ApartmentWallBuilder.DoorLike(c) switch { "classic" => "світлі", "modern" => "сірі", "scandi" => "світле дерево", _ => "темні" };
            float area = 0f;
            Vector2 lo = scan.Walls[0].a, hi = lo;
            foreach (var w in scan.Walls)
            {
                area += (w.a.x * w.b.y - w.b.x * w.a.y) * 0.5f;
                lo = Vector2.Min(lo, w.a);
                hi = Vector2.Max(hi, w.a);
            }

            var text = new System.Text.StringBuilder("Готово: проєкт **«" + project + "»** відкрито. Зі скана взято тільки геометрію, без фото і відсканованих меблів.\n");
            text.Append("Кімната всередині " + N(Mathf.Max(hi.x - lo.x, hi.y - lo.y)) + " × " + N(Mathf.Min(hi.x - lo.x, hi.y - lo.y)) + " м (" + N(area) + " м²), висота " + N(scan.Height) + " м.");
            foreach (var o in scan.Openings.OrderBy(o => o.window))
                text.Append(o.window
                    ? "\nВікно: ширина " + N(o.to - o.from) + " м, висота " + N(o.top - o.bottom) + " м, від підлоги " + N(o.bottom) + " м."
                    : "\nДвері: ширина " + N(o.to - o.from) + " м, висота " + N(o.top - o.bottom) + " м, " + (o.open ? "на скані відчинені." : Door(o.color) + (o.bottom > 0.05f ? ", на скані перед ними сходинка " + N(o.bottom) + " м" : "") + (o.inward ? ", відчиняються в кімнату." : ", відчиняються назовні.")));
            if (!scan.Openings.Exists(o => !o.window)) text.Append("\nДверей на скані не видно: додайте їх на 2D-плані.");
            if (!scan.Openings.Exists(o => o.window)) text.Append("\nВікон на скані не видно: додайте їх на 2D-плані.");
            if (scan.Columns.Count > 0) text.Append("\nКолони: " + scan.Columns.Count + " (" + string.Join("; ", scan.Columns.Select(c => N(c.hi.x - c.lo.x) + " × " + N(c.hi.y - c.lo.y))) + " м).");
            text.Append(scan.Radiators.Count > 0 ? "\nБатареї зі скана: " + scan.Radiators.Count + " (ширина " + string.Join(", ", scan.Radiators.Select(r => N(r.to - r.from))) + " м)." : "\nБатарей на скані не видно: VRoom ставить їх під вікнами.");
            text.Append(scan.Lamps.Count > 0 ? "\nСвітильники зі скана: " + scan.Lamps.Count + "." : "\nСвітильників на скані не видно: VRoom ставить один посередині кімнати.");
            text.Append(" Їх видно на сторінці «Інфраструктура».");
            if (furniture.Offline) text.Append("\nКаталог Assetra не відкрився, тому меблів немає: поставте їх самі.");
            else
            {
                if (furniture.Placed.Count > 0) text.Append("\nСхожі меблі з Assetra: " + Titles(furniture.Placed) + ".");
                if (furniture.NoRoom.Count > 0) text.Append("\nНе вмістилися на своє місце: " + Titles(furniture.NoRoom) + ".");
                if (furniture.Absent.Count > 0) text.Append("\nСхожої моделі в Assetra немає, місце порожнє: " + Each(furniture.Absent, "; ") + ".");
            }

            return text.ToString();
        }

        // every frame while a scan is worked on
        void ScanTick()
        {
            if (!_scanBusy || _scanStep.Length == 0) return;
            if (_scanStartNote != null && _scanStartNote.text != _scanStep) _scanStartNote.text = _scanStep;
            if (_scanReply?.textView == null || _scanReply.textView.text == _scanStep) return;
            _scanReply.textView.text = _scanStep;
            _scanReply.textView.gameObject.SetActive(true);
        }

        /// <summary>The window of Windows for choosing a file.</summary>
        static class FileDialog
        {
            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            sealed class Request
            {
                public int size;
                public IntPtr owner, instance;
                public string filter, customFilter;
                public int maxCustomFilter, filterIndex;
                public IntPtr file;
                public int maxFile;
                public string fileTitle;
                public int maxFileTitle;
                public string folder, title;
                public int flags;
                public short fileOffset, fileExtension;
                public string extension;
                public IntPtr data, hook;
                public string template;
                public IntPtr reserved;
                public int reserved2, flagsEx;
            }

            [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetOpenFileNameW([In, Out] Request request);
            [DllImport("comdlg32.dll")] static extern int CommDlgExtendedError();
            [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();

            /// <summary>The chosen file, or null when the window was closed. VRoom goes on drawing meanwhile.</summary>
            public static Task<string> OpenAsync(string title, string kind, string pattern)
            {
#if UNITY_EDITOR
                // the window of Windows changes the current folder while it is open, and the Unity Editor stops with an error when it sees that
                string chosen = UnityEditor.EditorUtility.OpenFilePanelWithFilters(title, "", new[] { kind, pattern.Replace("*.", "").Replace(";", ",") });
                return Task.FromResult(string.IsNullOrEmpty(chosen) ? null : chosen);
#else
                var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                var owner = GetActiveWindow();
                var thread = new Thread(() =>
                {
                    const int Long = 4096;
                    var buffer = Marshal.AllocHGlobal(Long * 2);
                    try
                    {
                        Marshal.WriteInt16(buffer, 0);
                        const int Explorer = 0x80000, FileMustExist = 0x1000, PathMustExist = 0x800, NoChangeDir = 0x8, HideReadOnly = 0x4;
                        var request = new Request
                        {
                            owner = owner, filter = kind + "\0" + pattern + "\0\0", filterIndex = 1, file = buffer, maxFile = Long, title = title,
                            flags = Explorer | FileMustExist | PathMustExist | NoChangeDir | HideReadOnly,
                        };
                        request.size = Marshal.SizeOf(request);
                        if (GetOpenFileNameW(request)) done.SetResult(Marshal.PtrToStringUni(buffer));
                        else
                        {
                            int error = CommDlgExtendedError();   // 0: the person closed the window
                            if (error == 0) done.SetResult(null); else done.SetException(new Exception("comdlg32 0x" + error.ToString("X")));
                        }
                    }
                    catch (Exception e) { done.TrySetException(e); }
                    finally { Marshal.FreeHGlobal(buffer); }
                }) { IsBackground = true };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                return done.Task;
#endif
            }
        }
    }
}
