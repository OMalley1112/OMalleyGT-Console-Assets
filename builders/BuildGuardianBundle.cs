using System.IO;
using UnityEditor;
using UnityEngine;

public static class BuildGuardianBundle
{
    const string BundleName = "guardian";
    const string OutDir = "Assets/AssetBundleOutput";
    const string WrapperPrefabPath = "Assets/Guardian/Guardian.prefab";
    const string LeapPath = "Assets/Guardian/GabrielLeap.wav";
    const string SlamPath = "Assets/Guardian/GabrielSlam.wav";
    const string RoarPath = "Assets/Guardian/GabrielRoar.wav";
    const string BeamPath = "Assets/Guardian/GabrielBeam.wav";
    const string SpearPath = "Assets/Guardian/GabrielSpear.wav";
    const string ImpactPath = "Assets/Guardian/GabrielImpact.wav";
    const string BlinkPath = "Assets/Guardian/GabrielBlink.wav";
    const string NovaPath = "Assets/Guardian/GabrielNova.wav";

    public static void BuildBatch()
    {
        bool ok = Build();
        EditorApplication.Exit(ok ? 0 : 1);
    }

    public static bool Build()
    {
        try
        {
            AudioClip leap = AssetDatabase.LoadAssetAtPath<AudioClip>(LeapPath);
            AudioClip slam = AssetDatabase.LoadAssetAtPath<AudioClip>(SlamPath);
            AudioClip roar = AssetDatabase.LoadAssetAtPath<AudioClip>(RoarPath);
            AudioClip beam = AssetDatabase.LoadAssetAtPath<AudioClip>(BeamPath);
            AudioClip spear = AssetDatabase.LoadAssetAtPath<AudioClip>(SpearPath);
            AudioClip impact = AssetDatabase.LoadAssetAtPath<AudioClip>(ImpactPath);
            AudioClip blink = AssetDatabase.LoadAssetAtPath<AudioClip>(BlinkPath);
            AudioClip nova = AssetDatabase.LoadAssetAtPath<AudioClip>(NovaPath);

            if (leap == null || slam == null || roar == null || beam == null || spear == null || impact == null || blink == null || nova == null)
            {
                Debug.LogError("GUARDIAN missing clips (leap/slam/roar/beam/spear/impact/blink/nova)");
                return false;
            }

            // Root is an invisible sound emitter (no renderers). The AudioSource lives
            // on a "Sound" child so asset-playsound(objectName:"Sound", clipName) works.
            GameObject root = new GameObject("Guardian");
            GameObject sound = new GameObject("Sound");
            sound.transform.SetParent(root.transform, false);

            AudioSource src = sound.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = false;
            src.spatialBlend = 1f;            // 3D: heard from the player's position
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 1f;
            src.maxDistance = 30f;
            src.dopplerLevel = 0f;
            src.volume = 1f;
            src.clip = slam;                  // default; swapped by name at runtime

            // Make sure the clips themselves are loadable by name in the bundle.
            // They must be included as assets so LoadAsset<AudioClip>("GabrielSlam") resolves.
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, WrapperPrefabPath);
            Object.DestroyImmediate(root);

            if (saved == null)
            {
                Debug.LogError("GUARDIAN failed to save prefab");
                return false;
            }

            if (!Directory.Exists(OutDir))
                Directory.CreateDirectory(OutDir);

            AssetBundleBuild[] builds =
            {
                new AssetBundleBuild
                {
                    assetBundleName = BundleName,
                    assetNames = new[]
                    {
                        WrapperPrefabPath,
                        LeapPath,
                        SlamPath,
                        RoarPath,
                        BeamPath,
                        SpearPath,
                        ImpactPath,
                        BlinkPath,
                        NovaPath
                    }
                }
            };

            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                OutDir, builds, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);

            string built = Path.Combine(OutDir, BundleName);
            if (manifest == null || !File.Exists(built))
            {
                Debug.LogError("GUARDIAN bundle build FAILED");
                return false;
            }

            Debug.Log("GUARDIAN built OK size=" + new FileInfo(built).Length);
            Verify(built);
            return true;
        }
        catch (System.Exception ex)
        {
            Debug.LogError("GUARDIAN FAILED: " + ex);
            return false;
        }
    }

    static void Verify(string bundlePath)
    {
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        if (bundle == null)
        {
            Debug.LogError("GUARDIAN VERIFY: could not load bundle");
            return;
        }

        foreach (string n in bundle.GetAllAssetNames())
            Debug.Log("GUARDIAN VERIFY asset: " + n);

        GameObject prefab = bundle.LoadAsset<GameObject>("Guardian");
        AudioSource src = prefab != null && prefab.transform.Find("Sound") != null
            ? prefab.transform.Find("Sound").GetComponent<AudioSource>()
            : null;

        AudioClip s = bundle.LoadAsset<AudioClip>("GabrielSlam");
        AudioClip l = bundle.LoadAsset<AudioClip>("GabrielLeap");
        AudioClip r = bundle.LoadAsset<AudioClip>("GabrielRoar");
        AudioClip bm = bundle.LoadAsset<AudioClip>("GabrielBeam");
        AudioClip sp = bundle.LoadAsset<AudioClip>("GabrielSpear");
        AudioClip im = bundle.LoadAsset<AudioClip>("GabrielImpact");
        AudioClip bl = bundle.LoadAsset<AudioClip>("GabrielBlink");
        AudioClip nv = bundle.LoadAsset<AudioClip>("GabrielNova");

        Debug.Log("GUARDIAN VERIFY prefab=" + (prefab != null) +
                  " src=" + (src != null) +
                  " slam=" + (s != null) +
                  " leap=" + (l != null) +
                  " roar=" + (r != null) +
                  " beam=" + (bm != null) +
                  " spear=" + (sp != null) +
                  " impact=" + (im != null) +
                  " blink=" + (bl != null) +
                  " nova=" + (nv != null));

        bundle.Unload(true);
    }
}
