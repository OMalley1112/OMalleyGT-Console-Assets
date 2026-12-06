using System.IO;
using UnityEditor;
using UnityEngine;

// Builds the cowboy set - the hat and the Schofield - into one bundle the
// menu can spawn over the network: wrapper roots CowboyHat and Schofield,
// each fitted to head/hand scale and re-centred on its own bounds (the
// source prefabs are parked far off-origin in the scene, which is what made
// them land wrong when spawned), colliders stripped, and URP materials with
// the models' own albedo baked in (the FBXs import with no material, which
// would come through magenta in the game). The Schofield's longest axis is
// pointed down +Z so the menu aims the barrel with transform.forward and
// knows exactly where the muzzle is. Regenerate with
// Assets/Build Cowboy Set Bundle after editing the prefabs.
public static class BuildCowboySetBundle
{
    private const string HatVariantPath = "Assets/Cowboy Hat.prefab";
    private const string GunVariantPath = "Assets/Schofield.prefab";

    private const string HatWrapperPath = "Assets/CowboyHatRiftix.prefab";
    private const string GunWrapperPath = "Assets/SchofieldRiftix.prefab";

    private const string HatTexturePath = "Assets/worn-cowboy-hat/textures/Leather_Texture.png";
    private const string GunTexturePath = "Assets/rdr1-schofield-revolver/textures/revolver_schofield01.png";

    private const string HatMaterialPath = "Assets/CowboyHatRiftix.mat";
    private const string GunMaterialPath = "Assets/SchofieldRiftix.mat";

    private const string OutputPath = "Assets/AssetBundleOutput";
    private const string BundleName = "cowboy_set";

    // Gorilla Tag scale: the brim spans about a head and a half, the
    // revolver is real-world length (the Thor hammer next to it is 0.55 m).
    private const float HatSize   = 0.36f;
    private const float GunLength = 0.30f;

    [MenuItem("Assets/Build Cowboy Set Bundle")]
    public static void Build()
    {
        GameObject hatWrapper = BuildWrapper(HatVariantPath, HatWrapperPath, "CowboyHat",
                HatMaterialPath, HatTexturePath, Color.white, 0f, 0.18f, HatSize, false);

        GameObject gunWrapper = BuildWrapper(GunVariantPath, GunWrapperPath, "Schofield",
                GunMaterialPath, GunTexturePath, Color.white, 0.65f, 0.45f, GunLength, true);

        if (hatWrapper == null || gunWrapper == null)
        {
            Debug.LogError("cowboy_set: wrapper failed - bundle not built");

            return;
        }

        AssetDatabase.SaveAssets();

        if (!Directory.Exists(OutputPath))
            Directory.CreateDirectory(OutputPath);

        AssetBundleBuild[] builds =
        {
                new()
                {
                        assetBundleName = BundleName,
                        assetNames      = new[] { HatWrapperPath, GunWrapperPath, },
                },
        };

        BuildPipeline.BuildAssetBundles(OutputPath, builds, BuildAssetBundleOptions.None,
                BuildTarget.StandaloneWindows64);

        string bundlePath = Path.Combine(OutputPath, BundleName);

        Debug.Log(File.Exists(bundlePath)
                          ? $"cowboy_set built: {new FileInfo(bundlePath).Length} bytes"
                          : "cowboy_set build FAILED: no output file");
    }

