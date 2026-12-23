using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Hiệu ứng hình ảnh và âm thanh khi Camera ở dưới mặt nước (Underwater Camera Effect).
/// 
/// ĐẶC ĐIỂM & TÍNH TỰ ĐỘNG:
/// - Dùng được cho BẤT KỲ nhân vật nào, BẤT KỲ camera nào trong mọi Scene (gắn lên Camera hoặc gắn lên Player).
/// - Hỗ trợ các PRESET MÀU CÓ SẴN (Nước trong vắt, Xanh ngọc nhiệt đới, Tự nhiên, Đại dương sâu) hoặc Tự do chỉnh màu (Custom).
/// - Tự động phát hiện bề mặt nước nhấp nhô theo sóng 3D (HDRP FFT WaterSurface / SUIMONO / Manual Level).
/// - Tự động tạo và điều khiển HDRP Volume Profile:
///     + Bảng chọn màu nước (Color picker) + thanh kéo độ đậm/nhạt (Tint Intensity).
///     + Đổi nhiệt độ màu (WhiteBalance).
///     + Hiệu ứng tối viền màn hình (Vignette).
///     + Khúc xạ uốn lượn mặt nước thời gian thực (LensDistortion animated ripples).
/// - Tự động xử lý âm thanh dưới nước:
///     + Muffled Audio (AudioLowPassFilter: hạ tần số âm thanh từ 22000Hz xuống 450Hz).
///     + Âm thanh nền đại dương lặp liên tục (Underwater Ambient Loop).
/// </summary>
[AddComponentMenu("Rendering/Underwater Camera Effect")]
[DisallowMultipleComponent]
public class UnderwaterCameraEffect : MonoBehaviour
{
    public enum UnderwaterColorPreset
    {
        Custom,                 // Người dùng tự cấu hình chi tiết theo ý thích
        CrystalClear,           // Trong vắt thấy đáy, xanh ngọc rất nhẹ, sáng rõ
        TropicalTurquoise,      // Xanh ngọc bích rực rỡ phong cách biển nhiệt đới / anime
        DeepOcean,              // Đại dương xanh thẳm
        NaturalSubtle           // Giữ nguyên 100% màu gốc của game, chỉ thêm uốn lượn & âm thanh
    }

    // ───────────────────────── Cấu hình Preset Màu Sắc ─────────────────────────
    [Header("Preset Màu sắc nhanh (Color Preset)")]
    [Tooltip("Chọn kiểu màu nước có sẵn, hoặc chọn Custom để tự do chỉnh bảng màu bên dưới")]
    public UnderwaterColorPreset colorPreset = UnderwaterColorPreset.CrystalClear;

    // ───────────────────────── Màu sắc & Hình ảnh (Visual & Color Grading) ─────────────────────────
    [Header("Tùy chỉnh Màu sắc dưới nước (Color Settings)")]
    [Tooltip("Màu sắc nhuộm nước biển (bấm vào ô màu để tự do chọn màu bạn thích)")]
    public Color underwaterColor = new Color(0.40f, 0.78f, 0.95f, 1.0f);

    [Tooltip("Độ đậm nhạt của màu nước (0 = không đổi màu, 1 = nhuộm màu 100%)")]
    [Range(0f, 1f)]
    public float colorTintIntensity = 0.5f;

    [Tooltip("Độ sáng/tối dưới nước. Nếu thấy tối quá, hãy kéo tăng giá trị này lên (ví dụ: 0 đến 0.5)")]
    [Range(-2f, 2f)]
    public float postExposure = 0.1f;

    [Tooltip("Độ bão hoà màu (-100 đến 100). 0 là màu gốc tự nhiên, âm là dịu màu, dương là rực màu")]
    [Range(-100f, 100f)]
    public float saturation = 0f;

    [Tooltip("Độ tương phản hình ảnh.")]
    [Range(-50f, 50f)]
    public float contrast = 5f;

    [Header("Cân bằng trắng & Khúc xạ (White Balance & Distortion)")]
    [Tooltip("Nhiệt độ màu (-100 là rất xanh lạnh, 0 là trung tính, 100 là vàng ấm).")]
    [Range(-100f, 100f)]
    public float temperature = -15f;

    [Tooltip("Sắc thái màu (âm = xanh lá, dương = hồng tím).")]
    [Range(-100f, 100f)]
    public float tint = 0f;

