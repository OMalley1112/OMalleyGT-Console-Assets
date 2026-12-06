using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// King Minos build/inspection helpers for the minos Console Asset bundle.
//   Probe()  - size the model to 1.8 m, print bone positions, show which
//              world axis swings an arm where, and render the base pose from
//              every side so poses can be designed without opening the editor.
//   Render() - render each candidate pose front-on (what you'd see at 3 m).
//   Build()  - write the pose prefabs and build the bundle.
//
// Run one of: -executeMethod MinosBuild.Probe | .Render | .BuildBatch
public static class MinosBuild
{
    private const string SourcePrefab = "Assets/King Minos.prefab";
    private const string ClipPath     = "Assets/ultrakill-minos-prime/MinosSong.mp3";
    private const string OutDir       = "Assets/AssetBundleOutput";
    private const string BundleName   = "riftix_minos";
    private const string ShotDir      = "C:/Users/Charl/Downloads/minos-debug";

    // A standing figure 1.8 m from foot to crown.
    private const float TargetHeight = 1.8f;

    // asset-playsound does a transform.Find on the asset root, so the song
    // has to sit on a direct child of the wrapper.
    private const string SoundChild = "Song";

    // The source prefab's own scale (it is non-uniform, so it must survive
    // being carried into every pose variant).
    private static Vector3 sourceScale = new(0.002445904f, 0.0022659851f, 0.0022659851f);

    // A pose is world-space turns on single bones, so the numbers stay
    // readable no matter what odd local axes the rip imported with. Turning a
    // bone turns everything hanging off it.
    private readonly struct Pose
    {
        public readonly string                                    Name;
        public readonly (string bone, float x, float y, float z)[] Turns;

        public Pose(string name, (string, float, float, float)[] turns)
        {
            Name  = name;
            Turns = turns;
        }
    }

