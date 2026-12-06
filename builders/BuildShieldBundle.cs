using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Builds bundles/riftix_shield: the DOOM - The Dark Ages saw shield for
// the left hand.
//
// The pack (Assets/shield.prefab, a variant over the rigged FBX in
// Assets/shield-saw-doom-the-dark-ages-rigged) ships no Animator and no
// usable clips, so the game's spinning saw rings are baked here as a
// legacy looping AnimationClip on the wrapper: the two rings hang off
// the spin_part01_bk / spin_part01_fr bones (the ring meshes are
// skinned straight to them, the blades are their children), so a
// rotation of those bones' local X - the axis their blades are laid out
// around - turns the saws game-accurately. Every client that
// instantiates the bundle plays it locally: no commands, no tick,
// nothing to sync.
//
// The build also normalises the source prefab (it ships parked at
// (-1729, 254, -21), rotated -90 about X), points the shield face -
// the green plate on the pack's -X, with the pip display and grip bar
// behind it - down +Z, pivots the wrapper on the middle of the grip
// bar (where the palm wraps it), strips colliders, and re-creates every
// material as its own URP Lit asset with albedo + true normal wired
// (the ring material comes out of the FBX with its texture paths
// unresolved).
//
// Markers in the previews: a red sphere on the grip (the origin the
// plugin lands in your palm), a yellow sphere on the middle of the
// disc, a cyan sphere a bit out in front of the disc - the side the
// build calls "front".
public static class BuildShieldBundle
{
    const string PackRoot   = "Assets/shield-saw-doom-the-dark-ages-rigged";
    const string TexDir     = PackRoot + "/textures";
    const string SrcPrefab  = "Assets/shield.prefab";

    const string PrefabDir  = "Assets/shield_built";
    const string MatsDir    = PrefabDir + "/mats";
    const string ClipPath   = PrefabDir + "/ShieldSpin.anim";
    const string PrefabPath = PrefabDir + "/ShieldRiftix.prefab";

    const string BundleName = "riftix_shield";
    const string OutDir     = "Assets/AssetBundleOutput";
    const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // One revolution of the saw rings, seconds. 0.8 s reads as a fast
    // industrial saw without strobing in VR.
    const float SpinSeconds = 0.8f;

    // The two rings turn against each other - interlocking saws. Flip
    // if a preview ever shows them fighting.
    const float BkSign = 1f;
    const float FrSign = -1f;

    // Yaw about world up that points the shield face - the pack's -X,
    // the green plate - down +Z (measured off the previews: at -90 the
    // grip side faced the camera).
    const float FaceYawDeg = 90f;

    // Bone paths relative to the source instance (the clip binds them
    // under the wrapper's "shield" child, hence the prefix there).
    const string SpinBkRel  = "Joints/origin/base_com2_md/spin_part01_bk";
    const string SpinFrRel  = "Joints/origin/base_com2_md/spin_part01_fr";
    const string GripARel   = "Joints/origin/handle_attachment_part01_md/handle_part02_md";
    const string GripBRel   = "Joints/origin/handle_attachment_part01_md/handle_part02_md/handle_part03_md/handle_part04_md";

    const string ShieldChild = "shield";

    // Texture name -> texture, for wiring materials by name.
    static Dictionary<string, Texture2D> TexByName;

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

            if (!AssetDatabase.IsValidFolder(PrefabDir))
                AssetDatabase.CreateFolder("Assets", "shield_built");
            if (AssetDatabase.IsValidFolder(MatsDir))
                AssetDatabase.DeleteAsset(MatsDir);
            AssetDatabase.CreateFolder(PrefabDir, "mats");

            DeleteIfExists(ClipPath);
            DeleteIfExists(PrefabPath);

            GameObject root = BuildPrefab();
            if (root == null)
            {
                Debug.LogError("SHIELD: prefab failed");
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
                Debug.LogError("SHIELD: bundle build FAILED");
                return false;
            }