    [Tooltip("Độ tối viền góc màn hình (Vignette). Kéo về 0 nếu không muốn tối góc.")]
    [Range(0f, 1f)]
    public float vignetteIntensity = 0.25f;

    [Tooltip("Độ cong khúc xạ thấu kính khi ở dưới nước (Lens Distortion). Kéo về 0 nếu muốn thẳng góc.")]
    [Range(-1f, 1f)]
    public float baseDistortion = -0.12f;

    [Tooltip("Biên độ sóng nhấp nhô thấu kính tạo hiệu ứng khúc xạ gợn sóng nước.")]
    [Range(0f, 0.1f)]
    public float distortionWaveAmount = 0.02f;

    [Tooltip("Tốc độ gợn sóng khúc xạ thấu kính.")]
    public float distortionWaveSpeed = 2.2f;

    // ───────────────────────── Cấu hình Camera & Mặt nước ─────────────────────────
    [Header("Camera & Nguồn Mặt nước (Water Source)")]
    [Tooltip("Camera cần áp dụng hiệu ứng (nếu để trống script sẽ tự tìm Camera.main hoặc camera trên đối tượng)")]
    public Camera targetCamera;

    [Tooltip("HDRP WaterSurface trong Scene (nếu để trống script sẽ tự tìm Ocean hoặc WaterSurface)")]
    public WaterSurface waterSurface;

    [Tooltip("Độ lệch bù trừ ranh giới mặt nước (mét). Giá trị nhỏ giúp hiệu ứng kích hoạt chính xác ngay khi mép kính chạm nước.")]
    public float waterlineOffset = 0.02f;

    [Tooltip("Tốc độ chuyển đổi giữa trên cạn và dưới nước (càng cao chuyển càng nhanh)")]
    [Range(2f, 25f)]
    public float transitionSpeed = 10f;

    [Tooltip("Sử dụng cao độ nước cố định nếu Scene không có WaterSurface / Suimono")]
    public bool useManualWaterHeight = false;
    public float manualWaterHeight = 15f;

    // ───────────────────────── Âm thanh (Audio Submersion) ─────────────────────────
    [Header("Âm thanh dưới nước (Audio Immersion)")]
    [Tooltip("Bật/tắt hiệu ứng âm thanh dưới nước.")]
    public bool enableAudioEffects = true;

    [Tooltip("Tần số cắt tối đa khi camera ngập dưới nước (Hz). Càng thấp âm thanh nghe càng 'nghẹt' như ở dưới nước.")]
    [Range(200f, 2000f)]
    public float underwaterLowPassCutoff = 450f;

    [Tooltip("Âm thanh nền lặp dưới đại dương (tự động nạp Suimono underwater ambient nếu để trống)")]
    public AudioClip underwaterAmbientClip;

    [Tooltip("Âm lượng âm thanh nền dưới nước")]
    [Range(0f, 1f)]
    public float ambientVolume = 0.65f;

    [Tooltip("Âm thanh toé nước khi máy quay lao xuống / trồi lên khỏi mặt nước")]
    public AudioClip surfaceBreachSound;

    // ───────────────────────── Trạng thái Runtime (Public Properties) ─────────────────────────
    /// <summary>Máy quay hiện đang nằm hoàn toàn dưới mặt nước.</summary>
    public bool IsUnderwater { get; private set; }

    /// <summary>Độ ngập nước hiện tại (0.0 = hoàn toàn trên cạn, 1.0 = hoàn toàn dưới nước).</summary>
    public float SubmersionAmount => currentWeight;

    /// <summary>Cao độ mặt nước tức thời (kể cả sóng uốn lượn) ngay tại vị trí máy quay.</summary>
    public float CurrentWaterSurfaceY { get; private set; }

    /// <summary>Khoảng cách từ máy quay tới mặt nước (âm = dưới nước, dương = trên cạn).</summary>
    public float CameraDistanceToSurface { get; private set; }

    // ───────────────────────── Nội bộ ─────────────────────────
    private Volume internalVolume;
    private VolumeProfile internalProfile;
    private ColorAdjustments colorAdjustments;
    private WhiteBalance whiteBalance;
    private Vignette vignette;
    private LensDistortion lensDistortion;

