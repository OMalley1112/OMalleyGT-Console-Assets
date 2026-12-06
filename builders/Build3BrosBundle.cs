using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Builds "3 bros" - the cartoon cat, Slender Man and Siren Head standing
// side by side the way the reference video poses them at 0:15: upright,
// facing the viewer - Slender and the cat with arms at their sides,
// Siren Head in the middle with its arms spread. One root (ThreeBrosRiftix)
// spawns three metres ahead of you with its pivot on the floor between
// the trio, feet on the ground, Slender to the viewer's left, the cat
// to the right. Every material slot ends up on a URP Lit material carrying
// the model's own albedo (the FBXs import with untextured built-in
// materials, which draw magenta in game), colliders are stripped, and
// the cat's purr rides along as a looping AudioSource. Runs in this
// 2022.3.2f1 project so the bundle's Unity revision matches what
// Gorilla Tag accepts.
public static class Build3BrosBundle
{
    private const string CatFbx     = "Assets/cartoon-cat-v2-rig/source/Cartoon.fbx";
    private const string SlenderFbx = "Assets/slender-fortress-classic-slenderman-rig/source/Slender.fbx";
    private const string SirenFbx   = "Assets/siren-head/Siren Head.fbx";

    private const string CatFolder     = "Assets/cartoon-cat-v2-rig";
    private const string SlenderFolder = "Assets/slender-fortress-classic-slenderman-rig";
    private const string SirenFolder   = "Assets/siren-head";

    private const string PurrClip = "Assets/Audio/dragon-studio-purring-cat-401727.mp3";

    private const string WrapperPath = "Assets/ThreeBrosRiftix.prefab";
    private const string BundleName  = "three_bros";
    private const string OutputDir   = "Assets/AssetBundleOutput";

    // Every generated material is saved here as a real asset: a
    // transient Material on a prefab serialises as a null reference
    // (fileID 0), which is exactly what came back magenta from the
    // first build.
    private const string MatsDir = "Assets/3bros_mats";

    private const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // Standing heights in metres: the trio in the video reads about a
    // head over a Gorilla Tag player, all close enough to look like one
    // gang. The source prefabs' authored scales (cat 0.0076, siren
    // 0.16) are scene-placement junk - fit by measured height instead.
    private const float CatHeight     = 1.6f;
    private const float SlenderHeight = 2.4f;
    private const float SirenHeight   = 2.6f;

    // Metres between the three, as the viewer sees them: Slender left,
    // Siren Head centre, cat right.
    private const float Spacing = 1.5f;

    // Which way each source model faces at import - tuned from the
    // preview renders (0 = whatever the FBX ships with).
    private const float CatYaw     = 0f;
    private const float SlenderYaw = 0f;
    private const float SirenYaw   = 0f;

