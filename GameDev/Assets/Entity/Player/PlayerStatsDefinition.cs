using System;

namespace Game.Entity.Player
{
    /// <summary>
    /// JSON data model for base player attributes. The TextAsset is stored with its
    /// Champion and parsed by PlayerEntity at runtime.
    /// </summary>
    [Serializable]
    public sealed class PlayerStatsDefinition
    {
        public int hp = 100;
        public int ad;
        public int ap;
        public int armor;
        public int magicArmor;

        public float moveSpeed = 6f;
        public float attackSpeed = 1f; // 1 = tốc độ chuẩn; 2 = nhanh gấp đôi
        public float attackRange = 2f; // Tầm đánh cơ bản (mét). Hsin = 2m.

        // Hsin has separate authored walk/sprint gaits. moveSpeed is normal run speed.
        public float walkSpeed = 2.5f;
        public float sprintSpeed = 8f;

        public void Normalize()
        {
            hp = Math.Max(1, hp);
            ad = Math.Max(0, ad);
            ap = Math.Max(0, ap);
            // Negative resistance is valid and increases incoming damage, as in LoL.
            if (moveSpeed <= 0f) moveSpeed = 6f;
            if (attackSpeed <= 0f) attackSpeed = 1f;
            if (attackRange <= 0f) attackRange = 2f;
            if (walkSpeed <= 0f) walkSpeed = 2.5f;
            if (sprintSpeed <= 0f) sprintSpeed = Math.Max(moveSpeed, 8f);
        }
    }
}
