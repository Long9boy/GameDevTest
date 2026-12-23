using System;
using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Chế độ ưu tiên chọn mục tiêu của hệ thống Aim Assist.
/// </summary>
public enum AimAssistTargetPriority
{
    NearestToPlayer = 0,
    LowestHealth = 1,
    LowestHealthPercent = 2
}

/// <summary>
/// Mức chất lượng đồ họa & ngân sách mô phỏng HDRP / MagicaCloth / Streaming.
/// </summary>
public enum GraphicsQualityLevel
{
    Low = 0,
    Medium = 1,
    High = 2,
    Smooth = 3
}

/// <summary>
/// Mức độ phân giải render 3D (Thấp / Trung / Cao), giữ nguyên độ nét 100% cho giao diện UI.
/// </summary>
public enum ResolutionQualityLevel
{
    Low = 0,
    Medium = 1,
    High = 2
}

/// <summary>
/// Lưu trữ và đồng bộ các thiết lập người chơi dùng chung giữa Lobby và trong trận.
/// </summary>
public static class GameSettings
{
    private const string CameraLegacyPitchControlKey = "CameraLegacyPitchControl";
    private const string AimAssistTargetPriorityKey = "AimAssistTargetPriority";
    private const string AimAssistStrengthKey = "AimAssistStrength";
    private const string GraphicsQualityKey = "GraphicsQualityLevel";
    private const string ResolutionQualityKey = "ResolutionQualityLevel";
    private const string HudScalePercentKey = "HudScalePercent";

    private static bool? cachedLegacyCameraControl;
    private static AimAssistTargetPriority? cachedAimAssistPriority;
    private static float? cachedAimAssistStrength;
    private static GraphicsQualityLevel? cachedGraphicsQuality;
    private static ResolutionQualityLevel? cachedResolutionQuality;
    private static float? cachedHudScalePercent;
    private static bool pendingPrefsSave;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
    private static void RegisterQuitFlush()
    {
        Application.quitting -= FlushPendingSave;
        Application.quitting += FlushPendingSave;
    }

    /// <summary>Ghi các thay đổi PlayerPrefs đang chờ (từ thanh kéo cài đặt) xuống đĩa.</summary>
    public static void FlushPendingSave()
    {
        if (!pendingPrefsSave)
        {
            return;
        }

        pendingPrefsSave = false;
        PlayerPrefs.Save();
    }

    public static event Action<bool> LegacyCameraControlChanged;
    public static event Action<AimAssistTargetPriority> AimAssistTargetPriorityChanged;
    public static event Action<float> AimAssistStrengthChanged;
    public static event Action<GraphicsQualityLevel> GraphicsQualityChanged;
    public static event Action<ResolutionQualityLevel> ResolutionQualityChanged;
    public static event Action<float> HudScaleChanged;

    /// <summary>
    /// Điều khiển quay camera (mặc định: true / Bật):
    /// - true (Bật): cách quay cũ (di chuột lên giảm pitch -> nhìn xuống).
    /// - false (Tắt): cách quay mới (di chuột lên tăng pitch -> quay lên).
    /// </summary>
    public static bool UseLegacyCameraControl
    {
        get
        {
            if (!cachedLegacyCameraControl.HasValue)
            {
                cachedLegacyCameraControl = PlayerPrefs.GetInt(CameraLegacyPitchControlKey, 1) != 0;
            }
            return cachedLegacyCameraControl.Value;
        }
        set
        {
            if (cachedLegacyCameraControl.HasValue && cachedLegacyCameraControl.Value == value)
            {
                return;
            }

            cachedLegacyCameraControl = value;
            PlayerPrefs.SetInt(CameraLegacyPitchControlKey, value ? 1 : 0);
            pendingPrefsSave = false;
            PlayerPrefs.Save();
            LegacyCameraControlChanged?.Invoke(value);
        }
    }

