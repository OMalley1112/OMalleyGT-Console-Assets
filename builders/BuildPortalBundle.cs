using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Builds the Rick & Morty portal gun and the Scythe of the Dark Doom into
// two bundles the menu spawns over the network:
//   riftix_portalgun
//     +- PortalGunRiftix   (the gun, anchored to the left hand)
//     +- PortalRiftix      (the green portal: two emissive discs, a spinning
//                           swirl and a green glow, opened by gripping)
//   riftix_scythe
//     +- ScytheRiftix      (the scythe on the left hand, lightning loop baked)
// Both model wrappers zero the authored scene offset, fit the model to a
// hand-held size, re-centre on their own bounds and strip colliders (a held
// collider lets you climb your own gear). The portal is built from
// primitives so it needs no source art. Two bundles, not one: the menu can
// then download the gun and the scythe at the same time without the double
// LoadFromMemory race that two spawns from one bundle cause. Runs in this
// 2022.3.2f1 project so the bundle's Unity revision matches what Gorilla
// Tag accepts.
public static class BuildPortalBundle
{
    private const string GunVariantPath    = "Assets/portal_gun.prefab";
    private const string ScytheVariantPath = "Assets/Scythe Of The Dark Doom Variant.prefab";
    private const string ScytheClipPath    =
            "Assets/Scythe Of The Dark Doom/freesound_community-lightning-tiger-god-loop-50249.mp3";
    private const string ScytheTexturePath =
            "Assets/Scythe Of The Dark Doom/texture/Scythe Texture.png";

    private const string GunWrapperPath    = "Assets/PortalGunRiftix.prefab";
    private const string ScytheWrapperPath = "Assets/ScytheRiftix.prefab";
    private const string PortalWrapperPath = "Assets/PortalRiftix.prefab";

    private const string FaceMaterialPath   = "Assets/PortalFace.mat";
    private const string SwirlMaterialPath  = "Assets/PortalSwirl.mat";
    private const string SpinClipPath       = "Assets/PortalSpin.anim";
    private const string SpinControllerPath = "Assets/PortalAnim.controller";
    private const string WhooshPath         = "Assets/PortalWhoosh.wav";

    private const string PortalGunBundle = "riftix_portalgun";
    private const string ScytheBundle    = "riftix_scythe";
    private const string OutputDir       = "Assets/AssetBundleOutput";

    // Hand-held sizes: a big pistol in the palm, a scythe you can swing.
    // The gun's barrel runs down its own +X in the source, so the wrapper
    // turns it to +Z - the menu convention (the Schofield's muzzle is built
    // down +Z too), which is what points a held gun where you aim.
    private const float GunSize    = 0.30f;
    private const float GunYaw     = -90f;
    private const float ScytheSize = 1.30f;

    private const float PortalDiameter    = 2.2f;   // metres - walk-through size
    private const float PortalSpinSeconds = 4f;     // one swirl turn per loop

