using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Video;

// Builds the "2026 Peak" console asset:
//
//   PeakRiftix (root - what asset-spawn positions)
//     +- Stage            (PeakAnimate breathes/sways this, never the root,
//     |                    so a resent asset-setrotation cannot fight it)
//     |    +- Screen      (portrait 0.96 x 1.44 quad, poster texture, and
//     |    |               the VideoPlayer that paints peak2026.mp4 frames
//     |    |               straight onto its _BaseMap - Direct-mode audio,
//     |    |               same wiring as the TikTok picture's screen)
//     |    +- Logo        (the RIFTIX peak logo, floating above the screen
//     |    |               and behind the ring so cards pass in front)
//     |    +- Cards       (orbit container)
//     |         +- Card01..Card16 (the sixteen poster crops on a 1 m ring
//     |                           in the screen's plane, facing the viewer)
//
// Every material is URP Unlit with the transparent surface: the menu
// fades the whole asset out through _BaseColor alpha on a
// MaterialPropertyBlock (PeakAnimate / RemovePeak), which never works on
// an opaque material. The screen's VideoPlayer targets _BaseMap
// explicitly - a lone _MainTex write lands in a slot the URP shader
// never samples, which is the blank-panel bug SetTextureURL documents.
// Runs in this 6000.2.9f1 project so the bundle's Unity revision
// matches what Gorilla Tag runs.
public static class BuildPeakBundle
{
    private const string BundleName  = "peak2026";
    private const string OutputDir   = "Assets/AssetBundleOutput";
    private const string WrapperPath = "Assets/PeakRiftix.prefab";
    private const string MatsDir     = "Assets/peak_mats";
    private const string PreviewDir  = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    private const string LogoTexturePath   = "Assets/peak_assets/peak_logo.png";
    private const string PosterTexturePath = "Assets/peak_assets/peak_poster.png";
    private const string CardsDir          = "Assets/peak_assets/cards";

    // Screen: portrait 2:3 to match the 576 x 864 video, 0.96 x 1.44 m at
    // scale 1 - about 27 degrees tall at the 3 m spawn distance.
    private const float ScreenWidth  = 0.96f;
    private const float ScreenHeight = 1.44f;

    // Cards: the 576 x 461 montage crops at their own aspect, 0.62 m wide.
    private const float CardWidth  = 0.62f;
    private const float CardHeight = 0.62f * 461f / 576f;

    // Ring radius in the screen's plane: wide enough that a card at the
    // top or bottom clears the screen edge (0.72 m), tight enough that
    // the whole asset stays inside the 3 m fusion budget.
    private const float RingRadius = 1.00f;

    // The logo floats above the screen and behind the ring (negative z),
    // so cards crossing the top pass in front of it instead of fighting
    // it for the same pixels.
    private const float LogoSize = 0.75f;
    private const float LogoY    = 1.30f;
    private const float LogoZ    = -0.30f;

    private const int CardCount = 16;

    [MenuItem("Assets/Build Peak Bundle")]
    public static void Build()
    {
        bool ok = BuildBundle();

        if (Application.isBatchMode)
            EditorApplication.Exit(ok ? 0 : 1);
    }

    public static void BuildBatch()
    {
        bool ok = BuildBundle();

        EditorApplication.Exit(ok ? 0 : 1);
    }

