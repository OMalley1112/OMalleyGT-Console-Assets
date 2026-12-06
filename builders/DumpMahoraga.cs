using UnityEditor;
using UnityEngine;

// One-shot: dumps the Mahoraga model's hierarchy, renderers, materials and
// animation clips so the bundle builder can target the head wheel by name.
public static class DumpMahoraga
{
    private const string Path = "Assets/jjk-mahoraga-v3-by-o-dv89-o/source/untitled.fbx";
    private const string Tag  = "MAHODUMP";

    public static void Run()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Path);

        if (prefab == null)
        {
            Debug.Log(Tag + " FAILED to load " + Path);
            return;
        }

        Debug.Log(Tag + " loaded " + prefab.name);

        GameObject temp = Object.Instantiate(prefab);
        temp.hideFlags = HideFlags.DontSave;

        DumpTransform(temp.transform, 0);

        foreach (Renderer r in temp.GetComponentsInChildren<Renderer>(true))
        {
            Material m = r.sharedMaterial;

            string shaderName = m != null ? m.shader.name : "null";
            string hasBase     = m != null && m.HasProperty("_BaseColor") ? "Y" : "-";
            string hasColor    = m != null && m.HasProperty("_Color") ? "Y" : "-";
            string hasMainTex  = m != null && m.HasProperty("_MainMap") ? "Y" : "-";
            string texName     = "";

            if (m != null && m.HasProperty("_BaseMap"))
            {
                Texture t = m.GetTexture("_BaseMap");
                texName = t != null ? t.name : "none";
            }

            Debug.Log(Tag + " RENDERER " + PathOf(r.transform) +
                      " mats=" + r.sharedMaterials.Length +
                      " shader=" + shaderName +
                      " base=" + hasBase +
                      " color=" + hasColor +
                      " maintex=" + hasMainTex +
                      " tex=" + texName +
                      " bounds=" + r.bounds.size);
        }

        foreach (Animator a in temp.GetComponentsInChildren<Animator>(true))
        {
            string avatarName = a.avatar != null ? a.avatar.name : "null";
            string ctrlName   = a.runtimeAnimatorController != null
                                        ? a.runtimeAnimatorController.name
                                        : "null";

            Debug.Log(Tag + " ANIMATOR " + PathOf(a.transform) +
                      " avatar=" + avatarName + " controller=" + ctrlName);
        }

        foreach (SkinnedMeshRenderer s in temp.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            string rootName = s.rootBone != null ? s.rootBone.name : "null";

            Debug.Log(Tag + " SKINNED " + PathOf(s.transform) +
                      " bones=" + s.bones.Length + " root=" + rootName);
        }

        AnimationClip[] clips = AnimationUtility.GetAnimationClips(temp);
        int             count = clips != null ? clips.Length : 0;

        Debug.Log(Tag + " CLIPS count=" + count);

        if (clips != null)
        {
            foreach (AnimationClip c in clips)
            {
                Debug.Log(Tag + " CLIP " + c.name +
                          " length=" + c.length +
                          " legacy=" + c.legacy +
                          " curves=" + AnimationUtility.GetCurveBindings(c).Length);
            }
        }

        Bounds b     = new();
        bool    first = true;

        foreach (Renderer r in temp.GetComponentsInChildren<Renderer>(true))
        {
            if (first) { b = r.bounds; first = false; }
            else       b.Encapsulate(r.bounds);
        }

        Debug.Log(Tag + " TOTALBOUNDS center=" + b.center + " size=" + b.size);

        Object.DestroyImmediate(temp);

        Debug.Log(Tag + " DONE");
    }

    private static void DumpTransform(Transform t, int depth)
    {
        string pad = new(' ', depth * 2);

        string meshMark = t.GetComponent<MeshFilter>() != null ? "Y" : "-";
        string rendMark = t.GetComponent<Renderer>() != null ? "Y" : "-";
        string colMark  = t.GetComponent<Collider>() != null ? "Y" : "-";

        Debug.Log(Tag + " T " + pad + t.name +
                  " pos=" + t.localPosition +
                  " scale=" + t.localScale +
                  " children=" + t.childCount +
                  " mesh=" + meshMark +
                  " rend=" + rendMark +
                  " col=" + colMark);

        for (int i = 0; i < t.childCount; i++)
            DumpTransform(t.GetChild(i), depth + 1);
    }

    private static string PathOf(Transform t)
    {
        string p = t.name;

        while (t.parent != null)
        {
            t = t.parent;
            p = t.name + "/" + p;
        }

        return p;
    }
}
