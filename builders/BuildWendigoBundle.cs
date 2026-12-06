using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Builds bundles/wendigo: the Mixamo-rigged wendigo from
// Assets/wendigo-animation with four clips authored from scratch -
// Wendigo_Idle, Wendigo_Walk, Wendigo_Run and Wendigo_Chase - wired
// into an AnimatorController that hands each state over to the next as
// soon as its clip runs out, so the creature is always moving the
// moment the console spawns it. No parameters, no scripts: the cycle
// is baked into the controller.
//
// The clips are procedural. Everything is designed in character space
// (forward / up / right measured from the rig itself, so the model can
// face any way the FBX exported) and converted to bone-local keys
// against the captured rest pose:
//
//   Wdes(bone)  = D(bone) * restRoot(bone)          (root frame)
//   local(bone) = inverse(Wdes(parent)) * Wdes(bone)
//
// Bones that are not authored simply carry no curves and follow their
// parent at rest local rotation (fingers, toes, etc).
public static class BuildWendigoBundle
{
    const string FbxPath    = "Assets/wendigo-animation/source/Wendigo_ANim.fbx";
    const string MatPath    = "Assets/wendigo-animation/Materials/Wendigo_TheOne_Albedo.tga.mat";
    const string ClipsDir   = "Assets/wendigo-animation/clips";
    const string PrefabPath = "Assets/wendigo-animation/Wendigo.prefab";
    const string CtrlPath   = "Assets/wendigo-animation/Wendigo.controller";
    const string BundleName = "wendigo";
    const string OutDir     = "Assets/AssetBundleOutput";
    const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    const int SIDE_L = -1;
    const int SIDE_R =  1;

    // Parents before children.
    static readonly string[] Order =
    {
        "Hips", "Spine", "Spine1", "Spine2", "Neck", "Head",
        "LeftShoulder", "LeftArm", "LeftForeArm",
        "RightShoulder", "RightArm", "RightForeArm",
        "LeftUpLeg", "LeftLeg", "LeftFoot",
        "RightUpLeg", "RightLeg", "RightFoot",
    };

    static readonly string[] Wanted =
    {
        "Hips", "Spine", "Spine1", "Spine2", "Neck", "Head",
        "LeftShoulder", "RightShoulder",
        "LeftArm", "RightArm", "LeftForeArm", "RightForeArm",
        "LeftHand", "RightHand",
        "LeftUpLeg", "RightUpLeg", "LeftLeg", "RightLeg",
        "LeftFoot", "RightFoot",
    };

    public static void BuildBatch()
    {
        bool ok = Build();
        EditorApplication.Exit(ok ? 0 : 1);
    }

    [MenuItem("Wendigo/Diagnose")]
    public static void Diagnose()
    {
        ConfigureImporter();

        GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (fbx == null) { Debug.LogError("WENDIGO: FBX missing at " + FbxPath); return; }

        Object[] all = AssetDatabase.LoadAllAssetsAtPath(FbxPath);
        foreach (AnimationClip c in all.OfType<AnimationClip>())
        {
            int b = AnimationUtility.GetCurveBindings(c).Length;
            Debug.Log("WENDIGO FBX clip: '" + c.name + "' len=" + c.length.ToString("F2") +
                      "s curves=" + b + " legacy=" + c.legacy);
        }

        GameObject inst = PrefabUtility.InstantiatePrefab(fbx) as GameObject;
        if (inst == null) inst = Object.Instantiate(fbx);
        if (PrefabUtility.IsPartOfPrefabInstance(inst))
            PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        inst.name = "Wendigo";

        Debug.Log("WENDIGO hierarchy:");
        DumpTree(inst.transform, 0);

        Rig rig = Rig.Capture(inst);
        Debug.Log(rig.ok ? rig.Summary() : "WENDIGO RIG NOT OK: " + rig.problem);

        Object.DestroyImmediate(inst);
    }

    // -------------------------------------------------------------------
    // Ground pivot: the console spawn commands put the prefab's pivot
    // on the floor, so slide the whole hierarchy (bones and mesh
    // together) until the lowest skinned vertex sits at y=0. Mixamo
    // exports usually have the origin at the hips - without this the
    // wendigo would spawn buried to the chest.
    // -------------------------------------------------------------------

    static void GroundPivot(GameObject inst)
    {
        SkinnedMeshRenderer smr = inst.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (smr == null) return;

        float minY = smr.bounds.min.y;
        if (Mathf.Abs(minY) < 0.01f)
        {
            Debug.Log("WENDIGO pivot: already on the floor");
            return;
        }

        // Shift in the root's own frame so an axis-converted root still
        // moves straight up in world space.
        Quaternion R = inst.transform.rotation;
        Vector3 shiftLocal = Quaternion.Inverse(R) * (Vector3.up * -minY);

        foreach (Transform c in inst.transform)
            c.localPosition += shiftLocal;

        // Re-evaluate so the log shows the result.
        smr = inst.GetComponentInChildren<SkinnedMeshRenderer>(true);
        Debug.Log("WENDIGO pivot: minY " + minY.ToString("F3") + " -> " +
                  smr.bounds.min.y.ToString("F3") + " (shifted " +
                  shiftLocal.ToString("F3") + ")");
    }

    static void DumpTree(Transform t, int depth)
    {
        string path = AnimationUtility.CalculateTransformPath(t, t.root == t ? t : RootOf(t));
        string comp = "";
        if (t.GetComponent<SkinnedMeshRenderer>() != null) comp += " [SkinnedMesh]";
        if (t.GetComponent<Animator>() != null) comp += " [Animator]";
        Debug.Log("WENDIGO TREE: " + new string(' ', depth * 2) + t.name + comp +
                  (path.Length > 0 ? "  path='" + path + "'" : ""));
        foreach (Transform c in t) DumpTree(c, depth + 1);
    }

    static Transform RootOf(Transform t)
    {
        // The authoring instance root is the top parent.
        while (t.parent != null) t = t.parent;
        return t;
    }

