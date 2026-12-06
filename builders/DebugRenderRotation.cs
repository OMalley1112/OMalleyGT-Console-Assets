using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class DebugRenderRotation
{
    private const string OutputDir = "C:/Users/Charl/Downloads/heli-debug";

    private static readonly (string label, Vector3 euler)[] Variants =
    {
        ("rot_m90x", new Vector3(-90f, 0f, 0f)),
        ("rot_p90x", new Vector3(90f, 0f, 0f)),
        ("rot_m90z", new Vector3(0f, 0f, -90f)),
        ("rot_p90z", new Vector3(0f, 0f, 90f))
    };

    public static void Render()
    {
        try
        {
            Directory.CreateDirectory(OutputDir);

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Helicopter/Helicopter.prefab");
            if (prefab == null)
                throw new Exception("Helicopter.prefab missing");

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject cameraObject = new GameObject("DebugCam");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.allowHDR = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.25f, 0.3f, 0.4f);

            GameObject lightObject = new GameObject("DebugLight");
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.5f;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            foreach ((string label, Vector3 euler) in Variants)
            {
                GameObject instance = UnityEngine.Object.Instantiate(prefab);
                instance.transform.position = Vector3.zero;
                instance.transform.rotation = Quaternion.Euler(euler);

                Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
                Bounds bounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    bounds.Encapsulate(renderers[i].bounds);

                Debug.Log($"HELROT {label} euler={euler} boundsSize={bounds.size}");

                float distance = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z) * 1.5f;

                Capture(camera, bounds.center + Vector3.back * distance, bounds.center, label + "_side");
                Capture(camera, bounds.center + new Vector3(-1f, 0.6f, -1f).normalized * distance, bounds.center, label + "_iso");

                UnityEngine.Object.DestroyImmediate(instance);
            }

            Debug.Log("HELROT done");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError("HELROT FAILED: " + ex);
            EditorApplication.Exit(1);
        }
    }

    private static void Capture(Camera camera, Vector3 position, Vector3 lookAt, string name)
    {
        camera.transform.position = position;
        camera.transform.LookAt(lookAt);

        RenderTexture renderTexture = new RenderTexture(960, 540, 24);
        camera.targetTexture = renderTexture;
        camera.Render();

        RenderTexture.active = renderTexture;
        Texture2D screenshot = new Texture2D(960, 540, TextureFormat.RGB24, false);
        screenshot.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
        screenshot.Apply();
        RenderTexture.active = null;
        camera.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(renderTexture);

        File.WriteAllBytes(Path.Combine(OutputDir, name + ".png"), screenshot.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(screenshot);
    }
}
