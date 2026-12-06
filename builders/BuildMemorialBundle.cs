using System.IO;
using UnityEditor;
using UnityEngine;

// Builds the OMALLEY memorial - a grave for the user's cat - into one
// bundle the menu spawns three metres ahead of you (the Travis statue's
// placement, pivot on the floor so asset-setposition lands it on the
// ground):
//   MemorialRiftix (origin at floor level, +Z faces the viewer)
//     +- Stone      (dark granite headstone with a rounded top)
//     +- Plaque     (light polished panel carrying MemorialPlaque.png:
//                    "OMALLEY", the user's own words, a paw print - the
//                    png's white background multiplies through the light
//                    material colour, so the panel reads as pale stone)
//     +- Cat        (the lowpoly cat, flat grey, sitting beside the
//                    grave facing the viewer)
//     +- Candle     (wax cylinder + emissive flame: ships without a
//                    Light component, so no runtime light cost)
//     +- Song       (AudioSource: the sad piano loop, written from
//                    scratch by gen_omalley_music.py, looping forever)
// Everything is URP Lit - built-in shaders render magenta in game. Runs
// in this 2022.3.2f1 project so the bundle's Unity revision matches
// what Gorilla Tag accepts.
public static class BuildMemorialBundle
{
    private const string CatsVariantPath = "Assets/real lowpoly cats.prefab";
    private const string PlaquePath      = "Assets/MemorialPlaque.png";
    private const string ClipPath        = "Assets/Audio/omalley_loop.wav";

    private const string WrapperPath = "Assets/MemorialRiftix.prefab";

    private const string StoneMatPath   = "Assets/MemStone.mat";
    private const string PlaqueMatPath  = "Assets/MemPlaque.mat";
    private const string CatMatPath     = "Assets/MemCat.mat";
    private const string WaxMatPath     = "Assets/MemWax.mat";
    private const string FlameMatPath   = "Assets/MemFlame.mat";

    private const string BundleName = "riftix_memorial";
    private const string OutputDir  = "Assets/AssetBundleOutput";

    private const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // Gorilla Tag scale: the marker stands about a metre tall (the
    // cowboy hat's brim is 0.36 m), the cat is a real cat beside it.
    private const float CatSize = 0.40f;

    // Which cat from the source prefab sits by the grave, and which way
    // it faces. The source cat stands upright with its head toward -X
    // (proven by CatPoseDiag), so yaw 90 turns the head to +Z: he looks
    // at the player the same way the plaque does. The cats asset spins
    // them, so their facing never mattered there.
    private const string KeepCatName = "cat12";
    private const float  CatYaw      = 90f;

    [MenuItem("Assets/Build Memorial Bundle")]
    public static void Build()
    {
        if (!File.Exists(PlaquePath))
        {
            Debug.LogError("MEMORIAL: MemorialPlaque.png missing - bundle not built");

            return;
        }

        AssetDatabase.ImportAsset(PlaquePath, ImportAssetOptions.ForceUpdate);

        if (AssetDatabase.LoadAssetAtPath<GameObject>(CatsVariantPath) == null)
        {
            Debug.LogError("MEMORIAL: cat prefab missing - bundle not built");

            return;
        }

        if (AssetDatabase.LoadAssetAtPath<AudioClip>(ClipPath) == null)
        {
            Debug.LogError("MEMORIAL: omalley_loop.wav missing - bundle not built");

            return;
        }

        Material stoneMat  = MakeMaterial(StoneMatPath,  new Color(0.40f, 0.40f, 0.43f), 0f,   0.25f);
        Material plaqueMat = MakeTextMaterial();
        Material catMat    = MakeMaterial(CatMatPath,    new Color(0.52f, 0.52f, 0.55f), 0f,   0.15f);
        Material waxMat    = MakeMaterial(WaxMatPath,    new Color(0.90f, 0.88f, 0.82f), 0f,   0.3f);
        Material flameMat  = MakeFlameMaterial();

        if (plaqueMat == null)
        {
            Debug.LogError("MEMORIAL: plaque material failed - bundle not built");

            return;
        }

        GameObject memorial = BuildMemorial(stoneMat, plaqueMat, catMat, waxMat, flameMat);

        if (memorial == null)
        {
            Debug.LogError("MEMORIAL: wrapper failed - bundle not built");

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
                        assetNames      = new[] { WrapperPath, },
                },
        };

