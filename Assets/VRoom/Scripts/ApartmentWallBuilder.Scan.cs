using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// A room measured from a 3D scan becomes a project: its walls, its doors and windows, its radiators and lamps. Large furniture is
    /// not copied from the scan: a model of the catalog of about the same size is put in its place, and when there is none, nothing.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        /// <summary>Makes a project of a scanned room and opens it. Gives back the name of the project.</summary>
        public string CreateProjectFromScan(string name, RoomScan scan)
        {
            Save();
            name = string.IsNullOrWhiteSpace(name) ? "Кімната зі скана" : name.Trim();
            string free = name;
            for (int n = 2; _projects.Exists(p => p.name == free); n++) free = name + " " + n;
            var project = new Project { name = free, cloudCopy = true, closed = true };
            ScanWalls(project, scan);
            _projects.Add(project);
            OpenProject(_projects.Count - 1, false);
            _infraSeen = ScanFixtures(scan);
            _message = "Кімнату зі скана «" + free + "» побудовано.";
            Save();
            return free;
        }

        // The scan has the inner surfaces of the walls, a plan has their middle lines.
        void ScanWalls(Project project, RoomScan scan)
        {
            int n = scan.Walls.Count;
            var corner = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                var a = scan.Walls[(i + n - 1) % n];
                var b = scan.Walls[i];
                float ka = Vector2.Dot(a.normal, a.a) - thickness * 0.5f, kb = Vector2.Dot(b.normal, b.a) - thickness * 0.5f;
                float det = a.normal.x * b.normal.y - a.normal.y * b.normal.x;
                corner[i] = Mathf.Abs(det) < 0.05f ? b.a - b.normal * (thickness * 0.5f) : new Vector2(ka * b.normal.y - a.normal.y * kb, a.normal.x * kb - ka * b.normal.x) / det;
            }

            float Heading(int i) { var d = corner[(i + 1) % n] - corner[i]; return Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg; }
            project.ox = corner[0].x;
            project.oz = corner[0].y;
            project.h0 = Heading(0);
            for (int i = 0; i < n; i++)
            {
                var w = scan.Walls[i];
                float shift = Vector2.Dot(w.a - corner[i], w.dir);
                var openings = scan.Openings.Where(o => o.wall == i).OrderBy(o => o.from).Select(o => new Opening
                {
                    pos = shift + (o.from + o.to) * 0.5f, width = o.to - o.from, sill = o.window ? o.bottom : 0f, height = o.top - o.bottom, window = o.window,
                    closed = !o.window, style = o.window ? null : o.open ? "classic" : DoorLike(o.color), hingeEnd = !o.window && o.hingeAtEnd, swingBack = !o.window && !o.inward,
                }).ToArray();
                project.walls.Add(new Wall { width = Vector2.Distance(corner[i], corner[(i + 1) % n]), height = scan.Height, angle = 180f - Mathf.DeltaAngle(Heading(i), Heading((i + 1) % n)), openings = openings });
            }

            foreach (var (lo, hi) in scan.Columns) project.inner.Add(ScanColumn(scan, lo, hi));
            var middle = Inside(scan);
            project.rooms.Add(new RoomLabel { x = middle.x, z = middle.y, name = "Кімната" });
        }

        // A post is a short inner wall that is as thick as it is long. An inner wall is built on to an outer one that it points at from less
        // than 1.3 m, so a post points along the side of the room where there is none.
        static Inner ScanColumn(RoomScan scan, Vector2 lo, Vector2 hi)
        {
            Vector2 middle = (lo + hi) * 0.5f, half = (hi - lo) * 0.5f;
            bool Free(Vector2 way) => Enumerable.Range(0, 15).All(i => scan.InRoom(middle + way * (i * 0.1f)) && scan.InRoom(middle - way * (i * 0.1f)));
            bool alongX = Free(Vector2.right * (1f + half.x)), alongZ = !alongX && Free(Vector2.up * (1f + half.y));
            Vector2 a = alongZ ? new Vector2(middle.x, lo.y) : new Vector2(lo.x, middle.y), b = alongZ ? new Vector2(middle.x, hi.y) : new Vector2(hi.x, middle.y);
            // a wall that is higher than the outer ones never goes on to them
            return new Inner { x1 = a.x, z1 = a.y, x2 = b.x, z2 = b.y, height = scan.Height + (alongX || alongZ ? 0f : 0.02f), thickness = (alongZ ? half.x : half.y) * 2f };
        }

        /// <summary>The door of the program that is most like the one in the scan: a grey, a white, a light wooden or the plain brown one.</summary>
        public static string DoorLike(Color c)
        {
            Color.RGBToHSV(c, out _, out float strong, out float light);
            if (strong < 0.12f && light < 0.68f) return "modern";
            if (strong < 0.35f && light > 0.5f) return "classic";
            return light > 0.75f ? "scandi" : "";
        }

        // A point of the room away from its walls.
        static Vector2 Inside(RoomScan scan)
        {
            Vector2 lo = scan.Walls[0].a, hi = lo, best = lo;
            foreach (var w in scan.Walls) { lo = Vector2.Min(lo, w.a); hi = Vector2.Max(hi, w.a); }
            float most = -1f;
            for (int i = 1; i < 20; i++)
                for (int j = 1; j < 20; j++)
                {
                    var p = new Vector2(Mathf.Lerp(lo.x, hi.x, i / 20f), Mathf.Lerp(lo.y, hi.y, j / 20f));
                    if (!scan.InRoom(p)) continue;
                    float near = scan.Walls.Min(w => DistanceToSegment(p, w.a, w.b));
                    if (near > most) { most = near; best = p; }
                }

            return best;
        }

        static List<InfraItem> ScanFixtures(RoomScan scan)
        {
            var seen = new List<InfraItem>();
            foreach (var r in scan.Radiators)
            {
                var w = scan.Walls[r.wall];
                var p = w.a + w.dir * ((r.from + r.to) * 0.5f) - w.normal * 0.01f;
                seen.Add(new InfraItem { kind = "radiator", x = p.x, z = p.y, nx = w.normal.x, nz = w.normal.y, w = r.to - r.from });
            }

            foreach (var l in scan.Lamps) seen.Add(new InfraItem { kind = "lamp", x = l.x, z = l.y });
            return seen;
        }

        // ---------------------------------------------------------------- furniture of the catalog in the places of the scanned one

        /// <summary>What became of the furniture and the mirrors of a scan.</summary>
        public sealed class ScanFurniture
        {
            public readonly List<string> Placed = new List<string>();    // titles of the models
            public readonly List<string> Absent = new List<string>();    // what the catalog has no similar model for, with its size
            public readonly List<string> NoRoom = new List<string>();    // titles of similar models that do not fit in
            public bool Offline;                                         // the catalog did not open
        }

        struct ScanWish { public string name, word; public int letters; public float width, deep, height, bottom; public RoomScan.Thing thing; public RoomScan.Hole mirror; }

        /// <summary>Puts models of the catalog where the furniture of the scan stands. Only models of the same kind and about the same size.</summary>
        public async Task<ScanFurniture> FurnishFromScan(RoomScan scan)
        {
            var result = new ScanFurniture();
            var wishes = new List<ScanWish>();
            foreach (var t in scan.Things)
            {
                if (t.kind == RoomScan.ThingKind.Kitchen) { result.Absent.Add("кухонні тумби " + ScanMetres(t.Width) + " × " + ScanMetres(t.Deep) + " м"); continue; }   // a kitchen is put together of many pieces
                var (name, word, letters) = t.kind switch
                {
                    RoomScan.ThingKind.Wardrobe => ("шафа", "шаф", 1),
                    RoomScan.ThingKind.Fridge => ("холодильник", "холодильник", 0),
                    RoomScan.ThingKind.Table => ("стіл", "стіл", 0),
                    RoomScan.ThingKind.Sofa => ("диван", "диван", 0),
                    RoomScan.ThingKind.Bedside => ("прикроватна тумба", "прикроватн", 1),
                    RoomScan.ThingKind.Cabinet => ("низька тумба", "тумб", 1),
                    RoomScan.ThingKind.Dresser => ("комод", "комод", 0),
                    _ => ("ліжко", "ліжк", 1),
                };
                wishes.Add(new ScanWish { name = name, word = word, letters = letters, width = t.Width, deep = t.Deep, height = t.height, thing = t });
            }

            foreach (var m in scan.Mirrors) wishes.Add(new ScanWish { name = "дзеркало", word = "дзеркал", letters = 1, width = m.to - m.from, height = m.top - m.bottom, bottom = m.bottom, mirror = m });
            if (wishes.Count == 0) return result;

            int project = _cur, floor = _floorIndex, token = _set.token;
            bool Left() => this == null || project != _cur || floor != _floorIndex || token != _set.token;   // the token changes when everything is erased
            try { if (_remoteCatalog == null) _remoteCatalog = await AssetraCatalog.LoadAsync(); }
            catch (Exception e) { Debug.LogWarning("VRoom scan: the catalog did not open: " + e.Message); result.Offline = true; return result; }

            var models = new Dictionary<string, GameObject>();   // one of every model, to measure it
            try
            {
                foreach (var wish in wishes)
                {
                    var alike = new List<(float cost, bool turned, AssetraCatalog.Item item)>();
                    foreach (var item in _remoteCatalog)
                    {
                        if (!TitleHasWord(item.Title, wish.word, wish.letters) || Fold(item.Category).Contains("кавярн")) continue;   // the coffee shop has its own furniture
                        if (!models.TryGetValue(item.Id, out var model))
                        {
                            try { model = await LoadPiece(item.Title, item.PlayUrl); }
                            catch (Exception e) { Debug.LogWarning("VRoom scan: «" + item.Title + "» did not load: " + e.Message); }
                            if (Left()) { if (this != null && model != null) { _info.Remove(model); Destroy(model); } return result; }
                            if (model != null) model.SetActive(false);
                            models[item.Id] = model;
                        }

                        if (model == null) continue;
                        var size = _info[model].Local.size;
                        float cost = wish.mirror != null ? Unlike(size.x, wish.width) + Unlike(size.y, wish.height) : Unlike(size.x, wish.width) + Unlike(size.z, wish.deep);
                        // a table has no front and a bed may stand with its side to the wall
                        float across = wish.thing?.kind == RoomScan.ThingKind.Table || wish.thing?.kind == RoomScan.ThingKind.Bed && !wish.thing.sure ? Unlike(size.z, wish.width) + Unlike(size.x, wish.deep) : float.PositiveInfinity;
                        if (wish.thing?.kind == RoomScan.ThingKind.Bed) across += 0.25f;   // a wide bed is about square: its head is at its wall
                        if (wish.thing?.kind == RoomScan.ThingKind.Table) { cost += Unlike(size.y, wish.height); across += Unlike(size.y, wish.height); }
                        if (!float.IsInfinity(Mathf.Min(cost, across))) alike.Add((Mathf.Min(cost, across), across < cost, item));
                    }

                    if (alike.Count == 0)
                    {
                        result.Absent.Add(wish.name + " " + ScanMetres(wish.width) + " × " + ScanMetres(wish.mirror != null ? wish.height : wish.deep) + " м");
                        continue;
                    }

                    alike.Sort((a, b) => a.cost.CompareTo(b.cost));
                    bool placed = false;
                    foreach (var (_, turned, item) in alike)   // the most similar one that fits in
                    {
                        var piece = await LoadPiece(item.Title, item.PlayUrl);   // downloaded already
                        if (Left()) { if (this != null && piece != null) { _info.Remove(piece); Destroy(piece); } return result; }
                        if (piece == null) continue;
                        placed = ScanStand(piece, scan, wish, turned);
                        if (placed) { AddPiece(piece); result.Placed.Add(item.Title); break; }
                        _info.Remove(piece);
                        Destroy(piece);
                    }

                    if (!placed) result.NoRoom.Add(alike[0].item.Title);
                }
            }
            finally
            {
                if (this != null) foreach (var model in models.Values) if (model != null) { _info.Remove(model); Destroy(model); }
            }

            Save();
            Version++;
            return result;
        }

        public static string ScanMetres(float f) => f.ToString("0.0#", System.Globalization.CultureInfo.GetCultureInfo("uk-UA"));

        // How far a size is from the wanted one; too far = not similar at all.
        static float Unlike(float size, float wanted)
        {
            float off = Mathf.Abs(size - wanted);
            return off > Mathf.Max(0.27f, wanted * 0.3f) ? float.PositiveInfinity : off / wanted;
        }

        // Stands the piece where the scanned one is, moved a little when something is in the way: along the wall behind it, or anywhere when it
        // stands in the middle of the room.
        bool ScanStand(GameObject piece, RoomScan scan, ScanWish wish, bool turned)
        {
            const float gap = 0.025f;   // the covering of a wall is as thick as this
            int wall = wish.mirror != null ? wish.mirror.wall : wish.thing.wall;
            var w = scan.Walls[wall];
            var size = _info[piece].Local.size;
            float width = turned ? size.z : size.x, deep = turned ? size.x : size.z;
            float yaw = Mathf.Atan2(w.normal.x, w.normal.y) * Mathf.Rad2Deg;
            if (turned) yaw += wish.thing.from < w.length - wish.thing.to ? 90f : -90f;   // the head of a bed goes to the nearer corner
            float middle = wish.mirror != null ? (wish.mirror.from + wish.mirror.to) * 0.5f : (wish.thing.from + wish.thing.to) * 0.5f;
            float back = wish.thing != null && wish.thing.near > 0f ? (wish.thing.near + wish.thing.far - deep) * 0.5f : gap;
            float half = width * 0.5f + gap;
            bool inside = wish.thing != null && wish.thing.near > 0f;
            if (!inside && half * 2f > w.length) return false;
            if (!inside) middle = Mathf.Clamp(middle, half, w.length - half);
            var aside = new List<Vector2>();   // along the wall and away from it
            if (!inside) for (int i = 0; i <= 32; i++) aside.Add(new Vector2((i + 1) / 2 * 0.025f * (i % 2 == 0 ? 1f : -1f), 0f));
            else
            {
                for (int i = -10; i <= 10; i++) for (int j = -10; j <= 10; j++) aside.Add(new Vector2(i, j) * 0.05f);
                aside.Sort((a, b) => a.sqrMagnitude.CompareTo(b.sqrMagnitude));
            }

            // better a little aside from a door and out of the way of its leaf, but a thing may stand right beside it, as in the scan
            foreach (var (beside, swing) in new[] { (0.1f, true), (0f, true), (0f, false) })
                foreach (var move in aside)
                {
                    float along = middle + move.x, behind = back + move.y;
                    if (!inside && (along < half || along > w.length - half) || behind < gap) continue;
                    var p = w.a + w.dir * along + w.normal * (behind + deep * 0.5f);
                    piece.transform.SetPositionAndRotation(new Vector3(p.x, wish.mirror != null ? wish.bottom : 0f, p.y), Quaternion.Euler(0f, yaw, 0f));
                    if (CanStand(piece, out _) && ClearOfOpenings(piece, out _, beside, swing)) return true;
                }

            return false;
        }
    }
}
