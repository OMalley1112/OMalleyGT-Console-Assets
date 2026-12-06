using System.IO;
using UnityEditor;
using UnityEngine;

// One-shot diagnostic: the same cat12 under four candidate rotations,
// one per quadrant of a single image, framed large enough to read the
// pose (standing / lying / upside down) and the facing direction.
public static class CatPoseDiag
{
    private const string CatsVariantPath = "Assets/real lowpoly cats.prefab";
    private const string KeepCatName     = "cat12";
    private const float  CatSize         = 0.55f;
    private const string OutPath         = @"C:\Users\Charl\AppData\Local\Temp\opencode\catpose_diag.png";

    private static readonly (string label, Vector3 euler)[] Candidates =
    {
            ("identity",       new Vector3(0f,   0f,   0f)),
            ("yaw180",         new Vector3(0f,   180f, 0f)),
            ("pitch180",       new Vector3(180f, 0f,   0f)),
            ("pitch180yaw180", new Vector3(180f, 180f, 0f)),
    };

    [MenuItem("Assets/Cat Pose Diag")]
    public static void Run()
    {
        GameObject variant = AssetDatabase.LoadAssetAtPath<GameObject>(CatsVariantPath);

        if (variant == null)
        {
            Debug.LogError("CATPOSE: source prefab missing");

            return;
        }

        GameObject holder = new("CatPoseDiag");

        GameObject inst = Object.Instantiate(variant, holder.transform);
        inst.transform.localPosition  = Vector3.zero;
        inst.transform.localRotation = Quaternion.identity;
        inst.transform.localScale     = Vector3.one;

        for (int c = inst.transform.childCount - 1; c >= 0; c--)
        {
            Transform child = inst.transform.GetChild(c);

            if (child.name != KeepCatName)
                Object.DestroyImmediate(child.gameObject);
        }

        if (inst.transform.childCount == 0)
        {
            Debug.LogError("CATPOSE: cat12 missing");
            Object.DestroyImmediate(holder);

            return;
        }

        Bounds b = Measure(inst);
        float maxDim = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));

        if (maxDim > 0.0001f)
            inst.transform.localScale *= CatSize / maxDim;

        Debug.Log($"CATPOSE: fitted bounds {Measure(inst).size}");

        // Camera: close 3/4 front view of the cat at the origin.
        GameObject camGo   = new("DiagCam");
        GameObject lightGo = new("DiagLight");

        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags      = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.05f, 0.05f, 0.07f);
        cam.fieldOfView      = 45f;
        cam.farClipPlane     = 60f;

        Light sun = lightGo.AddComponent<Light>();
        sun.type              = LightType.Directional;
        sun.intensity         = 1.3f;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f);

        RenderTexture rt = new RenderTexture(768, 512, 24, RenderTextureFormat.ARGB32);
        Texture2D      tex = new Texture2D(768, 512, TextureFormat.RGBA32, false);

        cam.targetTexture = rt;

        Vector3 pos    = new(0.30f, 0.34f, 0.62f);
        Vector3 target = new(0f, 0.16f, 0f);

        cam.transform.position = pos;
        cam.transform.rotation = Quaternion.LookRotation((target - pos).normalized);

        // Four cells, bottom-up (Rect y): top-left identity, top-right
        // yaw180, bottom-left pitch180, bottom-right pitch180+yaw180.
        Rect[] cells =
        {
                new(0f,   0.5f, 0.5f, 0.5f),
                new(0.5f, 0.5f, 0.5f, 0.5f),
                new(0f,   0f,   0.5f, 0.5f),
                new(0.5f, 0f,   0.5f, 0.5f),
        };

        // Warm-up: first render of a fresh camera came out red once.
        cam.rect = cells[0];
        cam.Render();
        cam.Render();

        for (int i = 0; i < Candidates.Length; i++)
        {
            inst.transform.localRotation = Quaternion.Euler(Candidates[i].euler);

            // Seat it on the floor after every rotation change.
            b = Measure(inst);
            inst.transform.position += new Vector3(-b.center.x, -b.min.y, -b.center.z);

            cam.rect = cells[i];
            cam.Render();
            cam.Render();

            Debug.Log($"CATPOSE {Candidates[i].label}: bounds {Measure(inst).size}");
        }

        cam.rect = new Rect(0f, 0f, 1f, 1f);

        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, 768, 512), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;

        File.WriteAllBytes(OutPath, tex.EncodeToPNG());

        cam.targetTexture = null;
        Object.DestroyImmediate(camGo);
        Object.DestroyImmediate(lightGo);
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(holder);

        Debug.Log("CATPOSE: wrote " + OutPath);
    }

    private static Bounds Measure(GameObject root)
    {
        Bounds bounds = new(root.transform.position, Vector3.zero);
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
}