        BuildPipeline.BuildAssetBundles(OutputDir, builds, BuildAssetBundleOptions.None,
                BuildTarget.StandaloneWindows64);

        string bundlePath = Path.Combine(OutputDir, BundleName);

        Debug.Log(File.Exists(bundlePath)
                          ? $"MEMORIAL built: {new FileInfo(bundlePath).Length} bytes"
                          : "MEMORIAL build FAILED: no output file");

        VerifyBundle(bundlePath);

        RenderPreviews(memorial);
    }

    // The grave, built from primitives with the pivot on the floor: the
    // menu sets the wrapper's position to the ground point three metres
    // ahead of you, so y = 0 must be the bottom of the base slab.
    private static GameObject BuildMemorial(Material stoneMat, Material plaqueMat, Material catMat,
            Material waxMat, Material flameMat)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(WrapperPath) != null)
            AssetDatabase.DeleteAsset(WrapperPath);

        GameObject root = new("MemorialRiftix");

        // Base slab the whole marker stands on.
        Part(PrimitiveType.Cube, "Base", root.transform, new Vector3(0f, 0.06f, 0f),
                new Vector3(0.64f, 0.12f, 0.30f), stoneMat);

        // Headstone body, then a half-cylinder rounded top: the cylinder
        // primitive is radius 0.5 / height 2 on its local Y, turned to
        // face down +Z, so scale (width, depth, width) gives a dome the
        // same width and depth as the body it caps.
        Part(PrimitiveType.Cube, "Stone", root.transform, new Vector3(0f, 0.46f, 0f),
                new Vector3(0.50f, 0.68f, 0.14f), stoneMat);

        GameObject dome = Part(PrimitiveType.Cylinder, "Dome", root.transform,
                new Vector3(0f, 0.80f, 0f), new Vector3(0.50f, 0.07f, 0.50f), stoneMat);
        dome.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

        // The plaque: pale panel on the stone's front flat (+Z is the
        // side the menu turns to face you). A quad's front faces -Z, so
        // it needs the 180 flip to look at the viewer - the same trick
        // as the keyboard sword's plate. Aspect matches the png
        // (1024x1280 = 0.8, quad 0.44 x 0.55) so the words keep shape.
        Part(PrimitiveType.Quad, "Plaque", root.transform, new Vector3(0f, 0.46f, 0.072f),
                new Vector3(0.44f, 0.55f, 1f), plaqueMat).transform.localRotation =
                Quaternion.Euler(0f, 180f, 0f);

        // The cat: one cat out of the source prefab, fitted to CatSize
        // on its longest edge, stood on the floor to the grave's left
        // and turned to face the viewer.
        GameObject cat = BuildCat(catMat);

        if (cat != null)
            cat.transform.SetParent(root.transform, false);

        // A candle on the other side of the base: wax cylinder with an
        // emissive flame. No Light component - an unlit glow sphere
        // reads as a flame without adding a runtime light per client.
        Part(PrimitiveType.Cylinder, "Candle", root.transform, new Vector3(0.24f, 0.165f, 0.09f),
                new Vector3(0.05f, 0.045f, 0.05f), waxMat);
        Part(PrimitiveType.Sphere, "Flame", root.transform, new Vector3(0.24f, 0.232f, 0.09f),
                new Vector3(0.032f, 0.045f, 0.032f), flameMat);

        // The song: plays on awake so every client that instantiates the
        // asset hears it the moment their copy exists, with
        // asset-playsound as the backstop (Console skips a source that
        // is already playing).
        GameObject songGo = new("Song");
        songGo.transform.SetParent(root.transform, false);
        songGo.transform.localPosition = new Vector3(0f, 0.5f, 0f);

        AudioSource audio = songGo.AddComponent<AudioSource>();
        audio.clip         = AssetDatabase.LoadAssetAtPath<AudioClip>(ClipPath);
        audio.playOnAwake  = true;
        audio.loop         = true;
        audio.spatialBlend = 1f;
        audio.volume       = 0.85f;
        audio.rolloffMode  = AudioRolloffMode.Logarithmic;
        audio.minDistance  = 2f;
        audio.maxDistance  = 30f;
        audio.dopplerLevel = 0f;

        if (audio.clip == null)
            Debug.LogError("MEMORIAL: song clip did not attach - bundle would be silent");

        // Colliders out: a collider on a world prop lets you climb it
        // and makes the hands shove it - belt-and-braces at runtime with
        // asset-destroycolliders too.
        foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(collider);

        Bounds bounds = Measure(root);

        Debug.Log($"MEMORIAL: bounds {bounds.size} (pivot should sit at y=0, bottom={bounds.min.y:F3})");

        GameObject wrapper = PrefabUtility.SaveAsPrefabAsset(root, WrapperPath);
        Object.DestroyImmediate(root);

        return wrapper;
    }

    // The grey cat: instantiate the source prefab, keep the one cat,
    // fit it, stand its lowest point on the floor and face it forward.
    private static GameObject BuildCat(Material catMat)
    {
        GameObject holder = new("Cat");

        GameObject inst = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(CatsVariantPath), holder.transform);

        inst.transform.localPosition  = Vector3.zero;
        inst.transform.localRotation = Quaternion.identity;
        inst.transform.localScale     = Vector3.one;

        // The prefab carries two cats - keep only the one for the grave.
        for (int i = inst.transform.childCount - 1; i >= 0; i--)
        {
            Transform child = inst.transform.GetChild(i);

            if (child.name != KeepCatName)
                Object.DestroyImmediate(child.gameObject);
        }

        if (inst.transform.childCount == 0)
        {
            Debug.LogError($"MEMORIAL: no child named '{KeepCatName}' in the cat prefab");
            Object.DestroyImmediate(holder);

            return null;
        }

        // Fit on the longest edge, keeping proportions.
        Bounds bounds = Measure(inst);
        float maxDim  = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));

        if (maxDim > 0.0001f)
            inst.transform.localScale *= CatSize / maxDim;

        inst.transform.localRotation = Quaternion.Euler(0f, CatYaw, 0f);

        // Stand it on the floor, beside the grave to the viewer's left.
        bounds = Measure(inst);
        inst.transform.position += new Vector3(-0.46f - bounds.center.x,
                -bounds.min.y, 0.05f - bounds.center.z);

        // Flat grey: the baked cat textures are the wrong colour for
        // OMALLEY, and a lowpoly cat reads cleanly in one tone.
        foreach (Renderer renderer in inst.GetComponentsInChildren<Renderer>(true))
            renderer.sharedMaterial = catMat;

        return holder;
    }

    private static GameObject Part(PrimitiveType type, string name, Transform parent,
            Vector3 localPosition, Vector3 localScale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type);

        Object.DestroyImmediate(go.GetComponent<Collider>());

        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localScale    = localScale;

        go.GetComponent<Renderer>().sharedMaterial = material;

        return go;
    }

    // URP Lit with the baked png: the png is white-backgrounded, so the
    // material's pale stone colour multiplies through and only the dark
    // words read - the panel melts into pale polished stone.
    private static Material MakeTextMaterial()
    {
        AssetDatabase.DeleteAsset(PlaqueMatPath);

        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(PlaquePath);

        if (texture == null)
            return null;

        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        Material material = new(shader);
        Color   panel     = new(0.74f, 0.73f, 0.71f);

        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", panel);

        if (material.HasProperty("_Color"))
            material.SetColor("_Color", panel);

        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", 0.1f);

        if (material.HasProperty("_Smoothness"))
            material.SetFloat("_Smoothness", 0.45f);

        if (material.HasProperty("_BaseMap"))
            material.SetTexture("_BaseMap", texture);

        if (material.HasProperty("_MainTex"))
            material.SetTexture("_MainTex", texture);

        AssetDatabase.CreateAsset(material, PlaqueMatPath);

        return material;
    }

    // The flame: URP Lit with emission on, so it glows warm without a
    // Light component riding along in the bundle.
    private static Material MakeFlameMaterial()
    {
        AssetDatabase.DeleteAsset(FlameMatPath);

        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        Material material = new(shader);

        Color warm = new(1f, 0.72f, 0.30f);

        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", warm);

        if (material.HasProperty("_Color"))
            material.SetColor("_Color", warm);

        if (material.HasProperty("_EmissionColor"))
        {
            material.SetColor("_EmissionColor", warm * 2.2f);
            material.EnableKeyword("_EMISSION");
        }

        AssetDatabase.CreateAsset(material, FlameMatPath);

        return material;
    }

    private static Material MakeMaterial(string assetPath, Color color, float metallic,
            float smoothness)
    {
        AssetDatabase.DeleteAsset(assetPath);

        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        Material material = new(shader)
        {
                color = color,
        };

        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", metallic);

        if (material.HasProperty("_Smoothness"))
            material.SetFloat("_Smoothness", smoothness);

        AssetDatabase.CreateAsset(material, assetPath);

        return material;
    }

    // Load the built bundle the way Console does (LoadFromMemory over
    // the downloaded bytes) and prove what matters came through: the
    // wrapper, the plaque texture, the looping clip, the cat and no
    // colliders.
    private static void VerifyBundle(string bundlePath)
    {
        if (!File.Exists(bundlePath))
        {
            Debug.LogError("MEMORIALVERIFY: bundle missing");

            return;
        }

        AssetBundle bundle = AssetBundle.LoadFromMemory(File.ReadAllBytes(bundlePath));

        if (bundle == null)
        {
            Debug.LogError("MEMORIALVERIFY: REJECTED (size=" + new FileInfo(bundlePath).Length + ")");

            return;
        }

        GameObject prefab = bundle.LoadAsset<GameObject>("MemorialRiftix");

        if (prefab == null)
        {
            foreach (string path in bundle.GetAllAssetNames())
            {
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
            Debug.LogError("MEMORIALVERIFY: prefab MISSING");
            bundle.Unload(true);

            return;
        }

        Renderer[]   renderers = prefab.GetComponentsInChildren<Renderer>(true);
        Collider[]   colliders = prefab.GetComponentsInChildren<Collider>(true);
        AudioSource[] audios    = prefab.GetComponentsInChildren<AudioSource>(true);

        bool plaqueTex = false;

        foreach (Renderer r in renderers)
            foreach (Material m in r.sharedMaterials)
            {
                if (m == null)
                    continue;

                if (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null &&
                    m.name.Contains("Plaque"))
                    plaqueTex = true;

                if (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null &&
                    m.name.Contains("Plaque"))
                    plaqueTex = true;
            }

        string audioTxt = "none";

        if (audios.Length > 0 && audios[0].clip != null)
            audioTxt = $"{audios[0].clip.name} {audios[0].clip.length:F1}s loop={audios[0].loop} " +
                       $"awake={audios[0].playOnAwake}";

        int cats = 0;

        foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
            if (t.name == "Cat")
                cats++;

        Debug.Log($"MEMORIALVERIFY {prefab.name}: renderers={renderers.Length} " +
                  $"colliders={colliders.Length} audio={audioTxt} plaqueTex={plaqueTex} " +
                  $"catHolders={cats}");

        bundle.Unload(true);
    }

    private static void RenderPreviews(GameObject memorial)
    {
        if (memorial == null)
            return;

        GameObject camGo   = new("PreviewCam");
        GameObject lightGo = new("PreviewLight");

        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.05f, 0.05f, 0.07f);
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

        GameObject inst = Object.Instantiate(memorial);

        Bounds bounds = Measure(inst);
        float  dist   = Mathf.Max(1.6f, bounds.size.magnitude * 1.15f);
        float  midY   = bounds.center.y;

        // The cat's own bounds, for a close-up that proves the pose:
        // upright beside the grave, facing the viewer.
        Transform catT = null;

        foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
            if (t.name == "Cat")
            {
                catT = t;

                break;
            }

        Bounds catBounds = catT != null ? Measure(catT.gameObject) : bounds;

        (string, Vector3, Vector3)[] shots =
        {
                // From +Z: the side the menu turns to you - words first.
                ("front",  new Vector3(0f,       midY,      dist),           Vector3.zero),
                ("close",  new Vector3(0f,       0.50f,     1.05f),          new Vector3(0f, 0.46f, 0f)),
                ("side",   new Vector3(dist,     midY,      0f),             Vector3.zero),
                ("three",  new Vector3(dist*0.6f, midY+0.3f, dist*0.7f),     Vector3.zero),
                ("cat",    catBounds.center + new Vector3(0.42f, 0.26f, 0.50f), catBounds.center),
        };

        // Warm-up render before the real shots: the first frame came out
        // a solid red wash while shaders were still compiling.
        cam.transform.position = new Vector3(0f, midY, dist);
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

            File.WriteAllBytes($"{PreviewDir}\\memorial_{label}.png", tex.EncodeToPNG());
        }

        Object.DestroyImmediate(inst);

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("MEMORIAL: previews written to " + PreviewDir);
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
}
