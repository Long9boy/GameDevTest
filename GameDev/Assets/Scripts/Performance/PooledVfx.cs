using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Gắn tự động lên mỗi instance VFX do <see cref="VfxPool"/> tạo ra.
/// Lưu cache các ParticleSystem / TrailRenderer / AudioSource để bật lại, dừng, cấu hình one-shot/loop
/// và prewarm nhanh mà không phải GetComponentsInChildren mỗi lần phát.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class PooledVfx : MonoBehaviour
{
    internal GameObject sourcePrefab;
    internal bool inPool;
    internal bool pendingRelease;
    internal float releaseTime;

    private ParticleSystem[] particleSystems = System.Array.Empty<ParticleSystem>();
    private ParticleSystem[] rootParticleSystems = System.Array.Empty<ParticleSystem>();
    private TrailRenderer[] trails = System.Array.Empty<TrailRenderer>();
    private AudioSource[] audioSources = System.Array.Empty<AudioSource>();
    private bool[] audioMuteBackup = System.Array.Empty<bool>();
    private Light[] lights = System.Array.Empty<Light>();
    private bool[] lightEnabledBackup = System.Array.Empty<bool>();
    private bool warmupMuted;

    internal void Cache()
    {
        particleSystems = GetComponentsInChildren<ParticleSystem>(true);
        trails = GetComponentsInChildren<TrailRenderer>(true);
        audioSources = GetComponentsInChildren<AudioSource>(true);
        audioMuteBackup = new bool[audioSources.Length];
        lights = GetComponentsInChildren<Light>(true);
        lightEnabledBackup = new bool[lights.Length];
        for (int i = 0; i < lights.Length; i++)
        {
            lightEnabledBackup[i] = lights[i] != null && lights[i].enabled;
        }

        var roots = new List<ParticleSystem>(particleSystems.Length);
        for (int i = 0; i < particleSystems.Length; i++)
        {
            ParticleSystem ps = particleSystems[i];
            if (ps == null) continue;

            // Đảm bảo VFX thuộc pool không tự hủy khi phát xong.
            var main = ps.main;
            if (main.stopAction == ParticleSystemStopAction.Destroy)
                main.stopAction = ParticleSystemStopAction.None;

            if (!HasParticleAncestor(ps.transform))
                roots.Add(ps);
        }
        rootParticleSystems = roots.ToArray();
    }

    private bool HasParticleAncestor(Transform t)
    {
        if (t == transform) return false;
        Transform p = t.parent;
        while (p != null)
        {
            if (p.GetComponent<ParticleSystem>() != null) return true;
            if (p == transform) return false;
            p = p.parent;
        }
        return false;
    }

    /// <summary>Gọi ngay sau khi instance được bật lại từ pool (giống lúc vừa Instantiate).</summary>
    internal void RestartPlayback()
    {
        for (int i = 0; i < trails.Length; i++)
        {
            if (trails[i] != null) trails[i].Clear();
        }

        for (int i = 0; i < particleSystems.Length; i++)
        {
            ParticleSystem ps = particleSystems[i];
            if (ps != null && ps.main.playOnAwake && !ps.isPlaying)
                ps.Play(false);
        }
    }

    /// <summary>Cấu hình VFX phát 1 lần (không lặp) và trả về thời lượng chờ trước khi thu hồi.</summary>
    public float PrepareOneShot()
    {
        float longest = 0f;
        for (int i = 0; i < particleSystems.Length; i++)
        {
            ParticleSystem ps = particleSystems[i];
            if (ps == null) continue;
            var main = ps.main;
            main.loop = false;

            float speed = Mathf.Max(0.01f, main.simulationSpeed);
            float total = (MaxOf(main.startDelay) + main.duration + MaxOf(main.startLifetime)) / speed;
            if (total > longest) longest = total;
        }
        return Mathf.Clamp(longest + 0.25f, 1f, 10f);
    }

    /// <summary>Cấu hình VFX lặp liên tục (dùng cho đạn phép Spell2/Spell3 đang bay).</summary>
    public void ConfigureLooping()
    {
        for (int i = 0; i < particleSystems.Length; i++)
        {
            ParticleSystem ps = particleSystems[i];
            if (ps == null) continue;
            var main = ps.main;
            main.loop = true;
        }
        for (int i = 0; i < trails.Length; i++)
        {
            TrailRenderer tr = trails[i];
            if (tr == null) continue;
            tr.emitting = true;
            tr.Clear();
        }
        for (int i = 0; i < audioSources.Length; i++)
        {
            AudioSource audio = audioSources[i];
            if (audio != null) audio.loop = true;
        }
    }

    internal void StopAndClear()
    {
        for (int i = 0; i < particleSystems.Length; i++)
        {
            ParticleSystem ps = particleSystems[i];
            if (ps == null) continue;
            ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.Clear(false);
        }

        for (int i = 0; i < trails.Length; i++)
        {
            if (trails[i] != null) trails[i].Clear();
        }

        for (int i = 0; i < audioSources.Length; i++)
        {
            if (audioSources[i] != null && audioSources[i].isPlaying)
                audioSources[i].Stop();
        }
    }

    /// <summary>Bật/tắt toàn bộ HDRP Light con (tắt trên VFX bot xa/đồng loạt để tránh bùng nổ đèn động trong HDRP).</summary>
    internal void SetLightsEnabled(bool allowLights)
    {
        for (int i = 0; i < lights.Length; i++)
        {
            Light l = lights[i];
            if (l == null) continue;
            bool desired = allowLights && lightEnabledBackup[i];
            if (l.enabled != desired)
                l.enabled = desired;
        }
    }

    /// <summary>Tắt các AudioSource đính kèm trên VFX không khớp allowedClip (0 GC, dùng mảng cache sẵn).</summary>
    internal void MuteNonMatchingAudio(AudioClip allowedClip)
    {
        for (int i = 0; i < audioSources.Length; i++)
        {
            AudioSource vfxAudio = audioSources[i];
            if (vfxAudio != null && vfxAudio.clip != allowedClip)
            {
                if (vfxAudio.isPlaying) vfxAudio.Stop();
                vfxAudio.mute = true;
            }
        }
    }

    /// <summary>
    /// Tua nhanh hạt tới một thời điểm của hiệu ứng rồi dừng lại (Simulate tự pause) để camera vẽ được hạt
    /// => GPU phải biên dịch shader, upload texture/mesh của VFX ngay trong màn hình tải.
    /// </summary>
    internal void ShowForWarmup(float phase, Vector3 anchor)
    {
        for (int i = 0; i < rootParticleSystems.Length; i++)
        {
            ParticleSystem ps = rootParticleSystems[i];
            if (ps == null) continue;
            var main = ps.main;
            float delay = MaxOf(main.startDelay);
            float t = delay + Mathf.Max(0.02f, main.duration * Mathf.Clamp01(phase));
            ps.Simulate(t, true, true, true);
        }

        for (int i = 0; i < trails.Length; i++)
        {
            TrailRenderer tr = trails[i];
            if (tr == null) continue;
            tr.emitting = true;
            tr.Clear();
            tr.AddPosition(anchor);
            tr.AddPosition(anchor + Vector3.up * 0.35f);
            tr.AddPosition(anchor + Vector3.up * 0.35f + Vector3.right * 0.35f);
        }
    }

    internal void SetWarmupMute(bool mute)
    {
        if (mute == warmupMuted) return;
        warmupMuted = mute;
        for (int i = 0; i < audioSources.Length; i++)
        {
            AudioSource a = audioSources[i];
            if (a == null) continue;
            if (mute)
            {
                audioMuteBackup[i] = a.mute;
                a.mute = true;
            }
            else
            {
                a.mute = audioMuteBackup[i];
            }
        }
    }

    internal static float MaxOf(ParticleSystem.MinMaxCurve curve)
    {
        switch (curve.mode)
        {
            case ParticleSystemCurveMode.Constant: return curve.constant;
            case ParticleSystemCurveMode.TwoConstants: return curve.constantMax;
            default: return curve.curveMultiplier;
        }
    }
}
