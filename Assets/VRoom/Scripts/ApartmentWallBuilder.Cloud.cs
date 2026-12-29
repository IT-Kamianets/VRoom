using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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

    /// <summary>Where the open project is now: only here, on its way to the account, waiting for the connection, or in the account.</summary>
    public enum CloudState { None, NotSignedIn, Saving, Waiting, Saved }

    /// <summary>
    /// The projects' copies in Firestore (<c>vroom_projects/{id}</c>, a 3D ITKP scene, see ApartmentWallBuilder.Scene.cs),
    /// shared by the computer, the headset and the web editor. After signing in everything goes there by itself: the projects
    /// made before, every change a few seconds after it, new names and deletions. What did not go (no connection, the program
    /// was closed) stays marked in the save file and goes later, also after a restart.
    /// A save has a revision check: it only goes through if the project still has the revision this side knows. When it does
    /// not, the contents are compared (<see cref="SigOf"/>): what only this side changed is sent, what only the other side
    /// changed is taken, and when both did, this side's version is kept as a project of its own.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        /// <summary>The progress key of <see cref="VrLiveTarget"/>.</summary>
        public const string VrLiveKey = "vrLive";

        const float CloudDelay = 4f;
        const float LiveDelay = 0.6f;       // while the headset watches, a change goes almost at once
        const float QuitPatience = 6f;      // how long closing the program waits for the last changes to be sent
        static readonly float[] CloudRetry = { 5f, 15f, 30f, 60f };   // seconds until the next try after a failure

        // A project deleted here whose copy still has to be deleted in the account.
        [Serializable] class GoneProject { public string id, uid; }

        class CloudJob { public Project project; public float due; public int fails; }

        const string OtherAccount = "?";    // the project belongs to an account whose id is not known here

        readonly Dictionary<string, CloudJob> _cloudJobs = new Dictionary<string, CloudJob>();   // by project id: what has to go to the account
        readonly List<GoneProject> _gone = new List<GoneProject>();
        static readonly HashSet<string> DeletedHere = new HashSet<string>();

        bool _vrLive;
        bool _vrCloud;            // VR: the open project came from the account and goes back to it (the demo apartment does not)
        bool _cloudRunning;       // one request chain at a time: the list, a deletion or a project
        bool _cloudListed;        // the projects of this computer were compared with the account's list
        bool _cloudStopped, _cloudEnded, _cloudSkipPull;
        int _cloudPulling, _cloudFails;
        float _cloudNext;         // after a failure nothing is sent before this moment
        string _cloudUser, _cloudSending;

        static bool CloudReady => VroomCloud.Ready;
        static float Now => Time.realtimeSinceStartup;

        static string NewProjectId() => Guid.NewGuid().ToString("N");

        /// <summary>The id of a project in the account (the document id and the scene id); made on its first save.</summary>
        static string EnsureId(Project project)
        {
            if (string.IsNullOrEmpty(project.id)) project.id = NewProjectId();
            return project.id;
        }

        bool IsOpen(Project project) => !_cloudEnded && _cur >= 0 && _cur < _projects.Count && _projects[_cur] == project;

        // ---------------------------------------------------------------- reading a copy

        /// <summary>A new, empty project of the account as a scene (the walls come later, from the editor).</summary>
        public static JObject EmptyScene(string id, string name) => ProjectToScene(new Project { name = name, id = id }, id, DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"));

        /// <summary>A project of the account for the editor or the headset (<see cref="CloudRoom.json"/> is what VrOpenProject takes), or null.</summary>
        public static async Task<CloudRoom> LoadCloudRoomAsync(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var project = ProjectOf(await VroomCloud.GetAsync(id));
            return project == null ? null : new CloudRoom { id = project.id, name = project.name, json = JsonUtility.ToJson(project), savedAt = project.cloudStamp, revision = project.revision };
        }

        // The account's copy as a project of the editor, or null when it has no scene.
        static Project ProjectOf(RemoteProject remote)
        {
            var project = remote?.scene == null ? null : SceneToProject(remote.scene);
            if (project == null) return null;
            project.name = remote.name ?? project.name;
            project.id = remote.id;
            project.revision = remote.revision;
            project.createdMs = remote.createdAt;
            project.cloudStamp = VroomCloud.IsoOf(remote.updatedAt);
            project.cloudUid = VroomCloud.Uid ?? "";
            project.cloudSig = SigOf(project);
            return project;
        }

        /// <summary>
        /// A short mark of what a project holds: equal marks mean equal apartments. Numbers count to a millimetre and the order
        /// of the furniture does not matter, so opening a project, or reading it back from the file or the account, does not
        /// look like a change. <c>coachSeen</c> and <c>infraSig</c> are the editor's own notes, not the apartment.
        /// </summary>
        static string SigOf(Project project)
        {
            var lines = new List<string>();
            foreach (var item in (JArray)ProjectToScene(project, "", "")["objects"])
            {
                if (!(item["metadata"]?["properties"]?["vroom"] is JObject vroom)) continue;   // the floor: made from the walls
                string id = (string)item["id"];
                bool piece = ((string)vroom["part"] ?? "").EndsWith("piece", StringComparison.Ordinal);
                var line = new StringBuilder(piece ? "" : id);
                if (id == SceneRoot) line.Append('|').Append(project.name);
                foreach (var property in vroom.Properties())
                {
                    if (property.Name == "coachSeen" || property.Name == "infraSig" || piece && property.Name == "index") continue;
                    line.Append('|').Append(property.Name).Append('=');
                    if (property.Value.Type == JTokenType.Float || property.Value.Type == JTokenType.Integer) line.Append(SigNumber((double)property.Value, property.Name == "angle" || property.Name == "h0"));
                    else line.Append((string)property.Value);
                }

                lines.Add(line.ToString());
            }

            lines.Sort(StringComparer.Ordinal);
            ulong hash = 14695981039346656037UL;   // FNV-1a
            foreach (var line in lines)
            {
                foreach (byte b in Encoding.UTF8.GetBytes(line)) hash = unchecked((hash ^ b) * 1099511628211UL);
                hash = unchecked((hash ^ 10) * 1099511628211UL);
            }

            return hash.ToString("x16");
        }

        static string SigNumber(double value, bool angle)
        {
            if (angle)
            {
                value = Math.Round(value - Math.Floor(value / 360.0) * 360.0, 2);
                if (value >= 360.0) value = 0.0;
            }

            return (Math.Round(value, 3) + 0.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        // ---------------------------------------------------------------- what has to go

        static bool CloudMine(Project project) => string.IsNullOrEmpty(project.cloudUid) || project.cloudUid == VroomCloud.Uid;

        // Everybody who signs in on this computer has their own projects. One without an owner goes to the account that is signed in.
        static bool OfOtherAccount(Project project) => CloudReady && !CloudMine(project);

        // An empty draft is not a project yet, and one that is only a name here (its apartment was not downloaded) has nothing to send.
        static bool CloudHasContent(Project project) => project.walls != null && project.walls.Count > 0 || !project.draft && !project.cloudOnly;

        void CloudQueue(Project project, float delay = -1f)
        {
            if (project == null || VrMode && !_vrCloud || !CloudReady || _cloudStopped || _cloudEnded || !CloudHasContent(project) || !CloudMine(project)) return;
            string id = EnsureId(project);
            if (string.IsNullOrEmpty(project.cloudUid) && project.revision == 0)
            {
                project.cloudUid = VroomCloud.Uid;   // noted before anything is sent: when that fails, the next account on this computer does not take the project for its own
                WriteProjects();
            }

            if (!_cloudJobs.TryGetValue(id, out var job)) _cloudJobs[id] = job = new CloudJob();
            job.project = project;
            job.due = Now + (delay >= 0f ? delay : _vrLive ? LiveDelay : CloudDelay);
        }

        bool HasGone => _gone.Exists(g => string.IsNullOrEmpty(g.uid) || g.uid == VroomCloud.Uid);
        bool CloudBusy => _cloudRunning || _cloudJobs.Count > 0 || HasGone;

        /// <summary>Where the open project is now, for the note at the bottom of the editor.</summary>
        public CloudState CloudState
        {
            get
            {
                if (!Ready || VrMode) return CloudState.None;
                var project = _projects[_cur];
                if (!CloudHasContent(project)) return CloudState.None;
                if (!CloudReady) return CloudState.NotSignedIn;
                bool going = !_cloudListed || !string.IsNullOrEmpty(project.id) && (_cloudSending == project.id || _cloudJobs.ContainsKey(project.id));
                if (going) return _cloudFails > 0 ? CloudState.Waiting : CloudState.Saving;
                return string.IsNullOrEmpty(project.cloudSig) ? CloudState.Waiting : CloudState.Saved;
            }
        }

        // ---------------------------------------------------------------- the runner

        // Every frame: starts the next thing that has to be done, when nothing is running.
        void CloudTick()
        {
            if (_cloudRunning || _cloudStopped) return;
            string user = CloudReady ? VroomCloud.Uid : null;
            if (user != _cloudUser)
            {
                if (_cloudUser != null) _cloudJobs.Clear();   // what they hold is in the save file and is found again after signing in
                _cloudUser = user;
                _cloudListed = false;
                _cloudFails = 0;
                _cloudNext = 0f;
            }

            if (user == null || Now < _cloudNext) return;
            if (!VrMode)
            {
                if (!_projectsRead) return;
                if (!_cloudListed) { CloudRun(CloudCompare); return; }
                if (HasGone) { CloudRun(CloudDeleteGone); return; }
            }

            if (_cloudPulling > 0) return;   // a project being compared with the account's copy is not sent before the comparison ends
            CloudJob next = null;
            foreach (var job in _cloudJobs.Values) if (job.due <= Now && (next == null || job.due < next.due)) next = job;
            if (next != null) CloudRun(() => CloudSend(next));
        }

        async void CloudRun(Func<Task> work)
        {
            _cloudRunning = true;
            try
            {
                await work();
                _cloudFails = 0;
            }
            catch (Exception e)
            {
                _cloudNext = Now + CloudRetry[Mathf.Min(_cloudFails, CloudRetry.Length - 1)];
                _cloudFails++;
                Debug.LogWarning("[VRoom] Не збережено в акаунт, буде ще спроба: " + e.Message);
            }
            finally
            {
                _cloudRunning = false;
            }
        }

        // After signing in: which projects of this computer are not in the account, or changed since they were sent? They go now.
        async Task CloudCompare()
        {
            await CloudFarewell();
            if (this == null || !CloudReady) return;
            List<RemoteProject> mine = null;
            bool denied = false;
            try { mine = await VroomCloud.ListMineAsync(CloudListLimit); }
            catch (FirebaseException e) when (e.Status == 400 || e.Status == 403 || e.Status == 404) { denied = e.Status == 403; Debug.LogWarning("[VRoom] Список проєктів акаунта недоступний: " + e.Message); }   // each project still goes by itself
            if (this == null || !CloudReady) return;

            bool whole = mine != null && mine.Count < CloudListLimit;
            string uid = VroomCloud.Uid;
            foreach (var project in _others.ToArray())
            {
                if (project.cloudUid != OtherAccount || mine == null || !mine.Exists(r => r.id == project.id)) continue;
                project.cloudUid = uid;   // its owner is back
                _others.Remove(project);
                if (!_projects.Exists(p => p.id == project.id)) _projects.Add(project);
            }

            foreach (var project in _projects.ToArray())
            {
                bool listed = mine != null && !string.IsNullOrEmpty(project.id) && mine.Exists(r => r.id == project.id);
                if (!string.IsNullOrEmpty(project.id) && string.IsNullOrEmpty(project.cloudUid))
                {
                    // saved by a version that did not note whose copy it is
                    if (denied && project.revision > 0) continue;   // the rules let nobody in now, so a refusal would not tell whose it is: it stays without an owner
                    bool own = listed || project.revision == 0 || await CloudNotOfOthers(project.id);
                    if (this == null || VroomCloud.Uid != uid) return;
                    if (!_projects.Contains(project)) continue;
                    if (!own) CloudPutAside(project);
                    if (!_projects.Contains(project)) continue;
                    project.cloudUid = uid;
                }

                if (whole && !listed && project.revision > 0)
                {
                    // deleted on another device: it comes back to the account only when it is used here
                    if (IsOpen(project)) project.cloudSig = "";
                    else if (string.IsNullOrEmpty(project.cloudSig) || SigOf(project) == project.cloudSig) continue;
                }

                if (CloudHasContent(project) && SigOf(project) != project.cloudSig) CloudQueue(project, 0f);
            }

            _cloudListed = true;
            WriteProjects();
        }

        // A project of another account, saved by a version that did not note whose it is. The open one was worked on by the person
        // who is signed in now (its saves were refused until now): they keep it as a project of their own.
        void CloudPutAside(Project project)
        {
            var theirs = project;
            _cloudJobs.Remove(project.id);   // it is not sent under that id any more
            if (IsOpen(project))
            {
                theirs = JsonUtility.FromJson<Project>(JsonUtility.ToJson(project));
                project.id = NewProjectId();
                project.revision = project.createdMs = 0;
                project.cloudStamp = project.cloudSig = project.cloudSent = "";
            }
            else
            {
                int index = _projects.IndexOf(project);
                _projects.RemoveAt(index);
                if (index < _cur) _cur--;
                Version++;
            }

            theirs.cloudUid = OtherAccount;
            _others.Add(theirs);
        }

        const int CloudListLimit = 200;

        // A super account can read the projects of others too, so the owner counts, not that it can be read.
        static async Task<bool> CloudNotOfOthers(string id)
        {
            try { var remote = await VroomCloud.GetAsync(id); return remote == null || remote.ownerUid == VroomCloud.Uid; }
            catch (FirebaseException e) when (e.Status == 403) { return false; }
        }

        async Task CloudDeleteGone()
        {
            foreach (var gone in _gone.ToArray())
            {
                if (!string.IsNullOrEmpty(gone.uid) && gone.uid != VroomCloud.Uid) continue;
                try { await VroomCloud.DeleteAsync(gone.id); }
                catch (FirebaseException e) when (e.Status == 403) { }   // it is not there any more (the rules cannot tell whose it was)
                _gone.Remove(gone);
                if (this == null) return;   // the file still has the note: the next start asks once more
                WriteProjects();
            }
        }

        // A deleted project is deleted in the account too, now or as soon as there is a connection.
        void CloudDelete(Project project)
        {
            if (string.IsNullOrEmpty(project.id)) return;
            _cloudJobs.Remove(project.id);
            if (project.revision == 0 && string.IsNullOrEmpty(project.cloudSent) && !project.cloudOnly && _cloudSending != project.id) return;   // it was never sent
            DeletedHere.Add(project.id);
            _gone.Add(new GoneProject { id = project.id, uid = project.cloudUid });
        }

        static bool _deletedRead;

        /// <summary>True for a project that was deleted on this computer, in an earlier run too: the account's list may still have it.</summary>
        public static bool IsDeletedHere(string id)
        {
            if (!_deletedRead)
            {
                _deletedRead = true;   // the start screen asks before there is an editor that reads the file
                try
                {
                    var data = System.IO.File.Exists(SavePath) ? JsonUtility.FromJson<SaveData>(System.IO.File.ReadAllText(SavePath)) : null;
                    if (data?.deleted != null) foreach (var gone in data.deleted) DeletedHere.Add(gone.id);
                }
                catch (Exception) { }   // the editor tells about a file that cannot be read
            }

            return DeletedHere.Contains(id);
        }

        async Task CloudSend(CloudJob job)
        {
            var project = job.project;
            string uid = VroomCloud.Uid;   // the send belongs to this account: when another one signs in meanwhile, it ends (the project is marked in the file and goes later)
            _cloudJobs.Remove(project.id);   // a change made meanwhile queues it again
            _cloudSending = project.id;
            try
            {
                if (project.revision == 0 && string.IsNullOrEmpty(project.cloudSent) && !project.cloudCopy)
                {
                    var found = await CloudFindByName(project, uid);
                    if (found != null)
                    {
                        project.cloudOnly = true;
                        if (!_cloudEnded) await CloudMerge(project, found, "Відкрито проєкт із вашого акаунта.");
                        return;
                    }
                }

                if (_cloudStopped || VroomCloud.Uid != uid) return;   // the account is being deleted, or another one signed in

                if (IsOpen(project)) StoreOpenProject();   // what is on the scene now, not what was queued
                if (_gone.Exists(g => g.id == project.id)) return;   // deleted meanwhile
                string sig = SigOf(project);
                if (sig == project.cloudSig) return;   // the account has exactly this

                if (project.createdMs == 0) project.createdMs = VroomCloud.NowMs;
                project.cloudSent = string.IsNullOrEmpty(project.cloudSent) ? sig : project.cloudSent.Contains(sig) ? project.cloudSent : project.cloudSent + "," + sig;   // known before the answer: if it never comes, this computer still recognizes its own copy
                CloudWrite(project);
                var saved = await VroomCloud.SaveAsync(project.id, project.name, ProjectToScene(project, project.id, VroomCloud.IsoOf(project.createdMs)), project.revision, uid);
                if (saved != null)
                {
                    project.cloudUid = uid;
                    project.revision = saved.revision;
                    project.cloudStamp = VroomCloud.IsoOf(saved.updatedAt);
                    project.cloudSig = sig;
                    project.cloudSent = "";
                    project.cloudOnly = false;
                    CloudWrite(project);
                    return;
                }

                if (_cloudEnded) return;   // compared at the next start
                var remote = await VroomCloud.GetAsync(project.id);
                if (this == null || VroomCloud.Uid != uid) return;
                if (remote == null) CloudQueue(project, 0f);   // deleted at this very moment
                else await CloudMerge(project, remote, "Проєкт змінили в іншому місці (окуляри або веб-редактор): відкрито свіжу версію.");
            }
            catch (Exception e)
            {
                job.fails++;
                if (!_cloudEnded && !_cloudStopped && CloudReady && VroomCloud.Uid == uid && !_cloudJobs.ContainsKey(project.id) && (VrMode || _projects.Contains(project)))
                {
                    job.due = Now + CloudRetry[Mathf.Min(job.fails - 1, CloudRetry.Length - 1)];
                    _cloudJobs[project.id] = job;
                }

                if (!VrMode && !_cloudEnded && job.fails == 1 && e is FirebaseException { Status: 403 })
                {
                    _error = true;
                    _message = "Проєкт не потрапив в акаунт: у Firestore не опубліковано правила для vroom_projects (docs/documentation.html).";
                    Version++;
                }

                throw;
            }
            finally
            {
                _cloudSending = null;
            }
        }

        // A project that was never sent may already have an empty document there (made on the start screen or in the chat of the
        // site): that document is this project, not a second one with the same name. Returned when it has walls and this one has not.
        async Task<RemoteProject> CloudFindByName(Project project, string uid)
        {
            foreach (var item in await VroomCloud.ListMineAsync(CloudListLimit))
            {
                if (item.name != project.name || item.id == project.id || IsDeletedHere(item.id) || _projects.Exists(p => p.id == item.id)) continue;
                var remote = await VroomCloud.GetAsync(item.id);
                if (remote == null) continue;
                var theirs = ProjectOf(remote);
                if (theirs != null && theirs.walls.Count > 0 && project.walls.Count > 0) continue;   // another apartment with this name
                if (_projects.Exists(p => p.id == item.id)) continue;
                if (VroomCloud.Uid != uid || !VrMode && !_projects.Contains(project)) return null;   // another account signed in, or the project was deleted meanwhile: it keeps its id, by which CloudSend sees that
                if (_cloudJobs.TryGetValue(project.id, out var again)) { _cloudJobs.Remove(project.id); _cloudJobs[item.id] = again; }
                project.idBefore = project.id;
                project.id = _cloudSending = item.id;
                if (theirs != null && theirs.walls.Count > 0) return remote;
                project.revision = remote.revision;
                project.createdMs = remote.createdAt;
                return null;
            }

            return null;
        }

        // The project's file entry; after the editor was closed only this project's lines in the file are touched.
        void CloudWrite(Project project)
        {
            if (VrMode) return;
            if (!_cloudEnded) { WriteProjects(); return; }
            Farewells[project.id] = project;
            if (!string.IsNullOrEmpty(project.idBefore)) Farewells[project.idBefore] = project;   // the next editor may have read the file with that one
            try
            {
                if (!System.IO.File.Exists(SavePath)) return;
                var data = JsonUtility.FromJson<SaveData>(System.IO.File.ReadAllText(SavePath));
                var entry = data?.projects?.Find(p => p.id == project.id) ?? (string.IsNullOrEmpty(project.idBefore) ? null : data?.projects?.Find(p => p.id == project.idBefore));
                if (entry == null) return;
                entry.id = project.id;
                entry.revision = project.revision;
                entry.cloudStamp = project.cloudStamp;
                entry.cloudSig = project.cloudSig;
                entry.cloudSent = project.cloudSent;
                entry.cloudUid = project.cloudUid;
                entry.createdMs = project.createdMs;
                WriteFile(data);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Не вдалося зберегти проєкти: " + e.Message);
            }
        }

        // ---------------------------------------------------------------- two versions of one project

        // Made on the start screen or in the chat and never built in. One that was cleared later has a newer revision: that is a change like any other.
        static bool CloudBlank(RemoteProject remote, Project theirs) => remote.revision <= 1 && theirs.walls.Count == 0 && theirs.furniture.Count == 0 && !theirs.hasUpper;

        // The account's copy has another revision than the one known here.
        async Task CloudMerge(Project project, RemoteProject remote, string message)
        {
            if (IsOpen(project)) StoreOpenProject();
            var theirs = ProjectOf(remote);
            string mine = SigOf(project), their = theirs?.cloudSig ?? "";
            bool changedHere = string.IsNullOrEmpty(project.cloudSig) ? project.walls.Count > 0 : mine != project.cloudSig;
            bool onlyHere = theirs == null || remote.revision == project.revision && !project.cloudOnly || their == mine || their == project.cloudSig || (project.cloudSent ?? "").Contains(their)
                            || CloudBlank(remote, theirs) && project.walls.Count > 0 && changedHere;
            if (onlyHere)
            {
                // the account has what this side sent or knew before: at most the number of the revision moved on
                project.revision = remote.revision;
                project.cloudStamp = VroomCloud.IsoOf(remote.updatedAt);
                project.cloudSig = their;
                project.cloudSent = "";
                project.cloudOnly = false;
                CloudWrite(project);
                if (mine != their) CloudQueue(project, 0f);
                return;
            }

            // both sides changed it: nothing of this side is thrown away
            string kept = changedHere ? await CloudKeepCopy(project) : null;
            if (this == null) return;
            if (kept != null) message = "Проєкт змінили і тут, і в іншому місці. Відкрито версію з акаунта, а вашу збережено окремо: «" + kept + "».";

            if (VrMode)
            {
                if (IsOpen(project)) VrOpenProject(JsonUtility.ToJson(theirs), true);
                return;
            }

            int index = _projects.IndexOf(project);
            if (index < 0) return;
            theirs.coachSeen = project.coachSeen;
            if (project.createdMs != 0) theirs.createdMs = project.createdMs;
            KeepUpper(theirs, project);
            _cloudJobs.Remove(project.id);
            _projects[index] = theirs;
            if (_cur == index)
            {
                _cloudSkipPull = _stayOnFloor = true;
                try { OpenProject(index, false); }
                finally { _cloudSkipPull = _stayOnFloor = false; }
            }
            else
            {
                WriteProjects();   // not the open one: it is shown when it is opened
                if (kept == null) return;
            }

            await Task.Yield();   // the editor screen answers to the new apartment with its own hint first, which would hide this message
            await Task.Yield();
            if (this == null) return;
            _error = false;
            _message = message;
            Version++;
        }

        async Task<string> CloudKeepCopy(Project project)
        {
            var copy = JsonUtility.FromJson<Project>(JsonUtility.ToJson(project));
            string name = project.name + " (копія " + DateTime.Now.ToString("dd.MM HH:mm") + ")";
            copy.name = name;
            for (int n = 2; _projects.Exists(p => p.name == copy.name); n++) copy.name = name + " " + n;
            copy.id = NewProjectId();
            copy.revision = 0;
            copy.createdMs = VroomCloud.NowMs;
            copy.cloudSig = copy.cloudSent = copy.cloudStamp = "";
            copy.cloudUid = VroomCloud.Uid;
            copy.cloudOnly = false;
            copy.cloudCopy = true;
            if (VrMode) await VroomCloud.SaveAsync(copy.id, copy.name, ProjectToScene(copy, copy.id, VroomCloud.IsoOf(copy.createdMs)), 0);   // the headset keeps no files
            else
            {
                _projects.Add(copy);
                CloudQueue(copy, 0f);
            }

            return copy.name;
        }

        // The computer opened a project: the headset, the web editor or another computer may have saved it since.
        async void CloudPull(int index)
        {
            if (_cloudSkipPull || VrMode || !CloudReady || index < 0 || index >= _projects.Count) return;
            var project = _projects[index];
            string id = project.id;
            if (string.IsNullOrEmpty(id)) return;   // never sent from here: it goes up as it is
            long known = project.revision;
            string uid = VroomCloud.Uid;

            _cloudPulling++;
            try
            {
                await CloudFarewell();
                if (this == null) return;
                var remote = await VroomCloud.GetAsync(id);
                if (this == null || _cur != index || index >= _projects.Count || _projects[index] != project || project.id != id || VroomCloud.Uid != uid) return;   // another project was opened meanwhile
                if (project.revision != known && (remote == null || remote.revision < project.revision)) return;   // a save that was on its way has ended since: this answer is older than that
                if (remote == null)
                {
                    if (project.revision > 0 && _cloudSending != id) { project.cloudSig = ""; CloudQueue(project); }   // deleted elsewhere, but used here
                    return;
                }

                if (remote.revision == project.revision && !string.IsNullOrEmpty(project.cloudSig)) return;
                await CloudMerge(project, remote, "Підтягнуто зміни, зроблені в іншому місці (окуляри, веб-редактор або інший комп'ютер).");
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

        // Puts a downloaded project of this account into the list. The scene is saved first: a project that is only a name here may
        // be the open one, and its empty scene must not get into what was downloaded. False when the project is here already with
        // an apartment of its own: that one stays, and CloudPull compares the two.
        bool TakeDownloaded(Project project, out int index)
        {
            Save();
            index = _projects.FindIndex(p => p.id == project.id);
            if (index < 0)
            {
                _projects.Add(project);
                index = _projects.Count - 1;
                return true;
            }

            if (!_projects[index].cloudOnly || CloudHasContent(_projects[index])) return false;
            _projects[index] = project;
            return true;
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
                foreach (var item in await VroomCloud.ListMineAsync(CloudListLimit))
                {
                    if (item.name != name || IsDeletedHere(item.id)) continue;
                    var project = ProjectOf(await VroomCloud.GetAsync(item.id));
                    if (this == null || project == null) return false;
                    _cloudSkipPull = TakeDownloaded(project, out int index);
                    try { OpenProject(index, false); }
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

        /// <summary>A project of the account that is not on this computer yet is listed here; its apartment is downloaded when it is opened.</summary>
        public void AddAccountProject(string id, string name)
        {
            name = (name ?? "").Trim();
            if (!_projectsRead || name.Length == 0 || string.IsNullOrEmpty(id) || IsDeletedHere(id) || _projects.Exists(p => p.id == id) || _others.Exists(p => p.id == id)) return;
            if (_projects.Exists(p => p.name == name)) return;   // it is linked by its name when it is sent (CloudFindByName), or it is another apartment
            _projects.Add(new Project { name = name, id = id, cloudUid = VroomCloud.Uid, cloudOnly = true });
            Save();
            Version++;
        }

        // ---------------------------------------------------------------- closing

        /// <summary>Sends what is waiting now; returns when it is in the account, when it cannot be sent, or when the time is over.</summary>
        public async Task CloudFlushAsync(float seconds = QuitPatience)
        {
            float until = Now + seconds;
            while (this != null && CloudReady && !_cloudStopped && CloudBusy && _cloudFails == 0 && Now < until)
            {
                foreach (var job in _cloudJobs.Values) job.due = 0f;
                await Task.Yield();
            }
        }

        /// <summary>The same for whichever editor is open (before an update closes the program).</summary>
        public static async Task FlushOpenAsync()
        {
            var open = FindFirstObjectByType<ApartmentWallBuilder>();
            if (open != null) await open.CloudFlushAsync();
        }

        static bool _quitReady;
        bool _quitting;

        // Closing the program waits a few seconds until the last changes are in the account. What does not get there in that
        // time is in the save file and goes after the next start.
        bool CloudWantsToQuit()
        {
            if (_quitReady || this == null || !CloudReady || !CloudBusy || _cloudFails > 0) return true;
            if (!_quitting) CloudQuit();
            return false;
        }

        async void CloudQuit()
        {
            _quitting = true;
            Application.runInBackground = true;   // the window may be closed from the taskbar
            Tell("Зберігаємо останні зміни в акаунт і закриваємо програму…");
            try { await CloudFlushAsync(); }
            finally
            {
                _quitReady = true;   // whatever happened, the program closes
                Application.Quit();
            }
        }

        void CloudBegin()
        {
            _quitReady = false;
            Application.wantsToQuit += CloudWantsToQuit;
        }

        // The editor is closed (back to the start screen): what is waiting still goes.
        async void CloudEnd()
        {
            Application.wantsToQuit -= CloudWantsToQuit;
            var jobs = _cloudJobs.Values.ToList();
            _cloudEnded = true;
            if (jobs.Count == 0 && !_cloudRunning || !CloudReady || _quitReady || _cloudStopped) return;
            _farewells++;
            try
            {
                while (_cloudRunning) await Task.Yield();
                foreach (var job in jobs) if (VroomCloud.Uid == _cloudUser) await CloudSend(job);   // not to an account that signed in meanwhile
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VRoom] Не збережено в акаунт, піде після наступного запуску: " + e.Message);
            }
            finally
            {
                _farewells--;
            }
        }

        // What an editor that is already closed was still sending: the next one waits for it, so the two do not take each other for strangers.
        static int _farewells;
        static readonly Dictionary<string, Project> Farewells = new Dictionary<string, Project>();

        async Task CloudFarewell()
        {
            for (float until = Now + QuitPatience; _farewells > 0 && Now < until;) await Task.Yield();
            if (this == null) return;
            foreach (var project in _projects)
            {
                if (string.IsNullOrEmpty(project.id) || !Farewells.TryGetValue(project.id, out var last) || last.cloudUid != project.cloudUid || last.revision < project.revision) continue;
                if (last.id != project.id)
                {
                    if (_projects.Exists(p => p.id == last.id)) continue;
                    if (_cloudJobs.TryGetValue(project.id, out var waiting)) { _cloudJobs.Remove(project.id); _cloudJobs[last.id] = waiting; }
                    project.id = last.id;
                }

                project.revision = last.revision;
                project.cloudStamp = last.cloudStamp;
                project.cloudSig = last.cloudSig;
                project.cloudSent = last.cloudSent;
            }

            Farewells.Clear();
        }

        // The headset is taken off or the app goes to the background: the changes go now.
        void OnApplicationPause(bool paused)
        {
            if (!paused) return;
            foreach (var job in _cloudJobs.Values) job.due = 0f;
            CloudTick();
        }

        /// <summary>The account is being deleted: nothing more goes to it. Returns when what was on its way has ended too, so it cannot make a project there after the deletion.</summary>
        public async Task CloudStopAsync()
        {
            _cloudStopped = true;
            _cloudJobs.Clear();
            while (_cloudRunning || _farewells > 0) await Task.Yield();   // a request ends within a minute, with an answer or without
        }

        /// <summary>The account was not deleted: everything goes there again.</summary>
        public void CloudResume()
        {
            _cloudStopped = false;
            _cloudJobs.Clear();
            foreach (var project in _projects) if (CloudMine(project) && CloudHasContent(project)) { project.cloudSig = ""; CloudQueue(project, 0f); }
        }

        // ---------------------------------------------------------------- the headset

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
            CloudQueue(project, 0f);   // without waiting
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
        public bool VrEditing => _carry != null || _loadingModel || CloudUnsent;

        // The open project has a change that is not in the account (being queued is not enough: opening a project queues it too).
        bool CloudUnsent => Ready && !string.IsNullOrEmpty(_projects[_cur].id)
                            && (_cloudSending == _projects[_cur].id || _cloudJobs.ContainsKey(_projects[_cur].id) && SigOf(_projects[_cur]) != _projects[_cur].cloudSig);
    }
}
