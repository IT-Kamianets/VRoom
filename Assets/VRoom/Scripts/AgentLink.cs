using System;
using System.Collections;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The door through which the openUnity agent arranges furniture in the built program. In the Unity Editor the agent reaches the
    /// game through the Editor; the installed VRoom has no Editor, so it listens on this computer itself (127.0.0.1, nobody from the
    /// network gets in) and takes the same few commands: place, move, remove and tidy furniture, open a project, tell what stands where.
    /// The address and a key that changes on every start are written to ~/.open-unity/vroom-app.json, where only this user's programs read them.
    /// </summary>
    public class AgentLink : MonoBehaviour
    {
        const float Patience = 45f;   // seconds a command may take: the model of the furniture is downloaded first
        const int LongestCommand = 64 * 1024;

        static AgentLink _instance;

        static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".open-unity");
        static string AddressFile => Path.Combine(Folder, "vroom-app.json");

        sealed class Ask
        {
            public JObject Command;
            public HttpListenerContext Context;
        }

        readonly ConcurrentQueue<Ask> _asks = new ConcurrentQueue<Ask>();
        HttpListener _listener;
        string _key = "";
        int _port;
        bool _working;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Begin()
        {
            _instance = null;
            if (Listens && Directory.Exists(Folder)) Open();   // no such folder: the agent has never run on this computer
        }

        // The Editor has its own way in, and there is no agent on a headset or a phone.
        static bool Listens => !Application.isEditor && !Application.isMobilePlatform;

        /// <summary>The next commands of the agent are for this VRoom: called when a message is sent from its chat.</summary>
        public static void Announce()
        {
            if (Listens)
            {
                if (_instance == null) Open();
                else if (_instance._listener == null) _instance.Listen();   // no port was free at the start
                else _instance.WriteAddress();
                return;
            }

            if (!Application.isEditor) return;
            try
            {
                // The installed VRoom may be open next to the Editor: the message came from here, so the Editor goes first.
                if (!File.Exists(AddressFile)) return;
                var address = JObject.Parse(File.ReadAllText(AddressFile));
                address["editor"] = true;
                Replace(address);
            }
            catch (Exception e)
            {
                Debug.LogWarning("VRoom: the address for the agent was not changed: " + e.Message);
            }
        }

        static void Open()
        {
            var go = new GameObject("AgentLink");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<AgentLink>();
            _instance.Listen();
        }

        void Listen()
        {
            var secret = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(secret);
            _key = BitConverter.ToString(secret).Replace("-", "").ToLowerInvariant();

            for (int attempt = 0; attempt < 5 && _listener == null; attempt++)
            {
                try
                {
                    int port = FreePort();
                    var listener = new HttpListener();
                    listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
                    listener.Start();
                    _port = port;
                    _listener = listener;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("VRoom: the agent has no way in yet: " + e.Message);   // the port was taken in between: another one
                }
            }

            if (_listener == null) return;
            new Thread(Accept) { IsBackground = true, Name = "AgentLink" }.Start(_listener);
            WriteAddress();
        }

        static int FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        void WriteAddress()
        {
            if (_listener == null) return;
            try
            {
                Directory.CreateDirectory(Folder);
                Replace(new JObject
                {
                    ["port"] = _port,
                    ["key"] = _key,
                    ["pid"] = System.Diagnostics.Process.GetCurrentProcess().Id,
                });
            }
            catch (Exception e)
            {
                Debug.LogWarning("VRoom: the address for the agent was not written: " + e.Message);
            }
        }

        // Written next to the file first and swapped in: the agent may read it at this very moment and must never see half of it.
        static void Replace(JObject address)
        {
            string fresh = AddressFile + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".new";
            try
            {
                File.WriteAllText(fresh, address.ToString());
                if (File.Exists(AddressFile)) File.Replace(fresh, AddressFile, null);
                else File.Move(fresh, AddressFile);
            }
            finally
            {
                File.Delete(fresh);   // still there only when the swap failed; the key must not stay behind
            }
        }

        // ---------------------------------------------------------------- listening (not on the main thread)

        void Accept(object state)
        {
            var listener = (HttpListener)state;
            while (true)
            {
                HttpListenerContext context;
                try { context = listener.GetContext(); }
                catch { return; }   // closed together with VRoom
                ThreadPool.QueueUserWorkItem(_ => Receive(context));
            }
        }

        void Receive(HttpListenerContext context)
        {
            try
            {
                var request = context.Request;
                if (request.Headers["Authorization"] != "Bearer " + _key) { Answer(context, 401, "error: The key is wrong."); return; }
                string path = request.Url.AbsolutePath;
                // answered at once, even while the picture stands still: this is how the agent sees that VRoom is open
                if (request.HttpMethod == "GET" && path == "/hello") { Answer(context, 200, "vroom"); return; }
                if (request.HttpMethod != "POST" || path != "/command") { Answer(context, 404, "error: There is no such command."); return; }
                if (request.ContentLength64 <= 0 || request.ContentLength64 > LongestCommand) { Answer(context, 413, "error: The command is empty or too long."); return; }

                using (var reader = new StreamReader(request.InputStream, Encoding.UTF8))
                    _asks.Enqueue(new Ask { Command = JObject.Parse(reader.ReadToEnd()), Context = context });
            }
            catch (Exception e)
            {
                Answer(context, 400, "error: " + e.Message);
            }
        }

        static void Answer(HttpListenerContext context, int code, string text)
        {
            try
            {
                var bytes = Encoding.UTF8.GetBytes(text ?? "");
                context.Response.StatusCode = code;
                context.Response.ContentType = "text/plain; charset=utf-8";
                context.Response.ContentLength64 = bytes.Length;
                context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                context.Response.Close();
            }
            catch
            {
                // the agent did not wait for the answer (the person pressed "Стоп")
            }
        }

        // ---------------------------------------------------------------- doing (on the main thread, one command after another)

        void Update()
        {
            if (!_working && _asks.TryDequeue(out var ask)) StartCoroutine(Do(ask));
        }

        IEnumerator Do(Ask ask)
        {
            _working = true;
            var b = FindAnyObjectByType<ApartmentWallBuilder>();
            string answer;
            if (b == null) answer = "error: У VRoom не відкрито жодного проєкту. Відкрийте проєкт і повторіть.";
            else
            {
                try { answer = Command(b, ask.Command); }
                catch (Exception e) { answer = "error: " + e.Message; }

                if (answer == null)
                {
                    float until = Time.realtimeSinceStartup + Patience;
                    while (b != null && b.RemoteStatus == "working" && Time.realtimeSinceStartup < until) yield return null;
                    if (b != null) b.RemoteCancel();   // too long: it must neither come true later nor answer for the next command
                    answer = b == null ? "error: Проєкт закрили, поки виконувалася команда." : b.RemoteStatus;
                }

                bool changes = (string)ask.Command["command"] is "place" or "move" or "remove" or "tidy";
                if (changes && b != null && b.SaveFailed && answer.StartsWith("ok:", StringComparison.Ordinal))
                    answer += " Увага: записати проєкт на диск не вдалося, тому після закриття VRoom ця зміна зникне. Скажіть це користувачеві й порадьте перевірити вільне місце на диску.";
            }

            Answer(ask.Context, 200, answer);
            _working = false;
        }

        // Gives the answer, or null when it will be in RemoteStatus (some commands download something first).
        static string Command(ApartmentWallBuilder b, JObject c)
        {
            string Words(string name) => (string)c[name] ?? "";
            float Number(string name) => (float?)c[name] ?? 0f;

            switch (Words("command"))
            {
                case "place":
                    b.RemoteOpenings = (int?)c["openings"] ?? 0;
                    b.RemotePlaceAt(Words("query"), Words("room"), Words("near"), c["x"] != null && c["z"] != null, Number("x"), Number("z"), Number("angle"), c["angle"] != null);
                    return null;
                case "move":
                    b.RemoteMoveAt(Words("query"), Words("from"), Words("room"), Words("near"), Number("turn"), c["turn"] != null);
                    return null;
                case "remove":
                    b.RemoteRemoveIn(Words("query"), Words("room"), (bool?)c["all"] ?? false);
                    return null;
                case "tidy":
                    b.RemoteOpenings = (int?)c["openings"] ?? 0;
                    b.RemoteTidy(Words("query"), Words("room"));
                    return null;
                case "ensure":
                    b.RemoteEnsureProject(Words("name"));
                    return null;
                case "open":
                    b.RemoteOpenProject(Words("name"));
                    return null;
                case "catalog":
                    b.RemoteCatalogList();
                    return null;
                case "projects":
                    return b.RemoteProjects();
                case "describe":
                    return b.RemoteDescribe();
                default:
                    return "error: There is no such command.";
            }
        }

        // ---------------------------------------------------------------- closing

        void OnDestroy()
        {
            if (_instance == this) _instance = null;
            if (_listener == null) return;
            try { _listener.Close(); } catch { /* already closed */ }
            _listener = null;
            try
            {
                // another VRoom may be open by now: its address stays
                if (File.Exists(AddressFile) && (string)JObject.Parse(File.ReadAllText(AddressFile))["key"] == _key) File.Delete(AddressFile);
            }
            catch
            {
                // the agent sees by itself that nobody answers there
            }
        }
    }
}
