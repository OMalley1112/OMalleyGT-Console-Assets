using System.Text;
using UnityEditor;
using UnityEngine;

// Logs the full hierarchy, renderer/material/texture state and bounds of the
// "real lowpoly cats" prefab so the bundle build can be written against what
// is actually in it (the two cats, their pivot and their textures).
public static class DumpCats
{
    public static void Run()
    {
        GameObject variant = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/real lowpoly cats.prefab");

        if (variant == null)
        {
            Debug.Log("CATSDUMP: prefab missing");
            EditorApplication.Exit(1);
            return;
        }

        GameObject inst = Object.Instantiate(variant);
        inst.name = "DumpRoot";

        StringBuilder sb = new();
        Dump(inst.transform, 0, sb);

        Bounds total = default;
        bool   has   = false;

        foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
        {
            if (!has)
            {
                total = r.bounds;
                has   = true;
            }
            else
                total.Encapsulate(r.bounds);
        }

        sb.AppendLine($"TOTAL bounds size={total.size} center={total.center}");

        Debug.Log("CATSDUMP BEGIN\n" + sb + "CATSDUMP END");

        Object.DestroyImmediate(inst);
        EditorApplication.Exit(0);
    }

    private static void Dump(Transform t, int depth, StringBuilder sb)
    {
        sb.Append(new string(' ', depth * 2));
        sb.Append(t.name);
        sb.Append($" pos={t.localPosition} rot={t.localEulerAngles} scale={t.localScale}");

        if (t.TryGetComponent(out Renderer renderer))
        {
            sb.Append(" [");
            sb.Append(renderer.GetType().Name);

            foreach (Material m in renderer.sharedMaterials)
            {
                if (m == null)
                {
                    sb.Append(" mat=NULL");
                    continue;
                }

                Texture tex = m.mainTexture;
                sb.Append($" mat='{m.shader.name}'/'{m.name}' tex={(tex == null ? "NONE" : tex.name)}");
            }

            sb.Append(']');
        }

        if (t.TryGetComponent(out Collider collider))
            sb.Append($" <{collider.GetType().Name}>");

        if (t.TryGetComponent(out AudioSource _))
            sb.Append(" <AudioSource>");

        if (t.TryGetComponent(out Animator _))
            sb.Append(" <Animator>");

        sb.AppendLine();

        for (int i = 0; i < t.childCount; i++)
            Dump(t.GetChild(i), depth + 1, sb);
    }
}
