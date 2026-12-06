using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// Builds the Mahoraga console asset: the JJK Eight-Handled Sword Divergent
// Sila Divine General standing four metres tall with its feet on the floor,
// every material slot on one URP Lit material carrying the model's own albedo
// atlas (the FBX imports untextured, which draws magenta in game), colliders
// stripped, and a baked one-shot AudioSource named "Sound" holding a
// synthesised dharma-wheel strike - played when a player lands a hit.
//
// The wheel itself is the "ring" bone (mesh 5_ring_1.0_0_0): it is spun at
// runtime from Console.MahoragaAnimate, not here. Runs in this 2022.3.2f1
// project so the bundle's Unity revision matches what Gorilla Tag accepts.
public static class BuildMahoragaBundle
{
    private const string FbxPath =
            "Assets/jjk-mahoraga-v3-by-o-dv89-o/source/untitled.fbx";

    private const string TexturePath =
            "Assets/jjk-mahoraga-v3-by-o-dv89-o/textures/T_CN_240_00_Body_CX.png";

    private const string ClipPath = "Assets/Audio/mahoraga_ring.wav";

    private const string WrapperPath = "Assets/MahoragaRiftix.prefab";
    private const string BundleName  = "mahoraga";
    private const string OutputDir   = "Assets/AssetBundleOutput";
    private const string MatsDir     = "Assets/maho_mats";
    private const string PreviewDir  = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // Standing height in metres. The raw import measures 4.27 m; four
    // metres reads as a boss a Gorilla Tag player has to look up at
    // without towering out of the room.
    private const float TargetHeight = 4.0f;

    // Tuned from the preview renders: 0 = whatever the FBX ships with.
    private const float Yaw = 0f;

    // Resting tilt of the head wheel, in degrees: tipped forward about
    // the model's right axis so the front edge dips onto the crown the
    // way the reference pose has it, instead of sitting dead level. The
    // spin axis lives in bone space, so the wheel still turns about its
    // own (now tilted) normal at runtime.
    private const float WheelTilt = 25f;

