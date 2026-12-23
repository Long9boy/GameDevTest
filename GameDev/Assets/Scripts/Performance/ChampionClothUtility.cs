using System;
using System.Collections;
using System.Collections.Generic;
using MagicaCloth2;
using UnityEngine;

/// <summary>
/// Tiện ích MagicaCloth2 cho tướng:
/// - Chia sẻ dữ liệu dựng cloth (cả PreBuild đã bake lẫn RuntimePreBuildCache tự động cho cloth chưa bake)
///   theo từng TƯỚNG DUY NHẤT: nếu 2-10 người chơi cùng chọn 1 tướng (vd: Hsin), dữ liệu Magica Cloth chỉ
///   cần nạp/dựng ĐÚNG 1 LẦN, các người chơi còn lại dùng chung dữ liệu đó tức thì (< 0.5ms).
/// - Distance Culling 50m ở chế độ KeepMesh + CameraCulling Keep: ngoài 50m dừng hẳn mô phỏng cloth (0 CPU/GPU)
///   nhưng KHÔNG đổi ngược customMesh <-> originalMesh, loại bỏ hoàn toàn hiện tượng giật nhẹ (BoneWeight[] GC +
///   cấp phát lại buffer D3D11) khi thực thể đi qua ranh giới 50m hoặc 100m.
/// - Hỗ trợ time-slice khi gắn cloth cho bot, bỏ qua build khi preset tắt toàn bộ cloth (Smooth),
///   và tách biệt nhóm cloth dạng Người vs dạng Cáo.
/// </summary>
/// <summary>
/// Cho phép tướng có visual model tách riêng (ví dụ AoVShowBattleModelDriver của Nakroth)
/// cung cấp danh sách MagicaCloth cho hệ thống prebuild, streaming và distance culling.
/// </summary>
public interface IChampionExternalClothProvider
{
    void CollectExternalCloths(List<MagicaCloth> results);
}

public static class ChampionClothUtility
{
    public static void CollectAllCharacterCloths(GameObject character, List<MagicaCloth> results)
    {
        if (results == null) return;
        results.Clear();
        if (character == null) return;

        character.GetComponentsInChildren(true, results);
        var provider = character.GetComponent<IChampionExternalClothProvider>();
        if (provider != null)
            provider.CollectExternalCloths(results);
    }

    public static MagicaCloth[] GetAllCharacterClothsArray(GameObject character)
    {
        if (character == null) return Array.Empty<MagicaCloth>();
        var list = new List<MagicaCloth>(16);
        CollectAllCharacterCloths(character, list);
        return list.Count > 0 ? list.ToArray() : Array.Empty<MagicaCloth>();
    }
    /// <summary>Bán kính (m) mô phỏng chuyển động Magica Cloth.</summary>
    public const float ClothSimulationRadius = 50f;

    /// <summary>Tỷ lệ vùng mờ dần của Distance Culling (0.1 => mờ từ 45m -> 50m về dáng nghỉ, tắt hẳn ngoài 50m).</summary>
    public const float DefaultDistanceFadeRatio = 0.1f;

    private static readonly List<MagicaCloth> ClothBuffer = new List<MagicaCloth>(16);
    private static readonly List<MagicaCloth> HumanSplitBuffer = new List<MagicaCloth>(12);
    private static readonly List<MagicaCloth> FoxSplitBuffer = new List<MagicaCloth>(6);
    private static readonly HashSet<PreBuildScriptableObject> WarmedPreBuildSet = new HashSet<PreBuildScriptableObject>();

    /// <summary>Xóa cache RuntimePreBuild khi bắt đầu tải trận mới.</summary>
    public static void ClearRuntimePreBuildCache()
    {
        RuntimePreBuildCache.Clear();
    }

    /// <summary>Kiểm tra tướng này đã có bản chia sẻ RuntimePreBuildCache (dành cho cloth chưa bake) hay chưa.</summary>
    public static bool HasCachedChampionCloth(string championKey)
    {
        return RuntimePreBuildCache.HasCachedChampion(championKey);
    }

