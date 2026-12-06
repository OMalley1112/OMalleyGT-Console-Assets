using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class BuildCasseoWatchBundle2022
{
    const string BundleName = "casseowatch";
    const string OutDir = "Assets/AssetBundleOutput";
    const string PrefabPath = "Assets/CasseoWatch.prefab";
    const string GameBundleCopy = @"C:\Program Files (x86)\Steam\steamapps\common\Gorilla Tag\Gemstone\casseowatch";

    [MenuItem("Assets/Build CasseoWatch Bundle (2022)")]
    public static void Build()
    {
        bool ok = BuildBundle();
        if (Application.isBatchMode)
            EditorApplication.Exit(ok ? 0 : 1);
    }

    public static void BuildBatch()
    {
        bool ok = BuildBundle();
        EditorApplication.Exit(ok ? 0 : 1);
    }

    static bool BuildBundle()
    {
        AssetDatabase.Refresh();

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
        {
            Debug.LogError("CASSEO MISSING prefab at " + PrefabPath);
            return false;
        }

        Dictionary<string, int> report = new Dictionary<string, int>();
        foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer.sharedMaterial == null)
            {
                Debug.LogError("CASSEO material is null on " + renderer.name);
                return false;
            }

            string s = renderer.sharedMaterial.shader == null ? "<null>" : renderer.sharedMaterial.shader.name;
            if (s == "Standard" || s == "<null>" || s == "Hidden/InternalErrorShader")
            {
                Debug.LogError("CASSEO non-URP shader on " + renderer.name + ": " + s);
                return false;
            }

            report[s] = report.TryGetValue(s, out int c) ? c + 1 : 1;
        }

        foreach (var kv in report)
            Debug.Log("CASSEO final shader [" + kv.Value + "x] " + kv.Key);

        if (!Directory.Exists(OutDir))
            Directory.CreateDirectory(OutDir);

        AssetBundleBuild[] builds =
        {
            new AssetBundleBuild
            {
                assetBundleName = BundleName,
                assetNames = new[] { PrefabPath }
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
            Debug.LogError("CASSEO build: FAILED");
            return false;
        }

        Debug.Log("CASSEO build: OK, " + new FileInfo(built).Length + " bytes -> " + built);

        if (!Verify(built))
            return false;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(GameBundleCopy));
            File.Copy(built, GameBundleCopy, true);
            Debug.Log("CASSEO copied to game folder: " + GameBundleCopy);
        }
        catch (System.Exception ex)
        {
            Debug.LogError("CASSEO could not copy to game folder: " + ex.Message);
            return false;
        }

        return true;
    }

    static bool Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        if (bundle == null)
        {
            Debug.LogError("CASSEO VERIFY FAIL: could not load bundle");
            return false;
        }

        foreach (string assetName in bundle.GetAllAssetNames())
            Debug.Log("CASSEO VERIFY asset: " + assetName);

        GameObject loaded = bundle.LoadAsset<GameObject>("CasseoWatch");
        Debug.Log("CASSEO VERIFY prefab=" + (loaded != null));

        bool ok = loaded != null;

        if (loaded != null)
        {
            Renderer[] renderers = loaded.GetComponentsInChildren<Renderer>(true);
            string shader = renderers.Length > 0 && renderers[0].sharedMaterial != null && renderers[0].sharedMaterial.shader != null
                ? renderers[0].sharedMaterial.shader.name : "null";
            Debug.Log("CASSEO VERIFY renderers=" + renderers.Length + " shader=" + shader);
            ok = renderers.Length > 0 && shader.StartsWith("Universal Render Pipeline");
        }

        bundle.Unload(true);
        return ok;
    }
}
