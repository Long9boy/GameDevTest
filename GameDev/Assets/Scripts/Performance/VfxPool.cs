using System;
using System.Collections;
using System.Collections.Generic;
using Game.Entity.Player;
using UnityEngine;

/// <summary>
/// Pool VFX dùng chung cho toàn trận.
/// - Mọi VFX được tạo sẵn (prewarm) và được camera vẽ thử theo từng nhóm nhỏ ngay trong màn hình tải trận,
///   nên lần phát đầu tiên trong game không còn bị mất hiệu ứng (shader chưa biên dịch) hay bị giật (Instantiate).
/// - Khi phát VFX: lấy instance có sẵn trong pool thay vì Instantiate; hết thời gian thì trả về pool thay vì Destroy.
/// - Ngoài PlayMode (EditMode test) tự rơi về Instantiate/Destroy như cũ.
/// </summary>
[DisallowMultipleComponent]
public sealed class VfxPool : MonoBehaviour
{
    private const int MaxPooledPerPrefab = 24;
    private const int MaxPrewarmPerPrefab = 12;
    private const int WarmupBatchSize = 8;
    private const float InstantiateFrameBudgetSeconds = 0.025f;
    private const float RemoteVfxMaxDistance = 55f;
    private const float RemoteVfxBehindCameraMinDistance = 10f;

    private static VfxPool instance;
    private static readonly List<PooledVfx> ReleaseChildrenBuffer = new List<PooledVfx>(8);
    private static readonly List<IVfxPrewarmProvider> PrewarmProviderBuffer = new List<IVfxPrewarmProvider>(8);

    private readonly Dictionary<GameObject, Stack<PooledVfx>> freeInstances = new Dictionary<GameObject, Stack<PooledVfx>>();
    private readonly Dictionary<GameObject, int> activeCounts = new Dictionary<GameObject, int>();
    private readonly List<PooledVfx> pendingReleases = new List<PooledVfx>();
    private Transform poolRoot;
    private Transform inactiveSpawnRoot;
    private Camera cachedMainCamera;

