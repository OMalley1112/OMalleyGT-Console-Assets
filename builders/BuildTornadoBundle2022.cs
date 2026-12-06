using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Builds the RIFTIX tornado console asset: the stylized fire tornado at
// ten metres tall standing on its base, every material slot on a URP Lit
// material carrying the FBX's own look (the embedded materials import as
// Standard, which draws magenta in game - the old builder flattened them
// to one grey material instead), colliders stripped, wrapped under a
// single "TornadoRiftix" root that Console.TornadoAnimate spins, walks
// slowly around the map and pulls the spawner in. Runs in this
// 2022.3.2f1 project so the bundle's Unity revision matches what Gorilla
// Tag accepts.
public static class BuildTornadoBundle2022
{
    private const string BundleName  = "tornado";
    private const string OutputDir   = "Assets/AssetBundleOutput";
    private const string PrefabPath  = "Assets/an_tornado.prefab";
    private const string WrapperPath = "Assets/TornadoRiftix.prefab";
    private const string MatsDir     = "Assets/tornado_mats";
    private const string PreviewDir  = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // Column height in metres - big enough to walk around, small enough
    // to stay under the forest canopy.
    private const float TargetHeight = 10f;

    // How hard the body's fire ramp glows on top of its albedo: enough
    // to read in the dark forest without blowing the funnel out white.
    private static readonly Color FireGlow = new(0.75f, 0.75f, 0.75f);

