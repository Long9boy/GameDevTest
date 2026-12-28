using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace ForestBuilder
{
    /// <summary>
    /// Round 2 (512x512m) Props, River Detail, HDRP Lighting, Atmosphere & Camera Module.
    /// Populates rugged crag outcrops, mossy boulders, fallen pine logs, log piles, stumps, compact roots,
    /// dense pine-needle/branch/cone floor litter, native HDRP ground decals, all 32 wild mushroom species,
    /// detailed river bathymetry props (rapids boulders, submerged shoal cobbles, island rocks, snagged
    /// driftwood, rapids spray/mist VFX, shallow fish, spatialized river audio), widened stone bridge,
    /// ancient woodland shrine, 360-degree distant mountain horizons, golden-hour HDRP atmosphere,
    /// Main Camera, and 5 unobstructed 1280x720 showcase preview cameras.
    /// </summary>
    public static class ForestAtmospherePropsModule
    {
        private const string LogPrefix = "[ForestAtmospherePropsModule]";

        // ---------------------------------------------------------------------
        // Verified HDRP Asset Paths (Round 1 + Round 2 Supplemental Sheet #28)
        // ---------------------------------------------------------------------

        private static readonly string[] LargeBoulderPrefabs =
        {
            // Plain HDRP/Lit large boulders
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_Big_rock_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_Big_rock_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_01_1.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_01_2.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_01_3.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_01_4.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_01_5.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_02_1.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_02_2.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_02_3.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_02_4.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_02_5.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_02_6.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_02_7.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_big_02_8.prefab",
            // Mossy HDRP Top-Cover large boulders (rich damp woodland look)
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_Big_rock_01_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_Big_rock_02_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_mountain_rock_big_01_1_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_mountain_rock_big_01_2_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_mountain_rock_big_01_3_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_mountain_rock_big_02_1_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_mountain_rock_big_02_3_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_mountain_rock_big_02_5_moss.prefab",
            // Pine-needle covered forest boulders
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Needless/Prefab_Big_rock_01_needles.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Needless/Prefab_mountain_rock_big_01_1_needles.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Needless/Prefab_mountain_rock_big_02_2_needles.prefab"
        };

        private static readonly string[] MossyHeroBoulderPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_Big_rock_01_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_Big_rock_02_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_mountain_rock_big_01_1_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_mountain_rock_big_01_4_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_mountain_rock_big_02_2_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_mountain_rock_big_02_4_moss.prefab"
        };

        private static readonly string[] CliffWallPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_big_rock_wall_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_big_rock_wall_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_big_rock_wall_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_big_rock_wall_01_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_big_rock_wall_02_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_big_rock_wall_03_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Soil/Prefab_big_rock_wall_01_soil.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Soil/Prefab_big_rock_wall_02_soil.prefab"
        };

        private static readonly string[] MediumBoulderPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_small_01_1.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_small_01_2.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_small_01_3.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_small_01_4.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_mountain_rock_small_01_5.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_flat_rock_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_flat_rock_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_flat_rock_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_flat_rock_04.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_ground_rock_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_ground_rock_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_ground_rock_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_ground_rock_03_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_ground_rock_04_overpaint.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_mountain_rock_small_01_1_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_mountain_rock_small_01_3_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_flat_rock_01_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_flat_rock_03_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_ground_rock_01_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Moss/Prefab_ground_rock_02_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Needless/Prefab_mountain_rock_small_01_2_needles.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs Needless/Prefab_ground_rock_02_needles.prefab",
            "Assets/RockFREE/LODGroups/rock1_LOD0.prefab",
            "Assets/RockFREE/LODGroups/rock2_LOD0.prefab",
            "Assets/RockFREE/LODGroups/rock3_LOD0.prefab",
            "Assets/RockFREE/LODGroups/rock4_LOD0.prefab",
            "Assets/RockFREE/LODGroups/rock5_LOD0.prefab",
            "Assets/RockFREE/LODGroups/rock6_LOD0.prefab"
        };

        private static readonly string[] RiverStonePrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_river_stone_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_river_stone_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_river_stone_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_river_stone_04.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_river_stone_05.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_river_stone_06.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_river_stone_07.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_river_stone_08.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_river_stone_09.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_river_stone_10.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_river_stone_11.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Rocks/Prefabs/Prefab_river_stone_12.prefab"
        };

        private static readonly string[] StumpPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs/Prefab_pine_stump_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs/Prefab_pine_stump_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs/Prefab_pine_stump_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs/Prefab_pine_stump_04.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs/Prefab_pine_stump_05.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs Moss/Prefab_pine_stump_01_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs Moss/Prefab_pine_stump_02_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs Moss/Prefab_pine_stump_03_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs Moss/Prefab_pine_stump_04_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs Moss/Prefab_pine_stump_05_moss.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs Needles/Prefab_pine_stump_01_needles.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs Needles/Prefab_pine_stump_03_needles.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs Needles/Prefab_pine_stump_05_needles.prefab"
        };

        private static readonly string[] CompactRootPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs/Prefab_Pine_roots_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs/Prefab_Pine_roots_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs/Prefab_Pine_roots_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs/Prefab_Pine_roots_04.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs/Prefab_Pine_roots_05.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs/Prefab_Pine_roots_06.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs/Prefab_Forest_pine_06_roots.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Roots/Prefabs Moss/Prefab_Forest_pine_06_roots_moss.prefab"
        };

        private static readonly string[] FallenLogPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Forest_pine_04_log.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Forest_pine_04_01_log.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Forest_pine_04_02_log.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Forest_pine_04_03_log.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Forest_pine_04_04_log.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Forest_pine_08_Log.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Forest_Pine_09_log.prefab"
        };

        private static readonly string[] LogPilePrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Log_Pile_1.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Log_Pile_2.prefab"
        };

        private static readonly string[] BranchAndConePrefabs =
        {
            // All 7 bare wood fallen branches
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_mountain_branch_01_1.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_mountain_branch_01_2.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_mountain_branch_01_3.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_mountain_branch_01_4.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_mountain_branch_01_5.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_mountain_branch_01_6.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_mountain_branch_01_7.prefab",
            // All 10 fallen pine-needle boughs & twigs
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_broken_branch_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_broken_branch_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_broken_branch_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_broken_branch_04.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_broken_branch_05.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_broken_branch_06.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_broken_branch_07.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_broken_branch_08.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_broken_branch_09.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_broken_branch_10.prefab",
            // All 8 pine cones & clusters
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_cone_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_cone_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_cone_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_cone_04.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_cone_05.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_cone_group_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_cone_group_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Pine_cone_group_03.prefab"
        };

        private static readonly string[] AnthillPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Anthill.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Anthill_ants_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Details/Prefabs/Prefab_Anthill_ants_02.prefab"
        };

        // All 29 wild ground mushroom species (HDRP/Lit)
        private static readonly string[] GroundMushroomPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_fly_amanita_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_fly_amanita_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_fly_amanita_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_bay_bolete_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_bay_bolete_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_bay_bolete_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_bay_bolete_04.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_bay_bolete_05.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_birch_bolete.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_darkening_brittlegill.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_deadly_skullcap.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_destroying_angel.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_false_chanterelle.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_flirt_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_flirt_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_pennybun_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_pennybun_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_puffball.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_red_cracking_bolete.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_rufous_milkcap_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_rufous_milkcap_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_rufous_milkcap_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_saffron_milk_cap_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_saffron_milk_cap_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_scarletina_bolete_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_scarletina_bolete_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_scarletina_bolete_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_sickener_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_sickener_02.prefab"
        };

        // 3 Wood-shelf bracket fungi species for fallen logs & weathered stumps
        private static readonly string[] LogShelfMushroomPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_red-belted_conk_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_red-belted_conk_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Mushrooms/Prefabs/Prefab_mushroom_red-belted_conk_03.prefab"
        };

        // Verified HDRP Decal Textures (NM Decals)
        private const string Decal01BasePath = "Assets/NatureManufacture Assets/Mountain Environment/Decals/Textures/T_mountain_decals_01_BC_M.tga";
        private const string Decal01NormalPath = "Assets/NatureManufacture Assets/Mountain Environment/Decals/Textures/T_mountain_decals_01_N.png";
        private const string Decal01MaskPath = "Assets/NatureManufacture Assets/Mountain Environment/Decals/Textures/T_mountain_decals_01_MT_AO_SM.tga";
        private const string Decal02BasePath = "Assets/NatureManufacture Assets/Mountain Environment/Decals/Textures/T_mountain_decals_02_BC_M.tga";
        private const string Decal02NormalPath = "Assets/NatureManufacture Assets/Mountain Environment/Decals/Textures/T_mountain_decals_02_N.png";
        private const string Decal02MaskPath = "Assets/NatureManufacture Assets/Mountain Environment/Decals/Textures/T_mountain_decals_02_MT_AO_SM.tga";

        // Landmarks, Ruins & Distant Mountains (Tier-1 HDRP/Lit)
        private const string StoneBridgePrefabPath = "Assets/My Collection/ruins/stone_bridge/Prefabs/stone_bridge.prefab";
        private const string StoneStatuePrefabPath = "Assets/NatureManufacture Assets/Mountain Environment/Statue/Prefab_Sviatovid_Stone.prefab";
        private const string ArchwayPillarPrefabPath = "Assets/Symphonie/Ruins/HDRP/Prefabs/archway_pillar02.prefab";
        private const string AbbeyWallRuinsPrefabPath = "Assets/My Collection/ruins/abbey_wall_ruins/Prefabs/abbey_wall_ruins.prefab";

        private static readonly string[] BackdropMountainPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Background Terrains/Prefab_mountain_background_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Background Terrains/Prefab_mountain_background_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Background Terrains/Prefab_mountain_background_03.prefab"
        };

        // Wind, River/Forest VFX, Aquatic Details & Audio
        private const string CtiWindPrefabPath = "Assets/Forst/CTI Runtime Components/CTI Runtime Components HDRP 12plus/Prefabs/CTI Windzone HDRP.prefab";
        private const string NmWindPrefabPath = "Assets/NatureManufacture Assets/NatureManufacture Wind/Prefab_Wind.prefab";

        private static readonly string[] AmbientDustParticlePrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Particles/Prefab_particle_dust_00.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Particles/Prefab_particle_dust_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Particles/Prefab_particle_dust_02.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Particles/Prefab_particle_dust_03.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Particles/Prefab_particle_wind_dust_01.prefab"
        };

        private static readonly string[] RapidsSplashPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Particles/Prefab_particle_waterfall_splash_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Particles/Prefab_particle_waterfall_splash_02.prefab"
        };

        private static readonly string[] RiverMistPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Particles/Prefab_particle_waterfall_cloud_01.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Particles/Prefab_particle_cloud_01.prefab"
        };

        private static readonly string[] ShallowFishPrefabs =
        {
            "Assets/NatureManufacture Assets/Mountain Environment/Fishes/Prefab_Fish_Trout.prefab",
            "Assets/NatureManufacture Assets/Mountain Environment/Fishes/Prefab_Fish_Perch.prefab"
        };

        private const string WorldAmbienceClipPath = "Assets/SUIMONO - WATER SYSTEM 2/SOUNDS/ambientsound_world.wav";
        private const string HighWindClipPath = "Assets/SUIMONO - WATER SYSTEM 2/_DEMO/SOUNDS/sfx_wind_high.wav";
        private const string RiverAudioClipPath = "Assets/SUIMONO - WATER SYSTEM 2/_DEMO/SOUNDS/sfx_river.wav";
        private const string RapidsAudioClipPath = "Assets/SUIMONO - WATER SYSTEM 2/_DEMO/SOUNDS/sfx_waterall.wav";

        // 9 interior hills & rocky bluffs mirrored from Round 2 ForestTerrainModule
        private static readonly Vector2[] KnollCenters =
        {
            new Vector2(-124f, 96f),
            new Vector2(122f, 56f),
            new Vector2(-132f, -150f),
            new Vector2(16f, 156f),
            new Vector2(148f, -152f),
            new Vector2(-48f, 66f),
            new Vector2(86f, -12f),
            new Vector2(-154f, 16f),
            new Vector2(34f, -128f)
        };

        // Curated Hero Forest Floor Vignette (dappled W clearing-rim mossy pocket, guaranteed trunk-free with dense pine backdrop)
        private static readonly Vector2 FloorVignetteCenterXZ = new Vector2(-10.5f, 12.5f);

        // ---------------------------------------------------------------------
        // Entry Point (Matches ForestSceneBuilder Contract)
        // ---------------------------------------------------------------------

        public static void SetupAtmosphereAndProps(ForestBuildContext ctx)
        {
            if (ctx == null)
            {
                throw new ArgumentNullException(nameof(ctx));
            }

            var rng = new System.Random(ctx.Seed ^ 0x4A7F2C19);
            var anchorHash = new SpatialHash2D(10f);
            var mushroomTargets = new List<Vector3>(256);
            var logMushroomTargets = new List<Vector3>(96);
            var decalTargets = new List<Vector3>(160);
            var rapidsSpraySpots = new List<Vector3>(32);

            // Compute shrine center early so all prop scatter loops respect its exclusion cleanly
            Vector2 shrineBaseXZ = ResolveShrineCenterXZ();

            // 1. Lighting, HDRP Global Volume (Sky, Volumetric Fog, Clouds, Post-Processing, Fixed Exposure)
            SetupLightingAndAtmosphere(ctx);

            // 2. Full-Valley Native HDRP Water Surface + Crystal Shallow Aquatic Detail
            bool hasWater = SetupForestWater(ctx, rng);

            // 3. Hero Landmarks: Widened Stone River Bridge, Clearing Woodland Shrine & Basin Overlook Pillar
            int landmarkCount = PlaceHeroLandmarks(ctx, rng, shrineBaseXZ, anchorHash, mushroomTargets, decalTargets);

            // 4. Curated Forest-Floor Storytelling Vignette (for PreviewCam_ForestFloorDetail)
            int vignetteCount = PlaceForestFloorHeroVignette(ctx, rng, anchorHash, mushroomTargets, logMushroomTargets, decalTargets);

            // 5. Rugged Boulders & Crag Outcrops (Bluffs, Cut-Banks, Basin, Ridges, Trail Borders)
            int rockCount = PlaceRocksAndBoulders(ctx, rng, shrineBaseXZ, anchorHash, mushroomTargets, decalTargets);

            // 6. Detailed River Geology: Rapids Boulders, Island Rocks, Shoal Cobbles & Snagged Driftwood
            int riverStoneCount = PlaceRiverGeologyAndShoals(ctx, rng, anchorHash, rapidsSpraySpots);
            int driftwoodCount = PlaceRiverDriftwood(ctx, rng, anchorHash, rapidsSpraySpots);

            // 7. Woodland Floor Detail: Fallen Logs, Log Piles, Stumps, Compact Roots, Branches/Cones, Anthills & 32 Mushroom Species
            int woodlandCount = PlaceWoodlandProps(ctx, rng, shrineBaseXZ, anchorHash, mushroomTargets, logMushroomTargets, decalTargets);

            // 8. Native HDRP Conforming Ground Decals (Pine Needles, Moss & Woodland Litter)
            int decalCount = PlaceHdrpGroundDecals(ctx, rng, decalTargets);

            // 9. Distant 360-Degree Alpine Horizon Mountains (Ringed cleanly outside 512x512m)
            int backdropCount = PlaceBackdropMountains(ctx, rng);

            // 10. Wind Zones, Rapids Spray/Mist VFX, Sunlit Dust Motes & Multi-Bend Spatial River Audio
            int audioVfxCount = SetupWindVfxAndAudio(ctx, hasWater, rapidsSpraySpots);

            // Sync all placed colliders before sightline verification
            Physics.SyncTransforms();

            // 11. Main Camera & 5 Unobstructed 1280x720 Preview Cameras
            SetupCameras(ctx, shrineBaseXZ);

            ctx.BuildLog.Add(
                $"[AtmosphereProps] 512m HDRP golden-hour lighting/sky/volumetric-fog (Fixed EV100=11.75) | " +
                $"Water={(hasWater ? $"HDRP WaterSurface @ Y={ctx.WaterHeight:F2}m" : "none")} | " +
                $"Landmarks={landmarkCount}, FloorVignette={vignetteCount}, Rocks={rockCount}, RiverStones={riverStoneCount}, " +
                $"Driftwood={driftwoodCount}, WoodlandProps={woodlandCount}, Decals={decalCount}, Backdrops={backdropCount}, AudioVFX={audioVfxCount} | " +
                $"Cameras: Main + {ctx.PreviewCameras.Count} PreviewCams.");
        }

        private static Vector2 ResolveShrineCenterXZ()
        {
            Vector3 clearing = ForestTerrainModule.ClearingCenter;
            Vector2 candidate = new Vector2(clearing.x - 10.5f, clearing.z + 15.0f);
            if (ForestTerrainModule.IsOnPath(candidate.x, candidate.y, 4.5f))
            {
                candidate = new Vector2(clearing.x - 14.0f, clearing.z + 13.0f);
            }

            return candidate;
        }

        // ---------------------------------------------------------------------
        // 1. HDRP Lighting & Global Volume Atmosphere (Scaled for 512x512m)
        // ---------------------------------------------------------------------

        private static void SetupLightingAndAtmosphere(ForestBuildContext ctx)
        {
            Transform lightingRoot = ctx.LightingRoot ?? ctx.GetOrCreateChild(ctx.SceneRoot, "Lighting");

            // Golden-hour late-afternoon directional sun:
            // Pitch 28° gives long sculptural shadows across rugged hills, fallen logs & boulders;
            // Yaw 75° places sun disc in WSW sky (azimuth 255°), shining ENE so all 5 preview cameras
            // stay 105°–170° away from the sun disc — crisp 3/4 golden cross-lighting, zero glare washout!
            GameObject sunGo = new GameObject("Sun_GoldenHour");
            sunGo.transform.SetParent(lightingRoot, false);
            sunGo.transform.position = new Vector3(0f, 80f, 0f);
            sunGo.transform.rotation = Quaternion.Euler(28f, 75f, 0f);

            Light sunLight = sunGo.AddComponent<Light>();
            sunLight.type = LightType.Directional;
            sunLight.lightUnit = LightUnit.Lux;
            sunLight.intensity = 95000f;
            sunLight.useColorTemperature = true;
            sunLight.colorTemperature = 5100f;
            sunLight.color = new Color(1.0f, 0.97f, 0.92f, 1.0f);
            sunLight.shadows = LightShadows.Soft;

            HDAdditionalLightData hdLight = sunGo.AddComponent<HDAdditionalLightData>();
            hdLight.interactsWithSky = true;
            hdLight.angularDiameter = 1.4f;
            hdLight.affectsVolumetric = true;
            hdLight.volumetricDimmer = 0.72f;
            hdLight.shadowDimmer = 1.0f;
            hdLight.shadowFadeDistance = 360f;
            hdLight.EnableShadows(true);
            hdLight.SetShadowResolutionLevel(3);

            RenderSettings.sun = sunLight;
            RenderSettings.fog = false;

            string outputFolder = ctx.EnsureOutputFolder();
            string profilePath = $"{outputFolder}/ForestGlobalVolumeProfile.asset";
            VolumeProfile profile = CreateOrReplaceVolumeProfile(profilePath);

            VisualEnvironment visualEnv = profile.Add<VisualEnvironment>(overrides: true);
            visualEnv.skyType.Override((int)SkyType.PhysicallyBased);
            visualEnv.skyAmbientMode.Override(SkyAmbientMode.Dynamic);
            visualEnv.cloudType.Override(0);

            PhysicallyBasedSky pbsSky = profile.Add<PhysicallyBasedSky>(overrides: true);
            pbsSky.type.Override(PhysicallyBasedSkyModel.EarthSimple);
            pbsSky.atmosphericScattering.Override(true);
            pbsSky.exposure.Override(0f);
            pbsSky.aerosolDensity.Override(0.011f);
            pbsSky.aerosolAnisotropy.Override(0.65f);
            pbsSky.horizonTint.Override(new Color(1.0f, 0.96f, 0.90f, 1.0f));
            pbsSky.zenithTint.Override(new Color(0.84f, 0.92f, 1.0f, 1.0f));
            pbsSky.groundTint.Override(new Color(0.24f, 0.28f, 0.18f, 1.0f));

            VolumetricClouds clouds = profile.Add<VolumetricClouds>(overrides: true);
            clouds.enable.Override(true);
            clouds.cloudPreset = VolumetricClouds.CloudPresets.Sparse;
            clouds.densityMultiplier.Override(0.24f);
            clouds.shadows.Override(false);

            // Atmospheric & Volumetric Depth Fog calibrated to 512m valley + alpine mountain horizon
            Fog fog = profile.Add<Fog>(overrides: true);
            fog.enabled.Override(true);
            fog.colorMode.Override(FogColorMode.SkyColor);
            fog.tint.Override(new Color(0.95f, 0.97f, 1.0f, 1.0f));
            fog.meanFreePath.Override(540f);
            fog.baseHeight.Override(float.IsInfinity(ctx.WaterHeight) ? 14f : ctx.WaterHeight);
            fog.maximumHeight.Override(115f);
            fog.maxFogDistance.Override(3200f);
            fog.enableVolumetricFog.Override(true);
            fog.albedo.Override(new Color(0.86f, 0.91f, 0.96f, 1.0f));
            fog.depthExtent.Override(180f);
            fog.anisotropy.Override(0.26f);
            fog.globalLightProbeDimmer.Override(0.85f);

            // Fixed Exposure verified in Round 1 Build #4/#5 for vibrant sunlit foliage & crisp woodland shade
            Exposure exposure = profile.Add<Exposure>(overrides: true);
            exposure.mode.Override(ExposureMode.Fixed);
            exposure.fixedExposure.Override(11.75f);
            exposure.compensation.Override(0.0f);

            Tonemapping tonemapping = profile.Add<Tonemapping>(overrides: true);
            tonemapping.mode.Override(TonemappingMode.ACES);

            Bloom bloom = profile.Add<Bloom>(overrides: true);
            bloom.threshold.Override(1.20f);
            bloom.intensity.Override(0.08f);
            bloom.scatter.Override(0.50f);
            bloom.tint.Override(new Color(1.0f, 0.97f, 0.90f, 1.0f));

            ColorAdjustments colorAdj = profile.Add<ColorAdjustments>(overrides: true);
            colorAdj.postExposure.Override(0.0f);
            colorAdj.contrast.Override(8f);
            colorAdj.saturation.Override(10f);

            WhiteBalance whiteBalance = profile.Add<WhiteBalance>(overrides: true);
            whiteBalance.temperature.Override(5f);
            whiteBalance.tint.Override(2f);

            Vignette vignette = profile.Add<Vignette>(overrides: true);
            vignette.intensity.Override(0.18f);
            vignette.smoothness.Override(0.45f);

            ScreenSpaceAmbientOcclusion ssao = profile.Add<ScreenSpaceAmbientOcclusion>(overrides: true);
            ssao.intensity.Override(0.78f);
            ssao.radius.Override(1.6f);
            ssao.directLightingStrength.Override(0.25f);

            // Shadows scaled to 512m valley while keeping close-up floor detail razor-sharp in cascade 0
            HDShadowSettings shadows = profile.Add<HDShadowSettings>(overrides: true);
            shadows.maxShadowDistance.Override(340f);
            shadows.cascadeShadowSplitCount.Override(4);
            shadows.cascadeShadowSplit0.Override(0.05f);
            shadows.cascadeShadowSplit1.Override(0.16f);
            shadows.cascadeShadowSplit2.Override(0.42f);

            MicroShadowing microShadow = profile.Add<MicroShadowing>(overrides: true);
            microShadow.enable.Override(true);
            microShadow.opacity.Override(0.72f);

            WaterRendering waterRendering = profile.Add<WaterRendering>(overrides: true);
            waterRendering.enable.Override(true);

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            GameObject globalVolGo = new GameObject("GlobalVolume_ForestAtmosphere");
            globalVolGo.transform.SetParent(lightingRoot, false);
            Volume globalVol = globalVolGo.AddComponent<Volume>();
            globalVol.isGlobal = true;
            globalVol.priority = 1f;
            globalVol.weight = 1f;
            globalVol.sharedProfile = profile;

            // Delicate low-lying Local Volumetric Mist hovering over the Scenic River Basin & Hero Island Reach
            if (!float.IsInfinity(ctx.WaterHeight))
            {
                CreateLocalRiverMist(
                    lightingRoot,
                    "LocalVolumetricFog_RiverBasinMist",
                    new Vector3(ForestTerrainModule.PondCenter.x, ctx.WaterHeight + 2.6f, ForestTerrainModule.PondCenter.z),
                    new Vector3(76f, 6.5f, 58f),
                    meanFreePath: 215f);

                CreateLocalRiverMist(
                    lightingRoot,
                    "LocalVolumetricFog_HeroIslandMist",
                    new Vector3(ForestTerrainModule.RiverIslandCenter.x, ctx.WaterHeight + 2.5f, ForestTerrainModule.RiverIslandCenter.z),
                    new Vector3(72f, 6.0f, 48f),
                    meanFreePath: 230f);
            }
        }

        private static void CreateLocalRiverMist(Transform parent, string name, Vector3 pos, Vector3 size, float meanFreePath)
        {
            GameObject mistGo = new GameObject(name);
            mistGo.transform.SetParent(parent, false);
            mistGo.transform.position = pos;

            LocalVolumetricFog localFog = mistGo.AddComponent<LocalVolumetricFog>();
            localFog.parameters.albedo = new Color(0.90f, 0.94f, 0.98f, 1.0f);
            localFog.parameters.meanFreePath = meanFreePath;
            localFog.parameters.blendingMode = LocalVolumetricFogBlendingMode.Additive;
            localFog.parameters.size = size;
            localFog.parameters.positiveFade = new Vector3(0.35f, 0.45f, 0.35f);
            localFog.parameters.negativeFade = new Vector3(0.35f, 0.25f, 0.35f);
        }

        private static VolumeProfile CreateOrReplaceVolumeProfile(string assetPath)
        {
            VolumeProfile existing = AssetDatabase.LoadAssetAtPath<VolumeProfile>(assetPath);
            if (existing != null)
            {
                AssetDatabase.DeleteAsset(assetPath);
            }

            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, assetPath);
            return profile;
        }

        // ---------------------------------------------------------------------
        // 2. Full-Valley Native HDRP Water Surface + Crystal Shoal Fish
        // ---------------------------------------------------------------------

        private static bool SetupForestWater(ForestBuildContext ctx, System.Random rng)
        {
            if (float.IsInfinity(ctx.WaterHeight) || float.IsNaN(ctx.WaterHeight))
            {
                return false;
            }

            Transform waterParent = ctx.GetOrCreateChild(ctx.PropsRoot, "Water");
            GameObject waterGo = new GameObject("ForestRiverAndBasin_Water");
            waterGo.transform.SetParent(waterParent, false);

            Vector3 terrainCenter = ForestTerrainModule.Bounds.center;
            Vector3 terrainSize = ForestTerrainModule.TerrainSize;
            waterGo.transform.position = new Vector3(terrainCenter.x, ctx.WaterHeight, terrainCenter.z);
            waterGo.transform.rotation = Quaternion.identity;
            waterGo.transform.localScale = new Vector3(terrainSize.x + 2f, 1f, terrainSize.z + 2f);

            // Realistic woodland river presentation:
            // Crystal-clear refractive shallows revealing submerged cobbles/shoals, deeper emerald-teal
            // absorption in the 2.5–3.2m main thalweg & basin, lively surface ripples & gentle caustics.
            WaterSurface water = waterGo.AddComponent<WaterSurface>();
            water.surfaceType = WaterSurfaceType.OceanSeaLake;
            water.geometryType = WaterGeometryType.Quad;
            water.repetitionSize = 72f;
            water.largeWindSpeed = 9.5f;
            water.largeChaos = 0.65f;
            water.ripples = true;
            water.ripplesWindSpeed = 8.0f;
            water.ripplesChaos = 0.78f;
            water.foam = true;
            water.simulationFoamAmount = 0.12f;
            water.foamTextureTiling = 0.22f;
            water.startSmoothness = 0.94f;
            water.endSmoothness = 0.85f;
            water.refractionColor = new Color(0.06f, 0.27f, 0.22f, 1.0f);
            water.scatteringColor = new Color(0.02f, 0.14f, 0.12f, 1.0f);
            water.maxRefractionDistance = 0.90f;
            water.absorptionDistance = 3.2f;
            water.caustics = true;
            water.causticsIntensity = 0.48f;
            water.causticsTilingFactor = 1.35f;
            water.underWater = false;

            // Subtle aquatic detail: 10 woodland trout & perch hovering gently underwater in clear shoals
            List<GameObject> fishPool = LoadVerifiedPrefabs(ShallowFishPrefabs);
            if (fishPool.Count > 0)
            {
                int fishPlaced = 0;
                for (int attempt = 0; attempt < 90 && fishPlaced < 10; attempt++)
                {
                    float t = Range(rng, 0.26f, 0.76f);
                    Vector3 rPt = ForestTerrainModule.GetCreekPoint(t);
                    Vector3 rTan = ForestTerrainModule.GetCreekTangent(t);
                    Vector2 perp = new Vector2(-rTan.z, rTan.x).normalized;
                    float lateral = Range(rng, -ForestTerrainModule.GetRiverHalfWidthAt(t) * 0.75f, ForestTerrainModule.GetRiverHalfWidthAt(t) * 0.75f);
                    float x = rPt.x + perp.x * lateral;
                    float z = rPt.z + perp.y * lateral;

                    float depth = ForestTerrainModule.GetWaterDepth(x, z);
                    if (depth < 0.55f || depth > 1.85f)
                    {
                        continue;
                    }

                    GameObject prefab = Pick(fishPool, rng);
                    GameObject fish = (GameObject)PrefabUtility.InstantiatePrefab(prefab, waterParent);
                    if (fish == null)
                    {
                        continue;
                    }

                    fish.name = $"WaterFish_{fishPlaced:00}";
                    float fishY = ctx.WaterHeight - Range(rng, 0.30f, Mathf.Min(0.75f, depth - 0.20f));
                    float upstreamYaw = Mathf.Atan2(-rTan.x, -rTan.z) * Mathf.Rad2Deg + Range(rng, -20f, 20f);
                    fish.transform.position = new Vector3(x, fishY, z);
                    fish.transform.rotation = Quaternion.Euler(0f, upstreamYaw, 0f) * fish.transform.localRotation;
                    fish.transform.localScale *= Range(rng, 0.85f, 1.25f);
                    fishPlaced++;
                }
            }

            return true;
        }

        // ---------------------------------------------------------------------
        // 3. Hero Landmarks: Stone River Bridge, Woodland Shrine & Basin Pillar
        // ---------------------------------------------------------------------

        private static int PlaceHeroLandmarks(
            ForestBuildContext ctx,
            System.Random rng,
            Vector2 shrineBaseXZ,
            SpatialHash2D anchorHash,
            List<Vector3> mushroomTargets,
            List<Vector3> decalTargets)
        {
            Transform landmarksParent = ctx.GetOrCreateChild(ctx.PropsRoot, "Landmarks");
            int count = 0;

            // A) Ancient Stone Arch Bridge sized cleanly to the wider Round 2 river crossing (~13.4m water, ±11.5m banks)
            GameObject bridgePrefab = LoadVerifiedPrefab(StoneBridgePrefabPath);
            if (bridgePrefab != null)
            {
                Vector3 crossing = ForestTerrainModule.CreekCrossingPoint;
                Vector3 crossDir = ForestTerrainModule.CreekCrossingDirection;
                float bankY = ForestTerrainModule.CreekCrossingBankElevation;
                float creekBedY = ForestTerrainModule.GetHeight(crossing.x, crossing.z);

                GameObject bridge = InstantiateBridgeAligned(bridgePrefab, landmarksParent, crossing, crossDir, bankY, creekBedY);
                if (bridge != null)
                {
                    anchorHash.Add(crossing);
                    count++;
                }
            }

            // B) Ancient Woodland Shrine on the N/NW rim of the sunlit 48m central clearing
            Vector3 clearingCenter = ForestTerrainModule.ClearingCenter;
            Vector2 lookAtClearing = (new Vector2(clearingCenter.x, clearingCenter.z) - shrineBaseXZ).normalized;
            float shrineFacingYaw = Mathf.Atan2(lookAtClearing.x, lookAtClearing.y) * Mathf.Rad2Deg;

            GameObject statuePrefab = LoadVerifiedPrefab(StoneStatuePrefabPath);
            if (statuePrefab != null)
            {
                GameObject statue = PlaceNormalizedGroundedPrefab(
                    statuePrefab,
                    landmarksParent,
                    "Landmark_ForestTotemStatue",
                    shrineBaseXZ.x,
                    shrineBaseXZ.y,
                    targetSize: 3.6f,
                    sizeMode: SizeAxisMode.Height,
                    yawDegrees: shrineFacingYaw,
                    maxTiltDegrees: 2.0f,
                    embedSink: 0.25f,
                    rng: rng);
                if (statue != null)
                {
                    anchorHash.Add(statue.transform.position);
                    mushroomTargets.Add(statue.transform.position);
                    decalTargets.Add(statue.transform.position);
                    count++;
                }
            }

            GameObject pillarPrefab = LoadVerifiedPrefab(ArchwayPillarPrefabPath);
            if (pillarPrefab != null)
            {
                Vector2 perp = new Vector2(-lookAtClearing.y, lookAtClearing.x);
                Vector2 leftPillarXZ = shrineBaseXZ + perp * 4.2f - lookAtClearing * 1.4f;
                Vector2 rightPillarXZ = shrineBaseXZ - perp * 4.5f - lookAtClearing * 1.0f;

                if (!ForestTerrainModule.IsOnPath(leftPillarXZ.x, leftPillarXZ.y, 2.8f) &&
                    !ForestTerrainModule.IsUnderwater(leftPillarXZ.x, leftPillarXZ.y, 0.5f))
                {
                    GameObject p1 = PlaceNormalizedGroundedPrefab(
                        pillarPrefab,
                        landmarksParent,
                        "Landmark_ShrineArchPillar_Left",
                        leftPillarXZ.x,
                        leftPillarXZ.y,
                        targetSize: 4.8f,
                        sizeMode: SizeAxisMode.Height,
                        yawDegrees: shrineFacingYaw + 18f,
                        maxTiltDegrees: 3f,
                        embedSink: 0.28f,
                        rng: rng);
                    if (p1 != null)
                    {
                        anchorHash.Add(p1.transform.position);
                        mushroomTargets.Add(p1.transform.position);
                        count++;
                    }
                }

                if (!ForestTerrainModule.IsOnPath(rightPillarXZ.x, rightPillarXZ.y, 2.8f) &&
                    !ForestTerrainModule.IsUnderwater(rightPillarXZ.x, rightPillarXZ.y, 0.5f))
                {
                    GameObject p2 = PlaceNormalizedGroundedPrefab(
                        pillarPrefab,
                        landmarksParent,
                        "Landmark_ShrineArchPillar_Right",
                        rightPillarXZ.x,
                        rightPillarXZ.y,
                        targetSize: 4.1f,
                        sizeMode: SizeAxisMode.Height,
                        yawDegrees: shrineFacingYaw - 22f,
                        maxTiltDegrees: 4f,
                        embedSink: 0.30f,
                        rng: rng);
                    if (p2 != null)
                    {
                        anchorHash.Add(p2.transform.position);
                        mushroomTargets.Add(p2.transform.position);
                        count++;
                    }
                }

                // Weathered lone stone pillar overlooking the sunlit eastern shore of the 37m Scenic River Basin
                Vector3 pondCenter = ForestTerrainModule.PondCenter;
                Vector2 basinPillarXZ = new Vector2(pondCenter.x + ForestTerrainModule.PondRadius + 4.5f, pondCenter.z - 5.0f);
                if (!ForestTerrainModule.IsOnPath(basinPillarXZ.x, basinPillarXZ.y, 3.0f) &&
                    !ForestTerrainModule.IsInCreek(basinPillarXZ.x, basinPillarXZ.y, 1.0f))
                {
                    GameObject p3 = PlaceNormalizedGroundedPrefab(
                        pillarPrefab,
                        landmarksParent,
                        "Landmark_RiverBasinPillar",
                        basinPillarXZ.x,
                        basinPillarXZ.y,
                        targetSize: 4.6f,
                        sizeMode: SizeAxisMode.Height,
                        yawDegrees: -52f,
                        maxTiltDegrees: 5f,
                        embedSink: 0.30f,
                        rng: rng);
                    if (p3 != null)
                    {
                        anchorHash.Add(p3.transform.position);
                        mushroomTargets.Add(p3.transform.position);
                        count++;
                    }
                }
            }

            // Weathered Abbey Ruin Wall curving gracefully behind the clearing shrine
            GameObject abbeyPrefab = LoadVerifiedPrefab(AbbeyWallRuinsPrefabPath);
            if (abbeyPrefab != null)
            {
                Vector2 wallXZ = shrineBaseXZ - lookAtClearing * 5.8f;
                if (ForestTerrainModule.IsInsideBounds(wallXZ.x, wallXZ.y, 16f) &&
                    !ForestTerrainModule.IsOnPath(wallXZ.x, wallXZ.y, 3.8f) &&
                    !ForestTerrainModule.IsUnderwater(wallXZ.x, wallXZ.y, 0.8f))
                {
                    GameObject wall = PlaceNormalizedGroundedPrefab(
                        abbeyPrefab,
                        landmarksParent,
                        "Landmark_AncientAbbeyWall",
                        wallXZ.x,
                        wallXZ.y,
                        targetSize: 11.2f,
                        sizeMode: SizeAxisMode.MaxHorizontal,
                        yawDegrees: shrineFacingYaw + 90f,
                        maxTiltDegrees: 1.5f,
                        embedSink: 0.50f,
                        rng: rng);
                    if (wall != null)
                    {
                        anchorHash.Add(wall.transform.position);
                        decalTargets.Add(wall.transform.position);
                        count++;
                    }
                }
            }

            return count;
        }

        private static GameObject InstantiateBridgeAligned(
            GameObject bridgePrefab,
            Transform parent,
            Vector3 crossingPoint,
            Vector3 crossingDir,
            float bankElevation,
            float creekBedY)
        {
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(bridgePrefab, parent);
            if (go == null)
            {
                return null;
            }

            go.name = "Landmark_StoneCreekBridge";
            go.isStatic = true;

            Quaternion baseRot = go.transform.localRotation;
            Vector3 baseScale = go.transform.localScale;
            go.transform.position = Vector3.zero;
            Physics.SyncTransforms();

            if (!TryGetPrimaryBounds(go.transform, out Bounds rawBounds))
            {
                go.transform.position = new Vector3(crossingPoint.x, bankElevation - 1.2f, crossingPoint.z);
                return go;
            }

            bool spanAlongX = rawBounds.size.x >= rawBounds.size.z;
            float rawSpan = Mathf.Max(0.1f, spanAlongX ? rawBounds.size.x : rawBounds.size.z);
            float rawWidth = Mathf.Max(0.1f, spanAlongX ? rawBounds.size.z : rawBounds.size.x);
            float rawHeight = Mathf.Max(0.1f, rawBounds.size.y);

            Vector2 dir2D = new Vector2(crossingDir.x, crossingDir.z);
            if (dir2D.sqrMagnitude < 1e-4f)
            {
                dir2D = Vector2.up;
            }
            dir2D.Normalize();

            float targetYaw = Mathf.Atan2(dir2D.x, dir2D.y) * Mathf.Rad2Deg;
            float yawAdjust = spanAlongX ? (targetYaw - 90f) : targetYaw;
            go.transform.rotation = Quaternion.Euler(0f, yawAdjust, 0f) * baseRot;

            // Round 2 River Narrows (~13.4m water, ±11.5m banks):
            // 24.5m span embeds both stone abutments solidly into the dirt trail approaches,
            // 5.4m cross-span deck width matches the 5.6m walkable dirt trail cleanly!
            const float desiredSpan = 24.5f;
            const float desiredDeckWidth = 5.4f;
            float uniformFactor = desiredSpan / rawSpan;

            float scaledWidth = rawWidth * uniformFactor;
            float widthStretch = Mathf.Clamp(desiredDeckWidth / Mathf.Max(0.1f, scaledWidth), 1.0f, 5.2f);

            float scaledHeight = rawHeight * uniformFactor;
            float desiredTotalHeight = Mathf.Max(scaledHeight + 0.45f, (bankElevation + 1.35f) - (creekBedY - 0.15f));
            float heightStretch = Mathf.Clamp(desiredTotalHeight / Mathf.Max(0.1f, scaledHeight), 1.0f, 1.55f);

            Vector3 scaleVec = baseScale * uniformFactor;
            Vector3 worldCrossDir = new Vector3(dir2D.y, 0f, -dir2D.x);
            scaleVec = MultiplyDominantLocalAxis(go.transform, scaleVec, Vector3.up, heightStretch);
            scaleVec = MultiplyDominantLocalAxis(go.transform, scaleVec, worldCrossDir, widthStretch);

            go.transform.localScale = scaleVec;
            Physics.SyncTransforms();

            if (TryGetPrimaryBounds(go.transform, out Bounds worldBounds))
            {
                // Seat pier bottoms directly on/in the riverbed (zero floating gap) while road deck meets banks seamlessly
                float targetBottomY = Mathf.Min(creekBedY + 0.05f, (bankElevation + 1.35f) - worldBounds.size.y);
                Vector3 delta = new Vector3(
                    crossingPoint.x - worldBounds.center.x,
                    targetBottomY - worldBounds.min.y,
                    crossingPoint.z - worldBounds.center.z);
                go.transform.position += delta;
            }

            EnsureStaticHierarchy(go);
            return go;
        }

        private static Vector3 MultiplyDominantLocalAxis(Transform tr, Vector3 scale, Vector3 worldAxis, float factor)
        {
            Vector3 localDir = tr.InverseTransformDirection(worldAxis);
            float ax = Mathf.Abs(localDir.x);
            float ay = Mathf.Abs(localDir.y);
            float az = Mathf.Abs(localDir.z);

            if (ax >= ay && ax >= az)
            {
                scale.x *= factor;
            }
            else if (ay >= az)
            {
                scale.y *= factor;
            }
            else
            {
                scale.z *= factor;
            }

            return scale;
        }

        // ---------------------------------------------------------------------
        // 4. Curated Forest-Floor Storytelling Vignette (PreviewCam_ForestFloorDetail)
        // ---------------------------------------------------------------------

        private static int PlaceForestFloorHeroVignette(
            ForestBuildContext ctx,
            System.Random rng,
            SpatialHash2D anchorHash,
            List<Vector3> mushroomTargets,
            List<Vector3> logMushroomTargets,
            List<Vector3> decalTargets)
        {
            Transform rocksParent = ctx.GetOrCreateChild(ctx.PropsRoot, "Rocks");
            Transform logsParent = ctx.GetOrCreateChild(ctx.PropsRoot, "FallenLogs");
            Transform stumpsParent = ctx.GetOrCreateChild(ctx.PropsRoot, "StumpsAndRoots");
            Transform clutterParent = ctx.GetOrCreateChild(ctx.PropsRoot, "ForestClutter");
            Transform mushroomsParent = ctx.GetOrCreateChild(ctx.PropsRoot, "Mushrooms");

            List<GameObject> mossyBoulders = LoadVerifiedPrefabs(MossyHeroBoulderPrefabs);
            List<GameObject> mediumBoulders = LoadVerifiedPrefabs(MediumBoulderPrefabs);
            List<GameObject> logs = LoadVerifiedPrefabs(FallenLogPrefabs);
            List<GameObject> stumps = LoadVerifiedPrefabs(StumpPrefabs);
            List<GameObject> branchesAndCones = LoadVerifiedPrefabs(BranchAndConePrefabs);
            List<GameObject> mushrooms = LoadVerifiedPrefabs(GroundMushroomPrefabs);
            List<GameObject> shelfMushrooms = LoadVerifiedPrefabs(LogShelfMushroomPrefabs);

            Vector2 vc = FloorVignetteCenterXZ;
            int count = 0;

            // 1. Hero Thick Fallen Pine Log (normalized to 5.8m long!) resting diagonally across the NE sightline
            if (logs.Count > 0)
            {
                GameObject primaryLogPrefab = logs.Count > 5 ? logs[5] : logs[0]; // Prefab_Forest_pine_08_Log / 04_log
                Vector2 logXZ = vc + new Vector2(0.5f, -0.3f);
                GameObject logGo = PlaceNormalizedGroundedPrefab(
                    primaryLogPrefab,
                    logsParent,
                    "HeroVignette_FallenPineLog",
                    logXZ.x,
                    logXZ.y,
                    targetSize: 5.8f,
                    sizeMode: SizeAxisMode.MaxHorizontal,
                    yawDegrees: 128f,
                    maxTiltDegrees: 4f,
                    embedSink: 0.20f,
                    rng: rng);
                if (logGo != null)
                {
                    anchorHash.Add(logGo.transform.position);
                    logMushroomTargets.Add(logGo.transform.position);
                    decalTargets.Add(logGo.transform.position);
                    count++;
                }

                // Second weathered fallen pine trunk tucked right-back for layered depth
                Vector2 log2XZ = vc + new Vector2(3.8f, 2.6f);
                GameObject secondaryLogPrefab = logs.Count > 2 ? logs[2] : logs[0];
                GameObject log2 = PlaceNormalizedGroundedPrefab(
                    secondaryLogPrefab,
                    logsParent,
                    "HeroVignette_FallenPineLog_Back",
                    log2XZ.x,
                    log2XZ.y,
                    targetSize: 4.6f,
                    sizeMode: SizeAxisMode.MaxHorizontal,
                    yawDegrees: 48f,
                    maxTiltDegrees: 5f,
                    embedSink: 0.18f,
                    rng: rng);
                if (log2 != null)
                {
                    anchorHash.Add(log2.transform.position);
                    logMushroomTargets.Add(log2.transform.position);
                    count++;
                }
            }

            // 2. Hero Massive Mossy Boulder Outcrop + 2 companion mossy stones framing left-midground
            if (mossyBoulders.Count > 0)
            {
                Vector2 rockXZ = vc + new Vector2(-2.4f, 2.5f);
                GameObject heroRock = PlaceNormalizedGroundedPrefab(
                    mossyBoulders[0],
                    rocksParent,
                    "HeroVignette_MossyBoulder",
                    rockXZ.x,
                    rockXZ.y,
                    targetSize: 3.7f,
                    sizeMode: SizeAxisMode.MaxHorizontal,
                    yawDegrees: 42f,
                    maxTiltDegrees: 7f,
                    embedSink: 0.62f,
                    rng: rng);
                if (heroRock != null)
                {
                    anchorHash.Add(heroRock.transform.position);
                    mushroomTargets.Add(heroRock.transform.position);
                    decalTargets.Add(heroRock.transform.position);
                    count++;
                }

                if (mediumBoulders.Count > 0)
                {
                    Vector2 comp1 = vc + new Vector2(-0.5f, 3.8f);
                    Vector2 comp2 = vc + new Vector2(3.1f, -1.5f);
                    if (PlaceNormalizedGroundedPrefab(Pick(mediumBoulders, rng), rocksParent, "HeroVignette_CompanionRock_01", comp1.x, comp1.y, 1.7f, SizeAxisMode.MaxHorizontal, 110f, 10f, 0.34f, rng) != null) count++;
                    if (PlaceNormalizedGroundedPrefab(Pick(mediumBoulders, rng), rocksParent, "HeroVignette_CompanionRock_02", comp2.x, comp2.y, 1.4f, SizeAxisMode.MaxHorizontal, 240f, 10f, 0.30f, rng) != null) count++;
                }
            }

            // 3. Prominent Weathered Mossy Pine Stumps flanking the fallen log & mossy boulder
            if (stumps.Count > 5)
            {
                Vector2 s1 = vc + new Vector2(2.6f, 0.7f);
                Vector2 s2 = vc + new Vector2(-3.1f, 0.3f);
                GameObject st1 = PlaceNormalizedGroundedPrefab(stumps[5], stumpsParent, "HeroVignette_MossyStump_01", s1.x, s1.y, 1.55f, SizeAxisMode.MaxHorizontal, 28f, 4f, 0.20f, rng);
                if (st1 != null) { anchorHash.Add(st1.transform.position); mushroomTargets.Add(st1.transform.position); count++; }

                GameObject st2 = PlaceNormalizedGroundedPrefab(stumps[7], stumpsParent, "HeroVignette_MossyStump_02", s2.x, s2.y, 1.35f, SizeAxisMode.MaxHorizontal, 195f, 4f, 0.18f, rng);
                if (st2 != null) { anchorHash.Add(st2.transform.position); mushroomTargets.Add(st2.transform.position); count++; }
            }

            // 4. Dense Pine-Needle Boughs, Broken Branches & Pine Cone Groups framing the foreground
            if (branchesAndCones.Count > 0)
            {
                Vector2 camClearXZ = vc + new Vector2(-4.2f, -4.2f);
                for (int i = 0; i < 24; i++)
                {
                    float a = (i / 24f) * Mathf.PI * 2f + Range(rng, -0.18f, 0.18f);
                    float r = Range(rng, 1.0f, 5.2f);
                    float x = vc.x + Mathf.Cos(a) * r;
                    float z = vc.y + Mathf.Sin(a) * r;
                    if (Vector2.Distance(new Vector2(x, z), camClearXZ) < 1.8f)
                    {
                        continue;
                    }

                    if (PlaceNaturalGroundedPrefab(
                        Pick(branchesAndCones, rng),
                        clutterParent,
                        $"HeroVignette_FloorLitter_{i:00}",
                        x,
                        z,
                        scaleMultiplier: Range(rng, 0.95f, 1.40f),
                        yawDegrees: Range(rng, 0f, 360f),
                        alignToTerrainWeight: 0.88f,
                        embedSink: 0.04f) != null)
                    {
                        count++;
                    }
                }
            }

            // 5. Vibrant Wild Mushroom Clusters (Fly Amanita, Chanterelle, Bolete, Pennybun + Bracket Fungi!)
            if (mushrooms.Count > 0)
            {
                Vector2[] mushroomOffsets =
                {
                    new Vector2(-0.9f, -1.4f), new Vector2(-0.4f, -1.7f), new Vector2(-1.3f, -1.1f),
                    new Vector2(0.8f, -1.4f), new Vector2(1.3f, -1.1f), new Vector2(1.1f, -1.7f),
                    new Vector2(-1.8f, 0.8f), new Vector2(-2.2f, 1.1f), new Vector2(-1.5f, 1.3f),
                    new Vector2(2.1f, 0.2f), new Vector2(2.5f, 0.6f), new Vector2(1.9f, 0.9f),
                    new Vector2(0.2f, 1.4f), new Vector2(0.6f, 1.8f), new Vector2(-0.2f, 1.9f),
                    new Vector2(-2.6f, -0.3f), new Vector2(-2.9f, -0.7f), new Vector2(1.8f, -2.0f),
                    new Vector2(-0.5f, -2.3f), new Vector2(0.3f, -2.2f)
                };

                for (int i = 0; i < mushroomOffsets.Length; i++)
                {
                    Vector2 mPos = vc + mushroomOffsets[i];
                    // Favor iconic red-cap fly amanita & warm boletes in the foreground vignette
                    GameObject mPrefab = (i < 8) ? mushrooms[i % 3] : Pick(mushrooms, rng);
                    if (PlaceNormalizedGroundedPrefab(
                        mPrefab,
                        mushroomsParent,
                        $"HeroVignette_Mushroom_{i:00}",
                        mPos.x,
                        mPos.y,
                        targetSize: Range(rng, 0.26f, 0.44f),
                        sizeMode: SizeAxisMode.Height,
                        yawDegrees: Range(rng, 0f, 360f),
                        maxTiltDegrees: 10f,
                        embedSink: 0.03f,
                        rng: rng) != null)
                    {
                        count++;
                    }
                }
            }

            if (shelfMushrooms.Count > 0)
            {
                Vector2[] conkOffsets =
                {
                    new Vector2(0.0f, -0.7f), new Vector2(0.9f, -0.2f), new Vector2(1.5f, -0.6f),
                    new Vector2(2.4f, 0.5f), new Vector2(-2.8f, 0.2f)
                };
                for (int i = 0; i < conkOffsets.Length; i++)
                {
                    Vector2 cPos = vc + conkOffsets[i];
                    if (PlaceNormalizedGroundedPrefab(
                        shelfMushrooms[i % shelfMushrooms.Count],
                        mushroomsParent,
                        $"HeroVignette_BracketConk_{i:00}",
                        cPos.x,
                        cPos.y,
                        targetSize: Range(rng, 0.30f, 0.44f),
                        sizeMode: SizeAxisMode.MaxHorizontal,
                        yawDegrees: Range(rng, 0f, 360f),
                        maxTiltDegrees: 12f,
                        embedSink: 0.04f,
                        rng: rng) != null)
                    {
                        count++;
                    }
                }
            }

            // Guarantee lush ground decals right beneath the floor-detail vignette
            decalTargets.Add(ForestTerrainModule.GetPoint(vc.x, vc.y));
            decalTargets.Add(ForestTerrainModule.GetPoint(vc.x - 2.2f, vc.y + 1.5f));
            decalTargets.Add(ForestTerrainModule.GetPoint(vc.x + 2.4f, vc.y - 1.2f));

            return count;
        }

        // ---------------------------------------------------------------------
        // 5. Rugged Boulders & Crag Outcrops (Target: 280–360+ across 512x512m)
        // ---------------------------------------------------------------------

        private static int PlaceRocksAndBoulders(
            ForestBuildContext ctx,
            System.Random rng,
            Vector2 shrineBaseXZ,
            SpatialHash2D anchorHash,
            List<Vector3> mushroomTargets,
            List<Vector3> decalTargets)
        {
            Transform rocksParent = ctx.GetOrCreateChild(ctx.PropsRoot, "Rocks");

            List<GameObject> largeBoulders = LoadVerifiedPrefabs(LargeBoulderPrefabs);
            List<GameObject> mossyBoulders = LoadVerifiedPrefabs(MossyHeroBoulderPrefabs);
            List<GameObject> cliffWalls = LoadVerifiedPrefabs(CliffWallPrefabs);
            List<GameObject> mediumBoulders = LoadVerifiedPrefabs(MediumBoulderPrefabs);

            Vector3 crossing = ForestTerrainModule.CreekCrossingPoint;
            Vector2 crossingXZ = new Vector2(crossing.x, crossing.z);
            Vector3 pondCenter = ForestTerrainModule.PondCenter;
            float pondR = ForestTerrainModule.PondRadius;

            int count = 0;

            // A) 4 Neat Outboard Bridge-Bank Anchor Boulders framing the widened 24.5x5.4m Stone Bridge
            Vector3 dir = ForestTerrainModule.CreekCrossingDirection;
            Vector2 fwd = new Vector2(dir.x, dir.z).normalized;
            Vector2 right = new Vector2(fwd.y, -fwd.x);
            float[] sideSigns = { -1f, 1f };
            float[] endSigns = { -1f, 1f };
            for (int e = 0; e < endSigns.Length; e++)
            {
                for (int s = 0; s < sideSigns.Length; s++)
                {
                    Vector2 abutmentXZ = crossingXZ
                        + fwd * (endSigns[e] * Range(rng, 10.6f, 12.6f))
                        + right * (sideSigns[s] * Range(rng, 5.2f, 6.6f));

                    GameObject boulderPrefab = Pick(mediumBoulders, rng);
                    if (boulderPrefab != null)
                    {
                        GameObject go = PlaceNormalizedGroundedPrefab(
                            boulderPrefab,
                            rocksParent,
                            $"BridgeBankBoulder_{e}_{s}",
                            abutmentXZ.x,
                            abutmentXZ.y,
                            targetSize: Range(rng, 1.9f, 2.8f),
                            sizeMode: SizeAxisMode.MaxHorizontal,
                            yawDegrees: Range(rng, 0f, 360f),
                            maxTiltDegrees: 12f,
                            embedSink: 0.45f,
                            rng: rng);
                        if (go != null)
                        {
                            anchorHash.Add(go.transform.position);
                            count++;
                        }
                    }
                }
            }

            // B) Scenic River Basin Overlook Boulders (37m emerald pool rim)
            int basinOutcropCount = 18;
            for (int i = 0; i < basinOutcropCount; i++)
            {
                float angle = (i / (float)basinOutcropCount) * Mathf.PI * 2f + Range(rng, -0.14f, 0.14f);
                float dist = pondR + Range(rng, 1.2f, 7.5f);
                float x = pondCenter.x + Mathf.Cos(angle) * dist;
                float z = pondCenter.z + Mathf.Sin(angle) * dist;

                if (!ForestTerrainModule.IsInsideBounds(x, z, 10f) ||
                    ForestTerrainModule.IsOnPath(x, z, 3.6f) ||
                    ForestTerrainModule.IsUnderwater(x, z, 0.25f) ||
                    Vector2.Distance(new Vector2(x, z), crossingXZ) < 18.0f)
                {
                    continue;
                }

                bool isHero = (i % 3 == 0);
                GameObject prefab = isHero ? Pick(mossyBoulders.Count > 0 ? mossyBoulders : largeBoulders, rng) : Pick(mediumBoulders, rng);
                if (prefab == null)
                {
                    continue;
                }

                float size = isHero ? Range(rng, 4.2f, 6.8f) : Range(rng, 2.0f, 3.6f);
                GameObject go = PlaceNormalizedGroundedPrefab(
                    prefab,
                    rocksParent,
                    $"BasinOutcrop_{i:00}",
                    x,
                    z,
                    targetSize: size,
                    sizeMode: SizeAxisMode.MaxHorizontal,
                    yawDegrees: Range(rng, 0f, 360f),
                    maxTiltDegrees: 15f,
                    embedSink: size * 0.20f,
                    rng: rng);
                if (go != null)
                {
                    anchorHash.Add(go.transform.position);
                    if (isHero)
                    {
                        mushroomTargets.Add(go.transform.position);
                        decalTargets.Add(go.transform.position);
                    }
                    count++;
                    count += PlaceCompanionRocks(rocksParent, mediumBoulders, x, z, size * 0.55f, 2, crossingXZ, rng);
                }
            }

            // C) Outer Rocky River Cut-Bank Boulders & Crag Ledges (driven by GetRiverCutBankFactor > 0.25!)
            int cutBankPlaced = 0;
            for (int i = 0; i < 64 && cutBankPlaced < 34; i++)
            {
                float t = Mathf.Lerp(0.05f, 0.95f, (i + Range(rng, 0.1f, 0.9f)) / 64f);
                Vector3 rPt = ForestTerrainModule.GetCreekPoint(t);
                Vector3 rTan = ForestTerrainModule.GetCreekTangent(t);
                Vector2 perp = new Vector2(-rTan.z, rTan.x).normalized;
                float halfW = ForestTerrainModule.GetRiverHalfWidthAt(t);

                // Probe both banks and pick whichever side is the steeper outer rocky cut-bank
                float bestX = 0f, bestZ = 0f, bestScore = 0.22f;
                for (int side = -1; side <= 1; side += 2)
                {
                    float offset = halfW + Range(rng, 2.8f, 9.5f);
                    float cx = rPt.x + perp.x * offset * side;
                    float cz = rPt.z + perp.y * offset * side;
                    if (!ForestTerrainModule.IsInsideBounds(cx, cz, 10f))
                    {
                        continue;
                    }

                    float cutScore = ForestTerrainModule.GetRiverCutBankFactor(cx, cz);
                    if (cutScore > bestScore)
                    {
                        bestScore = cutScore;
                        bestX = cx;
                        bestZ = cz;
                    }
                }

                if (bestScore <= 0.22f)
                {
                    continue;
                }

                if (ForestTerrainModule.IsOnPath(bestX, bestZ, 4.5f) ||
                    ForestTerrainModule.IsUnderwater(bestX, bestZ, 0.35f) ||
                    Vector2.Distance(new Vector2(bestX, bestZ), crossingXZ) < 20.0f ||
                    anchorHash.HasWithin(bestX, bestZ, 6.5f))
                {
                    continue;
                }

                bool bigCrag = bestScore > 0.50f && rng.NextDouble() < 0.65;
                GameObject prefab = bigCrag
                    ? (rng.NextDouble() < 0.35 && cliffWalls.Count > 0 ? Pick(cliffWalls, rng) : Pick(largeBoulders, rng))
                    : Pick(mediumBoulders, rng);
                if (prefab == null)
                {
                    continue;
                }

                float size = bigCrag ? Range(rng, 4.5f, 8.2f) : Range(rng, 2.4f, 4.2f);
                GameObject rock = PlaceNormalizedGroundedPrefab(
                    prefab,
                    rocksParent,
                    $"RiverCutBankBoulder_{cutBankPlaced:00}",
                    bestX,
                    bestZ,
                    targetSize: size,
                    sizeMode: SizeAxisMode.MaxHorizontal,
                    yawDegrees: Range(rng, 0f, 360f),
                    maxTiltDegrees: 16f,
                    embedSink: size * 0.22f,
                    rng: rng);
                if (rock != null)
                {
                    anchorHash.Add(rock.transform.position);
                    mushroomTargets.Add(rock.transform.position);
                    cutBankPlaced++;
                    count++;
                    count += PlaceCompanionRocks(rocksParent, mediumBoulders, bestX, bestZ, size * 0.50f, 2, crossingXZ, rng);
                }
            }

            // D) Dramatic Crag Outcrops across all 9 Interior Hills & Rocky Bluffs
            for (int k = 0; k < KnollCenters.Length; k++)
            {
                Vector2 knoll = KnollCenters[k];
                int clusterCount = 5;
                for (int c = 0; c < clusterCount; c++)
                {
                    float a = (c / (float)clusterCount) * Mathf.PI * 2f + Range(rng, -0.35f, 0.35f);
                    float r = Range(rng, 5f, 32f);
                    float x = knoll.x + Mathf.Cos(a) * r;
                    float z = knoll.y + Mathf.Sin(a) * r;
                    Vector2 xz = new Vector2(x, z);

                    if (!ForestTerrainModule.IsInsideBounds(x, z, 12f) ||
                        ForestTerrainModule.IsOnPath(x, z, 5.0f) ||
                        ForestTerrainModule.IsInClearing(x, z, 3.0f) ||
                        ForestTerrainModule.IsInCreek(x, z, 3.5f) ||
                        Vector2.Distance(xz, crossingXZ) < 22.0f ||
                        Vector2.Distance(xz, shrineBaseXZ) < 14.0f ||
                        Vector2.Distance(xz, FloorVignetteCenterXZ) < 10.0f)
                    {
                        continue;
                    }

                    float steepness = ForestTerrainModule.GetSteepness(x, z);
                    GameObject prefab = (steepness >= 22f && cliffWalls.Count > 0 && c <= 1)
                        ? Pick(cliffWalls, rng)
                        : Pick(largeBoulders, rng);
                    if (prefab == null)
                    {
                        continue;
                    }

                    float targetWidth = Range(rng, 6.0f, 11.0f);
                    GameObject rock = PlaceNormalizedGroundedPrefab(
                        prefab,
                        rocksParent,
                        $"BluffCrag_{k}_{c}",
                        x,
                        z,
                        targetSize: targetWidth,
                        sizeMode: SizeAxisMode.MaxHorizontal,
                        yawDegrees: Range(rng, 0f, 360f),
                        maxTiltDegrees: 14f,
                        embedSink: targetWidth * 0.18f,
                        rng: rng);
                    if (rock != null)
                    {
                        anchorHash.Add(rock.transform.position);
                        count++;
                        count += PlaceCompanionRocks(rocksParent, mediumBoulders, x, z, targetWidth * 0.52f, 2, crossingXZ, rng);
                    }
                }
            }

            // E) Rugged Bluff & Hillside Outcrops across the full 512x512m map (guided by GetRockyBluffMask)
            int bluffPlaced = 0;
            for (int attempt = 0; attempt < 950 && bluffPlaced < 85; attempt++)
            {
                float x = Range(rng, -240f, 240f);
                float z = Range(rng, -240f, 240f);
                float bluffMask = ForestTerrainModule.GetRockyBluffMask(x, z);
                if (bluffMask < 0.24f)
                {
                    continue;
                }

                Vector2 xz = new Vector2(x, z);
                if (ForestTerrainModule.IsOnPath(x, z, 4.5f) ||
                    ForestTerrainModule.IsInClearing(x, z, 2.5f) ||
                    ForestTerrainModule.IsUnderwater(x, z, 0.5f) ||
                    Vector2.Distance(xz, crossingXZ) < 20.0f ||
                    Vector2.Distance(xz, shrineBaseXZ) < 13.0f ||
                    Vector2.Distance(xz, FloorVignetteCenterXZ) < 10.0f ||
                    anchorHash.HasWithin(x, z, 11.0f))
                {
                    continue;
                }

                bool big = bluffMask > 0.52f && rng.NextDouble() < 0.62;
                GameObject prefab = big
                    ? (rng.NextDouble() < 0.25 && cliffWalls.Count > 0 ? Pick(cliffWalls, rng) : Pick(largeBoulders, rng))
                    : Pick(mediumBoulders, rng);
                if (prefab == null)
                {
                    continue;
                }

                float size = big ? Range(rng, 5.2f, 9.2f) : Range(rng, 2.6f, 4.6f);
                GameObject rock = PlaceNormalizedGroundedPrefab(
                    prefab,
                    rocksParent,
                    $"RuggedOutcrop_{bluffPlaced:000}",
                    x,
                    z,
                    targetSize: size,
                    sizeMode: SizeAxisMode.MaxHorizontal,
                    yawDegrees: Range(rng, 0f, 360f),
                    maxTiltDegrees: 16f,
                    embedSink: size * 0.20f,
                    rng: rng);
                if (rock != null)
                {
                    anchorHash.Add(rock.transform.position);
                    if (bluffPlaced < 24)
                    {
                        mushroomTargets.Add(rock.transform.position);
                    }
                    bluffPlaced++;
                    count++;
                    if (big && bluffPlaced % 2 == 0)
                    {
                        count += PlaceCompanionRocks(rocksParent, mediumBoulders, x, z, size * 0.50f, 1, crossingXZ, rng);
                    }
                }
            }

            // F) Trailside, Clearing-Border & Woodland Grove Boulders (framing paths while keeping tread 100% open)
            int trailBoulderCount = 34;
            for (int i = 0; i < trailBoulderCount; i++)
            {
                float t = Mathf.Lerp(0.05f, 0.94f, (i + Range(rng, 0.15f, 0.85f)) / trailBoulderCount);
                Vector3 pathPt = ForestTerrainModule.GetPathPoint(t);
                Vector3 pathTan = ForestTerrainModule.GetPathTangent(t);
                Vector2 perp = new Vector2(-pathTan.z, pathTan.x).normalized;

                float side = (i % 2 == 0) ? 1f : -1f;
                float dist = ForestTerrainModule.PathHalfWidth + Range(rng, 3.0f, 9.5f);
                float x = pathPt.x + perp.x * dist * side;
                float z = pathPt.z + perp.y * dist * side;
                Vector2 xz = new Vector2(x, z);

                if (!ForestTerrainModule.IsInsideBounds(x, z, 10f) ||
                    ForestTerrainModule.IsOnPath(x, z, 2.8f) ||
                    ForestTerrainModule.IsInCreek(x, z, 3.5f) ||
                    Vector2.Distance(xz, crossingXZ) < 19.0f ||
                    Vector2.Distance(xz, shrineBaseXZ) < 11.0f ||
                    Vector2.Distance(xz, FloorVignetteCenterXZ) < 9.5f ||
                    anchorHash.HasWithin(x, z, 5.5f))
                {
                    continue;
                }

                // Keep SW clearing vista corridor clear of foreground lens blockers
                if (Vector2.Distance(xz, new Vector2(ForestTerrainModule.ClearingCenter.x - 10.0f, ForestTerrainModule.ClearingCenter.z - 8.5f)) < 7.0f)
                {
                    continue;
                }

                GameObject prefab = (i % 4 == 0 && mossyBoulders.Count > 0) ? Pick(mossyBoulders, rng) : Pick(mediumBoulders, rng);
                if (prefab == null)
                {
                    continue;
                }

                float size = (i % 4 == 0) ? Range(rng, 2.8f, 4.4f) : Range(rng, 1.5f, 3.0f);
                GameObject rock = PlaceNormalizedGroundedPrefab(
                    prefab,
                    rocksParent,
                    $"TrailEdgeBoulder_{i:00}",
                    x,
                    z,
                    targetSize: size,
                    sizeMode: SizeAxisMode.MaxHorizontal,
                    yawDegrees: Range(rng, 0f, 360f),
                    maxTiltDegrees: 12f,
                    embedSink: size * 0.22f,
                    rng: rng);
                if (rock != null)
                {
                    anchorHash.Add(rock.transform.position);
                    mushroomTargets.Add(rock.transform.position);
                    decalTargets.Add(rock.transform.position);
                    count++;
                }
            }

            return count;
        }

        private static int PlaceCompanionRocks(
            Transform parent,
            List<GameObject> pool,
            float centerX,
            float centerZ,
            float ringRadius,
            int maxCount,
            Vector2 crossingXZ,
            System.Random rng)
        {
            if (pool.Count == 0)
            {
                return 0;
            }

            int added = 0;
            for (int i = 0; i < maxCount; i++)
            {
                float a = Range(rng, 0f, Mathf.PI * 2f);
                float d = ringRadius * Range(rng, 0.72f, 1.32f);
                float x = centerX + Mathf.Cos(a) * d;
                float z = centerZ + Mathf.Sin(a) * d;

                if (!ForestTerrainModule.IsInsideBounds(x, z, 8f) ||
                    ForestTerrainModule.IsOnPath(x, z, 2.8f) ||
                    Vector2.Distance(new Vector2(x, z), crossingXZ) < 16.0f)
                {
                    continue;
                }

                GameObject prefab = Pick(pool, rng);
                float size = Range(rng, 1.1f, 2.3f);
                if (PlaceNormalizedGroundedPrefab(
                    prefab,
                    parent,
                    $"CompanionRock_{added}",
                    x,
                    z,
                    targetSize: size,
                    sizeMode: SizeAxisMode.MaxHorizontal,
                    yawDegrees: Range(rng, 0f, 360f),
                    maxTiltDegrees: 15f,
                    embedSink: size * 0.24f,
                    rng: rng) != null)
                {
                    added++;
                }
            }

            return added;
        }

        // ---------------------------------------------------------------------
        // 6. Detailed River Geology: Rapids Boulders, Islands, Shoals & Driftwood
        // ---------------------------------------------------------------------

        private static int PlaceRiverGeologyAndShoals(
            ForestBuildContext ctx,
            System.Random rng,
            SpatialHash2D anchorHash,
            List<Vector3> rapidsSpraySpots)
        {
            Transform riverStonesParent = ctx.GetOrCreateChild(ctx.PropsRoot, "RiverStones");
            List<GameObject> riverStones = LoadVerifiedPrefabs(RiverStonePrefabs);
            List<GameObject> mossyBoulders = LoadVerifiedPrefabs(MossyHeroBoulderPrefabs);
            List<GameObject> mediumBoulders = LoadVerifiedPrefabs(MediumBoulderPrefabs);

            if (riverStones.Count == 0)
            {
                return 0;
            }

            Vector2 crossingXZ = new Vector2(ForestTerrainModule.CreekCrossingPoint.x, ForestTerrainModule.CreekCrossingPoint.z);
            Vector3 pondCenter = ForestTerrainModule.PondCenter;
            float pondR = ForestTerrainModule.PondRadius;
            int count = 0;

            // A) Emergent Mid-River Islands: Hero Rocky Gravel Island (-64, -56) & Secondary Island (114, -64)
            Vector3[] islandCenters = { ForestTerrainModule.RiverIslandCenter, ForestTerrainModule.SecondaryIslandCenter };
            float[] islandRadii = { ForestTerrainModule.RiverIslandRadius, 8.0f };
            int[] islandTargets = { 26, 16 };

            for (int idx = 0; idx < islandCenters.Length; idx++)
            {
                Vector3 ic = islandCenters[idx];
                float ir = islandRadii[idx];
                int placed = 0;

                for (int attempt = 0; attempt < 160 && placed < islandTargets[idx]; attempt++)
                {
                    float a = (attempt * 2.39996f) + Range(rng, -0.25f, 0.25f);
                    float r = Mathf.Sqrt((float)rng.NextDouble()) * (ir + 3.2f);
                    float x = ic.x + Mathf.Cos(a) * r;
                    float z = ic.z + Mathf.Sin(a) * r * 0.58f;

                    bool onCrown = ForestTerrainModule.IsOnRiverIsland(x, z, 1.4f);
                    bool inShoal = ForestTerrainModule.IsInRiverShoal(x, z);
                    if (!onCrown && !inShoal)
                    {
                        continue;
                    }

                    // Crown gets bold mossy anchor boulders; shoal rim gets smooth rounded river stones
                    bool isAnchorBoulder = onCrown && placed < (idx == 0 ? 5 : 3);
                    GameObject prefab = isAnchorBoulder
                        ? Pick(mossyBoulders.Count > 0 ? mossyBoulders : mediumBoulders, rng)
                        : Pick(riverStones, rng);
                    if (prefab == null)
                    {
                        continue;
                    }

                    float size = isAnchorBoulder ? Range(rng, 2.2f, 3.8f) : Range(rng, 0.85f, 2.1f);
                    GameObject rock = PlaceNormalizedGroundedPrefab(
                        prefab,
                        riverStonesParent,
                        $"IslandStone_{idx}_{placed:00}",
                        x,
                        z,
                        targetSize: size,
                        sizeMode: SizeAxisMode.MaxHorizontal,
                        yawDegrees: Range(rng, 0f, 360f),
                        maxTiltDegrees: 14f,
                        embedSink: size * 0.24f,
                        rng: rng);
                    if (rock != null)
                    {
                        if (isAnchorBoulder)
                        {
                            anchorHash.Add(rock.transform.position);
                        }
                        if (!onCrown && placed % 5 == 0 && rapidsSpraySpots.Count < 16)
                        {
                            rapidsSpraySpots.Add(new Vector3(x, ctx.WaterHeight + 0.15f, z));
                        }
                        placed++;
                        count++;
                    }
                }
            }

            // B) Mid-Stream Rapids Boulders breaking the surface in rapids reaches (GetRiverRapidsFactor > 0.22!)
            int rapidsPlaced = 0;
            for (int attempt = 0; attempt < 420 && rapidsPlaced < 44; attempt++)
            {
                float t = Range(rng, 0.12f, 0.88f);
                Vector3 rPt = ForestTerrainModule.GetCreekPoint(t);
                Vector3 rTan = ForestTerrainModule.GetCreekTangent(t);
                Vector2 perp = new Vector2(-rTan.z, rTan.x).normalized;
                float halfW = ForestTerrainModule.GetRiverHalfWidthAt(t);

                float lateral = Range(rng, -halfW * 0.88f, halfW * 0.88f);
                float x = rPt.x + perp.x * lateral;
                float z = rPt.z + perp.y * lateral;

                if (!ForestTerrainModule.IsInsideBounds(x, z, 8f) ||
                    Vector2.Distance(new Vector2(x, z), crossingXZ) < 12.0f)
                {
                    continue;
                }

                float rapids = ForestTerrainModule.GetRiverRapidsFactor(x, z);
                float depth = ForestTerrainModule.GetWaterDepth(x, z);
                if (rapids < 0.20f || depth < 0.15f || depth > 2.25f)
                {
                    continue;
                }

                // Choose tall enough rock so its mossy top breaks cleanly above the water surface creating riffles!
                GameObject prefab = (rapidsPlaced % 3 == 0 && mossyBoulders.Count > 0)
                    ? Pick(mossyBoulders, rng)
                    : Pick(riverStones, rng);
                if (prefab == null)
                {
                    continue;
                }

                float desiredHeight = depth + Range(rng, 0.45f, 1.35f);
                GameObject boulder = PlaceNormalizedGroundedPrefab(
                    prefab,
                    riverStonesParent,
                    $"RapidsBoulder_{rapidsPlaced:00}",
                    x,
                    z,
                    targetSize: desiredHeight,
                    sizeMode: SizeAxisMode.Height,
                    yawDegrees: Range(rng, 0f, 360f),
                    maxTiltDegrees: 14f,
                    embedSink: 0.25f,
                    rng: rng);
                if (boulder != null)
                {
                    if (rapids > 0.42f && rapidsPlaced % 3 == 0 && rapidsSpraySpots.Count < 18)
                    {
                        rapidsSpraySpots.Add(new Vector3(x, ctx.WaterHeight + 0.12f, z));
                    }
                    rapidsPlaced++;
                    count++;
                }
            }

            // C) Submerged Riverbed Cobbles & Shallow Point-Bar Pebble Shoals along full 512m river
            int shoalPlaced = 0;
            for (int attempt = 0; attempt < 550 && shoalPlaced < 150; attempt++)
            {
                float t = Mathf.Lerp(0.03f, 0.97f, (attempt * 0.6180339f) % 1.0f);
                Vector3 rPt = ForestTerrainModule.GetCreekPoint(t);
                Vector3 rTan = ForestTerrainModule.GetCreekTangent(t);
                Vector2 perp = new Vector2(-rTan.z, rTan.x).normalized;
                float halfW = ForestTerrainModule.GetRiverHalfWidthAt(t);

                float lateral = Range(rng, -(halfW + 3.8f), halfW + 3.8f);
                float x = rPt.x + perp.x * lateral;
                float z = rPt.z + perp.y * lateral;

                if (!ForestTerrainModule.IsInsideBounds(x, z, 6f) ||
                    ForestTerrainModule.IsOnPath(x, z, 2.8f) ||
                    Vector2.Distance(new Vector2(x, z), crossingXZ) < 8.5f)
                {
                    continue;
                }

                // Prefer shallow crystal shoals & wet gravel shoreline edges so riverbed detail pops underwater & along banks
                if (!ForestTerrainModule.IsInRiverShoal(x, z))
                {
                    continue;
                }

                GameObject stonePrefab = Pick(riverStones, rng);
                float size = Range(rng, 0.65f, 1.95f);
                if (PlaceNormalizedGroundedPrefab(
                    stonePrefab,
                    riverStonesParent,
                    $"RiverShoalStone_{shoalPlaced:000}",
                    x,
                    z,
                    targetSize: size,
                    sizeMode: SizeAxisMode.MaxHorizontal,
                    yawDegrees: Range(rng, 0f, 360f),
                    maxTiltDegrees: 18f,
                    embedSink: size * 0.25f,
                    rng: rng) != null)
                {
                    shoalPlaced++;
                    count++;
                }
            }

            // D) Scenic River Basin Submerged & Shoreline Pebble Ring (~48 stones around 37m pool)
            for (int i = 0; i < 48; i++)
            {
                float angle = (i / 48f) * Mathf.PI * 2f + Range(rng, -0.09f, 0.09f);
                float dist = pondR + Range(rng, -4.5f, 2.5f);
                float x = pondCenter.x + Mathf.Cos(angle) * dist;
                float z = pondCenter.z + Mathf.Sin(angle) * dist;

                if (!ForestTerrainModule.IsInsideBounds(x, z, 6f) ||
                    ForestTerrainModule.IsOnPath(x, z, 2.8f))
                {
                    continue;
                }

                float size = Range(rng, 0.70f, 1.90f);
                if (PlaceNormalizedGroundedPrefab(
                    Pick(riverStones, rng),
                    riverStonesParent,
                    $"BasinShoreStone_{i:00}",
                    x,
                    z,
                    targetSize: size,
                    sizeMode: SizeAxisMode.MaxHorizontal,
                    yawDegrees: Range(rng, 0f, 360f),
                    maxTiltDegrees: 15f,
                    embedSink: size * 0.25f,
                    rng: rng) != null)
                {
                    count++;
                }
            }

            return count;
        }

        private static int PlaceRiverDriftwood(
            ForestBuildContext ctx,
            System.Random rng,
            SpatialHash2D anchorHash,
            List<Vector3> rapidsSpraySpots)
        {
            Transform driftwoodParent = ctx.GetOrCreateChild(ctx.PropsRoot, "Driftwood");
            List<GameObject> logs = LoadVerifiedPrefabs(FallenLogPrefabs);
            if (logs.Count == 0)
            {
                return 0;
            }

            Vector2 crossingXZ = new Vector2(ForestTerrainModule.CreekCrossingPoint.x, ForestTerrainModule.CreekCrossingPoint.z);
            int count = 0;

            // A) Curated Hero Driftwood Logs & Foreground Riverbank Geology (showcased 12–35m ahead of PreviewCam_RiverDetail)
            Transform rocksParent = ctx.GetOrCreateChild(ctx.PropsRoot, "Rocks");
            Transform riverStonesParent = ctx.GetOrCreateChild(ctx.PropsRoot, "RiverStones");
            Transform stumpsParent = ctx.GetOrCreateChild(ctx.PropsRoot, "StumpsAndRoots");

            List<GameObject> mossyBoulders = LoadVerifiedPrefabs(MossyHeroBoulderPrefabs);
            List<GameObject> mediumBoulders = LoadVerifiedPrefabs(MediumBoulderPrefabs);
            List<GameObject> riverStones = LoadVerifiedPrefabs(RiverStonePrefabs);
            List<GameObject> stumps = LoadVerifiedPrefabs(StumpPrefabs);

            Vector3 island = ForestTerrainModule.RiverIslandCenter;
            Vector3 riverCamRef = ResolveRiverDetailCameraPosition(ctx.WaterHeight, island);
            Vector2 camXZ = new Vector2(riverCamRef.x, riverCamRef.z);
            Vector2 lookXZ = new Vector2(
                Mathf.Lerp(island.x, crossingXZ.x, 0.28f),
                Mathf.Lerp(island.z, crossingXZ.y, 0.28f));
            Vector2 viewFwd = (lookXZ - camXZ).normalized;
            Vector2 viewLeft = new Vector2(-viewFwd.y, viewFwd.x); // North rocky cut-bank side

            // 1) Prominent half-submerged driftwood trunks (normalized to 5.4–6.8m long!) on Hero Island nose & right pebble shoal
            Vector2 rightShoalDriftXZ = camXZ + viewFwd * 18.5f - viewLeft * 5.2f;
            Vector2[] heroDriftXZ =
            {
                rightShoalDriftXZ,
                new Vector2(island.x - 10.5f, island.z - 2.2f),
                new Vector2(island.x - 5.2f, island.z - 5.4f),
                new Vector2(island.x + 9.5f, island.z - 3.5f)
            };
            float[] heroDriftYaws = { 42f, 28f, 118f, 75f };
            float[] heroDriftLengths = { 5.8f, 6.6f, 5.4f, 6.0f };

            for (int i = 0; i < heroDriftXZ.Length; i++)
            {
                Vector2 p = heroDriftXZ[i];
                if (!ForestTerrainModule.IsInsideBounds(p.x, p.y, 8f) ||
                    Vector2.Distance(p, camXZ) < 7.0f)
                {
                    continue;
                }

                GameObject logPrefab = (i == 0 && logs.Count > 5) ? logs[5] : logs[i % logs.Count];
                GameObject drift = PlaceNormalizedGroundedPrefab(
                    logPrefab,
                    driftwoodParent,
                    $"HeroIsland_Driftwood_{i:00}",
                    p.x,
                    p.y,
                    targetSize: heroDriftLengths[i],
                    sizeMode: SizeAxisMode.MaxHorizontal,
                    yawDegrees: heroDriftYaws[i],
                    maxTiltDegrees: 6f,
                    embedSink: 0.24f,
                    rng: rng);
                if (drift != null)
                {
                    anchorHash.Add(drift.transform.position);
                    if (i <= 1)
                    {
                        rapidsSpraySpots.Add(new Vector3(p.x, ctx.WaterHeight + 0.12f, p.y));
                    }
                    count++;
                }
            }

            // 2) Rich Mossy Boulders, River Stones & Weathered Stumps gripping the foreground Left Rocky Cut-Bank (12–36m ahead-left)
            if (mossyBoulders.Count > 0 || mediumBoulders.Count > 0)
            {
                float[] leftBankDists = { 13f, 17f, 21f, 25f, 29f, 34f };
                for (int i = 0; i < leftBankDists.Length; i++)
                {
                    // Step laterally left from the view line until gripping the northern cut-bank shore edge
                    Vector2 basePt = camXZ + viewFwd * leftBankDists[i];
                    for (int step = 3; step <= 20; step++)
                    {
                        Vector2 cand = basePt + viewLeft * (step * 1.4f);
                        if (!ForestTerrainModule.IsInsideBounds(cand.x, cand.y, 10f))
                        {
                            break;
                        }

                        float h = ForestTerrainModule.GetHeight(cand.x, cand.y);
                        if (h >= ctx.WaterHeight + 0.30f && Vector2.Distance(cand, camXZ) > 8.5f)
                        {
                            // Place a bold mossy bank boulder embedded deeply into the cut-bank slope
                            GameObject bankPrefab = (i % 2 == 0 && mossyBoulders.Count > 0)
                                ? Pick(mossyBoulders, rng)
                                : Pick(mediumBoulders, rng);
                            float bSize = (i % 2 == 0) ? Range(rng, 3.2f, 4.8f) : Range(rng, 2.2f, 3.4f);
                            PlaceNormalizedGroundedPrefab(
                                bankPrefab,
                                rocksParent,
                                $"RiverDetail_LeftCutBankBoulder_{i:00}",
                                cand.x,
                                cand.y,
                                targetSize: bSize,
                                sizeMode: SizeAxisMode.MaxHorizontal,
                                yawDegrees: Range(rng, 0f, 360f),
                                maxTiltDegrees: 14f,
                                embedSink: bSize * 0.24f,
                                rng: rng);

                            // Tuck 2 wet shoreline river stones right at the water's edge below the cut-bank boulder
                            if (riverStones.Count > 0)
                            {
                                Vector2 shore1 = cand - viewLeft * 2.2f + viewFwd * 0.8f;
                                Vector2 shore2 = cand - viewLeft * 2.8f - viewFwd * 1.1f;
                                PlaceNormalizedGroundedPrefab(Pick(riverStones, rng), riverStonesParent, $"RiverDetail_LeftShoreStone_{i}_0", shore1.x, shore1.y, Range(rng, 1.1f, 2.0f), SizeAxisMode.MaxHorizontal, Range(rng, 0f, 360f), 15f, 0.30f, rng);
                                PlaceNormalizedGroundedPrefab(Pick(riverStones, rng), riverStonesParent, $"RiverDetail_LeftShoreStone_{i}_1", shore2.x, shore2.y, Range(rng, 0.9f, 1.7f), SizeAxisMode.MaxHorizontal, Range(rng, 0f, 360f), 15f, 0.28f, rng);
                            }

                            // Add a weathered mossy stump perched on the upper bank lip at two spots
                            if ((i == 1 || i == 4) && stumps.Count > 6)
                            {
                                Vector2 stumpPos = cand + viewLeft * 2.8f;
                                PlaceNormalizedGroundedPrefab(stumps[6], stumpsParent, $"RiverDetail_LeftBankStump_{i}", stumpPos.x, stumpPos.y, 1.45f, SizeAxisMode.MaxHorizontal, Range(rng, 0f, 360f), 8f, 0.22f, rng);
                            }

                            break;
                        }
                    }
                }

                // 3) Foreground Right Pebble Shoal & Bank Rocks (10–28m ahead-right, safely clear of camera lens)
                float[] rightBankDists = { 10.5f, 14.5f, 19.0f, 23.5f, 28.0f };
                for (int i = 0; i < rightBankDists.Length; i++)
                {
                    Vector2 rCand = camXZ + viewFwd * rightBankDists[i] - viewLeft * Range(rng, 2.5f, 6.8f);
                    if (!ForestTerrainModule.IsInsideBounds(rCand.x, rCand.y, 8f) ||
                        Vector2.Distance(rCand, camXZ) < 8.5f)
                    {
                        continue;
                    }

                    GameObject rPrefab = (i % 2 == 0 && mossyBoulders.Count > 0) ? Pick(mossyBoulders, rng) : Pick(riverStones, rng);
                    float rSize = (i % 2 == 0) ? Range(rng, 2.0f, 3.2f) : Range(rng, 1.0f, 1.9f);
                    PlaceNormalizedGroundedPrefab(
                        rPrefab,
                        riverStonesParent,
                        $"RiverDetail_RightShoalRock_{i:00}",
                        rCand.x,
                        rCand.y,
                        targetSize: rSize,
                        sizeMode: SizeAxisMode.MaxHorizontal,
                        yawDegrees: Range(rng, 0f, 360f),
                        maxTiltDegrees: 14f,
                        embedSink: rSize * 0.24f,
                        rng: rng);
                }
            }

            // B) Additional Half-Submerged Driftwood Logs snagged along shallow point-bars & riverbanks
            int driftPlaced = 0;
            for (int attempt = 0; attempt < 260 && driftPlaced < 15; attempt++)
            {
                float t = Mathf.Lerp(0.08f, 0.92f, (attempt * 0.6180339f + 0.17f) % 1.0f);
                Vector3 rPt = ForestTerrainModule.GetCreekPoint(t);
                Vector3 rTan = ForestTerrainModule.GetCreekTangent(t);
                Vector2 perp = new Vector2(-rTan.z, rTan.x).normalized;
                float halfW = ForestTerrainModule.GetRiverHalfWidthAt(t);

                float side = (attempt % 2 == 0) ? 1f : -1f;
                float lateral = (halfW + Range(rng, -2.5f, 2.2f)) * side;
                float x = rPt.x + perp.x * lateral;
                float z = rPt.z + perp.y * lateral;

                if (!ForestTerrainModule.IsInsideBounds(x, z, 10f) ||
                    ForestTerrainModule.IsOnPath(x, z, 4.5f) ||
                    Vector2.Distance(new Vector2(x, z), crossingXZ) < 16.0f ||
                    ForestTerrainModule.GetSteepness(x, z) > 18f ||
                    !ForestTerrainModule.IsInRiverShoal(x, z) ||
                    anchorHash.HasWithin(x, z, 9.0f))
                {
                    continue;
                }

                // Orient driftwood roughly with the river current (±35°) as if washed ashore by high water
                float currentYaw = Mathf.Atan2(rTan.x, rTan.z) * Mathf.Rad2Deg + Range(rng, -35f, 35f);
                GameObject drift = PlaceNaturalGroundedPrefab(
                    Pick(logs, rng),
                    driftwoodParent,
                    $"RiverDriftwood_{driftPlaced:00}",
                    x,
                    z,
                    scaleMultiplier: Range(rng, 0.62f, 0.88f),
                    yawDegrees: currentYaw,
                    alignToTerrainWeight: 0.78f,
                    embedSink: 0.22f);
                if (drift != null)
                {
                    anchorHash.Add(drift.transform.position);
                    driftPlaced++;
                    count++;
                }
            }

            return count;
        }

        // ---------------------------------------------------------------------
        // 7. Woodland Props: Fallen Logs, Stumps, Roots, Clutter & 32 Mushroom Species
        // ---------------------------------------------------------------------

        private static int PlaceWoodlandProps(
            ForestBuildContext ctx,
            System.Random rng,
            Vector2 shrineBaseXZ,
            SpatialHash2D anchorHash,
            List<Vector3> mushroomTargets,
            List<Vector3> logMushroomTargets,
            List<Vector3> decalTargets)
        {
            Transform stumpsParent = ctx.GetOrCreateChild(ctx.PropsRoot, "StumpsAndRoots");
            Transform logsParent = ctx.GetOrCreateChild(ctx.PropsRoot, "FallenLogs");
            Transform clutterParent = ctx.GetOrCreateChild(ctx.PropsRoot, "ForestClutter");
            Transform mushroomsParent = ctx.GetOrCreateChild(ctx.PropsRoot, "Mushrooms");

            List<GameObject> stumps = LoadVerifiedPrefabs(StumpPrefabs);
            List<GameObject> roots = LoadVerifiedPrefabs(CompactRootPrefabs);
            List<GameObject> logs = LoadVerifiedPrefabs(FallenLogPrefabs);
            List<GameObject> logPiles = LoadVerifiedPrefabs(LogPilePrefabs);
            List<GameObject> branchesAndCones = LoadVerifiedPrefabs(BranchAndConePrefabs);
            List<GameObject> anthills = LoadVerifiedPrefabs(AnthillPrefabs);
            List<GameObject> groundMushrooms = LoadVerifiedPrefabs(GroundMushroomPrefabs);
            List<GameObject> shelfMushrooms = LoadVerifiedPrefabs(LogShelfMushroomPrefabs);

            Vector2 crossingXZ = new Vector2(ForestTerrainModule.CreekCrossingPoint.x, ForestTerrainModule.CreekCrossingPoint.z);
            Vector3 clearing = ForestTerrainModule.ClearingCenter;
            int count = 0;

            // A) Fallen Pine Logs (~56 logs across clearing rim, trailsides, riverbanks & deep woodland!)
            // NOTE: Angles use `attempt` golden-angle progression so retries never stall on an occupied slot!
            if (logs.Count > 0)
            {
                int logsPlaced = 0;
                for (int attempt = 0; attempt < 680 && logsPlaced < 56; attempt++)
                {
                    float x, z;
                    if (logsPlaced < 10)
                    {
                        // Clearing rim fallen logs
                        float a = attempt * 2.39996f;
                        float r = ForestTerrainModule.ClearingRadius + Range(rng, -3.5f, 10.0f);
                        x = clearing.x + Mathf.Cos(a) * r;
                        z = clearing.z + Mathf.Sin(a) * r;
                    }
                    else if (logsPlaced < 34)
                    {
                        // Trail-corridor & riverbank forest fallen logs (high visibility from cameras!)
                        float t = Range(rng, 0.06f, 0.94f);
                        Vector3 p = (attempt % 3 == 0) ? ForestTerrainModule.GetCreekPoint(t) : ForestTerrainModule.GetPathPoint(t);
                        Vector3 tan = (attempt % 3 == 0) ? ForestTerrainModule.GetCreekTangent(t) : ForestTerrainModule.GetPathTangent(t);
                        Vector2 perp = new Vector2(-tan.z, tan.x).normalized;
                        float side = (attempt % 2 == 0) ? 1f : -1f;
                        float baseOff = (attempt % 3 == 0) ? (ForestTerrainModule.GetRiverHalfWidthAt(t) + 4.5f) : (ForestTerrainModule.PathHalfWidth + 4.2f);
                        float off = baseOff + Range(rng, 0f, 24.0f);
                        x = p.x + perp.x * off * side;
                        z = p.z + perp.y * off * side;
                    }
                    else
                    {
                        // Broad 512m rugged woodland floor scatter
                        x = Range(rng, -230f, 230f);
                        z = Range(rng, -230f, 230f);
                    }

                    Vector2 xz = new Vector2(x, z);
                    if (!ForestTerrainModule.IsInsideBounds(x, z, 12f) ||
                        ForestTerrainModule.IsOnPath(x, z, 4.0f) ||
                        ForestTerrainModule.IsInCreek(x, z, 2.2f) ||
                        Vector2.Distance(xz, crossingXZ) < 18.0f ||
                        Vector2.Distance(xz, shrineBaseXZ) < 10.5f ||
                        Vector2.Distance(xz, FloorVignetteCenterXZ) < 8.5f ||
                        ForestTerrainModule.GetSteepness(x, z) > 16f ||
                        anchorHash.HasWithin(x, z, 7.2f))
                    {
                        continue;
                    }

                    // Orient log along terrain contour so both ends hug rugged uneven ground naturally
                    Vector3 normal = ForestTerrainModule.GetNormal(x, z);
                    Vector2 contour = new Vector2(-normal.z, normal.x);
                    float contourYaw = contour.sqrMagnitude > 0.002f
                        ? Mathf.Atan2(contour.x, contour.y) * Mathf.Rad2Deg + Range(rng, -22f, 22f)
                        : Range(rng, 0f, 360f);

                    GameObject logObj = PlaceNaturalGroundedPrefab(
                        Pick(logs, rng),
                        logsParent,
                        $"FallenPineLog_{logsPlaced:00}",
                        x,
                        z,
                        scaleMultiplier: Range(rng, 0.74f, 1.12f),
                        yawDegrees: contourYaw,
                        alignToTerrainWeight: 0.78f,
                        embedSink: 0.18f);
                    if (logObj != null)
                    {
                        anchorHash.Add(logObj.transform.position);
                        logMushroomTargets.Add(logObj.transform.position);
                        mushroomTargets.Add(logObj.transform.position);
                        if (logsPlaced < 26)
                        {
                            decalTargets.Add(logObj.transform.position);
                        }
                        logsPlaced++;
                        count++;
                    }
                }
            }

            // Stacked weathered log piles (5 woodland piles near clearing border & trail bends)
            if (logPiles.Count > 0)
            {
                Vector2[] pileCandidates =
                {
                    new Vector2(clearing.x + 17.5f, clearing.z + 12.5f),
                    new Vector2(clearing.x - 19.5f, clearing.z - 10.0f),
                    new Vector2(clearing.x + 21.0f, clearing.z - 8.5f),
                    new Vector2(-24f, -110f),
                    new Vector2(40f, 76f)
                };

                for (int i = 0; i < pileCandidates.Length; i++)
                {
                    Vector2 posXZ = pileCandidates[i];
                    if (!ForestTerrainModule.IsInsideBounds(posXZ.x, posXZ.y, 14f) ||
                        ForestTerrainModule.IsOnPath(posXZ.x, posXZ.y, 4.0f) ||
                        ForestTerrainModule.IsInCreek(posXZ.x, posXZ.y, 2.5f) ||
                        ForestTerrainModule.GetSteepness(posXZ.x, posXZ.y) > 13f)
                    {
                        continue;
                    }

                    GameObject pile = PlaceNaturalGroundedPrefab(
                        logPiles[i % logPiles.Count],
                        logsParent,
                        $"ForestLogPile_{i + 1:00}",
                        posXZ.x,
                        posXZ.y,
                        scaleMultiplier: Range(rng, 0.80f, 0.96f),
                        yawDegrees: Range(rng, 0f, 360f),
                        alignToTerrainWeight: 0.55f,
                        embedSink: 0.16f);
                    if (pile != null)
                    {
                        anchorHash.Add(pile.transform.position);
                        logMushroomTargets.Add(pile.transform.position);
                        mushroomTargets.Add(pile.transform.position);
                        decalTargets.Add(pile.transform.position);
                        count++;
                    }
                }
            }

            // B) Weathered Plain, Mossy & Pine-Needle Stumps (~58 across 512m)
            int stumpsPlaced = 0;
            for (int attempt = 0; attempt < 520 && stumpsPlaced < 58; attempt++)
            {
                float x, z;
                if (stumpsPlaced < 12)
                {
                    float a = attempt * 2.39996f + 0.35f;
                    float r = ForestTerrainModule.ClearingRadius + Range(rng, -4.0f, 9.5f);
                    x = clearing.x + Mathf.Cos(a) * r;
                    z = clearing.z + Mathf.Sin(a) * r;
                }
                else if (stumpsPlaced < 36)
                {
                    float t = Range(rng, 0.06f, 0.94f);
                    Vector3 p = ForestTerrainModule.GetPathPoint(t);
                    Vector3 tan = ForestTerrainModule.GetPathTangent(t);
                    Vector2 perp = new Vector2(-tan.z, tan.x).normalized;
                    float side = (attempt % 2 == 0) ? 1f : -1f;
                    float off = ForestTerrainModule.PathHalfWidth + Range(rng, 3.2f, 26.0f);
                    x = p.x + perp.x * off * side;
                    z = p.z + perp.y * off * side;
                }
                else
                {
                    x = Range(rng, -230f, 230f);
                    z = Range(rng, -230f, 230f);
                }

                Vector2 xz = new Vector2(x, z);
                if (!ForestTerrainModule.IsInsideBounds(x, z, 10f) ||
                    ForestTerrainModule.IsOnPath(x, z, 2.8f) ||
                    ForestTerrainModule.IsInCreek(x, z, 2.2f) ||
                    Vector2.Distance(xz, crossingXZ) < 16.0f ||
                    Vector2.Distance(xz, FloorVignetteCenterXZ) < 8.0f ||
                    ForestTerrainModule.GetSteepness(x, z) > 22f ||
                    anchorHash.HasWithin(x, z, 5.2f))
                {
                    continue;
                }

                GameObject stump = PlaceNaturalGroundedPrefab(
                    Pick(stumps, rng),
                    stumpsParent,
                    $"PineStump_{stumpsPlaced:00}",
                    x,
                    z,
                    scaleMultiplier: Range(rng, 0.85f, 1.30f),
                    yawDegrees: Range(rng, 0f, 360f),
                    alignToTerrainWeight: 0.35f,
                    embedSink: 0.18f);
                if (stump != null)
                {
                    anchorHash.Add(stump.transform.position);
                    mushroomTargets.Add(stump.transform.position);
                    if (stumpsPlaced % 2 == 0)
                    {
                        logMushroomTargets.Add(stump.transform.position);
                    }
                    stumpsPlaced++;
                    count++;
                }
            }

            // C) Compact Grounded Pine Roots (strictly capped to 1.8–2.9m, far from bridge/river/shrine!)
            int rootsPlaced = 0;
            for (int attempt = 0; attempt < 260 && rootsPlaced < 24; attempt++)
            {
                float x, z;
                if (rootsPlaced < 12)
                {
                    float t = Range(rng, 0.08f, 0.92f);
                    Vector3 p = ForestTerrainModule.GetPathPoint(t);
                    Vector3 tan = ForestTerrainModule.GetPathTangent(t);
                    Vector2 perp = new Vector2(-tan.z, tan.x).normalized;
                    float side = (attempt % 2 == 0) ? 1f : -1f;
                    float off = ForestTerrainModule.PathHalfWidth + Range(rng, 4.5f, 22.0f);
                    x = p.x + perp.x * off * side;
                    z = p.z + perp.y * off * side;
                }
                else
                {
                    x = Range(rng, -220f, 220f);
                    z = Range(rng, -220f, 220f);
                }

                Vector2 xz = new Vector2(x, z);
                if (!ForestTerrainModule.IsInsideBounds(x, z, 12f) ||
                    ForestTerrainModule.IsOnPath(x, z, 3.6f) ||
                    ForestTerrainModule.IsInCreek(x, z, 6.0f) ||
                    Vector2.Distance(xz, crossingXZ) < 22.0f ||
                    Vector2.Distance(xz, shrineBaseXZ) < 13.0f ||
                    Vector2.Distance(xz, FloorVignetteCenterXZ) < 9.0f ||
                    ForestTerrainModule.GetSteepness(x, z) > 16f ||
                    anchorHash.HasWithin(x, z, 6.0f))
                {
                    continue;
                }

                GameObject rootObj = PlaceNormalizedGroundedPrefab(
                    Pick(roots, rng),
                    stumpsParent,
                    $"ForestRoot_{rootsPlaced:00}",
                    x,
                    z,
                    targetSize: Range(rng, 1.8f, 2.9f),
                    sizeMode: SizeAxisMode.MaxHorizontal,
                    yawDegrees: Range(rng, 0f, 360f),
                    maxTiltDegrees: 6f,
                    embedSink: 0.28f,
                    rng: rng);
                if (rootObj != null)
                {
                    anchorHash.Add(rootObj.transform.position);
                    mushroomTargets.Add(rootObj.transform.position);
                    rootsPlaced++;
                    count++;
                }
            }

            // D) Rich Forest-Floor Litter: ~540 Broken Branches, Fallen Pine-Needle Boughs & Pine Cones
            int clutterPlaced = 0;
            for (int attempt = 0; attempt < 1200 && clutterPlaced < 540; attempt++)
            {
                float x, z;
                if (clutterPlaced < 150 && mushroomTargets.Count > 0)
                {
                    // Concentrate twigs, pine-needle boughs & cones around logs, stumps, boulders & shrine!
                    Vector3 anchor = mushroomTargets[attempt % mushroomTargets.Count];
                    float a = Range(rng, 0f, Mathf.PI * 2f);
                    float d = Range(rng, 1.2f, 5.8f);
                    x = anchor.x + Mathf.Cos(a) * d;
                    z = anchor.z + Mathf.Sin(a) * d;
                }
                else if (clutterPlaced < 340)
                {
                    // Dense scatter along winding trail borders, clearing rim & riparian riverbanks
                    float t = Range(rng, 0.04f, 0.96f);
                    bool nearRiver = (attempt % 3 == 0);
                    Vector3 p = nearRiver ? ForestTerrainModule.GetCreekPoint(t) : ForestTerrainModule.GetPathPoint(t);
                    Vector3 tan = nearRiver ? ForestTerrainModule.GetCreekTangent(t) : ForestTerrainModule.GetPathTangent(t);
                    Vector2 perp = new Vector2(-tan.z, tan.x).normalized;
                    float side = (attempt % 2 == 0) ? 1f : -1f;
                    float baseOff = nearRiver ? (ForestTerrainModule.GetRiverHalfWidthAt(t) + 1.8f) : (ForestTerrainModule.PathHalfWidth + 1.2f);
                    float off = baseOff + Range(rng, 0f, 20.0f);
                    x = p.x + perp.x * off * side;
                    z = p.z + perp.y * off * side;
                }
                else
                {
                    // Full 512m rugged woodland floor coverage
                    x = Range(rng, -236f, 236f);
                    z = Range(rng, -236f, 236f);
                }

                if (!ForestTerrainModule.IsInsideBounds(x, z, 8f) ||
                    ForestTerrainModule.IsOnPath(x, z, 0.9f) ||
                    ForestTerrainModule.IsUnderwater(x, z, 0.30f) ||
                    ForestTerrainModule.GetSteepness(x, z) > 24f)
                {
                    continue;
                }

                if (PlaceNaturalGroundedPrefab(
                    Pick(branchesAndCones, rng),
                    clutterParent,
                    $"ForestClutter_{clutterPlaced:000}",
                    x,
                    z,
                    scaleMultiplier: Range(rng, 0.85f, 1.38f),
                    yawDegrees: Range(rng, 0f, 360f),
                    alignToTerrainWeight: 0.88f,
                    embedSink: 0.05f) != null)
                {
                    clutterPlaced++;
                    count++;
                }
            }

            // 4 Woodland Anthills nestled along sunny pine groves
            if (anthills.Count > 0)
            {
                Vector2[] anthillSpots =
                {
                    new Vector2(clearing.x + 20.5f, clearing.z + 3.5f),
                    new Vector2(clearing.x - 22.0f, clearing.z - 16.5f),
                    new Vector2(-32f, -92f),
                    new Vector2(46f, 64f)
                };
                for (int i = 0; i < anthillSpots.Length; i++)
                {
                    Vector2 axz = anthillSpots[i];
                    if (ForestTerrainModule.IsOnPath(axz.x, axz.y, 3.0f) ||
                        ForestTerrainModule.IsInCreek(axz.x, axz.y, 3.0f))
                    {
                        continue;
                    }

                    if (PlaceNaturalGroundedPrefab(
                        anthills[i % anthills.Count],
                        clutterParent,
                        $"ForestAnthill_{i + 1:00}",
                        axz.x,
                        axz.y,
                        scaleMultiplier: Range(rng, 0.90f, 1.15f),
                        yawDegrees: Range(rng, 0f, 360f),
                        alignToTerrainWeight: 0.45f,
                        embedSink: 0.12f) != null)
                    {
                        count++;
                    }
                }
            }

            // E) ~295 Wild Ground Mushrooms (all 29 species) + ~35 Wood-Shelf Bracket Fungi along logs/stumps!
            if (groundMushrooms.Count > 0)
            {
                int mushroomsPlaced = 0;

                // Cluster organically around every fallen log, stump, boulder, shrine & mossy root
                for (int i = 0; i < mushroomTargets.Count && mushroomsPlaced < 235; i++)
                {
                    Vector3 anchor = mushroomTargets[i];
                    int clusterSize = rng.Next(2, 5);
                    GameObject speciesA = Pick(groundMushrooms, rng);
                    GameObject speciesB = Pick(groundMushrooms, rng);

                    for (int m = 0; m < clusterSize && mushroomsPlaced < 235; m++)
                    {
                        float a = Range(rng, 0f, Mathf.PI * 2f);
                        float d = Range(rng, 0.85f, 2.9f);
                        float x = anchor.x + Mathf.Cos(a) * d;
                        float z = anchor.z + Mathf.Sin(a) * d;

                        if (!ForestTerrainModule.IsInsideBounds(x, z, 6f) ||
                            ForestTerrainModule.IsOnPath(x, z, 1.3f) ||
                            ForestTerrainModule.IsUnderwater(x, z, 0.30f) ||
                            ForestTerrainModule.GetSteepness(x, z) > 25f)
                        {
                            continue;
                        }

                        GameObject mPrefab = (m % 3 == 0) ? speciesB : speciesA;
                        if (PlaceNormalizedGroundedPrefab(
                            mPrefab,
                            mushroomsParent,
                            $"ForestMushroom_{mushroomsPlaced:000}",
                            x,
                            z,
                            targetSize: Range(rng, 0.22f, 0.40f),
                            sizeMode: SizeAxisMode.Height,
                            yawDegrees: Range(rng, 0f, 360f),
                            maxTiltDegrees: 10f,
                            embedSink: 0.03f,
                            rng: rng) != null)
                        {
                            mushroomsPlaced++;
                            count++;
                        }
                    }
                }

                // Damp riverbank & shady trail-shoulder mushroom colonies
                for (int attempt = 0; attempt < 180 && mushroomsPlaced < 295; attempt++)
                {
                    float t = Range(rng, 0.08f, 0.92f);
                    Vector3 rPt = ForestTerrainModule.GetCreekPoint(t);
                    Vector3 rTan = ForestTerrainModule.GetCreekTangent(t);
                    Vector2 perp = new Vector2(-rTan.z, rTan.x).normalized;
                    float side = (attempt % 2 == 0) ? 1f : -1f;
                    float off = ForestTerrainModule.GetRiverHalfWidthAt(t) + Range(rng, 1.8f, 7.5f);
                    float cx = rPt.x + perp.x * off * side;
                    float cz = rPt.z + perp.y * off * side;

                    if (!ForestTerrainModule.IsInsideBounds(cx, cz, 8f) ||
                        ForestTerrainModule.IsOnPath(cx, cz, 1.5f) ||
                        ForestTerrainModule.GetRiverBankFactor(cx, cz) < 0.25f ||
                        ForestTerrainModule.IsUnderwater(cx, cz, 0.35f) ||
                        ForestTerrainModule.GetSteepness(cx, cz) > 24f)
                    {
                        continue;
                    }

                    GameObject species = Pick(groundMushrooms, rng);
                    int group = rng.Next(2, 4);
                    for (int g = 0; g < group && mushroomsPlaced < 295; g++)
                    {
                        float x = cx + Range(rng, -0.9f, 0.9f);
                        float z = cz + Range(rng, -0.9f, 0.9f);
                        if (ForestTerrainModule.IsUnderwater(x, z, 0.25f))
                        {
                            continue;
                        }

                        if (PlaceNormalizedGroundedPrefab(
                            species,
                            mushroomsParent,
                            $"BankMushroom_{mushroomsPlaced:000}",
                            x,
                            z,
                            targetSize: Range(rng, 0.22f, 0.38f),
                            sizeMode: SizeAxisMode.Height,
                            yawDegrees: Range(rng, 0f, 360f),
                            maxTiltDegrees: 10f,
                            embedSink: 0.03f,
                            rng: rng) != null)
                        {
                            mushroomsPlaced++;
                            count++;
                        }
                    }
                }
            }

            // Bracket / Shelf Fungi (red-belted conk) nestled right along fallen logs & stumps
            if (shelfMushrooms.Count > 0)
            {
                int conksPlaced = 0;
                for (int i = 0; i < logMushroomTargets.Count && conksPlaced < 36; i++)
                {
                    Vector3 anchor = logMushroomTargets[i];
                    float a = Range(rng, 0f, Mathf.PI * 2f);
                    float d = Range(rng, 0.45f, 1.45f);
                    float x = anchor.x + Mathf.Cos(a) * d;
                    float z = anchor.z + Mathf.Sin(a) * d;
                    if (!ForestTerrainModule.IsInsideBounds(x, z, 6f) ||
                        ForestTerrainModule.IsUnderwater(x, z, 0.30f))
                    {
                        continue;
                    }

                    if (PlaceNormalizedGroundedPrefab(
                        Pick(shelfMushrooms, rng),
                        mushroomsParent,
                        $"WoodBracketConk_{conksPlaced:00}",
                        x,
                        z,
                        targetSize: Range(rng, 0.26f, 0.42f),
                        sizeMode: SizeAxisMode.MaxHorizontal,
                        yawDegrees: Range(rng, 0f, 360f),
                        maxTiltDegrees: 14f,
                        embedSink: 0.04f,
                        rng: rng) != null)
                    {
                        conksPlaced++;
                        count++;
                    }
                }
            }

            return count;
        }

        // ---------------------------------------------------------------------
        // 8. Native HDRP Ground Decals (Conforming Pine-Needle & Moss Litter)
        // ---------------------------------------------------------------------

        private static int PlaceHdrpGroundDecals(
            ForestBuildContext ctx,
            System.Random rng,
            List<Vector3> decalTargets)
        {
            string decalsFolder = ctx.EnsureOutputFolder("Decals");
            Material decalMat1 = CreateOrUpdateHdrpDecalMaterial(
                $"{decalsFolder}/ForestDecal_Litter01.mat",
                Decal01BasePath,
                Decal01NormalPath,
                Decal01MaskPath,
                new Color(0.88f, 0.86f, 0.80f, 1.0f),
                blend: 0.82f);

            Material decalMat2 = CreateOrUpdateHdrpDecalMaterial(
                $"{decalsFolder}/ForestDecal_Litter02.mat",
                Decal02BasePath,
                Decal02NormalPath,
                Decal02MaskPath,
                new Color(0.82f, 0.88f, 0.78f, 1.0f),
                blend: 0.80f);

            var mats = new List<Material>(2);
            if (decalMat1 != null) mats.Add(decalMat1);
            if (decalMat2 != null) mats.Add(decalMat2);
            if (mats.Count == 0)
            {
                return 0;
            }

            Transform decalsParent = ctx.GetOrCreateChild(ctx.PropsRoot, "Decals");
            int placed = 0;

            // A) Project pine-needle/moss/twig decals cleanly around fallen logs, shrine, vignette & boulders
            for (int i = 0; i < decalTargets.Count && placed < 55; i++)
            {
                Vector3 anchor = decalTargets[i];
                float x = anchor.x + Range(rng, -1.6f, 1.6f);
                float z = anchor.z + Range(rng, -1.6f, 1.6f);
                if (!ForestTerrainModule.IsInsideBounds(x, z, 8f) ||
                    ForestTerrainModule.IsUnderwater(x, z, 0.25f))
                {
                    continue;
                }

                CreateGroundDecalProjector(
                    decalsParent,
                    $"Decal_WoodlandLitter_{placed:00}",
                    x,
                    z,
                    sizeXZ: Range(rng, 3.2f, 6.2f),
                    yawDegrees: Range(rng, 0f, 360f),
                    mat: mats[placed % mats.Count]);
                placed++;
            }

            // B) Additional trail-shoulder, clearing-edge & damp riverbank litter decals
            for (int i = 0; i < 35; i++)
            {
                float t = Range(rng, 0.08f, 0.92f);
                bool river = (i % 2 == 0);
                Vector3 p = river ? ForestTerrainModule.GetCreekPoint(t) : ForestTerrainModule.GetPathPoint(t);
                Vector3 tan = river ? ForestTerrainModule.GetCreekTangent(t) : ForestTerrainModule.GetPathTangent(t);
                Vector2 perp = new Vector2(-tan.z, tan.x).normalized;
                float side = (i % 4 < 2) ? 1f : -1f;
                float baseOff = river ? (ForestTerrainModule.GetRiverHalfWidthAt(t) + 2.4f) : (ForestTerrainModule.PathHalfWidth + 1.2f);
                float x = p.x + perp.x * (baseOff + Range(rng, 0f, 6.5f)) * side;
                float z = p.z + perp.y * (baseOff + Range(rng, 0f, 6.5f)) * side;

                if (!ForestTerrainModule.IsInsideBounds(x, z, 8f) ||
                    ForestTerrainModule.IsUnderwater(x, z, 0.30f))
                {
                    continue;
                }

                CreateGroundDecalProjector(
                    decalsParent,
                    $"Decal_PathBankLitter_{placed:00}",
                    x,
                    z,
                    sizeXZ: Range(rng, 3.5f, 6.8f),
                    yawDegrees: Range(rng, 0f, 360f),
                    mat: mats[placed % mats.Count]);
                placed++;
            }

            return placed;
        }

        private static Material CreateOrUpdateHdrpDecalMaterial(
            string assetPath,
            string baseTexPath,
            string normalTexPath,
            string maskTexPath,
            Color baseColor,
            float blend)
        {
            Shader decalShader = Shader.Find("HDRP/Decal");
            Texture2D baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(baseTexPath);
            if (decalShader == null || baseTex == null)
            {
                return null;
            }

            Texture2D normalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(normalTexPath);
            Texture2D maskTex = AssetDatabase.LoadAssetAtPath<Texture2D>(maskTexPath);

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat == null)
            {
                mat = new Material(decalShader);
                AssetDatabase.CreateAsset(mat, assetPath);
            }
            else
            {
                mat.shader = decalShader;
            }

            mat.SetColor("_BaseColor", baseColor);
            mat.SetTexture("_BaseColorMap", baseTex);
            mat.SetTexture("_NormalMap", normalTex);
            mat.SetTexture("_MaskMap", maskTex);
            mat.SetFloat("_DecalBlend", blend);
            mat.SetFloat("_AffectAlbedo", 1f);
            mat.SetFloat("_AffectNormal", normalTex != null ? 1f : 0f);
            mat.SetFloat("_AffectMetal", 0f);
            mat.SetFloat("_AffectAO", 0f);
            mat.SetFloat("_AffectSmoothness", maskTex != null ? 1f : 0f);
            mat.SetFloat("_AffectEmission", 0f);
            mat.SetInt("_DrawOrder", 0);

            // Configure exact HDRP Decal DBuffer masks, stencil state & keywords (mirroring DecalAPI)
            mat.SetInt("_DecalColorMask0", (int)ColorWriteMask.All);
            mat.SetInt("_DecalColorMask1", normalTex != null ? (int)ColorWriteMask.All : 0);
            mat.SetInt("_DecalColorMask2", maskTex != null ? (int)(ColorWriteMask.Blue | ColorWriteMask.Alpha) : 0);
            mat.SetInt("_DecalColorMask3", 0);
            mat.SetInt("_DecalStencilWriteMask", 16);
            mat.SetInt("_DecalStencilRef", 16);

            mat.EnableKeyword("_COLORMAP");
            mat.EnableKeyword("_MATERIAL_AFFECTS_ALBEDO");
            if (normalTex != null)
            {
                mat.EnableKeyword("_NORMALMAP");
                mat.EnableKeyword("_MATERIAL_AFFECTS_NORMAL");
            }
            if (maskTex != null)
            {
                mat.EnableKeyword("_MASKMAP");
                mat.EnableKeyword("_MATERIAL_AFFECTS_MASKMAP");
            }

            mat.enableInstancing = true;
            mat.renderQueue = (int)RenderQueue.Geometry;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void CreateGroundDecalProjector(
            Transform parent,
            string name,
            float x,
            float z,
            float sizeXZ,
            float yawDegrees,
            Material mat)
        {
            float groundY = ForestTerrainModule.GetHeight(x, z);
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(x, groundY + 0.6f, z);
            // HDRP DecalProjector projects along local +Z, so pitch +90° projects straight down onto rugged terrain
            go.transform.rotation = Quaternion.Euler(90f, yawDegrees, 0f);
            go.isStatic = true;

            DecalProjector projector = go.AddComponent<DecalProjector>();
            projector.material = mat;
            projector.size = new Vector3(sizeXZ, sizeXZ, 4.0f);
            projector.drawDistance = 120f;
            projector.fadeScale = 0.85f;
            projector.fadeFactor = 0.82f;
            projector.startAngleFade = 55f;
            projector.endAngleFade = 82f;
        }

        // ---------------------------------------------------------------------
        // 9. Distant 360-Degree Alpine Horizon Mountains (Outside 512x512m)
        // ---------------------------------------------------------------------

        private static int PlaceBackdropMountains(ForestBuildContext ctx, System.Random rng)
        {
            Transform backdropParent = ctx.GetOrCreateChild(ctx.PropsRoot, "BackdropMountains");
            List<GameObject> mountains = LoadVerifiedPrefabs(BackdropMountainPrefabs);
            if (mountains.Count == 0)
            {
                return 0;
            }

            int count = 0;
            const int ringCount = 16;
            Vector3 center = ForestTerrainModule.Bounds.center;

            for (int i = 0; i < ringCount; i++)
            {
                float angleDeg = (i / (float)ringCount) * 360f + Range(rng, -5f, 5f);
                float angleRad = angleDeg * Mathf.Deg2Rad;
                // Ring cleanly outside the 512x512m terrain (half-diagonal = 362m -> placed at 640–780m)
                float distance = Range(rng, 640f, 780f);

                float x = center.x + Mathf.Sin(angleRad) * distance;
                float z = center.z + Mathf.Cos(angleRad) * distance;

                GameObject prefab = mountains[i % mountains.Count];
                GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, backdropParent);
                if (go == null)
                {
                    continue;
                }

                go.name = $"Backdrop_Mountain_{i:00}";
                go.isStatic = true;

                Quaternion baseRot = go.transform.localRotation;
                Vector3 baseScale = go.transform.localScale;
                go.transform.rotation = Quaternion.Euler(0f, angleDeg + 180f + Range(rng, -22f, 22f), 0f) * baseRot;
                Physics.SyncTransforms();

                if (TryGetPrimaryBounds(go.transform, out Bounds b))
                {
                    float currentHoriz = Mathf.Max(1f, Mathf.Max(b.size.x, b.size.z));
                    float desiredWidth = Range(rng, 660f, 840f);
                    float scaleFactor = desiredWidth / currentHoriz;
                    Vector3 scaled = baseScale * scaleFactor;
                    scaled = MultiplyDominantLocalAxis(go.transform, scaled, Vector3.up, 1.32f);
                    go.transform.localScale = scaled;
                    Physics.SyncTransforms();

                    if (TryGetPrimaryBounds(go.transform, out Bounds scaledBounds))
                    {
                        float desiredBaseY = -16f;
                        go.transform.position = new Vector3(
                            x - (scaledBounds.center.x - go.transform.position.x),
                            go.transform.position.y + (desiredBaseY - scaledBounds.min.y),
                            z - (scaledBounds.center.z - go.transform.position.z));
                    }
                }
                else
                {
                    go.transform.position = new Vector3(x, -16f, z);
                }

                EnsureStaticHierarchy(go);
                count++;
            }

            return count;
        }

        // ---------------------------------------------------------------------
        // 10. Wind Zones, Rapids Spray/Mist VFX, Dust Motes & Multi-Bend Audio
        // ---------------------------------------------------------------------

        private static int SetupWindVfxAndAudio(
            ForestBuildContext ctx,
            bool hasWater,
            List<Vector3> rapidsSpraySpots)
        {
            Transform audioVfxRoot = ctx.AudioVfxRoot ?? ctx.GetOrCreateChild(ctx.SceneRoot, "AudioVFX");
            Transform windParent = ctx.GetOrCreateChild(audioVfxRoot, "Wind");
            Transform vfxParent = ctx.GetOrCreateChild(audioVfxRoot, "AmbientVFX");
            Transform audioParent = ctx.GetOrCreateChild(audioVfxRoot, "AmbientAudio");

            int count = 0;

            // A) Wind Zones (drives both Forst HDRP Conifers and NatureManufacture foliage sway)
            GameObject ctiWindPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CtiWindPrefabPath);
            if (ctiWindPrefab != null)
            {
                GameObject ctiWind = (GameObject)PrefabUtility.InstantiatePrefab(ctiWindPrefab, windParent);
                if (ctiWind != null)
                {
                    ctiWind.name = "Wind_CTI_HDRP";
                    ctiWind.transform.position = new Vector3(0f, 40f, 0f);
                    ctiWind.transform.rotation = Quaternion.Euler(0f, 35f, 0f);
                    count++;
                }
            }

            GameObject nmWindPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(NmWindPrefabPath);
            if (nmWindPrefab != null)
            {
                GameObject nmWind = (GameObject)PrefabUtility.InstantiatePrefab(nmWindPrefab, windParent);
                if (nmWind != null)
                {
                    nmWind.name = "Wind_NatureManufacture";
                    nmWind.transform.position = new Vector3(0f, 40f, 0f);
                    nmWind.transform.rotation = Quaternion.Euler(0f, 35f, 0f);
                    count++;
                }
            }

            // B) Sunlit Woodland Dust Motes (Clearing, Trail, Floor Detail Vignette & River Basin)
            List<GameObject> validDustPrefabs = LoadVerifiedPrefabs(AmbientDustParticlePrefabs);
            Vector3[] dustPositions =
            {
                ForestTerrainModule.ClearingCenter + new Vector3(0f, 3.8f, 0f),
                ForestTerrainModule.GetPoint(FloorVignetteCenterXZ.x, FloorVignetteCenterXZ.y, 2.4f),
                ForestTerrainModule.GetPathPoint(0.32f) + new Vector3(0f, 3.4f, 0f),
                ForestTerrainModule.PondCenter + new Vector3(-4f, 3.5f, 4f),
                ForestTerrainModule.RiverIslandCenter + new Vector3(0f, 3.2f, 0f)
            };

            if (validDustPrefabs.Count > 0)
            {
                for (int i = 0; i < dustPositions.Length; i++)
                {
                    GameObject dustGo = (GameObject)PrefabUtility.InstantiatePrefab(validDustPrefabs[i % validDustPrefabs.Count], vfxParent);
                    if (dustGo != null)
                    {
                        dustGo.name = $"Particle_SunlitDust_{i:00}";
                        dustGo.transform.position = dustPositions[i];
                        count++;
                    }
                }
            }
            else
            {
                Material dustMat = CreateOrUpdateDustMoteMaterial(ctx.EnsureOutputFolder());
                if (dustMat != null)
                {
                    for (int i = 0; i < dustPositions.Length; i++)
                    {
                        if (CreateProceduralDustMotes($"Particle_SunlitDust_{i:00}", vfxParent, dustPositions[i], dustMat) != null)
                        {
                            count++;
                        }
                    }
                }
            }

            // C) River Rapids Spray & Low River Mist Particles (verified NM_Particles, looping=1, 0 scripts!)
            if (hasWater)
            {
                List<GameObject> splashPrefabs = LoadVerifiedPrefabs(RapidsSplashPrefabs);
                if (splashPrefabs.Count > 0)
                {
                    int splashCount = Mathf.Min(10, rapidsSpraySpots.Count);
                    for (int i = 0; i < splashCount; i++)
                    {
                        GameObject splashGo = (GameObject)PrefabUtility.InstantiatePrefab(splashPrefabs[i % splashPrefabs.Count], vfxParent);
                        if (splashGo != null)
                        {
                            splashGo.name = $"Particle_RapidsSpray_{i:00}";
                            splashGo.transform.position = rapidsSpraySpots[i];
                            splashGo.transform.localScale *= 0.45f; // Subtle realistic river splash, never oversized waterfall
                            PrewarmParticles(splashGo);
                            count++;
                        }
                    }
                }

                List<GameObject> mistPrefabs = LoadVerifiedPrefabs(RiverMistPrefabs);
                if (mistPrefabs.Count > 0)
                {
                    Vector3[] mistSpots =
                    {
                        new Vector3(ForestTerrainModule.RiverIslandCenter.x - 10f, ctx.WaterHeight + 0.6f, ForestTerrainModule.RiverIslandCenter.z - 2f),
                        new Vector3(ForestTerrainModule.RiverIslandCenter.x + 12f, ctx.WaterHeight + 0.6f, ForestTerrainModule.RiverIslandCenter.z + 1f),
                        new Vector3(ForestTerrainModule.PondCenter.x + 2f, ctx.WaterHeight + 0.8f, ForestTerrainModule.PondCenter.z - 3f),
                        new Vector3(ForestTerrainModule.SecondaryIslandCenter.x, ctx.WaterHeight + 0.6f, ForestTerrainModule.SecondaryIslandCenter.z)
                    };

                    for (int i = 0; i < mistSpots.Length; i++)
                    {
                        GameObject mistGo = (GameObject)PrefabUtility.InstantiatePrefab(mistPrefabs[i % mistPrefabs.Count], vfxParent);
                        if (mistGo != null)
                        {
                            mistGo.name = $"Particle_RiverMist_{i:00}";
                            mistGo.transform.position = mistSpots[i];
                            mistGo.transform.localScale *= 0.60f;
                            PrewarmParticles(mistGo);
                            count++;
                        }
                    }
                }
            }

            // D) Global Woodland Ambience + Multi-Bend Spatialized River & Rapids Audio
            AudioClip worldClip = AssetDatabase.LoadAssetAtPath<AudioClip>(WorldAmbienceClipPath);
            if (worldClip != null)
            {
                CreateAudioEmitter(audioParent, "Audio_ForestAmbience_2D", ForestTerrainModule.ClearingCenter, worldClip, volume: 0.26f, is3D: false, minDist: 10f, maxDist: 140f);
                count++;
            }

            AudioClip windClip = AssetDatabase.LoadAssetAtPath<AudioClip>(HighWindClipPath);
            if (windClip != null)
            {
                CreateAudioEmitter(audioParent, "Audio_CanopyWind_2D", ForestTerrainModule.ClearingCenter + Vector3.up * 16f, windClip, volume: 0.14f, is3D: false, minDist: 10f, maxDist: 140f);
                count++;
            }

            AudioClip riverClip = AssetDatabase.LoadAssetAtPath<AudioClip>(RiverAudioClipPath);
            AudioClip rapidsClip = AssetDatabase.LoadAssetAtPath<AudioClip>(RapidsAudioClipPath) ?? riverClip;
            if (riverClip != null && hasWater)
            {
                CreateAudioEmitter(audioParent, "Audio_RiverUpstreamRapids_3D", new Vector3(-124f, ctx.WaterHeight + 0.8f, -72f), rapidsClip, volume: 0.44f, is3D: true, minDist: 10f, maxDist: 65f);
                CreateAudioEmitter(audioParent, "Audio_HeroIslandRapids_3D", ForestTerrainModule.RiverIslandCenter + Vector3.up * 0.8f, rapidsClip, volume: 0.46f, is3D: true, minDist: 10f, maxDist: 68f);
                CreateAudioEmitter(audioParent, "Audio_RiverBridgeCrossing_3D", ForestTerrainModule.CreekCrossingPoint + Vector3.up * 0.8f, riverClip, volume: 0.42f, is3D: true, minDist: 8f, maxDist: 56f);
                CreateAudioEmitter(audioParent, "Audio_ScenicRiverBasin_3D", ForestTerrainModule.PondCenter + Vector3.up * 0.8f, riverClip, volume: 0.34f, is3D: true, minDist: 12f, maxDist: 70f);
                CreateAudioEmitter(audioParent, "Audio_SecondaryIslandRiffle_3D", ForestTerrainModule.SecondaryIslandCenter + Vector3.up * 0.8f, riverClip, volume: 0.38f, is3D: true, minDist: 10f, maxDist: 60f);
                count += 5;
            }

            return count;
        }

        private static void PrewarmParticles(GameObject go)
        {
            ParticleSystem[] systems = go.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                var main = systems[i].main;
                main.loop = true;
                main.playOnAwake = true;
                main.prewarm = true;
            }
        }

        private static Material CreateOrUpdateDustMoteMaterial(string outputFolder)
        {
            Shader unlitShader = Shader.Find("HDRP/Unlit");
            if (unlitShader == null)
            {
                return null;
            }

            string matPath = $"{outputFolder}/ForestDustMote.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(unlitShader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = unlitShader;
            }

            mat.SetFloat("_SurfaceType", 1f);
            mat.SetFloat("_BlendMode", 0f);
            mat.SetColor("_UnlitColor", new Color(1.0f, 0.94f, 0.78f, 0.28f));
            mat.SetFloat("_EnableFogOnTransparent", 1f);
            mat.renderQueue = 3000;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GameObject CreateProceduralDustMotes(string name, Transform parent, Vector3 position, Material mat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = position;

            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(7f, 12f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.08f, 0.25f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.94f, 0.76f, 0.30f),
                new Color(1.0f, 0.88f, 0.65f, 0.16f));
            main.maxParticles = 60;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 6f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(18f, 5.5f, 18f);

            ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }

        private static void CreateAudioEmitter(
            Transform parent,
            string name,
            Vector3 position,
            AudioClip clip,
            float volume,
            bool is3D,
            float minDist,
            float maxDist)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = position;

            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = true;
            src.playOnAwake = true;
            src.volume = volume;
            src.spatialBlend = is3D ? 1f : 0f;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = minDist;
            src.maxDistance = maxDist;
        }

        // ---------------------------------------------------------------------
        // 11. Main Camera & 5 Unobstructed Showcase Preview Cameras (1280x720)
        // ---------------------------------------------------------------------

        private static void SetupCameras(ForestBuildContext ctx, Vector2 shrineBaseXZ)
        {
            Transform camerasRoot = ctx.CamerasRoot ?? ctx.GetOrCreateChild(ctx.SceneRoot, "Cameras");
            ctx.PreviewCameras.Clear();

            List<Bounds> obstructionBounds = CollectObstructionBounds(ctx);

            Vector3 clearing = ForestTerrainModule.ClearingCenter;
            Vector3 crossing = ForestTerrainModule.CreekCrossingPoint;
            Vector3 pond = ForestTerrainModule.PondCenter;
            Vector3 island = ForestTerrainModule.RiverIslandCenter;
            float bankY = ForestTerrainModule.CreekCrossingBankElevation;

            // Main Camera: Playable trailhead view stepped ~16m back down the SW dirt trail before the Stone Bridge
            Vector3 mainEntryBase = ForestTerrainModule.GetPathPoint(0.280f);
            Vector3 mainEntryPos = new Vector3(mainEntryBase.x, mainEntryBase.y + 2.25f, mainEntryBase.z);
            Vector3 mainEntryTarget = new Vector3(
                crossing.x + 0.8f,
                bankY + 1.35f,
                crossing.z + 6.0f);

            ctx.MainCamera = CreateConfiguredCamera(
                camerasRoot,
                "Main Camera",
                mainEntryPos,
                mainEntryTarget,
                fov: 56f,
                isMain: true,
                minGroundClearance: 1.6f,
                forwardCheckDist: 6.5f,
                obstructionBounds: obstructionBounds);

            // 1. PreviewCam_HeroOverview: Elevated alpine vantage framing the 512m rugged valley, meandering river,
            // Hero Island, Stone Bridge, Scenic River Basin, sunlit clearing & 360° mountain skyline (looking NE, ~153° from sun)
            float ovX = -102f;
            float ovZ = -124f;
            float ovGroundY = ForestTerrainModule.GetHeight(ovX, ovZ);
            float ovCanopyTop = GetMaxNearbyBoundsTop(ovX, ovZ, 18f, obstructionBounds, ovGroundY);
            Vector3 overviewPos = new Vector3(ovX, Mathf.Max(ovGroundY + 46f, ovCanopyTop + 14f), ovZ);
            Vector3 overviewTarget = new Vector3(12f, clearing.y - 2.0f, -18f);
            ctx.PreviewCameras.Add(CreateConfiguredCamera(
                camerasRoot,
                "PreviewCam_HeroOverview",
                overviewPos,
                overviewTarget,
                fov: 54f,
                isMain: false,
                minGroundClearance: 24f,
                forwardCheckDist: 12f,
                obstructionBounds: obstructionBounds));

            // 2. PreviewCam_ForestPath: Ground-level hero invitation stepped ~15m down the SW dirt trail before the 24.5m Stone Bridge
            // Shows winding dirt path leading smoothly onto the arched stone bridge over the sparkling river (looking NNE, ~118° from sun)
            Vector3 pathCamBase = ForestTerrainModule.GetPathPoint(0.285f);
            Vector3 pathCamPos = new Vector3(pathCamBase.x, pathCamBase.y + 2.25f, pathCamBase.z);
            Vector3 pathCamTarget = new Vector3(crossing.x + 0.8f, bankY + 1.30f, crossing.z + 6.0f);
            ctx.PreviewCameras.Add(CreateConfiguredCamera(
                camerasRoot,
                "PreviewCam_ForestPath",
                pathCamPos,
                pathCamTarget,
                fov: 56f,
                isMain: false,
                minGroundClearance: 1.5f,
                forwardCheckDist: 6.5f,
                obstructionBounds: obstructionBounds));

            // 3. PreviewCam_ForestFloorDetail: Cinematic low eye-level shot (~1.38m off ground, gentle ~16–22° downward pitch)
            // looking NE (~45°, ~150° away from sun!) across the 5.8m fallen pine log, mossy boulder, mossy stump, bracket fungi,
            // vibrant wild mushrooms, pine branches/cones & HDRP litter decals into the sunlit clearing & golden conifer backdrop!
            Vector2 floorCamXZ = FloorVignetteCenterXZ + new Vector2(-4.2f, -4.2f);
            float floorCamY = ForestTerrainModule.GetHeight(floorCamXZ.x, floorCamXZ.y) + 1.38f;
            Vector3 floorCamPos = new Vector3(floorCamXZ.x, floorCamY, floorCamXZ.y);
            Vector3 floorLookTarget = ForestTerrainModule.GetPoint(FloorVignetteCenterXZ.x + 0.3f, FloorVignetteCenterXZ.y + 0.4f, 0.25f);
            ctx.PreviewCameras.Add(CreateConfiguredCamera(
                camerasRoot,
                "PreviewCam_ForestFloorDetail",
                floorCamPos,
                floorLookTarget,
                fov: 54f,
                isMain: false,
                minGroundClearance: 1.15f,
                forwardCheckDist: 2.35f,
                obstructionBounds: obstructionBounds,
                allowHighLift: false));

            // 4. PreviewCam_RiverDetail: Low scenic riverbank view looking ENE (~62°, ~167° from sun!) down the rapids split
            // across crystal pebble shoals, rapids boulders with spray, snagged driftwood, Hero Island & Stone Bridge downstream!
            Vector3 riverCamPos = ResolveRiverDetailCameraPosition(ctx.WaterHeight, island);
            Vector3 riverLookTarget = new Vector3(
                Mathf.Lerp(island.x, crossing.x, 0.28f),
                ctx.WaterHeight + 1.35f,
                Mathf.Lerp(island.z, crossing.z, 0.28f));
            ctx.PreviewCameras.Add(CreateConfiguredCamera(
                camerasRoot,
                "PreviewCam_RiverDetail",
                riverCamPos,
                riverLookTarget,
                fov: 56f,
                isMain: false,
                minGroundClearance: 1.4f,
                forwardCheckDist: 5.5f,
                obstructionBounds: obstructionBounds));

            // 5. PreviewCam_ClearingVista: Inside SW sunlit clearing looking N (~3°, ~108° away from sun!)
            // across wildflower/grass meadow, fallen logs & boulders straight at the sunlit Ancient Woodland Shrine
            Vector2 clearingCamXZ = new Vector2(clearing.x - 10.0f, clearing.z - 8.5f);
            float clearingCamY = ForestTerrainModule.GetHeight(clearingCamXZ.x, clearingCamXZ.y) + 2.35f;
            Vector3 clearingCamPos = new Vector3(clearingCamXZ.x, clearingCamY, clearingCamXZ.y);
            Vector3 shrineLookTarget = new Vector3(shrineBaseXZ.x + 0.8f, ForestTerrainModule.GetHeight(shrineBaseXZ.x, shrineBaseXZ.y) + 2.5f, shrineBaseXZ.y);
            ctx.PreviewCameras.Add(CreateConfiguredCamera(
                camerasRoot,
                "PreviewCam_ClearingVista",
                clearingCamPos,
                shrineLookTarget,
                fov: 58f,
                isMain: false,
                minGroundClearance: 1.6f,
                forwardCheckDist: 6.5f,
                obstructionBounds: obstructionBounds));
        }

        private static Vector3 ResolveRiverDetailCameraPosition(float waterHeight, Vector3 islandCenter)
        {
            // Step outward from the SW upstream side of Hero Island until firmly on the open gravel/moss bank
            Vector2 startXZ = new Vector2(islandCenter.x - 24f, islandCenter.z - 12f);
            Vector2 stepOut = new Vector2(-0.35f, -0.94f).normalized;
            for (int step = 0; step < 18; step++)
            {
                Vector2 p = startXZ + stepOut * (step * 1.4f);
                if (!ForestTerrainModule.IsInsideBounds(p.x, p.y, 10f))
                {
                    break;
                }

                float h = ForestTerrainModule.GetHeight(p.x, p.y);
                if (h >= waterHeight + 0.85f && !ForestTerrainModule.IsUnderwater(p.x, p.y, 0.6f))
                {
                    return new Vector3(p.x, Mathf.Max(h + 1.95f, waterHeight + 2.85f), p.y);
                }
            }

            float fallbackH = ForestTerrainModule.GetHeight(islandCenter.x - 28f, islandCenter.z - 22f);
            return new Vector3(islandCenter.x - 28f, Mathf.Max(fallbackH + 2.2f, waterHeight + 3.4f), islandCenter.z - 22f);
        }

        private static Camera CreateConfiguredCamera(
            Transform parent,
            string name,
            Vector3 desiredPos,
            Vector3 lookTarget,
            float fov,
            bool isMain,
            float minGroundClearance,
            float forwardCheckDist,
            List<Bounds> obstructionBounds,
            bool allowHighLift = true)
        {
            Vector3 clearPos = FindClearCameraPosition(desiredPos, lookTarget, minGroundClearance, forwardCheckDist, obstructionBounds, allowHighLift);

            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = clearPos;
            go.transform.LookAt(lookTarget, Vector3.up);

            if (isMain)
            {
                go.tag = "MainCamera";
            }

            Camera cam = go.AddComponent<Camera>();
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.25f;
            cam.farClipPlane = 3200f;
            cam.allowHDR = true;
            cam.allowMSAA = false;
            cam.enabled = isMain;

            if (isMain)
            {
                go.AddComponent<AudioListener>();
            }

            HDAdditionalCameraData hdCam = go.AddComponent<HDAdditionalCameraData>();
            hdCam.clearColorMode = HDAdditionalCameraData.ClearColorMode.Sky;
            hdCam.volumeLayerMask = ~0;
            hdCam.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            hdCam.SMAAQuality = HDAdditionalCameraData.SMAAQualityLevel.High;
            hdCam.dithering = true;
            hdCam.stopNaNs = true;

            return cam;
        }

        private static Vector3 FindClearCameraPosition(
            Vector3 desiredPos,
            Vector3 lookTarget,
            float minGroundClearance,
            float forwardCheckDist,
            List<Bounds> obstructionBounds,
            bool allowHighLift = true)
        {
            TerrainCollider terrainCol = ForestTerrainModule.ActiveTerrain != null
                ? ForestTerrainModule.ActiveTerrain.GetComponent<TerrainCollider>()
                : null;

            Vector3 toTarget = lookTarget - desiredPos;
            Vector3 fwd = new Vector3(toTarget.x, 0f, toTarget.z).sqrMagnitude > 0.001f
                ? new Vector3(toTarget.x, 0f, toTarget.z).normalized
                : Vector3.forward;
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);

            Vector3[] candidateOffsets = allowHighLift
                ? new[]
                {
                    Vector3.zero,
                    new Vector3(0f, 1.0f, 0f),
                    right * 1.6f + new Vector3(0f, 0.5f, 0f),
                    -right * 1.6f + new Vector3(0f, 0.5f, 0f),
                    fwd * 2.0f + new Vector3(0f, 0.6f, 0f),
                    -fwd * 2.0f + new Vector3(0f, 1.0f, 0f),
                    new Vector3(0f, 2.5f, 0f),
                    right * 3.2f + new Vector3(0f, 1.5f, 0f),
                    -right * 3.2f + new Vector3(0f, 1.5f, 0f),
                    new Vector3(0f, 5.0f, 0f),
                    new Vector3(0f, 9.0f, 0f)
                }
                : new[]
                {
                    Vector3.zero,
                    new Vector3(0f, 0.25f, 0f),
                    right * 0.9f + new Vector3(0f, 0.15f, 0f),
                    -right * 0.9f + new Vector3(0f, 0.15f, 0f),
                    -fwd * 0.9f + new Vector3(0f, 0.25f, 0f),
                    new Vector3(0f, 0.55f, 0f),
                    right * 1.5f + new Vector3(0f, 0.35f, 0f),
                    -right * 1.5f + new Vector3(0f, 0.35f, 0f),
                    -fwd * 1.6f + new Vector3(0f, 0.45f, 0f),
                    new Vector3(0f, 0.95f, 0f)
                };

            for (int i = 0; i < candidateOffsets.Length; i++)
            {
                Vector3 pos = desiredPos + candidateOffsets[i];
                if (!ForestTerrainModule.IsInsideBounds(pos.x, pos.z, 3f))
                {
                    continue;
                }

                float groundY = ForestTerrainModule.GetHeight(pos.x, pos.z);
                float waterMinY = float.IsInfinity(ForestTerrainModule.WaterHeight) ? float.NegativeInfinity : ForestTerrainModule.WaterHeight + 1.0f;
                float floorY = Mathf.Max(groundY + minGroundClearance, waterMinY);
                if (pos.y < floorY)
                {
                    pos.y = floorY;
                }

                Vector3 viewDir = (lookTarget - pos).normalized;
                if (IsCameraPoseClear(pos, viewDir, forwardCheckDist, terrainCol, obstructionBounds, allowHighLift))
                {
                    return pos;
                }
            }

            float fallbackLift = allowHighLift ? 4.5f : 0.75f;
            float fallbackY = Mathf.Max(desiredPos.y + fallbackLift, ForestTerrainModule.GetHeight(desiredPos.x, desiredPos.z) + minGroundClearance);
            return new Vector3(desiredPos.x, fallbackY, desiredPos.z);
        }

        private static bool IsCameraPoseClear(
            Vector3 pos,
            Vector3 viewDir,
            float forwardCheckDist,
            TerrainCollider terrainCol,
            List<Bounds> obstructionBounds,
            bool checkMeshProbes = true)
        {
            Collider[] overlaps = Physics.OverlapSphere(pos, checkMeshProbes ? 0.85f : 0.45f);
            for (int i = 0; i < overlaps.Length; i++)
            {
                if (overlaps[i] != null && overlaps[i] != terrainCol)
                {
                    return false;
                }
            }

            RaycastHit[] hits = Physics.SphereCastAll(pos, checkMeshProbes ? 0.35f : 0.20f, viewDir, forwardCheckDist);
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].collider != null && hits[i].collider != terrainCol)
                {
                    return false;
                }
            }

            if (checkMeshProbes)
            {
                Vector3 probeNear = pos + viewDir * 1.4f;
                Vector3 probeMid = pos + viewDir * 2.8f;
                for (int i = 0; i < obstructionBounds.Count; i++)
                {
                    Bounds b = obstructionBounds[i];
                    if (b.Contains(pos) || b.Contains(probeNear) || b.Contains(probeMid))
                    {
                        return false;
                    }
                }
            }
            else
            {
                // Low eye-level close-up check: ensure the lens itself isn't inside any shrub/boulder mesh
                for (int i = 0; i < obstructionBounds.Count; i++)
                {
                    if (obstructionBounds[i].Contains(pos))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static float GetMaxNearbyBoundsTop(float x, float z, float radius, List<Bounds> boundsList, float defaultTop)
        {
            float maxTop = defaultTop;
            float rSq = radius * radius;
            for (int i = 0; i < boundsList.Count; i++)
            {
                Bounds b = boundsList[i];
                float dx = b.center.x - x;
                float dz = b.center.z - z;
                if (dx * dx + dz * dz <= rSq && b.max.y > maxTop)
                {
                    maxTop = b.max.y;
                }
            }

            return maxTop;
        }

        private static List<Bounds> CollectObstructionBounds(ForestBuildContext ctx)
        {
            var list = new List<Bounds>(1024);
            CollectBoundsUnderRoot(ctx.FoliageRoot, list);
            CollectBoundsUnderRoot(ctx.PropsRoot, list);
            return list;
        }

        private static void CollectBoundsUnderRoot(Transform root, List<Bounds> output)
        {
            if (root == null)
            {
                return;
            }

            MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(false);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer r = renderers[i];
                if (r == null || !r.enabled)
                {
                    continue;
                }

                string lower = r.name.ToLowerInvariant();
                if (lower.Contains("backdrop") || lower.Contains("background") || lower.Contains("water") ||
                    lower.Contains("grass") || lower.Contains("flower") || lower.Contains("billberry") ||
                    lower.Contains("heath") || lower.Contains("lingonberry") || lower.Contains("cone") ||
                    lower.Contains("mushroom") || lower.Contains("branch") || lower.Contains("decal") ||
                    lower.Contains("lod1") || lower.Contains("lod2") || lower.Contains("lod3") || lower.Contains("billboard"))
                {
                    continue;
                }

                Bounds b = r.bounds;
                if (b.size.y >= 1.2f && b.size.x < 60f && b.size.z < 60f)
                {
                    Vector3 extents = b.extents;
                    extents.x *= 0.72f;
                    extents.z *= 0.72f;
                    output.Add(new Bounds(b.center, extents * 2f));
                }
            }
        }

        // ---------------------------------------------------------------------
        // Prefab Validation, Spatial Hash & Bounds-Aware Grounding Helpers
        // ---------------------------------------------------------------------

        private enum SizeAxisMode
        {
            MaxHorizontal,
            Height
        }

        private sealed class SpatialHash2D
        {
            private readonly float m_InvCellSize;
            private readonly Dictionary<long, List<Vector2>> m_Buckets = new Dictionary<long, List<Vector2>>(512);

            public SpatialHash2D(float cellSize)
            {
                m_InvCellSize = 1f / Mathf.Max(0.5f, cellSize);
            }

            public void Add(Vector3 pos)
            {
                Add(pos.x, pos.z);
            }

            public void Add(float x, float z)
            {
                long key = Key(Mathf.FloorToInt(x * m_InvCellSize), Mathf.FloorToInt(z * m_InvCellSize));
                if (!m_Buckets.TryGetValue(key, out List<Vector2> list))
                {
                    list = new List<Vector2>(8);
                    m_Buckets[key] = list;
                }
                list.Add(new Vector2(x, z));
            }

            public bool HasWithin(float x, float z, float minDistance)
            {
                float minSq = minDistance * minDistance;
                int minCx = Mathf.FloorToInt((x - minDistance) * m_InvCellSize);
                int maxCx = Mathf.FloorToInt((x + minDistance) * m_InvCellSize);
                int minCz = Mathf.FloorToInt((z - minDistance) * m_InvCellSize);
                int maxCz = Mathf.FloorToInt((z + minDistance) * m_InvCellSize);

                for (int cx = minCx; cx <= maxCx; cx++)
                {
                    for (int cz = minCz; cz <= maxCz; cz++)
                    {
                        if (!m_Buckets.TryGetValue(Key(cx, cz), out List<Vector2> list))
                        {
                            continue;
                        }

                        for (int i = 0; i < list.Count; i++)
                        {
                            float dx = list[i].x - x;
                            float dz = list[i].y - z;
                            if (dx * dx + dz * dz < minSq)
                            {
                                return true;
                            }
                        }
                    }
                }

                return false;
            }

            private static long Key(int cx, int cz)
            {
                return ((long)cx << 32) ^ (uint)cz;
            }
        }

        private static List<GameObject> LoadVerifiedPrefabs(string[] paths)
        {
            var result = new List<GameObject>(paths.Length);
            for (int i = 0; i < paths.Length; i++)
            {
                GameObject prefab = LoadVerifiedPrefab(paths[i]);
                if (prefab != null)
                {
                    result.Add(prefab);
                }
            }

            return result;
        }

        private static GameObject LoadVerifiedPrefab(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                return null;
            }

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null)
            {
                Debug.LogWarning($"{LogPrefix} Asset not found: {assetPath}");
                return null;
            }

            if (!HasValidHdrpMaterials(prefab))
            {
                Debug.LogWarning($"{LogPrefix} Skipping prefab due to incompatible/error shader on HDRP 17: {assetPath}");
                return null;
            }

            return prefab;
        }

        private static bool HasValidHdrpMaterials(GameObject prefab)
        {
            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] mats = renderers[i].sharedMaterials;
                if (mats == null || mats.Length == 0)
                {
                    return false;
                }

                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || mat.shader == null)
                    {
                        return false;
                    }

                    Shader sh = mat.shader;
                    if (string.Equals(sh.name, "Hidden/InternalErrorShader", StringComparison.Ordinal) ||
                        !sh.isSupported)
                    {
                        return false;
                    }

                    // Unity 6's ShaderUtil.ShaderHasError reports non-fatal cross-platform messages on native HDRP shaders;
                    // skip ShaderHasError for built-in HDRP/* and verified project HDRP shaders.
                    bool isNativeOrVerifiedHdrp =
                        sh.name.StartsWith("HDRP/", StringComparison.Ordinal) ||
                        sh.name.StartsWith("NatureManufacture/HDRP/", StringComparison.Ordinal) ||
                        sh.name.StartsWith("CTI/HDRP/", StringComparison.Ordinal);

                    if (!isNativeOrVerifiedHdrp && ShaderUtil.ShaderHasError(sh))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static GameObject PlaceNormalizedGroundedPrefab(
            GameObject prefab,
            Transform parent,
            string instanceName,
            float x,
            float z,
            float targetSize,
            SizeAxisMode sizeMode,
            float yawDegrees,
            float maxTiltDegrees,
            float embedSink,
            System.Random rng)
        {
            if (prefab == null || !ForestTerrainModule.IsInsideBounds(x, z, 1f))
            {
                return null;
            }

            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            if (go == null)
            {
                return null;
            }

            go.name = instanceName;
            Quaternion baseRot = go.transform.localRotation;
            Vector3 baseScale = go.transform.localScale;
            go.transform.position = Vector3.zero;

            if (TryGetPrimaryBounds(go.transform, out Bounds rawBounds))
            {
                float currentDim = sizeMode == SizeAxisMode.Height
                    ? rawBounds.size.y
                    : Mathf.Max(rawBounds.size.x, rawBounds.size.z);

                if (currentDim > 0.001f)
                {
                    float factor = targetSize / currentDim;
                    go.transform.localScale = baseScale * factor;
                }
            }

            float tiltX = maxTiltDegrees > 0f ? Range(rng, -maxTiltDegrees, maxTiltDegrees) : 0f;
            float tiltZ = maxTiltDegrees > 0f ? Range(rng, -maxTiltDegrees, maxTiltDegrees) : 0f;
            Quaternion worldRot = Quaternion.Euler(tiltX, yawDegrees, tiltZ);
            go.transform.rotation = worldRot * baseRot;

            GroundObjectByBounds(go, x, z, embedSink);
            EnsureStaticHierarchy(go);
            return go;
        }

        private static GameObject PlaceNaturalGroundedPrefab(
            GameObject prefab,
            Transform parent,
            string instanceName,
            float x,
            float z,
            float scaleMultiplier,
            float yawDegrees,
            float alignToTerrainWeight,
            float embedSink)
        {
            if (prefab == null || !ForestTerrainModule.IsInsideBounds(x, z, 1f))
            {
                return null;
            }

            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            if (go == null)
            {
                return null;
            }

            go.name = instanceName;
            Quaternion baseRot = go.transform.localRotation;
            Vector3 baseScale = go.transform.localScale;

            go.transform.localScale = baseScale * scaleMultiplier;

            Vector3 normal = ForestTerrainModule.GetNormal(x, z);
            Vector3 blendedUp = Vector3.Slerp(Vector3.up, normal, Mathf.Clamp01(alignToTerrainWeight)).normalized;
            Quaternion slopeAlign = Quaternion.FromToRotation(Vector3.up, blendedUp);
            Quaternion yawRot = Quaternion.Euler(0f, yawDegrees, 0f);
            go.transform.rotation = slopeAlign * yawRot * baseRot;
            go.transform.position = new Vector3(x, ForestTerrainModule.GetHeight(x, z), z);

            GroundObjectByBounds(go, x, z, embedSink);
            EnsureStaticHierarchy(go);
            return go;
        }

        private static void GroundObjectByBounds(GameObject go, float targetX, float targetZ, float embedSink)
        {
            if (!TryGetPrimaryBounds(go.transform, out Bounds b))
            {
                float h = ForestTerrainModule.GetHeight(targetX, targetZ);
                go.transform.position = new Vector3(targetX, h - embedSink, targetZ);
                return;
            }

            Vector3 shiftXZ = new Vector3(targetX - b.center.x, 0f, targetZ - b.center.z);
            go.transform.position += shiftXZ;
            b.center += shiftXZ;

            // Sample terrain under center AND all 4 footprint corners so no edge ever hovers on rugged slopes
            float hCenter = ForestTerrainModule.GetHeight(b.center.x, b.center.z);
            float h00 = ForestTerrainModule.GetHeight(b.min.x, b.min.z);
            float h10 = ForestTerrainModule.GetHeight(b.max.x, b.min.z);
            float h01 = ForestTerrainModule.GetHeight(b.min.x, b.max.z);
            float h11 = ForestTerrainModule.GetHeight(b.max.x, b.max.z);

            float minFootprintY = Mathf.Min(hCenter, Mathf.Min(Mathf.Min(h00, h10), Mathf.Min(h01, h11)));
            float targetBottomY = minFootprintY - Mathf.Max(0f, embedSink);

            go.transform.position += new Vector3(0f, targetBottomY - b.min.y, 0f);
        }

        private static bool TryGetPrimaryBounds(Transform root, out Bounds combined)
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
                        {
                            continue;
                        }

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

            if (hasBounds)
            {
                return true;
            }

            MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(false);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (!renderers[i].enabled)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    combined = renderers[i].bounds;
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(renderers[i].bounds);
                }
            }

            return hasBounds;
        }

        private static void EnsureStaticHierarchy(GameObject root)
        {
            root.isStatic = true;
            Transform[] children = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                children[i].gameObject.isStatic = true;
            }
        }

        private static T Pick<T>(List<T> list, System.Random rng) where T : class
        {
            if (list == null || list.Count == 0)
            {
                return null;
            }

            return list[rng.Next(list.Count)];
        }

        private static float Range(System.Random rng, float min, float max)
        {
            return min + (float)rng.NextDouble() * (max - min);
        }
    }
}