    static void ConfigureImporter()
    {
        ModelImporter mi = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
        if (mi == null) { Debug.LogError("WENDIGO: no ModelImporter at " + FbxPath); return; }

        mi.animationType  = ModelImporterAnimationType.Generic;
        mi.importAnimation = true;
        mi.animationCompression = ModelImporterAnimationCompression.Off;
        mi.resampleCurves = true;
        mi.SaveAndReimport();

        mi = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
        if (mi == null) return;

        ModelImporterClipAnimation[] clips = mi.clipAnimations;
        if (clips != null && clips.Length > 0)
        {
            foreach (ModelImporterClipAnimation ca in clips)
                ca.loopTime = true;
            mi.clipAnimations = clips;
            mi.SaveAndReimport();
        }

        Debug.Log("WENDIGO: importer configured");
    }

    // -------------------------------------------------------------------
    // Rig capture
    // -------------------------------------------------------------------

    sealed class Rig
    {
        public Transform root;
        public Quaternion R;                       // root world rotation at rest
        public readonly Dictionary<string, Transform> bones = new Dictionary<string, Transform>();
        public readonly Dictionary<string, string> paths = new Dictionary<string, string>();
        public readonly Dictionary<string, Quaternion> rootRest = new Dictionary<string, Quaternion>();
        public readonly Dictionary<string, Quaternion> parentRest = new Dictionary<string, Quaternion>();
        public readonly Dictionary<string, string> parentCanon = new Dictionary<string, string>();
        public readonly Dictionary<string, Vector3> hingeAxis = new Dictionary<string, Vector3>();
        public readonly Dictionary<string, Vector3> p = new Dictionary<string, Vector3>(); // root-local rest pos

        public Vector3 fwd, up, right;
        public float hipHeight = 1f;
        public float lowerL, lowerR;
        public Vector3 hipsRestLocalPos;
        public Quaternion hipsParentInv = Quaternion.identity;
        public bool ok;
        public string problem = "";
        public string[] order = new string[0];

        public Quaternion Sag(float deg)      { return Quaternion.AngleAxis(-deg, right);  } // hanging bones: + = forward
        public Quaternion SagUp(float deg)    { return Quaternion.AngleAxis(deg, right);   } // spine/top:     + = lean forward
        public Quaternion Yaw(float deg)      { return Quaternion.AngleAxis(deg, up);      } // + = left side forward
        public Quaternion Roll(float deg)     { return Quaternion.AngleAxis(deg, fwd);     } // + = tips left / left side drops
        public Quaternion Front(float deg, int side) { return Quaternion.AngleAxis(side * deg, fwd); } // + = abduct

        public Quaternion Hinge(string canon, float deg)
        {
            Vector3 axis;
            if (hingeAxis.TryGetValue(canon, out axis))
                return Quaternion.AngleAxis(deg, axis);
            return Quaternion.identity;
        }

        public Quaternion ParentW(string canon, Dictionary<string, Quaternion> W)
        {
            string pc;
            Quaternion w;
            if (parentCanon.TryGetValue(canon, out pc) && pc != null && W.TryGetValue(pc, out w))
                return w;
            Quaternion pr;
            if (parentRest.TryGetValue(canon, out pr))
                return pr;
            return Quaternion.identity;
        }

        public static Rig Capture(GameObject inst)
        {
            Rig rig = new Rig();
            rig.root = inst.transform;
            rig.R = rig.root.rotation;

            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
            {
                string c = Canon(t.name);
                if (c == null || rig.bones.ContainsKey(c)) continue;
                rig.bones[c] = t;
                rig.paths[c] = AnimationUtility.CalculateTransformPath(t, rig.root);
                rig.rootRest[c] = Quaternion.Inverse(rig.R) * t.rotation;
                rig.p[c] = rig.root.InverseTransformPoint(t.position);

                Transform par = t.parent;
                if (par == null || par == rig.root)
                {
                    rig.parentRest[c] = Quaternion.identity;
                    rig.parentCanon[c] = null;
                }
                else
                {
                    rig.parentRest[c] = Quaternion.Inverse(rig.R) * par.rotation;
                    rig.parentCanon[c] = Canon(par.name);
                }
            }

            string[] need =
            {
                "Hips", "LeftArm", "RightArm", "LeftForeArm", "RightForeArm",
                "LeftUpLeg", "RightUpLeg", "LeftLeg", "RightLeg", "LeftFoot", "RightFoot",
            };
            List<string> missing = need.Where(c => !rig.bones.ContainsKey(c)).ToList();
            if (missing.Count > 0)
            {
                rig.problem = "missing bones: " + string.Join(", ", missing.ToArray());
                return rig;
            }

            // Character axes in root-local space: up from hips->neck (or
            // spine2), forward from the direction the toes point.
            Vector3 hipsP = rig.p["Hips"];
            string upBone = null;
            foreach (string cand in new[] { "Neck", "Spine2", "Spine", "Head" })
            {
                if (rig.p.ContainsKey(cand)) { upBone = cand; break; }
            }
            rig.up = upBone != null ? (rig.p[upBone] - hipsP).normalized : Vector3.up;
            if (rig.up.sqrMagnitude < 0.0001f) rig.up = Vector3.up;

            Vector3 toeP = FindToe(inst.transform, rig, "LeftFoot");
            Vector3 fwdRaw = toeP - rig.p["LeftFoot"];
            fwdRaw -= rig.up * Vector3.Dot(fwdRaw, rig.up);
            if (fwdRaw.sqrMagnitude < 0.000001f)
            {
                Debug.LogWarning("WENDIGO: no toe bone - assuming root-local +Z forward");
                fwdRaw = Vector3.forward;
            }
            rig.fwd = fwdRaw.normalized;
            rig.right = Vector3.Cross(rig.up, rig.fwd).normalized;
            rig.fwd = Vector3.Cross(rig.fwd, rig.up).normalized; // re-orthogonalise

            string headBone = rig.bones.ContainsKey("Head") ? "Head"
                            : upBone != null ? upBone : "Hips";
            rig.hipHeight = Mathf.Max(0.01f, Vector3.Dot(rig.p[headBone] - hipsP, rig.up));

            // Elbow hinges: curl the wrist toward a point just in front of
            // the shoulder. Knee hinges: pull the ankle toward just behind
            // the hips. The cross product picks the axis, a 10 degree test
            // picks the sign.
            rig.hingeAxis["LeftForeArm"]  = HingeAxis(rig, "LeftForeArm", "LeftHand",
                                          ShoulderPoint(rig, "LeftShoulder", "LeftArm") + rig.fwd * (0.25f * rig.hipHeight), true);
            rig.hingeAxis["RightForeArm"] = HingeAxis(rig, "RightForeArm", "RightHand",
                                          ShoulderPoint(rig, "RightShoulder", "RightArm") + rig.fwd * (0.25f * rig.hipHeight), true);
            rig.hingeAxis["LeftLeg"]  = HingeAxis(rig, "LeftLeg", "LeftFoot",
                                          hipsP - rig.fwd * (0.40f * rig.hipHeight), true);
            rig.hingeAxis["RightLeg"] = HingeAxis(rig, "RightLeg", "RightFoot",
                                          hipsP - rig.fwd * (0.40f * rig.hipHeight), true);

            // How far the arms hang from vertical in the rest pose: a
            // T-pose needs ~75 degrees of lowering in every clip, an
            // A-pose much less.
            rig.lowerL = LowerFor(rig, "LeftShoulder", "LeftForeArm", SIDE_L);
            rig.lowerR = LowerFor(rig, "RightShoulder", "RightForeArm", SIDE_R);

            rig.hipsRestLocalPos = rig.bones["Hips"].localPosition;
            rig.hipsParentInv = Quaternion.Inverse(rig.parentRest["Hips"]);

            rig.order = Order.Where(c => rig.bones.ContainsKey(c)).ToArray();
            rig.ok = true;
            return rig;
        }

