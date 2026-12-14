using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Generates the Mars landscape for the expedition scene: a sculpted terrain (rolling plains,
/// a rock field, a sandy basin, small impact craters and a large crater whose rim carries the
/// ramp and plateau), procedural regolith/sand/bedrock/gravel textures, scattered faceted rocks,
/// a dusty butterscotch sky, warm low sunlight, fog and colour grading.
/// All generated assets live under Assets/Generated/Mars so they are easy to find and rebuild.
/// </summary>
public static class MarsWorldBuilder
{
    private const string Root = "Assets/Generated/Mars";
    private const string TextureFolder = Root + "/Textures";
    private const string MaterialFolder = Root + "/Materials";
    private const string TerrainPath = Root + "/MarsTerrain.asset";
    private const string MeshesPath = Root + "/MarsProps.asset";
    private const string VolumePath = Root + "/MarsPostProcessing.asset";

    // Terrain covers x -90..90, z -80..100 (the crater lies to the north).
    private static readonly Vector3 TerrainOrigin = new Vector3(-90f, -10f, -80f);
    private static readonly Vector3 TerrainSize = new Vector3(180f, 45f, 180f);
    private const int HeightmapResolution = 1025;
    private const int AlphamapResolution = 512;
    private const int TextureSize = 512;
    public const float PlayAreaHalfSize = 41f;

    // Mission layout (unchanged from the blockout so the route still plays the same).
    public static readonly Vector2 LandingZone = new Vector2(0f, -17f);
    public static readonly Vector2 LandingBeacon = new Vector2(0f, -23f);
    public static readonly Vector2 PlateauScanSite = new Vector2(0f, 24.5f);
    public static readonly Vector2 RockFieldScanSite = new Vector2(-11f, 13f);
    public static readonly Vector2 BasinScanSite = new Vector2(8f, 14f);
    public static readonly Vector2 SampleA = new Vector2(8f, 11f);
    public static readonly Vector2 SampleB = new Vector2(15f, -2f);
    public const float PlateauHeight = 2.9f;

    private static readonly Vector2 RockFieldCentre = new Vector2(-11f, 4f);
    private static readonly Vector2 BasinCentre = new Vector2(12f, 4f);
    private static readonly Vector2 BigCraterCentre = new Vector2(0f, 52f);

    // Small impact craters (x, z, radius, depth), kept clear of the mission route.
    private static readonly Vector4[] Craters =
    {
        new Vector4(20f, -20f, 6f, 1.1f), new Vector4(-22f, -12f, 4f, 0.8f), new Vector4(-27f, 17f, 3f, 0.6f),
        new Vector4(26f, 24f, 5f, 1f), new Vector4(-7f, -31f, 3.5f, 0.7f), new Vector4(29f, -4f, 2.5f, 0.5f),
        new Vector4(-31f, -30f, 8f, 1.6f), new Vector4(-18f, 30f, 2.2f, 0.45f), new Vector4(14f, -32f, 2.8f, 0.55f)
    };

    public sealed class World
    {
        public Terrain Terrain;
        public Material RockMaterial, BasaltMaterial, FlagMaterial, BeaconLightMaterial;
        public List<Mesh> BoulderMeshes = new List<Mesh>();
        public Mesh SampleRockMesh, OutcropMesh, FlagMesh, BeaconMesh;
        public Material[] RoverPalette;

        public float GroundY(Vector2 xz) => Terrain.SampleHeight(new Vector3(xz.x, 0f, xz.y)) + Terrain.transform.position.y;
        public Vector3 Ground(Vector2 xz) => new Vector3(xz.x, GroundY(xz), xz.y);
    }

    // ---- Entry point -----------------------------------------------------------------------

    /// <summary>Builds the landscape into the currently open scene. Mission props are built by the caller.</summary>
    public static World Build(Material[] roverPalette)
    {
        EnsureFolder(TextureFolder);
        EnsureFolder(MaterialFolder);
        var world = new World { RoverPalette = roverPalette };

        TerrainLayer[] layers = CreateTerrainLayers(out Texture2D rockAlbedo, out Texture2D rockNormal);
        world.RockMaterial = LitMaterial("Mars_Rock", new Color(0.86f, 0.72f, 0.64f), 0f, 0.18f, rockAlbedo, rockNormal, 0.5f);
        world.BasaltMaterial = LitMaterial("Mars_Basalt", new Color(0.52f, 0.46f, 0.45f), 0f, 0.22f, rockAlbedo, rockNormal, 0.5f);
        world.FlagMaterial = LitMaterial("Survey_Flag", new Color(1f, 0.45f, 0.12f), 0f, 0.3f);
        world.BeaconLightMaterial = LitMaterial("Beacon_Light", new Color(1f, 0.55f, 0.2f), 0f, 0.6f);
        world.BeaconLightMaterial.EnableKeyword("_EMISSION");
        world.BeaconLightMaterial.SetColor("_EmissionColor", new Color(1f, 0.45f, 0.12f) * 3f);
        world.BeaconLightMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;

        world.Terrain = CreateTerrain(layers);
        BuildPropMeshes(world);
        ScatterRocks(world);
        CreateBoundaries();
        SetUpSkyAndLighting();
        CreatePostProcessing();
        return world;
    }

    // ---- Height field ----------------------------------------------------------------------

    /// <summary>Ground height in metres at world (x, z).</summary>
    public static float Height(float x, float z)
    {
        // Rolling plains with progressively finer detail.
        float h = (Fbm(x / 45f + 100f, z / 45f + 100f, 4) - 0.5f) * 1.8f
                + (Fbm(x / 12f + 50f, z / 12f + 50f, 3) - 0.5f) * 0.4f
                + (Fbm(x / 3.5f, z / 3.5f, 2) - 0.5f) * 0.07f;

        // Rock field: rougher, lumpier ground.
        float rockMask = EllipseMask(x, z, RockFieldCentre, 6.5f, 11.5f, 3f);
        h += rockMask * (Fbm(x / 1.6f + 7f, z / 1.6f + 7f, 3) - 0.5f) * 0.45f;

        // Sandy basin: a shallow hollow with wind ripples.
        float sandMask = EllipseMask(x, z, BasinCentre, 6.5f, 11f, 4f);
        h += sandMask * (-0.55f + 0.07f * Mathf.Sin((x * 0.85f + z * 0.35f) * 2.4f + Fbm(x / 4f, z / 4f, 2) * 6f));

        foreach (Vector4 c in Craters)
            h += Crater(Vector2.Distance(new Vector2(x, z), new Vector2(c.x, c.y)), c.z, c.w, c.w * 0.45f);
        // Large crater to the north; its rim is the ridge the ramp climbs.
        h += Crater(Vector2.Distance(new Vector2(x, z), BigCraterCentre), 25f, 6f, 3.2f);

        // Hills rising beyond the play area, hiding the edge of the world.
        float edge = Mathf.Max(Mathf.Abs(x), Mathf.Max(-z, z - 40f));
        h += Smooth(40f, 64f, edge) * (12f + 10f * Fbm(x / 18f + 3f, z / 18f + 3f, 3));

        // Landing zone: flat, lightly textured ground.
        float land = 1f - Smooth(7f, 12f, Vector2.Distance(new Vector2(x, z), LandingZone));
        h = Mathf.Lerp(h, (Fbm(x / 3f, z / 3f, 2) - 0.5f) * 0.04f, land);

        // 10° ramp up the crater rim to the plateau (top at exactly PlateauHeight).
        float rampSide = 1f - Smooth(7f, 11f, Mathf.Abs(x));
        float rampEnds = Smooth(3f, 6.1f, z) * (1f - Smooth(26.5f, 28.5f, z));
        float ramp = PlateauHeight * Mathf.Clamp01((z - 6.1f) / 16.4f);
        h = Mathf.Lerp(h, ramp, rampSide * rampEnds);
        return h;
    }

    private static float Crater(float distance, float radius, float depth, float rim)
    {
        float bowl = distance < radius ? -depth * (1f - (distance / radius) * (distance / radius)) : 0f;
        float rimWidth = 0.28f * radius;
        return bowl + rim * Mathf.Exp(-Mathf.Pow((distance - radius) / rimWidth, 2f));
    }

    private static float EllipseMask(float x, float z, Vector2 centre, float rx, float rz, float feather)
    {
        float d = Mathf.Sqrt(Mathf.Pow((x - centre.x) / rx, 2f) + Mathf.Pow((z - centre.y) / rz, 2f));
        float scale = feather / Mathf.Min(rx, rz);
        return 1f - Smooth(1f, 1f + scale, d);
    }

    private static float Smooth(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    private static float Fbm(float x, float z, int octaves)
    {
        float sum = 0f, amplitude = 0.5f, frequency = 1f, norm = 0f;
        for (int i = 0; i < octaves; i++)
        {
            sum += amplitude * Mathf.PerlinNoise(x * frequency + 31.7f * i, z * frequency + 17.3f * i);
            norm += amplitude;
            amplitude *= 0.5f;
            frequency *= 2f;
        }
        return sum / norm;
    }

    // ---- Terrain -----------------------------------------------------------------------------

    private static Terrain CreateTerrain(TerrainLayer[] layers)
    {
        var data = new TerrainData { heightmapResolution = HeightmapResolution };
        data.size = TerrainSize;
        int res = data.heightmapResolution;
        var heights = new float[res, res];
        for (int zi = 0; zi < res; zi++)
        {
            float z = TerrainOrigin.z + zi / (float)(res - 1) * TerrainSize.z;
            for (int xi = 0; xi < res; xi++)
            {
                float x = TerrainOrigin.x + xi / (float)(res - 1) * TerrainSize.x;
                heights[zi, xi] = Mathf.Clamp01((Height(x, z) - TerrainOrigin.y) / TerrainSize.y);
            }
        }
        data.SetHeights(0, 0, heights);

        data.terrainLayers = layers;
        data.alphamapResolution = AlphamapResolution;
        PaintSurfaces(data);

        AssetDatabase.DeleteAsset(TerrainPath);
        AssetDatabase.CreateAsset(data, TerrainPath);

        GameObject go = Terrain.CreateTerrainGameObject(data);
        go.name = "Mars Terrain";
        go.transform.position = TerrainOrigin;
        Terrain terrain = go.GetComponent<Terrain>();
        terrain.heightmapPixelError = 3f;
        terrain.basemapDistance = 250f;
        terrain.drawInstanced = true;
        terrain.shadowCastingMode = ShadowCastingMode.TwoSided;
        Shader terrainShader = Shader.Find("Universal Render Pipeline/Terrain/Lit");
        if (terrainShader != null)
            terrain.materialTemplate = SaveMaterial(new Material(terrainShader) { name = "Mars_Terrain" });
        go.isStatic = true;
        return terrain;
    }

    /// <summary>Layers: 0 regolith, 1 sand, 2 bedrock, 3 gravel (RoverSurface relies on this order).</summary>
    private static void PaintSurfaces(TerrainData data)
    {
        int res = data.alphamapResolution;
        var maps = new float[res, res, 4];
        for (int zi = 0; zi < res; zi++)
        {
            float nz = (zi + 0.5f) / res;
            float z = TerrainOrigin.z + nz * TerrainSize.z;
            for (int xi = 0; xi < res; xi++)
            {
                float nx = (xi + 0.5f) / res;
                float x = TerrainOrigin.x + nx * TerrainSize.x;
                float slope = data.GetSteepness(nx, nz);
                float sandMask = EllipseMask(x, z, BasinCentre, 6.5f, 11f, 4f);
                float rockMask = EllipseMask(x, z, RockFieldCentre, 6.5f, 11.5f, 3f);
                float onRamp = (1f - Smooth(6f, 8f, Mathf.Abs(x))) * Smooth(4f, 6f, z) * (1f - Smooth(26f, 27.5f, z));
                float landing = 1f - Smooth(3.5f + 2f * Fbm(x / 2f, z / 2f, 2), 7f, Vector2.Distance(new Vector2(x, z), LandingZone));

                float regolith = 1f;
                float sand = sandMask * 2f + Smooth(0.56f, 0.72f, Fbm(x / 9f + 11f, z / 9f + 11f, 3)) * 0.9f;
                float bedrock = Smooth(16f, 30f, slope) * 3f
                              + rockMask * (0.4f + Smooth(0.45f, 0.62f, Fbm(x / 2.5f + 5f, z / 2.5f + 5f, 3)) * 1.4f)
                              + Smooth(0.62f, 0.75f, Fbm(x / 6f + 70f, z / 6f + 70f, 3)) * 0.8f;
                float gravel = Smooth(0.58f, 0.75f, Fbm(x / 5f + 40f, z / 5f + 40f, 2)) * 0.8f + landing * 2.2f;
                // The ramp is a compacted driving surface.
                sand *= 1f - onRamp * 0.85f;
                bedrock *= 1f - onRamp * 0.6f;

                // Sharpen the blend so patches have crisp edges, then normalise.
                float[] w = { regolith * regolith, sand * sand, bedrock * bedrock, gravel * gravel };
                float total = w[0] + w[1] + w[2] + w[3];
                for (int l = 0; l < 4; l++) maps[zi, xi, l] = w[l] / total;
            }
        }
        data.SetAlphamaps(0, 0, maps);
    }

    // ---- Procedural textures -----------------------------------------------------------------

    private enum Surface { Regolith, Sand, Bedrock, Gravel }

    private static TerrainLayer[] CreateTerrainLayers(out Texture2D rockAlbedo, out Texture2D rockNormal)
    {
        var layers = new TerrainLayer[4];
        float[] tile = { 4f, 5f, 6f, 3f };
        Texture2D bedrockAlbedo = null, bedrockNormal = null;
        for (int i = 0; i < 4; i++)
        {
            var surface = (Surface)i;
            GenerateSurface(surface, out Color[] albedo, out float[] height);
            Texture2D albedoTex = SaveTexture(surface + "_Albedo", albedo, false);
            Texture2D normalTex = SaveTexture(surface + "_Normal", HeightToNormal(height, surface == Surface.Sand ? 2f : 4f), true);
            if (surface == Surface.Bedrock) { bedrockAlbedo = albedoTex; bedrockNormal = normalTex; }

            string path = $"{MaterialFolder}/{surface}.terrainlayer";
            AssetDatabase.DeleteAsset(path);
            var layer = new TerrainLayer
            {
                diffuseTexture = albedoTex,
                normalMapTexture = normalTex,
                tileSize = new Vector2(tile[i], tile[i]),
                normalScale = 1f,
                smoothness = 0.08f,
                metallic = 0f
            };
            AssetDatabase.CreateAsset(layer, path);
            layers[i] = layer;
        }
        rockAlbedo = bedrockAlbedo;
        rockNormal = bedrockNormal;
        return layers;
    }

    private static void GenerateSurface(Surface surface, out Color[] albedo, out float[] height)
    {
        int n = TextureSize;
        albedo = new Color[n * n];
        height = new float[n * n];
        var random = new System.Random(1234 + (int)surface);
        Color dark, light;
        switch (surface)
        {
            case Surface.Sand: dark = new Color(0.6f, 0.35f, 0.2f); light = new Color(0.78f, 0.52f, 0.33f); break;
            case Surface.Bedrock: dark = new Color(0.3f, 0.19f, 0.14f); light = new Color(0.55f, 0.37f, 0.28f); break;
            case Surface.Gravel: dark = new Color(0.27f, 0.16f, 0.11f); light = new Color(0.5f, 0.3f, 0.2f); break;
            default: dark = new Color(0.43f, 0.23f, 0.14f); light = new Color(0.64f, 0.38f, 0.23f); break;
        }

        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float u = x / (float)n, v = y / (float)n;
            float broad = TileFbm(u, v, 4, 5, 3 + (int)surface);
            float fine = TileFbm(u, v, 32, 3, 9 + (int)surface);
            float value, h;
            switch (surface)
            {
                case Surface.Sand:
                    float ripple = 0.5f + 0.5f * Mathf.Sin((v * 14f + broad * 1.6f + u * 2f) * Mathf.PI * 2f);
                    h = ripple * 0.6f + fine * 0.4f;
                    value = broad * 0.6f + ripple * 0.25f + fine * 0.15f;
                    break;
                case Surface.Bedrock:
                    float bands = 0.5f + 0.5f * Mathf.Sin((v * 6f + broad * 1.8f) * Mathf.PI * 2f);
                    float crack = 1f - Mathf.Abs(TileFbm(u, v, 8, 3, 77) * 2f - 1f);
                    float cracks = Smooth(0.9f, 0.97f, crack);
                    h = broad * 0.5f + bands * 0.3f + fine * 0.2f - cracks * 0.6f;
                    value = broad * 0.5f + bands * 0.3f + fine * 0.2f - cracks * 0.45f;
                    break;
                default:
                    h = broad * 0.5f + fine * 0.5f;
                    value = broad * 0.65f + fine * 0.35f;
                    break;
            }
            int i = y * n + x;
            height[i] = h;
            Color c = Color.Lerp(dark, light, Mathf.Clamp01(value));
            c.a = 0.1f; // terrain uses albedo alpha as smoothness: keep the ground matte
            albedo[i] = c;
        }

        // Pebbles: small bumps with their own tone (many more on gravel).
        int pebbles = surface switch { Surface.Gravel => 1800, Surface.Regolith => 380, Surface.Bedrock => 150, _ => 60 };
        for (int p = 0; p < pebbles; p++)
        {
            int cx = random.Next(n), cy = random.Next(n);
            float r = surface == Surface.Gravel ? 2f + (float)random.NextDouble() * 4f : 1.2f + (float)random.NextDouble() * 2.5f;
            float tone = (float)random.NextDouble();
            Color pc = Color.Lerp(Color.Lerp(dark, light, 0.45f), light * 1.08f, tone); // lighter than the ground, so they read as stones, not pits
            int ri = Mathf.CeilToInt(r);
            for (int dy = -ri; dy <= ri; dy++)
            for (int dx = -ri; dx <= ri; dx++)
            {
                float d = Mathf.Sqrt(dx * dx + dy * dy) / r;
                if (d > 1f) continue;
                int i = ((cy + dy + n) % n) * n + (cx + dx + n) % n;
                float bump = Mathf.Sqrt(1f - d * d);
                height[i] = Mathf.Max(height[i], 0.55f + bump * 0.6f);
                Color shaded = pc * (0.8f + 0.25f * bump);
                shaded.a = 0.15f;
                albedo[i] = Color.Lerp(albedo[i], shaded, Smooth(1f, 0.6f, d));
            }
        }
    }

    private static Color[] HeightToNormal(float[] height, float strength)
    {
        int n = TextureSize;
        var normals = new Color[n * n];
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float l = height[y * n + (x - 1 + n) % n], r = height[y * n + (x + 1) % n];
            float d = height[((y - 1 + n) % n) * n + x], u = height[((y + 1) % n) * n + x];
            // Sign verified in renders: this orientation makes bumps read as raised stones, not pits.
            Vector3 normal = new Vector3((r - l) * strength, (u - d) * strength, 1f).normalized;
            normals[y * n + x] = new Color(normal.x * 0.5f + 0.5f, normal.y * 0.5f + 0.5f, normal.z * 0.5f + 0.5f, 1f);
        }
        return normals;
    }

    /// <summary>Tileable fractal value noise over u, v in [0, 1).</summary>
    private static float TileFbm(float u, float v, int basePeriod, int octaves, int seed)
    {
        float sum = 0f, amplitude = 0.5f, norm = 0f;
        int period = basePeriod;
        for (int o = 0; o < octaves; o++)
        {
            sum += amplitude * TileNoise(u * period, v * period, period, seed + o * 101);
            norm += amplitude;
            amplitude *= 0.5f;
            period *= 2;
        }
        return sum / norm;
    }

    private static float TileNoise(float x, float y, int period, int seed)
    {
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
        float fx = x - x0, fy = y - y0;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        float Corner(int cx, int cy) => Hash(((cx % period) + period) % period, ((cy % period) + period) % period, seed);
        float a = Corner(x0, y0), b = Corner(x0 + 1, y0), c = Corner(x0, y0 + 1), d = Corner(x0 + 1, y0 + 1);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
    }

    private static float Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 73856093 ^ y * 19349663 ^ seed * 83492791);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777215f;
        }
    }

    private static Texture2D SaveTexture(string name, Color[] pixels, bool normalMap)
    {
        string path = $"{TextureFolder}/{name}.png";
        var texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false, normalMap);
        texture.SetPixels(pixels);
        texture.Apply();
        File.WriteAllBytes(Path.GetFullPath(path), texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
        importer.sRGBTexture = !normalMap;
        importer.wrapMode = TextureWrapMode.Repeat;
        importer.anisoLevel = 8;
        importer.mipmapEnabled = true;
        importer.alphaSource = normalMap ? TextureImporterAlphaSource.None : TextureImporterAlphaSource.FromInput;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // ---- Rocks and props ---------------------------------------------------------------------

    private static void BuildPropMeshes(World world)
    {
        var meshes = new List<Mesh>();
        for (int i = 0; i < 10; i++)
        {
            var kit = new ProceduralMeshKit(1);
            kit.Rock(0, Matrix4x4.identity, 500 + i * 37, 0.38f);
            Mesh mesh = kit.ToMesh($"Boulder {i}");
            world.BoulderMeshes.Add(mesh);
            meshes.Add(mesh);
        }

        var sample = new ProceduralMeshKit(1);
        sample.Rock(0, Matrix4x4.Scale(new Vector3(0.34f, 0.26f, 0.3f)), 4242, 0.3f, -0.2f);
        world.SampleRockMesh = sample.ToMesh("Sample Rock");
        meshes.Add(world.SampleRockMesh);

        // Layered outcrop: three stacked, offset slabs.
        var outcrop = new ProceduralMeshKit(1);
        outcrop.Rock(0, Matrix4x4.TRS(new Vector3(0f, 0.25f, 0f), Quaternion.Euler(0f, 10f, 0f), new Vector3(2f, 0.6f, 1.5f)), 901, 0.25f);
        outcrop.Rock(0, Matrix4x4.TRS(new Vector3(0.15f, 0.62f, -0.1f), Quaternion.Euler(0f, 35f, 4f), new Vector3(1.5f, 0.45f, 1.1f)), 902, 0.25f);
        outcrop.Rock(0, Matrix4x4.TRS(new Vector3(-0.1f, 0.92f, 0.05f), Quaternion.Euler(0f, -20f, -3f), new Vector3(0.9f, 0.35f, 0.8f)), 903, 0.3f);
        world.OutcropMesh = outcrop.ToMesh("Science Outcrop");
        meshes.Add(world.OutcropMesh);

        // Survey flag: thin pole with an orange pennant (slot 0 pole, slot 1 flag).
        var flag = new ProceduralMeshKit(2);
        flag.Tube(0, Matrix4x4.identity, Vector3.zero, Vector3.up * 1.1f, 0.012f, 8);
        flag.Box(1, Matrix4x4.TRS(new Vector3(0.12f, 1.0f, 0f), Quaternion.identity, new Vector3(0.24f, 0.15f, 0.006f)));
        world.FlagMesh = flag.ToMesh("Survey Flag");
        meshes.Add(world.FlagMesh);

        // Base transmitter: tripod, mast, dish, and a beacon lamp (slots: metal, body, dark, light).
        var beacon = new ProceduralMeshKit(4);
        Matrix4x4 m = Matrix4x4.identity;
        for (int leg = 0; leg < 3; leg++)
        {
            Vector3 foot = Quaternion.Euler(0f, leg * 120f, 0f) * new Vector3(0f, 0f, 0.75f);
            beacon.Tube(0, m, foot, new Vector3(0f, 0.9f, 0f), 0.03f, 8);
            beacon.Cylinder(2, Matrix4x4.TRS(foot + Vector3.up * 0.02f, Quaternion.identity, new Vector3(0.16f, 0.04f, 0.16f)), 12);
        }
        beacon.Tube(0, m, new Vector3(0f, 0.85f, 0f), new Vector3(0f, 2.1f, 0f), 0.05f, 12);
        beacon.Box(1, Matrix4x4.TRS(new Vector3(0f, 1.1f, 0f), Quaternion.identity, new Vector3(0.42f, 0.32f, 0.3f)));
        beacon.Box(2, Matrix4x4.TRS(new Vector3(0f, 1.1f, 0.16f), Quaternion.identity, new Vector3(0.3f, 0.18f, 0.02f)));
        beacon.Cylinder(1, Matrix4x4.TRS(new Vector3(0.28f, 1.75f, 0f), Quaternion.Euler(0f, 0f, 60f), new Vector3(0.6f, 0.04f, 0.6f)), 20);
        beacon.Tube(0, m, new Vector3(0f, 1.7f, 0f), new Vector3(0.26f, 1.75f, 0f), 0.025f, 8);
        beacon.Cylinder(3, Matrix4x4.TRS(new Vector3(0f, 2.2f, 0f), Quaternion.identity, new Vector3(0.16f, 0.2f, 0.16f)), 14);
        world.BeaconMesh = beacon.ToMesh("Base Transmitter");
        meshes.Add(world.BeaconMesh);

        SaveMeshes(MeshesPath, meshes);
    }

    private static void ScatterRocks(World world)
    {
        var random = new System.Random(2024);
        Transform root = new GameObject("Rocks").transform;
        root.gameObject.isStatic = true;
        Transform boulders = new GameObject("Boulders").transform;
        boulders.SetParent(root, false);

        // Boulders in the rock field.
        for (int placed = 0, tries = 0; placed < 28 && tries < 600; tries++)
        {
            float x = RockFieldCentre.x + Range(random, -6.5f, 6.5f), z = RockFieldCentre.y + Range(random, -11f, 11f);
            if (EllipseMask(x, z, RockFieldCentre, 6.5f, 11.5f, 0.5f) < 0.5f || !IsClear(x, z, 1.2f)) continue;
            PlaceBoulder(world, boulders, random, x, z, Range(random, 0.45f, 1.4f), true);
            placed++;
        }
        // Scattered boulders across the plains.
        for (int placed = 0, tries = 0; placed < 45 && tries < 1500; tries++)
        {
            float x = Range(random, -38f, 38f), z = Range(random, -38f, 26f);
            if (!IsClear(x, z, 2f) || EllipseMask(x, z, BasinCentre, 6.5f, 11f, 2f) > 0.2f) continue;
            PlaceBoulder(world, boulders, random, x, z, Range(random, 0.35f, 1.2f), true);
            placed++;
        }
        // Large scenic rocks on the hills beyond the play area (no collision needed).
        for (int placed = 0, tries = 0; placed < 60 && tries < 1500; tries++)
        {
            float x = Range(random, -85f, 85f), z = Range(random, -75f, 95f);
            if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) < 46f) continue;
            PlaceBoulder(world, boulders, random, x, z, Range(random, 1.5f, 4.5f), false);
            placed++;
        }

        // Thousands of small rocks, merged into one mesh per 20 m cell (visual only).
        Transform pebbles = new GameObject("Small Rocks").transform;
        pebbles.SetParent(root, false);
        var cells = new Dictionary<Vector2Int, ProceduralMeshKit>();
        for (int i = 0; i < 2600; i++)
        {
            float x = Range(random, -60f, 60f), z = Range(random, -60f, 70f);
            float density = 0.35f + EllipseMask(x, z, RockFieldCentre, 6.5f, 11.5f, 4f) * 0.65f
                          - EllipseMask(x, z, BasinCentre, 6.5f, 11f, 3f) * 0.3f;
            if (random.NextDouble() > density) continue;
            if (Vector2.Distance(new Vector2(x, z), LandingZone) < 4.5f) continue;
            float size = Mathf.Lerp(0.05f, 0.32f, Mathf.Pow((float)random.NextDouble(), 2.2f));
            var cell = new Vector2Int(Mathf.FloorToInt(x / 20f), Mathf.FloorToInt(z / 20f));
            if (!cells.TryGetValue(cell, out ProceduralMeshKit kit)) cells[cell] = kit = new ProceduralMeshKit(2);
            Vector3 origin = new Vector3(cell.x * 20f, 0f, cell.y * 20f);
            Vector3 position = new Vector3(x, world.GroundY(new Vector2(x, z)) - size * 0.12f, z) - origin;
            Quaternion rotation = Quaternion.Euler(Range(random, -12f, 12f), Range(random, 0f, 360f), Range(random, -12f, 12f));
            kit.Rock(random.NextDouble() < 0.25 ? 1 : 0, Matrix4x4.TRS(position, rotation, Vector3.one * size),
                random.Next(), 0.4f, -0.25f, 1);
        }
        foreach (KeyValuePair<Vector2Int, ProceduralMeshKit> cell in cells)
        {
            GameObject chunk = cell.Value.ToGameObject($"Small Rocks {cell.Key.x},{cell.Key.y}", pebbles,
                new[] { world.RockMaterial, world.BasaltMaterial });
            chunk.transform.position = new Vector3(cell.Key.x * 20f, 0f, cell.Key.y * 20f);
            chunk.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            chunk.isStatic = true;
        }
    }

    private static void PlaceBoulder(World world, Transform parent, System.Random random, float x, float z, float size, bool collide)
    {
        Mesh mesh = world.BoulderMeshes[random.Next(world.BoulderMeshes.Count)];
        var go = new GameObject("Boulder");
        go.transform.SetParent(parent, false);
        float y = world.GroundY(new Vector2(x, z));
        Vector3 scale = new Vector3(size * Range(random, 0.85f, 1.3f), size * Range(random, 0.6f, 1f), size * Range(random, 0.85f, 1.3f));
        go.transform.position = new Vector3(x, y - scale.y * 0.12f, z);
        go.transform.rotation = Quaternion.Euler(Range(random, -8f, 8f), Range(random, 0f, 360f), Range(random, -8f, 8f));
        go.transform.localScale = scale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = random.NextDouble() < 0.3 ? world.BasaltMaterial : world.RockMaterial;
        go.isStatic = true;
        if (!collide || size < 0.3f) return;
        MeshCollider collider = go.AddComponent<MeshCollider>();
        collider.sharedMesh = mesh;
        collider.convex = true;
        RoverSurface surface = go.AddComponent<RoverSurface>();
        var data = new SerializedObject(surface);
        data.FindProperty("surfaceType").enumValueIndex = (int)RoverSurfaceType.Rock;
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>Keeps rocks off the landing zone, the ramp and plateau, the main route and mission sites.</summary>
    private static bool IsClear(float x, float z, float margin)
    {
        Vector2 p = new Vector2(x, z);
        if (Vector2.Distance(p, LandingZone) < 9f + margin) return false;
        if (Vector2.Distance(p, LandingBeacon) < 3f + margin) return false;
        if (Mathf.Abs(x) < 9f + margin && z > 2f && z < 29f) return false;
        if (Mathf.Abs(x) < 3.5f + margin && z > -12f && z < 4f) return false;
        foreach (Vector2 site in new[] { PlateauScanSite, RockFieldScanSite, BasinScanSite, SampleA, SampleB })
            if (Vector2.Distance(p, site) < 3.5f + margin) return false;
        return true;
    }

    private static float Range(System.Random random, float min, float max) => min + (float)random.NextDouble() * (max - min);

    private static void CreateBoundaries()
    {
        // The real edge is the rover's satellite coverage (CommsRangeMonitor warns, then returns
        // the rover). These invisible walls are only a failsafe, well beyond where the signal drops.
        Transform root = new GameObject("Comms Range Failsafe (invisible)").transform;
        float s = PlayAreaHalfSize + 9f;
        void Wall(string name, Vector3 centre, Vector3 size)
        {
            var wall = new GameObject(name);
            wall.transform.SetParent(root, false);
            wall.transform.position = centre;
            wall.AddComponent<BoxCollider>().size = size;
        }
        Wall("North", new Vector3(0f, 5f, s), new Vector3(2f * s, 30f, 1f));
        Wall("South", new Vector3(0f, 5f, -s), new Vector3(2f * s, 30f, 1f));
        Wall("East", new Vector3(s, 5f, 0f), new Vector3(1f, 30f, 2f * s));
        Wall("West", new Vector3(-s, 5f, 0f), new Vector3(1f, 30f, 2f * s));
    }

    // ---- Sky, light and atmosphere -----------------------------------------------------------

    private static void SetUpSkyAndLighting()
    {
        // Mars daytime sky: dusty butterscotch at the horizon, deepening to brown overhead.
        // A panoramic gradient gives exact control (Unity's procedural sky turns green when tinted).
        Shader skyShader = Shader.Find("Skybox/Panoramic");
        if (skyShader != null)
        {
            var sky = new Material(skyShader) { name = "Mars_Sky" };
            sky.SetTexture("_MainTex", CreateSkyGradient());
            sky.SetFloat("_Mapping", 1f);   // latitude-longitude layout
            sky.SetFloat("_ImageType", 0f); // full 360°
            sky.SetFloat("_Exposure", 1f);
            RenderSettings.skybox = SaveMaterial(sky);
        }

        // Dusty air: warm haze that swallows the distant hills, matched to the horizon colour.
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = 0.0085f;
        RenderSettings.fogColor = SkyHorizon;

        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.72f, 0.55f, 0.44f);
        RenderSettings.ambientEquatorColor = new Color(0.55f, 0.37f, 0.27f);
        RenderSettings.ambientGroundColor = new Color(0.27f, 0.16f, 0.11f);
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;

        var sunObject = new GameObject("Sun");
        Light sun = sunObject.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = new Color(1f, 0.9f, 0.78f);
        sun.intensity = 1.5f;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.88f;
        sunObject.transform.rotation = Quaternion.Euler(32f, -38f, 0f);
        RenderSettings.sun = sun;

        // Realtime reflections of the sky and ground for the rover's metal parts.
        var probeObject = new GameObject("Environment Reflection Probe");
        probeObject.transform.position = new Vector3(0f, 6f, 0f);
        ReflectionProbe probe = probeObject.AddComponent<ReflectionProbe>();
        probe.mode = ReflectionProbeMode.Realtime;
        probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
        probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
        probe.size = new Vector3(200f, 80f, 200f);
        probe.resolution = 128;
        probe.farClipPlane = 400f;
    }

    private static readonly Color SkyHorizon = new Color(0.8f, 0.6f, 0.44f);
    private static readonly Color SkyMid = new Color(0.68f, 0.49f, 0.37f);
    private static readonly Color SkyZenith = new Color(0.44f, 0.32f, 0.27f);
    private static readonly Color SkyGround = new Color(0.42f, 0.27f, 0.19f);

    /// <summary>Equirectangular sky texture that only varies with elevation, so its layout can't be misaligned.</summary>
    private static Texture2D CreateSkyGradient()
    {
        const int width = 64, height = 512;
        string path = $"{TextureFolder}/Mars_Sky.png";
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        var pixels = new Color[width * height];
        for (int y = 0; y < height; y++)
        {
            float elevation = (y / (height - 1f) - 0.5f) * 180f; // -90 (down) .. 90 (up)
            Color c;
            if (elevation < 0f) c = Color.Lerp(SkyHorizon, SkyGround, Smooth(0f, 6f, -elevation));
            else if (elevation < 25f) c = Color.Lerp(SkyHorizon, SkyMid, Smooth(0f, 25f, elevation));
            else c = Color.Lerp(SkyMid, SkyZenith, Smooth(25f, 90f, elevation));
            for (int x = 0; x < width; x++) pixels[y * width + x] = c;
        }
        texture.SetPixels(pixels);
        texture.Apply();
        File.WriteAllBytes(Path.GetFullPath(path), texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.wrapModeU = TextureWrapMode.Repeat;
        importer.wrapModeV = TextureWrapMode.Clamp;
        importer.mipmapEnabled = false;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static void CreatePostProcessing()
    {
        AssetDatabase.DeleteAsset(VolumePath);
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        AssetDatabase.CreateAsset(profile, VolumePath);

        Tonemapping tonemapping = profile.Add<Tonemapping>(true);
        tonemapping.mode.Override(TonemappingMode.ACES);
        ColorAdjustments colour = profile.Add<ColorAdjustments>(true);
        colour.postExposure.Override(0.35f);
        colour.contrast.Override(12f);
        colour.saturation.Override(-6f);
        colour.colorFilter.Override(new Color(1f, 0.95f, 0.9f));
        WhiteBalance whiteBalance = profile.Add<WhiteBalance>(true);
        whiteBalance.temperature.Override(8f);
        Bloom bloom = profile.Add<Bloom>(true);
        bloom.threshold.Override(1.1f);
        bloom.intensity.Override(0.25f);
        bloom.scatter.Override(0.6f);
        Vignette vignette = profile.Add<Vignette>(true);
        vignette.intensity.Override(0.22f);
        foreach (VolumeComponent component in profile.components)
        {
            component.name = component.GetType().Name;
            AssetDatabase.AddObjectToAsset(component, profile);
        }
        EditorUtility.SetDirty(profile);

        var volumeObject = new GameObject("Global Post Processing");
        Volume volume = volumeObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.sharedProfile = profile;
    }

    // ---- Asset helpers -------------------------------------------------------------------------

    public static Material LitMaterial(string name, Color color, float metallic, float smoothness,
        Texture2D albedo = null, Texture2D normal = null, float tiling = 1f)
    {
        Material material = RoverLook.MakeMaterial(name, color, metallic, smoothness);
        if (albedo != null)
        {
            material.SetTexture("_BaseMap", albedo);
            material.mainTexture = albedo;
            material.SetTextureScale("_BaseMap", Vector2.one * tiling);
        }
        if (normal != null)
        {
            material.SetTexture("_BumpMap", normal);
            material.SetTextureScale("_BumpMap", Vector2.one * tiling);
            material.EnableKeyword("_NORMALMAP");
        }
        return SaveMaterial(material);
    }

    public static Material SaveMaterial(Material material, string folder = MaterialFolder)
    {
        EnsureFolder(folder);
        string path = $"{folder}/{material.name}.mat";
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null)
        {
            existing.shader = material.shader;
            existing.CopyPropertiesFromMaterial(material);
            existing.shaderKeywords = material.shaderKeywords;
            existing.globalIlluminationFlags = material.globalIlluminationFlags;
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(material);
            return existing;
        }
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    /// <summary>Replaces <paramref name="path"/> with a container holding <paramref name="meshes"/>.</summary>
    public static void SaveMeshes(string path, IList<Mesh> meshes)
    {
        if (meshes.Count == 0) return;
        EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(meshes[0], path);
        for (int i = 1; i < meshes.Count; i++) AssetDatabase.AddObjectToAsset(meshes[i], path);
        AssetDatabase.ImportAsset(path);
    }

    public static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
