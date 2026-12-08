using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Builds bundles/doomhell: the DOOM - The Dark Ages hell fighting pit.
// A basalt arena island with a glowing lava channel cut around it, a
// gothic portal gate flanked by skull totems, six pillars carrying
// burning braziers, spikes clawing out of the lava, rune sigil spinning
// in the middle and ember particles climbing off the stone - the set
// the plugin drops ahead of you to fight wendigo demons in.
//
// The whole arena is authored from primitives plus one bronze albedo
// from the Atlan pack, so nothing but this script has to exist to
// rebuild it. The sigil spin, the two light flickers and the portal
// breathe are baked into DoomHell_FX.anim and wired through a
// one-state controller, so the prefab animates the moment Console
// instantiates it - no scripts in the bundle.
public static class BuildDoomHellBundle
{
    const string PrefabDir  = "Assets/doomhell";
    const string MatsDir    = "Assets/doomhell/mats";
    const string ClipsDir   = "Assets/doomhell/clips";
    const string ArenaPath  = "Assets/doomhell/DoomHellArena.prefab";
    const string CtrlPath   = "Assets/doomhell/DoomHell.controller";
    const string ClipPath   = "Assets/doomhell/clips/DoomHell_FX.anim";

    const string BundleName = "doomhell";
    const string OutDir     = "Assets/AssetBundleOutput";
    const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // One bronze albedo, crunched, for every trim band: pillars, gate
    // and lintel get the Dark Ages metalwork read for one texture's
    // worth of download.
    const string BronzeAlbedo =
            "Assets/atlan-doom-the-dark-ages-rigged/textures/painted_metal_a.png";

    const float FxLength = 12f;     // seconds; loops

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
            ConfigureBronzeTexture();

            if (!AssetDatabase.IsValidFolder(PrefabDir))
                AssetDatabase.CreateFolder("Assets", "doomhell");
            if (AssetDatabase.IsValidFolder(MatsDir))
                AssetDatabase.DeleteAsset(MatsDir);
            AssetDatabase.CreateFolder(PrefabDir, "mats");
            if (AssetDatabase.IsValidFolder(ClipsDir))
                AssetDatabase.DeleteAsset(ClipsDir);
            AssetDatabase.CreateFolder(PrefabDir, "clips");

            DeleteIfExists(ArenaPath);
            DeleteIfExists(CtrlPath);

            // FX first: the arena prefab references the controller, the
            // controller references the clip.
            AnimationClip fx     = BuildFxClip();
            AnimatorController ctrl = BuildFxController(fx);

            GameObject arena = BuildArena(ctrl);
            if (arena == null) { Debug.LogError("HELL: arena failed"); return false; }

            AssetDatabase.SaveAssets();

            RenderPreviews(fx);

            if (!Directory.Exists(OutDir))
                Directory.CreateDirectory(OutDir);

