using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Builds bundles/domain: the Demon Domain set from the Demon Scarlet
// reference video - a red/black arena you teleport into, devil horns for
// your head and the Crucible blade for your left hand.
//
// The arena is authored from primitives so nothing but this script has to
// exist to rebuild it: black platform, red emissive rim, a spinning occult
// sigil (eye slits + rune ring), six obsidian pillars with red orbs, a
// pulsing red light and rising ember particles. The pulse and the spin are
// baked into Domain_FX.anim and wired through a one-state controller, so
// the prefab animates the moment Console instantiates it - no scripts in
// the bundle.
//
// The horns and the sword are the source packs copied under
// Assets/domain/source (GUID-clean); both are normalised at build time -
// scaled to life size and pivoted where the plugin places them (horns:
// base centre on your crown, sword: grip at your palm).
public static class BuildDomainBundle
{
    const string SrcRoot    = "Assets/domain/source";
    const string PackHorn   = SrcRoot + "/trevor-devil-horn";
    const string PackSword  = SrcRoot + "/crucible-blade-low-poly-from-doom-eternal";
    const string HornFbx    = PackHorn + "/source/low horn_OBJ.fbx";
    const string SwordFbx   = PackSword + "/source/cruciblebladelowpoly.fbx";

    const string PrefabDir  = "Assets/domain";
    const string MatsDir    = "Assets/domain/mats";
    const string ClipsDir   = "Assets/domain/clips";
    const string ArenaPath  = "Assets/domain/DomainArena.prefab";
    const string HornsPath  = "Assets/domain/DomainHorns.prefab";
    const string SwordPath  = "Assets/domain/DomainSword.prefab";
    const string CtrlPath   = "Assets/domain/Domain.controller";
    const string ClipPath   = "Assets/domain/clips/Domain_FX.anim";

    const string BundleName = "domain";
    const string OutDir     = "Assets/AssetBundleOutput";
    const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // Target sizes, metres. The plugin re-fits at runtime against your
    // actual head and palm; these only decide what ships in the bundle.
    const float HornWidth   = 0.36f;   // widest horizontal span
    const float SwordLength = 1.05f;   // blade end to pommel

    const float FxLength    = 12f;     // seconds; loops

    // ---------------------------------------------------------------
    // Entry
    // ---------------------------------------------------------------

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
                AssetDatabase.CreateFolder("Assets", "domain");
            if (AssetDatabase.IsValidFolder(MatsDir))
                AssetDatabase.DeleteAsset(MatsDir);
            AssetDatabase.CreateFolder(PrefabDir, "mats");
            if (AssetDatabase.IsValidFolder(ClipsDir))
                AssetDatabase.DeleteAsset(ClipsDir);
            AssetDatabase.CreateFolder(PrefabDir, "clips");

            DeleteIfExists(ArenaPath);
            DeleteIfExists(HornsPath);
            DeleteIfExists(SwordPath);
            DeleteIfExists(CtrlPath);

            // FX first: the arena prefab references the controller, the
            // controller references the clip.
            AnimationClip fx  = BuildFxClip();
            AnimatorController ctrl = BuildFxController(fx);

            GameObject arena = BuildArena(ctrl);
            if (arena == null) { Debug.LogError("DOMAIN: arena failed"); return false; }

            if (!BuildHorns()) { Debug.LogError("DOMAIN: horns failed"); return false; }
            if (!BuildSword()) { Debug.LogError("DOMAIN: sword failed"); return false; }

            AssetDatabase.SaveAssets();

            RenderPreviews(ArenaPath, HornsPath, SwordPath, fx);

            if (!Directory.Exists(OutDir))
                Directory.CreateDirectory(OutDir);

