using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The room doors of the furniture catalog. A door is not put on the floor like furniture: its model dresses a doorway of the
    /// plan. The look of a doorway is one word in the project: empty (the plain door VRoom draws itself), the name of a model that
    /// comes with the program (StreamingAssets/Doors, made by Blender/make_doors.py), or the address of a model of Assetra.
    /// </summary>
    public static class DoorCatalog
    {
        /// <summary>The kind of the catalog the doors are listed under.</summary>
        public const string Kind = "Двері";

        const string Own = "door:";   // the id of an item that comes with the program
        const string Slug = "door-";  // the same door is in Assetra under this and its name

        static readonly string[][] Shipped =
        {
            new[] { "classic", "Двері класичні, білі" },
            new[] { "neoclassic", "Двері неокласичні, сині з латунню" },
            new[] { "provence", "Двері прованс, з аркою і склом" },
            new[] { "artdeco", "Двері ар-деко, горіх і латунь" },
            new[] { "scandi", "Двері скандинавські, дубові рейки" },
            new[] { "japandi", "Двері японді, матове скло" },
            new[] { "modern", "Двері сучасні, графіт і латунь" },
            new[] { "loft", "Двері лофт, метал і скло" },
            new[] { "", "Двері звичайні" }
        };

        static List<AssetraCatalog.Item> _items;

        /// <summary>The doors that come with the program; the plain one is the last.</summary>
        public static List<AssetraCatalog.Item> Items
        {
            get
            {
                if (_items != null) return _items;
                _items = new List<AssetraCatalog.Item>();
                foreach (var door in Shipped)
                {
                    _items.Add(new AssetraCatalog.Item
                    {
                        Id = Own + door[0], Title = door[1], Category = Kind,
                        ModelUrl = door[0].Length > 0 ? File(door[0] + ".glb") : "", ImageUrl = File((door[0].Length > 0 ? door[0] : "plain") + ".jpg")
                    });
                }

                return _items;
            }
        }

        /// <summary>Puts the doors of the program into the models of Assetra, in place of their copies there: these open without the internet.</summary>
        public static void AddTo(List<AssetraCatalog.Item> models)
        {
            models.RemoveAll(m => m.Id != null && Array.Exists(Shipped, door => door[0].Length > 0 && m.Id == Slug + door[0]));
            models.AddRange(Items);
        }

        /// <summary>The name of every door begins with the word ("Шафа дводверна" is a wardrobe).</summary>
        public static bool IsDoor(string title) => (title ?? "").TrimStart().StartsWith("двер", StringComparison.OrdinalIgnoreCase);

        /// <summary>What a project keeps for a doorway with this door.</summary>
        public static string StyleOf(AssetraCatalog.Item item) => item.Id != null && item.Id.StartsWith(Own, StringComparison.Ordinal) ? item.Id.Substring(Own.Length) : item.ModelUrl;

        /// <summary>The name of a look, as the catalog calls it.</summary>
        public static string TitleOf(string style)
        {
            foreach (var door in Shipped) if (door[0] == (style ?? "")) return door[1];
            return "Двері з каталогу Assetra";
        }

        /// <summary>Where the model of this look is read from.</summary>
        public static string Address(string style) => style.Contains("://") ? AssetraCatalog.ForDevice(style) : File(style + ".glb");

        static string File(string name)
        {
            string folder = Application.streamingAssetsPath + "/Doors/";
            return folder.Contains("://") ? folder + name : new Uri(folder + name).AbsoluteUri;   // on the headset the files are inside the package
        }
    }
}
