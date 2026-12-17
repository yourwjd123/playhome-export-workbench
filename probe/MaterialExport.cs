using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

internal sealed class MaterialExport
{
    private static readonly string[] TextureProperties = {
        "_MainTex", "_BaseMap", "_BaseColorMap", "_ColorTex", "_AlphaTex", "_AlphaMask",
        "_MaskTex", "_BumpMap", "_NormalMap", "_SpecGlossMap", "_MetallicGlossMap",
        "_DetailAlbedoMap", "_DetailNormalMap", "_OcclusionMap", "_EmissionMap",
        "_IrisTex", "_EyeTex", "_PupilTex", "_HighlightTex", "_OverlayTex", "_Tex", "_MainTex2",
        "_SpecTex", "_DetailMask", "_WetNormalMap", "_OverlapTex", "_MainDetail",
        "_OverlapDetail", "_SpecularGlossTex"
    };
    private static readonly string[] ScalarProperties = {
        "_Cutoff", "_Mode", "_Glossiness", "_GlossMapScale", "_Shininess", "_Metallic", "_BumpScale", "_ZWrite", "_Cull",
        "_Metal", "_Roughness", "_Specularity", "_Occlusion", "_DetailWeight", "_DetailNormalMapScale",
        "_DetailMaskStrength", "_DetailMode", "_DetailT", "_SssWeight", "_SssMaskCutoff", "_SssBias",
        "_SssScale", "_SssBumpBlur", "_WetRoughness", "_WetNormalMapScale",
        "_Gloss", "_Specular", "_MainDetailRate", "_OverlapGloss", "_OverlapSpecular",
        "_OverlapDetailRate", "_OcclusionStrength"
    };
    private static readonly string[] ColorProperties = { "_SpecColor", "_GlossColor", "_TintColor", "_DecalColor",
        "_MainColor", "_OverlapColor", "_SpecularColor", "_OverlapSpecularColor", "_EmissionColor" };

    private readonly string directory;
    private readonly StringBuilder report;
    private readonly StringBuilder mtl = new StringBuilder();
    private readonly List<string> slots = new List<string>();
    private readonly Dictionary<int, string> textures = new Dictionary<int, string>();
    private readonly Dictionary<int, string> opaquePreviews = new Dictionary<int, string>();
    private readonly Dictionary<string, string> tintedPreviews = new Dictionary<string, string>();

    public MaterialExport(string directory, StringBuilder report)
    {
        this.directory = directory;
        this.report = report;
    }

