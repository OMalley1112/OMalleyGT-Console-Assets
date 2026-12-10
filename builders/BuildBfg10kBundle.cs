using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Builds bundles/riftix_bfg10k: the BFG 10000 from DOOM Eternal, the
// big brother of riftix_bfg. The pack (Assets/bfg10k) ships one OBJ
// with fifteen usemtl groups and an albedo per group - no normals, the
// emission maps are black placeholders - so the build rebuilds every
// group as URP Lit on its own albedo and lights the two energy
// materials (Light, the core) green, because that glow is what the
// plugin's charge ramps against. The model is normalised to life size
// with its MIDDLE on the wrapper origin and the muzzle down +Z: Console
// parents the wrapper to the body anchor and sets a local offset, so
// the pivot has to be the middle of the gun rather than a grip, and the
// beam code finds the muzzle through the Muzzle child instead of
// guessing. A Sound child carries the BFG 9000's baked blast so
// asset-playsound has a clip on the fire.
public static class BuildBfg10kBundle
{
    const string PackRoot   = "Assets/bfg10k";
    const string ObjPath    = PackRoot + "/GH-BFG10000.obj";
    const string TexDir     = PackRoot + "/textures";
    const string AudioPath  = "Assets/bfg-9000/audio/blast.ogg";

    const string BuildDir   = "Assets/bfg10kbuild";
    const string MatsDir    = BuildDir + "/mats";
    const string PrefabPath = BuildDir + "/Bfg10kRiftix.prefab";

    const string BundleName = "riftix_bfg10k";
    const string OutDir     = "Assets/AssetBundleOutput";
    const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // Life size, metres: the long axis (the barrel line) end to end.
    // The BFG 9000 fits a palm at 0.9 m; this one is the game's
    // ORBITAL cannon stood up on the ground in front of you - five
    // metres of barrel, about 2.6 m to the top of its base, well over
    // a player's head.
    const float ModelLength = 5.0f;

    // +1 if the muzzle points toward the +Z end of the long axis, -1
    // if it points back. Set off the side preview: the loader groups
    // sit in the -Z half and the main body / top part run to +Z, so the
    // muzzle is +Z and no flip is needed. If a rebuild shows the
    // aperture at the wrong end, flip this and rebuild.
    const int MuzzleSign = 1;

    // Extra roll about the barrel after the axis alignment, degrees -
    // only needed if the side preview shows the gun on its side. The
    // OBJ is Y-up (the "top" groups sit at +Y, the base at -Y), so 0.
    const float RollDeg = 0f;

    public static void BuildBatch()
    {
        bool ok = Build();
        EditorApplication.Exit(ok ? 0 : 1);
    }

