using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>Builds the rover prefab and the Mars expedition scene.</summary>
public static class RoverPrototypeBuilder
{
    private const string PrefabPath = "Assets/Prefabs/MarsRover.prefab";
    private const string StarterCubePrefabPath = "Assets/Prefabs/RoverCubeModel.prefab";
    private const string ScanSitePrefabPath = "Assets/Prefabs/ScanSite.prefab";
    private const string SamplePrefabPath = "Assets/Prefabs/RockSample.prefab";
    private const string ScenePath = "Assets/Scenes/MarsRover_Test.unity";
    private const string RoverMaterialFolder = "Assets/Generated/Rover/Materials";
    private const string RoverMeshesPath = "Assets/Generated/Rover/RoverMeshes.asset";

    [MenuItem("Mars Rover/Build Mars Expedition Blockout")]
    public static void Build()
    {
        BuildRockerBogiePrefab();
        GameObject roverPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (roverPrefab == null)
        {
            Debug.LogError($"Rover prefab not found at {PrefabPath}. Create or restore it before building the test scene.");
            return;
        }

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        MarsWorldBuilder.World world = MarsWorldBuilder.Build(RoverPalette());

        // Base transmitter at the landing zone.
        GameObject beacon = new GameObject("Landing Beacon");
        beacon.transform.position = world.Ground(MarsWorldBuilder.LandingBeacon);
        AddVisual(beacon.transform, "Transmitter", world.BeaconMesh, new[]
        {
            world.RoverPalette[RoverLook.Metal], world.RoverPalette[RoverLook.Body],
            world.RoverPalette[RoverLook.Dark], world.BeaconLightMaterial
        });
        CapsuleCollider mast = beacon.AddComponent<CapsuleCollider>();
        mast.center = new Vector3(0f, 1.1f, 0f); mast.radius = 0.35f; mast.height = 2.2f;
        SphereCollider transmitterTrigger = beacon.AddComponent<SphereCollider>();
        transmitterTrigger.radius = 1.8f; transmitterTrigger.isTrigger = true;
        beacon.AddComponent<BaseTransmitterInteractable>();

        // Science sites and samples.
        GameObject scanPrefab = BuildScanSitePrefab(world);
        GameObject samplePrefab = BuildSamplePrefab(world);
        CreateScanSite(world, scanPrefab, "Crater Rim Scan Site", "crater_rim", "Layered crater rim", MarsWorldBuilder.PlateauScanSite);
        CreateScanSite(world, scanPrefab, "Rock Field Scan Site", "rock_field", "Ancient fractured bedrock", MarsWorldBuilder.RockFieldScanSite);
        CreateScanSite(world, scanPrefab, "Basin Scan Site", "basin", "Wind-shaped basin deposits", MarsWorldBuilder.BasinScanSite);
        CreateSample(world, samplePrefab, "Rock Sample A", MarsWorldBuilder.SampleA);
        CreateSample(world, samplePrefab, "Rock Sample B", MarsWorldBuilder.SampleB);

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(roverPrefab);
        instance.name = "Mars Rover";
        // Wheel bottoms sit ~0.28 m below the rover origin; spawn just above the landing zone.
        instance.transform.position = world.Ground(MarsWorldBuilder.LandingZone) + Vector3.up * 0.45f;
        Transform mastMount = instance.transform.Find(RoverLook.MountName);
        Camera roverCamera = CreateCamera(instance.transform);
        RoverCameraController cameraController = instance.AddComponent<RoverCameraController>();
        SerializedObject cameraSettings = new SerializedObject(cameraController);
        cameraSettings.FindProperty("roverCamera").objectReferenceValue = roverCamera;
        cameraSettings.FindProperty("mastCameraMount").objectReferenceValue = mastMount;
        cameraSettings.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        RemoveObsoleteAssets();
        Debug.Log("Mars expedition scene built. Open MarsRover_Test and press Play.");
    }

    /// <summary>Materials from the old box blockout and block rover, unused once the scene is rebuilt.</summary>
    private static readonly string[] ObsoleteAssets =
    {
        "Assets/Materials/Landing_Pad.mat", "Assets/Materials/Mars_Boulder.mat", "Assets/Materials/Mars_Ground.mat",
        "Assets/Materials/Obstacle_Material.mat", "Assets/Materials/Rock_Test_Surface.mat",
        "Assets/Materials/Sand_Test_Surface.mat", "Assets/Materials/Rover_Chassis.mat",
        "Assets/Materials/Rover_Hardware.mat", "Assets/Materials/Rover_Instrument.mat"
    };

    private static void RemoveObsoleteAssets()
    {
        foreach (string path in ObsoleteAssets)
            if (AssetDatabase.LoadMainAssetAtPath(path) != null && AssetDatabase.MoveAssetToTrash(path))
                Debug.Log($"Removed unused asset {path} (moved to the Recycle Bin).");
    }

    [MenuItem("Mars Rover/Build Rocker-Bogie Prefab")]
    public static void BuildRockerBogiePrefab()
    {
        GameObject prefabContents = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (prefabContents == null)
        {
            Debug.LogError($"Rover prefab not found at {PrefabPath}.");
            return;
        }

        try
        {
            RoverController controller = prefabContents.GetComponent<RoverController>();
            if (controller == null) controller = prefabContents.AddComponent<RoverController>();
            RoverLook.ClearCachedMeshes();
            controller.BuildAppearanceForEditor(RoverPalette());
            controller.BuildArticulatedRigForEditor();
            if (prefabContents.GetComponent<RoverInstrumentArm>() == null)
                prefabContents.AddComponent<RoverInstrumentArm>();
            // Generated meshes must be saved as assets, or the prefab would lose them.
            PersistMeshes(prefabContents, RoverMeshesPath);
            PrefabUtility.SaveAsPrefabAsset(prefabContents, PrefabPath);
            AssetDatabase.SaveAssets();
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(prefabContents);
        }
    }

