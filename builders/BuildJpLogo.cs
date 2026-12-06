using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Builds the "JurassicLogo" Console asset:
//   JurassicLogo (root, what the menu positions)
//     +- Rig     (Animator: entrance spin-pop, then looping float + turntable)
//     |    +- Logo_joind instance, fitted to 1.4 m wide, centred, upright
//     +- Song    (AudioSource with the extracted 26 s song, looped)
public static class BuildJpLogo
{
    private const string VariantPath = "Assets/Logo_joind.prefab";
    private const string WrapperPath = "Assets/JurassicLogo.prefab";
    private const string ClipPath    = "Assets/Audio/jp_logo_song.ogg";
    private const string DiffusePath = "Assets/jurassic-world-logo/Materials/Logo_joind_diffuse.tga.mat";
    private const string NormalPath  = "Assets/jurassic-world-logo/textures/Logo_joind_normal_map.tga.png";
    private const string BundleName  = "logo_joind";
    private const string OutputDir   = "Assets/AssetBundleOutput";

    private const float TargetWidth = 1.4f;   // metres, at root scale 1
    private const float InDuration  = 0.72f;  // entrance clip length
    private const float LoopSeconds = 6f;     // one full turn per loop

    private const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    [MenuItem("Assets/Build Jurassic Logo Bundle")]
    public static void Run()
    {
        GameObject variant = AssetDatabase.LoadAssetAtPath<GameObject>(VariantPath);

        if (variant == null)
        {
            Debug.Log("JPLOGO: variant prefab missing");

            return;
        }

        Material diffuse = AssetDatabase.LoadAssetAtPath<Material>(DiffusePath);
        Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath);

        if (diffuse != null && normal != null)
        {
            diffuse.SetTexture("_BumpMap", normal);
            diffuse.SetFloat("_BumpScale", 1f);
            EditorUtility.SetDirty(diffuse);
        }

        // ---- fit the mesh under a Rig node ----
        GameObject wrapper = new GameObject("JurassicLogo");
        GameObject rig    = new GameObject("Rig");
        GameObject songGo = new GameObject("Song");

        rig.transform.SetParent(wrapper.transform, false);
        songGo.transform.SetParent(wrapper.transform, false);

        GameObject inst = Object.Instantiate(variant, rig.transform);
        inst.name = "LogoMesh";
        inst.transform.localPosition    = Vector3.zero;
        inst.transform.localRotation   = Quaternion.identity;
        inst.transform.localScale      = Vector3.one;

        Bounds b = MeshBounds(inst);

        Debug.Log("JPLOGO raw bounds=" + b.size + " center=" + b.center);

        // Z-up source: the height runs along Z, so stand it up.
        if (b.size.z > b.size.y)
        {
            inst.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            b = MeshBounds(inst);
            Debug.Log("JPLOGO rotated, bounds=" + b.size);
        }

        // Fit width to TargetWidth at root scale 1.
        if (b.size.x > 0.001f)
            inst.transform.localScale = Vector3.one * (TargetWidth / b.size.x);

        b = MeshBounds(inst);

        // Centre it on the Rig origin so the menu's setposition lands on the
        // middle of the logo.
        inst.transform.localPosition -= b.center;

        b = MeshBounds(inst);
        Debug.Log("JPLOGO fitted width=" + b.size.x + " height=" + b.size.y + " depth=" + b.size.z +
                  " localScale=" + inst.transform.localScale);

        // The user's variant assigned the roughness texture as every material
        // slot; every slot gets the diffuse (colour) material instead, with
        // the normal map wired in - the metal/rough splits belong in map
        // slots, not as base colour.
        foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
        {
            Debug.Log("JPLOGO renderer=" + r.name + " submeshes=" +
                      (r.GetComponent<MeshFilter>() != null && r.GetComponent<MeshFilter>().sharedMesh != null
                               ? r.GetComponent<MeshFilter>().sharedMesh.subMeshCount
                               : 0) +
                      " mats=" + r.sharedMaterials.Length);

            Material[] mats = r.sharedMaterials;

            for (int i = 0; i < mats.Length; i++)
                mats[i] = diffuse;

            r.sharedMaterials = mats;
        }

