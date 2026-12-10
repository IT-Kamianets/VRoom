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
        public async void RemotePlace(string query, bool hasPoint, float x, float z, float angle)
        {
            if (RemoteStatus == "working") { return; }
            RemoteStatus = "working";

            try
            {
                if (!Ready || _walls.Count == 0) { RemoteStatus = "error: Спочатку відкрийте проект і побудуйте стіни квартири."; return; }
                if (_loadingModel || _carry != null) { RemoteStatus = "error: VRoom зараз займається іншими меблями."; return; }

                if (_remoteCatalog == null) _remoteCatalog = await AssetraCatalog.LoadAsync();
                if (this == null) return;

                var item = FindCatalogItem(query);
                if (item == null) { RemoteStatus = "error: У каталозі немає моделі за запитом «" + query + "»."; return; }

                var piece = await LoadPiece(item.Title, item.PlayUrl);
                if (this == null || piece == null) return;

                var middle = hasPoint ? new Vector2(x, z) : Middle();
                if (!FindSpot(piece, middle, angle, out var reason))
                {
                    _info.Remove(piece);
                    Destroy(piece);
                    RemoteStatus = "error: Немає вільного місця для «" + item.Title + "»: " + reason;
                    return;
                }

                PushUndo();
                _furniture.Add(piece);
                Save();
                _error = false;
                _message = "«" + item.Title + "» поставлено командою з чату.";
                var p = piece.transform.position;
                RemoteStatus = "ok: «" + item.Title + "» стоїть у точці (" + p.x.ToString("0.00", CultureInfo.InvariantCulture) + ", " + p.z.ToString("0.00", CultureInfo.InvariantCulture) + ").";
                Version++;
            }
            catch (Exception exception)
            {
                RemoteStatus = "error: " + exception.Message;
            }
        }

        /// <summary>Removes the last placed piece whose title contains one of the words (separated by |).</summary>
        public void RemoteRemove(string query)
        {
            var words = Words(query);
            for (int i = _furniture.Count - 1; i >= 0; i--)
            {
                var piece = _furniture[i];
                if (piece == null || !_info.TryGetValue(piece, out var info)) continue;
                if (!Matches(info.Title, words)) continue;
                DeleteFurniture(piece);
                RemoteStatus = "ok: «" + info.Title + "» видалено.";
                return;
            }

            RemoteStatus = "error: Серед меблів немає «" + query + "».";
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
            var wanted = (name ?? "").Trim().ToLowerInvariant();
            int found = -1;
            for (int i = 0; i < _projects.Count && found < 0; i++) if (_projects[i].name.ToLowerInvariant() == wanted) found = i;
            for (int i = 0; i < _projects.Count && found < 0; i++) if (wanted.Length > 0 && _projects[i].name.ToLowerInvariant().Contains(wanted)) found = i;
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

        AssetraCatalog.Item FindCatalogItem(string query)
        {
            var words = Words(query);
            if (words.Length == 0) return null;
            foreach (var item in _remoteCatalog) if (Matches(item.Title, words)) return item;
            foreach (var item in _remoteCatalog) if (Matches(item.Category, words)) return item;
            return null;
        }

        Vector2 Middle()
        {
            var pts = Points();
            if (pts.Count == 0) return Vector2.zero;
            var sum = Vector2.zero;
            foreach (var p in pts) sum += p;
            return sum / pts.Count;
        }

        // Looks for a place around the wanted point, ring after ring, where the piece may stand.
        bool FindSpot(GameObject piece, Vector2 around, float angle, out string reason)
        {
            reason = "";
            const float step = 0.25f;
            for (int ring = 0; ring <= 40; ring++)
            {
                int count = ring == 0 ? 1 : ring * 8;
                for (int i = 0; i < count; i++)
                {
                    float turn = Mathf.PI * 2f * i / count;
                    var spot = around + new Vector2(Mathf.Cos(turn), Mathf.Sin(turn)) * (ring * step);
                    piece.transform.SetPositionAndRotation(new Vector3(spot.x, 0f, spot.y), Quaternion.Euler(0f, angle, 0f));
                    if (CanStand(piece, out reason)) return true;
                }
            }

            return false;
        }
    }
}
