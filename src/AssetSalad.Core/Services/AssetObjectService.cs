using System.Text;
using System.Text.Json;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetSalad.Core.Models;
using StbImageSharp;
using StbImageWriteSharp;

namespace AssetSalad.Core.Services;

public sealed record SpriteInfo(
    string Name,
    float RectX,
    float RectY,
    float RectW,
    float RectH,
    float PixelsPerUnit,
    int TextureFileId,
    long TexturePathId,
    byte[]? CroppedPngBytes);

public sealed record MaterialTextureSlot(string SlotName, int FileId, long PathId, string ResolvedName);
public sealed record MaterialColorProp(string Name, float R, float G, float B, float A);
public sealed record MaterialFloatProp(string Name, float Value);
public sealed record MaterialInfo(
    string Name,
    int ShaderFileId,
    long ShaderPathId,
    string ShaderKeywords,
    int RenderQueue,
    List<MaterialTextureSlot> Textures,
    List<MaterialColorProp> Colors,
    List<MaterialFloatProp> Floats);

public sealed record AnimationClipInfo(
    string Name,
    bool Legacy,
    bool Compressed,
    float SampleRate,
    int WrapMode,
    float Duration,
    bool LoopTime,
    int RotationCurves,
    int EulerCurves,
    int PositionCurves,
    int ScaleCurves,
    int FloatCurves,
    int PPtrCurves,
    int EventCount,
    string SummaryJson);

public sealed record ComponentRef(int FileId, long PathId, string TypeName, string DisplayName);
public sealed record GameObjectInfo(string Name, bool IsActive, uint Layer, ushort Tag, List<ComponentRef> Components);

public sealed record TransformInfo(
    int GameObjectFileId,
    long GameObjectPathId,
    string GameObjectName,
    float PosX,
    float PosY,
    float PosZ,
    float RotX,
    float RotY,
    float RotZ,
    float RotW,
    float ScaleX,
    float ScaleY,
    float ScaleZ,
    int ChildCount);

public sealed record ShaderInfo(
    string Name,
    string ParsedName,
    string FallbackName,
    string CustomEditorName,
    int SubShaderCount,
    bool IsBaked,
    string SummaryText);

public sealed record FontInfo(
    string Name,
    int FontSize,
    bool HasFontData,
    int FontDataLength,
    string Extension);

public sealed record VideoClipInfo(
    string Name,
    string OriginalPath,
    uint Width,
    uint Height,
    double FrameRate,
    ulong FrameCount,
    string SourceFile,
    ulong Offset,
    ulong Size,
    string Extension);

/// <summary>
/// Read/edit helpers for common Unity asset types: Sprite, Material, AnimationClip,
/// GameObject, Transform/RectTransform, Shader, and Font.
/// </summary>
public static class AssetObjectService
{
    public static bool TryReadSprite(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        out SpriteInfo? info,
        out string? error)
    {
        info = null;
        error = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "Sprite has no TypeTree/ClassData schema.";
            return false;
        }

        string name = root["m_Name"].IsDummy ? $"Sprite #{pathId}" : (root["m_Name"].AsString ?? $"Sprite #{pathId}");
        float ppu = root["m_PixelsToUnits"].IsDummy ? 100f : root["m_PixelsToUnits"].AsFloat;

        var rectField = root["m_Rect"];
        var rd = root["m_RD"];
        var rdRect = rd.IsDummy ? AssetTypeValueField.DUMMY_FIELD : rd["textureRect"];

        float rx = 0, ry = 0, rw = 0, rh = 0;
        if (!rdRect.IsDummy && rdRect["width"].AsFloat > 0 && rdRect["height"].AsFloat > 0)
        {
            rx = rdRect["x"].AsFloat;
            ry = rdRect["y"].AsFloat;
            rw = rdRect["width"].AsFloat;
            rh = rdRect["height"].AsFloat;
        }
        else if (!rectField.IsDummy)
        {
            rx = rectField["x"].AsFloat;
            ry = rectField["y"].AsFloat;
            rw = rectField["width"].AsFloat;
            rh = rectField["height"].AsFloat;
        }

        int texFileId = 0;
        long texPathId = 0;
        if (!rd.IsDummy && !rd["texture"].IsDummy)
        {
            texFileId = rd["texture"]["m_FileID"].AsInt;
            texPathId = rd["texture"]["m_PathID"].AsLong;
        }

        byte[]? croppedPng = null;
        OpenAssetsDocument? texDoc = doc;
        if (texFileId != 0 && !service.TryResolveExternalDocument(doc, texFileId, out texDoc))
            texDoc = null;

        if (texDoc != null && texPathId != 0 && rw > 0 && rh > 0 &&
            service.TryDecodeTexturePng(texDoc, texPathId, out byte[] fullPng, out _, out _, out _))
        {
            try
            {
                var img = ImageResult.FromMemory(fullPng, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
                int cw = Math.Clamp((int)Math.Round(rw), 1, img.Width);
                int ch = Math.Clamp((int)Math.Round(rh), 1, img.Height);
                int left = Math.Clamp((int)Math.Round(rx), 0, Math.Max(0, img.Width - 1));
                int top = Math.Clamp(img.Height - (int)Math.Round(ry + rh), 0, Math.Max(0, img.Height - 1));
                cw = Math.Min(cw, img.Width - left);
                ch = Math.Min(ch, img.Height - top);

                if (cw > 0 && ch > 0)
                {
                    byte[] cropBuf = new byte[cw * ch * 4];
                    int srcStride = img.Width * 4;
                    int dstStride = cw * 4;
                    for (int y = 0; y < ch; y++)
                    {
                        Buffer.BlockCopy(img.Data, (top + y) * srcStride + left * 4, cropBuf, y * dstStride, dstStride);
                    }

                    using var outMs = new MemoryStream();
                    var writer = new ImageWriter();
                    writer.WritePng(cropBuf, cw, ch, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, outMs);
                    croppedPng = outMs.ToArray();
                }
            }
            catch
            {
                croppedPng = null;
            }
        }

        info = new SpriteInfo(name, rx, ry, rw, rh, ppu, texFileId, texPathId, croppedPng);
        return true;
    }

    public static bool TryReadMaterial(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        out MaterialInfo? info)
    {
        info = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null) return false;

        string name = root["m_Name"].IsDummy ? $"Material #{pathId}" : (root["m_Name"].AsString ?? $"Material #{pathId}");
        int shaderFileId = root["m_Shader"].IsDummy ? 0 : root["m_Shader"]["m_FileID"].AsInt;
        long shaderPathId = root["m_Shader"].IsDummy ? 0 : root["m_Shader"]["m_PathID"].AsLong;
        string keywords = root["m_ShaderKeywords"].IsDummy ? string.Empty : (root["m_ShaderKeywords"].AsString ?? string.Empty);
        int renderQueue = root["m_CustomRenderQueue"].IsDummy ? -1 : root["m_CustomRenderQueue"].AsInt;