            AssetBundleBuild[] builds =
            {
                new AssetBundleBuild
                {
                    assetBundleName = BundleName,
                    assetNames = new[] { ArenaPath, HornsPath, SwordPath, CtrlPath, ClipPath },
                },
            };

            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                    OutDir, builds, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);

            string built = Path.Combine(OutDir, BundleName);
            if (manifest == null || !File.Exists(built))
            {
                Debug.LogError("DOMAIN: bundle build FAILED");
                return false;
            }

            Debug.Log("DOMAIN: bundle built size=" + new FileInfo(built).Length);
            return Verify(built);
        }
        catch (System.Exception ex)
        {
            Debug.LogError("DOMAIN FAILED: " + ex);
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

    static bool Has(string name, params string[] needles) =>
            needles.Any(n => name.IndexOf(n, System.StringComparison.OrdinalIgnoreCase) >= 0);

    static void ConfigureImporter()
    {
        // Static props: no rig, no avatar.
        foreach (string fbx in new[] { HornFbx, SwordFbx })
        {
            if (AssetImporter.GetAtPath(fbx) is ModelImporter mi &&
                mi.animationType != ModelImporterAnimationType.None)
            {
                mi.animationType = ModelImporterAnimationType.None;
                mi.SaveAndReimport();
            }
        }

        // The crucible pack ships ~40 maps at 2048; uncrunched that would
        // push the bundle past what the menu should have to download.
        // Albedo/emissive keep 1024 (the blade is read up close), the
        // data maps drop to 512, everything crunches. Normal maps become
        // true normal-map imports so lighting on the blade is not wrecked.
        foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { SrcRoot }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);

            if (AssetImporter.GetAtPath(path) is not TextureImporter ti)
                continue;

            string n = Path.GetFileName(path);
            bool albedo = Has(n, "Base_color", "Emissive");
            bool normal = Has(n, "Normal");
            bool data   = Has(n, "Roughness", "Metallic", "Mixed_AO", "Opacity");

            TextureImporterType type = normal ? TextureImporterType.NormalMap
                                              : TextureImporterType.Default;
            int maxSize = albedo && !normal ? 1024 : 512;
            bool srgb   = albedo && !normal;

            bool changed = false;

            if (ti.textureType != type)         { ti.textureType = type;               changed = true; }
            if (ti.maxTextureSize != maxSize)   { ti.maxTextureSize = maxSize;         changed = true; }
            if (ti.sRGBTexture != srgb)         { ti.sRGBTexture = srgb;               changed = true; }
            if (ti.textureCompression != TextureImporterCompression.Compressed)
            { ti.textureCompression = TextureImporterCompression.Compressed;             changed = true; }
            if (!ti.crunchedCompression)        { ti.crunchedCompression = true;        changed = true; }

            if (changed)
                ti.SaveAndReimport();
        }
    }

    // ---------------------------------------------------------------
    // Materials
    // ---------------------------------------------------------------

    static Shader UrpLit()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh != null)
            return sh;

        Material probe = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/wendigo-animation/Materials/Wendigo_TheOne_Albedo.tga.mat");
        return probe != null ? probe.shader : null;
    }

    static Material MakeLit(string name, Color baseColor, float smoothness,
                            bool emissive, Color emission)
    {
        Shader sh = UrpLit();
        if (sh == null)
            return null;

        Material m = new Material(sh);
        m.name        = name;
        m.color       = baseColor;
        m.SetFloat("_Smoothness", smoothness);

        if (emissive)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }

        string path = MatsDir + "/" + name + ".mat";
        AssetDatabase.CreateAsset(m, path);
        Debug.Log("DOMAIN material: " + path + " shader=" + sh.name);
        return AssetDatabase.LoadAssetAtPath<Material>(path);
    }

    // The source packs ship their own URP Lit materials next to the FBX;
    // the FBX may also carry in-prefab materials from the material
    // description import. Where a slot name matches a shipped material,
    // force the shipped one - its texture links are GUID-wired, so the
    // look cannot drift with importer heuristics.
    static void ApplyTemplateMaterials(GameObject go, string packRoot)
    {
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            bool changed = false;

            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null)
                    continue;

                string n = mats[i].name.Replace(" (Instance)", "");
                Material ext = AssetDatabase.LoadAssetAtPath<Material>(
                        packRoot + "/Materials/" + n + ".mat");

                if (ext != null && ext != mats[i])
                {
                    mats[i] = ext;
                    changed = true;
                }
                else
                {
                    Debug.Log("DOMAIN slot kept imported: " + n +
                              " shader=" + (mats[i].shader != null ? mats[i].shader.name : "none"));
                }
            }

            if (changed)
                r.sharedMaterials = mats;
        }
    }

    // The crucible FBX carries its materials in-prefab from the material
    // description import, but the OBJ it was converted from never embedded
    // texture paths - so every slot arrives flat white. Wire each slot to
    // the pack's own maps by name (Blade -> Blade_Base_color.png, ...),
    // into standalone .mat assets so the look survives any reimport.
    // Slots whose map set carries an emissive (blade, edges, slayer mark)
    // glow, which is the whole point of the Crucible.
    static void WirePackTextures(GameObject go, string packRoot)
    {
        string texDir = packRoot + "/textures";
        Dictionary<string, Material> made = new Dictionary<string, Material>();

        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            bool changed = false;

            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null)
                    continue;

                string slot = mats[i].name.Replace(" (Instance)", "");
                string key  = "Domain_" + slot;

                if (!made.TryGetValue(key, out Material m))
                {
                    m = new Material(mats[i]);
                    m.name = key;

                    string prefix = TexturePrefix(texDir, slot);

                    if (prefix != null)
                    {
                        Texture2D albedo = LoadTex(texDir, prefix + "_Base_color.png");
                        if (albedo != null)
                        {
                            m.SetTexture("_BaseMap", albedo);
                            m.SetTexture("_MainTex", albedo);
                        }

                        Texture2D normal = LoadTex(texDir, prefix + "_Normal_OpenGL.png");
                        if (normal != null)
                        {
                            m.SetTexture("_BumpMap", normal);
                            m.SetFloat("_BumpScale", 1f);
                            m.EnableKeyword("_NORMALMAP");
                        }

                        Texture2D emissive = LoadTex(texDir, prefix + "_Emissive.png");
                        if (emissive != null)
                        {
                            m.SetTexture("_EmissionMap", emissive);
                            m.SetColor("_EmissionColor", Color.white * 2f);
                            m.EnableKeyword("_EMISSION");
                            m.globalIlluminationFlags =
                                    MaterialGlobalIlluminationFlags.RealtimeEmissive;
                        }
                    }
                    else
                    {
                        Debug.Log("DOMAIN: no texture set for slot " + slot);
                    }

                    AssetDatabase.CreateAsset(m, MatsDir + "/" + key + ".mat");
                    made[key] = m;
                    Debug.Log("DOMAIN sword mat: " + key + " prefix=" + prefix);
                }

                if (m != mats[i])
                {
                    mats[i] = m;
                    changed = true;
                }
            }

            if (changed)
                r.sharedMaterials = mats;
        }
    }

    static string TexturePrefix(string texDir, string slot)
    {
        if (File.Exists(Path.Combine(texDir, slot + "_Base_color.png")))
            return slot;

        // The pommel ball has no map of its own; on the model it is gold.
        if (slot == "Ball")
            return "Gold";

        return null;
    }

    static Texture2D LoadTex(string dir, string file)
    {
        string path = Path.Combine(dir, file).Replace('\\', '/');
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static void StripColliders(GameObject go)
    {
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(c);
    }

    // ---------------------------------------------------------------
    // FX clip + controller
    // ---------------------------------------------------------------

    static AnimationClip BuildFxClip()
    {
        AnimationClip clip = new AnimationClip { frameRate = 60f };

        const int spinKeys = 16;              // 0.75 s apart over 12 s
        const float step   = FxLength / spinKeys;

        // Sigil spin: a full turn over the clip, quaternion y/w written
        // with analytic tangents so the Hermite segments track the sine.
        // First key is identity, last is (y=0, w=-1) - the same rotation,
        // so the loop seam has no pop.
        float rate = Mathf.PI / FxLength;
        Keyframe[] ys = new Keyframe[spinKeys + 1];
        Keyframe[] ws = new Keyframe[spinKeys + 1];

        for (int i = 0; i <= spinKeys; i++)
        {
            float t   = i * step;
            float ph  = Mathf.PI * t / FxLength;
            float y   = Mathf.Sin(ph);
            float dy  = rate * Mathf.Cos(ph);
            float w   = Mathf.Cos(ph);
            float dw  = -rate * Mathf.Sin(ph);

            ys[i] = new Keyframe(t, y, dy, dy);
            ws[i] = new Keyframe(t, w, dw, dw);
        }

        clip.SetCurve("Sigil", typeof(Transform), "m_LocalRotation.y", new AnimationCurve(ys));
        clip.SetCurve("Sigil", typeof(Transform), "m_LocalRotation.w", new AnimationCurve(ws));

        // Light pulse: 16 -> 25 -> 16 every 2.4 s, five full cycles per
        // loop so the seam lands back on the starting value.
        const int pulseKeys = 40;             // 0.3 s apart over 12 s
        float omega = 2f * Mathf.PI / 2.4f;
        Keyframe[] ks = new Keyframe[pulseKeys + 1];

        for (int i = 0; i <= pulseKeys; i++)
        {
            float t  = i * (FxLength / pulseKeys);
            float v  = 16f + 4.5f * (1f - Mathf.Cos(omega * t));
            float dv = 4.5f * omega * Mathf.Sin(omega * t);

            ks[i] = new Keyframe(t, v, dv, dv);
        }

        clip.SetCurve("GlowLight", typeof(Light), "m_Intensity", new AnimationCurve(ks));

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        clip.wrapMode = WrapMode.Loop;

        AssetDatabase.CreateAsset(clip, ClipPath);
        Debug.Log("DOMAIN clip: " + ClipPath + " len=" + clip.length);
        return clip;
    }

    static AnimatorController BuildFxController(AnimationClip clip)
    {
        AnimatorController ctrl = AnimatorController.CreateAnimatorControllerAtPath(CtrlPath);
        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

        AnimatorState state = sm.AddState("FX");
        state.motion = clip;
        sm.defaultState = state;

        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();
        Debug.Log("DOMAIN controller: FX (loop)");
        return ctrl;
    }

    // ---------------------------------------------------------------
    // Arena
    // ---------------------------------------------------------------

    static GameObject Prim(PrimitiveType type, Transform parent, string name,
                           Material mat, Vector3 pos, Vector3 scale)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale    = scale;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    static GameObject BuildArena(AnimatorController ctrl)
    {
        Material black   = MakeLit("DomainBlack",   new Color(0.015f, 0.015f, 0.018f), 0.15f, false, Color.black);
        Material redGlow = MakeLit("DomainRedGlow", new Color(0.02f, 0.004f, 0.004f),  0.35f, true,  new Color(9f, 0.22f, 0.09f));

        if (black == null || redGlow == null)
        {
            Debug.LogError("DOMAIN: URP Lit shader missing");
            return null;
        }

        GameObject root = new GameObject("DomainArena");

        // Platform: black floor with a red channel glowing all round its
        // edge (the red disc sits just under the floor top, so only the
        // ring outside the floor's radius shows).
        Prim(PrimitiveType.Cylinder, root.transform, "Floor", black,
             new Vector3(0f, -0.08f, 0f), new Vector3(9f, 0.08f, 9f));
        Prim(PrimitiveType.Cylinder, root.transform, "RimUnder", redGlow,
             new Vector3(0f, -0.07f, 0f), new Vector3(9.44f, 0.06f, 9.44f));

        // Occult circle near the rim: red disc, black disc on top leaves a
        // glowing 15 cm ring line.
        Prim(PrimitiveType.Cylinder, root.transform, "CircleRed", redGlow,
             new Vector3(0f, 0.003f, 0f), new Vector3(8.7f, 0.003f, 8.7f));
        Prim(PrimitiveType.Cylinder, root.transform, "CircleBlack", black,
             new Vector3(0f, 0.007f, 0f), new Vector3(8.4f, 0.003f, 8.4f));

        // The sigil: an eye like the face in the video - red disc, black
        // disc, three red slits - plus eight rune bars. It is the only
        // floor element that spins, so the animation reads.
        GameObject sigil = new GameObject("Sigil");
        sigil.transform.SetParent(root.transform, false);
        sigil.transform.localPosition = new Vector3(0f, 0.012f, 0f);

        Prim(PrimitiveType.Cylinder, sigil.transform, "EyeRed", redGlow,
             Vector3.zero, new Vector3(2.2f, 0.004f, 2.2f));
        Prim(PrimitiveType.Cylinder, sigil.transform, "EyeBlack", black,
             new Vector3(0f, 0.005f, 0f), new Vector3(1.9f, 0.004f, 1.9f));

        Prim(PrimitiveType.Cube, sigil.transform, "SlitMid", redGlow,
             new Vector3(0f, 0.01f, 0f), new Vector3(0.14f, 0.008f, 1.5f));
        Prim(PrimitiveType.Cube, sigil.transform, "SlitL", redGlow,
             new Vector3(-0.42f, 0.01f, 0.1f), new Vector3(0.12f, 0.008f, 1.15f));
        Prim(PrimitiveType.Cube, sigil.transform, "SlitR", redGlow,
             new Vector3(0.42f, 0.01f, 0.1f), new Vector3(0.12f, 0.008f, 1.15f));

        for (int i = 0; i < 8; i++)
        {
            float a   = i * Mathf.PI * 2f / 8f;
            Vector3 p = new Vector3(Mathf.Sin(a) * 2.9f, 0f, Mathf.Cos(a) * 2.9f);

            GameObject rune = Prim(PrimitiveType.Cube, sigil.transform, "Rune" + i, redGlow,
                                   p, new Vector3(0.09f, 0.01f, 0.34f));
            rune.transform.localRotation = Quaternion.Euler(0f, a * Mathf.Rad2Deg, 0f);
        }

        // Six obsidian pillars with red orbs.
        for (int i = 0; i < 6; i++)
        {
            float a   = i * Mathf.PI * 2f / 6f;
            Vector3 p = new Vector3(Mathf.Sin(a) * 4.15f, 0f, Mathf.Cos(a) * 4.15f);

            Prim(PrimitiveType.Cube, root.transform, "Pillar" + i, black,
                 p + new Vector3(0f, 1.25f, 0f), new Vector3(0.34f, 2.5f, 0.34f));
            Prim(PrimitiveType.Sphere, root.transform, "Orb" + i, redGlow,
                 p + new Vector3(0f, 2.66f, 0f), Vector3.one * 0.26f);
        }

        // The pulsing red heart of the room (animated by Domain_FX).
        GameObject lightGo = new GameObject("GlowLight");
        lightGo.transform.SetParent(root.transform, false);
        lightGo.transform.localPosition = new Vector3(0f, 2.6f, 0f);

        Light light = lightGo.AddComponent<Light>();
        light.type            = LightType.Point;
        light.color           = new Color(1f, 0.14f, 0.07f);
        light.intensity       = 16f;
        light.range           = 24f;
        light.shadows         = LightShadows.None;

        // Rising embers.
        GameObject embers = new GameObject("Embers");
        embers.transform.SetParent(root.transform, false);
        embers.transform.localPosition = new Vector3(0f, 0.1f, 0f);

        ParticleSystem ps = embers.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = ps.main;
        main.loop             = true;
        main.playOnAwake      = true;
        main.startLifetime    = new ParticleSystem.MinMaxCurve(3f, 5.5f);
        main.startSpeed       = new ParticleSystem.MinMaxCurve(0.5f, 1.3f);
        main.startSize        = new ParticleSystem.MinMaxCurve(0.03f, 0.1f);
        main.startColor       = new Color(1f, 0.2f, 0.1f, 0.85f);
        main.gravityModifier  = 0.12f;
        main.simulationSpace  = ParticleSystemSimulationSpace.World;
        main.maxParticles     = 260;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 30f;

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType     = ParticleSystemShapeType.Circle;
        shape.radius        = 4.1f;
        shape.radiusThickness = 1f;

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;

        Gradient grad = new Gradient();
        grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.4f, 0.18f), 0f),
                    new GradientColorKey(new Color(1f, 0.12f, 0.05f), 0.5f),
                    new GradientColorKey(new Color(0.55f, 0.03f, 0.02f), 1f),
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(1f, 0.12f),
                    new GradientAlphaKey(1f, 0.55f),
                    new GradientAlphaKey(0f, 1f),
                });
        col.color = new ParticleSystem.MinMaxGradient(grad);

        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.35f));

        ParticleSystemRenderer psr = embers.GetComponent<ParticleSystemRenderer>();
        psr.material = EmberMaterial();

        // The controller drives the pulse and the spin.
        Animator anim = root.AddComponent<Animator>();
        anim.runtimeAnimatorController = ctrl;
        anim.applyRootMotion   = false;
        anim.cullingMode       = AnimatorCullingMode.AlwaysAnimate;

        StripColliders(root);

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, ArenaPath);
        Object.DestroyImmediate(root);

        if (saved == null)
        {
            Debug.LogError("DOMAIN: arena prefab save failed");
            return null;
        }

        Debug.Log("DOMAIN arena saved: " + ArenaPath);
        return saved;
    }

    static Material EmberMaterial()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null)
            sh = Shader.Find("Universal Render Pipeline/Unlit");

        if (sh == null)
        {
            Debug.LogError("DOMAIN: particle shader missing");
            return null;
        }

        // Soft radial sprite - without a texture each particle renders as
        // a hard square.
        const int res = 64;
        Texture2D tex = new Texture2D(res, res, TextureFormat.RGBA32, false);
        Color[] px = new Color[res * res];

        for (int y = 0; y < res; y++)
        {
            for (int x = 0; x < res; x++)
            {
                float dx = (x + 0.5f) / res - 0.5f;
                float dy = (y + 0.5f) / res - 0.5f;
                float d  = Mathf.Sqrt(dx * dx + dy * dy) * 2f;
                float a  = Mathf.Clamp01(1f - d);
                a = a * a * (3f - 2f * a);
                px[y * res + x] = new Color(1f, 1f, 1f, a);
            }
        }

        tex.SetPixels(px);
        tex.Apply();
        tex.name = "EmberSprite";
        AssetDatabase.CreateAsset(tex, MatsDir + "/EmberSprite.asset");

        Material m = new Material(sh);
        m.name = "DomainEmber";
        m.SetTexture("_BaseMap", tex);
        m.SetTexture("_MainTex", tex);
        m.SetColor("_BaseColor", Color.white);
        m.SetColor("_Color", Color.white);

        // Transparent setup, the way the URP shader's own toggle writes it.
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_ZWrite", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.renderQueue = 3000;

        AssetDatabase.CreateAsset(m, MatsDir + "/DomainEmber.mat");
        Debug.Log("DOMAIN ember material: shader=" + sh.name);
        return AssetDatabase.LoadAssetAtPath<Material>(MatsDir + "/DomainEmber.mat");
    }

    // ---------------------------------------------------------------
    // Horns / sword
    // ---------------------------------------------------------------

    static GameObject InstantiateUnpacked(string fbxPath)
    {
        GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (fbx == null)
        {
            Debug.LogError("DOMAIN: FBX missing at " + fbxPath);
            return null;
        }

        // Object.Instantiate does not yield a connected prefab instance in
        // Unity 6; InstantiatePrefab does, and it must be unpacked or the
        // saved prefab stays a variant of the FBX.
        GameObject inst = PrefabUtility.InstantiatePrefab(fbx) as GameObject;
        if (inst == null)
            inst = Object.Instantiate(fbx);

        if (PrefabUtility.IsPartOfPrefabInstance(inst))
            PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely,
                                               InteractionMode.AutomatedAction);

        return inst;
    }

    // Wraps the transformed model under an identity root and drops the
    // wanted pivot point (world) onto the wrapper's origin, so the saved
    // prefab's root transform stays clean.
    static GameObject WrapPivot(GameObject inst, string name, Vector3 pivot)
    {
        GameObject wrapper = new GameObject(name);
        inst.transform.SetParent(wrapper.transform, true);
        inst.transform.position -= pivot;
        StripColliders(wrapper);
        return wrapper;
    }

    static bool BuildHorns()
    {
        GameObject inst = InstantiateUnpacked(HornFbx);
        if (inst == null)
            return false;

        inst.name = "DomainHorns";
        StripColliders(inst);

        Bounds b = Measure(inst);
        float horiz = Mathf.Max(b.size.x, b.size.z);

        if (horiz < 1e-5f)
        {
            Debug.LogError("DOMAIN: horns have no width");
            Object.DestroyImmediate(inst);
            return false;
        }

        inst.transform.localScale = inst.transform.localScale * (HornWidth / horiz);

        b = Measure(inst);
        Vector3 pivot = new Vector3(b.center.x, b.min.y, b.center.z);

        GameObject wrapper = WrapPivot(inst, "DomainHorns", pivot);
        ApplyTemplateMaterials(wrapper, PackHorn);

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(wrapper, HornsPath);
        Object.DestroyImmediate(wrapper);

        if (saved == null)
        {
            Debug.LogError("DOMAIN: horns prefab save failed");
            return false;
        }

        Bounds sb = Measure(saved);
        Debug.Log("DOMAIN horns: size=" + sb.size.ToString("F3"));
        return true;
    }

    // Which way along the longest axis the blade points: the blade is the
    // submesh carrying the emissive/base material, so its vertex centroid
    // sits on the business end.
    static int FindBladeSign(GameObject inst, Bounds b)
    {
        Vector3 size = b.size;
        Vector3 axis;

        if (size.y >= size.x && size.y >= size.z) axis = Vector3.up;
        else if (size.x >= size.z)                 axis = Vector3.right;
        else                                       axis = Vector3.forward;

        try
        {
            foreach (MeshRenderer r in inst.GetComponentsInChildren<MeshRenderer>(true))
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null)
                    continue;

                Mesh mesh = mf.sharedMesh;
                Material[] mats = r.sharedMaterials;
                int sub = -1;

                for (int i = 0; i < mats.Length && i < mesh.subMeshCount; i++)
                {
                    if (mats[i] != null &&
                        Has(mats[i].name, "emissive", "blade"))
                    {
                        sub = i;
                        break;
                    }
                }

                if (sub < 0)
                    continue;

                int[] idx  = mesh.GetIndices(sub);
                Vector3[] v = mesh.vertices;

                if (idx.Length == 0)
                    continue;

                Vector3 sum = Vector3.zero;
                foreach (int k in idx)
                    sum += v[k];

                Vector3 centroid = mf.transform.TransformPoint(sum / idx.Length);
                float d = Vector3.Dot(centroid - b.center, axis);

                Debug.Log("DOMAIN sword: blade submesh '" + mats[sub].name +
                          "' along " + axis + " sign=" + (d >= 0f ? "+1" : "-1"));
                return d >= 0f ? 1 : -1;
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("DOMAIN sword: blade detect fell back (" + ex.Message + ")");
        }

        return 1;
    }

    static bool BuildSword()
    {
        GameObject inst = InstantiateUnpacked(SwordFbx);
        if (inst == null)
            return false;

        inst.name = "DomainSword";
        StripColliders(inst);

        Bounds b = Measure(inst);
        Vector3 size = b.size;

        int  axis = size.y >= size.x && size.y >= size.z ? 1
                  : size.x >= size.z ? 0
                  : 2;
        int sign = FindBladeSign(inst, b);

        // Stand the blade up: longest axis -> local +Y, blade end up.
        Quaternion fix;
        if (axis == 1)      fix = sign > 0 ? Quaternion.identity : Quaternion.Euler(180f, 0f, 0f);
        else if (axis == 0) fix = sign > 0 ? Quaternion.Euler(0f, 0f, 90f)
                                           : Quaternion.Euler(0f, 0f, -90f);
        else                fix = sign > 0 ? Quaternion.Euler(-90f, 0f, 0f)
                                           : Quaternion.Euler(90f, 0f, 0f);

        inst.transform.rotation = fix * inst.transform.rotation;

        b = Measure(inst);
        float length = b.size.y;

        if (length < 1e-5f)
        {
            Debug.LogError("DOMAIN: sword has no length");
            Object.DestroyImmediate(inst);
            return false;
        }

        inst.transform.localScale = inst.transform.localScale * (SwordLength / length);

        b = Measure(inst);
        // Grip: a little above the pommel, where a fist lands on a
        // greatsword handle.
        Vector3 pivot = new Vector3(b.center.x, b.min.y + b.size.y * 0.11f, b.center.z);

        GameObject wrapper = WrapPivot(inst, "DomainSword", pivot);
        WirePackTextures(wrapper, PackSword);

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(wrapper, SwordPath);
        Object.DestroyImmediate(wrapper);

        if (saved == null)
        {
            Debug.LogError("DOMAIN: sword prefab save failed");
            return false;
        }

        Bounds sb = Measure(saved);
        Debug.Log("DOMAIN sword: size=" + sb.size.ToString("F3"));
        return true;
    }

    // ---------------------------------------------------------------
    // Previews
    // ---------------------------------------------------------------

    static Bounds Measure(GameObject go)
    {
        Renderer[] rs = go.GetComponentsInChildren<Renderer>(true);
        if (rs.Length == 0)
            return new Bounds(go.transform.position, Vector3.one);

        Bounds b = rs[0].bounds;
        for (int i = 1; i < rs.Length; i++)
            b.Encapsulate(rs[i].bounds);
        return b;
    }

    static void RenderPreviews(string arenaPath, string hornsPath, string swordPath,
                               AnimationClip fx)
    {
        GameObject camGo   = new GameObject("DomainPreviewCam");
        GameObject lightGo = new GameObject("DomainPreviewLight");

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

        RenderTexture rt = new RenderTexture(640, 640, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new Texture2D(640, 640, TextureFormat.RGBA32, false);
        cam.targetTexture = rt;

        // Arena: dark room, its own red light, particles simulated a few
        // seconds in, the FX clip sampled mid-pulse.
        GameObject arena = AssetDatabase.LoadAssetAtPath<GameObject>(arenaPath);
        if (arena != null)
        {
            GameObject inst = Object.Instantiate(arena);
            ParticleSystem ps = inst.GetComponentInChildren<ParticleSystem>(true);
            if (ps != null)
                ps.Simulate(4f, true, true);

            if (fx != null)
                fx.SampleAnimation(inst, 6f);

            RenderSettings.ambientLight = new Color(0.16f, 0.15f, 0.17f);
            sun.intensity = 0.35f;
            cam.backgroundColor = new Color(0.03f, 0.01f, 0.01f);

            Shoot(cam, rt, tex, "domain_arena_front",
                  new Vector3(0f, 3.4f, 13f), new Vector3(0f, 1.4f, 0f));
            Shoot(cam, rt, tex, "domain_arena_top",
                  new Vector3(0f, 15f, 0.01f), Vector3.zero);

            Object.DestroyImmediate(inst);
        }

        // Horns and sword on the neutral backdrop, lit like merchandise.
        RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.50f);
        sun.intensity = 1.35f;
        cam.backgroundColor = new Color(0.30f, 0.33f, 0.40f);

        PreviewItem(cam, rt, tex, hornsPath, "domain_horns", 1.4f);
        PreviewItem(cam, rt, tex, swordPath, "domain_sword", 2.4f);

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("DOMAIN previews written to " + PreviewDir);
    }

    static void PreviewItem(Camera cam, RenderTexture rt, Texture2D tex,
                            string prefabPath, string label, float dist)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
            return;

        GameObject inst = Object.Instantiate(prefab);
        Bounds b = Measure(inst);
        Vector3 mid = b.center;

        Shoot(cam, rt, tex, label + "_front", mid + Vector3.forward * dist, mid);
        Shoot(cam, rt, tex, label + "_side",   mid + Vector3.right * dist,  mid);

        Object.DestroyImmediate(inst);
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
        tex.ReadPixels(new Rect(0, 0, 640, 640), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;

        File.WriteAllBytes(Path.Combine(PreviewDir, label + ".png"), tex.EncodeToPNG());
        Debug.Log("DOMAIN shot: " + label + ".png");
    }

    // ---------------------------------------------------------------
    // Verify
    // ---------------------------------------------------------------

    static bool Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        if (bundle == null)
        {
            Debug.LogError("DOMAINVERIFY: could not load bundle");
            return false;
        }

        foreach (string n in bundle.GetAllAssetNames())
            Debug.Log("DOMAINVERIFY asset: " + n);

        GameObject arena = bundle.LoadAsset<GameObject>("DomainArena");
        GameObject horns = bundle.LoadAsset<GameObject>("DomainHorns");
        GameObject sword = bundle.LoadAsset<GameObject>("DomainSword");

        Animator anim = arena != null ? arena.GetComponent<Animator>() : null;
        RuntimeAnimatorController rac = anim != null ? anim.runtimeAnimatorController : null;

        // Bundle-loaded controllers do not cast to the editor type, so the
        // state machine is read from the asset on disk - the same file
        // just packed into the bundle.
        int states = 0;
        string defaultState = "?";
        bool loop = false;

        AnimatorController ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac != null && ac.layers.Length > 0)
        {
            AnimatorStateMachine sm = ac.layers[0].stateMachine;
            states = sm.states.Length;
            defaultState = sm.defaultState != null ? sm.defaultState.name : "?";
        }

        AnimationClip fx = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
        if (fx != null)
        {
            AnimationClipSettings s = AnimationUtility.GetAnimationClipSettings(fx);
            loop = s.loopTime;
        }

        bool fxInBundle = bundle.LoadAsset<AnimationClip>("Domain_FX") != null;

        Renderer hornR = horns != null ? horns.GetComponentInChildren<Renderer>(true) : null;
        Renderer swordR = sword != null ? sword.GetComponentInChildren<Renderer>(true) : null;

        // The sword is a hierarchy of part renderers, so the size has to
        // come from the encapsulated bounds - one renderer only measures
        // its own piece.
        Bounds hornB = horns != null ? Measure(horns) : new Bounds();
        Bounds swordB = sword != null ? Measure(sword) : new Bounds();

        float hornW = hornR != null ? Mathf.Max(hornB.size.x, hornB.size.z) : 0f;
        float swordL = swordR != null ? swordB.size.y : 0f;

        bool lit = true;
        int colliders = 0;
        int renderers = 0;

        foreach (GameObject go in new[] { arena, horns, sword })
        {
            if (go == null)
                continue;

            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                renderers++;
                string shader = r.sharedMaterial != null && r.sharedMaterial.shader != null
                                    ? r.sharedMaterial.shader.name : "none";

                if (r is ParticleSystemRenderer)
                {
                    if (!shader.Contains("Particle") && !shader.Contains("Unlit"))
                        lit = false;
                }
                else if (!shader.Contains("Lit"))
                {
                    lit = false;
                    Debug.Log("DOMAINVERIFY non-URP shader: " + shader);
                }
            }

            colliders += go.GetComponentsInChildren<Collider>(true).Length;
        }

        Debug.Log("DOMAINVERIFY: arena=" + (arena != null) +
                  " horns=" + (horns != null) +
                  " sword=" + (sword != null) +
                  " animator=" + (anim != null) +
                  " ctrl=" + (rac != null) +
                  " states=" + states +
                  " default=" + defaultState +
                  " loop=" + loop +
                  " fxInBundle=" + fxInBundle +
                  " hornW=" + hornW.ToString("F3") +
                  " swordL=" + swordL.ToString("F3") +
                  " renderers=" + renderers +
                  " colliders=" + colliders +
                  " urp=" + lit +
                  " size=" + new FileInfo(bundlePath).Length);

        bundle.Unload(true);

        return arena != null && horns != null && sword != null &&
               anim != null && rac != null && states == 1 && defaultState == "FX" &&
               loop && fxInBundle &&
               hornR != null && hornW > 0.15f && hornW < 0.9f &&
               swordR != null && swordL > 0.6f && swordL < 2f &&
               colliders == 0 && lit;
    }
}
