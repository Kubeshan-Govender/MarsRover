using UnityEngine;

/// <summary>
/// The rover's appearance, modelled on Curiosity/Perseverance: a white warm-electronics box,
/// a finned power generator (MMRTG) angled off the back, a hexagonal high-gain antenna, a
/// remote-sensing mast with a camera head, and aluminium wheels with chevron grousers and
/// curved titanium spokes. Everything is generated from code and is visual only (no
/// colliders), so it never affects the physics rig.
/// </summary>
public static class RoverLook
{
    // Material palette slots.
    public const int Body = 0, Metal = 1, Dark = 2, Gold = 3, Wheel = 4, Lens = 5;
    public const int SlotCount = 6;

    public const string BodyObjectName = "Rover Body";
    public const string MastName = "Sensor Mast";
    public const string HeadName = "Camera Head";
    public const string MountName = "Mast Camera Mount";

    // Remote-sensing mast at the front right of the deck, as on the real rovers.
    public static readonly Vector3 MastBase = new Vector3(0.62f, 1.13f, 1.0f);
    public const float MastHeight = 1.32f;
    public static Vector3 HeadPosition => MastBase + Vector3.up * (MastHeight + 0.12f);
    public static Vector3 MountPosition => HeadPosition + new Vector3(0f, 0.02f, 0.2f);

    private static readonly string[] ObsoleteParts = { "Chassis", "Equipment Deck", "Instrument Pod", BodyObjectName };

    /// <summary>
    /// Colours and finishes for each slot: (albedo, metallic, smoothness). Tuned to photos of
    /// Curiosity and Perseverance on the surface: clean bright-white paint (as on Perseverance) and bead-blasted metal,
    /// with satin rather than mirror-like finishes.
    /// </summary>
    public static Material[] CreatePalette()
    {
        var palette = new Material[SlotCount];
        palette[Body] = MakeMaterial("Rover Body White", new Color(0.93f, 0.92f, 0.89f), 0f, 0.38f);
        palette[Metal] = MakeMaterial("Rover Titanium", new Color(0.5f, 0.48f, 0.46f), 0.7f, 0.34f);
        palette[Dark] = MakeMaterial("Rover Black Anodised", new Color(0.075f, 0.068f, 0.062f), 0.25f, 0.28f);
        palette[Gold] = MakeMaterial("Rover Gold Foil", new Color(0.7f, 0.5f, 0.24f), 0.85f, 0.5f);
        palette[Wheel] = MakeMaterial("Rover Wheel Aluminium", new Color(0.68f, 0.67f, 0.65f), 0.6f, 0.35f);
        palette[Lens] = MakeMaterial("Rover Camera Glass", new Color(0.025f, 0.03f, 0.04f), 0.1f, 0.9f);
        return palette;
    }

    public static Material MakeMaterial(string name, Color color, float metallic, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var material = new Material(shader) { name = name, color = color, enableInstancing = true };
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", smoothness);
        return material;
    }

    public static bool HasBody(Transform rover) => rover.Find(BodyObjectName) != null;

    /// <summary>Replaces the old block body with the detailed one. Safe to call repeatedly.</summary>
    public static void BuildBody(Transform rover, Material[] palette)
    {
        foreach (string part in ObsoleteParts)
        {
            Transform old;
            while ((old = rover.Find(part)) != null) Object.DestroyImmediate(old.gameObject);
        }

        var kit = new ProceduralMeshKit(SlotCount);
        Matrix4x4 m = Matrix4x4.identity;
        BuildChassis(kit, m);
        BuildPowerGenerator(kit, m);
        BuildDeckEquipment(kit, m);
        BuildFrontCameras(kit, m);
        kit.ToGameObject(BodyObjectName, rover, palette);

        // Mast and head are separate objects: the camera controller pans the head.
        Transform mast = ReuseOrCreate(rover, MastName, new Vector3(MastBase.x, MastBase.y, MastBase.z));
        var mastKit = new ProceduralMeshKit(SlotCount);
        BuildMast(mastKit);
        ApplyMesh(mast, mastKit, palette, MastName);

        Transform head = ReuseOrCreate(rover, HeadName, HeadPosition);
        var headKit = new ProceduralMeshKit(SlotCount);
        BuildHead(headKit);
        ApplyMesh(head, headKit, palette, HeadName);

        Transform mount = rover.Find(MountName);
        if (mount == null)
        {
            mount = new GameObject(MountName).transform;
            mount.SetParent(rover, false);
        }
        mount.localPosition = MountPosition;
        mount.localRotation = Quaternion.Euler(6f, 0f, 0f);
    }