        // ---- the song ----
        // Plays on awake: every client that instantiates the asset hears it
        // the moment their copy exists, with no command timing games (the
        // menu still sends asset-playsound as a backstop; Console skips a
        // source that is already playing).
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

        Debug.Log("JPLOGO clip=" + (audio.clip == null ? "NULL" : audio.clip.name + " " + audio.clip.length + "s"));

        // ---- animation clips ----
        AnimationClip inClip = BuildInClip();
        AnimationClip loopClip = BuildLoopClip();

        string ctrlPath = "Assets/LogoAnim.controller";

        AssetDatabase.DeleteAsset(ctrlPath);

        AnimatorController ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

        AnimatorState stateIn   = sm.AddState("in");
        AnimatorState stateLoop = sm.AddState("loop");

        stateIn.motion   = inClip;
        stateLoop.motion = loopClip;
        sm.defaultState  = stateIn;

        AnimatorStateTransition tr = stateIn.AddTransition(stateLoop);
        tr.hasExitTime    = true;
        tr.exitTime       = 1f;
        tr.duration       = 0.05f;
        tr.hasFixedDuration = true;

        Animator animator = rig.AddComponent<Animator>();
        animator.runtimeAnimatorController = ctrl;
        animator.applyRootMotion          = false;
        animator.cullingMode              = AnimatorCullingMode.AlwaysAnimate;

        // ---- save the wrapper prefab, name it for the bundle ----
        AssetDatabase.DeleteAsset(WrapperPath);

        PrefabUtility.SaveAsPrefabAsset(wrapper, WrapperPath);
        Object.DestroyImmediate(wrapper);

        AssetImporter importer = AssetImporter.GetAtPath(WrapperPath);
        importer.assetBundleName = BundleName;
        importer.SaveAndReimport();

        // ---- build ----
        Directory.CreateDirectory(OutputDir);

        BuildPipeline.BuildAssetBundles(OutputDir,
                BuildAssetBundleOptions.ChunkBasedCompression,
                BuildTarget.StandaloneWindows64);

        AssetDatabase.SaveAssets();

        FileInfo built = new FileInfo(OutputDir + "/" + BundleName);
        Debug.Log("JPLOGO bundle=" + (built.Exists ? built.Length + " bytes" : "MISSING"));

        RenderPreviews();

