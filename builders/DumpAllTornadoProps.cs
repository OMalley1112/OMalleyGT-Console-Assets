using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;
using System.Text;

public static class DumpAllTornadoProps
{
    public static void Run()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/an_tornado.prefab");
        if (prefab == null) { Debug.LogError("PROPS: prefab null"); EditorApplication.Exit(1); return; }

        Dictionary<string, Material> seen = new Dictionary<string, Material>();
        foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
        {
            Material m = r.sharedMaterial;
            if (m == null) continue;
            string key = m.name + "|" + AssetDatabase.GetAssetPath(m);
            if (seen.ContainsKey(key)) continue;
            seen[key] = m;
        }

        foreach (var kv in seen)
        {
            Material m = kv.Value;
            StringBuilder sb = new StringBuilder();
            sb.Append("PROPS mat='").Append(m.name).Append("' shader='").Append(m.shader == null ? "null" : m.shader.name)
              .Append("' queue=").Append(m.renderQueue)
              .Append(" src=").Append(m.GetTag("RenderType", false))
              .Append(" keywords=[").Append(m.shaderKeywords == null ? "" : string.Join(",", m.shaderKeywords)).Append("]");
            Debug.Log(sb.ToString());

            Shader s = m.shader;
            if (s == null) continue;
            int n = s.GetPropertyCount();
            for (int i = 0; i < n; i++)
            {
                string pname = s.GetPropertyName(i);
                ShaderPropertyType t = s.GetPropertyType(i);
                string val;
                try
                {
                    switch (t)
                    {
                        case ShaderPropertyType.Color: val = m.GetColor(pname).ToString(); break;
                        case ShaderPropertyType.Vector: val = m.GetVector(pname).ToString(); break;
                        case ShaderPropertyType.Float:
                        case ShaderPropertyType.Range: val = m.GetFloat(pname).ToString(); break;
                        case ShaderPropertyType.Texture:
                            Texture tx = m.GetTexture(pname);
                            val = tx == null ? "null" : (tx.name + " (" + AssetDatabase.GetAssetPath(tx) + ")"); break;
                        default: val = "?"; break;
                    }
                }
                catch (System.Exception e) { val = "ERR " + e.Message; }
                Debug.Log("PROPS   " + pname + " [" + t + "] = " + val);
            }
        }
        EditorApplication.Exit(0);
    }
}