    private static GameObject BuildWrapper(string variantPath, string wrapperPath, string rootName,
            string materialPath, string texturePath, Color tint, float metallic, float smoothness,
            float targetSize, bool alignBarrel)
    {
        GameObject variant = AssetDatabase.LoadAssetAtPath<GameObject>(variantPath);

        if (variant == null)
        {
            Debug.LogError($"cowboy_set: {variantPath} missing");

            return null;
        }

        if (AssetDatabase.LoadAssetAtPath<GameObject>(wrapperPath) != null)
            AssetDatabase.DeleteAsset(wrapperPath);

        GameObject root  = new(rootName);
        GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(variant);

        model.transform.SetParent(root.transform, false);

        // The source prefabs sit at (-1727, 149, -148) from the scene they
        // were authored in: zero that out so the wrapper's pivot is the
        // model's own centre instead of a kilometre away.
        model.transform.localPosition = Vector3.zero;

        // The hat keeps the orientation its author placed it with (the
        // scale comes in negative - flip it positive so the mesh is not
        // mirrored); the gun gets its barrel pointed down +Z so the menu
        // can aim it and find the muzzle without guessing.
        if (alignBarrel)
        {
            Bounds before = Measure(model);
            Vector3 size  = before.size;

            Vector3 axis = size.x >= size.y && size.x >= size.z
                                   ? Vector3.right
                                   : (size.y >= size.z ? Vector3.up : Vector3.forward);

            model.transform.rotation =
                    Quaternion.FromToRotation(axis, Vector3.forward) * model.transform.rotation;

            Debug.Log($"{rootName}: barrel was on {axis} - aligned to +Z");
        }
        else
        {
            Vector3 scale = model.transform.localScale;
            model.transform.localScale =
                    new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        }

        // Fit the authored mesh to the target on its longest edge, keeping
        // the model's own proportions.
        Bounds bounds = Measure(model);
        float maxDim  = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));

        if (maxDim > 0.0001f)
            model.transform.localScale *= targetSize / maxDim;

        // Re-centre so the wrapper's origin is the middle of the model -
        // the menu positions the hat from head-top and spins the gun about
        // its own middle, both of which need a centre pivot.
        bounds = Measure(model);
        model.transform.position -= bounds.center;

        Material material = MakeMaterial(materialPath, texturePath, tint, metallic, smoothness);

        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            // Fill every slot: the hat mesh can carry more than one
            // submesh, and a short materials array drops the extra ones.
            int slots = renderer.sharedMaterials.Length;

            if (renderer is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
                slots = Mathf.Max(slots, skinned.sharedMesh.subMeshCount);
            else if (renderer is MeshRenderer && renderer.GetComponent<MeshFilter>() is MeshFilter filter
                     && filter.sharedMesh != null)
                slots = Mathf.Max(slots, filter.sharedMesh.subMeshCount);

            Material[] filled = new Material[slots];

            for (int i = 0; i < filled.Length; i++)
                filled[i] = material;

            renderer.sharedMaterials = filled;
        }

        // A collider on a held item lets you climb your own gear and makes
        // the hands shove it around - strip them here and belt-and-braces
        // at runtime with asset-destroycolliders.
        foreach (Collider collider in model.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(collider);

        Bounds finalBounds = Measure(model);

        GameObject wrapper = PrefabUtility.SaveAsPrefabAsset(root, wrapperPath);
        Object.DestroyImmediate(root);

        Debug.Log($"cowboy_set: {rootName} bounds {finalBounds.size} (target {targetSize})");

        return wrapper;
    }

    private static Bounds Measure(GameObject model)
    {
        Bounds bounds = new(model.transform.position, Vector3.zero);
        bool   first  = true;

        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            if (first)
            {
                bounds     = renderer.bounds;
                first      = false;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        return bounds;
    }

    private static Material MakeMaterial(string materialPath, string texturePath, Color tint,
            float metallic, float smoothness)
    {
        if (AssetDatabase.LoadAssetAtPath<Material>(materialPath) != null)
            AssetDatabase.DeleteAsset(materialPath);

        // URP Lit, matching the game's pipeline - the FBXs import with no
        // material at all, so the models need one handed to them here.
        Shader shader =
                Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                ?? Shader.Find("Standard");

        Material material = new(shader)
        {
                color = tint,
        };

        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);

        if (texture != null)
            material.mainTexture = texture;

        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", metallic);

        if (material.HasProperty("_Smoothness"))
            material.SetFloat("_Smoothness", smoothness);

        AssetDatabase.CreateAsset(material, materialPath);

        return material;
    }
}
