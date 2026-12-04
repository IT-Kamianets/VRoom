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
    /// The models of Assetra that are meant for VRoom. Assetra and VRoom share one Firebase project: the Assetra site keeps the
    /// collections of its authors in Firestore <c>collections</c> (a collection marked "also in VRoom" has <c>vroom = true</c>)
    /// and the models in <c>models</c> (a title, a preview picture and the address of the GLB file). Both are readable by
    /// anyone, so the catalog needs no sign-in.
    /// </summary>
    public static class AssetraCatalog
    {
        public class Item
        {
            public string Id, Title, Category, CollectionId, ModelUrl, LowModelUrl, ImageUrl;

            /// <summary>The light (low-poly) version when the author uploaded one, else the full model.</summary>
            public string PlayUrl => string.IsNullOrEmpty(LowModelUrl) ? ModelUrl : LowModelUrl;
        }

        // The Firestore REST answers, as far as the catalog reads them.
        [Serializable] class FsString { public string stringValue; }
        [Serializable] class FsBool { public bool booleanValue; }
        [Serializable] class FsFields { public FsString title, category, collectionId, modelUrl, lowModelUrl, imageUrl; public FsBool vroom; }
        [Serializable] class FsDocument { public string name; public FsFields fields; }
        [Serializable] class FsRow { public FsDocument document; }
        [Serializable] class FsRows { public FsRow[] items; }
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

        /// <summary>All models of the collections marked "also in VRoom".</summary>
        public static async Task<List<Item>> LoadAsync()
        {
            // 1. the collections that are shown in VRoom
            const string query = "{\"structuredQuery\":{\"from\":[{\"collectionId\":\"collections\"}],\"where\":{\"fieldFilter\":{\"field\":{\"fieldPath\":\"vroom\"},\"op\":\"EQUAL\",\"value\":{\"booleanValue\":true}}}}}";
            var key = KeyParameter;
            var answer = await Send("POST", Root + ":runQuery" + (key == "" ? "" : "?" + key), query);
            var rows = JsonUtility.FromJson<FsRows>("{\"items\":" + answer + "}");
            var collections = new HashSet<string>();
            if (rows?.items != null)
            {
                foreach (var row in rows.items)
                {
                    if (row?.document != null && !string.IsNullOrEmpty(row.document.name)) collections.Add(IdOf(row.document));
                }
            }

            var items = new List<Item>();
            if (collections.Count == 0) return items;

            // 2. their models
            string token = null;
            for (int page = 0; page < MaxPages; page++)
            {
                var url = Root + "/models?pageSize=300" + (token == null ? "" : "&pageToken=" + UnityWebRequest.EscapeURL(token)) + (key == "" ? "" : "&" + key);
                var list = JsonUtility.FromJson<FsPage>(await Send("GET", url, null));
                if (list?.documents != null)
                {
                    foreach (var document in list.documents)
                    {
                        var f = document?.fields;
                        if (f == null) continue;
                        var collection = f.collectionId?.stringValue ?? "";
                        var model = f.modelUrl?.stringValue ?? "";
                        if (model == "" || !collections.Contains(collection)) continue;
                        items.Add(new Item
                        {
                            Id = IdOf(document),
                            Title = f.title?.stringValue ?? "Модель",
                            Category = f.category?.stringValue ?? "",
                            CollectionId = collection,
                            ModelUrl = model,
                            LowModelUrl = f.lowModelUrl?.stringValue ?? "",
                            ImageUrl = f.imageUrl?.stringValue ?? "",
                        });
                    }
                }

                token = list?.nextPageToken;
                if (string.IsNullOrEmpty(token)) break;
            }

            items.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase));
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