    public string AddSlot(Renderer renderer, Transform root, string objectName, int index, Material[] source,
        bool assigned)
    {
        string id = "ph_mat_" + (slots.Count + 1).ToString(CultureInfo.InvariantCulture);
        Material material = index < source.Length ? source[index] : null;
        var path = renderer.name;
        for (var parent = renderer.transform.parent; parent != null && parent != root; parent = parent.parent)
            path = parent.name + "/" + path;

        string shader = material == null || material.shader == null ? "" : material.shader.name;
        var color = Color.white;
        var parameters = new List<string>();
        var colorParameters = new List<string>();
        var maps = new List<string>();
        string baseMap = null;
        Texture baseTexture = null;
        string alphaMap = null;
        string renderType = "";
        int queue = -1;
        float mode = -1f;
        bool depthWriteOff = false;
        if (material != null)
        {
            queue = material.renderQueue;
            renderType = material.GetTag("RenderType", false, "");
            if (material.HasProperty("_Color"))
                color = material.GetColor("_Color");
            if (material.HasProperty("_Mode"))
                mode = material.GetFloat("_Mode");
            if (material.HasProperty("_ZWrite"))
                depthWriteOff = material.GetFloat("_ZWrite") == 0f;
            foreach (var property in ScalarProperties)
                if (material.HasProperty(property))
                    parameters.Add(Quote(property) + ":" + Number(material.GetFloat(property)));
            foreach (var property in ColorProperties)
                if (material.HasProperty(property))
                    colorParameters.Add(Quote(property) + ":" + ColorArray(material.GetColor(property)));

            foreach (var property in TextureProperties)
            {
                if (!material.HasProperty(property))
                    continue;
                try
                {
                    var texture = material.GetTexture(property);
                    if (texture == null)
                        continue;
                    string file = SaveTexture(texture);
                    var scale = material.GetTextureScale(property);
                    var offset = material.GetTextureOffset(property);
                    maps.Add(Quote(property) + ":{" +
                        "\"file\":" + Quote(file) + ",\"source\":" + Quote(texture.name) +
                        ",\"scale\":[" + Number(scale.x) + "," + Number(scale.y) + "]" +
                        ",\"offset\":[" + Number(offset.x) + "," + Number(offset.y) + "]" +
                        TextureChannels(shader, property) + "}");
                    if (baseMap == null && IsBaseMap(property))
                    {
                        baseMap = file;
                        baseTexture = texture;
                    }
                    if (alphaMap == null && (property == "_AlphaTex" || property == "_AlphaMask"))
                        alphaMap = file;
                }
                catch (Exception ex)
                {
                    string failure = path + " material=" + id + " property=" + property + " textureError=" + ex.Message;
                    report.AppendLine(failure);
                    maps.Add(Quote(property) + ":{\"error\":" + Quote(ex.Message) + "}");
                }
            }
        }
        else
        {
            report.AppendLine(path + " missingMaterial slot=" + index);
        }

        string alphaMode = ResolveAlphaMode(renderType, shader, mode, depthWriteOff, queue);
        bool opaque = alphaMode == "OPAQUE";
        float displayOpacity = opaque ? 1f : Mathf.Clamp01(color.a);
        string previewMap = baseMap;
        if (opaque && assigned && baseTexture != null)
        {
            try { previewMap = SaveTexture(baseTexture, true); }
            catch (Exception ex)
            {
                report.AppendLine(path + " material=" + id + " opaquePreviewError=" + ex.Message);
                previewMap = null;
            }
        }
        bool lashOrBrow = IsLashOrBrow(renderer.name, shader, opaque);
        bool garment = IsTintedGarment(path, shader);
        bool bodyHair = IsBodyHair(renderer.name, shader, opaque);
        bool tintBaked = false;
        var previewColor = lashOrBrow && previewMap != null ? Color.white : color;
        if (assigned && previewMap != null && (lashOrBrow || garment || bodyHair) &&
            (color.r != 1f || color.g != 1f || color.b != 1f))
        {
            // Preserve strand luminance when the selected color is pure black.
            float tintFloor = lashOrBrow ? 0.18f : bodyHair ? 0.10f : 0f;
            var tint = new Color(PreviewGain(color.r, tintFloor), PreviewGain(color.g, tintFloor),
                PreviewGain(color.b, tintFloor), 1f);
            try
            {
                previewMap = SaveTintedPreview(previewMap, tint, opaque);
                previewColor = Color.white;
                tintBaked = true;
            }
            catch (Exception ex)
            {
                report.AppendLine(path + " material=" + id + " tintPreviewError=" + ex.Message);
            }
        }
        slots.Add("{\"id\":" + Quote(id) + ",\"object\":" + Quote(objectName) +
            ",\"renderer\":" + Quote(path) + ",\"slot\":" + index +
            ",\"assigned\":" + (assigned ? "true" : "false") +
            ",\"name\":" + Quote(material == null ? "" : material.name) +
            ",\"shader\":" + Quote(shader) + ",\"renderType\":" + Quote(renderType) +
            ",\"renderQueue\":" + queue + ",\"alphaMode\":" + Quote(alphaMode) +
            ",\"displayOpacity\":" + Number(displayOpacity) +
            ",\"previewBaseMap\":" + (previewMap == null ? "null" : Quote(previewMap)) +
            ",\"previewTintBaked\":" + (tintBaked ? "true" : "false") +
            ",\"visible\":true,\"color\":" + ColorArray(color) +
            ",\"parameters\":{" + string.Join(",", parameters.ToArray()) +
            "},\"colorParameters\":{" + string.Join(",", colorParameters.ToArray()) +
            "},\"textures\":{" + string.Join(",", maps.ToArray()) + "}}");

        mtl.AppendLine("newmtl " + id);
        mtl.AppendLine("Kd " + Number(previewColor.r) + " " + Number(previewColor.g) + " " + Number(previewColor.b));
        mtl.AppendLine("d " + Number(displayOpacity));
        if (previewMap != null)
            mtl.AppendLine("map_Kd " + previewMap);
        if (!opaque && alphaMap != null)
            mtl.AppendLine("map_d " + alphaMap);
        mtl.AppendLine();
        return id;
    }