    [MenuItem("Assets/Build Mahoraga Bundle")]
    public static void Build()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath) == null)
        {
            Debug.LogError("MAHO: FBX missing - bundle not built");

            return;
        }

        if (AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath) == null)
        {
            Debug.LogError("MAHO: texture missing - bundle not built");

            return;
        }

        // The atlas ships at 4K (12.7 MB): cap it so the bundle stays
        // download-friendly, since Console pulls it over http every session.
        CapTexture(TexturePath, 2048);

        if (AssetDatabase.IsValidFolder(MatsDir))
            AssetDatabase.DeleteAsset(MatsDir);

        AssetDatabase.CreateFolder("Assets", "maho_mats");

        if (AssetDatabase.LoadAssetAtPath<GameObject>(WrapperPath) != null)
            AssetDatabase.DeleteAsset(WrapperPath);

        GameObject root = new("MahoragaRiftix");

        BuildFigure(root.transform);

        // Colliders out: a collider on a world prop lets you climb it and
        // makes the hands shove it. Hit detection runs off renderer bounds
        // instead, so nothing is lost - belt-and-braces at runtime with
        // asset-destroycolliders too.
        foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(collider);

        Bounds bounds = Measure(root);

        Debug.Log($"MAHO: root bounds {bounds.size} centre {bounds.center} " +
                  $"(pivot should sit at y=0, bottom={bounds.min.y:F3})");

        AssetDatabase.SaveAssets();

        GameObject wrapper = PrefabUtility.SaveAsPrefabAsset(root, WrapperPath);
        Object.DestroyImmediate(root);

        if (wrapper == null)
        {
            Debug.LogError("MAHO: wrapper save failed - bundle not built");

            return;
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

        Debug.Log(File.Exists(bundlePath)
                          ? $"MAHO built: {new FileInfo(bundlePath).Length} bytes"
                          : "MAHO build FAILED: no output file");

        VerifyBundle(bundlePath);

        RenderPreviews(wrapper);
    }

    // Instantiate the FBX under a named holder, hand it a URP material
    // carrying the atlas, stand it up at the target height, centre it with
    // its feet at y = 0, and hang the one-shot strike off it.
    private static void BuildFigure(Transform root)
    {
        GameObject holder = new("Mahoraga");
        holder.transform.SetParent(root, false);

        GameObject inst = Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath), holder.transform);

        inst.transform.localPosition = Vector3.zero;
        inst.transform.localRotation = Quaternion.identity;
        inst.transform.localScale    = Vector3.one;

        FixMaterials(inst);

        foreach (Collider collider in inst.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(collider);

        // Fit on standing height, keeping proportions.
        Bounds bounds = Measure(inst);

        if (bounds.size.y > 0.0001f)
            inst.transform.localScale *= TargetHeight / bounds.size.y;

        inst.transform.localRotation = Quaternion.Euler(0f, Yaw, 0f);

        // Centre the figure in its holder, feet on the floor.
        bounds = Measure(inst);
        inst.transform.localPosition +=
                new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);

        holder.transform.localPosition = Vector3.zero;

        // Wheel pose: tip it forward so it rests on the crown like the
        // reference instead of floating level.
        Transform ringBone = FindDeep(inst.transform, "ring");

        if (ringBone != null)
            ringBone.rotation = Quaternion.AngleAxis(WheelTilt, Vector3.right) *
                                ringBone.rotation;
        else
            Debug.LogError("MAHO: ring bone missing - wheel pose not applied");

        // Body pose: bring the arms down out of the stiff A-pose the FBX
        // ships with, so it stands like the other players instead of a
        // mannequin with its arms stuck out. The rig's L is anatomical
        // left (-X), so each arm flares toward its own side: L = -1.
        PoseArmDown(inst.transform, "L arm", "L elbow", "L hand", -1f);
        PoseArmDown(inst.transform, "R arm", "R elbow", "R hand", 1f);

        // Sound hangs off the wrapper ROOT, not the holder: PlayAudioSource
        // resolves with transform.Find, which only sees direct children.
        AddStrikeSound(root);

        Debug.Log($"MAHO: height {Measure(inst).size.y:F2} yaw={Yaw} " +
                  $"renderers={inst.GetComponentsInChildren<Renderer>(true).Length}");
    }

    // Bring one arm down out of the A-pose: aim the upper arm from
    // shoulder towards elbow down along the body with a small outward
    // flare (so the hands clear the hakama), then tip the forearm
    // slightly forward for a natural hang. FromToRotation is used so it
    // never matters which way the bones' local axes point - it just
    // computes the minimal rotation between two directions. Rotating a
    // bone carries every child with it, so hand and fingers follow.
    private static void PoseArmDown(Transform root, string armName, string elbowName,
                                    string handName, float side)
    {
        Transform arm   = FindDeep(root, armName);
        Transform elbow = FindDeep(root, elbowName);
        Transform hand  = FindDeep(root, handName);

        if (arm == null || elbow == null || hand == null)
        {
            Debug.LogError($"MAHO: arm bones missing - {armName}/{elbowName}/{handName}");

            return;
        }

        Vector3 upper = elbow.position - arm.position;

        if (upper.sqrMagnitude < 1e-6f)
            return;

        // Down the body, flared ~10 degrees out from vertical.
        Vector3 upperTarget = new(0.18f * side, -1f, 0f);

        arm.rotation = Quaternion.FromToRotation(upper.normalized, upperTarget.normalized) *
                       arm.rotation;

        // Read the forearm AFTER the upper arm moved (world transforms
        // refresh on access), then hang it down with a slight forward
        // bend - a dead-straight arm still reads as a mannequin.
        Vector3 fore = hand.position - elbow.position;

        if (fore.sqrMagnitude < 1e-6f)
            return;

        Vector3 foreTarget = new(0.06f * side, -0.97f, 0.24f);

        elbow.rotation = Quaternion.FromToRotation(fore.normalized, foreTarget.normalized) *
                         elbow.rotation;

        Debug.Log($"MAHO: posed {armName} down (upper {upper.normalized} -> " +
                  $"{upperTarget.normalized}, forearm {fore.normalized} -> " +
                  $"{foreTarget.normalized})");
    }

    // One atlas covers every slot, so one shared URP Lit material does too.
    private static Material bodyMaterial;

    private static void FixMaterials(GameObject model)
    {
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);

        Shader shader =
                Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                ?? Shader.Find("Standard");

        bodyMaterial = new Material(shader) { name = "maho_body", };

        if (texture != null)
        {
            if (bodyMaterial.HasProperty("_BaseMap"))
                bodyMaterial.SetTexture("_BaseMap", texture);

            if (bodyMaterial.HasProperty("_MainTex"))
                bodyMaterial.SetTexture("_MainTex", texture);
        }

        if (bodyMaterial.HasProperty("_Metallic"))
            bodyMaterial.SetFloat("_Metallic", 0f);

        if (bodyMaterial.HasProperty("_Smoothness"))
            bodyMaterial.SetFloat("_Smoothness", 0.25f);

        const string path = MatsDir + "/maho_body.mat";

        if (AssetDatabase.LoadAssetAtPath<Material>(path) != null)
            AssetDatabase.DeleteAsset(path);

        AssetDatabase.CreateAsset(bodyMaterial, path);

        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            Material[] shared = renderer.sharedMaterials;

            for (int i = 0; i < shared.Length; i++)
                shared[i] = bodyMaterial;

            renderer.sharedMaterials = shared;

            Debug.Log($"MAHO mat: {renderer.name} -> maho_body " +
                      (texture != null ? texture.name : "NO TEXTURE"));
        }
    }

    // The dharma-wheel strike: a bell-like inharmonic ring with a metallic
    // noise attack, written out as a WAV so the import is deterministic.
    // Synthesised rather than sampled - nothing copyrighted rides along.
    private static void AddStrikeSound(Transform parent)
    {
        if (!File.Exists(ClipPath))
            WriteStrikeWav(ClipPath);

        AssetDatabase.ImportAsset(ClipPath, ImportAssetOptions.ForceUpdate);

        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(ClipPath);

        if (clip == null)
        {
            Debug.LogError("MAHO: strike clip did not import - the hit would be silent");

            return;
        }

        GameObject soundGo = new("Sound");
        soundGo.transform.SetParent(parent, false);
        soundGo.transform.localPosition = new Vector3(0f, 2.4f, 0f);

        AudioSource audio = soundGo.AddComponent<AudioSource>();
        audio.clip         = clip;
        audio.playOnAwake  = false;
        audio.loop         = false;
        audio.spatialBlend = 1f;
        audio.volume       = 0.9f;
        audio.rolloffMode  = AudioRolloffMode.Linear;
        audio.minDistance  = 2f;
        audio.maxDistance  = 70f;
        audio.dopplerLevel = 0f;

        Debug.Log($"MAHO: strike attached ({clip.name}, {clip.length:F2}s)");
    }

    private static void WriteStrikeWav(string path)
    {
        const int   rate = 44100;
        const float dur  = 1.9f;

        int     n    = Mathf.CeilToInt(rate * dur);
        float[] data = new float[n];

        // Bell-like inharmonic partials off a low D: the higher ones die
        // away faster, which is what makes it read as metal rather than a
        // pure tone.
        double[] ratios = { 1.0, 2.76, 5.40, 8.93, 13.34, 18.64 };
        double   f0     = 146.83;

        for (int i = 0; i < n; i++)
        {
            double t = (double)i / rate;
            double s = 0.0;

            for (int p = 0; p < ratios.Length; p++)
            {
                double freq = f0 * ratios[p];

                if (freq > rate * 0.45)
                    continue;

                double decay = 2.0 + p * 1.5;
                double amp   = 1.0 / (p + 1);

                s += amp * System.Math.Sin(2.0 * System.Math.PI * freq * t) *
                     System.Math.Exp(-decay * t);
            }

            // Strike noise on the onset only.
            double noise  = Hash01(i) - 0.5;
            double attack = System.Math.Exp(-t * 42.0);
            s += noise * 0.45 * attack;

            // Hard onset so it lands the frame the hit registers.
            double onset = System.Math.Min(1.0, t * 500.0);

            data[i] = (float)(s * onset * 0.55);
        }

        WriteWav(path, data, rate);

        Debug.Log($"MAHO: wrote {path} ({n} samples)");
    }

    private static double Hash01(int i)
    {
        uint x = (uint)i;
        x ^= x >> 16;
        x *= 0x7feb352d;
        x ^= x >> 15;
        x *= 0x846ca68b;
        x ^= x >> 16;

        return (x & 0xFFFFFF) / 16777215.0;
    }

    private static void WriteWav(string path, float[] samples, int rate)
    {
        int dataBytes = samples.Length * 2;

        using FileStream  fs = File.Create(path);
        using BinaryWriter w = new(fs);

        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + dataBytes);
        w.Write(Encoding.ASCII.GetBytes("WAVE"));
        w.Write(Encoding.ASCII.GetBytes("fmt "));
        w.Write(16);
        w.Write((short)1);           // PCM
        w.Write((short)1);           // mono
        w.Write(rate);
        w.Write(rate * 2);           // byte rate
        w.Write((short)2);           // block align
        w.Write((short)16);          // bits per sample
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(dataBytes);

        for (int i = 0; i < samples.Length; i++)
            w.Write((short)(Mathf.Clamp(samples[i], -1f, 1f) * short.MaxValue));
    }

    private static void CapTexture(string path, int maxSize)
    {
        TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;

        if (importer == null)
            return;

        if (importer.maxTextureSize <= maxSize)
            return;

        importer.maxTextureSize = maxSize;
        importer.SaveAndReimport();

        Debug.Log($"MAHO: capped {path} at {maxSize}");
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
    // came through: the wrapper, URP-only shaders, the atlas attached,
    // no colliders, and the strike source present and silent on awake.
    private static void VerifyBundle(string bundlePath)
    {
        if (!File.Exists(bundlePath))
        {
            Debug.LogError("MAHOVERIFY: bundle missing");

            return;
        }

        AssetBundle bundle = AssetBundle.LoadFromMemory(File.ReadAllBytes(bundlePath));

        if (bundle == null)
        {
            Debug.LogError("MAHOVERIFY: REJECTED (size=" +
                           new FileInfo(bundlePath).Length + ")");

            return;
        }

        GameObject prefab = bundle.LoadAsset<GameObject>("MahoragaRiftix");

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
            Debug.LogError("MAHOVERIFY: prefab MISSING");
            bundle.Unload(true);

            return;
        }

        Renderer[]    renderers = prefab.GetComponentsInChildren<Renderer>(true);
        Collider[]    colliders = prefab.GetComponentsInChildren<Collider>(true);
        AudioSource[] audios    = prefab.GetComponentsInChildren<AudioSource>(true);

        int nonUrP = 0;
        int untex  = 0;

        foreach (Renderer r in renderers)
            foreach (Material m in r.sharedMaterials)
            {
                if (m == null)
                {
                    nonUrP++;

                    continue;
                }

                if (m.shader == null || !m.shader.name.StartsWith("Universal Render Pipeline"))
                {
                    nonUrP++;

                    Debug.LogError($"MAHOVERIFY: non-URP material {m.name} on {r.name}");
                }

                if (!(m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) &&
                    !(m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                {
                    untex++;

                    Debug.LogWarning($"MAHOVERIFY: untextured {m.name} on {r.name}");
                }
            }

        Transform ringBone = FindDeep(prefab.transform, "ring");
        Transform ringMesh = FindDeep(prefab.transform, "5_ring_1.0_0_0");

        string audioTxt = "none";

        if (audios.Length > 0)
            audioTxt = audios[0].clip != null
                               ? $"{audios[0].clip.name} awake={audios[0].playOnAwake} loop={audios[0].loop}"
                               : "clip NULL";

        Bounds bounds = Measure(prefab);

        Debug.Log($"MAHOVERIFY {prefab.name}: renderers={renderers.Length} " +
                  $"colliders={colliders.Length} nonURP={nonUrP} untextured={untex} " +
                  $"ringBone={(ringBone != null ? "found" : "MISSING")} " +
                  $"ringMesh={(ringMesh != null ? "found" : "MISSING")} " +
                  $"audio={audioTxt} size={bounds.size}");

        bundle.Unload(true);
    }

    private static Transform FindDeep(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name)
                return t;

        return null;
    }

    private static void RenderPreviews(GameObject wrapper)
    {
        if (wrapper == null)
            return;

        GameObject camGo   = new("PreviewCam");
        GameObject lightGo = new("PreviewLight");

        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags       = CameraClearFlags.SolidColor;
        cam.backgroundColor  = new Color(0.35f, 0.42f, 0.55f);
        cam.fieldOfView       = 45f;
        cam.farClipPlane      = 80f;

        Light sun = lightGo.AddComponent<Light>();
        sun.type               = LightType.Directional;
        sun.intensity          = 1.3f;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f);

        RenderTexture rt = new(640, 640, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new(640, 640, TextureFormat.RGBA32, false);

        cam.targetTexture = rt;

        // Pass A: untouched clone, framing shots at eye height.
        GameObject inst = Object.Instantiate(wrapper);

        Bounds bounds = Measure(inst);
        float  midY   = bounds.center.y;
        float  dist   = Mathf.Max(6f, bounds.size.magnitude * 1.15f);

        // The head, where the wheel sits.
        Transform ringBone = FindDeep(inst.transform, "ring");
        Vector3   headPos  = ringBone != null ? ringBone.position : bounds.center + Vector3.up;

        (string, Vector3, Vector3)[] shots =
        {
                ("front", new Vector3(0f, midY, dist), new Vector3(0f, midY, 0f)),
                ("side",  new Vector3(dist, midY, 0f), new Vector3(0f, midY, 0f)),
                ("wheel", headPos + new Vector3(0.6f, 0.5f, 1.4f), headPos),
        };

        foreach ((string label, Vector3 pos, Vector3 target) in shots)
            Shoot(cam, rt, tex, label, pos, target);

        Object.DestroyImmediate(inst);

        // Pass B: which local axis of the ring bone is the wheel's spin
        // axis? One fresh clone per axis, rotated BEFORE its first render
        // (an immediate cam.Render can show a stale skin pose), plus a
        // numeric BakeMesh check that the bone really drives the mesh.
        string[] axisNames = { "x", "y", "z", };

        for (int ax = 0; ax < 3; ax++)
        {
            GameObject clone = Object.Instantiate(wrapper);
            Transform  bone  = FindDeep(clone.transform, "ring");

            if (bone == null)
            {
                Debug.Log("MAHO: ring bone missing on spin clone");

                Object.DestroyImmediate(clone);

                continue;
            }

            if (ax == 0) bone.Rotate(30f, 0f, 0f, Space.Self);
            if (ax == 1) bone.Rotate(0f, 30f, 0f, Space.Self);
            if (ax == 2) bone.Rotate(0f, 0f, 30f, Space.Self);

            if (ax == 2)
            {
                SkinnedMeshRenderer ringSmr = null;

                foreach (SkinnedMeshRenderer s in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (s.name.Contains("ring"))
                    {
                        ringSmr = s;

                        break;
                    }

                if (ringSmr != null)
                {
                    Mesh baked = new();
                    ringSmr.BakeMesh(baked);

                    Vector3[] spun = baked.vertices;

                    // Compare against a bake of the unrotated pose taken
                    // from the pass-A clone... simpler: rotate back, bake,
                    // rotate forward again.
                    bone.Rotate(0f, 0f, -30f, Space.Self);

                    Mesh baseBake = new();
                    ringSmr.BakeMesh(baseBake);
                    Vector3[] baseVerts = baseBake.vertices;

                    bone.Rotate(0f, 0f, 30f, Space.Self);

                    float maxDelta = 0f;
                    int   count    = Mathf.Min(spun.Length, baseVerts.Length);

                    for (int i = 0; i < count; i++)
                    {
                        float d = (spun[i] - baseVerts[i]).magnitude;

                        if (d > maxDelta)
                            maxDelta = d;
                    }

                    Debug.Log("MAHO: bake spin delta=" + maxDelta.ToString("F4") +
                              " over " + count + " verts");
                }
            }

            Vector3 head = bone.position;

            Shoot(cam, rt, tex, "spin_" + axisNames[ax],
                  head + new Vector3(0.6f, 0.5f, 1.4f), head);

            Object.DestroyImmediate(clone);
        }

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("MAHO: previews written to " + PreviewDir);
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

        File.WriteAllBytes($"{PreviewDir}\\maho_{label}.png", tex.EncodeToPNG());
    }
}
