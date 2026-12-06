using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Builds bundles/riftix_ssg: the DOOM Super Shotgun for the left hand.
//
// The source pack (Assets/doom-supershotgun) ships one FBX with four PBR
// maps. The build normalises it to life size, pivots it at the grip and
// points its barrel down +Z - the pose the plugin fits into your palm -
// then hangs a Sound child (the baked bang) off the wrapper so Console's
// asset-playsound has a source to fire on every shot. Nothing but this
// script and the pack has to exist to rebuild it.
//
// Markers are rendered next to the result: a red sphere sits on the grip
// (the wrapper origin the plugin lands in your palm) and a yellow sphere
// on the muzzle, so the previews show at a glance which way the barrel
// points and where the hand holds it.
public static class BuildShotgunBundle
{
    const string PackRoot   = "Assets/doom-supershotgun";
    const string FbxPath    = PackRoot + "/source/DOOM_Supershotgun_JC.fbx";
    const string AudioPath  = PackRoot + "/audio/bang.ogg";
    const string TexDir     = PackRoot + "/textures";
    const string AlbedoFile = "Supershotgun_low_DefaultMaterial_BaseColor.png";
    const string NormalFile = "Supershotgun_low_DefaultMaterial_Normal.png";
    const string MsmFile    = "Supershotgun_low_DefaultMaterial_MetallicSmoothness.png";

    const string PrefabDir  = "Assets/ssg";
    const string MatsDir    = "Assets/ssg/mats";
    const string PrefabPath = "Assets/ssg/DoomSSGRiftix.prefab";
    const string MatPath    = "Assets/ssg/mats/SSG_Supershotgun.mat";

    const string BundleName = "riftix_ssg";
    const string OutDir     = "Assets/AssetBundleOutput";
    const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // Life size, metres: muzzle to stock along the barrel.
    const float ModelLength = 0.85f;

    // Where the palm grips, as fractions of the normalised gun: back
    // from the muzzle along the barrel, and up from the bottom of the
    // bounds. 0.92/0.30 lands the hand on the wooden handle at the very
    // rear - the double barrel has no stock, so that is the grip.
    const float GripFromMuzzle = 0.92f;
    const float GripFromBottom = 0.30f;

    // +1 if the barrel points toward the far end of the longest axis,
    // -1 if it points back. Flip after checking the front preview.
    const int MuzzleSign = 1;

    // Extra roll about the barrel after the axis alignment, degrees -
    // only needed if the side preview shows the gun on its side.
    const float RollDeg = 0f;

    const float MuzzleFromGrip = GripFromMuzzle * ModelLength;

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
                AssetDatabase.CreateFolder("Assets", "ssg");
            if (AssetDatabase.IsValidFolder(MatsDir))
                AssetDatabase.DeleteAsset(MatsDir);
            AssetDatabase.CreateFolder(PrefabDir, "mats");

            DeleteIfExists(PrefabPath);

            GameObject root = BuildPrefab();
            if (root == null)
            {
                Debug.LogError("SSG: prefab failed");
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
                Debug.LogError("SSG: bundle build FAILED");
                return false;
            }

