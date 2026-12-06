using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Phase 1: configure the Gabriel FBX importer, force reimport, and dump
// everything Unity generates (clips + hierarchy) so we know the ground truth
// before wiring an AnimatorController. Also attempts a full bundle build.
public static class BuildGabrielBossBundle
{
    const string FbxPath = "Assets/GabrielBoss/source/Gabriel.fbx";
    const string BundleName = "gabboss";
    const string OutDir = "Assets/AssetBundleOutput";

    public static void BuildBatch()
    {
        bool ok = Build();
        EditorApplication.Exit(ok ? 0 : 1);
    }

    [MenuItem("Gabriel/Diagnose")]
    public static void Diagnose()
    {
        ConfigureImporter();
        DumpClips();
        DumpHierarchy();
    }

    static void ConfigureImporter()
    {
        ModelImporter mi = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
        if (mi == null) { Debug.LogError("GABBOSS: no ModelImporter at " + FbxPath); return; }

        mi.animationType = ModelImporterAnimationType.Generic;
        mi.importAnimation = true;
        mi.animationCompression = ModelImporterAnimationCompression.Off;
        mi.resampleCurves = true;

        // Ensure every imported clip loops (the boss animation should repeat).
        ModelImporterClipAnimation[] clipAnims = mi.clipAnimations;
        if (clipAnims == null || clipAnims.Length == 0)
        {
            // First import populates default clips; force a reimport pass so
            // clipAnimations becomes available, then we set loop below.
            mi.SaveAndReimport();
            mi = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
            clipAnims = mi != null ? mi.clipAnimations : null;
        }

        if (clipAnims != null)
        {
            foreach (ModelImporterClipAnimation ca in clipAnims)
            {
                ca.loopTime = true;
            }
            mi.clipAnimations = clipAnims;
            Debug.Log("GABBOSS: set loopTime on " + clipAnims.Length + " clips");
        }

        mi.SaveAndReimport();
        Debug.Log("GABBOSS: importer configured + reimported");
    }

    static void DumpClips()
    {
        Object[] all = AssetDatabase.LoadAllAssetsAtPath(FbxPath);
        AnimationClip[] clips = all.OfType<AnimationClip>().ToArray();
        Debug.Log("GABBOSS: AnimationClip count = " + clips.Length);
        foreach (AnimationClip c in clips)
        {
            int bindings = AnimationUtility.GetCurveBindings(c).Length;
            int tbindings = AnimationUtility.GetObjectReferenceCurveBindings(c).Length;
            Debug.Log("GABBOSS CLIP: name='" + c.name + "' len=" + c.length + "s curveBindings=" + bindings + " objBindings=" + tbindings);
        }

        AnimationClip[] legacy = all.OfType<AnimationClip>().Where(c => c.legacy).ToArray();
        Debug.Log("GABBOSS: legacy clips = " + legacy.Length);
    }

