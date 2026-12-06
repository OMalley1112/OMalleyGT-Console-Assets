using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// One-shot: reports which bones the Mahoraga wheel mesh (5_ring_1.0_0_0)
// is actually weighted to, so the runtime spin targets a bone that moves it.
public static class DumpRingWeights
{
    private const string Path = "Assets/jjk-mahoraga-v3-by-o-dv89-o/source/untitled.fbx";
    private const string Tag  = "MAHORING";

    public static void Run()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Path);

        if (prefab == null)
        {
            Debug.Log(Tag + " FAILED to load");

            return;
        }

        GameObject temp = Object.Instantiate(prefab);
        temp.hideFlags = HideFlags.DontSave;

        SkinnedMeshRenderer smr = null;

        foreach (SkinnedMeshRenderer s in temp.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (s.name.Contains("ring"))
            {
                smr = s;

                break;
            }

        if (smr == null)
        {
            Debug.Log(Tag + " no ring renderer");

            return;
        }

        Mesh mesh = smr.sharedMesh;
        Transform[] bones = smr.bones;

        Debug.Log(Tag + " mesh=" + mesh.name +
                  " verts=" + mesh.vertexCount +
                  " bones=" + bones.Length +
                  " root=" + (smr.rootBone != null ? smr.rootBone.name : "null"));

        // Tally how much of the mesh each bone carries.
        var tally = new System.Collections.Generic.Dictionary<int, float>();
        BoneWeight[] weights = mesh.boneWeights;

        for (int i = 0; i < weights.Length; i++)
        {
            BoneWeight w = weights[i];

            if (w.boneIndex0 >= 0) tally[w.boneIndex0] = tally.GetValueOrDefault(w.boneIndex0) + w.weight0;
            if (w.boneIndex1 >= 0) tally[w.boneIndex1] = tally.GetValueOrDefault(w.boneIndex1) + w.weight1;
            if (w.boneIndex2 >= 0) tally[w.boneIndex2] = tally.GetValueOrDefault(w.boneIndex2) + w.weight2;
            if (w.boneIndex3 >= 0) tally[w.boneIndex3] = tally.GetValueOrDefault(w.boneIndex3) + w.weight3;
        }

        // Top 10 bones by total weight.
        var list = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<int, float>>(tally);
        list.Sort((a, b) => b.Value.CompareTo(a.Value));

        for (int i = 0; i < list.Count && i < 10; i++)
        {
            int   idx = list[i].Key;
            float val = list[i].Value;
            string bname = idx < bones.Length && bones[idx] != null ? bones[idx].name : "??";

            Debug.Log(Tag + " WEIGHT[" + i + "] bone=" + bname +
                      " total=" + val.ToString("F1") +
                      " localPos=" + (idx < bones.Length && bones[idx] != null ? bones[idx].localPosition.ToString() : "?") +
                      " localRot=" + (idx < bones.Length && bones[idx] != null ? bones[idx].localEulerAngles.ToString() : "?"));
        }

        // Also dump every bone whose name hints at wheel/ring/head.
        foreach (Transform b in bones)
            if (b != null && (b.name.Contains("ring") || b.name.Contains("head") ||
                              b.name.Contains("Head") || b.name.Contains("wheel")))
                Debug.Log(Tag + " CANDIDATE " + b.name +
                          " pos=" + b.position + " localPos=" + b.localPosition);

        Object.DestroyImmediate(temp);

        Debug.Log(Tag + " DONE");
    }
}
