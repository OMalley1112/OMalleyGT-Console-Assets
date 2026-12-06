using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// How wide is each console asset, really? An object subtends too much of
// the view at arm's length when its width passes roughly the square of its
// distance from the face, and past that each eye lands on a different part
// of it - it reads solid with one eye shut and doubles up with two. Every
// asset here is spawned three metres from the head, so this prints the
// width each one actually has, and the distance it would need for both
// eyes to fuse it. Run with -executeMethod MeasureSizes.Run
public static class MeasureSizes
{
    private const string Repo    = @"C:\Users\Charl\Downloads\StupidTemplate-main (7)\stupidtemplate\bundles";
    private const string AltRepo = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    // Empirical fusion constant: the Jurassic logo reads solid at 0.5 m
    // across from 0.7 m out and doubles at 1.4 m from arm's length, which
    // brackets it near width = distance squared.
    private const float FuseC = 1f;

    public static void Run()
    {
        List<string> files = new();

        foreach (string dir in new[] { Repo, AltRepo })
        {
            if (!Directory.Exists(dir))
                continue;

            foreach (string path in Directory.GetFiles(dir))
                if (!files.Exists(f => Path.GetFileName(f) == Path.GetFileName(path)))
                    files.Add(path);
        }

        files.Sort();

        foreach (string path in files)
            Measure(Path.GetFileName(path), path);

        Debug.Log("SIZES DONE");

        EditorApplication.Exit(0);
    }

    private static void Measure(string label, string path)
    {
        byte[] bytes;

        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch
        {
            return;
        }

        if (bytes.Length < 20 || bytes[0] != 'U' || bytes[1] != 'n' || bytes[2] != 'i' || bytes[3] != 't')
            return;

        AssetBundle bundle = AssetBundle.LoadFromMemory(bytes);

        if (bundle == null)
        {
            Debug.Log("SIZES " + label + " -> REJECTED");

            return;
        }

        foreach (string assetName in bundle.GetAllAssetNames())
        {
            GameObject prefab = bundle.LoadAsset<GameObject>(assetName);

            if (prefab == null)
                continue;

            GameObject inst = Object.Instantiate(prefab);

            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            Renderer[] renderers = inst.GetComponentsInChildren<Renderer>(true);

            if (renderers.Length == 0)
            {
                Debug.Log("SIZES " + label + " / " + assetName + " -> no renderers");

                Object.DestroyImmediate(inst);

                continue;
            }

            Bounds bounds = renderers[0].bounds;

            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            float widest = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);

            // Distance at which both eyes land on the same part of it.
            float need = Mathf.Sqrt(Mathf.Max(widest, 0.01f) / FuseC);

            Debug.Log("SIZES " + label + " / " + Path.GetFileNameWithoutExtension(assetName) +
                      " size=" + bounds.size.ToString("F2") +
                      " widest=" + widest.ToString("F2") +
                      " m  fuseAt=" + need.ToString("F2") + " m" +
                      (need > 3f ? "  <-- doubles at the 3 m spawn" : "  ok at 3 m"));

            Object.DestroyImmediate(inst);
        }

        bundle.Unload(true);
    }
}