    // Five BIG BOSS stances so every spawn picks a fresh one: feet wide
    // apart, elbows bent, arms held clear of the body, the torso committed
    // (lean or chest out) and the head doing something - chin up, glare,
    // turn - instead of staring straight ahead. Axes measured by Probe:
    // the model faces world +Z; raising an arm sideways is +/-Z (right arm
    // +Z, left arm -Z), swinging a hanging arm forward is -X, an arm out
    // to the side folds up with +/-Z (right +Z, left -Z), a forward lean
    // is +X on the Spine, CHIN UP IS -X on the Neck (+X tips the head
    // forward/down) and a head turn is +Y (towards his own right).
    // Feet are counter-rotated so a wide stance still stands flat.
    private static readonly Pose[] Poses =
    {
            // P1 - the picture: made to match the iconic Minos art - right
            // elbow thrown up to crown height, forearm folded across over
            // his head with the fist above the crown, leaning in towards
            // the viewer, other arm hanging by his side.
            new("MinosP1", new[]
                            {
                                    ("UpperArm_Right", 0f, 0f, 148f),
                                    ("LowerArm_Right", -25f, 0f, 70f),
                                    ("UpperArm_Left", 0f, 0f, -15f),
                                    ("LowerArm_Left", -30f, 0f, 0f),
                                    ("Thigh_Right", 0f, 0f, 16f),
                                    ("Thigh_Left", 0f, 0f, -16f),
                                    ("Foot_Right", 0f, 0f, -16f),
                                    ("Foot_Left", 0f, 0f, 16f),
                                    ("Spine", 5f, 0f, 0f),
                                    ("Neck", 3f, 0f, 0f),
                            }),
            // P2 - double biceps, the widest stance: fists locked either
            // side of the head, elbows high, chest puffed out.
            new("MinosP2", new[]
                            {
                                    ("UpperArm_Right", 0f, 0f, 105f),
                                    ("LowerArm_Right", -20f, 0f, 85f),
                                    ("UpperArm_Left", 0f, 0f, -105f),
                                    ("LowerArm_Left", -20f, 0f, -85f),
                                    ("Thigh_Right", 0f, 0f, 18f),
                                    ("Thigh_Left", 0f, 0f, -18f),
                                    ("Foot_Right", 0f, 0f, -18f),
                                    ("Foot_Left", 0f, 0f, 18f),
                                    ("Spine", -3f, 0f, 0f),
                                    ("Neck", -6f, 0f, 0f),
                            }),
            // P3 - leaning in on the crowd: right forearm folded across
            // over the head (same flavour as the picture pose), the other
            // arm flung out bent, head turned to survey.
            new("MinosP3", new[]
                            {
                                    ("UpperArm_Right", 0f, 0f, 140f),
                                    ("LowerArm_Right", -15f, 0f, 65f),
                                    ("UpperArm_Left", 0f, 0f, -50f),
                                    ("LowerArm_Left", -60f, 0f, -15f),
                                    ("Thigh_Right", 0f, 0f, 15f),
                                    ("Thigh_Left", 0f, 0f, -15f),
                                    ("Foot_Right", 0f, 0f, -15f),
                                    ("Foot_Left", 0f, 0f, 15f),
                                    ("Spine", 6f, 0f, 0f),
                                    ("Neck", 0f, 12f, 0f),
                            }),
            // P4 - the hunched menace: lowest widest stance, both arms
            // flared out bent at the elbow, hunched forward, chin up
            // glaring over the brow.
            new("MinosP4", new[]
                            {
                                    ("UpperArm_Right", 0f, 0f, 55f),
                                    ("LowerArm_Right", -45f, 0f, 25f),
                                    ("UpperArm_Left", 0f, 0f, -55f),
                                    ("LowerArm_Left", -45f, 0f, -25f),
                                    ("Thigh_Right", 0f, 0f, 20f),
                                    ("Thigh_Left", 0f, 0f, -20f),
                                    ("Foot_Right", 0f, 0f, -20f),
                                    ("Foot_Left", 0f, 0f, 20f),
                                    ("Spine", 8f, 0f, 0f),
                                    ("Neck", -8f, 0f, 0f),
                            }),
            // P5 - cocky swagger: one hand folded behind the head, the
            // other arm out bent, chest out, head turned the other way.
            new("MinosP5", new[]
                            {
                                    ("UpperArm_Right", 0f, 0f, 125f),
                                    ("LowerArm_Right", -30f, 0f, 60f),
                                    ("UpperArm_Left", 0f, 0f, -70f),
                                    ("LowerArm_Left", -50f, 0f, -30f),
                                    ("Thigh_Right", 0f, 0f, 14f),
                                    ("Thigh_Left", 0f, 0f, -14f),
                                    ("Foot_Right", 0f, 0f, -14f),
                                    ("Foot_Left", 0f, 0f, 14f),
                                    ("Spine", -5f, 0f, 0f),
                                    ("Neck", 0f, -14f, 0f),
                            }),
    };

    // ---------------------------------------------------------------------