    static void DumpHierarchy()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (prefab == null) { Debug.LogError("GABBOSS: could not load FBX prefab"); return; }
        Debug.Log("GABBOSS: root = " + prefab.name);
        DumpTree(prefab.transform, 0);
    }

    static void DumpTree(Transform t, int depth)
    {
        if (depth > 4) return;
        string pad = new string(' ', depth * 2);
        string comp = "";
        if (t.GetComponent<SkinnedMeshRenderer>() != null) comp += " [SkinnedMesh]";
        if (t.GetComponent<MeshFilter>() != null) comp += " [MeshFilter]";
        if (t.GetComponent<Animator>() != null) comp += " [Animator]";
        Debug.Log("GABBOSS TREE: " + pad + t.name + comp);
        foreach (Transform c in t) DumpTree(c, depth + 1);
    }

    static bool Build()
    {
        try
        {
            ConfigureImporter();
            DumpClips();
            DumpHierarchy();

            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (fbx == null) { Debug.LogError("GABBOSS: FBX null"); return false; }

            // Wrapper root. Animator lives on the ROOT so it always survives the
            // prefab save; the model is a child that the Animator drives.
            GameObject root = new GameObject("GabrielBoss");

            // Instantiate the model as a child (keeps its rig + SkinnedMeshes).
            GameObject model = Object.Instantiate(fbx, root.transform, false);
            model.name = "Model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            // Build a controller from the FULL-BODY clip (all clips are identical
            // 490-binding full-rig actions; pick the first non-preview one).
            AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(FbxPath)
                .OfType<AnimationClip>().Where(c => !c.legacy && !c.name.StartsWith("__preview__")).ToArray();

            AnimationClip best = null;
            foreach (AnimationClip c in clips) { best = c; break; }

            string controllerPath = "Assets/GabrielBoss/GabrielBoss.controller";
            if (best != null)
            {
                AnimatorController ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
                if (ctrl == null)
                    ctrl = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);

                AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

                AnimatorState state0;
                if (sm.states.Length == 0)
                    state0 = sm.AddState(best.name);
                else
                    state0 = sm.states[0].state;

                state0.name = best.name;
                state0.motion = best;
                state0.speed = 1f;
                sm.defaultState = state0;
                EditorUtility.SetDirty(ctrl);
                AssetDatabase.SaveAssets();
                Debug.Log("GABBOSS: controller created with clip '" + best.name + "' loop");
            }
            else
            {
                Debug.LogWarning("GABBOSS: no clips found, controller skipped");
            }

            // Animator on the ROOT, explicitly assigned.
            Animator animator = root.AddComponent<Animator>();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.updateMode = AnimatorUpdateMode.Normal;
            AnimatorController ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (ac != null)
            {
                animator.runtimeAnimatorController = ac;
                Debug.Log("GABBOSS: root Animator assigned controller");
            }
            else
            {
                Debug.LogWarning("GABBOSS: controller asset null at runtime load");
            }

            string prefabPath = "Assets/GabrielBoss/GabrielBoss.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            if (saved == null) { Debug.LogError("GABBOSS: prefab save failed"); return false; }

            // Confirm the SAVED prefab kept the Animator.
            Animator savedAnim = saved.GetComponent<Animator>();
            Debug.Log("GABBOSS: saved prefab animator=" + (savedAnim != null) +
                      " ctrl=" + (savedAnim != null && savedAnim.runtimeAnimatorController != null));

            if (!Directory.Exists(OutDir)) Directory.CreateDirectory(OutDir);

            // Bundle BOTH the prefab and the controller so the reference resolves.
            AssetBundleBuild[] builds =
            {
                new AssetBundleBuild
                {
                    assetBundleName = BundleName,
                    assetNames = new[] { prefabPath, controllerPath }
                }
            };

            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                OutDir, builds, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);

            string built = Path.Combine(OutDir, BundleName);
            if (manifest == null || !File.Exists(built))
            {
                Debug.LogError("GABBOSS: bundle build FAILED");
                return false;
            }

            Debug.Log("GABBOSS: bundle built OK size=" + new FileInfo(built).Length);
            Verify(built);
            return true;
        }
        catch (System.Exception ex)
        {
            Debug.LogError("GABBOSS FAILED: " + ex);
            return false;
        }
    }

    static void Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        if (bundle == null) { Debug.LogError("GABBOSS VERIFY: could not load"); return; }

        foreach (string n in bundle.GetAllAssetNames())
            Debug.Log("GABBOSS VERIFY asset: " + n);

        GameObject prefab = bundle.LoadAsset<GameObject>("GabrielBoss");
        Debug.Log("GABBOSS VERIFY prefab=" + (prefab != null));
        if (prefab != null)
        {
            Animator a = prefab.GetComponent<Animator>();
            if (a == null) a = prefab.GetComponentInChildren<Animator>(true);
            Debug.Log("GABBOSS VERIFY animator=" + (a != null) + " ctrl=" + (a != null && a.runtimeAnimatorController != null));
            SkinnedMeshRenderer smr = prefab.GetComponentInChildren<SkinnedMeshRenderer>();
            Debug.Log("GABBOSS VERIFY skinned=" + (smr != null) + " bones=" + (smr != null ? smr.bones.Length : 0));
            if (smr != null)
                Debug.Log("GABBOSS VERIFY bounds=" + smr.bounds + " materials=" + smr.sharedMaterials.Length);
        }
        bundle.Unload(true);
    }
}
