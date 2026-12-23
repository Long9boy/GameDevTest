using System.Collections.Generic;
using Game.Champions.Hsin;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Quản lý tương tác mặt nước cho nhân vật Hsin:
/// - Tạo gợn sóng biến dạng (Water Deformation Decal) và bọt nước (Foam) theo bước chân/khi bơi.
/// - Phát âm thanh mặt nước đầy đủ qua HsinAudio (có dự phòng AudioSource riêng):
///   + Rơi mạnh / nhảy từ trên cao xuống nước (WaterBigSplash).
///   + Xuống nước từ từ (WaterEnterSoft).
///   + Rời khỏi nước (WaterExit).
///   + Lội nước ở vùng nước nông (WaterWade) & bơi quạt nước tỷ lệ theo tốc độ bơi (SwimStroke / SwimTread).
/// - Sinh hiệu ứng hạt toé nước (Splash VFX) tại bề mặt nước.
/// </summary>
[RequireComponent(typeof(HsinMovement))]
public class HsinWaterInteraction : MonoBehaviour, IVfxPrewarmProvider
{
    [Header("Gợn sóng biến dạng mặt nước (Water Decal)")]
    [Tooltip("WaterDecal tạo gợn sóng uốn lượn và bọt nước quanh nhân vật (tự động tạo nếu để trống)")]
    public WaterDecal waterDecal;

    [Tooltip("Kích thước vùng sóng khi đứng yên (mét)")]
    public float idleRippleSize = 2.0f;

    [Tooltip("Kích thước vùng sóng khi di chuyển/bơi nhanh (mét)")]
    public float movingRippleSize = 4.2f;

    [Tooltip("Độ cao gợn sóng biến dạng khi đứng yên (mét)")]
    public float idleAmplitude = 0.06f;

    [Tooltip("Độ cao gợn sóng biến dạng khi di chuyển/bơi nhanh (mét)")]
    public float movingAmplitude = 0.28f;

    [Tooltip("Độ rõ của bọt nước xung quanh nhân vật (0..1)")]
    [Range(0f, 1f)]
    public float foamIntensity = 0.85f;

    [Header("Âm thanh mặt nước (Splash & Swim Audio)")]
    [Tooltip("Tham chiếu HsinAudio để phát âm thanh nước đồng bộ với hệ thống âm thanh 3D của Hsin")]
    public HsinAudio hsinAudio;

    [Tooltip("AudioSource dự phòng khi không có HsinAudio (tự động tạo nếu cần)")]
    public AudioSource audioSource;

    [Tooltip("Âm thanh khi rơi/nhảy mạnh từ trên cao xuống nước (Plunge/Big Splash)")]
    public AudioClip bigSplashSound;

    [Tooltip("Âm thanh toé nước nhẹ khi xuống nước từ từ hoặc rời khỏi nước")]
    public AudioClip[] normalSplashSounds;

    [Tooltip("Âm thanh sải tay quạt nước khi bơi / lội nước")]
    public AudioClip[] swimStrokeSounds;

    [Tooltip("Ngưỡng tốc độ rơi xuống (m/s) để phân biệt rơi mạnh (Big Splash) với xuống nước từ từ")]
    [Min(1f)]
    public float heavySplashSpeedThreshold = 4.0f;

    [Tooltip("Độ sâu tối thiểu (m) để tính là đã bước vào nước (chống nhấp nhô sóng ở mép bờ)")]
    [Min(0.05f)]
    public float waterEnterDepth = 0.12f;

    [Tooltip("Độ sâu rời khỏi nước (m) để kích hoạt âm thanh rời nước (hysteresis chống lặp do sóng)")]
    [Min(0f)]
    public float waterExitDepth = 0.02f;

    [Tooltip("Thời gian hồi tối thiểu giữa các lần phát âm thanh vào/rời nước nhẹ (giây)")]
    [Min(0.05f)]
    public float waterTransitionCooldown = 0.45f;

    [Tooltip("Chu kỳ phát âm thanh gợn nước nhẹ khi đứng nước tại chỗ (giây)")]
    [Min(0.4f)]
    public float swimTreadInterval = 2.0f;

