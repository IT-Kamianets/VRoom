using UnityEngine;
using Boxes = VRoom.FurnitureDoors.Boxes;
using Skin = VRoom.FurnitureDoors.Skin;

namespace VRoom
{
    /// <summary>
    /// The inside of a refrigerator, as real ones look: white walls with ribs that carry glass shelves, a lamp under the ceiling, an air
    /// duct at the back, clear boxes for vegetables below, clear racks on the door. A freezer has clear drawers one over another.
    /// Everything is boxes in the piece's own axes: x to the left of the one who looks, y up, z towards them.
    /// </summary>
    static class FridgeInside
    {
        const float Racks = 0.105f;      // how far the racks of the door reach in: the shelves end before them
        const float Pane = 0.005f;

        static readonly Color GlassTint = new Color(0.66f, 0.74f, 0.79f, 0.32f);

        public static void Room(Boxes to, Vector3 lo, Vector3 hi, FurnitureUse.Inside kind)
        {
            bool freezer = kind == FurnitureUse.Inside.Freezer;
            float height = hi.y - lo.y, width = hi.x - lo.x, front = hi.z - Racks - 0.025f;

            // the clear boxes at the bottom
            float top = lo.y;
            if (freezer)
            {
                int drawers = Mathf.Clamp(Mathf.RoundToInt(height * 0.55f / 0.2f), 1, 4);
                float step = Mathf.Min(height * 0.55f / drawers, 0.24f);
                for (int i = 0; i < drawers; i++)
                {
                    Drawer(to, new Vector3(lo.x + 0.012f, top + 0.008f, lo.z + 0.03f), new Vector3(hi.x - 0.012f, top + step - 0.016f, front));
                    top += step;
                    Shelf(to, lo, hi, top, front);
                }
            }
            else if (height > 0.7f)
            {
                float tall = Mathf.Min(0.24f, height * 0.2f);
                int boxes = width > 0.42f ? 2 : 1;
                float each = (width - 0.024f) / boxes;
                for (int i = 0; i < boxes; i++)
                    Drawer(to, new Vector3(lo.x + 0.012f + each * i + 0.004f, lo.y + 0.008f, lo.z + 0.03f), new Vector3(lo.x + 0.012f + each * (i + 1) - 0.004f, lo.y + tall - 0.016f, front));
                top = lo.y + tall;
                Shelf(to, lo, hi, top, front);
            }

            // the glass shelves above them
            float free = hi.y - top;
            int rooms = Mathf.Max(1, Mathf.RoundToInt(free / 0.27f));
            for (int i = 1; i < rooms; i++) Shelf(to, lo, hi, top + free * i / rooms, front);

            // the ribs the shelves lie on: they go on over the whole wall, so a shelf can be moved
            to.skin = Skin.White;
            for (float y = top + 0.045f; y < hi.y - 0.09f; y += 0.045f)
            {
                to.Box(new Vector3(lo.x, y, lo.z + 0.05f), new Vector3(lo.x + 0.009f, y + 0.012f, front - 0.02f));
                to.Box(new Vector3(hi.x - 0.009f, y, lo.z + 0.05f), new Vector3(hi.x, y + 0.012f, front - 0.02f));
            }

            // the air duct with its slots
            float middle = (lo.x + hi.x) * 0.5f, half = width * 0.2f;
            to.Box(new Vector3(middle - half, top + 0.01f, lo.z), new Vector3(middle + half, hi.y - 0.01f, lo.z + 0.014f));
            to.skin = Skin.Trim;
            for (int i = 0; i < rooms; i++)
            {
                float y = top + free * (i + 0.72f) / rooms;
                for (int k = 0; k < 3; k++) to.Box(new Vector3(middle - half * 0.55f, y - k * 0.012f, lo.z), new Vector3(middle + half * 0.55f, y - k * 0.012f + 0.005f, lo.z + 0.0155f));
            }

            // the lamp in its frame
            float lampZ = Mathf.Lerp(lo.z, front, 0.72f), lampX = Mathf.Min(width * 0.24f, 0.13f);
            to.Box(new Vector3(middle - lampX - 0.008f, hi.y - 0.007f, lampZ - 0.038f), new Vector3(middle + lampX + 0.008f, hi.y, lampZ + 0.038f));
            to.skin = Skin.Lamp;
            to.Box(new Vector3(middle - lampX, hi.y - 0.012f, lampZ - 0.03f), new Vector3(middle + lampX, hi.y - 0.001f, lampZ + 0.03f));
        }