    private AudioLowPassFilter lowPassFilter;
    private AudioSource ambientAudioSource;
    private AudioSource oneShotAudioSource;

    private float currentWeight = 0f;
    private float lastAppliedWeight = -1f;
    private bool wasUnderwater = false;
    private float nextWaterLookupTime = 0f;
    private float nextSuimonoLookupTime = 0f;
    private UnderwaterColorPreset previousPreset = UnderwaterColorPreset.CrystalClear;

    // Water Surface search cache
    private WaterSearchParameters waterSearchParameters = new WaterSearchParameters();
    private WaterSearchResult waterSearchResult = new WaterSearchResult();
    private Component suimonoModule;

    private void Awake()
    {
        EnsureTargetCamera();
        EnsureVolumeSetup();
        EnsureAudioSetup();
    }

    private void OnEnable()
    {
        EnsureTargetCamera();
        EnsureVolumeSetup();
        EnsureAudioSetup();
    }

    private void Start()
    {
#if UNITY_EDITOR
        AutoLoadDefaultAudioClips();
#endif
    }

    private void Update()
    {
        if (MatchManager.IsMatchLoading)
            return;

        if (targetCamera == null)
        {
            EnsureTargetCamera();
            if (targetCamera == null) return;
        }

        Vector3 camPos = targetCamera.transform.position;

        // 1. Tính toán cao độ mặt nước tại toạ độ máy quay (đón đầu sóng)
        float surfaceY;
        bool hasWater = TryGetWaterSurfaceY(camPos, out surfaceY);
        CurrentWaterSurfaceY = surfaceY;

        if (hasWater)
        {
            CameraDistanceToSurface = camPos.y - surfaceY;
            IsUnderwater = (camPos.y < surfaceY + waterlineOffset);
        }
        else
        {
            CameraDistanceToSurface = 100f;
            IsUnderwater = false;
        }

        // 2. Chuyển đổi trạng thái ngập nước (Trồi lên / Lặn xuống)
        float targetWeight = IsUnderwater ? 1f : 0f;
        currentWeight = Mathf.MoveTowards(currentWeight, targetWeight, Time.deltaTime * transitionSpeed);

        // Phát âm thanh chạm mặt nước khi chuyển giao
        if (IsUnderwater != wasUnderwater)
        {
            wasUnderwater = IsUnderwater;
            PlayBreachSound();
        }

        // 3 & 4. Chỉ cập nhật HDRP Volume và âm thanh khi độ ngập nước đang hoạt động hoặc thay đổi
        if (currentWeight > 0.0001f || !Mathf.Approximately(currentWeight, lastAppliedWeight))
        {
            UpdateVolumeEffects(currentWeight);
            UpdateAudioEffects(currentWeight);
            lastAppliedWeight = currentWeight;
        }
    }

    private void OnDisable()
    {
        if (internalVolume != null)
            internalVolume.weight = 0f;

        if (lowPassFilter != null)
            lowPassFilter.cutoffFrequency = 22000f;

        if (ambientAudioSource != null && ambientAudioSource.isPlaying)
            ambientAudioSource.Stop();
    }

    private void OnDestroy()
    {
        if (internalVolume != null)
            Destroy(internalVolume.gameObject);

        if (lowPassFilter != null)
            Destroy(lowPassFilter);

        if (ambientAudioSource != null)
            Destroy(ambientAudioSource.gameObject);
    }

    // ───────────────────────── Thiết lập Camera ─────────────────────────
    private void EnsureTargetCamera()
    {
        if (targetCamera != null) return;

        targetCamera = GetComponent<Camera>();
        if (targetCamera == null)
            targetCamera = GetComponentInChildren<Camera>();
        if (targetCamera == null)
            targetCamera = Camera.main;
    }

