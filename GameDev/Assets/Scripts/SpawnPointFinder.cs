using System.Collections.Generic;
using Game.Entity.Player;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Tìm vị trí spawn hợp lệ trên bản đồ World:
/// - Chọn một cờ (Banner) ngẫu nhiên và lấy vị trí nằm cách đúng 100m (theo mặt phẳng XZ) quanh cờ đó.
/// - Không spawn vào địa hình / vách dốc / trong vật cản hoặc khe bị kẹt (kiểm tra Capsule + headroom + thoát ngang + ổn định nền).
/// - Không spawn ở dưới nước (kiểm tra HDRP WaterSurface & Suimono + khoảng đệm sóng).
/// - Giữ khoảng cách an toàn tối thiểu với các nhân vật đã/đang đứng gần đó.
/// </summary>
public static class SpawnPointFinder
{
    public const float DefaultBannerSpawnRadius = 100f;
    public const float DefaultWaterClearance = 1.5f;
    public const float DefaultMinPlayerSpacing = 4.0f;
    public const float DefaultDropHeadroom = 8.0f;
    public const float MinWalkableNormalY = 0.65f; // ~49.5 độ, khớp slopeLimit = 50°

    private static readonly RaycastHit[] GroundRayHits = new RaycastHit[32];
    private static readonly Collider[] ClearanceOverlaps = new Collider[24];
    private static readonly RaycastHit[] CheckRayHits = new RaycastHit[12];
    private static readonly Vector3[] CardinalDirections =
    {
        Vector3.forward,
        Vector3.back,
        Vector3.left,
        Vector3.right
    };

    public static List<Vector3> CollectBannerPositions()
    {
        var result = new List<Vector3>(8);

        IReadOnlyList<BannerCapturePoint> activeBanners = BannerCapturePoint.AllActiveBanners;
        for (int i = 0; i < activeBanners.Count; i++)
        {
            if (activeBanners[i] != null)
                result.Add(activeBanners[i].transform.position);
        }

        if (result.Count == 0 && MatchManager.Instance != null && MatchManager.Instance.bannerSpawnPositions != null)
        {
            Vector3[] fallback = MatchManager.Instance.bannerSpawnPositions;
            for (int i = 0; i < fallback.Length; i++)
                result.Add(MatchManager.TruncateToIntPosition(fallback[i]));
        }

        return result;
    }

    /// <summary>
    /// Tìm điểm spawn hợp lệ cách đúng targetRadius (mặc định 100m) một cờ ngẫu nhiên.
    /// </summary>
    public static bool TryFindRandomSpawnAroundBanner(
        IList<Vector3> bannerPositions,
        IList<Vector3> usedPositions,
        out Vector3 spawnPoint,
        out int chosenBannerIndex,
        WaterSurface waterSurface = null,
        Suimono.Core.SuimonoModule suimono = null,
        float targetRadius = DefaultBannerSpawnRadius,
        float minPlayerSpacing = DefaultMinPlayerSpacing,
        System.Random deterministicRng = null)
    {
        spawnPoint = Vector3.zero;
        chosenBannerIndex = -1;

        if (bannerPositions == null || bannerPositions.Count == 0)
            return false;

        if (waterSurface == null)
            waterSurface = Object.FindAnyObjectByType<WaterSurface>();
        if (waterSurface == null && suimono == null)
            suimono = Object.FindAnyObjectByType<Suimono.Core.SuimonoModule>();

        Terrain activeTerrain = Terrain.activeTerrain;

        // Xáo trộn thứ tự các cờ để chọn 1 cờ hoàn toàn ngẫu nhiên
        var bannerOrder = new List<int>(bannerPositions.Count);
        for (int i = 0; i < bannerPositions.Count; i++)
            bannerOrder.Add(i);
        Shuffle(bannerOrder, deterministicRng);

        // Vòng 1: Đúng bán kính 100m quanh cờ ngẫu nhiên (72 góc quanh vòng tròn)
        if (TrySampleRingForBanners(bannerPositions, bannerOrder, targetRadius, 72, usedPositions, minPlayerSpacing, waterSurface, suimono, activeTerrain, deterministicRng, out spawnPoint, out chosenBannerIndex))
            return true;

        // Vòng 2 (nới nhẹ spacing nếu đông 10 người cùng spawn gần 1 khu): vẫn giữ đúng 100m
        if (minPlayerSpacing > 2.0f && TrySampleRingForBanners(bannerPositions, bannerOrder, targetRadius, 120, usedPositions, 2.0f, waterSurface, suimono, activeTerrain, deterministicRng, out spawnPoint, out chosenBannerIndex))
            return true;

        // Vòng 3 (dự phòng cực đoan nếu địa hình bản đồ tùy chỉnh toàn nước đúng ở r = 100m): thử độ lệch nhỏ quanh 100m
        float[] fallbackRadii = { targetRadius - 3f, targetRadius + 3f, targetRadius - 8f, targetRadius + 8f, targetRadius - 15f, targetRadius + 15f };
        for (int r = 0; r < fallbackRadii.Length; r++)
        {
            float rad = Mathf.Max(10f, fallbackRadii[r]);
            if (TrySampleRingForBanners(bannerPositions, bannerOrder, rad, 72, usedPositions, 2.0f, waterSurface, suimono, activeTerrain, deterministicRng, out spawnPoint, out chosenBannerIndex))
                return true;
        }

        return false;
    }