    [MenuItem("Assets/Build Tornado Bundle (2022)")]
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

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);

        if (prefab == null)
        {
            Debug.LogError("TORNADO MISSING prefab at " + PrefabPath);

            return false;
        }

        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");

        if (urpLit == null)
        {
            Debug.LogError("TORNADO cannot find URP/Lit shader");

            return false;
        }

        GameObject root = new GameObject("TornadoRiftix");
        GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);

        inst.transform.SetParent(root.transform, false);

        // What does the FBX actually carry? One line per embedded
        // material - name, shader, how many renderers use it. The
        // mapping below keys off the names.
        Dictionary<string, int> embeddedReport = new();

        foreach (Renderer renderer in inst.GetComponentsInChildren<Renderer>(true))
        {
            Material embedded = EmbeddedMaterial(renderer);
            string   key      = embedded == null
                                    ? "<null>"
                                    : embedded.name + " [" +
                                      (embedded.shader != null ? embedded.shader.name : "null") + "]";

            embeddedReport[key] = embeddedReport.TryGetValue(key, out int count) ? count + 1 : 1;
        }

        foreach (KeyValuePair<string, int> entry in embeddedReport)
            Debug.Log("TORNADO embedded: " + entry.Value + "x " + entry.Key);

        int reassigned = 0;

        foreach (Renderer renderer in inst.GetComponentsInChildren<Renderer>(true))
        {
            Material embedded = EmbeddedMaterial(renderer);

            if (embedded == null)
            {
                Debug.LogError("TORNADO no material on " + renderer.name);

                Object.DestroyImmediate(root);

                return false;
            }

            Material resolved = ResolveMaterial(embedded, urpLit);

            if (resolved == null)
            {
                Object.DestroyImmediate(root);

                return false;
            }

            if (renderer.sharedMaterial != resolved)
                reassigned++;

            renderer.sharedMaterial = resolved;
        }

        Debug.Log("TORNADO materials assigned on " + reassigned + " renderers");

        // Colliders out: the runtime sends asset-destroycolliders too,
        // but nothing should be bumpable from the first frame.
        foreach (Collider collider in inst.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(collider);

        // Ten metres tall with the base on the wrapper's origin, so the
        // ground raycast at spawn plants the foot of the column. The FBX
        // ships ~110 m off its own origin and one correction pass does not
        // always survive the prefab save, so keep nudging until the
        // measured bounds really sit on the wrapper's origin.
        Bounds bounds = Measure(inst);
        float  scale  = bounds.size.y > 0.01f ? TargetHeight / bounds.size.y : 1f;

        inst.transform.localScale *= scale;

        for (int attempt = 0; attempt < 6; attempt++)
        {
            bounds = Measure(inst);

            Vector3 delta = new(-bounds.center.x, -bounds.min.y, -bounds.center.z);

            if (delta.sqrMagnitude < 0.0001f)
                break;

            inst.transform.position += delta;

            Debug.Log("TORNADO recenter[" + attempt + "] delta=" + delta.ToString("F3") +
                      " -> bounds=" + bounds.size.ToString("F2"));
        }

        bounds = Measure(inst);

        Debug.Log("TORNADO wrapper: height=" + bounds.size.y.ToString("F2") +
                  " width=" + bounds.size.x.ToString("F2") +
                  " depth=" + bounds.size.z.ToString("F2") +
                  " center=" + bounds.center.ToString("F3") +
                  " base=" + bounds.min.y.ToString("F3"));

        GameObject wrapper = PrefabUtility.SaveAsPrefabAsset(root, WrapperPath);

        Object.DestroyImmediate(root);

        if (wrapper == null)
        {
            Debug.LogError("TORNADO wrapper save failed - bundle not built");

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
            Debug.LogError("TORNADO build FAILED: no output file");

            return false;
        }

        Debug.Log("TORNADO built: " + new FileInfo(bundlePath).Length + " bytes");

        // Previews first: loading the bundle with Unload(true) can take the
        // wrapper's assets down with it, which is what left the old shots a
        // flat background wash.
        RenderPreviews(wrapper);

        return Verify(bundlePath);
    }

    // The material the FBX itself carries for this renderer - read from
    // the source prefab, not the instance, so the grey override the old
    // builder saved into an_tornado.prefab cannot mask it.
    private static Material EmbeddedMaterial(Renderer renderer)
    {
        Renderer source = PrefabUtility.GetCorrespondingObjectFromSource(renderer);

        Material embedded = source != null ? source.sharedMaterial : null;

        return embedded != null ? embedded : renderer.sharedMaterial;
    }

    private static Material ResolveMaterial(Material embedded, Shader urpLit)
    {
        string lower = embedded.name.ToLowerInvariant();

        // The authored ramps: glow parts glow, the rest keeps its albedo.
        if (lower.Contains("emission"))
        {
            Material glow = LoadOrCreate("Assets/stylized-fire-tornado/Materials/Emission.mat", urpLit);

            EnableGlow(glow, 1f);

            return glow;
        }

        if (lower.Contains("opacity"))
            return LoadOrCreate("Assets/stylized-fire-tornado/Materials/Opacity_smooth.mat", urpLit);

        // Anything else: one shared URP Lit per embedded name, keeping
        // the FBX's own colour and texture so it reads as authored. The
        // body material carries no texture at all in the FBX - it comes
        // in flat 0.8 grey, which is what made the first build read as a
        // grey column - so it falls back to the fire ramp the pack ships,
        // cyan at the crown through yellow and orange down to the hot
        // tip, with a matching emission so it glows in the dark forest.
        string   path   = MatsDir + "/" + Sanitize(embedded.name) + ".mat";
        Material mat    = LoadOrCreate(path, urpLit);
        bool     dirty  = false;
        Texture  albedo = EmbeddedTexture(embedded);
        bool     isFire = albedo == null;

        if (isFire)
            albedo = FireRamp();

        if (albedo != null && mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") != albedo)
        {
            mat.SetTexture("_BaseMap", albedo);

            dirty = true;
        }

        // Grey only while the FBX really carries its own colour; a ramp
        // fallback wants a white tint or the fire dims to ash.
        Color color = Color.white;

        if (!isFire)
        {
            if (embedded.HasProperty("_BaseColor"))
                color = embedded.GetColor("_BaseColor");
            else if (embedded.HasProperty("_Color"))
                color = embedded.GetColor("_Color");
        }

        if (mat.HasProperty("_BaseColor") && mat.GetColor("_BaseColor") != color)
        {
            mat.SetColor("_BaseColor", color);

            dirty = true;
        }

        if (isFire)
        {
            if (mat.HasProperty("_EmissionMap") && mat.GetTexture("_EmissionMap") != albedo)
            {
                mat.SetTexture("_EmissionMap", albedo);

                dirty = true;
            }

            if (mat.HasProperty("_EmissionColor") && mat.GetColor("_EmissionColor") != FireGlow)
            {
                mat.SetColor("_EmissionColor", FireGlow);

                dirty = true;
            }

            if (!mat.IsKeywordEnabled("_EMISSION"))
            {
                mat.EnableKeyword("_EMISSION");

                dirty = true;
            }

            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }

        if (dirty)
        {
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
        }

        return mat;
    }

    private static Texture EmbeddedTexture(Material embedded)
    {
        if (embedded.HasProperty("_MainTex"))
        {
            Texture main = embedded.GetTexture("_MainTex");

            if (main != null)
                return main;
        }

        return embedded.HasProperty("_BaseMap") ? embedded.GetTexture("_BaseMap") : null;
    }

    // The pack's 1x128 vertical fire ramp - the only colour source it ships.
    private static Texture FireRamp()
    {
        Texture ramp = AssetDatabase.LoadAssetAtPath<Texture>("Assets/stylized-fire-tornado/textures/Emission.png");

        if (ramp == null)
            Debug.LogError("TORNADO fire ramp missing at textures/Emission.png");

        return ramp;
    }

    private static Material LoadOrCreate(string path, Shader urpLit)
    {
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);

        if (mat == null)
        {
            mat = new Material(urpLit);

            Directory.CreateDirectory(Path.GetDirectoryName(path));

            AssetDatabase.CreateAsset(mat, path);

            Debug.Log("TORNADO created " + path);
        }
        else if (mat.shader != urpLit)
        {
            mat.shader = urpLit;

            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
        }

        return mat;
    }

    // Fire should read as fire in the dark forest: the ramp becomes the
    // emission map so the glow carries the colour instead of washing
    // out flat white.
    private static void EnableGlow(Material mat, float intensity)
    {
        if (!mat.HasProperty("_EmissionColor"))
            return;

        if (mat.HasProperty("_BaseMap") && mat.HasProperty("_EmissionMap") &&
            mat.GetTexture("_EmissionMap") == null && mat.GetTexture("_BaseMap") != null)
            mat.SetTexture("_EmissionMap", mat.GetTexture("_BaseMap"));

        mat.SetColor("_EmissionColor", Color.white * intensity);
        mat.EnableKeyword("_EMISSION");
        mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;

        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();
    }

    private static string Sanitize(string name)
    {
        char[] chars = name.ToCharArray();

        for (int i = 0; i < chars.Length; i++)
            if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '_' && chars[i] != '-')
                chars[i] = '_';

        return new string(chars);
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
    // came through: the wrapper, URP-only shaders, textures attached,
    // no colliders left, ten metres tall.
    private static bool Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);

        if (bundle == null)
        {
            Debug.LogError("TORNADOVERIFY: could not load bundle");

            return false;
        }

        GameObject loaded = bundle.LoadAsset<GameObject>("TornadoRiftix");

        if (loaded == null)
        {
            Debug.LogError("TORNADOVERIFY: TornadoRiftix missing");

            bundle.Unload(true);

            return false;
        }

        Renderer[] renderers = loaded.GetComponentsInChildren<Renderer>(true);
        Collider[] colliders = loaded.GetComponentsInChildren<Collider>(true);

        int                  nonUrp   = 0;
        int                  textured = 0;
        Dictionary<string, int> mats  = new();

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

            string key = material == null ? "<null>" : material.name;

            mats[key] = mats.TryGetValue(key, out int count) ? count + 1 : 1;
        }

        List<string> parts = new();

        foreach (KeyValuePair<string, int> entry in mats)
            parts.Add(entry.Value + "x " + entry.Key);

        Bounds bounds = renderers.Length > 0 ? Measure(loaded) : default;

        Debug.Log("TORNADOVERIFY: renderers=" + renderers.Length +
                  " colliders=" + colliders.Length +
                  " nonURP=" + nonUrp +
                  " textured=" + textured +
                  " height=" + bounds.size.y.ToString("F2") +
                  " mats=[" + string.Join(", ", parts) + "]");

        bundle.Unload(true);

        return renderers.Length > 0 && colliders.Length == 0 && nonUrp == 0;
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

        Debug.Log("TORNADO preview inst renderers=" + shots0.Length +
                  " bounds=" + bounds.size.ToString("F2") +
                  " center=" + bounds.center.ToString("F2"));

        Vector3 mid   = bounds.center;
        float   dist  = Mathf.Max(9f, bounds.size.magnitude * 1.15f);

        (string, Vector3, Vector3)[] shots =
        {
                ("front", mid + new Vector3(0f, 0f, dist), mid),
                ("side",  mid + new Vector3(dist, 0f, 0f), mid),
                ("low",   mid + new Vector3(dist * 0.55f, -bounds.size.y * 0.42f, dist * 0.55f), mid),
        };

        foreach ((string label, Vector3 pos, Vector3 target) in shots)
            Shoot(cam, rt, tex, label, pos, target);

        Object.DestroyImmediate(inst);

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("TORNADO previews written to " + PreviewDir);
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

        File.WriteAllBytes(PreviewDir + "\\tornado_" + label + ".png", tex.EncodeToPNG());
    }
}
