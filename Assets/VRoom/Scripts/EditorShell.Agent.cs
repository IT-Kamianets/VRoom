using System;
using System.Collections;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace VRoom
{
    // Starts the openUnity agent when VRoom is opened without the launcher, so the chat (here and in the browser) just works.
    public partial class EditorShell
    {
        static bool _agentChecked;

        // Once per run of the editor, from the first frames of the shell.
        void AgentEnsureOnce()
        {
            if (_agentChecked) return;
            _agentChecked = true;
            if (Application.isEditor) StartCoroutine(AgentEnsure());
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

        IEnumerator AgentEnsure()
        {
            bool alive;
            using (var info = UnityWebRequest.Get(AgentUrl + "/v1/info"))
            {
                info.timeout = 2;
                yield return info.SendWebRequest();
                alive = info.responseCode > 0;   // any answer, even a refusal, means an agent is already there
            }

            if (alive) yield break;
#if UNITY_EDITOR_WIN
            var config = AgentConfig();
            string folder = (string)config?["folder"];
            if (string.IsNullOrEmpty(folder) || !File.Exists(Path.Combine(folder, "dist", "cli.js"))) yield break;
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c node dist/cli.js --serve")
                {
                    WorkingDirectory = folder,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                if (config["env"] is JObject env)
                    foreach (var pair in env) start.EnvironmentVariables[pair.Key] = (string)pair.Value ?? "";
                start.EnvironmentVariables["OPEN_UNITY_PROJECT"] = Path.GetDirectoryName(Application.dataPath);
                string unityBin = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "Unity", "bin");
                start.EnvironmentVariables["PATH"] = unityBin + ";" + start.EnvironmentVariables["PATH"];
                System.Diagnostics.Process.Start(start);
            }
            catch (Exception e)
            {
                Debug.LogWarning("VRoom: the openUnity agent did not start: " + e.Message);
            }
#endif
        }
    }
}
