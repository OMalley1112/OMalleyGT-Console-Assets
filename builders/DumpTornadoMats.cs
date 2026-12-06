using UnityEditor;
using UnityEngine;
using System.Collections.Generic;

public static class DumpTornadoMats
{
    public static void Run()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/an_tornado.prefab");
        if (prefab == null) { Debug.LogError("DUMP: prefab null"); EditorApplication.Exit(1); return; }

        Renderer[] rs = prefab.GetComponentsInChildren<Renderer>(true);
        Dictionary<string,int> counts = new Dictionary<string,int>();
        foreach (Renderer r in rs)
        {
            string key = r.sharedMaterial == null ? "<null>" :
                (r.sharedMaterial.name + " :: " + (r.sharedMaterial.shader == null ? "<nullshader>" : r.sharedMaterial.shader.name));
            counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
        }
        Debug.Log("DUMP totalRenderers=" + rs.Length);
        foreach (var kv in counts) Debug.Log("DUMP [" + kv.Value + "x] " + kv.Key);
        EditorApplication.Exit(0);
    }
}