    private static bool BuildBundle()
    {
        AssetDatabase.Refresh();

        Shader urpUnlit = Shader.Find("Universal Render Pipeline/Unlit");

        if (urpUnlit == null)
        {
            Debug.LogError("PEAK cannot find URP/Unlit shader");

            return false;
        }

        Texture logo   = LoadTexture(LogoTexturePath);
        Texture poster = LoadTexture(PosterTexturePath);

        if (logo == null || poster == null)
            return false;

        // The poster is what the screen shows before the stream paints
        // its first frame (and again after it stops): the logo centred
        // on black at the video's own 2:3 aspect.
        Material screenMat = MakeUnlit(MatsDir + "/Screen.mat", urpUnlit, poster);
        Material logoMat   = MakeUnlit(MatsDir + "/Logo.mat",   urpUnlit, logo);

        if (screenMat == null || logoMat == null)
            return false;

        GameObject root  = new GameObject("PeakRiftix");
        GameObject stage = new GameObject("Stage");

        stage.transform.SetParent(root.transform, false);

        // ---- Screen ---------------------------------------------------
        GameObject screen = GameObject.CreatePrimitive(PrimitiveType.Quad);

        screen.name = "Screen";
        screen.transform.SetParent(stage.transform, false);
        screen.transform.localPosition = Vector3.zero;
        screen.transform.localRotation = Quaternion.identity;
        screen.transform.localScale    = new Vector3(ScreenWidth, ScreenHeight, 1f);

        Renderer screenRenderer = screen.GetComponent<Renderer>();

        screenRenderer.sharedMaterial = screenMat;

        // The stream: MaterialOverride repaints the chosen property on
        // this renderer's material every frame. _BaseMap is the slot URP
        // Unlit actually samples. Direct audio keeps the song playing
        // without hanging an AudioSource on the screen (park.mp4's
        // proven path), looped so the drop does not run out.
        VideoPlayer video = screen.AddComponent<VideoPlayer>();

        video.renderMode              = VideoRenderMode.MaterialOverride;
        video.targetMaterialRenderer  = screenRenderer;
        video.targetMaterialProperty  = "_BaseMap";
        video.audioOutputMode         = VideoAudioOutputMode.Direct;
        video.controlledAudioTrackCount = 1;
        video.playOnAwake             = false;
        video.isLooping               = true;
        video.SetDirectAudioVolume(0, 1f);
        video.SetDirectAudioMute(0, false);

        // ---- Logo -----------------------------------------------------
        GameObject logoGo = GameObject.CreatePrimitive(PrimitiveType.Quad);

        logoGo.name = "Logo";
        logoGo.transform.SetParent(stage.transform, false);
        logoGo.transform.localPosition = new Vector3(0f, LogoY, LogoZ);
        logoGo.transform.localRotation = Quaternion.identity;
        logoGo.transform.localScale    = new Vector3(LogoSize, LogoSize, 1f);

        logoGo.GetComponent<Renderer>().sharedMaterial = logoMat;

        // ---- Cards ----------------------------------------------------
        GameObject cards = new GameObject("Cards");

        cards.transform.SetParent(stage.transform, false);
        cards.transform.localPosition = Vector3.zero;
        cards.transform.localRotation = Quaternion.identity;

        for (int i = 0; i < CardCount; i++)
        {
            string index = (i + 1).ToString("D2");
            Texture cardTexture = LoadTexture(CardsDir + "/card" + index + ".png");

            if (cardTexture == null)
            {
                Debug.LogError("PEAK missing card texture card" + index + ".png");

                Object.DestroyImmediate(root);

                return false;
            }

            Material cardMat = MakeUnlit(MatsDir + "/Card" + index + ".mat", urpUnlit, cardTexture);

            if (cardMat == null)
            {
                Object.DestroyImmediate(root);

                return false;
            }

            GameObject card = GameObject.CreatePrimitive(PrimitiveType.Quad);

            card.name = "Card" + index;
            card.transform.SetParent(cards.transform, false);

            // Card 01 starts at the top of the ring; the rest step around
            // clockwise in 22.5 degree hops. The menu's orbit rotates the
            // Cards container and counter-rotates each card, so these
            // angles are only the slots.
            float angle = (90f - i * (360f / CardCount)) * Mathf.Deg2Rad;

            card.transform.localPosition = new Vector3(Mathf.Cos(angle) * RingRadius,
                                                       Mathf.Sin(angle) * RingRadius,
                                                       0f);
            card.transform.localRotation = Quaternion.identity;
            card.transform.localScale    = new Vector3(CardWidth, CardHeight, 1f);

            card.GetComponent<Renderer>().sharedMaterial = cardMat;
        }

        // Colliders out: nothing here should be bumpable, and the menu
        // sends asset-destroycolliders anyway.
        foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(collider);

        Bounds bounds = Measure(root);

        Debug.Log("PEAK wrapper: height=" + bounds.size.y.ToString("F2") +
                  " width=" + bounds.size.x.ToString("F2") +
                  " depth=" + bounds.size.z.ToString("F2") +
                  " base=" + bounds.min.y.ToString("F3"));

        GameObject wrapper = PrefabUtility.SaveAsPrefabAsset(root, WrapperPath);

        Object.DestroyImmediate(root);

        if (wrapper == null)
        {
            Debug.LogError("PEAK wrapper save failed - bundle not built");

            return false;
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

        if (!File.Exists(bundlePath))
        {
            Debug.LogError("PEAK build FAILED: no output file");

            return false;
        }

        Debug.Log("PEAK built: " + new FileInfo(bundlePath).Length + " bytes");

        RenderPreviews(wrapper);

        return Verify(bundlePath);
    }

    // One transparent URP Unlit per slot, carrying its own texture.
    // Surface/blend/queue are stamped every run so a material left over
    // from an earlier (opaque) attempt comes back to transparent.
    private static Material MakeUnlit(string path, Shader shader, Texture texture)
    {
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);

        if (mat == null)
        {
            mat = new Material(shader);

            Directory.CreateDirectory(Path.GetDirectoryName(path));

            AssetDatabase.CreateAsset(mat, path);

            Debug.Log("PEAK created " + path);
        }

        mat.SetOverrideTag("RenderType", "Transparent");
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 0f);
        mat.SetFloat("_AlphaClip", 0f);
        mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.EnableKeyword("_BLEND_ALPHA");
        mat.DisableKeyword("_ALPHATEST_ON");
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", Color.white);

