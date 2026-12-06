using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class GunRangeBuilder
{
    // held length per gun (meters / unity units)
    static readonly Dictionary<string, float> SIZE = new()
    {
        { "pistol", 0.30f }, { "revolver", 0.32f }, { "deagle", 0.32f }, { "uzi", 0.34f },
        { "mp7", 0.42f }, { "smg", 0.44f }, { "grenade", 0.50f }, { "rocket", 0.60f },
        { "bazooka", 0.65f }, { "minigun", 0.55f }, { "crossbow", 0.50f }, { "scifishotgun", 0.50f },
    };
    const float DEFAULT_SIZE = 0.58f;

    static readonly string[] KEYS =
    {
        "ak", "bazooka", "crossbow", "deagle", "grenade", "m4",
        "minigun", "mp7", "pistol", "rifle", "rocket", "revolver",
        "scifishotgun", "shotgun", "shotgunshort", "smg", "sniper", "uzi",
    };

    static Shader URP()
    {
        return Shader.Find("Universal Render Pipeline/Lit")
               ?? Shader.Find("Universal Render Pipeline/Simple Lit")
               ?? Shader.Find("Sprites/Default");
    }

    static void FixMaterials(GameObject go)
    {
        Shader sh = URP();
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                Texture tex = mats[i].mainTexture;
                Color col = mats[i].color;
                Material m2 = new(sh);
                if (tex != null) m2.mainTexture = tex;
                m2.SetColor("_BaseColor", col);
                mats[i] = m2;
            }
            r.sharedMaterials = mats;
        }
    }

    static void EnsureReadable()
    {
        string[] guids = AssetDatabase.FindAssets("t:Model", new[] { "Assets/GunModels", "Assets/KenneyProps" });
        foreach (string g in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(g);
            if (AssetImporter.GetAtPath(path) is ModelImporter mi && !mi.isReadable)
            {
                mi.isReadable = true;
                mi.SaveAndReimport();
            }
        }
    }

    // collect world-space points of everything rendered under `root` (identity transform assumed)
    static List<Vector3> CollectPoints(GameObject root)
    {
        List<Vector3> pts = new();
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
            {
                Mesh tmp = new();
                smr.BakeMesh(tmp);
                Vector3[] v = tmp.vertices;
                Matrix4x4 m = smr.transform.localToWorldMatrix;
                foreach (Vector3 p in v) pts.Add(m.MultiplyPoint3x4(p));
                Object.DestroyImmediate(tmp);
            }
            else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out MeshFilter mf) && mf.sharedMesh != null)
            {
                Vector3[] v = mf.sharedMesh.vertices;
                Matrix4x4 m = mf.transform.localToWorldMatrix;
                foreach (Vector3 p in v) pts.Add(m.MultiplyPoint3x4(p));
            }
        }
        return pts;
    }

    static Vector3 MinMax(List<Vector3> pts, bool min, int axis)
    {
        float best = min ? float.MaxValue : float.MinValue;
        foreach (Vector3 p in pts) best = min ? Mathf.Min(best, p[axis]) : Mathf.Max(best, p[axis]);
        return new Vector3(best, best, best);
    }

    // normalize: length axis -> +Z (muzzle sign by thin-half), height -> +Y (mass below center),
    // scale to target length, recenter, add Muzzle child at barrel tip
    static void Normalize(string key, GameObject inst)
    {
        List<Vector3> pts = CollectPoints(inst);
        if (pts.Count < 32)
        {
            Debug.LogWarning("FEWPTS " + key + " " + pts.Count);
            return;
        }

        // min/max bounds
        float min0 = float.MaxValue, min1 = float.MaxValue, min2 = float.MaxValue;
        float max0 = float.MinValue, max1 = float.MinValue, max2 = float.MinValue;
        foreach (Vector3 p in pts)
        {
            min0 = Mathf.Min(min0, p.x); max0 = Mathf.Max(max0, p.x);
            min1 = Mathf.Min(min1, p.y); max1 = Mathf.Max(max1, p.y);
            min2 = Mathf.Min(min2, p.z); max2 = Mathf.Max(max2, p.z);
        }
        Vector3 mins = new(min0, min1, min2);
        Vector3 maxs = new(max0, max1, max2);
        Vector3 size = maxs - mins;
        Vector3 ctr = (mins + maxs) * 0.5f;

        // axis order: length (longest), height (middle), width (shortest)
        int len, hgt, wid;
        if (size.x >= size.y && size.x >= size.z) { len = 0; hgt = size.y >= size.z ? 1 : 2; wid = 3 - len - hgt; }
        else if (size.y >= size.x && size.y >= size.z) { len = 1; hgt = size.x >= size.z ? 0 : 2; wid = 3 - len - hgt; }
        else { len = 2; hgt = size.x >= size.y ? 0 : 1; wid = 3 - len - hgt; }

        // muzzle sign along length: thinner half = muzzle
        float mid = (mins[len] + maxs[len]) * 0.5f;
        float lenExtent = size[len];
        float lowA = 0, lowB = 0, highA = 0, highB = 0;
        bool lowSet = false, highSet = false;
        float loMinA = float.MaxValue, loMaxA = float.MinValue, loMinB = float.MaxValue, loMaxB = float.MinValue;
        float hiMinA = float.MaxValue, hiMaxA = float.MinValue, hiMinB = float.MaxValue, hiMaxB = float.MinValue;
        int a = hgt, b = wid;
        foreach (Vector3 p in pts)
        {
            if (p[len] < mid)
            {
                lowSet = true;
                loMinA = Mathf.Min(loMinA, p[a]); loMaxA = Mathf.Max(loMaxA, p[a]);
                loMinB = Mathf.Min(loMinB, p[b]); loMaxB = Mathf.Max(loMaxB, p[b]);
            }
            else
            {
                highSet = true;
                hiMinA = Mathf.Min(hiMinA, p[a]); hiMaxA = Mathf.Max(hiMaxA, p[a]);
                hiMinB = Mathf.Min(hiMinB, p[b]); hiMaxB = Mathf.Max(hiMaxB, p[b]);
            }
        }
        lowA = loMaxA - loMinA; lowB = loMaxB - loMinB;
        highA = hiMaxA - hiMinA; highB = hiMaxB - hiMinB;
        float lowSpread = (lowSet ? lowA + lowB : float.MaxValue);
        float highSpread = (highSet ? highA + highB : float.MaxValue);
        // muzzle is the thinner half; muzzle must point +Z
        Vector3 fwd;
        if (lowSpread <= highSpread) fwd = -Axis(len);   // thin half at min side -> -axis points at it -> fwd
        else fwd = Axis(len);                            // thin half at max side -> +axis

        // up sign: side with more geometry = down (grip/mag)
        int below = 0, above = 0;
        foreach (Vector3 p in pts)
        {
            if (p[hgt] < ctr[hgt]) below++;
            else above++;
        }
        Vector3 up = below >= above ? Axis(hgt) : -Axis(hgt);
        up = (up - fwd * Vector3.Dot(up, fwd)).normalized;

        Quaternion rot = Quaternion.LookRotation(fwd, up);

        float s = (SIZE.ContainsKey(key) ? SIZE[key] : DEFAULT_SIZE) / Mathf.Max(1e-5f, size[len]);
        inst.transform.localScale = Vector3.one * s;
        inst.transform.localRotation = rot;
        Vector3 cWorld = rot * ctr;
        inst.transform.localPosition = -(cWorld * s);

        // muzzle tip: front-quarter centroid, pushed to the extreme end (original coords)
        float frontStart = maxs[len] - lenExtent * 0.25f;
        if (fwd == -Axis(len)) frontStart = mins[len] + lenExtent * 0.25f; // muzzle on min side
        Vector3 sum = Vector3.zero; int cnt = 0;
        foreach (Vector3 p in pts)
        {
            bool front = fwd == Axis(len) ? p[len] >= frontStart : p[len] <= frontStart;
            if (front) { sum += p; cnt++; }
        }
        if (cnt > 0)
        {
            Vector3 tipLocal = sum / cnt;
            tipLocal[len] = fwd == Axis(len) ? maxs[len] : mins[len];
            Vector3 tipWorld = inst.transform.TransformPoint(tipLocal);
            GameObject muz = new GameObject("Muzzle");
            muz.transform.SetParent(inst.transform, false);
            muz.transform.position = tipWorld;
            muz.transform.rotation = inst.transform.rotation;
            muz.transform.SetParent(inst.transform, true);
        }
    }

    static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;

    // ---------- preview rendering ----------
    static void LightingOn(out GameObject sun, out Color amb)
    {
        amb = RenderSettings.ambientLight;
        RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.52f);
        sun = new GameObject("tmpsun");
        Light l = sun.AddComponent<Light>();
        l.type = LightType.Directional;
        l.intensity = 1.1f;
        l.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
    }

    static void LightingOff(GameObject sun, Color amb)
    {
        RenderSettings.ambientLight = amb;
        if (sun != null) Object.DestroyImmediate(sun);
    }

    static Texture2D Snap(Camera cam, int w, int h)
    {
        RenderTexture rt = new(w, h, 24);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        Texture2D tex = new(w, h, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        cam.targetTexture = null;
        rt.Release();
        Object.DestroyImmediate(rt);
        return tex;
    }

    static Texture2D RenderView(Vector3 dirOffset, float dist, int w, int h)
    {
        LightingOn(out GameObject sun, out Color amb);
        GameObject camGo = new("tmpcam");
        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.16f, 0.17f, 0.19f);
        cam.fieldOfView = 34f;
        cam.transform.position = dirOffset.normalized * dist;
        cam.transform.rotation = Quaternion.LookRotation(-cam.transform.position, Vector3.up);
        Texture2D t = Snap(cam, w, h);
        Object.DestroyImmediate(camGo);
        LightingOff(sun, amb);
        return t;
    }

    static void Montage(string path, List<Texture2D[]> cells, int cw, int ch)
    {
        int cols = 6;
        int rows = Mathf.CeilToInt(cells.Count / (float)cols);
        Texture2D big = new(cols * cw, rows * ch, TextureFormat.RGB24, false);
        Color32[] fill = new Color32[big.width * big.height];
        Color32 white = new(200, 200, 200, 255);
        for (int i = 0; i < fill.Length; i++) fill[i] = white;
        big.SetPixels32(fill);
        for (int i = 0; i < cells.Count; i++)
        {
            int cx = (i % cols) * cw;
            int cy = (i / cols) * ch;
            for (int v = 0; v < ch; v++)
            {
                int srcRow = v; // Texture2D origin bottom-left, keep as-is (consistent)
                Color[] row = cells[i][0].GetPixels(0, srcRow, cw, 1);
                big.SetPixels(cx, cy + v, cw, 1, row);
            }
        }
        big.Apply();
        File.WriteAllBytes(path, big.EncodeToPNG());
        Object.DestroyImmediate(big);
    }

    static Texture2D[] ViewsFor(GameObject inst, float len, int cw, int ch)
    {
        float d = len * 3.1f;
        // reference cube 0.5 units for absolute-scale check, placed below-left
        GameObject refCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        refCube.transform.position = new Vector3(-len * 0.9f, -len * 0.55f, 0);
        refCube.transform.localScale = Vector3.one * 0.5f;
        refCube.GetComponent<Renderer>().sharedMaterial = new Material(URP()) { color = Color.magenta };
        Texture2D front = RenderView(new Vector3(0.7f, 0.45f, 0.9f), d, cw, ch);
        Texture2D side = RenderView(new Vector3(1f, 0.12f, 0f), d, cw, ch);
        Object.DestroyImmediate(refCube);
        return new[] { front, side };
    }

    // ---------- gun prefabs ----------
    static void BuildGuns(out string[] prefabPaths)
    {
        List<string> paths = new();
        List<Texture2D[]> frontCells = new();
        List<Texture2D[]> sideCells = new();
        Directory.CreateDirectory("Assets/GunPrefabs");

        foreach (string key in KEYS)
        {
            string fbx = "Assets/GunModels/" + key + ".fbx";
            GameObject src = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            if (src == null) { Debug.LogWarning("MISSING " + fbx); continue; }

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(src);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            inst.transform.localScale = Vector3.one;

            Normalize(key, inst);
            FixMaterials(inst);

            float len = SIZE.ContainsKey(key) ? SIZE[key] : DEFAULT_SIZE;
            Texture2D[] views = ViewsFor(inst, len, 360, 270);
            frontCells.Add(new[] { views[0] });
            sideCells.Add(new[] { views[1] });

            string p = "Assets/GunPrefabs/" + key + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(inst, p);
            Object.DestroyImmediate(inst);
            paths.Add(p);
        }

        Montage(Path.GetFullPath("C:/Users/Charl/Downloads/gununity_front.png"), frontCells, 360, 270);
        Montage(Path.GetFullPath("C:/Users/Charl/Downloads/gununity_side.png"), sideCells, 360, 270);
        prefabPaths = paths.ToArray();
        Debug.Log("GUNPREFABS " + paths.Count);
    }

    // ---------- shooting range ----------
    static void AddCollider(GameObject go, bool convex)
    {
        foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            if (mf.GetComponent<Collider>() != null) continue;
            MeshCollider mc = mf.gameObject.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
            mc.convex = convex;
        }
    }

    static GameObject Kenney(string name, Vector3 pos, Vector3 euler, float scale, string parent)
    {
        GameObject src = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/KenneyProps/" + name + ".fbx");
        if (src == null) { Debug.LogWarning("NO KENNEY " + name); return null; }
        GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(src);
        inst.transform.SetParent(GameObject.Find(parent).transform, false);
        inst.transform.localPosition = pos;
        inst.transform.localRotation = Quaternion.Euler(euler);
        inst.transform.localScale = Vector3.one * scale;
        FixMaterials(inst);
        AddCollider(inst, false);
        return inst;
    }

    static GameObject Box(Transform parent, string name, Vector3 pos, Vector3 scale, Color col)
    {
        GameObject b = GameObject.CreatePrimitive(PrimitiveType.Cube);
        b.name = name;
        b.transform.SetParent(parent, false);
        b.transform.localPosition = pos;
        b.transform.localScale = scale;
        b.GetComponent<Renderer>().sharedMaterial = new Material(URP()) { color = col };
        return b;
    }

    static GameObject Pole(Transform parent, string name, Vector3 pos, float height, Color col)
    {
        GameObject c = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        c.name = name;
        c.transform.SetParent(parent, false);
        c.transform.localPosition = pos;
        c.transform.localScale = new Vector3(0.08f, height * 0.5f, 0.08f);
        c.GetComponent<Renderer>().sharedMaterial = new Material(URP()) { color = col };
        return c;
    }

    static string BuildRange()
    {
        Directory.CreateDirectory("Assets/RangePrefabs");
        GameObject root = new GameObject("Shooting Range");
        Color concrete = new(0.45f, 0.45f, 0.47f);
        Color dark = new(0.30f, 0.30f, 0.33f);
        Color wood = new(0.42f, 0.28f, 0.15f);

        // floor spans z=-8..58, x=-18..18
        Box(root.transform, "Floor", new Vector3(0, -0.1f, 25), new Vector3(36, 0.2f, 66), concrete);
        // walls
        Box(root.transform, "BackWall", new Vector3(0, 3f, 58), new Vector3(36, 6, 0.3f), dark);
        Box(root.transform, "LeftWall", new Vector3(-18, 3f, 25), new Vector3(0.3f, 6, 66), dark);
        Box(root.transform, "RightWall", new Vector3(18, 3f, 25), new Vector3(0.3f, 6, 66), dark);
        Box(root.transform, "LowSideL", new Vector3(-18, 0.5f, -8), new Vector3(0.3f, 1, 8), dark);
        // shooting benches
        Box(root.transform, "BenchL", new Vector3(-4, 0.45f, 0), new Vector3(5, 0.9f, 1.1f), wood);
        Box(root.transform, "BenchR", new Vector3(4, 0.45f, 0), new Vector3(5, 0.9f, 1.1f), wood);
        // cover crates (props get colliders from Kenney loader)
        Kenney("crate-small", new Vector3(-10, 0.35f, 16), new Vector3(0, 25, 0), 0.7f, "Shooting Range");
        Kenney("crate-medium", new Vector3(10, 0.45f, 22), new Vector3(0, -15, 0), 0.8f, "Shooting Range");
        Kenney("crate-wide", new Vector3(-9, 0.5f, 32), new Vector3(0, 40, 0), 0.9f, "Shooting Range");
        Kenney("crate-small", new Vector3(11, 0.35f, 38), new Vector3(0, -30, 0), 0.7f, "Shooting Range");

        // targets: (x, z)
        (float, float)[] spots = { (-4, 10), (0, 10), (4, 10), (-6, 20), (-2, 20), (2, 20), (6, 20), (-4, 30), (4, 30), (0, 40) };
        int n = 0;
        foreach ((float x, float z) in spots)
        {
            n++;
            string tname = "Target " + n;
            GameObject tg = new GameObject(tname);
            tg.transform.SetParent(root.transform, false);
            tg.transform.localPosition = new Vector3(x, 0, z);
            Pole(tg.transform, "Pole", new Vector3(0, 0.6f, 0), 1.2f, new Color(0.2f, 0.2f, 0.22f));
            string large = (n % 2 == 1) ? "target-large" : "target-small";
            GameObject board = Kenney(large, new Vector3(0, 1.45f, 0), Vector3.zero, 1.0f, tname);
            if (board != null) board.transform.localPosition = new Vector3(0, 1.45f, 0);
        }

        // preview: perspective from shooting line + top
        LightingOn(out GameObject sun, out Color amb);
        GameObject camGo = new GameObject("tmpcam");
        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.Skybox;
        cam.fieldOfView = 60f;
        cam.transform.position = new Vector3(0, 2.2f, -4);
        cam.transform.rotation = Quaternion.LookRotation(new Vector3(0, 0.10f, 1f));
        Texture2D persp = Snap(cam, 640, 400);
        File.WriteAllBytes(Path.GetFullPath("C:/Users/Charl/Downloads/range_persp.png"), persp.EncodeToPNG());
        Object.DestroyImmediate(persp);
        cam.transform.position = new Vector3(0, 70f, 25);
        cam.transform.rotation = Quaternion.LookRotation(Vector3.down);
        cam.orthographic = false;
        Texture2D top = Snap(cam, 400, 640);
        File.WriteAllBytes(Path.GetFullPath("C:/Users/Charl/Downloads/range_top.png"), top.EncodeToPNG());
        Object.DestroyImmediate(top);
        Object.DestroyImmediate(camGo);
        LightingOff(sun, amb);

        string p = "Assets/RangePrefabs/Shooting Range.prefab";
        PrefabUtility.SaveAsPrefabAsset(root, p);
        Object.DestroyImmediate(root);
        Debug.Log("RANGEPREFAB " + p);
        return p;
    }

    public static void BuildAll()
    {
        EnsureReadable();
        BuildGuns(out string[] gunPaths);
        string rangePath = BuildRange();

        List<AssetBundleBuild> builds = new();
        builds.Add(new AssetBundleBuild { assetBundleName = "guns", assetNames = gunPaths });
        builds.Add(new AssetBundleBuild { assetBundleName = "range", assetNames = new[] { rangePath } });

        BuildPipeline.BuildAssetBundles(
            "Assets/AssetBundleOutput",
            builds.ToArray(),
            BuildAssetBundleOptions.None,
            BuildTarget.StandaloneWindows64);

        Debug.Log("BUILDDONE");
    }
}
