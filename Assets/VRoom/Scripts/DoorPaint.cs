using UnityEngine;
using UnityEngine.Rendering;

namespace VRoom
{
    /// <summary>
    /// The materials of the room doors, all of the shader VRoom/Door: it shows the colours of a model as they are, on every wall and in
    /// the pictures of the catalog alike.
    /// </summary>
    static class DoorPaint
    {
        static Material _wood, _steel;

        /// <summary>The leaf and the handle of the plain door.</summary>
        public static Material Wood => _wood != null ? _wood : _wood = Make("Plain door", new Color(0.55f, 0.38f, 0.24f), null, 0f, 0.4f);
        public static Material Steel => _steel != null ? _steel : _steel = Make("Door handle", new Color(0.80f, 0.80f, 0.78f), null, 0.6f, 0.65f);

        /// <summary>The same paint for a material of a glTF model.</summary>
        public static Material Of(Material model)
        {
            var color = model.HasProperty("baseColorFactor") ? model.GetColor("baseColorFactor") : Color.white;
            var map = model.HasProperty("baseColorTexture") ? model.GetTexture("baseColorTexture") : null;
            float metal = model.HasProperty("metallicFactor") ? model.GetFloat("metallicFactor") : 0f;
            float rough = model.HasProperty("roughnessFactor") ? model.GetFloat("roughnessFactor") : 0.5f;
            return Make(model.name, color, map, metal, 1f - rough, model.renderQueue >= (int)RenderQueue.Transparent);
        }

        static Material Make(string name, Color color, Texture map, float metal, float smooth, bool glass = false)
        {
            var m = new Material(Resources.Load<Shader>("Door")) { name = name };
            m.SetColor("_BaseColor", color);
            if (map != null) m.SetTexture("_BaseMap", map);
            m.SetFloat("_Metallic", metal);
            m.SetFloat("_Smoothness", smooth);
            if (!glass) return m;
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetShaderPassEnabled("DepthOnly", false);
            m.SetShaderPassEnabled("DepthNormals", false);
            m.renderQueue = (int)RenderQueue.Transparent;
            return m;
        }
    }
}