        var textures = new List<MaterialTextureSlot>();
        var colors = new List<MaterialColorProp>();
        var floats = new List<MaterialFloatProp>();

        var props = root["m_SavedProperties"];
        if (!props.IsDummy)
        {
            var texEnvs = GetNestedField(props, "m_TexEnvs", "Array");
            if (!texEnvs.IsDummy && texEnvs.Children != null)
            {
                foreach (var item in texEnvs.Children)
                {
                    string slot = item["first"].AsString ?? string.Empty;
                    var texPtr = GetNestedField(item, "second", "m_Texture");
                    int fId = texPtr.IsDummy ? 0 : texPtr["m_FileID"].AsInt;
                    long pId = texPtr.IsDummy ? 0 : texPtr["m_PathID"].AsLong;
                    string resolved = ResolveEntryDisplay(doc, fId, pId);
                    textures.Add(new MaterialTextureSlot(slot, fId, pId, resolved));
                }
            }

            var cols = GetNestedField(props, "m_Colors", "Array");
            if (!cols.IsDummy && cols.Children != null)
            {
                foreach (var item in cols.Children)
                {
                    string cName = item["first"].AsString ?? string.Empty;
                    var col = item["second"];
                    if (col.IsDummy) continue;
                    colors.Add(new MaterialColorProp(
                        cName,
                        col["r"].AsFloat,
                        col["g"].AsFloat,
                        col["b"].AsFloat,
                        col["a"].AsFloat));
                }
            }

            var flts = GetNestedField(props, "m_Floats", "Array");
            if (!flts.IsDummy && flts.Children != null)
            {
                foreach (var item in flts.Children)
                {
                    string fName = item["first"].AsString ?? string.Empty;
                    floats.Add(new MaterialFloatProp(fName, item["second"].AsFloat));
                }
            }
        }

