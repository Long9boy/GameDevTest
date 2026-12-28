using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ForestBuilder
{
    /// <summary>
    /// Procedurally sculpts a rugged 512x512m alpine woodland terrain with a detailed meandering river
    /// (varied widths, cut-banks vs gravelly point-bars, riverbed bathymetry, shoals, and mid-river rocky
    /// islands), paints a 6-layer HDRP height-blended splatmap, and exposes deterministic spatial queries.
    /// </summary>
    public static class ForestTerrainModule
    {
        // ---------------------------------------------------------------------
        // Terrain Configuration Constants (512x512m, 0.5m Heightmap/Splat Precision)
        // ---------------------------------------------------------------------

        public const float TerrainWidth = 512f;
        public const float TerrainLength = 512f;
        public const float TerrainMaxHeight = 110f;
        public const int HeightmapResolution = 1025;  // 0.5m per sample across 512m
        public const int AlphamapResolution = 1024;   // 0.5m per splat texel
        public const int BaseMapResolution = 1024;
        public const int DetailResolution = 1024;
        public const int DetailResolutionPerPatch = 16;

        public const float ClearingRadiusValue = 24f;
        public const float WaterHeightValue = 14.0f;
        public const float PathHalfWidthValue = 2.8f;
        public const float CreekHalfWidthValue = 8.5f;   // Average river half-width (~17m avg; local 6.4m..14.2m)
        public const float PondRadiusValue = 18.5f;      // Scenic ~37m widened river basin

        // 129 samples = 128 segments -> 16 chunks of 8 segments for fast exact AABB-pruned queries
        private const int PathSampleCount = 129;
        private const int CreekSampleCount = 129;
        private const int SegmentsPerChunk = 8;

        private static readonly Vector3 OriginValue = new Vector3(-TerrainWidth * 0.5f, 0f, -TerrainLength * 0.5f);
        private static readonly Vector3 SizeValue = new Vector3(TerrainWidth, TerrainMaxHeight, TerrainLength);

        private static readonly Vector2 ClearingCenterXZ = new Vector2(8f, 18f);
        private static readonly Vector2 CreekCrossingXZ = new Vector2(-8f, -54f);
        private static readonly Vector2 PondCenterXZ = new Vector2(46f, -34f);
        private static readonly Vector2 HeroIslandXZ = new Vector2(-64f, -56f);
        private static readonly Vector2 SecondaryIslandXZ = new Vector2(114f, -64f);

        private const float HeroIslandHalfLen = 11.5f;
        private const float HeroIslandHalfWid = 4.3f;
        private const float SecondaryIslandHalfLen = 8.0f;
        private const float SecondaryIslandHalfWid = 3.1f;

        // Verified Tier-1 HDRP ground texture paths (NatureManufacture Mountain Environment)
        private const string NmGroundTexRoot = "Assets/NatureManufacture Assets/Mountain Environment/Ground/Textures/";
        private const string NmRockTexRoot = "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Textures/";
        private const string NmFallbackTerrainMat = "Assets/NatureManufacture Assets/Mountain Environment/Terrain/M_HD_Demo_Mountain_Terrain_1.mat";

        // Winding 512m dirt forest trail control points (SW pass -> river crossing -> clearing -> NE ridge pass)
        private static readonly Vector2[] PathControlPoints =
        {
            new Vector2(-44f, -234f),
            new Vector2(-36f, -176f),
            new Vector2(-22f, -116f),
            new Vector2(-8f, -54f),    // River crossing (bridges cleanly across ~13m narrows)
            new Vector2(-2f, -16f),
            new Vector2(8f, 18f),      // Central sunlit clearing
            new Vector2(30f, 58f),
            new Vector2(58f, 112f),
            new Vector2(86f, 170f),
            new Vector2(116f, 234f)
        };

        // Winding 512m woodland river control points (W gorge -> Hero Island -> Crossing -> Scenic Basin -> Secondary Island -> E outlet)
        private static readonly Vector2[] CreekControlPoints =
        {
            new Vector2(-256f, -24f),
            new Vector2(-196f, -48f),
            new Vector2(-132f, -76f),  // Upstream bend & rapids reach
            new Vector2(-64f, -56f),   // Widened ~28m reach around Hero Rocky Gravel Island
            new Vector2(-8f, -54f),    // Exact trail crossing (~13m pinched narrows)
            new Vector2(46f, -34f),    // Scenic ~37m emerald river basin SE of clearing
            new Vector2(114f, -64f),   // Widened ~24m reach around Secondary Cobble Bar Island
            new Vector2(180f, -90f),   // Lower bend with rocky cut-bank & point-bar
            new Vector2(256f, -68f)
        };

        private struct HillFeature
        {
            public readonly Vector2 Center;
            public readonly float Radius;
            public readonly float Height;
            public readonly float Cragginess;

            public HillFeature(float x, float z, float radius, float height, float cragginess)
            {
                Center = new Vector2(x, z);
                Radius = radius;
                Height = height;
                Cragginess = cragginess;
            }
        }

        // 9 sculptural interior hills, forest ridges & rocky bluffs across the 512m valley
        private static readonly HillFeature[] InteriorHills =
        {
            new HillFeature(-124f, 96f, 74f, 38.0f, 0.55f),   // Grand NW alpine ridge backdrop
            new HillFeature(122f, 56f, 66f, 34.0f, 0.62f),    // East granite bluff overlooking basin & clearing
            new HillFeature(-132f, -150f, 68f, 32.0f, 0.45f), // SW timbered mountain framing trailhead
            new HillFeature(16f, 156f, 76f, 36.0f, 0.50f),    // North highland framing clearing vista
            new HillFeature(148f, -152f, 66f, 31.0f, 0.58f),  // SE crag ridge across lower river
            new HillFeature(-48f, 66f, 38f, 19.0f, 0.72f),    // Inner NW rocky bluff near clearing
            new HillFeature(86f, -12f, 34f, 18.5f, 0.78f),    // Basin overlook rocky bluff
            new HillFeature(-154f, 16f, 46f, 23.0f, 0.60f),   // West gorge bluff overlooking upper river
            new HillFeature(34f, -128f, 44f, 21.0f, 0.66f)    // South river bluff across crossing/basin
        };

        private struct PolylineChunk
        {
            public float MinX, MaxX, MinZ, MaxZ;
            public int StartSeg, EndSeg;
        }

        // ---------------------------------------------------------------------
        // Cached Deterministic State
        // ---------------------------------------------------------------------

        private static bool s_Initialized;
        private static int s_Seed = 133742;
        private static Vector2 s_NoiseOffsetA;
        private static Vector2 s_NoiseOffsetB;
        private static Vector2 s_NoiseOffsetC;
        private static Vector2 s_NoiseOffsetD;

        private static Vector2[] s_PathSamples;
        private static PolylineChunk[] s_PathChunks;
        private static float[] s_PathElevations;

        private static Vector2[] s_CreekSamples;
        private static PolylineChunk[] s_CreekChunks;
        private static Vector2[] s_CreekTangents;
        private static float[] s_CreekCurvatures;

        private static float s_CrossingPathT;
        private static float s_CrossingCreekT;
        private static float s_HeroIslandCreekT;
        private static float s_SecondaryIslandCreekT;
        private static Vector2 s_HeroIslandTangent;
        private static Vector2 s_SecondaryIslandTangent;

        // ---------------------------------------------------------------------
        // Public Read-Only Properties (Backward-Compatible + Round 2 River Landmarks)
        // ---------------------------------------------------------------------

        public static Terrain ActiveTerrain { get; private set; }
        public static TerrainData ActiveTerrainData { get; private set; }
        public static Bounds Bounds { get; private set; } = new Bounds(new Vector3(0f, TerrainMaxHeight * 0.5f, 0f), SizeValue);
        public static Vector3 TerrainOrigin => OriginValue;
        public static Vector3 TerrainSize => SizeValue;
        public static Vector3 ClearingCenter { get; private set; } = new Vector3(ClearingCenterXZ.x, 20.6f, ClearingCenterXZ.y);
        public static float ClearingRadius => ClearingRadiusValue;
        public static float WaterHeight => WaterHeightValue;
        public static float PathHalfWidth => PathHalfWidthValue;
        public static float CreekHalfWidth => CreekHalfWidthValue;
        public static Vector3 PondCenter { get; private set; } = new Vector3(PondCenterXZ.x, WaterHeightValue, PondCenterXZ.y);
        public static float PondRadius => PondRadiusValue;
        public static Vector3 CreekCrossingPoint { get; private set; } = new Vector3(CreekCrossingXZ.x, WaterHeightValue, CreekCrossingXZ.y);
        public static float CreekCrossingBankElevation { get; private set; } = 16.4f;
        public static Vector3 CreekCrossingDirection { get; private set; } = Vector3.forward;

        // Round 2 mid-river island landmarks
        public static Vector3 RiverIslandCenter { get; private set; } = new Vector3(HeroIslandXZ.x, 15.5f, HeroIslandXZ.y);
        public static float RiverIslandRadius => HeroIslandHalfLen;
        public static Vector3 SecondaryIslandCenter { get; private set; } = new Vector3(SecondaryIslandXZ.x, 14.9f, SecondaryIslandXZ.y);

        // ---------------------------------------------------------------------
        // Entry Point (Matches ForestSceneBuilder Contract)
        // ---------------------------------------------------------------------

        public static void BuildTerrain(ForestBuildContext ctx)
        {
            if (ctx == null)
                throw new ArgumentNullException(nameof(ctx));

            InitializeDeterministicState(ctx.Seed);

            string outputFolder = ctx.EnsureOutputFolder();
            string layersFolder = ctx.EnsureOutputFolder("Layers");

            // 1. Create / update 6 verified HDRP TerrainLayer assets
            TerrainLayer[] layers = CreateOrUpdateTerrainLayers(layersFolder, ctx);

            // 2. Create / update TerrainData asset
            string terrainDataPath = $"{outputFolder}/ForestTerrainData.asset";
            TerrainData terrainData = LoadOrCreateTerrainData(terrainDataPath);

            // Reset existing prototypes/instances for clean idempotent rebuilds
            terrainData.treeInstances = Array.Empty<TreeInstance>();
            terrainData.treePrototypes = Array.Empty<TreePrototype>();
            terrainData.detailPrototypes = Array.Empty<DetailPrototype>();

            // Set heightmapResolution BEFORE size so TerrainData scales predictably
            terrainData.heightmapResolution = HeightmapResolution;
            terrainData.size = SizeValue;
            terrainData.alphamapResolution = AlphamapResolution;
            terrainData.baseMapResolution = BaseMapResolution;
            terrainData.SetDetailResolution(DetailResolution, DetailResolutionPerPatch);
            terrainData.terrainLayers = layers;

            // 3. Sculpt 1025x1025 rugged heightmap with detailed river bathymetry & islands
            float minHeight;
            float maxHeight;
            float[,] heights = GenerateHeightmap(out minHeight, out maxHeight);
            terrainData.SetHeights(0, 0, heights);

            // 4. Paint 1024x1024 6-layer HDRP splatmap
            float[,,] alphamaps = GenerateSplatmap(terrainData, layers.Length);
            terrainData.SetAlphamaps(0, 0, alphamaps);

            EditorUtility.SetDirty(terrainData);

            // 5. Create / update HDRP TerrainLit height-blended material
            string materialPath = $"{outputFolder}/ForestTerrainMaterial.mat";
            Material terrainMaterial = CreateOrUpdateTerrainMaterial(materialPath);

            // 6. Instantiate Terrain & TerrainCollider GameObject under ctx.TerrainRoot
            GameObject terrainGo = new GameObject("ForestTerrain");
            if (ctx.TerrainRoot != null)
                terrainGo.transform.SetParent(ctx.TerrainRoot, false);

            terrainGo.transform.position = OriginValue;
            terrainGo.isStatic = true;

            Terrain terrain = terrainGo.AddComponent<Terrain>();
            terrain.terrainData = terrainData;
            terrain.materialTemplate = terrainMaterial;
            terrain.drawInstanced = true;
            terrain.heightmapPixelError = 2.5f;
            terrain.basemapDistance = 750f;
            terrain.detailObjectDistance = 150f;
            terrain.detailObjectDensity = 1f;
            terrain.treeDistance = 600f;
            terrain.treeBillboardDistance = 180f;
            terrain.shadowCastingMode = ShadowCastingMode.On;
            terrain.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            terrain.Flush();

            TerrainCollider terrainCollider = terrainGo.AddComponent<TerrainCollider>();
            terrainCollider.terrainData = terrainData;

            AssetDatabase.SaveAssets();

            // 7. Cache live references & exact key landmark positions
            ActiveTerrain = terrain;
            ActiveTerrainData = terrainData;
            Bounds = new Bounds(OriginValue + SizeValue * 0.5f, SizeValue);

            ClearingCenter = new Vector3(ClearingCenterXZ.x, GetHeight(ClearingCenterXZ.x, ClearingCenterXZ.y), ClearingCenterXZ.y);
            PondCenter = new Vector3(PondCenterXZ.x, WaterHeightValue, PondCenterXZ.y);
            CreekCrossingPoint = new Vector3(CreekCrossingXZ.x, WaterHeightValue, CreekCrossingXZ.y);
            CreekCrossingDirection = GetPathTangent(s_CrossingPathT);
            RiverIslandCenter = new Vector3(HeroIslandXZ.x, GetHeight(HeroIslandXZ.x, HeroIslandXZ.y), HeroIslandXZ.y);
            SecondaryIslandCenter = new Vector3(SecondaryIslandXZ.x, GetHeight(SecondaryIslandXZ.x, SecondaryIslandXZ.y), SecondaryIslandXZ.y);

            // Compute smooth bank elevation on both graded trail approaches across the ~13m river narrows
            Vector2 dir2D = new Vector2(CreekCrossingDirection.x, CreekCrossingDirection.z).normalized;
            Vector2 southApproach = CreekCrossingXZ - dir2D * 11.5f;
            Vector2 northApproach = CreekCrossingXZ + dir2D * 11.5f;
            CreekCrossingBankElevation = 0.5f * (GetHeight(southApproach.x, southApproach.y) + GetHeight(northApproach.x, northApproach.y));

            // 8. Populate ForestBuildContext contract fields
            ctx.Terrain = terrain;
            ctx.TerrainData = terrainData;
            ctx.TerrainBounds = Bounds;
            ctx.ClearingCenter = ClearingCenter;
            ctx.ClearingRadius = ClearingRadiusValue;
            ctx.WaterHeight = WaterHeightValue;

            float pondBedY = GetHeight(PondCenterXZ.x, PondCenterXZ.y);
            float crossingBedY = GetHeight(CreekCrossingXZ.x, CreekCrossingXZ.y);
            ctx.BuildLog.Add(
                $"[Terrain] Built 512x512m rugged HDRP terrain ({HeightmapResolution} HM, {AlphamapResolution} AM, {layers.Length} layers, seed={ctx.Seed}). " +
                $"Height: {minHeight:F2}m..{maxHeight:F2}m | Clearing: {ClearingCenter} (r={ClearingRadiusValue:F1}m) | " +
                $"WaterY: {WaterHeightValue:F2}m | CrossingBed: {crossingBedY:F2}m (bank {CreekCrossingBankElevation:F2}m) | " +
                $"BasinBed: {pondBedY:F2}m | HeroIsland: {RiverIslandCenter} | SecondaryIsland: {SecondaryIslandCenter}.");
        }

        // ---------------------------------------------------------------------
        // Public Deterministic Surface & Grounding Queries
        // ---------------------------------------------------------------------

        public static bool IsInsideBounds(float x, float z, float margin = 0f)
        {
            return x >= OriginValue.x + margin &&
                   x <= OriginValue.x + SizeValue.x - margin &&
                   z >= OriginValue.z + margin &&
                   z <= OriginValue.z + SizeValue.z - margin;
        }

        /// <summary>
        /// Exact world-space terrain surface height (meters) at world (x, z).
        /// Uses built TerrainData interpolation when available, matching the rendered mesh.
        /// </summary>
        public static float GetHeight(float x, float z)
        {
            if (ActiveTerrainData != null)
            {
                float u = Mathf.Clamp01((x - OriginValue.x) / SizeValue.x);
                float v = Mathf.Clamp01((z - OriginValue.z) / SizeValue.z);
                return OriginValue.y + ActiveTerrainData.GetInterpolatedHeight(u, v);
            }

            EnsureInitialized();
            return EvaluateFinalHeight(x, z);
        }

        /// <summary>
        /// Returns a world-space point snapped onto the terrain surface plus an optional vertical offset.
        /// </summary>
        public static Vector3 GetPoint(float x, float z, float yOffset = 0f)
        {
            return new Vector3(x, GetHeight(x, z) + yOffset, z);
        }

        /// <summary>
        /// Exact world-space normalized surface normal at world (x, z).
        /// </summary>
        public static Vector3 GetNormal(float x, float z)
        {
            if (ActiveTerrainData != null)
            {
                float u = Mathf.Clamp01((x - OriginValue.x) / SizeValue.x);
                float v = Mathf.Clamp01((z - OriginValue.z) / SizeValue.z);
                return ActiveTerrainData.GetInterpolatedNormal(u, v);
            }

            const float eps = 0.5f;
            float hL = GetHeight(x - eps, z);
            float hR = GetHeight(x + eps, z);
            float hD = GetHeight(x, z - eps);
            float hU = GetHeight(x, z + eps);
            return new Vector3(hL - hR, 2f * eps, hD - hU).normalized;
        }

        /// <summary>
        /// Exact terrain slope angle in degrees [0..90] at world (x, z).
        /// </summary>
        public static float GetSteepness(float x, float z)
        {
            if (ActiveTerrainData != null)
            {
                float u = Mathf.Clamp01((x - OriginValue.x) / SizeValue.x);
                float v = Mathf.Clamp01((z - OriginValue.z) / SizeValue.z);
                return ActiveTerrainData.GetSteepness(u, v);
            }

            return Vector3.Angle(Vector3.up, GetNormal(x, z));
        }

        /// <summary>
        /// Computes grounded placement with automatic slope-aware downward sink so trunks, stumps,
        /// logs, and boulders embed cleanly into rugged slopes without floating edges.
        /// </summary>
        public static bool TryGetGroundedPlacement(
            float x,
            float z,
            float baseSink,
            float slopeSinkFactor,
            out Vector3 position,
            out Vector3 normal,
            out float steepness)
        {
            if (!IsInsideBounds(x, z, 0.5f))
            {
                position = Vector3.zero;
                normal = Vector3.up;
                steepness = 90f;
                return false;
            }

            float h = GetHeight(x, z);
            normal = GetNormal(x, z);
            steepness = GetSteepness(x, z);

            float clampedSlope = Mathf.Min(steepness, 65f);
            float slopeSink = Mathf.Tan(clampedSlope * Mathf.Deg2Rad) * Mathf.Max(0f, slopeSinkFactor);
            position = new Vector3(x, h - Mathf.Max(0f, baseSink) - slopeSink, z);
            return true;
        }

        // ---------------------------------------------------------------------
        // Path, Clearing, River, Shoal, Island & Bluff Queries
        // ---------------------------------------------------------------------

        public static float DistanceToPath(float x, float z)
        {
            EnsureInitialized();
            float unusedT;
            Vector2 unusedClosest;
            return ComputePolylineDistanceFast(s_PathSamples, s_PathChunks, new Vector2(x, z), out unusedT, out unusedClosest);
        }

        public static bool IsOnPath(float x, float z, float extraPadding = 0f)
        {
            return DistanceToPath(x, z) <= PathHalfWidthValue + extraPadding;
        }

        public static Vector3 GetPathPoint(float t)
        {
            EnsureInitialized();
            Vector2 p = SamplePolylineXZ(s_PathSamples, t);
            return new Vector3(p.x, GetHeight(p.x, p.y), p.y);
        }

        public static Vector3 GetPathTangent(float t)
        {
            EnsureInitialized();
            Vector2 dir = SamplePolylineTangentXZ(s_PathSamples, t);
            return new Vector3(dir.x, 0f, dir.y).normalized;
        }

        public static float DistanceToClearingCenter(float x, float z)
        {
            return Vector2.Distance(new Vector2(x, z), ClearingCenterXZ);
        }

        public static bool IsInClearing(float x, float z, float extraMargin = 0f)
        {
            return DistanceToClearingCenter(x, z) <= ClearingRadiusValue + extraMargin;
        }

        public static float DistanceToCreek(float x, float z)
        {
            EnsureInitialized();
            float unusedT;
            Vector2 unusedClosest;
            return ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, new Vector2(x, z), out unusedT, out unusedClosest);
        }

        public static float GetWaterDepth(float x, float z)
        {
            return Mathf.Max(0f, WaterHeightValue - GetHeight(x, z));
        }

        public static bool IsUnderwater(float x, float z, float verticalBuffer = 0f)
        {
            return GetHeight(x, z) <= WaterHeightValue + verticalBuffer;
        }

        /// <summary>
        /// Local river water half-width (meters) at normalized river parameter t in [0, 1].
        /// Ranges organically from ~6.4m at bridge narrows to ~14.2m around the Hero River Island.
        /// </summary>
        public static float GetRiverHalfWidthAt(float t)
        {
            EnsureInitialized();
            return EvaluateRiverWaterHalfWidth(Mathf.Clamp01(t));
        }

        /// <summary>
        /// True when world (x, z) falls inside the river channel or widened forest river basin (+ extraMargin).
        /// Uses local river half-width so wide island reaches and shoals are accurately covered.
        /// </summary>
        public static bool IsInCreek(float x, float z, float extraMargin = 0f)
        {
            EnsureInitialized();
            if (IsUnderwater(x, z, 0.15f))
                return true;

            Vector2 pos = new Vector2(x, z);
            float riverT;
            Vector2 unusedClosest;
            float distRiver = ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, pos, out riverT, out unusedClosest);
            float localHalfW = EvaluateRiverWaterHalfWidth(riverT);
            if (distRiver <= localHalfW + extraMargin)
                return true;

            float distPond = Vector2.Distance(pos, PondCenterXZ);
            return distPond <= PondRadiusValue + extraMargin;
        }

        public static Vector3 GetCreekPoint(float t)
        {
            EnsureInitialized();
            Vector2 p = SamplePolylineXZ(s_CreekSamples, t);
            return new Vector3(p.x, GetHeight(p.x, p.y), p.y);
        }

        public static Vector3 GetCreekTangent(float t)
        {
            EnsureInitialized();
            Vector2 dir = SamplePolylineTangentXZ(s_CreekSamples, t);
            return new Vector3(dir.x, 0f, dir.y).normalized;
        }

        /// <summary>
        /// True when world (x, z) lies on the emergent dry/gravel crown of either mid-river rocky island.
        /// Use this to place island boulders, driftwood, saplings, and riparian shrubs.
        /// </summary>
        public static bool IsOnRiverIsland(float x, float z, float extraMargin = 0f)
        {
            EnsureInitialized();
            Vector2 pos = new Vector2(x, z);
            float h = GetHeight(x, z);
            if (h <= WaterHeightValue + 0.12f)
                return false;

            float dHero = EvaluateIslandEllipticalDist(pos, HeroIslandXZ, s_HeroIslandTangent, HeroIslandHalfLen + extraMargin, HeroIslandHalfWid + extraMargin);
            if (dHero <= 1.05f)
                return true;

            float dSec = EvaluateIslandEllipticalDist(pos, SecondaryIslandXZ, s_SecondaryIslandTangent, SecondaryIslandHalfLen + extraMargin, SecondaryIslandHalfWid + extraMargin);
            return dSec <= 1.05f;
        }

        /// <summary>
        /// True when world (x, z) sits in a shallow crystal-clear pebble shoal or shoreline margin
        /// (depth 0..1.15m underwater, up to +0.25m wet gravel edge) inside the river/basin footprint.
        /// Ideal for submerged cobbles, rapids boulders, and snagged driftwood logs.
        /// </summary>
        public static bool IsInRiverShoal(float x, float z)
        {
            EnsureInitialized();
            float h = GetHeight(x, z);
            if (h < WaterHeightValue - 1.15f || h > WaterHeightValue + 0.25f)
                return false;

            Vector2 pos = new Vector2(x, z);
            float riverT;
            Vector2 unusedClosest;
            float distRiver = ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, pos, out riverT, out unusedClosest);
            if (distRiver <= EvaluateRiverWaterHalfWidth(riverT) + 5.5f)
                return true;

            return Vector2.Distance(pos, PondCenterXZ) <= PondRadiusValue + 5.5f;
        }

        /// <summary>
        /// Returns [0..1] riparian riverbank proximity factor (0 underwater or far inland;
        /// peaks strongly along dry riverbanks, pond shores, and emergent river island rims).
        /// </summary>
        public static float GetRiverBankFactor(float x, float z)
        {
            EnsureInitialized();
            float h = GetHeight(x, z);
            if (h <= WaterHeightValue + 0.05f)
                return 0f;

            Vector2 pos = new Vector2(x, z);
            float riverT;
            Vector2 unusedClosest;
            float distRiver = ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, pos, out riverT, out unusedClosest);
            float localHalfW = EvaluateRiverWaterHalfWidth(riverT);

            float fromRiverEdge = Mathf.Max(0f, distRiver - localHalfW);
            float riverBand = 1f - SmoothStep(0.5f, 13.5f, fromRiverEdge);

            float fromPondEdge = Mathf.Max(0f, Vector2.Distance(pos, PondCenterXZ) - PondRadiusValue);
            float pondBand = 1f - SmoothStep(0.5f, 14.5f, fromPondEdge);

            float heightFade = 1f - SmoothStep(WaterHeightValue + 0.4f, WaterHeightValue + 6.5f, h);
            float islandBoost = IsOnRiverIsland(x, z, 0.5f) ? 0.95f : 0f;

            return Mathf.Clamp01(Mathf.Max(Mathf.Max(riverBand, pondBand) * heightFade, islandBoost));
        }

        /// <summary>
        /// Returns [-1..+1] signed river bend asymmetry along the river corridor:
        /// +1 = outer steeper rocky cut-bank; -1 = inner gentle gravelly point-bar; 0 = straight / far away.
        /// </summary>
        public static float GetRiverCutBankFactor(float x, float z)
        {
            EnsureInitialized();
            Vector2 pos = new Vector2(x, z);
            float riverT;
            Vector2 closest;
            float distRiver = ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, pos, out riverT, out closest);
            float localHalfW = EvaluateRiverWaterHalfWidth(riverT);

            if (distRiver > localHalfW + 24f)
                return 0f;

            float bendOuter = EvaluateSignedBendOuter(pos, closest, riverT);
            float crossingDamp = SmoothStep(10f, 26f, Vector2.Distance(pos, CreekCrossingXZ));
            float distFade = 1f - SmoothStep(localHalfW + 10f, localHalfW + 24f, distRiver);
            return Mathf.Clamp(bendOuter * crossingDamp * distFade, -1f, 1f);
        }

        /// <summary>
        /// Returns [0..1] whitewater rapids / riffle intensity around narrowed rocky reaches and island
        /// split-flow channels. Ideal for rapids boulders, spray/mist VFX, and river audio emitters.
        /// </summary>
        public static float GetRiverRapidsFactor(float x, float z)
        {
            EnsureInitialized();
            Vector2 pos = new Vector2(x, z);
            float riverT;
            Vector2 unusedClosest;
            float distRiver = ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, pos, out riverT, out unusedClosest);
            float localHalfW = EvaluateRiverWaterHalfWidth(riverT);

            if (distRiver > localHalfW + 4f)
                return 0f;

            float inChannel = 1f - SmoothStep(localHalfW * 0.7f, localHalfW + 3.5f, distRiver);

            // Rapids zones: upstream bend (-124, -72), Hero Island split head/tail (-76..-50, -56),
            // post-basin riffle (84, -50), and Secondary Island riffle (114, -64)
            float r1 = 1f - SmoothStep(10f, 30f, Vector2.Distance(pos, new Vector2(-124f, -72f)));
            float r2 = 1f - SmoothStep(12f, 28f, Vector2.Distance(pos, HeroIslandXZ));
            float r3 = 1f - SmoothStep(8f, 22f, Vector2.Distance(pos, new Vector2(84f, -50f)));
            float r4 = 1f - SmoothStep(8f, 24f, Vector2.Distance(pos, SecondaryIslandXZ));

            float zone = Mathf.Max(Mathf.Max(r1, r2), Mathf.Max(r3, r4));
            float shallowBoost = IsInRiverShoal(x, z) ? 1.0f : 0.72f;
            return Mathf.Clamp01(inChannel * zone * shallowBoost);
        }

        /// <summary>
        /// Returns [0..1] rugged rocky bluff & crag outcrop suitability mask (0 on trail, water, and
        /// central clearing; high on steep hillsides, rocky knolls, high ridges, and outer river cut-banks).
        /// </summary>
        public static float GetRockyBluffMask(float x, float z)
        {
            EnsureInitialized();
            if (!IsInsideBounds(x, z, 3f))
                return 0f;

            if (IsOnPath(x, z, 3.0f) || IsUnderwater(x, z, 0.35f) || IsInClearing(x, z, -3f))
                return 0f;

            float steepness = GetSteepness(x, z);
            float h = GetHeight(x, z);
            float slopeScore = SmoothStep(18f, 34f, steepness);
            float highScore = SmoothStep(34f, 62f, h) * SmoothStep(12f, 24f, steepness);
            float cutBankScore = Mathf.Max(0f, GetRiverCutBankFactor(x, z)) * SmoothStep(15f, 28f, steepness);
            float noise = Fbm(x * 0.045f + s_NoiseOffsetD.x, z * 0.045f + s_NoiseOffsetD.y, 2, 2.0f, 0.5f);

            return Mathf.Clamp01(Mathf.Max(Mathf.Max(slopeScore, highScore), cutBankScore) * (0.65f + 0.55f * noise));
        }

        /// <summary>
        /// Deterministic [0..1] woodland canopy density mask. Returns 0 on the trail, inside the clearing,
        /// in the river/basin, and on sheer cliff faces; ramps organically across groves, hills, and rim.
        /// </summary>
        public static float GetForestDensityMask(float x, float z)
        {
            EnsureInitialized();
            if (!IsInsideBounds(x, z, 2f))
                return 0f;

            float distPath = DistanceToPath(x, z);
            if (distPath < PathHalfWidthValue + 1.6f)
                return 0f;

            if (IsInCreek(x, z, 1.8f))
                return 0f;

            float steepness = GetSteepness(x, z);
            if (steepness > 38f)
                return 0f;

            Vector2 pos = new Vector2(x, z);
            float riverT;
            Vector2 unusedClosest;
            float distRiver = ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, pos, out riverT, out unusedClosest);
            float localRiverHalfW = EvaluateRiverWaterHalfWidth(riverT);

            float distClearing = DistanceToClearingCenter(x, z);
            float clearingMask = SmoothStep(ClearingRadiusValue - 1.5f, ClearingRadiusValue + 10.0f, distClearing);
            float pathMask = SmoothStep(PathHalfWidthValue + 1.6f, PathHalfWidthValue + 5.5f, distPath);
            float creekMask = SmoothStep(localRiverHalfW + 1.8f, localRiverHalfW + 7.5f, distRiver);
            float pondMask = SmoothStep(PondRadiusValue + 1.8f, PondRadiusValue + 8.0f, Vector2.Distance(pos, PondCenterXZ));
            float slopeMask = 1f - SmoothStep(26f, 38f, steepness);

            // Organic grove clustering + strong dense backdrop curtain across outer perimeter ridges
            float groveNoise = Fbm(x * 0.022f + s_NoiseOffsetC.x, z * 0.022f + s_NoiseOffsetC.y, 3, 2.0f, 0.5f);
            float edgeRatio = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) / (TerrainWidth * 0.5f);
            float rimBoost = SmoothStep(0.55f, 0.90f, edgeRatio) * 0.40f;

            float density = Mathf.Clamp01(0.48f + groveNoise * 0.52f + rimBoost);
            return density * clearingMask * pathMask * creekMask * pondMask * slopeMask;
        }

        // ---------------------------------------------------------------------
        // Deterministic Initialization, Spline Caching & AABB Chunk Pruning
        // ---------------------------------------------------------------------

        private static void EnsureInitialized()
        {
            if (!s_Initialized)
                InitializeDeterministicState(s_Seed);
        }

        private static void InitializeDeterministicState(int seed)
        {
            s_Seed = seed;
            var rng = new System.Random(seed);
            s_NoiseOffsetA = new Vector2((float)(rng.NextDouble() * 4000.0 + 137.0), (float)(rng.NextDouble() * 4000.0 + 293.0));
            s_NoiseOffsetB = new Vector2((float)(rng.NextDouble() * 4000.0 + 811.0), (float)(rng.NextDouble() * 4000.0 + 619.0));
            s_NoiseOffsetC = new Vector2((float)(rng.NextDouble() * 4000.0 + 1453.0), (float)(rng.NextDouble() * 4000.0 + 997.0));
            s_NoiseOffsetD = new Vector2((float)(rng.NextDouble() * 4000.0 + 2207.0), (float)(rng.NextDouble() * 4000.0 + 1789.0));

            s_PathSamples = BuildCatmullRomPolyline(PathControlPoints, PathSampleCount);
            s_PathChunks = BuildPolylineChunks(s_PathSamples);

            s_CreekSamples = BuildCatmullRomPolyline(CreekControlPoints, CreekSampleCount);
            s_CreekChunks = BuildPolylineChunks(s_CreekSamples);
            BuildCreekTangentsAndCurvatures();

            // Locate normalized parameters along path & river for crossing and mid-river islands
            Vector2 unusedClosest;
            ComputePolylineDistanceFast(s_PathSamples, s_PathChunks, CreekCrossingXZ, out s_CrossingPathT, out unusedClosest);
            ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, CreekCrossingXZ, out s_CrossingCreekT, out unusedClosest);
            ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, HeroIslandXZ, out s_HeroIslandCreekT, out unusedClosest);
            ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, SecondaryIslandXZ, out s_SecondaryIslandCreekT, out unusedClosest);

            s_HeroIslandTangent = SamplePolylineTangentXZ(s_CreekSamples, s_HeroIslandCreekT);
            s_SecondaryIslandTangent = SamplePolylineTangentXZ(s_CreekSamples, s_SecondaryIslandCreekT);

            // Precompute smoothly graded path centerline elevations from dry-land relief
            s_PathElevations = new float[PathSampleCount];
            for (int i = 0; i < PathSampleCount; i++)
            {
                Vector2 p = s_PathSamples[i];
                float creekT;
                Vector2 closestCreek;
                float distCreek = ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, p, out creekT, out closestCreek);
                float bendOuter = EvaluateSignedBendOuter(p, closestCreek, creekT);
                s_PathElevations[i] = EvaluateDryHeight(p.x, p.y, 0f, distCreek, creekT, bendOuter);
            }

            // 8-pass box smoothing keeps the 512m trail naturally rolling yet comfortably walkable
            float[] scratch = new float[PathSampleCount];
            for (int pass = 0; pass < 8; pass++)
            {
                for (int i = 0; i < PathSampleCount; i++)
                {
                    int i0 = Mathf.Max(0, i - 2);
                    int i1 = Mathf.Max(0, i - 1);
                    int i2 = i;
                    int i3 = Mathf.Min(PathSampleCount - 1, i + 1);
                    int i4 = Mathf.Min(PathSampleCount - 1, i + 2);
                    scratch[i] = (s_PathElevations[i0] + 2f * s_PathElevations[i1] + 3f * s_PathElevations[i2] +
                                  2f * s_PathElevations[i3] + s_PathElevations[i4]) / 9f;
                }
                Array.Copy(scratch, s_PathElevations, PathSampleCount);
            }

            s_Initialized = true;
        }

        private static void BuildCreekTangentsAndCurvatures()
        {
            int n = s_CreekSamples.Length;
            s_CreekTangents = new Vector2[n];
            s_CreekCurvatures = new float[n];

            for (int i = 0; i < n; i++)
            {
                Vector2 a = s_CreekSamples[Mathf.Max(0, i - 1)];
                Vector2 b = s_CreekSamples[Mathf.Min(n - 1, i + 1)];
                Vector2 d = b - a;
                s_CreekTangents[i] = d.sqrMagnitude > 1e-6f ? d.normalized : Vector2.right;
            }

            // Signed 2D curvature: positive when river curves CCW (left), so right-hand bank is outer cut-bank
            float[] rawK = new float[n];
            for (int i = 0; i < n; i++)
            {
                int iPrev = Mathf.Max(0, i - 3);
                int iNext = Mathf.Min(n - 1, i + 3);
                Vector2 tPrev = s_CreekTangents[iPrev];
                Vector2 tNext = s_CreekTangents[iNext];
                float cross = tPrev.x * tNext.y - tPrev.y * tNext.x;
                rawK[i] = Mathf.Clamp(cross * 2.6f, -1f, 1f);
            }

            // Smooth curvature along river bends for clean geomorphological cut-bank/point-bar transitions
            for (int pass = 0; pass < 4; pass++)
            {
                for (int i = 0; i < n; i++)
                {
                    int i0 = Mathf.Max(0, i - 2);
                    int i1 = Mathf.Max(0, i - 1);
                    int i2 = i;
                    int i3 = Mathf.Min(n - 1, i + 1);
                    int i4 = Mathf.Min(n - 1, i + 2);
                    s_CreekCurvatures[i] = (rawK[i0] + 2f * rawK[i1] + 3f * rawK[i2] + 2f * rawK[i3] + rawK[i4]) / 9f;
                }
                Array.Copy(s_CreekCurvatures, rawK, n);
            }
        }

        private static Vector2[] BuildCatmullRomPolyline(Vector2[] controlPoints, int sampleCount)
        {
            Vector2[] samples = new Vector2[sampleCount];
            int segmentCount = controlPoints.Length - 1;

            for (int i = 0; i < sampleCount; i++)
            {
                float u = (float)i / (sampleCount - 1);
                float scaled = u * segmentCount;
                int seg = Mathf.Clamp(Mathf.FloorToInt(scaled), 0, segmentCount - 1);
                float localT = scaled - seg;

                Vector2 p0 = controlPoints[Mathf.Max(0, seg - 1)];
                Vector2 p1 = controlPoints[seg];
                Vector2 p2 = controlPoints[seg + 1];
                Vector2 p3 = controlPoints[Mathf.Min(segmentCount, seg + 2)];

                samples[i] = EvalCatmullRom(p0, p1, p2, p3, localT);
            }

            return samples;
        }

        private static PolylineChunk[] BuildPolylineChunks(Vector2[] polyline)
        {
            int segCount = polyline.Length - 1;
            int chunkCount = (segCount + SegmentsPerChunk - 1) / SegmentsPerChunk;
            PolylineChunk[] chunks = new PolylineChunk[chunkCount];

            for (int c = 0; c < chunkCount; c++)
            {
                int start = c * SegmentsPerChunk;
                int end = Mathf.Min(segCount, start + SegmentsPerChunk);
                float minX = float.MaxValue, maxX = float.MinValue;
                float minZ = float.MaxValue, maxZ = float.MinValue;

                for (int i = start; i <= end; i++)
                {
                    Vector2 p = polyline[i];
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.y < minZ) minZ = p.y;
                    if (p.y > maxZ) maxZ = p.y;
                }

                chunks[c] = new PolylineChunk
                {
                    MinX = minX,
                    MaxX = maxX,
                    MinZ = minZ,
                    MaxZ = maxZ,
                    StartSeg = start,
                    EndSeg = end
                };
            }

            return chunks;
        }

        private static Vector2 EvalCatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * (
                (2f * p1) +
                (-p0 + p2) * t +
                (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        /// <summary>
        /// Exact closest point & normalized parameter along a polyline using 2-pass AABB chunk pruning.
        /// Bit-for-bit identical to full linear scan while ~8-10x faster on 1025x1025 heightmaps.
        /// </summary>
        private static float ComputePolylineDistanceFast(
            Vector2[] polyline,
            PolylineChunk[] chunks,
            Vector2 pt,
            out float bestT,
            out Vector2 closestPt)
        {
            int chunkCount = chunks.Length;
            int seedChunk = 0;
            float bestBoxSq = float.MaxValue;

            for (int c = 0; c < chunkCount; c++)
            {
                float boxSq = PointToAabbDistSq(pt, chunks[c]);
                if (boxSq < bestBoxSq)
                {
                    bestBoxSq = boxSq;
                    seedChunk = c;
                }
            }

            float minSq = float.MaxValue;
            int bestIdx = 0;
            float bestSegT = 0f;
            closestPt = polyline[0];

            EvaluateChunkSegments(polyline, chunks[seedChunk], pt, ref minSq, ref bestIdx, ref bestSegT, ref closestPt);

            for (int c = 0; c < chunkCount; c++)
            {
                if (c == seedChunk)
                    continue;

                if (PointToAabbDistSq(pt, chunks[c]) < minSq)
                    EvaluateChunkSegments(polyline, chunks[c], pt, ref minSq, ref bestIdx, ref bestSegT, ref closestPt);
            }

            int lastSeg = polyline.Length - 1;
            bestT = (bestIdx + bestSegT) / lastSeg;
            return Mathf.Sqrt(minSq);
        }

        private static float PointToAabbDistSq(Vector2 pt, PolylineChunk box)
        {
            float dx = pt.x < box.MinX ? box.MinX - pt.x : (pt.x > box.MaxX ? pt.x - box.MaxX : 0f);
            float dz = pt.y < box.MinZ ? box.MinZ - pt.y : (pt.y > box.MaxZ ? pt.y - box.MaxZ : 0f);
            return dx * dx + dz * dz;
        }

        private static void EvaluateChunkSegments(
            Vector2[] polyline,
            PolylineChunk chunk,
            Vector2 pt,
            ref float minSq,
            ref int bestIdx,
            ref float bestSegT,
            ref Vector2 closestPt)
        {
            for (int i = chunk.StartSeg; i < chunk.EndSeg; i++)
            {
                Vector2 a = polyline[i];
                Vector2 b = polyline[i + 1];
                Vector2 ab = b - a;
                float lenSq = ab.sqrMagnitude;
                float segT = lenSq > 1e-6f ? Mathf.Clamp01(Vector2.Dot(pt - a, ab) / lenSq) : 0f;
                Vector2 c = a + ab * segT;
                float dSq = (pt - c).sqrMagnitude;
                if (dSq < minSq)
                {
                    minSq = dSq;
                    bestIdx = i;
                    bestSegT = segT;
                    closestPt = c;
                }
            }
        }

        private static Vector2 SamplePolylineXZ(Vector2[] polyline, float t)
        {
            float clamped = Mathf.Clamp01(t);
            float fIdx = clamped * (polyline.Length - 1);
            int idx = Mathf.Clamp(Mathf.FloorToInt(fIdx), 0, polyline.Length - 2);
            float frac = fIdx - idx;
            return Vector2.Lerp(polyline[idx], polyline[idx + 1], frac);
        }

        private static Vector2 SamplePolylineTangentXZ(Vector2[] polyline, float t)
        {
            float eps = 1f / (polyline.Length - 1);
            Vector2 a = SamplePolylineXZ(polyline, Mathf.Max(0f, t - eps));
            Vector2 b = SamplePolylineXZ(polyline, Mathf.Min(1f, t + eps));
            Vector2 diff = b - a;
            return diff.sqrMagnitude > 1e-6f ? diff.normalized : Vector2.up;
        }

        private static float SamplePathElevation(float t)
        {
            float clamped = Mathf.Clamp01(t);
            float fIdx = clamped * (s_PathElevations.Length - 1);
            int idx = Mathf.Clamp(Mathf.FloorToInt(fIdx), 0, s_PathElevations.Length - 2);
            float frac = fIdx - idx;
            return Mathf.Lerp(s_PathElevations[idx], s_PathElevations[idx + 1], frac);
        }

        private static Vector2 SampleCreekTangent(float t)
        {
            float clamped = Mathf.Clamp01(t);
            float fIdx = clamped * (s_CreekTangents.Length - 1);
            int idx = Mathf.Clamp(Mathf.FloorToInt(fIdx), 0, s_CreekTangents.Length - 2);
            float frac = fIdx - idx;
            Vector2 v = Vector2.Lerp(s_CreekTangents[idx], s_CreekTangents[idx + 1], frac);
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector2.right;
        }

        private static float SampleCreekCurvature(float t)
        {
            float clamped = Mathf.Clamp01(t);
            float fIdx = clamped * (s_CreekCurvatures.Length - 1);
            int idx = Mathf.Clamp(Mathf.FloorToInt(fIdx), 0, s_CreekCurvatures.Length - 2);
            float frac = fIdx - idx;
            return Mathf.Lerp(s_CreekCurvatures[idx], s_CreekCurvatures[idx + 1], frac);
        }

        /// <summary>
        /// Signed river bend factor: >0 on outer eroded cut-bank, <0 on inner depositional point-bar.
        /// </summary>
        private static float EvaluateSignedBendOuter(Vector2 pos, Vector2 closestOnRiver, float riverT)
        {
            Vector2 tangent = SampleCreekTangent(riverT);
            Vector2 rightNormal = new Vector2(tangent.y, -tangent.x);
            float sideSign = Mathf.Sign(Vector2.Dot(pos - closestOnRiver, rightNormal));
            float sideBlend = Mathf.Clamp(Vector2.Dot(pos - closestOnRiver, rightNormal) / 3.5f, -1f, 1f);
            float curvature = SampleCreekCurvature(riverT);
            return Mathf.Clamp(sideBlend * curvature * 1.45f, -1f, 1f) * (Mathf.Abs(sideSign) > 0f ? 1f : 0f);
        }

        /// <summary>
        /// Local wet river half-width (meters): varies naturally between 6.4m (bridge narrows, ~12.8m wide)
        /// and 14.2m (Hero River Island split reach, ~28.4m wide).
        /// </summary>
        private static float EvaluateRiverWaterHalfWidth(float t)
        {
            // Organic meandering width modulation (~15m..21m normal reaches)
            float baseHalf = 8.4f
                + Mathf.Sin(t * Mathf.PI * 5.0f + 0.7f) * 1.45f
                + Mathf.Sin(t * Mathf.PI * 11.0f + 2.1f) * 0.75f;

            // Widened split-flow reach around Hero Rocky Gravel Island (~28.4m water width)
            float dHeroT = Mathf.Abs(t - s_HeroIslandCreekT);
            float heroWiden = 1f - SmoothStep(0.015f, 0.085f, dHeroT);
            baseHalf = Mathf.Lerp(baseHalf, 14.2f, heroWiden);

            // Widened split-flow reach around Secondary Cobble Island (~24.0m water width)
            float dSecT = Mathf.Abs(t - s_SecondaryIslandCreekT);
            float secWiden = 1f - SmoothStep(0.012f, 0.068f, dSecT);
            baseHalf = Mathf.Lerp(baseHalf, 12.0f, secWiden);

            // Pinched scenic bridge narrows at trail crossing (~12.8m water width)
            float dCrossT = Mathf.Abs(t - s_CrossingCreekT);
            float crossPinch = 1f - SmoothStep(0.012f, 0.055f, dCrossT);
            baseHalf = Mathf.Lerp(baseHalf, 6.4f, crossPinch);

            return baseHalf;
        }

        private static float EvaluateIslandEllipticalDist(
            Vector2 pos,
            Vector2 center,
            Vector2 tangent,
            float halfLen,
            float halfWid)
        {
            Vector2 rel = pos - center;
            Vector2 right = new Vector2(tangent.y, -tangent.x);
            float along = Vector2.Dot(rel, tangent);
            float across = Vector2.Dot(rel, right);
            float nx = along / Mathf.Max(0.5f, halfLen);
            float nz = across / Mathf.Max(0.5f, halfWid);
            return Mathf.Sqrt(nx * nx + nz * nz);
        }

        // ---------------------------------------------------------------------
        // Rugged 512x512m Heightfield & Detailed River Bathymetry Sculpting
        // ---------------------------------------------------------------------

        private static float[,] GenerateHeightmap(out float minHeight, out float maxHeight)
        {
            float[,] heights = new float[HeightmapResolution, HeightmapResolution];
            minHeight = float.MaxValue;
            maxHeight = float.MinValue;

            float invRes = 1f / (HeightmapResolution - 1);

            for (int hz = 0; hz < HeightmapResolution; hz++)
            {
                float z = OriginValue.z + hz * invRes * SizeValue.z;
                for (int hx = 0; hx < HeightmapResolution; hx++)
                {
                    float x = OriginValue.x + hx * invRes * SizeValue.x;
                    float worldY = EvaluateFinalHeight(x, z);

                    if (worldY < minHeight) minHeight = worldY;
                    if (worldY > maxHeight) maxHeight = worldY;

                    // Unity TerrainData heightmap array is indexed [z, x] in normalized [0..1] range
                    heights[hz, hx] = Mathf.Clamp01(worldY / SizeValue.y);
                }
            }

            return heights;
        }

        /// <summary>
        /// Evaluates rugged dry-land relief: multi-octave rolling hills, 9 craggy interior bluffs,
        /// dendritic gullies/hollows, uneven forest-floor mounds, dramatic perimeter alpine ridges,
        /// asymmetric river valley floodplain (higher on cut-banks, lower on point-bars), clearing,
        /// and guaranteed dry-land floor >= 15.8m (safely above WaterHeight = 14.0m).
        /// </summary>
        private static float EvaluateDryHeight(float x, float z, float distPath, float distCreek, float creekT, float bendOuter)
        {
            Vector2 pos = new Vector2(x, z);

            // 1. Stronger rugged multi-octave woodland relief + ridged structure
            float macroFbm = (Fbm(x * 0.0068f + s_NoiseOffsetA.x, z * 0.0068f + s_NoiseOffsetA.y, 4, 2.05f, 0.50f) - 0.5f) * 18.0f;
            float macroRidge = (RidgedNoise(x * 0.0085f + s_NoiseOffsetD.x, z * 0.0085f + s_NoiseOffsetD.y) - 0.35f) * 9.5f;
            float mediumUndul = (Fbm(x * 0.022f + s_NoiseOffsetB.x, z * 0.022f + s_NoiseOffsetB.y, 3, 2.1f, 0.50f) - 0.5f) * 5.6f;

            // Uneven forest-floor mounds, hummocks & root-bed micro-relief (softened only on trail & clearing core)
            float moundNoise = (Fbm(x * 0.062f + s_NoiseOffsetC.x, z * 0.062f + s_NoiseOffsetC.y, 3, 2.05f, 0.48f) - 0.5f) * 2.5f;
            float microBump = (Mathf.PerlinNoise(x * 0.165f + s_NoiseOffsetD.x, z * 0.165f + s_NoiseOffsetD.y) - 0.5f) * 0.65f;

            float distClearing = Vector2.Distance(pos, ClearingCenterXZ);
            float distCrossing = Vector2.Distance(pos, CreekCrossingXZ);
            float microScale = Mathf.Lerp(0.28f, 1.0f, SmoothStep(PathHalfWidthValue + 0.8f, PathHalfWidthValue + 7.5f, distPath));
            microScale *= Mathf.Lerp(0.42f, 1.0f, SmoothStep(ClearingRadiusValue * 0.55f, ClearingRadiusValue + 8f, distClearing));
            microScale *= Mathf.Lerp(0.30f, 1.0f, SmoothStep(8f, 20f, distCrossing));

            float h = 21.8f + macroFbm + macroRidge + mediumUndul + (moundNoise + microBump) * microScale;

            // 2. Sculptural interior hills & rocky crag bluffs
            for (int i = 0; i < InteriorHills.Length; i++)
            {
                HillFeature hill = InteriorHills[i];
                float d = Vector2.Distance(pos, hill.Center);
                if (d < hill.Radius * 1.65f)
                {
                    float norm = d / hill.Radius;
                    float bell = Mathf.Exp(-norm * norm * 1.55f);
                    float crag = RidgedNoise(x * 0.019f + s_NoiseOffsetB.x + i * 7.3f, z * 0.019f + s_NoiseOffsetB.y + i * 11.1f);
                    h += hill.Height * bell * ((1f - hill.Cragginess * 0.42f) + hill.Cragginess * 0.72f * crag);
                }
            }

            // 3. Carved woodland gullies & mossy erosion hollows on hillsides (masked clear of trail/clearing/crossing)
            float gullyMask = SmoothStep(PathHalfWidthValue + 4f, PathHalfWidthValue + 16f, distPath)
                            * SmoothStep(ClearingRadiusValue + 2f, ClearingRadiusValue + 18f, distClearing)
                            * SmoothStep(14f, 34f, distCreek);
            if (gullyMask > 0.01f)
            {
                float warpX = x + (Mathf.PerlinNoise(x * 0.018f + s_NoiseOffsetA.x, z * 0.018f + s_NoiseOffsetA.y) - 0.5f) * 22f;
                float warpZ = z + (Mathf.PerlinNoise(x * 0.018f + s_NoiseOffsetB.x, z * 0.018f + s_NoiseOffsetB.y) - 0.5f) * 22f;
                float ravine = 1f - Mathf.Abs(Mathf.PerlinNoise(warpX * 0.026f + s_NoiseOffsetC.x, warpZ * 0.026f + s_NoiseOffsetC.y) * 2f - 1f);
                float gullyCut = Mathf.Pow(Mathf.Clamp01(ravine), 4.2f) * 4.2f;
                h -= gullyCut * gullyMask;
            }

            // 4. Dramatic elevated alpine perimeter ridges framing every 512m horizon
            float halfW = TerrainWidth * 0.5f;
            float boxDist = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) / halfW;
            float radDist = pos.magnitude / (halfW * 1.18f);
            float rimFactor = SmoothStep(0.56f, 1.02f, Mathf.Lerp(radDist, boxDist, 0.55f));

            if (rimFactor > 0f)
            {
                float rimRidge = RidgedNoise(x * 0.011f + s_NoiseOffsetA.x * 0.7f, z * 0.011f + s_NoiseOffsetA.y * 0.7f);
                float rimHeight = rimFactor * rimFactor * (34.0f + 26.0f * rimRidge);

                // Wide river valley gorge notches at W and E rims so river enters/exits naturally
                float creekNotch = SmoothStep(22f, 64f, distCreek);

                // Gentle trailhead / NE ridge pass saddles
                float pathSaddle = Mathf.Lerp(0.45f, 1.0f, SmoothStep(10f, 34f, distPath));

                h += rimHeight * creekNotch * pathSaddle;
            }

            // 5. Asymmetric woodland river valley & basin swale:
            // Outer bends (cut-banks) stay higher (~18.8-20.8m) to form crisp rocky river bluffs;
            // Inner bends (point-bars) cradle down gently (~16.0-16.8m) to form wide gravelly beaches.
            float distPond = Vector2.Distance(pos, PondCenterXZ);
            float localHalfW = EvaluateRiverWaterHalfWidth(creekT);
            float crossingDamp = SmoothStep(12f, 28f, distCrossing);
            float effectiveBend = bendOuter * crossingDamp;

            float riverValleyInner = localHalfW + Mathf.Lerp(10f, 4f, Mathf.Clamp01(effectiveBend));
            float riverValleyOuter = localHalfW + Mathf.Lerp(46f, 30f, Mathf.Clamp01(effectiveBend));
            float riverValleyBlend = 1f - SmoothStep(riverValleyInner, riverValleyOuter, distCreek);
            float pondValleyBlend = 1f - SmoothStep(PondRadiusValue + 8f, PondRadiusValue + 48f, distPond);
            float valleyBlend = Mathf.Max(riverValleyBlend, pondValleyBlend);

            if (valleyBlend > 0f)
            {
                // Cut-bank side stands 2.5-4.5m higher than gravelly point-bar side
                float bankRise = Mathf.Lerp(16.25f, 19.8f, SmoothStep(-0.75f, 0.85f, effectiveBend));
                float floodplainTarget = bankRise + moundNoise * 0.48f + microBump * 0.55f + mediumUndul * 0.14f;
                float blendStrength = Mathf.Lerp(0.88f, 0.62f, Mathf.Clamp01(effectiveBend));
                h = Mathf.Lerp(h, floodplainTarget, valleyBlend * blendStrength);
            }

            // 6. Cradle the scenic central clearing around ~20.6m (sunlit overlook above the SE river basin)
            float clearingBlend = 1f - SmoothStep(ClearingRadiusValue * 0.62f, ClearingRadiusValue + 16f, distClearing);
            if (clearingBlend > 0f)
            {
                float gladeTarget = 20.6f + moundNoise * 0.34f + microBump * 0.55f + mediumUndul * 0.14f;
                h = Mathf.Lerp(h, gladeTarget, clearingBlend * 0.82f);
            }

            // 7. Cleanly grade bridge approaches around CreekCrossingXZ at ~16.45m (+2.45m above WaterHeight)
            float crossingBlend = 1f - SmoothStep(8f, 26f, distCrossing);
            if (crossingBlend > 0f)
            {
                float crossingFloorTarget = 16.45f + microBump * 0.35f;
                h = Mathf.Lerp(h, crossingFloorTarget, crossingBlend * 0.80f);
            }

            // 8. Guaranteed dry-land safety floor (>= 15.8m) so WaterHeight (14.0m) NEVER leaks outside river/basin
            const float dryFloor = 15.8f;
            if (h < dryFloor + 1.8f)
            {
                float excess = h - dryFloor;
                h = dryFloor + 0.5f * (excess + Mathf.Sqrt(excess * excess + 0.64f));
            }

            return h;
        }

        /// <summary>
        /// Complete heightfield: rugged dry-land relief -> walkable trail grading -> detailed river channel,
        /// asymmetric cut-banks/point-bars, thalweg & shoal bathymetry, and mid-river rocky gravel islands.
        /// </summary>
        private static float EvaluateFinalHeight(float x, float z)
        {
            Vector2 pos = new Vector2(x, z);

            float pathT;
            Vector2 unusedPathClosest;
            float distPath = ComputePolylineDistanceFast(s_PathSamples, s_PathChunks, pos, out pathT, out unusedPathClosest);

            float creekT;
            Vector2 closestCreek;
            float distCreek = ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, pos, out creekT, out closestCreek);

            float bendOuter = EvaluateSignedBendOuter(pos, closestCreek, creekT);
            float h = EvaluateDryHeight(x, z, distPath, distCreek, creekT, bendOuter);

            // 1. Walkable winding trail cross-slope grading + subtle worn foot-track recess
            float pathWobble = (Mathf.PerlinNoise(x * 0.12f + s_NoiseOffsetC.x, z * 0.12f + s_NoiseOffsetC.y) - 0.5f) * 0.8f;
            float effectivePathDist = Mathf.Max(0f, distPath + pathWobble);

            if (effectivePathDist < 9.5f)
            {
                float centerElev = SamplePathElevation(pathT);
                float gradeBlend = 1f - SmoothStep(PathHalfWidthValue * 0.85f, 9.0f, effectivePathDist);
                h = Mathf.Lerp(h, centerElev, gradeBlend * 0.86f);

                // Subtle worn dirt groove along walking tread, faded near river bridge approaches
                float distCrossing = Vector2.Distance(pos, CreekCrossingXZ);
                float crossingFade = SmoothStep(9f, 18f, distCrossing);
                float rutBlend = 1f - SmoothStep(0.3f, PathHalfWidthValue * 0.95f, effectivePathDist);
                h -= 0.18f * rutBlend * crossingFade;
            }

            // 2. Detailed Winding Woodland River + Scenic Basin Carving
            float localHalfW = EvaluateRiverWaterHalfWidth(creekT);
            float distToCross = Vector2.Distance(pos, CreekCrossingXZ);
            float crossingDamp = SmoothStep(10f, 24f, distToCross);
            float effectiveBend = bendOuter * crossingDamp;

            // Organic shoreline wobble (tightened at bridge abutments so bridge seats cleanly)
            float bankNoise = (Fbm(x * 0.055f + s_NoiseOffsetB.x, z * 0.055f + s_NoiseOffsetB.y, 2, 2.0f, 0.5f) - 0.5f)
                              * Mathf.Lerp(1.2f, 3.2f, crossingDamp);

            // Asymmetric bank geometry:
            // Outer cut-bank = crisp steeper rocky bank (+4.5m..+6.5m beyond waterline);
            // Inner point-bar = wide gently shelving pebble beach (+9.5m..+15.0m beyond waterline).
            float bankMargin = Mathf.Lerp(13.5f, 5.2f, SmoothStep(-0.85f, 0.85f, effectiveBend));
            bankMargin = Mathf.Lerp(5.8f, bankMargin, crossingDamp);

            // Shift deepest thalweg channel subtly toward the outer eroded bank
            Vector2 creekTangent = SampleCreekTangent(creekT);
            Vector2 rightNormal = new Vector2(creekTangent.y, -creekTangent.x);
            float signedAcross = Vector2.Dot(pos - closestCreek, rightNormal);
            float curvature = SampleCreekCurvature(creekT) * crossingDamp;
            float thalwegOffset = Mathf.Clamp(curvature * 2.6f, -2.5f, 2.5f);
            float distToThalweg = Mathf.Abs(signedAcross - thalwegOffset);

            float channelInner = Mathf.Max(1.6f, localHalfW * 0.42f);
            float channelOuter = localHalfW + bankMargin;
            float riverDistWithNoise = Mathf.Max(0f, distCreek + bankNoise);
            float rawRiverCarve = 1f - SmoothStep(channelInner, channelOuter, riverDistWithNoise);

            // Scenic ~37m river basin (PondCenter) with wide organic shoreline
            float pondNoise = (Fbm(x * 0.048f + s_NoiseOffsetA.x, z * 0.048f + s_NoiseOffsetA.y, 2, 2.0f, 0.5f) - 0.5f) * 5.8f;
            float distPond = Vector2.Distance(pos, PondCenterXZ) + pondNoise;
            float rawPondCarve = 1f - SmoothStep(PondRadiusValue * 0.42f, PondRadiusValue + 13.5f, Mathf.Max(0f, distPond));

            float rawCarve = Mathf.Max(rawRiverCarve, rawPondCarve);
            if (rawCarve > 0f)
            {
                // Steeper cut-bank profile vs gentler concave point-bar beach profile
                float bankExponent = Mathf.Lerp(1.55f, 0.92f, SmoothStep(-0.8f, 0.8f, effectiveBend));
                float riverCarve = rawRiverCarve > 0f ? Mathf.Pow(rawRiverCarve, bankExponent) : 0f;
                float pondCarve = rawPondCarve > 0f ? Mathf.Pow(rawPondCarve, 1.38f) : 0f;
                float waterCarve = Mathf.Max(riverCarve, pondCarve);

                // Detailed riverbed bathymetry:
                // - Deep central thalweg scour (~10.8m-11.6m, 2.4-3.2m deep)
                // - Shallow pebble shoals & inner point-bar shelf (~12.9m-13.65m, 0.35-1.1m crystal shallows)
                // - Organic gravel riffle bars along the bed
                float thalwegFactor = 1f - SmoothStep(0.5f, localHalfW * 0.78f, distToThalweg);
                float pointBarShelf = SmoothStep(-0.15f, -0.85f, effectiveBend) * SmoothStep(localHalfW * 0.25f, localHalfW * 0.92f, distCreek);
                float shoalNoise = Fbm(x * 0.075f + s_NoiseOffsetD.x, z * 0.075f + s_NoiseOffsetD.y, 2, 2.1f, 0.5f);
                float cobbleRipple = (Mathf.PerlinNoise(x * 0.19f + s_NoiseOffsetC.x, z * 0.19f + s_NoiseOffsetC.y) - 0.5f) * 0.32f;

                float riverBedY = 12.65f
                    - thalwegFactor * (1.25f + 0.55f * Mathf.Clamp01(effectiveBend))
                    + pointBarShelf * 0.95f
                    + (shoalNoise - 0.45f) * 0.85f
                    + cobbleRipple;

                // Keep central pond basin cleanly deep (~10.9m) with shallow cobblestone rim
                float pondBedY = Mathf.Lerp(13.1f, 10.85f, SmoothStep(0.25f, 0.95f, pondCarve)) + cobbleRipple;

                // Blend river vs pond bed seamlessly where river flows through the basin
                float targetBedY = pondCarve > riverCarve
                    ? Mathf.Lerp(riverBedY, pondBedY, SmoothStep(0.2f, 0.7f, pondCarve - riverCarve + 0.35f))
                    : riverBedY;

                // Ensure bridge crossing centerline stays a clean ~1.8m deep flowing channel
                if (distToCross < 12f)
                {
                    float crossCenter = 1f - SmoothStep(2f, 12f, distToCross);
                    targetBedY = Mathf.Lerp(targetBedY, 12.0f + cobbleRipple * 0.5f, crossCenter * 0.65f);
                }

                h = Mathf.Lerp(h, targetBedY, waterCarve);

                // 3. Mid-River Rocky Gravel Islands (split river flow into twin natural channels!)
                float islandNoise = (Fbm(x * 0.11f + s_NoiseOffsetC.x, z * 0.11f + s_NoiseOffsetC.y, 2, 2.0f, 0.5f) - 0.5f) * 0.30f;

                // Hero Mid-River Rocky Gravel Island at (-64, -56) in the ~28m wide reach
                float dHero = EvaluateIslandEllipticalDist(pos, HeroIslandXZ, s_HeroIslandTangent, HeroIslandHalfLen, HeroIslandHalfWid) + islandNoise;
                if (dHero < 1.55f)
                {
                    float islandRise = 1f - SmoothStep(0.18f, 1.48f, Mathf.Max(0f, dHero));
                    float islandTop = WaterHeightValue + 1.55f
                        + (Mathf.PerlinNoise(x * 0.17f + s_NoiseOffsetA.x, z * 0.17f + s_NoiseOffsetA.y) - 0.5f) * 0.55f;
                    float targetIslandH = Mathf.Lerp(h, islandTop, islandRise * islandRise * (3f - 2f * islandRise));
                    h = Mathf.Max(h, targetIslandH);
                }

                // Secondary Downstream Cobble & Driftwood Bar Island at (114, -64) in the ~24m wide reach
                float dSec = EvaluateIslandEllipticalDist(pos, SecondaryIslandXZ, s_SecondaryIslandTangent, SecondaryIslandHalfLen, SecondaryIslandHalfWid) + islandNoise;
                if (dSec < 1.50f)
                {
                    float secRise = 1f - SmoothStep(0.20f, 1.45f, Mathf.Max(0f, dSec));
                    float secTop = WaterHeightValue + 0.95f
                        + (Mathf.PerlinNoise(x * 0.19f + s_NoiseOffsetB.x, z * 0.19f + s_NoiseOffsetB.y) - 0.5f) * 0.35f;
                    float targetSecH = Mathf.Lerp(h, secTop, secRise * secRise * (3f - 2f * secRise));
                    h = Mathf.Max(h, targetSecH);
                }
            }

            return Mathf.Clamp(h, 2.0f, TerrainMaxHeight - 2.0f);
        }

        // ---------------------------------------------------------------------
        // Multi-Layer 1024x1024 HDRP Splatmap Painting
        // ---------------------------------------------------------------------

        private static float[,,] GenerateSplatmap(TerrainData terrainData, int layerCount)
        {
            float[,,] alphas = new float[AlphamapResolution, AlphamapResolution, layerCount];
            float[] weights = new float[layerCount];

            // Layer indices:
            // 0 = Lush Forest Grass
            // 1 = Pine Needles & Moss (woodland floor)
            // 2 = Deep Woodland Moss (hollows, gullies, north slopes, damp riverbanks, island crowns)
            // 3 = Packed Dirt Trail Soil (winding trail + damp bank soil)
            // 4 = Steep Cliff Rock (bluffs, steep outer cut-banks, rugged ridges)
            // 5 = Damp River Stones & Cobbles (riverbed, shallow shoals, inner point-bars, island shores)

            float invRes = 1f / (AlphamapResolution - 1);

            for (int az = 0; az < AlphamapResolution; az++)
            {
                float v = az * invRes;
                float z = OriginValue.z + v * SizeValue.z;

                for (int ax = 0; ax < AlphamapResolution; ax++)
                {
                    float u = ax * invRes;
                    float x = OriginValue.x + u * SizeValue.x;

                    Vector2 pos = new Vector2(x, z);
                    float h = OriginValue.y + terrainData.GetInterpolatedHeight(u, v);
                    float steepness = terrainData.GetSteepness(u, v);
                    Vector3 normal = terrainData.GetInterpolatedNormal(u, v);

                    float unusedPathT;
                    Vector2 unusedPathClosest;
                    float distPath = ComputePolylineDistanceFast(s_PathSamples, s_PathChunks, pos, out unusedPathT, out unusedPathClosest);

                    float creekT;
                    Vector2 closestCreek;
                    float distCreek = ComputePolylineDistanceFast(s_CreekSamples, s_CreekChunks, pos, out creekT, out closestCreek);
                    float localRiverHalfW = EvaluateRiverWaterHalfWidth(creekT);
                    float bendOuter = EvaluateSignedBendOuter(pos, closestCreek, creekT);

                    float distPond = Vector2.Distance(pos, PondCenterXZ);
                    float distClearing = Vector2.Distance(pos, ClearingCenterXZ);

                    float nMacro = Fbm(x * 0.025f + s_NoiseOffsetA.x, z * 0.025f + s_NoiseOffsetA.y, 3, 2.0f, 0.5f);
                    float nDetail = Fbm(x * 0.095f + s_NoiseOffsetB.x, z * 0.095f + s_NoiseOffsetB.y, 2, 2.1f, 0.5f);
                    float nMicro = Mathf.PerlinNoise(x * 0.22f + s_NoiseOffsetC.x, z * 0.22f + s_NoiseOffsetC.y);

                    // 1. Base rugged woodland floor (Grass + Pine Needles + rich Woodland Moss)
                    float inClearing = 1f - SmoothStep(ClearingRadiusValue - 4f, ClearingRadiusValue + 13f, distClearing + (nDetail - 0.5f) * 7f);
                    float northShade = Mathf.Clamp01(normal.z * 0.5f + 0.5f);
                    float highAltitude = SmoothStep(40f, 68f, h);

                    float grassBase = Mathf.Lerp(0.30f + 0.36f * nMacro, 0.84f + 0.10f * nDetail, inClearing) * (1f - 0.48f * highAltitude);
                    float needlesBase = Mathf.Lerp(0.38f + 0.32f * (1f - nMacro), 0.10f, inClearing) * (0.85f + 0.25f * highAltitude);
                    float mossBase = (0.30f + 0.38f * northShade * nDetail) * (1f - 0.52f * inClearing);

                    // Rich mossy dampness along riverbanks, basin shores, and river islands
                    float nearRiverBank = Mathf.Max(
                        1f - SmoothStep(localRiverHalfW - 0.5f, localRiverHalfW + 14.0f, distCreek),
                        1f - SmoothStep(PondRadiusValue - 0.5f, PondRadiusValue + 15.0f, distPond));
                    mossBase += nearRiverBank * (0.52f + 0.34f * nDetail);
                    grassBase += nearRiverBank * 0.22f * nMacro;

                    weights[0] = Mathf.Max(0f, grassBase);
                    weights[1] = Mathf.Max(0f, needlesBase);
                    weights[2] = Mathf.Max(0f, mossBase);
                    weights[3] = 0f;
                    weights[4] = 0f;
                    weights[5] = 0f;

                    // 2. Winding Dirt Trail overlay (feathered organic edges, fades cleanly underwater at bridge)
                    float trailWidth = PathHalfWidthValue + (nDetail - 0.5f) * 1.25f;
                    float trailMask = 1f - SmoothStep(trailWidth * 0.48f, trailWidth * 1.45f, distPath);
                    float aboveWaterMask = SmoothStep(WaterHeightValue + 0.20f, WaterHeightValue + 1.05f, h);
                    float trailStrength = trailMask * aboveWaterMask;
                    if (trailStrength > 0.001f)
                    {
                        float soilWeight = trailStrength * (0.82f + 0.12f * nMicro);
                        float gravelAccent = trailStrength * 0.15f * SmoothStep(0.52f, 0.86f, nMicro);
                        ScaleBaseLayers(weights, 0, 2, 1f - soilWeight * 0.90f);
                        weights[3] += soilWeight;
                        weights[5] += gravelAccent;
                    }

                    // 3. Detailed Riverbed Cobbles, Shallow Shoals, Gravelly Inner Point-Bars & Island Shores
                    float pointBarFactor = SmoothStep(-0.05f, -0.80f, bendOuter) * nearRiverBank;
                    float submergedFactor = 1f - SmoothStep(WaterHeightValue - 0.25f, WaterHeightValue + 0.55f, h + (nDetail - 0.5f) * 0.40f);
                    float shorelineBand = (1f - SmoothStep(WaterHeightValue + 0.15f, WaterHeightValue + 1.85f + pointBarFactor * 1.1f, h)) * nearRiverBank;

                    float stoneWeight = Mathf.Clamp01(
                        submergedFactor * 0.92f +
                        shorelineBand * (0.38f + 0.34f * nDetail + 0.32f * pointBarFactor));
                    float dampSoilWeight = shorelineBand * (0.24f + 0.18f * (1f - nDetail));

                    if (stoneWeight > 0.001f || dampSoilWeight > 0.001f)
                    {
                        float dampTotal = Mathf.Clamp01(stoneWeight + dampSoilWeight);
                        ScaleBaseLayers(weights, 0, 3, 1f - dampTotal * 0.82f);
                        weights[5] += stoneWeight;
                        weights[3] += dampSoilWeight;
                    }

                    // 4. Exposed Cliff Rock on rugged bluffs, high alpine ridges, and steep outer river cut-banks
                    float cutBankBoost = Mathf.Max(0f, bendOuter) * nearRiverBank * 6.5f;
                    float slopeRock = SmoothStep(24f - cutBankBoost + (nDetail - 0.5f) * 6f, 39f - cutBankBoost * 0.5f, steepness);
                    float ridgeRock = SmoothStep(44f, 68f, h) * SmoothStep(14f, 26f, steepness) * (0.48f + 0.52f * nMacro);
                    float rockWeight = Mathf.Clamp01(Mathf.Max(slopeRock, ridgeRock));
                    if (rockWeight > 0.001f)
                    {
                        ScaleBaseLayers(weights, 0, 5, 1f - rockWeight * 0.92f);
                        weights[4] += rockWeight;
                    }

                    // 5. Normalize all 6 weights strictly to sum = 1.0
                    float sum = 0f;
                    for (int l = 0; l < layerCount; l++)
                        sum += weights[l];

                    if (sum > 1e-5f)
                    {
                        float invSum = 1f / sum;
                        for (int l = 0; l < layerCount; l++)
                            alphas[az, ax, l] = weights[l] * invSum;
                    }
                    else
                    {
                        alphas[az, ax, 0] = 1f;
                        for (int l = 1; l < layerCount; l++)
                            alphas[az, ax, l] = 0f;
                    }
                }
            }

            return alphas;
        }

        private static void ScaleBaseLayers(float[] weights, int startIndex, int endInclusive, float factor)
        {
            float clamped = Mathf.Clamp01(factor);
            for (int i = startIndex; i <= endInclusive; i++)
                weights[i] *= clamped;
        }

        // ---------------------------------------------------------------------
        // HDRP TerrainLayer & TerrainLit Material Asset Creation
        // ---------------------------------------------------------------------

        private static TerrainData LoadOrCreateTerrainData(string assetPath)
        {
            TerrainData existing = AssetDatabase.LoadAssetAtPath<TerrainData>(assetPath);
            if (existing != null)
                return existing;

            TerrainData created = new TerrainData();
            AssetDatabase.CreateAsset(created, assetPath);
            return created;
        }

        private static TerrainLayer[] CreateOrUpdateTerrainLayers(string layersFolder, ForestBuildContext ctx)
        {
            // All 18 diffuse/normal/mask textures are verified Tier-1 HDRP assets from NatureManufacture Mountain Environment
            TerrainLayer grass = CreateOrUpdateLayer(
                $"{layersFolder}/ForestLayer_Grass.terrainlayer",
                NmGroundTexRoot + "T_ground_grass_01_BC_SM.tga",
                NmGroundTexRoot + "T_ground_grass_01_N.png",
                NmGroundTexRoot + "T_ground_grass_01_MT_AO_H_SM.tga",
                tileSize: new Vector2(8.5f, 8.5f),
                normalScale: 1.05f,
                diffuseTint: new Color(0.84f, 0.96f, 0.78f, 1f),
                aoMin: 0.38f,
                heightMaxMeters: 0.14f,
                smoothMin: 0.00f,
                smoothMax: 0.24f,
                ctx: ctx);

            TerrainLayer needlesMoss = CreateOrUpdateLayer(
                $"{layersFolder}/ForestLayer_NeedlesMoss.terrainlayer",
                NmGroundTexRoot + "T_ground_pine_needles_02_BC_SM.tga",
                NmGroundTexRoot + "T_ground_pine_needles_02_N.png",
                NmGroundTexRoot + "T_ground_pine_needles_02_MT_AO_H_SM.tga",
                tileSize: new Vector2(7.0f, 7.0f),
                normalScale: 1.10f,
                diffuseTint: new Color(0.80f, 0.79f, 0.72f, 1f),
                aoMin: 0.34f,
                heightMaxMeters: 0.15f,
                smoothMin: 0.00f,
                smoothMax: 0.22f,
                ctx: ctx);

            TerrainLayer moss = CreateOrUpdateLayer(
                $"{layersFolder}/ForestLayer_Moss.terrainlayer",
                NmGroundTexRoot + "T_ground_moss_01_BC_SM.tga",
                NmGroundTexRoot + "T_ground_moss_01_N.png",
                NmGroundTexRoot + "T_ground_moss_01_MT_AO_H_SM.tga",
                tileSize: new Vector2(6.0f, 6.0f),
                normalScale: 1.05f,
                diffuseTint: new Color(0.74f, 0.92f, 0.68f, 1f),
                aoMin: 0.34f,
                heightMaxMeters: 0.14f,
                smoothMin: 0.00f,
                smoothMax: 0.26f,
                ctx: ctx);

            TerrainLayer trailSoil = CreateOrUpdateLayer(
                $"{layersFolder}/ForestLayer_TrailSoil.terrainlayer",
                NmGroundTexRoot + "T_ground_soil_01_BC_SM.tga",
                NmGroundTexRoot + "T_ground_soil_01_N.png",
                NmGroundTexRoot + "T_ground_soil_01_MT_AO_H_SM.tga",
                tileSize: new Vector2(6.5f, 6.5f),
                normalScale: 1.05f,
                diffuseTint: new Color(0.88f, 0.84f, 0.79f, 1f),
                aoMin: 0.36f,
                heightMaxMeters: 0.13f,
                smoothMin: 0.00f,
                smoothMax: 0.26f,
                ctx: ctx);

            TerrainLayer cliffRock = CreateOrUpdateLayer(
                $"{layersFolder}/ForestLayer_CliffRock.terrainlayer",
                NmRockTexRoot + "T_Flat_rock_01_tiled_BC.tga",
                NmRockTexRoot + "T_Flat_rock_01_tiled_N.tga",
                NmRockTexRoot + "T_Flat_rock_01_tiled_MT_AO_H_SM.tga",
                tileSize: new Vector2(12.0f, 12.0f),
                normalScale: 1.20f,
                diffuseTint: new Color(0.86f, 0.87f, 0.89f, 1f),
                aoMin: 0.34f,
                heightMaxMeters: 0.22f,
                smoothMin: 0.02f,
                smoothMax: 0.36f,
                ctx: ctx);

            TerrainLayer creekStones = CreateOrUpdateLayer(
                $"{layersFolder}/ForestLayer_CreekStones.terrainlayer",
                NmGroundTexRoot + "T_ground_stones_01_BC_SM.tga",
                NmGroundTexRoot + "T_ground_stones_01_N.png",
                NmGroundTexRoot + "T_ground_stones_01_MT_AO_H_SM.tga",
                tileSize: new Vector2(5.5f, 5.5f),
                normalScale: 1.15f,
                diffuseTint: new Color(0.78f, 0.80f, 0.78f, 1f),
                aoMin: 0.34f,
                heightMaxMeters: 0.19f,
                smoothMin: 0.18f,
                smoothMax: 0.62f,
                ctx: ctx);

            return new[] { grass, needlesMoss, moss, trailSoil, cliffRock, creekStones };
        }

        private static TerrainLayer CreateOrUpdateLayer(
            string assetPath,
            string diffusePath,
            string normalPath,
            string maskPath,
            Vector2 tileSize,
            float normalScale,
            Color diffuseTint,
            float aoMin,
            float heightMaxMeters,
            float smoothMin,
            float smoothMax,
            ForestBuildContext ctx)
        {
            TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(assetPath);
            bool isNew = layer == null;
            if (isNew)
                layer = new TerrainLayer();

            Texture2D diffuse = AssetDatabase.LoadAssetAtPath<Texture2D>(diffusePath);
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
            Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(maskPath);

            if (diffuse == null)
                ctx.BuildLog.Add($"[Terrain][Warning] Missing diffuse texture: {diffusePath}");
            if (normal == null)
                ctx.BuildLog.Add($"[Terrain][Warning] Missing normal texture: {normalPath}");
            if (mask == null)
                ctx.BuildLog.Add($"[Terrain][Warning] Missing mask texture: {maskPath}");

            layer.diffuseTexture = diffuse;
            layer.normalMapTexture = normal;
            layer.maskMapTexture = mask;
            layer.tileSize = tileSize;
            layer.tileOffset = Vector2.zero;
            layer.normalScale = normalScale;
            layer.metallic = 0f;
            layer.smoothness = smoothMax;

            // HDRP TerrainLit channel remapping:
            // DiffuseRemapMax.rgb = color tint, DiffuseRemapMin.w = density toggle (0 for height blend)
            layer.diffuseRemapMin = Vector4.zero;
            layer.diffuseRemapMax = new Vector4(diffuseTint.r, diffuseTint.g, diffuseTint.b, 1f);

            // HDRP MaskMap channels: R=Metallic, G=AO, B=Height (m), A=Smoothness
            layer.maskMapRemapMin = new Vector4(0f, aoMin, 0f, smoothMin);
            layer.maskMapRemapMax = new Vector4(0f, 1f, heightMaxMeters, smoothMax);

            if (isNew)
                AssetDatabase.CreateAsset(layer, assetPath);
            else
                EditorUtility.SetDirty(layer);

            return layer;
        }

        private static Material CreateOrUpdateTerrainMaterial(string assetPath)
        {
            RenderPipelineAsset activeRp = QualitySettings.renderPipeline != null
                ? QualitySettings.renderPipeline
                : GraphicsSettings.defaultRenderPipeline;

            Material defaultTemplate = activeRp != null ? activeRp.defaultTerrainMaterial : null;
            if (defaultTemplate == null)
                defaultTemplate = AssetDatabase.LoadAssetAtPath<Material>(NmFallbackTerrainMat);

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat == null)
            {
                if (defaultTemplate != null)
                {
                    mat = new Material(defaultTemplate);
                }
                else
                {
                    Shader terrainLit = Shader.Find("HDRP/TerrainLit");
                    mat = new Material(terrainLit != null ? terrainLit : Shader.Find("Nature/Terrain/Standard"));
                }

                mat.name = "ForestTerrainMaterial";
                ConfigureHdrpTerrainMaterial(mat);
                AssetDatabase.CreateAsset(mat, assetPath);
            }
            else
            {
                if (defaultTemplate != null && mat.shader != defaultTemplate.shader)
                    mat.CopyPropertiesFromMaterial(defaultTemplate);

                ConfigureHdrpTerrainMaterial(mat);
                EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        private static void ConfigureHdrpTerrainMaterial(Material mat)
        {
            if (mat == null)
                return;

            mat.enableInstancing = true;

            if (mat.HasProperty("_EnableHeightBlend"))
                mat.SetFloat("_EnableHeightBlend", 1f);
            if (mat.HasProperty("_HeightTransition"))
                mat.SetFloat("_HeightTransition", 0.06f);
            if (mat.HasProperty("_EnableInstancedPerPixelNormal"))
                mat.SetFloat("_EnableInstancedPerPixelNormal", 1f);

            mat.EnableKeyword("_TERRAIN_BLEND_HEIGHT");
            mat.EnableKeyword("_TERRAIN_INSTANCED_PERPIXEL_NORMAL");
        }

        // ---------------------------------------------------------------------
        // Pure Math Noise & Smoothing Utilities
        // ---------------------------------------------------------------------

        private static float Fbm(float x, float z, int octaves, float lacunarity, float gain)
        {
            float sum = 0f;
            float amp = 1f;
            float freq = 1f;
            float norm = 0f;

            for (int i = 0; i < octaves; i++)
            {
                sum += Mathf.PerlinNoise(x * freq, z * freq) * amp;
                norm += amp;
                amp *= gain;
                freq *= lacunarity;
            }

            return norm > 0f ? sum / norm : 0.5f;
        }

        private static float RidgedNoise(float x, float z)
        {
            float n1 = 1f - Mathf.Abs(Mathf.PerlinNoise(x, z) * 2f - 1f);
            float n2 = 1f - Mathf.Abs(Mathf.PerlinNoise(x * 2.1f + 31.7f, z * 2.1f + 17.3f) * 2f - 1f);
            float combined = n1 * n1 * 0.68f + n2 * n2 * 0.32f;
            return Mathf.Clamp01(combined);
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            if (Mathf.Approximately(edge0, edge1))
                return x < edge0 ? 0f : 1f;

            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }
    }
}