    internal static bool IsBodyHair(string rendererName, string shader, bool opaque)
    {
        return !opaque && rendererName.StartsWith("cf_O_mnpk", StringComparison.OrdinalIgnoreCase) &&
            (shader == "Alloy/Decal/Alpha" || shader.StartsWith("Alloy/Human/Hair/", StringComparison.Ordinal));
    }

    internal static float ObjSurfaceOffset(string rendererName, string shader)
    {
        // OBJ cannot carry the game's overlay depth bias. Apply it only to the body-hair decal.
        return shader == "Alloy/Decal/Alpha" && IsBodyHair(rendererName, shader, false) ? 0.0012f : 0f;
    }

    private static string TextureChannels(string shader, string property)
    {
        if (!shader.StartsWith("Alloy/Human/Skin", StringComparison.Ordinal))
            return "";
        if (property == "_SpecTex")
            return ",\"channels\":{\"r\":\"metalness\",\"g\":\"occlusion\",\"b\":\"specularity\",\"a\":\"roughness\"},\"colorSpace\":\"non-color\"";
        if (property == "_MainTex")
            return ",\"channels\":{\"rgb\":\"baseColor\",\"a\":\"subsurfaceMask\"}";
        return "";
    }

    internal static bool IsTintedGarment(string path, string shader)
    {
        return path.StartsWith("Wears/", StringComparison.OrdinalIgnoreCase) &&
            (shader == "Shader Forge/PBRsp" || shader == "Shader Forge/PBRsp_culloff");
    }

    internal static bool IsLashOrBrow(string rendererName, string shader, bool opaque)
    {
        return !opaque && shader.StartsWith("Shader Forge/PBRsp_texture_alpha", StringComparison.Ordinal) &&
            (rendererName.IndexOf("matuge", StringComparison.OrdinalIgnoreCase) >= 0 ||
             rendererName.IndexOf("mayuge", StringComparison.OrdinalIgnoreCase) >= 0);
    }

    internal static float PreviewGain(float channel, float floor)
    {
        return floor + channel * (1f - floor);
    }

    internal static string ResolveAlphaMode(string renderType, string shader, float mode, bool depthWriteOff, int queue)
    {
        // This decal blends its texture alpha even when its RenderType tag is Opaque.
        if (string.Equals(shader, "Alloy/Decal/Alpha", StringComparison.OrdinalIgnoreCase))
            return "BLEND";
        if (renderType.IndexOf("cutout", StringComparison.OrdinalIgnoreCase) >= 0 ||
            shader.IndexOf("cutout", StringComparison.OrdinalIgnoreCase) >= 0)
            return "MASK";
        // Alloy/Core overlays can retain an Opaque tag while using fade mode with depth writes off.
        if (((mode == 2f || mode == 3f) && depthWriteOff) ||
            string.Equals(renderType, "Transparent", StringComparison.OrdinalIgnoreCase))
            return "BLEND";
        if (string.Equals(renderType, "Opaque", StringComparison.OrdinalIgnoreCase))
            return "OPAQUE";
        return queue >= 3000 ? "BLEND" : "OPAQUE";
    }

    public void AddExtraSlots(Renderer renderer, Transform root, string objectName, Material[] source, int submeshCount)
    {
        for (int i = submeshCount; i < source.Length; i++)
            AddSlot(renderer, root, objectName, i, source, false);
        if (source.Length > submeshCount)
            report.AppendLine(objectName + " extra material passes recorded in manifest only");
    }

    public void Save(int characterCount)
    {
        File.WriteAllText(Path.Combine(directory, "materials.mtl"), mtl.ToString());
        var models = new List<string>();
        for (int i = 1; i <= characterCount; i++)
            models.Add(Quote("character-" + i + ".obj"));
        File.WriteAllText(Path.Combine(directory, "manifest.json"),
            "{\"schema\":1,\"mode\":\"current-visible-pose\",\"geometryUp\":\"Y\",\"unityVersion\":" +
            Quote(Application.unityVersion) + ",\"models\":[" + string.Join(",", models.ToArray()) +
            "],\"materials\":[\n" + string.Join(",\n", slots.ToArray()) + "\n]}");
    }

    private string SaveTexture(Texture texture)
    {
        return SaveTexture(texture, false);
    }