    [MenuItem("Assets/Build 3 Bros Bundle")]
    public static void Build()
    {
        foreach (string path in new[] { CatFbx, SlenderFbx, SirenFbx, PurrClip, })
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null &&
                AssetDatabase.LoadAssetAtPath<AudioClip>(path) == null)
            {
                Debug.LogError($"3BROS: {path} missing - bundle not built");

                return;
            }
        }

        // The source textures arrive at 2K-4K: cap them at 1024 so the
        // bundle stays download-friendly (Console pulls it over http
        // every session). Diffuse detail survives the downscale; the
        // normal maps are never assigned, so they are not bundled at all.
        ShrinkTextures(CatFolder);
        ShrinkTextures(SlenderFolder);
        ShrinkTextures(SirenFolder);

        // Fresh material assets every build.
        if (AssetDatabase.IsValidFolder(MatsDir))
            AssetDatabase.DeleteAsset(MatsDir);

        AssetDatabase.CreateFolder("Assets", "3bros_mats");

        slotMaterials.Clear();

        if (AssetDatabase.LoadAssetAtPath<GameObject>(WrapperPath) != null)
            AssetDatabase.DeleteAsset(WrapperPath);

        GameObject root = new("ThreeBrosRiftix");

        // One root the player sees from +Z: the wrapper's +Z faces
        // them, and from that side world -X reads as screen right -
        // so the video's left-to-right (Slender, Siren Head, cat)
        // lands as Slender at +X, cat at -X.
        BuildCharacter(root.transform, CatFbx, CatFolder, "Cat", CatHeight, CatYaw,
                -Spacing, true, false);
        BuildCharacter(root.transform, SlenderFbx, SlenderFolder, "Slender", SlenderHeight,
                SlenderYaw, Spacing, false, false);
        BuildCharacter(root.transform, SirenFbx, SirenFolder, "Siren", SirenHeight,
                SirenYaw, 0f, false, true);

        // Colliders out: a collider on a world prop lets you climb it
        // and makes the hands shove it - belt-and-braces at runtime with
        // asset-destroycolliders too.
        foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(collider);

        Bounds bounds = Measure(root);

        Debug.Log($"3BROS: root bounds {bounds.size} centre {bounds.center} " +
                  $"(pivot should sit at y=0, bottom={bounds.min.y:F3})");

        AssetDatabase.SaveAssets();

        GameObject wrapper = PrefabUtility.SaveAsPrefabAsset(root, WrapperPath);
        Object.DestroyImmediate(root);

        if (wrapper == null)
        {
            Debug.LogError("3BROS: wrapper save failed - bundle not built");

            return;
        }

        if (!Directory.Exists(OutputDir))
            Directory.CreateDirectory(OutputDir);

        AssetBundleBuild[] builds =
        {
                new()
                {
                        assetBundleName = BundleName,
                        assetNames      = new[] { WrapperPath, },
                },
        };

        BuildPipeline.BuildAssetBundles(OutputDir, builds, BuildAssetBundleOptions.None,
                BuildTarget.StandaloneWindows64);

        string bundlePath = Path.Combine(OutputDir, BundleName);

        Debug.Log(File.Exists(bundlePath)
                          ? $"3BROS built: {new FileInfo(bundlePath).Length} bytes"
                          : "3BROS build FAILED: no output file");

        VerifyBundle(bundlePath);

        RenderPreviews(wrapper);
    }

    // One character: instantiate the FBX under a named holder, hand it
    // URP materials with its own textures, stand it up at its target
    // height facing the viewer, pose the arms (spread for Siren Head,
    // hanging for the rest), centre it in the holder with its feet
    // at y = 0, and (for the cat) hang the looping purr off it.
    private static void BuildCharacter(Transform root, string fbxPath, string folder,
            string holderName, float targetHeight, float yaw, float x, bool purr,
            bool spreadArms)
    {
        GameObject holder = new(holderName);
        holder.transform.SetParent(root, false);

        GameObject inst = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath), holder.transform);

        inst.transform.localPosition = Vector3.zero;
        inst.transform.localRotation = Quaternion.identity;
        inst.transform.localScale    = Vector3.one;

        Dictionary<string, List<Texture2D>> textures = LoadTextures(folder);

        FixMaterials(inst, textures);
        LogBones(inst, holderName);

        foreach (Collider collider in inst.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(collider);

        // Fit on standing height, keeping proportions - these are
        // figures, so the metric is how tall they stand, not their
        // longest edge.
        Bounds bounds = Measure(inst);

        if (bounds.size.y > 0.0001f)
            inst.transform.localScale *= targetHeight / bounds.size.y;

        inst.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);

        // The video's pose: arms hanging at the sides - except Siren
        // Head, which stands centre with its arms spread wide. Models
        // that import in a T-pose get their upper arms swung to the
        // target (the forearm follows - it is a child of the upper
        // arm); anything already close enough is left alone.
        if (spreadArms)
            SpreadArms(inst, holderName);
        else
            BringArmsDown(inst, holderName);

        // Slender's back tentacles (the joint* bones - no other model
        // has any) splay out sideways and read as a spider, while the
        // video at 0:15 shows a clean suited silhouette: collapse them
        // into his back.
        CollapseTentacles(inst, holderName);

        // Centre the figure in its holder, feet on the floor.
        bounds = Measure(inst);
        inst.transform.localPosition +=
                new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);

        holder.transform.localPosition = new Vector3(x, 0f, 0f);

        if (purr)
            AddPurr(holder.transform);

        Debug.Log($"3BROS: {holderName} height {Measure(inst).size.y:F2} " +
                  $"at x={x:F2} yaw={yaw}");
    }

    // The cat's AudioSource from the source prefab: a quiet looping
    // purr that plays on awake on every client that instantiates the
    // asset, with asset-playsound as the backstop.
    private static void AddPurr(Transform cat)
    {
        GameObject purrGo = new("Purr");
        purrGo.transform.SetParent(cat, false);
        purrGo.transform.localPosition = new Vector3(0f, 0.8f, 0f);

        AudioSource audio = purrGo.AddComponent<AudioSource>();
        audio.clip         = AssetDatabase.LoadAssetAtPath<AudioClip>(PurrClip);
        audio.playOnAwake  = true;
        audio.loop         = true;
        audio.spatialBlend = 1f;
        audio.volume       = 0.3f;
        audio.rolloffMode  = AudioRolloffMode.Linear;
        audio.minDistance  = 1f;
        audio.maxDistance  = 60f;
        audio.dopplerLevel = 0f;

        if (audio.clip == null)
            Debug.LogError("3BROS: purr clip did not attach - the cat would be silent");
    }

    // ------------------------------------------------------------------
    // Materials: every slot ends up URP Lit carrying the model's own
    // albedo. Slots whose material is already URP with a texture keep
    // their authored settings (the cat's six .mat files); everything
    // else - the FBX-embedded materials, which come in untextured on
    // the built-in shader - gets rebuilt from a texture found by
    // material name (siren_head_d -> siren_head_d.jpg, body ->
    // body.png). Normal maps are never picked: they score last.
    // ------------------------------------------------------------------

    private static readonly Dictionary<string, Material> slotMaterials = new();

    // Slots whose FBX material name tells nothing useful. First entry
    // per key wins: exact slot name, then renderer-name prefix. The
    // siren's four horn renderers all import as the default material
    // named "Lit", so they are recognised by their renderer names and
    // get the head albedo; the cat's neck slot has no texture of its
    // own and takes the black body fur.
    private static readonly (string key, string texture)[] TextureOverrides =
    {
            ("neck",    "body"),
            ("Mouse",   "siren_head_d"),
            ("Mouth",   "siren_head_d"),
    };

    private static void FixMaterials(GameObject model,
            Dictionary<string, List<Texture2D>> textures)
    {
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            Material[] shared = renderer.sharedMaterials;

            for (int i = 0; i < shared.Length; i++)
            {
                Material original = shared[i];

                if (original != null && original.shader != null &&
                    original.shader.name.StartsWith("Universal Render Pipeline") &&
                    original.mainTexture != null)
                    continue; // already URP with its texture - keep it

                Texture2D texture = original != null ? original.mainTexture as Texture2D : null;

                if (texture == null && original != null)
                    texture = ResolveTexture(textures, original.name, renderer.name);

                string slotName = original != null ? original.name : "slot";

                shared[i] = MakeSlotMaterial(slotName, texture);

                Debug.Log($"3BROS mat: {renderer.name}[{i}] '{slotName}' -> " +
                          (texture != null ? texture.name : "NO TEXTURE (white)"));
            }

            renderer.sharedMaterials = shared;
        }
    }

    // Saved as an asset under3bros_mats (same slot + texture reuses
    // the previous file): only asset references survive SaveAsPrefabAsset
    // and the bundle round-trip.
    private static Material MakeSlotMaterial(string slotName, Texture2D texture)
    {
        string key = slotName + "/" + (texture != null ? texture.name : "none");

        if (slotMaterials.TryGetValue(key, out Material existing))
            return existing;

        Shader shader =
                Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                ?? Shader.Find("Standard");

        Material material = new(shader)
        {
                name = "3bros_" + slotName,
        };

        if (texture != null)
        {
            if (material.HasProperty("_BaseMap"))
                material.SetTexture("_BaseMap", texture);

            if (material.HasProperty("_MainTex"))
                material.SetTexture("_MainTex", texture);
        }

        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", 0f);

        if (material.HasProperty("_Smoothness"))
            material.SetFloat("_Smoothness", 0.2f);

        string file = slotName;

        foreach (char bad in Path.GetInvalidFileNameChars())
            file = file.Replace(bad, '_');

        string path = $"{MatsDir}/{file}.mat";

        if (AssetDatabase.LoadAssetAtPath<Material>(path) != null)
            AssetDatabase.DeleteAsset(path);

        AssetDatabase.CreateAsset(material, path);

        slotMaterials[key] = material;

        return material;
    }

    // Exact filename match first, then the renderer's own name (some
    // FBXs name every material "Lit"), then a contains match that
    // dodges normal maps (_n / normal / bump score last) - the siren
    // ships its albedo and normal with near-identical names - then a
    // four-character prefix match (eyelid -> eyelashes).
    private static Texture2D ResolveTexture(Dictionary<string, List<Texture2D>> textures,
            string materialName, string rendererName)
    {
        foreach ((string key, string texture) in TextureOverrides)
        {
            if (materialName.StartsWith(key) || rendererName.StartsWith(key))
            {
                if (textures.TryGetValue(texture, out List<Texture2D> forced))
                {
                    Texture2D forcedPick = PickDiffuse(forced);

                    if (forcedPick != null)
                        return forcedPick;
                }
            }
        }

        string key2 = materialName.ToLowerInvariant().Replace(".mat", "");

        if (textures.TryGetValue(key2, out List<Texture2D> exact))
        {
            Texture2D best = PickDiffuse(exact);

            if (best != null)
                return best;
        }

        string rendererKey = rendererName.ToLowerInvariant();

        if (textures.TryGetValue(rendererKey, out List<Texture2D> byRenderer))
        {
            Texture2D best = PickDiffuse(byRenderer);

            if (best != null)
                return best;
        }

        Texture2D fallback = null;

        foreach (KeyValuePair<string, List<Texture2D>> pair in textures)
        {
            if (!pair.Key.Contains(key2) && !key2.Contains(pair.Key))
                continue;

            Texture2D candidate = PickDiffuse(pair.Value);

            if (candidate == null)
                continue;

            if (fallback == null || pair.Key.Length > fallback.name.Length)
                fallback = candidate;
        }

        if (fallback != null)
            return fallback;

        // Four-character prefix: eyelid matches eyelashes, neck has no
        // match and stays white unless an override caught it.
        if (key2.Length >= 4)
        {
            foreach (KeyValuePair<string, List<Texture2D>> pair in textures)
            {
                if (!pair.Key.StartsWith(key2.Substring(0, 4)))
                    continue;

                Texture2D candidate = PickDiffuse(pair.Value);

                if (candidate != null)
                    return candidate;
            }
        }

        return null;
    }

    private static Texture2D PickDiffuse(List<Texture2D> candidates)
    {
        Texture2D normal = null;

        foreach (Texture2D texture in candidates)
        {
            string name = texture.name.ToLowerInvariant();

            bool isNormal = name.Contains("_n") || name.Contains("normal") ||
                            name.Contains("norm") || name.Contains("bump");

            if (!isNormal)
                return texture; // first non-normal wins

            normal ??= texture;
        }

        return normal; // a normal map beats nothing: untextured is worse
    }

    private static Dictionary<string, List<Texture2D>> LoadTextures(string folder)
    {
        Dictionary<string, List<Texture2D>> map = new();

        foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            string key  = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();

            if (!map.TryGetValue(key, out List<Texture2D> list))
            {
                list = new List<Texture2D>();
                map[key] = list;
            }

            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);

            if (texture != null)
                list.Add(texture);
        }

        return map;
    }

    // Cap the source textures at 1024 so the bundle downloads fast:
    // Console pulls it from raw.githubusercontent every session, and
    // the biggest current bundle is 4.5 MB.
    private static void ShrinkTextures(string folder)
    {
        foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);

            if (AssetImporter.GetAtPath(path) is not TextureImporter importer)
                continue;

            if (importer.maxTextureSize <= 1024)
                continue;

            importer.maxTextureSize = 1024;
            importer.SaveAndReimport();

            Debug.Log($"3BROS: capped {path} at 1024");
        }
    }

    // Shrink every joint* bone to a stub: the skin weights follow the
    // bone scale, so the tentacles fold into the back and disappear
    // from the front. The body skeleton is Bip01*/ValveBiped*/named
    // bones on every model here, so this touches tentacles only.
    private static void CollapseTentacles(GameObject model, string holderName)
    {
        int collapsed = 0;

        foreach (Transform bone in model.GetComponentsInChildren<Transform>(true))
        {
            if (!bone.name.StartsWith("joint"))
                continue;

            bone.localScale = Vector3.one * 0.001f;
            collapsed++;
        }

        if (collapsed > 0)
            Debug.Log($"3BROS: {holderName} collapsed {collapsed} tentacle joints");
    }

    // Swing a T-posed upper arm down to the side: measure shoulder ->
    // hand, and if it points more than 20 degrees away from straight
    // down, rotate the upper arm bone (children follow) until it
    // hangs with a touch of outward spread, the way the trio stands
    // in the video. Models already at rest are skipped.
    private static void BringArmsDown(GameObject model, string holderName)
    {
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer is not SkinnedMeshRenderer skinned || skinned.bones.Length == 0)
                continue;

            foreach (Transform bone in skinned.bones)
            {
                if (bone == null)
                    continue;

                string name = bone.name.ToLowerInvariant();

                if (!name.Contains("upperarm") && !name.Contains("upper_arm"))
                    continue;

                Transform hand = null;

                foreach (Transform descendant in bone.GetComponentsInChildren<Transform>(true))
                {
                    if (descendant.name.ToLowerInvariant().Contains("hand"))
                    {
                        hand = descendant;

                        break;
                    }
                }

                if (hand == null)
                    continue;

                Vector3 direction = hand.position - bone.position;

                if (direction.sqrMagnitude < 0.000001f)
                    continue;

                direction.Normalize();

                // A touch out from the body, not glued to the legs.
                float outward = direction.x >= 0f ? 1f : -1f;
                Vector3 target = (Vector3.down + (Vector3.right * (outward * 0.22f))).normalized;

                float angle = Vector3.Angle(direction, target);

                if (angle < 20f)
                {
                    Debug.Log($"3BROS arms: {holderName}/{bone.name} already down " +
                              $"({Vector3.Angle(direction, Vector3.down):F0} deg)");

                    continue;
                }

                bone.rotation = Quaternion.FromToRotation(direction, target) * bone.rotation;

                Debug.Log($"3BROS arms: {holderName}/{bone.name} swung {angle:F0} deg down");
            }
        }
    }

    // Swing the arms OUT instead of down: the same bones BringArmsDown
    // hunts for, but the target is a shallow outward V - about twenty
    // degrees below horizontal - which is how Siren Head stands in the
    // middle of the trio. The sides come from the shoulders themselves:
    // a hand hanging straight down has no usable x of its own, and
    // guessing from it would swing both arms to the same side.
    private static void SpreadArms(GameObject model, string holderName)
    {
        List<(Transform bone, Transform hand)> arms = new();

        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer is not SkinnedMeshRenderer skinned || skinned.bones.Length == 0)
                continue;

            foreach (Transform bone in skinned.bones)
            {
                if (bone == null)
                    continue;

                string name = bone.name.ToLowerInvariant();

                if (!name.Contains("upperarm") && !name.Contains("upper_arm"))
                    continue;

                Transform hand = null;

                foreach (Transform descendant in bone.GetComponentsInChildren<Transform>(true))
                {
                    if (descendant.name.ToLowerInvariant().Contains("hand"))
                    {
                        hand = descendant;

                        break;
                    }
                }

                if (hand != null)
                    arms.Add((bone, hand));
            }
        }

        if (arms.Count == 0)
        {
            Debug.LogWarning($"3BROS spread: no upper-arm bones found on {holderName} - " +
                             "arms left as imported");

            return;
        }

        float midX = 0f;

        foreach (var (bone, _) in arms)
            midX += bone.position.x;

        midX /= arms.Count;

        foreach (var (bone, hand) in arms)
        {
            Vector3 direction = hand.position - bone.position;

            if (direction.sqrMagnitude < 0.000001f)
                continue;

            direction.Normalize();

            float shoulder = bone.position.x - midX;
            float outward = Mathf.Abs(shoulder) > 0.01f
                                    ? Mathf.Sign(shoulder)
                                    : (direction.x >= 0f ? 1f : -1f);

            // Out to the side and a touch down: a flat T reads as an
            // unposed import, this reads as a stance.
            Vector3 target = (Vector3.right * (outward * 0.94f) +
                              Vector3.down * 0.34f).normalized;

            float angle = Vector3.Angle(direction, target);

            if (angle < 20f)
            {
                Debug.Log($"3BROS spread: {holderName}/{bone.name} already out " +
                          $"({Vector3.Angle(direction, Vector3.right * outward):F0} deg)");

                continue;
            }

            bone.rotation = Quaternion.FromToRotation(direction, target) * bone.rotation;

            Debug.Log($"3BROS spread: {holderName}/{bone.name} swung {angle:F0} deg out");
        }
    }

    // Arm posing needs bone names: log anything arm-like per model,
    // plus the full list once per model so unfamiliar rigs (tentacles
    // and the like) can be identified from the build log alone.
    private static void LogBones(GameObject model, string holderName)
    {
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer is not SkinnedMeshRenderer skinned || skinned.bones.Length == 0)
                continue;

            List<string> arms  = new();
            List<string> all   = new();

            foreach (Transform bone in skinned.bones)
            {
                all.Add(bone.name);

                string name = bone.name.ToLowerInvariant();

                if (name.Contains("arm") || name.Contains("shoulder") ||
                    name.Contains("clavicle") || name.Contains("hand") ||
                    name.Contains("upper") || name.Contains("fore"))
                    arms.Add(bone.name);
            }

            Debug.Log($"3BROS bones: {holderName}/{renderer.name} " +
                      $"total={skinned.bones.Length} armish=[{string.Join(", ", arms)}]");

            Debug.Log($"3BROS allbones: {holderName}: {string.Join(", ", all)}");
        }
    }

    private static Bounds Measure(GameObject root)
    {
        Bounds bounds = new(root.transform.position, Vector3.zero);
        bool   first  = true;

        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (first)
            {
                bounds = renderer.bounds;
                first  = false;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        return bounds;
    }

    // Load the built bundle the way Console does (LoadFromMemory over
    // the downloaded bytes) and prove what matters came through: the
    // wrapper, three figures at their heights, URP-only shaders, no
    // colliders and the purr attached.
    private static void VerifyBundle(string bundlePath)
    {
        if (!File.Exists(bundlePath))
        {
            Debug.LogError("3BROSVERIFY: bundle missing");

            return;
        }

        AssetBundle bundle = AssetBundle.LoadFromMemory(File.ReadAllBytes(bundlePath));

        if (bundle == null)
        {
            Debug.LogError("3BROSVERIFY: REJECTED (size=" + new FileInfo(bundlePath).Length + ")");

            return;
        }

        GameObject prefab = bundle.LoadAsset<GameObject>("ThreeBrosRiftix");

        if (prefab == null)
        {
            foreach (string path in bundle.GetAllAssetNames())
            {
                GameObject g = bundle.LoadAsset<GameObject>(path);

                if (g != null)
                {
                    prefab = g;

                    break;
                }
            }
        }

        if (prefab == null)
        {
            Debug.LogError("3BROSVERIFY: prefab MISSING");
            bundle.Unload(true);

            return;
        }

        Renderer[]    collidersCheck = prefab.GetComponentsInChildren<Renderer>(true);
        Collider[]    colliders      = prefab.GetComponentsInChildren<Collider>(true);
        AudioSource[] audios         = prefab.GetComponentsInChildren<AudioSource>(true);

        int nonUrP = 0;
        int untex  = 0;

        foreach (Renderer r in collidersCheck)
            foreach (Material m in r.sharedMaterials)
            {
                if (m == null)
                {
                    nonUrP++;

                    continue;
                }

                if (m.shader == null || !m.shader.name.StartsWith("Universal Render Pipeline"))
                {
                    nonUrP++;

                    Debug.LogError($"3BROSVERIFY: non-URP material {m.name} on {r.name}");
                }

                if (!(m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) &&
                    !(m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                {
                    untex++;

                    Debug.LogWarning($"3BROSVERIFY: untextured {m.name} on {r.name}");
                }
            }

        string heights = "";

        foreach (string holder in new[] { "Cat", "Slender", "Siren", })
        {
            Transform t = prefab.transform.Find(holder);

            if (t != null)
                heights += $" {holder}={Measure(t.gameObject).size.y:F2}m";
        }

        string audioTxt = "none";

        if (audios.Length > 0 && audios[0].clip != null)
            audioTxt = $"{audios[0].clip.name} loop={audios[0].loop} awake={audios[0].playOnAwake}";

        Bounds bounds = Measure(prefab);

        Debug.Log($"3BROSVERIFY {prefab.name}: renderers={collidersCheck.Length} " +
                  $"colliders={colliders.Length} nonURP={nonUrP} untextured={untex} " +
                  $"audio={audioTxt} size={bounds.size}{heights}");

        bundle.Unload(true);
    }

    private static void RenderPreviews(GameObject wrapper)
    {
        if (wrapper == null)
            return;

        GameObject camGo   = new("PreviewCam");
        GameObject lightGo = new("PreviewLight");

        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.35f, 0.42f, 0.55f);
        cam.fieldOfView      = 45f;
        cam.farClipPlane     = 80f;

        Light sun = lightGo.AddComponent<Light>();
        sun.type              = LightType.Directional;
        sun.intensity         = 1.3f;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f);

        RenderTexture rt = new RenderTexture(640, 480, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new Texture2D(640, 480, TextureFormat.RGBA32, false);

        cam.targetTexture = rt;

        GameObject inst = Object.Instantiate(wrapper);

        Bounds bounds = Measure(inst);
        float  midY   = bounds.center.y;
        float  dist   = Mathf.Max(4f, bounds.size.magnitude * 1.1f);

        Dictionary<string, Bounds> parts = new();

        foreach (string holder in new[] { "Cat", "Slender", "Siren", })
        {
            Transform t = inst.transform.Find(holder);

            if (t != null)
                parts[holder] = Measure(t.gameObject);
        }

        (string, Vector3, Vector3)[] shots =
        {
                // From +Z: the side the menu turns to you - the group
                // as the player first sees it.
                ("front",  new Vector3(0f,      midY,     dist),          Vector3.zero),

                // The video's framing at 0:15: close and low, looking
                // up at the trio against the sky.
                ("low",    new Vector3(0f,      0.9f,     dist * 0.62f),  new Vector3(0f, midY + 0.6f, 0f)),

                ("side",   new Vector3(dist,    midY,     0f),            Vector3.zero),
        };

        if (parts.TryGetValue("Cat", out Bounds catB))
            shots = Append(shots, ("cat", catB.center + new Vector3(0.5f, 0.3f, 0.9f), catB.center));

        if (parts.TryGetValue("Slender", out Bounds slB))
            shots = Append(shots, ("slender", slB.center + new Vector3(0f, 0.4f, 1.6f),
                    slB.center + new Vector3(0f, 0.3f, 0f)));

        if (parts.TryGetValue("Siren", out Bounds srB))
            shots = Append(shots, ("siren", srB.center + new Vector3(0.4f, 0.4f, 1.7f),
                    srB.center + new Vector3(0f, 0.3f, 0f)));

        // Warm-up render before the real shots: the first frame came
        // out a solid wash while shaders were still compiling.
        cam.transform.position = new Vector3(0f, midY, dist);
        cam.transform.rotation = Quaternion.identity;
        cam.Render();

        foreach ((string label, Vector3 pos, Vector3 target) in shots)
        {
            cam.transform.position = pos;
            cam.transform.rotation = Quaternion.LookRotation((target - pos).normalized);

            // Render twice: the first frame of a fresh camera comes out
            // a solid silhouette while shaders warm up, so throw it
            // away and read the second.
            cam.Render();
            cam.Render();

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, 640, 480), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;

            File.WriteAllBytes($"{PreviewDir}\\bros_{label}.png", tex.EncodeToPNG());
        }

        Object.DestroyImmediate(inst);

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("3BROS: previews written to " + PreviewDir);
    }

    private static (string, Vector3, Vector3)[] Append(
            (string, Vector3, Vector3)[] shots, (string, Vector3, Vector3) extra)
    {
        (string, Vector3, Vector3)[] grown = new (string, Vector3, Vector3)[shots.Length + 1];

        System.Array.Copy(shots, grown, shots.Length);
        grown[^1] = extra;

        return grown;
    }
}
