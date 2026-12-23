using UnityEngine;

namespace Game.Entity.Player
{
    public enum PlayerDamageType
    {
        Physical,
        Magical,
        True
    }

    /// <summary>
    /// The Champion calculates raw damage and timing. The shared entity applies the
    /// matching resistance, then owns health, invulnerability, clamping and death state.
    /// </summary>
    public struct PlayerDamage
    {
        public PlayerEntity Source { get; private set; }
        public int Amount { get; private set; }
        public string AbilityId { get; private set; }
        public PlayerDamageType Type { get; private set; }
        public bool IsCritical { get; private set; }
        public bool HasHitPosition { get; private set; }
        public Vector3 HitPosition { get; private set; }

        public PlayerDamage(
            PlayerEntity source,
            int amount,
            string abilityId = "",
            PlayerDamageType type = PlayerDamageType.Physical,
            bool isCritical = false,
            Vector3? hitPosition = null)
        {
            Source = source;
            Amount = amount;
            AbilityId = abilityId ?? string.Empty;
            Type = type;
            IsCritical = isCritical;
            HasHitPosition = hitPosition.HasValue;
            HitPosition = hitPosition.GetValueOrDefault();
        }
    }
}
