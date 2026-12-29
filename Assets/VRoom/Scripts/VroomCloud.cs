using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ITKamianets.Engine.Firebase;
using Newtonsoft.Json.Linq;
using UnityEngine.Networking;

namespace VRoom
{
    /// <summary>A project as <c>vroom_projects/{id}</c> keeps it (see docs/documentation.html, "Project document").</summary>
    public class RemoteProject
    {
        public string id;
        public string name;
        public string ownerUid;
        public JObject scene;          // null in a list
        public long revision;
        public long createdAt;
        public long updatedAt;         // ms since 1970-01-01 UTC
        public string updatedBy;
        public string app;
        public string visibility;      // "link": everyone who has the id may read the project; anything else: only its owner (and the viewers of its listing)
        public bool Shared => visibility == "link";
        public string updateTime;      // Firestore's own stamp of the document: the precondition of the next save
    }

    /// <summary>
    /// Cloud Firestore access for <c>vroom_projects</c>: the player's projects are listed with a query on <c>ownerUid</c>, and a
    /// save checks the revision the project had when it was opened (a project may also be changed in the web editor).
    /// The package client has no queries and no write preconditions, so this talks to the REST API itself.
    /// VRoom never writes <c>listingId</c> of an existing project and never touches <c>vroom_listings</c>.
    /// </summary>
    public static class VroomCloud
    {
        public const string Collection = "vroom_projects";
        public const string AppName = "vroom";

        public static bool Ready => EngineFirebase.Current != null && EngineFirebase.Current.Auth.IsSignedIn;
        public static string Uid => EngineFirebase.Current?.Auth.Uid;

        static string Root => "https://firestore.googleapis.com/v1/projects/" + EngineFirebase.Current.Config.ProjectId + "/databases/(default)/documents";

