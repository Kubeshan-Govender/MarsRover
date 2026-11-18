using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Builds the rover and compact Mars exploration blockout scene.</summary>
public static class RoverPrototypeBuilder
{
    private const string PrefabPath = "Assets/Prefabs/MarsRover.prefab";
    private const string ScenePath = "Assets/Scenes/MarsRover_Test.unity";
    private const string MissionPath = "Assets/Missions/FirstFootprints.asset";
    private const string RoverModelPath = "Assets/Models/PerseveranceRover/source/perseverance_mars_rover.glb";

    [MenuItem("Mars Rover/Build Mars Expedition Blockout")]
    public static void Build()
    {
        EnsureFolder("Assets/Prefabs");
        EnsureFolder("Assets/Missions");
        MissionDefinition mission = GetOrCreateMission();
        GameObject rover = CreateRover(mission);
        PrefabUtility.SaveAsPrefabAsset(rover, PrefabPath);
        Object.DestroyImmediate(rover);

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        RenderSettings.ambientLight = new Color(0.62f, 0.52f, 0.44f);
        CreateMaterial("Mars Ground", new Color(0.42f, 0.19f, 0.12f));
        CreateMaterial("Rock Test Surface", new Color(0.30f, 0.20f, 0.16f));
        CreateMaterial("Sand Test Surface", new Color(0.65f, 0.32f, 0.17f));
        Material obstacleMat = CreateMaterial("Obstacle Material", new Color(0.29f, 0.37f, 0.43f));
        Material boulderMat = CreateMaterial("Mars Boulder", new Color(0.38f, 0.22f, 0.15f));
        Material landingMat = CreateMaterial("Landing Pad", new Color(0.20f, 0.24f, 0.25f));
        Material beaconMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Rover_Instrument.mat");
        Material groundMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Mars_Ground.mat");
        CreateBox("TestGround", new Vector3(0f, -0.5f, 0f), new Vector3(80f, 1f, 80f), groundMat);
        CreateBox("Landing Zone Pad", new Vector3(0f, 0.04f, -17f), new Vector3(13f, 0.08f, 14f), landingMat);
        GameObject landingBeacon = CreateBeacon("Landing Beacon", new Vector3(0f, 0.08f, -23f), boulderMat, beaconMat);
        SphereCollider transmitterTrigger = landingBeacon.AddComponent<SphereCollider>();
        transmitterTrigger.radius = 1.8f; transmitterTrigger.isTrigger = true;
        landingBeacon.AddComponent<BaseTransmitterInteractable>();
        CreateSurfacePatch("Rock Field", new Vector3(-11f, 0.025f, 4f), new Vector3(10f, 0.05f, 20f), AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Rock_Test_Surface.mat"), RoverSurfaceType.Rock);
        CreateSurfacePatch("Hard Packed Route", new Vector3(0f, 0.025f, 4f), new Vector3(8f, 0.05f, 20f), groundMat, RoverSurfaceType.HardPackedSoil);
        CreateSurfacePatch("Sandy Basin", new Vector3(12f, 0.025f, 4f), new Vector3(10f, 0.05f, 20f), AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Sand_Test_Surface.mat"), RoverSurfaceType.Sand);

        // Raise the +Z end so the ramp meets the crater plateau instead of ending below it.
        CreateBox("Crater Rim Ramp", new Vector3(0f, 1.3f, 15f), new Vector3(14f, 0.5f, 15f), groundMat, Quaternion.Euler(-10f, 0f, 0f));
        CreateBox("Crater Rim Plateau", new Vector3(0f, 2.65f, 24.5f), new Vector3(14f, 0.5f, 4f), groundMat);
        CreateScanSite("Crater Rim Scan Site", "crater_rim", "Layered crater rim", new Vector3(0f, 2.9f, 24.5f), boulderMat, beaconMat);

        CreateBoulder("Rock Field Boulder A", new Vector3(-14f, 0.5f, -2f), new Vector3(1.4f, 1f, 1.5f), boulderMat, RoverSurfaceType.Rock);
        CreateBoulder("Rock Field Boulder B", new Vector3(-9f, 0.42f, 3f), new Vector3(1.1f, 0.84f, 1.3f), boulderMat, RoverSurfaceType.Rock);
        CreateBoulder("Rock Field Boulder C", new Vector3(-13f, 0.55f, 8f), new Vector3(1.6f, 1.1f, 1.5f), boulderMat, RoverSurfaceType.Rock);
        CreateBoulder("Rock Field Boulder D", new Vector3(-8f, 0.38f, 12f), new Vector3(1.0f, 0.76f, 1.2f), boulderMat, RoverSurfaceType.Rock);
        CreateBoulder("Sandy Basin Mound A", new Vector3(10f, 0.3f, 1f), new Vector3(2.5f, 0.55f, 2f), AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Sand_Test_Surface.mat"), RoverSurfaceType.Sand);
        CreateBoulder("Sandy Basin Mound B", new Vector3(14f, 0.24f, 9f), new Vector3(2.2f, 0.45f, 2.5f), AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Sand_Test_Surface.mat"), RoverSurfaceType.Sand);

        CreateScanSite("Rock Field Scan Site", "rock_field", "Ancient fractured bedrock", new Vector3(-11f, 0.08f, 13f), boulderMat, beaconMat);
        CreateScanSite("Basin Scan Site", "basin", "Wind-shaped basin deposits", new Vector3(8f, 0.08f, 14f), boulderMat, beaconMat);
        CreateSample("Rock Sample A", new Vector3(8f, 0.25f, 11f), beaconMat);
        CreateSample("Rock Sample B", new Vector3(15f, 0.25f, -2f), beaconMat);

        CreateBox("Bump A", new Vector3(-4f, 0.35f, 4f), new Vector3(1.8f, 0.7f, 1.8f), obstacleMat, Quaternion.Euler(0f, 24f, 12f));
        CreateBox("Bump B", new Vector3(4f, 0.45f, 8f), new Vector3(2f, 0.9f, 2f), obstacleMat, Quaternion.Euler(14f, 0f, -18f));

        CreateBox("North Boundary", new Vector3(0f, 1.5f, 39.5f), new Vector3(80f, 3f, 1f), boulderMat);
        CreateBox("South Boundary", new Vector3(0f, 1.5f, -39.5f), new Vector3(80f, 3f, 1f), boulderMat);
        CreateBox("East Boundary", new Vector3(39.5f, 1.5f, 0f), new Vector3(1f, 3f, 80f), boulderMat);
        CreateBox("West Boundary", new Vector3(-39.5f, 1.5f, 0f), new Vector3(1f, 3f, 80f), boulderMat);
        CreateDistantHills(boulderMat);

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath));
        instance.name = "Mars Rover";
        instance.transform.position = new Vector3(0f, 1.25f, -17f);
        Transform mastMount = instance.transform.Find("Mast Camera Mount");
        Camera roverCamera = CreateCamera(instance.transform);
        RoverCameraController cameraController = instance.AddComponent<RoverCameraController>();
        SerializedObject cameraSettings = new SerializedObject(cameraController);
        cameraSettings.FindProperty("roverCamera").objectReferenceValue = roverCamera;
        cameraSettings.FindProperty("mastCameraMount").objectReferenceValue = mastMount;
        cameraSettings.ApplyModifiedPropertiesWithoutUndo();
        GameObject light = new GameObject("Directional Light");
        Light sun = light.AddComponent<Light>(); sun.type = LightType.Directional; sun.intensity = 1.25f;
        light.transform.rotation = Quaternion.Euler(42f, -28f, 0f);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log("Mars Expedition blockout built. Open MarsRover_Test and press Play.");
    }

    private static GameObject CreateRover(MissionDefinition mission)
    {
        var root = new GameObject("Mars Rover");
        var body = root.AddComponent<Rigidbody>();
        MissionProgressTracker progress = root.AddComponent<MissionProgressTracker>();
        SerializedObject missionSettings = new SerializedObject(progress);
        missionSettings.FindProperty("mission").objectReferenceValue = mission;
        missionSettings.ApplyModifiedPropertiesWithoutUndo();
        body.mass = 1000f; body.linearDamping = 0.08f; body.angularDamping = 3f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        Material chassisMat = CreateMaterial("Rover Chassis", new Color(0.72f, 0.68f, 0.52f));
        Material darkMat = CreateMaterial("Rover Hardware", new Color(0.12f, 0.14f, 0.15f));
        Material accentMat = CreateMaterial("Rover Instrument", new Color(0.8f, 0.28f, 0.08f));
        Primitive(root.transform, "Chassis", PrimitiveType.Cube, new Vector3(0f, 0.82f, 0f), new Vector3(2.6f, 0.55f, 3.4f), chassisMat);
        Primitive(root.transform, "Equipment Deck", PrimitiveType.Cube, new Vector3(0f, 1.2f, -0.1f), new Vector3(1.8f, 0.28f, 2.1f), darkMat);
        Primitive(root.transform, "Sensor Mast", PrimitiveType.Cylinder, new Vector3(0f, 1.95f, 0.8f), new Vector3(0.12f, 0.65f, 0.12f), darkMat);
        Primitive(root.transform, "Camera Head", PrimitiveType.Cube, new Vector3(0f, 2.58f, 0.8f), new Vector3(0.7f, 0.34f, 0.38f), accentMat);
        GameObject mastMount = new GameObject("Mast Camera Mount"); mastMount.transform.SetParent(root.transform, false);
        mastMount.transform.localPosition = new Vector3(0f, 2.72f, 1.04f);
        mastMount.transform.localRotation = Quaternion.Euler(4f, 0f, 0f);
        Primitive(root.transform, "Instrument Pod", PrimitiveType.Cube, new Vector3(0f, 1.58f, -0.65f), new Vector3(0.9f, 0.36f, 0.8f), chassisMat);

        var coll = root.GetComponent<BoxCollider>(); Object.DestroyImmediate(coll);
        var hull = root.AddComponent<BoxCollider>(); hull.center = new Vector3(0f, 0.86f, 0f); hull.size = new Vector3(2.45f, 0.5f, 3.15f);
        WheelCollider[] wheels = new WheelCollider[6]; Transform[] meshes = new Transform[6];
        float[] z = { 1.18f, 0f, -1.18f };
        int index = 0;
        for (int axle = 0; axle < 3; axle++)
            foreach (int side in new[] { -1, 1 })
            {
                // Move the tire centers beyond the hull edge so the six-wheel layout reads clearly.
                Vector3 local = new Vector3(side * 1.58f, 0.43f, z[axle]);
                GameObject wcObj = new GameObject($"WheelCollider_{index + 1}"); wcObj.transform.SetParent(root.transform, false); wcObj.transform.localPosition = local;
                WheelCollider wc = wcObj.AddComponent<WheelCollider>(); wc.radius = 0.43f; wc.mass = 35f; wc.wheelDampingRate = 3.5f;
                wc.suspensionDistance = 0.18f;
                JointSpring spring = wc.suspensionSpring; spring.spring = 18000f; spring.damper = 8500f; spring.targetPosition = 0.52f; wc.suspensionSpring = spring;
                WheelFrictionCurve forward = wc.forwardFriction; forward.extremumSlip = 0.32f; forward.extremumValue = 1f; forward.asymptoteSlip = 0.85f; forward.asymptoteValue = 0.75f; forward.stiffness = 1.35f; wc.forwardFriction = forward;
                WheelFrictionCurve sideways = wc.sidewaysFriction; sideways.extremumSlip = 0.28f; sideways.extremumValue = 1f; sideways.asymptoteSlip = 0.65f; sideways.asymptoteValue = 0.8f; sideways.stiffness = 1.6f; wc.sidewaysFriction = sideways;
                // WheelCollider returns the wheel anchor pose. Keep the cylinder's axle alignment
                // on a child so LateUpdate does not overwrite the required 90 degree mesh rotation.
                GameObject wheelAnchor = new GameObject($"Wheel_{index + 1}"); wheelAnchor.transform.SetParent(root.transform, false);
                wheelAnchor.transform.localPosition = local;
                GameObject tire = GameObject.CreatePrimitive(PrimitiveType.Cylinder); tire.name = "Tire"; tire.transform.SetParent(wheelAnchor.transform, false);
                tire.transform.localScale = new Vector3(0.84f, 0.25f, 0.84f); tire.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                Object.DestroyImmediate(tire.GetComponent<Collider>()); tire.GetComponent<Renderer>().sharedMaterial = darkMat;
                Primitive(root.transform, $"Suspension arm {index + 1}", PrimitiveType.Cube,
                    new Vector3(side * 1.15f, 0.62f, z[axle]), new Vector3(0.72f, 0.13f, 0.16f), accentMat).transform.localRotation = Quaternion.Euler(0f, 0f, side * -12f);
                wheels[index] = wc; meshes[index] = wheelAnchor.transform; index++;
            }
        RoverController controller = root.AddComponent<RoverController>();
        SerializedObject serialized = new SerializedObject(controller);
        serialized.FindProperty("wheels").arraySize = 6; serialized.FindProperty("wheelMeshes").arraySize = 6;
        for (int i = 0; i < 6; i++) { serialized.FindProperty("wheels").GetArrayElementAtIndex(i).objectReferenceValue = wheels[i]; serialized.FindProperty("wheelMeshes").GetArrayElementAtIndex(i).objectReferenceValue = meshes[i]; }
        serialized.ApplyModifiedPropertiesWithoutUndo();

        // Keep the existing physics rig and camera mount, but use the supplied Perseverance
        // model for the rover's visible body when the glTF importer has finished importing it.
        GameObject roverModel = AssetDatabase.LoadAssetAtPath<GameObject>(RoverModelPath);
        if (roverModel != null)
        {
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                renderer.enabled = false;

            GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(roverModel);
            visual.name = "Perseverance Rover Visual";
            visual.transform.SetParent(root.transform, false);
            visual.transform.localPosition = new Vector3(0f, 0.62f, 0f);
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = Vector3.one * 1.3f;
        }
        root.AddComponent<RoverInteractor>();
        return root;
    }

    private static GameObject Primitive(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type); go.name = name; go.transform.SetParent(parent, false); go.transform.localPosition = pos; go.transform.localScale = scale;
        Renderer renderer = go.GetComponent<Renderer>(); renderer.sharedMaterial = material;
        Collider collider = go.GetComponent<Collider>(); if (collider != null) Object.DestroyImmediate(collider);
        return go;
    }
    private static void CreateBox(string name, Vector3 position, Vector3 scale, Material material, Quaternion rotation = default)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name; go.transform.position = position; go.transform.rotation = rotation == default ? Quaternion.identity : rotation; go.transform.localScale = scale; go.GetComponent<Renderer>().sharedMaterial = material;
    }
    private static void CreateSurfacePatch(string name, Vector3 position, Vector3 scale, Material material, RoverSurfaceType type)
    {
        GameObject patch = GameObject.CreatePrimitive(PrimitiveType.Cube);
        patch.name = name; patch.transform.position = position; patch.transform.localScale = scale;
        patch.GetComponent<Renderer>().sharedMaterial = material;
        RoverSurface surface = patch.AddComponent<RoverSurface>();
        SerializedObject serialized = new SerializedObject(surface);
        serialized.FindProperty("surfaceType").enumValueIndex = (int)type;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }
    private static void CreateBoulder(string name, Vector3 position, Vector3 scale, Material material, RoverSurfaceType type)
    {
        GameObject boulder = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        boulder.name = name; boulder.transform.position = position; boulder.transform.localScale = scale;
        boulder.GetComponent<Renderer>().sharedMaterial = material;
        RoverSurface surface = boulder.AddComponent<RoverSurface>();
        SerializedObject serialized = new SerializedObject(surface);
        serialized.FindProperty("surfaceType").enumValueIndex = (int)type;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }
    private static GameObject CreateBeacon(string name, Vector3 position, Material baseMaterial, Material markerMaterial)
    {
        GameObject beacon = new GameObject(name);
        beacon.transform.position = position;
        Primitive(beacon.transform, "Footing", PrimitiveType.Cylinder, new Vector3(0f, 0.12f, 0f), new Vector3(0.7f, 0.12f, 0.7f), baseMaterial);
        Primitive(beacon.transform, "Marker Mast", PrimitiveType.Cylinder, new Vector3(0f, 0.95f, 0f), new Vector3(0.13f, 0.82f, 0.13f), baseMaterial);
        Primitive(beacon.transform, "Marker Cap", PrimitiveType.Sphere, new Vector3(0f, 1.85f, 0f), new Vector3(0.55f, 0.55f, 0.55f), markerMaterial);
        return beacon;
    }
    private static void CreateScanSite(string name, string id, string description, Vector3 position, Material baseMaterial, Material markerMaterial)
    {
        const string path = "Assets/Prefabs/ScanSite.prefab";
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            GameObject template = CreateBeacon("Scan Site", Vector3.zero, baseMaterial, markerMaterial);
            SphereCollider trigger = template.AddComponent<SphereCollider>(); trigger.radius = 1.8f; trigger.isTrigger = true;
            template.AddComponent<ScanSiteInteractable>();
            prefab = PrefabUtility.SaveAsPrefabAsset(template, path);
            Object.DestroyImmediate(template);
        }
        GameObject site = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        site.name = name; site.transform.position = position;
        ScanSiteInteractable scan = site.GetComponent<ScanSiteInteractable>();
        SerializedObject data = new SerializedObject(scan);
        data.FindProperty("uniqueId").stringValue = id;
        data.FindProperty("description").stringValue = description;
        data.ApplyModifiedPropertiesWithoutUndo();
    }
    private static void CreateSample(string name, Vector3 position, Material material)
    {
        const string path = "Assets/Prefabs/RockSample.prefab";
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            GameObject template = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            template.name = "Rock Sample"; template.transform.localScale = Vector3.one * 0.42f;
            template.GetComponent<Renderer>().sharedMaterial = material;
            template.GetComponent<SphereCollider>().isTrigger = true;
            template.AddComponent<SamplePickupInteractable>();
            prefab = PrefabUtility.SaveAsPrefabAsset(template, path);
            Object.DestroyImmediate(template);
        }
        GameObject sample = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        sample.name = name; sample.transform.position = position;
    }
    private static void CreateDistantHills(Material material)
    {
        GameObject hills = new GameObject("Distant Crater Walls");
        Primitive(hills.transform, "Western Ridge", PrimitiveType.Sphere, new Vector3(-30f, 3f, 12f), new Vector3(20f, 8f, 16f), material);
        Primitive(hills.transform, "Northwest Ridge", PrimitiveType.Sphere, new Vector3(-24f, 2.5f, 30f), new Vector3(18f, 7f, 16f), material);
        Primitive(hills.transform, "Northern Ridge", PrimitiveType.Sphere, new Vector3(0f, 3f, 33f), new Vector3(22f, 9f, 14f), material);
        Primitive(hills.transform, "Northeast Ridge", PrimitiveType.Sphere, new Vector3(25f, 2.5f, 28f), new Vector3(18f, 7f, 17f), material);
        Primitive(hills.transform, "Eastern Ridge", PrimitiveType.Sphere, new Vector3(32f, 3f, 4f), new Vector3(17f, 8f, 20f), material);
        Primitive(hills.transform, "Southern Ridge", PrimitiveType.Sphere, new Vector3(2f, 3f, -34f), new Vector3(24f, 8f, 13f), material);
    }
    private static MissionDefinition GetOrCreateMission()
    {
        MissionDefinition definition = AssetDatabase.LoadAssetAtPath<MissionDefinition>(MissionPath);
        if (definition == null)
        {
            definition = ScriptableObject.CreateInstance<MissionDefinition>();
            AssetDatabase.CreateAsset(definition, MissionPath);
        }
        definition.missionId = "first_footprints";
        definition.missionTitle = "First Footprints";
        definition.briefing = "Survey three science sites, collect two rock samples, then return to the landing zone and transmit your findings.";
        definition.requiredScans = 3;
        definition.requiredSamples = 2;
        definition.requireReturnToBase = true;
        EditorUtility.SetDirty(definition);
        return definition;
    }
    private static Camera CreateCamera(Transform rover)
    {
        var go = new GameObject("Rover Camera", typeof(Camera), typeof(AudioListener));
        go.tag = "MainCamera"; go.transform.SetParent(rover, false);
        go.transform.localPosition = new Vector3(0f, 2.72f, 1.04f);
        go.transform.localRotation = Quaternion.Euler(4f, 0f, 0f);
        Camera camera = go.GetComponent<Camera>(); camera.fieldOfView = 72f; camera.nearClipPlane = 0.05f;
        return camera;
    }
    private static Material CreateMaterial(string name, Color color)
    {
        string path = $"Assets/Materials/{name.Replace(' ', '_')}.mat";
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null) { Shader shader = Shader.Find("Universal Render Pipeline/Lit"); if (shader == null) shader = Shader.Find("Standard"); mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
        mat.name = name.Replace(' ', '_'); mat.color = color; EditorUtility.SetDirty(mat); return mat;
    }
    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/'); string name = System.IO.Path.GetFileName(path);
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent); AssetDatabase.CreateFolder(parent, name);
    }
}
