using System.Collections.Generic;
using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// The signs on the buttons above the furniture: "sit", "lie", "bath", "table", "open", "close", "pull", "push", "water", "dry", "fire", "nofire", "heat", "cold", "oven", "shutoven", "stand". White lines, drawn
    /// once each: things, no people. "glass" is the matt plate under a sign and "rim" its edge. The computer (<c>EditorShell.Acts</c>) and the headset (<see cref="VrActs"/>) show the same ones.
    /// </summary>
    public static class ActIcons
    {
        const int Size = 128;
        const float Half = 3.4f;   // half of a line's width, on the 96 x 96 sheet the signs are drawn on

        static readonly Dictionary<string, Sprite> Made = new Dictionary<string, Sprite>();

        public static Sprite Get(string name)
        {
            if (Made.TryGetValue(name, out var made) && made != null) return made;
            var lines = new List<Vector2[]>();
            var dots = new List<Vector3>();   // x, y = centre, z = radius
            void Line(params float[] xy)
            {
                for (int i = 0; i + 3 < xy.Length; i += 2) lines.Add(new[] { new Vector2(xy[i], xy[i + 1]), new Vector2(xy[i + 2], xy[i + 3]) });
            }

            void Drop(float x, float y, float r)
            {
                // a round bottom and a sharp top
                var points = new List<float> { x, y + r * 2.1f };
                for (int i = 0; i <= 14; i++)
                {
                    float a = Mathf.Deg2Rad * (30f - 240f * i / 14f);
                    points.Add(x + Mathf.Cos(a) * r);
                    points.Add(y + Mathf.Sin(a) * r);
                }

                points.Add(x);
                points.Add(y + r * 2.1f);
                Line(points.ToArray());
            }

            void Chair(float x)
            {
                Line(x + 4f, 86f, x, 46f, x, 12f);
                Line(x + 14f, 86f, x + 11f, 50f);
                Line(x + 4f, 86f, x + 14f, 86f);                                 // the back
                Line(x, 50f, x + 50f, 50f, x + 50f, 38f, x, 38f);                // the seat
                Line(x + 46f, 38f, x + 46f, 12f);
            }

            void Tap()
            {
                Line(14f, 72f, 14f, 48f);                                        // the wall
                Line(14f, 60f, 54f, 60f, 62f, 57f, 66f, 50f, 66f, 42f);          // the spout
                Line(38f, 60f, 38f, 76f);
                Line(26f, 77f, 50f, 77f);                                        // the handle
            }

            void Flame()
            {
                Line(48f, 88f, 60f, 70f, 72f, 54f, 76f, 38f, 72f, 24f, 62f, 14f, 48f, 10f, 34f, 14f, 24f, 24f, 20f, 38f, 24f, 52f, 32f, 62f, 38f, 54f, 42f, 72f, 48f, 88f);
                Line(48f, 46f, 57f, 34f, 57f, 24f, 48f, 18f, 39f, 24f, 39f, 34f, 48f, 46f);   // the core
            }

            void Coil(float r)
            {
                // a wire from the middle to the edge
                var points = new List<float>();
                for (int i = 0; i <= 60; i++)
                {
                    float a = i * Mathf.PI * 5f / 60f, far = Mathf.Lerp(4f, r, i / 60f);
                    points.Add(48f + Mathf.Cos(a) * far);
                    points.Add(48f + Mathf.Sin(a) * far);
                }

                Line(points.ToArray());
            }

            void Stove(float bottom)
            {
                Line(14f, 86f, 82f, 86f, 82f, bottom, 14f, bottom, 14f, 86f);
                Line(14f, 70f, 82f, 70f);                                        // the panel with its knobs
                dots.Add(new Vector3(28f, 78f, 3.6f));
                dots.Add(new Vector3(48f, 78f, 3.6f));
                dots.Add(new Vector3(68f, 78f, 3.6f));
            }

            void Cross()
            {
                Line(14f, 14f, 82f, 82f);
            }

            switch (name)
            {
                case "glass":
                case "rim":
                    break;
                case "sit":
                    Chair(20f);
                    break;
                case "table":
                    Line(10f, 74f, 10f, 14f);                                    // a chair
                    Line(10f, 38f, 34f, 38f, 34f, 14f);
                    Line(28f, 60f, 88f, 60f);                                    // at a table
                    Line(50f, 60f, 50f, 14f);
                    Line(80f, 60f, 80f, 14f);
                    break;
                case "lie":
                    Line(10f, 74f, 10f, 16f);                                    // the bed
                    Line(10f, 30f, 86f, 30f);
                    Line(86f, 48f, 86f, 16f);
                    Line(10f, 48f, 86f, 48f);
                    Line(20f, 48f, 20f, 60f, 40f, 60f, 40f, 48f);                // the pillow
                    break;
                case "bath":
                    Line(8f, 46f, 88f, 46f);
                    Line(14f, 46f, 18f, 26f, 26f, 20f, 70f, 20f, 78f, 26f, 82f, 46f);
                    Line(28f, 20f, 28f, 11f);
                    Line(68f, 20f, 68f, 11f);
                    Line(72f, 46f, 72f, 76f, 58f, 76f, 58f, 68f);                // the tap
                    break;
                case "open":
                    Line(38f, 80f, 78f, 80f, 78f, 18f, 38f, 18f, 38f, 80f);      // the cabinet
                    Line(38f, 80f, 14f, 70f, 14f, 8f, 38f, 18f);                 // its open door
                    dots.Add(new Vector3(21f, 40f, 4f));
                    Line(38f, 49f, 78f, 49f);                                    // the shelf
                    break;
                case "close":
                    Line(20f, 80f, 76f, 80f, 76f, 18f, 20f, 18f, 20f, 80f);
                    Line(48f, 80f, 48f, 18f);
                    dots.Add(new Vector3(39f, 48f, 4f));
                    dots.Add(new Vector3(57f, 48f, 4f));
                    break;
                case "pull":
                    Line(20f, 86f, 76f, 86f, 76f, 48f, 20f, 48f, 20f, 86f);      // the chest
                    Line(40f, 67f, 56f, 67f);
                    Line(26f, 48f, 12f, 34f, 84f, 34f, 70f, 48f);                // its lower drawer, pulled out
                    Line(12f, 34f, 12f, 10f, 84f, 10f, 84f, 34f);
                    Line(38f, 22f, 58f, 22f);
                    break;
                case "push":
                    Line(16f, 82f, 80f, 82f, 80f, 14f, 16f, 14f, 16f, 82f);      // everything is shut
                    Line(16f, 48f, 80f, 48f);
                    Line(39f, 65f, 57f, 65f);
                    Line(39f, 31f, 57f, 31f);
                    break;
                case "water":
                    Tap();
                    Drop(66f, 18f, 8f);
                    break;
                case "dry":
                    Tap();
                    Line(56f, 12f, 76f, 32f);
                    Line(56f, 32f, 76f, 12f);
                    break;
                case "fire":
                    Flame();
                    break;
                case "nofire":
                    Flame();
                    Cross();
                    break;
                case "heat":
                    Coil(38f);
                    break;
                case "cold":
                    Coil(38f);
                    Cross();
                    break;
                case "oven":
                    Stove(34f);
                    Line(26f, 48f, 70f, 48f);                                    // the grid
                    Line(14f, 34f, 6f, 12f, 90f, 12f, 82f, 34f);                 // the door, folded down
                    break;
                case "shutoven":
                    Stove(12f);
                    Line(28f, 58f, 68f, 58f);                                    // the handle
                    Line(28f, 44f, 68f, 44f, 68f, 24f, 28f, 24f, 28f, 44f);      // the window
                    break;
                default:   // "stand"
                    Chair(8f);
                    Line(76f, 24f, 76f, 72f);
                    Line(64f, 60f, 76f, 72f, 88f, 60f);
                    break;
            }

            var px = new Color32[Size * Size];
            float unit = 96f / Size;
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    var p = new Vector2((x + 0.5f) * unit, (y + 0.5f) * unit);
                    float d = float.MaxValue;
                    foreach (var line in lines)
                    {
                        var ab = line[1] - line[0];
                        float t = Mathf.Clamp01(Vector2.Dot(p - line[0], ab) / ab.sqrMagnitude);
                        d = Mathf.Min(d, Vector2.Distance(p, line[0] + ab * t) - Half);
                    }

                    if (name == "glass" || name == "rim")
                    {
                        // a square with round corners
                        var q = new Vector2(Mathf.Abs(p.x - 48f) - 24f, Mathf.Abs(p.y - 48f) - 24f);
                        d = Vector2.Max(q, Vector2.zero).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - 23f;
                        if (name == "rim") d = Mathf.Abs(d + 1.6f) - 1.6f;
                    }

                    foreach (var dot in dots) d = Mathf.Min(d, Vector2.Distance(p, new Vector2(dot.x, dot.y)) - dot.z);
                    px[y * Size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - d / unit));
                }
            }

            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = "Act " + name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            texture.SetPixels32(px);
            texture.Apply(true, true);
            return Made[name] = Sprite.Create(texture, new Rect(0f, 0f, Size, Size), new Vector2(0.5f, 0.5f), Size, 0, SpriteMeshType.FullRect);   // one unit wide
        }
    }
}
