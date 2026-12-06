using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Builds the "U MAD BRO?" keyboard sword (the keyboard-blade sword from
// the photo) and its hit wind puff into one bundle the menu spawns over
// the network:
//   riftix_kbsword
//     +- KeyboardSwordRiftix  (left-hand sword: black keyboard as the
//                              blade, engraved silver plate, brown
//                              wrapped grip, silver pommel; the baked
//                              slash swish lives on a "Sound" source the
//                              menu plays on swings)
//     +- WindRiftix           (one-shot air puff: a ring of soft additive
//                              particles that expands and fades, played on
//                              awake so a hit needs no extra command)
// Everything is primitives plus one baked engraving texture (TextPlate.png,
// "U MAD BRO?" drawn by Windows GDI) - no source art. The
// wrapper origin sits on the bounds centre (the menu lifts it into the
// palm). Runs in this 2022.3.2f1 project so the bundle's Unity revision
// matches what Gorilla Tag accepts.
public static class BuildKeyboardSwordBundle
{
    private const string WrapperPath     = "Assets/KeyboardSwordRiftix.prefab";
    private const string WindWrapperPath = "Assets/WindRiftix.prefab";

    // The engraved plate's text, baked to a png (Arial Black via Windows
    // GDI). A TextMesh's GUI/Text shader renders red or invisible in this
    // pipeline, so the words live in the texture instead.
    private const string TextPlatePath = "Assets/TextPlate.png";

    private const string SlashPath      = "Assets/KbSlash.wav";
    private const string SoftCirclePath = "Assets/KbSoftCircle.png";

    private const string BodyMatPath   = "Assets/KbBody.mat";
    private const string KeyMatPath    = "Assets/KbKey.mat";
    private const string PlateMatPath  = "Assets/KbPlate.mat";
    private const string GripMatPath   = "Assets/KbGrip.mat";
    private const string WrapMatPath   = "Assets/KbWrap.mat";
    private const string SoftMatPath   = "Assets/KbSoft.mat";
    private const string TextMatPath   = "Assets/KbText.mat";

    private const string BundleName = "riftix_kbsword";
    private const string OutputDir  = "Assets/AssetBundleOutput";

    private const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // Where the wrapped grip sits in the model's own coordinates, before
    // the wrapper recentres on its bounds - the build logs the exact
    // grip-from-bottom the menu's fit needs.
    private const float GripY = -0.232f;

    [MenuItem("Assets/Build Keyboard Sword Bundle")]
    public static void Build()
    {
        // The engraved text: the baked png must exist (PowerShell GDI
        // wrote it into Assets/ before this run).
        if (!File.Exists(TextPlatePath))
        {
            Debug.LogError("KBSWORD: TextPlate.png missing - bundle not built");

            return;
        }

        AssetDatabase.ImportAsset(TextPlatePath, ImportAssetOptions.ForceUpdate);

        Material textMat = MakeTextMaterial();

        if (textMat == null)
        {
            Debug.LogError("KBSWORD: text material failed - bundle not built");

            return;
        }

        // The slash: a swish written from scratch as a wav (no source
        // audio), baked onto the sword so every client hears the swing.
        AudioClip slash = BuildSlash();

        if (slash == null)
        {
            Debug.LogError("KBSWORD: slash clip failed to import - bundle not built");

            return;
        }

        // The wind puff's soft disc, written as a png so the additive
        // particles read as air instead of white squares.
        if (!WriteSoftCircle())
        {
            Debug.LogError("KBSWORD: soft circle failed - bundle not built");

            return;
        }

        Material bodyMat  = MakeMaterial(BodyMatPath,  new Color(0.055f, 0.055f, 0.06f), 0.1f, 0.35f);
        // Keys a touch lighter than the body so the grid reads at arm's
        // length in a dim room (the first in-game shot went almost flat).
        Material keyMat   = MakeMaterial(KeyMatPath,   new Color(0.24f, 0.24f, 0.26f),   0.05f, 0.3f);
        // Silver without going full metallic: a mirror-smooth metal with
        // no reflection probe renders black, which swallowed the engraving
        // in the first preview pass.
        Material plateMat = MakeMaterial(PlateMatPath, new Color(0.78f, 0.80f, 0.85f),   0.25f, 0.5f);
        Material gripMat  = MakeMaterial(GripMatPath,  new Color(0.28f, 0.16f, 0.09f),   0f,   0.15f);
        Material wrapMat  = MakeMaterial(WrapMatPath,  new Color(0.19f, 0.10f, 0.055f),  0f,   0.1f);
        Material softMat  = MakeSoftMaterial();

        GameObject sword = BuildSword(textMat, slash, bodyMat, keyMat, plateMat, gripMat, wrapMat);
        GameObject wind  = BuildWind(softMat);

        if (sword == null || wind == null)
        {
            Debug.LogError("KBSWORD: wrapper failed - bundle not built");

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
                        assetNames      = new[] { WrapperPath, WindWrapperPath, },
                },
        };

        BuildPipeline.BuildAssetBundles(OutputDir, builds, BuildAssetBundleOptions.None,
                BuildTarget.StandaloneWindows64);

        VerifyBundle(Path.Combine(OutputDir, BundleName));

        RenderPreviews(sword);
    }

    // The sword, built from primitives: silver pommel, brown wrapped
    // grip, engraved silver plate, then the keyboard as the blade with a
    // grid of keys on its +Z face (the side you see when you look at your
    // hand). Colliders are stripped at build time - a held collider lets
    // you climb your own gear - and the whole model is re-centred on its
    // bounds so the wrapper origin is the middle the menu's fit expects.
    private static GameObject BuildSword(Material textMat, AudioClip slash, Material bodyMat,
            Material keyMat, Material plateMat, Material gripMat, Material wrapMat)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(WrapperPath) != null)
            AssetDatabase.DeleteAsset(WrapperPath);

        GameObject root = new("KeyboardSword");

        // Pommel + collar.
        Part(PrimitiveType.Sphere, "Pommel", root.transform, new Vector3(0f, -0.334f, 0f),
                Vector3.one * 0.056f, plateMat);
        Part(PrimitiveType.Cylinder, "Collar", root.transform, new Vector3(0f, -0.298f, 0f),
                new Vector3(0.046f, 0.007f, 0.046f), plateMat);

        // Grip core + six leather wrap rings.
        Part(PrimitiveType.Cylinder, "Grip", root.transform, new Vector3(0f, GripY, 0f),
                new Vector3(0.038f, 0.0625f, 0.038f), gripMat);

        for (int i = 0; i < 6; i++)
        {
            Part(PrimitiveType.Cylinder, "Wrap" + i, root.transform,
                    new Vector3(0f, -0.286f + i * 0.019f, 0f),
                    new Vector3(0.047f, 0.0065f, 0.047f), wrapMat);
        }

        // The engraved plate: the guard band between grip and keyboard.
        Part(PrimitiveType.Cube, "Plate", root.transform, new Vector3(0f, -0.14f, 0f),
                new Vector3(0.30f, 0.062f, 0.042f), plateMat);

        // The words on both flats of the plate: thin quads carrying the
        // baked texture. A Unity Quad's front faces -Z, so the flat seen
        // from the key side (+Z) needs the 180 flip and the one seen
        // from behind (-Z) stays identity - each side reads correctly.
        // Quad aspect matches the png (1024x192 = 5.33) so the letters
        // are not stretched.
        MakePlateText(textMat, root.transform, new Vector3(0f, -0.14f, 0.0225f),
                Quaternion.Euler(0f, 180f, 0f));
        MakePlateText(textMat, root.transform, new Vector3(0f, -0.14f, -0.0225f),
                Quaternion.identity);

        // The keyboard blade: black body, key grid on the +Z face.
        const float kbBottom  = -0.109f;
        const float kbWidth   = 0.145f;
        const float kbLength  = 0.46f;
        const float kbThick   = 0.030f;

        Part(PrimitiveType.Cube, "Keyboard", root.transform,
                new Vector3(0f, kbBottom + kbLength * 0.5f, 0f),
                new Vector3(kbWidth, kbLength, kbThick), bodyMat);

        const int rows = 6;
        const int cols = 20;

        float pitchX = kbWidth / rows;
        float usable = kbLength - 0.02f;
        float pitchY = usable / cols;
        float zFace  = kbThick * 0.5f + 0.004f;

        for (int row = 0; row < rows; row++)
        {
            float x = -kbWidth * 0.5f + pitchX * (row + 0.5f);

            for (int col = 0; col < cols; col++)
            {
                float y = kbBottom + 0.01f + pitchY * (col + 0.5f);

                Part(PrimitiveType.Cube, $"Key{row}_{col}", root.transform,
                        new Vector3(x, y, zFace),
                        new Vector3(0.0195f, 0.018f, 0.008f), keyMat);
            }
        }

        // The slash swish: off by default, the menu fires it with
        // asset-playsound on a swing (the scythe's "Sound" child pattern).
        GameObject soundGo = new("Sound");
        soundGo.transform.SetParent(root.transform, false);

        AudioSource audio = soundGo.AddComponent<AudioSource>();
        audio.clip         = slash;
        audio.playOnAwake  = false;
        audio.loop         = false;
        audio.spatialBlend = 1f;
        audio.volume       = 1f;
        audio.rolloffMode  = AudioRolloffMode.Logarithmic;
        audio.minDistance  = 1.5f;
        audio.maxDistance  = 25f;
        audio.dopplerLevel = 0f;

        // Re-centre on the bounds: the menu puts this origin in your palm.
        Bounds bounds = Measure(root);

        foreach (Transform child in root.transform)
            child.position -= bounds.center;

        Bounds finalBounds = Measure(root);

        // The number the menu's fit constant needs: distance from the
        // model's bottom up to the grip once centred.
        float gripFromBottom = finalBounds.size.y * 0.5f + (GripY - bounds.center.y);

        Debug.Log($"KBSWORD: bounds {finalBounds.size} centre {finalBounds.center} " +
                  $"gripFromBottom {gripFromBottom:F4} children {root.transform.childCount}");

        GameObject wrapper = PrefabUtility.SaveAsPrefabAsset(root, WrapperPath);
        Object.DestroyImmediate(root);

        return wrapper;
    }

    // Engraved-look text: a thin quad carrying the baked "U MAD BRO?"
    // texture, cut to the plate's own face so the words fill the plate
    // the way the photo does. Aspect follows the png (1024x212) so the
    // glyphs keep their shape; no TextMesh, whose shader renders red or
    // invisible in this pipeline.
    private static void MakePlateText(Material textMat, Transform parent, Vector3 localPos,
            Quaternion localRotation)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);

        Object.DestroyImmediate(go.GetComponent<Collider>());

        go.name = "PlateText";
        go.transform.SetParent(parent, false);
        go.transform.localPosition  = localPos;
        go.transform.localRotation = localRotation;
        go.transform.localScale     = new Vector3(0.29f, 0.0599f, 1f);

        go.GetComponent<MeshRenderer>().sharedMaterial = textMat;
    }

    // URP Lit plus the baked png: Sprites/Default is a built-in shader
    // and came up magenta in game - a bundle can only ship shaders the
    // player already carries, and Gorilla Tag runs URP (the rest of the
    // sword renders because it uses URP Lit). Same colour, metallic and
    // smoothness as the plate itself; the png's white background
    // multiplies out to the plate's silver, so the quad melts into the
    // plate and only the dark glyphs read.
    private static Material MakeTextMaterial()
    {
        AssetDatabase.DeleteAsset(TextMatPath);

        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TextPlatePath);

        if (texture == null)
            return null;

        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        Material material = new(shader);

        Color plateColour = new(0.78f, 0.80f, 0.85f);

        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", plateColour);

        if (material.HasProperty("_Color"))
            material.SetColor("_Color", plateColour);

        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", 0.25f);

        if (material.HasProperty("_Smoothness"))
            material.SetFloat("_Smoothness", 0.5f);

        if (material.HasProperty("_Glossiness"))
            material.SetFloat("_Glossiness", 0.5f);

        if (material.HasProperty("_BaseMap"))
            material.SetTexture("_BaseMap", texture);

        if (material.HasProperty("_MainTex"))
            material.SetTexture("_MainTex", texture);

        AssetDatabase.CreateAsset(material, TextMatPath);

        return material;
    }

    // The hit puff: one burst of soft additive discs pushed outward from
    // the impact point, growing and fading over half a second. Plays on
    // awake, no loop - the menu destroys the asset once it has faded.
    private static GameObject BuildWind(Material softMat)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(WindWrapperPath) != null)
            AssetDatabase.DeleteAsset(WindWrapperPath);

        GameObject root  = new("Wind");
        GameObject puffGo = new("Puff");
        puffGo.transform.SetParent(root.transform, false);

        ParticleSystem ps = puffGo.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule main = ps.main;
        main.playOnAwake     = true;
        main.loop            = false;
        main.duration        = 0.5f;
        main.startLifetime   = 0.55f;
        main.startSpeed      = 0f;
        main.startSize       = 0.25f;
        main.startColor      = new Color(1f, 1f, 1f, 0.85f);
        main.maxParticles    = 48;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = 0f;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)28) });

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled   = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius    = 0.05f;

        // Radial velocity in world space: every disc flies out from the
        // impact point - the ring of air.
        ParticleSystem.VelocityOverLifetimeModule velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space   = ParticleSystemSimulationSpace.World;
        velocity.radial  = 1.6f;

        ParticleSystem.ColorOverLifetimeModule colour = ps.colorOverLifetime;
        colour.enabled = true;

        Gradient gradient = new();
        gradient.SetKeys(
                new[]
                {
                        new GradientColorKey(Color.white, 0f),
                        new GradientColorKey(Color.black, 1f),
                },
                new[]
                {
                        new GradientAlphaKey(0.85f, 0f),
                        new GradientAlphaKey(0f,    1f),
                });
        colour.color = gradient;

        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size    = new ParticleSystem.MinMaxCurve(1f,
                AnimationCurve.Linear(0f, 0.45f, 1f, 1f));

        ParticleSystemRenderer renderer = puffGo.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = softMat;
        renderer.renderMode     = ParticleSystemRenderMode.Billboard;

        GameObject wrapper = PrefabUtility.SaveAsPrefabAsset(root, WindWrapperPath);
        Object.DestroyImmediate(root);

        Debug.Log("KBSWORD: WindRiftix built");

        return wrapper;
    }

    private static GameObject Part(PrimitiveType type, string name, Transform parent,
            Vector3 localPosition, Vector3 localScale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;

        Object.DestroyImmediate(go.GetComponent<Collider>());

        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localScale    = localScale;

        go.GetComponent<Renderer>().sharedMaterial = material;

        return go;
    }

    // The sword's slash: a swish written from scratch as a wav - noise
    // through a bandpass whose centre sweeps up and closes again under a
    // fast-attack envelope, normalised so it cuts through the room.
    private static AudioClip BuildSlash()
    {
        const int   sampleRate = 44100;
        const float duration   = 0.5f;

        int      samples = Mathf.RoundToInt(sampleRate * duration);
        float[]  data    = new float[samples];
        float    lp1     = 0f;
        float    lp2     = 0f;
        float    peak    = 0f;
        System.Random rng = new(4242);

        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float u = t / duration;                       // 0..1 across the swish

            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);

            // Cutoff opens fast then closes - the blade biting the air.
            float cut = 0.03f + 0.5f * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(u, 0.7f)), 1.5f);

            lp1 += cut * (noise - lp1);
            lp2 += cut * 0.3f * (noise - lp2);

            float band = lp1 - lp2;

            // Fast attack, trailing decay: peak around a quarter in.
            float env = Mathf.Sin(Mathf.PI * Mathf.Pow(u, 0.5f));
            env *= env;

            data[i] = band * env;

            peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        }

        // Normalise to a healthy level regardless of the filter's gain.
        float gain = peak > 0.0001f ? 0.85f / peak : 1f;

        for (int i = 0; i < samples; i++)
            data[i] = Mathf.Clamp(data[i] * gain, -1f, 1f);

        byte[] wav = WavBytes(data, sampleRate);

        File.WriteAllBytes(SlashPath, wav);
        AssetDatabase.ImportAsset(SlashPath, ImportAssetOptions.ForceUpdate);

        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(SlashPath);

        Debug.Log($"KBSWORD: slash {duration:F1}s ({wav.Length} bytes) clip={(clip != null)} peak={peak:F3}");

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

    // A soft radial disc written as a png: bright centre falling to black
    // at the rim (additive particles add RGB, so the falloff lives in the
    // colour channels).
    private static bool WriteSoftCircle()
    {
        const int size = 128;

        Texture2D tex = new(size, size, TextureFormat.RGBA32, false);
        Color[]   px  = new Color[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size - 0.5f;
                float dy = (y + 0.5f) / size - 0.5f;
                float d  = Mathf.Sqrt(dx * dx + dy * dy) * 2f;   // 0 centre -> 1 rim

                float a = Mathf.Clamp01(1f - d);
                a = a * a * (3f - 2f * a);                        // smoothstep falloff

                px[y * size + x] = new Color(a, a, a, a);
            }
        }

        tex.SetPixels(px);
        tex.Apply();

        byte[] png = tex.EncodeToPNG();

        Object.DestroyImmediate(tex);

        File.WriteAllBytes(SoftCirclePath, png);
        AssetDatabase.ImportAsset(SoftCirclePath, ImportAssetOptions.ForceUpdate);

        Texture2D loaded = AssetDatabase.LoadAssetAtPath<Texture2D>(SoftCirclePath);

        Debug.Log($"KBSWORD: soft circle ({png.Length} bytes) ok={(loaded != null)}");

        return loaded != null;
    }

    private static Material MakeSoftMaterial()
    {
        AssetDatabase.DeleteAsset(SoftMatPath);

        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(SoftCirclePath);

        // URP's own particle shader in additive-transparent mode: the
        // legacy Particles/Additive is a built-in shader like Sprites/
        // Default and would land magenta in game for the same reason.
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ??
                        Shader.Find("Universal Render Pipeline/Unlit") ??
                        Shader.Find("Sprites/Default");

        Material material = new(shader);

        if (material.HasProperty("_BaseMap"))
            material.SetTexture("_BaseMap", texture);

        if (material.HasProperty("_MainTex"))
            material.SetTexture("_MainTex", texture);

        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", Color.white);

        if (material.HasProperty("_Color"))
            material.SetColor("_Color", Color.white);

        // Transparent + additive: the discs add light to whatever is
        // behind them, which is what reads as a puff of air.
        if (material.HasProperty("_Surface"))
            material.SetFloat("_Surface", 1f);

        if (material.HasProperty("_Blend"))
            material.SetFloat("_Blend", 2f);

        if (material.HasProperty("_SrcBlend"))
            material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);

        if (material.HasProperty("_DstBlend"))
            material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);

        if (material.HasProperty("_ZWrite"))
            material.SetFloat("_ZWrite", 0f);

        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHATEST_ON");
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

        AssetDatabase.CreateAsset(material, SoftMatPath);

        return material;
    }

    private static Material MakeMaterial(string assetPath, Color color, float metallic,
            float smoothness)
    {
        AssetDatabase.DeleteAsset(assetPath);

        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        Material material = new(shader);

        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);

        if (material.HasProperty("_Color"))
            material.SetColor("_Color", color);

        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", metallic);

        if (material.HasProperty("_Smoothness"))
            material.SetFloat("_Smoothness", smoothness);

        if (material.HasProperty("_Glossiness"))
            material.SetFloat("_Glossiness", smoothness);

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

    // Load the built bundle the way Console does (LoadFromMemory over the
    // downloaded bytes) and prove the pieces came through: renderers, no
    // colliders, the engraved text, the slash clip, the wind particles.
    private static void VerifyBundle(string bundlePath)
    {
        if (!File.Exists(bundlePath))
        {
            Debug.LogError("KBSWORDVERIFY: bundle missing " + bundlePath);

            return;
        }

        AssetBundle bundle = AssetBundle.LoadFromMemory(File.ReadAllBytes(bundlePath));

        if (bundle == null)
        {
            Debug.LogError("KBSWORDVERIFY: REJECTED (size=" + new FileInfo(bundlePath).Length + ")");

            return;
        }

        foreach (string rootName in new[] { "KeyboardSwordRiftix", "WindRiftix", })
        {
            GameObject prefab = bundle.LoadAsset<GameObject>(rootName);

            if (prefab == null)
            {
                foreach (string path in bundle.GetAllAssetNames())
                {
                    if (Path.GetFileNameWithoutExtension(path) != rootName)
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
                Debug.LogError("KBSWORDVERIFY " + rootName + ": prefab MISSING");

                continue;
            }

            GameObject inst = Object.Instantiate(prefab);

            int colliders = inst.GetComponentsInChildren<Collider>(true).Length;
            int renderers = inst.GetComponentsInChildren<Renderer>(true).Length;
            AudioSource audio = inst.GetComponentInChildren<AudioSource>();
            ParticleSystem particles = inst.GetComponentInChildren<ParticleSystem>();

            // The engraving: two PlateText quads whose material carries
            // the baked png (the TextMesh check is gone with the mesh).
            int plateQuads = 0;
            bool plateTex  = false;

            foreach (Transform child in inst.transform)
            {
                if (!child.name.StartsWith("PlateText"))
                    continue;

                plateQuads++;

                Material mat = child.GetComponent<Renderer>()?.sharedMaterial;

                if (mat == null)
                    continue;

                if (mat.HasProperty("_MainTex") && mat.GetTexture("_MainTex") != null)
                    plateTex = true;

                if (mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") != null)
                    plateTex = true;
            }

            string audioTxt = audio == null
                                      ? "none"
                                      : audio.clip == null
                                                ? "NULL-clip"
                                                : $"{audio.clip.name} {audio.clip.length:F2}s";

            string textTxt  = plateQuads == 0 ? "none" : $"quads={plateQuads} tex={plateTex}";
            string partsTxt;
            if (particles == null)
            {
                partsTxt = "none";
            }
            else
            {
                ParticleSystem.Burst[] bursts = new ParticleSystem.Burst[8];
                int burstCount = particles.emission.GetBursts(bursts);
                partsTxt = $"burst={burstCount} max={particles.main.maxParticles}";
            }

            Debug.Log($"KBSWORDVERIFY {rootName}: renderers={renderers} colliders={colliders} " +
                      $"audio={audioTxt} text={textTxt} particles={partsTxt}");

            Object.DestroyImmediate(inst);
        }

        bundle.Unload(true);
    }

    // Front/side/back stills of the sword so the key grid, the engraved
    // plate and the grip can be checked without launching the game.
    private static void RenderPreviews(GameObject sword)
    {
        if (sword == null)
            return;

        GameObject camGo   = new("PreviewCam");
        GameObject lightGo = new("PreviewLight");

        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.06f, 0.06f, 0.08f);
        cam.fieldOfView      = 45f;
        cam.farClipPlane     = 60f;

        Light sun = lightGo.AddComponent<Light>();
        sun.type              = LightType.Directional;
        sun.intensity         = 1.3f;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f);

        RenderTexture rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new Texture2D(512, 512, TextureFormat.RGBA32, false);

        cam.targetTexture = rt;

        GameObject inst = Object.Instantiate(sword);

        Bounds bounds = Measure(inst);
        float  dist   = Mathf.Max(1.1f, bounds.size.magnitude * 1.1f);

        (string, Vector3, Vector3)[] shots =
        {
                ("keys",  new Vector3(0f,   0.05f,  dist),            Vector3.zero),
                ("back",  new Vector3(0f,   0.05f, -dist),            Vector3.zero),
                ("side",  new Vector3(dist, 0.05f,  0f),              Vector3.zero),
                ("plate", new Vector3(0f,  -0.10f,  0.5f),            new Vector3(0f, -0.14f, 0f)),
        };

        // Warm-up render before the real shots: the first frame came out
        // a solid red wash in pass 2 while shaders were still compiling.
        cam.transform.position = new Vector3(0f, 0.05f, Mathf.Max(1.1f, 3f));
        cam.transform.rotation = Quaternion.identity;
        cam.Render();

        foreach ((string label, Vector3 pos, Vector3 target) in shots)
        {
            cam.transform.position = pos;
            cam.transform.rotation = Quaternion.LookRotation((target - pos).normalized);

            // Render twice: the first frame of a fresh camera comes out
            // a solid red silhouette while shaders warm up, so throw it
            // away and read the second.
            cam.Render();
            cam.Render();

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;

            File.WriteAllBytes($"{PreviewDir}\\kbsword_{label}.png", tex.EncodeToPNG());
        }

        Object.DestroyImmediate(inst);

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("KBSWORD: previews written to " + PreviewDir);
    }
}
