using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// What a person can do with a piece of furniture: sit, lie down, open its doors and drawers, turn the water on, light a burner. The models are
    /// solid, so nothing in them says where a door or a tap is: for the models of the catalog it is written down here, for a model
    /// that was added later it is guessed from its name and size.
    /// Places are fractions of the front as one sees it standing before the piece: u from the left to the right, v from the bottom
    /// to the top; d goes from the back to the front.
    /// </summary>
    public sealed class FurnitureUse
    {
        public enum Hinge { Left, Right, Top, Bottom, Drawer }

        /// <summary>What is behind a door: plain shelves, a refrigerator, a freezer or an oven.</summary>
        public enum Inside { Shelves, Fridge, Freezer, Oven }

        public struct Door
        {
            public float u0, u1, v0, v1;
            public Hinge hinge;
            public Inside inside;
            public bool flat;        // a drawer under a basin: there is room for a shallow box only

            public Door(float u0, float u1, float v0, float v1, Hinge hinge, bool flat = false)
            {
                this.u0 = u0; this.u1 = u1; this.v0 = v0; this.v1 = v1; this.hinge = hinge; this.flat = flat; inside = Inside.Shelves;
            }

            public Door As(Inside what) { inside = what; return this; }
        }

        /// <summary>A burner of a stove: where the gas comes out, or the middle of the glass over an electric coil.</summary>
        public struct Burner
        {
            public float u, v, d;
            public float radius;     // metres: of the cap of a gas burner, of an electric ring
            public bool gas;

            public Burner(float u, float v, float d, float radius, bool gas) { this.u = u; this.v = v; this.d = d; this.radius = radius; this.gas = gas; }
        }

        public float[] seats;            // where one sits (u); null = not a seat
        public float seatDepth = 0.5f;   // d of the seat
        public bool bed, bath, table;
        public Door[] doors;             // null = nothing to open
        public bool basin;               // a basin hangs inside: what is behind the doors is not cleared out
        public Vector3? tap;             // u, v, d of the mouth of the tap
        public bool shower;
        public Burner[] burners;         // null = not a stove

        public bool Any => seats != null || bed || bath || table || doors != null || tap.HasValue || burners != null;

        static Door L(float u0, float u1, float v0, float v1) => new Door(u0, u1, v0, v1, Hinge.Left);
        static Door R(float u0, float u1, float v0, float v1) => new Door(u0, u1, v0, v1, Hinge.Right);
        static Door T(float u0, float u1, float v0, float v1) => new Door(u0, u1, v0, v1, Hinge.Top);
        static Door B(float u0, float u1, float v0, float v1) => new Door(u0, u1, v0, v1, Hinge.Bottom);
        static Door S(float u0, float u1, float v0, float v1, bool flat = false) => new Door(u0, u1, v0, v1, Hinge.Drawer, flat);

        static readonly Dictionary<string, FurnitureUse> Known = new Dictionary<string, FurnitureUse>
        {
            ["Бежева шафа з трьома дверцятами"] = new FurnitureUse { doors = new[] { L(0f, 0.332f, 0.021f, 1f), R(0.332f, 0.665f, 0.021f, 1f), R(0.665f, 1f, 0.021f, 1f) } },
            ["Сучасна шафа, дуб"] = new FurnitureUse { doors = new[] { L(0.016f, 0.5f, 0.05f, 0.988f), R(0.5f, 0.984f, 0.05f, 0.988f) } },
            ["Бежевий комод з двома шухлядами"] = new FurnitureUse { doors = new[] { S(0f, 1f, 0.584f, 0.902f), S(0f, 1f, 0.113f, 0.539f) } },
            ["Білий письмовий стіл з шухлядами"] = new FurnitureUse { table = true, doors = new[] { S(0.68f, 1f, 0.735f, 0.918f), S(0.68f, 1f, 0.444f, 0.704f), S(0.68f, 1f, 0.093f, 0.409f) } },
            // built in: over the refrigerator there is a kitchen cabinet; on the double one the display says which side is the freezer
            ["Двійний холодильник"] = new FurnitureUse { doors = new[] { T(0.02f, 0.5f, 0.87f, 0.995f), T(0.5f, 0.98f, 0.87f, 0.995f), L(0.02f, 0.46f, 0.045f, 0.865f).As(Inside.Freezer), R(0.46f, 0.98f, 0.045f, 0.865f).As(Inside.Fridge) } },
            ["Одинарний холодильник"] = new FurnitureUse { doors = new[] { T(0.035f, 0.965f, 0.862f, 0.995f), R(0.035f, 0.965f, 0.054f, 0.856f).As(Inside.Fridge) } },
            ["Дерев'яна настінна шафка"] = new FurnitureUse { doors = new[] { T(0f, 1f, 0f, 1f) } },
            ["Дубова прикроватна тумба"] = new FurnitureUse { doors = new[] { S(0.032f, 0.968f, 0.417f, 0.71f) } },
            ["Скандинавська прикроватна тумбочка"] = new FurnitureUse { doors = new[] { S(0.06f, 0.94f, 0.555f, 0.963f) } },
            ["Дубова ТВ-тумба"] = new FurnitureUse { doors = new[] { S(0f, 0.298f, 0.13f, 0.922f), S(0.298f, 0.706f, 0.13f, 0.53f), S(0.706f, 1f, 0.13f, 0.922f) } },
            ["Дубова тумба під умивальник"] = new FurnitureUse { basin = true, tap = new Vector3(0.47f, 0.93f, 0.51f), doors = new[] { S(0.032f, 0.966f, 0.665f, 0.808f, true), S(0.032f, 0.966f, 0.067f, 0.662f) } },
            ["Кухонна тумба з мийкою"] = new FurnitureUse { basin = true, tap = new Vector3(0.452f, 0.875f, 0.5f), doors = new[] { L(0.01f, 1f, 0.095f, 0.652f) } },
            ["Мінімалістичний стіл з мармуровою стільницею"] = new FurnitureUse { doors = new[] { S(0.022f, 0.98f, 0.134f, 0.952f) } },
            ["Кухонна плита з духовкою"] = new FurnitureUse
            {
                burners = new[] { new Burner(0.3488f, 0.9640f, 0.2553f, 0.046f, true), new Burner(0.3077f, 0.9615f, 0.6379f, 0.046f, true), new Burner(0.7055f, 0.9490f, 0.243f, 0.092f, false), new Burner(0.7017f, 0.9460f, 0.55f, 0.092f, false) },
                doors = new[] { B(0.1592f, 0.8516f, 0.2495f, 0.7375f).As(Inside.Oven) }
            },
            ["Низька кремова тумба"] = new FurnitureUse { doors = new[] { L(0f, 0.347f, 0.078f, 1f), L(0.347f, 0.654f, 0.078f, 1f), R(0.654f, 1f, 0.078f, 1f) } },
            ["Душова кабіна зі скляними дверима"] = new FurnitureUse { shower = true, tap = new Vector3(0.49f, 0.855f, 0.6f) },
            ["Прямокутна ванна зі змішувачем"] = new FurnitureUse { bath = true, tap = new Vector3(0.82f, 0.85f, 0.5f) },
            ["Підвісний унітаз"] = new FurnitureUse { seats = new[] { 0.5f }, seatDepth = 0.62f },
            ["Бежевий диван з подушками"] = new FurnitureUse { seats = new[] { 0.21f, 0.5f, 0.79f }, seatDepth = 0.6f },
        };

        static readonly FurnitureUse Nothing = new FurnitureUse();

        /// <summary>What can be done with this model; never null.</summary>
        public static FurnitureUse Of(string title, Vector3 size)
        {
            if (Known.TryGetValue(title.Trim(), out var use)) return use;
            string name = title.ToLowerInvariant().Replace('’', '\'').Replace('ʼ', '\'');
            bool Has(params string[] words) { foreach (var word in words) if (name.Contains(word)) return true; return false; }

            if (Has("ліжк", "bed ", "кроват") && size.y < 1.6f && size.z > 1.2f) return new FurnitureUse { bed = true };
            if (Has("диван", "софа", "sofa", "couch"))
                return new FurnitureUse { seats = size.x > 1.9f ? new[] { 0.21f, 0.5f, 0.79f } : size.x > 1.3f ? new[] { 0.3f, 0.7f } : new[] { 0.5f }, seatDepth = 0.6f };
            if (Has("крісл", "стілець", "стільчик", "табурет", "пуф", "лавк", "лава", "chair", "stool", "bench", "унітаз", "біде", "toilet"))
                return new FurnitureUse { seats = new[] { 0.5f }, seatDepth = Has("унітаз", "toilet") ? 0.62f : 0.55f };
            if (Has("ванна", "джакузі", "bathtub") && size.y < 1.3f && Mathf.Max(size.x, size.z) > 1.2f) return new FurnitureUse { bath = true };
            if (Has("шафа", "шафк", "гардероб", "пенал", "холодильник", "wardrobe", "cabinet", "fridge"))
            {
                var cabinet = new FurnitureUse
                {
                    doors = size.x > 1.6f ? new[] { L(0.01f, 0.333f, 0.04f, 0.985f), R(0.333f, 0.667f, 0.04f, 0.985f), R(0.667f, 0.99f, 0.04f, 0.985f) }
                        : size.x > 0.75f ? new[] { L(0.015f, 0.5f, 0.04f, 0.985f), R(0.5f, 0.985f, 0.04f, 0.985f) }
                        : new[] { L(0.02f, 0.98f, 0.04f, 0.985f) }
                };
                if (Has("холодильник", "fridge")) for (int i = 0; i < cabinet.doors.Length; i++) cabinet.doors[i].inside = Inside.Fridge;
                return cabinet;
            }

            if (Has("комод", "тумб", "dresser", "nightstand"))
            {
                int rows = Mathf.Clamp(Mathf.RoundToInt(size.y / 0.28f), 1, 5);
                var doors = new Door[rows];
                for (int i = 0; i < rows; i++) doors[i] = S(0.03f, 0.97f, 0.08f + 0.87f * i / rows + 0.005f, 0.08f + 0.87f * (i + 1) / rows - 0.005f);
                return new FurnitureUse { doors = doors };
            }

            if (Has("стіл", "table", "desk") && size.y > 0.6f && size.y < 1.1f) return new FurnitureUse { table = true };
            return Nothing;
        }

        // ---------------------------------------------------------------- measuring a model

        /// <summary>The place of a fraction of the front (u, v) and of the depth (d) in the piece's own axes.</summary>
        public static Vector3 At(Bounds local, float u, float v, float d) =>
            new Vector3(Mathf.Lerp(local.max.x, local.min.x, u), Mathf.Lerp(local.min.y, local.max.y, v), Mathf.Lerp(local.min.z, local.max.z, d));

        /// <summary>The filter with the model itself (the largest mesh under "Model").</summary>
        public static MeshFilter ModelOf(GameObject piece)
        {
            var model = piece.transform.Find("Model");
            MeshFilter best = null;
            if (model == null) return null;
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh != null && filter.sharedMesh.isReadable && (best == null || filter.sharedMesh.vertexCount > best.sharedMesh.vertexCount)) best = filter;
            return best;
        }

        /// <summary>The highest surface of the model straight under a point (in the piece's own axes), or null.</summary>
        public static float? Below(GameObject piece, Vector3 from)
        {
            var filter = ModelOf(piece);
            if (filter == null) return null;
            var toPiece = piece.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            var vertices = filter.sharedMesh.vertices;
            for (int i = 0; i < vertices.Length; i++) vertices[i] = toPiece.MultiplyPoint3x4(vertices[i]);
            var triangles = filter.sharedMesh.triangles;
            float? best = null;
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                float det = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                if (Mathf.Abs(det) < 1e-12f) continue;
                float p = ((b.z - c.z) * (from.x - c.x) + (c.x - b.x) * (from.z - c.z)) / det, q = ((c.z - a.z) * (from.x - c.x) + (a.x - c.x) * (from.z - c.z)) / det;
                if (p < 0f || q < 0f || p + q > 1f) continue;
                float y = p * a.y + q * b.y + (1f - p - q) * c.y;
                if (y < from.y && (best == null || y > best.Value)) best = y;
            }

            return best;
        }
    }
}