        static Vector3 ShoulderPoint(Rig rig, string shoulderCanon, string armCanon)
        {
            Vector3 v;
            if (rig.p.TryGetValue(shoulderCanon, out v)) return v;
            if (rig.p.TryGetValue(armCanon, out v)) return v;
            return rig.p["Hips"] + rig.up * rig.hipHeight;
        }

        static Vector3 FindToe(Transform root, Rig rig, string footCanon)
        {
            Transform foot = rig.bones[footCanon];
            foreach (Transform c in foot.GetComponentsInChildren<Transform>(true))
            {
                if (c == foot) continue;
                if (c.name.ToLowerInvariant().Contains("toe"))
                    return rig.root.InverseTransformPoint(c.position);
            }
            // Fall back to the first child (toe end or similar).
            if (foot.childCount > 0)
                return rig.root.InverseTransformPoint(foot.GetChild(0).position);
            return rig.p[footCanon] + rig.fwd * 0.1f;
        }

        static Vector3 HingeAxis(Rig rig, string jointCanon, string effectorCanon, Vector3 target, bool flipForSign)
        {
            Vector3 joint = rig.p[jointCanon];
            Vector3 eff = rig.p[effectorCanon];
            Vector3 v = eff - joint;
            Vector3 w = target - joint;
            Vector3 axis = Vector3.Cross(v, w);
            if (axis.sqrMagnitude < 0.000001f)
                axis = Vector3.Cross(v, rig.up);
            if (axis.sqrMagnitude < 0.000001f)
                axis = rig.right;
            axis.Normalize();

            if (flipForSign)
            {
                // Rotating the effector by +10 degrees must move it closer
                // to the target; otherwise the axis points the wrong way.
                Vector3 moved = joint + Quaternion.AngleAxis(10f, axis) * v;
                if ((moved - target).sqrMagnitude > (eff - target).sqrMagnitude)
                    axis = -axis;
            }
            return axis;
        }

        static float LowerFor(Rig rig, string shoulderCanon, string elbowCanon, int side)
        {
            if (!rig.bones.ContainsKey(shoulderCanon) || !rig.bones.ContainsKey(elbowCanon))
                return 0f;
            Vector3 armDir = rig.p[elbowCanon] - rig.p[shoulderCanon];
            if (armDir.sqrMagnitude < 0.000001f) return 0f;
            float fromVertical = Vector3.Angle(-rig.up, armDir);
            return Mathf.Max(0f, fromVertical - 12f);
        }

        public string Summary()
        {
            return "WENDIGO RIG: bones=" + bones.Count +
                   " order=" + order.Length +
                   " fwd=" + F(fwd) + " up=" + F(up) + " right=" + F(right) +
                   " hipHeight=" + hipHeight.ToString("F3") +
                   " lowerL=" + lowerL.ToString("F1") + " lowerR=" + lowerR.ToString("F1") +
                   " hingeElbowL=" + F(hingeAxis.ContainsKey("LeftForeArm") ? hingeAxis["LeftForeArm"] : Vector3.zero) +
                   " hingeKneeL=" + F(hingeAxis.ContainsKey("LeftLeg") ? hingeAxis["LeftLeg"] : Vector3.zero) +
                   " hipsPath='" + (paths.ContainsKey("Hips") ? paths["Hips"] : "?") + "'";
        }

        static string F(Vector3 v)
        {
            return "(" + v.x.ToString("F2") + "," + v.y.ToString("F2") + "," + v.z.ToString("F2") + ")";
        }

        public static string Canon(string name)
        {
            string n = name;
            int i = n.LastIndexOf(':');
            if (i >= 0) n = n.Substring(i + 1);
            foreach (string c in Wanted)
                if (string.Equals(n, c, System.StringComparison.OrdinalIgnoreCase))
                    return c;
            return null;
        }
    }

    // -------------------------------------------------------------------
    // Pose authoring
    // -------------------------------------------------------------------

    sealed class Pose
    {
        public readonly Dictionary<string, Quaternion> d = new Dictionary<string, Quaternion>();
        public Vector3 hipsOffset;

        public void Set(string canon, Quaternion q) { d[canon] = q; }
        public Quaternion D(string canon)
        {
            Quaternion q;
            return d.TryGetValue(canon, out q) ? q : Quaternion.identity;
        }
    }

