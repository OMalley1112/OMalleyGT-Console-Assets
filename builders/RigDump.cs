using System.Text;
using UnityEditor;
using UnityEngine;

// Dumps King Minos' hierarchy, bone rotations and bounds so poses can be
// designed without opening the editor. Run with -executeMethod RigDump.Run
public static class RigDump
{
    public static void Run()
    {
        StringBuilder sb = new StringBuilder();

        foreach (string path in new[]
                               {
                                       "Assets/King Minos.prefab",
                                       "Assets/ultrakill-minos-prime/source/King Minos.fbx",
                               })
        {
            GameObject root = AssetDatabase.LoadAssetAtPath<GameObject>(path);

            if (root == null)
            {
                sb.Append("MISSING ").Append(path).Append("\n");

                continue;
            }

            sb.Append("=== ").Append(path).Append(" name=").Append(root.name).Append("\n");

            Transform t = root.transform;

            sb.Append("root localScale=").Append(t.localScale)
              .Append(" localPos=").Append(t.localPosition).Append("\n");

            Dump(t, 0, sb);

            // Renderers + overall world bounds as authored (before our scale).
            Renderer[] rends = root.GetComponentsInChildren<Renderer>(true);
            sb.Append("renderers=").Append(rends.Length).Append("\n");

            Bounds b = new(root.transform.position, Vector3.zero);
            bool    first = true;

            foreach (Renderer r in rends)
            {
                sb.Append("  R '").Append(r.name).Append("' bounds=").Append(r.bounds.size)
                  .Append(" mats=").Append(r.sharedMaterials.Length);

                foreach (Material m in r.sharedMaterials)
                    sb.Append(" [").Append(m == null ? "NULL" : m.name).Append("/").Append(m == null || m.shader == null ? "NULL" : m.shader.name).Append("]");

                sb.Append("\n");

                if (first) { b = r.bounds; first = false; }
                else       b.Encapsulate(r.bounds);
            }

            sb.Append("overall bounds size=").Append(b.size).Append(" center=").Append(b.center).Append("\n");

            Animator an = root.GetComponentInChildren<Animator>(true);
            sb.Append("animator=").Append(an == null ? "NONE" : (an.runtimeAnimatorController == null ? "NO CTRL" : an.runtimeAnimatorController.name)).Append("\n");

            AudioSource au = root.GetComponentInChildren<AudioSource>(true);
            sb.Append("audioSource=").Append(au == null ? "NONE" : au.clip == null ? "NO CLIP" : au.clip.name).Append("\n");

            Collider[] cs = root.GetComponentsInChildren<Collider>(true);
            sb.Append("colliders=").Append(cs.Length).Append("\n");
        }

        Debug.Log("RIGDUMP\n" + sb);

        EditorApplication.Exit(0);
    }

    private static void Dump(Transform t, int depth, StringBuilder sb)
    {
        for (int i = 0; i < depth; i++) sb.Append("  ");

        sb.Append(t.name)
          .Append(" s=").Append(t.localScale)
          .Append(" lp=").Append(t.localPosition)
          .Append(" lr=").Append(t.localRotation.eulerAngles)
          .Append(" children=").Append(t.childCount)
          .Append("\n");

        for (int i = 0; i < t.childCount; i++)
            Dump(t.GetChild(i), depth + 1, sb);
    }
}