    /// <summary>
    /// Tùy chọn ưu tiên mục tiêu Aim Assist (mặc định: NearestToPlayer - gần player nhất):
    /// - NearestToPlayer: Mục tiêu đứng gần player nhất.
    /// - LowestHealth: Mục tiêu có lượng máu (HP) hiện tại thấp nhất.
    /// - LowestHealthPercent: Mục tiêu có phần trăm máu (% HP) thấp nhất.
    /// </summary>
    public static AimAssistTargetPriority AimAssistPriority
    {
        get
        {
            if (!cachedAimAssistPriority.HasValue)
            {
                int saved = PlayerPrefs.GetInt(AimAssistTargetPriorityKey, (int)AimAssistTargetPriority.NearestToPlayer);
                cachedAimAssistPriority = Enum.IsDefined(typeof(AimAssistTargetPriority), saved)
                    ? (AimAssistTargetPriority)saved
                    : AimAssistTargetPriority.NearestToPlayer;
            }
            return cachedAimAssistPriority.Value;
        }
        set
        {
            if (!Enum.IsDefined(typeof(AimAssistTargetPriority), value))
            {
                value = AimAssistTargetPriority.NearestToPlayer;
            }

            if (cachedAimAssistPriority.HasValue && cachedAimAssistPriority.Value == value)
            {
                return;
            }

            cachedAimAssistPriority = value;
            PlayerPrefs.SetInt(AimAssistTargetPriorityKey, (int)value);
            pendingPrefsSave = false;
            PlayerPrefs.Save();
            AimAssistTargetPriorityChanged?.Invoke(value);
        }
    }

    /// <summary>
    /// Cường độ ghim camera Aim Assist từ 0 đến 100 (mặc định: 100):
    /// - 0: Chỉ chọn và đánh dấu mục tiêu, không ghim camera.
    /// - 1..99: Giá trị càng nhỏ tốc độ quay ghim camera càng chậm.
    /// - 100: Ghim camera vào mục tiêu nhanh (tốc độ chuẩn tối đa).
    /// </summary>
    public static float AimAssistStrength
    {
        get
        {
            if (!cachedAimAssistStrength.HasValue)
            {
                float saved = PlayerPrefs.GetFloat(AimAssistStrengthKey, 100f);
                cachedAimAssistStrength = Mathf.Clamp(Mathf.Round(saved), 0f, 100f);
            }
            return cachedAimAssistStrength.Value;
        }
        set
        {
            float clamped = Mathf.Clamp(Mathf.Round(value), 0f, 100f);
            if (cachedAimAssistStrength.HasValue && Mathf.Approximately(cachedAimAssistStrength.Value, clamped))
            {
                return;
            }

            cachedAimAssistStrength = clamped;
            PlayerPrefs.SetFloat(AimAssistStrengthKey, clamped);
            pendingPrefsSave = true;
            AimAssistStrengthChanged?.Invoke(clamped);
        }
    }

    public static float AimAssistCameraSpeedScale => Mathf.Clamp01(AimAssistStrength / 100f);

    /// <summary>
    /// Chất lượng đồ họa & tối ưu 10 người chơi (mặc định: Medium - cân bằng đẹp và mượt FPS):
    /// - Smooth (Mượt): Không đổ bóng cho bất kỳ đối tượng nào, không có mây, không chạy Magica Cloth, tắt hiệu ứng HDRP nặng, render scale 72%.
    /// - Low (Thấp): 1 cascade bóng 512px, mây nhẹ không đổ bóng, chỉ local + 3 BoneCloth gần nhất, render scale 80%.
    /// - Medium (Trung bình): 2 cascade bóng 1024px, giữ SSAO + mây nhẹ, tối đa 1 Mesh_Cloth & 5 BoneCloth gần nhất, render scale 88%.
    /// - High (Cao): 3 cascade bóng 1024px, SSGI nửa phân giải & SSR nhẹ, tối đa 3 Mesh_Cloth gần nhất, render scale 100%.
    /// </summary>
    public static GraphicsQualityLevel GraphicsQuality
    {
        get
        {
            if (!cachedGraphicsQuality.HasValue)
            {
                int saved = PlayerPrefs.GetInt(GraphicsQualityKey, (int)GraphicsQualityLevel.Medium);
                cachedGraphicsQuality = Enum.IsDefined(typeof(GraphicsQualityLevel), saved)
                    ? (GraphicsQualityLevel)saved
                    : GraphicsQualityLevel.Medium;
            }
            return cachedGraphicsQuality.Value;
        }
        set
        {
            if (!Enum.IsDefined(typeof(GraphicsQualityLevel), value))
            {
                value = GraphicsQualityLevel.Medium;
            }

            if (cachedGraphicsQuality.HasValue && cachedGraphicsQuality.Value == value)
            {
                return;
            }

            cachedGraphicsQuality = value;
            PlayerPrefs.SetInt(GraphicsQualityKey, (int)value);
            pendingPrefsSave = false;
            PlayerPrefs.Save();
            GraphicsQualityChanged?.Invoke(value);
        }
    }

