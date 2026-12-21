using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>One finish: a floor covering, a wall covering or a ceiling covering. The picture is drawn by the program (no files).</summary>
    public sealed class FinishItem
    {
        public string id, surface, category, title, pattern;
        public Color a, b, c;
        public int n;            // how many planks / tiles / stripes across one picture
        public float scale;      // metres covered by one picture
        public float gloss;      // 0 matt ... 1 glossy
        public bool plain;       // a flat colour (paint): no picture is needed
    }

    /// <summary>
    /// The catalog of finishes: laminate, linoleum, tiles, parquet, boards for the floor; paint, wallpaper, tiles, brick, panels for the
    /// walls; paint and panels for the ceiling. Pictures are made once, in a way that repeats without a seam.
    /// </summary>
    public static class FinishCatalog
    {
        public const string Floor = "floor", Wall = "wall", Ceiling = "ceiling";
        public static readonly string[] Surfaces = { Floor, Wall, Ceiling };
        public static readonly string[] SurfaceNames = { "Підлога", "Стіни", "Стеля" };

        public static readonly List<FinishItem> Items = new List<FinishItem>();
        static readonly Dictionary<string, FinishItem> ById = new Dictionary<string, FinishItem>();
        static readonly Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>();

        static Color C(string hex) { ColorUtility.TryParseHtmlString("#" + hex, out var color); return color; }

        static void Add(string surface, string category, string id, string title, string pattern, string a, string b = "FFFFFF", string c = "FFFFFF", int n = 4, float scale = 1f, float gloss = 0.25f)
        {
            var it = new FinishItem { id = id, surface = surface, category = category, title = title, pattern = pattern, a = C(a), b = C(b), c = C(c), n = n, scale = scale, gloss = gloss, plain = pattern == "plain" };
            Items.Add(it);
            ById[id] = it;
        }

        static FinishCatalog()
        {
            // ---- floor: laminate
            Add(Floor, "Ламінат", "f-lam-oak", "Дуб світлий", "planks", "DDBE90", "C9A36F", "7A5C38", 6, 1.2f, 0.3f);
            Add(Floor, "Ламінат", "f-lam-oak-nat", "Дуб натуральний", "planks", "C79B63", "B0864F", "6A4A2A", 6, 1.2f, 0.3f);
            Add(Floor, "Ламінат", "f-lam-oak-dark", "Дуб темний", "planks", "8C5E37", "744826", "3E2814", 6, 1.2f, 0.3f);
            Add(Floor, "Ламінат", "f-lam-walnut", "Горіх", "planks", "6E4529", "5B381F", "2E1B0D", 6, 1.2f, 0.3f);
            Add(Floor, "Ламінат", "f-lam-grey", "Сірий ясен", "planks", "A8A19A", "8F887F", "55504A", 6, 1.2f, 0.3f);
            Add(Floor, "Ламінат", "f-lam-white", "Вибілений дуб", "planks", "E8E1D5", "D9CFBF", "9A8F7E", 6, 1.2f, 0.3f);
            Add(Floor, "Ламінат", "f-lam-diag", "Дуб, по діагоналі", "diagplanks", "D2AE7B", "BC955E", "6F5232", 6, 1.2f, 0.3f);

            // ---- floor: linoleum
            Add(Floor, "Лінолеум", "f-lin-beige", "Бежевий", "speckle", "D9C9A5", "C2AE85", "FFFFFF", 4, 1f, 0.15f);
            Add(Floor, "Лінолеум", "f-lin-grey", "Сірий", "speckle", "B9B9B6", "9C9C99", "FFFFFF", 4, 1f, 0.15f);
            Add(Floor, "Лінолеум", "f-lin-blue", "Сіро-блакитний", "speckle", "9FB0BF", "84969F", "FFFFFF", 4, 1f, 0.15f);
            Add(Floor, "Лінолеум", "f-lin-brown", "Коричневий", "speckle", "8B6B4F", "6F523A", "FFFFFF", 4, 1f, 0.15f);
            Add(Floor, "Лінолеум", "f-lin-terra", "Теракотовий", "speckle", "B9715A", "9C5A45", "FFFFFF", 4, 1f, 0.15f);
            Add(Floor, "Лінолеум", "f-lin-green", "Оливковий", "speckle", "9DA67C", "838C62", "FFFFFF", 4, 1f, 0.15f);
            Add(Floor, "Лінолеум", "f-lin-wood", "Під дошку", "planks", "C8A77B", "B4915F", "6E5535", 3, 1.5f, 0.15f);

            // ---- floor: tiles
            Add(Floor, "Плитка", "f-tile-white", "Біла", "tiles", "EEEDE9", "EEEDE9", "BDBBB5", 4, 1.2f, 0.7f);
            Add(Floor, "Плитка", "f-tile-grey", "Сіра", "tiles", "A7A8AA", "A7A8AA", "7C7D80", 4, 1.2f, 0.6f);
            Add(Floor, "Плитка", "f-tile-beige", "Бежева", "tiles", "D8C7A8", "D8C7A8", "A8977A", 4, 1.2f, 0.6f);
            Add(Floor, "Плитка", "f-tile-graphite", "Графіт", "tiles", "4A4C52", "4A4C52", "2B2C30", 4, 1.2f, 0.6f);
            Add(Floor, "Плитка", "f-tile-terra", "Теракот", "tiles", "B5654A", "B5654A", "7E4332", 4, 1.2f, 0.5f);
            Add(Floor, "Плитка", "f-tile-check", "Шахова, чорно-біла", "checker", "F1F0EC", "2A2B2F", "8D8D8D", 8, 2.4f, 0.7f);
            Add(Floor, "Плитка", "f-tile-checkgrey", "Шахова, сіра", "checker", "D7D7D5", "8E9094", "70727A", 8, 2.4f, 0.7f);
            Add(Floor, "Плитка", "f-tile-mosaic", "Мозаїка синя", "tiles", "3F7EA6", "3F7EA6", "C9D8E2", 16, 1.2f, 0.8f);
            Add(Floor, "Плитка", "f-tile-marble", "Мармур білий", "marble", "F0EEEA", "A9A8A8", "FFFFFF", 4, 2f, 0.8f);

            // ---- floor: parquet
            Add(Floor, "Паркет", "f-par-weave", "Плетінка, дуб", "basket", "CDA775", "B68E5C", "6B4F2E", 4, 1.2f, 0.4f);
            Add(Floor, "Паркет", "f-par-weave-dark", "Плетінка, горіх", "basket", "7C5233", "5F3C23", "32200F", 4, 1.2f, 0.4f);
            Add(Floor, "Паркет", "f-par-weave-ash", "Плетінка, ясен", "basket", "D9C8A8", "C6B38F", "7C6E54", 4, 1.2f, 0.4f);
            Add(Floor, "Паркет", "f-par-herring", "Ялинка, дуб", "herring", "CBA470", "B58C57", "5E4426", 4, 1.2f, 0.4f);
            Add(Floor, "Паркет", "f-par-herring-dark", "Ялинка, венге", "herring", "5A3B26", "46291A", "21120A", 4, 1.2f, 0.4f);

            // ---- floor: boards, concrete
            Add(Floor, "Дерево", "f-wood-light", "Дошка світла", "planks", "D8B98B", "C4A06F", "6F5535", 4, 1.5f, 0.2f);
            Add(Floor, "Дерево", "f-wood-honey", "Дошка медова", "planks", "BD8A4C", "A87638", "5F4020", 4, 1.5f, 0.2f);
            Add(Floor, "Дерево", "f-wood-dark", "Дошка темна", "planks", "5F4330", "4B3322", "241811", 4, 1.5f, 0.2f);
            Add(Floor, "Дерево", "f-wood-grey", "Дошка сіра", "planks", "9B948A", "857E74", "4B463F", 4, 1.5f, 0.2f);
            Add(Floor, "Камінь", "f-conc-light", "Бетон світлий", "concrete", "C3C3C1", "AEAEAC", "FFFFFF", 4, 2f, 0.2f);
            Add(Floor, "Камінь", "f-conc-dark", "Бетон темний", "concrete", "6D6E70", "59595C", "FFFFFF", 4, 2f, 0.2f);

            // ---- walls: paint
            string[,] paints =
            {
                { "w-p-white", "Білий", "F6F5F1" }, { "w-p-milk", "Молочний", "F1EBDD" }, { "w-p-cream", "Кремовий", "EAD9B5" }, { "w-p-beige", "Бежевий", "D9C3A0" },
                { "w-p-sand", "Пісочний", "CBB28A" }, { "w-p-lgrey", "Світло-сірий", "D5D6D6" }, { "w-p-grey", "Сірий", "A5A7A9" }, { "w-p-graphite", "Графіт", "5A5D63" },
                { "w-p-sky", "Блакитний", "B9D2E3" }, { "w-p-blue", "Синій", "4A6C93" }, { "w-p-navy", "Темно-синій", "27365A" }, { "w-p-mint", "М'ятний", "BFDDCB" },
                { "w-p-olive", "Оливковий", "9A9E73" }, { "w-p-green", "Зелений", "5F8062" }, { "w-p-rose", "Пудровий", "E5C3C1" }, { "w-p-peach", "Персиковий", "F0C9A9" },
                { "w-p-yellow", "Жовтий", "F0DC93" }, { "w-p-terra", "Теракотовий", "B9694F" }, { "w-p-lilac", "Бузковий", "C7B8D8" }, { "w-p-brown", "Шоколадний", "6B4A3A" },
            };
            for (int i = 0; i < paints.GetLength(0); i++) Add(Wall, "Фарба", paints[i, 0], paints[i, 1], "plain", paints[i, 2], "FFFFFF", "FFFFFF", 1, 1f, 0.1f);

            // ---- walls: wallpaper
            Add(Wall, "Шпалери", "w-wp-stripe-beige", "Смужка, беж", "stripes", "E9DFC9", "D9C9A5", "FFFFFF", 8, 0.8f, 0.05f);
            Add(Wall, "Шпалери", "w-wp-stripe-blue", "Смужка, блакить", "stripes", "EEF1F2", "BCD0DF", "FFFFFF", 8, 0.8f, 0.05f);
            Add(Wall, "Шпалери", "w-wp-stripe-green", "Смужка, зелень", "stripes", "EEF0E4", "B7C9A5", "FFFFFF", 8, 0.8f, 0.05f);
            Add(Wall, "Шпалери", "w-wp-stripe-grey", "Смужка, сірі", "stripes", "E7E7E5", "B8BABD", "FFFFFF", 8, 0.8f, 0.05f);
            Add(Wall, "Шпалери", "w-wp-dots", "Горошок", "dots", "F1E9DA", "D7A8A0", "FFFFFF", 6, 0.6f, 0.05f);
            Add(Wall, "Шпалери", "w-wp-dots-blue", "Горошок, синій", "dots", "ECEFF1", "6E8FB3", "FFFFFF", 6, 0.6f, 0.05f);
            Add(Wall, "Шпалери", "w-wp-diamond", "Геометрія, беж", "diamond", "E8DDC6", "C8B48A", "FFFFFF", 4, 0.8f, 0.05f);
            Add(Wall, "Шпалери", "w-wp-diamond-grey", "Геометрія, сіра", "diamond", "DADBDC", "9EA1A6", "FFFFFF", 4, 0.8f, 0.05f);
            Add(Wall, "Шпалери", "w-wp-floral", "Квіти, крем", "floral", "EFE6D2", "C7A67A", "FFFFFF", 1, 0.5f, 0.05f);
            Add(Wall, "Шпалери", "w-wp-floral-blue", "Квіти, блакить", "floral", "E9EEF2", "7FA0BE", "FFFFFF", 1, 0.5f, 0.05f);
            Add(Wall, "Шпалери", "w-wp-floral-rose", "Квіти, рожеві", "floral", "F3E7E4", "D49A9A", "FFFFFF", 1, 0.5f, 0.05f);

            // ---- walls: tiles, brick, panels
            Add(Wall, "Плитка", "w-t-subway-white", "Кабанчик, білий", "subway", "F2F1EE", "F2F1EE", "C9C7C1", 8, 0.8f, 0.75f);
            Add(Wall, "Плитка", "w-t-subway-grey", "Кабанчик, сірий", "subway", "A9ABAD", "A9ABAD", "7E8083", 8, 0.8f, 0.75f);
            Add(Wall, "Плитка", "w-t-subway-green", "Кабанчик, зелений", "subway", "6E9C86", "6E9C86", "E6EBE7", 8, 0.8f, 0.8f);
            Add(Wall, "Плитка", "w-t-subway-blue", "Кабанчик, синій", "subway", "3F6A94", "3F6A94", "E6EBF0", 8, 0.8f, 0.8f);
            Add(Wall, "Плитка", "w-t-square-white", "Квадратна біла", "tiles", "F0EFEB", "F0EFEB", "BFBDB6", 4, 1.2f, 0.7f);
            Add(Wall, "Плитка", "w-t-square-beige", "Квадратна бежева", "tiles", "DCCDB1", "DCCDB1", "A99A7E", 4, 1.2f, 0.7f);
            Add(Wall, "Плитка", "w-t-mosaic", "Мозаїка блакитна", "tiles", "7FB4C8", "7FB4C8", "E2EDF1", 16, 1.2f, 0.8f);
            Add(Wall, "Плитка", "w-t-marble", "Мармур", "marble", "F0EEEA", "A9A8A8", "FFFFFF", 4, 2f, 0.8f);
            Add(Wall, "Цегла", "w-b-red", "Цегла червона", "brick", "A4523C", "8E4330", "CFC6B8", 8, 1f, 0.1f);
            Add(Wall, "Цегла", "w-b-white", "Цегла біла", "brick", "ECEAE4", "DDDAD2", "B5B1A8", 8, 1f, 0.1f);
            Add(Wall, "Цегла", "w-b-grey", "Цегла сіра", "brick", "8C8E91", "7A7C80", "B7B7B5", 8, 1f, 0.1f);
            Add(Wall, "Дерево й бетон", "w-w-light", "Панелі світлі", "planksv", "D9BE95", "C7A877", "7D6240", 8, 1f, 0.2f);
            Add(Wall, "Дерево й бетон", "w-w-dark", "Панелі темні", "planksv", "5E4331", "4B3426", "241812", 8, 1f, 0.2f);
            Add(Wall, "Дерево й бетон", "w-w-grey", "Панелі сірі", "planksv", "A39D95", "8E887F", "55504A", 8, 1f, 0.2f);
            Add(Wall, "Дерево й бетон", "w-conc", "Бетон", "concrete", "BEBEBC", "A8A8A6", "FFFFFF", 4, 2f, 0.1f);

            // ---- ceiling
            Add(Ceiling, "Фарба", "c-p-white", "Білий", "plain", "FAF9F6", "FFFFFF", "FFFFFF", 1, 1f, 0.05f);
            Add(Ceiling, "Фарба", "c-p-cream", "Кремовий", "plain", "F0E6CF", "FFFFFF", "FFFFFF", 1, 1f, 0.05f);
            Add(Ceiling, "Фарба", "c-p-grey", "Світло-сірий", "plain", "DCDDDD", "FFFFFF", "FFFFFF", 1, 1f, 0.05f);
            Add(Ceiling, "Фарба", "c-p-sky", "Блакитний", "plain", "D5E3EE", "FFFFFF", "FFFFFF", 1, 1f, 0.05f);
            Add(Ceiling, "Фарба", "c-p-graphite", "Графіт", "plain", "5E6168", "FFFFFF", "FFFFFF", 1, 1f, 0.05f);
            Add(Ceiling, "Панелі", "c-pan-white", "Панелі білі", "planksv", "F2F1EE", "E6E4DF", "B9B6AF", 8, 1f, 0.2f);
            Add(Ceiling, "Панелі", "c-pan-wood", "Панелі дерево", "planksv", "D7B88C", "C4A276", "7D6240", 8, 1f, 0.2f);
            Add(Ceiling, "Панелі", "c-pan-dark", "Панелі темні", "planksv", "5E4331", "4B3426", "241812", 8, 1f, 0.2f);
            Add(Ceiling, "Плитка", "c-tile-white", "Плитка «Армстронг»", "tiles", "F3F3F1", "F3F3F1", "C5C5C1", 2, 1.2f, 0.1f);
        }

        public static FinishItem Find(string id) => !string.IsNullOrEmpty(id) && ById.TryGetValue(id, out var it) ? it : null;

        public static List<string> Categories(string surface)
        {
            var list = new List<string>();
            foreach (var it in Items) if (it.surface == surface && !list.Contains(it.category)) list.Add(it.category);
            return list;
        }

        public static List<FinishItem> Of(string surface, string category)
        {
            var list = new List<FinishItem>();
            foreach (var it in Items) if (it.surface == surface && (string.IsNullOrEmpty(category) || it.category == category)) list.Add(it);
            return list;
        }

        /// <summary>The picture of a finish (a flat colour for paint), made once.</summary>
        public static Texture2D TextureOf(FinishItem it, int preview = 0)
        {
            if (it == null) return null;
            int size = it.plain ? 8 : preview > 0 ? preview : 512;
            string key = it.id + ":" + size;
            if (Textures.TryGetValue(key, out var cached) && cached != null) return cached;
            bool mips = !it.plain && preview == 0;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mips) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, anisoLevel = 4, name = it.id };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Color c = it.plain ? it.a : Micro(Pixel(it, (x + 0.5f) / size, (y + 0.5f) / size, size), it, x, y, size);
                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(mips, false);
            Textures[key] = tex;
            return tex;
        }

        // ---------------------------------------------------------------- the pictures

        static int Mod(int a, int m) => ((a % m) + m) % m;

        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + seed * 1442695041;
                h = (h ^ (h >> 13)) * 1274126177;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        // smooth noise that repeats every px x py steps
        static float VNoise(float x, float y, int px, int py, int seed)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            int x0 = Mod(xi, px), x1 = Mod(xi + 1, px), y0 = Mod(yi, py), y1 = Mod(yi + 1, py);
            float a = Mathf.Lerp(Hash(x0, y0, seed), Hash(x1, y0, seed), fx);
            float b = Mathf.Lerp(Hash(x0, y1, seed), Hash(x1, y1, seed), fx);
            return Mathf.Lerp(a, b, fy);
        }

        static float Fbm(float u, float v, int period, int seed)
        {
            float sum = 0f, amp = 0.5f;
            for (int o = 0; o < 4; o++)
            {
                int p = period << o;
                sum += amp * VNoise(u * p, v * p, p, p, seed + o);
                amp *= 0.5f;
            }

            return sum / 0.9375f;
        }

        static Color Shade(Color c, float k) => new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), 1f);

        // planks laid in rows; every row has its own joint position, every plank its own tone, and the grain runs along it
        static Color Planks(float u, float v, FinishItem it, int seed, bool along)
        {
            int rows = Mathf.Max(2, it.n);
            float rv = v * rows;
            int row = Mathf.FloorToInt(rv);
            float fr = rv - row;
            int r = Mod(row, rows);
            float off = Hash(r, 3, seed);
            float pu = u + off;
            int plank = Mathf.FloorToInt(pu);
            float fu = pu - plank;
            int shift = Mathf.FloorToInt(Hash(r, plank, seed + 9) * 50f);   // a different cut of the board for every plank
            float tone = Hash(r, Mod(plank, 2), seed + 1);
            var baseColor = Color.Lerp(it.a, it.b, tone);
            int py = rows * 24;
            float g1 = VNoise(u * 3f + shift * 3f, v * py, 3, py, seed + 7);
            float g2 = VNoise(u * 9f + shift * 9f, v * py * 2f, 9, py * 2, seed + 13);
            float g3 = VNoise(u * 24f, v * rows * 90f, 24, rows * 90, seed + 21);
            float rings = 0.5f + 0.5f * Mathf.Sin((fr * 14f + g1 * 5f + shift) * 1.0f);
            float k = 0.84f + 0.10f * g1 + 0.08f * g2 + 0.05f * g3 + 0.07f * rings;
            var color = Shade(baseColor, k);
            float knot = VNoise(u * 2f + shift, v * rows * 2f, 2, rows * 2, seed + 31);
            if (knot > 0.9f) color = Shade(color, 0.8f);
            // the dark gap between planks and a soft edge
            float edge = Mathf.Min(fr, 1f - fr) * rows;   // grows with the plank width
            float endGap = Mathf.Min(fu, 1f - fu) / 0.004f;
            if (fr < 0.035f || fr > 0.965f || fu < 0.003f) color = Color.Lerp(color, it.c, 0.85f);
            else if (fr < 0.07f) color = Shade(color, 0.92f + 0.08f * (fr - 0.035f) / 0.035f);
            else if (fr > 0.93f) color = Shade(color, 1.0f - 0.06f * (fr - 0.93f) / 0.035f);
            return color;
        }

        static Color Pixel(FinishItem it, float u, float v, int size)
        {
            int seed = it.id.GetHashCode() & 0xFFFF;
            switch (it.pattern)
            {
                case "planks": return Planks(u, v, it, seed, true);
                case "planksv": return Planks(v, u, it, seed, true);
                case "diagplanks": return Planks(Frac(u + v), Frac(u - v), it, seed, true);
                case "tiles": return Tiles(u, v, it, seed, false);
                case "checker": return Tiles(u, v, it, seed, true);
                case "subway": return Subway(u, v, it, seed, false);
                case "brick": return Subway(u, v, it, seed, true);
                case "basket": return Basket(u, v, it, seed);
                case "herring": return Herring(u, v, it, seed);
                case "stripes":
                    {
                        float t = u * it.n;
                        bool band = ((int)Mathf.Floor(t)) % 2 == 0;
                        float weave = 0.96f + 0.04f * Hash((int)(u * size), (int)(v * size), seed);
                        float ft = t - Mathf.Floor(t);
                        var c = band ? it.a : it.b;
                        if (ft < 0.04f || ft > 0.96f) c = Color.Lerp(it.a, it.b, 0.5f);
                        return Shade(c, weave);
                    }
                case "dots":
                    {
                        float fu = Frac(u * it.n) - 0.5f, fv = Frac(v * it.n) - 0.5f;
                        float iu = Mathf.Floor(u * it.n), iv = Mathf.Floor(v * it.n);
                        float off = ((int)iv % 2 == 0) ? 0f : 0.5f;   // every other row shifted
                        fu = Frac(u * it.n + off) - 0.5f;
                        float d = Mathf.Sqrt(fu * fu + fv * fv);
                        return Shade(d < 0.2f ? it.b : it.a, 0.97f + 0.03f * Hash((int)(u * size), (int)(v * size), seed));
                    }
                case "diamond":
                    {
                        float fu = Frac(u * it.n), fv = Frac(v * it.n);
                        float d = Mathf.Abs(fu - 0.5f) + Mathf.Abs(fv - 0.5f);
                        bool line = Mathf.Abs(d - 0.4f) < 0.035f;
                        bool core = d < 0.1f;
                        return Shade(line || core ? it.b : it.a, 0.97f + 0.03f * Hash((int)(u * size), (int)(v * size), seed));
                    }
                case "floral":
                    {
                        bool motif = Flower(u, v, 0.25f, 0.25f) || Flower(u, v, 0.75f, 0.75f);
                        bool dot = Dot(u, v, 0.75f, 0.25f, 0.04f) || Dot(u, v, 0.25f, 0.75f, 0.04f);
                        return Shade(motif || dot ? it.b : it.a, 0.97f + 0.03f * Hash((int)(u * size), (int)(v * size), seed));
                    }
                case "speckle":
                    {
                        float low = Fbm(u, v, 4, seed);
                        var c = Color.Lerp(it.a, it.b, low * 0.6f);
                        float h = Hash((int)(u * size), (int)(v * size), seed);
                        if (h > 0.985f) c = Color.Lerp(c, it.b, 0.8f);
                        else if (h < 0.01f) c = Shade(c, 1.12f);
                        return c;
                    }
                case "marble":
                    {
                        float warp = Fbm(u, v, 3, seed);
                        float vein = Mathf.Abs(Mathf.Sin((u * 2f + v * 1f + warp * 2.2f) * Mathf.PI * 2f));
                        float line = Mathf.Pow(1f - vein, 14f);
                        float cloud = Fbm(u, v, 5, seed + 11);
                        var c = Color.Lerp(it.a, Shade(it.a, 0.93f), cloud);
                        return Color.Lerp(c, it.b, line * 0.8f);
                    }
                default:   // concrete
                    {
                        float n1 = Fbm(u, v, 6, seed);
                        return Shade(Color.Lerp(it.a, it.b, n1), 0.95f + 0.1f * Hash((int)(u * size), (int)(v * size), seed));
                    }
            }
        }

        // fine grain over everything: pores, plaster, glaze
        static Color Micro(Color c, FinishItem it, int x, int y, int size)
        {
            float n = Hash(x, y, 77);
            float soft = VNoise(x / (float)size * 32f, y / (float)size * 32f, 32, 32, 5);
            float amount = it.gloss > 0.5f ? 0.025f : 0.05f;
            return Shade(c, 1f + (n - 0.5f) * amount + (soft - 0.5f) * amount * 1.5f);
        }

        static float Frac(float x) => x - Mathf.Floor(x);

        static bool Dot(float u, float v, float cx, float cy, float r)
        {
            float du = u - cx, dv = v - cy;
            return du * du + dv * dv < r * r;
        }

        static bool Flower(float u, float v, float cx, float cy)
        {
            float du = u - cx, dv = v - cy;
            float r = Mathf.Sqrt(du * du + dv * dv);
            float a = Mathf.Atan2(dv, du);
            return r < 0.2f * (0.55f + 0.45f * Mathf.Abs(Mathf.Cos(2f * a))) || r < 0.035f;
        }

        // square tiles with grout; checker = every other tile is the second colour
        static Color Tiles(float u, float v, FinishItem it, int seed, bool checker)
        {
            int n = Mathf.Max(1, it.n);
            float tu = u * n, tv = v * n;
            int iu = Mathf.FloorToInt(tu), iv = Mathf.FloorToInt(tv);
            float fu = tu - iu, fv = tv - iv;
            float grout = Mathf.Min(0.05f * (n > 8 ? 2f : 1f), 0.12f);
            var baseColor = checker && ((iu + iv) % 2 != 0) ? it.b : it.a;
            float tone = 0.96f + 0.06f * Hash(Mod(iu, n), Mod(iv, n), seed);
            if (fu < grout || fv < grout) return Shade(it.c, 0.9f + 0.2f * Hash((int)(u * 512f), (int)(v * 512f), seed + 2));
            // a soft shine along one edge
            float bevel = Mathf.Min(Mathf.Min(fu - grout, fv - grout), 0.06f) / 0.06f;
            float sheen = 0.5f + 0.5f * Mathf.Sin((fu + fv) * 3.1f);
            float cloud = VNoise(u * 6f, v * 6f, 6, 6, seed + 4);
            return Shade(baseColor, tone * (0.9f + 0.07f * bevel + 0.03f * sheen + 0.05f * cloud));
        }

        // tiles or bricks laid in rows, each row shifted by half
        static Color Subway(float u, float v, FinishItem it, int seed, bool brick)
        {
            int rows = Mathf.Max(2, it.n);
            float rv = v * rows;
            int row = Mathf.FloorToInt(rv);
            float fr = rv - row;
            int cols = Mathf.Max(1, rows / 2);
            float pu = u * cols + (row % 2) * 0.5f;
            int col = Mod(Mathf.FloorToInt(pu), cols);
            float fu = pu - Mathf.Floor(pu);
            float gv = 0.07f, gu = 0.035f;
            if (fr < gv || fu < gu) return Shade(it.c, 0.88f + 0.22f * Hash((int)(u * 512f), (int)(v * 512f), seed + 2));
            float bev = Mathf.Min(Mathf.Min(fr - gv, fu - gu) * 14f, 1f);
            float tone = Hash(col, Mod(row, rows), seed);
            var baseColor = brick ? Color.Lerp(it.a, it.b, tone) : Shade(it.a, 0.97f + 0.05f * tone);
            if (brick) baseColor = Shade(baseColor, 0.92f + 0.14f * Hash((int)(u * 256f), (int)(v * 256f), seed + 5));
            return Shade(baseColor, 0.9f + 0.1f * Mathf.Clamp01(bev));
        }

        // blocks of three short planks, every other block turned across
        static Color Basket(float u, float v, FinishItem it, int seed)
        {
            int m = Mathf.Max(2, it.n);
            float bu = u * m, bv = v * m;
            int iu = Mathf.FloorToInt(bu), iv = Mathf.FloorToInt(bv);
            float fu = bu - iu, fv = bv - iv;
            bool turned = (iu + iv) % 2 != 0;
            float along = turned ? fv : fu;
            float across = turned ? fu : fv;
            float pw = across * 3f;
            int plank = Mathf.FloorToInt(pw);
            float fp = pw - plank;
            float tone = Hash(Mod(iu, m), Mod(iv, m) * 3 + plank, seed);
            var c = Color.Lerp(it.a, it.b, tone);
            float grain = VNoise(turned ? across * 20f : along * 6f, turned ? along * 6f : across * 20f, 20, 20, seed);
            c = Shade(c, 0.92f + 0.14f * grain);
            if (fp < 0.05f || fp > 0.95f || along < 0.02f || along > 0.98f) c = Color.Lerp(c, it.c, 0.7f);
            return c;
        }

        // herringbone: planks four times longer than wide, laid in a zig-zag
        static Color Herring(float u, float v, FinishItem it, int seed)
        {
            const int cells = 8;                 // a plank is 4 cells long and 1 cell wide
            float x = u * cells, y = v * cells;
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
            float fx = x - ix, fy = y - iy;
            // each 4x4 cell block holds a stair of planks: horizontal in even stairs, vertical in odd ones
            int diag = Mod(ix + iy, 8);
            int stair = diag / 4;
            int step = diag % 4;
            bool horizontal = stair == 0;
            float along = horizontal ? (step + fx) / 4f : (step + fy) / 4f;
            float across = horizontal ? fy : fx;
            int id = Mod(ix - (horizontal ? step : 0), cells) + Mod(iy - (horizontal ? 0 : step), cells) * 17 + (horizontal ? 3 : 0);
            float tone = Hash(id, id / 7, seed);
            var c = Color.Lerp(it.a, it.b, tone);
            float grain = VNoise(horizontal ? u * 24f : v * 24f, horizontal ? v * 80f : u * 80f, 24, 80, seed);
            c = Shade(c, 0.9f + 0.16f * grain);
            if (across < 0.06f || across > 0.94f || along < 0.015f) c = Color.Lerp(c, it.c, 0.75f);
            return c;
        }
    }
}