    /// <summary>
    /// Kiểm tra preset đồ họa hiện tại có đang tắt toàn bộ Magica Cloth (vd mức Mượt / Smooth) hay không.
    /// </summary>
    public static bool ShouldSkipClothBuildForCurrentPreset()
    {
        if (EntityStreamingManager.Instance != null)
            return EntityStreamingManager.Instance.disableAllMagicaCloth;

        return GraphicsQualityController.GetPresetConfig(GameSettings.GraphicsQuality).disableAllMagicaCloth;
    }

    /// <summary>
    /// Tắt AutoBuild trên toàn bộ MagicaCloth của nhân vật (gồm cả nhánh Hsin-Fox đang ẩn) trước khi Start() chạy.
    /// Dùng khi preset đang tắt toàn bộ cloth để tiết kiệm 100% chi phí build & bộ nhớ customMesh lúc tải trận;
    /// nếu người chơi đổi sang preset bật cloth giữa trận, ApplyClothExternalPause sẽ tự gọi BuildAndRun() theo nhu cầu.
    /// </summary>
    public static void DisableAutoBuildForCharacter(GameObject character)
    {
        if (character == null || !MagicaManager.IsPlaying())
            return;

        CollectAllCharacterCloths(character, ClothBuffer);
        for (int i = 0; i < ClothBuffer.Count; i++)
        {
            MagicaCloth cloth = ClothBuffer[i];
            if (cloth != null)
                cloth.DisableAutoBuild();
        }
        ClothBuffer.Clear();
    }

    /// <summary>
    /// Kiểm tra toàn bộ MagicaCloth đang bật trên nhân vật (kể cả nhánh Hsin-Fox đang ẩn)
    /// đã có baked PreBuildScriptableObject hợp lệ hay chưa.
    /// </summary>
    public static bool AreAllClothsBakedPreBuild(GameObject character)
    {
        if (character == null)
            return true;

        CollectAllCharacterCloths(character, ClothBuffer);
        bool allBaked = true;
        for (int i = 0; i < ClothBuffer.Count; i++)
        {
            MagicaCloth cloth = ClothBuffer[i];
            if (cloth == null || !cloth.enabled)
                continue;

            PreBuildSerializeData preBuild = cloth.GetSerializeData2()?.preBuildData;
            if (preBuild == null || !preBuild.UsePreBuild() || !preBuild.DataValidate().IsSuccess())
            {
                allBaked = false;
                break;
            }
        }
        ClothBuffer.Clear();
        return allBaked;
    }

    /// <summary>
    /// Tách danh sách MagicaCloth của 1 nhân vật thành 2 mảng độc lập: dạng Người và dạng Cáo (con của foxRoot).
    /// </summary>
    public static void SplitHumanAndFoxCloths(
        GameObject character,
        GameObject foxRoot,
        out MagicaCloth[] humanCloths,
        out MagicaCloth[] foxCloths)
    {
        if (character == null)
        {
            humanCloths = Array.Empty<MagicaCloth>();
            foxCloths = Array.Empty<MagicaCloth>();
            return;
        }

        Transform foxTransform = foxRoot != null ? foxRoot.transform : null;
        ClothBuffer.Clear();
        HumanSplitBuffer.Clear();
        FoxSplitBuffer.Clear();
        try
        {
            CollectAllCharacterCloths(character, ClothBuffer);
            for (int i = 0; i < ClothBuffer.Count; i++)
            {
                MagicaCloth cloth = ClothBuffer[i];
                if (cloth == null) continue;

                if (foxTransform != null && cloth.transform.IsChildOf(foxTransform))
                    FoxSplitBuffer.Add(cloth);
                else
                    HumanSplitBuffer.Add(cloth);
            }

            humanCloths = HumanSplitBuffer.Count > 0 ? HumanSplitBuffer.ToArray() : Array.Empty<MagicaCloth>();
            foxCloths = FoxSplitBuffer.Count > 0 ? FoxSplitBuffer.ToArray() : Array.Empty<MagicaCloth>();
        }
        finally
        {
            ClothBuffer.Clear();
            HumanSplitBuffer.Clear();
            FoxSplitBuffer.Clear();
        }
    }

