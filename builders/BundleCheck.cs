using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// Loads bundles via LoadFromMemory, exactly like Console does with downloaded
// bytes, and dumps hierarchy/materials/shaders so a bad shader or a missing
// texture shows up here instead of in game. Run with
// -executeMethod BundleCheck.Run
public static class BundleCheck
{
    private const string Out  = "Assets/AssetBundleOutput";
    private const string Repo = @"C:\Users\Charl\Downloads\StupidTemplate-main (7)\stupidtemplate\bundles";

    public static void Run()
    {
        Dump("NEW thor_hammer (2022.3.2f1)", Path.Combine(Out, "thor_hammer"), "ThorHammer");
        Dump("NEW steamicon (2022.3.2f1)", Path.Combine(Out, "steamicon"), "SteamIcon");
        Dump("NEW riftix_minos (2022.3.2f1)", Path.Combine(Out, "riftix_minos"), "MinosP1");
        Dump("NEW riftix_cats hand (2022.3.2f1)", Path.Combine(Out, "riftix_cats"), "CatHand");
        Dump("NEW riftix_cats head (2022.3.2f1)", Path.Combine(Out, "riftix_cats"), "CatHead");

        // Controls: same-version must load, newer-version must not.
        Dump("CTRL logo_joind repo (2022.3.2f1)", Path.Combine(Repo, "logo_joind"), "JurassicLogo");
        Dump("CTRL steamicon repo (6000.5.6f1)", Path.Combine(Repo, "steamicon"), "SteamIcon");
        Dump("CTRL thor_hammer repo (6000.5.6f1)", Path.Combine(Repo, "thor_hammer"), "ThorHammer");

        Dump("REPO cowboy_set hat", Path.Combine(Repo, "cowboy_set"), "CowboyHatRiftix");
        Dump("REPO cowboy_set gun", Path.Combine(Repo, "cowboy_set"), "SchofieldRiftix");
        Dump("REPO three_bros", Path.Combine(Repo, "three_bros"), "ThreeBrosRiftix");

        Debug.Log("LOADTEST DONE");

        EditorApplication.Exit(0);
    }

    private static void Dump(string label, string path, string assetName)
    {
        if (!File.Exists(path))
        {
            Debug.Log("LOADTEST " + label + " -> FILE MISSING");

            return;
        }

        byte[]      bytes  = File.ReadAllBytes(path);
        AssetBundle bundle = AssetBundle.LoadFromMemory(bytes);

        if (bundle == null)
        {
            Debug.Log("LOADTEST " + label + " -> REJECTED (size=" + bytes.Length + ")");

            return;
        }

        StringBuilder sb = new StringBuilder();

        sb.Append("LOADTEST ").Append(label).Append(" -> LOADED size=").Append(bytes.Length)
          .Append(" assets=[").Append(string.Join(",", bundle.GetAllAssetNames())).Append("]");

        GameObject prefab = bundle.LoadAsset<GameObject>(assetName);

        if (prefab == null)
        {
            foreach (string n in bundle.GetAllAssetNames())
            {
                GameObject g = bundle.LoadAsset<GameObject>(n);

                if (g != null)
                {
                    sb.Append(" fallback=").Append(n);
                    prefab = g;

                    break;
                }
            }
        }

        if (prefab == null)
        {
            sb.Append(" prefab=MISSING");
            Debug.Log(sb.ToString());
            bundle.Unload(true);

            return;
        }

        sb.Append(" prefab=").Append(prefab.name);
        DumpTree(prefab.transform, 0, sb);

        Renderer[] rends = prefab.GetComponentsInChildren<Renderer>(true);

        sb.Append(" renderers=").Append(rends.Length);

        foreach (Renderer r in rends)
            DumpRenderer(r, sb);

        ParticleSystem[] systems = prefab.GetComponentsInChildren<ParticleSystem>(true);

        sb.Append(" particleSystems=").Append(systems.Length);

        foreach (ParticleSystem p in systems)
        {
            ParticleSystemRenderer pr = p.GetComponent<ParticleSystemRenderer>();

            sb.Append(" | PS '").Append(p.name).Append("' mat=")
              .Append(pr == null || pr.sharedMaterial == null
                          ? "NULL"
                          : pr.sharedMaterial.name + "/" +
                            (pr.sharedMaterial.shader == null
                                 ? "NULL"
                                 : pr.sharedMaterial.shader.name));
        }

        AudioSource[] audios = prefab.GetComponentsInChildren<AudioSource>(true);

        sb.Append(" audio=").Append(audios.Length);

        foreach (AudioSource a in audios)
            sb.Append(" | clip=").Append(a.clip == null ? "NULL" : a.clip.name + " " + a.clip.length + "s")
              .Append(" loop=").Append(a.loop).Append(" playOnAwake=").Append(a.playOnAwake);

        Collider[] cols = prefab.GetComponentsInChildren<Collider>(true);
        sb.Append(" colliders=").Append(cols.Length);

        Debug.Log(sb.ToString());

        bundle.Unload(true);
    }

    private static void DumpRenderer(Renderer r, StringBuilder sb)
    {
        sb.Append(" | ").Append(r.GetType().Name).Append(" '").Append(r.name).Append("'")
          .Append(" enabled=").Append(r.enabled).Append(" bounds=").Append(r.bounds.size);

        foreach (Material m in r.sharedMaterials)
        {
            if (m == null)
            {
                sb.Append(" mat=NULL");

                continue;
            }

            Shader sh = m.shader;

            sb.Append(" mat='").Append(m.name).Append("' shader='")
              .Append(sh == null ? "NULL" : sh.name).Append("'")
              .Append(" supported=").Append(sh != null && sh.isSupported);

            Texture main = m.mainTexture;

            sb.Append(" mainTex=").Append(main == null ? "NULL" : main.name);
            sb.Append(" color=").Append(m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor").ToString()
                                                                    : m.color.ToString());
        }
    }

    private static void DumpTree(Transform t, int depth, StringBuilder sb)
    {
        if (depth == 0)
            sb.Append(" tree=");

        if (depth > 0)
            sb.Append(" /");

        sb.Append(t.name);

        if (depth > 0)
            sb.Append("{s=").Append(t.localScale).Append(" p=").Append(t.localPosition).Append("}");

        for (int i = 0; i < t.childCount; i++)
            DumpTree(t.GetChild(i), depth + 1, sb);
    }
}