            Debug.Log("SSG: bundle built size=" + new FileInfo(built).Length);
            return Verify(built);
        }
        catch (System.Exception ex)
        {
            Debug.LogError("SSG FAILED: " + ex);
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
        // Static prop: no rig, no avatar.
        if (AssetImporter.GetAtPath(FbxPath) is ModelImporter mi &&
            mi.animationType != ModelImporterAnimationType.None)
        {
            mi.animationType = ModelImporterAnimationType.None;
            mi.SaveAndReimport();
        }

        // The pack's maps ship at 4096; the menu should not have to
        // download that for a gun held at arm's length. Albedo keeps 1024
        // (read up close), the data maps drop to 512, everything crunches.
        // The normal map becomes a true normal-map import so lighting on
        // the barrel is not wrecked, and the packed metallic/smoothness
        // stays linear.
        foreach (string path in Directory.GetFiles(TexDir, "*.png"))
        {
            string p = path.Replace('\\', '/');

            if (AssetImporter.GetAtPath(p) is not TextureImporter ti)
                continue;

            string n = Path.GetFileName(p);
            bool albedo = Has(n, "BaseColor");
            bool normal = Has(n, "Normal");
            bool data   = Has(n, "Roughness", "Metallic");

            TextureImporterType type = normal ? TextureImporterType.NormalMap
                                              : TextureImporterType.Default;
            int maxSize = albedo || normal ? 1024 : 512;
            bool srgb   = albedo;

            bool changed = false;

            if (ti.textureType != type)         { ti.textureType = type;               changed = true; }
            if (ti.maxTextureSize != maxSize)   { ti.maxTextureSize = maxSize;         changed = true; }
            if (ti.sRGBTexture != srgb)         { ti.sRGBTexture = srgb;               changed = true; }
            if (ti.textureCompression != TextureImporterCompression.Compressed)
            { ti.textureCompression = TextureImporterCompression.Compressed; changed = true; }
            if (!ti.crunchedCompression)        { ti.crunchedCompression = true;       changed = true; }

            if (changed)
                ti.SaveAndReimport();
        }

        // The bang: decompressed in memory so a shot never waits on the
        // decoder, Vorbis so it stays small in the bundle.
        if (AssetImporter.GetAtPath(AudioPath) is AudioImporter ai)
        {
            AudioImporterSampleSettings settings = ai.defaultSampleSettings;
            bool changed = false;

            if (settings.loadType != AudioClipLoadType.DecompressOnLoad)
            { settings.loadType = AudioClipLoadType.DecompressOnLoad; changed = true; }

            if (settings.compressionFormat != AudioCompressionFormat.Vorbis)
            { settings.compressionFormat = AudioCompressionFormat.Vorbis; changed = true; }

            if (changed)
            {
                ai.defaultSampleSettings = settings;
                ai.SaveAndReimport();
            }
        }
    }

    // ---------------------------------------------------------------
    // Prefab
    // ---------------------------------------------------------------

    static GameObject BuildPrefab()
    {
        GameObject inst = InstantiateUnpacked(FbxPath);
        if (inst == null)
            return null;

        // Normalise: barrel span to life size, barrel down +Z, grip on
        // the origin - the pose the plugin fits into the palm.
        Bounds before = Measure(inst);

        foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
            Debug.Log("SSG renderer: " + r.name + " type=" + r.GetType().Name +
                      " bounds=" + r.bounds.ToString("F3"));

        int axis = LongestAxis(before.size);
        float k   = ModelLength / before.size[axis];
        inst.transform.localScale *= k;

        Vector3 axisDir = AxisSign(axis, MuzzleSign);
        Quaternion q = Quaternion.Inverse(Quaternion.LookRotation(axisDir, RollUp(axisDir)));
        inst.transform.rotation = q * inst.transform.rotation;

        if (!Mathf.Approximately(RollDeg, 0f))
            inst.transform.rotation = Quaternion.AngleAxis(RollDeg, Vector3.forward) *
                                      inst.transform.rotation;

        Bounds b = Measure(inst);

        float gripZ = b.max.z - GripFromMuzzle * b.size.z;
        float gripY = b.min.y + GripFromBottom * b.size.y;
        float gripX = b.center.x;

        inst.transform.position += new Vector3(-gripX, -gripY, -gripZ);

        Bounds post = Measure(inst);
        Debug.Log("SSG diag: b.min=" + b.min.ToString("F3") + " b.max=" + b.max.ToString("F3") +
                  " b.size=" + b.size.ToString("F3") + " grip=(" + gripX.ToString("F3") + "," +
                  gripY.ToString("F3") + "," + gripZ.ToString("F3") + ") post.min=" +
                  post.min.ToString("F3") + " post.max=" + post.max.ToString("F3"));

        GameObject root = new GameObject("DoomSSGRiftix");
        inst.transform.SetParent(root.transform, true);

        StripColliders(inst);

        // Wire the pack's maps into one URP Lit material: albedo, a true
        // normal, and metallic in R with smoothness in A (the pack ships
        // them as separate grey maps - combined on disk by the staging
        // script into *_MetallicSmoothness.png).
        Material mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        mat.name = "SSG_Supershotgun";

        Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + AlbedoFile);
        Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + NormalFile);
        Texture2D msm    = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + MsmFile);

        if (albedo != null)
        {
            mat.SetTexture("_BaseMap", albedo);
            mat.SetTexture("_MainTex", albedo);
        }
        else
        {
            Debug.LogError("SSG: albedo missing at " + AlbedoFile);
        }

        if (normal != null)
        {
            mat.SetTexture("_BumpMap", normal);
            mat.SetFloat("_BumpScale", 1f);
            mat.EnableKeyword("_NORMALMAP");
        }

        if (msm != null)
        {
            mat.SetTexture("_MetallicGlossMap", msm);
            mat.SetFloat("_Metallic", 1f);
            mat.SetFloat("_Smoothness", 1f);
        }

        foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
            r.sharedMaterials = Enumerable.Repeat(mat, r.sharedMaterials.Length).ToArray();

        AssetDatabase.CreateAsset(mat, MatPath);

        // The bang rides a direct child so Console's asset-playsound
        // (Find("Sound")) finds it without a path.
        GameObject sound = new GameObject("Sound");
        sound.transform.SetParent(root.transform, false);

        AudioSource source = sound.AddComponent<AudioSource>();
        source.clip           = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioPath);
        source.playOnAwake    = false;
        source.loop           = false;
        source.spatialBlend   = 1f;
        source.volume         = 1f;
        source.minDistance    = 1.5f;
        source.maxDistance    = 30f;
        source.dopplerLevel   = 0f;
        source.priority       = 64;

        if (source.clip == null)
            Debug.LogError("SSG: bang clip missing at " + AudioPath);

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);

        Debug.Log("SSG: prefab saved length=" + ModelLength + " axis=" + axis +
                  " sign=" + MuzzleSign + " scale=" + k);
        return AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
    }

    static Vector3 AxisSign(int axis, int sign)
    {
        Vector3 v = Vector3.zero;
        v[axis]   = sign;
        return v;
    }

    // The up reference for the axis alignment: world up unless the
    // barrel points along it (then forward), so the roll stays
    // deterministic instead of FromToRotation's arbitrary axis.
    static Vector3 RollUp(Vector3 axisDir) =>
            Vector3.Cross(axisDir, Vector3.up).sqrMagnitude > 1e-6f
                    ? Vector3.up
                    : Vector3.forward;

    static int LongestAxis(Vector3 size)
    {
        if (size.x >= size.y && size.x >= size.z) return 0;
        if (size.y >= size.z)                     return 1;
        return 2;
    }

    // The pack's mesh carries loose vertices far outside the gun (a 9 m
    // tall box around a 0.85 m shotgun), so renderer bounds drag the grip
    // below the model. Measure from the vertices its triangles actually
    // use instead - that is the silhouette you can see.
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

    static GameObject InstantiateUnpacked(string fbxPath)
    {
        GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (fbx == null)
        {
            Debug.LogError("SSG: FBX missing at " + fbxPath);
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
        GameObject camGo   = new GameObject("SsgPreviewCam");
        GameObject lightGo = new GameObject("SsgPreviewLight");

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

            // Grip on the origin (red), muzzle half a metre up the barrel
            // (yellow): together they show the hand position and which
            // way the barrel points.
            Marker(inst.transform, Vector3.zero,                         new Color(0.9f, 0.15f, 0.15f));
            Marker(inst.transform, new Vector3(0f, 0f, MuzzleFromGrip),  new Color(1f, 0.9f, 0.2f));

            Bounds b = Measure(inst);
            Vector3 mid = b.center;

            Shoot(cam, rt, tex, "ssg_front", new Vector3(0f, 0f, b.max.z + 0.9f),
                  new Vector3(0f, 0f, mid.z));
            Shoot(cam, rt, tex, "ssg_side",  mid + Vector3.right * 1.1f, mid);
            Shoot(cam, rt, tex, "ssg_top",   mid + Vector3.up * 1.1f,    mid);
            Shoot(cam, rt, tex, "ssg_3q",    mid + new Vector3(0.8f, 0.45f, 0.9f), mid);

            Object.DestroyImmediate(inst);
        }

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("SSG previews written to " + PreviewDir);
    }

    static void Marker(Transform parent, Vector3 localPos, Color color)
    {
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.DestroyImmediate(sphere.GetComponent<Collider>());
        sphere.transform.SetParent(parent, false);
        sphere.transform.localPosition  = localPos;
        sphere.transform.localScale     = Vector3.one * 0.03f;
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
        Debug.Log("SSG shot: " + label + ".png");
    }

    // ---------------------------------------------------------------
    // Verify
    // ---------------------------------------------------------------

    static bool Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        if (bundle == null)
        {
            Debug.LogError("SSGVERIFY: could not load bundle");
            return false;
        }

        foreach (string n in bundle.GetAllAssetNames())
            Debug.Log("SSGVERIFY asset: " + n);

        GameObject gun = bundle.LoadAsset<GameObject>("DoomSSGRiftix");
        if (gun == null)
        {
            Debug.LogError("SSGVERIFY: DoomSSGRiftix missing");
            bundle.Unload(true);
            return false;
        }

        Transform sound = gun.transform.Find("Sound");
        AudioSource source = sound != null ? sound.GetComponent<AudioSource>() : null;
        bool hasClip = source != null && source.clip != null;

        Debug.Log("SSGVERIFY gun=" + gun.name +
                  " sound=" + (sound != null) +
                  " source=" + (source != null) +
                  " clip=" + hasClip);

        bundle.Unload(true);
        return hasClip;
    }
}
