using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Builds bundles/riftix_shield: the DOOM - The Dark Ages saw shield for
// the left hand.
//
// The pack (Assets/shield.prefab, a variant over the rigged FBX in
// Assets/shield-saw-doom-the-dark-ages-rigged) ships no Animator and no
// usable clips. The game's spinning saw rings are baked here as a
// looping AnimationClip bound to the spin_part01_bk / spin_part01_fr
// bones (the ring meshes are skinned straight to them, the blades are
// their children), but the clip sits in an Animator's Idle -> Spin state
// machine instead of playing on awake: the shield hangs quiet until
// Console's asset-playanimation starts it from the left trigger, and
// asset-stopsound plus Idle put it back. A synthesized chainsaw loop
// rides a Sound child for asset-playsound.
//
// The build also normalises the source prefab (it ships parked at
// (-1729, 254, -21), rotated -90 about X), points the shield face -
// the green plate on the pack's -X, with the pip display and grip bar
// behind it - down +Z, pivots the wrapper on the middle of the grip
// bar (where the palm wraps it), strips colliders, keeps the pack's
// green face albedo (the game's colors - olive plate, red sigil - with
// only a light level pull), and
// re-creates every material as its own URP Lit asset with albedo + true
// normal wired (the ring material comes out of the FBX with its
// texture paths unresolved).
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
    const string AudioPath  = "Assets/shield_audio/chainsaw.ogg";

    const string PrefabDir   = "Assets/shield_built";
    const string MatsDir     = PrefabDir + "/mats";
    const string TexBuildDir = PrefabDir + "/tex";
    const string ClipPath    = PrefabDir + "/ShieldSpin.anim";
    const string CtrlPath    = PrefabDir + "/ShieldSpin.controller";
    const string FacePng     = TexBuildDir + "/ShieldFace.png";
    const string PrefabPath  = PrefabDir + "/ShieldRiftix.prefab";

    const string BundleName = "riftix_shield";
    const string OutDir     = "Assets/AssetBundleOutput";
    const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // Children Console finds by name: the Sound child for
    // asset-playsound / asset-stopsound, the "shield" child carrying
    // the Animator that asset-playanimation drives.
    const string SoundChild   = "Sound";
    const string ShieldChild  = "shield";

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

    // Bone paths relative to the source instance - and relative to the
    // "shield" child the clip is bound under (the Animator sits there,
    // so no "shield/" prefix in the curves).
    const string SpinBkRel  = "Joints/origin/base_com2_md/spin_part01_bk";
    const string SpinFrRel  = "Joints/origin/base_com2_md/spin_part01_fr";
    const string GripARel   = "Joints/origin/handle_attachment_part01_md/handle_part02_md";
    const string GripBRel   = "Joints/origin/handle_attachment_part01_md/handle_part02_md/handle_part03_md/handle_part04_md";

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

            if (!AssetDatabase.IsValidFolder(TexBuildDir))
                AssetDatabase.CreateFolder(PrefabDir, "tex");

            DeleteIfExists(ClipPath);
            DeleteIfExists(CtrlPath);
            DeleteIfExists(PrefabPath);

            ProcessFace();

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

        // The chainsaw: decompressed in memory so a trigger pull never
        // waits on the decoder, Vorbis so it stays small in the bundle.
        if (AssetImporter.GetAtPath(AudioPath) is AudioImporter audioTi)
        {
            AudioImporterSampleSettings settings = audioTi.defaultSampleSettings;
            bool audioChanged = false;

            if (settings.loadType != AudioClipLoadType.DecompressOnLoad)
            { settings.loadType = AudioClipLoadType.DecompressOnLoad; audioChanged = true; }

            if (settings.compressionFormat != AudioCompressionFormat.Vorbis)
            { settings.compressionFormat = AudioCompressionFormat.Vorbis; audioChanged = true; }

            if (audioChanged)
            {
                audioTi.defaultSampleSettings = settings;
                audioTi.SaveAndReimport();
            }

            Debug.Log("SHIELD audio: chainsaw configured");
        }
        else
        {
            Debug.LogError("SHIELD: chainsaw clip missing at " + AudioPath);
        }

        // The face rewrite decodes the source PNG off disk, so the
        // pack's importer stays untouched.

        Debug.Log("SHIELD textures indexed: " + TexByName.Count);
    }

    // ---------------------------------------------------------------
    // Face texture
    // ---------------------------------------------------------------

    // The pack's face albedo is already the game's colors: olive
    // plate, red sigil, dark rim. Keep them - only a light touch so
    // the plate settles into a dark arena - and swap the result into
    // TexByName["shield_a"] so every material that reads that
    // name - face plate and ring skins - picks it up untouched.
    static void ProcessFace()
    {
        // Decode the shipped PNG straight off disk: independent of the
        // importer's readable flag and of crunch decompression.
        string abs = Path.Combine(Application.dataPath,
                                  "shield-saw-doom-the-dark-ages-rigged/textures/shield_a.png");

        if (!File.Exists(abs))
        {
            Debug.LogError("SHIELD: shield_a.png missing at " + abs);
            return;
        }

        Texture2D src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!src.LoadImage(File.ReadAllBytes(abs)))
        {
            Debug.LogError("SHIELD: shield_a.png could not be decoded");
            Object.DestroyImmediate(src);
            return;
        }

        int w = src.width, h = src.height;
        Color[] px = src.GetPixels();
        Object.DestroyImmediate(src);

        for (int i = 0; i < px.Length; i++)
        {
            Color c = px[i];

            // The pack art IS the game's look: olive-green face plate,
            // red sigil, dark metal rim (sampled 97,90,63 - the same
            // sage as the game). The old 92% desaturate plus a 1.35
            // gamma crush flattened that to grey-black (50,51,55), so
            // the shield read as a hole instead of the Sentinel shield.
            // Keep the hue now; only a whisper of desaturate and a
            // small level pull so the plate sits in a dark arena.
            float lum = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
            c.r = Mathf.Lerp(c.r, lum, 0.15f);
            c.g = Mathf.Lerp(c.g, lum, 0.15f);
            c.b = Mathf.Lerp(c.b, lum, 0.15f);

            c.r = Mathf.Pow(c.r, 1.05f) * 0.95f;
            c.g = Mathf.Pow(c.g, 1.05f) * 0.96f;
            c.b = Mathf.Pow(c.b, 1.05f) * 0.98f;

            px[i] = c;
        }

        Texture2D dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
        dst.SetPixels(px);
        dst.Apply();
        File.WriteAllBytes(FacePng, dst.EncodeToPNG());
        Object.DestroyImmediate(dst);

        AssetDatabase.ImportAsset(FacePng, ImportAssetOptions.ForceUpdate);

        if (AssetImporter.GetAtPath(FacePng) is TextureImporter ti)
        {
            ti.textureType        = TextureImporterType.Default;
            ti.maxTextureSize     = 2048;
            ti.textureCompression = TextureImporterCompression.Compressed;
            ti.crunchedCompression = true;
            ti.SaveAndReimport();
        }

        Texture2D face = AssetDatabase.LoadAssetAtPath<Texture2D>(FacePng);
        if (face == null)
        {
            Debug.LogError("SHIELD: ShieldFace import failed at " + FacePng);
            return;
        }

        TexByName["shield_a"] = face;
        Debug.Log("SHIELD face: shield_a -> game colors (olive + sigil) " + w + "x" + h);
    }

    // ---------------------------------------------------------------
    // Prefab
    // ---------------------------------------------------------------

    static GameObject BuildPrefab()
    {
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

        // The spin lives in an Animator on the "shield" child: Console
        // does transform.Find(objectName).GetComponent<Animator>() and
        // Play()s the state by name, so the shield hangs in Idle until
        // the left trigger asks for Spin (and Idle again on release).
        AnimationClip clipNonLegacy = BuildSpinClip();

        Animator animator = inst.AddComponent<Animator>();
        animator.runtimeAnimatorController = BuildController(clipNonLegacy);
        animator.applyRootMotion = false;
        animator.cullingMode      = AnimatorCullingMode.AlwaysAnimate;

        // The chainsaw rides a direct child so Console's
        // asset-playsound / asset-stopsound (Find("Sound")) reach it.
        GameObject sound = new GameObject(SoundChild);
        sound.transform.SetParent(root.transform, false);

        AudioSource source = sound.AddComponent<AudioSource>();
        source.clip           = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioPath);
        source.playOnAwake    = false;
        source.loop           = true;
        source.spatialBlend   = 1f;
        source.volume         = 1f;
        source.minDistance    = 2f;
        source.maxDistance    = 40f;
        source.dopplerLevel   = 0f;
        source.priority       = 64;

        if (source.clip == null)
            Debug.LogError("SHIELD: chainsaw clip missing at " + AudioPath);
        else
            Debug.Log("SHIELD chainsaw clip: " + source.clip.length.ToString("0.00") +
                      "s " + source.clip.frequency + "Hz");

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);

        Debug.Log("SHIELD: prefab saved spin=" + SpinSeconds + "s yaw=" + FaceYawDeg +
                  " clip=" + ClipPath + " ctrl=" + CtrlPath);
        return AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
    }

    // ---------------------------------------------------------------
    // Spin clip + controller
    // ---------------------------------------------------------------

    // Non-legacy: the Animator drives it. The curves are bound relative
    // to the Animator's own GameObject - the "shield" child - so no
    // "shield/" prefix, and loopTime keeps the 360 -> 0 seam rolling.
    static AnimationClip BuildSpinClip()
    {
        AnimationClip clip = new AnimationClip();
        clip.name = "ShieldSpin";

        clip.SetCurve(SpinBkRel, typeof(Transform),
                      "localEulerAngles.x", SpinCurve(BkSign));
        clip.SetCurve(SpinFrRel, typeof(Transform),
                      "localEulerAngles.x", SpinCurve(FrSign));

        AssetDatabase.CreateAsset(clip, ClipPath);

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        EditorUtility.SetDirty(clip);

        foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
            Debug.Log("SHIELD clip binding: [" + b.path + "] " + b.propertyName);

        return clip;
    }

    // Idle (default, empty) -> Spin (the clip, no exit time). Console
    // Play()s these by name: "Spin" on trigger pull, "Idle" on release.
    static AnimatorController BuildController(AnimationClip clip)
    {
        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath) != null)
            AssetDatabase.DeleteAsset(CtrlPath);

        AnimatorController ctrl =
                AnimatorController.CreateAnimatorControllerAtPath(CtrlPath);

        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

        // CreateAnimatorControllerAtPath seeds one state already - take
        // it over as Idle rather than leaving a stray "New State".
        AnimatorState idle = sm.states.Length > 0 ? sm.states[0].state
                                                  : sm.AddState("Idle");
        idle.name   = "Idle";
        idle.motion = null;

        AnimatorState spin = sm.AddState("Spin");
        spin.motion       = clip;
        spin.iKOnFeet     = false;

        sm.defaultState = idle;

        EditorUtility.SetDirty(ctrl);
        Debug.Log("SHIELD controller: Idle(default) -> Spin clip=" + clip.name);
        return ctrl;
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

        AnimationClip clip   = null;
        string        defState = null;
        int           states   = 0;

        Transform shieldChild = shield.transform.Find(ShieldChild);
        Animator  animator    = shieldChild != null
                ? shieldChild.GetComponent<Animator>() : null;

        // A controller that comes back out of a bundle does not cast to
        // the editor AnimatorController type (same trap as Wendigo's
        // verify), so the state machine and the clip are read from the
        // asset on disk - the same files just packed into the bundle.
        // The bundle side still proves the reference survived: the
        // prefab's Animator reports a controller.
        RuntimeAnimatorController rac = animator != null
                ? animator.runtimeAnimatorController : null;
        AnimatorController ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);

        if (ctrl != null && ctrl.layers.Length > 0)
        {
            AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
            states   = sm.states.Length;
            defState = sm.defaultState != null ? sm.defaultState.name : null;

            foreach (ChildAnimatorState cs in sm.states)
                if (cs.state.name == "Spin")
                    clip = cs.state.motion as AnimationClip;
        }

        EditorCurveBinding[] bindings =
                clip != null ? AnimationUtility.GetCurveBindings(clip) : new EditorCurveBinding[0];

        // Sample the clip at a quarter turn by evaluating its own
        // curves, and prove each binding path resolves to a real bone
        // under the shield child: both together mean Play("Spin") will
        // turn the rings 90 degrees.
        bool  sampleOk = bindings.Length >= 2;
        float bkDeg    = 0f;
        float frDeg    = 0f;

        if (clip != null && bindings.Length >= 2)
        {
            foreach (EditorCurveBinding b in bindings)
            {
                if (!b.propertyName.EndsWith(".x"))
                    continue;

                AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
                float v = curve.Evaluate(SpinSeconds * 0.25f);

                if (b.path.EndsWith("spin_part01_bk")) bkDeg = v;
                if (b.path.EndsWith("spin_part01_fr")) frDeg = v;

                Transform bone = shieldChild != null
                        ? shieldChild.transform.Find(b.path) : null;
                if (bone == null)
                    sampleOk = false;
            }

            sampleOk = sampleOk &&
                       Mathf.Abs(Mathf.DeltaAngle(bkDeg, 90f * Mathf.Sign(BkSign))) < 3f &&
                       Mathf.Abs(Mathf.DeltaAngle(frDeg, 90f * Mathf.Sign(FrSign))) < 3f;
        }

        // The chainsaw: a looping AudioSource on the Sound child.
        Transform soundChild = shield.transform.Find(SoundChild);
        AudioSource source   = soundChild != null
                ? soundChild.GetComponent<AudioSource>() : null;
        bool soundOk = source != null && source.clip != null && source.loop;

        // The shell: the face material must carry the processed
        // ShieldFace albedo (game colors), not the raw pack texture.
        bool faceOk = false;
        foreach (Renderer r in shield.GetComponentsInChildren<Renderer>(true))
        {
            foreach (Material m in r.sharedMaterials)
            {
                if (m == null)
                    continue;

                Texture2D albedo = m.GetTexture("_BaseMap") as Texture2D;
                if (albedo != null && albedo.name == "ShieldFace")
                    faceOk = true;
            }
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
                  " animator=" + (animator != null) +
                  " ctrl=" + (rac != null) +
                  " states=" + states +
                  " default=" + defState +
                  " clip=" + (clip != null) +
                  " legacy=" + (clip != null && clip.legacy) +
                  " bindings=" + bindings.Length +
                  " sample=" + sampleOk +
                  " bk=" + bkDeg.ToString("F1") +
                  " fr=" + frDeg.ToString("F1") +
                  " sound=" + soundOk +
                  " face=" + faceOk +
                  " colliders=" + colliders +
                  " slots=" + slots +
                  " urp=" + urp +
                  " normals=" + normals);

        bundle.Unload(true);

        return animator != null && rac != null && clip != null && !clip.legacy &&
               defState == "Idle" && bindings.Length >= 2 && sampleOk &&
               soundOk && faceOk &&
               colliders == 0 && slots > 0 && urp == slots;
    }
}