    // ───────────────────────── Tính cao độ mặt nước ─────────────────────────
    public bool TryGetWaterSurfaceY(Vector3 position, out float surfaceY)
    {
        surfaceY = 0f;

        if (useManualWaterHeight)
        {
            surfaceY = manualWaterHeight;
            return true;
        }

        if (waterSurface == null)
        {
            if (Time.unscaledTime >= nextWaterLookupTime)
            {
                nextWaterLookupTime = Time.unscaledTime + 2.0f;
                waterSurface = FindAnyObjectByType<WaterSurface>();
            }
        }

        if (waterSurface != null && waterSurface.isActiveAndEnabled)
        {
            // Bỏ qua chiếu sóng FFT tốn CPU khi máy quay đang ở cao hơn/thấp hơn mặt nước rõ rệt (> 4.5m).
            float approxY = waterSurface.transform.position.y;
            if (Mathf.Abs(position.y - approxY) > 4.5f)
            {
                surfaceY = approxY;
                return true;
            }

            Vector3 candidate = new Vector3(waterSearchResult.candidateLocationWS.x, waterSearchResult.candidateLocationWS.y, waterSearchResult.candidateLocationWS.z);
            waterSearchParameters.startPositionWS = (candidate.sqrMagnitude > 0.001f) ? candidate : position;
            waterSearchParameters.targetPositionWS = position;
            waterSearchParameters.error = 0.01f;
            waterSearchParameters.maxIterations = 8;
            waterSearchParameters.includeDeformation = true;
            waterSearchParameters.excludeSimulation = false;

            if (waterSurface.ProjectPointOnWaterSurface(waterSearchParameters, out waterSearchResult))
            {
                surfaceY = waterSearchResult.projectedPositionWS.y;
                return true;
            }
        }

        if (suimonoModule == null && Time.unscaledTime >= nextSuimonoLookupTime)
        {
            nextSuimonoLookupTime = Time.unscaledTime + 5.0f;
            suimonoModule = FindAnyObjectByType<Suimono.Core.SuimonoModule>();
        }

        if (suimonoModule != null)
        {
            var suimono = suimonoModule as Suimono.Core.SuimonoModule;
            if (suimono != null)
            {
                float[] h = suimono.SuimonoGetHeightAll(position);
                if (h != null && h.Length >= 5 && h[4] >= 0.5f)
                {
                    surfaceY = h[0];
                    return true;
                }
            }
        }

        return false;
    }

    // ───────────────────────── Quản lý HDRP Volume ─────────────────────────
    private void EnsureVolumeSetup()
    {
        if (internalVolume != null) return;

        GameObject volumeObj = new GameObject("[Underwater_Volume]");
        volumeObj.transform.SetParent(this.transform, false);

        internalVolume = volumeObj.AddComponent<Volume>();
        internalVolume.isGlobal = true;
        internalVolume.priority = 100f;
        internalVolume.weight = 0f;

        internalProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        internalProfile.name = "UnderwaterProfile_Runtime";
        internalVolume.profile = internalProfile;

        // 1. ColorAdjustments
        if (!internalProfile.TryGet<ColorAdjustments>(out colorAdjustments))
        {
            colorAdjustments = internalProfile.Add<ColorAdjustments>(true);
        }
        colorAdjustments.colorFilter.overrideState = true;
        colorAdjustments.saturation.overrideState = true;
        colorAdjustments.postExposure.overrideState = true;
        colorAdjustments.contrast.overrideState = true;

        // 2. WhiteBalance
        if (!internalProfile.TryGet<WhiteBalance>(out whiteBalance))
        {
            whiteBalance = internalProfile.Add<WhiteBalance>(true);
        }
        whiteBalance.temperature.overrideState = true;
        whiteBalance.tint.overrideState = true;

        // 3. Vignette
        if (!internalProfile.TryGet<Vignette>(out vignette))
        {
            vignette = internalProfile.Add<Vignette>(true);
        }
        vignette.intensity.overrideState = true;
        vignette.smoothness.overrideState = true;
        vignette.color.overrideState = true;
        vignette.color.value = new Color(0.01f, 0.05f, 0.08f, 1f);

        // 4. LensDistortion
        if (!internalProfile.TryGet<LensDistortion>(out lensDistortion))
        {
            lensDistortion = internalProfile.Add<LensDistortion>(true);
        }
        lensDistortion.intensity.overrideState = true;
        lensDistortion.scale.overrideState = true;
        lensDistortion.scale.value = 1.04f;
    }

