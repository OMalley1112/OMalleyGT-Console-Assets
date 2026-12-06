using System.IO;
using UnityEditor;
using UnityEngine;

public static class BuildGlendamBundle
{
    const string BundleName = "glendam";
    const string OutDir = "Assets/AssetBundleOutput";
    const string SourcePrefabPath = "Assets/gt-racing-2-glen-canyon-dam/source/glendam.fbx";
    const string WrapperPrefabPath = "Assets/gt-racing-2-glen-canyon-dam/GlendamMap.prefab";
    const string GameBundleCopy = @"C:\Program Files (x86)\Steam\steamapps\common\Gorilla Tag\CXS\glendam";

    [MenuItem("Assets/Build Glendam Map Bundle")]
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

        GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath);

        if (source == null)
        {
            Debug.LogError("MISSING source prefab at " + SourcePrefabPath);
            return false;
        }

        GameObject root = new GameObject("GlendamMap");
        GameObject map = (GameObject)PrefabUtility.InstantiatePrefab(source);
        map.transform.SetParent(root.transform, false);
        map.transform.localPosition = Vector3.zero;
        map.transform.localRotation = Quaternion.identity;
        map.transform.localScale = Vector3.one;

        int collidersAdded = 0;
        int collidersExisting = 0;
        int meshFiltersFound = 0;
        int skinnedFound = 0;
        int renderersTotal = 0;
        int texturedMaterials = 0;
        int materialsTotal = 0;

        foreach (Collider existing in map.GetComponentsInChildren<Collider>(true))
            collidersExisting++;

        foreach (MeshFilter filter in map.GetComponentsInChildren<MeshFilter>(true))
        {
            meshFiltersFound++;

            if (filter.sharedMesh == null)
                continue;

            if (filter.GetComponent<Collider>() == null)
            {
                MeshCollider collider = filter.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = filter.sharedMesh;
                collider.convex = false;
                collidersAdded++;
            }
        }

        foreach (SkinnedMeshRenderer skinned in map.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            skinnedFound++;

            if (skinned.sharedMesh == null)
                continue;

            if (skinned.GetComponent<Collider>() == null)
            {
                MeshCollider collider = skinned.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = skinned.sharedMesh;
                collider.convex = false;
                collidersAdded++;
            }
        }

        foreach (Renderer renderer in map.GetComponentsInChildren<Renderer>(true))
        {
            renderersTotal++;

            foreach (Material material in renderer.sharedMaterials)
            {
                if (material == null)
                    continue;

                materialsTotal++;

                if (material.mainTexture != null)
                    texturedMaterials++;
            }
        }

        int totalColliders = collidersAdded + collidersExisting;

        if (totalColliders == 0)
        {
            Debug.LogError("FAILED: map has no colliders. meshFilters=" +
                meshFiltersFound + " skinned=" + skinnedFound + " children=" +
                map.GetComponentsInChildren<Transform>(true).Length);
            Object.DestroyImmediate(root);
            return false;
        }

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, WrapperPrefabPath);
        Object.DestroyImmediate(root);

        if (saved == null)
        {
            Debug.LogError("FAILED to save map prefab");
            return false;
        }

        Debug.Log("MAP prefab saved: " + WrapperPrefabPath +
            " colliders=" + totalColliders +
            " (existing=" + collidersExisting + " added=" + collidersAdded + ")" +
            " meshFilters=" + meshFiltersFound +
            " skinned=" + skinnedFound +
            " renderers=" + renderersTotal +
            " materials=" + materialsTotal +
            " textured=" + texturedMaterials);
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

        GameObject prefab = bundle.LoadAsset<GameObject>("GlendamMap");
        Debug.Log("VERIFY prefab=" + (prefab != null));

        if (prefab != null)
        {
            int colliders = prefab.GetComponentsInChildren<Collider>(true).Length;
            int renderers = prefab.GetComponentsInChildren<Renderer>(true).Length;
            int textured = 0;
            int materials = 0;

            foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                foreach (Material material in renderer.sharedMaterials)
                {
                    if (material == null)
                        continue;

                    materials++;

                    if (material.mainTexture != null)
                        textured++;
                }
            }

            Debug.Log("VERIFY colliders=" + colliders +
                " renderers=" + renderers +
                " materials=" + materials +
                " textured=" + textured);
        }

        bundle.Unload(true);
    }
}
