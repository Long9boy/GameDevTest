using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ForestBuilder
{
    /// <summary>
    /// Populates a layered, ecologically believable 512x512m HDRP mountain conifer forest
    /// and riparian river ecosystem (canopy trees, mid-story saplings, broadleaf/conifer bushes,
    /// riparian reeds, meadow wildflowers, and dense forest floor groundcover) using verified
    /// project assets with deterministic seeding and strict slope-verified grounding.
    /// </summary>
    public static class ForestFoliageModule
    {
        // ---------------------------------------------------------------------
        // Verified Project Prefab & Texture Paths
        // ---------------------------------------------------------------------

        private const string NmPineRoot = "Assets/NatureManufacture Assets/Mountain Environment/Pine_trees/Prefabs/";
        private const string NmBushRoot = "Assets/NatureManufacture Assets/Mountain Environment/Bushes/Prefabs/";
        private const string NmGrassRoot = "Assets/NatureManufacture Assets/Mountain Environment/Foliage and Grass/Prefabs/";
        private const string ForstHdrpRoot = "Assets/Forst/Conifers [BOTD]/Render Pipeline Support/HDRP/Prefabs/";
        private const string GrassFlowersPackRoot = "Assets/Grass And Flowers Pack 1/";

        private struct WeightedPath
        {
            public readonly string Path;
            public readonly float Weight;

            public WeightedPath(string path, float weight)
            {
                Path = path;
                Weight = weight;
            }
        }

        private struct CrossClumpSpec
        {
            public readonly string Id;
            public readonly string TexturePath;
            public readonly float Width;
            public readonly float Height;
            public readonly float Weight;
            public readonly Color AlbedoTint;

            public CrossClumpSpec(string id, string texturePath, float width, float height, float weight, Color albedoTint)
            {
                Id = id;
                TexturePath = texturePath;
                Width = width;
                Height = height;
                Weight = weight;
                AlbedoTint = albedoTint;
            }
        }

        // High-canopy pines & conifers (clean lower trunks framing clearing, river & trail sightlines)
        private static readonly WeightedPath[] HighCanopyTreePaths =
        {
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_06.prefab", 1.5f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_07.prefab", 1.5f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_08.prefab", 1.4f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_09.prefab", 1.2f),
            new WeightedPath(ForstHdrpRoot + "PF Conifer Bare HDRP.prefab", 1.1f),
            new WeightedPath(ForstHdrpRoot + "PF Conifer Tall HDRP.prefab", 0.9f),
        };

        // Full-bodied forest pines & conifers (deep groves, rugged hills, and 512m horizon backdrop)
        private static readonly WeightedPath[] CoreForestTreePaths =
        {
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_01.prefab", 0.7f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_02.prefab", 0.8f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_03.prefab", 1.0f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_04.prefab", 1.1f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_05.prefab", 1.2f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_06.prefab", 1.6f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_07.prefab", 1.6f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_08.prefab", 1.5f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_09.prefab", 1.2f),
            new WeightedPath(ForstHdrpRoot + "PF Conifer Tall HDRP.prefab", 1.1f),
            new WeightedPath(ForstHdrpRoot + "PF Conifer Medium HDRP.prefab", 1.0f),
            new WeightedPath(ForstHdrpRoot + "PF Conifer Bare HDRP.prefab", 0.8f),
        };

        // Sparse old-growth dead snag & gnarled sculptural character pines
        private static readonly WeightedPath[] DeadSnagTreePaths =
        {
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_10_dead.prefab", 1.0f),
        };

        private static readonly WeightedPath[] SpecialCharacterTreePaths =
        {
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_11_special.prefab", 1.0f),
        };

        // Mid-story young conifers (5m-12m)
        private static readonly WeightedPath[] YoungTreePaths =
        {
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_tree_00_A.prefab", 1.1f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_tree_00_B.prefab", 1.1f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_tree_00_C.prefab", 1.0f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_tree_00_D.prefab", 0.9f),
            new WeightedPath(ForstHdrpRoot + "PF Conifer Small HDRP.prefab", 1.2f),
        };

        // Small pine saplings (1.6m-4.0m)
        private static readonly WeightedPath[] SmallSaplingPaths =
        {
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_plant_00_A.prefab", 0.9f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_plant_01.prefab", 1.0f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_plant_02.prefab", 1.1f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_plant_03.prefab", 1.0f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_plant_04.prefab", 1.0f),
            new WeightedPath(NmPineRoot + "Prefab_Forest_pine_plant_05.prefab", 0.9f),
        };

        // Broadleaf hazel shrubs (vibrant green broadleaf contrast along riverbanks, islands & trails)
        private static readonly WeightedPath[] HazelBushPaths =
        {
            new WeightedPath(NmBushRoot + "Prefab_hazel_00_bush.prefab", 1.0f),
            new WeightedPath(NmBushRoot + "Prefab_hazel_01.prefab", 1.1f),
            new WeightedPath(NmBushRoot + "Prefab_hazel_02.prefab", 1.1f),
            new WeightedPath(NmBushRoot + "Prefab_hazel_03.prefab", 1.0f),
            new WeightedPath(NmBushRoot + "Prefab_hazel_04_cluster.prefab", 0.8f),
        };

        // Sprawling dwarf pine bushes (small & medium for roots/trails, big for rugged crags & cut-banks)
        private static readonly WeightedPath[] DwarfPineSmallMedPaths =
        {
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_small_01.prefab", 1.1f),
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_small_02.prefab", 1.1f),
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_small_03.prefab", 1.0f),
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_small_04.prefab", 1.0f),
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_medium_01.prefab", 0.8f),
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_medium_02.prefab", 0.8f),
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_medium_03.prefab", 0.7f),
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_medium_04.prefab", 0.7f),
        };

        private static readonly WeightedPath[] DwarfPineBigPaths =
        {
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_big_01.prefab", 1.0f),
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_big_02.prefab", 1.0f),
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_big_03.prefab", 1.0f),
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_big_04.prefab", 1.0f),
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_medium_01.prefab", 0.7f),
            new WeightedPath(NmBushRoot + "Prefab_dwarf_pine_medium_02.prefab", 0.7f),
        };

        // Flowering alpine rhododendron shrubs
        private static readonly WeightedPath[] RhododendronPaths =
        {
            new WeightedPath(NmGrassRoot + "Prefab_rhododendron_01.prefab", 1.0f),
            new WeightedPath(NmGrassRoot + "Prefab_rhododendron_02.prefab", 1.0f),
            new WeightedPath(NmGrassRoot + "Prefab_rhododendron_03.prefab", 1.0f),
            new WeightedPath(NmGrassRoot + "Prefab_rhododendron_04.prefab", 1.0f),
        };

        // Groundcover: Meadow & Forest Grass
        private static readonly WeightedPath[] GrassPaths =
        {
            new WeightedPath(NmGrassRoot + "Prefab_grass_01_1.prefab", 1.2f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_01_2.prefab", 1.2f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_01_3.prefab", 1.1f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_01_4.prefab", 1.1f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_02_A_1.prefab", 1.1f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_02_A_2.prefab", 1.1f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_02_A_3.prefab", 1.0f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_02_A_4.prefab", 1.0f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_02_A_5.prefab", 0.9f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_02_B_1.prefab", 1.0f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_02_B_2.prefab", 1.0f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_02_B_3.prefab", 0.9f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_02_B_4.prefab", 0.9f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_02_C_1.prefab", 0.8f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_02_C_2.prefab", 0.8f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_02_C_3.prefab", 0.8f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_03_A_1.prefab", 0.9f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_03_A_2.prefab", 0.9f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_03_B_1.prefab", 0.9f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_03_B_2.prefab", 0.9f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_03_C_1.prefab", 0.8f),
            new WeightedPath(NmGrassRoot + "Prefab_grass_03_C_2.prefab", 0.8f),
        };

        // Groundcover: Bilberry, Dry Bilberry & Lingonberry lush fern-like forest understory
        private static readonly WeightedPath[] UnderstoryPlantPaths =
        {
            new WeightedPath(NmGrassRoot + "Prefab_billberry_01.prefab", 1.2f),
            new WeightedPath(NmGrassRoot + "Prefab_billberry_02.prefab", 1.2f),
            new WeightedPath(NmGrassRoot + "Prefab_billberry_03.prefab", 1.1f),
            new WeightedPath(NmGrassRoot + "Prefab_billberry_04.prefab", 1.1f),
            new WeightedPath(NmGrassRoot + "Prefab_billberry_05.prefab", 1.0f),
            new WeightedPath(NmGrassRoot + "Prefab_billberry_06.prefab", 1.0f),
            new WeightedPath(NmGrassRoot + "Prefab_billberry_dry_01.prefab", 0.50f),
            new WeightedPath(NmGrassRoot + "Prefab_billberry_dry_02.prefab", 0.50f),
            new WeightedPath(NmGrassRoot + "Prefab_billberry_dry_03.prefab", 0.45f),
            new WeightedPath(NmGrassRoot + "Prefab_billberry_dry_04.prefab", 0.45f),
            new WeightedPath(NmGrassRoot + "Prefab_billberry_dry_05.prefab", 0.45f),
            new WeightedPath(NmGrassRoot + "Prefab_billberry_dry_06.prefab", 0.45f),
            new WeightedPath(NmGrassRoot + "Prefab_lingonberry_01.prefab", 1.25f),
            new WeightedPath(NmGrassRoot + "Prefab_lingonberry_02.prefab", 1.25f),
            new WeightedPath(NmGrassRoot + "Prefab_lingonberry_03.prefab", 1.15f),
        };

        // Groundcover: Flowering heather & cross-heather ground accents
        private static readonly WeightedPath[] HeathPaths =
        {
            new WeightedPath(NmGrassRoot + "Prefab_heath_A_01.prefab", 1.1f),
            new WeightedPath(NmGrassRoot + "Prefab_heath_A_02.prefab", 1.1f),
            new WeightedPath(NmGrassRoot + "Prefab_heath_A_03.prefab", 1.0f),
            new WeightedPath(NmGrassRoot + "Prefab_heath_B_01.prefab", 1.0f),
            new WeightedPath(NmGrassRoot + "Prefab_heath_B_02.prefab", 1.0f),
            new WeightedPath(NmGrassRoot + "Prefab_heath_B_03.prefab", 0.9f),
            new WeightedPath(NmGrassRoot + "Prefab_heath_cross_01.prefab", 0.95f),
            new WeightedPath(NmGrassRoot + "Prefab_heath_cross_02.prefab", 0.95f),
        };

        // Verified photoreal Grass And Flowers Pack 1 textures wrapped into native HDRP/Lit crossed-star prefabs
        // Muted linear-calibrated PBR tints blend seamlessly with NatureManufacture's deep woodland foliage palette
        private static readonly CrossClumpSpec[] RiparianReedSpecs =
        {
            new CrossClumpSpec("RiparianReed_Plume", GrassFlowersPackRoot + "Grass/Grass 1.png", 0.95f, 1.38f, 1.3f, new Color(0.42f, 0.46f, 0.34f, 1f)),
            new CrossClumpSpec("RiparianSedge_Dense", GrassFlowersPackRoot + "Grass/Grass 2.png", 1.05f, 1.02f, 1.2f, new Color(0.40f, 0.44f, 0.32f, 1f)),
            new CrossClumpSpec("RiparianSedge_Tall", GrassFlowersPackRoot + "Grass/Grass 3.png", 1.00f, 1.16f, 1.1f, new Color(0.43f, 0.47f, 0.35f, 1f)),
        };

        private static readonly CrossClumpSpec[] WoodlandWildflowerSpecs =
        {
            new CrossClumpSpec("Wildflower_Gold", GrassFlowersPackRoot + "Flower/Grass Flower 1.png", 0.82f, 0.88f, 1.3f, new Color(0.56f, 0.54f, 0.44f, 1f)),
            new CrossClumpSpec("Wildflower_Cornflower", GrassFlowersPackRoot + "Flower/Grass Flower 3.png", 0.74f, 0.82f, 1.1f, new Color(0.52f, 0.54f, 0.56f, 1f)),
            new CrossClumpSpec("Wildflower_MeadowPink", GrassFlowersPackRoot + "Flower/Grass Flower 6.png", 0.76f, 0.78f, 0.85f, new Color(0.56f, 0.52f, 0.50f, 1f)),
            new CrossClumpSpec("Wildflower_Rose", GrassFlowersPackRoot + "Flower/Grass Flower 9.png", 0.88f, 0.72f, 0.75f, new Color(0.54f, 0.50f, 0.48f, 1f)),
        };

        // ---------------------------------------------------------------------
        // Round 2 (512x512m) Placement & Clearance Tuning Constants
        // ---------------------------------------------------------------------

        private const float TerrainEdgeMargin = 6.5f;
        private const float BridgeClearanceTrees = 16.0f;
        private const float BridgeClearanceSaplings = 13.5f;
        private const float BridgeClearanceBushes = 10.8f;
        private const float BridgeClearanceGroundcover = 7.8f;

        // Curated floor storytelling vignette coordinated with ForestAtmospherePropsModule
        private static readonly Vector2 FloorVignetteCenterXZ = new Vector2(-10.5f, 12.5f);
        private static readonly Vector2 FloorDetailCamXZ = new Vector2(-12.3f, 6.7f);

        private const int TargetMaxTrees = 1850;
        private const int TargetMaxSaplings = 620;
        private const int TargetMaxBushes = 1190;
        private const int TargetMaxGroundcover = 4820;

        // Exposed read-only list for downstream inspection if needed
        private static readonly List<Vector3> s_PlacedTreePositions = new List<Vector3>();
        public static IReadOnlyList<Vector3> PlacedTreePositions => s_PlacedTreePositions;

        // ---------------------------------------------------------------------
        // Internal Types
        // ---------------------------------------------------------------------

        private sealed class ValidatedPrefab
        {
            public GameObject Prefab;
            public float Weight;
            public float LocalMinY;
        }

        private sealed class PrefabPool
        {
            public readonly List<ValidatedPrefab> Entries = new List<ValidatedPrefab>();
            public float TotalWeight;

            public bool IsEmpty => Entries.Count == 0;

            public ValidatedPrefab Pick(System.Random rng)
            {
                if (Entries.Count == 0)
                    return null;
                if (Entries.Count == 1)
                    return Entries[0];

                double roll = rng.NextDouble() * TotalWeight;
                float accum = 0f;
                for (int i = 0; i < Entries.Count; i++)
                {
                    accum += Entries[i].Weight;
                    if (roll <= accum)
                        return Entries[i];
                }

                return Entries[Entries.Count - 1];
            }
        }

        private sealed class SpatialHash2D
        {
            private readonly float _cellSize;
            private readonly float _invCellSize;
            private readonly Dictionary<long, List<Vector2>> _cells = new Dictionary<long, List<Vector2>>();

            public SpatialHash2D(float cellSize)
            {
                _cellSize = Mathf.Max(0.5f, cellSize);
                _invCellSize = 1f / _cellSize;
            }

            public void Add(Vector2 pt)
            {
                long key = CellKey(Mathf.FloorToInt(pt.x * _invCellSize), Mathf.FloorToInt(pt.y * _invCellSize));
                if (!_cells.TryGetValue(key, out List<Vector2> list))
                {
                    list = new List<Vector2>(4);
                    _cells[key] = list;
                }
                list.Add(pt);
            }

            public bool HasNeighborWithin(Vector2 pt, float minDist)
            {
                int range = Mathf.CeilToInt(minDist * _invCellSize);
                int cx = Mathf.FloorToInt(pt.x * _invCellSize);
                int cz = Mathf.FloorToInt(pt.y * _invCellSize);
                float sqrMin = minDist * minDist;

                for (int dx = -range; dx <= range; dx++)
                {
                    for (int dz = -range; dz <= range; dz++)
                    {
                        if (!_cells.TryGetValue(CellKey(cx + dx, cz + dz), out List<Vector2> list))
                            continue;

                        for (int i = 0; i < list.Count; i++)
                        {
                            Vector2 other = list[i];
                            float ox = other.x - pt.x;
                            float oz = other.y - pt.y;
                            if (ox * ox + oz * oz < sqrMin)
                                return true;
                        }
                    }
                }

                return false;
            }

            private static long CellKey(int x, int z)
            {
                return ((long)x << 32) ^ (uint)z;
            }
        }

        private struct PlacementStats
        {
            public int Trees;
            public int Saplings;
            public int Bushes;
            public int Grass;
            public int Understory;
            public int Heath;
            public int RiparianReeds;
            public int Wildflowers;
            public int IslandFoliage;
            public int GroundingAdjustments;
            public int SkippedInvalidPrefabs;

            public int TotalGroundcover => Grass + Understory + Heath + RiparianReeds + Wildflowers;
            public int TotalPlaced => Trees + Saplings + Bushes + TotalGroundcover;
        }

        // ---------------------------------------------------------------------
        // Public Entry Point (Matches ForestSceneBuilder Contract)
        // ---------------------------------------------------------------------

        public static void PopulateFoliage(ForestBuildContext ctx)
        {
            if (ctx == null)
                throw new ArgumentNullException(nameof(ctx));

            if (ctx.Terrain == null || ctx.TerrainData == null)
                throw new InvalidOperationException("ForestTerrainModule.BuildTerrain must run before ForestFoliageModule.PopulateFoliage.");

            s_PlacedTreePositions.Clear();

            Transform foliageRoot = ctx.FoliageRoot ?? ctx.GetOrCreateChild(ctx.SceneRoot, "Foliage");
            ClearChildrenImmediate(foliageRoot);

            Transform treesParent = ctx.GetOrCreateChild(foliageRoot, "Trees");
            Transform saplingsParent = ctx.GetOrCreateChild(foliageRoot, "Saplings");
            Transform bushesParent = ctx.GetOrCreateChild(foliageRoot, "Bushes");
            Transform groundcoverParent = ctx.GetOrCreateChild(foliageRoot, "Groundcover");
            Transform grassParent = ctx.GetOrCreateChild(groundcoverParent, "Grass");
            Transform understoryParent = ctx.GetOrCreateChild(groundcoverParent, "Understory");
            Transform heathParent = ctx.GetOrCreateChild(groundcoverParent, "Heath");
            Transform riparianParent = ctx.GetOrCreateChild(groundcoverParent, "RiparianReeds");
            Transform wildflowersParent = ctx.GetOrCreateChild(groundcoverParent, "Wildflowers");

            // Load and validate all existing verified HDRP prefab pools
            var stats = new PlacementStats();
            var skippedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            PrefabPool highCanopyPool = LoadValidatedPool(HighCanopyTreePaths, skippedPaths);
            PrefabPool coreTreePool = LoadValidatedPool(CoreForestTreePaths, skippedPaths);
            PrefabPool deadSnagPool = LoadValidatedPool(DeadSnagTreePaths, skippedPaths);
            PrefabPool specialTreePool = LoadValidatedPool(SpecialCharacterTreePaths, skippedPaths);

            PrefabPool youngTreePool = LoadValidatedPool(YoungTreePaths, skippedPaths);
            PrefabPool smallSaplingPool = LoadValidatedPool(SmallSaplingPaths, skippedPaths);

            PrefabPool hazelPool = LoadValidatedPool(HazelBushPaths, skippedPaths);
            PrefabPool dwarfSmallMedPool = LoadValidatedPool(DwarfPineSmallMedPaths, skippedPaths);
            PrefabPool dwarfBigPool = LoadValidatedPool(DwarfPineBigPaths, skippedPaths);
            PrefabPool rhododendronPool = LoadValidatedPool(RhododendronPaths, skippedPaths);

            PrefabPool grassPool = LoadValidatedPool(GrassPaths, skippedPaths);
            PrefabPool understoryPool = LoadValidatedPool(UnderstoryPlantPaths, skippedPaths);
            PrefabPool heathPool = LoadValidatedPool(HeathPaths, skippedPaths);

            // Build persistent native HDRP/Lit crossed-star prefabs from verified Grass And Flowers Pack 1 PNGs
            string foliageAssetFolder = ctx.EnsureOutputFolder("Foliage");
            PrefabPool riparianReedPool = BuildCrossClumpPool(foliageAssetFolder, RiparianReedSpecs, skippedPaths);
            PrefabPool wildflowerPool = BuildCrossClumpPool(foliageAssetFolder, WoodlandWildflowerSpecs, skippedPaths);
            AssetDatabase.SaveAssets();

            stats.SkippedInvalidPrefabs = skippedPaths.Count;
            if (skippedPaths.Count > 0)
            {
                ctx.BuildLog.Add($"[Foliage] Filtered out {skippedPaths.Count} prefab(s) failing HDRP shader/asset validation: {string.Join(", ", skippedPaths)}");
            }

            if (coreTreePool.IsEmpty)
            {
                throw new InvalidOperationException("[Foliage] No valid HDRP tree prefabs could be loaded from the project.");
            }

            // Deterministic independent PRNG streams per stratum
            int baseSeed = ctx.Seed;
            var treeRng = new System.Random(baseSeed ^ 0x1A2B3C4D);
            var saplingRng = new System.Random(baseSeed ^ 0x2B3C4D5E);
            var bushRng = new System.Random(baseSeed ^ 0x3C4D5E6F);
            var groundRng = new System.Random(baseSeed ^ 0x4D5E6F7A);

            Vector2 noiseOffsetTrees = new Vector2(
                (float)(treeRng.NextDouble() * 500.0 + 71.0),
                (float)(treeRng.NextDouble() * 500.0 + 193.0));
            Vector2 noiseOffsetGround = new Vector2(
                (float)(groundRng.NextDouble() * 500.0 + 311.0),
                (float)(groundRng.NextDouble() * 500.0 + 547.0));

            var treeHash = new SpatialHash2D(8.5f);
            var saplingHash = new SpatialHash2D(4.5f);
            var bushHash = new SpatialHash2D(2.6f);
            var groundHash = new SpatialHash2D(1.5f);

            var placedBushes = new List<Vector3>(TargetMaxBushes);

            // -----------------------------------------------------------------
            // LAYER 1: Canopy & Tall Trees across 512x512m + River Island Crown
            // -----------------------------------------------------------------
            PopulateCanopyTrees(
                treesParent,
                highCanopyPool,
                coreTreePool,
                deadSnagPool,
                specialTreePool,
                treeRng,
                noiseOffsetTrees,
                treeHash,
                ref stats);

            // -----------------------------------------------------------------
            // LAYER 2: Mid-Story Saplings & Young Conifers (Islands, Banks, Ecotones, Gaps)
            // -----------------------------------------------------------------
            PopulateSaplings(
                saplingsParent,
                youngTreePool,
                smallSaplingPool,
                saplingRng,
                noiseOffsetTrees,
                treeHash,
                saplingHash,
                ref stats);

            // -----------------------------------------------------------------
            // LAYER 3: Bushes, Broadleaf Hazels, Rhododendrons & Bluff Dwarf Pines
            // -----------------------------------------------------------------
            PopulateBushes(
                bushesParent,
                hazelPool,
                dwarfSmallMedPool,
                dwarfBigPool,
                rhododendronPool,
                bushRng,
                treeHash,
                saplingHash,
                bushHash,
                placedBushes,
                ref stats);

            // -----------------------------------------------------------------
            // LAYER 4: Dense Groundcover (Grass, Bilberry/Lingonberry, Heath,
            //          Riparian Reeds & Woodland Wildflowers — ~4,600+ clusters)
            // Uses GPU-instanced scene prefabs rather than Terrain DetailPrototypes
            // to keep NM_Foliage's procedural:setupVSPro and HDRP 17 alpha-cutout 100% clean.
            // -----------------------------------------------------------------
            PopulateGroundcover(
                grassParent,
                understoryParent,
                heathParent,
                riparianParent,
                wildflowersParent,
                grassPool,
                understoryPool,
                heathPool,
                riparianReedPool,
                wildflowerPool,
                groundRng,
                noiseOffsetGround,
                treeHash,
                bushHash,
                groundHash,
                placedBushes,
                ref stats);

            ctx.BuildLog.Add(
                $"[Foliage] Placed {stats.TotalPlaced} HDRP prefab instances across 512x512m (seed={ctx.Seed}): " +
                $"Trees={stats.Trees}, Saplings={stats.Saplings}, Bushes={stats.Bushes}, " +
                $"Groundcover={stats.TotalGroundcover} (Grass={stats.Grass}, Understory={stats.Understory}, " +
                $"Heath={stats.Heath}, RiparianReeds={stats.RiparianReeds}, Wildflowers={stats.Wildflowers}), " +
                $"RiverIslandFoliage={stats.IslandFoliage}. " +
                $"GroundingAdjustments={stats.GroundingAdjustments}, SkippedInvalid={stats.SkippedInvalidPrefabs}.");
        }

        // ---------------------------------------------------------------------
        // Layer 1: Canopy & Tall Trees (512x512m Rugged Woodland)
        // ---------------------------------------------------------------------

        private static void PopulateCanopyTrees(
            Transform parent,
            PrefabPool highCanopyPool,
            PrefabPool coreTreePool,
            PrefabPool deadSnagPool,
            PrefabPool specialTreePool,
            System.Random rng,
            Vector2 noiseOffset,
            SpatialHash2D treeHash,
            ref PlacementStats stats)
        {
            Vector3 clearing = ForestTerrainModule.ClearingCenter;
            float clearingR = ForestTerrainModule.ClearingRadius;
            Vector3 pond = ForestTerrainModule.PondCenter;
            Vector3 heroIsland = ForestTerrainModule.RiverIslandCenter;
            Bounds bounds = ForestTerrainModule.Bounds;

            // Pass 1A: Hero Mid-River Island Sculptural Pine Crown (1-2 weathered pines on dry island spine)
            PrefabPool islandTreePool = !specialTreePool.IsEmpty ? specialTreePool : highCanopyPool;
            Vector2[] heroIslandTreeOffsets =
            {
                new Vector2(-2.2f, 0.3f),
                new Vector2(3.6f, -0.4f),
            };
            for (int i = 0; i < heroIslandTreeOffsets.Length && stats.Trees < TargetMaxTrees; i++)
            {
                float x = heroIsland.x + heroIslandTreeOffsets[i].x + NextRange(rng, -0.8f, 0.8f);
                float z = heroIsland.z + heroIslandTreeOffsets[i].y + NextRange(rng, -0.6f, 0.6f);
                if (!CanPlaceOnRiverIsland(x, z, minDryHeightAboveWater: 0.72f, maxSlope: 24f))
                    continue;

                Vector2 pt = new Vector2(x, z);
                if (treeHash.HasNeighborWithin(pt, 4.8f))
                    continue;

                ValidatedPrefab entry = (i == 0 && !specialTreePool.IsEmpty)
                    ? specialTreePool.Pick(rng)
                    : PickFromEither(highCanopyPool, islandTreePool, rng);
                float scale = (i == 0) ? NextRange(rng, 0.72f, 0.86f) : NextRange(rng, 0.62f, 0.76f);

                if (TrySpawnFoliageInstance(
                    entry, parent, x, z, scale,
                    baseSink: 0.28f, slopeSinkFactor: 0.95f, baseSampleRadius: 0.65f,
                    normalAlignWeight: 0f, maxRandomTiltDeg: 2.0f,
                    maxAllowedExtraSink: 1.4f, rng: rng, ref stats, out Vector3 placedPos))
                {
                    treeHash.Add(pt);
                    s_PlacedTreePositions.Add(placedPos);
                    stats.Trees++;
                    stats.IslandFoliage++;
                }
            }

            // Pass 1B: Scenic Central Clearing Rim Framing (48m meadow ringed by soaring high-canopy pines)
            const int rimSlots = 52;
            for (int i = 0; i < rimSlots && stats.Trees < TargetMaxTrees; i++)
            {
                float angle = (i / (float)rimSlots) * Mathf.PI * 2f + NextRange(rng, -0.07f, 0.07f);
                float radius = clearingR + NextRange(rng, 2.2f, 12.5f);
                float x = clearing.x + Mathf.Cos(angle) * radius;
                float z = clearing.z + Mathf.Sin(angle) * radius;

                if (!CanPlaceTallTree(x, z, maxSlope: 30f, out _))
                    continue;

                Vector2 pt = new Vector2(x, z);
                if (treeHash.HasNeighborWithin(pt, 6.4f))
                    continue;

                PrefabPool pool = !highCanopyPool.IsEmpty ? highCanopyPool : coreTreePool;
                ValidatedPrefab entry = pool.Pick(rng);
                float scale = NextRange(rng, 0.84f, 1.12f);

                if (TrySpawnFoliageInstance(
                    entry, parent, x, z, scale,
                    baseSink: 0.28f, slopeSinkFactor: 0.95f, baseSampleRadius: 0.72f,
                    normalAlignWeight: 0f, maxRandomTiltDeg: 2.0f,
                    maxAllowedExtraSink: 1.6f, rng: rng, ref stats, out Vector3 placedPos))
                {
                    treeHash.Add(pt);
                    s_PlacedTreePositions.Add(placedPos);
                    stats.Trees++;
                }
            }

            // Pass 1C: Sculptural Gnarled Character Pines on river bluffs & basin overlooks
            if (!specialTreePool.IsEmpty)
            {
                Vector2[] characterSpots =
                {
                    new Vector2(pond.x + 25.0f, pond.z + 10.0f),     // East river basin overlook
                    new Vector2(pond.x - 4.0f, pond.z - 26.0f),      // South basin bluff
                    new Vector2(clearing.x - 32.0f, clearing.z + 16.0f), // NW clearing knoll
                    new Vector2(-42.0f, -92.0f),                     // SW trail bluff
                    new Vector2(-95.0f, -30.0f),                     // North bank above Hero Island
                    new Vector2(96.0f, -26.0f),                      // East bluff above post-basin riffle
                };

                for (int i = 0; i < characterSpots.Length && stats.Trees < TargetMaxTrees; i++)
                {
                    Vector2 spot = characterSpots[i] + new Vector2(NextRange(rng, -3.5f, 3.5f), NextRange(rng, -3.5f, 3.5f));
                    if (!CanPlaceTallTree(spot.x, spot.y, maxSlope: 26f, out _))
                        continue;
                    if (treeHash.HasNeighborWithin(spot, 6.2f))
                        continue;

                    ValidatedPrefab entry = specialTreePool.Pick(rng);
                    float scale = NextRange(rng, 0.86f, 1.08f);

                    if (TrySpawnFoliageInstance(
                        entry, parent, spot.x, spot.y, scale,
                        baseSink: 0.30f, slopeSinkFactor: 1.10f, baseSampleRadius: 0.78f,
                        normalAlignWeight: 0f, maxRandomTiltDeg: 1.8f,
                        maxAllowedExtraSink: 1.9f, rng: rng, ref stats, out Vector3 placedPos))
                    {
                        treeHash.Add(spot);
                        s_PlacedTreePositions.Add(placedPos);
                        stats.Trees++;
                    }
                }
            }

            // Pass 1D: Stratified Rugged Woodland Groves across full 512x512m map
            // 9.4m cell step generates ~2,700 stratified jittered cells for natural non-grid canopy
            const float cellStep = 9.4f;
            float minX = bounds.min.x + TerrainEdgeMargin;
            float maxX = bounds.max.x - TerrainEdgeMargin;
            float minZ = bounds.min.z + TerrainEdgeMargin;
            float maxZ = bounds.max.z - TerrainEdgeMargin;

            var candidates = new List<Vector2>(2800);
            for (float gx = minX; gx < maxX; gx += cellStep)
            {
                for (float gz = minZ; gz < maxZ; gz += cellStep)
                {
                    float jx = Mathf.Clamp(gx + NextRange(rng, 0.55f, cellStep - 0.55f), minX, maxX);
                    float jz = Mathf.Clamp(gz + NextRange(rng, 0.55f, cellStep - 0.55f), minZ, maxZ);
                    candidates.Add(new Vector2(jx, jz));
                }
            }
            Shuffle(candidates, rng);

            float halfExtent = bounds.extents.x;
            for (int i = 0; i < candidates.Count && stats.Trees < TargetMaxTrees - 280; i++)
            {
                Vector2 pt = candidates[i];
                if (!CanPlaceTallTree(pt.x, pt.y, maxSlope: 33f, out float densityMask))
                    continue;

                float groveVal = Fbm2D(pt.x * 0.022f + noiseOffset.x, pt.y * 0.022f + noiseOffset.y, 3);
                float edgeRatio = Mathf.Max(Mathf.Abs(pt.x), Mathf.Abs(pt.y)) / halfExtent;
                float bluffMask = ForestTerrainModule.GetRockyBluffMask(pt.x, pt.y);

                // Slightly thin tall trunks right on raw rocky crags so boulders & cliffs read heroically
                float cragThinning = 1f - bluffMask * 0.35f;
                float effectiveDensity = Mathf.Clamp01((0.30f + densityMask * (0.72f + groveVal * 0.42f) + (edgeRatio > 0.62f ? 0.25f : 0f)) * cragThinning);

                if (rng.NextDouble() > effectiveDensity)
                    continue;

                float distPath = ForestTerrainModule.DistanceToPath(pt.x, pt.y);
                float distClear = ForestTerrainModule.DistanceToClearingCenter(pt.x, pt.y);
                float riverBank = ForestTerrainModule.GetRiverBankFactor(pt.x, pt.y);
                bool nearOpenArea = distPath < 13f || distClear < clearingR + 12f || riverBank > 0.45f;
                bool inPrimeZone = Mathf.Abs(pt.x) < 155f && Mathf.Abs(pt.y) < 155f;

                float minSpacing;
                if (edgeRatio > 0.72f)
                    minSpacing = NextRange(rng, 6.2f, 7.6f);
                else if (nearOpenArea)
                    minSpacing = NextRange(rng, 7.0f, 8.8f);
                else if (inPrimeZone)
                    minSpacing = NextRange(rng, 6.2f, 8.2f);
                else
                    minSpacing = NextRange(rng, 7.8f, 10.0f);

                if (treeHash.HasNeighborWithin(pt, minSpacing))
                    continue;

                ValidatedPrefab entry = ChooseCanopyTreePrefab(
                    edgeRatio, nearOpenArea, bluffMask, highCanopyPool, coreTreePool, deadSnagPool, rng);

                float scale = edgeRatio > 0.70f
                    ? NextRange(rng, 0.98f, 1.32f)
                    : (nearOpenArea ? NextRange(rng, 0.84f, 1.14f) : NextRange(rng, 0.86f, 1.24f));

                if (TrySpawnFoliageInstance(
                    entry, parent, pt.x, pt.y, scale,
                    baseSink: 0.28f, slopeSinkFactor: 1.02f, baseSampleRadius: 0.78f,
                    normalAlignWeight: 0f, maxRandomTiltDeg: 2.5f,
                    maxAllowedExtraSink: 1.9f, rng: rng, ref stats, out Vector3 placedPos))
                {
                    treeHash.Add(pt);
                    s_PlacedTreePositions.Add(placedPos);
                    stats.Trees++;
                }
            }

            // Pass 1E: Dense Interior Grove Fill & 512m Perimeter Alpine Ridge Curtain
            const int fillAttempts = 1450;
            for (int i = 0; i < fillAttempts && stats.Trees < TargetMaxTrees; i++)
            {
                float x;
                float z;
                bool isRimFill = i < 950;
                if (isRimFill)
                {
                    if (rng.NextDouble() < 0.5)
                    {
                        x = (rng.NextDouble() < 0.5 ? -1f : 1f) * NextRange(rng, halfExtent * 0.68f, halfExtent - TerrainEdgeMargin);
                        z = NextRange(rng, minZ, maxZ);
                    }
                    else
                    {
                        x = NextRange(rng, minX, maxX);
                        z = (rng.NextDouble() < 0.5 ? -1f : 1f) * NextRange(rng, halfExtent * 0.68f, halfExtent - TerrainEdgeMargin);
                    }
                }
                else
                {
                    // Extra dense core woodland groves around inner trail/river vistas
                    x = NextRange(rng, -155f, 155f);
                    z = NextRange(rng, -155f, 155f);
                }

                if (!CanPlaceTallTree(x, z, maxSlope: 35f, out _))
                    continue;

                Vector2 pt = new Vector2(x, z);
                float spacing = isRimFill ? 6.0f : 6.4f;
                if (treeHash.HasNeighborWithin(pt, spacing))
                    continue;

                ValidatedPrefab entry = coreTreePool.Pick(rng);
                float scale = isRimFill ? NextRange(rng, 1.00f, 1.34f) : NextRange(rng, 0.85f, 1.20f);

                if (TrySpawnFoliageInstance(
                    entry, parent, x, z, scale,
                    baseSink: 0.30f, slopeSinkFactor: 1.05f, baseSampleRadius: 0.82f,
                    normalAlignWeight: 0f, maxRandomTiltDeg: 2.3f,
                    maxAllowedExtraSink: 2.0f, rng: rng, ref stats, out Vector3 placedPos))
                {
                    treeHash.Add(pt);
                    s_PlacedTreePositions.Add(placedPos);
                    stats.Trees++;
                }
            }
        }

        private static ValidatedPrefab ChooseCanopyTreePrefab(
            float edgeRatio,
            bool nearOpenArea,
            float bluffMask,
            PrefabPool highCanopyPool,
            PrefabPool coreTreePool,
            PrefabPool deadSnagPool,
            System.Random rng)
        {
            // Sparse old-growth dead snags (~4% on rugged bluffs & deep interior woods)
            double snagChance = bluffMask > 0.35f ? 0.065 : 0.032;
            if (!deadSnagPool.IsEmpty && !nearOpenArea && edgeRatio > 0.25f && rng.NextDouble() < snagChance)
            {
                return deadSnagPool.Pick(rng);
            }

            if (!highCanopyPool.IsEmpty && nearOpenArea && rng.NextDouble() < 0.72)
            {
                return highCanopyPool.Pick(rng);
            }

            return coreTreePool.Pick(rng);
        }

        // ---------------------------------------------------------------------
        // Layer 2: Mid-Story Saplings & Young Conifers
        // ---------------------------------------------------------------------

        private static void PopulateSaplings(
            Transform parent,
            PrefabPool youngTreePool,
            PrefabPool smallSaplingPool,
            System.Random rng,
            Vector2 noiseOffset,
            SpatialHash2D treeHash,
            SpatialHash2D saplingHash,
            ref PlacementStats stats)
        {
            if (youngTreePool.IsEmpty && smallSaplingPool.IsEmpty)
                return;

            Vector3 clearing = ForestTerrainModule.ClearingCenter;
            float clearingR = ForestTerrainModule.ClearingRadius;
            Vector3 pond = ForestTerrainModule.PondCenter;
            float pondR = ForestTerrainModule.PondRadius;
            Bounds bounds = ForestTerrainModule.Bounds;

            // Pass 2A: Emergent River Island Young Pines & Saplings (both Hero & Secondary Islands!)
            PlaceRiverIslandSaplings(ForestTerrainModule.RiverIslandCenter, 10.5f, 4.2f, 5, parent, youngTreePool, smallSaplingPool, rng, treeHash, saplingHash, ref stats);
            PlaceRiverIslandSaplings(ForestTerrainModule.SecondaryIslandCenter, 6.8f, 2.8f, 3, parent, youngTreePool, smallSaplingPool, rng, treeHash, saplingHash, ref stats);

            // Pass 2B: Riparian Riverbanks, Basin Shores, Clearing Ecotone & Winding Trail Flanks
            const int edgeAttempts = 640;
            for (int i = 0; i < edgeAttempts && stats.Saplings < 260; i++)
            {
                float x;
                float z;
                bool useSmall;

                if (i < 170)
                {
                    // Clearing ecotone step-down
                    float angle = NextRange(rng, 0f, Mathf.PI * 2f);
                    float radius = clearingR + NextRange(rng, -1.5f, 15.0f);
                    x = clearing.x + Mathf.Cos(angle) * radius;
                    z = clearing.z + Mathf.Sin(angle) * radius;
                    useSmall = radius < clearingR + 3.5f || rng.NextDouble() < 0.60;
                }
                else if (i < 350)
                {
                    // Winding 512m dirt trail flanks
                    float t = NextRange(rng, 0.03f, 0.97f);
                    Vector3 pathPt = ForestTerrainModule.GetPathPoint(t);
                    Vector3 tangent = ForestTerrainModule.GetPathTangent(t);
                    Vector3 side = new Vector3(-tangent.z, 0f, tangent.x);
                    float sideSign = rng.NextDouble() < 0.5 ? -1f : 1f;
                    float offset = NextRange(rng, ForestTerrainModule.PathHalfWidth + 2.6f, ForestTerrainModule.PathHalfWidth + 13.0f);
                    x = pathPt.x + side.x * sideSign * offset;
                    z = pathPt.z + side.z * sideSign * offset;
                    useSmall = offset < ForestTerrainModule.PathHalfWidth + 5.5f || rng.NextDouble() < 0.55;
                }
                else if (i < 550)
                {
                    // Varied meandering riverbanks using local river half-width
                    float t = NextRange(rng, 0.04f, 0.96f);
                    Vector3 riverPt = ForestTerrainModule.GetCreekPoint(t);
                    Vector3 tangent = ForestTerrainModule.GetCreekTangent(t);
                    Vector3 side = new Vector3(-tangent.z, 0f, tangent.x);
                    float sideSign = rng.NextDouble() < 0.5 ? -1f : 1f;
                    float localHalfW = ForestTerrainModule.GetRiverHalfWidthAt(t);
                    float offset = localHalfW + NextRange(rng, 2.8f, 12.5f);
                    x = riverPt.x + side.x * sideSign * offset;
                    z = riverPt.z + side.z * sideSign * offset;
                    useSmall = rng.NextDouble() < 0.65;
                }
                else
                {
                    // Scenic river basin rim
                    float ang = NextRange(rng, 0f, Mathf.PI * 2f);
                    float r = pondR + NextRange(rng, 2.8f, 12.5f);
                    x = pond.x + Mathf.Cos(ang) * r;
                    z = pond.z + Mathf.Sin(ang) * r;
                    useSmall = rng.NextDouble() < 0.62;
                }

                if (!CanPlaceSapling(x, z, maxSlope: 32f))
                    continue;

                Vector2 pt = new Vector2(x, z);
                if (treeHash.HasNeighborWithin(pt, 3.0f) || saplingHash.HasNeighborWithin(pt, 2.9f))
                    continue;

                ValidatedPrefab entry = PickFromEither(useSmall ? smallSaplingPool : youngTreePool,
                    useSmall ? youngTreePool : smallSaplingPool, rng);
                float scale = NextRange(rng, 0.80f, 1.22f);

                if (TrySpawnFoliageInstance(
                    entry, parent, x, z, scale,
                    baseSink: 0.16f, slopeSinkFactor: 0.62f, baseSampleRadius: 0.48f,
                    normalAlignWeight: 0.08f, maxRandomTiltDeg: 3.6f,
                    maxAllowedExtraSink: 1.15f, rng: rng, ref stats, out _))
                {
                    saplingHash.Add(pt);
                    stats.Saplings++;
                }
            }

            // Pass 2C: Rugged Woodland Understory & Bluff-Shoulder Saplings across 512x512m
            const int gapAttempts = 1500;
            float minX = bounds.min.x + TerrainEdgeMargin + 4f;
            float maxX = bounds.max.x - TerrainEdgeMargin - 4f;
            float minZ = bounds.min.z + TerrainEdgeMargin + 4f;
            float maxZ = bounds.max.z - TerrainEdgeMargin - 4f;

            for (int i = 0; i < gapAttempts && stats.Saplings < TargetMaxSaplings; i++)
            {
                // 65% concentrated in inner 320x320m scenic corridor, 35% spanning outer rugged hills
                float x;
                float z;
                if (i < 950)
                {
                    x = NextRange(rng, -162f, 162f);
                    z = NextRange(rng, -162f, 162f);
                }
                else
                {
                    x = NextRange(rng, minX, maxX);
                    z = NextRange(rng, minZ, maxZ);
                }

                if (!CanPlaceSapling(x, z, maxSlope: 34f))
                    continue;

                float clusterNoise = Fbm2D(x * 0.032f + noiseOffset.y, z * 0.032f + noiseOffset.x, 3);
                if (clusterNoise < 0.34f && rng.NextDouble() < 0.55)
                    continue;

                Vector2 pt = new Vector2(x, z);
                if (treeHash.HasNeighborWithin(pt, 3.0f) || saplingHash.HasNeighborWithin(pt, 3.5f))
                    continue;

                bool useSmall = rng.NextDouble() < 0.58;
                ValidatedPrefab entry = PickFromEither(useSmall ? smallSaplingPool : youngTreePool,
                    useSmall ? youngTreePool : smallSaplingPool, rng);
                float scale = NextRange(rng, 0.78f, 1.24f);

                if (TrySpawnFoliageInstance(
                    entry, parent, x, z, scale,
                    baseSink: 0.16f, slopeSinkFactor: 0.62f, baseSampleRadius: 0.48f,
                    normalAlignWeight: 0.08f, maxRandomTiltDeg: 3.8f,
                    maxAllowedExtraSink: 1.15f, rng: rng, ref stats, out _))
                {
                    saplingHash.Add(pt);
                    stats.Saplings++;
                }
            }
        }

        private static void PlaceRiverIslandSaplings(
            Vector3 islandCenter,
            float spreadX,
            float spreadZ,
            int maxCount,
            Transform parent,
            PrefabPool youngTreePool,
            PrefabPool smallSaplingPool,
            System.Random rng,
            SpatialHash2D treeHash,
            SpatialHash2D saplingHash,
            ref PlacementStats stats)
        {
            int placed = 0;
            for (int attempt = 0; attempt < maxCount * 10 && placed < maxCount && stats.Saplings < TargetMaxSaplings; attempt++)
            {
                float x = islandCenter.x + NextRange(rng, -spreadX, spreadX);
                float z = islandCenter.z + NextRange(rng, -spreadZ, spreadZ);

                if (!CanPlaceOnRiverIsland(x, z, minDryHeightAboveWater: 0.50f, maxSlope: 26f))
                    continue;

                Vector2 pt = new Vector2(x, z);
                if (treeHash.HasNeighborWithin(pt, 2.3f) || saplingHash.HasNeighborWithin(pt, 2.0f))
                    continue;

                bool useSmall = placed >= 2 || rng.NextDouble() < 0.65;
                ValidatedPrefab entry = PickFromEither(useSmall ? smallSaplingPool : youngTreePool,
                    useSmall ? youngTreePool : smallSaplingPool, rng);
                float scale = NextRange(rng, 0.72f, 1.05f);

                if (TrySpawnFoliageInstance(
                    entry, parent, x, z, scale,
                    baseSink: 0.16f, slopeSinkFactor: 0.60f, baseSampleRadius: 0.45f,
                    normalAlignWeight: 0.10f, maxRandomTiltDeg: 3.5f,
                    maxAllowedExtraSink: 1.0f, rng: rng, ref stats, out _))
                {
                    saplingHash.Add(pt);
                    stats.Saplings++;
                    stats.IslandFoliage++;
                    placed++;
                }
            }
        }

        // ---------------------------------------------------------------------
        // Layer 3: Bushes, Broadleaf Hazels, Rhododendrons & Bluff Dwarf Pines
        // ---------------------------------------------------------------------

        private static void PopulateBushes(
            Transform parent,
            PrefabPool hazelPool,
            PrefabPool dwarfSmallMedPool,
            PrefabPool dwarfBigPool,
            PrefabPool rhododendronPool,
            System.Random rng,
            SpatialHash2D treeHash,
            SpatialHash2D saplingHash,
            SpatialHash2D bushHash,
            List<Vector3> placedBushes,
            ref PlacementStats stats)
        {
            if (hazelPool.IsEmpty && dwarfSmallMedPool.IsEmpty && dwarfBigPool.IsEmpty && rhododendronPool.IsEmpty)
                return;

            Vector3 clearing = ForestTerrainModule.ClearingCenter;
            float clearingR = ForestTerrainModule.ClearingRadius;
            Vector3 pond = ForestTerrainModule.PondCenter;
            float pondR = ForestTerrainModule.PondRadius;
            Bounds bounds = ForestTerrainModule.Bounds;

            // Pass 3A: Emergent River Island Shrubs + Hero Island Reach Focal Banks (x=-94..-44, z=-82..-42)
            PlaceRiverIslandBushes(ForestTerrainModule.RiverIslandCenter, 12.0f, 5.0f, 18, parent, hazelPool, dwarfSmallMedPool, rhododendronPool, rng, treeHash, saplingHash, bushHash, placedBushes, ref stats);
            PlaceRiverIslandBushes(ForestTerrainModule.SecondaryIslandCenter, 8.0f, 3.6f, 9, parent, hazelPool, dwarfSmallMedPool, rhododendronPool, rng, treeHash, saplingHash, bushHash, placedBushes, ref stats);

            // Focal lush shrub clusters gripping BOTH banks of the Hero Island reach (for PreviewCam_RiverDetail)
            for (int i = 0; i < 64 && stats.Bushes < 60; i++)
            {
                float x = NextRange(rng, -92f, -44f);
                float z = NextRange(rng, -80f, -42f);

                // Only target dry riverbanks right along the Hero Island reach
                if (ForestTerrainModule.GetRiverBankFactor(x, z) < 0.25f)
                    continue;
                // Keep SW riverbank camera lens zone open
                if (x < -82f && z < -62f)
                    continue;
                if (!CanPlaceBush(x, z, maxSlope: 36f))
                    continue;

                Vector2 pt = new Vector2(x, z);
                if (treeHash.HasNeighborWithin(pt, 1.4f) || saplingHash.HasNeighborWithin(pt, 1.15f) || bushHash.HasNeighborWithin(pt, 1.45f))
                    continue;

                float cutBank = ForestTerrainModule.GetRiverCutBankFactor(x, z);
                double roll = rng.NextDouble();
                ValidatedPrefab entry = cutBank > 0.25f
                    ? (roll < 0.55 ? PickFromEither(dwarfSmallMedPool, dwarfBigPool, rng) : PickFromEither(hazelPool, rhododendronPool, rng))
                    : (roll < 0.50 ? PickFromEither(hazelPool, dwarfSmallMedPool, rng) : PickFromEither(rhododendronPool, dwarfSmallMedPool, rng));

                float scale = NextRange(rng, 0.82f, 1.22f);
                if (TrySpawnFoliageInstance(
                    entry, parent, x, z, scale,
                    baseSink: 0.16f, slopeSinkFactor: 0.72f, baseSampleRadius: 0.90f,
                    normalAlignWeight: 0.38f, maxRandomTiltDeg: 3.0f,
                    maxAllowedExtraSink: 1.15f, rng: rng, ref stats, out Vector3 placedPos))
                {
                    bushHash.Add(pt);
                    placedBushes.Add(placedPos);
                    stats.Bushes++;
                }
            }

            // Soft lush shrub backdrop behind the (-10.5, 12.5) floor storytelling vignette (north/west arc only)
            for (int i = 0; i < 16 && stats.Bushes < 68; i++)
            {
                float ang = NextRange(rng, 0.20f, 2.75f); // N/NW/NE backdrop arc behind fallen log & boulder
                float dist = NextRange(rng, 5.2f, 9.2f);
                float x = FloorVignetteCenterXZ.x + Mathf.Cos(ang) * dist;
                float z = FloorVignetteCenterXZ.y + Mathf.Sin(ang) * dist;

                if (!CanPlaceBush(x, z, maxSlope: 30f))
                    continue;

                Vector2 pt = new Vector2(x, z);
                if (treeHash.HasNeighborWithin(pt, 1.5f) || bushHash.HasNeighborWithin(pt, 1.7f))
                    continue;

                ValidatedPrefab entry = rng.NextDouble() < 0.55
                    ? PickFromEither(hazelPool, dwarfSmallMedPool, rng)
                    : PickFromEither(rhododendronPool, dwarfSmallMedPool, rng);

                float scale = NextRange(rng, 0.78f, 1.08f);
                if (TrySpawnFoliageInstance(
                    entry, parent, x, z, scale,
                    baseSink: 0.14f, slopeSinkFactor: 0.65f, baseSampleRadius: 0.85f,
                    normalAlignWeight: 0.34f, maxRandomTiltDeg: 3.0f,
                    maxAllowedExtraSink: 1.0f, rng: rng, ref stats, out Vector3 placedPos))
                {
                    bushHash.Add(pt);
                    placedBushes.Add(placedPos);
                    stats.Bushes++;
                }
            }

            // Pass 3B: Thick Riparian Riverbank & Basin Shrub Groves (differentiates gentle point-bars vs rocky cut-banks!)
            const int riparianPockets = 96;
            for (int i = 0; i < riparianPockets && stats.Bushes < 390; i++)
            {
                Vector2 center;
                if (i < 68)
                {
                    float t = Mathf.Lerp(0.03f, 0.97f, (i + NextRange(rng, 0.1f, 0.9f)) / 68f);
                    Vector3 riverPt = ForestTerrainModule.GetCreekPoint(t);
                    Vector3 tangent = ForestTerrainModule.GetCreekTangent(t);
                    Vector3 side = new Vector3(-tangent.z, 0f, tangent.x);
                    float s = (i % 2 == 0) ? 1f : -1f;
                    float localHalfW = ForestTerrainModule.GetRiverHalfWidthAt(t);
                    float dist = localHalfW + NextRange(rng, 1.8f, 9.0f);
                    center = new Vector2(riverPt.x + side.x * s * dist, riverPt.z + side.z * s * dist);
                }
                else
                {
                    float ang = NextRange(rng, 0f, Mathf.PI * 2f);
                    float r = pondR + NextRange(rng, 1.8f, 10.0f);
                    center = new Vector2(pond.x + Mathf.Cos(ang) * r, pond.z + Mathf.Sin(ang) * r);
                }

                int pocketSize = 2 + rng.Next(4); // 2-5 riparian shrubs per organic grove
                for (int k = 0; k < pocketSize && stats.Bushes < 390; k++)
                {
                    float a = NextRange(rng, 0f, Mathf.PI * 2f);
                    float r = NextRange(rng, 0.25f, 4.2f);
                    float x = center.x + Mathf.Cos(a) * r;
                    float z = center.y + Mathf.Sin(a) * r;

                    if (!CanPlaceBush(x, z, maxSlope: 35f))
                        continue;

                    Vector2 pt = new Vector2(x, z);
                    if (treeHash.HasNeighborWithin(pt, 1.5f) || saplingHash.HasNeighborWithin(pt, 1.2f) || bushHash.HasNeighborWithin(pt, 1.5f))
                        continue;

                    // Ecological adaptation: outer steep cut-banks get gripping dwarf pines; gentle inner point-bars get broadleaf hazel & rhododendron!
                    float cutBank = ForestTerrainModule.GetRiverCutBankFactor(x, z);
                    double roll = rng.NextDouble();
                    ValidatedPrefab entry;
                    if (cutBank > 0.28f)
                    {
                        entry = roll < 0.68
                            ? PickFromEither(dwarfSmallMedPool, dwarfBigPool, rng)
                            : PickFromEither(hazelPool, rhododendronPool, rng);
                    }
                    else
                    {
                        if (roll < 0.48 && !hazelPool.IsEmpty)
                            entry = hazelPool.Pick(rng);
                        else if (roll < 0.78 && !rhododendronPool.IsEmpty)
                            entry = rhododendronPool.Pick(rng);
                        else
                            entry = PickFromEither(dwarfSmallMedPool, hazelPool, rng);
                    }

                    float scale = NextRange(rng, 0.84f, 1.24f);
                    if (TrySpawnFoliageInstance(
                        entry, parent, x, z, scale,
                        baseSink: 0.16f, slopeSinkFactor: 0.72f, baseSampleRadius: 0.92f,
                        normalAlignWeight: 0.38f, maxRandomTiltDeg: 3.0f,
                        maxAllowedExtraSink: 1.15f, rng: rng, ref stats, out Vector3 placedPos))
                    {
                        bushHash.Add(pt);
                        placedBushes.Add(placedPos);
                        stats.Bushes++;
                    }
                }
            }

            // Pass 3C: Tree-Trunk Understory Clusters (1-2 shrubs nestled around mature trunks in inner 340m)
            for (int i = 0; i < s_PlacedTreePositions.Count && stats.Bushes < 650; i++)
            {
                Vector3 treePos = s_PlacedTreePositions[i];
                if (Mathf.Abs(treePos.x) > 175f || Mathf.Abs(treePos.z) > 175f)
                    continue;

                if (rng.NextDouble() > 0.44)
                    continue;

                int clusterCount = rng.NextDouble() < 0.42 ? 2 : 1;
                for (int c = 0; c < clusterCount && stats.Bushes < 650; c++)
                {
                    float ang = NextRange(rng, 0f, Mathf.PI * 2f);
                    float dist = NextRange(rng, 1.85f, 4.4f);
                    float x = treePos.x + Mathf.Cos(ang) * dist;
                    float z = treePos.z + Mathf.Sin(ang) * dist;

                    if (!CanPlaceBush(x, z, maxSlope: 33f))
                        continue;

                    Vector2 pt = new Vector2(x, z);
                    if (treeHash.HasNeighborWithin(pt, 1.45f) || bushHash.HasNeighborWithin(pt, 1.65f))
                        continue;

                    double pick = rng.NextDouble();
                    ValidatedPrefab entry;
                    if (pick < 0.50 && !dwarfSmallMedPool.IsEmpty)
                        entry = dwarfSmallMedPool.Pick(rng);
                    else if (pick < 0.82 && !hazelPool.IsEmpty)
                        entry = hazelPool.Pick(rng);
                    else
                        entry = PickFromEither(rhododendronPool, dwarfSmallMedPool, rng) ?? hazelPool.Pick(rng);

                    float scale = NextRange(rng, 0.80f, 1.20f);
                    if (TrySpawnFoliageInstance(
                        entry, parent, x, z, scale,
                        baseSink: 0.15f, slopeSinkFactor: 0.70f, baseSampleRadius: 0.90f,
                        normalAlignWeight: 0.36f, maxRandomTiltDeg: 3.0f,
                        maxAllowedExtraSink: 1.1f, rng: rng, ref stats, out Vector3 placedPos))
                    {
                        bushHash.Add(pt);
                        placedBushes.Add(placedPos);
                        stats.Bushes++;
                    }
                }
            }

            // Pass 3D: Clearing Rim & Full 512m Winding Trail-Border Shrub Pockets
            const int trailAndClearingAttempts = 420;
            for (int i = 0; i < trailAndClearingAttempts && stats.Bushes < 910; i++)
            {
                float x;
                float z;
                if (i < 130)
                {
                    // Clearing perimeter pockets
                    float ang = NextRange(rng, 0f, Mathf.PI * 2f);
                    float r = clearingR + NextRange(rng, -2.5f, 9.5f);
                    x = clearing.x + Mathf.Cos(ang) * r;
                    z = clearing.z + Mathf.Sin(ang) * r;
                }
                else
                {
                    // Full winding dirt trail borders
                    float t = NextRange(rng, 0.02f, 0.98f);
                    Vector3 pathPt = ForestTerrainModule.GetPathPoint(t);
                    Vector3 tangent = ForestTerrainModule.GetPathTangent(t);
                    Vector3 side = new Vector3(-tangent.z, 0f, tangent.x);
                    float sideSign = (i % 2 == 0) ? 1f : -1f;
                    float offset = ForestTerrainModule.PathHalfWidth + NextRange(rng, 1.55f, 8.0f);
                    x = pathPt.x + side.x * sideSign * offset;
                    z = pathPt.z + side.z * sideSign * offset;
                }

                if (!CanPlaceBush(x, z, maxSlope: 32f))
                    continue;

                Vector2 pt = new Vector2(x, z);
                if (treeHash.HasNeighborWithin(pt, 1.5f) || bushHash.HasNeighborWithin(pt, 1.75f))
                    continue;

                double roll = rng.NextDouble();
                ValidatedPrefab entry;
                if (roll < 0.42 && !hazelPool.IsEmpty)
                    entry = hazelPool.Pick(rng);
                else if (roll < 0.76 && !dwarfSmallMedPool.IsEmpty)
                    entry = dwarfSmallMedPool.Pick(rng);
                else
                    entry = PickFromEither(rhododendronPool, dwarfSmallMedPool, rng) ?? hazelPool.Pick(rng);

                float scale = NextRange(rng, 0.80f, 1.18f);
                if (TrySpawnFoliageInstance(
                    entry, parent, x, z, scale,
                    baseSink: 0.14f, slopeSinkFactor: 0.68f, baseSampleRadius: 0.88f,
                    normalAlignWeight: 0.36f, maxRandomTiltDeg: 3.0f,
                    maxAllowedExtraSink: 1.05f, rng: rng, ref stats, out Vector3 placedPos))
                {
                    bushHash.Add(pt);
                    placedBushes.Add(placedPos);
                    stats.Bushes++;
                }
            }

            // Pass 3E: Rugged Rocky Bluffs, Crag Shoulders & Outer Hillside Dwarf Pines
            const int bluffAttempts = 700;
            for (int i = 0; i < bluffAttempts && stats.Bushes < TargetMaxBushes; i++)
            {
                float x = NextRange(rng, bounds.min.x + 12f, bounds.max.x - 12f);
                float z = NextRange(rng, bounds.min.z + 12f, bounds.max.z - 12f);

                if (!CanPlaceBush(x, z, maxSlope: 38f))
                    continue;

                float bluffMask = ForestTerrainModule.GetRockyBluffMask(x, z);
                float steepness = ForestTerrainModule.GetSteepness(x, z);
                if (bluffMask < 0.15f && steepness < 14f && rng.NextDouble() < 0.55)
                    continue;

                Vector2 pt = new Vector2(x, z);
                if (treeHash.HasNeighborWithin(pt, 1.9f) || bushHash.HasNeighborWithin(pt, 2.3f))
                    continue;

                ValidatedPrefab entry = (steepness >= 15f || bluffMask > 0.30f)
                    ? (PickFromEither(dwarfBigPool, dwarfSmallMedPool, rng) ?? hazelPool.Pick(rng))
                    : (rng.NextDouble() < 0.55
                        ? PickFromEither(dwarfSmallMedPool, hazelPool, rng)
                        : PickFromEither(hazelPool, rhododendronPool, rng));

                float scale = NextRange(rng, 0.86f, 1.26f);
                if (TrySpawnFoliageInstance(
                    entry, parent, x, z, scale,
                    baseSink: 0.18f, slopeSinkFactor: 0.85f, baseSampleRadius: 1.20f,
                    normalAlignWeight: 0.44f, maxRandomTiltDeg: 3.0f,
                    maxAllowedExtraSink: 1.35f, rng: rng, ref stats, out Vector3 placedPos))
                {
                    bushHash.Add(pt);
                    placedBushes.Add(placedPos);
                    stats.Bushes++;
                }
            }
        }

        private static void PlaceRiverIslandBushes(
            Vector3 islandCenter,
            float spreadX,
            float spreadZ,
            int maxCount,
            Transform parent,
            PrefabPool hazelPool,
            PrefabPool dwarfSmallMedPool,
            PrefabPool rhododendronPool,
            System.Random rng,
            SpatialHash2D treeHash,
            SpatialHash2D saplingHash,
            SpatialHash2D bushHash,
            List<Vector3> placedBushes,
            ref PlacementStats stats)
        {
            int placed = 0;
            for (int attempt = 0; attempt < maxCount * 10 && placed < maxCount && stats.Bushes < TargetMaxBushes; attempt++)
            {
                float x = islandCenter.x + NextRange(rng, -spreadX, spreadX);
                float z = islandCenter.z + NextRange(rng, -spreadZ, spreadZ);

                if (!CanPlaceOnRiverIsland(x, z, minDryHeightAboveWater: 0.34f, maxSlope: 30f))
                    continue;

                Vector2 pt = new Vector2(x, z);
                if (treeHash.HasNeighborWithin(pt, 1.4f) || saplingHash.HasNeighborWithin(pt, 1.1f) || bushHash.HasNeighborWithin(pt, 1.35f))
                    continue;

                double roll = rng.NextDouble();
                ValidatedPrefab entry;
                if (roll < 0.45 && !hazelPool.IsEmpty)
                    entry = hazelPool.Pick(rng);
                else if (roll < 0.78 && !rhododendronPool.IsEmpty)
                    entry = rhododendronPool.Pick(rng);
                else
                    entry = PickFromEither(dwarfSmallMedPool, hazelPool, rng);

                float scale = NextRange(rng, 0.78f, 1.14f);
                if (TrySpawnFoliageInstance(
                    entry, parent, x, z, scale,
                    baseSink: 0.14f, slopeSinkFactor: 0.65f, baseSampleRadius: 0.80f,
                    normalAlignWeight: 0.35f, maxRandomTiltDeg: 3.0f,
                    maxAllowedExtraSink: 1.0f, rng: rng, ref stats, out Vector3 placedPos))
                {
                    bushHash.Add(pt);
                    placedBushes.Add(placedPos);
                    stats.Bushes++;
                    stats.IslandFoliage++;
                    placed++;
                }
            }
        }

        // ---------------------------------------------------------------------
        // Layer 4: Dense Groundcover (~4,600+ Clusters across 512x512m)
        // ---------------------------------------------------------------------

        private static void PopulateGroundcover(
            Transform grassParent,
            Transform understoryParent,
            Transform heathParent,
            Transform riparianParent,
            Transform wildflowersParent,
            PrefabPool grassPool,
            PrefabPool understoryPool,
            PrefabPool heathPool,
            PrefabPool riparianReedPool,
            PrefabPool wildflowerPool,
            System.Random rng,
            Vector2 noiseOffset,
            SpatialHash2D treeHash,
            SpatialHash2D bushHash,
            SpatialHash2D groundHash,
            List<Vector3> placedBushes,
            ref PlacementStats stats)
        {
            if (grassPool.IsEmpty && understoryPool.IsEmpty && heathPool.IsEmpty && riparianReedPool.IsEmpty && wildflowerPool.IsEmpty)
                return;

            Vector3 clearing = ForestTerrainModule.ClearingCenter;
            float clearingR = ForestTerrainModule.ClearingRadius;
            Vector3 pond = ForestTerrainModule.PondCenter;
            float pondR = ForestTerrainModule.PondRadius;

            // Pass 4A: Curated Forest-Floor Vignette Framing (for PreviewCam_ForestFloorDetail!)
            // Dense lush NM bilberry, lingonberry, woodland grass & heath tucking closely around
            // (-10.5, 12.5) while keeping the camera lens and immediate low sightline unobstructed.
            for (int p = 0; p < 36 && stats.TotalGroundcover < 205; p++)
            {
                float ang = (p / 36f) * Mathf.PI * 2f + NextRange(rng, -0.14f, 0.14f);
                float dist = NextRange(rng, 1.35f, 9.5f);
                Vector2 pc = FloorVignetteCenterXZ + new Vector2(Mathf.Cos(ang) * dist, Mathf.Sin(ang) * dist);

                int tufts = 3 + rng.Next(4);
                for (int k = 0; k < tufts && stats.TotalGroundcover < 205; k++)
                {
                    float a = NextRange(rng, 0f, Mathf.PI * 2f);
                    float r = NextRange(rng, 0.15f, 2.0f);
                    float x = pc.x + Mathf.Cos(a) * r;
                    float z = pc.y + Mathf.Sin(a) * r;

                    // Keep immediate lens footprint and very center fallen-log/mushroom showcase clear
                    Vector2 candidate = new Vector2(x, z);
                    if (Vector2.Distance(candidate, FloorDetailCamXZ) < 2.2f)
                        continue;
                    if (Vector2.Distance(candidate, FloorVignetteCenterXZ) < 1.15f)
                        continue;

                    // Keep tufts along the immediate camera-to-vignette foreground slightly lower so they frame without occluding
                    bool inFrontLane = z < FloorVignetteCenterXZ.y - 1.2f && Mathf.Abs(x - FloorVignetteCenterXZ.x) < 2.2f;
                    PlaceGroundcoverTuft(
                        x, z, isRiparianAllowed: false,
                        grassWeight: 0.34f, understoryWeight: 0.48f, heathWeight: 0.12f, reedWeight: 0.0f, flowerWeight: inFrontLane ? 0.02f : 0.06f,
                        minScale: inFrontLane ? 0.72f : 0.96f, maxScale: inFrontLane ? 1.05f : 1.50f, minSpacing: 0.56f,
                        grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                        grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                        rng, treeHash, groundHash, ref stats);
                }
            }

            // Pass 4B: Emergent River Islands, Hero Island Reach Banks (x=-92..-45, z=-80..-45) & Full River/Basin Shores
            PlaceRiverIslandGroundcover(
                ForestTerrainModule.RiverIslandCenter, 13.5f, 5.8f, 105,
                grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                rng, treeHash, groundHash, ref stats);
            PlaceRiverIslandGroundcover(
                ForestTerrainModule.SecondaryIslandCenter, 9.0f, 4.2f, 50,
                grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                rng, treeHash, groundHash, ref stats);

            // Focal lush NM bilberry/grass/heath + muted sedge tufts gripping BOTH Hero Island reach banks (for PreviewCam_RiverDetail)
            for (int p = 0; p < 34 && stats.TotalGroundcover < 465; p++)
            {
                float bx = NextRange(rng, -92f, -44f);
                float bz = NextRange(rng, -80f, -43f);
                if (ForestTerrainModule.GetRiverBankFactor(bx, bz) < 0.18f)
                    continue;

                int tufts = 3 + rng.Next(4);
                for (int k = 0; k < tufts && stats.TotalGroundcover < 465; k++)
                {
                    float a = NextRange(rng, 0f, Mathf.PI * 2f);
                    float r = NextRange(rng, 0.2f, 2.8f);
                    float x = bx + Mathf.Cos(a) * r;
                    float z = bz + Mathf.Sin(a) * r;

                    bool nearShore = ForestTerrainModule.GetHeight(x, z) <= ForestTerrainModule.WaterHeight + 1.4f;
                    PlaceGroundcoverTuft(
                        x, z, isRiparianAllowed: true,
                        grassWeight: 0.34f, understoryWeight: 0.34f, heathWeight: 0.10f,
                        reedWeight: nearShore ? 0.18f : 0.08f, flowerWeight: 0.04f,
                        minScale: 0.96f, maxScale: 1.52f, minSpacing: 0.58f,
                        grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                        grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                        rng, treeHash, groundHash, ref stats);
                }
            }

            const int riverSamples = 175;
            for (int i = 0; i < riverSamples && stats.TotalGroundcover < 1220; i++)
            {
                float t = Mathf.Lerp(0.02f, 0.98f, i / (float)(riverSamples - 1));
                Vector3 riverPt = ForestTerrainModule.GetCreekPoint(t);
                Vector3 tangent = ForestTerrainModule.GetCreekTangent(t);
                Vector3 side = new Vector3(-tangent.z, 0f, tangent.x);
                float localHalfW = ForestTerrainModule.GetRiverHalfWidthAt(t);

                for (int s = -1; s <= 1; s += 2)
                {
                    int tufts = 3 + rng.Next(4);
                    for (int k = 0; k < tufts && stats.TotalGroundcover < 1220; k++)
                    {
                        float lateral = localHalfW + NextRange(rng, -0.4f, 8.8f);
                        float along = NextRange(rng, -2.4f, 2.4f);
                        float x = riverPt.x + side.x * s * lateral + tangent.x * along;
                        float z = riverPt.z + side.z * s * lateral + tangent.z * along;

                        // Lush tall reeds & sedges dominate right near gentle shorelines; bilberry/grass further up bank
                        float cutBank = ForestTerrainModule.GetRiverCutBankFactor(x, z);
                        bool veryCloseToWater = ForestTerrainModule.GetHeight(x, z) <= ForestTerrainModule.WaterHeight + 1.35f;
                        float reedW = (veryCloseToWater && cutBank < 0.35f) ? 0.40f : 0.14f;
                        float flowerW = cutBank < 0.2f ? 0.08f : 0.03f;

                        PlaceGroundcoverTuft(
                            x, z, isRiparianAllowed: true,
                            grassWeight: 0.34f, understoryWeight: 0.24f, heathWeight: 0.08f, reedWeight: reedW, flowerWeight: flowerW,
                            minScale: 0.98f, maxScale: 1.58f, minSpacing: 0.65f,
                            grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                            grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                            rng, treeHash, groundHash, ref stats);
                    }
                }
            }

            // Scenic River Basin (Pond) Shoreline Reeds, Sedges & Wildflowers
            const int basinPatches = 72;
            for (int p = 0; p < basinPatches && stats.TotalGroundcover < 1490; p++)
            {
                float ang = (p / (float)basinPatches) * Mathf.PI * 2f + NextRange(rng, -0.10f, 0.10f);
                float r = pondR + NextRange(rng, -0.2f, 8.5f);
                Vector2 pc = new Vector2(pond.x + Mathf.Cos(ang) * r, pond.z + Mathf.Sin(ang) * r);

                int tufts = 3 + rng.Next(4);
                for (int k = 0; k < tufts && stats.TotalGroundcover < 1490; k++)
                {
                    float a = NextRange(rng, 0f, Mathf.PI * 2f);
                    float d = NextRange(rng, 0.2f, 2.8f);
                    float x = pc.x + Mathf.Cos(a) * d;
                    float z = pc.y + Mathf.Sin(a) * d;

                    bool nearShore = ForestTerrainModule.GetHeight(x, z) <= ForestTerrainModule.WaterHeight + 1.4f;
                    PlaceGroundcoverTuft(
                        x, z, isRiparianAllowed: true,
                        grassWeight: 0.34f, understoryWeight: 0.20f, heathWeight: 0.08f,
                        reedWeight: nearShore ? 0.42f : 0.16f, flowerWeight: 0.10f,
                        minScale: 0.98f, maxScale: 1.55f, minSpacing: 0.68f,
                        grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                        grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                        rng, treeHash, groundHash, ref stats);
                }
            }

            // Pass 4C: Full 512m Winding Dirt Trail Shoulders (cap 2,050)
            const int trailSamples = 185;
            for (int i = 0; i < trailSamples && stats.TotalGroundcover < 2050; i++)
            {
                float t = Mathf.Lerp(0.02f, 0.98f, i / (float)(trailSamples - 1));
                Vector3 pathPt = ForestTerrainModule.GetPathPoint(t);
                Vector3 tangent = ForestTerrainModule.GetPathTangent(t);
                Vector3 side = new Vector3(-tangent.z, 0f, tangent.x);

                for (int sideIdx = -1; sideIdx <= 1; sideIdx += 2)
                {
                    if (rng.NextDouble() < 0.10)
                        continue;

                    int tufts = 2 + rng.Next(3);
                    for (int k = 0; k < tufts && stats.TotalGroundcover < 2050; k++)
                    {
                        float lateral = ForestTerrainModule.PathHalfWidth + NextRange(rng, 0.55f, 6.2f);
                        float along = NextRange(rng, -2.0f, 2.0f);
                        float x = pathPt.x + side.x * sideIdx * lateral + tangent.x * along;
                        float z = pathPt.z + side.z * sideIdx * lateral + tangent.z * along;

                        PlaceGroundcoverTuft(
                            x, z, isRiparianAllowed: false,
                            grassWeight: 0.48f, understoryWeight: 0.34f, heathWeight: 0.10f, reedWeight: 0.0f, flowerWeight: 0.08f,
                            minScale: 1.00f, maxScale: 1.55f, minSpacing: 0.68f,
                            grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                            grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                            rng, treeHash, groundHash, ref stats);
                    }
                }
            }

            // Pass 4D: Sunlit 48m Central Clearing Meadow & Wildflower Drifts (cap 2,700)
            const int clearingPatches = 120;
            for (int p = 0; p < clearingPatches && stats.TotalGroundcover < 2700; p++)
            {
                float angle = NextRange(rng, 0f, Mathf.PI * 2f);
                float radialFrac = Mathf.Sqrt((float)rng.NextDouble());
                float dist = Mathf.Lerp(2.2f, clearingR + 10.5f, radialFrac);
                Vector2 patchCenter = new Vector2(
                    clearing.x + Mathf.Cos(angle) * dist,
                    clearing.z + Mathf.Sin(angle) * dist);

                bool isInnerMeadow = dist < clearingR - 3.5f;
                int patchSize = 4 + rng.Next(4);
                for (int k = 0; k < patchSize && stats.TotalGroundcover < 2700; k++)
                {
                    float a = NextRange(rng, 0f, Mathf.PI * 2f);
                    float r = NextRange(rng, 0.15f, 3.6f);
                    float x = patchCenter.x + Mathf.Cos(a) * r;
                    float z = patchCenter.y + Mathf.Sin(a) * r;

                    PlaceGroundcoverTuft(
                        x, z, isRiparianAllowed: false,
                        grassWeight: isInnerMeadow ? 0.56f : 0.40f,
                        understoryWeight: isInnerMeadow ? 0.14f : 0.36f,
                        heathWeight: 0.16f,
                        reedWeight: 0.0f,
                        flowerWeight: isInnerMeadow ? 0.14f : 0.08f,
                        minScale: isInnerMeadow ? 0.92f : 1.05f,
                        maxScale: isInnerMeadow ? 1.38f : 1.62f,
                        minSpacing: 0.68f,
                        grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                        grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                        rng, treeHash, groundHash, ref stats);
                }
            }

            // Pass 4E: Tree-Root & Bush-Skirt Woodland Understory Carpets (cap 3,550)
            for (int i = 0; i < s_PlacedTreePositions.Count && stats.TotalGroundcover < 3180; i++)
            {
                Vector3 treePos = s_PlacedTreePositions[i];
                if (Mathf.Abs(treePos.x) > 165f || Mathf.Abs(treePos.z) > 165f)
                    continue;
                if (rng.NextDouble() > 0.44)
                    continue;

                int tufts = 2 + rng.Next(3);
                for (int k = 0; k < tufts && stats.TotalGroundcover < 3180; k++)
                {
                    float a = NextRange(rng, 0f, Mathf.PI * 2f);
                    float r = NextRange(rng, 1.15f, 3.6f);
                    float x = treePos.x + Mathf.Cos(a) * r;
                    float z = treePos.z + Mathf.Sin(a) * r;

                    if (bushHash.HasNeighborWithin(new Vector2(x, z), 0.65f))
                        continue;

                    PlaceGroundcoverTuft(
                        x, z, isRiparianAllowed: false,
                        grassWeight: 0.28f, understoryWeight: 0.60f, heathWeight: 0.09f, reedWeight: 0.0f, flowerWeight: 0.03f,
                        minScale: 1.00f, maxScale: 1.58f, minSpacing: 0.74f,
                        grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                        grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                        rng, treeHash, groundHash, ref stats);
                }
            }

            for (int i = 0; i < placedBushes.Count && stats.TotalGroundcover < 3550; i++)
            {
                Vector3 bushPos = placedBushes[i];
                if (Mathf.Abs(bushPos.x) > 165f || Mathf.Abs(bushPos.z) > 165f)
                    continue;
                if (rng.NextDouble() > 0.42)
                    continue;

                int tufts = 2 + rng.Next(2);
                for (int k = 0; k < tufts && stats.TotalGroundcover < 3550; k++)
                {
                    float a = NextRange(rng, 0f, Mathf.PI * 2f);
                    float r = NextRange(rng, 1.00f, 3.2f);
                    float x = bushPos.x + Mathf.Cos(a) * r;
                    float z = bushPos.z + Mathf.Sin(a) * r;

                    if (bushHash.HasNeighborWithin(new Vector2(x, z), 0.65f))
                        continue;

                    PlaceGroundcoverTuft(
                        x, z, isRiparianAllowed: false,
                        grassWeight: 0.34f, understoryWeight: 0.52f, heathWeight: 0.10f, reedWeight: 0.0f, flowerWeight: 0.04f,
                        minScale: 1.00f, maxScale: 1.56f, minSpacing: 0.74f,
                        grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                        grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                        rng, treeHash, groundHash, ref stats);
                }
            }

            // Pass 4F: Broad 512m Rugged Woodland Floor Carpets (dense inner 320m + sweeping outer hills)
            const int carpetPatches = 580;
            for (int p = 0; p < carpetPatches && stats.TotalGroundcover < TargetMaxGroundcover; p++)
            {
                bool innerFocus = p < 390;
                float range = innerFocus ? 160f : 238f;
                float cx = NextRange(rng, -range, range);
                float cz = NextRange(rng, -range, range);

                float patchNoise = Fbm2D(cx * 0.036f + noiseOffset.x, cz * 0.036f + noiseOffset.y, 2);
                if (patchNoise < 0.25f)
                    continue;

                int tufts = 3 + rng.Next(4);
                for (int k = 0; k < tufts && stats.TotalGroundcover < TargetMaxGroundcover; k++)
                {
                    float a = NextRange(rng, 0f, Mathf.PI * 2f);
                    float r = NextRange(rng, 0.25f, 4.2f);
                    float x = cx + Mathf.Cos(a) * r;
                    float z = cz + Mathf.Sin(a) * r;

                    PlaceGroundcoverTuft(
                        x, z, isRiparianAllowed: false,
                        grassWeight: 0.42f, understoryWeight: 0.44f, heathWeight: 0.10f, reedWeight: 0.0f, flowerWeight: 0.04f,
                        minScale: 1.06f, maxScale: 1.66f, minSpacing: innerFocus ? 0.82f : 1.05f,
                        grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                        grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                        rng, treeHash, groundHash, ref stats);
                }
            }
        }

        private static void PlaceRiverIslandGroundcover(
            Vector3 islandCenter,
            float spreadX,
            float spreadZ,
            int maxTufts,
            Transform grassParent,
            Transform understoryParent,
            Transform heathParent,
            Transform riparianParent,
            Transform wildflowersParent,
            PrefabPool grassPool,
            PrefabPool understoryPool,
            PrefabPool heathPool,
            PrefabPool riparianReedPool,
            PrefabPool wildflowerPool,
            System.Random rng,
            SpatialHash2D treeHash,
            SpatialHash2D groundHash,
            ref PlacementStats stats)
        {
            int placed = 0;
            for (int attempt = 0; attempt < maxTufts * 6 && placed < maxTufts && stats.TotalGroundcover < TargetMaxGroundcover; attempt++)
            {
                float x = islandCenter.x + NextRange(rng, -spreadX, spreadX);
                float z = islandCenter.z + NextRange(rng, -spreadZ, spreadZ);

                if (!CanPlaceOnRiverIsland(x, z, minDryHeightAboveWater: 0.16f, maxSlope: 32f))
                    continue;

                Vector2 pt = new Vector2(x, z);
                if (treeHash.HasNeighborWithin(pt, 0.90f) || groundHash.HasNeighborWithin(pt, 0.62f))
                    continue;

                bool nearWaterRim = ForestTerrainModule.GetHeight(x, z) <= ForestTerrainModule.WaterHeight + 0.65f;
                int before = stats.TotalGroundcover;

                SpawnGroundcoverDirect(
                    x, z,
                    grassWeight: 0.28f, understoryWeight: nearWaterRim ? 0.12f : 0.28f, heathWeight: 0.08f,
                    reedWeight: nearWaterRim ? 0.46f : 0.24f, flowerWeight: 0.08f,
                    minScale: 0.92f, maxScale: 1.48f,
                    grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                    grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                    rng, groundHash, ref stats);

                if (stats.TotalGroundcover > before)
                {
                    placed++;
                    stats.IslandFoliage++;
                }
            }
        }

        private static void PlaceGroundcoverTuft(
            float x,
            float z,
            bool isRiparianAllowed,
            float grassWeight,
            float understoryWeight,
            float heathWeight,
            float reedWeight,
            float flowerWeight,
            float minScale,
            float maxScale,
            float minSpacing,
            Transform grassParent,
            Transform understoryParent,
            Transform heathParent,
            Transform riparianParent,
            Transform wildflowersParent,
            PrefabPool grassPool,
            PrefabPool understoryPool,
            PrefabPool heathPool,
            PrefabPool riparianReedPool,
            PrefabPool wildflowerPool,
            System.Random rng,
            SpatialHash2D treeHash,
            SpatialHash2D groundHash,
            ref PlacementStats stats)
        {
            if (!CanPlaceGroundcover(x, z, maxSlope: 32f, isRiparianAllowed))
                return;

            Vector2 pt = new Vector2(x, z);
            if (treeHash.HasNeighborWithin(pt, 0.95f) || groundHash.HasNeighborWithin(pt, minSpacing))
                return;

            SpawnGroundcoverDirect(
                x, z,
                grassWeight, understoryWeight, heathWeight, reedWeight, flowerWeight,
                minScale, maxScale,
                grassParent, understoryParent, heathParent, riparianParent, wildflowersParent,
                grassPool, understoryPool, heathPool, riparianReedPool, wildflowerPool,
                rng, groundHash, ref stats);
        }

        private static void SpawnGroundcoverDirect(
            float x,
            float z,
            float grassWeight,
            float understoryWeight,
            float heathWeight,
            float reedWeight,
            float flowerWeight,
            float minScale,
            float maxScale,
            Transform grassParent,
            Transform understoryParent,
            Transform heathParent,
            Transform riparianParent,
            Transform wildflowersParent,
            PrefabPool grassPool,
            PrefabPool understoryPool,
            PrefabPool heathPool,
            PrefabPool riparianReedPool,
            PrefabPool wildflowerPool,
            System.Random rng,
            SpatialHash2D groundHash,
            ref PlacementStats stats)
        {
            float wGrass = !grassPool.IsEmpty ? grassWeight : 0f;
            float wUnder = !understoryPool.IsEmpty ? understoryWeight : 0f;
            float wHeath = !heathPool.IsEmpty ? heathWeight : 0f;
            float wReed = !riparianReedPool.IsEmpty ? reedWeight : 0f;
            float wFlower = !wildflowerPool.IsEmpty ? flowerWeight : 0f;

            float totalW = wGrass + wUnder + wHeath + wReed + wFlower;
            if (totalW <= 1e-4f)
                return;

            double roll = rng.NextDouble() * totalW;
            Transform targetParent;
            ValidatedPrefab entry;
            int kind; // 0=grass, 1=understory, 2=heath, 3=reed, 4=flower

            if (roll < wGrass)
            {
                targetParent = grassParent;
                entry = grassPool.Pick(rng);
                kind = 0;
            }
            else if (roll < wGrass + wUnder)
            {
                targetParent = understoryParent;
                entry = understoryPool.Pick(rng);
                kind = 1;
            }
            else if (roll < wGrass + wUnder + wHeath)
            {
                targetParent = heathParent;
                entry = heathPool.Pick(rng);
                kind = 2;
            }
            else if (roll < wGrass + wUnder + wHeath + wReed)
            {
                targetParent = riparianParent;
                entry = riparianReedPool.Pick(rng);
                kind = 3;
            }
            else
            {
                targetParent = wildflowersParent;
                entry = wildflowerPool.Pick(rng);
                kind = 4;
            }

            if (entry == null)
                return;

            // Keep crossed-star reeds & flowers mostly upright (0.28 alignment) vs low tufts hugging rugged mounds (0.72)
            float alignWeight = (kind == 3 || kind == 4) ? 0.26f : 0.72f;
            float scale = (kind == 3 || kind == 4)
                ? NextRange(rng, minScale * 0.85f, maxScale * 0.92f)
                : NextRange(rng, minScale, maxScale);

            if (TrySpawnFoliageInstance(
                entry, targetParent, x, z, scale,
                baseSink: 0.07f, slopeSinkFactor: 0.30f, baseSampleRadius: 0.30f,
                normalAlignWeight: alignWeight, maxRandomTiltDeg: 4.5f,
                maxAllowedExtraSink: 0.42f, rng: rng, ref stats, out _))
            {
                groundHash.Add(new Vector2(x, z));
                if (kind == 0) stats.Grass++;
                else if (kind == 1) stats.Understory++;
                else if (kind == 2) stats.Heath++;
                else if (kind == 3) stats.RiparianReeds++;
                else stats.Wildflowers++;
            }
        }

        // ---------------------------------------------------------------------
        // Ecological, River-Island & Sightline Placement Guards
        // ---------------------------------------------------------------------

        private static bool CanPlaceOnRiverIsland(float x, float z, float minDryHeightAboveWater, float maxSlope)
        {
            if (!ForestTerrainModule.IsInsideBounds(x, z, TerrainEdgeMargin))
                return false;

            if (!ForestTerrainModule.IsOnRiverIsland(x, z, -0.35f))
                return false;

            if (ForestTerrainModule.IsUnderwater(x, z, minDryHeightAboveWater))
                return false;

            return ForestTerrainModule.GetSteepness(x, z) <= maxSlope;
        }

        private static bool CanPlaceTallTree(float x, float z, float maxSlope, out float densityMask)
        {
            densityMask = 0f;
            if (!ForestTerrainModule.IsInsideBounds(x, z, TerrainEdgeMargin))
                return false;

            if (ForestTerrainModule.IsOnPath(x, z, 3.4f))
                return false;

            if (ForestTerrainModule.IsInClearing(x, z, 0.8f))
                return false;

            if (ForestTerrainModule.IsInCreek(x, z, 2.8f) || ForestTerrainModule.IsUnderwater(x, z, 1.1f))
                return false;

            if (Distance2D(x, z, ForestTerrainModule.CreekCrossingPoint) < BridgeClearanceTrees)
                return false;

            // Keep scenic sunlit sightline open between central clearing and wide river basin
            if (IsInClearingToPondVista(x, z, halfWidth: 6.5f))
                return false;

            if (IsNearShrineOrLandmarks(x, z, shrineRadius: 9.0f, pondPillarRadius: 5.0f, floorVignetteRadius: 7.5f))
                return false;

            if (ForestTerrainModule.GetSteepness(x, z) > maxSlope)
                return false;

            densityMask = ForestTerrainModule.GetForestDensityMask(x, z);
            return densityMask > 0.05f;
        }

        private static bool CanPlaceSapling(float x, float z, float maxSlope)
        {
            if (!ForestTerrainModule.IsInsideBounds(x, z, TerrainEdgeMargin))
                return false;

            if (ForestTerrainModule.IsOnPath(x, z, 2.4f))
                return false;

            if (ForestTerrainModule.IsInClearing(x, z, -1.6f))
                return false;

            if (ForestTerrainModule.IsInCreek(x, z, 1.8f) || ForestTerrainModule.IsUnderwater(x, z, 0.85f))
                return false;

            if (Distance2D(x, z, ForestTerrainModule.CreekCrossingPoint) < BridgeClearanceSaplings)
                return false;

            if (IsInClearingToPondVista(x, z, halfWidth: 5.0f))
                return false;

            if (IsNearShrineOrLandmarks(x, z, shrineRadius: 7.5f, pondPillarRadius: 4.0f, floorVignetteRadius: 6.5f))
                return false;

            return ForestTerrainModule.GetSteepness(x, z) <= maxSlope;
        }

        private static bool CanPlaceBush(float x, float z, float maxSlope)
        {
            if (!ForestTerrainModule.IsInsideBounds(x, z, TerrainEdgeMargin))
                return false;

            if (ForestTerrainModule.IsOnPath(x, z, 1.45f))
                return false;

            if (ForestTerrainModule.IsInClearing(x, z, -3.5f))
                return false;

            if (ForestTerrainModule.IsUnderwater(x, z, 0.45f))
                return false;

            // Allow riparian shrubs tightly along dry riverbanks while staying out of wet channels
            if (ForestTerrainModule.IsInCreek(x, z, 0.35f))
                return false;

            if (Distance2D(x, z, ForestTerrainModule.CreekCrossingPoint) < BridgeClearanceBushes)
                return false;

            if (IsNearShrineOrLandmarks(x, z, shrineRadius: 5.2f, pondPillarRadius: 2.8f, floorVignetteRadius: 5.2f))
                return false;

            return ForestTerrainModule.GetSteepness(x, z) <= maxSlope;
        }

        private static bool CanPlaceGroundcover(float x, float z, float maxSlope, bool isRiparianAllowed)
        {
            if (!ForestTerrainModule.IsInsideBounds(x, z, TerrainEdgeMargin))
                return false;

            if (ForestTerrainModule.IsOnPath(x, z, 0.48f))
                return false;

            float minWaterBuffer = isRiparianAllowed ? 0.18f : 0.38f;
            if (ForestTerrainModule.IsUnderwater(x, z, minWaterBuffer))
                return false;

            // For non-riparian upland carpets, stay cleanly out of the river corridor;
            // for riparian passes, allow tufts right down to dry shoreline gravel above WaterHeight + 0.18m!
            if (!isRiparianAllowed && ForestTerrainModule.IsInCreek(x, z, 0.35f))
                return false;

            if (Distance2D(x, z, ForestTerrainModule.CreekCrossingPoint) < BridgeClearanceGroundcover)
                return false;

            return ForestTerrainModule.GetSteepness(x, z) <= maxSlope;
        }

        private static bool IsNearShrineOrLandmarks(
            float x,
            float z,
            float shrineRadius,
            float pondPillarRadius,
            float floorVignetteRadius)
        {
            Vector3 clearing = ForestTerrainModule.ClearingCenter;
            // Ancient woodland shrine & abbey wall on NW clearing rim (scaled to ClearingRadius=24m)
            Vector3 shrineApprox = new Vector3(clearing.x - 14.0f, 0f, clearing.z + 15.0f);
            if (Distance2D(x, z, shrineApprox) < shrineRadius)
                return true;

            Vector3 pond = ForestTerrainModule.PondCenter;
            Vector3 pondPillarApprox = new Vector3(pond.x - 6.0f, 0f, pond.z + ForestTerrainModule.PondRadius + 4.5f);
            if (Distance2D(x, z, pondPillarApprox) < pondPillarRadius)
                return true;

            if (Distance2D(x, z, new Vector3(FloorVignetteCenterXZ.x, 0f, FloorVignetteCenterXZ.y)) < floorVignetteRadius)
                return true;

            return Distance2D(x, z, new Vector3(FloorDetailCamXZ.x, 0f, FloorDetailCamXZ.y)) < 4.5f;
        }

        private static bool IsInClearingToPondVista(float x, float z, float halfWidth)
        {
            Vector2 a = new Vector2(ForestTerrainModule.ClearingCenter.x, ForestTerrainModule.ClearingCenter.z);
            Vector2 b = new Vector2(ForestTerrainModule.PondCenter.x, ForestTerrainModule.PondCenter.z);
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-4f)
                return false;

            Vector2 p = new Vector2(x, z);
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            Vector2 closest = a + ab * t;
            return Vector2.SqrMagnitude(p - closest) <= halfWidth * halfWidth;
        }

        // ---------------------------------------------------------------------
        // Prefab Instantiation & Strict Rugged-Slope Grounding
        // ---------------------------------------------------------------------

        private static bool TrySpawnFoliageInstance(
            ValidatedPrefab entry,
            Transform parent,
            float x,
            float z,
            float uniformScale,
            float baseSink,
            float slopeSinkFactor,
            float baseSampleRadius,
            float normalAlignWeight,
            float maxRandomTiltDeg,
            float maxAllowedExtraSink,
            System.Random rng,
            ref PlacementStats stats,
            out Vector3 finalPosition)
        {
            finalPosition = Vector3.zero;
            if (entry == null || entry.Prefab == null)
                return false;

            // Adaptive slope sink scaled by base footprint so trunks & shrubs embed solidly into rugged hummocks
            float effectiveSlopeFactor = slopeSinkFactor + Mathf.Min(baseSampleRadius * 0.38f, 0.50f) * uniformScale;
            if (!ForestTerrainModule.TryGetGroundedPlacement(
                x, z, baseSink, effectiveSlopeFactor,
                out Vector3 pos, out Vector3 normal, out _))
            {
                return false;
            }

            if (entry.LocalMinY > 0.01f)
            {
                pos.y -= entry.LocalMinY * uniformScale;
            }

            Quaternion yawRot = Quaternion.Euler(0f, NextRange(rng, 0f, 360f), 0f);
            Quaternion slopeRot = normalAlignWeight > 0.001f
                ? Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, normal), normalAlignWeight)
                : Quaternion.identity;
            Quaternion tiltRot = maxRandomTiltDeg > 0.01f
                ? Quaternion.Euler(NextRange(rng, -maxRandomTiltDeg, maxRandomTiltDeg), 0f, NextRange(rng, -maxRandomTiltDeg, maxRandomTiltDeg))
                : Quaternion.identity;

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(entry.Prefab);
            if (instance == null)
                return false;

            Transform tr = instance.transform;
            tr.SetParent(parent, false);
            tr.position = pos;
            tr.rotation = slopeRot * yawRot * tiltRot;
            tr.localScale = Vector3.one * uniformScale;

            // Post-placement LOD0 world bounds & 4-point base footprint verification
            if (TryGetPrimaryWorldBounds(tr, out Bounds worldBounds))
            {
                float pivotTerrainY = ForestTerrainModule.GetHeight(tr.position.x, tr.position.z);
                float centerTerrainY = ForestTerrainModule.GetHeight(worldBounds.center.x, worldBounds.center.z);

                float sampleR = Mathf.Clamp(baseSampleRadius * uniformScale, 0.22f, 1.55f);
                float hNorth = ForestTerrainModule.GetHeight(tr.position.x, tr.position.z + sampleR);
                float hSouth = ForestTerrainModule.GetHeight(tr.position.x, tr.position.z - sampleR);
                float hEast = ForestTerrainModule.GetHeight(tr.position.x + sampleR, tr.position.z);
                float hWest = ForestTerrainModule.GetHeight(tr.position.x - sampleR, tr.position.z);
                float baseLowTerrainY = Mathf.Min(pivotTerrainY, Mathf.Min(Mathf.Min(hNorth, hSouth), Mathf.Min(hEast, hWest)));
                float highSupportTerrainY = Mathf.Max(pivotTerrainY, centerTerrainY);

                // Ensure mesh minY sits below both the audit support height and the downhill base edge
                float targetMaxMinY = Mathf.Min(highSupportTerrainY - 0.06f, baseLowTerrainY + 0.03f);
                float excessHeight = worldBounds.min.y - targetMaxMinY;

                if (excessHeight > 0.005f)
                {
                    if (excessHeight > maxAllowedExtraSink)
                    {
                        UnityEngine.Object.DestroyImmediate(instance);
                        return false;
                    }

                    pos.y -= excessHeight;
                    tr.position = pos;
                    stats.GroundingAdjustments++;
                }
            }

            finalPosition = tr.position;
            return true;
        }

        // ---------------------------------------------------------------------
        // Persistent Native HDRP/Lit Cross-Clump Prefabs (Reeds & Wildflowers)
        // ---------------------------------------------------------------------

        private static PrefabPool BuildCrossClumpPool(
            string foliageFolder,
            CrossClumpSpec[] specs,
            HashSet<string> skippedPaths)
        {
            var pool = new PrefabPool();
            if (specs == null || specs.Length == 0)
                return pool;

            Shader hdrpLit = Shader.Find("HDRP/Lit");
            if (hdrpLit == null)
            {
                skippedPaths.Add("HDRP/Lit shader missing for cross-clump foliage");
                return pool;
            }

            string matFolder = foliageFolder + "/Materials";
            string prefabFolder = foliageFolder + "/Prefabs";
            EnsureSubfolder(foliageFolder, "Materials");
            EnsureSubfolder(foliageFolder, "Prefabs");

            for (int i = 0; i < specs.Length; i++)
            {
                CrossClumpSpec spec = specs[i];
                Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(spec.TexturePath);
                if (tex == null)
                {
                    skippedPaths.Add($"{spec.TexturePath} (missing texture)");
                    continue;
                }

                Mesh clumpMesh = LoadOrCreateStarClumpMesh($"{foliageFolder}/Mesh_{spec.Id}.asset", spec.Width, spec.Height);
                Material clumpMat = LoadOrCreateFoliageCutoutMaterial($"{matFolder}/Mat_{spec.Id}.mat", hdrpLit, tex, spec.AlbedoTint);
                GameObject prefab = LoadOrCreateCrossClumpPrefab($"{prefabFolder}/Prefab_{spec.Id}.prefab", spec.Id, clumpMesh, clumpMat);

                if (prefab == null)
                {
                    skippedPaths.Add($"{spec.Id} (prefab creation failed)");
                    continue;
                }

                var validated = new ValidatedPrefab
                {
                    Prefab = prefab,
                    Weight = Mathf.Max(0.01f, spec.Weight),
                    LocalMinY = -0.04f
                };
                pool.Entries.Add(validated);
                pool.TotalWeight += validated.Weight;
            }

            return pool;
        }

        private static Mesh LoadOrCreateStarClumpMesh(string meshAssetPath, float width, float height)
        {
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshAssetPath);
            bool isNew = mesh == null;
            if (isNew)
            {
                mesh = new Mesh { name = System.IO.Path.GetFileNameWithoutExtension(meshAssetPath) };
            }
            else
            {
                mesh.Clear();
            }

            // 3 intersecting quads rotated at 0/60/120 deg with slight root sink (-0.04m)
            // and upward-blended foliage vertex normals for smooth, soft HDRP directional & sky lighting.
            const int planes = 3;
            var verts = new Vector3[planes * 4];
            var normals = new Vector3[planes * 4];
            var uvs = new Vector2[planes * 4];
            var tris = new int[planes * 6];

            float halfW = width * 0.5f;
            const float rootSink = -0.04f;

            for (int p = 0; p < planes; p++)
            {
                float angleRad = p * (Mathf.PI / planes);
                Vector3 right = new Vector3(Mathf.Cos(angleRad), 0f, Mathf.Sin(angleRad));
                Vector3 outward = new Vector3(-right.z, 0f, right.x);
                // Offset each card slightly from center so silhouettes feel fuller & natural from above
                Vector3 centerShift = outward * (width * 0.06f * ((p % 2 == 0) ? 1f : -1f));

                int v = p * 4;
                verts[v + 0] = centerShift - right * halfW + new Vector3(0f, rootSink, 0f);
                verts[v + 1] = centerShift + right * halfW + new Vector3(0f, rootSink, 0f);
                verts[v + 2] = centerShift + right * (halfW * 1.06f) + new Vector3(0f, height, 0f);
                verts[v + 3] = centerShift - right * (halfW * 1.06f) + new Vector3(0f, height, 0f);

                // Smooth upward-biased normals prevent harsh dark flat-plane contrast
                Vector3 nLeft = (Vector3.up * 0.92f - right * 0.30f + outward * 0.16f).normalized;
                Vector3 nRight = (Vector3.up * 0.92f + right * 0.30f + outward * 0.16f).normalized;
                normals[v + 0] = nLeft;
                normals[v + 1] = nRight;
                normals[v + 2] = nRight;
                normals[v + 3] = nLeft;

                uvs[v + 0] = new Vector2(0f, 0f);
                uvs[v + 1] = new Vector2(1f, 0f);
                uvs[v + 2] = new Vector2(1f, 1f);
                uvs[v + 3] = new Vector2(0f, 1f);

                int t = p * 6;
                tris[t + 0] = v + 0;
                tris[t + 1] = v + 2;
                tris[t + 2] = v + 1;
                tris[t + 3] = v + 0;
                tris[t + 4] = v + 3;
                tris[t + 5] = v + 2;
            }

            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();

            if (isNew)
                AssetDatabase.CreateAsset(mesh, meshAssetPath);
            else
                EditorUtility.SetDirty(mesh);

            return mesh;
        }

        private static Material LoadOrCreateFoliageCutoutMaterial(
            string matAssetPath,
            Shader hdrpLit,
            Texture2D albedoTex,
            Color albedoTint)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matAssetPath);
            bool isNew = mat == null;
            if (isNew)
                mat = new Material(hdrpLit);
            else
                mat.shader = hdrpLit;

            mat.SetTexture("_BaseColorMap", albedoTex);
            mat.SetColor("_BaseColor", albedoTint);
            mat.SetFloat("_SurfaceType", 0f);
            mat.SetFloat("_ZWrite", 1f);
            mat.SetFloat("_AlphaCutoffEnable", 1f);
            mat.SetFloat("_AlphaCutoff", 0.36f);
            mat.SetFloat("_AlphaCutoffShadow", 0.40f);
            mat.SetFloat("_UseShadowThreshold", 1f);
            mat.SetFloat("_DoubleSidedEnable", 1f);
            mat.SetFloat("_DoubleSidedNormalMode", 2f); // None: preserves smooth upward foliage normals on both sides
            mat.SetVector("_DoubleSidedConstants", new Vector4(1f, 1f, 1f, 0f));
            mat.SetFloat("_CullMode", 0f);
            mat.SetFloat("_CullModeForward", 0f);
            mat.SetFloat("_Smoothness", 0.10f);
            mat.SetFloat("_Metallic", 0f);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.EnableKeyword("_DOUBLESIDED_ON");
            mat.EnableKeyword("_DISABLE_SSR_TRANSPARENT");
            mat.enableInstancing = true;
            mat.renderQueue = 2475;

            if (isNew)
                AssetDatabase.CreateAsset(mat, matAssetPath);
            else
                EditorUtility.SetDirty(mat);

            return mat;
        }

        private static GameObject LoadOrCreateCrossClumpPrefab(
            string prefabAssetPath,
            string displayName,
            Mesh mesh,
            Material material)
        {
            GameObject temp = new GameObject("Prefab_" + displayName);
            try
            {
                MeshFilter mf = temp.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;

                MeshRenderer mr = temp.AddComponent<MeshRenderer>();
                mr.sharedMaterial = material;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;

                return PrefabUtility.SaveAsPrefabAsset(temp, prefabAssetPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }

        private static void EnsureSubfolder(string parentFolder, string childName)
        {
            string combined = parentFolder + "/" + childName;
            if (!AssetDatabase.IsValidFolder(combined))
            {
                AssetDatabase.CreateFolder(parentFolder, childName);
            }
        }

        // ---------------------------------------------------------------------
        // Prefab Loading, Shader Validation & Bounds Analysis
        // ---------------------------------------------------------------------

        private static PrefabPool LoadValidatedPool(WeightedPath[] specs, HashSet<string> skippedPaths)
        {
            var pool = new PrefabPool();
            if (specs == null)
                return pool;

            for (int i = 0; i < specs.Length; i++)
            {
                string path = specs[i].Path;
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                {
                    skippedPaths.Add($"{path} (missing)");
                    continue;
                }

                if (!ValidatePrefabAssets(prefab, out string reason))
                {
                    skippedPaths.Add($"{prefab.name} ({reason})");
                    continue;
                }

                float localMinY = ComputePrefabLocalMinY(prefab);

                var validated = new ValidatedPrefab
                {
                    Prefab = prefab,
                    Weight = Mathf.Max(0.01f, specs[i].Weight),
                    LocalMinY = localMinY
                };

                pool.Entries.Add(validated);
                pool.TotalWeight += validated.Weight;
            }

            return pool;
        }

        private static bool ValidatePrefabAssets(GameObject prefab, out string failureReason)
        {
            failureReason = null;

            foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
            {
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) > 0)
                {
                    failureReason = "missing script";
                    return false;
                }
            }

            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0)
            {
                failureReason = "no renderers";
                return false;
            }

            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] mats = renderers[i].sharedMaterials;
                if (mats == null || mats.Length == 0)
                {
                    failureReason = "no materials";
                    return false;
                }

                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null)
                    {
                        failureReason = "null material";
                        return false;
                    }

                    Shader shader = mat.shader;
                    bool isVerifiedHdrp = shader != null &&
                        (shader.name.StartsWith("HDRP/", StringComparison.Ordinal) ||
                         shader.name.StartsWith("NatureManufacture/HDRP/", StringComparison.Ordinal) ||
                         shader.name.StartsWith("CTI/HDRP/", StringComparison.Ordinal));
                    if (shader == null ||
                        string.Equals(shader.name, "Hidden/InternalErrorShader", StringComparison.Ordinal) ||
                        !shader.isSupported ||
                        (!isVerifiedHdrp && ShaderUtil.ShaderHasError(shader)))
                    {
                        failureReason = $"invalid shader '{(shader != null ? shader.name : "null")}'";
                        return false;
                    }
                }
            }

            return true;
        }

        private static float ComputePrefabLocalMinY(GameObject prefab)
        {
            var targetFilters = new List<MeshFilter>();
            LODGroup lodGroup = prefab.GetComponentInChildren<LODGroup>(true);
            if (lodGroup != null)
            {
                LOD[] lods = lodGroup.GetLODs();
                if (lods != null && lods.Length > 0 && lods[0].renderers != null)
                {
                    for (int i = 0; i < lods[0].renderers.Length; i++)
                    {
                        Renderer r = lods[0].renderers[i];
                        if (r != null && r.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null)
                        {
                            targetFilters.Add(mf);
                        }
                    }
                }
            }

            if (targetFilters.Count == 0)
            {
                foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh != null)
                        targetFilters.Add(mf);
                }
            }

            if (targetFilters.Count == 0)
                return 0f;

            bool hasAny = false;
            Bounds combined = default;
            Matrix4x4 rootWorldToLocal = prefab.transform.worldToLocalMatrix;

            for (int i = 0; i < targetFilters.Count; i++)
            {
                MeshFilter mf = targetFilters[i];
                Bounds meshBounds = mf.sharedMesh.bounds;
                Matrix4x4 toRoot = rootWorldToLocal * mf.transform.localToWorldMatrix;

                Vector3 c = meshBounds.center;
                Vector3 e = meshBounds.extents;
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    for (int sy = -1; sy <= 1; sy += 2)
                    {
                        for (int sz = -1; sz <= 1; sz += 2)
                        {
                            Vector3 corner = toRoot.MultiplyPoint3x4(new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z));
                            if (!hasAny)
                            {
                                combined = new Bounds(corner, Vector3.zero);
                                hasAny = true;
                            }
                            else
                            {
                                combined.Encapsulate(corner);
                            }
                        }
                    }
                }
            }

            return hasAny ? combined.min.y : 0f;
        }

        private static bool TryGetPrimaryWorldBounds(Transform root, out Bounds combined)
        {
            combined = default;
            bool hasBounds = false;

            LODGroup lodGroup = root.GetComponentInChildren<LODGroup>(false);
            if (lodGroup != null)
            {
                LOD[] lods = lodGroup.GetLODs();
                if (lods != null && lods.Length > 0 && lods[0].renderers != null)
                {
                    for (int i = 0; i < lods[0].renderers.Length; i++)
                    {
                        Renderer r = lods[0].renderers[i];
                        if (r == null || !r.enabled || r is ParticleSystemRenderer)
                            continue;

                        if (!hasBounds)
                        {
                            combined = r.bounds;
                            hasBounds = true;
                        }
                        else
                        {
                            combined.Encapsulate(r.bounds);
                        }
                    }
                }
            }

            if (!hasBounds)
            {
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(false))
                {
                    if (r == null || !r.enabled || r is ParticleSystemRenderer)
                        continue;

                    if (!hasBounds)
                    {
                        combined = r.bounds;
                        hasBounds = true;
                    }
                    else
                    {
                        combined.Encapsulate(r.bounds);
                    }
                }
            }

            return hasBounds;
        }

        // ---------------------------------------------------------------------
        // Deterministic Utility Helpers
        // ---------------------------------------------------------------------

        private static void ClearChildrenImmediate(Transform parent)
        {
            if (parent == null)
                return;

            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.DestroyImmediate(parent.GetChild(i).gameObject);
            }
        }

        private static ValidatedPrefab PickFromEither(PrefabPool primary, PrefabPool fallback, System.Random rng)
        {
            if (primary != null && !primary.IsEmpty)
                return primary.Pick(rng);
            if (fallback != null && !fallback.IsEmpty)
                return fallback.Pick(rng);
            return null;
        }

        private static float NextRange(System.Random rng, float min, float max)
        {
            return min + (float)rng.NextDouble() * (max - min);
        }

        private static float Distance2D(float x, float z, Vector3 other)
        {
            float dx = x - other.x;
            float dz = z - other.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static float Fbm2D(float x, float z, int octaves)
        {
            float sum = 0f;
            float amp = 0.5f;
            float freq = 1f;
            float norm = 0f;

            for (int i = 0; i < octaves; i++)
            {
                sum += Mathf.PerlinNoise(x * freq, z * freq) * amp;
                norm += amp;
                amp *= 0.5f;
                freq *= 2.02f;
            }

            return norm > 0f ? sum / norm : 0.5f;
        }

        private static void Shuffle<T>(List<T> list, System.Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                T tmp = list[i];
                list[i] = list[j];
                list[j] = tmp;
            }
        }
    }
}