        if (texture != null && mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") != texture)
            mat.SetTexture("_BaseMap", texture);

        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();

        return mat;
    }

    private static Texture LoadTexture(string path)
    {
        Texture texture = AssetDatabase.LoadAssetAtPath<Texture>(path);

        if (texture == null)
        {
            Debug.LogError("PEAK missing texture at " + path);

            return null;
        }

        // The card crops are 576 x 461 - odd height. A ToNearest import
        // would squash them onto a square and every poster would show
        // stretched, so pin NPOT handling to None.
        if (AssetImporter.GetAtPath(path) is TextureImporter importer &&
            importer.npotScale != TextureImporterNPOTScale.None)
        {
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.SaveAndReimport();
        }

        return texture;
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

    // Load the built bundle the way Console does and prove what matters
    // came through: the Stage/Screen/Logo/Cards tree, a VideoPlayer wired
    // for MaterialOverride on _BaseMap with Direct audio, all sixteen
    // cards, URP-only shaders, textures attached, no colliders.
    private static bool Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);

        if (bundle == null)
        {
            Debug.LogError("PEAKVERIFY: could not load bundle");

            return false;
        }

        GameObject loaded = bundle.LoadAsset<GameObject>("PeakRiftix");

        if (loaded == null)
        {
            Debug.LogError("PEAKVERIFY: PeakRiftix missing");

            bundle.Unload(true);

            return false;
        }

        Transform stage  = loaded.transform.Find("Stage");
        Transform screen = stage != null ? stage.Find("Screen") : null;
        Transform logo   = stage != null ? stage.Find("Logo")   : null;
        Transform cards  = stage != null ? stage.Find("Cards")  : null;

        int cardCount = cards != null ? cards.childCount : 0;

        VideoPlayer video = screen != null ? screen.GetComponent<VideoPlayer>() : null;

