using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Builds bundles/riftix_bfg10k: the BFG 10000 from DOOM Eternal, the
// big brother of riftix_bfg. The pack (Assets/bfg10k) ships one OBJ
// with fifteen usemtl groups, an albedo per group and a full PBR
// sidecar set (normal, metallic, roughness, AO), with black
// placeholder emission maps - so the build rebuilds every group as
// URP Lit on its own albedo and sidecars, glows only the core slot
// ("light") green, and keeps the barrel SLEEVE dark: the inside of
// the gun reads as a black ribbed tunnel with the glowing core face
// deep at the end of it, washed green by a CoreGlow point light hung
// just in front of that face. The model is normalised to life size
// with the MIDDLE of its bounds on the wrapper origin and the muzzle
// down +Z - but the bounds centre is dragged sideways by the base
// group's ground debris, so the Muzzle empty is placed on the
// barrel's true axis read off the tube group in the file, and the
// charge orb, the beams and the flash hang off the mouth of the
// barrel rather than off the origin. A Sound child carries the BFG
// 9000's baked blast so asset-playsound has a clip on the fire.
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
    // ORBITAL cannon stood up on the ground in front of you - thirty
    // metres of barrel, about sixteen metres to the top of its base,
    // dwarfing everything in the room (chosen biggest: it will brush
    // indoor ceilings and that is the point).
    const float ModelLength = 30f;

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
    // textures/, the PBR sidecars (AO / metallic / roughness / normal)
    // copied into textures/pbr/. Material import stays on (the slots
    // come through named after their usemtl, which is what the rebuild
    // keys off), but every texture is capped small and crunched: maps
    // at full size would dwarf the model, which never gets closer than
    // arm's length - and for the fifteen metre build, not even that.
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

        // The PBR sidecars: MASK data, so sRGB OFF (metallic,
        // roughness and AO are linear, not colour); normals come in
        // as normals. All at 512 - a gun that stands fifteen metres
        // long never shows the difference - and the greyscale three
        // run UNCRUNCHED: the bake reads their pixels with GetPixels,
        // which refuses crunched textures outright (the first build
        // died exactly there). They stay readable for the same bake.
        string pbrDir = TexDir + "/pbr";

        if (!Directory.Exists(pbrDir))
            return;

        foreach (string file in Directory.GetFiles(pbrDir))
        {
            if (file.EndsWith(".meta"))
                continue;

            if (AssetImporter.GetAtPath(file.Replace('\\', '/')) is not TextureImporter ti)
                continue;

            bool isNormal = file.EndsWith(".png");
            bool changed  = false;

            TextureImporterType wantType = isNormal ? TextureImporterType.NormalMap
                                                    : TextureImporterType.Default;

            if (ti.textureType != wantType) { ti.textureType = wantType; changed = true; }

            if (ti.maxTextureSize != 512) { ti.maxTextureSize = 512; changed = true; }

            if (!isNormal && ti.sRGBTexture) { ti.sRGBTexture = false; changed = true; }

            if (ti.textureCompression != TextureImporterCompression.Compressed)
            { ti.textureCompression = TextureImporterCompression.Compressed; changed = true; }

            if (!isNormal && ti.crunchedCompression)
            { ti.crunchedCompression = false; changed = true; }

            if (!isNormal && !ti.isReadable) { ti.isReadable = true; changed = true; }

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

    // The PBR sidecars beside each albedo, keyed the same way:
    // "04 - Default_metallic.jpg" -> key "04default" -> the path
    // WITHOUT the suffix, so BuildLit can append _metallic.jpg,
    // _roughness.jpg, _AO.jpg or _normal.png itself.
    static Dictionary<string, string> PbrBaseByKey()
    {
        Dictionary<string, string> map = new();

        string pbrDir = TexDir + "/pbr";

        if (!Directory.Exists(pbrDir))
            return map;

        string[] suffixes = { "_metallic", "_roughness", "_ao", "_normal" };

        foreach (string file in Directory.GetFiles(pbrDir))
        {
            if (file.EndsWith(".meta"))
                continue;

            string name  = Path.GetFileNameWithoutExtension(file);
            string lower = name.ToLowerInvariant();
            string hit   = null;

            foreach (string suffix in suffixes)
            {
                if (lower.EndsWith(suffix))
                {
                    hit = suffix;
                    break;
                }
            }

            if (hit == null)
            {
                Debug.LogWarning("BFG10K: unrecognised sidecar " + file);
                continue;
            }

            string baseName = name.Substring(0, name.Length - hit.Length);
            string basePath = (Path.GetDirectoryName(file) + "/" + baseName).Replace('\\', '/');

            map[NormalizeKey(baseName)] = basePath;
        }

        return map;
    }

    // Flat (uniform) greyscale means the pack shipped a PLACEHOLDER,
    // not data: a uniformly black AO would bury the gun in shadow and
    // a uniformly zero roughness would make it mirror-glossy. Only a
    // map with real range goes on the material.
    static bool IsUsefulMap(Texture2D tex)
    {
        if (tex == null || !tex.isReadable)
            return false;

        Color[] pixels = tex.GetPixels();

        if (pixels.Length == 0)
            return false;

        float min = 1f, max = 0f;

        for (int i = 0; i < pixels.Length; i++)
        {
            float v = pixels[i].r;

            if (v < min) min = v;
            if (v > max) max = v;
        }

        return max - min >= 0.02f;
    }

    // Metallic into R, inverse roughness into A - the pair URP's
    // _MetallicGlossMap reads - baked once per key from the pack's
    // two separate maps. The pack ships flat PLACEHOLDER halves
    // (uniform pixels) alongside real ones: a placeholder half bakes
    // the constant it would have fallen back to anyway, so seven
    // materials that have real roughness but a dead metallic map
    // still get their shine variation. Both halves flat (or a file
    // missing) = no map, constants all the way.
    static Texture2D BuildMetalGloss(string key, string basePath,
                                     float fallbackMetallic, float fallbackSmoothness)
    {
        string metalPath = basePath + "_metallic.jpg";
        string roughPath = basePath + "_roughness.jpg";

        if (!File.Exists(metalPath) || !File.Exists(roughPath))
            return null;

        Texture2D metal = AssetDatabase.LoadAssetAtPath<Texture2D>(metalPath);
        Texture2D rough = AssetDatabase.LoadAssetAtPath<Texture2D>(roughPath);

        if (metal == null || rough == null || !metal.isReadable || !rough.isReadable)
            return null;

        Color[] m = metal.GetPixels();
        Color[] r = rough.GetPixels();

        if (m.Length == 0 || m.Length != r.Length)
            return null;

        bool metalUseful = IsUsefulMap(metal);
        bool roughUseful = IsUsefulMap(rough);

        if (!metalUseful && !roughUseful)
            return null;

        Color[] baked = new Color[m.Length];

        for (int i = 0; i < m.Length; i++)
        {
            float mv = metalUseful ? m[i].r : fallbackMetallic;
            float sv = roughUseful ? Mathf.Clamp01(1f - r[i].r) : fallbackSmoothness;

            baked[i] = new Color(mv, 0f, 0f, sv);
        }

        Texture2D combined = new Texture2D(metal.width, metal.height, TextureFormat.RGBA32, false, true)
        {
                name = "Bfg10k_" + key + "_mg",
        };

        combined.SetPixels(baked);
        combined.Apply(false, false);

        string assetPath = MatsDir + "/" + combined.name + ".asset";

        DeleteIfExists(assetPath);
        AssetDatabase.CreateAsset(combined, assetPath);

        // Linear mask: sRGB off or the shader reads gamma'd values
        // as data; crunched like every other map in the bundle.
        if (AssetImporter.GetAtPath(assetPath) is TextureImporter ti)
        {
            bool changed = false;

            if (ti.sRGBTexture)                  { ti.sRGBTexture = false;           changed = true; }
            if (ti.maxTextureSize != 1024)       { ti.maxTextureSize = 1024;         changed = true; }
            if (!ti.crunchedCompression)         { ti.crunchedCompression = true;    changed = true; }

            if (ti.textureCompression != TextureImporterCompression.Compressed)
            { ti.textureCompression = TextureImporterCompression.Compressed; changed = true; }

            if (changed)
                ti.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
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

    // Per-group vertex bounds straight off the OBJ faces, in the
    // file's own units. The finished frame cannot come off the
    // model's bounds alone - the base group drags ground debris
    // along and shoves the centre sideways - so the barrel's true
    // axis (the tube group's centre) and the core's front face are
    // read off the file here and pushed through the instance's
    // transform in BuildPrefab, which is the same scale + rotation
    // + centring the mesh itself goes through.
    static Dictionary<string, Bounds> GroupBounds(string objPath)
    {
        Dictionary<string, Bounds> map = new();
        List<Vector3> verts         = new();
        string group                = string.Empty;

        foreach (string line in File.ReadAllLines(objPath))
        {
            if (line.StartsWith("v "))
            {
                // "v  -0.0828 -304.7960 -418.3319" - the file double
                // spaces after the tag, so the coordinates start at
                // index 2, not 1.
                string[] p = line.Split(' ');

                if (p.Length > 4 &&
                    float.TryParse(p[2], System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture, out float x) &&
                    float.TryParse(p[3], System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture, out float y) &&
                    float.TryParse(p[4], System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture, out float z))
                {
                    verts.Add(new Vector3(x, y, z));
                }
                else
                {
                    verts.Add(Vector3.zero);
                }
            }
            else if (line.StartsWith("g "))
            {
                group = NormalizeKey(line.Substring(2).Trim());
            }
            else if (line.StartsWith("f ") && group.Length > 0)
            {
                foreach (string tok in line.Substring(2).Trim().Split(' '))
                {
                    string head = tok.Split('/')[0];

                    if (head.Length == 0 || !int.TryParse(head, out int idx))
                        continue;

                    // Negative indices count back from the end.
                    idx = idx < 0 ? verts.Count + idx : idx - 1;

                    if (idx < 0 || idx >= verts.Count)
                        continue;

                    Vector3 v = verts[idx];

                    if (map.TryGetValue(group, out Bounds b))
                    {
                        b.Encapsulate(v);
                        map[group] = b;
                    }
                    else
                    {
                        map[group] = new Bounds(v, Vector3.zero);
                    }
                }
            }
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

    // The core slot ("light") glows green in the finished gun: the
    // pack's emission maps are black placeholders, so the glow is a
    // constant colour - the same green the charge orb and the beam
    // use, so the gun, the charge and the shot read as one light
    // source. The barrel SLEEVE's key also contains "core"
    // ("bfg10000coremetal" - the sleeve is modelled under the core's
    // material name) but it must NOT glow: a green flood down the
    // whole tunnel washed the inside flat. The inside is a dark
    // ribbed tunnel with the glowing core face deep at the end of
    // it, so only the exact "light" slot is emissive.
    static bool IsEnergyKey(string key) => key == "light";

    static Material BuildLit(string key, string texturePath, string pbrBase,
                             Dictionary<string, Material> built)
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

        // The pack's PBR sidecars: baked metallic-smoothness pair,
        // AO, normals - this is what gives the gun its brushed metal
        // and panel shading instead of flat albedo. Every piece is
        // optional; a missing or placeholder half falls through to
        // the constants below.
        bool hasMetalGloss = false;

        if (pbrBase != null)
        {
            Texture2D metalGloss = BuildMetalGloss(key, pbrBase,
                                                   IsEnergyKey(key) ? 0f : 0.2f,
                                                   IsEnergyKey(key) ? 0.7f : 0.45f);

            if (metalGloss != null)
            {
                material.SetTexture("_MetallicGlossMap", metalGloss);
                hasMetalGloss = true;
            }

            if (File.Exists(pbrBase + "_AO.jpg") &&
                AssetDatabase.LoadAssetAtPath<Texture2D>(pbrBase + "_AO.jpg") is Texture2D ao &&
                IsUsefulMap(ao))
            {
                material.SetTexture("_OcclusionMap", ao);
                material.SetFloat("_OcclusionStrength", 1f);
            }

            if (File.Exists(pbrBase + "_normal.png") &&
                AssetDatabase.LoadAssetAtPath<Texture2D>(pbrBase + "_normal.png") is Texture2D normal)
            {
                material.SetTexture("_BumpMap", normal);
                material.SetFloat("_BumpScale", 1f);
            }
        }

        // With the map on, the factors multiply it (metal = R x 1,
        // smoothness = A x 1); without one they ARE the value.
        material.SetFloat("_Metallic", hasMetalGloss ? 1f : IsEnergyKey(key) ? 0f : 0.2f);
        material.SetFloat("_Smoothness", hasMetalGloss ? 1f : IsEnergyKey(key) ? 0.7f : 0.45f);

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
        Dictionary<string, string> pbr     = PbrBaseByKey();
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

                string pbrBase = pbr.TryGetValue(key, out string found) ? found : null;

                slots[i] = BuildLit(key, texturePath, pbrBase, built);
            }

            r.sharedMaterials = slots;
        }

        if (missed.Count > 0)
            Debug.LogError("BFG10K: " + missed.Count + " slots missed the albedo map: " +
                           string.Join(", ", missed));

        Debug.Log("BFG10K: " + built.Count + " materials built, " + albedos.Count +
                  " albedos, " + pbr.Count + " sidecar sets on disk");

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

        // Where the barrel actually runs: the tube group's centre
        // pushed through the instance's transform (the same scale +
        // rotation + centring the mesh just went through). The root
        // sits on the WHOLE model's bounds centre, which the base
        // group's ground debris drags sideways and down, so the
        // barrel axis is NOT the origin - the Muzzle empty and the
        // core glow follow the tube instead.
        Dictionary<string, Bounds> groups = GroupBounds(ObjPath);
        bool hasTube = groups.TryGetValue("bfg10000interiormetal", out Bounds tube);

        if (!hasTube)
            Debug.LogError("BFG10K: barrel tube group missing from the OBJ");

        Vector3 mouth = new Vector3(0f, 0f, post.size.z * 0.5f);

        if (hasTube)
        {
            Vector3 tubeAxis = inst.transform.TransformPoint(tube.center);
            mouth.x = tubeAxis.x;
            mouth.y = tubeAxis.y;
        }

        Debug.Log("BFG10K mouth=" + mouth.ToString("F3"));

        GameObject root = new GameObject("Bfg10kRiftix");
        inst.transform.SetParent(root.transform, true);

        StripColliders(inst);

        // The muzzle tip, as an empty the plugin can find: the beam
        // and the charge orb hang off it instead of guessing half the
        // bounds along +Z - and it sits ON THE BARREL AXIS (x/y from
        // the tube group above), not on the bounds centre, so the
        // orb swells out of the opening instead of under it.
        GameObject muzzle = new GameObject("Muzzle");
        muzzle.transform.SetParent(root.transform, false);
        muzzle.transform.localPosition = mouth;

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

        // The core's face, deep in the tube: a green point light
        // just in front of it. The emissive core colours its own
        // surfaces but lights nothing around it - this is what washes
        // the ribs green down the tunnel, falloff keeping the pool
        // inside the barrel instead of on the ground under the gun.
        // Range and intensity DOUBLE with the build: the tunnel is
        // twice as long at thirty metres, and inverse square wants
        // four times the candle for the same wash at twice the
        // distance - twelve sits between the two on purpose.
        if (hasTube && groups.TryGetValue("bfg10000coremetal", out Bounds core))
        {
            Vector3 face = inst.transform.TransformPoint(
                new Vector3(tube.center.x, tube.center.y, core.max.z + 40f));

            GameObject glow = new GameObject("CoreGlow");
            glow.transform.SetParent(root.transform, false);
            glow.transform.localPosition = face;

            Light lamp      = glow.AddComponent<Light>();
            lamp.type       = LightType.Point;
            lamp.color      = new Color(0.32f, 1f, 0.42f);
            lamp.range      = 14f;
            lamp.intensity  = 12f;
            lamp.shadows    = LightShadows.None;

            Debug.Log("BFG10K core glow at " + face.ToString("F3") +
                      " (core front z=" + core.max.z.ToString("F1") + " file units)");
        }
        else
        {
            Debug.LogError("BFG10K: core group missing - no inner glow built");
        }

        // The turret's yaw line: the rotor group's centre pushed
        // through the instance's transform like the mouth. Console
        // yaws the gun about THIS line when the right thumbstick
        // aims it - the root sits on the bounds centre, a couple of
        // metres off the rotor axis at this size, so aiming slides
        // the root against the turn to keep the turret's foot
        // planted while the barrel sweeps around it.
        if (groups.TryGetValue("bfg10000rotorrec", out Bounds rotor))
        {
            GameObject pivot = new GameObject("Pivot");
            pivot.transform.SetParent(root.transform, false);
            pivot.transform.localPosition = inst.transform.TransformPoint(rotor.center);
        }
        else
        {
            Debug.LogError("BFG10K: rotor group missing - no aim pivot");
        }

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

            // Middle of the gun on the origin (white) and the mouth
            // of the barrel (yellow): together they show where the
            // pivot sits and which end the beam leaves from - the
            // yellow one follows the Muzzle empty, which sits on the
            // barrel axis rather than the bounds centre. Marker
            // radius scales with the model or the fifteen metre
            // build hides them.
            float shot = ModelLength / 1.5f;

            Transform mouthT = inst.transform.Find("Muzzle");
            Vector3 mouthAt = mouthT != null
                                    ? mouthT.localPosition
                                    : new Vector3(0f, 0f, ModelLength * 0.5f);

            Marker(inst.transform, Vector3.zero,    new Color(0.95f, 0.95f, 0.95f), 0.05f * shot);
            Marker(inst.transform, mouthAt,         new Color(1f, 0.9f, 0.2f),       0.05f * shot);

            Bounds b = Measure(inst);
            Vector3 mid = b.center;

            // The shot offsets were tuned on the 1.5 m build; scale
            // them with the model so the fifteen metre gun still
            // fits the frame instead of filling it edge to edge.

            Shoot(cam, rt, tex, "bfg10k_front", new Vector3(0f, 0f, b.max.z + 1.4f * shot),
                  new Vector3(0f, 0f, mid.z));
            Shoot(cam, rt, tex, "bfg10k_rear",  new Vector3(0f, 0f, b.min.z - 1.4f * shot),
                  new Vector3(0f, 0f, mid.z));

            // Down the barrel, aimed at the mouth itself: this is
            // the shot that has to show the dark ribbed tunnel with
            // the green core burning deep at the end of it.
            Shoot(cam, rt, tex, "bfg10k_muzzle",
                  new Vector3(mouthAt.x, mouthAt.y, b.max.z + 0.55f * shot), mouthAt);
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
        bool hasGlow   = gun.transform.Find("CoreGlow") != null;
        bool hasPivot  = gun.transform.Find("Pivot") != null;

        // Every slot must carry a texture: a miss means the slot name
        // did not resolve to a file and that part renders grey. The
        // PBR sidecars are reported but do not gate: a flat
        // placeholder map is legitimately skipped by the bake.
        int slots = 0;
        int textured = 0;
        int bumped = 0;
        int metalGloss = 0;
        int occluded = 0;

        foreach (Renderer r in gun.GetComponentsInChildren<Renderer>(true))
        {
            foreach (Material m in r.sharedMaterials)
            {
                if (m == null)
                    continue;

                slots++;

                if (m.GetTexture("_BaseMap") != null)
                    textured++;

                if (m.GetTexture("_BumpMap") != null)
                    bumped++;

                if (m.GetTexture("_MetallicGlossMap") != null)
                    metalGloss++;

                if (m.GetTexture("_OcclusionMap") != null)
                    occluded++;
            }
        }

        Debug.Log("BFG10KVERIFY gun=" + gun.name +
                  " sound=" + (sound != null) +
                  " clip=" + hasClip +
                  " muzzle=" + hasMuzzle +
                  " glow=" + hasGlow +
                  " pivot=" + hasPivot +
                  " slots=" + slots +
                  " textured=" + textured +
                  " normals=" + bumped +
                  " metalgloss=" + metalGloss +
                  " ao=" + occluded);

        bundle.Unload(true);
        return hasClip && hasMuzzle && hasGlow && hasPivot && slots > 0 && slots == textured;
    }
}
