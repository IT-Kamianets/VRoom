using System;
using System.Collections;
using System.Threading.Tasks;
using ITKamianets.Engine.Firebase;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VRoom
{
    /// <summary>A project from the account as the editor and the headset use it: its id, name, the editor's own save of it (JsonUtility text) and when it was last saved.</summary>
    [Serializable]
    public class CloudRoom
    {
        public string id;
        public string name;
        public string json;
        public string savedAt;   // UTC, ISO 8601 ("o"): sorts as text
        public long revision;
    }

    /// <summary>"Переглянути у VR": which project the computer shows the headset now, and since when.</summary>
    [Serializable]
    public class VrLiveTarget
    {
        public string id;
        public string name;
        public string at;   // UTC, ISO 8601: a new press (or another project) is a newer value
    }

    /// <summary>
    /// The open project's copy in Firestore (<c>vroom_projects/{id}</c>, a 3D ITKP scene, see ApartmentWallBuilder.Scene.cs),
    /// shared by the computer, the headset and the web editor. Each side sends the project a few seconds after its last
    /// change, with a revision check: the save only goes through if the project still has the revision it was opened with.
    /// The computer keeps its save file as an offline cache. When the revision in the account is newer than the one the
    /// computer knows (the headset or the web editor saved), the computer takes the account's copy.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        /// <summary>The progress key of <see cref="VrLiveTarget"/>.</summary>
        public const string VrLiveKey = "vrLive";

        const float CloudDelay = 4f;
        const float LiveDelay = 0.6f;   // while the headset watches, a change goes almost at once

        bool _vrLive;

        string _cloudName;
        float _cloudDue;
        bool _cloudWaiting, _cloudPending, _cloudSkipPull, _cloudSending;
        int _cloudPulling;
        bool _vrCloud;   // VR: the open project came from the account and goes back to it (the demo apartment does not)

        static bool CloudReady => VroomCloud.Ready;

        static string NewProjectId() => Guid.NewGuid().ToString("N");

        /// <summary>The id of a project in the account (the document id and the scene id); made on its first save.</summary>
        static string EnsureId(Project project)
        {
            if (string.IsNullOrEmpty(project.id)) project.id = NewProjectId();
            return project.id;
        }

        /// <summary>A new, empty project of the account as a scene (the walls come later, from the editor).</summary>
        public static JObject EmptyScene(string id, string name) => ProjectToScene(new Project { name = name, id = id }, id, DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"));

        /// <summary>A project of the account for the editor or the headset (<see cref="CloudRoom.json"/> is what VrOpenProject takes), or null.</summary>
        public static async Task<CloudRoom> LoadCloudRoomAsync(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var remote = await VroomCloud.GetAsync(id);
            return RoomOf(remote);
        }

        static CloudRoom RoomOf(RemoteProject remote)
        {
            if (remote?.scene == null) return null;
            var project = SceneToProject(remote.scene);
            if (project == null) return null;
            project.name = remote.name ?? project.name;
            project.id = remote.id;
            project.revision = remote.revision;
            project.cloudStamp = VroomCloud.IsoOf(remote.updatedAt);
            return new CloudRoom { id = remote.id, name = project.name, json = JsonUtility.ToJson(project), savedAt = project.cloudStamp, revision = remote.revision };
        }

        void CloudQueue(Project project)
        {
            if (VrMode && !_vrCloud) return;
            if (project == null || project.walls == null || project.walls.Count == 0 || !CloudReady) return;

            _cloudName = project.name;
            _cloudPending = true;
            _cloudDue = Time.realtimeSinceStartup + (_vrLive ? LiveDelay : CloudDelay);
            if (!_cloudWaiting && isActiveAndEnabled) StartCoroutine(CloudWait());
        }

        IEnumerator CloudWait()
        {
            _cloudWaiting = true;
            // a project being compared with the account's copy is not sent before the comparison ends
            while (Time.realtimeSinceStartup < _cloudDue || _cloudPulling > 0 || _cloudSending) yield return null;
            _cloudWaiting = false;
            CloudSend();
        }

        void OnApplicationQuit()
        {
            if (_cloudPending) CloudSend();
        }

        // The headset is taken off or the app goes to the background: the changes go now.
        void OnApplicationPause(bool paused)
        {
            if (paused && _cloudPending) CloudSend();
        }

        async void CloudSend()
        {
            if (!_cloudPending || !CloudReady || _cloudSending) return;
            _cloudPending = false;
            var project = _projects.Find(p => p.name == _cloudName);
            if (project == null) return;
            if (_cur >= 0 && _cur < _projects.Count && _projects[_cur] == project) StoreOpenProject();   // what is on the scene now, not what was queued

            var id = EnsureId(project);
            if (project.createdMs == 0) project.createdMs = VroomCloud.NowMs;
            var scene = ProjectToScene(project, id, VroomCloud.IsoOf(project.createdMs));
            _cloudSending = true;
            try
            {
                var saved = await VroomCloud.SaveAsync(id, project.name, scene, project.revision);
                if (saved != null)
                {
                    project.revision = saved.revision;
                    project.cloudStamp = VroomCloud.IsoOf(saved.updatedAt);   // written to the computer's file with its next save
                    return;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VRoom] Проєкт «" + project.name + "» не збережено в акаунт: " + e.Message);
                if (!VrMode && e is FirebaseException { Status: 403 })
                {
                    _error = true;
                    _message = "Проєкт не потрапив в акаунт: у Firestore не опубліковано правила для vroom_projects (docs/documentation.html).";
                    Version++;
                }

                return;
            }
            finally
            {
                _cloudSending = false;
            }

            // The other app saved in between: nothing is overwritten, the account's version is taken instead.
            await CloudTakeRemote(project, "Проєкт змінили в іншому місці (окуляри або веб-редактор): відкрито свіжу версію.");
        }

        // Replaces the open project with the account's version (a changed revision means somebody else saved it).
        async Task CloudTakeRemote(Project project, string message)
        {
            try
            {
                var room = await LoadCloudRoomAsync(project.id);
                if (this == null || room == null) return;
                int index = _projects.IndexOf(project);
                if (index < 0) return;

                if (VrMode)
                {
                    if (_cur < 0 || _cur >= _projects.Count || _projects[_cur] != project) return;
                    VrOpenProject(room.json, true);
                    return;
                }

                var newer = JsonUtility.FromJson<Project>(room.json);
                if (newer == null || newer.walls == null || newer.walls.Count == 0) return;
                newer.coachSeen = project.coachSeen;
                newer.createdMs = project.createdMs;
                if (_cur == index) StoreOpenProject();
                KeepUpper(newer, project);
                _projects[index] = newer;
                if (_cur != index) return;   // not the open one: it is read from the file or the account next time
                _cloudSkipPull = _stayOnFloor = true;
                try { OpenProject(index, false); }
                finally { _cloudSkipPull = _stayOnFloor = false; }
                _error = false;
                _message = message;
                Version++;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VRoom] Не вдалося завантажити свіжу версію проєкту «" + project.name + "»: " + e.Message);
            }
        }

        /// <summary>
        /// "Переглянути у VR": sends the open project now and tells the headset (signed in to the same account) to show it;
        /// from then on every change goes to the account within a second, and the headset rebuilds it. Returns the message
        /// for the player.
        /// </summary>
        public string StartVrLive()
        {
            if (!CloudReady) return "Увійдіть в акаунт VRoom: окуляри знаходять проєкт через нього.";
            if (!Ready || _walls.Count == 0) return "Спочатку побудуйте стіни квартири.";

            _vrLive = true;
            var project = _projects[_cur];
            project.draft = false;
            Save();                    // the file, and the account copy queued
            _cloudName = project.name;
            _cloudPending = true;
            CloudSend();               // without waiting
            SendLiveTarget(project);
            return "Надягніть окуляри й запустіть VRoom: за кілька секунд там відкриється «" + project.name + "», і кожна зміна з'являтиметься одразу.";
        }

        async void SendLiveTarget(Project project)
        {
            try
            {
                var id = EnsureId(project);
                await EngineFirebase.Current.SaveProgressAsync(VrLiveKey, new VrLiveTarget { id = id, name = project.name, at = DateTime.UtcNow.ToString("o") });
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VRoom] Окуляри не отримали проєкт для перегляду: " + e.Message);
            }
        }

        // While the headset watches, opening another project on the computer shows that one there too.
        void LiveFollowOpen(int index)
        {
            if (_vrLive && !VrMode && CloudReady && index >= 0 && index < _projects.Count && _projects[index].walls.Count > 0) SendLiveTarget(_projects[index]);
        }

        /// <summary>VR: when the open project's account copy was last sent or taken here (its own changes are not news).</summary>
        public string VrCloudStamp => Ready ? _projects[_cur].cloudStamp : null;

        /// <summary>VR: a piece is being placed or a change waits to be sent: a copy from the computer must not replace it now.</summary>
        public bool VrEditing => _carry != null || _loadingModel || _cloudPending;

        /// <summary>Deletes the account's copy of the project with this name (the web editor then no longer has it either).</summary>
        public static async Task DeleteCloudProjectAsync(string name)
        {
            if (!CloudReady) return;
            foreach (var remote in await VroomCloud.ListMineAsync())
            {
                if (remote.name == name) await VroomCloud.DeleteAsync(remote.id);
            }
        }

        // The computer opened a project: if somebody saved a newer revision since this computer last synced, take it.
        async void CloudPull(int index)
        {
            if (_cloudSkipPull || VrMode || !CloudReady || index < 0 || index >= _projects.Count) return;
            var project = _projects[index];
            if (string.IsNullOrEmpty(project.id)) return;   // never synced from here: this computer's copy goes up as it is

            _cloudPulling++;
            try
            {
                var remote = await VroomCloud.GetAsync(project.id);
                if (this == null || remote == null || remote.revision <= project.revision) return;
                if (_cur != index || _projects[index] != project) return;   // another project was opened meanwhile
                await CloudTakeRemote(project, "Підтягнуто зміни, зроблені в окулярах або веб-редакторі.");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VRoom] Не вдалося перевірити копію проєкту «" + project.name + "» в акаунті: " + e.Message);
            }
            finally
            {
                _cloudPulling--;
            }
        }

        /// <summary>
        /// A project of the account that this computer does not have yet (another computer, the headset or the web editor made
        /// it): downloads it and opens it. False when the account has none with this name.
        /// </summary>
        async Task<bool> OpenFromAccount(string name)
        {
            if (!CloudReady) return false;
            try
            {
                foreach (var item in await VroomCloud.ListMineAsync())
                {
                    if (item.name != name) continue;
                    var room = await LoadCloudRoomAsync(item.id);
                    if (this == null || room == null) return false;
                    var project = JsonUtility.FromJson<Project>(room.json);
                    if (project == null) return false;
                    project.createdMs = item.createdAt;
                    _projects.Add(project);
                    _cloudSkipPull = true;
                    try { OpenProject(_projects.Count - 1); }
                    finally { _cloudSkipPull = false; }
                    return true;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VRoom] Не вдалося відкрити проєкт «" + name + "» з акаунта: " + e.Message);
            }

            return false;
        }
    }
}
