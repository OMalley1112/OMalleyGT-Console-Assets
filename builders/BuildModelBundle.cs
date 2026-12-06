using UnityEditor;
using UnityEngine;

public class BuildModelBundle
{
    public static void Build()
    {
        AssetBundleBuild[] builds =
        {
            new AssetBundleBuild
            {
                assetBundleName = "model",
                assetNames = new[] { "Assets/Model.prefab" }
            }
        };

        BuildPipeline.BuildAssetBundles("Assets/AssetBundleOutput", builds, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);
        Debug.Log("model bundle built");
    }
}
