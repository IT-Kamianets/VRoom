using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

// Takes the catalog pictures of the room doors with the models and the paint the apartment shows them with, so a picture has the very
// colours of the door. Menu: VRoom > Door Pictures (in Play mode; run it after Blender/make_doors.py).
namespace VRoom.EditorTools
{
    public static class DoorPictures
    {
        const string Folder = "Assets/StreamingAssets/Doors";
        static readonly Vector3 Place = new Vector3(0f, -300f, 0f);   // away from the apartment

        [MenuItem("VRoom/Door Pictures")]
        static async void Run()
        {
            await Take(Folder, 512);
            AssetDatabase.Refresh();
        }

        [MenuItem("VRoom/Door Pictures", true)]
        static bool CanRun() => Application.isPlaying;

        /// <summary>Writes a square picture of every door of the program into the folder, named as its model.</summary>
        public static async Task Take(string folder, int size)
        {
            using (var models = new DoorModels())
            {
                foreach (var item in DoorCatalog.Items)
                {
                    string style = DoorCatalog.StyleOf(item);
                    DoorModels.Cut cut = null;
                    for (int i = 0; style != "" && (cut = models.Fit(style, 0.87f, 2.07f, 0.075f)) == null && i < 500; i++) await Task.Delay(20);
                    var room = Room();
                    var leaf = new GameObject("Leaf").transform;
                    leaf.SetParent(room, false);
                    leaf.localRotation = Quaternion.Euler(0f, 24f, 0f);
                    if (cut == null)
                    {
                        Box(leaf, new Vector3(0f, 1.035f, 0.435f), new Vector3(0.04f, 2.07f, 0.87f), DoorPaint.Wood);
                        DoorHandle.Add(leaf, 0.87f, 2.07f);
                    }
                    else
                    {
                        foreach (var (part, mesh, materials) in cut.pieces)
                        {
                            var go = new GameObject(part.ToString(), typeof(MeshFilter), typeof(MeshRenderer));
                            go.transform.SetParent(part == DoorModels.Part.Frame ? room : leaf, false);
                            go.GetComponent<MeshFilter>().sharedMesh = mesh;
                            go.GetComponent<MeshRenderer>().sharedMaterials = materials;
                        }
                    }

                    File.WriteAllBytes(Path.Combine(folder, (style == "" ? "plain" : style) + ".jpg"), Shoot(room, size));
                    Object.DestroyImmediate(room.gameObject);
                }
            }
        }

        // A light wall with the opening, a floor and the wall of the next room behind it.
        static Transform Room()
        {
            var room = new GameObject("Door picture").transform;
            room.position = Place;
            Material wall = Plain(new Color32(214, 207, 196, 255)), behind = Plain(new Color32(186, 179, 168, 255)), floor = Plain(new Color32(176, 148, 118, 255));
            Box(room, new Vector3(0f, 1.6f, -1.515f), new Vector3(0.15f, 3.2f, 3f), wall);
            Box(room, new Vector3(0f, 1.6f, 2.385f), new Vector3(0.15f, 3.2f, 3f), wall);
            Box(room, new Vector3(0f, 2.65f, 0.435f), new Vector3(0.15f, 1.1f, 0.9f), wall);
            Box(room, new Vector3(-3f, 1.6f, 0f), new Vector3(0.1f, 3.2f, 9f), behind);
            Box(room, new Vector3(0f, -0.05f, 0f), new Vector3(9f, 0.1f, 9f), floor);
            return room;
        }

        static Material Plain(Color color) => new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = color };

        static void Box(Transform parent, Vector3 at, Vector3 size, Material material)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.SetParent(parent, false);
            box.transform.localPosition = at;
            box.transform.localScale = size;
            box.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        static byte[] Shoot(Transform room, int size)
        {
            var camera = new GameObject("Camera").AddComponent<Camera>();
            camera.transform.SetParent(room, false);
            camera.transform.localPosition = new Vector3(4.55f, 1.45f, 1.25f);
            camera.transform.LookAt(Place + new Vector3(0f, 1.06f, 0.42f));
            camera.fieldOfView = 33f;
            camera.nearClipPlane = 0.5f;
            camera.farClipPlane = 30f;
            // taken twice as big and made smaller, so the thin lines are smooth
            var big = new RenderTexture(size * 2, size * 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 8 };
            var small = new RenderTexture(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            camera.targetTexture = big;
            camera.Render();
            camera.targetTexture = null;
            Graphics.Blit(big, small);
            RenderTexture.active = small;
            var picture = new Texture2D(size, size, TextureFormat.RGB24, false);
            picture.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            RenderTexture.active = null;
            var bytes = picture.EncodeToJPG(93);
            Object.DestroyImmediate(picture);
            big.Release();
            small.Release();
            return bytes;
        }
    }
}
