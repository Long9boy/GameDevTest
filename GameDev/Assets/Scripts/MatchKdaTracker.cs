using System;
using System.Collections.Generic;
using Game.Entity.Player;
using UnityEngine;

/// <summary>
/// Theo dõi chỉ số Kill / Death / Assist (K/D/A), sát thương gây ra và tính MVP của đội chiến thắng:
/// - Ghi nhận mọi đòn gây sát thương từ thực thể đối địch kèm thời điểm gây sát thương (cửa sổ hỗ trợ 12 giây).
/// - Khi một thực thể bị hạ:
///   + Nạn nhân: +1 Death.
///   + Kẻ địch gây sát thương cuối cùng trong 12 giây: +1 Kill.
///   + Mọi kẻ địch khác đã gây sát thương lên nạn nhân trong 12 giây trước đó: +1 Assist.
/// - Tính MVP của đội thắng theo điểm tổng hợp: Kills * 3 + Assists * 1.5 - Deaths * 1 + TotalDamageDealt * 0.001.
/// </summary>
[DisallowMultipleComponent]
public sealed class MatchKdaTracker : MonoBehaviour
{
    public const float AssistWindowSeconds = 12.0f;

    public readonly struct MvpResult
    {
        public readonly PlayerEntity Entity;
        public readonly string PlayerName;
        public readonly string HeroId;
        public readonly int TeamId;
        public readonly int Kills;
        public readonly int Deaths;
        public readonly int Assists;
        public readonly int TotalDamageDealt;
        public readonly float MvpScore;

        public MvpResult(PlayerEntity entity, string name, int teamId, int kills, int deaths, int assists, int damage, float score, string heroId = null)
        {
            Entity = entity;
            PlayerName = name ?? string.Empty;
            HeroId = !string.IsNullOrEmpty(heroId) ? heroId : (entity != null ? entity.HeroId : string.Empty);
            TeamId = teamId;
            Kills = kills;
            Deaths = deaths;
            Assists = assists;
            TotalDamageDealt = damage;
            MvpScore = score;
        }
    }

    private struct DamageContribution
    {
        public PlayerEntity Attacker;
        public float LastHitTime;
    }

    private readonly Dictionary<PlayerEntity, List<DamageContribution>> recentAttackersByVictim = new Dictionary<PlayerEntity, List<DamageContribution>>(12);
    private readonly Dictionary<PlayerEntity, PlayerEntity> lastHostileAttackerByVictim = new Dictionary<PlayerEntity, PlayerEntity>(12);
    private readonly Dictionary<PlayerEntity, float> lastHostileHitTimeByVictim = new Dictionary<PlayerEntity, float>(12);
    private readonly HashSet<PlayerEntity> subscribedEntities = new HashSet<PlayerEntity>();
    private readonly List<PlayerEntity> knownMatchRoster = new List<PlayerEntity>(12);
    private bool subscribedAnyDamaged;
    private float? testTimeOverride;

    public event Action StatsChanged;

    private float CurrentTime => testTimeOverride ?? Time.time;

    public void SetTestTime(float? overrideSeconds)
    {
        testTimeOverride = overrideSeconds;
    }

    private void OnEnable()
    {
        EnsureSubscribed();
    }

    private void OnDisable()
    {
        UnsubscribeAll();
    }

    private void OnDestroy()
    {
        UnsubscribeAll();
    }

    private void Update()
    {
        SyncRosterFromActiveEntities();
    }

    public void ResetAllStats()
    {
        EnsureSubscribed();
        recentAttackersByVictim.Clear();
        lastHostileAttackerByVictim.Clear();
        lastHostileHitTimeByVictim.Clear();
        knownMatchRoster.Clear();

        SyncRosterFromActiveEntities();
        for (int i = 0; i < knownMatchRoster.Count; i++)
        {
            if (knownMatchRoster[i] != null)
                knownMatchRoster[i].ResetMatchCombatStats();
        }
        StatsChanged?.Invoke();
    }

    public void RegisterAllActiveEntities()
    {
        EnsureSubscribed();
        SyncRosterFromActiveEntities();
    }

    private void EnsureSubscribed()
    {
        if (!subscribedAnyDamaged)
        {
            subscribedAnyDamaged = true;
            PlayerEntity.AnyDamaged -= HandleAnyDamaged;
            PlayerEntity.AnyDamaged += HandleAnyDamaged;
        }
    }

    private void UnsubscribeAll()
    {
        if (subscribedAnyDamaged)
        {
            subscribedAnyDamaged = false;
            PlayerEntity.AnyDamaged -= HandleAnyDamaged;
        }
        foreach (PlayerEntity e in subscribedEntities)
        {
            if (e != null)
                e.Died -= HandleEntityDied;
        }
        subscribedEntities.Clear();
    }

    public void SyncRosterFromActiveEntities()
    {
        IReadOnlyList<PlayerEntity> all = PlayerEntity.AllActiveEntities;
        for (int i = 0; i < all.Count; i++)
        {
            RegisterEntity(all[i]);
        }
    }

