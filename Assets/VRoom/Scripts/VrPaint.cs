using UnityEngine;

namespace VRoom
{
    /// <summary>
    /// Flat-colour materials that survive a Quest build. A primitive's default material and shaders found only by name
    /// are left out of the APK and draw magenta there; <see cref="Template"/> is a material asset (VRoom/Flat) that the
    /// VR scene references, so its shader is always built in. On the computer, without a template, URP Unlit is used.
    /// </summary>
    public static class VrPaint
    {
        /// <summary>Set by <see cref="VRViewer"/> from Assets/VRoom/Materials/Flat.mat.</summary>
        public static Material Template;

        /// <summary>A new opaque material of this colour.</summary>
        public static Material Solid(Color color)
        {
            Material material;
            if (Template != null) material = new Material(Template);
            else
            {
                var shader = Shader.Find("VRoom/Flat") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
                material = new Material(shader);
            }

            material.color = color;
            return material;
        }

        /// <summary>A new see-through material of this colour (its alpha), drawn after the solid things.</summary>
        public static Material Clear(Color color)
        {
            var material = Solid(color);
            if (material.HasProperty("_SrcBlend"))
            {
                material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }

            return material;
        }

        /// <summary>Paints a renderer with a solid colour (one material of its own, so its colour can change later).</summary>
        public static void Paint(Renderer renderer, Color color)
        {
            renderer.sharedMaterial = Solid(color);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }
}
