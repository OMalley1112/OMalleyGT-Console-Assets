using UnityEditor;
using UnityEngine;
using System.Collections.Generic;
using System.IO;

public static class DumpBundleShaders
{
    static readonly string[] Bundles = {
        "basketball", "cherrybomb", "realistic rusa",
        "console.main1", "fn", "travis", "consolehamburburassets"
    };

    public static void Run()
    {
        string root = @"C:\Program Files (x86)\Steam\steamapps\common\Gorilla Tag\Gemstone";
        foreach (string name in Bundles)
        {
            string path = Path.Combine(root, name);
            if (!File.Exists(path)) { Debug.Log("BSKIP missing " + name); continue; }

            AssetBundle ab = null;
            try { ab = AssetBundle.LoadFromFile(path); }
            catch (System.Exception e) { Debug.Log("BSKIP error " + name + " : " + e.Message); }

            if (ab == null) { Debug.Log("BFAIL cannot load " + name); continue; }

            Dictionary<string,int> counts = new Dictionary<string,int>();
            foreach (string assetName in ab.GetAllAssetNames())
            {
                GameObject go = null;
                try { go = ab.LoadAsset<GameObject>(assetName); } catch (System.Exception) { }
                if (go == null) continue;
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                {
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null) continue;
                        string key = (m.shader == null ? "<nullshader>" : m.shader.name);
                        counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
                    }
                }
                foreach (AudioSource a in go.GetComponentsInChildren<AudioSource>(true))
                    Debug.Log("BAUDIO " + name + " clip=" + (a.clip != null ? a.clip.name : "null"));
            }

            string line = "BSHADER " + name + " :: ";
            if (counts.Count == 0) line += "(no renderers)";
            else { var parts = new List<string>(); foreach (var kv in counts) parts.Add(kv.Value + "x " + kv.Key); line += string.Join(" | ", parts); }
            Debug.Log(line);
            ab.Unload(true);
        }
        EditorApplication.Exit(0);
    }
}
