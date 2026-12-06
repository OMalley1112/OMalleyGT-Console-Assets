using System.IO;
using UnityEditor;
using UnityEngine;

// Proves how the built riftix_cats bundle's prefabs can actually be
// loaded: every name form, generic and non-generic, logged one by one.
public static class DumpCatsBundle
{
    public static void Run()
    {
        const string path = "Assets/AssetBundleOutput/riftix_cats";

        if (!File.Exists(path))
        {
            Debug.Log("CDUMP: file missing " + path);
            EditorApplication.Exit(1);

            return;
        }

        AssetBundle b = AssetBundle.LoadFromMemory(File.ReadAllBytes(path));

        if (b == null)
        {
            Debug.Log("CDUMP: bundle REJECTED");
            EditorApplication.Exit(1);

            return;
        }

        string[] names = b.GetAllAssetNames();
        Debug.Log("CDUMP names=[" + string.Join(" | ", names) + "]");

        foreach (string n in names)
        {
            Object o = b.LoadAsset(n);
            Debug.Log("CDUMP nonGeneric '" + n + "' -> " +
                      (o == null ? "NULL" : o.GetType().Name + " name=" + o.name));
        }

        string[] tries =
        {
                "CatHand",
                "assets/cathandriftix.prefab",
                "Assets/CatHandRiftix.prefab",
                "CatHandRiftix",
        };

        foreach (string t in tries)
        {
            GameObject g = b.LoadAsset<GameObject>(t);
            Debug.Log("CDUMP generic '" + t + "' -> " + (g == null ? "NULL" : g.name));
        }

        b.Unload(true);
        Debug.Log("CDUMP DONE");
        EditorApplication.Exit(0);
    }
}