        /// <summary>The inner side of the door: the white panel, the rubber seal round it and the racks.</summary>
        public static void Door(Boxes to, Vector3 lo, Vector3 hi, FurnitureUse.Inside kind)
        {
            float height = hi.y - lo.y, back = hi.z;
            const float Seal = 0.014f, Panel = 0.022f, Play = 0.014f;
            to.skin = Skin.Trim;
            float x0 = lo.x - Seal, x1 = hi.x + Seal, y0 = lo.y - Seal, y1 = hi.y + Seal;
            to.Box(new Vector3(x0, y0, back - 0.006f), new Vector3(x1, y0 + Seal, back));
            to.Box(new Vector3(x0, y1 - Seal, back - 0.006f), new Vector3(x1, y1, back));
            to.Box(new Vector3(x0, y0, back - 0.006f), new Vector3(x0 + Seal, y1, back));
            to.Box(new Vector3(x1 - Seal, y0, back - 0.006f), new Vector3(x1, y1, back));

            to.skin = Skin.Panel;
            to.Box(new Vector3(lo.x + Play, lo.y + Play, back - Panel), new Vector3(hi.x - Play, hi.y - Play, back));

            if (height < 0.5f) return;
            bool freezer = kind == FurnitureUse.Inside.Freezer;
            // the lowest one is for bottles: it is deep and high
            float[] places = height > 1f ? new[] { 0.03f, 0.36f, 0.6f, 0.82f } : new[] { 0.04f, 0.55f };
            for (int i = 0; i < places.Length; i++)
            {
                float y = lo.y + height * places[i], tall = i == 0 ? 0.13f : 0.075f, deep = freezer ? 0.075f : i == 0 ? Racks : 0.085f;
                Rack(to, new Vector3(lo.x + Play + 0.012f, y, back - deep), new Vector3(hi.x - Play - 0.012f, y + tall, back - Panel));
            }
        }

        // A pane in a frame that is light at the front.
        static void Shelf(Boxes to, Vector3 lo, Vector3 hi, float y, float front)
        {
            to.skin = Skin.Glass;
            to.Box(new Vector3(lo.x + 0.004f, y - Pane, lo.z + 0.02f), new Vector3(hi.x - 0.004f, y, front - 0.012f));
            to.skin = Skin.Trim;
            to.Box(new Vector3(lo.x + 0.003f, y - 0.011f, front - 0.014f), new Vector3(hi.x - 0.003f, y + 0.004f, front));
            to.Box(new Vector3(lo.x + 0.003f, y - 0.007f, lo.z + 0.016f), new Vector3(hi.x - 0.003f, y + 0.012f, lo.z + 0.022f));
        }

        // A clear box with a grip along its upper edge.
        static void Drawer(Boxes to, Vector3 lo, Vector3 hi)
        {
            to.skin = Skin.Glass;
            to.Box(lo, new Vector3(hi.x, lo.y + Pane, hi.z));
            to.Box(lo, new Vector3(lo.x + Pane, hi.y - 0.01f, hi.z));
            to.Box(new Vector3(hi.x - Pane, lo.y, lo.z), new Vector3(hi.x, hi.y - 0.01f, hi.z));
            to.Box(lo, new Vector3(hi.x, hi.y - 0.01f, lo.z + Pane));
            to.Box(new Vector3(lo.x, lo.y, hi.z - 0.008f), new Vector3(hi.x, hi.y, hi.z));
            to.skin = Skin.Trim;
            to.Box(new Vector3(lo.x, hi.y - 0.022f, hi.z - 0.01f), new Vector3(hi.x, hi.y, hi.z + 0.01f));
            to.Box(new Vector3(lo.x, lo.y, hi.z - 0.006f), new Vector3(hi.x, lo.y + 0.008f, hi.z + 0.002f));
        }

        // A clear rack on the door; its outer side is the one towards the shelves (lo.z).
        static void Rack(Boxes to, Vector3 lo, Vector3 hi)
        {
            to.skin = Skin.Glass;
            to.Box(lo, new Vector3(hi.x, lo.y + Pane, hi.z));
            to.Box(lo, new Vector3(hi.x, hi.y, lo.z + Pane));
            to.Box(lo, new Vector3(lo.x + Pane, hi.y, hi.z));
            to.Box(new Vector3(hi.x - Pane, lo.y, lo.z), new Vector3(hi.x, hi.y, hi.z));
            to.skin = Skin.Trim;
            to.Box(new Vector3(lo.x - 0.001f, hi.y - 0.008f, lo.z - 0.002f), new Vector3(hi.x + 0.001f, hi.y, lo.z + 0.007f));
            to.Box(new Vector3(lo.x - 0.001f, lo.y, lo.z - 0.002f), new Vector3(hi.x + 0.001f, lo.y + 0.006f, lo.z + 0.007f));
        }

        public static Material Material(Skin skin)
        {
            var shader = skin == Skin.Glass ? Resources.Load<Shader>("Water") : null;   // the same see-through shader
            if (skin == Skin.Glass) return shader != null ? new Material(shader) { color = GlassTint } : VrPaint.Clear(GlassTint);

            var material = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            var glow = skin == Skin.Lamp ? new Color(1.5f, 1.5f, 1.42f) : skin == Skin.Panel ? new Color(0.3f, 0.29f, 0.27f) : skin == Skin.White ? new Color(0.17f, 0.165f, 0.15f) : new Color(0.1f, 0.1f, 0.1f);   // the lamp lights the walls
            material.color = skin == Skin.Lamp ? Color.white : skin == Skin.White || skin == Skin.Panel ? new Color(0.93f, 0.92f, 0.9f) : new Color(0.74f, 0.75f, 0.76f);
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", glow);
            material.SetFloat("_Smoothness", skin == Skin.Trim ? 0.55f : 0.35f);
            return material;
        }
    }
}