    static Quaternion Seq(params Quaternion[] firstToLast)
    {
        Quaternion q = firstToLast[0];
        for (int i = 1; i < firstToLast.Length; i++)
            q = firstToLast[i] * q;
        return q;
    }

    // --- Idle: four seconds of breathing, scanning and weight shifting.
    static Pose IdlePose(Rig r, float p)
    {
        Pose o = new Pose();
        float breath = Mathf.Sin(4f * Mathf.PI * p);        // two breaths per loop
        float sway   = Mathf.Sin(2f * Mathf.PI * p);        // slow weight shift
        float nod    = Mathf.Cos(4f * Mathf.PI * p);
        float armS   = Mathf.Sin(4f * Mathf.PI * p + 0.6f);
        float H = r.hipHeight;

        o.Set("Hips", Seq(r.Yaw(2f * sway), r.Roll(1.5f * sway), r.SagUp(0.6f * breath)));
        o.hipsOffset = r.right * (0.010f * H * sway) + r.up * (0.007f * H * breath);

        o.Set("Spine",  Seq(r.SagUp(2.0f + 1.0f * breath), r.Yaw(-1.2f * sway)));
        o.Set("Spine1", Seq(r.SagUp(1.5f + 1.2f * breath), r.Yaw(-1.6f * sway)));
        o.Set("Spine2", Seq(r.SagUp(1.0f + 1.5f * breath), r.Roll(1.0f * sway)));
        o.Set("Neck",   r.SagUp(-3.5f - 1.2f * breath));
        o.Set("Head",   Seq(r.SagUp(-1.0f - 0.5f * breath),
                            r.Yaw(6f * sway),
                            r.Roll(1.5f * nod)));

        o.Set("LeftShoulder",  r.SagUp(1.0f + 0.8f * breath));
        o.Set("RightShoulder", r.SagUp(1.0f + 0.8f * breath));

        o.Set("LeftArm",  Seq(r.Front(-r.lowerL + 2f, SIDE_L), r.Sag(1.4f * armS)));
        o.Set("RightArm", Seq(r.Front(-r.lowerR + 2f, SIDE_R), r.Sag(-1.4f * armS)));
        o.Set("LeftForeArm",  r.Hinge("LeftForeArm",  20f + 2.5f * breath));
        o.Set("RightForeArm", r.Hinge("RightForeArm", 21.5f + 2.5f * breath));

        o.Set("LeftUpLeg",  Seq(r.Front(-1.5f, SIDE_L), r.Sag(0.6f * sway)));
        o.Set("RightUpLeg", Seq(r.Front(-1.5f, SIDE_R), r.Sag(-0.6f * sway)));
        o.Set("LeftLeg",  r.Hinge("LeftLeg",  4f));
        o.Set("RightLeg", r.Hinge("RightLeg", 4f));
        o.Set("LeftFoot",  r.SagUp(0f));
        o.Set("RightFoot", r.SagUp(0f));
        return o;
    }

    // --- Walk: a deliberate stalk. 1.2 seconds, two steps.
    static Pose WalkPose(Rig r, float p)
    {
        Pose o = new Pose();
        float s   = Mathf.Sin(2f * Mathf.PI * p);           // left-leg phase
        float c2  = Mathf.Cos(4f * Mathf.PI * p);           // twice-per-cycle bob
        float H   = r.hipHeight;

        float thighL = 26f * s;
        float thighR = -26f * s;

        o.Set("Hips", Seq(r.SagUp(3f), r.Yaw(5f * s), r.Roll(3f * s)));
        o.hipsOffset = r.right * (-0.012f * H * c2) + r.up * (-0.018f * H * c2);

        o.Set("Spine",  Seq(r.SagUp(2.0f), r.Yaw(-0.8f * s)));
        o.Set("Spine1", Seq(r.SagUp(1.5f), r.Yaw(-2.4f * s)));
        o.Set("Spine2", Seq(r.SagUp(1.0f), r.Yaw(-0.8f * s), r.Roll(-1.5f * s)));
        o.Set("Neck",   r.SagUp(-7.2f + 0.5f * c2));
        o.Set("Head",   Seq(r.SagUp(-0.5f), r.Yaw(4.8f * s)));

        o.Set("LeftShoulder",  r.SagUp(1.5f));
        o.Set("RightShoulder", r.SagUp(1.5f));

        o.Set("LeftArm",  Seq(r.Front(-r.lowerL + 3f, SIDE_L), r.Sag(-15.6f * s)));
        o.Set("RightArm", Seq(r.Front(-r.lowerR + 3f, SIDE_R), r.Sag(15.6f * s)));
        o.Set("LeftForeArm",  r.Hinge("LeftForeArm",  25f - 5f * s));
        o.Set("RightForeArm", r.Hinge("RightForeArm", 25f + 5f * s));

        o.Set("LeftUpLeg",  Seq(r.Front(2f, SIDE_L), r.Sag(thighL)));
        o.Set("RightUpLeg", Seq(r.Front(2f, SIDE_R), r.Sag(thighR)));
        o.Set("LeftLeg",  r.Hinge("LeftLeg",  KneeWalk(s)));
        o.Set("RightLeg", r.Hinge("RightLeg", KneeWalk(-s)));
        o.Set("LeftFoot",  r.Sag(AnkleWalk(p)));
        o.Set("RightFoot", r.Sag(AnkleWalk(p + 0.5f)));
        return o;
    }

    static float KneeWalk(float phaseSigned)
    {
        // Swing leg (phase > 0) bends hard, stance leg stays soft.
        float swing = Mathf.Max(0f, phaseSigned);
        return 6f + 50f * Mathf.Pow(swing, 1.15f);
    }

    static float AnkleWalk(float p)
    {
        p = p - Mathf.Floor(p);
        return 8f * Mathf.Cos(2f * Mathf.PI * p)
             - 3f * Mathf.Cos(4f * Mathf.PI * p)
             - 1.5f * Mathf.Cos(6f * Mathf.PI * p);
    }