    /// <summary>
    /// Nếu prefab tướng đã được bake PreBuildScriptableObject, giải nén & đăng ký dữ liệu dùng chung ĐÚNG 1 LẦN
    /// cho mỗi tướng duy nhất trước khi spawn nhiều bản sao. Bỏ qua khi preset hiện tại tắt toàn bộ Magica Cloth.
    /// </summary>
    public static void WarmupPreBuildAssets(GameObject prefab)
    {
        if (prefab == null || !MagicaManager.IsPlaying() || ShouldSkipClothBuildForCurrentPreset())
            return;

        ClothBuffer.Clear();
        WarmedPreBuildSet.Clear();
        try
        {
            prefab.GetComponentsInChildren(true, ClothBuffer);
            for (int i = 0; i < ClothBuffer.Count; i++)
            {
                MagicaCloth cloth = ClothBuffer[i];
                if (cloth == null) continue;
                PreBuildSerializeData preBuild = cloth.GetSerializeData2()?.preBuildData;
                if (preBuild == null || !preBuild.UsePreBuild() || preBuild.preBuildScriptableObject == null)
                    continue;

                if (WarmedPreBuildSet.Add(preBuild.preBuildScriptableObject))
                    preBuild.preBuildScriptableObject.Warmup();
            }
        }
        finally
        {
            ClothBuffer.Clear();
            WarmedPreBuildSet.Clear();
        }
    }

    /// <summary>
    /// Gán dữ liệu RuntimePreBuildCache (từ người chơi đầu tiên cùng tướng) cho bản sao mới Instantiate
    /// TRƯỚC khi MagicaCloth.Start() chạy, giúp người chơi thứ 2..10 không phải dựng lại Magica Cloth.
    /// </summary>
    public static int ApplySharedRuntimePreBuild(GameObject character, string championKey)
    {
        if (!RuntimePreBuildCache.HasCachedChampion(championKey))
            return 0;

        return RuntimePreBuildCache.ApplyToCharacter(character, championKey);
    }

    /// <summary>
    /// Giảm tải toàn cục cho MagicaCloth2 khi vào trận đông người (10 người = 60+ cloth):
    /// - 60Hz thay vì 90Hz mặc định (giảm ~33% CPU mô phỏng mà vẫn giữ chính xác va chạm).
    /// - Tối đa 2 lần bước mô phỏng/frame thay vì 3 để tránh vòng xoáy tụt FPS khi khung hình giảm.
    /// </summary>
    public static void ConfigureGlobalPerformance(int simulationFrequency = 60, int maxSimulationCountPerFrame = 2)
    {
        if (!MagicaManager.IsPlaying()) return;
        MagicaManager.SetSimulationFrequency(simulationFrequency);
        MagicaManager.SetMaxSimulationCountPerFrame(maxSimulationCountPerFrame);
    }

    /// <summary>Kiểm tra cloth có phải dạng MeshCloth (ghi 52k đỉnh lên GPU mỗi frame) hay không.</summary>
    public static bool IsMeshCloth(MagicaCloth cloth)
    {
        return cloth != null && cloth.SerializeData.clothType == ClothProcess.ClothType.MeshCloth;
    }

    /// <summary>
    /// Bật/tắt tạm dừng cục bộ (0 CPU / 0 WriteMesh) cho danh sách cloth đã cache của 1 thực thể:
    /// - pauseMeshCloth: tạm dừng Mesh_Cloth (52k đỉnh) khi thực thể bị khuất hoặc vượt ngân sách gần.
    /// - swapMeshClothToOriginal: khi thực thể vẫn đang hiển thị trên màn hình mà tạm dừng Mesh_Cloth,
    ///   chuyển nhẹ 0GC về originalMesh để váy/áo vẫn bám chuyển động xương bình thường thay vì đứng yên.
    /// - pauseBoneCloth: tạm dừng toàn bộ BoneCloth khi thực thể ra ngoài khung hình hoặc bị che khuất.
    /// </summary>
    public static void ApplyClothExternalPause(
        MagicaCloth[] cloths,
        bool pauseMeshCloth,
        bool swapMeshClothToOriginal,
        bool pauseBoneCloth)
    {
        if (cloths == null || cloths.Length == 0 || !MagicaManager.IsPlaying())
            return;

        for (int i = 0; i < cloths.Length; i++)
        {
            MagicaCloth cloth = cloths[i];
            if (cloth == null) continue;

            bool isMesh = IsMeshCloth(cloth);
            bool wantPause = isMesh ? pauseMeshCloth : pauseBoneCloth;

            if (!cloth.IsValid())
            {
                // Hỗ trợ nâng preset giữa trận (Smooth -> Low/Medium/High): chỉ build cloth theo nhu cầu khi được mở khóa.
                if (!wantPause
                    && cloth.isActiveAndEnabled
                    && cloth.Process.IsState(ClothProcess.State_DisableAutoBuild)
                    && !cloth.Process.IsState(ClothProcess.State_Build)
                    && !cloth.Process.IsState(ClothProcess.State_Running)
                    && !cloth.Process.Result.IsProcess())
                {
                    PreBuildSerializeData preBuild = cloth.GetSerializeData2()?.preBuildData;
                    if (preBuild != null && preBuild.UsePreBuild() && preBuild.preBuildScriptableObject != null)
                        preBuild.preBuildScriptableObject.Warmup();
                    cloth.BuildAndRun();
                }

                if (!cloth.IsValid())
                    continue;
            }

            if (isMesh)
                cloth.SetExternalPause(pauseMeshCloth, swapToOriginalMesh: swapMeshClothToOriginal);
            else
                cloth.SetExternalPause(pauseBoneCloth, swapToOriginalMesh: false);
        }
    }

