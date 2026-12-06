using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class DebugRenderParts
{
    private const string OutputDir = "C:/Users/Charl/Downloads/heli-debug";

    private static readonly string[] TargetMeshes =
    {
        "Plane.066",
        "Plane.069",
        "Retopo_Cube.035",
        "Retopo_Cube.036",
        "Cylinder.008",
        "Cylinder.010"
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

            foreach (string targetName in TargetMeshes)
            {
                GameObject instance = UnityEngine.Object.Instantiate(prefab);
                instance.transform.position = Vector3.zero;

                foreach (Transform child in instance.transform)
                    child.gameObject.SetActive(false);

                Transform target = instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == targetName);
                if (target == null)
                {
                    Debug.Log($"HELPART missing {targetName}");
                    UnityEngine.Object.DestroyImmediate(instance);
                    continue;
                }

                target.gameObject.SetActive(true);

                Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true).Where(r => r.gameObject.activeInHierarchy).ToArray();
                if (renderers.Length == 0)
                {
                    Debug.Log($"HELPART no renderers for {targetName}");
                    UnityEngine.Object.DestroyImmediate(instance);
                    continue;
                }

                Bounds bounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    bounds.Encapsulate(renderers[i].bounds);

                Debug.Log($"HELPART {targetName} center={bounds.center} size={bounds.size}");

                float distance = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z, 5f) * 2.2f;
                Vector3 lookAt = bounds.center;

                Capture(camera, lookAt + Vector3.back * distance, lookAt, "part_" + targetName.Replace('.', '_') + "_side");
                Capture(camera, lookAt + Vector3.up * distance, lookAt, "part_" + targetName.Replace('.', '_') + "_top");

                UnityEngine.Object.DestroyImmediate(instance);
            }

            Debug.Log("HELPART done");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError("HELPART FAILED: " + ex);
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
