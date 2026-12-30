using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ITKamianets.Engine.Firebase;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// A project for another person: its owner lets everyone who has the project id look at it (the field <c>visibility</c> of
    /// <c>vroom_projects</c> is "link"). Nobody else may change it, so whoever opens it by the id in VRoom gets a copy of their
    /// own; another program, such as the coffee shop game, reads the project itself.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        static readonly Regex IdPattern = new Regex("(?<![0-9a-zA-Z])[0-9a-fA-F]{32}(?![0-9a-zA-Z])");

        /// <summary>The project id in what a person pasted: the id itself, or a link that has it. Null when there is none.</summary>
        public static string FindProjectId(string text)
        {
            var match = IdPattern.Match(text ?? "");
            return match.Success ? match.Value.ToLowerInvariant() : null;
        }

        /// <summary>
        /// May everyone with the id open this project? Null when the account cannot tell now. A project that was just made goes to
        /// the account first, where it may turn out to be an empty one that is already there: then its id is another one.
        /// </summary>
        public async Task<(string Id, bool? Shared)> SharedAsync(string id)
        {
            var project = ProjectWithId(id);
            if (!CloudReady || project == null) return (id, null);
            if (project.revision == 0) await CloudFlushAsync();
            try
            {
                var remote = await VroomCloud.GetAsync(project.id);
                return (project.id, remote?.Shared);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VRoom] Не вдалося дізнатися про доступ до проєкту: " + e.Message);
                return (project.id, null);
            }
        }

        /// <summary>Remembers the open project; the function tells its number in the list later, when another one may be open, or -1 when it is gone.</summary>
        public Func<int> FollowOpenProject()
        {
            var project = Ready ? _projects[_cur] : null;
            return () =>
            {
                int index = _projects.IndexOf(project);
                return index >= 0 || string.IsNullOrEmpty(project?.id) ? index : _projects.FindIndex(p => p.id == project.id);   // a newer version from the account has taken its place
            };
        }

        Project ProjectWithId(string id) => string.IsNullOrEmpty(id) ? null : _projects.Find(p => p.id == id);

        /// <summary>Opens the project with this id (not simply the open one: the agent may have opened another) for everyone who has the id, or closes it again. Returns what went wrong, or null.</summary>
        public async Task<string> ShareAsync(string id, bool on)
        {
            var project = ProjectWithId(id);
            if (project == null) return "Цього проєкту вже немає у списку. Закрийте вікно й відкрийте його знову.";
            if (!CloudReady) return "Увійдіть в акаунт: за ID відкриваються лише проєкти з акаунта.";
            if (project.draft) return "Спочатку дайте проєкту назву і збережіть його.";
            Save();
            CloudQueue(project, 0f);
            await CloudFlushAsync();   // the project has to be in the account first
            if (this == null) return null;
            if (string.IsNullOrEmpty(project.id) || project.revision == 0) return "Проєкт ще не в акаунті. Перевірте інтернет і спробуйте ще раз.";
            try
            {
                await VroomCloud.SetSharedAsync(project.id, on);
                return null;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VRoom] Не вдалося змінити доступ до проєкту: " + e.Message);
                return "Не вдалося змінити доступ. Перевірте інтернет і спробуйте ще раз.";
            }
        }

        /// <summary>Reads the project with this id (or a link with it). The problem is a sentence for the person, or null.</summary>
        public static async Task<(RemoteProject Project, string Problem)> FindSharedAsync(string text)
        {
            string id = FindProjectId(text);
            if (id == null) return (null, "Це не схоже на ID проєкту: у ньому 32 літери й цифри.");
            if (!VroomCloud.Ready) return (null, "Увійдіть в акаунт, щоб відкрити проєкт за ID.");
            try
            {
                var remote = await VroomCloud.GetAsync(id);
                if (remote == null) return (null, "Проєкту з таким ID немає.");
                return CanOpen(remote) ? (remote, null) : (null, "Цей проєкт не вдалося прочитати.");
            }
            catch (FirebaseException e) when (e.Status == 403)
            {
                return (null, "Цей проєкт закритий. Попросіть власника увімкнути доступ за ID.");
            }
            catch (Exception)
            {
                return (null, "Немає зв'язку з акаунтом. Перевірте інтернет і спробуйте ще раз.");
            }
        }

        /// <summary>Is there an apartment in it that <see cref="OpenShared"/> can open? Asked while the person can still choose another project.</summary>
        public static bool CanOpen(RemoteProject remote)
        {
            try { return ProjectOf(remote) != null; }
            catch (Exception e)
            {
                Debug.LogWarning("[VRoom] Не вдалося прочитати проєкт: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Opens a project found by its id: a project of one's own as it is, somebody else's as a new copy in this account.
        /// With a copy name it is a template: everybody gets a copy with this name, its owner too.
        /// </summary>
        public bool OpenShared(RemoteProject remote, string copyName = null)
        {
            var project = ProjectOf(remote);
            if (project == null) return false;
            bool template = !string.IsNullOrWhiteSpace(copyName);
            if (!template && remote.ownerUid == VroomCloud.Uid)
            {
                TakeDownloaded(project, out int index);
                OpenProject(index, false);
                return true;
            }

            string name = template ? copyName.Trim() : string.IsNullOrWhiteSpace(project.name) ? "Проєкт за ID" : project.name.Trim();
            project.name = name;
            for (int n = 2; _projects.Exists(p => p.name == project.name); n++) project.name = name + " " + n;
            project.id = NewProjectId();
            project.revision = 0;
            project.createdMs = VroomCloud.NowMs;
            project.cloudStamp = project.cloudSig = project.cloudSent = "";
            project.cloudCopy = true;
            project.coachSeen = true;
            _projects.Add(project);
            CloudQueue(project, 0f);
            OpenProject(_projects.Count - 1);
            _message = template ? "Готовий проєкт тепер серед ваших: змінюйте його як завгодно." : "Це ваша копія проєкту: зміни в ній не торкнуться оригіналу.";
            _error = false;
            Version++;
            return true;
        }
    }
}