    private void UpdateVolumeEffects(float weight)
    {
        if (internalVolume == null) return;

        internalVolume.weight = weight;

        if (weight > 0.001f)
        {
            if (colorAdjustments != null)
            {
                // Pha trộn giữa màu gốc (trắng) và màu nước theo thanh kéo colorTintIntensity
                Color effectiveColor = Color.Lerp(Color.white, underwaterColor, colorTintIntensity);
                colorAdjustments.colorFilter.value = effectiveColor;
                colorAdjustments.saturation.value = saturation;
                colorAdjustments.postExposure.value = postExposure;
                colorAdjustments.contrast.value = contrast;
            }

            if (whiteBalance != null)
            {
                whiteBalance.temperature.value = temperature;
                whiteBalance.tint.value = tint;
            }

            if (vignette != null)
            {
                vignette.intensity.value = vignetteIntensity;
            }

            if (lensDistortion != null)
            {
                float wave = Mathf.Sin(Time.time * distortionWaveSpeed) * distortionWaveAmount;
                lensDistortion.intensity.value = baseDistortion + wave;
            }
        }
    }

    // ───────────────────────── Preset Màu sắc ─────────────────────────
    public void ApplyPreset(UnderwaterColorPreset preset)
    {
        colorPreset = preset;
        previousPreset = preset;

        switch (preset)
        {
            case UnderwaterColorPreset.CrystalClear:
                // Trong vắt thấy đáy, xanh ngọc rất nhẹ, sáng rõ
                underwaterColor = new Color(0.45f, 0.82f, 0.95f, 1f);
                colorTintIntensity = 0.40f;
                postExposure = 0.15f;
                saturation = 0f;
                contrast = 5f;
                temperature = -12f;
                tint = 0f;
                vignetteIntensity = 0.20f;
                baseDistortion = -0.10f;
                break;

            case UnderwaterColorPreset.TropicalTurquoise:
                // Xanh ngọc bích rực rỡ phong cách anime / biển đảo
                underwaterColor = new Color(0.15f, 0.65f, 0.85f, 1f);
                colorTintIntensity = 0.70f;
                postExposure = 0.05f;
                saturation = 10f;
                contrast = 10f;
                temperature = -25f;
                tint = -5f;
                vignetteIntensity = 0.35f;
                baseDistortion = -0.15f;
                break;

            case UnderwaterColorPreset.DeepOcean:
                // Biển sâu u tối huyền bí
                underwaterColor = new Color(0.05f, 0.35f, 0.65f, 1f);
                colorTintIntensity = 0.85f;
                postExposure = -0.30f;
                saturation = -15f;
                contrast = 15f;
                temperature = -45f;
                tint = -10f;
                vignetteIntensity = 0.50f;
                baseDistortion = -0.20f;
                break;

            case UnderwaterColorPreset.NaturalSubtle:
                // Giữ nguyên 100% màu gốc của game, chỉ thêm khúc xạ & âm thanh
                underwaterColor = Color.white;
                colorTintIntensity = 0f;
                postExposure = 0f;
                saturation = 0f;
                contrast = 0f;
                temperature = 0f;
                tint = 0f;
                vignetteIntensity = 0.15f;
                baseDistortion = -0.08f;
                break;

            case UnderwaterColorPreset.Custom:
                // Giữ nguyên các giá trị người dùng đã chỉnh
                break;
        }

        if (internalVolume != null && internalVolume.weight > 0.001f)
        {
            UpdateVolumeEffects(internalVolume.weight);
        }
    }

    [ContextMenu("Áp dụng: Nước trong vắt (Crystal Clear)")]
    public void SetPresetCrystalClear() => ApplyPreset(UnderwaterColorPreset.CrystalClear);

    [ContextMenu("Áp dụng: Xanh ngọc nhiệt đới (Tropical Turquoise)")]
    public void SetPresetTropical() => ApplyPreset(UnderwaterColorPreset.TropicalTurquoise);

    [ContextMenu("Áp dụng: Tự nhiên nhẹ nhàng (Natural Subtle)")]
    public void SetPresetNatural() => ApplyPreset(UnderwaterColorPreset.NaturalSubtle);

    [ContextMenu("Áp dụng: Biển sâu huyền bí (Deep Ocean)")]
    public void SetPresetDeepOcean() => ApplyPreset(UnderwaterColorPreset.DeepOcean);