    /// <summary>
    /// Áp dụng tạm dừng cloth tách biệt giữa dạng Người và dạng Cáo:
    /// - Khi đang ở dạng Cáo (foxVisualActive = true): tạm dừng 100% cloth dạng Người (không cần swap mesh vì mesh người đã ẩn),
    ///   chỉ cập nhật trạng thái cho nhóm foxCloths.
    /// - Khi đang ở dạng Người (foxVisualActive = false): cập nhật humanCloths và giữ tạm dừng foxCloths.
    /// </summary>
    public static void ApplyFormAwareClothExternalPause(
        MagicaCloth[] humanCloths,
        MagicaCloth[] foxCloths,
        bool foxVisualActive,
        bool pauseMeshCloth,
        bool swapMeshClothToOriginal,
        bool pauseBoneCloth)
    {
        if (foxVisualActive)
        {
            ApplyClothExternalPause(
                humanCloths,
                pauseMeshCloth: true,
                swapMeshClothToOriginal: false,
                pauseBoneCloth: true);
            ApplyClothExternalPause(
                foxCloths,
                pauseMeshCloth: pauseMeshCloth,
                swapMeshClothToOriginal: swapMeshClothToOriginal,
                pauseBoneCloth: pauseBoneCloth);
        }
        else
        {
            ApplyClothExternalPause(
                humanCloths,
                pauseMeshCloth: pauseMeshCloth,
                swapMeshClothToOriginal: swapMeshClothToOriginal,
                pauseBoneCloth: pauseBoneCloth);
            ApplyClothExternalPause(
                foxCloths,
                pauseMeshCloth: true,
                swapMeshClothToOriginal: false,
                pauseBoneCloth: true);
        }
    }

    /// <summary>Tạm dừng hoặc khôi phục trực tiếp một nhóm cloth (vd nhóm Human Cloths khi biến hình Cáo).</summary>
    public static void SetClothsPaused(MagicaCloth[] cloths, bool paused, bool swapMeshClothToOriginal = false)
    {
        ApplyClothExternalPause(
            cloths,
            pauseMeshCloth: paused,
            swapMeshClothToOriginal: paused && swapMeshClothToOriginal,
            pauseBoneCloth: paused);
    }