    private static bool TrySampleRingForBanners(
        IList<Vector3> bannerPositions,
        List<int> bannerOrder,
        float radius,
        int angleSamples,
        IList<Vector3> usedPositions,
        float minSpacing,
        WaterSurface waterSurface,
        Suimono.Core.SuimonoModule suimono,
        Terrain activeTerrain,
        System.Random rng,
        out Vector3 spawnPoint,
        out int chosenBannerIndex)
    {
        spawnPoint = Vector3.zero;
        chosenBannerIndex = -1;

        var angleIndices = new List<int>(angleSamples);
        for (int i = 0; i < angleSamples; i++)
            angleIndices.Add(i);

        for (int b = 0; b < bannerOrder.Count; b++)
        {
            int bannerIdx = bannerOrder[b];
            Vector3 bannerPos = bannerPositions[bannerIdx];

            float baseAngleDeg = NextFloat01(rng) * 360f;
            Shuffle(angleIndices, rng);

            for (int a = 0; a < angleIndices.Count; a++)
            {
                float angleDeg = baseAngleDeg + (360f * angleIndices[a] / angleSamples);
                float rad = angleDeg * Mathf.Deg2Rad;
                Vector3 candidateXZ = new Vector3(
                    bannerPos.x + Mathf.Cos(rad) * radius,
                    bannerPos.y,
                    bannerPos.z + Mathf.Sin(rad) * radius);

                if (ValidateCandidateXZ(candidateXZ, usedPositions, minSpacing, waterSurface, suimono, activeTerrain, out Vector3 groundPoint))
                {
                    spawnPoint = groundPoint;
                    chosenBannerIndex = bannerIdx;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Kiểm tra toàn diện một tọa độ XZ ứng viên:
    /// 1. Nằm trong biên Terrain (nếu có Terrain).
    /// 2. Tìm mặt đất cao nhất hợp lệ (không nằm dưới mặt đất/trong vật thể, không quá dốc).
    /// 3. Cao hơn mặt nước an toàn (không dưới nước).
    /// 4. Không chạm vật cản/vách đá bằng Capsule, đủ khoảng trống rơi từ trên xuống, có ít nhất 3/4 hướng ngang thoát được (không bị kẹt), nền xung quanh ổn định.
    /// 5. Cách đều các điểm spawn/player khác.
    /// </summary>
    public static bool ValidateCandidateXZ(
        Vector3 candidateXZ,
        IList<Vector3> usedPositions,
        float minPlayerSpacing,
        WaterSurface waterSurface,
        Suimono.Core.SuimonoModule suimono,
        Terrain activeTerrain,
        out Vector3 validGroundPos)
    {
        validGroundPos = Vector3.zero;

        if (!IsWithinTerrainBounds(candidateXZ, activeTerrain, margin: 4f))
            return false;

        if (!TryFindHighestWalkableGround(candidateXZ, activeTerrain, out Vector3 groundPos, out RaycastHit groundHit))
            return false;

        if (!IsAboveWater(groundPos, waterSurface, suimono, DefaultWaterClearance))
            return false;

        if (!IsSpotClearAndUnstuck(groundPos, groundHit.collider))
            return false;

        if (!IsFarFromUsed(groundPos, usedPositions, minPlayerSpacing))
            return false;

        validGroundPos = groundPos;
        return true;
    }

    public static bool IsWithinTerrainBounds(Vector3 pos, Terrain terrain, float margin = 4f)
    {
        if (terrain == null || terrain.terrainData == null)
            return true;

        Vector3 origin = terrain.transform.position;
        Vector3 size = terrain.terrainData.size;
        return pos.x >= origin.x + margin
            && pos.x <= origin.x + size.x - margin
            && pos.z >= origin.z + margin
            && pos.z <= origin.z + size.z - margin;
    }

    public static bool TryFindHighestWalkableGround(Vector3 originXZ, Terrain activeTerrain, out Vector3 groundPoint, out RaycastHit bestHit)
    {
        groundPoint = originXZ;
        bestHit = default;

        Vector3 rayOrigin = new Vector3(originXZ.x, Mathf.Max(350f, originXZ.y + 180f), originXZ.z);
        int hitCount = Physics.RaycastNonAlloc(rayOrigin, Vector3.down, GroundRayHits, 650f, ~0, QueryTriggerInteraction.Ignore);
        if (hitCount <= 0)
            return false;

        bool foundHighest = false;
        float highestY = float.NegativeInfinity;
        RaycastHit highestHit = default;

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = GroundRayHits[i];
            if (hit.collider == null) continue;
            if (IsWaterCollider(hit.collider)) continue;
            if (hit.collider.GetComponentInParent<PlayerEntity>() != null) continue;
            if (hit.collider.GetComponentInParent<BannerCapturePoint>() != null) continue;

            if (!foundHighest || hit.point.y > highestY)
            {
                foundHighest = true;
                highestY = hit.point.y;
                highestHit = hit;
            }
        }

        if (!foundHighest)
            return false;

        // Mặt cao nhất quá dốc (vách đá/tường/mái dốc) -> từ chối
        if (highestHit.normal.y < MinWalkableNormalY)
            return false;

        // Không spawn lên nóc vật cản/tảng đá/cây/mái nhà nằm phía trên địa hình
        if (!(highestHit.collider is TerrainCollider))
        {
            if (activeTerrain != null)
            {
                float terrainY = activeTerrain.SampleHeight(highestHit.point) + activeTerrain.transform.position.y;
                if (highestHit.point.y > terrainY + 1.0f)
                    return false;
            }

            Bounds b = highestHit.collider.bounds;
            if (b.size.x < 1.8f || b.size.z < 1.8f)
                return false;
            if (b.size.y > 2.5f && (b.size.x < 10f || b.size.z < 10f))
                return false;
        }

        bestHit = highestHit;
        groundPoint = highestHit.point + Vector3.up * 0.08f;
        return true;
    }

    public static bool IsAboveWater(Vector3 groundPoint, WaterSurface waterSurface, Suimono.Core.SuimonoModule suimono, float clearance = DefaultWaterClearance)
    {
        if (!TryGetWaterHeight(groundPoint, waterSurface, suimono, out float surfaceY))
            return true;

        return groundPoint.y > surfaceY + clearance;
    }

    public static bool TryGetWaterHeight(Vector3 pos, WaterSurface waterSurface, Suimono.Core.SuimonoModule suimono, out float surfaceY)
    {
        surfaceY = 0f;

        if (waterSurface != null && waterSurface.isActiveAndEnabled)
        {
            float baseWaterY = waterSurface.transform.position.y;
            if (pos.y > baseWaterY + 8f)
            {
                surfaceY = baseWaterY;
                return true;
            }

            var parameters = new WaterSearchParameters
            {
                startPositionWS = pos,
                targetPositionWS = pos,
                error = 0.01f,
                maxIterations = 8,
                includeDeformation = false,
                excludeSimulation = false
            };

            if (waterSurface.ProjectPointOnWaterSurface(parameters, out WaterSearchResult result))
            {
                surfaceY = result.projectedPositionWS.y;
                return true;
            }

            surfaceY = baseWaterY;
            return true;
        }

        if (suimono != null)
        {
            float[] h = suimono.SuimonoGetHeightAll(pos);
            if (h != null && h.Length >= 5 && h[4] >= 0.5f)
            {
                surfaceY = h[0];
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Đảm bảo nhân vật không bị đâm xuyên vào vật cản/địa hình và có lối thoát ngang (không kẹt khe/hố).
    /// </summary>
    public static bool IsSpotClearAndUnstuck(Vector3 groundPos, Collider groundCollider)
    {
        // 1. Kiểm tra thể tích thân nhân vật (Capsule bán kính 0.45m, cao 0.5m..1.85m trên mặt đất)
        Vector3 capsuleBottom = groundPos + Vector3.up * 0.55f;
        Vector3 capsuleTop = groundPos + Vector3.up * 1.85f;
        int overlapCount = Physics.OverlapCapsuleNonAlloc(capsuleBottom, capsuleTop, 0.45f, ClearanceOverlaps, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < overlapCount; i++)
        {
            Collider col = ClearanceOverlaps[i];
            if (col == null) continue;
            if (col == groundCollider && col is TerrainCollider) continue;
            if (IsWaterCollider(col)) continue;
            // Bất kỳ collider rắn nào lồng vào thân người chơi (đá, tường, thân cây, tàn tích...) -> loại
            return false;
        }

        // 2. Kiểm tra khoảng thoáng phía trên cho pha nhảy từ trên rơi xuống (không rơi xuyên mái/vách nhô ra)
        Vector3 headroomStart = groundPos + Vector3.up * 1.2f;
        int upHits = Physics.SphereCastNonAlloc(headroomStart, 0.35f, Vector3.up, CheckRayHits, DefaultDropHeadroom, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < upHits; i++)
        {
            Collider col = CheckRayHits[i].collider;
            if (col == null || IsWaterCollider(col)) continue;
            if (col.GetComponentInParent<PlayerEntity>() != null) continue;
            return false;
        }

        // 3. Kiểm tra ít nhất 3/4 hướng ngang thông thoáng 1.5m (không bị kẹt trong khe đá/góc tường)
        int openDirections = 0;
        Vector3 waistOrigin = groundPos + Vector3.up * 0.9f;
        for (int d = 0; d < CardinalDirections.Length; d++)
        {
            int hits = Physics.RaycastNonAlloc(waistOrigin, CardinalDirections[d], CheckRayHits, 1.5f, ~0, QueryTriggerInteraction.Ignore);
            bool blocked = false;
            for (int h = 0; h < hits; h++)
            {
                Collider col = CheckRayHits[h].collider;
                if (col == null || IsWaterCollider(col)) continue;
                if (col.GetComponentInParent<PlayerEntity>() != null) continue;
                blocked = true;
                break;
            }
            if (!blocked)
                openDirections++;
        }
        if (openDirections < 3)
            return false;

        // 4. Kiểm tra nền xung quanh bán kính 1.0m không chênh lệch đột ngột (tránh mũi nhọn hoặc mép vực)
        for (int d = 0; d < CardinalDirections.Length; d++)
        {
            Vector3 probeXZ = groundPos + CardinalDirections[d] * 1.0f;
            Vector3 probeOrigin = new Vector3(probeXZ.x, groundPos.y + 3.0f, probeXZ.z);
            int hits = Physics.RaycastNonAlloc(probeOrigin, Vector3.down, CheckRayHits, 7.0f, ~0, QueryTriggerInteraction.Ignore);
            bool foundSupport = false;
            float closestDelta = float.PositiveInfinity;
            for (int h = 0; h < hits; h++)
            {
                RaycastHit rh = CheckRayHits[h];
                if (rh.collider == null || IsWaterCollider(rh.collider)) continue;
                if (rh.collider.GetComponentInParent<PlayerEntity>() != null) continue;
                float delta = Mathf.Abs(rh.point.y - groundPos.y);
                if (delta < closestDelta)
                {
                    closestDelta = delta;
                    foundSupport = rh.normal.y >= 0.50f;
                }
            }
            if (!foundSupport || closestDelta > 1.5f)
                return false;
        }

        return true;
    }

    public static bool IsFarFromUsed(Vector3 p, IList<Vector3> used, float minSpacing)
    {
        if (used == null || used.Count == 0 || minSpacing <= 0f)
            return true;

        float minSqr = minSpacing * minSpacing;
        for (int i = 0; i < used.Count; i++)
        {
            Vector3 d = p - used[i];
            d.y = 0f;
            if (d.sqrMagnitude < minSqr)
                return false;
        }
        return true;
    }

    private static bool IsWaterCollider(Collider col)
    {
        if (col == null) return false;
        if (col.gameObject.layer == 4) return true; // Built-in Water layer
        if (col.GetComponentInParent<WaterSurface>() != null) return true;
        string layerName = LayerMask.LayerToName(col.gameObject.layer);
        return !string.IsNullOrEmpty(layerName) && layerName.StartsWith("Suimono", System.StringComparison.OrdinalIgnoreCase);
    }

    private static float NextFloat01(System.Random rng)
    {
        return rng != null ? (float)rng.NextDouble() : Random.value;
    }

    private static void Shuffle<T>(List<T> list, System.Random rng)
    {
        for (int i = 0; i < list.Count; i++)
        {
            int r = rng != null ? rng.Next(i, list.Count) : Random.Range(i, list.Count);
            (list[i], list[r]) = (list[r], list[i]);
        }
    }
}