    /// <summary>
    /// Tùy chỉnh độ phân giải render 3D (mặc định: Medium):
    /// - Low (Thấp): 65% (~720p trên màn 1080p) -> giảm ~58% số điểm ảnh GPU cần vẽ.
    /// - Medium (Trung): 82% (~900p trên màn 1080p) -> cân bằng độ nét và FPS.
    /// - High (Cao): 100% (độ phân giải gốc màn hình) -> sắc nét tối đa.
    /// </summary>
    public static ResolutionQualityLevel ResolutionQuality
    {
        get
        {
            if (!cachedResolutionQuality.HasValue)
            {
                int saved = PlayerPrefs.GetInt(ResolutionQualityKey, (int)ResolutionQualityLevel.Medium);
                cachedResolutionQuality = Enum.IsDefined(typeof(ResolutionQualityLevel), saved)
                    ? (ResolutionQualityLevel)saved
                    : ResolutionQualityLevel.Medium;
            }
            return cachedResolutionQuality.Value;
        }
        set
        {
            if (!Enum.IsDefined(typeof(ResolutionQualityLevel), value))
            {
                value = ResolutionQualityLevel.Medium;
            }

            if (cachedResolutionQuality.HasValue && cachedResolutionQuality.Value == value)
            {
                return;
            }

            cachedResolutionQuality = value;
            PlayerPrefs.SetInt(ResolutionQualityKey, (int)value);
            pendingPrefsSave = false;
            PlayerPrefs.Save();
            ResolutionQualityChanged?.Invoke(value);
        }
    }

    /// <summary>
    /// Kích thước HUD trong trận theo phần trăm (50% .. 150%, mặc định 100%).
    /// </summary>
    public static float HudScalePercent
    {
        get
        {
            if (!cachedHudScalePercent.HasValue)
            {
                float saved = PlayerPrefs.GetFloat(HudScalePercentKey, 100f);
                cachedHudScalePercent = Mathf.Clamp(Mathf.Round(saved), 50f, 150f);
            }
            return cachedHudScalePercent.Value;
        }
        set
        {
            float clamped = Mathf.Clamp(Mathf.Round(value), 50f, 150f);
            if (cachedHudScalePercent.HasValue && Mathf.Approximately(cachedHudScalePercent.Value, clamped))
                return;

            cachedHudScalePercent = clamped;
            PlayerPrefs.SetFloat(HudScalePercentKey, clamped);
            pendingPrefsSave = true;
            HudScaleChanged?.Invoke(clamped / 100f);
        }
    }

    public static float HudScale => Mathf.Clamp(HudScalePercent / 100f, 0.5f, 1.5f);

    public static EventSystem EnsureEventSystem()
    {
        var eventSystem = UnityEngine.Object.FindAnyObjectByType<EventSystem>();
        if (eventSystem == null)
        {
            var es = new GameObject("EventSystem");
            eventSystem = es.AddComponent<EventSystem>();
            es.AddComponent<StandaloneInputModule>();
        }
        return eventSystem;
    }

    public static bool WasEscapePressedThisFrame()
    {
        bool pressed = false;
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            pressed = true;
        }
#endif
        try
        {
            pressed |= Input.GetKeyDown(KeyCode.Escape);
        }
        catch { }

        return pressed;
    }
}