        public static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        /// <summary>The ISO 8601 text of a millisecond time: sorts as text, like the stamps the headset compares.</summary>
        public static string IsoOf(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("o");

        // ---------------------------------------------------------------- calls

        /// <summary>The project, or null when it does not exist.</summary>
        public static async Task<RemoteProject> GetAsync(string id)
        {
            try
            {
                var doc = await Send("GET", Root + "/" + Collection + "/" + Uri.EscapeDataString(id));
                return ToProject((JObject)doc);
            }
            catch (FirebaseException e) when (e.Status == 404)
            {
                return null;
            }
        }

        /// <summary>The signed-in player's projects, newest first, without their scenes.</summary>
        public static async Task<List<RemoteProject>> ListMineAsync(int limit = 200)
        {
            var query = new JObject
            {
                ["structuredQuery"] = new JObject
                {
                    ["from"] = new JArray(new JObject { ["collectionId"] = Collection }),
                    ["where"] = new JObject
                    {
                        ["fieldFilter"] = new JObject
                        {
                            ["field"] = new JObject { ["fieldPath"] = "ownerUid" },
                            ["op"] = "EQUAL",
                            ["value"] = new JObject { ["stringValue"] = Uid },
                        },
                    },
                    ["orderBy"] = new JArray(new JObject { ["field"] = new JObject { ["fieldPath"] = "updatedAt" }, ["direction"] = "DESCENDING" }),
                    ["select"] = new JObject { ["fields"] = new JArray(new[] { "name", "ownerUid", "revision", "createdAt", "updatedAt", "updatedBy", "app" }.Select(f => new JObject { ["fieldPath"] = f })) },
                    ["limit"] = limit,
                },
            };

            var list = new List<RemoteProject>();
            var answer = await Send("POST", Root + ":runQuery", query);
            foreach (var item in (JArray)answer)
            {
                if (item["document"] is JObject doc) list.Add(ToProject(doc));
            }

            return list;
        }

        /// <summary>
        /// Saves the scene as revision <c>openedRevision + 1</c>, only if the project still has the revision it had when it was
        /// opened. Returns the saved state (new revision, time), or null when the other app saved in between (the caller reloads).
        /// The save belongs to one account (<paramref name="uid"/>, or the one signed in at the start): it fails when another one signs in before it is sent.
        /// </summary>
        public static async Task<RemoteProject> SaveAsync(string id, string name, JObject scene, long openedRevision, string uid = null)
        {
            uid = uid ?? Uid;
            var current = await GetAsync(id);
            if (current != null && current.revision != openedRevision) return null;

            long now = NowMs;
            long revision = openedRevision + 1;
            var data = new JObject
            {
                ["name"] = name,
                ["scene"] = scene,
                ["revision"] = revision,
                ["updatedAt"] = now,
                ["updatedBy"] = uid,
                ["app"] = AppName,
            };
            var fields = new List<string> { "name", "scene", "revision", "updatedAt", "updatedBy", "app" };
            string precondition;
            if (current == null)
            {
                data["ownerUid"] = uid;
                data["listingId"] = JValue.CreateNull();
                data["createdAt"] = now;
                fields.AddRange(new[] { "ownerUid", "listingId", "createdAt" });
                precondition = "currentDocument.exists=false";
            }
            else
            {
                // the document must be the very one that was read: a save from the web editor in between fails the call
                precondition = "currentDocument.updateTime=" + Uri.EscapeDataString(current.updateTime);
            }

            var mask = string.Join("&", fields.Select(f => "updateMask.fieldPaths=" + Uri.EscapeDataString(f)));
            var url = Root + "/" + Collection + "/" + Uri.EscapeDataString(id) + "?" + mask + "&" + precondition;
            try
            {
                await Send("PATCH", url, new JObject { ["fields"] = ToFields(data) }, uid);
            }
            catch (FirebaseException e) when (e.Status == 409 || e.Status == 400 && e.Message.IndexOf("precondition", StringComparison.OrdinalIgnoreCase) >= 0 || e.Status == 412)
            {
                return null;
            }

            return new RemoteProject { id = id, name = name, ownerUid = current?.ownerUid ?? uid, revision = revision, updatedAt = now, updatedBy = uid, app = AppName };
        }

        /// <summary>Lets everyone who has the id read the project, or only its owner again. The apartment and its revision stay as they are.</summary>
        public static async Task SetSharedAsync(string id, bool shared)
        {
            var url = Root + "/" + Collection + "/" + Uri.EscapeDataString(id) + "?updateMask.fieldPaths=visibility&currentDocument.exists=true";
            await Send("PATCH", url, new JObject { ["fields"] = ToFields(new JObject { ["visibility"] = shared ? "link" : "private" }) });
        }

        public static async Task DeleteAsync(string id)
        {
            try
            {
                await Send("DELETE", Root + "/" + Collection + "/" + Uri.EscapeDataString(id));
            }
            catch (FirebaseException e) when (e.Status == 404)
            {
            }
        }

        // ---------------------------------------------------------------- the chat of a project
        // The conversation lives with the OpenUnity project (openunity_projects/{id}/messages), the same place the OpenUnity site
        // and the phone read, so a question asked in VRoom shows up there and the other way round.

        const string ChatProjects = "openunity_projects";

        static JObject FieldEquals(string field, string value) => new JObject
        {
            ["fieldFilter"] = new JObject
            {
                ["field"] = new JObject { ["fieldPath"] = field },
                ["op"] = "EQUAL",
                ["value"] = new JObject { ["stringValue"] = value },
            },
        };

        /// <summary>The id of the OpenUnity project linked to this VRoom project (its vroomId), or null when there is none.</summary>
        public static async Task<string> ChatProjectIdAsync(string vroomId)
        {
            var query = new JObject
            {
                ["structuredQuery"] = new JObject
                {
                    ["from"] = new JArray(new JObject { ["collectionId"] = ChatProjects }),
                    ["where"] = new JObject { ["compositeFilter"] = new JObject { ["op"] = "AND", ["filters"] = new JArray(FieldEquals("ownerId", Uid), FieldEquals("vroomId", vroomId)) } },
                    ["limit"] = 1,
                },
            };

            var answer = await Send("POST", Root + ":runQuery", query);
            foreach (var item in (JArray)answer)
            {
                if (!(item["document"] is JObject doc)) continue;
                var name = (string)doc["name"];
                return name.Substring(name.LastIndexOf('/') + 1);
            }

            return null;
        }

        /// <summary>The messages of the project, oldest first. Each has id, role (user or assistant), blocks and createdAt.</summary>
        public static async Task<List<JObject>> ChatLoadAsync(string chatProjectId)
        {
            var answer = await Send("GET", Root + "/" + ChatProjects + "/" + Uri.EscapeDataString(chatProjectId) + "/messages?orderBy=createdAt&pageSize=300");
            var list = new List<JObject>();
            foreach (var doc in (answer["documents"] as JArray) ?? new JArray())
            {
                var data = FromFields(doc["fields"] as JObject);
                var name = (string)doc["name"];
                data["id"] = name.Substring(name.LastIndexOf('/') + 1);
                list.Add(data);
            }

            return list;
        }

        public static async Task ChatSaveAsync(string chatProjectId, string id, string role, JArray blocks, long createdAt)
        {
            var data = new JObject { ["role"] = role, ["blocks"] = blocks, ["createdAt"] = createdAt };
            var url = Root + "/" + ChatProjects + "/" + Uri.EscapeDataString(chatProjectId) + "/messages/" + Uri.EscapeDataString(id);
            await Send("PATCH", url, new JObject { ["fields"] = ToFields(data) });
        }

        // ---------------------------------------------------------------- JSON <-> Firestore values

        static RemoteProject ToProject(JObject doc)
        {
            var name = (string)doc["name"] ?? "";
            var data = FromFields(doc["fields"] as JObject);
            return new RemoteProject
            {
                id = name.Substring(name.LastIndexOf('/') + 1),
                name = (string)data["name"],
                ownerUid = (string)data["ownerUid"],
                scene = data["scene"] as JObject,
                revision = data["revision"]?.Type == JTokenType.Null || data["revision"] == null ? 0 : (long)data["revision"],
                createdAt = data["createdAt"] == null || data["createdAt"].Type == JTokenType.Null ? 0 : (long)data["createdAt"],
                updatedAt = data["updatedAt"] == null || data["updatedAt"].Type == JTokenType.Null ? 0 : (long)data["updatedAt"],
                updatedBy = (string)data["updatedBy"],
                app = (string)data["app"],
                visibility = (string)data["visibility"],
                updateTime = (string)doc["updateTime"],
            };
        }

        static JObject ToFields(JObject data)
        {
            var fields = new JObject();
            foreach (var property in data.Properties()) fields[property.Name] = ToValue(property.Value);
            return fields;
        }

        static JObject ToValue(JToken token)
        {
            switch (token?.Type ?? JTokenType.Null)
            {
                case JTokenType.Null:
                case JTokenType.Undefined:
                    return new JObject { ["nullValue"] = null };
                case JTokenType.Boolean:
                    return new JObject { ["booleanValue"] = token };
                case JTokenType.Integer:
                    return new JObject { ["integerValue"] = token.ToString() };
                case JTokenType.Float:
                    return new JObject { ["doubleValue"] = token };
                case JTokenType.Array:
                    return new JObject { ["arrayValue"] = new JObject { ["values"] = new JArray(token.Select(ToValue)) } };
                case JTokenType.Object:
                    return new JObject { ["mapValue"] = new JObject { ["fields"] = ToFields((JObject)token) } };
                default:
                    return new JObject { ["stringValue"] = token.ToString() };
            }
        }

        static JObject FromFields(JObject fields)
        {
            var data = new JObject();
            if (fields == null) return data;
            foreach (var property in fields.Properties()) data[property.Name] = FromValue((JObject)property.Value);
            return data;
        }

        static JToken FromValue(JObject value)
        {
            var property = value.Properties().FirstOrDefault();
            if (property == null) return JValue.CreateNull();
            var inner = property.Value;
            switch (property.Name)
            {
                case "nullValue": return JValue.CreateNull();
                case "integerValue": return long.Parse((string)inner, System.Globalization.CultureInfo.InvariantCulture);
                case "doubleValue": return (double)inner;
                case "arrayValue": return new JArray(((inner["values"] as JArray) ?? new JArray()).Select(item => FromValue((JObject)item)));
                case "mapValue": return FromFields(inner["fields"] as JObject);
                default: return inner.DeepClone();
            }
        }

        // ---------------------------------------------------------------- transport

        static async Task<JToken> Send(string method, string url, JObject body = null, string uid = null)
        {
            var token = await EngineFirebase.Current.Auth.GetIdTokenAsync();
            if (uid != null && Uid != uid) throw new InvalidOperationException("Запит належить акаунту, з якого вже вийшли.");
            var request = new UnityWebRequest(url, method) { downloadHandler = new DownloadHandlerBuffer(), timeout = 60 };   // a connection that died must not hold up the next save for ever
            if (body != null)
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body.ToString(Newtonsoft.Json.Formatting.None)));
                request.SetRequestHeader("Content-Type", "application/json");
            }