            AssetBundleBuild[] builds =
            {
                new AssetBundleBuild
                {
                    assetBundleName = BundleName,
                    assetNames = new[] { ArenaPath, CtrlPath, ClipPath },
                },
            };

            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                    OutDir, builds, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);

            string built = Path.Combine(OutDir, BundleName);
            if (manifest == null || !File.Exists(built))
            {
                Debug.LogError("HELL: bundle build FAILED");
                return false;
            }

            Debug.Log("HELL: bundle built size=" + new FileInfo(built).Length);
            return Verify(built);
        }
        catch (System.Exception ex)
        {
            Debug.LogError("HELL FAILED: " + ex);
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

    static void ConfigureBronzeTexture()
    {
        if (AssetImporter.GetAtPath(BronzeAlbedo) is not TextureImporter ti)
        {
            Debug.LogError("HELL: bronze albedo missing at " + BronzeAlbedo);
            return;
        }

        bool changed = false;

        if (ti.maxTextureSize != 512)           { ti.maxTextureSize = 512;            changed = true; }
        if (!ti.sRGBTexture)                    { ti.sRGBTexture = true;              changed = true; }
        if (ti.textureCompression != TextureImporterCompression.Compressed)
        { ti.textureCompression = TextureImporterCompression.Compressed; changed = true; }
        if (!ti.crunchedCompression)            { ti.crunchedCompression = true;      changed = true; }

        if (changed)
            ti.SaveAndReimport();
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
        Debug.Log("HELL material: " + path);
        return AssetDatabase.LoadAssetAtPath<Material>(path);
    }

    // Bronze trim: the shipped albedo tinted bronze, metallic so the
    // brazier light rolls across the bands.
    static Material MakeBronze(string name)
    {
        Shader sh = UrpLit();
        Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(BronzeAlbedo);

        if (sh == null || albedo == null)
        {
            Debug.LogError("HELL: bronze material prerequisites missing");
            return null;
        }

        Material m = new Material(sh);
        m.name                 = name;
        m.SetTexture("_BaseMap", albedo);
        m.SetTexture("_MainTex", albedo);
        m.color                = new Color(0.62f, 0.42f, 0.22f);
        m.SetFloat("_Metallic", 0.75f);
        m.SetFloat("_Smoothness", 0.6f);

        string path = MatsDir + "/" + name + ".mat";
        AssetDatabase.CreateAsset(m, path);
        Debug.Log("HELL material: " + path + " (bronze)");
        return AssetDatabase.LoadAssetAtPath<Material>(path);
    }

    // ---------------------------------------------------------------
    // FX clip + controller
    // ---------------------------------------------------------------

    // One sampled sine bank: base + sum of amp*sin(2*pi*cyc*t/len +
    // phase), keys spaced dt apart with analytic tangents so the
    // Hermite segments track the curve. Every cycle count is a whole
    // number of turns over len, so the last key lands on the first and
    // the loop seam does not pop.
    static AnimationCurve HarmonicCurve(float baseValue, float[] cycles, float[] amps,
                                        float[] phases, float len, float dt)
    {
        int n = Mathf.Max(8, Mathf.RoundToInt(len / dt));
        Keyframe[] ks = new Keyframe[n + 1];

        for (int i = 0; i <= n; i++)
        {
            float t  = i * len / n;
            float v  = baseValue;
            float dv = 0f;

            for (int c = 0; c < cycles.Length; c++)
            {
                float w  = 2f * Mathf.PI * cycles[c] / len;
                float ph = w * t + phases[c];

                v  += amps[c] * Mathf.Sin(ph);
                dv += amps[c] * w * Mathf.Cos(ph);
            }

            ks[i] = new Keyframe(t, v, dv, dv);
        }

        return new AnimationCurve(ks);
    }

    static AnimationClip BuildFxClip()
    {
        AnimationClip clip = new AnimationClip { frameRate = 60f };

        // Sigil spin: a full turn over the clip, quaternion y/w written
        // with analytic tangents so the Hermite segments track the sine.
        // First key is identity, last is (y=0, w=-1) - the same
        // rotation, so the loop seam has no pop.
        const int spinKeys = 16;              // 0.75 s apart over 12 s
        const float step   = FxLength / spinKeys;
        float rate = Mathf.PI / FxLength;

        Keyframe[] ys = new Keyframe[spinKeys + 1];
        Keyframe[] ws = new Keyframe[spinKeys + 1];

        for (int i = 0; i <= spinKeys; i++)
        {
            float t  = i * step;
            float ph = Mathf.PI * t / FxLength;
            float y  = Mathf.Sin(ph);
            float dy = rate * Mathf.Cos(ph);
            float w  = Mathf.Cos(ph);
            float dw = -rate * Mathf.Sin(ph);

            ys[i] = new Keyframe(t, y, dy, dy);
            ws[i] = new Keyframe(t, w, dw, dw);
        }

        clip.SetCurve("Sigil", typeof(Transform), "m_LocalRotation.y", new AnimationCurve(ys));
        clip.SetCurve("Sigil", typeof(Transform), "m_LocalRotation.w", new AnimationCurve(ws));

        // The heart light: a hellish flicker - a slow heave under two
        // faster crackles, never dropping near zero so the pit never
        // goes dark. 18 + 7 + 4 + 2.5 tops out at 31.5, bottoms at 4.5.
        clip.SetCurve("GlowLight", typeof(Light), "m_Intensity",
                HarmonicCurve(18f,
                        new[] { 18f, 48f, 84f },
                        new[] { 7f, 4f, 2.5f },
                        new[] { 0f, 1.1f, 2.2f },
                        FxLength, FxLength / 360f));

        // The gate-side light crackles on its own rhythm so the two
        // never sync up into a pulse.
        clip.SetCurve("FlickerLight", typeof(Light), "m_Intensity",
                HarmonicCurve(9f,
                        new[] { 24f, 60f, 96f },
                        new[] { 4f, 2.5f, 1.5f },
                        new[] { 0.6f, 2f, 4f },
                        FxLength, FxLength / 360f));

        // The portal breathes: width swells 5 %, height 2.5 %, quarter
        // a phase behind so the opening stretches before it grows.
        clip.SetCurve("Portal", typeof(Transform), "m_LocalScale.x",
                HarmonicCurve(1f, new[] { 6f }, new[] { 0.05f }, new[] { 0f },
                        FxLength, FxLength / 120f));
        clip.SetCurve("Portal", typeof(Transform), "m_LocalScale.z",
                HarmonicCurve(1f, new[] { 6f }, new[] { 0.05f }, new[] { 0f },
                        FxLength, FxLength / 120f));
        clip.SetCurve("Portal", typeof(Transform), "m_LocalScale.y",
                HarmonicCurve(1f, new[] { 6f }, new[] { 0.025f }, new[] { Mathf.PI / 2f },
                        FxLength, FxLength / 120f));

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        clip.wrapMode = WrapMode.Loop;

        AssetDatabase.CreateAsset(clip, ClipPath);
        Debug.Log("HELL clip: " + ClipPath + " len=" + clip.length);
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
        Debug.Log("HELL controller: FX (loop)");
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

    static void StripColliders(GameObject go)
    {
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(c);
    }

    static GameObject BuildArena(AnimatorController ctrl)
    {
        Material basalt  = MakeLit("HellBasalt",  new Color(0.028f, 0.024f, 0.028f), 0.25f, false, Color.black);
        Material stone   = MakeLit("HellStone",   new Color(0.055f, 0.048f, 0.052f), 0.3f,  false, Color.black);
        Material lava    = MakeLit("HellLava",    new Color(0.5f, 0.09f, 0.01f),     0.55f, true,  new Color(2.6f, 0.55f, 0.06f));
        Material ember   = MakeLit("HellEmberGlow", new Color(0.35f, 0.06f, 0.005f), 0.5f,  true,  new Color(5f, 1.4f, 0.18f));
        Material portal  = MakeLit("HellPortal",  new Color(0.5f, 0.12f, 0.01f),     0.4f,  true,  new Color(3.2f, 0.85f, 0.12f));
        Material bone    = MakeLit("HellBone",    new Color(0.72f, 0.66f, 0.55f),    0.35f, false, Color.black);
        Material bronze  = MakeBronze("HellBronze");

        if (basalt == null || stone == null || lava == null || ember == null ||
            portal == null || bone == null || bronze == null)
        {
            Debug.LogError("HELL: URP Lit shader missing");
            return null;
        }

        // The sky is seen only from inside, so its faces are not culled
        // and its faint own glow keeps the horizon a bruised red.
        Material sky = MakeLit("HellSky", new Color(0.045f, 0.006f, 0.005f), 0f,
                               true, new Color(0.3f, 0.02f, 0.012f));
        if (sky != null)
            sky.SetFloat("_Cull", 0f);

        GameObject root = new GameObject("DoomHellArena");

        // The world: a basalt plain under everything and the sky dome
        // around it, both dead dark so the lava is the only colour.
        // Cylinder primitives measure radius 0.5 and height 2 at scale
        // one, so every cylinder's X/Z scale below is twice the radius
        // it should have (the island floor wants r=7, so scale 14).
        Prim(PrimitiveType.Sphere, root.transform, "SkyDome", sky,
             Vector3.zero, Vector3.one * 130f);
        Prim(PrimitiveType.Cylinder, root.transform, "Hellscape", basalt,
             new Vector3(0f, -1.16f, 0f), new Vector3(90f, 1f, 90f));

        // The island: floor top exactly on y=0 (the plugin plants that
        // point on the ground and steps you onto it), with the lava
        // channel cut around it - a 3.6 m wide ring of glow sitting
        // three centimetres below the stone so the floor edge reads.
        Prim(PrimitiveType.Cylinder, root.transform, "Floor", basalt,
             new Vector3(0f, -0.1f, 0f), new Vector3(14f, 0.1f, 14f));
        Prim(PrimitiveType.Cylinder, root.transform, "Lava", lava,
             new Vector3(0f, -0.1f, 0f), new Vector3(21.2f, 0.06f, 21.2f));

        // Curb blocks around the island lip so the edge is masonry, not
        // a bare cylinder wall.
        for (int i = 0; i < 16; i++)
        {
            float a   = i * Mathf.PI * 2f / 16f;
            Vector3 p = new Vector3(Mathf.Sin(a) * 7.15f, 0.13f, Mathf.Cos(a) * 7.15f);

            GameObject curb = Prim(PrimitiveType.Cube, root.transform, "Curb" + i, stone,
                                   p, new Vector3(0.6f, 0.26f, 0.3f));
            curb.transform.localRotation = Quaternion.Euler(0f, a * Mathf.Rad2Deg, 0f);
        }

        // Six gothic pillars inside the curb: stone shaft, bronze
        // bands, cap, and a burning brazier sphere on top.
        for (int i = 0; i < 6; i++)
        {
            float a   = (30f + i * 60f) * Mathf.Deg2Rad;
            Vector3 p = new Vector3(Mathf.Sin(a) * 6f, 0f, Mathf.Cos(a) * 6f);

            Prim(PrimitiveType.Cube, root.transform, "PillarBase" + i, stone,
                 p + new Vector3(0f, 0.15f, 0f), new Vector3(0.7f, 0.3f, 0.7f));
            Prim(PrimitiveType.Cube, root.transform, "PillarShaft" + i, stone,
                 p + new Vector3(0f, 1.6f, 0f), new Vector3(0.45f, 2.6f, 0.45f));
            Prim(PrimitiveType.Cube, root.transform, "PillarBand" + i, bronze,
                 p + new Vector3(0f, 1.15f, 0f), new Vector3(0.52f, 0.18f, 0.52f));
            Prim(PrimitiveType.Cube, root.transform, "PillarCap" + i, stone,
                 p + new Vector3(0f, 3f, 0f), new Vector3(0.62f, 0.2f, 0.62f));
            Prim(PrimitiveType.Sphere, root.transform, "Brazier" + i, ember,
                 p + new Vector3(0f, 3.36f, 0f), Vector3.one * 0.56f);
        }

        // The portal gate on the far side - the way you are facing when
        // you step in. Two bronze-banded pillars, a lintel, and the
        // burning opening itself (the animated "Portal").
        const float gz = -6.3f;

        Prim(PrimitiveType.Cube, root.transform, "GatePillarL", stone,
             new Vector3(-1.9f, 2.6f, gz), new Vector3(1f, 5.2f, 1f));
        Prim(PrimitiveType.Cube, root.transform, "GatePillarR", stone,
             new Vector3(1.9f, 2.6f, gz), new Vector3(1f, 5.2f, 1f));

        for (int side = -1; side <= 1; side += 2)
        {
            Prim(PrimitiveType.Cube, root.transform, "GateTrimLow" + side, bronze,
                 new Vector3(side * 1.9f, 1f, gz), new Vector3(1.1f, 0.3f, 1.1f));
            Prim(PrimitiveType.Cube, root.transform, "GateTrimHigh" + side, bronze,
                 new Vector3(side * 1.9f, 4.3f, gz), new Vector3(1.1f, 0.3f, 1.1f));
        }

        Prim(PrimitiveType.Cube, root.transform, "Lintel", stone,
             new Vector3(0f, 5.25f, gz), new Vector3(5.2f, 0.7f, 1.1f));
        Prim(PrimitiveType.Cube, root.transform, "LintelTrim", bronze,
             new Vector3(0f, 5.7f, gz), new Vector3(5.4f, 0.2f, 1.2f));

        // The burning opening itself. It rides inside a scale-1 parent
        // ("Portal"): the FX clip writes absolute local scale, so the
        // animated object must be unscaled or the animation would
        // shrink the 3.4 x 4.4 face down to a metre cube.
        GameObject portalGo = new GameObject("Portal");
        portalGo.transform.SetParent(root.transform, false);
        portalGo.transform.localPosition = new Vector3(0f, 2.35f, gz);

        Prim(PrimitiveType.Cube, portalGo.transform, "PortalFace", portal,
             Vector3.zero, new Vector3(3.4f, 4.4f, 0.08f));

        // Skull totems flanking the gate, turned to face the middle of
        // the pit: post, cranium, jaw, two burning eye slits.
        for (int side = -1; side <= 1; side += 2)
        {
            float cx = side * 3.4f;
            float cz = -5.3f;

            Prim(PrimitiveType.Cube, root.transform, "SkullPost" + side, stone,
                 new Vector3(cx, 0.75f, cz), new Vector3(0.35f, 1.5f, 0.35f));
            Prim(PrimitiveType.Sphere, root.transform, "SkullCranium" + side, bone,
                 new Vector3(cx, 1.85f, cz), Vector3.one * 0.62f);
            Prim(PrimitiveType.Cube, root.transform, "SkullJaw" + side, bone,
                 new Vector3(cx, 1.6f, cz + 0.13f), new Vector3(0.4f, 0.22f, 0.44f));

            for (int e = -1; e <= 1; e += 2)
            {
                Prim(PrimitiveType.Cube, root.transform, "SkullEye" + side + e, ember,
                     new Vector3(cx + e * 0.13f, 1.9f, cz + 0.29f),
                     new Vector3(0.13f, 0.1f, 0.06f));
            }
        }

        // The spinning rune sigil underfoot: an ember ring line, eight
        // rune bars and a centre cross - the one thing on the floor
        // that moves, so the animation reads from where you stand.
        GameObject sigil = new GameObject("Sigil");
        sigil.transform.SetParent(root.transform, false);
        sigil.transform.localPosition = new Vector3(0f, 0.012f, 0f);

        Prim(PrimitiveType.Cylinder, sigil.transform, "SigilDisc", ember,
             Vector3.zero, new Vector3(8f, 0.004f, 8f));
        Prim(PrimitiveType.Cylinder, sigil.transform, "SigilDark", basalt,
             new Vector3(0f, 0.005f, 0f), new Vector3(7.7f, 0.004f, 7.7f));

        for (int i = 0; i < 8; i++)
        {
            float a   = i * Mathf.PI * 2f / 8f;
            Vector3 p = new Vector3(Mathf.Sin(a) * 2.9f, 0.012f, Mathf.Cos(a) * 2.9f);

            GameObject rune = Prim(PrimitiveType.Cube, sigil.transform, "Rune" + i, ember,
                                   p, new Vector3(0.1f, 0.01f, 0.4f));
            rune.transform.localRotation = Quaternion.Euler(0f, a * Mathf.Rad2Deg, 0f);
        }

        Prim(PrimitiveType.Cylinder, sigil.transform, "CentreDisc", ember,
             new Vector3(0f, 0.01f, 0f), new Vector3(2f, 0.004f, 2f));
        Prim(PrimitiveType.Cylinder, sigil.transform, "CentreDark", basalt,
             new Vector3(0f, 0.015f, 0f), new Vector3(1.7f, 0.004f, 1.7f));
        Prim(PrimitiveType.Cube, sigil.transform, "CentreBarA", ember,
             new Vector3(0f, 0.02f, 0f), new Vector3(0.18f, 0.01f, 1.9f));
        Prim(PrimitiveType.Cube, sigil.transform, "CentreBarB", ember,
             new Vector3(0f, 0.02f, 0f), new Vector3(1.9f, 0.01f, 0.18f));

        // Spikes clawing out of the lava channel, each leaning away
        // from the island. Their bases sit on the channel floor, so
        // the tilt carries the tip outward over the glow.
        float[] spikeHeights = { 2.6f, 1.5f, 2.1f, 1.8f, 2.8f, 1.4f, 2.3f, 1.7f, 2.5f, 1.9f };

        for (int i = 0; i < spikeHeights.Length; i++)
        {
            float h     = spikeHeights[i];
            float a     = (18f + i * 36f) * Mathf.Deg2Rad;
            Vector3 radial = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));

            Quaternion tilt = Quaternion.AngleAxis(12f, Vector3.Cross(Vector3.up, radial));
            Vector3 up      = tilt * Vector3.up;

            GameObject spike = Prim(PrimitiveType.Cube, root.transform, "Spike" + i, basalt,
                                    Vector3.zero, new Vector3(0.16f, h, 0.16f));
            spike.transform.localRotation = tilt;
            spike.transform.localPosition = radial * 8.5f + up * (h * 0.5f) +
                                            new Vector3(0f, -0.15f, 0f);
        }

        // Rubble on the plain outside the channel, for scale.
        Vector3[] rubblePos =
        {
            new Vector3(13f, 0f, -6f),  new Vector3(-15f, 0f, 4f),
            new Vector3(9f, 0f, 13f),   new Vector3(-11f, 0f, -14f),
            new Vector3(17f, 0f, 8f),   new Vector3(-18f, 0f, -3f),
            new Vector3(5f, 0f, 17f),   new Vector3(-6f, 0f, 15f),
        };
        Vector3[] rubbleScale =
        {
            new Vector3(0.9f, 0.5f, 0.7f), new Vector3(1.3f, 0.7f, 0.9f),
            new Vector3(0.7f, 0.4f, 1.1f), new Vector3(1.1f, 0.6f, 0.8f),
            new Vector3(1.6f, 0.9f, 1.2f), new Vector3(0.8f, 0.45f, 0.6f),
            new Vector3(1.2f, 0.65f, 1f),  new Vector3(1f, 0.55f, 1.4f),
        };

        for (int i = 0; i < rubblePos.Length; i++)
        {
            float h = rubbleScale[i].y;
            GameObject rock = Prim(PrimitiveType.Cube, root.transform, "Rubble" + i, basalt,
                                   rubblePos[i] + new Vector3(0f, -0.16f + h * 0.5f, 0f),
                                   rubbleScale[i]);
            rock.transform.localRotation = Quaternion.Euler(0f, i * 41f, 0f);
        }

        // Four burnt towers on the horizon - silhouettes with a ring
        // of ember at the top so the skyline is not empty.
        for (int i = 0; i < 4; i++)
        {
            float a   = (20f + i * 90f) * Mathf.Deg2Rad;
            Vector3 p = new Vector3(Mathf.Sin(a) * 32f, 0f, Mathf.Cos(a) * 32f);

            Prim(PrimitiveType.Cube, root.transform, "Tower" + i, basalt,
                 p + new Vector3(0f, 7.84f, 0f), new Vector3(3.5f, 16f, 3.5f));
            Prim(PrimitiveType.Cube, root.transform, "TowerRim" + i, ember,
                 p + new Vector3(0f, 16f, 0f), new Vector3(3.7f, 0.4f, 3.7f));
        }

        // The two lights: a heart over the middle and a crackle by the
        // gate - both flicker on their own rhythm (DoomHell_FX).
        GameObject heartGo = new GameObject("GlowLight");
        heartGo.transform.SetParent(root.transform, false);
        heartGo.transform.localPosition = new Vector3(0f, 3.8f, 0f);

        Light heart = heartGo.AddComponent<Light>();
        heart.type            = LightType.Point;
        heart.color           = new Color(1f, 0.42f, 0.12f);
        heart.intensity       = 18f;
        heart.range           = 34f;
        heart.shadows         = LightShadows.None;

        GameObject gateGo = new GameObject("FlickerLight");
        gateGo.transform.SetParent(root.transform, false);
        gateGo.transform.localPosition = new Vector3(0f, 1.6f, -3.4f);

        Light gateLight = gateGo.AddComponent<Light>();
        gateLight.type            = LightType.Point;
        gateLight.color           = new Color(1f, 0.3f, 0.08f);
        gateLight.intensity       = 9f;
        gateLight.range           = 20f;
        gateLight.shadows         = LightShadows.None;

        // Rising embers over the channel.
        GameObject embers = new GameObject("Embers");
        embers.transform.SetParent(root.transform, false);
        embers.transform.localPosition = new Vector3(0f, -0.05f, 0f);

        ParticleSystem ps = embers.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = ps.main;
        main.loop             = true;
        main.playOnAwake      = true;
        main.startLifetime    = new ParticleSystem.MinMaxCurve(3f, 5.5f);
        main.startSpeed       = new ParticleSystem.MinMaxCurve(0.4f, 1.1f);
        main.startSize        = new ParticleSystem.MinMaxCurve(0.03f, 0.09f);
        main.startColor       = new Color(1f, 0.34f, 0.08f, 0.85f);
        main.gravityModifier  = 0.1f;
        main.simulationSpace  = ParticleSystemSimulationSpace.World;
        main.maxParticles     = 220;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 26f;

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType      = ParticleSystemShapeType.Circle;
        shape.radius         = 9.5f;
        shape.radiusThickness = 1f;

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;

        Gradient grad = new Gradient();
        grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.5f, 0.16f), 0f),
                    new GradientColorKey(new Color(1f, 0.14f, 0.05f), 0.5f),
                    new GradientColorKey(new Color(0.5f, 0.03f, 0.02f), 1f),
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

        // The controller drives the spin, the flickers and the breathe.
        Animator anim = root.AddComponent<Animator>();
        anim.runtimeAnimatorController = ctrl;
        anim.applyRootMotion   = false;
        anim.cullingMode       = AnimatorCullingMode.AlwaysAnimate;

        StripColliders(root);

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, ArenaPath);
        Object.DestroyImmediate(root);

        if (saved == null)
        {
            Debug.LogError("HELL: arena prefab save failed");
            return null;
        }

        Debug.Log("HELL arena saved: " + ArenaPath);
        return saved;
    }

    static Material EmberMaterial()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null)
            sh = Shader.Find("Universal Render Pipeline/Unlit");

        if (sh == null)
        {
            Debug.LogError("HELL: particle shader missing");
            return null;
        }

        // Soft radial sprite - without a texture each particle renders
        // as a hard square.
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
        tex.name = "HellEmberSprite";
        AssetDatabase.CreateAsset(tex, MatsDir + "/HellEmberSprite.asset");

        Material m = new Material(sh);
        m.name = "HellEmber";
        m.SetTexture("_BaseMap", tex);
        m.SetTexture("_MainTex", tex);
        m.SetColor("_BaseColor", Color.white);
        m.SetColor("_Color", Color.white);

        string path = MatsDir + "/HellEmber.mat";
        AssetDatabase.CreateAsset(m, path);
        Debug.Log("HELL material: " + path);
        return AssetDatabase.LoadAssetAtPath<Material>(path);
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

    static void RenderPreviews(AnimationClip fx)
    {
        GameObject camGo   = new GameObject("HellPreviewCam");
        GameObject lightGo = new GameObject("HellPreviewLight");

        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.03f, 0.01f, 0.01f);
        cam.fieldOfView      = 45f;
        cam.farClipPlane     = 300f;

        Light sun = lightGo.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 0.3f;
        sun.color = new Color(1f, 0.55f, 0.35f);
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.12f, 0.07f, 0.06f);

        RenderTexture rt = new RenderTexture(640, 640, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new Texture2D(640, 640, TextureFormat.RGBA32, false);
        cam.targetTexture = rt;

        GameObject arena = AssetDatabase.LoadAssetAtPath<GameObject>(ArenaPath);
        if (arena != null)
        {
            GameObject inst = Object.Instantiate(arena);
            ParticleSystem ps = inst.GetComponentInChildren<ParticleSystem>(true);
            if (ps != null)
                ps.Simulate(4f, true, true);

            if (fx != null)
                fx.SampleAnimation(inst, 6f);

            // Where the player stands: looking at the gate.
            Shoot(cam, rt, tex, "doomhell_arena_gate",
                  new Vector3(0f, 3.2f, 4f), new Vector3(0f, 2.6f, -6.3f));
            Shoot(cam, rt, tex, "doomhell_arena_front",
                  new Vector3(0f, 5f, 16f), new Vector3(0f, 1.6f, 0f));
            Shoot(cam, rt, tex, "doomhell_arena_top",
                  new Vector3(0f, 30f, 0.01f), Vector3.zero);

            Object.DestroyImmediate(inst);
        }

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("HELL previews written to " + PreviewDir);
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
        Debug.Log("HELL shot: " + label + ".png");
    }

    // ---------------------------------------------------------------
    // Verify
    // ---------------------------------------------------------------

    static bool Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        if (bundle == null)
        {
            Debug.LogError("HELLVERIFY: could not load bundle");
            return false;
        }

        foreach (string n in bundle.GetAllAssetNames())
            Debug.Log("HELLVERIFY asset: " + n);

        GameObject arena = bundle.LoadAsset<GameObject>("DoomHellArena");

        Animator anim = arena != null ? arena.GetComponent<Animator>() : null;
        RuntimeAnimatorController rac = anim != null ? anim.runtimeAnimatorController : null;

        // Bundle-loaded controllers do not cast to the editor type, so
        // the state machine is read from the asset on disk - the same
        // file just packed into the bundle.
        int states = 0;
        string defaultState = "?";
        bool loop = false;
        int curves = 0;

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
            curves = AnimationUtility.GetCurveBindings(fx).Length;
        }

        bool fxInBundle = bundle.LoadAsset<AnimationClip>("DoomHell_FX") != null;

        // The pieces the plugin's animation depends on must all have
        // shipped inside the prefab.
        Transform sigil   = arena != null ? arena.transform.Find("Sigil")     : null;
        Transform portal  = arena != null ? arena.transform.Find("Portal")    : null;
        Transform heart   = arena != null ? arena.transform.Find("GlowLight") : null;
        Transform crackle = arena != null ? arena.transform.Find("FlickerLight") : null;

        Bounds b = arena != null ? Measure(arena) : new Bounds();

        bool lit = true;
        int colliders = 0;
        int renderers = 0;

        if (arena != null)
        {
            foreach (Renderer r in arena.GetComponentsInChildren<Renderer>(true))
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
                    Debug.Log("HELLVERIFY non-URP shader: " + shader);
                }
            }

            colliders = arena.GetComponentsInChildren<Collider>(true).Length;
        }

        Debug.Log("HELLVERIFY: arena=" + (arena != null) +
                  " animator=" + (anim != null) +
                  " ctrl=" + (rac != null) +
                  " states=" + states +
                  " default=" + defaultState +
                  " loop=" + loop +
                  " curves=" + curves +
                  " fxInBundle=" + fxInBundle +
                  " sigil=" + (sigil != null) +
                  " portal=" + (portal != null) +
                  " heart=" + (heart != null) +
                  " crackle=" + (crackle != null) +
                  " bounds=" + b.size.ToString("F1") +
                  " renderers=" + renderers +
                  " colliders=" + colliders +
                  " urp=" + lit +
                  " size=" + new FileInfo(bundlePath).Length);

        bundle.Unload(true);

        return arena != null && anim != null && rac != null &&
               states == 1 && defaultState == "FX" &&
               loop && curves >= 8 && fxInBundle &&
               sigil != null && portal != null && heart != null && crackle != null &&
               b.size.x > 20f && b.size.z > 20f &&
               colliders == 0 && lit;
    }
}