    private static Transform ReuseOrCreate(Transform rover, string name, Vector3 localPosition)
    {
        Transform t = rover.Find(name);
        if (t == null)
        {
            t = new GameObject(name).transform;
            t.SetParent(rover, false);
        }
        foreach (Collider c in t.GetComponents<Collider>()) Object.DestroyImmediate(c);
        t.localPosition = localPosition;
        t.localRotation = Quaternion.identity;
        t.localScale = Vector3.one;
        return t;
    }

    private static void ApplyMesh(Transform target, ProceduralMeshKit kit, Material[] palette, string name)
    {
        MeshFilter filter = target.GetComponent<MeshFilter>();
        if (filter == null) filter = target.gameObject.AddComponent<MeshFilter>();
        MeshRenderer renderer = target.GetComponent<MeshRenderer>();
        if (renderer == null) renderer = target.gameObject.AddComponent<MeshRenderer>();
        filter.sharedMesh = kit.ToMesh(name);
        renderer.sharedMaterials = palette;
        renderer.enabled = true;
    }

    private static Matrix4x4 T(Vector3 position, Vector3 scale) => Matrix4x4.TRS(position, Quaternion.identity, scale);
    private static Matrix4x4 T(Vector3 position, Quaternion rotation, Vector3 scale) => Matrix4x4.TRS(position, rotation, scale);

    // ---- Body ----------------------------------------------------------------------------