        Debug.Log("JPLOGO DONE");
    }

    // Tight world bounds of every renderer under a root.
    private static Bounds MeshBounds(GameObject root)
    {
        bool   has   = false;
        Bounds total = new Bounds();

        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (!has)
            {
                total = r.bounds;
                has   = true;
            }
            else
                total.Encapsulate(r.bounds);
        }

        return total;
    }

    // Entrance: scale pop 0 -> 1.12 -> 1 with a -140 degree yaw spin-in.
    private static AnimationClip BuildInClip()
    {
        AnimationClip clip = new AnimationClip { frameRate = 30 };

        AnimationCurve scale = new AnimationCurve(
                new Keyframe(0f,          0f),
                new Keyframe(0.45f,       1.12f),
                new Keyframe(0.62f,       0.96f),
                new Keyframe(InDuration,  1f));

        scale.SmoothTangents(0, 0f);
        scale.SmoothTangents(1, 0f);
        scale.SmoothTangents(2, 0f);
        scale.SmoothTangents(3, 0f);

        AnimationUtility.SetEditorCurve(clip, Binding("m_LocalScale.x"), scale);
        AnimationUtility.SetEditorCurve(clip, Binding("m_LocalScale.y"), scale);
        AnimationUtility.SetEditorCurve(clip, Binding("m_LocalScale.z"), scale);

        AddYaw(clip, InDuration, -140f, 0f, true);

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = false;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        return clip;
    }

    // Loop: one full turn per LoopSeconds plus a gentle vertical float.
    private static AnimationClip BuildLoopClip()
    {
        AnimationClip clip = new AnimationClip { frameRate = 30 };

        AddYaw(clip, LoopSeconds, 0f, 360f, false);

        const float amplitude = 0.12f;
        int        frames     = Mathf.RoundToInt(LoopSeconds * 30f);
        AnimationCurve bob    = new AnimationCurve();

        for (int i = 0; i <= frames; i++)
        {
            float t = (float)i / 30f;
            bob.AddKey(new Keyframe(t, amplitude * Mathf.Sin((Mathf.PI * 2f * t) / LoopSeconds)));
        }

        AnimationUtility.SetEditorCurve(clip, Binding("m_LocalPosition.y"), bob);

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        return clip;
    }

    // Quaternion yaw curves: Mecanim reads m_LocalRotation.y/w, so sample the
    // angle densely (Euler hint curves are editor-only).
    private static void AddYaw(AnimationClip clip, float duration, float fromDeg, float toDeg, bool easeOut)
    {
        int        frames = Mathf.RoundToInt(duration * 30f);
        AnimationCurve y   = new AnimationCurve();
        AnimationCurve w   = new AnimationCurve();

        for (int i = 0; i <= frames; i++)
        {
            float p = (float)i / frames;

            if (easeOut)
                p = 1f - Mathf.Pow(1f - p, 3f);

            float theta = Mathf.Lerp(fromDeg, toDeg, p) * 0.5f * Mathf.Deg2Rad;
            float t     = (float)i / 30f;

            y.AddKey(new Keyframe(t, Mathf.Sin(theta)));
            w.AddKey(new Keyframe(t, Mathf.Cos(theta)));
        }

        AnimationUtility.SetEditorCurve(clip, Binding("m_LocalRotation.y"), y);
        AnimationUtility.SetEditorCurve(clip, Binding("m_LocalRotation.w"), w);
    }

    // The Animator lives on Rig, so curve paths are relative to it (empty
    // path = the Animator's own transform).
    private static EditorCurveBinding Binding(string property) =>
            EditorCurveBinding.FloatCurve("", typeof(Transform), property);

    // Front and back stills so the orientation can be checked without
    // launching the game.
    private static void RenderPreviews()
    {
        GameObject logo = (GameObject)AssetDatabase.LoadAssetAtPath<GameObject>(WrapperPath);

        if (logo == null)
            return;

        GameObject inst  = Object.Instantiate(logo);
        GameObject camGo = new GameObject("PreviewCam");
        GameObject lightGo = new GameObject("PreviewLight");

        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags     = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.06f, 0.06f, 0.08f);
        cam.fieldOfView     = 45f;
        cam.farClipPlane    = 50f;

        Light sun = lightGo.AddComponent<Light>();
        sun.type        = LightType.Directional;
        sun.intensity   = 1.2f;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        RenderSettings.ambientMode     = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight   = new Color(0.45f, 0.45f, 0.45f);

        RenderTexture rt = new RenderTexture(640, 640, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new Texture2D(640, 640, TextureFormat.RGBA32, false);

        cam.targetTexture = rt;

        string[] shots = { "A", "B" };
        float[] z      = { -3.4f, 3.4f };

        for (int i = 0; i < shots.Length; i++)
        {
            cam.transform.position = new Vector3(0f, 0f, z[i]);
            cam.transform.rotation = Quaternion.Euler(0f, i == 0 ? 0f : 180f, 0f);

            cam.Render();

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, 640, 640), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;

            File.WriteAllBytes(PreviewDir + "\\jp_logo_" + shots[i] + ".png", tex.EncodeToPNG());
        }

        cam.targetTexture = null;
        Object.DestroyImmediate(inst);
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
    }
}