            Debug.Log("SHIELD: bundle built size=" + new FileInfo(built).Length);
            return Verify(built);
        }
        catch (System.Exception ex)
        {
            Debug.LogError("SHIELD FAILED: " + ex);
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

    static void ConfigureImporter()
    {
        TexByName = new Dictionary<string, Texture2D>(System.StringComparer.OrdinalIgnoreCase);

        foreach (string path in Directory.GetFiles(TexDir))
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".png" && ext != ".jpg" && ext != ".jpeg")
                continue;

            // AssetDatabase wants forward slashes.
            string assetPath = path.Replace('\\', '/');

            if (AssetImporter.GetAtPath(assetPath) is TextureImporter ti)
            {
                string name = Path.GetFileNameWithoutExtension(assetPath);
                bool normal = name.EndsWith("_n");
                bool mask   = name.EndsWith("_s");

                // The pack ships 4K maps (shield_a alone is 17 MB); the
                // shield lives in your hand. Albedo keeps 2048, normal
                // maps 1024, the _s masks 512 - all crunched.
                TextureImporterType type = normal ? TextureImporterType.NormalMap
                                                  : TextureImporterType.Default;
                int maxSize = normal ? 1024 : mask ? 512 : 2048;

                bool changed = false;

                if (ti.textureType != type)         { ti.textureType = type;               changed = true; }
                if (ti.maxTextureSize != maxSize)   { ti.maxTextureSize = maxSize;         changed = true; }
                if (ti.textureCompression != TextureImporterCompression.Compressed)
                { ti.textureCompression = TextureImporterCompression.Compressed; changed = true; }
                if (!ti.crunchedCompression)        { ti.crunchedCompression = true;       changed = true; }

                if (changed)
                    ti.SaveAndReimport();

                Debug.Log("SHIELD tex: " + name + " type=" + type + " max=" + maxSize);
            }

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (tex != null)
                TexByName[Path.GetFileNameWithoutExtension(assetPath)] = tex;
        }

        Debug.Log("SHIELD textures indexed: " + TexByName.Count);
    }

    // ---------------------------------------------------------------
    // Prefab
    // ---------------------------------------------------------------

    static GameObject BuildPrefab()
    {
        AnimationClip clip = BuildSpinClip();

        GameObject inst = InstantiateUnpacked(SrcPrefab);
        if (inst == null)
            return null;

        // The variant ships parked in the source scene - (-1729, 254,
        // -21), -90 about X. Start from a clean identity pose instead.
        inst.transform.localPosition = Vector3.zero;
        inst.transform.localRotation = Quaternion.identity;
        inst.transform.localScale    = Vector3.one;

        // Shield face (the green plate, pack -X) points down +Z - the
        // way the anchor fit holds it out from your body. The pip
        // display and grip bar sit on the far side, facing the holder.
        inst.transform.rotation = Quaternion.AngleAxis(FaceYawDeg, Vector3.up);

        // Pivot: the middle of the grip bar - where the palm wraps it.
        Transform gripA = inst.transform.Find(GripARel);
        Transform gripB = inst.transform.Find(GripBRel);

        if (gripA == null || gripB == null)
        {
            Debug.LogError("SHIELD: grip chain missing at " +
                           (gripA == null ? GripARel : GripBRel));
            Object.DestroyImmediate(inst);
            return null;
        }

        Vector3 grip = (gripA.position + gripB.position) * 0.5f;
        inst.transform.position = -grip;

        Bounds b = Measure(inst);
        Debug.Log("SHIELD diag: bounds.min=" + b.min.ToString("F3") +
                  " bounds.max=" + b.max.ToString("F3") +
                  " size=" + b.size.ToString("F3") +
                  " gripMid=" + grip.ToString("F3"));

        foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
        {
            string slots = string.Join(",", r.sharedMaterials.Select(m => m != null ? m.name : "none"));
            Debug.Log("SHIELD renderer: " + r.name + " bounds=" + r.bounds.ToString("F3") +
                      " mats=[" + slots + "]");
        }

        GameObject root = new GameObject("ShieldRiftix");
        inst.transform.SetParent(root.transform, true);

        StripColliders(inst);
        RebuildMaterials(inst);

        // The spin: legacy looping clip on the wrapper, playing on
        // awake - every client runs it locally.
        Animation anim = root.AddComponent<Animation>();
        anim.playAutomatically = true;
        anim.wrapMode           = WrapMode.Loop;
        anim.cullingType        = AnimationCullingType.AlwaysAnimate;
        anim.AddClip(clip, "ShieldSpin");
        anim.clip = clip;

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);

        Debug.Log("SHIELD: prefab saved spin=" + SpinSeconds + "s yaw=" + FaceYawDeg +
                  " clip=" + ClipPath);
        return AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
    }

    // ---------------------------------------------------------------
    // Spin clip
    // ---------------------------------------------------------------

    static AnimationClip BuildSpinClip()
    {
        AnimationClip clip = new AnimationClip();
        clip.name     = "ShieldSpin";
        clip.legacy   = true;
        clip.wrapMode = WrapMode.Loop;

        clip.SetCurve("shield/" + SpinBkRel, typeof(Transform),
                      "localEulerAngles.x", SpinCurve(BkSign));
        clip.SetCurve("shield/" + SpinFrRel, typeof(Transform),
                      "localEulerAngles.x", SpinCurve(FrSign));

        AssetDatabase.CreateAsset(clip, ClipPath);

        foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
            Debug.Log("SHIELD clip binding: [" + b.path + "] " + b.propertyName);

        return clip;
    }

    // A straight 0 -> 360 ramp: the bones rest at local rotation
    // identity, so animating euler x alone spins them about their own
    // local X - the axis the ring blades are laid out around - and the
    // loop seam (360 == 0) is seamless.
    static AnimationCurve SpinCurve(float sign)
    {
        const int steps = 72;
        float slope = 360f * sign / SpinSeconds;

        AnimationCurve c = new AnimationCurve();

        for (int i = 0; i <= steps; i++)
            c.AddKey(SpinSeconds * i / steps, 360f * sign * i / steps);

        Keyframe[] keys = c.keys;
        for (int i = 0; i < keys.Length; i++)
        {
            keys[i].inTangent  = slope;
            keys[i].outTangent = slope;
        }
        c.keys = keys;

        return c;
    }

    // ---------------------------------------------------------------
    // Materials
    // ---------------------------------------------------------------

    // Every slot gets its own material asset: the source slots are
    // split between external .mat files and materials embedded in the
    // FBX (whose texture paths do not resolve here), and cloning keeps
    // the source pack untouched for the next rebuild.
    static void RebuildMaterials(GameObject inst)
    {
        var map    = new Dictionary<Material, Material>();
        var used   = new HashSet<string>();
        int slots  = 0;

        foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
        {
            Material[] src = r.sharedMaterials;
            Material[] dst = new Material[src.Length];

            for (int i = 0; i < src.Length; i++)
            {
                slots++;
                Material s = src[i];

                if (s == null)
                {
                    Debug.LogError("SHIELD: null material slot on " + r.name + "[" + i + "]");
                    continue;
                }

                if (!map.TryGetValue(s, out Material d))
                {
                    d = new Material(s);
                    d.name = UniqueName(s.name, used);

                    Wire(d);

                    AssetDatabase.CreateAsset(d, MatsDir + "/" + d.name + ".mat");
                    map[s] = d;
                    used.Add(d.name);

                    Debug.Log("SHIELD mat: " + s.name + " -> " + d.name +
                              " shader=" + d.shader.name);
                }

                dst[i] = d;
            }

            r.sharedMaterials = dst;
        }

        Debug.Log("SHIELD materials: slots=" + slots + " unique=" + map.Count);
    }

    static string UniqueName(string baseName, HashSet<string> used)
    {
        string safe = baseName;
        foreach (char c in Path.GetInvalidFileNameChars())
            safe = safe.Replace(c, '_');

        string n = safe;
        int i = 1;
        while (!used.Add(n))
            n = safe + "_" + (i++);

        return n;
    }

    // URP Lit everywhere, albedo + true normal wired by texture name:
    // "shield_a"-style material names end with the pack texture they
    // use, so art_weapons_shield_shield_a lands on shield_a.png and
    // shield_a_n.png.
    static void Wire(Material m)
    {
        if (m.shader == null || !m.shader.name.Contains("Universal Render Pipeline"))
        {
            m.shader = Shader.Find("Universal Render Pipeline/Lit");
            Debug.Log("SHIELD shader swapped on " + m.name);
        }

        string key = MatchTexture(m.name);

        if (key == null)
        {
            Debug.LogWarning("SHIELD: no texture match for material " + m.name);
            return;
        }

        if (TexByName.TryGetValue(key, out Texture2D albedo) && albedo != null)
        {
            m.SetTexture("_BaseMap", albedo);
            m.SetTexture("_MainTex", albedo);
        }

        if (TexByName.TryGetValue(key + "_n", out Texture2D normal) && normal != null)
        {
            m.SetTexture("_BumpMap", normal);
            m.SetFloat("_BumpScale", 1f);
            m.EnableKeyword("_NORMALMAP");
            Debug.Log("SHIELD wired " + m.name + " <- " + key + " + " + key + "_n");
        }
        else
        {
            Debug.Log("SHIELD wired " + m.name + " <- " + key + " (albedo only)");
        }
    }

    // The longest pack texture name the material name ends with:
    // "art_weapons_shield_shield_a" -> "shield_a", "shield_a_s" ->
    // "shield_a_s" (not "shield_a").
    static string MatchTexture(string matName)
    {
        string best = null;

        foreach (string key in TexByName.Keys)
        {
            if (matName.EndsWith(key, System.StringComparison.OrdinalIgnoreCase) &&
                (best == null || key.Length > best.Length))
            {
                best = key;
            }
        }

        return best;
    }

    // ---------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------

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
            HashSet<int> used = new HashSet<int>(tris);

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

    static GameObject InstantiateUnpacked(string prefabPath)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
        {
            Debug.LogError("SHIELD: prefab missing at " + prefabPath);
            return null;
        }

        // Object.Instantiate does not yield a connected prefab instance
        // in Unity 6; InstantiatePrefab does, and it must be unpacked or
        // the saved prefab stays a variant of the source.
        GameObject inst = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
        if (inst == null)
            inst = Object.Instantiate(prefab);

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
        GameObject camGo   = new GameObject("ShieldPreviewCam");
        GameObject lightGo = new GameObject("ShieldPreviewLight");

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

            // Red on the grip origin (where the palm lands), yellow on
            // the middle of the disc, cyan a bit in front of the disc -
            // the side this build calls "front".
            Bounds b = Measure(inst);
            Vector3 mid = b.center;

            Marker(inst.transform, Vector3.zero,                          new Color(0.9f, 0.15f, 0.15f), 0.05f);
            Marker(inst.transform, mid,                                   new Color(1f, 0.9f, 0.2f),      0.045f);
            Marker(inst.transform, mid + Vector3.forward * 0.3f,          new Color(0.2f, 0.8f, 0.9f),    0.03f);

            float d = b.extents.magnitude + 0.7f;

            Shoot(cam, rt, tex, "shield_front", mid + Vector3.forward * d, mid);
            Shoot(cam, rt, tex, "shield_back",  mid + Vector3.back * d,    mid);
            Shoot(cam, rt, tex, "shield_side",  mid + Vector3.right * d,   mid);
            Shoot(cam, rt, tex, "shield_top",   mid + Vector3.up * d,      mid);
            Shoot(cam, rt, tex, "shield_3q",    mid + new Vector3(0.8f, 0.6f, 1.0f).normalized * d, mid);

            Object.DestroyImmediate(inst);
        }

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("SHIELD previews written to " + PreviewDir);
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
        Debug.Log("SHIELD shot: " + label + ".png");
    }

    // ---------------------------------------------------------------
    // Verify
    // ---------------------------------------------------------------

    static bool Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        if (bundle == null)
        {
            Debug.LogError("SHIELDVERIFY: could not load bundle");
            return false;
        }

        foreach (string n in bundle.GetAllAssetNames())
            Debug.Log("SHIELDVERIFY asset: " + n);

        GameObject shield = bundle.LoadAsset<GameObject>("ShieldRiftix");
        if (shield == null)
        {
            Debug.LogError("SHIELDVERIFY: ShieldRiftix missing");
            bundle.Unload(true);
            return false;
        }

        Animation     anim  = shield.GetComponent<Animation>();
        AnimationClip clip  = anim != null ? anim.clip : null;
        EditorCurveBinding[] bindings =
                clip != null ? AnimationUtility.GetCurveBindings(clip) : new EditorCurveBinding[0];

        // Sample the clip at a quarter turn: if the binding paths are
        // right, the rings read 90 / -90 degrees.
        bool  sampleOk = false;
        float bkDeg    = 0f;
        float frDeg    = 0f;

        if (anim != null && clip != null)
        {
            GameObject inst = Object.Instantiate(shield);
            Animation a = inst.GetComponent<Animation>();

            a.Play("ShieldSpin");
            AnimationState st = a["ShieldSpin"];

            if (st != null)
            {
                st.time = SpinSeconds * 0.25f;
                a.Sample();

                Transform bk = inst.transform.Find(ShieldChild + "/" + SpinBkRel);
                Transform fr = inst.transform.Find(ShieldChild + "/" + SpinFrRel);

                if (bk != null) bkDeg = bk.localEulerAngles.x;
                if (fr != null) frDeg = fr.localEulerAngles.x;

                sampleOk = bk != null && fr != null &&
                           Mathf.Abs(Mathf.DeltaAngle(bkDeg, 90f * Mathf.Sign(BkSign))) < 3f &&
                           Mathf.Abs(Mathf.DeltaAngle(frDeg, 90f * Mathf.Sign(FrSign))) < 3f;
            }

            Object.DestroyImmediate(inst);
        }

        int colliders = shield.GetComponentsInChildren<Collider>(true).Length;

        int slots = 0, urp = 0, normals = 0;
        foreach (Renderer r in shield.GetComponentsInChildren<Renderer>(true))
        {
            foreach (Material m in r.sharedMaterials)
            {
                if (m == null)
                    continue;

                slots++;
                if (m.shader != null && m.shader.name.Contains("Universal Render Pipeline"))
                    urp++;
                if (m.GetTexture("_BumpMap") != null)
                    normals++;
            }
        }

        Debug.Log("SHIELDVERIFY shield=" + shield.name +
                  " anim=" + (anim != null) +
                  " clip=" + (clip != null) +
                  " legacy=" + (clip != null && clip.legacy) +
                  " bindings=" + bindings.Length +
                  " sample=" + sampleOk +
                  " bk=" + bkDeg.ToString("F1") +
                  " fr=" + frDeg.ToString("F1") +
                  " colliders=" + colliders +
                  " slots=" + slots +
                  " urp=" + urp +
                  " normals=" + normals);

        bundle.Unload(true);

        return anim != null && clip != null && clip.legacy &&
               bindings.Length >= 2 && sampleOk &&
               colliders == 0 && slots > 0 && urp == slots;
    }
}
