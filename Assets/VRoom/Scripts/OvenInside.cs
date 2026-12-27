using UnityEngine;
using Boxes = VRoom.FurnitureDoors.Boxes;
using Skin = VRoom.FurnitureDoors.Skin;

namespace VRoom
{
    /// <summary>
    /// The inside of an oven: dark enamel, wire rails on both sides, a grid and a baking tray on them, the fan at the back, the heater
    /// under the ceiling and a lamp. In the piece's own axes, like <see cref="FridgeInside"/>: x to the left, y up, z to the front.
    /// </summary>
    static class OvenInside
    {
        public static void Room(Boxes to, Vector3 lo, Vector3 hi)
        {
            float width = hi.x - lo.x, height = hi.y - lo.y, front = hi.z - 0.03f, back = lo.z + 0.03f;
            const int Levels = 4;
            const float Wire = 0.0025f, Rail = 0.014f;
            float Level(int i) => lo.y + height * (0.14f + 0.72f * i / (Levels - 1));

            // the rails: two wires for every level, held by uprights
            to.skin = Skin.Steel;
            for (int side = 0; side < 2; side++)
            {
                float x = side == 0 ? lo.x + Rail : hi.x - Rail;
                for (int i = 0; i < Levels; i++)
                    foreach (float up in new[] { -0.006f, 0.014f }) to.Rod(new Vector3(x, Level(i) + up, back), new Vector3(x, Level(i) + up, front), Wire);
                foreach (float z in new[] { back + 0.02f, front - 0.02f }) to.Rod(new Vector3(x, Level(0) - 0.02f, z), new Vector3(x, Level(Levels - 1) + 0.028f, z), Wire);
            }

            // the grid
            float gx0 = lo.x + Rail + 0.004f, gx1 = hi.x - Rail - 0.004f, y = Level(2);
            const int Wires = 15;
            foreach (float z in new[] { back + 0.01f, (back + front) * 0.5f, front - 0.01f }) to.Rod(new Vector3(gx0, y, z), new Vector3(gx1, y, z), 0.003f);
            foreach (float x in new[] { gx0, gx1 }) to.Rod(new Vector3(x, y, back + 0.01f), new Vector3(x, y, front - 0.01f), 0.003f);
            for (int i = 1; i < Wires; i++)
            {
                float x = Mathf.Lerp(gx0, gx1, (float)i / Wires);
                to.Rod(new Vector3(x, y + 0.003f, back + 0.01f), new Vector3(x, y + 0.003f, front - 0.01f), 0.0016f);
            }

            // the baking tray under it
            to.skin = Skin.Tray;
            float ty = Level(0), tall = 0.026f;
            Vector3 a = new Vector3(gx0, ty, back + 0.015f), b = new Vector3(gx1, ty + tall, front - 0.012f);
            const float Tin = 0.003f, Lip = 0.012f;
            to.Box(new Vector3(a.x + Lip, a.y, a.z + Lip), new Vector3(b.x - Lip, a.y + Tin, b.z - Lip));
            to.Box(new Vector3(a.x + Lip, a.y, a.z + Lip), new Vector3(a.x + Lip + Tin, b.y, b.z - Lip));
            to.Box(new Vector3(b.x - Lip - Tin, a.y, a.z + Lip), new Vector3(b.x - Lip, b.y, b.z - Lip));
            to.Box(new Vector3(a.x + Lip, a.y, a.z + Lip), new Vector3(b.x - Lip, b.y, a.z + Lip + Tin));
            to.Box(new Vector3(a.x + Lip, a.y, b.z - Lip - Tin), new Vector3(b.x - Lip, b.y, b.z - Lip));
            to.Box(new Vector3(a.x, b.y - Tin, a.z), new Vector3(a.x + Lip, b.y, b.z));
            to.Box(new Vector3(b.x - Lip, b.y - Tin, a.z), new Vector3(b.x, b.y, b.z));
            to.Box(new Vector3(a.x, b.y - Tin, a.z), new Vector3(b.x, b.y, a.z + Lip));
            to.Box(new Vector3(a.x, b.y - Tin, b.z - Lip), new Vector3(b.x, b.y, b.z));

            // the fan behind its grille
            var hub = new Vector3((lo.x + hi.x) * 0.5f, lo.y + height * 0.56f, lo.z + 0.008f);
            float r = Mathf.Min(height * 0.27f, 0.1f);
            const int Spokes = 24;
            Vector3 Round(float angle, float far, float z) => new Vector3(hub.x + Mathf.Cos(angle) * far, hub.y + Mathf.Sin(angle) * far, z);
            to.skin = Skin.Steel;
            for (int i = 0; i < Spokes; i++)
            {
                float p = i * Mathf.PI * 2f / Spokes, q = (i + 1) * Mathf.PI * 2f / Spokes;
                to.Rod(Round(p, r, hub.z), Round(q, r, hub.z), 0.003f);
                to.Rod(Round(p, r * 0.28f, hub.z), Round(p + 0.25f, r, hub.z), 0.0015f);
                to.Rod(Round(p, r * 0.28f, hub.z), Round(q, r * 0.28f, hub.z), 0.004f);
            }

            // the heater: one bent rod under the ceiling
            to.skin = Skin.Tray;
            const int Bends = 6;
            float hy = hi.y - 0.022f, hz0 = back + 0.05f, hz1 = front - 0.06f;
            for (int i = 0; i <= Bends; i++)
            {
                float x = Mathf.Lerp(lo.x + width * 0.14f, hi.x - width * 0.14f, (float)i / Bends), next = Mathf.Lerp(lo.x + width * 0.14f, hi.x - width * 0.14f, (float)(i + 1) / Bends);
                to.Rod(new Vector3(x, hy, hz0), new Vector3(x, hy, hz1), 0.004f);
                float z = i % 2 == 0 ? hz1 : hz0;
                if (i < Bends) to.Rod(new Vector3(x, hy, z), new Vector3(next, hy, z), 0.004f);
            }

            // the lamp
            float lx = lo.x + width * 0.13f, ly = hi.y - height * 0.16f;
            to.skin = Skin.Steel;
            to.Box(new Vector3(lx - 0.031f, ly - 0.021f, lo.z), new Vector3(lx + 0.031f, ly + 0.021f, lo.z + 0.006f));
            to.skin = Skin.Bulb;
            to.Box(new Vector3(lx - 0.025f, ly - 0.015f, lo.z), new Vector3(lx + 0.025f, ly + 0.015f, lo.z + 0.010f));
        }

