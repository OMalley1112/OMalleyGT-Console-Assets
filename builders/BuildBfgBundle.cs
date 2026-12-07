using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Builds bundles/riftix_bfg: the BFG-9000 for the right hand.
//
// The source pack (Assets/bfg-9000) ships one FBX with four PBR maps and
// two authored materials - a body and a glowing energy shell. The build
// normalises the gun to life size, pivots it at the grip and points the
// muzzle down +Z - the pose the plugin fits into your palm - rebuilds
// both pack materials as URP Lit (albedo + true normal for the body,
// the emission map lit green for the energy parts), then hangs a Sound
// child (the baked blast) off the wrapper so Console's asset-playsound
// has a source to fire on every shot.
//
// Markers are rendered next to the result: a red sphere sits on the grip
// (the wrapper origin the plugin lands in your palm) and a yellow sphere
// on the muzzle, so the previews show at a glance which way it points
// and where the hand holds it.
public static class BuildBfgBundle
{
    const string PackRoot   = "Assets/bfg-9000";
    const string FbxPath    = PackRoot + "/source/bfg.fbx";
    const string AudioPath  = PackRoot + "/audio/blast.ogg";
    const string TexDir     = PackRoot + "/textures";
    const string AlbedoFile = "bfg.png";
    const string NormalFile = "bfg_n.png";
    const string EmitFile   = "bfg_e.png";

    const string PrefabDir  = "Assets/bfg";
    const string MatsDir    = "Assets/bfg/mats";
    const string PrefabPath = "Assets/bfg/BfgRiftix.prefab";
    const string BodyPath   = "Assets/bfg/mats/BFG_Body.mat";

    const string BundleName = "riftix_bfg";
    const string OutDir     = "Assets/AssetBundleOutput";
    const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // Life size, metres: muzzle to grip along the body. The BFG is a
    // hand cannon - a touch longer than the super shotgun.
    const float ModelLength = 0.9f;

    // Where the palm grips, as fractions of the normalised gun: back
    // from the muzzle along the body, and up from the bottom of the
    // bounds. This model's pistol grip sits well aft - the vent box
    // and energy housing run ahead of it - so 0.762/0.38 lands the
    // palm on the middle of the handle. Measured off the vertex
    // silhouette dump (Temp/opencode/bfg_dump.txt) and the zoomed
    // side preview: the handle spans u -0.18..-0.09 (center -0.13 of
    // the 1.13-long bounds) and bottoms out at v -0.23 of -0.34.
    // The old 0.51/0.25 guess sat 0.29 m ahead of the handle,
    // inside the body slab - the gun skewered the hand in game.
    const float GripFromMuzzle = 0.762f;
    const float GripFromBottom = 0.38f;

    // +1 if the muzzle points toward the far end of the longest axis,
    // -1 if it points back. Flip after checking the front preview:
    // with +1 the side preview showed the yellow muzzle marker sitting
    // behind the grip - the barrel ran -Z, so the fit pointed the stock
    // at the world. -1 turns the gun around: muzzle down +Z, grip
    // three-quarters back, stock to the rear.
    const int MuzzleSign = -1;

    // Extra roll about the barrel after the axis alignment, degrees -
    // only needed if the side preview shows the gun on its side.
    const float RollDeg = 0f;

    const float MuzzleFromGrip = GripFromMuzzle * ModelLength;

    // The aperture centre sits this far above the grip line - the
    // height Console's BfgMuzzleUp points the ball and flash at, kept
    // in the builder so the yellow marker lands on the green slit
    // instead of the axis at handle height.
    const float MuzzleUpFromGrip = 0.124f;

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
                AssetDatabase.CreateFolder("Assets", "bfg");
            if (AssetDatabase.IsValidFolder(MatsDir))
                AssetDatabase.DeleteAsset(MatsDir);
            AssetDatabase.CreateFolder(PrefabDir, "mats");

            DeleteIfExists(PrefabPath);

            GameObject root = BuildPrefab();
            if (root == null)
            {
                Debug.LogError("BFG: prefab failed");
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
                Debug.LogError("BFG: bundle build FAILED");
                return false;
            }