        bool videoOk = video != null &&
                       video.renderMode == VideoRenderMode.MaterialOverride &&
                       video.targetMaterialProperty == "_BaseMap" &&
                       video.targetMaterialRenderer != null &&
                       video.audioOutputMode == VideoAudioOutputMode.Direct &&
                       video.controlledAudioTrackCount == 1 &&
                       video.playOnAwake == false &&
                       video.isLooping;

        Renderer[] renderers = loaded.GetComponentsInChildren<Renderer>(true);
        Collider[] colliders = loaded.GetComponentsInChildren<Collider>(true);

        int nonUrp   = 0;
        int textured = 0;

        foreach (Renderer renderer in renderers)
        {
            Material material = renderer.sharedMaterial;

            if (material == null || material.shader == null ||
                !material.shader.name.StartsWith("Universal Render Pipeline"))
            {
                nonUrp++;
            }
            else if (material.HasProperty("_BaseMap") && material.GetTexture("_BaseMap") != null)
            {
                textured++;
            }
        }

        Bounds bounds = renderers.Length > 0 ? Measure(loaded) : default;

        Debug.Log("PEAKVERIFY: stage=" + (stage != null) +
                  " screen=" + (screen != null) +
                  " logo=" + (logo != null) +
                  " cards=" + cardCount +
                  " video=" + videoOk +
                  " renderers=" + renderers.Length +
                  " colliders=" + colliders.Length +
                  " nonURP=" + nonUrp +
                  " textured=" + textured +
                  " size=" + bounds.size.x.ToString("F2") + "x" + bounds.size.y.ToString("F2"));

        bundle.Unload(true);

        return stage != null && screen != null && logo != null &&
               cardCount == CardCount && videoOk &&
               renderers.Length == CardCount + 2 &&
               colliders.Length == 0 && nonUrp == 0 &&
               textured == CardCount + 2;
    }

    private static void RenderPreviews(GameObject wrapper)
    {
        if (wrapper == null)
            return;

        GameObject camGo   = new GameObject("PreviewCam");
        GameObject lightGo = new GameObject("PreviewLight");

        Camera cam = camGo.AddComponent<Camera>();

        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.35f, 0.42f, 0.55f);
        cam.fieldOfView      = 45f;
        cam.farClipPlane     = 80f;

        Light sun = lightGo.AddComponent<Light>();

        sun.type               = LightType.Directional;
        sun.intensity          = 1.3f;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.55f);

        RenderTexture rt = new RenderTexture(640, 640, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new Texture2D(640, 640, TextureFormat.RGBA32, false);

        cam.targetTexture = rt;

        GameObject inst   = Object.Instantiate(wrapper);
        Renderer[] shots0 = inst.GetComponentsInChildren<Renderer>(true);
        Bounds     bounds = shots0.Length > 0 ? Measure(inst) : default;

        Debug.Log("PEAK preview inst renderers=" + shots0.Length +
                  " bounds=" + bounds.size.ToString("F2"));

        Vector3 mid  = bounds.center;
        float   dist = Mathf.Max(9f, bounds.size.magnitude * 1.15f);

        (string, Vector3, Vector3)[] shots =
        {
                ("front", mid + new Vector3(0f, 0f, dist), mid),
                ("side",  mid + new Vector3(dist, 0f, 0f), mid),
                ("low",   mid + new Vector3(dist * 0.55f, -bounds.size.y * 0.42f, dist * 0.55f), mid),
        };

        foreach (var (label, pos, target) in shots)
            Shoot(cam, rt, tex, label, pos, target);

        Object.DestroyImmediate(inst);

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("PEAK previews written to " + PreviewDir);
    }

    private static void Shoot(Camera cam, RenderTexture rt, Texture2D tex,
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

        File.WriteAllBytes(PreviewDir + "\\peak_" + label + ".png", tex.EncodeToPNG());
    }
}