    public static void Probe()
    {
        Begin();

        GameObject model = MakeStandalone();
        StringBuilder sb = new StringBuilder();

        sb.Append("PROBE height=").Append(BoundsOf(model).size.y.ToString("F2")).Append("\n");

        foreach (string n in new[] { "Head", "Hand_Left", "Hand_Right", "Foot_Left", "Foot_Right", "Spine", "UpperArm_Right" })
        {
            Transform t = Find(model, n);
            sb.Append("  ").Append(n).Append(" -> ")
              .Append(t == null ? "MISSING" : t.position.ToString("F3")).Append("\n");
        }

        foreach (string bone in new[] { "UpperArm_Right", "UpperArm_Left", "LowerArm_Right", "LowerArm_Left", "Neck", "Spine" })
        {
            foreach ((Vector3 axis, string label) in new[] { (Vector3.right, "world +X"), (Vector3.up, "world +Y"), (Vector3.forward, "world +Z") })
            {
                foreach (float deg in new[] { 60f, -60f })
                {
                    GameObject clone = UnityEngine.Object.Instantiate(model);
                    clone.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                    Transform mover = Find(clone, bone);
                    Transform hand  = Find(clone, "Hand_Right");
                    Transform head  = Find(clone, "Head");

                    Vector3 before = hand.position;
                    Vector3 hBefore = head.position;

                    mover.rotation = Quaternion.AngleAxis(deg, axis) * mover.rotation;

                    Vector3 delta  = hand.position - before;
                    Vector3 hDelta = head.position - hBefore;

                    sb.Append("  ").Append(bone).Append(' ').Append(deg >= 0 ? "+" : "").Append(deg)
                      .Append(" about ").Append(label)
                      .Append(" -> hand ").Append(delta.ToString("F2"))
                      .Append(" head ").Append(hDelta.ToString("F2")).Append("\n");

                    UnityEngine.Object.DestroyImmediate(clone);
                }
            }
        }

        Debug.Log("PROBE\n" + sb);

        foreach (string tag in new[] { "px", "nx", "pz", "nz", "py" })
            Capture(model, tag);

        UnityEngine.Object.DestroyImmediate(model);

        Debug.Log("PROBE done -> " + ShotDir);

        EditorApplication.Exit(0);
    }

    public static void Render()
    {
        Begin();

        foreach (Pose pose in Poses)
        {
            GameObject model = MakeStandalone();

            Apply(model, pose);
            Rebase(model);

            Bounds      b    = BoundsOf(model);
            Transform   hand = Find(model, "Hand_Right");
            Transform   head = Find(model, "Head");

            Debug.Log($"PROBE {pose.Name} height={b.size.y:F2} feet={b.min.y:F2} " +
                      $"handRight={(hand == null ? "MISSING" : hand.position.ToString("F2"))} " +
                      $"head={(head == null ? "MISSING" : head.position.ToString("F2"))}");

            Capture(model, pose.Name + "_front");
            Capture(model, pose.Name + "_side");

            UnityEngine.Object.DestroyImmediate(model);
        }

        Debug.Log("RENDER done -> " + ShotDir);

        EditorApplication.Exit(0);
    }

    public static void Build()
    {
        Begin();

        if (!Directory.Exists(OutDir))
            Directory.CreateDirectory(OutDir);

        // One entry per bundle name: duplicate names in the array make the
        // build keep only the last entry, which silently dropped all five
        // prefabs and shipped a bundle containing just the clip.
        string[] assets = new string[Poses.Length + 1];

        for (int i = 0; i < Poses.Length; i++)
        {
            Pose   pose = Poses[i];
            string path = "Assets/" + pose.Name + ".prefab";

            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null)
                AssetDatabase.DeleteAsset(path);

            GameObject wrapper = new(pose.Name);

            GameObject model = MakeStandalone();

            model.transform.SetParent(wrapper.transform, false);
            Apply(model, pose);
            Rebase(model);

            GameObject song = new(SoundChild);
            song.transform.SetParent(wrapper.transform, false);

            AudioSource source    = song.AddComponent<AudioSource>();
            source.clip           = AssetDatabase.LoadAssetAtPath<AudioClip>(ClipPath);
            source.playOnAwake    = true;    // backstop when an event is missed
            source.loop           = false;
            source.spatialBlend   = 1f;
            source.rolloffMode    = AudioRolloffMode.Linear;
            source.minDistance    = 1f;
            source.maxDistance    = 30f;
            source.dopplerLevel   = 0f;
            source.volume         = 1f;

            AddBeam(wrapper);
            StripColliders(wrapper);

            PrefabUtility.SaveAsPrefabAsset(wrapper, path);
            UnityEngine.Object.DestroyImmediate(wrapper);

            assets[i] = path;
        }

        // The clip on its own too, so asset-playsound can LoadAsset it by name.
        assets[^1] = ClipPath;

        AssetBundleBuild[] builds =
        {
                new()
                {
                        assetBundleName = BundleName,
                        assetNames      = assets,
                },
        };

        AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(OutDir, builds,
                BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);

        string built = Path.Combine(OutDir, BundleName);

        Debug.Log(manifest == null || !File.Exists(built)
                          ? "MINOS build FAILED"
                          : $"MINOS built: {new FileInfo(built).Length} bytes -> {built}");

        EditorApplication.Exit(manifest != null && File.Exists(built) ? 0 : 1);
    }

    public static void BuildBatch() => Build();

    // Close-up of the head so the face (the eyes) can be inspected without
    // opening the editor: -executeMethod MinosBuild.FaceShot
    public static void FaceShot()
    {
        Begin();

        GameObject model = MakeStandalone();

        // Neutral stance: arms hanging clear of the head, neck level, so
        // nothing occludes the face and the head sits square to camera.
        Apply(model, new Pose("FaceOnly", new[]
                        {
                                ("UpperArm_Right", 0f, 0f, 10f),
                                ("LowerArm_Right", 0f, 0f, 0f),
                                ("UpperArm_Left", 0f, 0f, -10f),
                                ("LowerArm_Left", 0f, 0f, 0f),
                                ("Spine", 0f, 0f, 0f),
                                ("Neck", 0f, 0f, 0f),
                                ("Head", 0f, 0f, 0f),
                        }));
        Rebase(model);

        // Flat copy first: every renderer forced to Unlit/Texture with its
        // own albedo, so lighting/shadow can't hide or fake an eye - what
        // the texture actually paints is what shows. The Body has TWO
        // submesh materials (the face rides on slot 1), so fill the whole
        // array - replacing only slot 0 leaves the face on URP Lit.
        foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
        {
            Material src = r.sharedMaterial;

            if (src == null)
                continue;

            Material flat = new(Shader.Find("Unlit/Texture") ?? Shader.Find("Sprites/Default"));
            flat.mainTexture = src.mainTexture;

            int n = r.sharedMaterials.Length > 0 ? r.sharedMaterials.Length : 1;
            Material[] arr = new Material[n];

            for (int k = 0; k < n; k++)
                arr[k] = flat;

            r.sharedMaterials = arr;
        }

        Transform face = Find(model, "Head");

        Vector3 centre = face != null
                                 ? face.position + Vector3.up * 0.06f
                                 : new Vector3(0f, 1.5f, 0f);

        GameObject camGo = new("Cam");
        Camera     cam   = camGo.AddComponent<Camera>();
        cam.allowHDR        = false;
        cam.fieldOfView     = 38f;
        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.16f, 0.16f, 0.21f);
        camGo.transform.position = centre + Vector3.forward * 0.45f;
        camGo.transform.LookAt(centre);

        // Flat frontal key so the texture reads, plus a soft top-left fill
        // for a little form. RenderSettings covers any unlit gap.
        RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);

        GameObject fillGo = new("Fill");
        Light      fill   = fillGo.AddComponent<Light>();
        fill.type      = LightType.Directional;
        fill.intensity = 1.1f;
        fillGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

        GameObject lampGo = new("Lamp");
        lampGo.transform.SetParent(camGo.transform, false);
        Light lamp = lampGo.AddComponent<Light>();
        lamp.type      = LightType.Directional;
        lamp.intensity = 0.5f;
        lamp.color     = new Color(1f, 0.99f, 0.97f);
        lampGo.transform.rotation = Quaternion.Euler(35f, 150f, 0f);

        RenderTexture rt = new(1024, 1024, 24);
        cam.targetTexture = rt;
        cam.Render();
        cam.Render();

        RenderTexture.active = rt;
        Texture2D shot = new(1024, 1024, TextureFormat.RGB24, false);
        shot.ReadPixels(new Rect(0, 0, 1024, 1024), 0, 0);
        shot.Apply();
        RenderTexture.active = null;
        cam.targetTexture    = null;

        Directory.CreateDirectory(ShotDir);
        File.WriteAllBytes(Path.Combine(ShotDir, "face_front.png"), shot.EncodeToPNG());
        Debug.Log("MINOS face shot -> " + Path.Combine(ShotDir, "face_front.png"));

        UnityEngine.Object.DestroyImmediate(shot);
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(camGo);
        UnityEngine.Object.DestroyImmediate(fillGo);
        UnityEngine.Object.DestroyImmediate(model);

        EditorApplication.Exit(0);
    }

    // ---------------------------------------------------------------------
    // Game-distance shot: 3 m back with the REAL material and normal
    // lighting - this is what the player actually sees in-game, so the
    // eyes have to read here, not just in the close-up.
    // -executeMethod MinosBuild.GameShot
    // ---------------------------------------------------------------------
    public static void GameShot()
    {
        Begin();

        GameObject model = MakeStandalone();

        Apply(model, Poses[3]);     // arms flared - nothing blocks the face
        Rebase(model);

        // Flat textured copy on EVERY submesh slot: the Body carries two
        // submesh materials (the face rides on slot 1), and replacing only
        // slot 0 leaves the face on URP Lit - which renders pure black in
        // batch captures. Heart/Veins are disabled: texture-less and they
        // only clutter the eye read.
        foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
        {
            Material src = r.sharedMaterial;

            if (src == null || r.name != "minos_prime_Body")
            {
                r.enabled = false;
                continue;
            }

            Material flat = new(Shader.Find("Unlit/Texture") ?? Shader.Find("Sprites/Default"));
            flat.mainTexture = src.mainTexture;

            int n = r.sharedMaterials.Length > 0 ? r.sharedMaterials.Length : 1;
            Material[] arr = new Material[n];

            for (int k = 0; k < n; k++)
                arr[k] = flat;

            r.sharedMaterials = arr;
        }

        Transform face = Find(model, "Head");

        Vector3 centre = face != null
                                 ? face.position + Vector3.up * 0.10f
                                 : new Vector3(0f, 1.6f, 0f);

        GameObject camGo = new("Cam");
        Camera     cam   = camGo.AddComponent<Camera>();
        cam.allowHDR        = false;
        cam.fieldOfView     = 60f;
        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.16f, 0.16f, 0.21f);
        camGo.transform.position = centre + Vector3.forward * 3f;
        camGo.transform.LookAt(centre);

        RenderSettings.ambientLight = new Color(0.35f, 0.35f, 0.40f);

        GameObject fillGo = new("Fill");
        Light      fill   = fillGo.AddComponent<Light>();
        fill.type      = LightType.Directional;
        fill.intensity = 1.0f;
        fillGo.transform.rotation = Quaternion.Euler(25f, -35f, 0f);

        RenderTexture rt = new(1024, 1024, 24);
        cam.targetTexture = rt;
        cam.Render();
        cam.Render();

        RenderTexture.active = rt;
        Texture2D shot = new(1024, 1024, TextureFormat.RGB24, false);
        shot.ReadPixels(new Rect(0, 0, 1024, 1024), 0, 0);
        shot.Apply();
        RenderTexture.active = null;
        cam.targetTexture    = null;

        Directory.CreateDirectory(ShotDir);
        File.WriteAllBytes(Path.Combine(ShotDir, "game_shot.png"), shot.EncodeToPNG());
        Debug.Log("MINOS game shot -> " + Path.Combine(ShotDir, "game_shot.png"));

        UnityEngine.Object.DestroyImmediate(shot);
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(camGo);
        UnityEngine.Object.DestroyImmediate(fillGo);
        UnityEngine.Object.DestroyImmediate(model);

        EditorApplication.Exit(0);
    }

    // ---------------------------------------------------------------------
    // UV probe: reports which rectangle of mp_body.png the face paints
    // into, so the eye area can be inspected and repainted in texture
    // space rather than guessed at from a render.
    // -executeMethod MinosBuild.UVProbe
    // ---------------------------------------------------------------------
    public static void UVProbe()
    {
        Begin();

        GameObject model = MakeStandalone();

        SkinnedMeshRenderer body = null;

        foreach (SkinnedMeshRenderer r in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (r.name.IndexOf("Body", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                body = r;
                break;
            }

        if (body == null)
        {
            Debug.Log("UVPROBE no body renderer");
            EditorApplication.Exit(1);
            return;
        }

        Mesh baked = new();
        body.BakeMesh(baked);

        Vector3[]   verts = baked.vertices;
        Vector2[]   uvs   = body.sharedMesh.uv;
        Transform   head  = Find(model, "Head");

        // The Head bone sits at the jaw - the skull itself runs from about
        // y=1.42 (chin) to y=1.76 (crown), so aim the probe at the middle
        // of the skull, not at the bone.
        Vector3 hp = new(0f, 1.58f, 0.04f);

        Debug.Log($"UVPROBE renderer={body.name} verts={verts.Length} uvCount={uvs.Length} " +
                  $"jaw=({(head != null ? head.position.y.ToString("F3") : "?")}) probe=({hp.y:F3}) " +
                  $"lossy={body.transform.lossyScale}");

        // Every vertex near the head, with its UV - the face is only a
        // handful of triangles, so read them off one by one instead of
        // boxing them.
        Texture2D tex = body.sharedMaterial != null ? body.sharedMaterial.mainTexture as Texture2D : null;

        Debug.Log($"UVPROBE tex={(tex != null ? tex.width + "x" + tex.height : "none")}");

        System.Text.StringBuilder sb = new();
        int[] tris = body.sharedMesh.triangles;
        Vector3[] meshNorms = baked.normals;

        for (int t = 0; t < tris.Length; t += 3)
        {
            int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];

            Vector3 w0 = body.transform.TransformPoint(verts[i0]);
            Vector3 w1 = body.transform.TransformPoint(verts[i1]);
            Vector3 w2 = body.transform.TransformPoint(verts[i2]);
            Vector3 c  = (w0 + w1 + w2) / 3f;

            // Skull band, front half only - that is the face proper.
            if (c.y < 1.50f || c.y > 1.72f || c.z < 0.04f)
                continue;

            Vector3 n = Vector3.Cross(w1 - w0, w2 - w0).normalized;
            Vector3 sn = (meshNorms[i0] + meshNorms[i1] + meshNorms[i2]) / 3f;
            sn = body.transform.TransformDirection(sn);

            string flag = "";

            if (n.z < 0f) flag += " BACKFACE";
            if (n.z < 0f && sn.z > 0f) flag += "+FLIPPED";
            if ((w1 - w0).magnitude < 1e-4f || (w2 - w1).magnitude < 1e-4f) flag += " DEGENERATE";

            sb.AppendLine($"UVT c=({c.x:F3},{c.y:F3},{c.z:F3}) n=({n.x:F2},{n.y:F2},{n.z:F2}) " +
                          $"sn=({sn.x:F2},{sn.y:F2},{sn.z:F2}) " +
                          $"uv=({uvs[i0].x:F3},{uvs[i0].y:F3})/({uvs[i1].x:F3},{uvs[i1].y:F3})/({uvs[i2].x:F3},{uvs[i2].y:F3})" +
                          flag);
        }

        foreach (string line in sb.ToString().Split('\n'))
            if (line.Length > 1)
                Debug.Log(line.TrimEnd());

        UnityEngine.Object.DestroyImmediate(baked);
        UnityEngine.Object.DestroyImmediate(model);

        EditorApplication.Exit(0);
    }

    // ---------------------------------------------------------------------

    private static void Begin()
    {
        Directory.CreateDirectory(ShotDir);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        beamMaterial = null;
    }

    // A bare copy of the source model, unpacked so bone overrides serialize
    // into the wrapper, 1.8 m tall with its feet on y=0.
    private static GameObject MakeStandalone()
    {
        GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefab);

        if (source == null)
            throw new Exception("King Minos prefab missing at " + SourcePrefab);

        sourceScale = source.transform.localScale;

        GameObject root = (GameObject)PrefabUtility.InstantiatePrefab(source);
        root.name       = "Model";

        // The source is authored far from the origin - drop it at zero before
        // measuring anything or every number is meaningless.
        root.transform.position   = Vector3.zero;
        root.transform.rotation   = Quaternion.identity;
        root.transform.localScale = sourceScale;

        PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

        Rebase(root);

        return root;
    }

    // Sizes to TargetHeight and drops the feet on y=0, centred left/right.
    // Resets to the authored scale first, so calling it twice is harmless.
    private static void Rebase(GameObject root)
    {
        root.transform.localScale   = sourceScale;
        root.transform.localPosition = Vector3.zero;

        Bounds b = BoundsOf(root);

        float k = b.size.y > 0.0001f ? TargetHeight / b.size.y : 1f;

        root.transform.localScale = sourceScale * k;

        b = BoundsOf(root);
        root.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
    }

    private static void Apply(GameObject root, Pose pose)
    {
        foreach ((string bone, float x, float y, float z) in pose.Turns)
        {
            Transform t = Find(root, bone);

            if (t == null)
            {
                Debug.LogWarning("MINOS missing bone " + bone);

                continue;
            }

            t.rotation = Quaternion.Euler(x, y, z) * t.rotation;
        }
    }

    private static void AddBeam(GameObject wrapper)
    {
        // The shaft: a translucent column dropping from above onto him.
        GameObject shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        shaft.name                    = "Beam";
        shaft.transform.SetParent(wrapper.transform, false);
        shaft.transform.localPosition = new Vector3(0f, 3f, 0f);
        shaft.transform.localScale    = new Vector3(0.8f, 3.2f, 0.8f);

        UnityEngine.Object.DestroyImmediate(shaft.GetComponent<Collider>());

        Renderer r = shaft.GetComponent<Renderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows    = false;
        r.sharedMaterial    = BeamMaterial();

        // The lamp that actually lights him: a spot down the shaft.
        GameObject lamp = new("BeamLight");
        lamp.transform.SetParent(wrapper.transform, false);
        lamp.transform.localPosition = new Vector3(0f, 5.6f, 0f);
        lamp.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

        Light spot = lamp.AddComponent<Light>();
        spot.type           = LightType.Spot;
        spot.color          = new Color(1f, 0.97f, 0.9f);
        spot.intensity      = 9f;
        spot.range          = 14f;
        spot.spotAngle      = 48f;
        spot.innerSpotAngle = 20f;
        spot.shadows        = LightShadows.None;
    }

    private static Material beamMaterial;

    private static Material BeamMaterial()
    {
        if (beamMaterial != null)
            return beamMaterial;

        const string path = "Assets/MinosBeamMat.mat";

        beamMaterial = AssetDatabase.LoadAssetAtPath<Material>(path);

        if (beamMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                            ?? Shader.Find("Unlit/Transparent")
                            ?? Shader.Find("Sprites/Default");

            beamMaterial = new Material(shader) { name = "MinosBeamMat", };
            AssetDatabase.CreateAsset(beamMaterial, path);
        }

        if (beamMaterial.HasProperty("_Surface"))
            beamMaterial.SetFloat("_Surface", 1f);

        if (beamMaterial.HasProperty("_Blend"))
            beamMaterial.SetFloat("_Blend", 0f);

        if (beamMaterial.HasProperty("_SrcBlend"))
            beamMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);

        if (beamMaterial.HasProperty("_DstBlend"))
            beamMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);

        if (beamMaterial.HasProperty("_ZWrite"))
            beamMaterial.SetFloat("_ZWrite", 0f);

        beamMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        beamMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

        Color c = new(1f, 0.95f, 0.85f, 0.3f);

        if (beamMaterial.HasProperty("_BaseColor"))
            beamMaterial.SetColor("_BaseColor", c);

        if (beamMaterial.HasProperty("_Color"))
            beamMaterial.SetColor("_Color", c);

        EditorUtility.SetDirty(beamMaterial);
        AssetDatabase.SaveAssets();

        return beamMaterial;
    }

    private static void StripColliders(GameObject root)
    {
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            UnityEngine.Object.DestroyImmediate(c);
    }

    private static Bounds BoundsOf(GameObject root)
    {
        Renderer[] rends = root.GetComponentsInChildren<Renderer>(true);

        if (rends.Length == 0)
            return new Bounds(root.transform.position, Vector3.one * TargetHeight);

        Bounds b = rends[0].bounds;

        for (int i = 1; i < rends.Length; i++)
            b.Encapsulate(rends[i].bounds);

        return b;
    }

    private static Transform Find(GameObject root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name)
                return t;

        return null;
    }

    // Renders a copy of the model from +dir, centred, into ShotDir/tag.png.
    private static void Capture(GameObject model, string tag)
    {
        GameObject instance = UnityEngine.Object.Instantiate(model);
        instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

        Bounds    world = BoundsOf(instance);
        Vector3   centre = world.center;
        float     dist   = Mathf.Max(world.size.x, world.size.y, world.size.z) * 1.3f;

        Vector3 offset = tag[..2] switch
                         {
                                 "px" => Vector3.right,
                                 "nx" => Vector3.left,
                                 "py" => Vector3.up,
                                 "ny" => Vector3.down,
                                 "pz" => Vector3.forward,
                                 _    => Vector3.back,
                         };

        // Poses are named <pose>_front / <pose>_side: shoot from the
        // model's own front (+Z) or its right flank (+X), so leans and
        // chin direction can be checked without opening the editor.
        if (tag.EndsWith("_front"))
            offset = Vector3.forward;
        else if (tag.EndsWith("_side"))
            offset = Vector3.right;

        GameObject camGo = new("Cam");
        Camera     cam   = camGo.AddComponent<Camera>();
        cam.allowHDR        = false;
        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.16f, 0.16f, 0.21f);

        camGo.transform.position = centre + offset * dist;
        camGo.transform.LookAt(centre);

        GameObject lightGo = new("Fill");
        Light      light   = lightGo.AddComponent<Light>();
        light.type      = LightType.Directional;
        light.intensity = 1.5f;
        lightGo.transform.rotation = Quaternion.Euler(45f, -25f, 0f);

        // A headlight riding the camera: without it one side renders as a
        // black silhouette and you cannot tell a face from the back of a
        // head. Directional lights ignore parent position, only rotation -
        // identity here means it shines straight down the lens.
        GameObject headGo = new("Headlight");
        headGo.transform.SetParent(camGo.transform, false);
        Light head = headGo.AddComponent<Light>();
        head.type       = LightType.Directional;
        head.intensity  = 0.55f;
        head.color      = new Color(1f, 0.99f, 0.97f);

        RenderTexture rt = new(900, 900, 24);
        cam.targetTexture = rt;

        // First cam.Render() of a session can come back flat red while the
        // materials finish compiling - render once to warm up, then render
        // the shot we actually keep.
        cam.Render();
        cam.Render();

        RenderTexture.active = rt;
        Texture2D shot = new(900, 900, TextureFormat.RGB24, false);
        shot.ReadPixels(new Rect(0, 0, 900, 900), 0, 0);
        shot.Apply();
        RenderTexture.active = null;
        cam.targetTexture    = null;

        Color probe = shot.GetPixel(450, 450);
        Debug.Log($"MINOSCAP {tag} center=({probe.r:F2},{probe.g:F2},{probe.b:F2}) dist={dist:F2}");

        File.WriteAllBytes(Path.Combine(ShotDir, tag + ".png"), shot.EncodeToPNG());

        UnityEngine.Object.DestroyImmediate(shot);
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(camGo);
        UnityEngine.Object.DestroyImmediate(lightGo);
        UnityEngine.Object.DestroyImmediate(instance);
    }
}
