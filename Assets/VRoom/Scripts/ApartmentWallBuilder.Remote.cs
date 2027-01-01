using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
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

        const string RemoteElsewhere = "error: Поки модель завантажувалася, відкрили інший поверх або проєкт. Нічого не поставлено, повторіть команду.";

        /// <summary>
        /// Gives up the command that is still loading something, so it can be repeated: when its download ends after all, nothing is
        /// placed and its result is not taken for the result of the next command. A command that has ended stays as it is.
        /// </summary>
        public void RemoteCancel()
        {
            if (RemoteStatus != "working") return;
            _remoteRun++;
            RemoteStatus = "error: VRoom не встиг завантажити меблі з інтернету. Нічого не поставлено. Перевірте інтернет і повторіть команду.";
        }

        // The open project is being deleted: the command that is still loading something ends here.
        void RemoteLeave()
        {
            if (RemoteStatus != "working") return;
            _remoteRun++;
            RemoteStatus = RemoteElsewhere;
        }

        /// <summary>The whole catalog, one model per line: its title and its category and tags (a model with an odd title is found by them).</summary>
        public async void RemoteCatalogList()
        {
            RemoteStatus = "working";
            _remoteStarted = Time.realtimeSinceStartup;
            long mine = ++_remoteRun;
            try
            {
                if (_remoteCatalog == null) _remoteCatalog = await AssetraCatalog.LoadAsync();
                if (this == null || mine != _remoteRun) return;
                var text = new StringBuilder();
                foreach (var item in _remoteCatalog)
                {
                    if (text.Length > 0) text.Append('\n');
                    text.Append("• ").Append(item.Title);
                    if (!string.IsNullOrWhiteSpace(item.Category)) text.Append(" (").Append(item.Category).Append(')');
                    if (!string.IsNullOrWhiteSpace(item.ImageUrl)) text.Append(" @@").Append(item.ImageUrl);
                }

                RemoteStatus = text.Length == 0 ? "error: Каталог порожній." : "ok: " + text;
            }
            catch (Exception exception)
            {
                if (mine == _remoteRun) RemoteStatus = "error: " + exception.Message;
            }
        }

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
            long mine = ++_remoteRun;   // a later command, or RemoteCancel, takes the turn away: this one then ends without placing anything
            int project = _cur;

            try
            {
                if (!Ready || _walls.Count == 0) { RemoteStatus = "error: Спочатку відкрийте проект і побудуйте стіни квартири."; return; }
                if (_loadingModel || _carry != null) { RemoteStatus = "error: VRoom зараз займається іншими меблями."; return; }

                if (_remoteCatalog == null) _remoteCatalog = await AssetraCatalog.LoadAsync();
                if (this == null || mine != _remoteRun) return;
                if (project != _cur) { RemoteStatus = RemoteElsewhere; return; }

                var item = FindCatalogItem(query, out var instead);
                if (item == null) { RemoteStatus = "error: У каталозі немає моделі за запитом «" + query + "»." + RemoteAlike(query); return; }
                bool hangs = RemoteHangs(item.Title);
                if (hangs && string.IsNullOrWhiteSpace(near)) near = "біля стіни";   // a mirror or a wall cabinet has no place in the middle of a room
                var note = instead == null ? "" : " («" + instead + "» у каталозі немає, тому поставлено найближче.)";

                var otherFloor = RemoteFloor(ref room, false);
                if (otherFloor != null) { RemoteStatus = "error: " + otherFloor; return; }

                // Where it goes is decided before the model is loaded, so a wrong room name costs nothing.
                int roomIndex = -1;
                string where = "";
                var targets = new List<RemoteTarget>();
                if (!hasPoint)
                {
                    var problem = PlanTargets(room, near, out roomIndex, targets, out where, query);
                    if (problem != null) { RemoteStatus = "error: " + problem; return; }
                }

                int floor = _floorIndex;
                var piece = await LoadPiece(item.Title, item.PlayUrl);
                if (this == null || piece == null) return;
                if (mine != _remoteRun || floor != _floorIndex || project != _cur)
                {
                    // given up meanwhile, or the person went up or down the stairs: the place was chosen on the other floor
                    _info.Remove(piece);
                    Destroy(piece);
                    if (mine == _remoteRun) RemoteStatus = RemoteElsewhere;
                    return;
                }

                string reason = "";
                bool placed = false;
                if (hasPoint) placed = FindSpot(piece, new Vector2(x, z), angle, out reason);
                else if (hangs && RemoteHangAbove(piece, near, query, roomIndex, ref where)) placed = true;
                else
                {
                    bool isTable = TitleFits(item.Title, "стіл|table");
                    // Around another piece: first only the exact spots (evenly along its edges); a spot that is taken or blocked is skipped,
                    // not slid aside to a slant. Only when none is free the search below may shift a little.
                    if (!hasAngle)
                    {
                        int strict = -1, loose = -1;   // the first spot that fits, and the first better one that only a door or a window forbids
                        for (int i = 0; i < targets.Count; i++)
                        {
                            if (!targets[i].hasPull) continue;
                            if (FindSpot(piece, targets[i].point, targets[i].yaw, out reason, roomIndex, 0)) { strict = i; break; }
                            if (loose < 0)
                            {
                                _ignoreOpenings = true;
                                bool fits = FindSpot(piece, targets[i].point, targets[i].yaw, out _, roomIndex, 0);
                                _ignoreOpenings = false;
                                if (fits) loose = i;
                            }
                        }

                        if (loose >= 0 && RemoteOpenings != 2)
                        {
                            _ignoreOpenings = true;
                            FindSpot(piece, targets[loose].point, targets[loose].yaw, out _, roomIndex, 0);
                            _ignoreOpenings = false;
                            ClearOfOpenings(piece, out var why);   // what the rules say about this place
                            if (RemoteOpenings == 1)
                            {
                                _ignoreOpenings = true;
                                SnapToWall(piece, targets[loose].pull);
                                _ignoreOpenings = false;
                                placed = true;
                            }
                            else
                            {
                                _info.Remove(piece);
                                Destroy(piece);
                                RemoteStatus = "ask: Найкраще місце для «" + item.Title + "» " + where + " (рівно біля краю) заважає: " + why + " Нічого не поставлено. Запитайте користувача, чи згоден він на це. «Так» → повторіть виклик з blocking \"allow\"; «ні» → з blocking \"never\" (тоді буде інше місце).";
                                return;
                            }
                        }
                        else if (strict >= 0)
                        {
                            FindSpot(piece, targets[strict].point, targets[strict].yaw, out reason, roomIndex, 0);
                            SnapToWall(piece, targets[strict].pull);
                            placed = true;
                        }
                    }

                    if (!placed && _remoteNearPiece && !hasAngle)
                    {
                        // Next to a piece, and no exact spot there is free: say so, do not throw it somewhere else.
                        _info.Remove(piece);
                        Destroy(piece);
                        RemoteStatus = "error: Біля «" + _remoteNearTitle + "» немає вільного місця для «" + item.Title + "»: усі місця поруч зайняті або впираються в стіни, двері чи інші меблі. Нічого не поставлено. Скажіть користувачеві, що місця немає.";
                        return;
                    }

                    if (!placed)
                    foreach (var target in targets)
                    {
                        float tryYaw = hasAngle ? angle : target.yaw;
                        if (!hasAngle && isTable && target.hasWall) tryYaw = AlongWallYaw(piece, tryYaw, target.wall);   // a table by a window or a wall lies with its long side along it
                        if (RemoteFlush(piece, target, tryYaw, roomIndex)) { placed = true; break; }
                        if (FindSpot(piece, target.point, tryYaw, out reason, roomIndex, 2))
                        {
                            if (target.hasWall) SnapToWall(piece, target.wall);
                            if (target.hasWall2) { SnapToWall(piece, target.wall2); SnapToWall(piece, target.wall); }   // the first wall again: moving along the second may free the way
                            if (RemoteShortOfWall(piece, target, near)) { reason = "Впритул до стіни не стати: заважають двері або інші меблі."; continue; }
                            placed = true;
                            if (!target.hasWall && target.hasPull && !hasAngle) SnapToWall(piece, target.pull);
                            break;
                        }
                    }

                    // With a wish about the place ("в кутку", "біля вікна", "біля стіни") a free spot elsewhere would be a wrong answer: it is said that there is none.
                    if (!placed && !_remoteSideAsked && string.IsNullOrWhiteSpace(near)) placed = FindSpot(piece, roomIndex >= 0 ? _rooms[roomIndex].point : Middle(), hasAngle ? angle : 0f, out reason, roomIndex, 40);
                }

                if (!placed)
                {
                    _info.Remove(piece);
                    Destroy(piece);
                    RemoteStatus = "error: Немає вільного місця для «" + item.Title + "»" + (where.Length > 0 ? " " + where : "") + ": " + reason + " Нічого не поставлено. Скажіть користувачеві, що місця там немає.";
                    return;
                }

                // "по центру стіни", "посередині стіни": in the middle of the free stretch of the wall it stands at.
                if (!hasPoint && RemoteHas(Fold(near), "центр", "середин", "посередин", "middle", "center") && RemoteHas(Fold(near), "стин", "стен", "wall", "вікн", "викн", "окн", "window")) RemoteCenterAlongWall(piece);
                if (hangs && piece.transform.position.y < 0.05f && !RemoteHang(piece, new Vector2(piece.transform.position.x, piece.transform.position.z), null, roomIndex) && !hasPoint)
                {
                    _info.Remove(piece);
                    Destroy(piece);
                    RemoteStatus = "error: «" + item.Title + "» вішають на стіну, а поруч з цим місцем вільної стіни немає. Нічого не поставлено.";
                    return;
                }

                PushUndo();
                AddPiece(piece);
                Save();
                _error = false;
                _message = "«" + item.Title + "» поставлено командою з чату.";
                var p = piece.transform.position;
                RemoteStatus = "ok: «" + item.Title + "» стоїть у точці (" + p.x.ToString("0.00", CultureInfo.InvariantCulture) + ", " + p.z.ToString("0.00", CultureInfo.InvariantCulture) + ")" + (where.Length > 0 ? ", " + where : "") + "." + note;
                Version++;
            }
            catch (Exception exception)
            {
                if (mine == _remoteRun) RemoteStatus = "error: " + exception.Message;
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
                var otherFloor = RemoteFloorsOfMove(query, ref from, ref room);
                if (otherFloor != null) { RemoteStatus = "error: " + otherFloor; return; }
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
                for (int step = 0; step < 4 && chosen == null; step++)
                {
                    bool exact = step < 2;   // the piece with the very name first, then a similar one
                    int pass = step % 2;
                    for (int i = _furniture.Count - 1; i >= 0; i--)
                    {
                        var piece = _furniture[i];
                        if (piece == null || !_info.TryGetValue(piece, out var info) || !(exact ? NamesExactly(info.Title, query) : TitleFits(info.Title, query))) continue;
                        int at = rooms ? RoomOfPiece(piece) : -1;
                        if (fromIndex >= 0 && at != fromIndex) continue;
                        if (fromIndex < 0 && pass == 0 && toIndex >= 0 && at != toIndex) continue;   // first look in the target room
                        chosen = piece;
                        break;
                    }
                }

                if (chosen == null) { RemoteStatus = "error: Серед меблів" + (fromIndex >= 0 ? " у кімнаті «" + NameOf(fromIndex) + "»" : "") + " немає «" + query + "»."; return; }

                bool hangs = RemoteHangs(_info[chosen].Title);
                if (hangs && !string.IsNullOrWhiteSpace(room) && string.IsNullOrWhiteSpace(near))
                {
                    near = "біля стіни";   // a mirror or a wall cabinet has no place in the middle of a room
                    targets.Clear();
                    PlanTargets(room, near, out toIndex, targets, out where, query);
                }

                var oldPosition = chosen.transform.position;
                var oldRotation = chosen.transform.rotation;
                bool placed = false;
                string reason = "";
                bool turnOnly = hasTurn && string.IsNullOrWhiteSpace(room) && string.IsNullOrWhiteSpace(near);
                bool onWall = oldPosition.y > 0.05f || (hangs && !turnOnly);   // it hangs there already, or will after the move
                if (turnOnly && onWall)
                {
                    // its back is always to the wall, so there is nothing to turn
                    RemoteStatus = "error: «" + _info[chosen].Title + "» висить на стіні й завжди дивиться від неї в кімнату, тому повернути не можна. Нічого не змінено. Скажіть це користувачу; можна лише перевісити на іншу стіну.";
                    return;
                }

                float extraTurn = hasTurn && !onWall ? turn : 0f;
                if (turnOnly)
                {
                    // Only a turn was asked: the piece stays where it stands (a little aside when the new side does not fit).
                    var here = new Vector2(oldPosition.x, oldPosition.z);
                    placed = FindSpot(chosen, here, oldRotation.eulerAngles.y + extraTurn, out reason, RoomAtPoint(here), 6);
                    if (!placed) reason = "Після повороту меблі не вміщаються. " + reason;
                }
                else if (hangs && RemoteHangAbove(chosen, near, query, toIndex, ref where)) placed = true;
                else
                {
                    foreach (var target in targets)
                        // A moved piece keeps the way it faces; it turns only when the user asked for a turn.
                        if (FindSpot(chosen, target.point, oldRotation.eulerAngles.y + extraTurn, out reason, toIndex, 2))
                        {
                            if (target.hasWall) SnapToWall(chosen, target.wall);
                            if (target.hasWall2) { SnapToWall(chosen, target.wall2); SnapToWall(chosen, target.wall); }
                            if (RemoteShortOfWall(chosen, target, near)) { reason = "Впритул до стіни не стати: заважають двері або інші меблі."; continue; }
                            placed = true;
                            break;
                        }
                    if (!placed && !_remoteSideAsked && string.IsNullOrWhiteSpace(near)) placed = FindSpot(chosen, toIndex >= 0 ? _rooms[toIndex].point : Middle(), oldRotation.eulerAngles.y + extraTurn, out reason, toIndex, 40);
                }

                if (!placed)
                {
                    chosen.transform.SetPositionAndRotation(oldPosition, oldRotation);
                    RemoteStatus = "error: Немає вільного місця " + where + ": " + reason + " Меблі лишились де були.";
                    return;
                }

                if (RemoteHas(Fold(near), "центр", "середин", "посередин", "middle", "center") && RemoteHas(Fold(near), "стин", "стен", "wall", "вікн", "викн", "окн", "window")) RemoteCenterAlongWall(chosen);
                if (onWall && chosen.transform.position.y < 0.05f
                    && !RemoteHang(chosen, new Vector2(chosen.transform.position.x, chosen.transform.position.z), null, toIndex))
                {
                    // what hangs on a wall hangs on the new one too
                    chosen.transform.SetPositionAndRotation(oldPosition, oldRotation);
                    RemoteStatus = "error: «" + _info[chosen].Title + "» вішають на стіну, а поруч з цим місцем вільної стіни немає. Меблі лишились де були.";
                    return;
                }

                var newPosition = chosen.transform.position;
                float newYaw = chosen.transform.eulerAngles.y;
                chosen.transform.SetPositionAndRotation(oldPosition, oldRotation);   // PushUndo remembers the old place

                // "перемісти стілець у вітальню": the one of that room already stands there, so the user means the one of another room.
                if (fromIndex < 0 && toIndex >= 0 && !hasTurn && !string.IsNullOrWhiteSpace(room) && (newPosition - oldPosition).sqrMagnitude < 0.02f)
                    for (int i = _furniture.Count - 1; i >= 0; i--)
                    {
                        var other = _furniture[i];
                        if (other == null || other == chosen || !_info.TryGetValue(other, out var oi) || !TitleFits(oi.Title, query)) continue;
                        int at = RoomOfPiece(other);
                        if (at < 0 || at == toIndex) continue;
                        RemoteMoveAt(query, NameOf(at), room, near, turn, hasTurn);
                        return;
                    }

                PushUndo();
                chosen.transform.SetPositionAndRotation(newPosition, Quaternion.Euler(0f, newYaw, 0f));
                Save();
                _error = false;
                _message = "Меблі переміщено командою з чату.";
                var place = "точку (" + newPosition.x.ToString("0.00", CultureInfo.InvariantCulture) + ", " + newPosition.z.ToString("0.00", CultureInfo.InvariantCulture) + ")";
                float aside = (newPosition - oldPosition).magnitude;
                if (turnOnly)
                    RemoteStatus = "ok: «" + _info[chosen].Title + "» повернуто на " + turn.ToString("0", CultureInfo.InvariantCulture) + "°"
                        + (aside < 0.1f ? " на місці." : ". На старому місці після повороту не вміщається, тому зсунуто на " + aside.ToString("0.0", CultureInfo.InvariantCulture) + " м у " + place + ".");
                else
                    RemoteStatus = "ok: «" + _info[chosen].Title + "» переміщено в " + place + (where.Length > 0 ? ", " + where : "") + "."
                        + (hasTurn && onWall ? " Повороту не було: на стіні предмет завжди дивиться від неї в кімнату." : "");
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
            if (found < 0)
            {
                // A project made in the chat that VRoom has not seen yet is the same project: make it here.
                AddProjectIfMissing(name);
                found = FindProjectIndex(name);
                if (found < 0) { RemoteStatus = "error: Проекту «" + name + "» немає."; return; }
            }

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

        static bool RemoteMeansEverything(string query)
        {
            var known = new HashSet<string> { "все", "усе", "вс", "ус", "всі", "усі", "вси", "уси", "всю", "меблі", "мебли", "мебель", "all", "everything", "furniture", "*" };
            if (string.IsNullOrWhiteSpace(query) || query.Replace("|", "").Trim() == "*") return true;
            int tokens = 0;
            foreach (var part in (query ?? "").Split('|'))
                foreach (var word in Fold(part).Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    tokens++;
                    if (!known.Contains(word) && !known.Contains(Fold(word))) return false;
                }

            return tokens > 0;
        }

        /// <summary>Removes the last piece that fits the words, or every such piece when <paramref name="all"/> is set.</summary>
        static bool RemoteWholeApartment(string room)
        {
            if (string.IsNullOrWhiteSpace(room)) return false;
            var folded = Fold(room).Trim();
            if (folded.Length == 0) return true;   // "*", "?", "-"
            foreach (var word in folded.Split(' '))
                foreach (var stem in new[] { "квартир", "будинк", "дом", "хат", "все", "усе", "вси", "уси", "апартамент", "apartment", "flat", "house", "home", "whole", "all", "every" })
                    if (word.StartsWith(stem, StringComparison.Ordinal)) return true;
            return false;
        }

        public void RemoteRemoveIn(string query, string room, bool all)
        {
            query = RemoteCleanQuery(query);
            var otherFloor = RemoteFloor(ref room, false);
            if (otherFloor != null) { RemoteStatus = "error: " + otherFloor; return; }
            // "видали все / усі меблі": the words mean every piece, not a name.
            bool everything = all && RemoteMeansEverything(query);
            if (!everything) query = Regex.Replace(query, @"(^|\|)\s*(всі|усі|все|усе|all|все)\s+", "$1", RegexOptions.IgnoreCase);   // "всі столи" names the tables
            if (string.IsNullOrWhiteSpace(room) && !RemoteFloorNamed && !everything) RemoteGoToPiece(query);
            int roomIndex = -1;
            // "з квартири", "з усього дому", "*": the whole apartment is no room at all.
            if (RemoteWholeApartment(room)) room = "";
            if (!string.IsNullOrWhiteSpace(room))
            {
                PrepareInfra();
                if (_gState == null || _rooms.Count == 0) { RemoteStatus = "error: На плані немає кімнат."; return; }
                roomIndex = FindRoomIndex(room);
                if (roomIndex < 0) { RemoteStatus = "error: Кімнати «" + room.Trim() + "» немає. На плані: " + RemoteRoomNamesText() + "."; return; }
            }

            int removed = 0;
            var titles = new List<string>();
            bool InRoom(GameObject piece) => roomIndex < 0 || RoomOfPiece(piece) == roomIndex;
            // When a piece has the very name, only such pieces go: "видали тумбочку" must not take the washbasin cabinet.
            bool exact = false;
            foreach (var piece in _furniture)
                if (piece != null && _info.TryGetValue(piece, out var pi) && NamesExactly(pi.Title, query) && InRoom(piece)) { exact = true; break; }

            for (int i = _furniture.Count - 1; i >= 0; i--)
            {
                var piece = _furniture[i];
                if (piece == null || !_info.TryGetValue(piece, out var info)) continue;
                if (!everything && !(exact ? NamesExactly(info.Title, query) : TitleFits(info.Title, query))) continue;
                if (!InRoom(piece)) continue;
                if (!titles.Contains("«" + info.Title + "»")) titles.Add("«" + info.Title + "»");
                DeleteFurniture(piece, removed == 0);   // "видали всі столи" is one step to undo
                removed++;
                if (!all) break;
            }

            if (removed > 0)
            {
                if (removed > 1) _message = "Видалено меблів: " + removed + ".";
                RemoteStatus = removed == 1 ? "ok: " + titles[0] + " видалено." : "ok: Видалено " + removed + " шт.: " + string.Join(", ", titles) + ".";
                if (_hasUpper && everything && roomIndex < 0) RemoteStatus += " Це був " + (_floorIndex + 1) + " поверх; на іншому меблів: " + _other.set.pieces.Count + ".";
                return;
            }

            RemoteStatus = "error: Серед меблів" + (roomIndex >= 0 ? " у кімнаті «" + NameOf(roomIndex) + "»" : "") + " немає «" + query + "».";
        }

        /// <summary>
        /// Straightens the pieces that fit <paramref name="query"/> (every chair, for example) at the piece they stand by: turned square
        /// to the nearest edge of the neighbour (a table), front to it, centred on that edge and pushed up to it. A piece that has no
        /// neighbour within a metre, or has no free place by it, stays as it is.
        /// </summary>
        public void RemoteTidy(string query, string room)
        {
            query = RemoteCleanQuery(query);
            _remoteCornerMode = false;
            var otherFloor = RemoteFloor(ref room, false);
            if (otherFloor != null) { RemoteStatus = "error: " + otherFloor; return; }
            if (string.IsNullOrWhiteSpace(room) && !RemoteFloorNamed && !RemoteMeansEverything(query)) RemoteGoToPiece(query);
            int roomIndex = -1;
            if (RemoteWholeApartment(room)) room = "";
            if (!string.IsNullOrWhiteSpace(room))
            {
                PrepareInfra();
                if (_gState == null || _rooms.Count == 0) { RemoteStatus = "error: На плані немає кімнат."; return; }
                roomIndex = FindRoomIndex(room);
                if (roomIndex < 0) { RemoteStatus = "error: Кімнати «" + room.Trim() + "» немає. На плані: " + RemoteRoomNamesText() + "."; return; }
            }

            bool everything = RemoteMeansEverything(query);
            int fixedCount = 0, seen = 0;
            string lastTitle = "";
            string askText = null;
            var pieces = new List<GameObject>(_furniture);
            foreach (var piece in pieces)
            {
                if (piece == null || !_info.TryGetValue(piece, out var info)) continue;
                // Tables and desks are what the others line up with: tidy never moves them.
                if (TitleFits(info.Title, "стіл|table|desk")) continue;
                if (!everything && !TitleFits(info.Title, query) && !NearNamedTable(piece, pieces, query)) continue;
                var pb = RemoteBounds(piece);
                var center = new Vector2(pb.center.x, pb.center.z);
                if (roomIndex >= 0 && RoomAtPoint(center) != roomIndex) continue;
                seen++;

                // The neighbour: the nearest other piece (never the same kind) whose edge is within a metre.
                GameObject neighbour = null;
                float best = 1.0f;
                foreach (var other in pieces)
                {
                    if (other == null || other == piece || !_info.TryGetValue(other, out var oi)) continue;
                    if (oi.Title == info.Title) continue;
                    var ob = RemoteBounds(other);
                    if (RoomAtPoint(new Vector2(ob.center.x, ob.center.z)) != RoomAtPoint(center)) continue;   // behind a wall is no neighbour
                    float dx = Mathf.Max(0f, Mathf.Abs(pb.center.x - ob.center.x) - ob.extents.x - pb.extents.x);
                    float dz = Mathf.Max(0f, Mathf.Abs(pb.center.z - ob.center.z) - ob.extents.z - pb.extents.z);
                    float d = Mathf.Sqrt(dx * dx + dz * dz);
                    if (d < best) { best = d; neighbour = other; }
                }

                if (neighbour == null)
                {
                    // Nothing to line up with: a piece at a wall goes to the middle of that wall.
                    var wasAt = piece.transform.position;
                    if (RemoteCenterAlongWall(piece))
                    {
                        var movedTo = piece.transform.position;
                        piece.transform.position = wasAt;
                        PushUndo();
                        piece.transform.position = movedTo;
                        fixedCount++;
                        lastTitle = info.Title;
                    }

                    continue;
                }

                var nb = RemoteBounds(neighbour);
                var nc = new Vector2(nb.center.x, nb.center.z);
                // The same even spots as when placing: along a long edge at a quarter and three quarters, a short edge in the middle,
                // square to the edge, front to the neighbour. The nearest of them where the piece really fits (the piece itself does
                // not count as an obstacle), a long edge before a short one.
                // The only one of its kind at that neighbour: the middle of an edge suits it best (one chair at a desk).
                bool lone = true;
                foreach (var other in pieces)
                {
                    if (other == null || other == piece || !_info.TryGetValue(other, out var oi2) || oi2.Title != info.Title) continue;
                    var ob2 = RemoteBounds(other);
                    float gx = Mathf.Max(0f, Mathf.Abs(nb.center.x - ob2.center.x) - ob2.extents.x - nb.extents.x);
                    float gz = Mathf.Max(0f, Mathf.Abs(nb.center.z - ob2.center.z) - ob2.extents.z - nb.extents.z);
                    if (Mathf.Sqrt(gx * gx + gz * gz) < 0.8f) { lone = false; break; }
                }

                var spots = new List<(Vector2 point, Vector2 side, float cost)>();
                foreach (var side in new[] { new Vector2(1f, 0f), new Vector2(-1f, 0f), new Vector2(0f, 1f), new Vector2(0f, -1f) })
                {
                    var along = new Vector2(-side.y, side.x);
                    float halfSide = Mathf.Abs(side.x) * nb.extents.x + Mathf.Abs(side.y) * nb.extents.z;
                    float halfAlong = Mathf.Abs(along.x) * nb.extents.x + Mathf.Abs(along.y) * nb.extents.z;
                    bool longEdge = halfAlong >= 0.55f;
                    // A quarter and three quarters of a long edge; when those are taken, the row goes on past the ends of the edge.
                    foreach (var offset in longEdge ? new[] { -0.5f, 0.5f, 0f, -1.5f, 1.5f } : new[] { 0f })
                    {
                        if (lone && Mathf.Abs(offset) > 1f) continue;   // a single piece never goes past the end of the edge
                        var spot = nc + side * (halfSide + 0.45f) + along * (offset * halfAlong);
                        // The quarters of a long edge first, then the middle of a short edge (the side of the table), and only then
                        // the row going on past the ends of the long edge.
                        float extra = !longEdge ? 0.4f : Mathf.Abs(offset) > 1f ? 1.2f : offset == 0f ? (lone ? -1.5f : 0.8f) : 0f;
                        spots.Add((spot, side, Vector2.Distance(spot, center) + extra));
                    }
                }

                spots.Sort((a, b) => a.cost.CompareTo(b.cost));
                var oldPosition = piece.transform.position;
                var oldRotation = piece.transform.rotation;
                bool done = false;
                int strictAt = -1, looseAt = -1;   // the first spot that fits, and an earlier one that only a door or a window forbids
                for (int s = 0; s < spots.Count; s++)
                {
                    float yaw0 = Mathf.Atan2(-spots[s].side.x, -spots[s].side.y) * Mathf.Rad2Deg;
                    if (FindSpot(piece, spots[s].point, yaw0, out _, -1, 0)) { strictAt = s; break; }
                    if (looseAt < 0)
                    {
                        _ignoreOpenings = true;
                        bool fits = FindSpot(piece, spots[s].point, yaw0, out _, -1, 0);
                        _ignoreOpenings = false;
                        if (fits) looseAt = s;
                    }
                }

                piece.transform.SetPositionAndRotation(oldPosition, oldRotation);
                if (looseAt >= 0 && RemoteOpenings != 2)
                {
                    var spot = spots[looseAt];
                    float yaw1 = Mathf.Atan2(-spot.side.x, -spot.side.y) * Mathf.Rad2Deg;
                    _ignoreOpenings = true;
                    FindSpot(piece, spot.point, yaw1, out _, -1, 0);
                    _ignoreOpenings = false;
                    ClearOfOpenings(piece, out var whyNot);
                    if (RemoteOpenings == 1)
                    {
                        _ignoreOpenings = true;
                        SnapToWall(piece, spot.side);
                        _ignoreOpenings = false;
                        done = true;
                    }
                    else
                    {
                        piece.transform.SetPositionAndRotation(oldPosition, oldRotation);
                        askText = "ask: Найкраще місце для «" + info.Title + "» (рівно біля «" + _info[neighbour].Title + "») заважає: " + whyNot + " Нічого не пересунуто. Запитайте користувача, чи згоден він на це. «Так» → повторіть виклик з blocking \"allow\"; «ні» → з blocking \"never\" (тоді буде інше місце).";
                        break;
                    }
                }
                else if (strictAt >= 0)
                {
                    var spot = spots[strictAt];
                    float yaw1 = Mathf.Atan2(-spot.side.x, -spot.side.y) * Mathf.Rad2Deg;
                    FindSpot(piece, spot.point, yaw1, out _, -1, 0);
                    SnapToWall(piece, spot.side);
                    done = true;
                }

                if (!done) { piece.transform.SetPositionAndRotation(oldPosition, oldRotation); continue; }
                if (Vector3.Distance(oldPosition, piece.transform.position) > 0.05f || Quaternion.Angle(oldRotation, piece.transform.rotation) > 1f)
                {
                    var newPosition = piece.transform.position;
                    var newRotation = piece.transform.rotation;
                    piece.transform.SetPositionAndRotation(oldPosition, oldRotation);   // PushUndo remembers the old place
                    if (fixedCount == 0) PushUndo();   // the whole command is one step
                    piece.transform.SetPositionAndRotation(newPosition, newRotation);
                    fixedCount++;
                    lastTitle = info.Title;
                }
            }

            if (seen == 0) { RemoteStatus = "error: Серед меблів немає «" + query + "»."; return; }
            if (fixedCount > 0) { Save(); _error = false; _message = "Меблі вирівняно командою з чату."; Version++; }
            if (askText != null) { RemoteStatus = askText; return; }
            RemoteStatus = fixedCount > 0
                ? "ok: Вирівняно «" + lastTitle + "»: " + fixedCount + " шт. (повернуто до найближчих меблів, рівно по краю, упритул)."
                : "ok: Нічого вирівнювати: меблі «" + query + "» або вже стоять рівно, або поряд немає інших меблів чи вільного місця.";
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
            if (!_hasUpper) return "Проект «" + ProjectName + "»: " + RemoteDescribeFloor();
            string first = "", second = "";
            OnFloor(0, () => first = RemoteDescribeFloor());
            OnFloor(1, () => second = RemoteDescribeFloor());
            return "Проект «" + ProjectName + "», 2 поверхи, відкрито " + (_floorIndex + 1) + " поверх. Щоб працювати на певному поверсі, додай до назви кімнати «1 поверх» або «2 поверх».\n1 ПОВЕРХ: " + first + "\n2 ПОВЕРХ: " + second;
        }

        // ---- the two floors in the words of the agent

        static readonly Regex SecondWords = new Regex(@"(\b(на|у|в|з|із|зі|до|on|of|from|the)\s+)*(\b(друг|втор)\w*\s+(повер[хс]|этаж)\w*|\b2\s*-?\s*\w{0,3}\s*(повер[хс]|этаж)\w*|\b(повер[хс]|этаж|floor)\w*\s*(№\s*)?2\b|\bнагор\w*|\bнаверх\w*|\b(second|2nd|upper)\s+floor\b|\bupstairs\b)", RegexOptions.IgnoreCase);
        static readonly Regex FirstWords = new Regex(@"(\b(на|у|в|з|із|зі|до|on|of|from|the)\s+)*(\b(перш|перв)\w*\s+(повер[хс]|этаж)\w*|\b1\s*-?\s*\w{0,3}\s*(повер[хс]|этаж)\w*|\b(повер[хс]|этаж|floor)\w*\s*(№\s*)?1\b|\bвниз\w*|\bзнизу\b|\b(first|1st|ground)\s+floor\b|\bdownstairs\b)", RegexOptions.IgnoreCase);

        int _heardFloor = -1;

        /// <summary>
        /// What the person wrote in the chat. The model of the agent often passes the room on and drops the floor ("спальня" for "спальню
        /// на 2 поверсі"), so the floor is taken from the person's own words until their next message. Two floors in one message name none.
        /// </summary>
        public void RemoteHear(string text)
        {
            text = text ?? "";
            bool second = SecondWords.IsMatch(text), first = FirstWords.IsMatch(text);
            _heardFloor = second == first ? -1 : second ? 1 : 0;
        }

        /// <summary>The last command named the floor itself ("2 поверх").</summary>
        bool RemoteFloorNamed { get; set; }

        // The floor the words name (0 or 1, -1 = none); they are taken out of the text and the name of the room stays.
        static int FloorWords(ref string room)
        {
            if (string.IsNullOrWhiteSpace(room)) return -1;
            int floor = SecondWords.IsMatch(room) ? 1 : FirstWords.IsMatch(room) ? 0 : -1;
            if (floor >= 0) room = (floor == 1 ? SecondWords : FirstWords).Replace(room, " ").Trim(' ', ',', '.', ';', ':', '(', ')', '-', '–', '—');
            return floor;
        }

        // Opens the floor a command is about: the one it names, or the only one that has such a room. Gives what is wrong, or null.
        string RemoteFloor(ref string room, bool lookOnly)
        {
            int floor = FloorWords(ref room);
            if (floor < 0) floor = _heardFloor;
            RemoteFloorNamed = floor >= 0;
            if (floor == 1 && !_hasUpper) return "2 поверху в цьому проекті немає. Його додає кнопка «+ 2 поверх» угорі: спершу треба вибрати місце для сходів.";
            if (!_hasUpper) return null;
            if (floor < 0 && !string.IsNullOrWhiteSpace(room) && !RemoteWholeApartment(room)) floor = FloorOfRoom(room);
            if (!lookOnly && floor >= 0) RemoteOpenFloor(floor);
            return null;
        }

        // The floor that has the room, or -1. The very name wins over a similar one ("Спальня 2" upstairs over "Спальня 1" here), the open floor over the other.
        int FloorOfRoom(string room)
        {
            var wanted = Fold(room).Trim();
            bool Named(int floor)
            {
                bool has = false;
                OnFloor(floor, () => { PrepareInfra(); for (int i = 0; i < _rooms.Count; i++) if (Fold(NameOf(i)).Trim() == wanted) has = true; });
                return has;
            }

            int here = _floorIndex, there = 1 - _floorIndex;
            if (wanted.Length > 0 && Named(here)) return here;
            if (wanted.Length > 0 && Named(there)) return there;
            return RoomIndexOn(here, room) >= 0 ? here : RoomIndexOn(there, room) >= 0 ? there : -1;
        }

        int RoomIndexOn(int floor, string room)
        {
            int index = -1;
            OnFloor(floor, () => { PrepareInfra(); if (_gState != null && _rooms.Count > 0) index = FindRoomIndex(room); });
            return index;
        }

        void RemoteOpenFloor(int floor)
        {
            if (floor == _floorIndex) return;
            StairsCancel();
            bool walking = _camMode == CamMode.Walk && !_plan2D && _walker != null;
            SwitchFloor();
            if (walking) SetMode(CamMode.Walk);
            else if (_plan2D && _walls.Count > 0) FramePlan(Points());
        }

        bool HasPieceLike(string query) => _furniture.Exists(p => p != null && _info.TryGetValue(p, out var info) && (NamesExactly(info.Title, query) || TitleFits(info.Title, query)));

        // A piece named without a place is looked for on the open floor first, then on the other one.
        void RemoteGoToPiece(string query)
        {
            if (!_hasUpper || HasPieceLike(query)) return;
            bool there = false;
            OnOtherFloor(() => there = HasPieceLike(query));
            if (there) RemoteOpenFloor(1 - _floorIndex);
        }

        string RemoteFloorsOfMove(string query, ref string from, ref string room)
        {
            string source = from, target = room;
            int a = FloorWords(ref source), b = FloorWords(ref target);
            if (a < 0 && b < 0) a = b = _heardFloor;
            if (!_hasUpper)
            {
                from = source;
                room = target;
                return a == 1 || b == 1 ? "2 поверху в цьому проекті немає. Його додає кнопка «+ 2 поверх» угорі: спершу треба вибрати місце для сходів." : null;
            }

            int Where(string name) => string.IsNullOrWhiteSpace(name) ? -1 : FloorOfRoom(name);
            if (a < 0) a = Where(source);
            if (b < 0) b = Where(target);
            if (a < 0)
            {
                // no room to take it from: the floor it goes to first, else the one it stands on
                int look = b >= 0 ? b : _floorIndex;
                bool here = false, there = false;
                OnFloor(look, () => here = HasPieceLike(query));
                OnFloor(1 - look, () => there = HasPieceLike(query));
                a = here ? look : there ? 1 - look : look;
            }

            if (b < 0) b = a;
            if (a != b) return "З поверху на поверх меблі не переносяться однією командою: постав «" + query.Trim() + "» на " + (b + 1) + " поверсі, а потім прибери на " + (a + 1) + " поверсі.";
            from = source;
            room = target;
            RemoteOpenFloor(a);
            return null;
        }

        string RemoteDescribeFloor()
        {
            var text = new StringBuilder();
            text.Append("стін ").Append(_walls.Count).Append(", меблів ").Append(_furniture.Count).Append('.');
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
                var p = piece.transform.localPosition;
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
                // "тумба під телевізор" is the TV stand of the catalog, not any stand and not a television.
                w = System.Text.RegularExpressions.Regex.Replace(w, @"(тумб\w*|подставк\w*|підставк\w*)\s+(під|для|под)\s+(телев\w*|телик\w*|телік\w*|тв|tv)|tv\s+stand", "тв тумба");
                if (w.Length > 0) list.Add(w);
            }

            return list.ToArray();
        }

        // Pieces that hang on a wall and do not stand on the floor.
        static bool RemoteHangs(string title) => RemoteHas(Fold(title), "дзеркал", "зеркал", "mirror", "настінн");

        // The room a piece belongs to. What hangs on a wall has its middle at the wall itself, where no room is: then the place in front of it counts.
        int RoomOfPiece(GameObject piece) => RoomBefore(new Vector2(piece.transform.position.x, piece.transform.position.z), piece.transform.eulerAngles.y);

        int RoomBefore(Vector2 p, float yaw)
        {
            int room = RoomAtPoint(p);
            return room >= 0 ? room : RoomNearWall(p, new Vector2(Mathf.Sin(yaw * Mathf.Deg2Rad), Mathf.Cos(yaw * Mathf.Deg2Rad)));
        }

        // Hangs the piece on the wall nearest to the point: at 1.4 m, or above the piece that stands there. False: it stays as it was.
        // room: the only room it may hang in (-1 = any), for the nearest wall can belong to the one next door.
        bool RemoteHang(GameObject piece, Vector2 at, GameObject above, int room)
        {
            if (!_info.TryGetValue(piece, out var info)) return false;
            var position = piece.transform.position;
            var rotation = piece.transform.rotation;
            if (WallSnap(piece, at, out var spot, out var yaw) && (room < 0 || RoomBefore(spot, yaw) == room))
            {
                float low = above != null ? RemoteBounds(above).max.y + 0.1f : 0f;
                float height = Mathf.Clamp(Mathf.Max(1.4f, low), 0f, Mathf.Max(0f, 2.5f - info.Local.size.y));
                piece.transform.SetPositionAndRotation(new Vector3(spot.x, height, spot.y), Quaternion.Euler(0f, yaw, 0f));
                if (CanStand(piece, out _) && ClearOfOpenings(piece, out _)) return true;
            }

            piece.transform.SetPositionAndRotation(position, rotation);
            return false;
        }

        // "над умивальником": over a piece that already stands by a wall, in the room that was asked for (-1 = any).
        bool RemoteHangAbove(GameObject piece, string near, string query, int room, ref string where)
        {
            if (!RemoteHas(Fold(near), "над", "above", "over")) return false;
            var reference = RemoteReference(near, query, room);
            if (reference == null) return false;
            var center = RemoteBounds(reference).center;
            if (!RemoteHang(piece, new Vector2(center.x, center.z), reference, room)) return false;
            where = "над «" + _info[reference].Title + "»";
            return true;
        }

        // What the catalog has of the same kind, for the answer that there is no such model ("біла шафа" → the wardrobes there are).
        string RemoteAlike(string query)
        {
            var found = new List<string>();
            foreach (var word in Fold(query).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kind = BestKind(word);
                if (!kind.HasValue) continue;
                foreach (var item in _remoteCatalog)
                    if (TitleHasWord(item.Title, kind.Value.Target, kind.Value.Extra) && !found.Contains("«" + item.Title + "»")) found.Add("«" + item.Title + "»");
            }

            if (found.Count > 6) found.RemoveRange(6, found.Count - 6);
            // The answer goes to the agent: without the last sentence it promises to look again and stops there.
            return found.Count > 0 ? " Є схожі: " + string.Join(", ", found) + ". Назвіть їх користувачу і запитайте, чи поставити."
                : " Такої моделі у VRoom ще немає: скажіть про це користувачу, більше не шукайте.";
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
            new RemoteKind("офісн", 2, null, "офис", "офіс", "office", "коліщат", "колесах"),
            new RemoteKind("диван", 2, null, "диван", "дыван", "софа", "sofa", "couch", "divan"),
            // "стільчик", "стільці", "стільця": the soft sign is dropped by Fold, so they read "стилчик", "стилци", "стилця" and must not fall to the table ("стил").
            new RemoteKind("стілець", 1, null, "стилец", "стилч", "стилц", "стул", "табурет", "stool", "chair", "stilec"),
            new RemoteKind("стіл", 1, null, "стил", "стол", "table", "stil", "stol"),
            new RemoteKind("письмов", 3, null, "письм", "писм", "desk", "робоч", "рабоч", "комп'ютерн", "компьютерн"),
            new RemoteKind("журнальн", 2, null, "журнальн", "журналн", "coffee", "кавов", "кофейн"),
            new RemoteKind("ліжк", 2, null, "лижк", "кроват", "ліжк", "bed", "lizhk", "krovat"),
            new RemoteKind("шаф", 3, null, "шаф", "шкаф", "wardrobe", "closet", "cupboard", "shaf"),
            new RemoteKind("комод", 3, null, "комод", "dresser", "chest", "commode"),
            new RemoteKind("тв", 0, null, "tv", "тв"),
            new RemoteKind("телевізор", 2, null, "телев", "телик", "телік", "television"),   // the television itself, not the stand under it
            new RemoteKind("тумб", 6, null, "тумб", "nightstand", "bedside", "tumb"),
            new RemoteKind("холодильник", 3, null, "холодил", "холодыл", "холодиль", "холодос", "fridge", "refrigerator", "holod"),
            new RemoteKind("плит", 2, null, "плит", "духовк", "stove", "cooker", "oven"),
            new RemoteKind("кухонн", 1, null, "кухн", "мийк", "мойк", "sink", "kitchen"),
            new RemoteKind("умивальн", 2, null, "умивальн", "умывальн", "раковин", "washbasin", "vanity"),
            new RemoteKind("дзеркал", 2, null, "дзеркал", "зеркал", "mirror"),
            new RemoteKind("унітаз", 1, null, "унитаз", "унітаз", "туалет", "toilet", "wc"),
            new RemoteKind("ванн", 2, null, "ванн", "bath", "bathtub", "купальн"),
            new RemoteKind("душов", 2, null, "душ", "душов", "shower"),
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

            if (best.HasValue || w.Length < 4) return best;

            // A typo ("стлін", "кроісло", "хододильник", "шафф"): the beginning of the word is a name with one or two letters wrong.
            int bestDistance = int.MaxValue;
            foreach (var kind in RemoteKinds)
                foreach (var trigger in kind.Triggers)
                {
                    var t = Fold(trigger).Trim();
                    if (t.Length < 5 || w.Length < t.Length - 1) continue;   // short names ("стіл" and "стіна" differ by one letter) are matched exactly
                    int allowed = t.Length >= 7 ? 2 : 1;
                    int distance = RemoteDistance(w.Substring(0, Math.Min(w.Length, t.Length)), t);
                    if (distance <= allowed && (distance < bestDistance || (distance == bestDistance && t.Length > bestLength))) { best = kind; bestDistance = distance; bestLength = t.Length; }
                }

            return best;
        }

        // Does the folded phrase have a word that is, begins like, or nearly begins like one of the stems (a typo or another form is forgiven)?
        static bool RemoteHas(string n, params string[] stems)
        {
            foreach (var token in (n ?? "").Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
                foreach (var stem in stems)
                {
                    var s = Fold(stem).Trim();
                    if (s.Length == 0) continue;
                    if (token.StartsWith(s, StringComparison.Ordinal)) return true;
                    if (s.Length >= 5 && token.Length >= s.Length - 1 && RemoteDistance(token.Substring(0, Math.Min(token.Length, s.Length)), s) <= (s.Length >= 7 ? 2 : 1)) return true;
                }

            return false;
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
            if (NamesExactly(title, query)) return true;
            // The parts separated by | are alternatives; the words inside a part ("обідній стіл") must all fit.
            foreach (var part in Words(query))
                if (PhraseFits(title, Fold(part).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))) return true;
            return false;
        }

        static bool PhraseFits(string title, string[] words)
        {
            if (words.Length == 0) return false;
            bool coffee = false;   // "журнальний стіл", "coffee table": the title calls it "столик"
            foreach (var w in words) if (BestKind(w)?.Target == "журнальн") coffee = true;
            foreach (var w in words)
                if (!TitleFitsWord(title, w) && !(coffee && BestKind(w)?.Target == "стіл" && TitleHasWord(title, "столик", 2))) return false;
            return true;
        }

        // The word without its ending, so "столика" is "столик" and "обіднього" is "обідній".
        static string RemoteStem(string w)
        {
            foreach (var ending in new[] { "ого", "ому", "ими", "ою", "ею", "ом", "ий", "им", "их", "а", "е", "и", "о", "у", "ю", "я", "й" })
                if (w.Length - ending.Length >= 3 && w.EndsWith(ending, StringComparison.Ordinal)) return w.Substring(0, w.Length - ending.Length);
            return w;
        }

        // How many words of the phrase stand in the title as they are (in any form).
        static int RemoteSameWords(string title, string[] words)
        {
            var stems = new HashSet<string>();
            foreach (var token in Fold(title).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) stems.Add(RemoteStem(token));
            int same = 0;
            foreach (var w in words) if (stems.Contains(RemoteStem(w))) same++;
            return same;
        }

        // The title has the very words the user said: "тумбочка" is a nightstand before it is any other "тумба", "столик" is not a "стіл".
        static bool NamesExactly(string title, string query)
        {
            foreach (var part in Words(query))
            {
                var words = Fold(part).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length > 0 && RemoteSameWords(title, words) == words.Length) return true;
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

            // 0. A kitchen sink ("раковина кухонна", "кухонна мийка"): the kitchen cabinet with a sink, not a washbasin of a bathroom.
            var foldedQuery = Fold(query);
            if (RemoteHas(foldedQuery, "мийк", "мойк", "sink") || (RemoteHas(foldedQuery, "кухон", "кухн", "kitchen") && RemoteHas(foldedQuery, "раковин", "умивальн")))
                foreach (var item in _remoteCatalog)
                    if (Fold(item.Title).Contains("мийк")) return item;

            // 0a. The very name ("тумбочка", "журнальний столик"). A plain "стіл" is chosen below: it is the dining table.
            foreach (var part in words)
                if (Fold(part).Trim() != "стил")
                    foreach (var item in _remoteCatalog)
                        if (NamesExactly(item.Title, part)) return item;

            // 0b. A name of several words ("кухонна тумбочка"): the title that fits ALL its words wins over one that fits only the first.
            foreach (var part in words)
            {
                var tokens = Fold(part).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length < 2) continue;
                foreach (var item in _remoteCatalog)
                {
                    if (PhraseFits(item.Title, tokens)) return item;
                }
            }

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

        struct RemoteTarget { public Vector2 point; public float yaw; public float score; public Vector2 wall; public bool hasWall; public Vector2 wall2; public bool hasWall2; public Vector2 pull; public bool hasPull; }

        // "вирівняй по центру стола": the query names a table or a desk, so the pieces to straighten are the ones that stand by it.
        bool NearNamedTable(GameObject piece, List<GameObject> pieces, string query)
        {
            if (!_info.TryGetValue(piece, out var info) || TitleFits(info.Title, "стіл|table|desk")) return false;
            var pb = RemoteBounds(piece);
            foreach (var other in pieces)
            {
                if (other == null || other == piece || !_info.TryGetValue(other, out var oi)) continue;
                if (!TitleFits(oi.Title, "стіл|table|desk") || !TitleFits(oi.Title, query)) continue;
                var ob = RemoteBounds(other);
                float dx = Mathf.Max(0f, Mathf.Abs(pb.center.x - ob.center.x) - ob.extents.x - pb.extents.x);
                float dz = Mathf.Max(0f, Mathf.Abs(pb.center.z - ob.center.z) - ob.extents.z - pb.extents.z);
                if (Mathf.Sqrt(dx * dx + dz * dz) < 1.0f) return true;
            }

            return false;
        }

        // How far a piece can be pushed in a direction before something stops it (a wall, a block, another piece); the piece is put back.
        float RemoteReach(GameObject piece, Vector2 dir, float max)
        {
            var start = piece.transform.position;
            var step = new Vector3(dir.x, 0f, dir.y) * 0.02f;
            float moved = 0f;
            while (moved < max)
            {
                var before = piece.transform.position;
                piece.transform.position = before + step;
                if (!CanStand(piece, out _)) { piece.transform.position = before; break; }
                moved += 0.02f;
            }

            piece.transform.position = start;
            return moved;
        }

        // A piece that stands at a wall goes to the middle of the free stretch of that wall (between the side walls, blocks or pieces).
        bool RemoteCenterAlongWall(GameObject piece)
        {
            var start = piece.transform.position;
            Vector2 wallDir = Vector2.zero;
            float nearest = 0.3f;
            foreach (var dir in new[] { new Vector2(1f, 0f), new Vector2(-1f, 0f), new Vector2(0f, 1f), new Vector2(0f, -1f) })
            {
                float gap = RemoteReach(piece, dir, 0.3f);   // toward this wall
                if (gap < nearest) { nearest = gap; wallDir = dir; }
            }

            if (wallDir == Vector2.zero) return false;   // not at a wall
            var along = new Vector2(-wallDir.y, wallDir.x);
            float forward = RemoteReach(piece, along, 8f);
            float back = RemoteReach(piece, -along, 8f);
            float shift = (forward - back) * 0.5f;
            if (Mathf.Abs(shift) < 0.03f) return false;
            piece.transform.position = start + new Vector3(along.x, 0f, along.y) * shift;
            if (!CanStand(piece, out _)) { piece.transform.position = start; return false; }
            return true;
        }

        bool _remoteNearPiece;      // the plan is "by that piece": only places next to it count, never one far away
        string _remoteNearTitle = "";

        bool _remoteCornerMode;   // the plan is a corner: a piece there must not stand across a window, and goes flush to both walls

        // Pushes a piece that stands by a wall (inward = the direction from the wall into the room) right up to the wall,
        // as far as it still may stand there: no gap between the piece and the wall.
        void SnapToWall(GameObject piece, Vector2 inward)
        {
            // A coarse way first, then a fine one, so that the last centimetres are closed too.
            foreach (var size in new[] { 0.04f, 0.005f })
            {
                var step = new Vector3(inward.x, 0f, inward.y) * size;
                int most = size > 0.01f ? 25 : 12;
                for (int i = 0; i < most; i++)
                {
                    var before = piece.transform.position;
                    piece.transform.position = before - step;
                    if (!CanStand(piece, out _) || !ClearOfOpenings(piece, out _)) { piece.transform.position = before; break; }
                }
            }
        }

        // Straight against the wall, its back to it: a narrow free place (between a bath and a door) is missed by the coarse search.
        bool RemoteFlush(GameObject piece, RemoteTarget target, float yaw, int room)
        {
            if (!target.hasWall || target.hasWall2) return false;
            var at = target.point - target.wall * 0.35f;
            if (!WallSnap(piece, at, out var spot, out var wallYaw) || Mathf.Abs(Mathf.DeltaAngle(wallYaw, yaw)) > 1f) return false;
            if (room >= 0 && RoomAtPoint(spot) != room) return false;
            piece.transform.SetPositionAndRotation(new Vector3(spot.x, 0f, spot.y), Quaternion.Euler(0f, wallYaw, 0f));
            return CanStand(piece, out _) && ClearOfOpenings(piece, out _);
        }

        // Pushed to the wall, the piece stopped before it, at another piece (a bath) or at the swing of a door: this is not a place by
        // the wall. By a window a tall piece may stay a little away from the glass.
        bool RemoteShortOfWall(GameObject piece, RemoteTarget target, string near)
        {
            bool byWindow = RemoteHas(Fold(near), "викн", "окн", "window", "окон");
            bool Short(Vector2 inward)
            {
                var was = piece.transform.position;
                piece.transform.position = was - new Vector3(inward.x, 0f, inward.y) * 0.1f;
                bool free = CanStand(piece, out var why);
                piece.transform.position = was;
                return free ? !byWindow : why == PieceInTheWay;
            }

            return (target.hasWall && Short(target.wall)) || (target.hasWall2 && Short(target.wall2));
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
        // excludeQuery (the one being placed or moved) are not taken. room: only the pieces of this room (-1 = of the whole apartment).
        GameObject RemoteReference(string near, string excludeQuery, int room = -1)
        {
            bool InRoom(GameObject piece) => room < 0 || RoomOfPiece(piece) == room;
            var said = Array.FindAll(Fold(near).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), w => w != "биля");   // "біля" without its ending looks like "Білий" of a title
            foreach (var w in said)
            {
                if (w.Length < 3) continue;
                // "біля раковини / мийки": the kitchen cabinet with a sink stands in the scene under another name.
                if (RemoteHas(w, "раковин", "мийк", "мойк", "sink"))
                    for (int i = _furniture.Count - 1; i >= 0; i--)
                        if (_furniture[i] != null && _info.TryGetValue(_furniture[i], out var sinkInfo) && Fold(sinkInfo.Title).Contains("мийк") && InRoom(_furniture[i])) return _furniture[i];
                var kind = BestKind(w);
                if (!kind.HasValue) continue;
                // Of several tables "біля обіднього столу" is the one whose title has the most of the words said.
                GameObject reference = null;
                int most = -1;
                for (int i = _furniture.Count - 1; i >= 0; i--)
                {
                    var piece = _furniture[i];
                    if (piece == null || !_info.TryGetValue(piece, out var info)) continue;
                    if (!InRoom(piece)) continue;
                    int same = RemoteSameWords(info.Title, said);
                    if (same <= most || !(TitleHasWord(info.Title, kind.Value.Target, kind.Value.Extra) || NamesExactly(info.Title, w))) continue;
                    if (!string.IsNullOrWhiteSpace(excludeQuery) && TitleFits(info.Title, excludeQuery)) continue;
                    reference = piece;
                    most = same;
                }

                if (reference != null) return reference;
            }

            return null;
        }

        // With tables in two rooms "у спальню біля столу" means the table of the bedroom; a piece of another room only when this one has none.
        GameObject RemoteReferenceFor(string near, string excludeQuery, int room) =>
            (room >= 0 ? RemoteReference(near, excludeQuery, room) : null) ?? RemoteReference(near, excludeQuery);

        // The angle (yaw or yaw + 90) at which the longer side of the piece runs along the wall whose inward direction is <paramref name="wall"/>.
        static float AlongWallYaw(GameObject piece, float yaw, Vector2 wall)
        {
            piece.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            var size = RemoteBounds(piece).size;
            bool wallRunsAlongZ = Mathf.Abs(wall.x) > Mathf.Abs(wall.y);
            bool longSideAlongZ = size.z >= size.x;
            return wallRunsAlongZ == longSideAlongZ ? yaw : yaw + 90f;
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
            _remoteCornerMode = false;
            _remoteNearPiece = false;
            _remoteNearTitle = "";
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
            if (RemoteHas(n, "викн", "викно", "окн", "окно", "window", "окон")) mode = "window";
            else if (RemoteHas(n, "двер", "двери", "door", "дверц")) mode = "door";
            else if (RemoteHas(n, "кут", "кутку", "угол", "угл", "corner")) mode = "corner";
            else if (RemoteHas(n, "центр", "середин", "серед", "посередин", "middle", "center", "centre")) mode = "center";
            else if (RemoteHas(n, "стин", "стина", "стен", "стена", "wall")) mode = "wall";
            // "біля столу" / "напроти холодильника": the place is given by a piece that already stands in the apartment.
            var reference = (mode.Length == 0 || mode == "wall") ? RemoteReferenceFor(near, excludeQuery, roomIndex) : null;
            bool opposite = RemoteHas(n, "напрот", "навпрот", "напротив", "opposite", "across");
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
                _remoteNearPiece = true;
                _remoteNearTitle = referenceTitle;
                // Is the piece being placed the first of its kind by this one? Then it goes to the middle of an edge, not to a quarter.
                bool loneOfKind = true;
                if (!string.IsNullOrWhiteSpace(excludeQuery))
                    foreach (var other in _furniture)
                    {
                        if (other == null || other == reference || !_info.TryGetValue(other, out var oi) || !TitleFits(oi.Title, excludeQuery)) continue;
                        var ob = RemoteBounds(other);
                        float gapX = Mathf.Max(0f, Mathf.Abs(rb.center.x - ob.center.x) - ob.extents.x - rb.extents.x);
                        float gapZ = Mathf.Max(0f, Mathf.Abs(rb.center.z - ob.center.z) - ob.extents.z - rb.extents.z);
                        if (Mathf.Sqrt(gapX * gapX + gapZ * gapZ) < 0.8f) { loneOfKind = false; break; }
                    }

                // A bed: the head is the end at a wall; bedside pieces go there first ("біля узголів'я").
                Vector2 headDir = Vector2.zero;
                if (Fold(referenceTitle).Contains("лижк"))
                {
                    float nearestWall = 0.35f;
                    foreach (var dir in sides)
                    {
                        float gap = RemoteReach(reference, dir, 0.35f);
                        if (gap < nearestWall) { nearestWall = gap; headDir = dir; }
                    }
                }

                // Along a long edge two pieces stand at a quarter and three quarters of it, evenly; a short edge takes one in the middle.
                // Every spot is a candidate: the placing later takes the first one where the piece really fits (no wall, door, window
                // or other piece in the way), so the table by a window gets its chairs on the open sides.
                foreach (var side in sides)
                {
                    var along = new Vector2(-side.y, side.x);
                    float halfSide = Mathf.Abs(side.x) * half.x + Mathf.Abs(side.y) * half.y;
                    float halfAlong = Mathf.Abs(along.x) * half.x + Mathf.Abs(along.y) * half.y;
                    bool longEdge = halfAlong >= 0.55f;
                    var offsets = longEdge ? new[] { -0.5f, 0.5f, 0f, -1.5f, 1.5f } : new[] { 0f };
                    int farFrom = 2;
                    if (longEdge && loneOfKind)
                    {
                        // The first one of its kind at this piece (one chair at a desk): the middle of the edge, then the quarters.
                        offsets = new[] { 0f, -0.5f, 0.5f, -1.5f, 1.5f };
                        farFrom = 3;
                    }

                    if (headDir != Vector2.zero && longEdge && Mathf.Abs(Vector2.Dot(along, headDir)) > 0.9f)
                    {
                        // The head end of this long side first (a bedside piece next to the wall), then the old order.
                        float head = Mathf.Sign(Vector2.Dot(along, headDir)) * Mathf.Max(0.5f, 1f - 0.3f / halfAlong);
                        offsets = new[] { head, -0.5f, 0.5f, 0f, -1.5f, 1.5f };
                        farFrom = 4;
                    }

                    for (int k = 0; k < offsets.Length; k++)
                    {
                        var point = referenceCenter + side * (halfSide + 0.45f) + along * (offsets[k] * halfAlong);
                        // Square to the edge it stands at (never at a slant), the front to the table, pushed up to it afterwards.
                        float score = (longEdge ? 0f : 0.4f) + (k >= farFrom ? 1.2f : 0f) + Vector2.Distance(point, middle) * 0.1f + (roomIndex >= 0 && RoomAtPoint(point) != roomIndex ? 5f : 0f);
                        foreach (var other in _furniture)
                        {
                            if (other == null || other == reference) continue;
                            var ob = RemoteBounds(other);
                            if (Vector2.Distance(point, new Vector2(ob.center.x, ob.center.z)) < 0.45f) { score += 3f; break; }
                        }

                        targets.Add(new RemoteTarget { point = point, yaw = Mathf.Atan2(-side.x, -side.y) * Mathf.Rad2Deg, score = score, pull = side, hasPull = true });
                    }
                }

                targets.Sort((a, b) => a.score.CompareTo(b.score));
                where = (where.Length > 0 ? where + " " : "") + "біля «" + referenceTitle + "»";
                return null;
            }

            if (reference != null && opposite) mode = "wall";
            if (mode.Length == 0 && roomIndex < 0) return null;   // no wish: the middle of the apartment
            if (mode.Length == 0) mode = "center";
            _remoteCornerMode = mode == "corner";

            var rooms = new List<int>();
            if (roomIndex >= 0) rooms.Add(roomIndex); else for (int r = 0; r < _rooms.Count; r++) rooms.Add(r);

            // "в лівому нижньому кутку", "правий верхній кут": which corner, as the screen shows it (left/right of the camera, near/far).
            var cornerWant = Vector2.zero;
            string cornerText = "";
            if (mode == "corner")
            {
                RemoteCameraAxes(out var camRight, out var camForward);
                foreach (var w in n.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (RemoteHas(w, "лив", "лев", "left")) { cornerWant -= camRight; cornerText += "лівому "; }
                    else if (RemoteHas(w, "прав", "right")) { cornerWant += camRight; cornerText += "правому "; }
                    else if (RemoteHas(w, "нижн", "низ", "ближч", "ближн", "bottom", "front", "near")) { cornerWant -= camForward; cornerText += "нижньому "; }
                    else if (RemoteHas(w, "верхн", "верх", "дальн", "дальш", "top", "upper", "far")) { cornerWant += camForward; cornerText += "верхньому "; }
                }
            }

            foreach (int r in rooms)
            {
                if (mode == "center") { targets.Add(new RemoteTarget { point = _rooms[r].point, yaw = 0f, score = 0f }); continue; }
                if ((mode == "window" || mode == "door") && RemoteDistanceToOpening(_rooms[r].point, r, mode == "window") > 90f) continue;

                // "навпроти вікна": the window nearest to the camera (the one the user means on the screen); the place is the wall across from it.
                InfraDoor facing = null;
                Vector2 facingInward = Vector2.zero;
                if (mode == "window" && opposite)
                {
                    RemoteCameraAxes(out _, out var camAhead);
                    float lowest = float.MaxValue;
                    foreach (var d in _iDoors)
                    {
                        if (!d.window || (d.ra != r && d.rb != r)) continue;
                        float k = Vector2.Dot(d.mid - _rooms[r].point, camAhead);
                        if (k < lowest) { lowest = k; facing = d; facingInward = d.ra == r ? d.n : -d.n; }
                    }
                }

                if (mode == "window" && facing == null)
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
                    if (facing != null)
                    {
                        // The wall across: its spots face against the window's inward direction; the middle of the window's width first.
                        bool across = Vector2.Dot(s.n, -facingInward) > 0.9f;
                        var alongWin = new Vector2(-facingInward.y, facingInward.x);
                        score = (across ? 0f : 20f) + Mathf.Abs(Vector2.Dot(s.p - facing.mid, alongWin)) + (toDoor < 0.8f ? 5f : 0f);
                    }
                    else if (mode == "window") score = RemoteDistanceToOpening(s.p, r, true) + (toDoor < 0.8f ? 5f : 0f);
                    else if (mode == "door") score = Mathf.Abs(toDoor - 1.2f) + (toDoor < 0.8f ? 5f : 0f);
                    else if (mode == "corner")
                    {
                        score = (s.corner ? 0f : 3f) + (toDoor < 0.8f ? 5f : 0f);
                        var fromMiddle = s.p - _rooms[r].point;
                        if (cornerWant.sqrMagnitude > 0.01f && fromMiddle.sqrMagnitude > 0.01f) score -= Vector2.Dot(fromMiddle.normalized, cornerWant.normalized) * 2f;   // the wanted corner first
                    }
                    else if (reference != null && opposite) score = -Vector2.Distance(s.p, referenceCenter) + (toDoor < 0.8f ? 5f : 0f);   // the wall farthest from the piece
                    else score = toDoor < 0.8f ? 5f : 0f;
                    if (s.corner)
                    {
                        // A corner has two walls: face the room along the longer way, then push the piece flush to both walls.
                        var nx = new Vector2(Mathf.Sign(s.n.x), 0f);
                        var ny = new Vector2(0f, Mathf.Sign(s.n.y));
                        bool xFirst = Mathf.Abs(s.n.x) >= Mathf.Abs(s.n.y);
                        var face = xFirst ? nx : ny;
                        var other = xFirst ? ny : nx;
                        targets.Add(new RemoteTarget { point = s.p + s.n * 0.45f, yaw = Mathf.Atan2(face.x, face.y) * Mathf.Rad2Deg, score = score, wall = face, hasWall = true, wall2 = other, hasWall2 = true });
                    }
                    else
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
            var phrase = mode == "window" ? (opposite ? "навпроти вікна" : "біля вікна") : mode == "door" ? "біля дверей" : mode == "corner" ? (cornerText.Length > 0 ? "у " + cornerText + "куті" : "у куті") : mode == "wall" ? (reference != null && opposite ? "біля стіни навпроти «" + referenceTitle + "»" : "біля стіни") : "посередині";
            where = where.Length > 0 ? where + " " + phrase : phrase;
            return null;
        }

        // left / right / near (closer to the camera) / far (farther from the camera), or "" when the words name no side. n is folded.
        static string RemoteSideWord(string n)
        {
            foreach (var w in n.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (RemoteHas(w, "лив", "злив", "лев", "слев", "left", "ливор", "левее")) return "left";
                if (RemoteHas(w, "прав", "справ", "right", "праворуч", "правее")) return "right";
                if (RemoteHas(w, "ближч", "ближе", "front", "near", "ближн")) return "near";
                if (RemoteHas(w, "позад", "дали", "подальш", "дальш", "behind", "far")) return "far";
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

            bool window = RemoteHas(n, "викн", "окн", "window", "окон");
            bool door = !window && RemoteHas(n, "двер", "door", "дверц");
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

            var reference = RemoteReferenceFor(near, excludeQuery, roomIndex);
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

        static Vector2[] OpeningZone(InfraDoor d, float depth, float beside = 0.1f)
        {
            var along = d.dir * (d.width * 0.5f + beside);
            var across = d.n * depth;
            return new[] { d.mid - along - across, d.mid + along - across, d.mid + along + across, d.mid - along + across };
        }

        // Set while the chat asked to ignore doors and windows (the user agreed, or a place is only being tried out).
        bool _ignoreOpenings;

        /// <summary>What to do when the best place is in the way of a door or a window: 0 ask the user first, 1 stand there, 2 never (take another place).</summary>
        public int RemoteOpenings;

        bool ClearOfOpenings(GameObject piece, out string reason, float beside = 0.1f, bool swing = false)
        {
            reason = "";
            if (_ignoreOpenings) return true;
            if (_iDoors == null || _iDoors.Count == 0 || !_info.TryGetValue(piece, out var info)) return true;
            var area = Footprint(piece);
            // Anything but a low piece must not stand across a window in a corner: it looks wrong even when it is under the sill.
            bool tall = info.Local.size.y > (_remoteCornerMode ? 0.6f : RemoteTallPiece);
            foreach (var d in _iDoors)
            {
                if (!d.window)
                {
                    if (Overlap(area, OpeningZone(d, swing ? Mathf.Max(RemoteDoorClear, d.width + 0.05f) : RemoteDoorClear, beside))) { reason = "там відчиняються двері."; return false; }
                }
                else if (tall && Overlap(area, OpeningZone(d, RemoteWindowClear, beside))) { reason = "там вікно, а меблі високі."; return false; }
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
