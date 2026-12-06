using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class BuildMarksmanBundle
{
    private const string FbxPath = "Assets/marksman-revolver-ultrakill/source/marksman revolver.fbx";
    private const string WrapperDir = "Assets/Marksman";
    private const string WrapperPath = "Assets/Marksman/Marksman.prefab";
    private const string OutputDir = "Assets/AssetBundleOutput";
    private const float TargetLength = 0.38f;

    public static void Build()
    {
        try
        {
            foreach (string texturePath in new[]
                     {
                         "Assets/marksman-revolver-ultrakill/textures/revolverDiff.png",
                         "Assets/marksman-revolver-ultrakill/textures/revolveremission.001.png",
                         "Assets/marksman-revolver-ultrakill/textures/Untitled-3.png"
                     })
            {
                if (AssetImporter.GetAtPath(texturePath) is TextureImporter textureImporter)
                {
                    textureImporter.maxTextureSize = 1024;
                    textureImporter.SaveAndReimport();
                }
            }

            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (source == null)
                throw new Exception("marksman revolver.fbx not found");

            Directory.CreateDirectory(WrapperDir);

            // ROOT stays identity so it matches the working Pistol convention:
            // once anchored, the model's +Z barrel lines up with the hand's forward.
            GameObject wrapper = new GameObject("Marksman");
            wrapper.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            wrapper.transform.localScale = Vector3.one;

            // All rotation/scale bakes into this inner Model child, NOT the root.
            GameObject model = UnityEngine.Object.Instantiate(source, wrapper.transform);
            model.name = "Model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            Bounds rawBounds = BoundsOf(model.GetComponentsInChildren<Renderer>(true));
            Debug.Log($"MARKSMAN rawBounds center={rawBounds.center} size={rawBounds.size}");

            Vector3 size = rawBounds.size;
            Quaternion orientation;
            string axis;
            if (size.z >= size.x && size.z >= size.y)
            {
                orientation = Quaternion.identity;
                axis = "z";
            }
            else if (size.x >= size.y)
            {
                orientation = Quaternion.Euler(0f, -90f, 0f);
                axis = "x";
            }
            else
            {
                orientation = Quaternion.Euler(-90f, 0f, 0f);
                axis = "y";
            }

            // Rotate the MODEL so the barrel lies along world +Z, grip down.
            model.transform.localRotation = orientation;

            Bounds orientedBounds = BoundsOf(wrapper.GetComponentsInChildren<Renderer>(true));
            Debug.Log($"MARKSMAN oriented axis={axis} center={orientedBounds.center} size={orientedBounds.size}");

            // Center horizontally, drop grip to y=0, center depth on the wrapper origin.
            Vector3 gripOffset = new Vector3(-orientedBounds.center.x, -orientedBounds.min.y, -orientedBounds.center.z);
            model.transform.localPosition = gripOffset;

            float length = Mathf.Max(orientedBounds.size.x, orientedBounds.size.y, orientedBounds.size.z);
            float scale = TargetLength / length;
            model.transform.localScale = Vector3.one * scale;

            Bounds finalBounds = BoundsOf(wrapper.GetComponentsInChildren<Renderer>(true));
            Debug.Log($"MARKSMAN finalBounds center={finalBounds.center} size={finalBounds.size}");

            // Muzzle sits at the barrel tip: forward (+Z) end, near the top of the body.
            // Placed as a direct child of the identity root so muzzle.forward == +Z.
            Vector3 muzzleLocal = new Vector3(
                0f,
                finalBounds.center.y + finalBounds.size.y * 0.2f,
                finalBounds.max.z);
            Debug.Log($"MARKSMAN muzzleLocal={muzzleLocal} scale={scale}");

            GameObject muzzleMarker = new GameObject("Muzzle");
            muzzleMarker.transform.SetParent(wrapper.transform, false);
            muzzleMarker.transform.localPosition = muzzleLocal;
            muzzleMarker.transform.localRotation = Quaternion.identity;

            PrefabUtility.SaveAsPrefabAsset(wrapper, WrapperPath);
            UnityEngine.Object.DestroyImmediate(wrapper);
            AssetDatabase.SaveAssets();

            AssetBundleBuild[] builds =
            {
                new AssetBundleBuild
                {
                    assetBundleName = "marksman",
                    assetNames = new[] { WrapperPath }
                }
            };

            BuildPipeline.BuildAssetBundles(OutputDir, builds, BuildAssetBundleOptions.ChunkBasedCompression, EditorUserBuildSettings.activeBuildTarget);

            FileInfo bundleFile = new FileInfo(Path.Combine(OutputDir, "marksman"));
            Debug.Log($"MARKSMAN done size={bundleFile.Length}");
            EditorApplication.Exit(bundleFile.Exists ? 0 : 1);
        }
        catch (Exception ex)
        {
            Debug.LogError("MARKSMAN FAILED: " + ex);
            EditorApplication.Exit(1);
        }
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