    [Range(0f, 2f)] public float splashVolume = 0.95f;
    [Range(0f, 2f)] public float exitSplashVolume = 0.70f;
    [Range(0f, 2f)] public float swimVolume = 0.75f;

    [Header("Hiệu ứng hạt toé nước (Splash VFX)")]
    [Tooltip("Prefab Particle System toé nước tại mặt nước (tuỳ chọn)")]
    public GameObject splashVFXPrefab;

    public bool IsWaterStateActive => wasInWater;

    // Trạng thái nội bộ
    private HsinMovement movement;
    private CharacterController characterController;
    private bool wasInWater;
    private float lastWaterSurfaceY;
    private float enterExitCooldownTimer;
    private float heavySplashCooldownTimer;
    private float swimStrokeTimer;
    private float swimTreadTimer;
    private float wadeStepTimer;
    private bool wasSwimMoving;
    private bool wasWadingMoving;
    private int lastFallbackClipIndex = -1;
    private float currentDecalSize;
    private float currentDecalAmplitude;
    private Transform decalTransform;
    private bool referencesSearched;

    private void Awake()
    {
        EnsureReferences();
        EnsureDefaultAssetsInEditor();
    }

    private void EnsureReferences()
    {
        if (referencesSearched && movement != null && Application.isPlaying)
            return;

        referencesSearched = true;
        if (movement == null) movement = GetComponent<HsinMovement>();
        if (characterController == null) characterController = GetComponent<CharacterController>();
        if (hsinAudio == null) hsinAudio = GetComponent<HsinAudio>();
    }

    /// <summary>Tạo trước WaterRippleDecal ở trạng thái tắt trong lúc loading để tránh khựng lần chạm nước đầu tiên.</summary>
    public void PrewarmWaterDecal()
    {
        EnsureReferences();
        EnsureWaterDecal();
        if (waterDecal != null && (movement == null || (!movement.IsInWater && !movement.IsSwimming)))
        {
            waterDecal.gameObject.SetActive(false);
        }
    }

    private void EnsureFallbackAudioSource()
    {
        if (audioSource != null)
            return;

        Transform child = transform.Find("Hsin_WaterFallbackAudio");
        if (child != null)
            audioSource = child.GetComponent<AudioSource>();

        if (audioSource == null)
        {
            var go = new GameObject("Hsin_WaterFallbackAudio");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0.4f, 0f);
            audioSource = go.AddComponent<AudioSource>();
        }

