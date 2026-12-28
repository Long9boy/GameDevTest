using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Game.Wad;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Game.Wad.Editor
{
    /// <summary>
    /// Cửa sổ Unity Editor cho công cụ build game kiểu Liên Minh Huyền Thoại:
    /// - Tab 1: Cấu hình & Build Client nhẹ (.exe) + các gói .wad (Shared / Maps / Champions / Custom) & Patch lẻ từng gói.
    /// - Tab 2: Kiểm tra toàn vẹn (Verify SHA-256 / CRC / UnityFS) và soi chi tiết từng file .wad (xem trước Splash/Icon).
    /// - Tab 3: Mô phỏng tải trực tiếp từ .wad ngay trong Editor Play Mode & theo dõi bộ nhớ runtime.
    /// </summary>
    public class WadBuildWindow : EditorWindow
    {
        private enum TabMode
        {
            BuildAndPackages = 0,
            InspectorAndVerify = 1,
            EditorSimulation = 2
        }

        private static readonly string[] TabTitles =
        {
            "Build & Gói .wad",
            "Kiểm Tra & Soi .wad",
            "Mô Phỏng Editor"
        };

        private TabMode currentTab = TabMode.BuildAndPackages;
        private WadBuildConfig config;
        private Vector2 mainScroll;
        private Vector2 inspectorScroll;
        private Vector2 simScroll;

        // UI state — Tab 1
        private bool showBuildSettings = true;
        private bool showServerPublishSection = true;
        private bool showClientScenes = true;
        private bool showSharedSection = true;
        private bool showMapsSection = true;
        private bool showChampionsSection = true;
        private bool showCustomSection = false;
        private bool forceRebuildWads = false;
        private readonly HashSet<string> patchSelectedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> expandedChampions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private WadBuildReport lastReport;

        // UI state — Tab 2
        private string verifyFolderPath = string.Empty;
        private WadFolderVerificationSummary lastVerification;
        private string inspectWadPath = string.Empty;
        private WadVerificationResult inspectedResult;
        private Texture2D inspectedSplashPreview;
        private Texture2D inspectedIconPreview;
        private string inspectedConfigPreview = string.Empty;

        public static void ShowWindow()
        {
            var win = GetWindow<WadBuildWindow>("WAD Build Tool (LoL-Style)");
            win.minSize = new Vector2(760f, 560f);
            win.Show();
        }

        private void OnEnable()
        {
            config = WadBuildConfig.LoadOrCreate();
            if (string.IsNullOrEmpty(verifyFolderPath) && config != null)
                verifyFolderPath = config.GetWadRootFullPath();
        }

        private void OnDisable()
        {
            ClearInspectorPreviews();
        }

        private void OnGUI()
        {
            if (config == null)
            {
                config = WadBuildConfig.LoadOrCreate();
                if (config == null)
                {
                    EditorGUILayout.HelpBox("Không thể tải hoặc tạo WadBuildConfig.asset.", MessageType.Error);
                    return;
                }
            }

            DrawHeaderBanner();
            DrawShaderStrippingWarningIfNeeded();
            currentTab = (TabMode)GUILayout.Toolbar((int)currentTab, TabTitles, GUILayout.Height(28f));
            EditorGUILayout.Space(6f);

            switch (currentTab)
            {
                case TabMode.BuildAndPackages:
                    DrawBuildAndPackagesTab();
                    break;
                case TabMode.InspectorAndVerify:
                    DrawInspectorAndVerifyTab();
                    break;
                case TabMode.EditorSimulation:
                    DrawEditorSimulationTab();
                    break;
            }
        }

        private void DrawHeaderBanner()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var titleStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 };
                    EditorGUILayout.LabelField("LoL-Style Modular WAD Build Tool", titleStyle, GUILayout.ExpandWidth(true));
                    EditorGUILayout.LabelField($"v{config.buildVersion}  •  {config.buildTarget}", EditorStyles.miniBoldLabel, GUILayout.ExpandWidth(false));
                }

                string previewLayout =
                    $"Cấu trúc xuất: {config.executableName} (Client nhẹ)  +  {config.wadRootRelativePath}/" +
                    $"[Shared/Common{config.GetNormalizedExtension()}, Maps/*{config.GetNormalizedExtension()}, Champions/*{config.GetNormalizedExtension()}]";
                EditorGUILayout.LabelField(previewLayout, EditorStyles.wordWrappedMiniLabel);
            }
        }

        private void DrawShaderStrippingWarningIfNeeded()
        {
            if (EditorGraphicsSettings.batchRendererGroupShaderStrippingMode == BatchRendererGroupStrippingMode.KeepAll)
                return;

            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.HelpBox(
                    "Cảnh báo HDRP GPU Resident Drawer: 'BatchRendererGroup Variants' chưa đặt ở 'Keep All'. " +
                    "Điều này sẽ làm mất/tàng hình các model tĩnh dùng HDRP/Lit (tàn tích, cầu đá...) trong bản build!",
                    MessageType.Warning);
                if (GUILayout.Button("Sửa ngay\n(Keep All)", GUILayout.Width(90f), GUILayout.Height(38f)))
                {
                    WadBuildPipeline.EnsureGpuResidentDrawerShaderSettings(out _);
                    Repaint();
                }
            }
        }

        // ═════════════════════════ TAB 1: BUILD & PACKAGES ═════════════════════════

        private void DrawBuildAndPackagesTab()
        {
            mainScroll = EditorGUILayout.BeginScrollView(mainScroll);
            EditorGUILayout.Space(2f);

            EditorGUI.BeginChangeCheck();
            DrawBuildSettingsSection();
            EditorGUILayout.Space(4f);
            DrawBuildActionButtons();
            EditorGUILayout.Space(6f);
            DrawServerAndAutoUpdateSection();
            EditorGUILayout.Space(6f);
            DrawClientScenesSection();
            DrawSharedPackageSection();
            DrawMapPackagesSection();
            DrawChampionPackagesSection();
            DrawCustomPackagesSection();

            if (EditorGUI.EndChangeCheck())
            {
                SaveConfigDirty();
            }

            if (lastReport != null)
            {
                EditorGUILayout.Space(8f);
                DrawLastBuildReport();
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawBuildSettingsSection()
        {
            showBuildSettings = EditorGUILayout.Foldout(showBuildSettings, "1. Cấu hình Đầu ra & Nén", true, EditorStyles.foldoutHeader);
            if (!showBuildSettings) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    config.outputDirectory = EditorGUILayout.TextField("Thư mục Build", config.outputDirectory);
                    if (GUILayout.Button("Chọn...", GUILayout.Width(68f)))
                    {
                        string chosen = EditorUtility.OpenFolderPanel("Chọn thư mục xuất Build", config.outputDirectory, "");
                        if (!string.IsNullOrEmpty(chosen))
                        {
                            config.outputDirectory = chosen;
                            verifyFolderPath = config.GetWadRootFullPath();
                            SaveConfigDirty();
                        }
                    }
                    if (GUILayout.Button("Mở", GUILayout.Width(44f)))
                    {
                        if (!Directory.Exists(config.outputDirectory))
                            Directory.CreateDirectory(config.outputDirectory);
                        EditorUtility.RevealInFinder(config.outputDirectory);
                    }
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    config.executableName = EditorGUILayout.TextField("Tên file Client", config.executableName);
                    config.wadRootRelativePath = EditorGUILayout.TextField("Thư mục .wad", config.wadRootRelativePath);
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    config.wadFileExtension = EditorGUILayout.TextField("Đuôi file WAD", config.wadFileExtension);
                    config.buildVersion = EditorGUILayout.TextField("Phiên bản", config.buildVersion);
                    if (GUILayout.Button("+0.0.1", GUILayout.Width(58f)))
                    {
                        config.buildVersion = BumpPatchVersion(config.buildVersion);
                        SaveConfigDirty();
                    }
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    config.buildTarget = (BuildTarget)EditorGUILayout.EnumPopup("Platform", config.buildTarget);
                    config.clientCompression = (ClientCompressionMode)EditorGUILayout.EnumPopup("Nén Client", config.clientCompression);
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    config.wadCompression = (WadCompressionMode)EditorGUILayout.EnumPopup("Nén .wad", config.wadCompression);
                    config.developmentBuild = EditorGUILayout.Toggle("Development Build", config.developmentBuild);
                }

                config.stripCatalogResourcesFromClient = EditorGUILayout.ToggleLeft(
                    "Tự động tách ChampionCatalog & BannerRuntimeAssets khỏi Client khi build (giữ Client siêu nhẹ, tự khôi phục sau build)",
                    config.stripCatalogResourcesFromClient);
                config.disableEngineCodeStrippingForClient = EditorGUILayout.ToggleLeft(
                    "Giữ nguyên Unity Engine Modules khi build IL2CPP Client (chống lỗi thiếu Terrain/Cloth/Audio khi load World.wad động)",
                    config.disableEngineCodeStrippingForClient);
                config.syncChampionCatalogBeforeBuild = EditorGUILayout.ToggleLeft(
                    "Tự động đồng bộ ChampionCatalog trước khi đóng gói",
                    config.syncChampionCatalogBeforeBuild);
            }
        }

        private void DrawBuildActionButtons()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    Color prevBg = GUI.backgroundColor;

                    GUI.backgroundColor = new Color(0.28f, 0.78f, 0.44f);
                    if (GUILayout.Button("BUILD TOÀN BỘ\n(Client + Tất cả .wad)", GUILayout.Height(44f)))
                    {
                        RunBuildAction(() => WadBuildPipeline.BuildAll(config, forceRebuildWads));
                    }

                    GUI.backgroundColor = new Color(0.32f, 0.62f, 0.96f);
                    if (GUILayout.Button("Chỉ Build Client\n(" + config.executableName + ")", GUILayout.Height(44f)))
                    {
                        RunBuildAction(() => WadBuildPipeline.BuildClientOnly(config));
                    }

                    GUI.backgroundColor = new Color(0.95f, 0.72f, 0.25f);
                    if (GUILayout.Button("Chỉ Build Tất Cả .wad\n(Không build lại .exe)", GUILayout.Height(44f)))
                    {
                        RunBuildAction(() => WadBuildPipeline.BuildWadPackages(config, onlyPackageIds: null, forceRebuild: forceRebuildWads));
                    }

                    GUI.backgroundColor = new Color(0.84f, 0.52f, 0.94f);
                    using (new EditorGUI.DisabledScope(patchSelectedIds.Count == 0))
                    {
                        if (GUILayout.Button($"Patch Đã Chọn ({patchSelectedIds.Count})\n(Rebuild lẻ từng .wad)", GUILayout.Height(44f)))
                        {
                            var selectedCopy = new HashSet<string>(patchSelectedIds, StringComparer.OrdinalIgnoreCase);
                            RunBuildAction(() => WadBuildPipeline.BuildWadPackages(config, onlyPackageIds: selectedCopy, forceRebuild: forceRebuildWads));
                        }
                    }

                    GUI.backgroundColor = prevBg;
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    forceRebuildWads = EditorGUILayout.ToggleLeft("Force Rebuild WADs (bỏ qua cache)", forceRebuildWads, GUILayout.MinWidth(235f));
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("Chọn cấu hình .asset", GUILayout.Width(148f)))
                    {
                        Selection.activeObject = config;
                        EditorGUIUtility.PingObject(config);
                    }
                    if (GUILayout.Button("Mở thư mục DATA/FINAL", GUILayout.Width(160f)))
                    {
                        string wadRoot = config.GetWadRootFullPath();
                        if (!Directory.Exists(wadRoot)) Directory.CreateDirectory(wadRoot);
                        EditorUtility.RevealInFinder(wadRoot);
                    }
                }
            }
        }

        private void DrawServerAndAutoUpdateSection()
        {
            showServerPublishSection = EditorGUILayout.Foldout(
                showServerPublishSection,
                "1.5. Dedicated Server & Phát Hành Auto-Update (Kiểu Liên Minh)",
                true,
                EditorStyles.foldoutHeader);
            if (!showServerPublishSection) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                config.serverBaseUrl = EditorGUILayout.TextField("Server URL (HTTPS)", config.serverBaseUrl);
                config.autoUpdateEnabled = EditorGUILayout.Toggle("Bật Auto-Update khi mở game", config.autoUpdateEnabled);
                using (new EditorGUILayout.HorizontalScope())
                {
                    config.sshHostAlias = EditorGUILayout.TextField("SSH Host Alias", config.sshHostAlias);
                    config.patchAdminToken = EditorGUILayout.TextField("Patch Admin Token", config.patchAdminToken);
                }
                config.remotePatchDir = EditorGUILayout.TextField("Remote Patch Dir", config.remotePatchDir);
                config.releaseNotes = EditorGUILayout.TextField("Ghi chú bản cập nhật", config.releaseNotes);

                EditorGUILayout.Space(4f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    Color prevBg = GUI.backgroundColor;

                    if (GUILayout.Button("Ghi server_config.json\nvào thư mục Build", GUILayout.Height(36f)))
                    {
                        SaveConfigDirty();
                        WadBuildPipeline.WriteServerConfigToOutput(config);
                    }

                    GUI.backgroundColor = new Color(0.30f, 0.70f, 0.96f);
                    if (GUILayout.Button($"Deploy Server lên {config.sshHostAlias}\n(SSH / systemd port 80)", GUILayout.Height(36f)))
                    {
                        SaveConfigDirty();
                        LaunchServerScript("deploy_to_long9boy.ps1", $"-SshHost \"{config.sshHostAlias}\"");
                    }

                    GUI.backgroundColor = new Color(0.96f, 0.72f, 0.24f);
                    if (GUILayout.Button("Phát hành Patch .wad\n(Hot-Patch không restart)", GUILayout.Height(36f)))
                    {
                        SaveConfigDirty();
                        WadBuildPipeline.WriteServerConfigToOutput(config);
                        string args = BuildPublishPatchArgs(wadOnly: true);
                        LaunchServerScript("publish_patch.ps1", args);
                    }

                    GUI.backgroundColor = new Color(0.32f, 0.82f, 0.48f);
                    if (GUILayout.Button("Phát hành Full Patch\n(Client .exe + .wad)", GUILayout.Height(36f)))
                    {
                        SaveConfigDirty();
                        WadBuildPipeline.WriteServerConfigToOutput(config);
                        string args = BuildPublishPatchArgs(wadOnly: false);
                        LaunchServerScript("publish_patch.ps1", args);
                    }

                    GUI.backgroundColor = prevBg;
                }
            }
        }

        private string BuildPublishPatchArgs(bool wadOnly)
        {
            string notesEsc = (config.releaseNotes ?? string.Empty).Replace("\"", "'");
            string wadSwitch = wadOnly ? "-WadOnly" : string.Empty;
            return $"-BuildDir \"{config.outputDirectory}\" -Version \"{config.buildVersion}\" -ReleaseNotes \"{notesEsc}\" {wadSwitch} -SshHost \"{config.sshHostAlias}\" -ServerUrl \"{config.serverBaseUrl}\" -RemotePatchDir \"{config.remotePatchDir}\" -AdminToken \"{config.patchAdminToken}\"";
        }

        private static void LaunchServerScript(string scriptFileName, string extraArgs)
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
            string repoRoot = Directory.GetParent(projectRoot)?.FullName ?? projectRoot;
            string scriptPath = Path.Combine(repoRoot, "server", scriptFileName);
            if (!File.Exists(scriptPath))
            {
                EditorUtility.DisplayDialog("Thiếu Script Server", $"Không tìm thấy script:\n{scriptPath}", "OK");
                return;
            }

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoExit -ExecutionPolicy Bypass -File \"{scriptPath}\" {extraArgs}",
                WorkingDirectory = repoRoot,
                UseShellExecute = true
            };
            Process.Start(psi);
        }

        private void DrawClientScenesSection()
        {
            showClientScenes = EditorGUILayout.Foldout(showClientScenes, $"2. Client Core — {config.executableName} (Scenes đóng gói trong .exe)", true, EditorStyles.foldoutHeader);
            if (!showClientScenes) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (config.clientScenes == null) config.clientScenes = new List<string>();
                for (int i = 0; i < config.clientScenes.Count; i++)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        SceneAsset sceneObj = AssetDatabase.LoadAssetAtPath<SceneAsset>(config.clientScenes[i]);
                        SceneAsset newObj = (SceneAsset)EditorGUILayout.ObjectField($"Client Scene #{i + 1}", sceneObj, typeof(SceneAsset), false);
                        if (newObj != sceneObj)
                        {
                            config.clientScenes[i] = newObj != null ? AssetDatabase.GetAssetPath(newObj) : string.Empty;
                        }
                        if (GUILayout.Button("Xóa", GUILayout.Width(44f)))
                        {
                            config.clientScenes.RemoveAt(i);
                            GUIUtility.ExitGUI();
                        }
                    }
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("+ Thêm Client Scene", GUILayout.Width(150f)))
                        config.clientScenes.Add(string.Empty);
                    GUILayout.Space(8f);
                    EditorGUILayout.LabelField("Khuyến nghị: Chỉ để Lobby.unity ở Client, mọi Map khác đóng vào Maps/*.wad.", EditorStyles.wordWrappedMiniLabel);
                }
            }
        }

        private void DrawSharedPackageSection()
        {
            if (config.sharedPackage == null) config.sharedPackage = new SharedPackageConfig();
            string outRel = config.GetRelativeWadPath(config.sharedPackage.outputSubfolder, config.sharedPackage.fileName);

            showSharedSection = EditorGUILayout.Foldout(showSharedSection, $"3. Gói Dùng Chung — {outRel}", true, EditorStyles.foldoutHeader);
            if (!showSharedSection) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    config.sharedPackage.enabled = EditorGUILayout.ToggleLeft("Bật gói Shared", config.sharedPackage.enabled, GUILayout.Width(120f));
                    DrawPatchSelectToggle(config.sharedPackage.packageId);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("Khôi phục Shared mặc định", GUILayout.Width(180f)))
                    {
                        config.PopulateDefaultSharedAssets();
                        SaveConfigDirty();
                    }
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    config.sharedPackage.outputSubfolder = EditorGUILayout.TextField("Thư mục con", config.sharedPackage.outputSubfolder);
                    config.sharedPackage.fileName = EditorGUILayout.TextField("Tên file", config.sharedPackage.fileName);
                }

                if (config.sharedPackage.assetPaths == null)
                    config.sharedPackage.assetPaths = new List<string>();

                EditorGUILayout.LabelField($"Tài nguyên dùng chung ({config.sharedPackage.assetPaths.Count} asset — tránh trùng lặp giữa các .wad):", EditorStyles.miniBoldLabel);
                for (int i = 0; i < config.sharedPackage.assetPaths.Count; i++)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        UnityEngine.Object obj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(config.sharedPackage.assetPaths[i]);
                        UnityEngine.Object picked = EditorGUILayout.ObjectField(obj, typeof(UnityEngine.Object), false);
                        if (picked != obj)
                            config.sharedPackage.assetPaths[i] = picked != null ? AssetDatabase.GetAssetPath(picked) : string.Empty;

                        if (!WadBuildConfig.AssetExists(config.sharedPackage.assetPaths[i]))
                            EditorGUILayout.LabelField("Thiếu!", EditorStyles.miniBoldLabel, GUILayout.Width(44f));

                        if (GUILayout.Button("-", GUILayout.Width(24f)))
                        {
                            config.sharedPackage.assetPaths.RemoveAt(i);
                            GUIUtility.ExitGUI();
                        }
                    }
                }

                if (GUILayout.Button("+ Thêm Shared Asset", GUILayout.Width(150f)))
                    config.sharedPackage.assetPaths.Add(string.Empty);
            }
        }

        private void DrawMapPackagesSection()
        {
            if (config.mapPackages == null) config.mapPackages = new List<MapPackageConfig>();
            showMapsSection = EditorGUILayout.Foldout(showMapsSection, $"4. Gói Bản Đồ — {config.wadRootRelativePath}/Maps/*{config.GetNormalizedExtension()} ({config.mapPackages.Count})", true, EditorStyles.foldoutHeader);
            if (!showMapsSection) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Quét tự động Assets/Scenes", GUILayout.Width(185f)))
                    {
                        config.RefreshMapsFromProject(preserveExistingSelection: true);
                        SaveConfigDirty();
                    }
                    if (GUILayout.Button("+ Thêm Map", GUILayout.Width(96f)))
                    {
                        config.mapPackages.Add(new MapPackageConfig { enabled = true, mapName = "NewMap", outputSubfolder = "Maps", scenePath = "" });
                        SaveConfigDirty();
                    }
                    GUILayout.FlexibleSpace();
                    EditorGUILayout.LabelField("Mỗi Map đóng thành 1 file .wad riêng (Scene AssetBundle).", EditorStyles.miniLabel);
                }

                EditorGUILayout.Space(3f);
                for (int i = 0; i < config.mapPackages.Count; i++)
                {
                    MapPackageConfig map = config.mapPackages[i];
                    using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                    {
                        map.enabled = EditorGUILayout.Toggle(map.enabled, GUILayout.Width(18f));
                        DrawPatchSelectToggle(map.PackageId, compact: true);
                        map.mapName = EditorGUILayout.TextField(map.mapName, GUILayout.Width(120f));

                        SceneAsset sceneObj = AssetDatabase.LoadAssetAtPath<SceneAsset>(map.scenePath);
                        SceneAsset picked = (SceneAsset)EditorGUILayout.ObjectField(sceneObj, typeof(SceneAsset), false);
                        if (picked != sceneObj)
                        {
                            map.scenePath = picked != null ? AssetDatabase.GetAssetPath(picked) : string.Empty;
                            if (picked != null && (string.IsNullOrWhiteSpace(map.mapName) || map.mapName == "NewMap"))
                                map.mapName = picked.name;
                        }

                        string relOut = config.GetRelativeWadPath(map.outputSubfolder, map.mapName);
                        EditorGUILayout.LabelField($"-> {relOut}", EditorStyles.miniLabel, GUILayout.Width(155f));

                        if (GUILayout.Button("X", GUILayout.Width(24f)))
                        {
                            config.mapPackages.RemoveAt(i);
                            GUIUtility.ExitGUI();
                        }
                    }
                }
            }
        }

        private void DrawChampionPackagesSection()
        {
            if (config.championPackages == null) config.championPackages = new List<ChampionPackageConfig>();
            showChampionsSection = EditorGUILayout.Foldout(showChampionsSection, $"5. Gói Tướng — {config.wadRootRelativePath}/Champions/*{config.GetNormalizedExtension()} ({config.championPackages.Count})", true, EditorStyles.foldoutHeader);
            if (!showChampionsSection) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Quét tự động Assets/Champions", GUILayout.Width(205f)))
                    {
                        ChampionCatalog.EnsureCatalogAsset();
                        config.RefreshChampionsFromProject(preserveExistingSelection: true);
                        SaveConfigDirty();
                    }
                    if (GUILayout.Button("+ Thêm Tướng", GUILayout.Width(104f)))
                    {
                        config.championPackages.Add(new ChampionPackageConfig { enabled = true, heroId = "NewChampion", outputSubfolder = "Champions" });
                        SaveConfigDirty();
                    }
                    GUILayout.FlexibleSpace();
                    EditorGUILayout.LabelField("Splash/Icon/JSON nhúng trực tiếp vào TOC để Lobby đọc <1ms.", EditorStyles.miniLabel);
                }

                EditorGUILayout.Space(3f);
                for (int i = 0; i < config.championPackages.Count; i++)
                {
                    ChampionPackageConfig champ = config.championPackages[i];
                    bool hasPrimary = WadBuildConfig.AssetExists(champ.primaryPrefabPath);
                    bool hasPortrait = WadBuildConfig.AssetExists(champ.splashArtPath) && WadBuildConfig.AssetExists(champ.iconPath);
                    string expandKey = !string.IsNullOrEmpty(champ.heroId) ? champ.heroId : $"idx_{i}";
                    bool isExpanded = expandedChampions.Contains(expandKey);

                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            champ.enabled = EditorGUILayout.Toggle(champ.enabled, GUILayout.Width(18f));
                            DrawPatchSelectToggle(champ.PackageId, compact: true);
                            champ.heroId = EditorGUILayout.TextField(champ.heroId, GUILayout.Width(120f));

                            string status = hasPrimary ? (hasPortrait ? "OK (Prefab + Portrait)" : "Thiếu Portrait") : "THIẾU PREFAB!";
                            EditorGUILayout.LabelField(status, EditorStyles.miniBoldLabel, GUILayout.Width(145f));

                            string relOut = config.GetRelativeWadPath(champ.outputSubfolder, champ.heroId);
                            EditorGUILayout.LabelField($"-> {relOut}", EditorStyles.miniLabel);

                            if (GUILayout.Button(isExpanded ? "Thu gọn" : "Chi tiết", GUILayout.Width(64f)))
                            {
                                if (isExpanded) expandedChampions.Remove(expandKey);
                                else expandedChampions.Add(expandKey);
                            }

                            if (GUILayout.Button("X", GUILayout.Width(24f)))
                            {
                                config.championPackages.RemoveAt(i);
                                GUIUtility.ExitGUI();
                            }
                        }

                        if (isExpanded)
                        {
                            EditorGUI.indentLevel++;
                            champ.primaryPrefabPath = DrawAssetPathPicker<GameObject>("Prefab chính", champ.primaryPrefabPath);
                            champ.secondaryFormPrefabPath = DrawAssetPathPicker<GameObject>("Prefab dạng phụ (Fox/Show)", champ.secondaryFormPrefabPath);
                            champ.splashArtPath = DrawAssetPathPicker<Texture2D>("Splash Art (Raw TOC)", champ.splashArtPath);
                            champ.iconPath = DrawAssetPathPicker<Texture2D>("Icon (Raw TOC)", champ.iconPath);
                            champ.configJsonPath = DrawAssetPathPicker<TextAsset>("Config JSON", champ.configJsonPath);
                            champ.damageJsonPath = DrawAssetPathPicker<TextAsset>("Damage JSON", champ.damageJsonPath);
                            EditorGUI.indentLevel--;
                        }
                    }
                }
            }
        }

        private void DrawCustomPackagesSection()
        {
            if (config.customPackages == null) config.customPackages = new List<CustomPackageConfig>();
            showCustomSection = EditorGUILayout.Foldout(showCustomSection, $"6. Gói .wad Tùy Chỉnh (Skins / Audio / DLC) ({config.customPackages.Count})", true, EditorStyles.foldoutHeader);
            if (!showCustomSection) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (GUILayout.Button("+ Thêm gói .wad tùy chỉnh", GUILayout.Width(180f)))
                {
                    config.customPackages.Add(new CustomPackageConfig
                    {
                        enabled = true,
                        displayName = "Pack1",
                        outputSubfolder = "Custom",
                        sourceFolderPath = ""
                    });
                    SaveConfigDirty();
                }

                for (int i = 0; i < config.customPackages.Count; i++)
                {
                    CustomPackageConfig custom = config.customPackages[i];
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            custom.enabled = EditorGUILayout.Toggle(custom.enabled, GUILayout.Width(18f));
                            DrawPatchSelectToggle(custom.PackageId, compact: true);
                            custom.outputSubfolder = EditorGUILayout.TextField(custom.outputSubfolder, GUILayout.Width(100f));
                            custom.displayName = EditorGUILayout.TextField(custom.displayName, GUILayout.Width(130f));
                            EditorGUILayout.LabelField($"-> {config.GetRelativeWadPath(custom.outputSubfolder, custom.displayName)}", EditorStyles.miniLabel);
                            if (GUILayout.Button("X", GUILayout.Width(24f)))
                            {
                                config.customPackages.RemoveAt(i);
                                GUIUtility.ExitGUI();
                            }
                        }

                        DefaultAsset folderObj = AssetDatabase.LoadAssetAtPath<DefaultAsset>(custom.sourceFolderPath);
                        DefaultAsset pickedFolder = (DefaultAsset)EditorGUILayout.ObjectField("Thư mục nguồn (Assets/...)", folderObj, typeof(DefaultAsset), false);
                        if (pickedFolder != folderObj)
                            custom.sourceFolderPath = pickedFolder != null ? AssetDatabase.GetAssetPath(pickedFolder) : string.Empty;
                    }
                }
            }
        }

        private void DrawLastBuildReport()
        {
            MessageType msgType = lastReport.Succeeded ? MessageType.Info : MessageType.Error;
            string headline = lastReport.Succeeded
                ? $"Build THÀNH CÔNG trong {lastReport.ElapsedSeconds:F1}s"
                : $"Build THẤT BẠI ({lastReport.ElapsedSeconds:F1}s): {lastReport.ErrorMessage}";
            EditorGUILayout.HelpBox(headline, msgType);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (lastReport.ClientBuilt)
                {
                    EditorGUILayout.LabelField($"Client: {lastReport.ClientExePath}  ({WadBuildPipeline.FormatBytes(lastReport.ClientBuildSizeBytes)})", EditorStyles.boldLabel);
                }
                if (lastReport.BuiltPackages.Count > 0)
                {
                    EditorGUILayout.LabelField($"Các gói .wad đã đóng gói ({lastReport.BuiltPackages.Count} gói • Tổng {WadBuildPipeline.FormatBytes(lastReport.TotalWadBytes)}):", EditorStyles.boldLabel);
                    for (int i = 0; i < lastReport.BuiltPackages.Count; i++)
                    {
                        BuiltWadPackageInfo pkg = lastReport.BuiltPackages[i];
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            string deps = pkg.Dependencies.Count > 0 ? $" | deps: {string.Join(", ", pkg.Dependencies)}" : "";
                            string shortSha = !string.IsNullOrEmpty(pkg.Sha256) && pkg.Sha256.Length >= 10 ? pkg.Sha256.Substring(0, 10) : pkg.Sha256;
                            EditorGUILayout.LabelField($"• {pkg.RelativePath}  [{WadBuildPipeline.FormatBytes(pkg.TotalSizeBytes)}]  (raw={pkg.RawEntryCount}, sha={shortSha}...{deps})", EditorStyles.miniLabel);
                            if (GUILayout.Button("Soi .wad", GUILayout.Width(64f)))
                            {
                                inspectWadPath = pkg.FullPath;
                                InspectWadFile(inspectWadPath);
                                currentTab = TabMode.InspectorAndVerify;
                            }
                        }
                    }
                }
            }
        }

        // ═════════════════════════ TAB 2: INSPECTOR & VERIFY ═════════════════════════

        private void DrawInspectorAndVerifyTab()
        {
            inspectorScroll = EditorGUILayout.BeginScrollView(inspectorScroll);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Kiểm tra toàn vẹn thư mục DATA/FINAL (Header GDW1 + CRC + SHA-256 + UnityFS)", EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    verifyFolderPath = EditorGUILayout.TextField("Thư mục WAD", verifyFolderPath);
                    if (GUILayout.Button("Mặc định", GUILayout.Width(72f)))
                        verifyFolderPath = config.GetWadRootFullPath();
                    if (GUILayout.Button("Chọn...", GUILayout.Width(60f)))
                    {
                        string chosen = EditorUtility.OpenFolderPanel("Chọn thư mục DATA/FINAL", verifyFolderPath, "");
                        if (!string.IsNullOrEmpty(chosen)) verifyFolderPath = chosen;
                    }
                }

                if (GUILayout.Button("Xác Minh Toàn Bộ Gói .wad Trong Thư Mục", GUILayout.Height(30f)))
                {
                    lastVerification = WadBuildPipeline.VerifyBuildDirectory(verifyFolderPath);
                }

                if (lastVerification != null)
                {
                    EditorGUILayout.HelpBox(
                        $"Kết quả: {lastVerification.PassedCount}/{lastVerification.TotalChecked} gói hợp lệ (Lỗi: {lastVerification.FailedCount})",
                        lastVerification.AllValid ? MessageType.Info : MessageType.Error);

                    for (int i = 0; i < lastVerification.Details.Count; i++)
                        EditorGUILayout.LabelField(lastVerification.Details[i], EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.Space(8f);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Soi chi tiết & giải nén Raw Entries của 1 file .wad", EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    inspectWadPath = EditorGUILayout.TextField("File .wad", inspectWadPath);
                    if (GUILayout.Button("Chọn file...", GUILayout.Width(82f)))
                    {
                        string chosen = EditorUtility.OpenFilePanel("Chọn file .wad", config.GetWadRootFullPath(), "");
                        if (!string.IsNullOrEmpty(chosen))
                        {
                            inspectWadPath = chosen;
                            InspectWadFile(inspectWadPath);
                        }
                    }
                    if (GUILayout.Button("Đọc", GUILayout.Width(48f)))
                    {
                        InspectWadFile(inspectWadPath);
                    }
                }

                if (inspectedResult != null)
                {
                    if (!inspectedResult.IsValid)
                    {
                        EditorGUILayout.HelpBox($"File .wad lỗi: {inspectedResult.ErrorMessage}", MessageType.Error);
                    }
                    else
                    {
                        WadFileHeader h = inspectedResult.Header;
                        WadPackageMetadata m = inspectedResult.Metadata;

                        EditorGUILayout.HelpBox(
                            $"HỢP LỆ (GDW1 v{h.FormatVersion}) | Package: {m.packageId} ({m.category}) | Version: {m.version} | Unity: {m.unityVersion}\n" +
                            $"SHA-256: {inspectedResult.ComputedSha256}\n" +
                            $"BundleOffset: {h.BundleOffset} bytes | BundleSize: {WadBuildPipeline.FormatBytes((long)h.BundleLength)} | UnityFS Signature: {(inspectedResult.AssetBundleSignatureValid ? "OK" : "INVALID")}",
                            MessageType.Info);

                        if (m.dependencies != null && m.dependencies.Count > 0)
                            EditorGUILayout.LabelField("Dependencies: " + string.Join(", ", m.dependencies), EditorStyles.miniBoldLabel);

                        if (!string.IsNullOrEmpty(m.primaryAssetPath))
                            EditorGUILayout.LabelField("Primary Asset: " + m.primaryAssetPath, EditorStyles.miniLabel);
                        if (!string.IsNullOrEmpty(m.secondaryAssetPath))
                            EditorGUILayout.LabelField("Secondary Asset: " + m.secondaryAssetPath, EditorStyles.miniLabel);
                        if (!string.IsNullOrEmpty(m.scenePath))
                            EditorGUILayout.LabelField("Scene Path: " + m.scenePath, EditorStyles.miniLabel);

                        if (inspectedResult.TocEntries.Count > 0)
                        {
                            EditorGUILayout.Space(4f);
                            using (new EditorGUILayout.HorizontalScope())
                            {
                                EditorGUILayout.LabelField($"Raw Quick-Read Entries ({inspectedResult.TocEntries.Count}):", EditorStyles.boldLabel);
                                GUILayout.FlexibleSpace();
                                if (GUILayout.Button("Giải nén Raw Entries...", GUILayout.Width(160f)))
                                {
                                    ExtractInspectedRawEntries();
                                }
                            }

                            for (int i = 0; i < inspectedResult.TocEntries.Count; i++)
                            {
                                WadTocEntry e = inspectedResult.TocEntries[i];
                                EditorGUILayout.LabelField($"  • {e.name}  | offset={e.offset} | size={WadBuildPipeline.FormatBytes((long)e.length)} | crc32=0x{e.crc32:X8}", EditorStyles.miniLabel);
                            }

                            if (inspectedSplashPreview != null || inspectedIconPreview != null)
                            {
                                EditorGUILayout.Space(4f);
                                using (new EditorGUILayout.HorizontalScope())
                                {
                                    if (inspectedSplashPreview != null)
                                    {
                                        GUILayout.Label(inspectedSplashPreview, GUILayout.Width(160f), GUILayout.Height(120f));
                                    }
                                    if (inspectedIconPreview != null)
                                    {
                                        GUILayout.Label(inspectedIconPreview, GUILayout.Width(96f), GUILayout.Height(96f));
                                    }
                                }
                            }

                            if (!string.IsNullOrEmpty(inspectedConfigPreview))
                            {
                                EditorGUILayout.LabelField("Preview config JSON:", EditorStyles.miniBoldLabel);
                                EditorGUILayout.TextArea(inspectedConfigPreview, GUILayout.Height(80f));
                            }
                        }

                        if (m.assetPaths != null && m.assetPaths.Count > 0)
                        {
                            EditorGUILayout.Space(4f);
                            EditorGUILayout.LabelField($"Assets đóng gói trong Bundle ({m.assetPaths.Count}):", EditorStyles.boldLabel);
                            for (int i = 0; i < m.assetPaths.Count; i++)
                                EditorGUILayout.LabelField("  - " + m.assetPaths[i], EditorStyles.miniLabel);
                        }
                    }
                }
            }

            EditorGUILayout.EndScrollView();
        }

        private void InspectWadFile(string path)
        {
            ClearInspectorPreviews();
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                inspectedResult = new WadVerificationResult { IsValid = false, ErrorMessage = "File không tồn tại." };
                return;
            }

            inspectedResult = WadArchiveFormat.VerifyArchive(path);
            if (!inspectedResult.IsValid) return;

            for (int i = 0; i < inspectedResult.TocEntries.Count; i++)
            {
                WadTocEntry entry = inspectedResult.TocEntries[i];
                if (string.Equals(entry.name, "splash", StringComparison.OrdinalIgnoreCase))
                {
                    inspectedSplashPreview = LoadPreviewTexture(path, entry);
                }
                else if (string.Equals(entry.name, "icon", StringComparison.OrdinalIgnoreCase))
                {
                    inspectedIconPreview = LoadPreviewTexture(path, entry);
                }
                else if (string.Equals(entry.name, "config", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] bytes = WadArchiveFormat.ReadRawEntry(path, entry, verifyCrc: true);
                    if (bytes != null)
                        inspectedConfigPreview = Encoding.UTF8.GetString(bytes);
                }
            }
        }

        private static Texture2D LoadPreviewTexture(string wadPath, WadTocEntry entry)
        {
            byte[] bytes = WadArchiveFormat.ReadRawEntry(wadPath, entry, verifyCrc: true);
            if (bytes == null || bytes.Length == 0) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (ImageConversion.LoadImage(tex, bytes, markNonReadable: false))
                return tex;
            DestroyImmediate(tex);
            return null;
        }

        private void ExtractInspectedRawEntries()
        {
            if (inspectedResult == null || !inspectedResult.IsValid || string.IsNullOrEmpty(inspectWadPath))
                return;

            string outDir = EditorUtility.OpenFolderPanel("Chọn thư mục giải nén Raw Entries", Path.GetDirectoryName(inspectWadPath), "");
            if (string.IsNullOrEmpty(outDir)) return;

            for (int i = 0; i < inspectedResult.TocEntries.Count; i++)
            {
                WadTocEntry entry = inspectedResult.TocEntries[i];
                byte[] bytes = WadArchiveFormat.ReadRawEntry(inspectWadPath, entry, verifyCrc: true);
                if (bytes == null) continue;

                string ext = (entry.name == "splash" || entry.name == "icon") ? ".png"
                    : (entry.name == "config" || entry.name == "damage") ? ".json" : ".bin";
                string outFile = Path.Combine(outDir, $"{inspectedResult.Metadata.displayName}_{entry.name}{ext}");
                File.WriteAllBytes(outFile, bytes);
            }

            EditorUtility.RevealInFinder(outDir);
            Debug.Log($"[WadBuildWindow] Đã giải nén {inspectedResult.TocEntries.Count} raw entries tới '{outDir}'.");
        }

        private void ClearInspectorPreviews()
        {
            if (inspectedSplashPreview != null) { DestroyImmediate(inspectedSplashPreview); inspectedSplashPreview = null; }
            if (inspectedIconPreview != null) { DestroyImmediate(inspectedIconPreview); inspectedIconPreview = null; }
            inspectedConfigPreview = string.Empty;
        }

        // ═════════════════════════ TAB 3: EDITOR SIMULATION ═════════════════════════

        private void DrawEditorSimulationTab()
        {
            simScroll = EditorGUILayout.BeginScrollView(simScroll);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Mô phỏng tải game từ thư mục .wad ngay trong Unity Editor", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(
                    "Khi bật chế độ này, bấm Play ở scene Lobby trong Unity Editor sẽ tải Map (World.wad), Tướng (Hsin.wad, Nakroth.wad), " +
                    "Splash Art và Banner trực tiếp từ thư mục DATA/FINAL giống hệt bản build Standalone.\n" +
                    "Khi tắt (mặc định), Unity Editor chạy trực tiếp từ Assets/ như bình thường.",
                    MessageType.Info);

                bool simEnabled = EditorPrefs.GetBool(WadContentManager.EditorSimulatePrefKey, false);
                bool newSimEnabled = EditorGUILayout.ToggleLeft("Bật chế độ Mô phỏng WAD khi Play trong Editor", simEnabled);
                if (newSimEnabled != simEnabled)
                {
                    EditorPrefs.SetBool(WadContentManager.EditorSimulatePrefKey, newSimEnabled);
                    WadContentManager.ShutdownAndUnloadAll();
                }

                string simRoot = EditorPrefs.GetString(WadContentManager.EditorWadRootPrefKey, config.GetWadRootFullPath());
                using (new EditorGUILayout.HorizontalScope())
                {
                    string newSimRoot = EditorGUILayout.TextField("Thư mục DATA/FINAL", simRoot);
                    if (newSimRoot != simRoot)
                        EditorPrefs.SetString(WadContentManager.EditorWadRootPrefKey, newSimRoot);

                    if (GUILayout.Button("Dùng Build hiện tại", GUILayout.Width(125f)))
                        EditorPrefs.SetString(WadContentManager.EditorWadRootPrefKey, config.GetWadRootFullPath());

                    if (GUILayout.Button("Chọn...", GUILayout.Width(58f)))
                    {
                        string chosen = EditorUtility.OpenFolderPanel("Chọn thư mục DATA/FINAL", simRoot, "");
                        if (!string.IsNullOrEmpty(chosen))
                            EditorPrefs.SetString(WadContentManager.EditorWadRootPrefKey, chosen);
                    }
                }
            }

            EditorGUILayout.Space(6f);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Trạng thái Runtime của WadContentManager", EditorStyles.boldLabel);
                EditorGUILayout.LabelField($"WAD Mode Active : {WadContentManager.IsWadModeActive}");
                EditorGUILayout.LabelField($"WAD Root        : {(string.IsNullOrEmpty(WadContentManager.WadRootDirectory) ? "(chưa kích hoạt)" : WadContentManager.WadRootDirectory)}");

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Nạp lại chỉ mục WAD", GUILayout.Width(150f)))
                    {
                        string path = EditorPrefs.GetString(WadContentManager.EditorWadRootPrefKey, config.GetWadRootFullPath());
                        WadContentManager.InitializeFromDirectory(path);
                    }
                    if (GUILayout.Button("Unload Map/Champion WADs", GUILayout.Width(185f)))
                    {
                        WadContentManager.UnloadMatchPackages();
                    }
                    if (GUILayout.Button("Shutdown & Unload All", GUILayout.Width(155f)))
                    {
                        WadContentManager.ShutdownAndUnloadAll();
                    }
                }

                EditorGUILayout.Space(4f);
                IReadOnlyDictionary<string, WadContentManager.WadPackageRecord> pkgs = WadContentManager.AllPackages;
                EditorGUILayout.LabelField($"Các gói đã nhận diện ({pkgs.Count}):", EditorStyles.miniBoldLabel);
                foreach (var kv in pkgs)
                {
                    WadContentManager.WadPackageRecord rec = kv.Value;
                    string state = rec.IsMounted ? "[MOUNTED]" : "[indexed]";
                    EditorGUILayout.LabelField($"  {state} {rec.PackageId} ({rec.Category}) — {Path.GetFileName(rec.FilePath)} | raw={rec.TocEntries.Count}", EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.EndScrollView();
        }

        // ═════════════════════════ UI Helpers ═════════════════════════

        private void DrawPatchSelectToggle(string packageId, bool compact = false)
        {
            if (string.IsNullOrEmpty(packageId)) return;
            bool selected = patchSelectedIds.Contains(packageId);
            bool next = compact
                ? EditorGUILayout.Toggle(new GUIContent("", "Tick để đưa vào danh sách Patch lẻ"), selected, GUILayout.Width(18f))
                : EditorGUILayout.ToggleLeft("Chọn Patch lẻ", selected, GUILayout.Width(105f));
            if (next != selected)
            {
                if (next) patchSelectedIds.Add(packageId);
                else patchSelectedIds.Remove(packageId);
            }
        }

        private static string DrawAssetPathPicker<T>(string label, string currentPath) where T : UnityEngine.Object
        {
            T currentObj = AssetDatabase.LoadAssetAtPath<T>(currentPath);
            T picked = (T)EditorGUILayout.ObjectField(label, currentObj, typeof(T), false);
            if (picked != currentObj)
                return picked != null ? AssetDatabase.GetAssetPath(picked) : string.Empty;
            return currentPath;
        }

        private void RunBuildAction(Func<WadBuildReport> action)
        {
            SaveConfigDirty();
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            // Defer BuildPipeline execution outside OnGUI() to avoid Unity IMGUI EndLayoutGroup errors
            // when modal build progress dialogs or scene reloads occur during the build.
            EditorApplication.delayCall += () =>
            {
                lastReport = action();
                if (config != null)
                    verifyFolderPath = config.GetWadRootFullPath();
                Repaint();
            };
            GUIUtility.ExitGUI();
        }

        private void SaveConfigDirty()
        {
            if (config == null) return;
            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssets();
        }

        private static string BumpPatchVersion(string ver)
        {
            if (string.IsNullOrWhiteSpace(ver)) return "1.0.1";
            string[] parts = ver.Trim().Split('.');
            if (parts.Length > 0 && int.TryParse(parts[parts.Length - 1], out int patch))
            {
                parts[parts.Length - 1] = (patch + 1).ToString();
                return string.Join(".", parts);
            }
            return ver + ".1";
        }
    }
}