    // ───────────────────────── Quản lý Âm thanh ─────────────────────────
    private void EnsureAudioSetup()
    {
        if (!enableAudioEffects) return;

        GameObject audioTarget = (targetCamera != null) ? targetCamera.gameObject : gameObject;

        if (lowPassFilter == null)
        {
            lowPassFilter = audioTarget.GetComponent<AudioLowPassFilter>();
            if (lowPassFilter == null)
            {
                lowPassFilter = audioTarget.AddComponent<AudioLowPassFilter>();
            }
            lowPassFilter.cutoffFrequency = 22000f;
            lowPassFilter.enabled = false;
        }

        if (ambientAudioSource == null)
        {
            Transform existingAmb = audioTarget.transform.Find("[Underwater_AmbientAudio]");
            if (existingAmb != null)
                ambientAudioSource = existingAmb.GetComponent<AudioSource>();

            if (ambientAudioSource == null)
            {
                GameObject ambObj = new GameObject("[Underwater_AmbientAudio]");
                ambObj.SetActive(false);
                ambObj.transform.SetParent(audioTarget.transform, false);

                ambientAudioSource = ambObj.AddComponent<AudioSource>();
                ambientAudioSource.spatialBlend = 0f;
                ambientAudioSource.loop = true;
                ambientAudioSource.playOnAwake = false;
                ambientAudioSource.volume = 0f;
                if (underwaterAmbientClip != null)
                {
                    ambientAudioSource.clip = underwaterAmbientClip;
                }
                ambObj.SetActive(true);
            }
        }

        if (oneShotAudioSource == null)
        {
            Transform existingOneShot = audioTarget.transform.Find("[Underwater_OneShotAudio]");
            if (existingOneShot != null)
                oneShotAudioSource = existingOneShot.GetComponent<AudioSource>();

            if (oneShotAudioSource == null)
            {
                GameObject oneShotObj = new GameObject("[Underwater_OneShotAudio]");
                oneShotObj.SetActive(false);
                oneShotObj.transform.SetParent(audioTarget.transform, false);

                oneShotAudioSource = oneShotObj.AddComponent<AudioSource>();
                oneShotAudioSource.spatialBlend = 0f;
                oneShotAudioSource.playOnAwake = false;
                oneShotObj.SetActive(true);
            }
        }
    }

    private void UpdateAudioEffects(float weight)
    {
        if (!enableAudioEffects) return;

        if (lowPassFilter != null)
        {
            bool shouldFilter = weight > 0.0005f;
            if (lowPassFilter.enabled != shouldFilter)
                lowPassFilter.enabled = shouldFilter;
            if (shouldFilter)
                lowPassFilter.cutoffFrequency = Mathf.Lerp(22000f, underwaterLowPassCutoff, weight);
        }

        if (ambientAudioSource != null)
        {
            if (ambientAudioSource.clip == null && underwaterAmbientClip != null)
            {
                ambientAudioSource.clip = underwaterAmbientClip;
            }

            ambientAudioSource.volume = weight * ambientVolume;

            if (weight > 0.02f)
            {
                if (!ambientAudioSource.isPlaying && ambientAudioSource.clip != null)
                {
                    ambientAudioSource.Play();
                }
            }
            else
            {
                if (ambientAudioSource.isPlaying)
                {
                    ambientAudioSource.Pause();
                }
            }
        }
    }

    private void PlayBreachSound()
    {
        if (!enableAudioEffects || surfaceBreachSound == null || oneShotAudioSource == null) return;
        oneShotAudioSource.PlayOneShot(surfaceBreachSound, 0.7f);
    }

#if UNITY_EDITOR
    private void AutoLoadDefaultAudioClips()
    {
        if (underwaterAmbientClip == null)
        {
            underwaterAmbientClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(
                "Assets/SUIMONO - WATER SYSTEM 2/SOUNDS/ambientsound_underwater.wav"
            );
            if (ambientAudioSource != null && underwaterAmbientClip != null)
            {
                ambientAudioSource.clip = underwaterAmbientClip;
            }
        }

        if (surfaceBreachSound == null)
        {
            surfaceBreachSound = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(
                "Assets/SUIMONO - WATER SYSTEM 2/SOUNDS/water_splash01.wav"
            );
        }
    }

    private void OnValidate()
    {
        // Khi người dùng đổi Preset trong Inspector
        if (colorPreset != previousPreset)
        {
            ApplyPreset(colorPreset);
        }

        if (internalVolume != null && internalVolume.weight > 0.001f)
        {
            UpdateVolumeEffects(internalVolume.weight);
        }
    }
#endif
}