            Debug.Log("BFG: bundle built size=" + new FileInfo(built).Length);
            return Verify(built);
        }
        catch (System.Exception ex)
        {
            Debug.LogError("BFG FAILED: " + ex);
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

        // The pack ships 4K maps; the gun lives at arm's length. Albedo
        // keeps 1024 (read up close), the normal and emission maps drop
        // to 512, everything crunches. The normal map becomes a true
        // normal-map import so lighting on the shell is not wrecked.
        foreach (string file in new[] { AlbedoFile, NormalFile, EmitFile })
        {
            string p = TexDir + "/" + file;

            if (AssetImporter.GetAtPath(p) is not TextureImporter ti)
                continue;

            bool albedo = file == AlbedoFile;
            bool normal = file == NormalFile;

            TextureImporterType type = normal ? TextureImporterType.NormalMap
                                              : TextureImporterType.Default;
            int maxSize = albedo ? 1024 : 512;
            bool srgb   = albedo || file == EmitFile;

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

        // The blast: decompressed in memory so a shot never waits on the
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

        // Normalise: body span to life size, muzzle down +Z, grip on
        // the origin - the pose the plugin fits into the palm.
        Bounds before = Measure(inst);

        foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
        {
            string slots = string.Join(",", r.sharedMaterials.Select(m => m != null ? m.name : "none"));
            Debug.Log("BFG renderer: " + r.name + " type=" + r.GetType().Name +
                      " bounds=" + r.bounds.ToString("F3") + " mats=[" + slots + "]");
        }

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
        Debug.Log("BFG diag: b.min=" + b.min.ToString("F3") + " b.max=" + b.max.ToString("F3") +
                  " b.size=" + b.size.ToString("F3") + " grip=(" + gripX.ToString("F3") + "," +
                  gripY.ToString("F3") + "," + gripZ.ToString("F3") + ") post.min=" +
                  post.min.ToString("F3") + " post.max=" + post.max.ToString("F3"));

        GameObject root = new GameObject("BfgRiftix");
        inst.transform.SetParent(root.transform, true);

        StripColliders(inst);

        // Two URP Lit materials out of the pack's maps: the body gets
        // albedo + a true normal (metallic 0, half gloss - the pack's
        // own material), the energy shell gets the emission map lit
        // green so the core glows in a dark arena.
        Material body = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        body.name = "BFG_Body";

        Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + AlbedoFile);
        Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + NormalFile);
        Texture2D emit   = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + EmitFile);

        if (albedo != null)
        {
            body.SetTexture("_BaseMap", albedo);
            body.SetTexture("_MainTex", albedo);
        }
        else
        {
            Debug.LogError("BFG: albedo missing at " + AlbedoFile);
        }

        if (normal != null)
        {
            body.SetTexture("_BumpMap", normal);
            body.SetFloat("_BumpScale", 1f);
            body.EnableKeyword("_NORMALMAP");
        }

        body.SetFloat("_Metallic", 0f);
        body.SetFloat("_Smoothness", 0.5f);

        // The pack ships one mesh slot but a full emission mask (99%
        // black, green strips) - the game's "green neon around it". It
        // rides the same material: black pixels stay dark, the strips,
        // grille and dots glow green in a dark arena.
        if (emit != null)
        {
            body.SetTexture("_EmissionMap", emit);
            body.SetColor("_EmissionColor", new Color(1.1f, 1.6f, 1.1f));
            body.EnableKeyword("_EMISSION");

            // Every emissive material in this project pairs the keyword
            // with this flag: a fresh material serialises with
            // EmissiveIsBlack (its default emission colour is black)
            // and the save path strips _EMISSION while that flag stands.
            body.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        else
        {
            Debug.LogError("BFG: emission map missing at " + EmitFile);
        }

        AssetDatabase.CreateAsset(body, BodyPath);

        // Every slot takes the one material - the FBX split the mesh on
        // its DCC material names but both came through as a single
        // art_weapons_bfg_bfg slot.
        foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
        {
            Material[] slots = r.sharedMaterials;

            for (int i = 0; i < slots.Length; i++)
            {
                Debug.Log("BFG slot: renderer=" + r.name + " i=" + i +
                          " was=" + (slots[i] != null ? slots[i].name : "none"));
                slots[i] = body;
            }

            r.sharedMaterials = slots;
        }

        // The blast rides a direct child so Console's asset-playsound
        // (Find("Sound")) finds it without a path.
        GameObject sound = new GameObject("Sound");
        sound.transform.SetParent(root.transform, false);

        AudioSource source = sound.AddComponent<AudioSource>();
        source.clip           = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioPath);
        source.playOnAwake    = false;
        source.loop           = false;
        source.spatialBlend   = 1f;
        source.volume         = 1f;
        source.minDistance    = 2f;
        source.maxDistance    = 40f;
        source.dopplerLevel   = 0f;
        source.priority       = 64;

        if (source.clip == null)
            Debug.LogError("BFG: blast clip missing at " + AudioPath);

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);

        Debug.Log("BFG: prefab saved length=" + ModelLength + " axis=" + axis +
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

    // The pack's mesh may carry loose vertices far outside the gun, so
    // renderer bounds drag the grip off the model. Measure from the
    // vertices its triangles actually use instead - that is the
    // silhouette you can see.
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
            Debug.LogError("BFG: FBX missing at " + fbxPath);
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
        GameObject camGo   = new GameObject("BfgPreviewCam");
        GameObject lightGo = new GameObject("BfgPreviewLight");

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

            // Grip on the origin (red), aperture at the muzzle face
            // (yellow): together they show the hand position and
            // which way the muzzle points. The grip marker is fat on
            // purpose - it sits inside the handle geometry and has to
            // peek out of the side views.
            Marker(inst.transform, Vector3.zero,                                           new Color(0.9f, 0.15f, 0.15f), 0.05f);
            Marker(inst.transform, new Vector3(0f, MuzzleUpFromGrip, MuzzleFromGrip),      new Color(1f, 0.9f, 0.2f),      0.04f);

            Bounds b = Measure(inst);
            Vector3 mid = b.center;

            Shoot(cam, rt, tex, "bfg_front", new Vector3(0f, 0f, b.max.z + 0.9f),
                  new Vector3(0f, 0f, mid.z));
            Shoot(cam, rt, tex, "bfg_side",  mid + Vector3.right * 1.2f, mid);
            Shoot(cam, rt, tex, "bfg_side2", mid + Vector3.left * 1.2f,  mid);
            Shoot(cam, rt, tex, "bfg_top",   mid + Vector3.up * 1.2f,    mid);
            Shoot(cam, rt, tex, "bfg_3q",    mid + new Vector3(0.85f, 0.5f, 0.95f), mid);

            Object.DestroyImmediate(inst);
        }

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("BFG previews written to " + PreviewDir);
    }

    static void Marker(Transform parent, Vector3 localPos, Color color, float size)
    {
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.DestroyImmediate(sphere.GetComponent<Collider>());
        sphere.transform.SetParent(parent, false);
        sphere.transform.localPosition  = localPos;
        sphere.transform.localScale     = Vector3.one * size;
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
        Debug.Log("BFG shot: " + label + ".png");
    }

    // ---------------------------------------------------------------
    // Verify
    // ---------------------------------------------------------------

    static bool Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        if (bundle == null)
        {
            Debug.LogError("BFGVERIFY: could not load bundle");
            return false;
        }

        foreach (string n in bundle.GetAllAssetNames())
            Debug.Log("BFGVERIFY asset: " + n);

        GameObject gun = bundle.LoadAsset<GameObject>("BfgRiftix");
        if (gun == null)
        {
            Debug.LogError("BFGVERIFY: BfgRiftix missing");
            bundle.Unload(true);
            return false;
        }

        Transform sound = gun.transform.Find("Sound");
        AudioSource source = sound != null ? sound.GetComponent<AudioSource>() : null;
        bool hasClip = source != null && source.clip != null;

        bool hasEmission = false;
        foreach (Renderer r in gun.GetComponentsInChildren<Renderer>(true))
            hasEmission |= r.sharedMaterials.Any(m => m != null && m.IsKeywordEnabled("_EMISSION") &&
                                                      m.GetTexture("_EmissionMap") != null);

        Debug.Log("BFGVERIFY gun=" + gun.name +
                  " sound=" + (sound != null) +
                  " source=" + (source != null) +
                  " clip=" + hasClip +
                  " emission=" + hasEmission);

        bundle.Unload(true);
        return hasClip && hasEmission;
    }
}
