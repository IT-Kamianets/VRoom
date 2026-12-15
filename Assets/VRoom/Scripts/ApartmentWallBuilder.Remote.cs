using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Furniture put in the apartment by a command from the OpenUnity chat (the openUnity agent calls these methods in the
    /// running game through the Unity Editor). The same rules as by hand: a piece stands inside the apartment, clear of the
    /// walls and of other furniture; it can be undone with Undo and it is saved in the project.
    /// </summary>
    public partial class ApartmentWallBuilder
    {
        /// <summary>"" (nothing yet), "working", "ok: ..." or "error: ...": the result of the last command.</summary>
        public string RemoteStatus { get; private set; } = "";

        List<AssetraCatalog.Item> _remoteCatalog;

        /// <summary>
        /// Puts a model from the Assetra catalog in the apartment. <paramref name="query"/> lists words separated by | (for
        /// example "крісло|armchair"); the first catalog model whose title or category contains one of them is used.
        /// The piece goes to the nearest free place around (x, z), or the middle of the apartment when there is no point.
        /// </summary>
        public void RemotePlace(string query, bool hasPoint, float x, float z, float angle) => RemotePlaceAt(query, "", "", hasPoint, x, z, angle, true);

        /// <summary>
        /// Like <see cref="RemotePlace"/>, but understands the plan: <paramref name="room"/> is the name of a room ("Коридор", "kitchen";
        /// spellings and typos are forgiven) and <paramref name="near"/> says where in it: near a window, a door, a wall, a corner or
        /// the middle. The piece stays in that room, clear of doors, and turns its front to the room when it stands by a wall.
        /// </summary>
        public async void RemotePlaceAt(string query, string room, string near, bool hasPoint, float x, float z, float angle, bool hasAngle)
        {
            // A command that hangs (no network for the catalog or the model) must not block the next ones for ever.
            if (RemoteStatus == "working" && Time.realtimeSinceStartup - _remoteStarted < 60f) { return; }
            _remoteStarted = Time.realtimeSinceStartup;
            RemoteStatus = "working";
            long mine = ++_remoteRun;

            try
            {
                if (!Ready || _walls.Count == 0) { RemoteStatus = "error: Спочатку відкрийте проект і побудуйте стіни квартири."; return; }
                if (_loadingModel || _carry != null) { RemoteStatus = "error: VRoom зараз займається іншими меблями."; return; }

                if (_remoteCatalog == null) _remoteCatalog = await AssetraCatalog.LoadAsync();
                if (this == null) return;

                var item = FindCatalogItem(query, out var instead);
                if (item == null) { RemoteStatus = "error: У каталозі немає моделі за запитом «" + query + "»."; return; }
                var note = instead == null ? "" : " («" + instead + "» у каталозі немає, тому поставлено найближче.)";

                // Where it goes is decided before the model is loaded, so a wrong room name costs nothing.
                int roomIndex = -1;
                string where = "";
                var targets = new List<RemoteTarget>();
                if (!hasPoint)
                {
                    var problem = PlanTargets(room, near, out roomIndex, targets, out where, query);
                    if (problem != null) { RemoteStatus = "error: " + problem; return; }
                }

                var piece = await LoadPiece(item.Title, item.PlayUrl);
                if (this == null || piece == null) return;

                string reason = "";
                bool placed = false;
                if (hasPoint) placed = FindSpot(piece, new Vector2(x, z), angle, out reason);
                else
                {
                    foreach (var target in targets)
                        if (FindSpot(piece, target.point, hasAngle ? angle : target.yaw, out reason, roomIndex, 2))
                        {
                            placed = true;
                            if (target.hasWall) SnapToWall(piece, target.wall);
                            break;
                        }
                    if (!placed && !_remoteSideAsked) placed = FindSpot(piece, roomIndex >= 0 ? _rooms[roomIndex].point : Middle(), hasAngle ? angle : 0f, out reason, roomIndex, 40);
                }

                if (!placed)
                {
                    _info.Remove(piece);
                    Destroy(piece);
                    RemoteStatus = "error: Немає вільного місця для «" + item.Title + "»" + (where.Length > 0 ? " " + where : "") + ": " + reason;
                    return;
                }

                PushUndo();
                _furniture.Add(piece);
                Save();
                _error = false;
                _message = "«" + item.Title + "» поставлено командою з чату.";
                var p = piece.transform.position;
                RemoteStatus = "ok: «" + item.Title + "» стоїть у точці (" + p.x.ToString("0.00", CultureInfo.InvariantCulture) + ", " + p.z.ToString("0.00", CultureInfo.InvariantCulture) + ")" + (where.Length > 0 ? ", " + where : "") + "." + note;
                Version++;
            }
            catch (Exception exception)
            {
                RemoteStatus = "error: " + exception.Message;
            }
            finally
            {
                // Every way out ends the command: the chat waits for "ok:" or "error:" and would wait for ever on "working".
                if (mine == _remoteRun && RemoteStatus == "working") RemoteStatus = "error: Команду перервано, спробуйте ще раз.";
            }
        }

        float _remoteStarted;
        long _remoteRun;

        /// <summary>Removes the last placed piece whose title contains one of the words (separated by |).</summary>
        public void RemoteRemove(string query) => RemoteRemoveIn(query, "");

        /// <summary>
        /// Moves a piece that stands in the apartment: the last one that fits <paramref name="query"/> (in <paramref name="from"/> when
        /// that room is named, else preferably in the target room) goes to <paramref name="room"/> / <paramref name="near"/> as in
        /// <see cref="RemotePlaceAt"/>. When there is no free place the piece stays where it was.
        /// </summary>
        public void RemoteMoveAt(string query, string from, string room, string near) => RemoteMoveAt(query, from, room, near, 0f, false);

        /// <summary>
        /// Like the move above, and it can also turn the piece: <paramref name="turn"/> degrees on top of where it faces (90 = the other
        /// side). With no room and no place the piece turns where it stands.
        /// </summary>
        public void RemoteMoveAt(string query, string from, string room, string near, float turn, bool hasTurn)
        {
            try
            {
                if (!Ready || _walls.Count == 0) { RemoteStatus = "error: Спочатку відкрийте проект і побудуйте стіни квартири."; return; }
                if (_loadingModel || _carry != null) { RemoteStatus = "error: VRoom зараз займається іншими меблями."; return; }
                PrepareInfra();

                int fromIndex = -1, toIndex = -1;
                bool rooms = _gState != null && _rooms.Count > 0;
                if (!string.IsNullOrWhiteSpace(from))
                {
                    fromIndex = rooms ? FindRoomIndex(from) : -1;
                    if (fromIndex < 0) { RemoteStatus = "error: Кімнати «" + from.Trim() + "» немає. На плані: " + RemoteRoomNamesText() + "."; return; }
                }

                var targets = new List<RemoteTarget>();
                var problem = PlanTargets(room, near, out toIndex, targets, out var where, query);
                if (problem != null) { RemoteStatus = "error: " + problem; return; }

                GameObject chosen = null;
                for (int pass = 0; pass < 2 && chosen == null; pass++)
                {
                    for (int i = _furniture.Count - 1; i >= 0; i--)
                    {
                        var piece = _furniture[i];
                        if (piece == null || !_info.TryGetValue(piece, out var info) || !TitleFits(info.Title, query)) continue;
                        int at = rooms ? RoomAtPoint(new Vector2(piece.transform.position.x, piece.transform.position.z)) : -1;
                        if (fromIndex >= 0 && at != fromIndex) continue;
                        if (fromIndex < 0 && pass == 0 && toIndex >= 0 && at != toIndex) continue;   // first look in the target room
                        chosen = piece;
                        break;
                    }
                }

                if (chosen == null) { RemoteStatus = "error: Серед меблів" + (fromIndex >= 0 ? " у кімнаті «" + NameOf(fromIndex) + "»" : "") + " немає «" + query + "»."; return; }

                var oldPosition = chosen.transform.position;
                var oldRotation = chosen.transform.rotation;
                bool placed = false;
                string reason = "";
                float extraTurn = hasTurn ? turn : 0f;
                bool turnOnly = hasTurn && string.IsNullOrWhiteSpace(room) && string.IsNullOrWhiteSpace(near);
                if (turnOnly)
                {
                    // Only a turn was asked: the piece stays where it stands (a little aside when the new side does not fit).
                    var here = new Vector2(oldPosition.x, oldPosition.z);
                    placed = FindSpot(chosen, here, oldRotation.eulerAngles.y + extraTurn, out reason, RoomAtPoint(here), 6);
                    if (!placed) reason = "Після повороту меблі не вміщаються. " + reason;
                }
                else
                {
                    foreach (var target in targets)
                        // A moved piece keeps the way it faces; it turns only when the user asked for a turn.
                        if (FindSpot(chosen, target.point, oldRotation.eulerAngles.y + extraTurn, out reason, toIndex, 2))
                        {
                            placed = true;
                            if (target.hasWall) SnapToWall(chosen, target.wall);
                            break;
                        }
                    if (!placed && !_remoteSideAsked) placed = FindSpot(chosen, toIndex >= 0 ? _rooms[toIndex].point : Middle(), oldRotation.eulerAngles.y + extraTurn, out reason, toIndex, 40);
                }

                if (!placed)
                {
                    chosen.transform.SetPositionAndRotation(oldPosition, oldRotation);
                    RemoteStatus = "error: Немає вільного місця " + where + ": " + reason + " Меблі лишились де були.";
                    return;
                }

                var newPosition = chosen.transform.position;
                float newYaw = chosen.transform.eulerAngles.y;
                chosen.transform.SetPositionAndRotation(oldPosition, oldRotation);   // PushUndo remembers the old place
                PushUndo();
                chosen.transform.SetPositionAndRotation(newPosition, Quaternion.Euler(0f, newYaw, 0f));
                Save();
                _error = false;
                _message = "Меблі переміщено командою з чату.";
                RemoteStatus = "ok: «" + _info[chosen].Title + "» переміщено в точку (" + newPosition.x.ToString("0.00", CultureInfo.InvariantCulture) + ", " + newPosition.z.ToString("0.00", CultureInfo.InvariantCulture) + ")" + (where.Length > 0 ? ", " + where : "") + ".";
                Version++;
            }
            catch (Exception exception)
            {
                RemoteStatus = "error: " + exception.Message;
            }
        }

        /// <summary>Makes sure the project with this name (spelling forgiven) is the open one; opens it when it is not.</summary>
        public void RemoteEnsureProject(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) { RemoteStatus = "ok: "; return; }
            int found = FindProjectIndex(name);
            if (found < 0) { RemoteStatus = "error: Проекту «" + name + "» немає."; return; }
            if (found != _cur) OpenProjectAt(found);
            RemoteStatus = "ok: Відкрито проект «" + _projects[found].name + "».";
        }

        /// <summary>Removes the last placed piece that fits the words; with a room only a piece that stands in that room.</summary>
        public void RemoteRemoveIn(string query, string room) => RemoteRemoveIn(query, room, false);

        // The agent sometimes copies a line of the furniture list ("Білий обідній стіл at 0.95, 2.45"): drop the place, keep the name.
        static string RemoteCleanQuery(string query)
        {
            var parts = new List<string>();
            foreach (var part in (query ?? "").Split('|'))
            {
                var cleaned = System.Text.RegularExpressions.Regex.Replace(part, @"\s*(\bat\b|\bх\b|\bx\b|в точці|у точці)?\s*[\(\[]?\s*-?\d+([.,]\d+)?\s*[,;]\s*-?\d+([.,]\d+)?.*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
                if (cleaned.Length > 0 && !parts.Contains(cleaned)) parts.Add(cleaned);
            }

            return parts.Count > 0 ? string.Join("|", parts) : (query ?? "");
        }

        /// <summary>Removes the last piece that fits the words, or every such piece when <paramref name="all"/> is set.</summary>
        public void RemoteRemoveIn(string query, string room, bool all)
        {
            query = RemoteCleanQuery(query);
            int roomIndex = -1;
            if (!string.IsNullOrWhiteSpace(room))
            {
                PrepareInfra();
                if (_gState == null || _rooms.Count == 0) { RemoteStatus = "error: На плані немає кімнат."; return; }
                roomIndex = FindRoomIndex(room);
                if (roomIndex < 0) { RemoteStatus = "error: Кімнати «" + room.Trim() + "» немає. На плані: " + RemoteRoomNamesText() + "."; return; }
            }

            int removed = 0;
            string lastTitle = "";
            for (int i = _furniture.Count - 1; i >= 0; i--)
            {
                var piece = _furniture[i];
                if (piece == null || !_info.TryGetValue(piece, out var info)) continue;
                if (!TitleFits(info.Title, query)) continue;
                if (roomIndex >= 0 && RoomAtPoint(new Vector2(piece.transform.position.x, piece.transform.position.z)) != roomIndex) continue;
                lastTitle = info.Title;
                DeleteFurniture(piece);
                removed++;
                if (!all) break;
            }

            if (removed > 0)
            {
                RemoteStatus = removed == 1 ? "ok: «" + lastTitle + "» видалено." : "ok: Видалено «" + lastTitle + "»: " + removed + " шт.";
                return;
            }

            RemoteStatus = "error: Серед меблів" + (roomIndex >= 0 ? " у кімнаті «" + NameOf(roomIndex) + "»" : "") + " немає «" + query + "».";
        }

        /// <summary>All projects of the user, one per line: the number, the name, the walls, and which one is open.</summary>
        public string RemoteProjects()
        {
            if (_projects.Count == 0) return "Проектів немає.";
            var text = new StringBuilder();
            for (int i = 0; i < _projects.Count; i++)
            {
                if (i > 0) text.Append('\n');
                text.Append(i + 1).Append(". ").Append(_projects[i].name).Append(" (стін ").Append(WallsIn(i)).Append(')');
                if (i == _cur) text.Append(" [відкрито]");
            }

            return text.ToString();
        }

        /// <summary>Opens the project whose name is (or contains) <paramref name="name"/>.</summary>
        public void RemoteOpenProject(string name)
        {
            int found = FindProjectIndex(name);
            if (found < 0) { RemoteStatus = "error: Проекту «" + name + "» немає."; return; }
            OpenProjectAt(found);
            RemoteStatus = "ok: Відкрито проект «" + _projects[found].name + "».";
        }

        /// <summary>The furniture of the open project, one piece per line: title, x, z, angle.</summary>
        public string RemoteDescribe()
        {
            if (!Ready) return "Проект не відкрито.";
            var text = new StringBuilder();
            text.Append("Проект «").Append(ProjectName).Append("»: стін ").Append(_walls.Count).Append(", меблів ").Append(_furniture.Count).Append('.');
            PrepareInfra();
            if (_gState != null && _rooms.Count > 0)
            {
                text.Append("\nКімнати: ");
                for (int r = 0; r < _rooms.Count; r++)
                {
                    int windows = 0, doors = 0;
                    foreach (var d in _iDoors) if (d.ra == r || d.rb == r) { if (d.window) windows++; else doors++; }
                    if (r > 0) text.Append("; ");
                    text.Append(NameOf(r)).Append(" (").Append(_rooms[r].area.ToString("0.0", CultureInfo.InvariantCulture)).Append(" м², вікон ").Append(windows).Append(", дверей ").Append(doors).Append(')');
                }
            }

            foreach (var piece in _furniture)
            {
                if (piece == null || !_info.TryGetValue(piece, out var info)) continue;
                var p = piece.transform.position;
                text.Append('\n').Append(info.Title).Append(": x ").Append(p.x.ToString("0.00", CultureInfo.InvariantCulture))
                    .Append(", z ").Append(p.z.ToString("0.00", CultureInfo.InvariantCulture))
                    .Append(", кут ").Append(Mathf.Repeat(piece.transform.eulerAngles.y, 360f).ToString("0", CultureInfo.InvariantCulture));
            }

            return text.ToString();
        }

        static string[] Words(string query)
        {
            var list = new List<string>();
            foreach (var word in (query ?? "").Split('|'))
            {
                var w = word.Trim().ToLowerInvariant();
                if (w.Length > 0) list.Add(w);
            }

            return list.ToArray();
        }

        static bool Matches(string text, string[] words)
        {
            var t = (text ?? "").ToLowerInvariant();
            foreach (var w in words) if (t.Contains(w)) return true;
            return false;
        }

        // What the user may call a piece (any spelling, a typo, Russian, English): the beginnings of these words lead to the word
        // that the catalog titles use ("target"). A target also matches the endings of the title word, up to "extra" letters.
        // "instead" is a piece the catalog does not have: the target is the closest one, and the answer says so.
        struct RemoteKind
        {
            public string[] Triggers; public string Target; public int Extra; public string Instead;
            public RemoteKind(string target, int extra, string instead, params string[] triggers) { Triggers = triggers; Target = target; Extra = extra; Instead = instead; }
        }

        static readonly RemoteKind[] RemoteKinds =
        {
            new RemoteKind("крісл", 2, null, "крисл", "кресл", "armchair", "fotel", "kreslo", "krisl"),
            new RemoteKind("крісл", 2, "диван", "диван", "софа", "sofa", "couch", "divan"),
            new RemoteKind("стілець", 1, null, "стилец", "стул", "chair", "stilec"),
            new RemoteKind("стіл", 1, null, "стил", "стол", "table", "desk", "stil", "stol"),
            new RemoteKind("ліжк", 2, null, "лижк", "кроват", "ліжк", "bed", "lizhk", "krovat"),
            new RemoteKind("шаф", 3, null, "шаф", "wardrobe", "closet", "cupboard", "shaf"),
            new RemoteKind("тумб", 6, null, "тумб", "nightstand", "bedside", "tumb"),
            new RemoteKind("холодильник", 3, null, "холодил", "холодыл", "холодиль", "fridge", "refrigerator", "holod"),
            new RemoteKind("кухонн", 1, null, "кухн", "мийк", "мойк", "sink", "kitchen"),
        };

        // Makes spellings alike: і/и/ы/ї, е/є/ё, no apostrophes and signs, lower case.
        static string Fold(string text)
        {
            var sb = new StringBuilder();
            foreach (var c0 in (text ?? "").ToLowerInvariant())
            {
                var c = c0;
                if (c == 'і' || c == 'ї' || c == 'ы') c = 'и';
                else if (c == 'ё' || c == 'є') c = 'е';
                else if (c == 'ъ' || c == 'ь' || c == '\'' || c == '’' || c == '`' || c == 'ʼ') continue;
                if (char.IsLetterOrDigit(c)) sb.Append(c); else sb.Append(' ');
            }

            return sb.ToString();
        }

        // Distance in typed letters (insert, delete, change), to forgive a typo.
        static int RemoteDistance(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }

        // The kind whose name the (folded) word begins with; the longest name wins ("стилець" is a chair, not a table).
        static RemoteKind? BestKind(string w)
        {
            RemoteKind? best = null;
            int bestLength = 0;
            foreach (var kind in RemoteKinds)
                foreach (var trigger in kind.Triggers)
                {
                    var t = Fold(trigger).Trim();
                    if (t.Length > bestLength && w.StartsWith(t, StringComparison.Ordinal)) { best = kind; bestLength = t.Length; }
                }

            return best;
        }

        static bool TitleHasWord(string title, string target, int extra)
        {
            var wanted = Fold(target).Trim();
            foreach (var token in Fold(title).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (token.StartsWith(wanted, StringComparison.Ordinal) && token.Length - wanted.Length <= extra) return true;
            return false;
        }

        AssetraCatalog.Item FindCatalogItem(string query) => FindCatalogItem(query, out _);

        // Does this title fit the words of the query, with the same forgiveness as the catalog search?
        static bool TitleFits(string title, string query)
        {
            // The parts separated by | are alternatives; the words inside a part ("обідній стіл") must all fit.
            foreach (var part in Words(query))
            {
                var parts = Fold(part).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                bool all = true;
                foreach (var w in parts) if (!TitleFitsWord(title, w)) { all = false; break; }
                if (all) return true;
            }

            return false;
        }

        static bool TitleFitsWord(string title, string w)
        {
            // A known name of a piece ("стіл", "стілець") is decided by the longest name it begins with,
            // and must not match other pieces by its letters.
            var best = BestKind(w);
            if (best.HasValue) return TitleHasWord(title, best.Value.Target, best.Value.Extra);

            foreach (var token in Fold(title).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (token.StartsWith(w, StringComparison.Ordinal) || (w.Length >= 4 && token.Length >= 4 && RemoteDistance(w, token) <= 2)) return true;
            return false;
        }

        // The index of the project whose name is, contains or nearly is the wanted name (spelling and typos forgiven), or -1.
        int FindProjectIndex(string name)
        {
            var wanted = Fold(name).Trim();
            if (wanted.Length == 0) return -1;
            for (int i = 0; i < _projects.Count; i++) if (Fold(_projects[i].name).Trim() == wanted) return i;
            for (int i = 0; i < _projects.Count; i++) if (Fold(_projects[i].name).Contains(wanted)) return i;
            int best = -1, bestDistance = int.MaxValue;
            for (int i = 0; i < _projects.Count; i++)
            {
                var d = RemoteDistance(wanted, Fold(_projects[i].name).Trim());
                if (d < bestDistance) { bestDistance = d; best = i; }
            }

            return bestDistance <= Math.Max(1, wanted.Length / 4) ? best : -1;
        }

        /// <summary>
        /// The catalog model for the words in <paramref name="query"/>, forgiving spellings, typos, Russian and English words.
        /// <paramref name="instead"/> is the name of the piece the user asked for when the catalog has only a close one.
        /// </summary>
        AssetraCatalog.Item FindCatalogItem(string query, out string instead)
        {
            instead = null;
            var words = Words(query);
            if (words.Length == 0) return null;

            // 1. The word is, or begins like, a known name of a piece. Exact beginnings win first; only then a typo is forgiven
            //    by the distance to the name (otherwise "стіл" would be taken for the typo of "стул", a chair).
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var word in words)
                {
                    var w = Fold(word).Trim();
                    if (w.Length == 0) continue;
                    var exact = pass == 0 ? BestKind(w) : null;
                    foreach (var kind in RemoteKinds)
                    {
                        bool hit = false;
                        if (pass == 0)
                            hit = exact.HasValue && exact.Value.Target == kind.Target && exact.Value.Instead == kind.Instead;
                        else
                            foreach (var trigger in kind.Triggers)
                            {
                                var t = Fold(trigger).Trim();
                                if (w.Length >= t.Length && t.Length >= 4 && RemoteDistance(w.Substring(0, t.Length), t) <= (t.Length >= 6 ? 2 : 1)) { hit = true; break; }
                            }

                        if (!hit) continue;
                        // A plain "стіл" is the dining table; the marble minimal one only when the user asked for it.
                        if (kind.Target == "стіл")
                        {
                            var asked = Fold(query);
                            bool wantsMinimal = asked.Contains("минимал") || asked.Contains("мармур") || asked.Contains("minimal") || asked.Contains("marble");
                            if (!wantsMinimal)
                                foreach (var item in _remoteCatalog)
                                    if (TitleHasWord(item.Title, kind.Target, kind.Extra) && Fold(item.Title).Contains("обидн")) { instead = kind.Instead; return item; }
                        }

                        foreach (var item in _remoteCatalog)
                            if (TitleHasWord(item.Title, kind.Target, kind.Extra)) { instead = kind.Instead; return item; }
                    }
                }
            }

            // 2. The words as they are, in the title or in the category.
            foreach (var item in _remoteCatalog) if (Matches(item.Title, words)) return item;
            foreach (var item in _remoteCatalog) if (Matches(item.Category, words)) return item;

            // 3. A typo in a word of a title.
            foreach (var word in words)
            {
                var w = Fold(word).Trim();
                if (w.Length < 4) continue;
                foreach (var item in _remoteCatalog)
                    foreach (var token in Fold(item.Title).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                        if (token.Length >= 4 && RemoteDistance(w, token) <= 2) return item;
            }

            return null;
        }

        bool _remoteSideAsked;   // the last plan was "to the left of...": a place far from there would be a wrong answer

        struct RemoteTarget { public Vector2 point; public float yaw; public float score; public Vector2 wall; public bool hasWall; }

        // Pushes a piece that stands by a wall (inward = the direction from the wall into the room) right up to the wall,
        // as far as it still may stand there: no gap between the piece and the wall.
        void SnapToWall(GameObject piece, Vector2 inward)
        {
            var step = new Vector3(inward.x, 0f, inward.y) * 0.04f;
            for (int i = 0; i < 25; i++)
            {
                var before = piece.transform.position;
                piece.transform.position = before - step;
                if (!CanStand(piece, out _) || !ClearOfOpenings(piece, out _)) { piece.transform.position = before; return; }
            }
        }

        // Other names for the rooms (any spelling, Russian, English): the beginnings of the words, folded like Fold does.
        static readonly string[][] RemoteRoomNames =
        {
            new[] { "коридор", "corridor", "hall", "прихож", "передпок", "передн", "хол" },
            new[] { "зал", "living", "гостин", "вітальн", "витальн", "лівінг" },
            new[] { "кухн", "kitchen" },
            new[] { "спальн", "bedroom", "кімнат", "комнат", "room" },
            new[] { "ван", "bath", "санвуз", "туалет", "душ", "wc" },
            new[] { "балкон", "balcony", "лоджі", "лоджи" },
        };

        string RemoteRoomNamesText()
        {
            var names = new List<string>();
            for (int i = 0; i < _rooms.Count; i++) names.Add("«" + NameOf(i) + "»");
            return string.Join(", ", names);
        }

        // The index of the room the words mean (its name, a part of it, a typo, another name for it), or -1.
        int FindRoomIndex(string name)
        {
            var wanted = Fold(name).Trim();
            if (wanted.Length == 0) return -1;
            for (int i = 0; i < _rooms.Count; i++) if (Fold(NameOf(i)).Trim() == wanted) return i;
            for (int i = 0; i < _rooms.Count; i++) if (Fold(NameOf(i)).Contains(wanted)) return i;
            foreach (var group in RemoteRoomNames)
            {
                bool asked = false;
                foreach (var trigger in group) if (wanted.StartsWith(Fold(trigger).Trim(), StringComparison.Ordinal)) { asked = true; break; }
                if (!asked) continue;
                for (int i = 0; i < _rooms.Count; i++)
                    foreach (var trigger in group) if (Fold(NameOf(i)).Contains(Fold(trigger).Trim())) return i;
            }

            int best = -1, bestDistance = int.MaxValue;
            for (int i = 0; i < _rooms.Count; i++)
            {
                var d = RemoteDistance(wanted, Fold(NameOf(i)).Trim());
                if (d < bestDistance) { bestDistance = d; best = i; }
            }

            return bestDistance <= Math.Max(1, wanted.Length / 4) ? best : -1;
        }

        float RemoteDistanceToOpening(Vector2 p, int room, bool window)
        {
            float m = 99f;
            foreach (var d in _iDoors) if (d.window == window && (d.ra == room || d.rb == room)) m = Mathf.Min(m, DistanceToSegment(p, d.a, d.b));
            return m;
        }

        // Turns "Коридор" + "біля вікна" into places to try, best first. Returns the problem to tell the user, or null.
        // The placed piece that the words name ("біля столу", "напроти холодильника"), or null. Pieces that fit
        // excludeQuery (the one being placed or moved) are not taken.
        GameObject RemoteReference(string near, string excludeQuery)
        {
            foreach (var w in Fold(near).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (w.Length < 3) continue;
                var kind = BestKind(w);
                if (!kind.HasValue) continue;
                for (int i = _furniture.Count - 1; i >= 0; i--)
                {
                    var piece = _furniture[i];
                    if (piece == null || !_info.TryGetValue(piece, out var info)) continue;
                    if (!TitleHasWord(info.Title, kind.Value.Target, kind.Value.Extra)) continue;
                    if (!string.IsNullOrWhiteSpace(excludeQuery) && TitleFits(info.Title, excludeQuery)) continue;
                    return piece;
                }
            }

            return null;
        }

        static Bounds RemoteBounds(GameObject piece)
        {
            var renderers = piece.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(piece.transform.position, Vector3.one * 0.6f);
            var b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return b;
        }

        string PlanTargets(string room, string near, out int roomIndex, List<RemoteTarget> targets, out string where, string excludeQuery = null)
        {
            roomIndex = -1;
            where = "";
            _remoteSideAsked = false;
            PrepareInfra();
            if (_gState == null || _rooms.Count == 0) return null;   // no rooms on the plan: the middle of the apartment

            if (!string.IsNullOrWhiteSpace(room))
            {
                roomIndex = FindRoomIndex(room);
                if (roomIndex < 0) return "Кімнати «" + room.Trim() + "» немає. На плані: " + RemoteRoomNamesText() + ".";
                where = "у кімнаті «" + NameOf(roomIndex) + "»";
            }

            var n = Fold(near);

            // "зліва від вікна", "праворуч від столу": the side is the one the camera sees, so it follows where the user looks from.
            string sideWord = RemoteSideWord(n);
            if (sideWord.Length > 0)
            {
                var found = PlanSideTargets(sideWord, n, near, roomIndex, targets, out var sideWhere, excludeQuery);
                if (found)
                {
                    _remoteSideAsked = true;
                    where = (where.Length > 0 ? where + " " : "") + sideWhere;
                    return null;
                }
            }

            string mode = "";
            if (n.Contains("викн") || n.Contains("окн") || n.Contains("window")) mode = "window";
            else if (n.Contains("двер") || n.Contains("door")) mode = "door";
            else if (n.Contains("кут") || n.Contains("угол") || n.Contains("corner")) mode = "corner";
            else if (n.Contains("центр") || n.Contains("середин") || n.Contains("middle") || n.Contains("center")) mode = "center";
            else if (n.Contains("стин") || n.Contains("стен") || n.Contains("wall")) mode = "wall";
            // "біля столу" / "напроти холодильника": the place is given by a piece that already stands in the apartment.
            var reference = (mode.Length == 0 || mode == "wall") ? RemoteReference(near, excludeQuery) : null;
            bool opposite = n.Contains("напрот") || n.Contains("навпрот") || n.Contains("opposite") || n.Contains("across");
            Vector2 referenceCenter = Vector2.zero;
            string referenceTitle = "";
            if (reference != null)
            {
                var rb = RemoteBounds(reference);
                referenceCenter = new Vector2(rb.center.x, rb.center.z);
                referenceTitle = _info[reference].Title;
                if (roomIndex < 0) roomIndex = RoomAtPoint(referenceCenter);
            }

            if (reference != null && !opposite && mode.Length == 0)
            {
                // Around the piece: each side, in the middle and a little to both ends, the front turned to the piece.
                var rb = RemoteBounds(reference);
                var half = new Vector2(rb.extents.x, rb.extents.z);
                var sides = new[] { new Vector2(1f, 0f), new Vector2(-1f, 0f), new Vector2(0f, 1f), new Vector2(0f, -1f) };
                var middle = roomIndex >= 0 ? _rooms[roomIndex].point : referenceCenter;
                foreach (var offset in new[] { 0f, -0.45f, 0.45f })
                    foreach (var side in sides)
                    {
                        var along = new Vector2(-side.y, side.x);
                        float halfSide = Mathf.Abs(side.x) * half.x + Mathf.Abs(side.y) * half.y;
                        float halfAlong = Mathf.Abs(along.x) * half.x + Mathf.Abs(along.y) * half.y;
                        var point = referenceCenter + side * (halfSide + 0.45f) + along * (offset * halfAlong);
                        var toPiece = referenceCenter - point;
                        float score = (offset == 0f ? 0f : 1f) + Vector2.Distance(point, middle) * 0.1f + (roomIndex >= 0 && RoomAtPoint(point) != roomIndex ? 5f : 0f);
                        targets.Add(new RemoteTarget { point = point, yaw = Mathf.Atan2(toPiece.x, toPiece.y) * Mathf.Rad2Deg, score = score });
                    }

                targets.Sort((a, b) => a.score.CompareTo(b.score));
                where = (where.Length > 0 ? where + " " : "") + "біля «" + referenceTitle + "»";
                return null;
            }

            if (reference != null && opposite) mode = "wall";
            if (mode.Length == 0 && roomIndex < 0) return null;   // no wish: the middle of the apartment
            if (mode.Length == 0) mode = "center";

            var rooms = new List<int>();
            if (roomIndex >= 0) rooms.Add(roomIndex); else for (int r = 0; r < _rooms.Count; r++) rooms.Add(r);

            foreach (int r in rooms)
            {
                if (mode == "center") { targets.Add(new RemoteTarget { point = _rooms[r].point, yaw = 0f, score = 0f }); continue; }
                if ((mode == "window" || mode == "door") && RemoteDistanceToOpening(_rooms[r].point, r, mode == "window") > 90f) continue;

                if (mode == "window")
                {
                    // In the middle of each window of the room, the front to the room: these go first.
                    foreach (var d in _iDoors)
                    {
                        if (!d.window || (d.ra != r && d.rb != r)) continue;
                        var inward = d.ra == r ? d.n : -d.n;
                        targets.Add(new RemoteTarget { point = d.mid + inward * 0.45f, yaw = Mathf.Atan2(inward.x, inward.y) * Mathf.Rad2Deg, score = -10f, wall = inward, hasWall = true });
                    }
                }

                foreach (var s in _iSpots[r])
                {
                    float score;
                    float toDoor = RemoteDistanceToOpening(s.p, r, false);
                    if (mode == "window") score = RemoteDistanceToOpening(s.p, r, true) + (toDoor < 0.8f ? 5f : 0f);
                    else if (mode == "door") score = Mathf.Abs(toDoor - 1.2f) + (toDoor < 0.8f ? 5f : 0f);
                    else if (mode == "corner") score = (s.corner ? 0f : 3f) + (toDoor < 0.8f ? 5f : 0f);
                    else if (reference != null && opposite) score = -Vector2.Distance(s.p, referenceCenter) + (toDoor < 0.8f ? 5f : 0f);   // the wall farthest from the piece
                    else score = toDoor < 0.8f ? 5f : 0f;
                    targets.Add(new RemoteTarget { point = s.p + s.n * 0.45f, yaw = Mathf.Atan2(s.n.x, s.n.y) * Mathf.Rad2Deg, score = score, wall = s.n, hasWall = true });
                }
            }

            if ((mode == "window" || mode == "door") && targets.Count == 0)
                return (roomIndex >= 0 ? "У кімнаті «" + NameOf(roomIndex) + "»" : "У квартирі") + (mode == "window" ? " немає вікон." : " немає дверей.");

            targets.Sort((a, b) => a.score.CompareTo(b.score));
            var kept = new List<RemoteTarget>();
            foreach (var t in targets)
            {
                bool far = true;
                foreach (var k in kept) if ((k.point - t.point).sqrMagnitude < 0.09f) { far = false; break; }
                if (far) kept.Add(t);
                if (kept.Count >= 30) break;
            }

            targets.Clear();
            targets.AddRange(kept);
            var phrase = mode == "window" ? "біля вікна" : mode == "door" ? "біля дверей" : mode == "corner" ? "у куті" : mode == "wall" ? (reference != null && opposite ? "біля стіни навпроти «" + referenceTitle + "»" : "біля стіни") : "посередині";
            where = where.Length > 0 ? where + " " + phrase : phrase;
            return null;
        }

        // left / right / near (closer to the camera) / far (farther from the camera), or "" when the words name no side. n is folded.
        static string RemoteSideWord(string n)
        {
            foreach (var w in n.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (w.StartsWith("лив", StringComparison.Ordinal) || w.StartsWith("злив", StringComparison.Ordinal) || w.StartsWith("лев", StringComparison.Ordinal) || w.StartsWith("слев", StringComparison.Ordinal) || w == "left") return "left";
                if (w.StartsWith("прав", StringComparison.Ordinal) || w.StartsWith("справ", StringComparison.Ordinal) || w == "right") return "right";
                if (w.StartsWith("ближч", StringComparison.Ordinal) || w == "front" || w == "near") return "near";
                if (w.StartsWith("позад", StringComparison.Ordinal) || w.StartsWith("дали", StringComparison.Ordinal) || w.StartsWith("подальш", StringComparison.Ordinal) || w == "behind" || w == "far") return "far";
            }

            return "";
        }

        // Where the camera looks on the floor and where its right hand is (the plan view from above too).
        static void RemoteCameraAxes(out Vector2 right, out Vector2 forward)
        {
            right = Vector2.right;
            forward = Vector2.up;
            var cam = Camera.main;
            if (cam == null) return;
            var r = new Vector2(cam.transform.right.x, cam.transform.right.z);
            var f = new Vector2(cam.transform.forward.x, cam.transform.forward.z);
            if (f.sqrMagnitude < 0.01f) f = new Vector2(cam.transform.up.x, cam.transform.up.z);
            if (r.sqrMagnitude > 1e-4f) right = r.normalized;
            if (f.sqrMagnitude > 1e-4f) forward = f.normalized;
        }

        // Places beside a window, a door or another piece, on the side the camera shows. False when nothing is named to count from.
        bool PlanSideTargets(string side, string n, string near, int roomIndex, List<RemoteTarget> targets, out string where, string excludeQuery)
        {
            where = "";
            RemoteCameraAxes(out var camRight, out var camForward);
            var dir = side == "left" ? -camRight : side == "right" ? camRight : side == "near" ? -camForward : camForward;
            string sideText = side == "left" ? "ліворуч" : side == "right" ? "праворуч" : side == "near" ? "ближче до камери" : "далі від камери";

            bool window = n.Contains("викн") || n.Contains("окн") || n.Contains("window");
            bool door = !window && (n.Contains("двер") || n.Contains("door"));
            if (window || door)
            {
                foreach (var d in _iDoors)
                {
                    if (d.window != window) continue;
                    if (roomIndex >= 0 && d.ra != roomIndex && d.rb != roomIndex) continue;
                    int room = roomIndex >= 0 ? roomIndex : (d.ra >= 0 ? d.ra : d.rb);
                    if (room < 0) continue;
                    var inward = d.ra == room ? d.n : -d.n;
                    // The way along the wall that goes to the wanted side. A wall seen edge-on by the camera has no left or right on the screen:
                    // then the sides are those of a person who stands in the room and looks at the window.
                    Vector2 along;
                    if ((side == "left" || side == "right") && Mathf.Abs(Vector2.Dot(d.dir, camRight)) < 0.5f)
                    {
                        var personRight = new Vector2(-inward.y, inward.x);
                        along = side == "right" ? personRight : -personRight;
                    }
                    else along = Vector2.Dot(d.dir, dir) >= 0f ? d.dir : -d.dir;
                    foreach (var gap in new[] { 0.3f, 0.5f, 0.8f, 1.2f })
                    {
                        float dist = d.width * 0.5f + gap;
                        targets.Add(new RemoteTarget { point = d.mid + along * dist + inward * 0.45f, yaw = Mathf.Atan2(inward.x, inward.y) * Mathf.Rad2Deg, score = gap, wall = inward, hasWall = true });
                    }
                }

                if (targets.Count == 0) return false;
                targets.Sort((a, b) => a.score.CompareTo(b.score));
                where = sideText + (window ? " від вікна" : " від дверей");
                return true;
            }

            var reference = RemoteReference(near, excludeQuery);
            if (reference == null) return false;
            var rb = RemoteBounds(reference);
            var center = new Vector2(rb.center.x, rb.center.z);
            var axis = Mathf.Abs(dir.x) >= Mathf.Abs(dir.y) ? new Vector2(Mathf.Sign(dir.x), 0f) : new Vector2(0f, Mathf.Sign(dir.y));   // pieces stand along the walls
            float half = Mathf.Abs(axis.x) * rb.extents.x + Mathf.Abs(axis.y) * rb.extents.z;
            float yaw = reference.transform.eulerAngles.y;
            foreach (var gap in new[] { 0.5f, 0.7f, 1.0f })
                targets.Add(new RemoteTarget { point = center + axis * (half + gap), yaw = yaw, score = gap });
            targets.Sort((a, b) => a.score.CompareTo(b.score));
            where = sideText + " від «" + _info[reference].Title + "»";
            return true;
        }

        Vector2 Middle()
        {
            var pts = Points();
            if (pts.Count == 0) return Vector2.zero;
            var sum = Vector2.zero;
            foreach (var p in pts) sum += p;
            return sum / pts.Count;
        }

        // Clearances for the chat: the swing of a door stays free on both sides, a tall piece does not cover a window.
        const float RemoteDoorClear = 0.8f;
        const float RemoteWindowClear = 0.3f;
        const float RemoteTallPiece = 0.9f;

        static Vector2[] OpeningZone(InfraDoor d, float depth)
        {
            var along = d.dir * (d.width * 0.5f + 0.1f);
            var across = d.n * depth;
            return new[] { d.mid - along - across, d.mid + along - across, d.mid + along + across, d.mid - along + across };
        }

        bool ClearOfOpenings(GameObject piece, out string reason)
        {
            reason = "";
            if (_iDoors == null || _iDoors.Count == 0 || !_info.TryGetValue(piece, out var info)) return true;
            var area = Footprint(piece);
            bool tall = info.Local.size.y > RemoteTallPiece;
            foreach (var d in _iDoors)
            {
                if (!d.window)
                {
                    if (Overlap(area, OpeningZone(d, RemoteDoorClear))) { reason = "Меблі заважали б відкривати двері."; return false; }
                }
                else if (tall && Overlap(area, OpeningZone(d, RemoteWindowClear))) { reason = "Високі меблі закривали б вікно."; return false; }
            }

            return true;
        }

        // Looks for a place around the wanted point, ring after ring, where the piece may stand.
        bool FindSpot(GameObject piece, Vector2 around, float angle, out string reason, int room = -1, int maxRing = 40)
        {
            reason = "";
            const float step = 0.25f;
            for (int ring = 0; ring <= maxRing; ring++)
            {
                int count = ring == 0 ? 1 : ring * 8;
                for (int i = 0; i < count; i++)
                {
                    float turn = Mathf.PI * 2f * i / count;
                    var spot = around + new Vector2(Mathf.Cos(turn), Mathf.Sin(turn)) * (ring * step);
                    if (room >= 0 && RoomAtPoint(spot) != room) continue;
                    piece.transform.SetPositionAndRotation(new Vector3(spot.x, 0f, spot.y), Quaternion.Euler(0f, angle, 0f));
                    if (CanStand(piece, out reason) && ClearOfOpenings(piece, out reason)) return true;
                }
            }

            return false;
        }
    }
}