    /// <summary>
    /// Bật/tắt distance culling 50m (mặc định KeepMesh = true và CameraCulling = Keep) cho mọi MagicaCloth
    /// trong nhân vật (kể cả model đang tắt như Hsin-Fox).
    /// KeepMesh + CameraCulling.Keep đảm bảo customMesh chỉ tạo & gắn 1 lần lúc tải trận, không bao giờ
    /// swap mesh lại ở 50m/100m => triệt tiêu giật nhẹ khi thực thể đi vào bán kính 50m hoặc 100m.
    /// </summary>
    public static void ConfigureDistanceCulling(
        GameObject character,
        GameObject reference,
        float radius = ClothSimulationRadius,
        bool enableCulling = true,
        float fadeRatio = DefaultDistanceFadeRatio,
        bool keepMesh = true)
    {
        if (character == null) return;

        CollectAllCharacterCloths(character, ClothBuffer);
        float length = Mathf.Clamp(radius, 1f, MagicaCloth2.Define.System.DistanceCullingMaxLength);
        float clampedFade = Mathf.Clamp01(fadeRatio);

        for (int i = 0; i < ClothBuffer.Count; i++)
        {
            MagicaCloth cloth = ClothBuffer[i];
            if (cloth == null) continue;

            CullingSettings culling = cloth.SerializeData.cullingSettings;
            if (culling == null) continue;

            CullingSettings.CameraCullingMode desiredCamMode = CullingSettings.CameraCullingMode.Keep;

            bool changed = culling.distanceCullingLength.use != enableCulling
                           || !Mathf.Approximately(culling.distanceCullingLength.value, length)
                           || !Mathf.Approximately(culling.distanceCullingFadeRatio, clampedFade)
                           || culling.distanceCullingReferenceObject != reference
                           || culling.distanceCullingKeepMesh != keepMesh
                           || culling.cameraCullingMode != desiredCamMode;
            if (!changed) continue;

            culling.distanceCullingLength.SetValue(enableCulling, length);
            culling.distanceCullingFadeRatio = clampedFade;
            culling.distanceCullingReferenceObject = reference;
            culling.distanceCullingKeepMesh = keepMesh;
            culling.cameraCullingMode = desiredCamMode;

            // Nếu cloth chưa khởi tạo thì hàm này tự bỏ qua; thông số sẽ được đọc khi Init.
            cloth.SetParameterChange();
        }

        ClothBuffer.Clear();
    }

    /// <summary>
    /// Nạp & dựng toàn bộ Magica Cloth cho NGƯỜI CHƠI ĐẦU TIÊN của một tướng duy nhất (gồm cả dạng Người + Hsin-Fox),
    /// rồi lưu lại bản chia sẻ (RuntimePreBuildCache) cho các cloth chưa bake PreBuild để mọi người chơi khác cùng tướng
    /// dùng lại ngay mà không phải load/build lần 2.
    /// </summary>
    public static IEnumerator PrebuildFirstChampionInstanceRoutine(
        GameObject character,
        string championKey,
        float timeoutSeconds = 20f,
        Action<int, int> onProgress = null)
    {
        if (character == null)
            yield break;

        if (ShouldSkipClothBuildForCurrentPreset())
        {
            DisableAutoBuildForCharacter(character);
            onProgress?.Invoke(1, 1);
            yield break;
        }

        GameObject tempActivatedFox = ActivateFoxHiddenForInit(character, out Renderer[] foxRenderers, out bool[] foxForceOffBackup);

        // Tạm tắt distance culling trong lúc dựng lần đầu để customMesh được khởi tạo & gắn 1 lần duy nhất lúc tải.
        ConfigureDistanceCulling(character, null, ClothSimulationRadius, enableCulling: false, keepMesh: true);

        var cloths = new List<MagicaCloth>(16);
        CollectAllCharacterCloths(character, cloths);

        // Chờ 1 frame để Unity gọi Start() -> AutoBuild() trên toàn bộ MagicaCloth vừa bật.
        yield return null;

        float startTime = Time.realtimeSinceStartup;
        while (true)
        {
            CountBuildProgress(cloths, out int finished, out int total);
            onProgress?.Invoke(finished, total);

            if (total == 0 || finished >= total)
                break;

            if (Time.realtimeSinceStartup - startTime >= timeoutSeconds)
            {
                Debug.LogWarning($"[ChampionClothUtility] Hết thời gian chờ MagicaCloth dựng cho tướng '{championKey}' ({finished}/{total}).");
                break;
            }

            yield return null;
        }

        // Chờ thêm 1 frame để cloth chuyển sang State_Running và ghi xong customMesh lần đầu trong màn hình tải.
        yield return null;

        // Chỉ chụp RuntimePreBuildCache nếu còn ít nhất 1 cloth chưa có baked Editor PreBuild hợp lệ.
        if (!string.IsNullOrEmpty(championKey) && !AreAllClothsBakedPreBuild(character))
            RuntimePreBuildCache.CaptureFromBuiltCharacter(character, championKey);

        RestoreFoxAfterInit(tempActivatedFox, foxRenderers, foxForceOffBackup);
    }

