using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Game.Networking;
using Game.Wad;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace Game.Patcher
{
    /// <summary>
    /// Hệ thống Auto-Update kiểu Liên Minh Huyền Thoại (LoL Patcher):
    /// 1. Tải /api/patch/manifest từ Dedicated Server.
    /// 2. So sánh nhanh toàn bộ file bằng cache (size + lastWriteTicks) & SHA-256 nền (không treo UI).
    /// 3. Chỉ tải các file thay đổi / còn thiếu (Delta Patching) bằng DownloadHandlerFile (streaming thẳng ra đĩa, hỗ trợ file >1GB).
    /// 4. Xác minh SHA-256 từng file sau khi tải xong (tự thử lại tối đa 3 lần nếu lỗi mạng).
    /// 5. Phân loại áp dụng 2 tầng:
    ///    - category == "wad" (DATA/FINAL/*.wad, wad_manifest.json): Hot-Patch trực tiếp & nạp lại WadContentManager KHÔNG CẦN KHỞI ĐỘNG LẠI GAME!
    ///    - category == "core" (.exe, .dll, *_Data/*): Chuẩn bị ở _PendingUpdate + chạy script cập nhật an toàn sau khi thoát PID hiện tại và tự mở lại game.
    /// </summary>
    public static class GameAutoUpdater
    {
        private const string LocalPatchStateFileName = "local_patch_state.json";
        private const string TempDownloadFolderName = "_PatchTemp";
        private const string PendingCoreUpdateFolderName = "_PendingUpdate";
        private const int MaxRetriesPerFile = 3;

        [Serializable]
        public sealed class PatchFileEntry
        {
            public string relativePath = string.Empty;
            public string category = "wad"; // "wad" | "core"
            public long size;
            public string sha256 = string.Empty;
            public string url = string.Empty;
        }

        [Serializable]
        public sealed class PatchManifest
        {
            public int schemaVersion = 1;
            public string gameVersion = "1.0.0";
            public string generatedAtUtc = string.Empty;
            public string releaseNotes = string.Empty;
            public long totalBytes;
            public List<PatchFileEntry> files = new List<PatchFileEntry>();
        }

        [Serializable]
        private sealed class LocalFileStamp
        {
            public string relativePath = string.Empty;
            public long size;
            public long lastWriteTicksUtc;
            public string sha256 = string.Empty;
        }

        [Serializable]
        private sealed class LocalPatchState
        {
            public string gameVersion = "1.0.0";
            public string updatedAtUtc = string.Empty;
            public List<LocalFileStamp> files = new List<LocalFileStamp>();
        }

        public struct PatchProgress
        {
            public float Progress01;
            public string StageTitle;
            public string DetailText;
            public string VersionText;
            public string ReleaseNotes;
            public long DownloadedBytes;
            public long TotalBytes;
            public float SpeedBytesPerSec;
        }

        public sealed class PatchResult
        {
            public bool Success;
            public bool ServerUnreachable;
            public bool RestartRequired;
            public bool HotPatchedWads;
            public int UpdatedFileCount;
            public string GameVersion = "1.0.0";
            public string ReleaseNotes = string.Empty;
            public string Message = string.Empty;
        }

        public static string LastKnownGameVersion { get; private set; } = "1.0.0";

        public static IEnumerator RunAutoUpdateRoutine(
            Action<PatchProgress> onProgress,
            Action<PatchResult> onCompleted)
        {
            var result = new PatchResult();
            string serverHost = GameServerConfig.GetShortServerHostLabel();

            onProgress?.Invoke(new PatchProgress
            {
                Progress01 = 0.03f,
                StageTitle = "ĐANG KẾT NỐI MÁY CHỦ CẬP NHẬT...",
                DetailText = $"Kiểm tra phiên bản mới tại {serverHost}...",
                VersionText = $"v{LastKnownGameVersion}"
            });

            if (!GameServerConfig.AutoUpdateEnabled && !GameServerConfig.HasCliFlag("-forceAutoUpdate"))
            {
                result.Success = true;
                result.GameVersion = LastKnownGameVersion;
                result.Message = "Auto-Update đã được tắt trong server_config.json.";
                onCompleted?.Invoke(result);
                yield break;
            }

            // 1. Tải Patch Manifest từ Dedicated Server
            string manifestUrl = GameServerConfig.BuildHttpUrl("/api/patch/manifest");
            PatchManifest manifest = null;
            string fetchError = string.Empty;

            using (UnityWebRequest req = UnityWebRequest.Get(manifestUrl))
            {
                req.timeout = 8;
                req.SetRequestHeader("Accept", "application/json");
                req.SetRequestHeader("Cache-Control", "no-cache");
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success)
                {
                    try
                    {
                        manifest = JsonUtility.FromJson<PatchManifest>(req.downloadHandler.text);
                    }
                    catch (Exception ex)
                    {
                        fetchError = $"Manifest từ máy chủ không hợp lệ: {ex.Message}";
                    }
                }
                else
                {
                    fetchError = $"Không thể kết nối máy chủ ({serverHost}): {req.error}";
                }
            }

            if (manifest == null)
            {
                result.Success = false;
                result.ServerUnreachable = true;
                result.Message = string.IsNullOrEmpty(fetchError) ? "Không nhận được manifest từ máy chủ." : fetchError;
                onCompleted?.Invoke(result);
                yield break;
            }

            string remoteVer = string.IsNullOrWhiteSpace(manifest.gameVersion) ? "1.0.0" : manifest.gameVersion.Trim();
            LastKnownGameVersion = remoteVer;
            result.GameVersion = remoteVer;
            result.ReleaseNotes = manifest.releaseNotes ?? string.Empty;

            // Nếu server chưa upload file patch nào -> cho vào game ngay
            if (manifest.files == null || manifest.files.Count == 0)
            {
                onProgress?.Invoke(new PatchProgress
                {
                    Progress01 = 1f,
                    StageTitle = "PHIÊN BẢN ĐÃ MỚI NHẤT",
                    DetailText = $"Đã kết nối máy chủ {serverHost} (v{remoteVer}).",
                    VersionText = $"v{remoteVer}",
                    ReleaseNotes = result.ReleaseNotes
                });
                result.Success = true;
                result.Message = $"Đã sẵn sàng (v{remoteVer}).";
                onCompleted?.Invoke(result);
                yield break;
            }

#if UNITY_EDITOR
            // Trong Unity Editor mặc định chỉ kiểm tra kết nối & phiên bản, KHÔNG ghi đè file trong project
            if (!GameServerConfig.HasCliFlag("-forceAutoUpdate"))
            {
                onProgress?.Invoke(new PatchProgress
                {
                    Progress01 = 1f,
                    StageTitle = "CHẾ ĐỘ UNITY EDITOR",
                    DetailText = $"Đã kết nối máy chủ {serverHost} • Phiên bản Server: v{remoteVer} ({manifest.files.Count} gói).",
                    VersionText = $"v{remoteVer}",
                    ReleaseNotes = result.ReleaseNotes
                });
                result.Success = true;
                result.Message = $"Editor đã kết nối máy chủ v{remoteVer}.";
                onCompleted?.Invoke(result);
                yield break;
            }
#endif

            // 2. Quét delta trên luồng nền (không treo UI)
            string installRoot = GameServerConfig.ResolveInstallRootDirectory();
            string statePath = Path.Combine(installRoot, LocalPatchStateFileName);
            LocalPatchState localState = LoadLocalPatchState(statePath);

            onProgress?.Invoke(new PatchProgress
            {
                Progress01 = 0.08f,
                StageTitle = "ĐANG KIỂM TRA DỮ LIỆU TRÒ CHƠI...",
                DetailText = $"Đang đối chiếu SHA-256 của {manifest.files.Count} tệp với phiên bản v{remoteVer}...",
                VersionText = $"v{remoteVer}",
                ReleaseNotes = result.ReleaseNotes
            });

            List<PatchFileEntry> outdatedFiles = null;
            long totalDownloadBytes = 0;
            string scanError = string.Empty;

            Task scanTask = Task.Run(() =>
            {
                try
                {
                    outdatedFiles = ComputeOutdatedFiles(installRoot, manifest, localState, out totalDownloadBytes);
                }
                catch (Exception ex)
                {
                    scanError = ex.Message;
                }
            });

            while (!scanTask.IsCompleted)
                yield return null;

            if (!string.IsNullOrEmpty(scanError) || outdatedFiles == null)
            {
                result.Success = false;
                result.Message = $"Lỗi kiểm tra tệp cục bộ: {scanError}";
                onCompleted?.Invoke(result);
                yield break;
            }

            if (outdatedFiles.Count == 0)
            {
                localState.gameVersion = remoteVer;
                localState.updatedAtUtc = DateTime.UtcNow.ToString("O");
                SaveLocalPatchState(statePath, localState);

                onProgress?.Invoke(new PatchProgress
                {
                    Progress01 = 1f,
                    StageTitle = "TRÒ CHƠI ĐÃ Ở PHIÊN BẢN MỚI NHẤT",
                    DetailText = $"Phiên bản v{remoteVer} đã đồng bộ đầy đủ • Sẵn sàng chiến đấu!",
                    VersionText = $"v{remoteVer}",
                    ReleaseNotes = result.ReleaseNotes
                });

                result.Success = true;
                result.Message = $"Đã ở phiên bản mới nhất v{remoteVer}.";
                onCompleted?.Invoke(result);
                yield break;
            }

            // 3. Tải lần lượt từng file thay đổi (Delta Download + SHA-256 Verify)
            string tempRoot = Path.Combine(installRoot, TempDownloadFolderName);
            string pendingCoreRoot = Path.Combine(installRoot, PendingCoreUpdateFolderName);
            Directory.CreateDirectory(tempRoot);

            var downloadedWadFiles = new List<(PatchFileEntry entry, string tempPath)>();
            var downloadedCoreFiles = new List<(PatchFileEntry entry, string tempPath)>();

            long completedBytes = 0;
            float smoothedSpeed = 0f;

            for (int i = 0; i < outdatedFiles.Count; i++)
            {
                PatchFileEntry entry = outdatedFiles[i];
                string safeRel = NormalizeSafeRelativePath(entry.relativePath);
                if (string.IsNullOrEmpty(safeRel))
                    continue;

                string fileName = Path.GetFileName(safeRel);
                string fileUrl = GameServerConfig.BuildHttpUrl(
                    string.IsNullOrEmpty(entry.url) ? $"/patches/current/{safeRel}" : entry.url);
                string tempFilePath = Path.Combine(tempRoot, safeRel.Replace('/', Path.DirectorySeparatorChar) + ".part");
                string tempFileDir = Path.GetDirectoryName(tempFilePath);
                if (!string.IsNullOrEmpty(tempFileDir))
                    Directory.CreateDirectory(tempFileDir);

                bool fileVerified = false;
                string lastFileErr = string.Empty;

                for (int attempt = 1; attempt <= MaxRetriesPerFile && !fileVerified; attempt++)
                {
                    TryDeleteFile(tempFilePath);

                    using (var req = new UnityWebRequest(fileUrl, UnityWebRequest.kHttpVerbGET))
                    {
                        var dlHandler = new DownloadHandlerFile(tempFilePath)
                        {
                            removeFileOnAbort = true
                        };
                        req.downloadHandler = dlHandler;
                        req.timeout = 0; // không giới hạn cứng cho file .wad lớn

                        UnityWebRequestAsyncOperation op = req.SendWebRequest();
                        long prevDownloaded = 0;
                        float prevSampleTime = Time.realtimeSinceStartup;

                        while (!op.isDone)
                        {
                            long curFileBytes = (long)req.downloadedBytes;
                            float now = Time.realtimeSinceStartup;
                            float dt = now - prevSampleTime;
                            if (dt >= 0.2f)
                            {
                                float instantSpeed = Mathf.Max(0f, (curFileBytes - prevDownloaded) / dt);
                                smoothedSpeed = smoothedSpeed <= 1f ? instantSpeed : Mathf.Lerp(smoothedSpeed, instantSpeed, 0.35f);
                                prevDownloaded = curFileBytes;
                                prevSampleTime = now;
                            }

                            long totalSoFar = completedBytes + curFileBytes;
                            float ratio = totalDownloadBytes > 0
                                ? Mathf.Clamp01((float)totalSoFar / totalDownloadBytes)
                                : (float)i / Mathf.Max(1, outdatedFiles.Count);

                            onProgress?.Invoke(new PatchProgress
                            {
                                Progress01 = 0.10f + 0.80f * ratio,
                                StageTitle = $"ĐANG TẢI BẢN CẬP NHẬT v{remoteVer} ({i + 1}/{outdatedFiles.Count})",
                                DetailText = $"{fileName}  •  {FormatBytes(totalSoFar)} / {FormatBytes(totalDownloadBytes)}  •  {FormatSpeed(smoothedSpeed)}",
                                VersionText = $"v{remoteVer}",
                                ReleaseNotes = result.ReleaseNotes,
                                DownloadedBytes = totalSoFar,
                                TotalBytes = totalDownloadBytes,
                                SpeedBytesPerSec = smoothedSpeed
                            });

                            yield return null;
                        }

                        if (req.result != UnityWebRequest.Result.Success)
                        {
                            lastFileErr = $"Lỗi tải {fileName} (lần {attempt}/{MaxRetriesPerFile}): {req.error}";
                            Debug.LogWarning($"[GameAutoUpdater] {lastFileErr}");
                            yield return new WaitForSecondsRealtime(1.0f);
                            continue;
                        }
                    }

                    // Xác minh SHA-256 trên thread nền
                    onProgress?.Invoke(new PatchProgress
                    {
                        Progress01 = 0.10f + 0.80f * (totalDownloadBytes > 0 ? Mathf.Clamp01((float)(completedBytes + entry.size) / totalDownloadBytes) : 1f),
                        StageTitle = $"ĐANG XÁC MINH TOÀN VẸN ({i + 1}/{outdatedFiles.Count})",
                        DetailText = $"Kiểm tra SHA-256: {fileName}...",
                        VersionText = $"v{remoteVer}",
                        ReleaseNotes = result.ReleaseNotes,
                        DownloadedBytes = completedBytes + entry.size,
                        TotalBytes = totalDownloadBytes,
                        SpeedBytesPerSec = smoothedSpeed
                    });

                    string actualHash = string.Empty;
                    Task hashTask = Task.Run(() =>
                    {
                        try { actualHash = WadArchiveFormat.ComputeFileSha256Hex(tempFilePath); }
                        catch (Exception ex) { lastFileErr = ex.Message; }
                    });
                    while (!hashTask.IsCompleted)
                        yield return null;

                    if (string.IsNullOrEmpty(entry.sha256)
                        || string.Equals(actualHash, entry.sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        fileVerified = true;
                    }
                    else
                    {
                        lastFileErr = $"SHA-256 không khớp cho {fileName} (lần {attempt}/{MaxRetriesPerFile}).";
                        Debug.LogWarning($"[GameAutoUpdater] {lastFileErr}");
                        TryDeleteFile(tempFilePath);
                        yield return new WaitForSecondsRealtime(1.0f);
                    }
                }

                if (!fileVerified)
                {
                    result.Success = false;
                    result.Message = $"Cập nhật thất bại ở tệp '{fileName}': {lastFileErr}";
                    onCompleted?.Invoke(result);
                    yield break;
                }

                completedBytes += entry.size;
                bool isWad = string.Equals(entry.category, "wad", StringComparison.OrdinalIgnoreCase)
                    || safeRel.StartsWith("DATA/FINAL/", StringComparison.OrdinalIgnoreCase);

                if (isWad)
                    downloadedWadFiles.Add((entry, tempFilePath));
                else
                    downloadedCoreFiles.Add((entry, tempFilePath));
            }

            // 4. Tầng A: Hot-Patch toàn bộ file .wad (KHÔNG CẦN KHỞI ĐỘNG LẠI GAME!)
            if (downloadedWadFiles.Count > 0)
            {
                onProgress?.Invoke(new PatchProgress
                {
                    Progress01 = 0.93f,
                    StageTitle = "ĐANG CÀI ĐẶT GÓI DỮ LIỆU .WAD...",
                    DetailText = $"Đang cập nhật nóng {downloadedWadFiles.Count} gói WAD (không cần khởi động lại)...",
                    VersionText = $"v{remoteVer}",
                    ReleaseNotes = result.ReleaseNotes,
                    DownloadedBytes = totalDownloadBytes,
                    TotalBytes = totalDownloadBytes
                });

                WadContentManager.ShutdownAndUnloadAll();
                yield return null;

                string applyErr = string.Empty;
                for (int i = 0; i < downloadedWadFiles.Count; i++)
                {
                    var (entry, tempPath) = downloadedWadFiles[i];
                    string safeRel = NormalizeSafeRelativePath(entry.relativePath);
                    string destPath = ResolveTargetPath(installRoot, entry, safeRel);
                    try
                    {
                        ReplaceFileAtomically(tempPath, destPath);
                        UpsertLocalFileStamp(localState, safeRel, destPath, entry.sha256);
                    }
                    catch (Exception ex)
                    {
                        applyErr = $"Không thể ghi tệp WAD '{safeRel}': {ex.Message}";
                        break;
                    }
                }

                if (!string.IsNullOrEmpty(applyErr))
                {
                    result.Success = false;
                    result.Message = applyErr;
                    onCompleted?.Invoke(result);
                    yield break;
                }

                string wadRoot = ResolveEffectiveWadRoot(installRoot);
                if (Directory.Exists(wadRoot))
                {
                    WadContentManager.InitializeFromDirectory(wadRoot);
                }
                result.HotPatchedWads = true;
            }

            // 5. Tầng B: Nếu có cập nhật file nhân (.exe / .dll / *_Data) -> stage & khởi chạy updater script rồi tự mở lại game
            if (downloadedCoreFiles.Count > 0)
            {
                onProgress?.Invoke(new PatchProgress
                {
                    Progress01 = 0.97f,
                    StageTitle = "ĐANG CẬP NHẬT PHIÊN BẢN CLIENT...",
                    DetailText = $"Đang áp dụng {downloadedCoreFiles.Count} tệp hệ thống và tự động khởi động lại game...",
                    VersionText = $"v{remoteVer}",
                    ReleaseNotes = result.ReleaseNotes,
                    DownloadedBytes = totalDownloadBytes,
                    TotalBytes = totalDownloadBytes
                });

                try
                {
                    if (Directory.Exists(pendingCoreRoot))
                        Directory.Delete(pendingCoreRoot, recursive: true);
                    Directory.CreateDirectory(pendingCoreRoot);

                    for (int i = 0; i < downloadedCoreFiles.Count; i++)
                    {
                        var (entry, tempPath) = downloadedCoreFiles[i];
                        string safeRel = NormalizeSafeRelativePath(entry.relativePath);
                        string stagedPath = Path.Combine(pendingCoreRoot, safeRel.Replace('/', Path.DirectorySeparatorChar));
                        ReplaceFileAtomically(tempPath, stagedPath);
                    }

                    localState.gameVersion = remoteVer;
                    localState.updatedAtUtc = DateTime.UtcNow.ToString("O");
                    SaveLocalPatchState(statePath, localState);

                    LaunchWindowsSelfUpdaterAndQuit(installRoot, pendingCoreRoot, tempRoot);

                    result.Success = true;
                    result.RestartRequired = true;
                    result.UpdatedFileCount = downloadedWadFiles.Count + downloadedCoreFiles.Count;
                    result.Message = $"Đã tải bản cập nhật v{remoteVer}. Trò chơi đang tự động khởi động lại...";
                    onCompleted?.Invoke(result);
                    yield break;
                }
                catch (Exception ex)
                {
                    result.Success = false;
                    result.Message = $"Không thể khởi chạy trình cập nhật tự động: {ex.Message}";
                    onCompleted?.Invoke(result);
                    yield break;
                }
            }

            // Dọn thư mục tạm & lưu local_patch_state.json
            TryDeleteDirectory(tempRoot);
            localState.gameVersion = remoteVer;
            localState.updatedAtUtc = DateTime.UtcNow.ToString("O");
            SaveLocalPatchState(statePath, localState);

            result.Success = true;
            result.UpdatedFileCount = downloadedWadFiles.Count;
            result.Message = $"Cập nhật hoàn tất lên phiên bản v{remoteVer} ({downloadedWadFiles.Count} gói WAD).";

            onProgress?.Invoke(new PatchProgress
            {
                Progress01 = 1f,
                StageTitle = "CẬP NHẬT HOÀN TẤT!",
                DetailText = result.Message,
                VersionText = $"v{remoteVer}",
                ReleaseNotes = result.ReleaseNotes,
                DownloadedBytes = totalDownloadBytes,
                TotalBytes = totalDownloadBytes
            });

            onCompleted?.Invoke(result);
        }

        private static List<PatchFileEntry> ComputeOutdatedFiles(
            string installRoot,
            PatchManifest manifest,
            LocalPatchState localState,
            out long totalDownloadBytes)
        {
            var outdated = new List<PatchFileEntry>();
            totalDownloadBytes = 0;

            var stampMap = new Dictionary<string, LocalFileStamp>(StringComparer.OrdinalIgnoreCase);
            if (localState?.files != null)
            {
                for (int i = 0; i < localState.files.Count; i++)
                {
                    var s = localState.files[i];
                    if (s != null && !string.IsNullOrEmpty(s.relativePath))
                        stampMap[s.relativePath] = s;
                }
            }

            for (int i = 0; i < manifest.files.Count; i++)
            {
                PatchFileEntry entry = manifest.files[i];
                if (entry == null || string.IsNullOrEmpty(entry.relativePath))
                    continue;

                string safeRel = NormalizeSafeRelativePath(entry.relativePath);
                if (string.IsNullOrEmpty(safeRel))
                    continue;

                string localPath = ResolveTargetPath(installRoot, entry, safeRel);
                if (!File.Exists(localPath))
                {
                    outdated.Add(entry);
                    totalDownloadBytes += Math.Max(0L, entry.size);
                    continue;
                }

                var fi = new FileInfo(localPath);
                if (entry.size > 0 && fi.Length != entry.size)
                {
                    outdated.Add(entry);
                    totalDownloadBytes += Math.Max(0L, entry.size);
                    continue;
                }

                // Kiểm tra nhanh bằng cache (size + lastWriteTicksUtc + sha256)
                if (stampMap.TryGetValue(safeRel, out LocalFileStamp cached)
                    && cached.size == fi.Length
                    && cached.lastWriteTicksUtc == fi.LastWriteTimeUtc.Ticks
                    && !string.IsNullOrEmpty(cached.sha256)
                    && string.Equals(cached.sha256, entry.sha256, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Kiểm tra SHA-256 thật trên đĩa
                if (!string.IsNullOrEmpty(entry.sha256))
                {
                    string actualSha = WadArchiveFormat.ComputeFileSha256Hex(localPath);
                    if (string.Equals(actualSha, entry.sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        UpsertLocalFileStamp(localState, safeRel, localPath, actualSha);
                        continue;
                    }
                }

                outdated.Add(entry);
                totalDownloadBytes += Math.Max(0L, entry.size);
            }

            return outdated;
        }

        private static void LaunchWindowsSelfUpdaterAndQuit(string installRoot, string pendingCoreRoot, string tempRoot)
        {
            string exePath = string.Empty;
            try
            {
                exePath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            }
            catch { }

            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            {
                string[] exes = Directory.GetFiles(installRoot, "*.exe", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < exes.Length; i++)
                {
                    if (exes[i].IndexOf("UnityCrashHandler", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        exePath = exes[i];
                        break;
                    }
                }
            }

            int pid = Process.GetCurrentProcess().Id;
            string scriptPath = Path.Combine(Path.GetTempPath(), $"gamedev_apply_update_{pid}.cmd");

            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("chcp 65001 >nul");
            sb.AppendLine($":waitloop");
            sb.AppendLine($"tasklist /FI \"PID eq {pid}\" 2>nul | find /I \"{pid}\" >nul");
            sb.AppendLine("if not errorlevel 1 (");
            sb.AppendLine("  timeout /t 1 /nobreak >nul");
            sb.AppendLine("  goto waitloop");
            sb.AppendLine(")");
            sb.AppendLine($"xcopy \"{pendingCoreRoot}\\*\" \"{installRoot}\\\" /E /Y /I /Q >nul");
            sb.AppendLine($"rmdir /S /Q \"{pendingCoreRoot}\" 2>nul");
            sb.AppendLine($"rmdir /S /Q \"{tempRoot}\" 2>nul");
            if (!string.IsNullOrEmpty(exePath))
            {
                sb.AppendLine($"start \"\" \"{exePath}\"");
            }
            sb.AppendLine("del \"%~f0\"");

            File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/C \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
            Application.Quit();
        }

        private static string ResolveEffectiveWadRoot(string installRoot)
        {
            string custom = GameServerConfig.CustomWadDirectory;
            if (!string.IsNullOrWhiteSpace(custom))
                return custom.Trim();
            return Path.Combine(installRoot, "DATA", "FINAL");
        }

        private static string ResolveTargetPath(string installRoot, PatchFileEntry entry, string safeRel)
        {
            bool isWad = (entry != null && string.Equals(entry.category, "wad", StringComparison.OrdinalIgnoreCase))
                || safeRel.StartsWith("DATA/FINAL/", StringComparison.OrdinalIgnoreCase);

            if (isWad)
            {
                string customWadRoot = GameServerConfig.CustomWadDirectory;
                if (!string.IsNullOrWhiteSpace(customWadRoot))
                {
                    string subRel = safeRel.StartsWith("DATA/FINAL/", StringComparison.OrdinalIgnoreCase)
                        ? safeRel.Substring("DATA/FINAL/".Length)
                        : safeRel;
                    return Path.Combine(customWadRoot.Trim(), subRel.Replace('/', Path.DirectorySeparatorChar));
                }
            }

            return Path.Combine(installRoot, safeRel.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string NormalizeSafeRelativePath(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string norm = raw.Trim().Replace('\\', '/').TrimStart('/');
            if (norm.Contains("..") || Path.IsPathRooted(norm))
                return string.Empty;
            return norm;
        }

        private static void ReplaceFileAtomically(string srcTempPath, string destPath)
        {
            string dir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            if (File.Exists(destPath))
                File.Delete(destPath);
            File.Move(srcTempPath, destPath);
        }

        private static LocalPatchState LoadLocalPatchState(string statePath)
        {
            if (File.Exists(statePath))
            {
                try
                {
                    var loaded = JsonUtility.FromJson<LocalPatchState>(File.ReadAllText(statePath, Encoding.UTF8));
                    if (loaded != null)
                    {
                        if (loaded.files == null) loaded.files = new List<LocalFileStamp>();
                        return loaded;
                    }
                }
                catch { }
            }
            return new LocalPatchState();
        }

        private static void SaveLocalPatchState(string statePath, LocalPatchState state)
        {
            try
            {
                string json = JsonUtility.ToJson(state, prettyPrint: true);
                File.WriteAllText(statePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameAutoUpdater] Không lưu được local_patch_state.json: {ex.Message}");
            }
        }

        private static void UpsertLocalFileStamp(LocalPatchState state, string relPath, string fullPath, string sha256)
        {
            if (state == null || !File.Exists(fullPath)) return;
            if (state.files == null) state.files = new List<LocalFileStamp>();

            var fi = new FileInfo(fullPath);
            for (int i = 0; i < state.files.Count; i++)
            {
                if (state.files[i] != null && string.Equals(state.files[i].relativePath, relPath, StringComparison.OrdinalIgnoreCase))
                {
                    state.files[i].size = fi.Length;
                    state.files[i].lastWriteTicksUtc = fi.LastWriteTimeUtc.Ticks;
                    state.files[i].sha256 = sha256 ?? string.Empty;
                    return;
                }
            }

            state.files.Add(new LocalFileStamp
            {
                relativePath = relPath,
                size = fi.Length,
                lastWriteTicksUtc = fi.LastWriteTimeUtc.Ticks,
                sha256 = sha256 ?? string.Empty
            });
        }

        private static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        private static void TryDeleteDirectory(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024L) return $"{bytes} B";
            if (bytes < 1024L * 1024L) return $"{bytes / 1024.0:F1} KB";
            if (bytes < 1024L * 1024L * 1024L) return $"{bytes / (1024.0 * 1024.0):F2} MB";
            return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
        }

        public static string FormatSpeed(float bytesPerSec)
        {
            if (bytesPerSec < 1024f) return $"{bytesPerSec:F0} B/s";
            if (bytesPerSec < 1024f * 1024f) return $"{bytesPerSec / 1024f:F1} KB/s";
            return $"{bytesPerSec / (1024f * 1024f):F2} MB/s";
        }
    }
}
