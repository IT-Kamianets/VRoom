using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VRoom
{
    /// <summary>A problem with a scan that is said to the person as it is.</summary>
    public sealed class ScanException : Exception
    {
        public ScanException(string message) : base(message) { }
    }

    /// <summary>
    /// A 3D scan of a room (Polycam and the like) read from a .glb or .gltf file: one list of triangles in metres, in Unity's space,
    /// and the pictures that cover them. glTFast is not used for this: it gives its meshes to the video card and keeps no copy.
    /// </summary>
    public sealed class ScanFile
    {
        public sealed class Material
        {
            public int image = -1;                 // in Images, -1 = a plain colour
            public Color color = Color.white;
        }

        public readonly List<Vector3> V = new List<Vector3>();
        public readonly List<Vector2> Uv = new List<Vector2>();    // v grows upwards, as in Unity's textures
        public readonly List<int> T = new List<int>();
        public readonly List<int> TriangleMaterial = new List<int>();
        public readonly List<Material> Materials = new List<Material>();
        public readonly List<byte[]> Images = new List<byte[]>();  // JPEG or PNG files

        const long MaxBytes = 400L * 1024 * 1024;
        const uint GlbMagic = 0x46546C67, ChunkJson = 0x4E4F534A, ChunkBin = 0x004E4942;

        // Extensions that change how the numbers of the file are read: without them there is nothing to show.
        static readonly Dictionary<string, string> Packed = new Dictionary<string, string>
        {
            { "KHR_draco_mesh_compression", "Draco" }, { "EXT_meshopt_compression", "Meshopt" }, { "KHR_meshopt_compression", "Meshopt" }, { "KHR_texture_basisu", "KTX2" },
        };

        JObject _json;
        byte[] _glbBin;
        string _folder;
        readonly Dictionary<int, byte[]> _buffers = new Dictionary<int, byte[]>();
        readonly HashSet<int> _visited = new HashSet<int>();   // nodes

        static ScanException Torn() => new ScanException("Файл обірваний: завантажте його ще раз.");

        public static bool IsScanName(string path)
        {
            string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
            return ext == ".glb" || ext == ".gltf";
        }

        /// <summary>Reads a file. May be called from any thread.</summary>
        public static ScanFile Read(string path)
        {
            if (!File.Exists(path)) throw new ScanException("Файл не знайдено: " + path);
            if (!IsScanName(path)) throw new ScanException("Потрібен файл .glb або .gltf.");
            if (new FileInfo(path).Length > MaxBytes) throw new ScanException("Файл завеликий: більше 400 МБ. Експортуйте скан з меншою деталізацією.");
            var scan = new ScanFile { _folder = Path.GetDirectoryName(Path.GetFullPath(path)) };
            try
            {
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length >= 20 && BitConverter.ToUInt32(bytes, 0) == GlbMagic) scan.OpenGlb(bytes);
                else scan._json = JObject.Parse(Encoding.UTF8.GetString(bytes));
                scan.Load();
            }
            catch (ScanException) { throw; }
            catch (Newtonsoft.Json.JsonException) { throw new ScanException("Файл пошкоджений, або це не 3D-модель glTF."); }
            catch (Exception e) { throw new ScanException("Файл не вдалося прочитати: " + e.Message); }
            finally
            {
                scan._buffers.Clear();
                scan._glbBin = null;
                scan._json = null;
            }

            if (scan.T.Count < 300) throw new ScanException("У файлі немає скана кімнати: замало поверхонь.");
            return scan;
        }

        void OpenGlb(byte[] bytes)
        {
            if (BitConverter.ToUInt32(bytes, 4) != 2) throw new ScanException("Потрібен файл glTF версії 2.0.");
            long at = 12;
            while (at + 8 <= bytes.Length)
            {
                long size = BitConverter.ToUInt32(bytes, (int)at);
                uint kind = BitConverter.ToUInt32(bytes, (int)at + 4);
                at += 8;
                if (at + size > bytes.Length) throw Torn();
                if (kind == ChunkJson) _json = JObject.Parse(Encoding.UTF8.GetString(bytes, (int)at, (int)size));
                else if (kind == ChunkBin && _glbBin == null)
                {
                    _glbBin = new byte[size];
                    Buffer.BlockCopy(bytes, (int)at, _glbBin, 0, (int)size);
                }

                at += size;
            }

            if (_json == null) throw new ScanException("Файл пошкоджений: у ньому немає опису моделі.");
        }

        void Load()
        {
            foreach (var name in (_json["extensionsRequired"] as JArray) ?? new JArray())
                if (Packed.TryGetValue((string)name ?? "", out var packing))
                    throw new ScanException("Скан стиснутий способом " + packing + ", VRoom його не відкриває. Експортуйте GLB без стиснення.");

            foreach (var image in List("images")) Images.Add(ImageBytes((JObject)image));
            foreach (var m in List("materials"))
            {
                var pbr = m["pbrMetallicRoughness"];
                var made = new Material();
                if (pbr?["baseColorFactor"] is JArray f && f.Count >= 3) made.color = new Color((float)f[0], (float)f[1], (float)f[2], 1f).gamma;
                if (pbr?["baseColorTexture"]?["index"] != null) made.image = (int?)List("textures")[(int)pbr["baseColorTexture"]["index"]]["source"] ?? -1;
                Materials.Add(made);
            }

            int none = Materials.Count;   // for the parts without a material
            Materials.Add(new Material { color = new Color(0.8f, 0.8f, 0.8f) });

            var nodes = List("nodes");
            var scenes = List("scenes");
            var roots = new List<int>();
            if (scenes.Count > 0) foreach (var n in (scenes[(int?)_json["scene"] ?? 0]["nodes"] as JArray) ?? new JArray()) roots.Add((int)n);
            else
            {
                var children = new HashSet<int>();
                foreach (var node in nodes) foreach (var child in (node["children"] as JArray) ?? new JArray()) children.Add((int)child);
                for (int i = 0; i < nodes.Count; i++) if (!children.Contains(i)) roots.Add(i);
            }

            foreach (int root in roots) Node(nodes, root, Matrix4x4.identity, none, 0);
        }

        JArray List(string name) => _json[name] as JArray ?? new JArray();

        void Node(JArray nodes, int index, Matrix4x4 parent, int none, int depth)
        {
            if (index < 0 || index >= nodes.Count || depth > 64) return;
            if (!_visited.Add(index)) throw new ScanException("Файл пошкоджений: його частини посилаються одна на одну.");   // a node has one parent
            var node = nodes[index];
            var world = parent * LocalOf(node);
            if (node["mesh"] != null)
                foreach (var primitive in (List("meshes")[(int)node["mesh"]]["primitives"] as JArray) ?? new JArray()) Primitive((JObject)primitive, world, none);
            foreach (var child in (node["children"] as JArray) ?? new JArray()) Node(nodes, (int)child, world, none, depth + 1);
        }

        static Matrix4x4 LocalOf(JToken node)
        {
            if (node["matrix"] is JArray m && m.Count == 16)
            {
                var matrix = new Matrix4x4();
                for (int i = 0; i < 16; i++) matrix[i] = (float)m[i];   // both keep the numbers column by column
                return matrix;
            }

            Vector3 t = Vector3.zero, s = Vector3.one;
            var r = Quaternion.identity;
            if (node["translation"] is JArray a) t = new Vector3((float)a[0], (float)a[1], (float)a[2]);
            if (node["rotation"] is JArray b) r = new Quaternion((float)b[0], (float)b[1], (float)b[2], (float)b[3]);
            if (node["scale"] is JArray c) s = new Vector3((float)c[0], (float)c[1], (float)c[2]);
            return Matrix4x4.TRS(t, r, s);
        }

        void Primitive(JObject primitive, Matrix4x4 world, int none)
        {
            if (((int?)primitive["mode"] ?? 4) != 4) return;   // points and lines are not surfaces
            var attributes = primitive["attributes"];
            if (attributes?["POSITION"] == null) return;
            var positions = Accessor((int)attributes["POSITION"], out int count, out int width);
            if (width != 3) return;

            int material = (int?)primitive["material"] ?? none;
            var texture = List("materials").Count > material ? List("materials")[material]["pbrMetallicRoughness"]?["baseColorTexture"] : null;
            var moved = texture?["extensions"]?["KHR_texture_transform"];
            int set = (int?)moved?["texCoord"] ?? (int?)texture?["texCoord"] ?? 0;
            float[] uvs = null;
            if (attributes["TEXCOORD_" + set] != null) uvs = Accessor((int)attributes["TEXCOORD_" + set], out int uvCount, out int uvWidth);
            Vector2 offset = Vector2.zero, scale = Vector2.one;
            if (moved?["offset"] is JArray o) offset = new Vector2((float)o[0], (float)o[1]);
            if (moved?["scale"] is JArray sc) scale = new Vector2((float)sc[0], (float)sc[1]);

            int first = V.Count;
            for (int i = 0; i < count; i++)
            {
                var p = world.MultiplyPoint3x4(new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]));
                V.Add(new Vector3(-p.x, p.y, p.z));   // glTF is right-handed
                Uv.Add(uvs != null && uvs.Length >= i * 2 + 2 ? new Vector2(uvs[i * 2] * scale.x + offset.x, 1f - (uvs[i * 2 + 1] * scale.y + offset.y)) : Vector2.zero);
            }

            float[] order = primitive["indices"] != null ? Accessor((int)primitive["indices"], out int indexCount, out int one) : null;
            int n = order != null ? order.Length : count;
            bool mirrored = world.determinant < 0f;
            for (int i = 0; i + 2 < n; i += 3)
            {
                int a = order != null ? (int)order[i] : i, b = order != null ? (int)order[i + 1] : i + 1, c = order != null ? (int)order[i + 2] : i + 2;
                if (a == b || b == c || a == c || a >= count || b >= count || c >= count) continue;
                T.Add(first + a);
                T.Add(first + (mirrored ? b : c));   // the turn of the triangle changes together with the hand of the space
                T.Add(first + (mirrored ? c : b));
                TriangleMaterial.Add(material);
            }
        }

        // The numbers of an accessor. Indices stay exact: a float holds whole numbers up to 16 million, more than a scan has corners.
        float[] Accessor(int index, out int count, out int width)
        {
            var accessor = List("accessors")[index];
            count = (int)accessor["count"];
            switch ((string)accessor["type"]) { case "SCALAR": width = 1; break; case "VEC2": width = 2; break; case "VEC3": width = 3; break; case "VEC4": width = 4; break; default: width = 1; break; }
            if (accessor["sparse"] != null) throw new ScanException("Скан записаний способом sparse, VRoom його не відкриває. Експортуйте GLB ще раз.");
            if (count < 0) throw Torn();
            if (accessor["bufferView"] == null) return count <= 1 << 24 ? new float[count * width] : throw Torn();   // all zeros
            var view = List("bufferViews")[(int)accessor["bufferView"]];
            var data = Buffered((int?)view["buffer"] ?? 0);
            int kind = (int)accessor["componentType"];
            int size = kind == 5120 || kind == 5121 ? 1 : kind == 5122 || kind == 5123 ? 2 : 4;
            bool normalized = (bool?)accessor["normalized"] ?? false;
            long start = ((long?)view["byteOffset"] ?? 0) + ((long?)accessor["byteOffset"] ?? 0);
            int stride = (int?)view["byteStride"] ?? size * width;
            if (start < 0 || stride < size * width || count > 0 && start + (long)stride * (count - 1) + size * width > data.Length) throw Torn();
            var result = new float[checked(count * width)];
            for (int i = 0; i < count; i++)
                for (int k = 0; k < width; k++)
                {
                    int at = (int)(start + (long)i * stride + k * size);
                    float value;
                    switch (kind)
                    {
                        case 5120: value = (sbyte)data[at]; if (normalized) value = Mathf.Max(value / 127f, -1f); break;
                        case 5121: value = data[at]; if (normalized) value /= 255f; break;
                        case 5122: value = BitConverter.ToInt16(data, at); if (normalized) value = Mathf.Max(value / 32767f, -1f); break;
                        case 5123: value = BitConverter.ToUInt16(data, at); if (normalized) value /= 65535f; break;
                        case 5125: value = BitConverter.ToUInt32(data, at); break;
                        default: value = BitConverter.ToSingle(data, at); break;
                    }

                    result[i * width + k] = value;
                }

            return result;
        }

        byte[] Buffered(int index)
        {
            if (_buffers.TryGetValue(index, out var known)) return known;
            string uri = (string)List("buffers")[index]["uri"];
            var data = uri == null ? _glbBin : Bytes(uri);
            if (data == null) throw Torn();
            return _buffers[index] = data;
        }

        byte[] ImageBytes(JObject image)
        {
            if (image["uri"] != null) return Bytes((string)image["uri"]);
            if (image["bufferView"] == null) return null;
            var view = List("bufferViews")[(int)image["bufferView"]];
            var all = Buffered((int?)view["buffer"] ?? 0);
            int start = (int?)view["byteOffset"] ?? 0, size = (int)view["byteLength"];
            if (start < 0 || size < 0 || (long)start + size > all.Length) throw Torn();
            var data = new byte[size];
            Buffer.BlockCopy(all, start, data, 0, size);
            return data;
        }

        // What a .gltf keeps outside itself: written into the address, or a file next to it. Nothing is read from elsewhere.
        byte[] Bytes(string uri)
        {
            if (uri.StartsWith("data:", StringComparison.Ordinal)) return Convert.FromBase64String(uri.Substring(uri.IndexOf(',') + 1));
            string name = Uri.UnescapeDataString(uri);
            string full = Path.GetFullPath(Path.Combine(_folder, name));
            string folder = Path.GetFullPath(_folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;   // "room" is not the beginning of "room-old"
            if (name.Contains("://") || !full.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) throw new ScanException("Скан посилається на файл в іншому місці. Експортуйте його одним файлом GLB.");
            if (!File.Exists(full)) throw new ScanException("Поруч зі сканом немає файлу «" + name + "». Покладіть його в ту саму папку або експортуйте скан одним файлом GLB.");
            return File.ReadAllBytes(full);
        }
    }
}