    /// <summary>
    /// Gắn Magica Cloth dùng chung cho các người chơi trùng tướng (vd 9 bot cùng chọn Hsin) theo từng đợt nhỏ
    /// (time-sliced theo ngân sách ms / số nhân vật mỗi đợt) trong lúc màn hình tải còn che để tránh spike 1 frame.
    /// </summary>
    public static IEnumerator AttachSharedClothsBatchRoutine(
        IList<GameObject> characters,
        string championKey,
        float timeoutSeconds = 5f,
        float frameBudgetMs = 8f,
        int maxCharactersPerBatch = 2)
    {
        if (characters == null || characters.Count == 0)
            yield break;

        int count = characters.Count;
        if (ShouldSkipClothBuildForCurrentPreset())
        {
            for (int i = 0; i < count; i++)
                DisableAutoBuildForCharacter(characters[i]);
            yield break;
        }

        int batchLimit = Mathf.Max(1, maxCharactersPerBatch);
        float budgetSeconds = Mathf.Max(0.001f, frameBudgetMs * 0.001f);
        bool hasRuntimeCache = !string.IsNullOrEmpty(championKey) && RuntimePreBuildCache.HasCachedChampion(championKey);

        var batchFoxes = new GameObject[batchLimit];
        var batchFoxRenderers = new Renderer[batchLimit][];
        var batchFoxForceOff = new bool[batchLimit][];
        var batchCloths = new List<MagicaCloth>(batchLimit * 10);
        var perCharCloths = new List<MagicaCloth>(16);

        int cursor = 0;
        while (cursor < count)
        {
            batchCloths.Clear();
            int batchCount = 0;
            float sliceStart = Time.realtimeSinceStartup;

            while (cursor < count && batchCount < batchLimit)
            {
                if (batchCount > 0 && Time.realtimeSinceStartup - sliceStart >= budgetSeconds)
                    break;

                GameObject character = characters[cursor++];
                if (character == null)
                    continue;

                if (hasRuntimeCache)
                    RuntimePreBuildCache.ApplyToCharacter(character, championKey);

                batchFoxes[batchCount] = ActivateFoxHiddenForInit(
                    character,
                    out batchFoxRenderers[batchCount],
                    out batchFoxForceOff[batchCount]);

                ConfigureDistanceCulling(character, null, ClothSimulationRadius, enableCulling: false, keepMesh: true);

                perCharCloths.Clear();
                character.GetComponentsInChildren(true, perCharCloths);
                batchCloths.AddRange(perCharCloths);
                batchCount++;
            }

            if (batchCount == 0)
                continue;

            // Chờ 1 frame để Unity chạy Start() -> PreBuildDataConstruction() cho riêng nhóm 1-2 nhân vật này.
            yield return null;

            float waitStart = Time.realtimeSinceStartup;
            while (true)
            {
                CountBuildProgress(batchCloths, out int finished, out int total);
                if (total == 0 || finished >= total)
                    break;
                if (Time.realtimeSinceStartup - waitStart >= timeoutSeconds)
                    break;
                yield return null;
            }

            // Chờ 1 frame hoàn tất WriteMesh ban đầu của customMesh trước khi đóng Fox và chuyển đợt kế tiếp.
            yield return null;

            for (int b = 0; b < batchCount; b++)
            {
                RestoreFoxAfterInit(batchFoxes[b], batchFoxRenderers[b], batchFoxForceOff[b]);
                batchFoxes[b] = null;
                batchFoxRenderers[b] = null;
                batchFoxForceOff[b] = null;
            }
        }
    }