    private const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    [MenuItem("Assets/Build Portal Bundle")]
    public static void Build()
    {
        GameObject gunVariant    = AssetDatabase.LoadAssetAtPath<GameObject>(GunVariantPath);
        GameObject scytheVariant = AssetDatabase.LoadAssetAtPath<GameObject>(ScytheVariantPath);

        if (gunVariant == null || scytheVariant == null)
        {
            Debug.LogError("PORTAL: source prefab missing");

            return;
        }

        if (AssetDatabase.LoadAssetAtPath<AudioClip>(ScytheClipPath) == null)
        {
            Debug.LogError("PORTAL: scythe sound missing - bundle not built");

            return;
        }

        // The swirl's turntable: one yaw turn per loop, baked as curves so
        // every client spins its own copy with no animation on the wire.
        AnimationClip spinClip = BuildSpinClip();

        AssetDatabase.DeleteAsset(SpinControllerPath);

        AnimatorController ctrl = AnimatorController.CreateAnimatorControllerAtPath(SpinControllerPath);
        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
        AnimatorState state    = sm.AddState("spin");

        state.motion    = spinClip;
        sm.defaultState = state;

        Texture2D scytheTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(ScytheTexturePath);
        AudioClip scytheSound   = AssetDatabase.LoadAssetAtPath<AudioClip>(ScytheClipPath);

        // The portal's open sound: a procedural whoosh written as a wav (no
        // source audio for it exists anywhere), baked onto the portal so
        // every client hears the swirl crackle open with their own copy.
        AudioClip whoosh = BuildWhoosh();

        if (whoosh == null)
        {
            Debug.LogError("PORTAL: whoosh clip failed to import - bundle not built");

            return;
        }

        GameObject gun    = BuildModelWrapper(gunVariant, "PortalGun", GunWrapperPath, GunSize,
                null, null, GunYaw);

        GameObject scythe = BuildModelWrapper(scytheVariant, "Scythe", ScytheWrapperPath, ScytheSize,
                scytheSound, scytheTexture, 0f);

        GameObject portal = BuildPortal(ctrl, whoosh);

        if (gun == null || scythe == null || portal == null)
        {
            Debug.LogError("PORTAL: wrapper failed - bundle not built");

            return;
        }

        AssetDatabase.SaveAssets();

        if (!Directory.Exists(OutputDir))
            Directory.CreateDirectory(OutputDir);

        AssetBundleBuild[] builds =
        {
                new()
                {
                        assetBundleName = PortalGunBundle,
                        assetNames      = new[] { GunWrapperPath, PortalWrapperPath, },
                },

                new()
                {
                        assetBundleName = ScytheBundle,
                        assetNames      = new[] { ScytheWrapperPath, },
                },
        };

        BuildPipeline.BuildAssetBundles(OutputDir, builds, BuildAssetBundleOptions.None,
                BuildTarget.StandaloneWindows64);

        VerifyBundle(Path.Combine(OutputDir, PortalGunBundle),
                new[] { "PortalGunRiftix", "PortalRiftix", });
        VerifyBundle(Path.Combine(OutputDir, ScytheBundle), new[] { "ScytheRiftix", });

        RenderPreviews(gun, scythe, portal);
    }

