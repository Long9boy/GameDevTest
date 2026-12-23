using System.Collections.Generic;
using UnityEngine;

namespace Game.Entity.Player
{
    /// <summary>
    /// Contract for any entity or world object that can be locked onto by PlayerAimAssist.
    /// PlayerEntity implements this directly; non-player targets (dummies, monsters, turrets)
    /// can implement and register via AimAssistTargetRegistry.
    /// </summary>
    public interface IAimAssistTarget
    {
        Transform TargetTransform { get; }
        Vector3 AimWorldPosition { get; }
        int CurrentHealth { get; }
        int MaxHealth { get; }
        bool IsAlive { get; }
        bool CanBeTargetedBy(PlayerEntity attacker, bool ignoreInvulnerable);
        void GetIndicatorExtents(out Vector3 baseWorldPosition, out float height, out float radius);
    }

    /// <summary>
    /// Marker interface cho script kỹ năng riêng của từng tướng (ví dụ HsinCombat) quản lý phím chiêu chỉ định
    /// thông qua hệ thống nhấn/giữ chọn mục tiêu của PlayerAimAssist.
    /// </summary>
    public interface IChampionTargetedAbilityController
    {
        bool HandlesTargetedSkillInput { get; }
    }

    public interface IChampionAimFacingReceiver
    {
        void SetAimAssistFacing(Vector3 planarForward);
    }

    /// <summary>
    /// Optional registry for non-PlayerEntity targets (training dummies, monsters, destructibles).
    /// PlayerEntity instances are automatically discovered via PlayerEntity.AllActiveEntities.
    /// </summary>
    public static class AimAssistTargetRegistry
    {
        private static readonly List<IAimAssistTarget> RegisteredTargets = new List<IAimAssistTarget>();

        public static IReadOnlyList<IAimAssistTarget> ActiveTargets => RegisteredTargets;

        public static void Register(IAimAssistTarget target)
        {
            if (target != null && !RegisteredTargets.Contains(target))
            {
                RegisteredTargets.Add(target);
            }
        }

        public static void Unregister(IAimAssistTarget target)
        {
            if (target != null)
            {
                RegisteredTargets.Remove(target);
            }
        }
    }
}