    static bool Build()
    {
        try
        {
            ConfigureImporter();

            if (!AssetDatabase.IsValidFolder(BuildDir))
                AssetDatabase.CreateFolder("Assets", "bfg10kbuild");
            if (AssetDatabase.IsValidFolder(MatsDir))
                AssetDatabase.DeleteAsset(MatsDir);
            AssetDatabase.CreateFolder(BuildDir, "mats");

            DeleteIfExists(PrefabPath);

            GameObject root = BuildPrefab();
            if (root == null)
            {
                Debug.LogError("BFG10K: prefab failed");
                return false;
            }

            AssetDatabase.SaveAssets();
            RenderPreviews();

            if (!Directory.Exists(OutDir))
                Directory.CreateDirectory(OutDir);

            AssetBundleBuild[] builds =
            {
                new AssetBundleBuild
                {
                    assetBundleName = BundleName,
                    assetNames = new[] { PrefabPath },
                },
            };

            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                    OutDir, builds, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);

            string built = Path.Combine(OutDir, BundleName);
            if (manifest == null || !File.Exists(built))
            {
                Debug.LogError("BFG10K: bundle build FAILED");
                return false;
            }

            Debug.Log("BFG10K: bundle built size=" + new FileInfo(built).Length);
            return Verify(built);
        }
        catch (System.Exception ex)
        {
            Debug.LogError("BFG10K FAILED: " + ex);
            return false;
        }
    }

    static void DeleteIfExists(string path)
    {
        if (AssetDatabase.LoadAssetAtPath<Object>(path) != null)
            AssetDatabase.DeleteAsset(path);
    }

    // ---------------------------------------------------------------
    // Import settings
    // ---------------------------------------------------------------

    // The pack's own layout: the OBJ at the pack root, the albedos in
    // textures/. Material import stays on (the slots come through
    // named after their usemtl, which is what the rebuild keys off),
    // but every texture is capped at 1024 and crunched: fifteen maps
    // at full size would double the bundle for a model that never gets
    // closer than arm's length.
    static void ConfigureImporter()
    {
        if (AssetImporter.GetAtPath(ObjPath) is ModelImporter mi)
        {
            bool changed = false;

            if (mi.animationType != ModelImporterAnimationType.None)
            { mi.animationType = ModelImporterAnimationType.None; changed = true; }

            if (mi.materialImportMode != ModelImporterMaterialImportMode.ImportViaMaterialDescription)
            { mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription; changed = true; }

            if (mi.globalScale != 1f) { mi.globalScale = 1f; changed = true; }

            if (changed)
                mi.SaveAndReimport();
        }

        foreach (string file in Directory.GetFiles(TexDir, "*.jpg"))
        {
            string path = file.Replace('\\', '/');

            if (AssetImporter.GetAtPath(path) is not TextureImporter ti)
                continue;

            bool changed = false;

            if (ti.textureType != TextureImporterType.Default)
            { ti.textureType = TextureImporterType.Default; changed = true; }

            if (ti.maxTextureSize != 1024)   { ti.maxTextureSize = 1024;   changed = true; }
            if (!ti.sRGBTexture)             { ti.sRGBTexture = true;      changed = true; }

            if (ti.textureCompression != TextureImporterCompression.Compressed)
            { ti.textureCompression = TextureImporterCompression.Compressed; changed = true; }

            if (!ti.crunchedCompression)     { ti.crunchedCompression = true; changed = true; }

            if (changed)
                ti.SaveAndReimport();
        }
    }

    // ---------------------------------------------------------------
    // Materials
    // ---------------------------------------------------------------

    // Slot name / texture file name to one key: the OBJ writes its
    // groups as "04___Default" and the files ship as "04 - Default_
    // albedo.jpg", so spaces, underscores and dashes all go and the
    // albedo suffix goes with them. Anything the importer prefixed
    // with the model name is stripped too, so every naming road the
    // importer can take lands on the same key.
    static string NormalizeKey(string name)
    {
        string s = name.ToLowerInvariant();

        int instance = s.IndexOf("(instance)");
        if (instance >= 0)
            s = s.Substring(0, instance);

        s = s.Replace("ghbfg10000", string.Empty)
             .Replace(" ", string.Empty)
             .Replace("_", string.Empty)
             .Replace("-", string.Empty);

        if (s.EndsWith("albedo"))
            s = s.Substring(0, s.Length - "albedo".Length);

        return s;
    }

    static Dictionary<string, string> AlbedoByKey()
    {
        Dictionary<string, string> map = new();

        foreach (string file in Directory.GetFiles(TexDir, "*.jpg"))
        {
            string key = NormalizeKey(Path.GetFileNameWithoutExtension(file));

            if (map.ContainsKey(key))
            {
                Debug.LogWarning("BFG10K: duplicate albedo key " + key + " from " + file);
                continue;
            }

            map[key] = file.Replace('\\', '/');
        }

        return map;
    }

    // The OBJ's groups and its usemtl names are offset from each other
    // (group BFG10000_BASE_METAL carries material 05___Default), and
    // the importer names every submesh "<group>Mat" - so the texture a
    // part takes is only reachable through the file itself. Parse the
    // pairing off the faces: the group in force and the material in
    // force when each face is declared.
    static Dictionary<string, string> GroupToMaterialKey(string objPath)
    {
        Dictionary<string, string> map = new();

        string group    = string.Empty;
        string material = string.Empty;

        foreach (string line in File.ReadAllLines(objPath))
        {
            if (line.StartsWith("g "))
                group = line.Substring(2).Trim();
            else if (line.StartsWith("usemtl "))
                material = line.Substring(7).Trim();
            else if (line.StartsWith("f ") && group.Length > 0 && material.Length > 0)
                map[NormalizeKey(group)] = NormalizeKey(material);
        }

        return map;
    }

    // Slot name to texture file, down whichever road the importer
    // named the slot: straight material name, "<group>Mat" through the
    // file's own pairing, or the group name itself. Null means the
    // slot renders grey and the caller logs it.
    static string ResolveAlbedo(string slotName, Dictionary<string, string> albedos,
                                Dictionary<string, string> groupMat, out string key)
    {
        key = NormalizeKey(slotName);

        if (albedos.TryGetValue(key, out string direct))
            return direct;

        // The importer's suffix: the group key without its trailing
        // "Mat" (no group in this file ends in "Mat" on its own).
        string groupKey = key.EndsWith("mat") && key.Length > 3
                                  ? key.Substring(0, key.Length - 3)
                                  : key;

        if (groupMat.TryGetValue(groupKey, out string matKey))
        {
            key = matKey;

            if (albedos.TryGetValue(matKey, out string viaGroup))
                return viaGroup;
        }

        key = groupKey;
        return albedos.TryGetValue(groupKey, out string asGroup) ? asGroup : null;
    }

    // The two energy materials glow green in the finished gun: the
    // pack's emission maps are black placeholders, so the glow is a
    // constant colour on Light and the core material - the same green
    // the charge orb and the beam use, so the gun, the charge and the
    // shot read as one light source.
    static bool IsEnergyKey(string key) =>
            key.Contains("light") || key.Contains("core");

    static Material BuildLit(string key, string texturePath, Dictionary<string, Material> built)
    {
        if (built.TryGetValue(key, out Material existing))
            return existing;

        Material material = new(Shader.Find("Universal Render Pipeline/Lit"))
        {
                name = "Bfg10k_" + key,
        };

        Texture2D albedo = texturePath != null
                                   ? AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath)
                                   : null;

        if (albedo != null)
        {
            material.SetTexture("_BaseMap", albedo);
            material.SetTexture("_MainTex", albedo);
        }
        else
        {
            Debug.LogError("BFG10K: albedo missing for key " + key);
        }

        material.SetFloat("_Metallic", IsEnergyKey(key) ? 0f : 0.2f);
        material.SetFloat("_Smoothness", IsEnergyKey(key) ? 0.7f : 0.45f);

        if (IsEnergyKey(key))
        {
            material.SetColor("_EmissionColor", new Color(0.25f, 1.4f, 0.35f));
            material.EnableKeyword("_EMISSION");

            // Same flag every emissive material in this project carries:
            // a fresh material serialises with EmissiveIsBlack and the
            // save path strips _EMISSION while that flag stands.
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }

        AssetDatabase.CreateAsset(material, MatsDir + "/" + material.name + ".mat");
        built[key] = material;

        return material;
    }

    // ---------------------------------------------------------------
    // Prefab
    // ---------------------------------------------------------------

    static GameObject BuildPrefab()
    {
        GameObject inst = InstantiateUnpacked(ObjPath);
        if (inst == null)
            return null;

        // Normalise: long axis to life size, muzzle down +Z, the
        // MIDDLE of the gun on the origin - the pose Console's body
        // anchor + local offset wants.
        Bounds before = Measure(inst);

        Dictionary<string, string> albedos = AlbedoByKey();
        Dictionary<string, string> groupMat = GroupToMaterialKey(ObjPath);
        Dictionary<string, Material> built = new();
        List<string> missed = new();

        foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
        {
            Material[] slots = r.sharedMaterials;

            for (int i = 0; i < slots.Length; i++)
            {
                string slotName = slots[i] != null ? slots[i].name : string.Empty;
                string texturePath = ResolveAlbedo(slotName, albedos, groupMat, out string key);

                if (texturePath == null)
                {
                    missed.Add(r.name + "[" + i + "]=" + slotName);
                    continue;
                }

                slots[i] = BuildLit(key, texturePath, built);
            }

            r.sharedMaterials = slots;
        }

        if (missed.Count > 0)
            Debug.LogError("BFG10K: " + missed.Count + " slots missed the albedo map: " +
                           string.Join(", ", missed));

        Debug.Log("BFG10K: " + built.Count + " materials built, " + albedos.Count + " albedos on disk");

        int axis = LongestAxis(before.size);
        float k   = ModelLength / before.size[axis];
        inst.transform.localScale *= k;

        Vector3 axisDir = AxisSign(axis, MuzzleSign);
        Quaternion q = Quaternion.Inverse(Quaternion.LookRotation(axisDir, RollUp(axisDir)));
        inst.transform.rotation = q * inst.transform.rotation;

        if (!Mathf.Approximately(RollDeg, 0f))
            inst.transform.rotation = Quaternion.AngleAxis(RollDeg, Vector3.forward) *
                                      inst.transform.rotation;

        Bounds b = Measure(inst);
        inst.transform.position -= b.center;

        Bounds post = Measure(inst);
        Debug.Log("BFG10K diag: b.min=" + b.min.ToString("F3") + " b.max=" + b.max.ToString("F3") +
                  " b.size=" + b.size.ToString("F3") + " axis=" + axis + " sign=" + MuzzleSign +
                  " scale=" + k + " post.min=" + post.min.ToString("F3") +
                  " post.max=" + post.max.ToString("F3"));

        GameObject root = new GameObject("Bfg10kRiftix");
        inst.transform.SetParent(root.transform, true);

        StripColliders(inst);

        // The muzzle tip, as an empty the plugin can find: the beam
        // and the charge orb hang off it instead of guessing half the
        // bounds along +Z.
        GameObject muzzle = new GameObject("Muzzle");
        muzzle.transform.SetParent(root.transform, false);
        muzzle.transform.localPosition = new Vector3(0f, 0f, post.size.z * 0.5f);

        // The blast rides a direct child so Console's asset-playsound
        // (Find("Sound")) finds it without a path.
        GameObject sound = new GameObject("Sound");
        sound.transform.SetParent(root.transform, false);

        AudioSource source = sound.AddComponent<AudioSource>();
        source.clip           = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioPath);
        source.playOnAwake    = false;
        source.loop           = false;
        source.spatialBlend   = 1f;
        source.volume         = 1f;
        source.minDistance    = 2f;
        source.maxDistance    = 40f;
        source.dopplerLevel   = 0f;
        source.priority       = 64;

        if (source.clip == null)
            Debug.LogError("BFG10K: blast clip missing at " + AudioPath);

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);

        Debug.Log("BFG10K: prefab saved length=" + ModelLength + " axis=" + axis +
                  " sign=" + MuzzleSign + " scale=" + k);
        return AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
    }

    static Vector3 AxisSign(int axis, int sign)
    {
        Vector3 v = Vector3.zero;
        v[axis]   = sign;
        return v;
    }

    // The up reference for the axis alignment: world up unless the
    // barrel points along it (then forward), so the roll stays
    // deterministic instead of FromToRotation's arbitrary axis.
    static Vector3 RollUp(Vector3 axisDir) =>
            Vector3.Cross(axisDir, Vector3.up).sqrMagnitude > 1e-6f
                    ? Vector3.up
                    : Vector3.forward;

    static int LongestAxis(Vector3 size)
    {
        if (size.x >= size.y && size.x >= size.z) return 0;
        if (size.y >= size.z)                     return 1;
        return 2;
    }

    // The pack's mesh may carry loose vertices far outside the gun, so
    // renderer bounds drag the fit off the model. Measure from the
    // vertices its triangles actually use instead - that is the
    // silhouette you can see.
    static Bounds Measure(GameObject go)
    {
        bool  set = false;
        Bounds b  = default;

        foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = mf.sharedMesh;
            if (mesh == null || mesh.vertexCount == 0)
                continue;

            Vector3[] verts  = mesh.vertices;
            int[]     tris   = mesh.triangles;
            HashSet<int> used = new(tris);

            foreach (int i in used)
            {
                Vector3 w = mf.transform.TransformPoint(verts[i]);

                if (!set)
                {
                    b   = new Bounds(w, Vector3.zero);
                    set = true;
                }
                else
                {
                    b.Encapsulate(w);
                }
            }
        }

        if (set)
            return b;

        Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return new Bounds(go.transform.position, Vector3.one);

        b = renderers[0].bounds;

        for (int i = 1; i < renderers.Length; i++)
            b.Encapsulate(renderers[i].bounds);

        return b;
    }

    static GameObject InstantiateUnpacked(string objPath)
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(objPath);
        if (model == null)
        {
            Debug.LogError("BFG10K: OBJ missing at " + objPath);
            return null;
        }

        // Object.Instantiate does not yield a connected prefab instance in
        // Unity 6; InstantiatePrefab does, and it must be unpacked or the
        // saved prefab stays a variant of the OBJ.
        GameObject inst = PrefabUtility.InstantiatePrefab(model) as GameObject;
        if (inst == null)
            inst = Object.Instantiate(model);

        if (PrefabUtility.IsPartOfPrefabInstance(inst))
            PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely,
                                               InteractionMode.AutomatedAction);

        return inst;
    }

    static void StripColliders(GameObject go)
    {
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(c);
    }

    // ---------------------------------------------------------------
    // Previews
    // ---------------------------------------------------------------

    static void RenderPreviews()
    {
        GameObject camGo   = new GameObject("Bfg10kPreviewCam");
        GameObject lightGo = new GameObject("Bfg10kPreviewLight");

        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.30f, 0.33f, 0.40f);
        cam.fieldOfView      = 45f;
        cam.farClipPlane     = 200f;

        Light sun = lightGo.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 1.35f;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.50f);

        RenderTexture rt = new RenderTexture(768, 512, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new Texture2D(768, 512, TextureFormat.RGBA32, false);
        cam.targetTexture = rt;

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab != null)
        {
            GameObject inst = Object.Instantiate(prefab);

            // Middle of the gun on the origin (white) and the muzzle
            // tip (yellow): together they show where the pivot sits
            // and which end the beam leaves from. Marker radius scales
            // with the model or the five metre build hides them.
            float shot = ModelLength / 1.5f;

            Marker(inst.transform, Vector3.zero,                                  new Color(0.95f, 0.95f, 0.95f), 0.05f * shot);
            Marker(inst.transform, new Vector3(0f, 0f, ModelLength * 0.5f),       new Color(1f, 0.9f, 0.2f),       0.05f * shot);

            Bounds b = Measure(inst);
            Vector3 mid = b.center;

            // The shot offsets were tuned on the 1.5 m build; scale
            // them with the model so the five metre gun still fits
            // the frame instead of filling it edge to edge.

            Shoot(cam, rt, tex, "bfg10k_front", new Vector3(0f, 0f, b.max.z + 1.4f * shot),
                  new Vector3(0f, 0f, mid.z));
            Shoot(cam, rt, tex, "bfg10k_rear",  new Vector3(0f, 0f, b.min.z - 1.4f * shot),
                  new Vector3(0f, 0f, mid.z));
            Shoot(cam, rt, tex, "bfg10k_muzzle", new Vector3(0f, 0f, b.max.z + 0.55f * shot),
                  new Vector3(0f, 0f, mid.z));
            Shoot(cam, rt, tex, "bfg10k_backclose", new Vector3(0f, 0f, b.min.z - 0.55f * shot),
                  new Vector3(0f, 0f, mid.z));
            Shoot(cam, rt, tex, "bfg10k_side",  mid + Vector3.right * (1.8f * shot), mid);
            Shoot(cam, rt, tex, "bfg10k_side2", mid + Vector3.left * (1.8f * shot),  mid);
            Shoot(cam, rt, tex, "bfg10k_top",   mid + Vector3.up * (1.8f * shot),    mid);
            Shoot(cam, rt, tex, "bfg10k_3q",    mid + new Vector3(1.3f, 0.8f, 1.4f) * shot, mid);

            Object.DestroyImmediate(inst);
        }

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("BFG10K previews written to " + PreviewDir);
    }

    static void Marker(Transform parent, Vector3 localPos, Color color, float size)
    {
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.DestroyImmediate(sphere.GetComponent<Collider>());
        sphere.transform.SetParent(parent, false);
        sphere.transform.localPosition  = localPos;
        sphere.transform.localScale     = Vector3.one * size;
        sphere.GetComponent<Renderer>().material.color = color;
    }

    static void Shoot(Camera cam, RenderTexture rt, Texture2D tex,
                      string label, Vector3 pos, Vector3 target)
    {
        cam.transform.position = pos;
        cam.transform.rotation = Quaternion.LookRotation((target - pos).normalized);

        cam.Render();
        cam.Render();

        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;

        File.WriteAllBytes(Path.Combine(PreviewDir, label + ".png"), tex.EncodeToPNG());
        Debug.Log("BFG10K shot: " + label + ".png");
    }

    // ---------------------------------------------------------------
    // Verify
    // ---------------------------------------------------------------

    static bool Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        if (bundle == null)
        {
            Debug.LogError("BFG10KVERIFY: could not load bundle");
            return false;
        }

        foreach (string n in bundle.GetAllAssetNames())
            Debug.Log("BFG10KVERIFY asset: " + n);

        GameObject gun = bundle.LoadAsset<GameObject>("Bfg10kRiftix");
        if (gun == null)
        {
            Debug.LogError("BFG10KVERIFY: Bfg10kRiftix missing");
            bundle.Unload(true);
            return false;
        }

        Transform sound = gun.transform.Find("Sound");
        AudioSource source = sound != null ? sound.GetComponent<AudioSource>() : null;
        bool hasClip = source != null && source.clip != null;

        bool hasMuzzle = gun.transform.Find("Muzzle") != null;

        // Every slot must carry a texture: a miss means the slot name
        // did not resolve to a file and that part renders grey.
        int slots = 0;
        int textured = 0;

        foreach (Renderer r in gun.GetComponentsInChildren<Renderer>(true))
        {
            foreach (Material m in r.sharedMaterials)
            {
                if (m == null)
                    continue;

                slots++;

                if (m.GetTexture("_BaseMap") != null)
                    textured++;
            }
        }

        Debug.Log("BFG10KVERIFY gun=" + gun.name +
                  " sound=" + (sound != null) +
                  " clip=" + hasClip +
                  " muzzle=" + hasMuzzle +
                  " slots=" + slots +
                  " textured=" + textured);

        bundle.Unload(true);
        return hasClip && hasMuzzle && slots > 0 && slots == textured;
    }
}