        audioSource.spatialBlend = 1.0f;
        audioSource.playOnAwake = false;
        audioSource.loop = false;
        audioSource.rolloffMode = AudioRolloffMode.Logarithmic;
        audioSource.minDistance = 8f;
        audioSource.maxDistance = 35f;
        audioSource.dopplerLevel = 0f;
        audioSource.volume = 1f;
    }

    public void EnsureDefaultAssetsInEditor()
    {
#if UNITY_EDITOR
        if (bigSplashSound == null)
            bigSplashSound = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(HsinAudio.WaterBigSplashClipPath);

        if (normalSplashSounds == null || normalSplashSounds.Length == 0)
        {
            var list = new List<AudioClip>(HsinAudio.WaterSplashClipPaths.Length);
            for (int i = 0; i < HsinAudio.WaterSplashClipPaths.Length; i++)
            {
                var clip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(HsinAudio.WaterSplashClipPaths[i]);
                if (clip != null) list.Add(clip);
            }
            normalSplashSounds = list.ToArray();
        }

        if (swimStrokeSounds == null || swimStrokeSounds.Length == 0)
        {
            swimStrokeSounds = normalSplashSounds;
        }

        if (splashVFXPrefab == null)
            splashVFXPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/NatureManufacture Assets/Mountain Environment/Particles/Prefab_particle_waterfall_splash_01.prefab");
#endif
    }

    public void CollectVfxPrefabs(List<GameObject> prefabs)
    {
        if (prefabs != null && splashVFXPrefab != null)
            prefabs.Add(splashVFXPrefab);
    }

    private void Start()
    {
        EnsureReferences();
        currentDecalSize = idleRippleSize;
        currentDecalAmplitude = 0f;
        if (waterDecal != null)
        {
            decalTransform = waterDecal.transform;
            waterDecal.gameObject.SetActive(false);
        }
    }

    private void OnDisable()
    {
        if (waterDecal != null && waterDecal.gameObject.activeSelf)
            waterDecal.gameObject.SetActive(false);
        ResetWaterAudioState();
        currentDecalAmplitude = 0f;
    }

    public void ResetWaterAudioState()
    {
        wasInWater = false;
        enterExitCooldownTimer = 0f;
        heavySplashCooldownTimer = 0f;
        swimStrokeTimer = 0f;
        swimTreadTimer = 0f;
        wadeStepTimer = 0f;
        wasSwimMoving = false;
        wasWadingMoving = false;
    }

    private void LateUpdate()
    {
        StepWaterInteraction(Time.deltaTime);
    }

    /// <summary>
    /// Cập nhật toàn bộ tương tác mặt nước (âm thanh rơi mạnh, vào/ra nước, bơi, lội nước và WaterDecal).
    /// Được gọi tự động trong LateUpdate và hỗ trợ gọi trực tiếp từ EditMode test.
    /// </summary>
    public void StepWaterInteraction(float dt)
    {
        EnsureReferences();
        if (movement == null) return;

        float safeDt = Mathf.Max(0f, dt);
        if (enterExitCooldownTimer > 0f)
            enterExitCooldownTimer = Mathf.Max(0f, enterExitCooldownTimer - safeDt);
        if (heavySplashCooldownTimer > 0f)
            heavySplashCooldownTimer = Mathf.Max(0f, heavySplashCooldownTimer - safeDt);

        bool isInWaterFlag = movement.IsInWater;
        bool isSwimming = movement.IsSwimming;

        // Fast early-out on dry land when no water interaction or fading decal is active.
        if (!wasInWater && !isInWaterFlag && !isSwimming
            && (waterDecal == null || !waterDecal.gameObject.activeSelf))
        {
            return;
        }

        float depth = movement.CurrentWaterDepth;
        float waterY = movement.CurrentWaterSurfaceY;

        // Dùng hysteresis độ sâu để sóng biển nhấp nhô không kích hoạt lặp vào/ra nước ở mép bờ.
        float capturedImpactSpeed = movement.ConsumeWaterImpactSpeed();
        float instantDownSpeed = movement.VerticalVelocity < 0f ? -movement.VerticalVelocity : 0f;
        float impactSpeed = Mathf.Max(capturedImpactSpeed, instantDownSpeed);
        bool isHeavyImpact = impactSpeed >= heavySplashSpeedThreshold;

        bool enteredWaterNow = !wasInWater && (
            isSwimming
            || (isInWaterFlag && (depth >= waterEnterDepth || isHeavyImpact))
        );

        bool exitedWaterNow = wasInWater && !isSwimming && (!isInWaterFlag || depth <= waterExitDepth);

        // ── 1. Phát hiện vào nước (rơi mạnh hoặc xuống nước từ từ) & rời khỏi nước ──
        if (enteredWaterNow)
        {
            wasInWater = true;
            lastWaterSurfaceY = waterY;
            OnEnterWater(waterY, impactSpeed, isHeavyImpact);
        }
        else if (exitedWaterNow)
        {
            wasInWater = false;
            float exitSurfaceY = float.IsFinite(waterY) ? waterY : lastWaterSurfaceY;
            OnExitWater(exitSurfaceY);
        }
        else if (wasInWater)
        {
            lastWaterSurfaceY = waterY;
        }

        // ── 2. Cập nhật âm thanh bơi & lội nước ──
        UpdateWaterSounds(safeDt, depth);

        // ── 3. Cập nhật gợn sóng biến dạng mặt nước (Water Decal — chỉ bật cho người chơi local để tránh 9 bot cập nhật CustomRenderTexture Realtime mỗi frame) ──
        if (Application.isPlaying)
        {
            bool allowDecal = movement == null || movement.isLocalPlayer;
            if (allowDecal)
                UpdateWaterDecal(isInWaterFlag || isSwimming, waterY, safeDt);
            else if (waterDecal != null && waterDecal.gameObject.activeSelf)
                waterDecal.gameObject.SetActive(false);
        }
    }

    /// <summary>Khi nhân vật vừa rơi mạnh hoặc bước từ từ xuống mặt nước.</summary>
    private void OnEnterWater(float waterY, float impactSpeed, bool isHeavyImpact)
    {
        Vector3 surfacePos = new Vector3(transform.position.x, waterY, transform.position.z);

        if (isHeavyImpact)
        {
            if (heavySplashCooldownTimer <= 0f)
            {
                heavySplashCooldownTimer = 0.25f;
                enterExitCooldownTimer = waterTransitionCooldown;

                if (hsinAudio != null)
                    hsinAudio.PlayWaterBigSplash(surfacePos, impactSpeed);
                else
                    PlayFallbackClip(bigSplashSound, splashVolume, Mathf.Lerp(1.0f, 0.88f, Mathf.Clamp01((impactSpeed - heavySplashSpeedThreshold) / 10f)));

                SpawnSplashVFX(waterY, 1.35f);
            }

            currentDecalAmplitude = movingAmplitude * 1.5f;
            currentDecalSize = movingRippleSize * 1.25f;
        }
        else
        {
            if (enterExitCooldownTimer <= 0f)
            {
                enterExitCooldownTimer = waterTransitionCooldown;

                if (hsinAudio != null)
                    hsinAudio.PlayWaterEnterSoft(surfacePos);
                else
                    PlayFallbackRandom(normalSplashSounds, splashVolume * 0.82f, 0.94f, 1.06f);

                SpawnSplashVFX(waterY, 0.75f);
            }

            currentDecalAmplitude = movingAmplitude;
            currentDecalSize = movingRippleSize;
        }
    }

    /// <summary>Khi nhân vật bước lên bờ hoặc nhảy rời khỏi mặt nước.</summary>
    private void OnExitWater(float waterY)
    {
        swimStrokeTimer = 0f;
        swimTreadTimer = 0f;
        wadeStepTimer = 0f;
        wasSwimMoving = false;
        wasWadingMoving = false;

        if (enterExitCooldownTimer > 0f)
            return;

        enterExitCooldownTimer = waterTransitionCooldown;
        Vector3 surfacePos = new Vector3(transform.position.x, waterY, transform.position.z);

        if (hsinAudio != null)
            hsinAudio.PlayWaterExit(surfacePos);
        else
            PlayFallbackRandom(normalSplashSounds, exitSplashVolume, 1.06f, 1.18f);

        SpawnSplashVFX(waterY, 0.60f);
    }

    /// <summary>Âm thanh bơi (tỷ lệ tốc độ bơi chậm/thường/nhanh), đứng nước và lội nước nông.</summary>
    private void UpdateWaterSounds(float dt, float depth)
    {
        if (movement.IsDead || (movement.Entity != null && !movement.Entity.IsAlive))
        {
            swimStrokeTimer = 0f;
            swimTreadTimer = 0f;
            wadeStepTimer = 0f;
            wasSwimMoving = false;
            wasWadingMoving = false;
            return;
        }

        float planarSpeed = GetHorizontalSpeed();

        // 1. Đang bơi trong nước sâu
        if (movement.IsSwimming)
        {
            wadeStepTimer = 0f;
            wasWadingMoving = false;

            bool isMovingInWater = movement.IsSwimMoving || planarSpeed >= 0.25f;
            if (isMovingInWater)
            {
                swimTreadTimer = 0f;
                float slowSpeed = movement.SwimSlowSpeed;
                float fastSpeed = movement.SwimFastSpeed;
                float interval = hsinAudio != null
                    ? hsinAudio.ComputeSwimStrokeInterval(planarSpeed, slowSpeed, fastSpeed)
                    : Mathf.Lerp(0.95f, 0.46f, Mathf.Clamp01((planarSpeed - slowSpeed) / Mathf.Max(0.25f, fastSpeed - slowSpeed)));

                if (!wasSwimMoving)
                {
                    wasSwimMoving = true;
                    // Phát nhịp quạt nước đầu tiên nhanh khi vừa bắt đầu bơi thay vì im lặng cả chu kỳ
                    swimStrokeTimer = Mathf.Max(0f, interval - 0.12f);
                }

                swimStrokeTimer += dt;
                if (swimStrokeTimer >= interval)
                {
                    swimStrokeTimer -= interval;
                    if (swimStrokeTimer >= interval)
                        swimStrokeTimer = 0f;

                    if (hsinAudio != null)
                        hsinAudio.PlaySwimStroke(planarSpeed, slowSpeed, fastSpeed);
                    else
                        PlayFallbackRandom(swimStrokeSounds, swimVolume, 0.92f, 1.14f);
                }
            }
            else
            {
                wasSwimMoving = false;
                swimStrokeTimer = 0f;
                swimTreadTimer += dt;

                if (swimTreadTimer >= swimTreadInterval)
                {
                    swimTreadTimer -= swimTreadInterval;
                    if (hsinAudio != null)
                        hsinAudio.PlaySwimTread();
                    else
                        PlayFallbackRandom(swimStrokeSounds, swimVolume * 0.36f, 0.85f, 0.95f);
                }
            }
            return;
        }

        swimStrokeTimer = 0f;
        swimTreadTimer = 0f;
        wasSwimMoving = false;

        // 2. Đang đi/chạy lội ở vùng nước nông (depth >= waterEnterDepth)
        bool isWading = wasInWater && movement.IsInWater && depth >= waterEnterDepth
            && !movement.IsAttackLocked && !movement.IsExternallyActionLocked
            && !(movement.Entity != null && movement.Entity.IsStunned);
        float minWadeSpeed = hsinAudio != null ? hsinAudio.FootstepMinSpeed : 0.35f;

        if (isWading && planarSpeed >= minWadeSpeed)
        {
            float baseInterval = hsinAudio != null ? hsinAudio.ComputeFootstepInterval(planarSpeed) : 0.45f;
            float wadeInterval = Mathf.Max(0.28f, baseInterval * 1.12f);

            if (!wasWadingMoving)
            {
                wasWadingMoving = true;
                wadeStepTimer = wadeInterval * 0.65f;
            }

            wadeStepTimer += dt;
            if (wadeStepTimer >= wadeInterval)
            {
                wadeStepTimer -= wadeInterval;
                if (wadeStepTimer >= wadeInterval)
                    wadeStepTimer = 0f;

                if (hsinAudio != null)
                    hsinAudio.PlayWaterWade(planarSpeed);
                else
                    PlayFallbackRandom(normalSplashSounds, swimVolume * 0.85f, 0.98f, 1.15f);
            }
        }
        else
        {
            wadeStepTimer = 0f;
            wasWadingMoving = false;
        }
    }

    private float GetHorizontalSpeed()
    {
        float speed = movement != null ? movement.HorizontalSpeed : 0f;
        if (characterController != null)
        {
            Vector3 ccVel = characterController.velocity;
            ccVel.y = 0f;
            float ccSpeed = ccVel.magnitude;
            if (ccSpeed > speed)
                speed = ccSpeed;
        }
        return speed;
    }

    /// <summary>Cập nhật WaterDecal bám sát Player và độ biến dạng sóng uốn lượn.</summary>
    private void UpdateWaterDecal(bool isInWater, float waterY, float dt)
    {
        if (!isInWater && waterDecal == null)
            return;

        if (waterDecal == null)
        {
            EnsureWaterDecal();
            if (waterDecal == null) return;
        }

        if (decalTransform == null) decalTransform = waterDecal.transform;

        if (isInWater)
        {
            if (!waterDecal.gameObject.activeSelf)
                waterDecal.gameObject.SetActive(true);

            float speed = GetHorizontalSpeed();
            float speedNormalized = Mathf.Clamp01(speed / Mathf.Max(0.1f, movement.runSpeed));

            float targetSize = Mathf.Lerp(idleRippleSize, movingRippleSize, speedNormalized);
            float baseAmp = Mathf.Lerp(idleAmplitude, movingAmplitude, speedNormalized);

            // Nhấp nhô nhẹ tạo sóng thở khi đứng yên
            float breathingWave = Mathf.Sin(Time.time * 2.5f) * (idleAmplitude * 0.25f);
            float targetAmp = baseAmp + (speedNormalized < 0.1f ? breathingWave : 0f);

            currentDecalSize = Mathf.Lerp(currentDecalSize, targetSize, 5f * dt);
            currentDecalAmplitude = Mathf.Lerp(currentDecalAmplitude, targetAmp, 6f * dt);

            waterDecal.regionSize = new Vector2(currentDecalSize, currentDecalSize);
            waterDecal.amplitude = currentDecalAmplitude;
            waterDecal.surfaceFoamDimmer = Mathf.Lerp(foamIntensity * 0.4f, foamIntensity, speedNormalized);

            // Đặt vị trí decal tại mặt nước uốn lượn
            decalTransform.position = new Vector3(transform.position.x, waterY, transform.position.z);
            decalTransform.rotation = transform.rotation;

            if (waterDecal.updateMode == CustomRenderTextureUpdateMode.Realtime)
                waterDecal.RequestUpdate();
        }
        else
        {
            currentDecalAmplitude = Mathf.MoveTowards(currentDecalAmplitude, 0f, 2f * dt);
            waterDecal.amplitude = currentDecalAmplitude;

            if (currentDecalAmplitude <= 0.001f && waterDecal.gameObject.activeSelf)
                waterDecal.gameObject.SetActive(false);
        }
    }

    /// <summary>Tạo hiệu ứng hạt toé nước (Particle) tại mặt nước.</summary>
    private void SpawnSplashVFX(float waterY, float scaleMultiplier)
    {
        if (!Application.isPlaying || splashVFXPrefab == null) return;

        Vector3 splashPos = new Vector3(transform.position.x, waterY, transform.position.z);
        GameObject vfx = VfxPool.SpawnForEntity(
            splashVFXPrefab,
            splashPos,
            Quaternion.identity,
            movement != null ? movement.Entity : null);
        if (vfx != null)
        {
            vfx.transform.localScale = Vector3.one * scaleMultiplier;
            VfxPool.Release(vfx, 3.5f);
        }
    }

    private void PlayFallbackClip(AudioClip clip, float volume, float pitch = 1f)
    {
        if (!Application.isPlaying || clip == null) return;
        EnsureFallbackAudioSource();
        if (audioSource == null) return;
        audioSource.pitch = Mathf.Clamp(pitch, 0.7f, 1.4f);
        audioSource.PlayOneShot(clip, Mathf.Clamp(volume, 0f, 2f));
    }

    private void PlayFallbackRandom(AudioClip[] clips, float volume, float minPitch, float maxPitch)
    {
        if (!Application.isPlaying || clips == null || clips.Length == 0) return;
        EnsureFallbackAudioSource();
        if (audioSource == null) return;

        int index = Random.Range(0, clips.Length);
        if (clips.Length > 1 && index == lastFallbackClipIndex)
            index = (index + 1) % clips.Length;
        lastFallbackClipIndex = index;

        AudioClip clip = clips[index];
        if (clip != null)
        {
            audioSource.pitch = Mathf.Clamp(Random.Range(minPitch, maxPitch), 0.7f, 1.4f);
            audioSource.PlayOneShot(clip, Mathf.Clamp(volume, 0f, 2f));
        }
    }

    /// <summary>Đảm bảo GameObject con chứa WaterDecal tồn tại và sẵn sàng.</summary>
    public void EnsureWaterDecal()
    {
        if (waterDecal != null)
        {
            decalTransform = waterDecal.transform;
            return;
        }

        Transform existing = transform.Find("WaterRippleDecal");
        if (existing != null)
        {
            waterDecal = existing.GetComponent<WaterDecal>();
            if (waterDecal != null)
            {
                decalTransform = waterDecal.transform;
                return;
            }
        }

        GameObject obj = new GameObject("WaterRippleDecal");
        obj.transform.SetParent(transform, false);
        obj.transform.localPosition = Vector3.zero;
        obj.transform.localRotation = Quaternion.identity;

        waterDecal = obj.AddComponent<WaterDecal>();
        waterDecal.regionSize = new Vector2(idleRippleSize, idleRippleSize);
        waterDecal.amplitude = idleAmplitude;
        waterDecal.surfaceFoamDimmer = foamIntensity;
        waterDecal.scaleMode = DecalScaleMode.InheritFromHierarchy;
        waterDecal.updateMode = CustomRenderTextureUpdateMode.Realtime;
        if (movement == null || !movement.IsInWater)
            obj.SetActive(false);

        decalTransform = obj.transform;
    }
}