        info = new MaterialInfo(name, shaderFileId, shaderPathId, keywords, renderQueue, textures, colors, floats);
        return true;
    }

    public static bool UpdateMaterial(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        string keywords,
        Dictionary<string, (float R, float G, float B, float A)> colors,
        Dictionary<string, float> floats,
        out string? error)
    {
        error = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "Material has no TypeTree/ClassData schema.";
            return false;
        }

        if (!root["m_ShaderKeywords"].IsDummy)
            root["m_ShaderKeywords"].AsString = keywords;

        var props = root["m_SavedProperties"];
        if (!props.IsDummy)
        {
            var cols = GetNestedField(props, "m_Colors", "Array");
            if (!cols.IsDummy && cols.Children != null)
            {
                foreach (var item in cols.Children)
                {
                    string cName = item["first"].AsString ?? string.Empty;
                    if (colors.TryGetValue(cName, out var c))
                    {
                        var col = item["second"];
                        if (col.IsDummy) continue;
                        col["r"].AsFloat = c.R;
                        col["g"].AsFloat = c.G;
                        col["b"].AsFloat = c.B;
                        col["a"].AsFloat = c.A;
                    }
                }
            }

            var flts = GetNestedField(props, "m_Floats", "Array");
            if (!flts.IsDummy && flts.Children != null)
            {
                foreach (var item in flts.Children)
                {
                    string fName = item["first"].AsString ?? string.Empty;
                    if (floats.TryGetValue(fName, out float val))
                        item["second"].AsFloat = val;
                }
            }
        }

        service.CommitBaseField(doc, pathId, root);
        return true;
    }

    public static bool UpdateMaterialTextureSlot(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        string slotName,
        int newFileId,
        long newPathId,
        out string? error)
    {
        error = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "Material has no TypeTree/ClassData schema.";
            return false;
        }

        var texEnvs = GetNestedField(root, "m_SavedProperties", "m_TexEnvs", "Array");
        if (texEnvs.IsDummy || texEnvs.Children == null)
        {
            error = "Material has no texture slots.";
            return false;
        }

        bool found = false;
        foreach (var item in texEnvs.Children)
        {
            if (string.Equals(ReadMatPropertyName(item["first"]), slotName, StringComparison.Ordinal))
            {
                var texPtr = item["second"]["m_Texture"];
                if (!texPtr.IsDummy)
                {
                    texPtr["m_FileID"].AsInt = newFileId;
                    texPtr["m_PathID"].AsLong = newPathId;
                    found = true;
                    break;
                }
            }
        }

        if (!found)
        {
            error = $"Texture slot '{slotName}' not found.";
            return false;
        }

        service.CommitBaseField(doc, pathId, root);
        return true;
    }

    public static bool TrySetMaterialMainTexture(
        AssetsFileService service,
        OpenAssetsDocument matDoc,
        long matPathId,
        int texFileId,
        long texPathId,
        out string? updatedSlot,
        out string? error)
    {
        updatedSlot = null;
        error = null;

        var root = service.GetAssetBaseField(matDoc, matPathId);
        if (root == null)
        {
            error = "Material has no TypeTree/ClassData schema.";
            return false;
        }

        var texEnvs = GetNestedField(root, "m_SavedProperties", "m_TexEnvs", "Array");
        if (texEnvs.IsDummy || texEnvs.Children == null)
        {
            error = "Material has no m_SavedProperties.m_TexEnvs field.";
            return false;
        }

        AssetTypeValueField? bestItem = null;
        string? bestSlot = null;
        int bestPriority = 0;

        foreach (var item in texEnvs.Children)
        {
            string propName = ReadMatPropertyName(item["first"]);
            if (string.IsNullOrEmpty(propName))
                continue;

            int priority = propName.Equals("_MainTex", StringComparison.OrdinalIgnoreCase) ? 5
                         : propName.Equals("_BaseMap", StringComparison.OrdinalIgnoreCase) ? 4
                         : (propName.Contains("Albedo", StringComparison.OrdinalIgnoreCase) ||
                            propName.Contains("Diffuse", StringComparison.OrdinalIgnoreCase)) ? 3
                         : !IsNonDiffuseSlot(propName) ? 1
                         : 0;

            if (priority > bestPriority)
            {
                bestPriority = priority;
                bestItem = item;
                bestSlot = propName;
                if (priority == 5)
                    break;
            }
        }

        if (bestItem == null)
        {
            bestItem = ValueBuilder.DefaultValueFieldFromArrayTemplate(texEnvs);
            if (bestItem == null)
            {
                error = "Could not create a new texture slot in Material.";
                return false;
            }

            WriteMatPropertyName(bestItem["first"], "_MainTex");
            var envNew = bestItem["second"];
            if (!envNew.IsDummy)
            {
                var scale = envNew["m_Scale"];
                if (!scale.IsDummy)
                {
                    if (!scale["x"].IsDummy) scale["x"].AsFloat = 1f;
                    if (!scale["y"].IsDummy) scale["y"].AsFloat = 1f;
                }
                var offset = envNew["m_Offset"];
                if (!offset.IsDummy)
                {
                    if (!offset["x"].IsDummy) offset["x"].AsFloat = 0f;
                    if (!offset["y"].IsDummy) offset["y"].AsFloat = 0f;
                }
            }

            texEnvs.Children.Add(bestItem);
            if (texEnvs.Value != null)
                texEnvs.Value.AsArray = new AssetTypeArrayInfo { size = texEnvs.Children.Count };
            bestSlot = "_MainTex";
        }

        var ptr = bestItem["second"]["m_Texture"];
        if (ptr.IsDummy)
        {
            error = "Selected Material texture slot is missing m_Texture.";
            return false;
        }

        ptr["m_FileID"].AsInt = texFileId;
        ptr["m_PathID"].AsLong = texPathId;
        service.CommitBaseField(matDoc, matPathId, root);
        updatedSlot = bestSlot;
        return true;
    }

    private static string ReadMatPropertyName(AssetTypeValueField field)
    {
        if (field.IsDummy)
            return string.Empty;
        if (field.Value?.ValueType == AssetValueType.String)
            return field.AsString ?? string.Empty;
        var nameField = field["name"];
        return !nameField.IsDummy && nameField.Value?.ValueType == AssetValueType.String
            ? (nameField.AsString ?? string.Empty)
            : string.Empty;
    }

    private static void WriteMatPropertyName(AssetTypeValueField field, string value)
    {
        if (field.IsDummy)
            return;
        if (field.Value?.ValueType == AssetValueType.String)
            field.AsString = value;
        else if (!field["name"].IsDummy)
            field["name"].AsString = value;
    }

    private static bool IsNonDiffuseSlot(string propName)
        => propName.Contains("Bump", StringComparison.OrdinalIgnoreCase)
        || propName.Contains("Normal", StringComparison.OrdinalIgnoreCase)
        || propName.Contains("Metallic", StringComparison.OrdinalIgnoreCase)
        || propName.Contains("Gloss", StringComparison.OrdinalIgnoreCase)
        || propName.Contains("Rough", StringComparison.OrdinalIgnoreCase)
        || propName.Contains("Occlusion", StringComparison.OrdinalIgnoreCase)
        || propName.Contains("Parallax", StringComparison.OrdinalIgnoreCase)
        || propName.Contains("Emission", StringComparison.OrdinalIgnoreCase)
        || propName.Contains("Detail", StringComparison.OrdinalIgnoreCase)
        || propName.Contains("Mask", StringComparison.OrdinalIgnoreCase)
        || propName.Contains("Lightmap", StringComparison.OrdinalIgnoreCase)
        || propName.Contains("Spec", StringComparison.OrdinalIgnoreCase);

    public static bool TryReplaceSpriteFromImage(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long spritePathId,
        string imagePath,
        AssetsTools.NET.Texture.TextureFormat format,
        out OpenAssetsDocument? modifiedTexDoc,
        out long modifiedTexPathId,
        out string? error)
    {
        modifiedTexDoc = null;
        modifiedTexPathId = 0;
        error = null;

        if (!TryReadSprite(service, doc, spritePathId, out var spriteInfo, out error) || spriteInfo == null)
            return false;

        if (spriteInfo.TexturePathId == 0)
        {
            error = "Sprite has no linked Texture2D.";
            return false;
        }

        OpenAssetsDocument? texDoc = doc;
        if (spriteInfo.TextureFileId != 0 && !service.TryResolveExternalDocument(doc, spriteInfo.TextureFileId, out texDoc))
        {
            error = $"Could not resolve external Texture2D file (m_FileID = {spriteInfo.TextureFileId}).";
            return false;
        }

        if (!service.TryDecodeTexturePng(texDoc!, spriteInfo.TexturePathId, out byte[] fullPng, out _, out _, out _))
        {
            error = "Could not decode source Texture2D for sprite replacement.";
            return false;
        }

        try
        {
            var atlas = ImageResult.FromMemory(fullPng, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
            int cw = Math.Clamp((int)Math.Round(spriteInfo.RectW), 1, atlas.Width);
            int ch = Math.Clamp((int)Math.Round(spriteInfo.RectH), 1, atlas.Height);
            int left = Math.Clamp((int)Math.Round(spriteInfo.RectX), 0, Math.Max(0, atlas.Width - 1));
            int top = Math.Clamp(atlas.Height - (int)Math.Round(spriteInfo.RectY + spriteInfo.RectH), 0, Math.Max(0, atlas.Height - 1));
            cw = Math.Min(cw, atlas.Width - left);
            ch = Math.Min(ch, atlas.Height - top);

            // Full-texture sprite: replace the Texture2D directly
            if (left == 0 && top == 0 && cw == atlas.Width && ch == atlas.Height)
            {
                bool ok = service.ReplaceTextureFromImage(texDoc!, spriteInfo.TexturePathId, imagePath, format, out error);
                if (ok)
                {
                    modifiedTexDoc = texDoc;
                    modifiedTexPathId = spriteInfo.TexturePathId;
                }
                return ok;
            }

            ImageResult srcImg;
            using (var fs = File.OpenRead(imagePath))
            {
                srcImg = ImageResult.FromStream(fs, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
            }

            // Blit (with nearest-neighbor resize if dimensions differ) into the sprite's atlas rect
            for (int y = 0; y < ch; y++)
            {
                int sy = Math.Clamp((int)((long)y * srcImg.Height / ch), 0, srcImg.Height - 1);
                int dstRow = (top + y) * atlas.Width;
                int srcRow = sy * srcImg.Width;
                for (int x = 0; x < cw; x++)
                {
                    int sx = Math.Clamp((int)((long)x * srcImg.Width / cw), 0, srcImg.Width - 1);
                    int dstOff = (dstRow + left + x) * 4;
                    int srcOff = (srcRow + sx) * 4;
                    atlas.Data[dstOff] = srcImg.Data[srcOff];
                    atlas.Data[dstOff + 1] = srcImg.Data[srcOff + 1];
                    atlas.Data[dstOff + 2] = srcImg.Data[srcOff + 2];
                    atlas.Data[dstOff + 3] = srcImg.Data[srcOff + 3];
                }
            }

            bool replaced = service.ReplaceTextureFromRgba(texDoc!, spriteInfo.TexturePathId, atlas.Data, atlas.Width, atlas.Height, format, out error);
            if (replaced)
            {
                modifiedTexDoc = texDoc;
                modifiedTexPathId = spriteInfo.TexturePathId;
            }
            return replaced;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryReadAnimationClip(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        out AnimationClipInfo? info)
    {
        info = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null) return false;

        string name = root["m_Name"].IsDummy ? $"AnimationClip #{pathId}" : (root["m_Name"].AsString ?? $"AnimationClip #{pathId}");
        bool legacy = !root["m_Legacy"].IsDummy && root["m_Legacy"].AsBool;
        bool compressed = !root["m_Compressed"].IsDummy && root["m_Compressed"].AsBool;
        float sampleRate = root["m_SampleRate"].IsDummy ? 60f : root["m_SampleRate"].AsFloat;
        int wrapMode = root["m_WrapMode"].IsDummy ? 0 : root["m_WrapMode"].AsInt;

        var muscle = root["m_MuscleClip"];
        float duration = !muscle.IsDummy && !muscle["m_StopTime"].IsDummy ? muscle["m_StopTime"].AsFloat : 0f;
        bool loopTime = !muscle.IsDummy && !muscle["m_LoopTime"].IsDummy && muscle["m_LoopTime"].AsBool;

        int rot = CountArray(root["m_RotationCurves"]);
        int euler = CountArray(root["m_EulerCurves"]);
        int pos = CountArray(root["m_PositionCurves"]);
        int scale = CountArray(root["m_ScaleCurves"]);
        int flt = CountArray(root["m_FloatCurves"]);
        int pptr = CountArray(root["m_PPtrCurves"]);
        int events = CountArray(root["m_Events"]);

        var summaryObj = new
        {
            Name = name,
            Legacy = legacy,
            Compressed = compressed,
            SampleRate = sampleRate,
            WrapMode = wrapMode,
            DurationSeconds = duration,
            LoopTime = loopTime,
            Curves = new
            {
                Rotation = rot,
                Euler = euler,
                Position = pos,
                Scale = scale,
                Float = flt,
                PPtr = pptr
            },
            Events = events
        };
        string json = JsonSerializer.Serialize(summaryObj, new JsonSerializerOptions { WriteIndented = true });

        info = new AnimationClipInfo(name, legacy, compressed, sampleRate, wrapMode, duration, loopTime, rot, euler, pos, scale, flt, pptr, events, json);
        return true;
    }

    public static bool UpdateAnimationClip(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        float sampleRate,
        int wrapMode,
        bool loopTime,
        out string? error)
    {
        error = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "AnimationClip has no TypeTree/ClassData schema.";
            return false;
        }

        if (!root["m_SampleRate"].IsDummy) root["m_SampleRate"].AsFloat = sampleRate;
        if (!root["m_WrapMode"].IsDummy) root["m_WrapMode"].AsInt = wrapMode;
        if (!root["m_MuscleClip"].IsDummy && !root["m_MuscleClip"]["m_LoopTime"].IsDummy)
            root["m_MuscleClip"]["m_LoopTime"].AsBool = loopTime;

        service.CommitBaseField(doc, pathId, root);
        return true;
    }

    public static bool TryReadGameObject(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        out GameObjectInfo? info)
    {
        info = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null) return false;

        string name = root["m_Name"].IsDummy ? $"GameObject #{pathId}" : (root["m_Name"].AsString ?? $"GameObject #{pathId}");
        bool isActive = ReadBoolOrByte(root["m_IsActive"], defaultValue: true);
        uint layer = root["m_Layer"].IsDummy || root["m_Layer"].Value == null ? 0 : root["m_Layer"].AsUInt;
        ushort tag = root["m_Tag"].IsDummy || root["m_Tag"].Value == null ? (ushort)0 : root["m_Tag"].AsUShort;

        var components = new List<ComponentRef>();
        var compArr = GetNestedField(root, "m_Component", "Array");
        if (!compArr.IsDummy && compArr.Children != null)
        {
            foreach (var item in compArr.Children)
            {
                var ptr = item["component"];
                if (ptr.IsDummy)
                    ptr = item["second"]; // Unity 3.5 / 4.x ComponentPair { first, second }
                if (ptr.IsDummy) continue;
                int fId = ptr["m_FileID"].IsDummy || ptr["m_FileID"].Value == null ? 0 : ptr["m_FileID"].AsInt;
                long pId = ptr["m_PathID"].IsDummy || ptr["m_PathID"].Value == null ? 0 : ptr["m_PathID"].AsLong;

                AssetEntry? compEntry = fId == 0 ? doc.Entries.FirstOrDefault(e => e.PathId == pId) : null;
                OpenAssetsDocument? compDoc = doc;
                if (fId != 0)
                {
                    if (service.TryResolveExternalDocument(doc, fId, out compDoc) && compDoc != null)
                        compEntry = compDoc.Entries.FirstOrDefault(e => e.PathId == pId);
                    else
                        compDoc = null;
                }

                string typeName = compEntry?.TypeName ?? (fId == 0 ? "Component" : $"External({fId})");
                string display = ResolveEntryDisplay(doc, fId, pId);

                if (compDoc != null && compEntry != null)
                {
                    if (string.Equals(typeName, "MonoBehaviour", StringComparison.OrdinalIgnoreCase) &&
                        MonoScriptDecompilerService.TryReadMonoScriptMetadata(service, compDoc, pId, "MonoBehaviour", out var scriptMeta, out _) &&
                        scriptMeta != null)
                    {
                        string asmShort = string.IsNullOrWhiteSpace(scriptMeta.AssemblyName)
                            ? string.Empty
                            : $" [{Path.GetFileNameWithoutExtension(scriptMeta.AssemblyName)}]";
                        string offTag = scriptMeta.IsEnabled ? string.Empty : "[off] ";
                        display = $"{offTag}{scriptMeta.FullTypeName}{asmShort}";
                    }
                    else if (ComponentEditService.IsEssentialTypeName(typeName))
                    {
                        var compInfo = ComponentEditService.ReadSingleComponentInfo(service, compDoc, pId, fId, compEntry);
                        if (!string.IsNullOrWhiteSpace(compInfo.Summary))
                            display = compInfo.Summary;
                    }
                    else if (string.Equals(typeName, "MeshFilter", StringComparison.OrdinalIgnoreCase))
                    {
                        var mf = service.GetAssetBaseField(compDoc, pId);
                        var meshPtr = mf?["m_Mesh"];
                        if (meshPtr != null && !meshPtr.IsDummy && meshPtr["m_PathID"].AsLong != 0)
                        {
                            int mfId = meshPtr["m_FileID"].AsInt;
                            long mpId = meshPtr["m_PathID"].AsLong;
                            display = $"Mesh: {ResolveEntryDisplay(compDoc, mfId, mpId)}";
                        }
                    }
                    else if (string.Equals(typeName, "MeshRenderer", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(typeName, "SkinnedMeshRenderer", StringComparison.OrdinalIgnoreCase))
                    {
                        var rField = service.GetAssetBaseField(compDoc, pId);
                        var matsArr = rField != null && !rField["m_Materials"].IsDummy ? rField["m_Materials"]["Array"] : AssetTypeValueField.DUMMY_FIELD;
                        if (!matsArr.IsDummy && matsArr.Children != null)
                        {
                            int matCount = matsArr.Children.Count;
                            if (matCount == 1)
                            {
                                var mp = matsArr.Children[0];
                                long mpId = mp["m_PathID"].AsLong;
                                int mfId = mp["m_FileID"].AsInt;
                                display = mpId != 0 ? $"Mat: {ResolveEntryDisplay(compDoc, mfId, mpId)}" : "Mat: (none)";
                            }
                            else
                            {
                                var firstMp = matCount > 0 ? matsArr.Children[0] : AssetTypeValueField.DUMMY_FIELD;
                                long firstId = !firstMp.IsDummy ? firstMp["m_PathID"].AsLong : 0;
                                int firstF = !firstMp.IsDummy ? firstMp["m_FileID"].AsInt : 0;
                                display = firstId != 0
                                    ? $"{matCount} mats ({ResolveEntryDisplay(compDoc, firstF, firstId)})"
                                    : $"{matCount} material slot(s)";
                            }
                        }
                    }
                    else if (string.Equals(typeName, "SpriteRenderer", StringComparison.OrdinalIgnoreCase))
                    {
                        var sr = service.GetAssetBaseField(compDoc, pId);
                        var spPtr = sr?["m_Sprite"];
                        if (spPtr != null && !spPtr.IsDummy && spPtr["m_PathID"].AsLong != 0)
                            display = $"Sprite: {ResolveEntryDisplay(compDoc, spPtr["m_FileID"].AsInt, spPtr["m_PathID"].AsLong)}";
                    }
                }

                components.Add(new ComponentRef(fId, pId, typeName, display));
            }
        }

        info = new GameObjectInfo(name, isActive, layer, tag, components);
        return true;
    }

    private static bool ReadBoolOrByte(AssetTypeValueField field, bool defaultValue)
    {
        if (field.IsDummy || field.Value == null)
            return defaultValue;
        return field.Value.ValueType switch
        {
            AssetValueType.Bool => field.AsBool,
            AssetValueType.UInt8 => field.AsByte != 0,
            AssetValueType.Int8 => field.AsSByte != 0,
            AssetValueType.Int32 => field.AsInt != 0,
            AssetValueType.UInt32 => field.AsUInt != 0,
            _ => defaultValue
        };
    }

    public static bool UpdateGameObject(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        string name,
        bool isActive,
        uint layer,
        ushort tag,
        out string? error)
    {
        error = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "GameObject has no TypeTree/ClassData schema.";
            return false;
        }

        if (!root["m_Name"].IsDummy) root["m_Name"].AsString = name;
        if (!root["m_IsActive"].IsDummy && root["m_IsActive"].Value != null)
        {
            if (root["m_IsActive"].Value.ValueType == AssetValueType.UInt8)
                root["m_IsActive"].AsByte = isActive ? (byte)1 : (byte)0;
            else
                root["m_IsActive"].AsBool = isActive;
        }
        if (!root["m_Layer"].IsDummy) root["m_Layer"].AsUInt = layer;
        if (!root["m_Tag"].IsDummy) root["m_Tag"].AsUShort = tag;

        service.CommitBaseField(doc, pathId, root);
        return true;
    }

    public static bool TryReadTransform(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        out TransformInfo? info)
    {
        info = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null) return false;

        int goFileId = root["m_GameObject"].IsDummy ? 0 : root["m_GameObject"]["m_FileID"].AsInt;
        long goPathId = root["m_GameObject"].IsDummy ? 0 : root["m_GameObject"]["m_PathID"].AsLong;
        string goName = ResolveEntryDisplay(doc, goFileId, goPathId);

        var pos = root["m_LocalPosition"];
        var rot = root["m_LocalRotation"];
        var scale = root["m_LocalScale"];
        int childCount = CountArray(root["m_Children"]);

        info = new TransformInfo(
            goFileId,
            goPathId,
            goName,
            pos.IsDummy ? 0f : pos["x"].AsFloat,
            pos.IsDummy ? 0f : pos["y"].AsFloat,
            pos.IsDummy ? 0f : pos["z"].AsFloat,
            rot.IsDummy ? 0f : rot["x"].AsFloat,
            rot.IsDummy ? 0f : rot["y"].AsFloat,
            rot.IsDummy ? 0f : rot["z"].AsFloat,
            rot.IsDummy ? 1f : rot["w"].AsFloat,
            scale.IsDummy ? 1f : scale["x"].AsFloat,
            scale.IsDummy ? 1f : scale["y"].AsFloat,
            scale.IsDummy ? 1f : scale["z"].AsFloat,
            childCount);
        return true;
    }

    public static bool UpdateTransform(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        float px, float py, float pz,
        float rx, float ry, float rz, float rw,
        float sx, float sy, float sz,
        out string? error)
    {
        error = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "Transform has no TypeTree/ClassData schema.";
            return false;
        }

        var pos = root["m_LocalPosition"];
        if (!pos.IsDummy)
        {
            pos["x"].AsFloat = px;
            pos["y"].AsFloat = py;
            pos["z"].AsFloat = pz;
        }

        var rot = root["m_LocalRotation"];
        if (!rot.IsDummy)
        {
            rot["x"].AsFloat = rx;
            rot["y"].AsFloat = ry;
            rot["z"].AsFloat = rz;
            rot["w"].AsFloat = rw;
        }

        var scale = root["m_LocalScale"];
        if (!scale.IsDummy)
        {
            scale["x"].AsFloat = sx;
            scale["y"].AsFloat = sy;
            scale["z"].AsFloat = sz;
        }

        service.CommitBaseField(doc, pathId, root);
        return true;
    }

    public static bool TryReadShader(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        out ShaderInfo? info)
    {
        info = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null) return false;

        string name = root["m_Name"].IsDummy ? $"Shader #{pathId}" : (root["m_Name"].AsString ?? $"Shader #{pathId}");
        bool isBaked = !root["m_ShaderIsBaked"].IsDummy && root["m_ShaderIsBaked"].AsBool;

        var parsed = root["m_ParsedForm"];
        string parsedName = !parsed.IsDummy && !parsed["m_Name"].IsDummy ? (parsed["m_Name"].AsString ?? string.Empty) : string.Empty;
        string fallback = !parsed.IsDummy && !parsed["m_FallbackName"].IsDummy ? (parsed["m_FallbackName"].AsString ?? string.Empty) : string.Empty;
        string editor = !parsed.IsDummy && !parsed["m_CustomEditorName"].IsDummy ? (parsed["m_CustomEditorName"].AsString ?? string.Empty) : string.Empty;
        int subShaders = parsed.IsDummy ? 0 : CountArray(parsed["m_SubShaders"]);

        var sb = new StringBuilder();
        sb.AppendLine($"Shader: {(string.IsNullOrEmpty(parsedName) ? name : parsedName)}");
        if (!string.IsNullOrEmpty(fallback)) sb.AppendLine($"Fallback: {fallback}");
        if (!string.IsNullOrEmpty(editor)) sb.AppendLine($"CustomEditor: {editor}");
        sb.AppendLine($"SubShaders: {subShaders}");
        sb.AppendLine($"Baked: {isBaked}");
        sb.AppendLine();

        var propsArr = parsed.IsDummy ? AssetTypeValueField.DUMMY_FIELD : GetNestedField(parsed, "m_PropInfo", "m_Props", "Array");
        if (!propsArr.IsDummy && propsArr.Children != null && propsArr.Children.Count > 0)
        {
            sb.AppendLine("Properties:");
            foreach (var p in propsArr.Children)
            {
                string pName = p["m_Name"].IsDummy ? string.Empty : (p["m_Name"].AsString ?? string.Empty);
                string pDesc = p["m_Description"].IsDummy ? string.Empty : (p["m_Description"].AsString ?? string.Empty);
                int pType = p["m_Type"].IsDummy ? -1 : p["m_Type"].AsInt;
                sb.AppendLine($"  {pName} (\"{pDesc}\", type={pType})");
            }
        }

        info = new ShaderInfo(name, parsedName, fallback, editor, subShaders, isBaked, sb.ToString());
        return true;
    }

    public static bool TryReadFont(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        out FontInfo? info,
        out byte[] fontBytes)
    {
        info = null;
        fontBytes = Array.Empty<byte>();
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null) return false;

        string name = root["m_Name"].IsDummy ? $"Font #{pathId}" : (root["m_Name"].AsString ?? $"Font #{pathId}");
        int fontSize = root["m_FontSize"].IsDummy ? 0 : root["m_FontSize"].AsInt;

        var fontData = root["m_FontData"];
        if (!fontData.IsDummy)
            TryExtractByteVector(fontData, out fontBytes);

        string ext = ".ttf";
        if (fontBytes.Length >= 4 &&
            fontBytes[0] == 'O' && fontBytes[1] == 'T' && fontBytes[2] == 'T' && fontBytes[3] == 'O')
        {
            ext = ".otf";
        }

        info = new FontInfo(name, fontSize, fontBytes.Length > 0, fontBytes.Length, ext);
        return true;
    }

    public static bool ReplaceFontBytes(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        byte[] newBytes,
        out string? error)
    {
        error = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "Font has no TypeTree/ClassData schema.";
            return false;
        }

        var fontData = root["m_FontData"];
        if (fontData.IsDummy)
        {
            error = "Font does not contain m_FontData.";
            return false;
        }

        var arr = fontData["Array"];
        var target = !arr.IsDummy ? arr : fontData;
        var targetType = target.Value?.ValueType ?? AssetValueType.None;

        if (targetType == AssetValueType.ByteArray)
        {
            target.AsByteArray = newBytes;
        }
        else if (targetType == AssetValueType.Array &&
                 target.TemplateField?.Children != null &&
                 target.TemplateField.Children.Count >= 2)
        {
            var elemTemplate = target.TemplateField.Children[1];
            var elemType = elemTemplate.ValueType;
            var newChildren = new List<AssetTypeValueField>(newBytes.Length);
            foreach (byte b in newBytes)
            {
                newChildren.Add(new AssetTypeValueField
                {
                    TemplateField = elemTemplate,
                    Value = elemType == AssetValueType.Int8
                        ? new AssetTypeValue(unchecked((sbyte)b))
                        : new AssetTypeValue(b),
                    Children = new List<AssetTypeValueField>()
                });
            }

            target.Children = newChildren;
            target.Value!.AsArray = new AssetTypeArrayInfo(newBytes.Length);
        }
        else
        {
            error = "Unsupported m_FontData field type.";
            return false;
        }

        service.CommitBaseField(doc, pathId, root);
        return true;
    }

    private static bool TryExtractByteVector(AssetTypeValueField field, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (field.IsDummy)
            return false;

        var vt = field.Value?.ValueType ?? AssetValueType.None;
        if (vt == AssetValueType.ByteArray)
        {
            bytes = field.AsByteArray ?? Array.Empty<byte>();
            return true;
        }

        if (vt == AssetValueType.Array && field.Children != null)
        {
            byte[] result = new byte[field.Children.Count];
            for (int i = 0; i < field.Children.Count; i++)
            {
                var child = field.Children[i];
                var cvt = child.Value?.ValueType ?? AssetValueType.None;
                result[i] = cvt switch
                {
                    AssetValueType.Int8 => unchecked((byte)child.AsSByte),
                    AssetValueType.UInt8 => child.AsByte,
                    _ => unchecked((byte)child.AsInt)
                };
            }
            bytes = result;
            return true;
        }

        var arr = field["Array"];
        if (!arr.IsDummy)
            return TryExtractByteVector(arr, out bytes);

        return false;
    }

    public static bool TryReadVideoClip(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        out VideoClipInfo? info,
        out byte[] videoBytes,
        out string? error)
    {
        info = null;
        videoBytes = Array.Empty<byte>();
        error = null;

        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "VideoClip has no TypeTree/ClassData schema.";
            return false;
        }

        string name = root["m_Name"].IsDummy ? $"VideoClip #{pathId}" : (root["m_Name"].AsString ?? $"VideoClip #{pathId}");
        string origPath = root["m_OriginalPath"].IsDummy ? string.Empty : (root["m_OriginalPath"].AsString ?? string.Empty);
        uint w = !root["Width"].IsDummy && root["Width"].AsUInt > 0
            ? root["Width"].AsUInt
            : (root["m_ProxyWidth"].IsDummy ? 0u : root["m_ProxyWidth"].AsUInt);
        uint h = !root["Height"].IsDummy && root["Height"].AsUInt > 0
            ? root["Height"].AsUInt
            : (root["m_ProxyHeight"].IsDummy ? 0u : root["m_ProxyHeight"].AsUInt);
        double fps = root["m_FrameRate"].IsDummy ? 0.0 : root["m_FrameRate"].AsDouble;
        ulong frames = root["m_FrameCount"].IsDummy ? 0UL : root["m_FrameCount"].AsULong;

        if (doc.PendingVideoReplacements.TryGetValue(pathId, out var pending))
        {
            videoBytes = pending.VideoBytes;
            info = new VideoClipInfo(name, origPath, w, h, fps, frames, pending.TargetResourceName, 0, (ulong)videoBytes.Length, pending.Extension);
            return true;
        }

        var extRes = root["m_ExternalResources"];
        string source = extRes.IsDummy ? string.Empty : (extRes["m_Source"].AsString ?? string.Empty);
        ulong offset = extRes.IsDummy ? 0UL : extRes["m_Offset"].AsULong;
        ulong size = extRes.IsDummy ? 0UL : extRes["m_Size"].AsULong;

        string ext = Path.GetExtension(origPath);
        if (string.IsNullOrWhiteSpace(ext))
            ext = ".mp4";

        if (!string.IsNullOrEmpty(source) && size > 0)
        {
            string? dir = Path.GetDirectoryName(doc.FilePath);
            string resPath = Path.Combine(dir ?? string.Empty, Path.GetFileName(source));
            if (File.Exists(resPath))
            {
                using var fs = File.OpenRead(resPath);
                if ((long)offset + (long)size <= fs.Length)
                {
                    fs.Seek((long)offset, SeekOrigin.Begin);
                    videoBytes = new byte[size];
                    int read = fs.Read(videoBytes, 0, (int)size);
                    if (read == (int)size)
                    {
                        ext = DetectVideoExtension(videoBytes, ext);
                    }
                    else
                    {
                        videoBytes = Array.Empty<byte>();
                        error = "Unexpected EOF reading video resource.";
                    }
                }
                else
                {
                    error = "Video resource offset/size out of range.";
                }
            }
            else
            {
                error = $"External video resource not found: {Path.GetFileName(source)}";
            }
        }
        else
        {
            error = "VideoClip has no external resource data.";
        }

        info = new VideoClipInfo(name, origPath, w, h, fps, frames, source, offset, size, ext);
        return true;
    }

    public static bool ReplaceVideoFromFile(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        string videoFilePath,
        out string? error)
    {
        error = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null)
        {
            error = "VideoClip has no TypeTree/ClassData schema.";
            return false;
        }

        byte[] bytes = File.ReadAllBytes(videoFilePath);
        if (bytes.Length == 0)
        {
            error = "Selected video file is empty.";
            return false;
        }

        string ext = Path.GetExtension(videoFilePath);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".mp4";

        if (!root["m_OriginalPath"].IsDummy)
            root["m_OriginalPath"].AsString = Path.GetFileName(videoFilePath);

        string targetResource = Path.GetFileNameWithoutExtension(doc.FilePath) + ".resource";
        var extRes = root["m_ExternalResources"];
        if (!extRes.IsDummy)
        {
            string existingSource = extRes["m_Source"].AsString ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(existingSource))
                targetResource = Path.GetFileName(existingSource);
        }

        doc.PendingVideoReplacements[pathId] = new PendingVideoReplacement(bytes, targetResource, ext);
        service.CommitBaseField(doc, pathId, root);
        return true;
    }

    private static string DetectVideoExtension(byte[] data, string fallbackExt)
    {
        if (data.Length >= 8 && data[4] == 'f' && data[5] == 't' && data[6] == 'y' && data[7] == 'p')
            return ".mp4";
        if (data.Length >= 4 && data[0] == 0x1A && data[1] == 0x45 && data[2] == 0xDF && data[3] == 0xA3)
            return ".webm";
        if (data.Length >= 4 && data[0] == 'O' && data[1] == 'g' && data[2] == 'g' && data[3] == 'S')
            return ".ogv";
        if (data.Length >= 4 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F')
            return ".avi";
        return fallbackExt;
    }

    private static AssetTypeValueField GetNestedField(AssetTypeValueField root, params string[] path)
    {
        AssetTypeValueField cur = root;
        foreach (string part in path)
        {
            if (cur.IsDummy)
                return AssetTypeValueField.DUMMY_FIELD;
            cur = cur[part];
        }
        return cur;
    }

    private static int CountArray(AssetTypeValueField field)
    {
        if (field.IsDummy) return 0;
        var arr = field["Array"];
        if (arr.IsDummy || arr.Children == null) return 0;
        return arr.Children.Count;
    }

    private static string ResolveEntryDisplay(OpenAssetsDocument doc, int fileId, long pathId)
    {
        if (pathId == 0) return "(none)";
        if (fileId != 0) return $"External (FileID {fileId}, #{pathId})";
        var entry = doc.Entries.FirstOrDefault(e => e.PathId == pathId);
        return entry != null ? $"{entry.Name} (#{pathId})" : $"#{pathId}";
    }

    public static bool TryReadParticleSystem(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long pathId,
        out ParticleSystemInfo? info)
    {
        info = null;
        var root = service.GetAssetBaseField(doc, pathId);
        if (root == null)
            return false;

        var init = root["InitialModule"];
        if (init.IsDummy)
            return false;

        float lengthInSec = ReadFloat(root["lengthInSec"], 5f);
        bool looping = root["looping"].IsDummy || root["looping"].AsBool;

        float startLifetime = ReadFloat(GetNestedField(init, "startLifetime", "scalar"), 5f);
        float startSpeed = ReadFloat(GetNestedField(init, "startSpeed", "scalar"), 5f);
        float startSize = ReadFloat(GetNestedField(init, "startSize", "scalar"), 1f);
        float gravity = ReadFloat(GetNestedField(init, "gravityModifier", "scalar"), 0f);
        int maxParticles = init["maxNumParticles"].IsDummy ? 1000 : Math.Clamp(init["maxNumParticles"].AsInt, 1, 5000);

        var maxCol = GetNestedField(init, "startColor", "maxColor");
        float cr = ReadFloat(maxCol["r"], 1f);
        float cg = ReadFloat(maxCol["g"], 1f);
        float cb = ReadFloat(maxCol["b"], 1f);
        float ca = ReadFloat(maxCol["a"], 1f);

        var emission = root["EmissionModule"];
        bool emissionEnabled = emission.IsDummy || emission["enabled"].IsDummy || emission["enabled"].AsBool;
        float rateOverTime = emissionEnabled ? ReadFloat(GetNestedField(emission, "rateOverTime", "scalar"), 10f) : 0f;
        var bursts = new List<(float Time, int Count)>();
        if (emissionEnabled && !emission.IsDummy)
        {
            var burstsArr = GetNestedField(emission, "m_Bursts", "Array");
            if (!burstsArr.IsDummy && burstsArr.Children != null)
            {
                foreach (var b in burstsArr.Children)
                {
                    float bTime = ReadFloat(b["time"], 0f);
                    int bCount = b["countCurve"].IsDummy
                        ? (b["maxCount"].IsDummy ? 0 : b["maxCount"].AsInt)
                        : (int)MathF.Round(ReadFloat(GetNestedField(b, "countCurve", "scalar"), 0f));
                    if (bCount > 0)
                        bursts.Add((bTime, Math.Clamp(bCount, 1, 500)));
                }
            }
        }

        var uvMod = root["UVModule"];
        bool uvEnabled = !uvMod.IsDummy && !uvMod["enabled"].IsDummy && uvMod["enabled"].AsBool;
        int tilesX = uvEnabled && !uvMod["tilesX"].IsDummy ? Math.Max(1, uvMod["tilesX"].AsInt) : 1;
        int tilesY = uvEnabled && !uvMod["tilesY"].IsDummy ? Math.Max(1, uvMod["tilesY"].AsInt) : 1;

        var shape = root["ShapeModule"];
        bool shapeEnabled = !shape.IsDummy && (shape["enabled"].IsDummy || shape["enabled"].AsBool);
        int shapeType = shapeEnabled && !shape["type"].IsDummy ? shape["type"].AsInt : 4; // 0=Sphere,1=Hemi,2=Cone,3=Box,4=Mesh,10=Circle
        float shapeRadius = ReadFloat(GetNestedField(shape, "radius", "value"), ReadFloat(shape["radius"], 1f));
        float shapeAngle = ReadFloat(shape["angle"], 25f);

        // Try finding sibling ParticleSystemRenderer material texture
        byte[]? texturePng = null;
        if (!root["m_GameObject"].IsDummy && root["m_GameObject"]["m_FileID"].AsInt == 0)
        {
            long goId = root["m_GameObject"]["m_PathID"].AsLong;
            if (goId != 0)
                texturePng = TryFindParticleTexturePng(service, doc, goId);
        }

        string name = doc.Entries.FirstOrDefault(e => e.PathId == pathId)?.Name ?? $"ParticleSystem #{pathId}";
        info = new ParticleSystemInfo
        {
            Name = name,
            LengthInSec = lengthInSec,
            Looping = looping,
            StartLifetime = Math.Max(0.05f, startLifetime),
            StartSpeed = startSpeed,
            StartSize = Math.Max(0.05f, startSize),
            GravityModifier = gravity,
            MaxParticles = maxParticles,
            RateOverTime = Math.Max(0f, rateOverTime),
            Bursts = bursts,
            TilesX = tilesX,
            TilesY = tilesY,
            ShapeType = shapeType,
            ShapeRadius = Math.Max(0.05f, shapeRadius),
            ShapeAngle = shapeAngle,
            ColorR = Math.Clamp(cr, 0f, 1f),
            ColorG = Math.Clamp(cg, 0f, 1f),
            ColorB = Math.Clamp(cb, 0f, 1f),
            ColorA = Math.Clamp(ca, 0f, 1f),
            TexturePngBytes = texturePng
        };
        return true;
    }

    private static float ReadFloat(AssetTypeValueField field, float fallback)
    {
        if (field.IsDummy || field.Value == null)
            return fallback;
        return field.Value.ValueType switch
        {
            AssetValueType.Float => float.IsFinite(field.AsFloat) ? field.AsFloat : fallback,
            AssetValueType.Double => float.IsFinite((float)field.AsDouble) ? (float)field.AsDouble : fallback,
            AssetValueType.Int32 => field.AsInt,
            _ => fallback
        };
    }

    private static byte[]? TryFindParticleTexturePng(AssetsFileService service, OpenAssetsDocument doc, long goPathId)
    {
        var goField = service.GetAssetBaseField(doc, goPathId);
        var compArray = goField?["m_Component"]["Array"];
        if (compArray == null || compArray.IsDummy || compArray.Children == null)
            return null;

        foreach (var item in compArray.Children)
        {
            var pptr = item["component"];
            if (pptr["m_FileID"].AsInt != 0)
                continue;
            long compId = pptr["m_PathID"].AsLong;
            if (compId == 0)
                continue;

            var compField = service.GetAssetBaseField(doc, compId);
            if (compField == null || compField.TypeName != "ParticleSystemRenderer")
                continue;

            var mats = compField["m_Materials"]["Array"];
            if (mats.IsDummy || mats.Children == null)
                continue;

            foreach (var matPtr in mats.Children)
            {
                int matFileId = matPtr["m_FileID"].AsInt;
                long matPathId = matPtr["m_PathID"].AsLong;
                if (matPathId == 0) continue;

                var matDoc = doc;
                if (matFileId != 0 && (!service.TryResolveExternalDocument(doc, matFileId, out matDoc) || matDoc == null))
                    continue;

                if (!TryReadMaterial(service, matDoc!, matPathId, out var matInfo) || matInfo == null)
                    continue;

                var texSlot = matInfo.Textures.FirstOrDefault(t => t.PathId != 0);
                if (texSlot == null) continue;

                var texDoc = matDoc!;
                if (texSlot.FileId != 0 && (!service.TryResolveExternalDocument(matDoc!, texSlot.FileId, out texDoc) || texDoc == null))
                    continue;

                if (service.TryDecodeTexturePng(texDoc!, texSlot.PathId, out byte[] png, out _, out _, out _))
                    return png;
            }
        }
        return null;
    }
}

public sealed class ParticleSystemInfo
{
    public string Name { get; init; } = string.Empty;
    public float LengthInSec { get; init; }
    public bool Looping { get; init; }
    public float StartLifetime { get; init; }
    public float StartSpeed { get; init; }
    public float StartSize { get; init; }
    public float GravityModifier { get; init; }
    public int MaxParticles { get; init; }
    public float RateOverTime { get; init; }
    public IReadOnlyList<(float Time, int Count)> Bursts { get; init; } = Array.Empty<(float, int)>();
    public int TilesX { get; init; } = 1;
    public int TilesY { get; init; } = 1;
    public int ShapeType { get; init; }
    public float ShapeRadius { get; init; }
    public float ShapeAngle { get; init; }
    public float ColorR { get; init; }
    public float ColorG { get; init; }
    public float ColorB { get; init; }
    public float ColorA { get; init; }
    public byte[]? TexturePngBytes { get; init; }
}
