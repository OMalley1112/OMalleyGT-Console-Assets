using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// Every bundle this repo ships, scanned the way Console loads them (bytes
// through LoadFromMemory), listing each renderer's shader. Anything that is
// not a URP shader draws with the built-in pipeline path - in a
// single-pass-stereo headset that is what makes an asset read correctly on
// the flat screen and sit wrong behind both eyes. Run with
// -executeMethod ShaderDump.Run
public static class ShaderDump
{
    private const string Repo    = @"C:\Users\Charl\Downloads\StupidTemplate-main (7)\stupidtemplate\bundles";
    private const string AltRepo = @"C:\Users\Charl\AppData\Local\Temp\opencode";

    public static void Run()
    {
        List<string> files = new();

        foreach (string dir in new[] { Repo, AltRepo })
        {
            if (!Directory.Exists(dir))
                continue;

            foreach (string path in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(path);

                // Loose scratch files in temp are not bundles.
                if (dir == AltRepo && (name.Contains(".") && !name.Contains("bundle") && name != "steamicon" && name != "console_main1"))
                    continue;

                if (files.Exists(f => Path.GetFileName(f) == name))
                    continue;

                files.Add(path);
            }
        }

        files.Sort();

        foreach (string path in files)
            Dump(Path.GetFileName(path), path);

        // Which URP shaders are reachable here, so a runtime swap has
        // something to swap TO.
        foreach (string name in new[]
                 {
                         "Universal Render Pipeline/Lit",
                         "Universal Render Pipeline/Simple Lit",
                         "Universal Render Pipeline/Unlit",
                         "Universal Render Pipeline/Particles/Unlit",
                         "Unlit/Texture",
                         "Sprites/Default",
                         "GUI/Text Shader",
                 })
        {
            Shader shader = Shader.Find(name);

            Debug.Log("SHADERDUMP find '" + name + "' -> " +
                      (shader == null ? "MISSING" : "ok supported=" + shader.isSupported));
        }

        Debug.Log("SHADERDUMP DONE");

        EditorApplication.Exit(0);
    }

    private static void Dump(string label, string path)
    {
        byte[] bytes;

        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch
        {
            return;
        }

        // Asset bundles start with the UnityFS signature; anything else in
        // these folders is a stray file.
        if (bytes.Length < 20 || bytes[0] != 'U' || bytes[1] != 'n' || bytes[2] != 'i' || bytes[3] != 't')
            return;

        AssetBundle bundle = AssetBundle.LoadFromMemory(bytes);

        if (bundle == null)
        {
            Debug.Log("SHADERDUMP " + label + " -> REJECTED size=" + bytes.Length);

            return;
        }

        Dictionary<string, int> census = new();
        int                     total  = 0;

        foreach (string assetName in bundle.GetAllAssetNames())
        {
            GameObject prefab = bundle.LoadAsset<GameObject>(assetName);

            if (prefab == null)
                continue;

            foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
                foreach (Material material in renderer.sharedMaterials)
                {
                    total++;

                    if (material == null)
                    {
                        census["<null material>"] = census.TryGetValue("<null material>", out int c) ? c + 1 : 1;

                        continue;
                    }

                    Shader shader = material.shader;
                    string name   = shader == null ? "<null shader>" : shader.name;

                    bool urp = name.StartsWith("Universal Render Pipeline/");

                    string key = (urp ? "" : "NON-URP ") + name + " on " + material.name;

                    census[key] = census.TryGetValue(key, out int count) ? count + 1 : 1;
                }
        }

        StringBuilder sb = new();

        foreach (KeyValuePair<string, int> entry in census)
            sb.Append("\n  ").Append(entry.Value).Append("x ").Append(entry.Key);

        Debug.Log("SHADERDUMP " + label + " materials=" + total + ":" + sb);

        bundle.Unload(true);
    }
}