    /// <summary>
    /// Gắn nhanh Magica Cloth dùng chung (đã nạp từ tướng đầu tiên) cho các người chơi thứ 2..10 cùng tướng:
    /// không dựng lại cloth, chỉ gắn đồng bộ PreBuild (< 0.5ms) và gắn sẵn customMesh ngay lúc tải trận
    /// để sau này đi vào bán kính 50m không còn bị giật.
    /// </summary>
    public static IEnumerator AttachSharedClothsRoutine(
        GameObject character,
        string championKey,
        float timeoutSeconds = 5f)
    {
        if (character == null)
            yield break;

        if (ShouldSkipClothBuildForCurrentPreset())
        {
            DisableAutoBuildForCharacter(character);
            yield break;
        }

        if (!string.IsNullOrEmpty(championKey) && RuntimePreBuildCache.HasCachedChampion(championKey))
            RuntimePreBuildCache.ApplyToCharacter(character, championKey);

        GameObject tempActivatedFox = ActivateFoxHiddenForInit(character, out Renderer[] foxRenderers, out bool[] foxForceOffBackup);

        ConfigureDistanceCulling(character, null, ClothSimulationRadius, enableCulling: false, keepMesh: true);

        var cloths = new List<MagicaCloth>(16);
        CollectAllCharacterCloths(character, cloths);

        // Chờ 1 frame để Start() -> PreBuildDataConstruction() đồng bộ gắn cloth + customMesh.
        yield return null;

        float startTime = Time.realtimeSinceStartup;
        while (true)
        {
            CountBuildProgress(cloths, out int finished, out int total);
            if (total == 0 || finished >= total)
                break;
            if (Time.realtimeSinceStartup - startTime >= timeoutSeconds)
                break;
            yield return null;
        }

        // Chờ 1 frame hoàn tất WriteMesh ban đầu của customMesh trước khi đóng Fox và bật culling 50m.
        yield return null;

        RestoreFoxAfterInit(tempActivatedFox, foxRenderers, foxForceOffBackup);
    }

    /// <summary>Giữ tương thích ngược: dựng cloth cho 1 nhân vật đơn lẻ.</summary>
    public static IEnumerator PrebuildCharacterClothsRoutine(
        GameObject character,
        float timeoutSeconds = 20f,
        Action<int, int> onProgress = null)
    {
        return PrebuildFirstChampionInstanceRoutine(character, null, timeoutSeconds, onProgress);
    }

    private static GameObject ActivateFoxHiddenForInit(GameObject character, out Renderer[] foxRenderers, out bool[] foxForceOffBackup)
    {
        foxRenderers = null;
        foxForceOffBackup = null;

        HsinMovement hsin = character.GetComponent<HsinMovement>();
        if (hsin == null || hsin.foxModelInstance == null || hsin.foxModelInstance.activeSelf)
            return null;

        GameObject fox = hsin.foxModelInstance;
        foxRenderers = fox.GetComponentsInChildren<Renderer>(true);
        foxForceOffBackup = new bool[foxRenderers.Length];
        for (int i = 0; i < foxRenderers.Length; i++)
        {
            if (foxRenderers[i] == null) continue;
            foxForceOffBackup[i] = foxRenderers[i].forceRenderingOff;
            foxRenderers[i].forceRenderingOff = true;
        }
        fox.SetActive(true);
        return fox;
    }

    private static void RestoreFoxAfterInit(GameObject fox, Renderer[] foxRenderers, bool[] foxForceOffBackup)
    {
        if (fox == null) return;

        fox.SetActive(false);
        if (foxRenderers != null && foxForceOffBackup != null)
        {
            for (int i = 0; i < foxRenderers.Length; i++)
            {
                if (foxRenderers[i] != null)
                    foxRenderers[i].forceRenderingOff = foxForceOffBackup[i];
            }
        }
    }

    /// <summary>
    /// Cloth đã dựng xong (thành công hoặc lỗi) hay chưa. Cloth bị tắt thì coi như không cần chờ.
    /// </summary>
    public static bool IsBuildFinished(MagicaCloth cloth)
    {
        if (cloth == null || !cloth.isActiveAndEnabled) return true;

        ResultCode result = cloth.Process.Result;
        return !result.IsNone() && !result.IsProcess();
    }

    /// <summary>Đếm số cloth đã dựng xong / tổng số cloth đang bật.</summary>
    public static void CountBuildProgress(IList<MagicaCloth> cloths, out int finished, out int total)
    {
        finished = 0;
        total = 0;
        if (cloths == null) return;

        for (int i = 0; i < cloths.Count; i++)
        {
            MagicaCloth cloth = cloths[i];
            if (cloth == null || !cloth.isActiveAndEnabled) continue;
            total++;
            if (IsBuildFinished(cloth)) finished++;
        }
    }
}