    // Instantiate a source variant under a fresh root: zero the authored
    // scene offset (the gun sits at (-1698, 147, -161) from its scene),
    // fit the longest edge to the target keeping proportions, re-centre so
    // the wrapper origin is the model's middle (the menu puts that origin
    // in your palm), strip colliders, optionally bake the sound and patch a
    // dropped texture link.
    private static GameObject BuildModelWrapper(GameObject variant, string rootName,
            string wrapperPath, float targetSize, AudioClip sound, Texture2D fallbackTexture,
            float yaw)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(wrapperPath) != null)
            AssetDatabase.DeleteAsset(wrapperPath);

        GameObject root = new(rootName);

        GameObject inst = Object.Instantiate(variant, root.transform);
        inst.name = rootName + "Mesh";

        inst.transform.localPosition  = Vector3.zero;
        inst.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        inst.transform.localScale     = Vector3.one;

        Bounds bounds = Measure(inst);
        float maxDim  = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));

        if (maxDim > 0.0001f)
            inst.transform.localScale *= targetSize / maxDim;

        bounds = Measure(inst);
        inst.transform.position -= bounds.center;

        foreach (Collider collider in inst.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(collider);

        // Some FBX imports drop their texture link - put the scythe skin
        // back on any material that came through bare.
        if (fallbackTexture != null)
        {
            foreach (Renderer renderer in inst.GetComponentsInChildren<Renderer>(true))
            {
                foreach (Material material in renderer.sharedMaterials)
                {
                    if (material == null)
                        continue;

                    if (material.HasProperty("_BaseMap") && material.GetTexture("_BaseMap") == null)
                        material.SetTexture("_BaseMap", fallbackTexture);

                    if (material.HasProperty("_MainTex") && material.GetTexture("_MainTex") == null)
                        material.SetTexture("_MainTex", fallbackTexture);
                }
            }
        }

        // The scythe's lightning loop rides the wrapper: plays on awake so
        // every client that instantiates the asset hears it, with
        // asset-playsound as the backstop for anyone the first pass missed.
        if (sound != null)
        {
            GameObject soundGo = new("Sound");
            soundGo.transform.SetParent(root.transform, false);

            AudioSource audio = soundGo.AddComponent<AudioSource>();
            audio.clip         = sound;
            audio.playOnAwake  = true;
            audio.loop         = true;
            audio.spatialBlend = 1f;
            audio.volume       = 0.55f;
            audio.rolloffMode  = AudioRolloffMode.Logarithmic;
            audio.minDistance  = 1.5f;
            audio.maxDistance  = 20f;
            audio.dopplerLevel = 0f;
        }

        Bounds finalBounds = Measure(inst);

        GameObject wrapper = PrefabUtility.SaveAsPrefabAsset(root, wrapperPath);
        Object.DestroyImmediate(root);

        Debug.Log($"PORTAL: {rootName} bounds {finalBounds.size} (target {targetSize})");

        return wrapper;
    }

    // The portal disc lies in the wrapper's XY plane and faces +Z, so the
    // menu aims it with one LookRotation: on a wall its +Z points out of
    // the wall, floating it points back at you. The swirl is a brighter
    // disc a couple of centimetres in front, spun about the disc normal by
    // the baked yaw Animator - the cats' turntable trick.
    private static GameObject BuildPortal(AnimatorController ctrl, AudioClip whoosh)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PortalWrapperPath) != null)
            AssetDatabase.DeleteAsset(PortalWrapperPath);

        GameObject root = new("Portal");

        GameObject face = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        face.name = "Face";
        Object.DestroyImmediate(face.GetComponent<Collider>());
        face.transform.SetParent(root.transform, false);
        face.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        face.transform.localScale     = new Vector3(PortalDiameter, 0.01f, PortalDiameter);
        face.GetComponent<Renderer>().material =
                MakeGreenMaterial(FaceMaterialPath, new Color(0.02f, 0.35f, 0.08f),
                        new Color(0.10f, 1f, 0.25f) * 1.6f);

        GameObject swirl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        swirl.name = "Swirl";
        Object.DestroyImmediate(swirl.GetComponent<Collider>());
        swirl.transform.SetParent(root.transform, false);
        swirl.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        swirl.transform.localPosition  = new Vector3(0f, 0f, 0.02f);
        swirl.transform.localScale     = new Vector3(PortalDiameter * 0.68f, 0.008f,
                PortalDiameter * 0.68f);
        swirl.GetComponent<Renderer>().material =
                MakeGreenMaterial(SwirlMaterialPath, new Color(0.25f, 1f, 0.4f),
                        new Color(0.45f, 1f, 0.6f) * 2.4f);

        Animator animator = swirl.AddComponent<Animator>();
        animator.runtimeAnimatorController = ctrl;
        animator.applyRootMotion          = false;
        animator.cullingMode              = AnimatorCullingMode.AlwaysAnimate;

        GameObject glowGo = new("Glow");
        glowGo.transform.SetParent(root.transform, false);

        Light glow = glowGo.AddComponent<Light>();
        glow.type     = LightType.Point;
        glow.color    = new Color(0.2f, 1f, 0.35f);
        glow.range    = 7f;
        glow.intensity = 5f;
        glow.shadows  = LightShadows.None;

        // The open crackle: one whoosh per copy the moment it exists (the
        // show's portal pops the instant it opens), asset-playsound on the
        // menu side is the backstop for anyone the first pass missed.
        GameObject soundGo = new("Sound");
        soundGo.transform.SetParent(root.transform, false);

        AudioSource audio = soundGo.AddComponent<AudioSource>();
        audio.clip         = whoosh;
        audio.playOnAwake  = true;
        audio.loop         = false;
        audio.spatialBlend = 1f;
        audio.volume       = 1f;
        audio.rolloffMode  = AudioRolloffMode.Logarithmic;
        audio.minDistance  = 2f;
        audio.maxDistance  = 25f;
        audio.dopplerLevel = 0f;

        GameObject wrapper = PrefabUtility.SaveAsPrefabAsset(root, PortalWrapperPath);
        Object.DestroyImmediate(root);

        Debug.Log("PORTAL: PortalRiftix built");

        return wrapper;
    }

    // The portal's open sound, written from scratch as a wav: a bell-shaped
    // burst of lowpassed noise under a warbling tone whose pitch sweeps up
    // and settles - the Rick & Morty crackle, no source audio required.
    private static AudioClip BuildWhoosh()
    {
        const int   sampleRate = 44100;
        const float duration   = 1.7f;

        int   samples = Mathf.RoundToInt(sampleRate * duration);
        float[] data  = new float[samples];

        float phase    = 0f;
        float lpState  = 0f;
        System.Random rng = new(1337);

        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float u = t / duration;                       // 0..1 across the burst

            // Bell envelope: instant attack, slow tail - a pop, not a fade in.
            float env = Mathf.Sin(Mathf.PI * Mathf.Pow(u, 0.45f));
            env *= env;

            // Pitch sweep 160 -> 780 -> 240 Hz with an 11 Hz warble on top.
            float sweep  = Mathf.Lerp(160f, 780f, Mathf.SmoothStep(0f, 1f, Mathf.Sin(Mathf.PI * u)));
            float settle = Mathf.Lerp(sweep, 240f, u * u);
            float freq   = settle + 28f * Mathf.Sin(2f * Mathf.PI * 11f * t);

            phase += freq / sampleRate;
            float tone = Mathf.Sin(2f * Mathf.PI * phase);

            // Noise through a one-pole lowpass whose cutoff opens and closes
            // with the burst - the airy crackle around the tone.
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            float a     = 0.02f + 0.35f * Mathf.Sin(Mathf.PI * u);
            lpState += a * (noise - lpState);

            data[i] = Mathf.Clamp((0.55f * lpState + 0.45f * tone) * env * 0.9f, -1f, 1f);
        }

        byte[] wav = WavBytes(data, sampleRate);

        File.WriteAllBytes(WhooshPath, wav);
        AssetDatabase.ImportAsset(WhooshPath, ImportAssetOptions.ForceUpdate);

        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(WhooshPath);

        Debug.Log($"PORTAL: whoosh {duration:F1}s ({wav.Length} bytes) clip={(clip != null)}");

        return clip;
    }

    // Minimal 16-bit mono PCM wav container around the samples.
    private static byte[] WavBytes(float[] samples, int sampleRate)
    {
        int   dataLen = samples.Length * 2;
        byte[] bytes  = new byte[44 + dataLen];

        void WriteAscii(int offset, string text)
        {
            for (int i = 0; i < text.Length; i++)
                bytes[offset + i] = (byte)text[i];
        }

        void WriteInt(int offset, int value)
        {
            bytes[offset]     = (byte)(value & 0xFF);
            bytes[offset + 1] = (byte)((value >> 8) & 0xFF);
            bytes[offset + 2] = (byte)((value >> 16) & 0xFF);
            bytes[offset + 3] = (byte)((value >> 24) & 0xFF);
        }

        WriteAscii(0, "RIFF");
        WriteInt(4, 36 + dataLen);
        WriteAscii(8, "WAVE");
        WriteAscii(12, "fmt ");
        WriteInt(16, 16);              // PCM chunk size
        bytes[20] = 1;                 // PCM format
        bytes[21] = 0;
        bytes[22] = 1;                 // mono channel count
        bytes[23] = 0;
        WriteInt(24, sampleRate);
        WriteInt(28, sampleRate * 2);  // byte rate
        bytes[32] = 2;                 // block align
        bytes[33] = 0;
        bytes[34] = 16;                // bits per sample
        bytes[35] = 0;
        WriteAscii(36, "data");
        WriteInt(40, dataLen);

        for (int i = 0; i < samples.Length; i++)
        {
            short s = (short)Mathf.RoundToInt(Mathf.Clamp(samples[i], -1f, 1f) * 32767f);
            bytes[44 + i * 2]     = (byte)(s & 0xFF);
            bytes[44 + i * 2 + 1] = (byte)((s >> 8) & 0xFF);
        }

        return bytes;
    }

    // Emission needs both the colour and the keyword, or URP renders the
    // disc flat green instead of glowing.
    private static Material MakeGreenMaterial(string assetPath, Color baseColor, Color emission)
    {
        AssetDatabase.DeleteAsset(assetPath);

        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        Material material = new(shader);

        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", baseColor);

        if (material.HasProperty("_Color"))
            material.SetColor("_Color", baseColor);

        if (material.HasProperty("_EmissionColor"))
        {
            material.SetColor("_EmissionColor", emission);
            material.EnableKeyword("_EMISSION");
        }

        AssetDatabase.CreateAsset(material, assetPath);

        return material;
    }

    // Tight world bounds of every renderer under a root.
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

    // One swirl turn per PortalSpinSeconds. Mecanim reads
    // m_LocalRotation.y/w, so sample the angle densely (Euler hint curves
    // are editor-only) - the cats ship with exactly these curves.
    private static AnimationClip BuildSpinClip()
    {
        AssetDatabase.DeleteAsset(SpinClipPath);

        AnimationClip clip = new() { frameRate = 30 };

        int frames = Mathf.RoundToInt(PortalSpinSeconds * 30f);
        AnimationCurve y = new();
        AnimationCurve w = new();

        for (int i = 0; i <= frames; i++)
        {
            float theta = ((float)i / frames) * 360f * 0.5f * Mathf.Deg2Rad;
            float t     = (float)i / 30f;

            y.AddKey(new Keyframe(t, Mathf.Sin(theta)));
            w.AddKey(new Keyframe(t, Mathf.Cos(theta)));
        }

        AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("", typeof(Transform), "m_LocalRotation.y"), y);
        AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("", typeof(Transform), "m_LocalRotation.w"), w);

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        AssetDatabase.CreateAsset(clip, SpinClipPath);

        return clip;
    }

    // Load each built bundle the way Console does (LoadFromMemory over the
    // downloaded bytes) and prove the pieces came through: renderers, no
    // colliders, the scythe's clip, the swirl's controller, the glow.
    private static void VerifyBundle(string bundlePath, string[] roots)
    {
        if (!File.Exists(bundlePath))
        {
            Debug.LogError("PORTALVERIFY: bundle missing " + bundlePath);

            return;
        }

        AssetBundle bundle = AssetBundle.LoadFromMemory(File.ReadAllBytes(bundlePath));

        if (bundle == null)
        {
            Debug.LogError("PORTALVERIFY: REJECTED (size=" + new FileInfo(bundlePath).Length + ")");

            return;
        }

        foreach (string rootName in roots)
        {
            GameObject prefab = bundle.LoadAsset<GameObject>(rootName);

            if (prefab == null)
            {
                foreach (string path in bundle.GetAllAssetNames())
                {
                    // Match the prefab's FILE name exactly: a StartsWith here
                    // silently picks PortalGunRiftix for the root "Portal".
                    if (System.IO.Path.GetFileNameWithoutExtension(path) != rootName)
                        continue;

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
                Debug.LogError("PORTALVERIFY " + rootName + ": prefab MISSING");

                continue;
            }

            GameObject inst = Object.Instantiate(prefab);

            int         colliders = inst.GetComponentsInChildren<Collider>(true).Length;
            int         renderers = inst.GetComponentsInChildren<Renderer>(true).Length;
            AudioSource audio     = inst.GetComponentInChildren<AudioSource>();
            Animator    animator  = inst.GetComponentInChildren<Animator>();
            Light       light     = inst.GetComponentInChildren<Light>();

            string audioTxt = audio == null
                                      ? "none"
                                      : audio.clip == null
                                                ? "NULL-clip"
                                                : $"{audio.clip.name} {audio.clip.length:F1}s loop={audio.loop}";

            Debug.Log($"PORTALVERIFY {rootName}: renderers={renderers} colliders={colliders} " +
                      $"audio={audioTxt} animator={(animator != null && animator.runtimeAnimatorController != null)} " +
                      $"light={(light != null)}");

            Object.DestroyImmediate(inst);
        }

        bundle.Unload(true);
    }

    // Front/side/top stills of all three wrappers so fit, orientation and
    // textures can be checked without launching the game.
    private static void RenderPreviews(GameObject gun, GameObject scythe, GameObject portal)
    {
        (string, GameObject)[] wrappers =
        {
                ("gun", gun), ("scythe", scythe), ("portal", portal),
        };

        GameObject camGo   = new("PreviewCam");
        GameObject lightGo = new("PreviewLight");

        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.06f, 0.06f, 0.08f);
        cam.fieldOfView      = 45f;
        cam.farClipPlane     = 60f;

        Light sun = lightGo.AddComponent<Light>();
        sun.type           = LightType.Directional;
        sun.intensity      = 1.3f;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f);

        RenderTexture rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new Texture2D(512, 512, TextureFormat.RGBA32, false);

        cam.targetTexture = rt;

        foreach ((string label, GameObject wrapper) in wrappers)
        {
            if (wrapper == null)
                continue;

            GameObject inst = Object.Instantiate(wrapper);

            // Frame by size: the scythe is four times the gun.
            Bounds bounds = Measure(inst);
            float  dist   = Mathf.Max(1.1f, bounds.size.magnitude * 1.15f);

            (string, Vector3)[] shots =
            {
                    ("front", new Vector3(0f,       0.1f, -dist)),
                    ("side",  new Vector3(dist,     0.1f,  0f)),
                    ("top",   new Vector3(0f,       dist,  -0.25f)),
            };

            foreach ((string shot, Vector3 pos) in shots)
            {
                cam.transform.position = pos;
                cam.transform.rotation = Quaternion.LookRotation(-pos.normalized);

                cam.Render();

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                File.WriteAllBytes($"{PreviewDir}\\portal_{label}_{shot}.png", tex.EncodeToPNG());
            }

            Object.DestroyImmediate(inst);
        }

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
    }
}
