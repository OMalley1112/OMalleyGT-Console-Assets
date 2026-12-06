using UnityEditor;
using UnityEngine;

public static class GlendamBounds
{
    [MenuItem("Assets/Log Glendam Bounds")]
    public static void Log()
    {
        GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/gt-racing-2-glen-canyon-dam/source/glendam.fbx");

        if (source == null)
        {
            Debug.LogError("MISSING fbx");
            return;
        }

        GameObject go = (GameObject)Object.Instantiate(source);
        go.transform.position = Vector3.zero;
        go.transform.rotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true);

        if (renderers.Length == 0)
        {
            Debug.LogError("NO renderers");
            Object.DestroyImmediate(go);
            return;
        }

        Bounds b = renderers[0].bounds;

        foreach (Renderer r in renderers)
            b.Encapsulate(r.bounds);

        Debug.Log("GLENBOUNDS renderers=" + renderers.Length +
            " min=" + b.min.ToString("F2") +
            " max=" + b.max.ToString("F2") +
            " center=" + b.center.ToString("F2") +
            " size=" + b.size.ToString("F2"));

        Object.DestroyImmediate(go);
        EditorApplication.Exit(0);
    }
}
