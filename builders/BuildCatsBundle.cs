using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Builds the two lowpoly cats into one bundle the menu can spawn over the
// network:
//   CatHand (root, the menu anchors it to the left hand)
//     +- Spin    (Animator: one slow turn per loop)
//     |    +- cat10, fitted to hand scale, re-centred on its own bounds
//   CatHead (root, the menu anchors it to the head)
//     +- Spin    (Animator: one slow turn per loop)
//     |    +- cat12, fitted to head scale, re-centred on its own bounds
//     +- Song    (AudioSource with the extracted song, looped)
// The prefab's cats already carry URP materials with their own textures
// wired (cat.10.baked / cat.12.baked), so they pass through untouched -
// only fit, re-centre, collider strip and the spin. The spin is baked as
// a yaw Animator on each Spin child, so every client turns its own copy
// from its own instantiate and no animation crosses the wire (the logo's
// trick). Runs in this 2022.3.2f1 project so the bundle's Unity revision
// matches what Gorilla Tag accepts.
public static class BuildCatsBundle
{
    private const string VariantPath     = "Assets/real lowpoly cats.prefab";
    private const string HandWrapperPath = "Assets/CatHandRiftix.prefab";
    private const string HeadWrapperPath = "Assets/CatHeadRiftix.prefab";
    private const string ClipPath        = "Assets/Audio/catsong.ogg";
    private const string LoopClipPath    = "Assets/CatsSpin.anim";
    private const string ControllerPath  = "Assets/CatsAnim.controller";

    private const string BundleName = "riftix_cats";
    private const string OutputDir  = "Assets/AssetBundleOutput";

    private const string HandCatName = "cat10";
    private const string HeadCatName = "cat12";

    // Gorilla Tag scale: the longest edge of a sitting cat - a pawful on
    // the hand, a crownful on the head (the cowboy hat beside them is
    // 0.36 m across).
    private const float HandSize = 0.26f;
    private const float HeadSize = 0.32f;

    private const float LoopSeconds = 5f;   // one full turn per loop

    private const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    [MenuItem("Assets/Build Cats Bundle")]
    public static void Build()
    {
        GameObject variant = AssetDatabase.LoadAssetAtPath<GameObject>(VariantPath);

        if (variant == null)
        {
            Debug.LogError("CATS: variant prefab missing");

            return;
        }

        if (AssetDatabase.LoadAssetAtPath<AudioClip>(ClipPath) == null)
        {
            Debug.LogError("CATS: song clip missing - bundle not built");

            return;
        }

        // The spin: one clip, one state, shared by both cats' Animators.
        AnimationClip loopClip = BuildLoopClip();

        AssetDatabase.DeleteAsset(ControllerPath);

        AnimatorController ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
        AnimatorState state    = sm.AddState("loop");

        state.motion   = loopClip;
        sm.defaultState = state;

        GameObject hand = BuildWrapper(variant, "CatHand", HandWrapperPath, HandCatName, HandSize,
                ctrl, false);

        GameObject head = BuildWrapper(variant, "CatHead", HeadWrapperPath, HeadCatName, HeadSize,
                ctrl, true);

        if (hand == null || head == null)
        {
            Debug.LogError("CATS: wrapper failed - bundle not built");

            return;
        }

        AssetDatabase.SaveAssets();

        if (!Directory.Exists(OutputDir))
            Directory.CreateDirectory(OutputDir);

        AssetBundleBuild[] builds =
        {
                new()
                {
                        assetBundleName = BundleName,
                        assetNames      = new[] { HandWrapperPath, HeadWrapperPath, },
                },
        };

        BuildPipeline.BuildAssetBundles(OutputDir, builds, BuildAssetBundleOptions.None,
                BuildTarget.StandaloneWindows64);

        string bundlePath = Path.Combine(OutputDir, BundleName);

        Debug.Log(File.Exists(bundlePath)
                          ? $"CATS built: {new FileInfo(bundlePath).Length} bytes"
                          : "CATS build FAILED: no output file");

        VerifyBundle(bundlePath);

        RenderPreviews(hand, head);
    }

