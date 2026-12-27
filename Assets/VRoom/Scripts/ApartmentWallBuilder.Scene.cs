using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// A project as a 3D ITKP scene (3d-scene-schema 1.1.0) and back, the format of <c>vroom_projects/{id}.scene</c>.
    /// The editor fields stay in plan space in <c>metadata.properties.vroom</c> (the source of truth); position, rotation and
    /// boundary are the same data in ITKP space (plan (x, y, z) is ITKP (x, y, -z)). See docs/documentation.html.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        const string SceneRoot = "vroom-apartment";
        static readonly string[] SceneNets = { "electrical", "water", "heating-ventilation", "gas", "low-voltage" };

        // Firestore stores no NaN or infinity.
        static float SceneFin(float value) => float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;

        static JObject SceneV3(float x, float y, float z) => new JObject { ["x"] = SceneFin(x), ["y"] = SceneFin(y), ["z"] = SceneFin(z) };
        static JObject SceneYaw(float rad) => new JObject { ["x"] = 0f, ["y"] = SceneFin(Mathf.Sin(rad / 2f)), ["z"] = 0f, ["w"] = SceneFin(Mathf.Cos(rad / 2f)) };
        static JObject SceneAt(float x, float y, float z) => SceneV3(x, y, -z);

        static JArray SceneRect(float w, float h) => new JArray(
            new JObject { ["x"] = 0f, ["y"] = 0f }, new JObject { ["x"] = SceneFin(w), ["y"] = 0f },
            new JObject { ["x"] = SceneFin(w), ["y"] = SceneFin(h) }, new JObject { ["x"] = 0f, ["y"] = SceneFin(h) });

        static JObject SceneObject(string id, string name, string type, string parent, JObject position, JObject rotation, JObject vroom, params string[] tags)
        {
            var o = new JObject
            {
                ["id"] = id,
                ["name"] = string.IsNullOrEmpty(name) ? id : name,
                ["type"] = type,
                ["transform"] = new JObject { ["position"] = position, ["rotation"] = rotation },
                ["metadata"] = new JObject { ["tags"] = new JArray(tags), ["properties"] = new JObject { ["vroom"] = vroom } },
            };
            if (parent != null) o["parentId"] = parent;
            return o;
        }

        static void SceneOpenings(JArray objects, string wallId, Opening[] openings, string pre)
        {
            if (openings == null) return;
            for (int k = 0; k < openings.Length; k++)
            {
                var op = openings[k];
                var vroom = new JObject
                {
                    ["part"] = pre + "opening", ["index"] = k, ["pos"] = SceneFin(op.pos), ["width"] = SceneFin(op.width), ["sill"] = SceneFin(op.sill),
                    ["height"] = SceneFin(op.height), ["window"] = op.window, ["closed"] = op.closed, ["hingeEnd"] = op.hingeEnd, ["swingBack"] = op.swingBack,
                };
                if (!string.IsNullOrEmpty(op.style)) vroom["style"] = op.style;   // the look of a door
                var o = SceneObject(wallId + "-op-" + k, op.window ? "Window" : "Door", op.window ? "WINDOW_FRAME" : "DOOR_FRAME", wallId,
                    SceneV3(op.pos - op.width / 2f, op.window ? op.sill : 0f, 0f), SceneYaw(0f), vroom, "vroom:opening");
                o["boundary"] = SceneRect(op.width, op.height);
                objects.Add(o);
            }
        }

        /// <summary>The corners of the exterior walls: the start of wall 0, then the end of every wall (the chain of <see cref="Points"/>).</summary>
        static List<Vector2> ChainOf(Level p)
        {
            var pts = new List<Vector2> { new Vector2(p.ox, p.oz) };
            float heading = p.h0;
            foreach (var wall in p.walls)
            {
                var dir = new Vector2(Mathf.Cos(heading * Mathf.Deg2Rad), Mathf.Sin(heading * Mathf.Deg2Rad));
                pts.Add(pts[pts.Count - 1] + dir * wall.width);
                heading += 180f - wall.angle;
            }

            if (p.closed && pts.Count > 1) pts[pts.Count - 1] = pts[0];
            return pts;
        }

        static JObject ProjectToScene(Project p, string id, string createdAtIso)
        {
            var objects = new JArray
            {
                SceneObject(SceneRoot, p.name, "GROUP", null, SceneV3(0, 0, 0), SceneYaw(0), new JObject
                {
                    ["format"] = 1, ["floors"] = p.hasUpper ? 2 : 1, ["closed"] = p.closed, ["ox"] = SceneFin(p.ox), ["oz"] = SceneFin(p.oz), ["h0"] = SceneFin(p.h0),
                    ["infraMode"] = p.infraMode, ["coachSeen"] = p.coachSeen,
                    ["infraSig"] = p.infraSig ?? "", ["infraManual"] = p.infraManual,
                    ["finFloor"] = p.finFloor ?? "", ["finWall"] = p.finWall ?? "", ["finCeiling"] = p.finCeiling ?? "", ["finTurn"] = p.finTurn,
                }, "vroom:apartment"),
            };
            SceneFloor(objects, p, SceneRoot, "");
            if (p.hasUpper && p.upper != null && p.stairs != null)
            {
                // the second floor: the same parts with the prefix "upper-" under a group of their own, in the plan space of the floor
                // (heights count from it). An application that knows one floor only skips them.
                float top = 0f;
                foreach (var w in p.walls) top = Mathf.Max(top, w.height);
                float lift = (top < 1f ? InnerHeight : top) + Slab;
                var u = p.upper;
                objects.Add(SceneObject(SceneUpper, "2 поверх", "GROUP", SceneRoot, SceneV3(0, lift, 0), SceneYaw(0), new JObject
                {
                    ["part"] = "upper", ["closed"] = u.closed, ["ox"] = SceneFin(u.ox), ["oz"] = SceneFin(u.oz), ["h0"] = SceneFin(u.h0),
                    ["infraMode"] = u.infraMode, ["infraSig"] = u.infraSig ?? "", ["infraManual"] = u.infraManual,
                    ["finFloor"] = u.finFloor ?? "", ["finWall"] = u.finWall ?? "", ["finCeiling"] = u.finCeiling ?? "", ["finTurn"] = u.finTurn,
                }, "vroom:floor"));
                SceneFloor(objects, u, SceneUpper, "upper-");
                var st = p.stairs;
                objects.Add(SceneObject("stairs", "Stairs", "OTHER", SceneRoot, SceneAt(st.x, 0, st.z), SceneYaw(st.angle * Mathf.Deg2Rad), new JObject
                {
                    ["part"] = "stairs", ["shape"] = st.shape, ["x"] = SceneFin(st.x), ["z"] = SceneFin(st.z), ["angle"] = SceneFin(st.angle),
                    ["width"] = SceneFin(st.width), ["mirror"] = st.mirror, ["steep"] = st.steep,
                }, "vroom:stairs"));
            }

            return new JObject
            {
                ["schemaVersion"] = "1.1.0",
                ["sceneId"] = id,
                ["createdAt"] = createdAtIso,
                ["updatedAt"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                ["units"] = "meters",
                ["coordinateSystem"] = "right-handed-y-up",
                ["origin"] = new JObject { ["position"] = SceneV3(0, 0, 0), ["rotation"] = SceneYaw(0) },
                ["metadata"] = new JObject { ["tags"] = new JArray("vroom"), ["properties"] = new JObject { ["vroom"] = new JObject { ["format"] = 1 } } },
                ["objects"] = objects,
            };
        }

        const string SceneUpper = "vroom-upper";

        // The walls, rooms, furniture, networks and coverings of one floor.
        static void SceneFloor(JArray objects, Level p, string root, string pre)
        {
            var pts = ChainOf(p);
            float heading = p.h0;
            for (int i = 0; i < p.walls.Count; i++)
            {
                var w = p.walls[i];
                float len = Vector2.Distance(pts[i], pts[i + 1]);
                var o = SceneObject(pre + "wall-" + i, "Wall " + (i + 1), "WALL_FACE", root, SceneAt(pts[i].x, 0, pts[i].y), SceneYaw(heading * Mathf.Deg2Rad),
                    new JObject { ["part"] = pre + "exterior", ["index"] = i, ["width"] = SceneFin(w.width), ["height"] = SceneFin(w.height), ["angle"] = SceneFin(w.angle) },
                    "vroom:wall", "exterior");
                o["boundary"] = SceneRect(Mathf.Max(len, 0.01f), w.height);
                objects.Add(o);
                SceneOpenings(objects, pre + "wall-" + i, w.openings, pre);
                heading += 180f - w.angle;
            }

            var inner = p.inner ?? new List<Inner>();
            for (int i = 0; i < inner.Count; i++)
            {
                var w = inner[i];
                float len = new Vector2(w.x2 - w.x1, w.z2 - w.z1).magnitude;
                var o = SceneObject(pre + "inner-" + i, "Interior wall " + (i + 1), "WALL_FACE", root, SceneAt(w.x1, 0, w.z1), SceneYaw(Mathf.Atan2(w.z2 - w.z1, w.x2 - w.x1)),
                    new JObject
                    {
                        ["part"] = pre + "inner", ["index"] = i, ["x1"] = SceneFin(w.x1), ["z1"] = SceneFin(w.z1), ["x2"] = SceneFin(w.x2), ["z2"] = SceneFin(w.z2),
                        ["height"] = SceneFin(w.height), ["thickness"] = SceneFin(w.thickness),
                    }, "vroom:wall", "interior");
                o["boundary"] = SceneRect(Mathf.Max(len, 0.01f), w.height);
                objects.Add(o);
                SceneOpenings(objects, pre + "inner-" + i, w.openings, pre);
            }

            if (p.closed && p.walls.Count >= 3)
            {
                var contour = new JArray();
                for (int i = 0; i < pts.Count - 1; i++) contour.Add(new JObject { ["x"] = SceneFin(pts[i].x), ["y"] = SceneFin(-pts[i].y) });
                objects.Add(new JObject
                {
                    ["id"] = pre + "floor", ["name"] = "Floor", ["type"] = "FLOOR", ["parentId"] = root,
                    ["transform"] = new JObject { ["position"] = SceneV3(0, 0, 0), ["rotation"] = new JObject { ["x"] = 0.70710678f, ["y"] = 0f, ["z"] = 0f, ["w"] = 0.70710678f } },
                    ["boundary"] = contour,
                    ["metadata"] = new JObject { ["tags"] = new JArray("vroom:derived") },
                });
            }

            var rooms = p.rooms ?? new List<RoomLabel>();
            for (int i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                objects.Add(SceneObject(pre + "room-" + i, r.name, "ROOM", root, SceneAt(r.x, 0, r.z), SceneYaw(0),
                    new JObject { ["part"] = pre + "room", ["index"] = i, ["x"] = SceneFin(r.x), ["z"] = SceneFin(r.z), ["name"] = r.name ?? "" }, "vroom:room"));
            }

            var furniture = p.furniture ?? new List<Piece>();
            for (int i = 0; i < furniture.Count; i++)
            {
                var f = furniture[i];
                var o = SceneObject(pre + "piece-" + i, f.title, "PROP", root, SceneAt(f.x, f.y, f.z), SceneYaw((180f - f.angle) * Mathf.Deg2Rad),
                    new JObject { ["part"] = pre + "piece", ["index"] = i, ["title"] = f.title ?? "", ["url"] = f.url ?? "", ["x"] = SceneFin(f.x), ["y"] = SceneFin(f.y), ["z"] = SceneFin(f.z), ["angle"] = SceneFin(f.angle) },
                    "vroom:piece", "assetra");
                o["asset"] = f.url ?? "";
                objects.Add(o);
            }

            foreach (var it in p.infra ?? new List<InfraItem>())
            {
                objects.Add(SceneObject(pre + "infra-" + it.id, it.kind, "MARKER", root, SceneAt(it.x, it.h, it.z), SceneYaw(Mathf.Atan2(-it.nx, it.nz)),
                    new JObject
                    {
                        ["part"] = pre + "infra", ["id"] = it.id, ["net"] = it.net, ["kind"] = it.kind ?? "", ["x"] = SceneFin(it.x), ["z"] = SceneFin(it.z),
                        ["h"] = SceneFin(it.h), ["nx"] = SceneFin(it.nx), ["nz"] = SceneFin(it.nz), ["w"] = SceneFin(it.w), ["gang"] = it.gang,
                    },
                    "vroom:infra", "net:" + (it.net >= 0 && it.net < SceneNets.Length ? SceneNets[it.net] : it.net.ToString()), "kind:" + it.kind));
            }

            var finRooms = p.finRooms ?? new List<RoomFinish>();
            for (int i = 0; i < finRooms.Count; i++)
            {
                var r = finRooms[i];
                objects.Add(SceneObject(pre + "finish-room-" + i, "finish", "MARKER", root, SceneAt(r.x, 0, r.z), SceneYaw(0),
                    new JObject { ["part"] = pre + "finroom", ["index"] = i, ["x"] = SceneFin(r.x), ["z"] = SceneFin(r.z), ["floor"] = r.floor ?? "", ["wall"] = r.wall ?? "", ["ceiling"] = r.ceiling ?? "", ["turn"] = r.turn }, "vroom:finish"));
            }

            var finWalls = p.finWalls ?? new List<WallFinish>();
            for (int i = 0; i < finWalls.Count; i++)
            {
                var w = finWalls[i];
                objects.Add(SceneObject(pre + "finish-wall-" + i, "finish", "MARKER", root, SceneAt(w.x, 0, w.z), SceneYaw(0),
                    new JObject { ["part"] = pre + "finwall", ["index"] = i, ["x"] = SceneFin(w.x), ["z"] = SceneFin(w.z), ["nx"] = SceneFin(w.nx), ["nz"] = SceneFin(w.nz), ["id"] = w.id ?? "" }, "vroom:finish"));
            }
        }

        // Firestore returns whole numbers as long and others as double; a missing number takes the default.
        static float SceneNum(JToken token, float fallback = 0f)
        {
            if (token == null || token.Type == JTokenType.Null) return fallback;
            try { return Convert.ToSingle((double)token); }
            catch { return fallback; }
        }

        static bool SceneFlag(JToken token) => token != null && token.Type == JTokenType.Boolean && (bool)token;

        static Opening ReadOpening(JObject v) => new Opening
        {
            pos = SceneNum(v["pos"]), width = SceneNum(v["width"], DoorWidth), sill = SceneNum(v["sill"]), height = SceneNum(v["height"], DoorHeight),
            window = SceneFlag(v["window"]), closed = SceneFlag(v["closed"]), hingeEnd = SceneFlag(v["hingeEnd"]), swingBack = SceneFlag(v["swingBack"]),
            style = v["style"]?.Type == JTokenType.String ? (string)v["style"] : "",
        };

        /// <summary>Rebuilds a project from a scene: only the <c>metadata.properties.vroom</c> fields count, everything else is skipped.</summary>
        static Project SceneToProject(JObject scene)
        {
            var parts = new List<(string id, string parent, string name, JObject vroom)>();
            foreach (var item in (scene?["objects"] as JArray) ?? new JArray())
            {
                var vroom = item?["metadata"]?["properties"]?["vroom"] as JObject;
                if (vroom == null) continue;   // the floor, or an object another tool added
                parts.Add(((string)item["id"], (string)item["parentId"], (string)item["name"], vroom));
            }

            var root = parts.FirstOrDefault(x => x.id == SceneRoot);
            if (root.vroom == null) return null;

            var project = new Project
            {
                name = root.name,
                floors = (int)SceneNum(root.vroom["floors"]),   // 0: written by a version that knows one floor only
                closed = SceneFlag(root.vroom["closed"]),
                ox = SceneNum(root.vroom["ox"]), oz = SceneNum(root.vroom["oz"]), h0 = SceneNum(root.vroom["h0"]),
                infraMode = (int)SceneNum(root.vroom["infraMode"]),
                coachSeen = SceneFlag(root.vroom["coachSeen"]),
                infraSig = (string)root.vroom["infraSig"] ?? "", infraManual = SceneFlag(root.vroom["infraManual"]),
                finFloor = (string)root.vroom["finFloor"] ?? "", finWall = (string)root.vroom["finWall"] ?? "", finCeiling = (string)root.vroom["finCeiling"] ?? "",
                finTurn = root.vroom["finTurn"] == null ? 1 : (int)SceneNum(root.vroom["finTurn"]),
            };
            ReadFloor(parts, project, "");

            var upper = parts.FirstOrDefault(x => x.id == SceneUpper).vroom;
            var stairs = parts.FirstOrDefault(x => (string)x.vroom["part"] == "stairs").vroom;
            if (upper != null && stairs != null)
            {
                project.hasUpper = true;
                project.upper = new Level
                {
                    closed = SceneFlag(upper["closed"]), ox = SceneNum(upper["ox"]), oz = SceneNum(upper["oz"]), h0 = SceneNum(upper["h0"]),
                    infraMode = (int)SceneNum(upper["infraMode"]), infraSig = (string)upper["infraSig"] ?? "", infraManual = SceneFlag(upper["infraManual"]),
                    finFloor = (string)upper["finFloor"] ?? "", finWall = (string)upper["finWall"] ?? "", finCeiling = (string)upper["finCeiling"] ?? "",
                    finTurn = upper["finTurn"] == null ? 1 : (int)SceneNum(upper["finTurn"]),
                };
                ReadFloor(parts, project.upper, "upper-");
                project.stairs = new Stairs
                {
                    shape = Mathf.Clamp((int)SceneNum(stairs["shape"], 2f), 0, 2), x = SceneNum(stairs["x"]), z = SceneNum(stairs["z"]),
                    angle = SceneNum(stairs["angle"]), width = Mathf.Clamp(SceneNum(stairs["width"], 0.9f), 0.7f, 1.6f), mirror = SceneFlag(stairs["mirror"]), steep = SceneFlag(stairs["steep"]),
                };
            }

            return project;
        }

        static void ReadFloor(List<(string id, string parent, string name, JObject vroom)> parts, Level project, string pre)
        {
            int Index(JObject v) => (int)SceneNum(v["index"]);
            var openings = new Dictionary<string, List<Opening>>();
            foreach (var x in parts.Where(x => (string)x.vroom["part"] == pre + "opening").OrderBy(x => Index(x.vroom)))
            {
                if (x.parent == null) continue;
                if (!openings.TryGetValue(x.parent, out var list)) openings[x.parent] = list = new List<Opening>();
                list.Add(ReadOpening(x.vroom));
            }

            Opening[] OpeningsOf(string wallId) => openings.TryGetValue(wallId, out var list) ? list.ToArray() : null;

            foreach (var x in parts.Where(x => (string)x.vroom["part"] == pre + "exterior").OrderBy(x => Index(x.vroom)))
            {
                project.walls.Add(new Wall { width = SceneNum(x.vroom["width"]), height = SceneNum(x.vroom["height"], 2.7f), angle = SceneNum(x.vroom["angle"], 90f), openings = OpeningsOf(x.id) });
            }

            foreach (var x in parts.Where(x => (string)x.vroom["part"] == pre + "inner").OrderBy(x => Index(x.vroom)))
            {
                var v = x.vroom;
                project.inner.Add(new Inner { x1 = SceneNum(v["x1"]), z1 = SceneNum(v["z1"]), x2 = SceneNum(v["x2"]), z2 = SceneNum(v["z2"]), height = SceneNum(v["height"], 2.7f), thickness = SceneNum(v["thickness"], 0.12f), openings = OpeningsOf(x.id) });
            }

            foreach (var x in parts.Where(x => (string)x.vroom["part"] == pre + "room").OrderBy(x => Index(x.vroom)))
            {
                project.rooms.Add(new RoomLabel { x = SceneNum(x.vroom["x"]), z = SceneNum(x.vroom["z"]), name = (string)x.vroom["name"] ?? x.name });
            }

            foreach (var x in parts.Where(x => (string)x.vroom["part"] == pre + "piece").OrderBy(x => Index(x.vroom)))
            {
                var v = x.vroom;
                project.furniture.Add(new Piece { title = (string)v["title"] ?? x.name, url = (string)v["url"], x = SceneNum(v["x"]), y = SceneNum(v["y"]), z = SceneNum(v["z"]), angle = SceneNum(v["angle"]) });
            }

            foreach (var x in parts.Where(x => (string)x.vroom["part"] == pre + "infra").OrderBy(x => SceneNum(x.vroom["id"])))
            {
                var v = x.vroom;
                project.infra.Add(new InfraItem { id = (int)SceneNum(v["id"]), net = (int)SceneNum(v["net"]), kind = (string)v["kind"], x = SceneNum(v["x"]), z = SceneNum(v["z"]), h = SceneNum(v["h"]), nx = SceneNum(v["nx"]), nz = SceneNum(v["nz"]), w = SceneNum(v["w"]), gang = (int)SceneNum(v["gang"]) });
            }

            foreach (var x in parts.Where(x => (string)x.vroom["part"] == pre + "finroom").OrderBy(x => Index(x.vroom)))
            {
                var v = x.vroom;
                project.finRooms.Add(new RoomFinish { x = SceneNum(v["x"]), z = SceneNum(v["z"]), floor = (string)v["floor"] ?? "", wall = (string)v["wall"] ?? "", ceiling = (string)v["ceiling"] ?? "", turn = (int)SceneNum(v["turn"]) });
            }

            foreach (var x in parts.Where(x => (string)x.vroom["part"] == pre + "finwall").OrderBy(x => Index(x.vroom)))
            {
                var v = x.vroom;
                project.finWalls.Add(new WallFinish { x = SceneNum(v["x"]), z = SceneNum(v["z"]), nx = SceneNum(v["nx"]), nz = SceneNum(v["nz"]), id = (string)v["id"] ?? "" });
            }
        }
    }
}