    // --- Run: 0.7 seconds, deep lean, locked elbows, high knees.
    static Pose RunPose(Rig r, float p)
    {
        Pose o = new Pose();
        float s  = Mathf.Sin(2f * Mathf.PI * p);
        float c2 = Mathf.Cos(4f * Mathf.PI * p);
        float H  = r.hipHeight;

        float thighL = 44f * s;
        float thighR = -44f * s;

        o.Set("Hips", Seq(r.SagUp(6f), r.Yaw(8f * s), r.Roll(4f * s)));
        o.hipsOffset = r.right * (-0.018f * H * c2) + r.up * (-0.035f * H * c2);

        o.Set("Spine",  Seq(r.SagUp(5.0f), r.Yaw(-1.5f * s)));
        o.Set("Spine1", Seq(r.SagUp(4.0f), r.Yaw(-4.5f * s)));
        o.Set("Spine2", Seq(r.SagUp(3.0f), r.Yaw(-1.5f * s), r.Roll(-2f * s)));
        o.Set("Neck",   r.SagUp(-14f + 1.5f * c2));
        o.Set("Head",   Seq(r.SagUp(-2f), r.Yaw(7f * s), r.SagUp(3f * Mathf.Sin(4f * Mathf.PI * p + 0.8f))));

        o.Set("LeftShoulder",  r.SagUp(5f - 3f * s));
        o.Set("RightShoulder", r.SagUp(5f + 3f * s));

        o.Set("LeftArm",  Seq(r.Front(-r.lowerL + 8f, SIDE_L), r.Sag(-37f * s)));
        o.Set("RightArm", Seq(r.Front(-r.lowerR + 8f, SIDE_R), r.Sag(37f * s)));
        o.Set("LeftForeArm",  r.Hinge("LeftForeArm",  75f + 8f * (0.5f - 0.5f * s)));
        o.Set("RightForeArm", r.Hinge("RightForeArm", 75f + 8f * (0.5f + 0.5f * s)));

        o.Set("LeftUpLeg",  Seq(r.Front(3f, SIDE_L), r.Sag(thighL)));
        o.Set("RightUpLeg", Seq(r.Front(3f, SIDE_R), r.Sag(thighR)));
        o.Set("LeftLeg",  r.Hinge("LeftLeg",  KneeRun(s)));
        o.Set("RightLeg", r.Hinge("RightLeg", KneeRun(-s)));
        o.Set("LeftFoot",  r.Sag(AnkleRun(p)));
        o.Set("RightFoot", r.Sag(AnkleRun(p + 0.5f)));
        return o;
    }

    static float KneeRun(float phaseSigned)
    {
        float swing = Mathf.Max(0f, phaseSigned);
        float stance = Mathf.Max(0f, -phaseSigned);
        return 8f + 70f * swing + 35f * stance;
    }

    static float AnkleRun(float p)
    {
        p = p - Mathf.Floor(p);
        return 12f * Mathf.Cos(2f * Mathf.PI * p)
             - 4f * Mathf.Cos(4f * Mathf.PI * p)
             - 2f * Mathf.Cos(6f * Mathf.PI * p);
    }

    // --- Chase: the showpiece. Deep predatory lean, arms thrown
    // forward to grab, one big bound per cycle (a loping gait), head
    // thrust out and snarling nods on every bound.
    static Pose ChasePose(Rig r, float p)
    {
        Pose o = new Pose();
        float s  = Mathf.Sin(2f * Mathf.PI * p);
        float c2 = Mathf.Cos(4f * Mathf.PI * p);
        float s2 = Mathf.Sin(4f * Mathf.PI * p);
        float H  = r.hipHeight;

        // Asymmetric stride: strong drive, quick recovery.
        float thighL = 52f * s + 10f * Mathf.Sin(4f * Mathf.PI * p + 1.0f);
        float thighR = -52f * s - 10f * Mathf.Sin(4f * Mathf.PI * p + 1.0f);

        o.Set("Hips", Seq(r.SagUp(9f + 2f * s2), r.Yaw(6f * s), r.Roll(4f * s)));
        o.hipsOffset = r.right * (-0.016f * H * c2)
                     + r.up * (-0.030f * H * c2 + 0.020f * H * s)
                     + r.fwd * (0.012f * H * s);

        o.Set("Spine",  Seq(r.SagUp(7.0f), r.Yaw(-2.0f * s)));
        o.Set("Spine1", Seq(r.SagUp(6.0f + 3f * Mathf.Sin(4f * Mathf.PI * p + 0.5f)), r.Yaw(-6.0f * s)));
        o.Set("Spine2", Seq(r.SagUp(5.0f), r.Yaw(-3.0f * s), r.Roll(-2.5f * s)));
        o.Set("Neck",   r.SagUp(-22f + 2f * c2));
        o.Set("Head",   Seq(r.SagUp(-3f + 4f * Mathf.Sin(4f * Mathf.PI * p + 1.0f)),
                            r.Yaw(11f * s),
                            r.Roll(2f * s2)));

        o.Set("LeftShoulder",  Seq(r.SagUp(10f - 5f * s), r.Front(-5f, SIDE_L)));
        o.Set("RightShoulder", Seq(r.SagUp(10f + 5f * s), r.Front(-5f, SIDE_R)));

        o.Set("LeftArm",  Seq(r.Front(-r.lowerL + 10f, SIDE_L), r.Sag(45f - 14f * s)));
        o.Set("RightArm", Seq(r.Front(-r.lowerR + 10f, SIDE_R), r.Sag(45f + 14f * s)));
        o.Set("LeftForeArm",  r.Hinge("LeftForeArm",  42f + 16f * (0.5f + 0.5f * Mathf.Sin(4f * Mathf.PI * p + 1.0f))));
        o.Set("RightForeArm", r.Hinge("RightForeArm", 42f + 16f * (0.5f + 0.5f * Mathf.Sin(4f * Mathf.PI * p + 1.0f + Mathf.PI))));

        o.Set("LeftUpLeg",  Seq(r.Front(6f, SIDE_L), r.Sag(thighL)));
        o.Set("RightUpLeg", Seq(r.Front(6f, SIDE_R), r.Sag(thighR)));
        o.Set("LeftLeg",  r.Hinge("LeftLeg",  KneeChase(s)));
        o.Set("RightLeg", r.Hinge("RightLeg", KneeChase(-s)));
        o.Set("LeftFoot",  r.Sag(AnkleChase(p)));
        o.Set("RightFoot", r.Sag(AnkleChase(p + 0.5f)));
        return o;
    }