        /// <summary>The inner side of the door: dark glass in a steel frame, and the seal round it.</summary>
        public static void Door(Boxes to, Vector3 lo, Vector3 hi)
        {
            float back = hi.z;
            const float Play = 0.012f, Edge = 0.012f;
            to.skin = Skin.Pane;
            to.Box(new Vector3(lo.x + Play, lo.y + Play, back - 0.010f), new Vector3(hi.x - Play, hi.y - Play, back));
            to.skin = Skin.Steel;
            float x0 = lo.x + Play, x1 = hi.x - Play, y0 = lo.y + Play, y1 = hi.y - Play;
            to.Box(new Vector3(x0, y1 - Edge, back - 0.013f), new Vector3(x1, y1, back));
            to.Box(new Vector3(x0, y0, back - 0.013f), new Vector3(x1, y0 + Edge, back));
            to.Box(new Vector3(x0, y0, back - 0.013f), new Vector3(x0 + Edge * 0.5f, y1, back));
            to.Box(new Vector3(x1 - Edge * 0.5f, y0, back - 0.013f), new Vector3(x1, y1, back));
        }

        public static Material Material(Skin skin)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            Color colour, glow;   // the glow: the lamp lights the inside
            float smooth;
            switch (skin)
            {
                case Skin.Steel: colour = new Color(0.55f, 0.55f, 0.56f); glow = new Color(0.075f, 0.068f, 0.055f); smooth = 0.7f; break;
                case Skin.Tray: colour = new Color(0.20f, 0.20f, 0.22f); glow = new Color(0.022f, 0.020f, 0.016f); smooth = 0.6f; break;
                case Skin.Pane: colour = new Color(0.035f, 0.037f, 0.042f); glow = Color.black; smooth = 0.92f; break;
                case Skin.Bulb: colour = Color.white; glow = new Color(2.2f, 1.6f, 0.8f); smooth = 0.3f; break;
                default: colour = new Color(0.075f, 0.075f, 0.082f); glow = new Color(0.011f, 0.010f, 0.008f); smooth = 0.55f; break;
            }

            material.color = colour;
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", glow);
            material.SetFloat("_Smoothness", smooth);
            return material;
        }
    }
}
