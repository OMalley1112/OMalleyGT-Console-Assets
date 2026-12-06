using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class BuildHelicopterBundle
{
    private const string WrapperDir = "Assets/Helicopter";
    private const string WrapperPath = "Assets/Helicopter/Helicopter.prefab";
    private const string OutputDir = "Assets/AssetBundleOutput";

    private static readonly string[] RotorNames = { "Cylinder.004", "Cylinder.009" };

    public static void Build()
    {
        try
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/boeing-ch-47-chinook/textures" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetImporter.GetAtPath(path) is TextureImporter importer && importer.maxTextureSize > 1024)
                {
                    importer.maxTextureSize = 1024;
                    importer.textureCompression = TextureImporterCompression.Compressed;
                    importer.SaveAndReimport();
                }
            }

            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Chinook_Done.prefab");
            if (source == null)
                throw new Exception("Chinook_Done.prefab not found");

            Directory.CreateDirectory(WrapperDir);
            Directory.CreateDirectory(OutputDir);
            AssetDatabase.DeleteAsset(WrapperDir + "/SpinCW.anim");
            AssetDatabase.DeleteAsset(WrapperDir + "/SpinCCW.anim");

            GameObject wrapper = UnityEngine.Object.Instantiate(source);
            wrapper.name = "Helicopter";
            wrapper.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            wrapper.transform.localScale = Vector3.one;

            foreach (Transform child in wrapper.transform)
            {
                child.localPosition = Vector3.zero;
                child.localRotation = Quaternion.identity;
            }

            string[] removeNames = { "Plane.067", "Plane.068", "Cube.006", "Cube.028", "Cube.029", "Retopo_Cube.035" };
            foreach (Transform child in wrapper.transform.Cast<Transform>().Where(c => removeNames.Contains(c.name)).ToList())
            {
                Debug.Log("HELIBUILD removing junk part " + child.name);
                UnityEngine.Object.DestroyImmediate(child.gameObject);
            }

            Dictionary<string, float> reattachX = new Dictionary<string, float>
            {
                { "Plane.066", 4.53f },
                { "Plane.069", 3.97f },
                { "Retopo_Cube.036", -3.53f }
            };

            foreach (Transform child in wrapper.transform.Cast<Transform>())
            {
                if (reattachX.TryGetValue(child.name, out float targetX))
                {
                    Vector3 localPosition = child.localPosition;
                    localPosition.x = targetX;
                    child.localPosition = localPosition;
                    Debug.Log($"HELIBUILD reattached {child.name} x -> {targetX}");
                }
            }

            List<Transform> rotorTransforms = wrapper.transform.Cast<Transform>()
                .Where(t => RotorNames.Contains(t.name))
                .ToList();
            if (rotorTransforms.Count != 2)
                throw new Exception($"Expected 2 rotors, found {rotorTransforms.Count}");

            Quaternion layDown = Quaternion.Euler(-90f, 0f, 0f);
            foreach (Transform child in wrapper.transform)
            {
                if (!rotorTransforms.Contains(child))
                    child.localRotation = layDown;
            }

            Bounds laidDownBody = BoundsOf(wrapper.GetComponentsInChildren<Renderer>(true)
                .Where(r => !rotorTransforms.Any(rt => r.transform == rt || r.transform.IsChildOf(rt))));
            float roofY = laidDownBody.max.y - 0.4f;
            Debug.Log($"HELIBUILD laid-down body bounds center={laidDownBody.center} size={laidDownBody.size} roofY={roofY}");

            Vector3[] rotorTargets =
            {
                new Vector3(0f, roofY + 0.1f, -4.6f),
                new Vector3(0f, roofY + 0.1f, 4.6f)
            };

            Material mastMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/boeing-ch-47-chinook/Materials/Chinook_Exterior_metal.mat");

            for (int i = 0; i < rotorTransforms.Count; i++)
            {
                Transform rotor = rotorTransforms[i];
                Renderer rotorRenderer = rotor.GetComponentInChildren<Renderer>();
                Bounds current = rotorRenderer.bounds;
                Vector3 delta = rotorTargets[i] - current.center;
                rotor.position += delta;
                Debug.Log($"HELIBUILD rotor {rotor.name} moved by {delta} to {rotor.position}");

                GameObject mast = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                mast.name = $"HeliMast_{i}";
                mast.transform.SetParent(wrapper.transform, false);
                mast.transform.position = new Vector3(0f, (roofY - 0.5f) * 0.5f + 0.3f, rotorTargets[i].z);
                mast.transform.localScale = new Vector3(0.55f, Mathf.Max(0.5f, (roofY - 0.6f) * 0.5f), 0.55f);
                if (mastMaterial != null)
                    mast.GetComponent<MeshRenderer>().sharedMaterial = mastMaterial;
            }

            Renderer[] allRenderers = wrapper.GetComponentsInChildren<Renderer>(true);
            Bounds rawBounds = BoundsOf(allRenderers);
            Vector3 shift = new Vector3(-rawBounds.center.x, -rawBounds.min.y, -rawBounds.center.z);
            foreach (Transform child in wrapper.transform)
                child.position += shift;

            allRenderers = wrapper.GetComponentsInChildren<Renderer>(true);
            Bounds finalBounds = BoundsOf(allRenderers);
            Debug.Log($"HELIBUILD final bounds center={finalBounds.center} size={finalBounds.size}");

            int existingColliders = wrapper.GetComponentsInChildren<Collider>(true).Length;
            int addedColliders = 0;
            foreach (MeshFilter meshFilter in wrapper.GetComponentsInChildren<MeshFilter>(true))
            {
                if (meshFilter.sharedMesh == null || meshFilter.GetComponent<Collider>() != null)
                    continue;

                MeshCollider meshCollider = meshFilter.gameObject.AddComponent<MeshCollider>();
                meshCollider.sharedMesh = meshFilter.sharedMesh;
                addedColliders++;
            }
            Debug.Log($"HELIBUILD colliders existing={existingColliders} added={addedColliders}");

            LogTree(wrapper.transform, 0);

            AnimationClip clockwise = new AnimationClip { legacy = true, wrapMode = WrapMode.Once };
            clockwise.SetCurve("", typeof(Transform), "localEulerAnglesRaw.y", AnimationCurve.Linear(0f, 0f, 1f, 360f));
            SetLooping(clockwise);
            AssetDatabase.CreateAsset(clockwise, WrapperDir + "/SpinCW.anim");

            AnimationClip counterClockwise = new AnimationClip { legacy = true, wrapMode = WrapMode.Once };
            counterClockwise.SetCurve("", typeof(Transform), "localEulerAnglesRaw.y", AnimationCurve.Linear(0f, 0f, 1f, -360f));
            SetLooping(counterClockwise);
            AssetDatabase.CreateAsset(counterClockwise, WrapperDir + "/SpinCCW.anim");

            for (int i = 0; i < rotorTransforms.Count; i++)
            {
                Transform rotor = rotorTransforms[i];
                Bounds hubBounds = rotor.GetComponentInChildren<Renderer>().bounds;

                GameObject pivot = new GameObject($"HeliRotor_{i}");
                pivot.transform.SetParent(wrapper.transform, false);
                pivot.transform.position = hubBounds.center;
                rotor.SetParent(pivot.transform, true);

                Animation animation = pivot.AddComponent<Animation>();
                AnimationClip clip = i % 2 == 0 ? clockwise : counterClockwise;
                animation.clip = clip;
                animation.playAutomatically = true;
                animation.wrapMode = WrapMode.Loop;
                Debug.Log($"HELIBUILD pivot HeliRotor_{i} at {pivot.transform.position} mesh={rotor.name}");
            }

            float nonRotorTop = finalBounds.min.y;
            foreach (Renderer renderer in wrapper.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.GetComponentInParent<Animation>() != null && renderer.transform.name.StartsWith("Cylinder.00"))
                    continue;
                if (renderer.bounds.max.y > nonRotorTop && renderer.bounds.max.y < finalBounds.max.y - 1f)
                    nonRotorTop = renderer.bounds.max.y;
            }

            GameObject seat = new GameObject("HeliSeat");
            seat.transform.SetParent(wrapper.transform, false);
            seat.transform.localPosition = new Vector3(0f, nonRotorTop + 1.2f, 0f);
            Debug.Log($"HELIBUILD seat localPos={seat.transform.localPosition} nonRotorTop={nonRotorTop}");

            PrefabUtility.SaveAsPrefabAsset(wrapper, WrapperPath);
            UnityEngine.Object.DestroyImmediate(wrapper);
            AssetDatabase.SaveAssets();

            AssetBundleBuild[] builds =
            {
                new AssetBundleBuild
                {
                    assetBundleName = "helicopter",
                    assetNames = new[] { WrapperPath }
                }
            };

            BuildPipeline.BuildAssetBundles(OutputDir, builds, BuildAssetBundleOptions.ChunkBasedCompression, EditorUserBuildSettings.activeBuildTarget);

            FileInfo bundleFile = new FileInfo(Path.Combine(OutputDir, "helicopter"));
            Debug.Log($"HELIBUILD done size={bundleFile.Length}");
            EditorApplication.Exit(bundleFile.Exists ? 0 : 1);
        }
        catch (Exception ex)
        {
            Debug.LogError("HELIBUILD FAILED: " + ex);
            EditorApplication.Exit(1);
        }
    }

    private static Bounds BoundsOf(IEnumerable<Renderer> renderers)
    {
        Bounds[] boundsArray = renderers.Select(r => r.bounds).ToArray();
        if (boundsArray.Length == 0)
            throw new Exception("No renderers for bounds");

        Bounds bounds = boundsArray[0];
        for (int i = 1; i < boundsArray.Length; i++)
            bounds.Encapsulate(boundsArray[i]);
        return bounds;
    }

    private static void SetLooping(AnimationClip clip)
    {
        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
    }

    private static void LogTree(Transform transform, int depth)
    {
        Debug.Log("HELITREE " + new string(' ', depth * 2) + transform.name
            + " localPos=" + transform.localPosition.ToString("F1")
            + " worldPos=" + transform.position.ToString("F1"));

        foreach (Transform child in transform)
            LogTree(child, depth + 1);
    }
}
