using UnityEditor;
using UnityEngine;

public class BuildDeerBundle
{
    public static void Build()
    {
        AssetBundleBuild[] builds =
        {
            new AssetBundleBuild
            {
                assetBundleName = "deer",
                assetNames = new[] { "Assets/realistic rusa.prefab" }
            }
        };

        BuildPipeline.BuildAssetBundles("Assets/AssetBundleOutput", builds, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);
        Debug.Log("deer bundle built");
    }
}
