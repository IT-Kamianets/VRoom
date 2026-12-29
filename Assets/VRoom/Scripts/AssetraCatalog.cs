using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using ITKamianets.Engine.Firebase;
using UnityEngine;
using UnityEngine.Networking;

namespace VRoom
{
    /// <summary>
    /// The models of Assetra that are meant for VRoom. Assetra and VRoom share one Firebase project: the Assetra site keeps every
    /// model as a document of the Firestore collection <c>assets</c> (a title, pictures, the GLB file, an optional light GLB and
    /// the slug of the Assetra collection it belongs to). The models of the collection <c>vroom</c> are the ones VRoom shows.
    /// The documents are readable by anyone, so the catalog needs no sign-in.
    /// </summary>
    public static class AssetraCatalog
    {
        public class Item
        {
            public string Id, Title, Category, CollectionId, ModelUrl, LowModelUrl, ImageUrl;

            /// <summary>The light (low-poly) version when the author uploaded one, else the full model.</summary>
            public string PlayUrl => Application.isMobilePlatform && !string.IsNullOrEmpty(LowModelUrl) ? LowModelUrl : ModelUrl;   // the headset gets the light model, a computer the full-quality one
        }

        /// <summary>The slug of the Assetra collection whose models are shown in VRoom.</summary>
        public const string CollectionSlug = "vroom";

        // The Firestore REST answers, as far as the catalog reads them.
        [Serializable] class FsString { public string stringValue; }
        [Serializable] class FsStrings { public FsString[] values; }
        [Serializable] class FsArray { public FsStrings arrayValue; }
        [Serializable] class FsFields { public FsString title, category, collection, model, modelLow, slug; public FsArray images, tags; }
        [Serializable] class FsDocument { public string name; public FsFields fields; }
        [Serializable] class FsPage { public FsDocument[] documents; public string nextPageToken; }

        const string DefaultProject = "vroom-8ef42";
        const int MaxPages = 10;   // 300 models a page

        static string Root
        {
            get
            {
                var project = EngineFirebase.Current?.Config?.ProjectId;
                return "https://firestore.googleapis.com/v1/projects/" + (string.IsNullOrEmpty(project) ? DefaultProject : project) + "/databases/(default)/documents";
            }
        }

        static string KeyParameter
        {
            get
            {
                var key = EngineFirebase.Current?.Config?.ApiKey;
                return string.IsNullOrEmpty(key) ? "" : "key=" + UnityWebRequest.EscapeURL(key);
            }
        }

        static string IdOf(FsDocument document)
        {
            var name = document?.name ?? "";
            return name.Substring(name.LastIndexOf('/') + 1);
        }

        static string First(FsArray array)
        {
            var values = array?.arrayValue?.values;
            return values != null && values.Length > 0 ? values[0]?.stringValue ?? "" : "";
        }

        static string Join(FsArray array)
        {
            var values = array?.arrayValue?.values;
            if (values == null) return "";
            var parts = new List<string>();
            foreach (var value in values) if (!string.IsNullOrEmpty(value?.stringValue) && !value.stringValue.StartsWith("coffee:", StringComparison.Ordinal)) parts.Add(value.stringValue);   // "coffee:…" says to the coffee shop game what the model is, not to people
            return string.Join(", ", parts);
        }

        static readonly Dictionary<string, string> DeviceUrl = new Dictionary<string, string>();   // either version of a model -> the one this device plays

        /// <summary>The version of a model this device plays: a piece saved with the light file gets the full one on a computer and the other way round.</summary>
        public static string ForDevice(string url) => url != null && DeviceUrl.TryGetValue(url, out var best) ? best : url;

        /// <summary>True once <see cref="LoadAsync"/> has run, so <see cref="ForDevice"/> knows the models.</summary>
        public static bool DeviceUrlsKnown => DeviceUrl.Count > 0;

        /// <summary>All models of the Assetra collection <see cref="CollectionSlug"/>.</summary>
        public static async Task<List<Item>> LoadAsync()
        {
            var items = new List<Item>();
            var key = KeyParameter;
            string token = null;
            for (int page = 0; page < MaxPages; page++)
            {
                var url = Root + "/assets?pageSize=300" + (token == null ? "" : "&pageToken=" + UnityWebRequest.EscapeURL(token)) + (key == "" ? "" : "&" + key);
                var list = JsonUtility.FromJson<FsPage>(await Send("GET", url, null));
                if (list?.documents != null)
                {
                    foreach (var document in list.documents)
                    {
                        var f = document?.fields;
                        if (f == null) continue;
                        var collection = f.collection?.stringValue ?? "";
                        var model = f.model?.stringValue ?? "";
                        if (model == "" || collection != CollectionSlug) continue;
                        var category = f.category?.stringValue ?? "";
                        var tags = Join(f.tags);
                        items.Add(new Item
                        {
                            Id = IdOf(document),
                            Title = f.title?.stringValue ?? "Модель",
                            Category = tags == "" ? category : category + ", " + tags,
                            CollectionId = collection,
                            ModelUrl = model,
                            LowModelUrl = f.modelLow?.stringValue ?? "",
                            ImageUrl = First(f.images),
                        });
                    }
                }

                token = list?.nextPageToken;
                if (string.IsNullOrEmpty(token)) break;
            }

            items.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase));
            foreach (var item in items)
            {
                DeviceUrl[item.ModelUrl] = item.PlayUrl;
                if (!string.IsNullOrEmpty(item.LowModelUrl)) DeviceUrl[item.LowModelUrl] = item.PlayUrl;
            }

            return items;
        }

        static async Task<string> Send(string method, string url, string body)
        {
            using (var request = new UnityWebRequest(url, method))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                if (body != null)
                {
                    request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                    request.SetRequestHeader("Content-Type", "application/json");
                }

                var operation = request.SendWebRequest();
                while (!operation.isDone) await Task.Yield();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    var text = request.downloadHandler?.text ?? "";
                    throw new Exception("Assetra: " + request.error + (text.Length > 0 ? " " + text.Substring(0, Math.Min(160, text.Length)) : ""));
                }

                return request.downloadHandler.text;
            }
        }
    }
}