    private string SaveTintedPreview(string sourceFile, Color tint, bool opaque)
    {
        string key = sourceFile + "|" + ColorArray(tint) + "|" + opaque;
        string file;
        if (tintedPreviews.TryGetValue(key, out file))
            return file;

        Texture2D source = null;
        Texture2D result = null;
        try
        {
            source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!source.LoadImage(File.ReadAllBytes(Path.Combine(directory, sourceFile))))
                throw new IOException("Could not decode preview PNG.");
            var pixels = source.GetPixels();
            for (int i = 0; i < pixels.Length; i++)
            {
                // The test OBJ used the same direct multiplication of exported RGB channels.
                pixels[i].r = Mathf.Clamp01(pixels[i].r * tint.r);
                pixels[i].g = Mathf.Clamp01(pixels[i].g * tint.g);
                pixels[i].b = Mathf.Clamp01(pixels[i].b * tint.b);
            }
            result = new Texture2D(source.width, source.height,
                opaque ? TextureFormat.RGB24 : TextureFormat.RGBA32, false);
            result.SetPixels(pixels);
            result.Apply();
            byte[] png = result.EncodeToPNG();
            if (png == null || png.Length < 26 || png[25] != (opaque ? 2 : 6))
                throw new IOException("Unexpected color format for tinted PNG.");
            file = "textures/tint_preview_" + (tintedPreviews.Count + 1).ToString(CultureInfo.InvariantCulture) + ".png";
            File.WriteAllBytes(Path.Combine(directory, file), png);
            tintedPreviews.Add(key, file);
            return file;
        }
        finally
        {
            if (source != null)
                UnityEngine.Object.Destroy(source);
            if (result != null)
                UnityEngine.Object.Destroy(result);
        }
    }

    private string SaveTexture(Texture texture, bool opaquePreview)
    {
        int id = texture.GetInstanceID();
        var outputFiles = opaquePreview ? opaquePreviews : textures;
        string file;
        if (outputFiles.TryGetValue(id, out file))
            return file;

        byte[] png = null;
        var original = texture as Texture2D;
        if (!opaquePreview && original != null)
        {
            try { png = original.EncodeToPNG(); }
            catch (UnityException) { }
        }
        if (png == null || png.Length == 0)
        {
            var previous = RenderTexture.active;
            var temporary = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
            Texture2D copy = null;
            bool srgb = GL.sRGBWrite;
            try
            {
                GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear && temporary.sRGB;
                Graphics.Blit(texture, temporary);
                RenderTexture.active = temporary;
                var format = opaquePreview ? TextureFormat.RGB24 : TextureFormat.RGBA32;
                copy = new Texture2D(texture.width, texture.height, format, false);
                copy.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                copy.Apply();
                png = copy.EncodeToPNG();
            }
            finally
            {
                GL.sRGBWrite = srgb;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(temporary);
                if (copy != null)
                    UnityEngine.Object.Destroy(copy);
            }
        }
        if (png == null || png.Length == 0)
            throw new IOException("PNG encoding returned no data.");

        Directory.CreateDirectory(Path.Combine(directory, "textures"));
        file = "textures/" + (opaquePreview ? "opaque_rgb_" : "tex_") +
            (outputFiles.Count + 1).ToString(CultureInfo.InvariantCulture) + ".png";
        File.WriteAllBytes(Path.Combine(directory, file), png);
        outputFiles.Add(id, file);
        return file;
    }

    private static bool IsBaseMap(string property)
    {
        return property == "_MainTex" || property == "_BaseMap" || property == "_BaseColorMap" ||
            property == "_ColorTex" || property == "_IrisTex" || property == "_EyeTex" || property == "_Tex";
    }

    internal static string Number(float value)
    {
        return float.IsNaN(value) || float.IsInfinity(value) ? "0" : value.ToString("R", CultureInfo.InvariantCulture);
    }

    internal static string ColorArray(Color value)
    {
        return "[" + Number(value.r) + "," + Number(value.g) + "," + Number(value.b) + "," + Number(value.a) + "]";
    }

    internal static string Quote(string value)
    {
        var result = new StringBuilder("\"");
        foreach (char c in value)
        {
            if (c == '\\' || c == '"')
                result.Append('\\').Append(c);
            else if (c < ' ')
                result.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            else
                result.Append(c);
        }
        return result.Append('"').ToString();
    }
}