    // Load the built bundle the way Console does (LoadFromMemory over the
    // downloaded bytes) and prove what matters actually came through: both
    // wrappers, a spin Animator whose state carries the yaw curves, the
    // looping clip on the head cat and no colliders. The Animation module
    // was missing from this project's manifest once, which dropped the
    // controller and the clip from the bundle silently - this catches that.
    private static void VerifyBundle(string bundlePath)
    {
        if (!File.Exists(bundlePath))
        {
            Debug.LogError("CATSVERIFY: bundle missing");

            return;
        }

        AssetBundle bundle = AssetBundle.LoadFromMemory(File.ReadAllBytes(bundlePath));

        if (bundle == null)
        {
            Debug.LogError("CATSVERIFY: REJECTED (size=" + new FileInfo(bundlePath).Length + ")");

            return;
        }

        string[] roots = { "CatHand", "CatHead", };

        foreach (string rootName in roots)
        {
            GameObject prefab = bundle.LoadAsset<GameObject>(rootName);

            if (prefab == null)
            {
                // Console's own retry: name lookups miss against the
                // CatHandRiftix file name, so it walks GetAllAssetNames -
                // match by object name here so the other wrapper cannot
                // answer for this one.
                foreach (string path in bundle.GetAllAssetNames())
                {
                    GameObject g = bundle.LoadAsset<GameObject>(path);

                    if (g != null && g.name.StartsWith(rootName))
                    {
                        prefab = g;

                        break;
                    }
                }
            }

            if (prefab == null)
            {
                Debug.LogError("CATSVERIFY " + rootName + ": prefab MISSING");

                continue;
            }

            GameObject inst = Object.Instantiate(prefab);

            Transform  spin     = inst.transform.Find("Spin");
            Animator   animator = spin != null ? spin.GetComponent<Animator>() : null;
            bool       hasCtrl  = animator != null && animator.runtimeAnimatorController != null;

            // A bundle-loaded controller does not expose its layer table to
            // the editor's AnimatorController API, so read the motion clip
            // straight from the bundle instead - that is where the yaw
            // curves live. Dependencies are not listed in GetAllAssetNames,
            // so fall back to loading every clip the bundle carries.
            AnimationClip clip = bundle.LoadAsset<AnimationClip>("CatsSpin");

            if (clip == null)
            {
                foreach (AnimationClip c in bundle.LoadAllAssets<AnimationClip>())
                {
                    if (c != null)
                    {
                        clip = c;

                        break;
                    }
                }
            }

            int curves = clip != null ? AnimationUtility.GetCurveBindings(clip).Length : 0;

            AudioSource audio    = inst.GetComponentInChildren<AudioSource>();
            string      audioTxt = audio == null
                                           ? "none"
                                           : audio.clip == null
                                                     ? "NULL-clip"
                                                     : $"{audio.clip.name} {audio.clip.length:F1}s loop={audio.loop}";

            int colliders = inst.GetComponentsInChildren<Collider>(true).Length;

            string spinTxt = "no-Spin-child";

            if (animator != null)
            {
                // Best effort at a real evaluation: with the yaw curves in
                // the bundle this reports a non-zero angle after 0.4 s of
                // the 5 s turn (edit mode may refuse to evaluate - the
                // curve count above is the authoritative check).
                animator.Rebind();
                animator.Play(0);
                animator.Update(0.4f);

                spinTxt = hasCtrl && curves > 0
                                  ? $"curves={curves} animY={spin.localEulerAngles.y:F1}"
                                  : hasCtrl
                                            ? "NO-SPIN-DATA"
                                            : "NO-CONTROLLER";
            }

            Debug.Log($"CATSVERIFY {rootName}: animator={(animator != null)} controller={hasCtrl} " +
                      $"clip={(clip == null ? "MISSING" : $"{clip.name} loop={clip.isLooping} len={clip.length:F1}s")} " +
                      $"spin={spinTxt} audio={audioTxt} colliders={colliders}");

            Object.DestroyImmediate(inst);
        }

        bundle.Unload(true);
    }

