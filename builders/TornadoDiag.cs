using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Ground truth for the tornado prefab: which materials the renderers actually
// carry once the grey override is gone, and what the model looks like with
// them. Run with -executeMethod TornadoDiag.Run
public static class TornadoDiag
{
    private const string PrefabPath = "Assets/an_tornado.prefab";
    private const string PreviewDir = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    public static void Run()
    {
        AssetDatabase.Refresh();

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);

        if (prefab == null)
        {
            Debug.LogError("DIAG missing prefab");

            EditorApplication.Exit(1);

            return;
        }

        GameObject root = new GameObject("DiagRoot");
        GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);

        inst.transform.SetParent(root.transform, false);

        Renderer[] renderers = inst.GetComponentsInChildren<Renderer>(true);

        Dictionary<string, int> census = new();
        int nulls = 0;

        foreach (Renderer renderer in renderers)
        {
            Material material = renderer.sharedMaterial;

            if (material == null)
            {
                nulls++;

                census["<null>"] = census.TryGetValue("<null>", out int c0) ? c0 + 1 : 1;

                continue;
            }

            string baseMap = material.HasProperty("_BaseMap") && material.GetTexture("_BaseMap") != null
                                     ? material.GetTexture("_BaseMap").name
                                     : "-";

            string emitMap = material.HasProperty("_EmissionMap") && material.GetTexture("_EmissionMap") != null
                                     ? material.GetTexture("_EmissionMap").name
                                     : "-";

            Color color = material.HasProperty("_BaseColor")
                                  ? material.GetColor("_BaseColor")
                                  : material.HasProperty("_Color")
                                            ? material.GetColor("_Color")
                                            : new Color(-1f, -1f, -1f);

            string key = material.name +
                         " [" + (material.shader != null ? material.shader.name : "null") + "]" +
                         " base=" + baseMap +
                         " emit=" + emitMap +
                         " col=" + color.ToString("F2");

            census[key] = census.TryGetValue(key, out int count) ? count + 1 : 1;
        }

        Debug.Log("DIAG renderers=" + renderers.Length + " nullMaterials=" + nulls);

        foreach (KeyValuePair<string, int> entry in census)
            Debug.Log("DIAG mat " + entry.Value + "x " + entry.Key);

        Bounds bounds = Measure(inst);

        Debug.Log("DIAG bounds size=" + bounds.size.ToString("F2") + " center=" + bounds.center.ToString("F2"));

        Shoot(inst, bounds, "diag_plain");

        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");

        Texture ramp = AssetDatabase.LoadAssetAtPath<Texture>("Assets/stylized-fire-tornado/textures/Emission.png");

        // Variant A: the grey body takes the fire ramp as albedo.
        int assigned = 0;

        foreach (Renderer renderer in inst.GetComponentsInChildren<Renderer>(true))
        {
            Material material = renderer.sharedMaterial;

            if (material == null || material.name != "Tornado")
                continue;

            Material mat = new(urpLit);

            if (ramp != null && mat.HasProperty("_BaseMap"))
                mat.SetTexture("_BaseMap", ramp);

            mat.SetColor(mat.HasProperty("_BaseColor") ? "_BaseColor" : "_Color", Color.white);

            renderer.sharedMaterial = mat;

            assigned++;
        }

        Debug.Log("DIAG rampBase assigned on " + assigned + " renderers");

        Shoot(inst, bounds, "diag_rampbase");

        // Variant B: ramp as emission only - glows without flattening shading.
        foreach (Renderer renderer in inst.GetComponentsInChildren<Renderer>(true))
        {
            Material mat = renderer.sharedMaterial;

            if (mat == null)
                continue;

            if (ramp != null && mat.HasProperty("_BaseMap"))
                mat.SetTexture("_BaseMap", ramp);

            if (ramp != null && mat.HasProperty("_EmissionMap"))
                mat.SetTexture("_EmissionMap", ramp);

            if (mat.HasProperty("_EmissionColor"))
                mat.SetColor("_EmissionColor", Color.white);

            mat.EnableKeyword("_EMISSION");

            EditorUtility.SetDirty(mat);
        }

        Shoot(inst, bounds, "diag_rampemit");

        Object.DestroyImmediate(root);

        Debug.Log("DIAG done -> " + PreviewDir);

        EditorApplication.Exit(0);
    }

    private static Bounds Measure(GameObject root)
    {
        Bounds bounds = default;
        bool   first  = true;

        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (first)
            {
                bounds = renderer.bounds;
                first  = false;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        return bounds;
    }

    private static void Shoot(GameObject inst, Bounds bounds, string label)
    {
        GameObject camGo   = new("DiagCam");
        GameObject lightGo = new("DiagLight");

        Camera cam = camGo.AddComponent<Camera>();

        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.25f, 0.3f, 0.4f);
        cam.fieldOfView      = 45f;
        cam.farClipPlane     = 200f;

        Light sun = lightGo.AddComponent<Light>();

        sun.type               = LightType.Directional;
        sun.intensity          = 1.4f;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.5f);

        RenderTexture rt = new(640, 640, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new(640, 640, TextureFormat.RGBA32, false);

        cam.targetTexture = rt;

        float midY = bounds.center.y;
        float dist = Mathf.Max(9f, bounds.size.magnitude * 1.2f);

        Vector3 target = bounds.center;

        cam.transform.position = target + new Vector3(0f, 0f, dist);
        cam.transform.rotation = Quaternion.LookRotation((target - cam.transform.position).normalized);

        cam.Render();
        cam.Render();

        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, 640, 640), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;

        File.WriteAllBytes(PreviewDir + "\\" + label + ".png", tex.EncodeToPNG());

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
    }
}