            request.SetRequestHeader("Authorization", "Bearer " + token);

            var completion = new TaskCompletionSource<JToken>();
            request.SendWebRequest().completed += _ =>
            {
                try
                {
                    var text = request.downloadHandler.text;
                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        completion.SetResult(string.IsNullOrEmpty(text) ? new JObject() : ParseJson(text));
                    }
                    else
                    {
                        completion.SetException(new FirebaseException(request.responseCode, ErrorMessage(text) ?? request.error));
                    }
                }
                catch (Exception e)
                {
                    completion.SetException(e);
                }
                finally
                {
                    request.Dispose();
                }
            };

            return await completion.Task;
        }

        // Dates stay text: Newtonsoft would turn "updateTime" into a DateTime and lose the exact stamp the next save must send back.
        static JToken ParseJson(string text)
        {
            using (var reader = new Newtonsoft.Json.JsonTextReader(new System.IO.StringReader(text)) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None })
            {
                return JToken.ReadFrom(reader);
            }
        }

        static string ErrorMessage(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            try
            {
                var parsed = ParseJson(text);
                var error = (parsed is JArray array ? array.FirstOrDefault() : parsed)?["error"];
                return error?.Type == JTokenType.Object ? (string)error["message"] + " (" + (string)error["status"] + ")" : (string)error;   // the status (FAILED_PRECONDITION ...) tells a lost revision race
            }
            catch
            {
                return text;
            }
        }
    }
}
