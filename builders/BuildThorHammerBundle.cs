using System.IO;
using UnityEditor;
using UnityEngine;

// Builds the Thor hammer into a bundle the menu can spawn over the network:
// root GameObject "ThorHammer", sized for a Gorilla Tag hand, no colliders
// (hands climb and bump into things). Runs in this 2022.3.2f1 project so the
// bundle's Unity revision matches what Gorilla Tag (6000.2.9f1) will accept -
// the same reason logo_joind was rebuilt here.
public static class BuildThorHammerBundle
{
    // Mjolnir end-to-end in GT hand scale: about half a metre.
    private const float TargetLength = 0.55f;

    [MenuItem("Assets/Build Thor Hammer Bundle")]
    public static void Build()
    {
        const string variantPath  = "Assets/Lowpoly_hamm.prefab";
        const string wrapperPath  = "Assets/ThorHammer.prefab";
        const string outputPath   = "Assets/AssetBundleOutput";
        const string bundleName   = "thor_hammer";

        GameObject variant = AssetDatabase.LoadAssetAtPath<GameObject>(variantPath);

        if (variant == null)
        {
            Debug.LogError("ThorHammer: Assets/Lowpoly_hamm.prefab missing");

            return;
        }

        if (!Directory.Exists(outputPath))
            Directory.CreateDirectory(outputPath);

        if (AssetDatabase.LoadAssetAtPath<GameObject>(wrapperPath) != null)
            AssetDatabase.DeleteAsset(wrapperPath);

        GameObject root  = new("ThorHammer");
        GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(variant);

        model.transform.SetParent(root.transform, false);

        // Fit the authored mesh to TargetLength on its longest edge, keeping
        // the model's own proportions (its root scale may not be 1).
        Bounds bounds = new(model.transform.position, Vector3.zero);

        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>())
            bounds.Encapsulate(renderer.bounds);

        float maxDim = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));

        if (maxDim > 0.0001f)
            model.transform.localScale *= TargetLength / maxDim;

        // A collider on a held item lets you climb your own hammer and makes
        // the hands shove it around - strip them here and belt-and-braces at
        // runtime with asset-destroycolliders.
        foreach (Collider collider in model.GetComponentsInChildren<Collider>())
            Object.DestroyImmediate(collider);

        PrefabUtility.SaveAsPrefabAsset(root, wrapperPath);
        Object.DestroyImmediate(root);

        AssetBundleBuild[] builds =
        {
                new()
                {
                        assetBundleName = bundleName,
                        assetNames      = new[] { wrapperPath, },
                },
        };

        BuildPipeline.BuildAssetBundles(outputPath, builds, BuildAssetBundleOptions.None,
                BuildTarget.StandaloneWindows64);

        string bundlePath = Path.Combine(outputPath, bundleName);

        Debug.Log(File.Exists(bundlePath)
                          ? $"thor_hammer built: {new FileInfo(bundlePath).Length} bytes"
                          : "thor_hammer build FAILED: no output file");
    }

    // Batchmode entry point: Build() then leave with a real exit code.
    public static void BuildBatch()
    {
        Build();

        string bundlePath = Path.Combine("Assets/AssetBundleOutput", "thor_hammer");

        EditorApplication.Exit(File.Exists(bundlePath) ? 0 : 1);
    }
}
