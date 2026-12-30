using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ITKamianets.Engine.Firebase;
using UnityEngine;
using UnityEngine.Networking;

namespace VRoom
{
    /// <summary>
    /// Ready projects that everybody can start from. Each one is an ordinary project in <c>vroom_projects</c> that is open to
    /// everyone who has its id, so any account can read it, and whoever chooses it gets a copy of their own.
    /// The list is a file of the website (<c>docs/templates/templates.json</c>): a new template appears without a new version of VRoom.
    /// </summary>
    public static class ProjectTemplates
    {
        [Serializable]
        public class Item
        {
            public string id;
            public string title;     // the name of the copy, too
            public string about;
            public string picture;   // a file next to the list
        }

        [Serializable]
        class ListFile { public Item[] templates; }

        const string Site = "https://vroom.itkamianets.com/templates/";

        /// <summary>The most templates the windows have room for.</summary>
        public const int MaxShown = 6;

        // Used until the list of the website is read, and when it cannot be read.
        static List<Item> _items = new List<Item>
        {
            new Item { id = "7c6fce2805c44fdfa53f0bb134f8a6ce", title = "1-кімнатна квартира", about = "40 м²: спальня, санвузол,\nкухня-вітальня, балкон", picture = "flat-1.jpg" },
            new Item { id = "e26bfac54a4548ef85ebfaa6d0abc3c9", title = "2-кімнатна квартира", about = "65 м²: спальня, дитяча,\nкухня-вітальня, балкон", picture = "flat-2.jpg" },
            new Item { id = "2bb5e5a944674f14b2a5a8686d761a59", title = "3-кімнатна квартира", about = "76 м²: спальня, дві дитячі,\nкухня-вітальня, балкон", picture = "flat-3.jpg" },
        };

        static bool _read;
        static readonly Dictionary<string, Texture2D> Pictures = new Dictionary<string, Texture2D>();

        /// <summary>The templates known now.</summary>
        public static IReadOnlyList<Item> Items => _items;

        /// <summary>Reads the list of the website once. True when it changed what <see cref="Items"/> has.</summary>
        public static async Task<bool> RefreshAsync()
        {
            if (_read) return false;
            try
            {
                using (var request = UnityWebRequest.Get(Site + "templates.json"))
                {
                    if (!await Send(request)) return false;
                    _read = true;
                    var found = new List<Item>();
                    foreach (var item in JsonUtility.FromJson<ListFile>(request.downloadHandler.text)?.templates ?? new Item[0])
                    {
                        if (item == null || string.IsNullOrWhiteSpace(item.title)) continue;
                        item.id = ApartmentWallBuilder.FindProjectId(item.id);
                        if (item.id != null && found.Count < MaxShown) found.Add(item);
                    }

                    if (found.Count == 0 || Same(found, _items)) return false;
                    _items = found;
                    return true;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VRoom] Не вдалося прочитати список готових проєктів: " + e.Message);
                return false;
            }
        }

        static bool Same(List<Item> a, List<Item> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].id != b[i].id || a[i].title != b[i].title || a[i].about != b[i].about || a[i].picture != b[i].picture) return false;
            return true;
        }

        /// <summary>The picture of a template, or null when there is none now.</summary>
        public static async Task<Texture2D> PictureAsync(Item item)
        {
            string file = item.picture ?? "";
            if (file.Length == 0 || file.Contains("/") || file.Contains("\\")) return null;   // only files next to the list
            if (Pictures.TryGetValue(file, out var known) && known != null) return known;
            try
            {
                using (var request = UnityWebRequestTexture.GetTexture(Site + UnityWebRequest.EscapeURL(file), true))
                {
                    if (!await Send(request)) return null;
                    return Pictures[file] = DownloadHandlerTexture.GetContent(request);
                }
            }
            catch (Exception)
            {
                return null;   // the template works without its picture
            }
        }

        static async Task<bool> Send(UnityWebRequest request)
        {
            request.timeout = 10;
            var sending = request.SendWebRequest();
            while (!sending.isDone) await Task.Yield();
            return request.result == UnityWebRequest.Result.Success;
        }

        /// <summary>Reads the project of a template. The problem is a sentence for the person, or null.</summary>
        public static async Task<(RemoteProject Project, string Problem)> FindAsync(Item item)
        {
            const string closed = "Цей готовий проєкт зараз недоступний. Виберіть інший.";
            if (!VroomCloud.Ready) return (null, "Увійдіть в акаунт, щоб узяти готовий проєкт.");
            try
            {
                var remote = await VroomCloud.GetAsync(item.id);
                return ApartmentWallBuilder.CanOpen(remote) ? (remote, null) : (null, closed);
            }
            catch (FirebaseException e) when (e.Status == 403)
            {
                return (null, closed);
            }
            catch (Exception)
            {
                return (null, "Немає зв'язку з акаунтом. Перевірте інтернет і спробуйте ще раз.");
            }
        }
    }
}