    private static GameObject BuildWrapper(GameObject variant, string rootName, string wrapperPath,
            string keepCat, float targetSize, AnimatorController ctrl, bool withSong)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(wrapperPath) != null)
            AssetDatabase.DeleteAsset(wrapperPath);

        GameObject root = new(rootName);
        GameObject spin = new("Spin");

        spin.transform.SetParent(root.transform, false);

        GameObject inst = Object.Instantiate(variant, spin.transform);
        inst.name = "CatMesh";

        // The prefab sits at (-1714, 154, -156) from the scene it was
        // authored in: zero that out so the wrapper's pivot is the cats'
        // own centre instead of a kilometre away.
        inst.transform.localPosition  = Vector3.zero;
        inst.transform.localRotation = Quaternion.identity;
        inst.transform.localScale     = Vector3.one;

        // Two cats ride in the source - keep the one this wrapper is for.
        for (int i = inst.transform.childCount - 1; i >= 0; i--)
        {
            Transform child = inst.transform.GetChild(i);

            if (child.name != keepCat)
                Object.DestroyImmediate(child.gameObject);
        }

        if (inst.transform.childCount == 0)
        {
            Debug.LogError($"CATS: {rootName} found no child named '{keepCat}'");

            Object.DestroyImmediate(root);

            return null;
        }

        // Fit the cat to the target on its longest edge, keeping the
        // model's own proportions.
        Bounds bounds = Measure(inst);
        float maxDim  = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));

        if (maxDim > 0.0001f)
            inst.transform.localScale *= targetSize / maxDim;

        // Re-centre so the Spin origin is the middle of the cat: the menu
        // lifts the wrapper by half its height to sit it on a hand or a
        // crown, and the turntable spins about that middle.
        bounds = Measure(inst);
        inst.transform.position -= bounds.center;

        // A collider on a held item lets you climb your own gear - strip
        // them here and belt-and-braces at runtime with
        // asset-destroycolliders.
        foreach (Collider collider in inst.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(collider);

        // Every client runs the turntable from its own instantiate.
        Animator animator = spin.AddComponent<Animator>();
        animator.runtimeAnimatorController = ctrl;
        animator.applyRootMotion          = false;
        animator.cullingMode              = AnimatorCullingMode.AlwaysAnimate;

        // The song rides the head cat: plays on awake so every client that
        // instantiates the asset hears it the moment their copy exists,
        // with asset-playsound as the backstop (Console skips a source
        // that is already playing).
        if (withSong)
        {
            GameObject songGo = new("Song");
            songGo.transform.SetParent(root.transform, false);

            AudioSource audio = songGo.AddComponent<AudioSource>();
            audio.clip         = AssetDatabase.LoadAssetAtPath<AudioClip>(ClipPath);
            audio.playOnAwake  = true;
            audio.loop         = true;
            audio.spatialBlend = 1f;
            audio.volume       = 1f;
            audio.rolloffMode  = AudioRolloffMode.Logarithmic;
            audio.minDistance  = 2f;
            audio.maxDistance  = 30f;
            audio.dopplerLevel = 0f;

            if (audio.clip == null)
                Debug.LogError("CATS: song clip did not attach - bundle would be silent");
        }

        Bounds finalBounds = Measure(inst);

        GameObject wrapper = PrefabUtility.SaveAsPrefabAsset(root, wrapperPath);
        Object.DestroyImmediate(root);

        Debug.Log($"CATS: {rootName} bounds {finalBounds.size} (target {targetSize})");

        return wrapper;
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

    // One full turn per LoopSeconds. Mecanim reads m_LocalRotation.y/w, so
    // sample the angle densely (Euler hint curves are editor-only) - the
    // logo ships with exactly these curves and turns in game.
    private static AnimationClip BuildLoopClip()
    {
        AssetDatabase.DeleteAsset(LoopClipPath);

        AnimationClip clip = new() { frameRate = 30 };

        int frames = Mathf.RoundToInt(LoopSeconds * 30f);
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

        AssetDatabase.CreateAsset(clip, LoopClipPath);

        return clip;
    }

    // Front/side/top stills of both wrappers so orientation, fit and
    // textures can be checked without launching the game.
    private static void RenderPreviews(GameObject hand, GameObject head)
    {
        (string, GameObject)[] wrappers = { ("hand", hand), ("head", head), };

        GameObject camGo   = new("PreviewCam");
        GameObject lightGo = new("PreviewLight");

        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.06f, 0.06f, 0.08f);
        cam.fieldOfView      = 45f;
        cam.farClipPlane     = 50f;

        Light sun = lightGo.AddComponent<Light>();
        sun.type           = LightType.Directional;
        sun.intensity      = 1.3f;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f);

        RenderTexture rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new Texture2D(512, 512, TextureFormat.RGBA32, false);

        cam.targetTexture = rt;

        (string, Vector3)[] shots =
        {
                ("front", new Vector3(0f,    0.10f, -0.9f)),
                ("side",  new Vector3(0.9f,  0.10f,  0f)),
                ("top",   new Vector3(0f,    0.9f,  -0.25f)),
        };

        foreach ((string label, GameObject wrapper) in wrappers)
        {
            if (wrapper == null)
                continue;

            GameObject inst = Object.Instantiate(wrapper);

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

                File.WriteAllBytes($"{PreviewDir}\\cat_{label}_{shot}.png", tex.EncodeToPNG());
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
