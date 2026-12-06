using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using System.Collections.Generic;

public static class SetupUrp2022
{
    public static void Run()
    {
        var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
        rendererData.name = "TornadoURPAsset_Renderer";
        AssetDatabase.CreateAsset(rendererData, "Assets/TornadoURPAsset_Renderer.asset");

        UniversalRenderPipelineAsset urp = UniversalRenderPipelineAsset.Create(rendererData);
        urp.name = "TornadoURPAsset";
        AssetDatabase.CreateAsset(urp, "Assets/TornadoURPAsset.asset");

        GraphicsSettings.defaultRenderPipeline = urp;
        QualitySettings.renderPipeline = urp;
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("URP SET defaultRenderPipeline=" + (GraphicsSettings.defaultRenderPipeline != null));

        AssetDatabase.ImportAsset("Assets/retro-gps-watch/source/CasseoWatch.fbx", ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset("Assets/stylized-fire-tornado/source/an_tornado.fbx", ImportAssetOptions.ForceUpdate);
        AssetDatabase.Refresh();

        foreach (string p in new string[] {
            "Assets/CasseoWatch.prefab",
            "Assets/an_tornado.prefab" })
        {
            GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
            if (go == null) { Debug.LogError("SETUP prefab null: " + p); continue; }
            Dictionary<string,int> counts = new Dictionary<string,int>();
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r.sharedMaterial == null) continue;
                string k = r.sharedMaterial.name + " :: " + (r.sharedMaterial.shader == null ? "<null>" : r.sharedMaterial.shader.name);
                counts[k] = counts.TryGetValue(k, out int c) ? c + 1 : 1;
            }
            Debug.Log("SETUP " + p + " renderers=" + go.GetComponentsInChildren<Renderer>(true).Length);
            foreach (var kv in counts) Debug.Log("SETUP   [" + kv.Value + "x] " + kv.Key);
        }

        EditorApplication.Exit(0);
    }
}