    [MenuItem("Mars Rover/Create Starter Cube Model Prefab")]
    public static void CreateStarterCubeModelPrefab()
    {
        MarsWorldBuilder.EnsureFolder("Assets/Prefabs");

        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = "Rover Cube Model";
        cube.transform.position = Vector3.zero;
        cube.transform.rotation = Quaternion.identity;
        cube.transform.localScale = Vector3.one;

        PrefabUtility.SaveAsPrefabAsset(cube, StarterCubePrefabPath);
        Object.DestroyImmediate(cube);
        AssetDatabase.SaveAssets();
        Debug.Log($"Starter cube model prefab created at {StarterCubePrefabPath}");
    }

    /// <summary>The rover's material palette, saved as assets so the prefab can reference them.</summary>
    private static Material[] RoverPalette()
    {
        Material[] palette = RoverLook.CreatePalette();
        for (int i = 0; i < palette.Length; i++)
        {
            palette[i].name = palette[i].name.Replace(' ', '_');
            palette[i] = MarsWorldBuilder.SaveMaterial(palette[i], RoverMaterialFolder);
        }
        return palette;
    }

    private static void PersistMeshes(GameObject root, string path)
    {
        var meshes = new List<Mesh>();
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = filter.sharedMesh;
            if (mesh != null && !AssetDatabase.Contains(mesh) && !meshes.Contains(mesh)) meshes.Add(mesh);
        }
        MarsWorldBuilder.SaveMeshes(path, meshes);
    }

    private static GameObject BuildScanSitePrefab(MarsWorldBuilder.World world)
    {
        var template = new GameObject("Scan Site");
        GameObject outcrop = AddVisual(template.transform, "Outcrop", world.OutcropMesh, new[] { world.RockMaterial });
        MeshCollider rockCollider = outcrop.AddComponent<MeshCollider>();
        rockCollider.sharedMesh = world.OutcropMesh;
        rockCollider.convex = true;
        GameObject flag = AddVisual(template.transform, "Survey Flag", world.FlagMesh,
            new[] { world.RoverPalette[RoverLook.Metal], world.FlagMaterial });
        flag.transform.localPosition = new Vector3(1.3f, 0f, -0.6f);
        SphereCollider trigger = template.AddComponent<SphereCollider>();
        trigger.radius = 1.8f; trigger.isTrigger = true;
        template.AddComponent<ScanSiteInteractable>();
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(template, ScanSitePrefabPath);
        Object.DestroyImmediate(template);
        return prefab;
    }

    private static GameObject BuildSamplePrefab(MarsWorldBuilder.World world)
    {
        var template = new GameObject("Rock Sample");
        AddVisual(template.transform, "Sample Rock", world.SampleRockMesh, new[] { world.BasaltMaterial });
        SphereCollider trigger = template.AddComponent<SphereCollider>();
        trigger.radius = 0.25f; trigger.center = new Vector3(0f, 0.05f, 0f); trigger.isTrigger = true;
        template.AddComponent<SamplePickupInteractable>();
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(template, SamplePrefabPath);
        Object.DestroyImmediate(template);
        return prefab;
    }

    private static void CreateScanSite(MarsWorldBuilder.World world, GameObject prefab, string name, string id, string description, Vector2 xz)
    {
        GameObject site = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        site.name = name;
        site.transform.position = world.Ground(xz) - Vector3.up * 0.1f;
        site.transform.rotation = Quaternion.Euler(0f, id.Length * 53f, 0f);
        ScanSiteInteractable scan = site.GetComponent<ScanSiteInteractable>();
        SerializedObject data = new SerializedObject(scan);
        data.FindProperty("uniqueId").stringValue = id;
        data.FindProperty("description").stringValue = description;
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void CreateSample(MarsWorldBuilder.World world, GameObject prefab, string name, Vector2 xz)
    {
        GameObject sample = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        sample.name = name;
        sample.transform.position = world.Ground(xz) + Vector3.up * 0.06f;
        // A survey flag beside each sample so it can be spotted from a distance.
        var marker = new GameObject(name + " Marker");
        marker.transform.position = world.Ground(xz + new Vector2(0.55f, 0.35f)) - Vector3.up * 0.05f;
        AddVisual(marker.transform, "Survey Flag", world.FlagMesh, new[] { world.RoverPalette[RoverLook.Metal], world.FlagMaterial });
    }

    private static GameObject AddVisual(Transform parent, string name, Mesh mesh, Material[] materials)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = materials;
        return go;
    }

    private static Camera CreateCamera(Transform rover)
    {
        var go = new GameObject("Rover Camera", typeof(Camera), typeof(AudioListener));
        go.tag = "MainCamera"; go.transform.SetParent(rover, false);
        go.transform.localPosition = RoverLook.MountPosition;
        go.transform.localRotation = Quaternion.Euler(6f, 0f, 0f);
        Camera camera = go.GetComponent<Camera>();
        camera.fieldOfView = 72f; camera.nearClipPlane = 0.05f; camera.farClipPlane = 600f;
        UniversalAdditionalCameraData cameraData = camera.GetUniversalAdditionalCameraData();
        cameraData.renderPostProcessing = true;
        cameraData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        return camera;
    }
}
