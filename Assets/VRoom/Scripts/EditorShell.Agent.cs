using System;
using System.Collections;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace VRoom
{
    // Starts the openUnity agent when VRoom is opened without the launcher, so the chat (here and in the browser) just works.
    // The same in the Unity Editor and in the installed program; there the agent reaches the furniture through AgentLink.
    public partial class EditorShell
    {
        const float AgentPatience = 40f;   // seconds the agent has to come up: Node.js starts slowly right after the computer is turned on

        static bool _agentChecked;
        static System.Diagnostics.Process _agentProcess;
        static float _agentStartedAt = -1000f;
        int _agentWaiters;     // the opened chat and a sent message may wait for the agent at the same time

        bool _agentStarting => _agentWaiters > 0;   // the chat says so instead of "Думаю…"

        // Once per run: in the Editor from the first frames of the shell, in the installed program when the chat is opened (not everybody uses it).
        void AgentEnsureOnce()
        {
            if (_agentChecked || (!Application.isEditor && _page != Page.Chat)) return;
            _agentChecked = true;
            StartCoroutine(AgentEnsure());
        }

        // How the agent was started the last time (the agent saves it itself, in ~/.open-unity/agent.json).
        static JObject AgentConfig()
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".open-unity", "agent.json");
                return File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
            }
            catch
            {
                return null;
            }
        }

        // The folder of the agent on this computer, or null when it was never started here or is gone.
        static string AgentFolder()
        {
            string folder = (string)AgentConfig()?["folder"];
            return !string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, "dist", "cli.js")) ? folder : null;
        }

        // Makes sure the agent answers: starts it when nobody does, and waits until it is up (or until it is clear that it will not be).
        IEnumerator AgentEnsure()
        {
            float until = 0f;
            bool waiting = false;
            try
            {
                while (true)
                {
                    using (var info = UnityWebRequest.Get(AgentUrl + "/v1/info"))
                    {
                        info.timeout = 3;
                        yield return info.SendWebRequest();
                        if (info.responseCode > 0) yield break;   // any answer, even a refusal, means an agent is there
                    }

                    if (until == 0f)
                    {
                        // the chat was opened and a message sent right away: the agent is started once, both wait for it;
                        // one that is still coming up after that gets more time, not a second one next to it
                        if (!AgentRunning() && !AgentStart()) yield break;
                        float now = Time.realtimeSinceStartup;
                        until = (now - _agentStartedAt < AgentPatience ? _agentStartedAt : now) + AgentPatience;
                        waiting = _chatDirty = true;
                        _agentWaiters++;
                    }

                    if (Time.realtimeSinceStartup > until || AgentGone() || _chatStopped) yield break;
                    yield return new WaitForSecondsRealtime(0.5f);
                }
            }
            finally
            {
                if (waiting) _agentWaiters--;
                _chatDirty = true;
            }
        }

        // The agent we started closed at once: there is no Node.js, or it could not start.
        static bool AgentGone()
        {
            try { return _agentProcess != null && _agentProcess.HasExited; }
            catch { return false; }
        }

        // The agent we started is still there, even if it does not answer yet.
        static bool AgentRunning()
        {
            try { return _agentProcess != null && !_agentProcess.HasExited; }
            catch { return false; }
        }

        static bool AgentStart()
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            string folder = AgentFolder();
            if (folder == null) return false;
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c node dist/cli.js --serve")
                {
                    WorkingDirectory = folder,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                if (AgentConfig()?["env"] is JObject env)
                    foreach (var pair in env) start.EnvironmentVariables[pair.Key] = (string)pair.Value ?? "";
                // The Unity project is known only in the Editor: the installed program leaves the one the agent remembers.
                if (Application.isEditor) start.EnvironmentVariables["OPEN_UNITY_PROJECT"] = Path.GetDirectoryName(Application.dataPath);
                string unityBin = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "Unity", "bin");
                start.EnvironmentVariables["PATH"] = unityBin + ";" + start.EnvironmentVariables["PATH"];
                _agentProcess = System.Diagnostics.Process.Start(start);
                _agentStartedAt = Time.realtimeSinceStartup;
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("VRoom: the openUnity agent did not start: " + e.Message);
            }
#endif
            return false;
        }
    }
}
