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

        /// <summary>May everyone with the id open this project? Null when the account cannot tell now.</summary>
        public async Task<bool?> SharedAsync()
        {
            string id = ProjectId;
            if (!CloudReady || id.Length == 0) return null;
            try
            {
                var remote = await VroomCloud.GetAsync(id);
                return remote == null ? (bool?)null : remote.Shared;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VRoom] Не вдалося дізнатися про доступ до проєкту: " + e.Message);
                return null;
            }
        }

        /// <summary>Opens the project for everyone with its id, or closes it again. Returns what went wrong, or null.</summary>
        public async Task<string> ShareAsync(bool on)
        {
            if (!Ready) return "Спочатку відкрийте проєкт.";
            if (!CloudReady) return "Увійдіть в акаунт: за ID відкриваються лише проєкти з акаунта.";
            var project = _projects[_cur];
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
                return remote.scene == null ? (null, "Цей проєкт не вдалося прочитати.") : (remote, null);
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

        /// <summary>Opens a project found by its id: a project of one's own as it is, somebody else's as a new copy in this account.</summary>
        public bool OpenShared(RemoteProject remote)
        {
            var project = ProjectOf(remote);
            if (project == null) return false;
            int index = _projects.FindIndex(p => p.id == remote.id);
            bool mine = remote.ownerUid == VroomCloud.Uid;
            if (mine && index >= 0 && !_projects[index].cloudOnly) { OpenProject(index); return true; }
            if (mine)
            {
                if (index >= 0) _projects[index] = project;
                else { _projects.Add(project); index = _projects.Count - 1; }
                OpenProject(index);
                return true;
            }

            string name = string.IsNullOrWhiteSpace(project.name) ? "Проєкт за ID" : project.name.Trim();
            project.name = name;
            for (int n = 2; _projects.Exists(p => p.name == project.name); n++) project.name = name + " " + n;
            project.id = NewProjectId();
            project.revision = 0;
            project.createdMs = VroomCloud.NowMs;
            project.cloudStamp = project.cloudSig = project.cloudSent = "";
            project.coachSeen = true;
            _projects.Add(project);
            CloudQueue(project, 0f);
            OpenProject(_projects.Count - 1);
            _message = "Це ваша копія проєкту: зміни в ній не торкнуться оригіналу.";
            _error = false;
            Version++;
            return true;
        }
    }
}