    private static void BuildChassis(ProceduralMeshKit kit, Matrix4x4 m)
    {
        // Warm electronics box: white panels on a darker frame, with a grey top deck.
        kit.Box(Body, m * T(new Vector3(0f, 0.84f, -0.05f), new Vector3(2.3f, 0.5f, 3.0f)));
        kit.Box(Dark, m * T(new Vector3(0f, 0.57f, -0.05f), new Vector3(2.1f, 0.06f, 2.8f)));
        kit.Box(Metal, m * T(new Vector3(0f, 1.1f, -0.05f), new Vector3(2.36f, 0.04f, 3.06f)));
        // Panel seams and edge rails.
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * 1.153f;
            for (int i = -2; i <= 2; i++)
                kit.Box(Dark, m * T(new Vector3(x, 0.84f, -0.05f + i * 0.62f), new Vector3(0.012f, 0.44f, 0.02f)));
            kit.Box(Dark, m * T(new Vector3(x, 1.07f, -0.05f), new Vector3(0.03f, 0.03f, 3.02f)));
            kit.Box(Dark, m * T(new Vector3(x, 0.61f, -0.05f), new Vector3(0.03f, 0.03f, 3.02f)));
            // Rocker pivot housing bridging the body side to the rocker axle.
            kit.Box(Dark, m * T(new Vector3(side * 1.22f, 0.9f, 0f), new Vector3(0.16f, 0.26f, 0.34f)));
            kit.Tube(Metal, m, new Vector3(side * 1.15f, 0.9f, 0f), new Vector3(side * 1.32f, 0.9f, 0f), 0.08f, 16);
        }
        // Belly pan with the sample-handling bay (dark recess) underneath.
        kit.Box(Dark, m * T(new Vector3(0f, 0.6f, 0.4f), new Vector3(1.2f, 0.04f, 1.1f)));
    }

    private static void BuildPowerGenerator(ProceduralMeshKit kit, Matrix4x4 m)
    {
        // MMRTG: black finned cylinder angled up and back off the rear of the body.
        Vector3 centre = new Vector3(0f, 1.18f, -1.92f);
        Quaternion tilt = Quaternion.Euler(35f, 0f, 0f) * Quaternion.Euler(90f, 0f, 0f); // axis points back and up
        Matrix4x4 rtg = m * Matrix4x4.TRS(centre, tilt, Vector3.one);
        kit.Cylinder(Dark, rtg * T(Vector3.zero, new Vector3(0.42f, 0.72f, 0.42f)), 20);
        for (int i = 0; i < 8; i++)
        {
            Quaternion around = Quaternion.Euler(0f, i * 45f, 0f);
            kit.Box(Dark, rtg * T(around * new Vector3(0f, 0f, 0.3f), around, new Vector3(0.018f, 0.66f, 0.2f)));
        }
        kit.Cylinder(Metal, rtg * T(new Vector3(0f, 0.38f, 0f), new Vector3(0.36f, 0.04f, 0.36f)), 20);
        kit.Cylinder(Metal, rtg * T(new Vector3(0f, -0.38f, 0f), new Vector3(0.36f, 0.04f, 0.36f)), 20);
        // Support struts back to the body.
        for (int side = -1; side <= 1; side += 2)
        {
            kit.Tube(Metal, m, new Vector3(side * 0.45f, 1.02f, -1.5f), centre + new Vector3(side * 0.22f, -0.05f, 0.05f), 0.025f, 8);
            kit.Tube(Metal, m, new Vector3(side * 0.45f, 0.7f, -1.5f), centre + new Vector3(side * 0.2f, -0.2f, 0.12f), 0.025f, 8);
        }
    }

    private static void BuildDeckEquipment(ProceduralMeshKit kit, Matrix4x4 m)
    {
        // High-gain antenna: hexagonal dish on a two-axis gimbal, left rear of the deck.
        Vector3 hgaBase = new Vector3(-0.62f, 1.12f, -0.72f);
        kit.Tube(Metal, m, hgaBase, hgaBase + Vector3.up * 0.3f, 0.05f, 12);
        kit.Box(Dark, m * T(hgaBase + Vector3.up * 0.32f, new Vector3(0.14f, 0.1f, 0.14f)));
        Matrix4x4 dish = m * Matrix4x4.TRS(hgaBase + new Vector3(0f, 0.44f, 0f), Quaternion.Euler(-28f, 35f, 0f), Vector3.one);
        kit.Cylinder(Body, dish * T(Vector3.zero, new Vector3(0.7f, 0.05f, 0.7f)), 6, true, false);
        kit.Cylinder(Gold, dish * T(new Vector3(0f, -0.04f, 0f), new Vector3(0.5f, 0.04f, 0.5f)), 6, true, false);

        // UHF antenna (squat cylinder) and low-gain antenna (thin rod), right rear.
        Vector3 uhf = new Vector3(0.72f, 1.12f, -1.1f);
        kit.Cylinder(Metal, m * T(uhf + Vector3.up * 0.12f, new Vector3(0.14f, 0.24f, 0.14f)), 14);
        kit.Cylinder(Body, m * T(uhf + Vector3.up * 0.26f, new Vector3(0.2f, 0.04f, 0.2f)), 14);
        Vector3 lga = new Vector3(0.85f, 1.12f, -0.45f);
        kit.Tube(Metal, m, lga, lga + Vector3.up * 0.42f, 0.02f, 8);
        kit.Cylinder(Dark, m * T(lga + Vector3.up * 0.44f, new Vector3(0.07f, 0.05f, 0.07f)), 10);

        // Instrument boxes and avionics, some wrapped in gold multi-layer insulation.
        kit.Box(Gold, m * T(new Vector3(0.22f, 1.2f, -0.15f), new Vector3(0.62f, 0.16f, 0.5f)));
        kit.Box(Body, m * T(new Vector3(-0.32f, 1.18f, 0.42f), new Vector3(0.5f, 0.12f, 0.42f)));
        kit.Box(Dark, m * T(new Vector3(0.05f, 1.16f, -1.25f), new Vector3(1.1f, 0.08f, 0.35f)));
        kit.Box(Gold, m * T(new Vector3(-0.15f, 1.15f, 1.12f), new Vector3(0.7f, 0.06f, 0.36f)));
        // Cable runs along the deck.
        kit.Beam(Dark, m, new Vector3(-0.95f, 1.13f, 1.3f), new Vector3(-0.95f, 1.13f, -1.4f), 0.04f);
        kit.Beam(Dark, m, new Vector3(0.95f, 1.13f, 1.3f), new Vector3(0.95f, 1.13f, -1.4f), 0.04f);
        kit.Beam(Dark, m, new Vector3(-0.95f, 1.13f, 0.2f), new Vector3(0.95f, 1.13f, 0.2f), 0.03f);
        // Calibration target near the mast.
        kit.Box(Dark, m * T(new Vector3(0.95f, 1.16f, 1.25f), new Vector3(0.16f, 0.06f, 0.16f)));
        kit.Box(Gold, m * T(new Vector3(0.95f, 1.2f, 1.25f), new Vector3(0.12f, 0.02f, 0.12f)));
    }

    private static void BuildFrontCameras(ProceduralMeshKit kit, Matrix4x4 m)
    {
        // Hazard-avoidance camera pairs on the front face, under the arm.
        for (int pair = -1; pair <= 1; pair += 2)
        {
            Vector3 centre = new Vector3(pair * 0.55f, 0.7f, 1.46f);
            kit.Box(Dark, m * T(centre, new Vector3(0.36f, 0.1f, 0.08f)));
            for (int eye = -1; eye <= 1; eye += 2)
                kit.Cylinder(Lens, m * T(centre + new Vector3(eye * 0.11f, 0f, 0.05f), Quaternion.Euler(90f, 0f, 0f),
                    new Vector3(0.06f, 0.03f, 0.06f)), 12);
        }
        // Rear hazcams.
        kit.Box(Dark, m * T(new Vector3(0f, 0.72f, -1.57f), new Vector3(0.36f, 0.1f, 0.06f)));
    }

    private static void BuildMast(ProceduralMeshKit kit)
    {
        Matrix4x4 m = Matrix4x4.identity;
        kit.Cylinder(Dark, T(new Vector3(0f, 0.04f, 0f), new Vector3(0.2f, 0.08f, 0.2f)), 16);
        kit.Tube(Body, m, Vector3.zero, Vector3.up * MastHeight, 0.06f, 16);
        kit.Cylinder(Dark, T(new Vector3(0f, MastHeight * 0.45f, 0f), new Vector3(0.15f, 0.06f, 0.15f)), 16);
        // Weather-station booms partway up.
        kit.Beam(Metal, m, new Vector3(0f, 0.55f, 0f), new Vector3(0.22f, 0.55f, 0.08f), 0.025f);
        kit.Beam(Metal, m, new Vector3(0f, 0.55f, 0f), new Vector3(-0.2f, 0.55f, -0.12f), 0.025f);
        kit.Box(Dark, T(new Vector3(0.24f, 0.55f, 0.09f), new Vector3(0.05f, 0.05f, 0.07f)));
        kit.Box(Dark, T(new Vector3(-0.22f, 0.55f, -0.13f), new Vector3(0.05f, 0.05f, 0.07f)));
        // Azimuth actuator at the top.
        kit.Cylinder(Dark, T(new Vector3(0f, MastHeight - 0.02f, 0f), new Vector3(0.16f, 0.1f, 0.16f)), 16);
    }

    private static void BuildHead(ProceduralMeshKit kit)
    {
        Matrix4x4 m = Matrix4x4.identity;
        // Neck and elevation joint.
        kit.Tube(Body, m, new Vector3(0f, -0.12f, 0f), new Vector3(0f, -0.04f, 0f), 0.05f, 12);
        kit.Tube(Dark, m, new Vector3(-0.1f, -0.03f, 0f), new Vector3(0.1f, -0.03f, 0f), 0.06f, 14);
        // Head box.
        kit.Box(Body, T(new Vector3(0f, 0.06f, 0.02f), new Vector3(0.64f, 0.2f, 0.3f)));
        kit.Box(Dark, T(new Vector3(0f, 0.06f, -0.14f), new Vector3(0.5f, 0.14f, 0.04f)));
        // SuperCam: large round aperture in the middle.
        Quaternion forward = Quaternion.Euler(90f, 0f, 0f);
        kit.Cylinder(Dark, T(new Vector3(0f, 0.07f, 0.19f), forward, new Vector3(0.17f, 0.05f, 0.17f)), 20);
        kit.Cylinder(Lens, T(new Vector3(0f, 0.07f, 0.215f), forward, new Vector3(0.12f, 0.01f, 0.12f)), 20);
        // Mastcam-Z zoom cameras either side.
        for (int side = -1; side <= 1; side += 2)
        {
            kit.Box(Dark, T(new Vector3(side * 0.2f, 0.09f, 0.19f), new Vector3(0.11f, 0.1f, 0.05f)));
            kit.Cylinder(Lens, T(new Vector3(side * 0.2f, 0.09f, 0.22f), forward, new Vector3(0.07f, 0.02f, 0.07f)), 16);
            // Navcams below.
            kit.Box(Dark, T(new Vector3(side * 0.24f, -0.015f, 0.18f), new Vector3(0.09f, 0.05f, 0.05f)));
            kit.Cylinder(Lens, T(new Vector3(side * 0.24f, -0.015f, 0.21f), forward, new Vector3(0.035f, 0.015f, 0.035f)), 12);
        }
        // Top sun-shade and calibration fins.
        kit.Box(Gold, T(new Vector3(0f, 0.17f, 0.02f), new Vector3(0.5f, 0.02f, 0.24f)));
    }

    // ---- Wheels ----------------------------------------------------------------------------

    private static Mesh leftWheel, rightWheel;

    /// <summary>Forgets cached wheel meshes so the next build generates (and can save) fresh ones.</summary>
    public static void ClearCachedMeshes() => leftWheel = rightWheel = null;

    /// <summary>
    /// Shared wheel mesh for one side (axle along local X, outer face towards <paramref name="side"/>).
    /// Radius matches the physics wheel: 0.33 m drum plus 0.03 m grousers.
    /// </summary>
    public static Mesh WheelMesh(int side, float radius)
    {
        ref Mesh cached = ref side < 0 ? ref leftWheel : ref rightWheel;
        if (cached != null) return cached;

        var kit = new ProceduralMeshKit(SlotCount);
        Matrix4x4 m = Matrix4x4.identity;
        const float width = 0.4f;
        float drum = radius - 0.03f;
        Quaternion axleX = Quaternion.Euler(0f, 0f, 90f); // cylinder Y axis -> X
        float outer = side * width * 0.5f, inner = -outer;

        // Drum (open tube) with closed inner face and dark interior on the outer face.
        kit.Cylinder(Wheel, T(Vector3.zero, axleX, new Vector3(drum * 2f, width, drum * 2f)), 36, false);
        kit.Cylinder(Wheel, T(new Vector3(inner * 0.96f, 0f, 0f), axleX, new Vector3(drum * 2f, 0.016f, drum * 2f)), 36);
        kit.Cylinder(Metal, T(new Vector3(outer * 0.55f, 0f, 0f), axleX, new Vector3(drum * 1.96f, 0.01f, drum * 1.96f)), 36);
        // Rim lips at both edges.
        kit.Cylinder(Wheel, T(new Vector3(outer * 0.97f, 0f, 0f), axleX, new Vector3(drum * 2.06f, 0.025f, drum * 2.06f)), 36, false);
        kit.Cylinder(Wheel, T(new Vector3(inner * 0.97f, 0f, 0f), axleX, new Vector3(drum * 2.06f, 0.025f, drum * 2.06f)), 36, false);

        // 24 chevron grousers around the tread.
        const int grousers = 24;
        for (int i = 0; i < grousers; i++)
        {
            Quaternion around = Quaternion.Euler(i * 360f / grousers, 0f, 0f);
            Vector3 radial = around * Vector3.up;
            for (int half = -1; half <= 1; half += 2)
            {
                // Each half stays inside the rim: 0.42 of the width long, angled 9° into a shallow chevron.
                Vector3 centre = radial * (drum + 0.013f) + Vector3.right * half * width * 0.23f;
                Quaternion chevron = around * Quaternion.Euler(0f, half * 9f, 0f);
                kit.Box(Wheel, m * T(centre, chevron, new Vector3(width * 0.42f, 0.026f, 0.012f)));
            }
        }

        // Hub and six curved titanium spokes on the outer face.
        float face = outer * 0.6f;
        kit.Cylinder(Dark, T(new Vector3(face, 0f, 0f), axleX, new Vector3(0.14f, 0.06f, 0.14f)), 18);
        kit.Cylinder(Metal, T(new Vector3(face + side * 0.035f, 0f, 0f), axleX, new Vector3(0.08f, 0.02f, 0.08f)), 14);
        for (int s = 0; s < 6; s++)
        {
            float a0 = s * 60f;
            Vector3 hub = Quaternion.Euler(a0, 0f, 0f) * Vector3.up * 0.07f + Vector3.right * face;
            Vector3 mid = Quaternion.Euler(a0 + 22f, 0f, 0f) * Vector3.up * (drum * 0.58f) + Vector3.right * face;
            Vector3 rim = Quaternion.Euler(a0 + 30f, 0f, 0f) * Vector3.up * (drum * 0.96f) + Vector3.right * (outer * 0.75f);
            kit.Beam(Metal, m, hub, mid, 0.018f, 0.03f);
            kit.Beam(Metal, m, mid, rim, 0.018f, 0.03f);
        }

        cached = kit.ToMesh(side < 0 ? "Rover Wheel Left" : "Rover Wheel Right");
        return cached;
    }
}