    static float KneeChase(float phaseSigned)
    {
        float swing = Mathf.Max(0f, phaseSigned);
        float stance = Mathf.Max(0f, -phaseSigned);
        return 12f + 80f * swing + 45f * Mathf.Pow(stance, 1.1f);
    }

    static float AnkleChase(float p)
    {
        p = p - Mathf.Floor(p);
        return 14f * Mathf.Cos(2f * Mathf.PI * p)
             - 5f * Mathf.Cos(4f * Mathf.PI * p)
             - 2f * Mathf.Cos(6f * Mathf.PI * p);
    }

    // -------------------------------------------------------------------
    // Clip compilation
    // -------------------------------------------------------------------

    static AnimationClip BuildClip(Rig rig, string name, float dur, System.Func<Rig, float, Pose> fn)
    {
        AnimationClip clip = new AnimationClip();
        clip.name = name;
        clip.frameRate = 60f;

        string assetPath = ClipsDir + "/" + name + ".anim";
        AssetDatabase.CreateAsset(clip, assetPath);

        Dictionary<string, List<KeyValuePair<float, Quaternion>>> rot =
            new Dictionary<string, List<KeyValuePair<float, Quaternion>>>();
        foreach (string c in rig.order)
            rot[c] = new List<KeyValuePair<float, Quaternion>>();

        List<KeyValuePair<float, float>> posX = new List<KeyValuePair<float, float>>();
        List<KeyValuePair<float, float>> posY = new List<KeyValuePair<float, float>>();
        List<KeyValuePair<float, float>> posZ = new List<KeyValuePair<float, float>>();

        int n = Mathf.Max(8, Mathf.RoundToInt(dur * 60f));
        float h = dur / n;

        Dictionary<string, Quaternion> W = new Dictionary<string, Quaternion>();

        for (int i = 0; i <= n; i++)
        {
            float t = i * h;
            Pose pose = fn(rig, t / dur);

            W.Clear();
            foreach (string c in rig.order)
            {
                Quaternion Wb = pose.D(c) * rig.rootRest[c];
                W[c] = Wb;
                Quaternion Wp = rig.ParentW(c, W);
                Quaternion local = Quaternion.Inverse(Wp) * Wb;
                rot[c].Add(new KeyValuePair<float, Quaternion>(t, local));
            }

            Vector3 off = rig.hipsParentInv * pose.hipsOffset;
            Vector3 lp = rig.hipsRestLocalPos + off;
            posX.Add(new KeyValuePair<float, float>(t, lp.x));
            posY.Add(new KeyValuePair<float, float>(t, lp.y));
            posZ.Add(new KeyValuePair<float, float>(t, lp.z));
        }

        foreach (string c in rig.order)
        {
            string path = rig.paths[c];
            SetRotCurves(clip, path, rot[c]);
        }

        string hipsPath = rig.paths["Hips"];
        SetPosCurve(clip, hipsPath, "x", posX);
        SetPosCurve(clip, hipsPath, "y", posY);
        SetPosCurve(clip, hipsPath, "z", posZ);

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        EditorUtility.SetDirty(clip);
        Debug.Log("WENDIGO clip: '" + name + "' dur=" + dur.ToString("F2") +
                  "s bones=" + rig.order.Length + " path(Hips)='" + hipsPath + "'");
        return clip;
    }

