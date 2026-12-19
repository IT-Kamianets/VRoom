using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ITKamianets.Engine.Firebase;

namespace VRoom
{
    [Serializable]
    public class ProjectInfo
    {
        public string id;
        public string name;
        public string createdAt;
    }

    [Serializable]
    public class ProjectList
    {
        public List<ProjectInfo> items = new List<ProjectInfo>();
    }

    /// <summary>
    /// The signed-in player's VRoom projects: the documents of <c>vroom_projects</c> whose <c>ownerUid</c> is the player (the
    /// shared project format of docs/documentation.html, also opened by the web editor). The room itself is saved by the editor
    /// (ApartmentWallBuilder.Cloud.cs); here a project is created, listed and deleted. The old list in
    /// <c>users/{uid}/progress/projects</c> is still kept up to date for builds that read it.
    /// </summary>
    public class ProjectStore
    {
        private const string LegacyKey = "projects";
        private const int MaxNameLength = 40;

        private readonly EngineFirebase _firebase;

        public ProjectStore(EngineFirebase firebase)
        {
            _firebase = firebase;
        }

        public List<ProjectInfo> Items { get; } = new List<ProjectInfo>();

        public async Task LoadAsync()
        {
            var remote = await VroomCloud.ListMineAsync();
            Items.Clear();
            foreach (var project in remote)
            {
                Items.Add(new ProjectInfo { id = project.id, name = project.name, createdAt = VroomCloud.IsoOf(project.createdAt) });
            }

            Items.Sort((a, b) => string.CompareOrdinal(a.createdAt, b.createdAt));   // the screens list the oldest first, like before
        }

        public async Task<ProjectInfo> CreateAsync(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0)
            {
                throw new ArgumentException("Введіть назву проєкту.");
            }

            if (name.Length > MaxNameLength)
            {
                name = name.Substring(0, MaxNameLength);
            }

            var id = Guid.NewGuid().ToString("N");
            var saved = await VroomCloud.SaveAsync(id, name, ApartmentWallBuilder.EmptyScene(id, name), 0);
            if (saved == null) throw new InvalidOperationException("Проєкт з таким кодом уже є.");

            var project = new ProjectInfo { id = id, name = name, createdAt = VroomCloud.IsoOf(saved.updatedAt) };
            Items.Add(project);
            await SaveLegacyAsync();
            return project;
        }

        /// <summary>Renames the account's project with this name; a project made in the editor (not in the account yet) is added under its new name, so the chat sees it.</summary>
        public async Task RenameByNameAsync(string oldName, string newName)
        {
            newName = (newName ?? "").Trim();
            if (newName.Length == 0) return;
            if (newName.Length > MaxNameLength) newName = newName.Substring(0, MaxNameLength);
            var project = Items.Find(p => p.name == oldName);
            if (project == null)
            {
                if (Items.Exists(p => p.name == newName)) return;
                await CreateAsync(newName);
                return;
            }

            project.name = newName;
            await SaveLegacyAsync();   // the account's project takes the name from the editor's next save
        }

        public async Task DeleteByNameAsync(string name)
        {
            var project = Items.Find(p => p.name == name);
            if (project == null) return;
            await DeleteAsync(project.id);
        }

        public async Task DeleteAsync(string id)
        {
            var project = Items.Find(p => p.id == id);
            if (project == null)
            {
                return;
            }

            await VroomCloud.DeleteAsync(id);
            Items.Remove(project);
            await SaveLegacyAsync();
        }

        // The list that builds before the shared format read; a failure here must not fail the real save.
        private async Task SaveLegacyAsync()
        {
            try
            {
                await _firebase.SaveProgressAsync(LegacyKey, new ProjectList { items = new List<ProjectInfo>(Items) });
            }
            catch (Exception)
            {
            }
        }
    }
}
