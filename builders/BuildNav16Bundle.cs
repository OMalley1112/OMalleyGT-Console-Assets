using UnityEditor;
using UnityEngine;

public class BuildNav16Bundle
{
    public static void Build()
    {
        AssetBundleBuild[] builds =
        {
            new AssetBundleBuild
            {
                assetBundleName = "nav16",
                assetNames = new[] { "Assets/NAV 16.prefab" }
            }
        };

        BuildPipeline.BuildAssetBundles("Assets/AssetBundleOutput", builds, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);
        Debug.Log("nav16 bundle built");
    }
}