    static void SetRotCurves(AnimationClip clip, string path, List<KeyValuePair<float, Quaternion>> keys)
    {
        string[] comp = { "x", "y", "z", "w" };
        for (int k = 0; k < 4; k++)
        {
            List<KeyValuePair<float, float>> vals = new List<KeyValuePair<float, float>>(keys.Count);
            foreach (KeyValuePair<float, Quaternion> kv in keys)
                vals.Add(new KeyValuePair<float, float>(kv.Key, Comp(kv.Value, k)));

            AnimationCurve curve = CycCurve(vals);
            AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalRotation." + comp[k]),
                curve);
        }
    }

    static void SetPosCurve(AnimationClip clip, string path, string axis, List<KeyValuePair<float, float>> vals)
    {
        AnimationCurve curve = CycCurve(vals);
        AnimationUtility.SetEditorCurve(clip,
            EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalPosition." + axis),
            curve);
    }

    static float Comp(Quaternion q, int k)
    {
        switch (k)
        {
            case 0: return q.x;
            case 1: return q.y;
            case 2: return q.z;
            default: return q.w;
        }
    }

    // Keys are sampled uniformly and the first/last values match, so the
    // tangents come from a cyclic Catmull-Rom stencil: the curve leaves
    // t=0 with the same slope it arrives at t=dur with.
    static AnimationCurve CycCurve(List<KeyValuePair<float, float>> keys)
    {
        int count = keys.Count;
        if (count < 2)
            return new AnimationCurve(new Keyframe(keys[0].Key, keys[0].Value));

        int m = count - 1;               // unique keys; last duplicates first
        float dur = keys[count - 1].Key;
        float step = dur / m;

        float[] slope = new float[m];
        for (int i = 0; i < m; i++)
        {
            float vPrev = keys[(i - 1 + m) % m].Value;
            float vNext = keys[(i + 1) % m].Value;
            slope[i] = (vNext - vPrev) / (2f * step);
        }

        Keyframe[] outKeys = new Keyframe[count];
        for (int i = 0; i < count; i++)
        {
            int s = i < m ? i : 0;       // duplicate final key copies the first slope
            outKeys[i] = new Keyframe(keys[i].Key, keys[i].Value, slope[s], slope[s]);
        }
        return new AnimationCurve(outKeys);
    }

    // -------------------------------------------------------------------
    // Controller
    // -------------------------------------------------------------------

    static AnimatorController BuildController(AnimationClip idle, AnimationClip walk,
                                              AnimationClip run, AnimationClip chase)
    {
        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath) != null)
            AssetDatabase.DeleteAsset(CtrlPath);

        AnimatorController ctrl = AnimatorController.CreateAnimatorControllerAtPath(CtrlPath);
        AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

        AnimatorState sIdle = sm.AddState("Idle");
        AnimatorState sWalk = sm.AddState("Walk");
        AnimatorState sRun  = sm.AddState("Run");
        AnimatorState sChase = sm.AddState("Chase");

        sIdle.motion = idle;   sIdle.speed = 1.4f;   // dwell a little over 2.8s
        sWalk.motion = walk;   sWalk.speed = 1.0f;
        sRun.motion  = run;    sRun.speed  = 1.0f;
        sChase.motion = chase; sChase.speed = 1.0f;

        sm.defaultState = sIdle;

        Link(sIdle, sWalk);
        Link(sWalk, sRun);
        Link(sRun, sChase);
        Link(sChase, sIdle);

        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();
        Debug.Log("WENDIGO controller: Idle -> Walk -> Run -> Chase -> Idle");
        return ctrl;
    }

    static void Link(AnimatorState from, AnimatorState to)
    {
        AnimatorStateTransition tr = from.AddTransition(to);
        tr.hasExitTime = true;
        tr.exitTime = 0.99f;
        tr.hasFixedDuration = false;     // duration in normalized source time
        tr.duration = 0.25f;
        tr.offset = 0f;
        tr.canTransitionToSelf = false;
        // interruptionSource defaults to None in this Unity version.
    }

    // -------------------------------------------------------------------
    // Build
    // -------------------------------------------------------------------

    static bool Build()
    {
        try
        {
            ConfigureImporter();

            if (AssetDatabase.IsValidFolder(ClipsDir))
                AssetDatabase.DeleteAsset(ClipsDir);
            AssetDatabase.CreateFolder("Assets/wendigo-animation", "clips");
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null)
                AssetDatabase.DeleteAsset(PrefabPath);

            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (fbx == null) { Debug.LogError("WENDIGO: FBX missing"); return false; }

            // InstantiatePrefab guarantees a connected instance (plain
            // Object.Instantiate does not in Unity 6); unpack it so the
            // saved prefab is standalone instead of a variant of the FBX.
            GameObject inst = PrefabUtility.InstantiatePrefab(fbx) as GameObject;
            if (inst == null) inst = Object.Instantiate(fbx);
            if (PrefabUtility.IsPartOfPrefabInstance(inst))
                PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            inst.name = "Wendigo";

            GroundPivot(inst);

            Rig rig = Rig.Capture(inst);
            if (!rig.ok) { Debug.LogError("WENDIGO: rig capture failed - " + rig.problem); Object.DestroyImmediate(inst); return false; }
            Debug.Log(rig.Summary());

            AnimationClip idle  = BuildClip(rig, "Wendigo_Idle",  4.0f, IdlePose);
            AnimationClip walk  = BuildClip(rig, "Wendigo_Walk",  1.2f, WalkPose);
            AnimationClip run   = BuildClip(rig, "Wendigo_Run",   0.7f, RunPose);
            AnimationClip chase = BuildClip(rig, "Wendigo_Chase", 1.0f, ChasePose);
            AssetDatabase.SaveAssets();

            AnimatorController ctrl = BuildController(idle, walk, run, chase);

            SkinnedMeshRenderer smr = inst.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr == null) { Debug.LogError("WENDIGO: no SkinnedMeshRenderer"); Object.DestroyImmediate(inst); return false; }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (mat != null)
            {
                smr.sharedMaterial = mat;
                Debug.Log("WENDIGO material: " + mat.name + " shader=" + mat.shader.name);
            }
            else
            {
                Debug.LogWarning("WENDIGO: external material missing, keeping FBX material");
            }

            Animator animator = inst.GetComponent<Animator>();
            if (animator == null) animator = inst.GetComponentInChildren<Animator>(true);
            if (animator == null) animator = inst.AddComponent<Animator>();
            animator.runtimeAnimatorController = ctrl;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Debug.Log("WENDIGO animator: avatar=" + (animator.avatar != null) +
                      " ctrl=" + (animator.runtimeAnimatorController != null));

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(inst, PrefabPath);
            Object.DestroyImmediate(inst);
            if (saved == null) { Debug.LogError("WENDIGO: prefab save failed"); return false; }

            Animator savedAnim = saved.GetComponent<Animator>();
            Debug.Log("WENDIGO prefab saved: animator=" + (savedAnim != null) +
                      " ctrl=" + (savedAnim != null && savedAnim.runtimeAnimatorController != null));

            RenderPreviews(saved, rig);

            if (!Directory.Exists(OutDir)) Directory.CreateDirectory(OutDir);

            // The four clips go in as main assets too: dependencies are
            // packed into the bundle but are not addressable by name, so
            // LoadAsset<AnimationClip>("Wendigo_Idle") would miss them and
            // the verify could not prove the animation data shipped.
            string[] clipPaths =
            {
                ClipsDir + "/Wendigo_Idle.anim",
                ClipsDir + "/Wendigo_Walk.anim",
                ClipsDir + "/Wendigo_Run.anim",
                ClipsDir + "/Wendigo_Chase.anim",
            };

            AssetBundleBuild[] builds =
            {
                new AssetBundleBuild
                {
                    assetBundleName = BundleName,
                    assetNames = new[] { PrefabPath, CtrlPath }.Concat(clipPaths).ToArray()
                }
            };

            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                OutDir, builds, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);

            string built = Path.Combine(OutDir, BundleName);
            if (manifest == null || !File.Exists(built))
            {
                Debug.LogError("WENDIGO: bundle build FAILED");
                return false;
            }

            Debug.Log("WENDIGO: bundle built size=" + new FileInfo(built).Length);
            return Verify(built);
        }
        catch (System.Exception ex)
        {
            Debug.LogError("WENDIGO FAILED: " + ex);
            return false;
        }
    }

    static bool Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        if (bundle == null) { Debug.LogError("WENDIGOVERIFY: could not load bundle"); return false; }

        foreach (string n in bundle.GetAllAssetNames())
            Debug.Log("WENDIGOVERIFY asset: " + n);

        GameObject prefab = bundle.LoadAsset<GameObject>("Wendigo");
        Animator a = prefab != null ? prefab.GetComponent<Animator>() : null;
        if (a == null && prefab != null) a = prefab.GetComponentInChildren<Animator>(true);

        // A controller that comes back out of a bundle does not cast to the
        // editor AnimatorController type, so the state machine is read from
        // the asset on disk - the same file that was just packed into the
        // bundle. The bundle side still proves the reference survived:
        // the prefab's animator reports a controller.
        int states = 0;
        string defaultState = "?";
        RuntimeAnimatorController rac = a != null ? a.runtimeAnimatorController : null;
        AnimatorController ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac != null && ac.layers.Length > 0)
        {
            AnimatorStateMachine sm = ac.layers[0].stateMachine;
            states = sm.states.Length;
            defaultState = sm.defaultState != null ? sm.defaultState.name : "?";
        }

        SkinnedMeshRenderer smr = prefab != null ? prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
        int bones = smr != null ? smr.bones.Length : 0;
        string shader = smr != null && smr.sharedMaterial != null && smr.sharedMaterial.shader != null
                            ? smr.sharedMaterial.shader.name : "none";
        int clipCount = bundle.LoadAllAssets<AnimationClip>().Length;
        bool fourClips =
            bundle.LoadAsset<AnimationClip>("Wendigo_Idle")  != null &&
            bundle.LoadAsset<AnimationClip>("Wendigo_Walk")  != null &&
            bundle.LoadAsset<AnimationClip>("Wendigo_Run")   != null &&
            bundle.LoadAsset<AnimationClip>("Wendigo_Chase") != null;
        bool textured = smr != null && smr.sharedMaterial != null &&
                        smr.sharedMaterial.GetTexture("_BaseMap") != null;

        Bounds bounds = new Bounds();
        float height = 0f;
        if (smr != null) { bounds = smr.bounds; height = bounds.size.y; }

        Debug.Log("WENDIGOVERIFY: prefab=" + (prefab != null) +
                  " animator=" + (a != null) +
                  " ctrl=" + (rac != null) +
                  " states=" + states +
                  " default=" + defaultState +
                  " clips=" + clipCount +
                  " smr=" + (smr != null) +
                  " bones=" + bones +
                  " shader=" + shader +
                  " textured=" + textured +
                  " height=" + height.ToString("F2") +
                  " size=" + new FileInfo(bundlePath).Length);

        bundle.Unload(true);

        return prefab != null && a != null && rac != null && states == 4 &&
               defaultState == "Idle" && fourClips && smr != null &&
               bones > 0 && textured && shader.Contains("Lit");
    }

    // -------------------------------------------------------------------
    // Preview renders: pose the saved prefab with each clip and shoot
    // front/side frames to Temp\opencode\wendigo_*.png so the poses can
    // be eyeballed before the bundle ever reaches the headset.
    // -------------------------------------------------------------------

    static void RenderPreviews(GameObject prefab, Rig rig)
    {
        if (prefab == null) return;

        GameObject camGo   = new GameObject("WendigoPreviewCam");
        GameObject lightGo = new GameObject("WendigoPreviewLight");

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

        RenderTexture rt = new RenderTexture(640, 640, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new Texture2D(640, 640, TextureFormat.RGBA32, false);
        cam.targetTexture = rt;

        GameObject inst = Object.Instantiate(prefab);
        Animator anim = inst.GetComponent<Animator>();
        if (anim == null) anim = inst.GetComponentInChildren<Animator>(true);
        if (anim != null) anim.enabled = false;   // let SampleAnimation own the pose

        Bounds bounds = Measure(inst);
        Quaternion rootRot = inst.transform.rotation;
        Vector3 wFwd   = (rootRot * rig.fwd).normalized;
        Vector3 wRight = (rootRot * rig.right).normalized;
        Vector3 mid = bounds.center;
        float dist = Mathf.Max(bounds.size.magnitude * 1.6f, bounds.size.y * 2.2f);

        Debug.Log("WENDIGO preview: bounds=" + bounds.size.ToString("F2") +
                  " dist=" + dist.ToString("F2"));

        (string clip, float t, string label)[] shots =
        {
            ("Wendigo_Idle",  1.00f, "idle"),
            ("Wendigo_Walk",  0.30f, "walk"),
            ("Wendigo_Run",   0.175f, "run"),
            ("Wendigo_Chase", 0.25f, "chase"),
        };

        foreach (var (clipName, t, label) in shots)
        {
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipsDir + "/" + clipName + ".anim");
            if (clip == null) { Debug.LogWarning("WENDIGO preview: clip missing " + clipName); continue; }

            clip.SampleAnimation(inst, t);

            Shoot(cam, rt, tex, label + "_front", mid + wFwd * dist, mid);
            Shoot(cam, rt, tex, label + "_side",   mid + wRight * dist, mid);
        }

        Object.DestroyImmediate(inst);
        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);

        Debug.Log("WENDIGO previews written to " + PreviewDir);
    }

    static Bounds Measure(GameObject go)
    {
        Renderer[] rs = go.GetComponentsInChildren<Renderer>(true);
        if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
        Bounds b = rs[0].bounds;
        for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
        return b;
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
        tex.ReadPixels(new Rect(0, 0, 640, 640), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;

        File.WriteAllBytes(Path.Combine(PreviewDir, "wendigo_" + label + ".png"), tex.EncodeToPNG());
        Debug.Log("WENDIGO shot: wendigo_" + label + ".png");
    }
}