    /// <summary>Pool của scene hiện tại (tự tạo khi cần, bị hủy cùng scene).</summary>
    public static VfxPool Instance
    {
        get
        {
            if (instance == null && Application.isPlaying)
            {
                var go = new GameObject("[VfxPool]");
                instance = go.AddComponent<VfxPool>();
            }
            return instance;
        }
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        EnsureRoots();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    private void EnsureRoots()
    {
        if (poolRoot == null)
            poolRoot = transform;

        if (inactiveSpawnRoot == null)
        {
            // Instantiate dưới một parent đang tắt => Awake/OnEnable/PlayOnAwake của VFX không chạy lúc tạo.
            var holder = new GameObject("InactiveSpawnHolder");
            holder.SetActive(false);
            holder.transform.SetParent(poolRoot, false);
            inactiveSpawnRoot = holder.transform;
        }
    }

    // ═════════════════════════ API phát / thu hồi VFX ═════════════════════════

    /// <summary>Thay cho Instantiate(prefab, position, rotation).</summary>
    public static GameObject Spawn(GameObject prefab, Vector3 position, Quaternion rotation)
    {
        if (prefab == null) return null;
        if (!Application.isPlaying) return Instantiate(prefab, position, rotation);
        return Instance.SpawnInternal(prefab, null, true, position, rotation, allowLights: true);
    }

    /// <summary>
    /// Phát VFX có xét quyền sở hữu (local player luôn phát 100% đủ đèn; bot tự lọc khoảng cách/góc nhìn,
    /// giới hạn số VFX đồng thời để tránh Instantiate runtime & tràn overdraw HDRP khi 9 bot giao tranh cùng lúc).
    /// </summary>
    public static GameObject SpawnForEntity(
        GameObject prefab,
        Vector3 position,
        Quaternion rotation,
        PlayerEntity owner,
        int maxConcurrentRemote = 6,
        bool allowLightsForRemote = false)
    {
        if (prefab == null) return null;
        if (!Application.isPlaying) return Instantiate(prefab, position, rotation);

        bool isLocal = owner == null || owner.IsLocalPlayer;
        if (!isLocal && !Instance.CanSpawnRemoteVfx(prefab, position, maxConcurrentRemote))
            return null;

        return Instance.SpawnInternal(prefab, null, true, position, rotation, allowLights: isLocal || allowLightsForRemote);
    }

    /// <summary>Thay cho Instantiate(prefab, parent, false).</summary>
    public static GameObject SpawnAttached(GameObject prefab, Transform parent)
    {
        if (prefab == null) return null;
        if (!Application.isPlaying) return Instantiate(prefab, parent, false);
        if (parent == null) return Spawn(prefab, prefab.transform.position, prefab.transform.rotation);
        return Instance.SpawnInternal(prefab, parent, false, Vector3.zero, Quaternion.identity, allowLights: true);
    }

    /// <summary>Phát VFX bám theo parent có áp ngân sách & lọc khoảng cách/đèn cho bot.</summary>
    public static GameObject SpawnAttachedForEntity(
        GameObject prefab,
        Transform parent,
        PlayerEntity owner,
        int maxConcurrentRemote = 8,
        bool allowLightsForRemote = false)
    {
        if (prefab == null) return null;
        if (!Application.isPlaying) return Instantiate(prefab, parent, false);
        if (parent == null)
            return SpawnForEntity(prefab, prefab.transform.position, prefab.transform.rotation, owner, maxConcurrentRemote, allowLightsForRemote);

        bool isLocal = owner == null || owner.IsLocalPlayer;
        if (!isLocal && !Instance.CanSpawnRemoteVfx(prefab, parent.position, maxConcurrentRemote))
            return null;

        return Instance.SpawnInternal(prefab, parent, false, Vector3.zero, Quaternion.identity, allowLights: isLocal || allowLightsForRemote);
    }

    /// <summary>Tắt các AudioSource gắn trên VFX không khớp clip cho phép (0 GC khi VFX thuộc pool).</summary>
    public static void MuteNonMatchingAudio(GameObject fx, AudioClip allowedClip)
    {
        if (fx == null) return;
        PooledVfx pooled = fx.GetComponent<PooledVfx>();
        if (pooled != null)
        {
            pooled.MuteNonMatchingAudio(allowedClip);
            return;
        }

        foreach (AudioSource vfxAudio in fx.GetComponentsInChildren<AudioSource>(true))
        {
            if (vfxAudio != null && vfxAudio.clip != allowedClip)
            {
                vfxAudio.Stop();
                vfxAudio.mute = true;
            }
        }
    }

    /// <summary>Số instance đang hoạt động của một prefab VFX trong pool.</summary>
    public static int GetActiveCount(GameObject prefab)
    {
        if (prefab == null || instance == null) return 0;
        return instance.activeCounts.TryGetValue(prefab, out int count) ? count : 0;
    }

    private bool CanSpawnRemoteVfx(GameObject prefab, Vector3 worldPos, int maxConcurrentRemote)
    {
        int cap = Mathf.Max(1, maxConcurrentRemote);
        if (activeCounts.TryGetValue(prefab, out int activeCount) && activeCount >= cap)
            return false;

        Camera cam = ResolveMainCamera();
        if (cam != null)
        {
            Vector3 toPos = worldPos - cam.transform.position;
            float sqrDist = toPos.sqrMagnitude;
            if (sqrDist > RemoteVfxMaxDistance * RemoteVfxMaxDistance)
                return false;

            if (sqrDist > RemoteVfxBehindCameraMinDistance * RemoteVfxBehindCameraMinDistance)
            {
                if (Vector3.Dot(cam.transform.forward, toPos) < -0.15f * Mathf.Sqrt(sqrDist))
                    return false;
            }
        }

        return true;
    }

    private Camera ResolveMainCamera()
    {
        if (cachedMainCamera != null && cachedMainCamera.isActiveAndEnabled)
            return cachedMainCamera;

        cachedMainCamera = Camera.main;
        return cachedMainCamera;
    }

    /// <summary>Cấu hình VFX phát 1 lần không lặp (tận dụng cache của PooledVfx để không cấp phát mảng).</summary>
    public static float PrepareOneShot(GameObject fx)
    {
        if (fx == null) return 1f;
        PooledVfx pooled = fx.GetComponent<PooledVfx>();
        if (pooled != null) return pooled.PrepareOneShot();

        float longest = 0f;
        foreach (ParticleSystem ps in fx.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            main.loop = false;
            float speed = Mathf.Max(0.01f, main.simulationSpeed);
            float total = (PooledVfx.MaxOf(main.startDelay) + main.duration + PooledVfx.MaxOf(main.startLifetime)) / speed;
            if (total > longest) longest = total;
        }
        return Mathf.Clamp(longest + 0.25f, 1f, 10f);
    }

    /// <summary>Cấu hình VFX lặp liên tục (tận dụng cache của PooledVfx để không cấp phát mảng).</summary>
    public static void ConfigureLooping(GameObject fx)
    {
        if (fx == null) return;
        PooledVfx pooled = fx.GetComponent<PooledVfx>();
        if (pooled != null)
        {
            pooled.ConfigureLooping();
            return;
        }

        foreach (ParticleSystem ps in fx.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            main.loop = true;
        }
        foreach (TrailRenderer tr in fx.GetComponentsInChildren<TrailRenderer>(true))
        {
            tr.emitting = true;
            tr.Clear();
        }
        foreach (AudioSource audio in fx.GetComponentsInChildren<AudioSource>(true))
        {
            audio.loop = true;
        }
    }

    /// <summary>
    /// Thay cho Destroy(fx, delay): trả VFX về pool sau delay giây.
    /// Object không thuộc pool thì Destroy như cũ. Ngoài PlayMode không làm gì (giống code cũ).
    /// </summary>
    public static void Release(GameObject fx, float delay = 0f)
    {
        if (fx == null || !Application.isPlaying) return;

        PooledVfx item = fx.GetComponent<PooledVfx>();
        if (item == null || instance == null || item.sourcePrefab == null)
        {
            Destroy(fx, Mathf.Max(0f, delay));
            return;
        }

        if (delay <= 0f)
        {
            instance.ReturnToPool(item);
            return;
        }

        item.releaseTime = Time.time + delay;
        if (!item.pendingRelease)
        {
            item.pendingRelease = true;
            instance.pendingReleases.Add(item);
        }
    }

    /// <summary>
    /// Trả ngay mọi VFX của pool đang gắn bên dưới root (gọi trước khi Destroy một projectile mang VFX),
    /// để VFX không bị hủy theo cha.
    /// </summary>
    public static void ReleaseChildren(Transform root)
    {
        if (root == null || instance == null || !Application.isPlaying) return;

        ReleaseChildrenBuffer.Clear();
        try
        {
            root.GetComponentsInChildren(true, ReleaseChildrenBuffer);
            for (int i = 0; i < ReleaseChildrenBuffer.Count; i++)
                instance.ReturnToPool(ReleaseChildrenBuffer[i]);
        }
        finally
        {
            ReleaseChildrenBuffer.Clear();
        }
    }

    private GameObject SpawnInternal(GameObject prefab, Transform parent, bool worldSpace, Vector3 position, Quaternion rotation, bool allowLights)
    {
        PooledVfx item = Acquire(prefab);
        Transform t = item.transform;
        Transform prefabTransform = prefab.transform;

        if (worldSpace)
        {
            t.SetParent(null, false);
            t.SetPositionAndRotation(position, rotation);
            t.localScale = prefabTransform.localScale;
        }
        else
        {
            t.SetParent(parent, false);
            t.localPosition = prefabTransform.localPosition;
            t.localRotation = prefabTransform.localRotation;
            t.localScale = prefabTransform.localScale;
        }

        item.SetLightsEnabled(allowLights);
        item.gameObject.SetActive(true);
        item.RestartPlayback();
        return item.gameObject;
    }

    private PooledVfx Acquire(GameObject prefab)
    {
        PooledVfx acquired = null;
        if (freeInstances.TryGetValue(prefab, out Stack<PooledVfx> stack))
        {
            while (stack.Count > 0)
            {
                PooledVfx pooled = stack.Pop();
                if (pooled == null) continue;
                pooled.inPool = false;
                acquired = pooled;
                break;
            }
        }

        if (acquired == null)
        {
            acquired = CreateInstance(prefab);
            acquired.inPool = false;
        }

        activeCounts.TryGetValue(prefab, out int count);
        activeCounts[prefab] = count + 1;
        return acquired;
    }

    private PooledVfx CreateInstance(GameObject prefab)
    {
        EnsureRoots();

        GameObject go = Instantiate(prefab, inactiveSpawnRoot, false);
        go.name = prefab.name;
        go.SetActive(false);
        go.transform.SetParent(poolRoot, false);

        PooledVfx item = go.GetComponent<PooledVfx>();
        if (item == null) item = go.AddComponent<PooledVfx>();
        item.sourcePrefab = prefab;
        item.Cache();
        return item;
    }

    private void ReturnToPool(PooledVfx item)
    {
        if (item == null || item.inPool) return;

        item.pendingRelease = false;
        item.StopAndClear();

        GameObject go = item.gameObject;
        go.SetActive(false);
        go.transform.SetParent(poolRoot, false);

        if (item.sourcePrefab == null)
        {
            Destroy(go);
            return;
        }

        if (activeCounts.TryGetValue(item.sourcePrefab, out int activeCount) && activeCount > 0)
            activeCounts[item.sourcePrefab] = activeCount - 1;

        if (!freeInstances.TryGetValue(item.sourcePrefab, out Stack<PooledVfx> stack))
        {
            stack = new Stack<PooledVfx>();
            freeInstances[item.sourcePrefab] = stack;
        }

        if (stack.Count >= MaxPooledPerPrefab)
        {
            Destroy(go);
            return;
        }

        item.inPool = true;
        stack.Push(item);
    }

    private void Update()
    {
        if (pendingReleases.Count == 0) return;

        float now = Time.time;
        for (int i = pendingReleases.Count - 1; i >= 0; i--)
        {
            PooledVfx item = pendingReleases[i];
            if (item == null || !item.pendingRelease || item.inPool)
            {
                pendingReleases.RemoveAt(i);
                continue;
            }

            if (now < item.releaseTime) continue;

            pendingReleases.RemoveAt(i);
            ReturnToPool(item);
        }
    }

    // ═════════════════════════ Prewarm (màn hình tải trận) ═════════════════════════

    /// <summary>
    /// Gom danh sách VFX cần prewarm từ mọi <see cref="IVfxPrewarmProvider"/> trên các nhân vật đã spawn.
    /// Tự gộp trùng lặp nếu nhiều phần tử trỏ cùng một prefab/object, giữ nguyên công thức số lượng tối đa 2 người dùng chung.
    /// </summary>
    public static List<KeyValuePair<GameObject, int>> BuildPrewarmRequests(IEnumerable<GameObject> characters, IEnumerable<GameObject> extraPrefabs = null)
    {
        if (characters == null)
            return BuildPrewarmRequestsByArchetype(null, extraPrefabs);

        var archetypeCounts = new Dictionary<GameObject, int>();
        var archetypeOrder = new List<GameObject>();
        foreach (GameObject character in characters)
        {
            if (character == null) continue;
            if (!archetypeCounts.TryGetValue(character, out int count))
            {
                archetypeOrder.Add(character);
                archetypeCounts[character] = 1;
            }
            else
            {
                archetypeCounts[character] = count + 1;
            }
        }

        var pairs = new List<KeyValuePair<GameObject, int>>(archetypeOrder.Count);
        for (int i = 0; i < archetypeOrder.Count; i++)
        {
            GameObject rep = archetypeOrder[i];
            pairs.Add(new KeyValuePair<GameObject, int>(rep, archetypeCounts[rep]));
        }
        return BuildPrewarmRequestsByArchetype(pairs, extraPrefabs);
    }

    /// <summary>
    /// Gom danh sách VFX cần prewarm theo từng tướng duy nhất (mỗi đại diện tướng + tổng số người chơi chọn tướng đó),
    /// tránh quét GetComponentsInChildren lặp lại trên 10 bản sao cùng một prefab tướng.
    /// </summary>
    public static List<KeyValuePair<GameObject, int>> BuildPrewarmRequestsByArchetype(
        IEnumerable<KeyValuePair<GameObject, int>> archetypeCounts,
        IEnumerable<GameObject> extraPrefabs = null)
    {
        var maxPerCharacter = new Dictionary<GameObject, int>();
        var userCount = new Dictionary<GameObject, int>();
        var order = new List<GameObject>();
        var buffer = new List<GameObject>();
        var local = new Dictionary<GameObject, int>();

        if (archetypeCounts != null)
        {
            try
            {
                foreach (KeyValuePair<GameObject, int> entry in archetypeCounts)
                {
                    GameObject character = entry.Key;
                    int usersOfArchetype = Mathf.Max(1, entry.Value);
                    if (character == null) continue;

                    local.Clear();
                    PrewarmProviderBuffer.Clear();
                    character.GetComponentsInChildren(true, PrewarmProviderBuffer);
                    for (int p = 0; p < PrewarmProviderBuffer.Count; p++)
                    {
                        buffer.Clear();
                        PrewarmProviderBuffer[p].CollectVfxPrefabs(buffer);
                        for (int i = 0; i < buffer.Count; i++)
                        {
                            GameObject prefab = buffer[i];
                            if (prefab == null) continue;
                            local.TryGetValue(prefab, out int c);
                            local[prefab] = c + 1;
                        }
                    }

                    foreach (KeyValuePair<GameObject, int> kv in local)
                    {
                        if (!maxPerCharacter.TryGetValue(kv.Key, out int max))
                        {
                            order.Add(kv.Key);
                            max = 0;
                        }
                        maxPerCharacter[kv.Key] = Mathf.Max(max, kv.Value);
                        userCount.TryGetValue(kv.Key, out int users);
                        userCount[kv.Key] = users + usersOfArchetype;
                    }
                }
            }
            finally
            {
                PrewarmProviderBuffer.Clear();
            }
        }

        if (extraPrefabs != null)
        {
            foreach (GameObject prefab in extraPrefabs)
            {
                if (prefab == null || maxPerCharacter.ContainsKey(prefab)) continue;
                order.Add(prefab);
                maxPerCharacter[prefab] = 1;
                userCount[prefab] = 1;
            }
        }

        var result = new List<KeyValuePair<GameObject, int>>(order.Count);
        for (int i = 0; i < order.Count; i++)
        {
            GameObject prefab = order[i];
            int count = maxPerCharacter[prefab] * Mathf.Min(userCount[prefab], 2);
            result.Add(new KeyValuePair<GameObject, int>(prefab, Mathf.Clamp(count, 1, MaxPrewarmPerPrefab)));
        }
        return result;
    }

    /// <summary>
    /// Tạo sẵn toàn bộ instance trong pool cho từng prefab VFX, rồi vẽ thử 1 đại diện cho mỗi loại prefab
    /// theo từng nhóm nhỏ trước camera qua nhiều pha thời gian (đầu / giữa / cuối) để GPU biên dịch shader,
    /// upload texture/mesh mà không gây quá tải overdraw, sau đó cất gọn vào pool.
    /// </summary>
    public IEnumerator PrewarmRoutine(
        IList<KeyValuePair<GameObject, int>> requests,
        Camera cam,
        Action<float, string> onProgress,
        float maxShaderWaitSeconds = 90f,
        Action<bool> setWarmupCameraActive = null)
    {
        int total = requests != null ? requests.Count : 0;
        if (total == 0)
        {
            onProgress?.Invoke(1f, "Đã nạp xong VFX");
            yield break;
        }

        var representatives = new List<PooledVfx>(total);

        // 1. Tạo sẵn instance vào pool theo ngân sách thời gian 25ms/frame (thay vì yield 1 frame mỗi prefab => giảm 14 frame xuống ~1-2 frame).
        float sliceStart = Time.realtimeSinceStartup;
        for (int i = 0; i < total; i++)
        {
            GameObject prefab = requests[i].Key;
            if (prefab == null) continue;

            int count = Mathf.Clamp(requests[i].Value, 1, MaxPrewarmPerPrefab);
            for (int c = 0; c < count; c++)
            {
                PooledVfx item = CreateInstance(prefab);
                if (c == 0)
                {
                    // Giữ lại 1 bản đại diện của mỗi prefab để vẽ warmup shader & texture.
                    item.inPool = false;
                    representatives.Add(item);
                }
                else
                {
                    // Các bản sao còn lại cất thẳng vào pool (dùng chung shader/material/texture).
                    item.inPool = false;
                    ReturnToPool(item);
                }
            }

            if (Time.realtimeSinceStartup - sliceStart >= InstantiateFrameBudgetSeconds)
            {
                onProgress?.Invoke(0.45f * (i + 1) / total, $"Đang khởi tạo VFX ({i + 1}/{total})...");
                yield return null;
                sliceStart = Time.realtimeSinceStartup;
            }
        }

        onProgress?.Invoke(0.45f, $"Đang biên dịch shader VFX (0/{representatives.Count})...");

        // 2. Bật camera warmup chỉ đúng cho các frame vẽ shader (2 pha đại diện x 1 frame, batch 8 => ~4 frame thay vì 36 frame).
        float[] phases = { 0.12f, 0.65f };
        int repCount = representatives.Count;
        int batchCount = Mathf.Max(1, Mathf.CeilToInt((float)repCount / WarmupBatchSize));

        setWarmupCameraActive?.Invoke(true);
        try
        {
            for (int b = 0; b < batchCount; b++)
            {
                int startIdx = b * WarmupBatchSize;
                int endIdx = Mathf.Min(repCount, startIdx + WarmupBatchSize);

                for (int i = startIdx; i < endIdx; i++)
                {
                    PooledVfx item = representatives[i];
                    if (item == null || item.sourcePrefab == null) continue;

                    Vector3 anchor = GetWarmupPosition(cam, i - startIdx);
                    item.transform.SetParent(null, false);
                    item.transform.SetPositionAndRotation(anchor, item.sourcePrefab.transform.rotation);
                    item.transform.localScale = item.sourcePrefab.transform.localScale;
                    item.SetWarmupMute(true);
                    item.gameObject.SetActive(true);
                    item.ShowForWarmup(phases[0], anchor);
                }

                for (int p = 0; p < phases.Length; p++)
                {
                    float progress = 0.45f + 0.45f * ((b + (float)p / phases.Length) / batchCount);
                    onProgress?.Invoke(progress, $"Đang biên dịch shader VFX ({Mathf.Min(endIdx, repCount)}/{repCount})...");

                    if (p > 0)
                    {
                        for (int i = startIdx; i < endIdx; i++)
                        {
                            PooledVfx item = representatives[i];
                            if (item == null) continue;
                            Vector3 anchor = GetWarmupPosition(cam, i - startIdx);
                            item.transform.position = anchor;
                            item.ShowForWarmup(phases[p], anchor);
                        }
                    }

                    // 1 frame render là đủ để HDRP chạy toàn bộ shader pass & upload texture/mesh của batch.
                    yield return null;
                }

#if UNITY_EDITOR
                // Trong Editor có async shader compilation: giữ batch trên màn hình cho tới khi biên dịch xong
                // để lần phát đầu tiên trong game không bị mất hiệu ứng.
                float waitStart = Time.realtimeSinceStartup;
                while (UnityEditor.ShaderUtil.anythingCompiling && Time.realtimeSinceStartup - waitStart < maxShaderWaitSeconds)
                {
                    onProgress?.Invoke(0.92f, "Đang biên dịch shader VFX...");
                    yield return null;
                }
#endif

                // Cất batch vừa warmup vào pool trước khi sang batch tiếp theo.
                for (int i = startIdx; i < endIdx; i++)
                {
                    PooledVfx item = representatives[i];
                    if (item == null) continue;
                    ReturnToPool(item);
                    item.SetWarmupMute(false);
                }
            }
        }
        finally
        {
            setWarmupCameraActive?.Invoke(false);
        }

        onProgress?.Invoke(1f, "Đã nạp xong VFX");
    }

    private static Vector3 GetWarmupPosition(Camera cam, int slotIndex)
    {
        const int columns = 4;
        int col = slotIndex % columns;
        int row = (slotIndex / columns) % 2;
        float x = (col - 1.5f) * 1.15f;
        float y = (row - 0.5f) * 1.0f;

        if (cam == null)
            return new Vector3(x, y + 2f, 0f);

        Transform t = cam.transform;
        return t.position + t.forward * 6.0f + t.right * x + t.up * y;
    }
}
