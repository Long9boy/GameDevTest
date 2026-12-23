using UnityEngine;

namespace Game.Entity.Player
{
    /// <summary>
    /// Giao diện dùng chung để SkillCooldownHUD và thanh trạng thái kỹ năng của MatchManager
    /// đọc hồi chiêu / trạng thái 3 kỹ năng Q (0), E (1), R (2) của bất kỳ tướng nào.
    /// </summary>
    public interface IChampionSkillHudProvider
    {
        void GetSkillSlotState(int slotIndex, out float remaining, out float totalDuration, out bool isActiveState);
        string BuildSkillStatusBarText(out Color statusColor);
    }

    /// <summary>
    /// Giao diện vòng đời & đồng bộ P2P dùng chung cho tướng có hệ thống điều khiển/model riêng
    /// (ví dụ Nakroth với Show High-Detail Visual & PlanarShadow tách rời), giúp PlayerSpawnSequence,
    /// PlayerRespawnAndSpectatorController, EntityStreamingManager và P2PNetworkManager vận hành thống nhất.
    /// </summary>
    public interface IChampionLifecycleDriver
    {
        byte CurrentNetworkGait { get; }
        bool IsNetworkGrounded { get; }
        bool IsNetworkDashing { get; }

        void SetVisualRenderersHidden(bool hidden);
        void BeginSpawnDropPose(Vector3 elevatedPosition);
        void ReviveAtPosition(Vector3 spawnPosition);
        void ApplyRemoteNetworkState(byte gait, bool grounded, bool swimming, bool dashing);
        void TriggerRemoteNetworkCombat(byte eventKind, byte attackIndex);
    }
}
