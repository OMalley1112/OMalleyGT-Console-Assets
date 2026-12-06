using System.IO;
using UnityEditor;
using UnityEngine;

public static class BuildSteamIconBundle
{
    const string BundleName = "steamicon";
    const string OutDir = "Assets/AssetBundleOutput";
    const string WrapperPrefabPath = "Assets/steam-logo/SteamIcon.prefab";
    const string SourcePrefabPath = "Assets/Steam Icon.prefab";
    const string ClipPath = "Assets/steam-logo/SteamSound.mp3";
    const string TexturePath = "Assets/steam-logo/textures/Steam Icon.fw.png";
    const string MaterialPath = "Assets/steam-logo/SteamIconMat.mat";
    const string GameBundleCopy = @"C:\Program Files (x86)\Steam\steamapps\common\Gorilla Tag\CXS\steamicon";

    [MenuItem("Assets/Build Steam Icon Bundle")]
    public static void Build()
    {
        if (CreateWrapperPrefab())
            BuildBundle();
    }

    public static void BuildBatch()
    {
        bool ok = CreateWrapperPrefab();

        if (ok)
            BuildBundle();

        EditorApplication.Exit(ok ? 0 : 1);
    }

    static bool CreateWrapperPrefab()
    {
        AssetDatabase.Refresh();

        GameObject iconPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);
        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(ClipPath);
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);

        if (iconPrefab == null)
        {
            Debug.LogError("MISSING source prefab at " + SourcePrefabPath);
            return false;
        }

        if (clip == null)
        {
            Debug.LogError("MISSING clip at " + ClipPath);
            return false;
        }

        if (texture == null)
        {
            Debug.LogError("MISSING texture at " + TexturePath);
            return false;
        }

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Standard");

        if (shader == null)
        {
            Debug.LogError("MISSING shader (URP Lit / Standard)");
            return false;
        }

        Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, MaterialPath);
        }
        else
        {
            material.shader = shader;
        }

        material.SetTexture("_BaseMap", texture);
        material.SetTexture("_MainTex", texture);
        material.EnableKeyword("_EMISSION");
        material.SetColor("_EmissionColor", new Color(0.45f, 0.75f, 1f) * 0.9f);
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssets();

        GameObject root = new GameObject("SteamIcon");
        GameObject model = new GameObject("Model");
        model.transform.SetParent(root.transform, false);

        GameObject icon = (GameObject)PrefabUtility.InstantiatePrefab(iconPrefab);
        icon.transform.SetParent(model.transform, false);
        icon.transform.localPosition = Vector3.zero;
        icon.transform.localRotation = Quaternion.identity;

        foreach (Renderer renderer in icon.GetComponentsInChildren<Renderer>(true))
            renderer.sharedMaterial = material;

        Bounds bounds = new Bounds(icon.transform.position, Vector3.zero);
        foreach (Renderer renderer in icon.GetComponentsInChildren<Renderer>(true))
            bounds.Encapsulate(renderer.bounds);

        float maxDim = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
        if (maxDim > 0.0001f)
            icon.transform.localScale = icon.transform.localScale * (0.8f / maxDim);

        Bounds scaled = new Bounds(icon.transform.position, Vector3.zero);
        foreach (Renderer renderer in icon.GetComponentsInChildren<Renderer>(true))
            scaled.Encapsulate(renderer.bounds);

        icon.transform.localPosition = icon.transform.localPosition - scaled.center;

        AudioSource audioSource = model.AddComponent<AudioSource>();
        audioSource.clip = clip;
        audioSource.playOnAwake = true;
        audioSource.loop = true;
        audioSource.spatialBlend = 1f;
        audioSource.rolloffMode = AudioRolloffMode.Linear;
        audioSource.minDistance = 1f;
        audioSource.maxDistance = 20f;
        audioSource.dopplerLevel = 0f;
        audioSource.volume = 1f;

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, WrapperPrefabPath);
        Object.DestroyImmediate(root);

        if (saved == null)
        {
            Debug.LogError("FAILED to save wrapper prefab");
            return false;
        }

        Debug.Log("WRAPPER prefab saved: " + WrapperPrefabPath);
        return true;
    }

    static void BuildBundle()
    {
        if (!Directory.Exists(OutDir))
            Directory.CreateDirectory(OutDir);

        AssetBundleBuild[] builds =
        {
            new AssetBundleBuild
            {
                assetBundleName = BundleName,
                assetNames = new[] { WrapperPrefabPath }
            }
        };

        AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
            OutDir,
            builds,
            BuildAssetBundleOptions.None,
            BuildTarget.StandaloneWindows64);

        string built = Path.Combine(OutDir, BundleName);

        if (manifest == null || !File.Exists(built))
        {
            Debug.LogError(BundleName + " built: FAILED");
            return;
        }

        long size = new FileInfo(built).Length;
        Debug.Log(BundleName + " built: OK, " + size + " bytes -> " + built);

        Verify(built);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(GameBundleCopy));
            File.Copy(built, GameBundleCopy, true);
            Debug.Log("COPIED bundle to game folder: " + GameBundleCopy);
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("Could not copy bundle to game folder: " + ex.Message);
        }
    }

    static void Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        if (bundle == null)
        {
            Debug.LogError("VERIFY FAIL: could not load bundle");
            return;
        }

        foreach (string assetName in bundle.GetAllAssetNames())
            Debug.Log("VERIFY asset: " + assetName);

        GameObject prefab = bundle.LoadAsset<GameObject>("SteamIcon");
        Debug.Log("VERIFY prefab=" + (prefab != null));

        if (prefab != null)
        {
            Transform model = prefab.transform.Find("Model");
            AudioSource source = model != null ? model.GetComponent<AudioSource>() : null;
            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);

            Debug.Log("VERIFY audioSource=" + (source != null) +
                " clipAssigned=" + (source != null && source.clip != null) +
                " loop=" + (source != null && source.loop) +
                " playOnAwake=" + (source != null && source.playOnAwake) +
                " renderers=" + renderers.Length +
                " materialAssigned=" + (renderers.Length > 0 && renderers[0].sharedMaterial != null));
        }

        bundle.Unload(true);
    }
}
