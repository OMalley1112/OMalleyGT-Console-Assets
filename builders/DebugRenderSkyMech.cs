using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class DebugRenderSkyMech
{
    private const string OutputDir = "C:/Users/Charl/Downloads/heli-debug";

    public static void Render()
    {
        try
        {
            Directory.CreateDirectory(OutputDir);

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/SkyMech/SkyMech.prefab");
            if (prefab == null)
                throw new Exception("SkyMech.prefab missing");

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            instance.transform.position = Vector3.zero;

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);
            Debug.Log($"SKYCAM bounds center={bounds.center} size={bounds.size}");

            GameObject cameraObject = new GameObject("DebugCam");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.allowHDR = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.35f, 0.5f, 0.8f);

            GameObject lightObject = new GameObject("DebugLight");
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.3f;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            float distance = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z) * 1.3f;

            Capture(camera, bounds.center + Vector3.back * distance, bounds.center, "sky_front");
            Capture(camera, bounds.center + Vector3.right * distance, bounds.center, "sky_side");
            Capture(camera, bounds.center + (new Vector3(-0.8f, 0.3f, -1f)).normalized * distance, bounds.center, "sky_iso");

            Debug.Log("SKYCAM done");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError("SKYCAM FAILED: " + ex);
            EditorApplication.Exit(1);
        }
    }

    private static void Capture(Camera camera, Vector3 position, Vector3 lookAt, string name)
    {
        camera.transform.position = position;
        camera.transform.LookAt(lookAt);

        RenderTexture renderTexture = new RenderTexture(1280, 720, 24);
        camera.targetTexture = renderTexture;
        camera.Render();

        RenderTexture.active = renderTexture;
        Texture2D screenshot = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        screenshot.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        screenshot.Apply();
        RenderTexture.active = null;
        camera.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(renderTexture);

        File.WriteAllBytes(Path.Combine(OutputDir, name + ".png"), screenshot.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(screenshot);
        Debug.Log($"SKYCAM captured {name}");
    }
}
