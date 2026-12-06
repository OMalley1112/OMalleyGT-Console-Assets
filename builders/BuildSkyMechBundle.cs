using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class BuildSkyMechBundle
{
    private const string FbxPath = "Assets/pacific-rim-uprising-gipsy-avenger/source/Model.fbx";
    private const string WrapperDir = "Assets/SkyMech";
    private const string WrapperPath = "Assets/SkyMech/SkyMech.prefab";
    private const string OutputDir = "Assets/AssetBundleOutput";
    private const float TargetHeight = 70f;

    public static void Build()
    {
        try
        {
            if (AssetImporter.GetAtPath(FbxPath) is ModelImporter importer)
            {
                importer.meshCompression = ModelImporterMeshCompression.High;
                importer.importTangents = ModelImporterTangents.None;
                importer.importAnimation = false;
                importer.animationType = ModelImporterAnimationType.None;
                importer.importCameras = false;
                importer.importLights = false;
                importer.SaveAndReimport();
                Debug.Log("SKYMECH importer optimized");
            }

            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (source == null)
                throw new Exception("Model.fbx not found");

            Directory.CreateDirectory(WrapperDir);
            Dictionary<string, Texture2D> extractedTextures = ExtractTextures();
            Dictionary<Material, Material> materialMap = RemapMaterials(extractedTextures);

            GameObject wrapper = UnityEngine.Object.Instantiate(source);
            wrapper.name = "SkyMech";
            wrapper.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            wrapper.transform.localScale = Vector3.one;

            foreach (Renderer renderer in wrapper.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    if (materials[i] != null && materialMap.TryGetValue(materials[i], out Material replacement))
                        materials[i] = replacement;
                }
                renderer.sharedMaterials = materials;
            }

            Bounds rawBounds = BoundsOf(wrapper.GetComponentsInChildren<Renderer>(true));
            float scale = TargetHeight / rawBounds.size.y;
            wrapper.transform.localScale = Vector3.one * scale;
            Debug.Log($"SKYMECH rawBounds size={rawBounds.size} scale={scale}");

            Bounds scaledBounds = BoundsOf(wrapper.GetComponentsInChildren<Renderer>(true));
            wrapper.transform.position = new Vector3(
                -scaledBounds.center.x,
                -scaledBounds.min.y,
                -scaledBounds.center.z);

            wrapper.transform.rotation = Quaternion.Euler(7f, 0f, 0f);

            Bounds finalBounds = BoundsOf(wrapper.GetComponentsInChildren<Renderer>(true));
            Debug.Log($"SKYMECH finalBounds center={finalBounds.center} size={finalBounds.size}");

            PrefabUtility.SaveAsPrefabAsset(wrapper, WrapperPath);
            UnityEngine.Object.DestroyImmediate(wrapper);
            AssetDatabase.SaveAssets();

            AssetBundleBuild[] builds =
            {
                new AssetBundleBuild
                {
                    assetBundleName = "skymech",
                    assetNames = new[] { WrapperPath }
                }
            };

            BuildPipeline.BuildAssetBundles(OutputDir, builds, BuildAssetBundleOptions.ChunkBasedCompression, EditorUserBuildSettings.activeBuildTarget);

            FileInfo bundleFile = new FileInfo(Path.Combine(OutputDir, "skymech"));
            Debug.Log($"SKYMECH done size={bundleFile.Length}");
            EditorApplication.Exit(bundleFile.Exists ? 0 : 1);
        }
        catch (Exception ex)
        {
            Debug.LogError("SKYMECH FAILED: " + ex);
            EditorApplication.Exit(1);
        }
    }

    private static Dictionary<string, Texture2D> ExtractTextures()
    {
        string textureDir = WrapperDir + "/textures";
        Directory.CreateDirectory(textureDir);

        Texture2D[] embedded = AssetDatabase.LoadAllAssetsAtPath(FbxPath).OfType<Texture2D>().ToArray();
        Dictionary<string, Texture2D> extracted = new Dictionary<string, Texture2D>();

        foreach (Texture2D texture in embedded)
        {
            string path = $"{textureDir}/{texture.name}.png";

            RenderTexture temporary = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(texture, temporary);

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = temporary;
            Texture2D readable = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
            readable.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
            readable.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(temporary);

            File.WriteAllBytes(path, readable.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(readable);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(path) is TextureImporter importer)
            {
                importer.maxTextureSize = 1024;
                importer.textureCompression = TextureImporterCompression.Compressed;
                if (texture.name.ToLower().Contains("normal") || texture.name.ToLower().EndsWith("_n") || texture.name.ToLower().Contains("nrm"))
                    importer.textureType = TextureImporterType.NormalMap;
                importer.SaveAndReimport();
            }

            Texture2D result = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            extracted[texture.name] = result;
            Debug.Log($"SKYMECH extracted {texture.name} {texture.width}x{texture.height}");
        }

        return extracted;
    }

    private static Dictionary<Material, Material> RemapMaterials(Dictionary<string, Texture2D> extractedTextures)
    {
        Shader shader =
            Shader.Find("Universal Render Pipeline/Lit")
            ?? Shader.Find("Universal Render Pipeline/Simple Lit");

        if (shader == null)
            throw new Exception("URP shader not found");

        Dictionary<Material, Material> map = new Dictionary<Material, Material>();

        foreach (Material source in AssetDatabase.LoadAllAssetsAtPath(FbxPath).OfType<Material>())
        {
            Material replacement = new Material(shader);

            Texture sourceTexture = null;
            if (source.HasProperty("_BaseMap"))
                sourceTexture = source.GetTexture("_BaseMap");
            else if (source.HasProperty("_MainTex"))
                sourceTexture = source.GetTexture("_MainTex");

            if (sourceTexture != null && extractedTextures.TryGetValue(sourceTexture.name, out Texture2D extracted))
                replacement.SetTexture("_BaseMap", extracted);

            if (source.HasProperty("_BaseColor"))
                replacement.SetColor("_BaseColor", source.GetColor("_BaseColor"));
            else if (source.HasProperty("_Color"))
                replacement.SetColor("_Color", source.GetColor("_Color"));

            if (source.HasProperty("_Metallic") && replacement.HasProperty("_Metallic"))
                replacement.SetFloat("_Metallic", source.GetFloat("_Metallic"));
            if (source.HasProperty("_Smoothness") && replacement.HasProperty("_Smoothness"))
                replacement.SetFloat("_Smoothness", source.GetFloat("_Smoothness"));

            map[source] = replacement;
            Debug.Log($"SKYMECH remapped material {source.name} tex={(sourceTexture != null ? sourceTexture.name : "none")}");
        }

        return map;
    }

    private static Bounds BoundsOf(IEnumerable<Renderer> renderers)
    {
        Bounds[] boundsArray = renderers.Select(r => r.bounds).ToArray();
        if (boundsArray.Length == 0)
            throw new Exception("No renderers for bounds");

        Bounds bounds = boundsArray[0];
        for (int i = 1; i < boundsArray.Length; i++)
            bounds.Encapsulate(boundsArray[i]);
        return bounds;
    }
}