    public void RegisterEntity(PlayerEntity entity)
    {
        if (entity == null) return;
        EnsureSubscribed();

        if (!knownMatchRoster.Contains(entity))
            knownMatchRoster.Add(entity);

        if (subscribedEntities.Add(entity))
        {
            entity.Died -= HandleEntityDied;
            entity.Died += HandleEntityDied;
        }
    }

    private void HandleAnyDamaged(PlayerEntity victim, PlayerDamage damage, int appliedDamage)
    {
        if (victim == null || appliedDamage <= 0)
            return;

        RegisterEntity(victim);
        PlayerEntity attacker = damage.Source;
        if (attacker == null || attacker == victim || !attacker.IsHostileTo(victim))
            return;

        RegisterEntity(attacker);
        attacker.TotalDamageDealt += appliedDamage;

        float now = CurrentTime;
        lastHostileAttackerByVictim[victim] = attacker;
        lastHostileHitTimeByVictim[victim] = now;

        if (!recentAttackersByVictim.TryGetValue(victim, out List<DamageContribution> list))
        {
            list = new List<DamageContribution>(4);
            recentAttackersByVictim[victim] = list;
        }

        bool updated = false;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Attacker == attacker)
            {
                list[i] = new DamageContribution { Attacker = attacker, LastHitTime = now };
                updated = true;
                break;
            }
        }
        if (!updated)
        {
            list.Add(new DamageContribution { Attacker = attacker, LastHitTime = now });
        }
    }

    private void HandleEntityDied(PlayerEntity victim)
    {
        if (victim == null) return;
        RegisterEntity(victim);

        victim.Deaths++;
        float now = CurrentTime;

        PlayerEntity killer = null;
        if (lastHostileAttackerByVictim.TryGetValue(victim, out PlayerEntity candidateKiller)
            && candidateKiller != null
            && lastHostileHitTimeByVictim.TryGetValue(victim, out float lastHit)
            && (now - lastHit) <= AssistWindowSeconds)
        {
            killer = candidateKiller;
            killer.Kills++;
        }

        if (recentAttackersByVictim.TryGetValue(victim, out List<DamageContribution> contributors))
        {
            for (int i = 0; i < contributors.Count; i++)
            {
                DamageContribution c = contributors[i];
                if (c.Attacker == null || c.Attacker == killer || c.Attacker == victim)
                    continue;
                if (!c.Attacker.IsHostileTo(victim))
                    continue;
                if ((now - c.LastHitTime) <= AssistWindowSeconds)
                {
                    c.Attacker.Assists++;
                }
            }
            contributors.Clear();
        }

        lastHostileAttackerByVictim.Remove(victim);
        lastHostileHitTimeByVictim.Remove(victim);

        StatsChanged?.Invoke();
    }

    public static float EvaluateMvpScore(int kills, int deaths, int assists, int totalDamageDealt)
    {
        return kills * 3.0f + assists * 1.5f - deaths * 1.0f + totalDamageDealt * 0.001f;
    }

    public List<PlayerEntity> GetTeamRosterSorted(int teamId)
    {
        SyncRosterFromActiveEntities();
        var result = new List<PlayerEntity>(5);
        for (int i = 0; i < knownMatchRoster.Count; i++)
        {
            PlayerEntity e = knownMatchRoster[i];
            if (e != null && e.TeamId == teamId)
                result.Add(e);
        }

        result.Sort(CompareByMvpPriority);
        return result;
    }

    public bool TryComputeTeamMvp(int winningTeamId, out MvpResult mvp)
    {
        List<PlayerEntity> teamPlayers = GetTeamRosterSorted(winningTeamId);
        if (teamPlayers.Count == 0)
        {
            mvp = default;
            return false;
        }

        PlayerEntity best = teamPlayers[0];
        float score = EvaluateMvpScore(best.Kills, best.Deaths, best.Assists, best.TotalDamageDealt);
        mvp = new MvpResult(best, best.PlayerName, best.TeamId, best.Kills, best.Deaths, best.Assists, best.TotalDamageDealt, score);
        return true;
    }

    private static int CompareByMvpPriority(PlayerEntity a, PlayerEntity b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a == null) return 1;
        if (b == null) return -1;

        float scoreA = EvaluateMvpScore(a.Kills, a.Deaths, a.Assists, a.TotalDamageDealt);
        float scoreB = EvaluateMvpScore(b.Kills, b.Deaths, b.Assists, b.TotalDamageDealt);
        int cmp = scoreB.CompareTo(scoreA);
        if (cmp != 0) return cmp;

        cmp = b.Kills.CompareTo(a.Kills);
        if (cmp != 0) return cmp;

        cmp = b.Assists.CompareTo(a.Assists);
        if (cmp != 0) return cmp;

        cmp = a.Deaths.CompareTo(b.Deaths);
        if (cmp != 0) return cmp;

        cmp = b.TotalDamageDealt.CompareTo(a.TotalDamageDealt);
        if (cmp != 0) return cmp;

        if (a.IsLocalPlayer != b.IsLocalPlayer)
            return a.IsLocalPlayer ? -1 : 1;

        return string.Compare(a.PlayerName, b.PlayerName, StringComparison.OrdinalIgnoreCase);
    }
}
