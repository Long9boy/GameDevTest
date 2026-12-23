using UnityEngine;

namespace Game.Entity.Player
{
    /// <summary>
    /// Lệnh di chuyển thuần túy theo không gian thế giới (world-space) từ Bot AI gửi xuống
    /// bất kỳ controller di chuyển nào (PlayerMovementController hoặc script di chuyển riêng của tướng).
    /// </summary>
    public struct BotMovementCommand
    {
        /// <summary>Hướng di chuyển phẳng (XZ) chuẩn hóa trong world-space, hoặc Vector3.zero để đứng yên.</summary>
        public Vector3 WorldMoveDirection;

        /// <summary>Chạy nhanh (Shift).</summary>
        public bool Sprint;

        /// <summary>Đi bộ chậm (Ctrl).</summary>
        public bool Walk;

        /// <summary>Kích hoạt nhảy 1 frame (Space) để vượt vật cản/gỡ kẹt.</summary>
        public bool JumpPressed;

        /// <summary>Khi bật, xoay mặt nhân vật theo FacingDirection (ví dụ xoay về phía mục tiêu khi đánh).</summary>
        public bool HasFacingOverride;

        /// <summary>Hướng nhìn phẳng (XZ) trong world-space khi HasFacingOverride = true.</summary>
        public Vector3 FacingDirection;
    }

    /// <summary>
    /// Chỉ dẫn di chuyển/hướng nhìn mà script chiến đấu của từng tướng (IBotCombatController)
    /// trả về cho BotAIController sau khi đã quyết định dùng chiêu thức / đánh thường.
    /// </summary>
    public struct BotCombatDirective
    {
        /// <summary>Bot có cần di chuyển áp sát mục tiêu hay không.</summary>
        public bool WantsMoveToTarget;

        /// <summary>Có ưu tiên chạy nhanh (Sprint) khi di chuyển áp sát hay không.</summary>
        public bool PreferSprint;

        /// <summary>Đang đứng yên thi triển chiêu/khựng đánh/lướt lùi -> tạm dừng bộ đếm chống kẹt địa hình.</summary>
        public bool PauseStuckDetection;

        /// <summary>Yêu cầu xoay mặt về phía mục tiêu.</summary>
        public bool HasFacingOverride;

        /// <summary>Hướng mặt phẳng (XZ) cần xoay tới.</summary>
        public Vector3 FacingDirection;
    }

    /// <summary>
    /// Giao diện chuẩn cho hệ thống di chuyển của bất kỳ tướng nào để BotAIController có thể điều khiển
    /// mà không cần biết tên lớp cụ thể của tướng.
    /// PlayerMovementController đã cài sẵn giao diện này; tướng có script di chuyển riêng chỉ cần implement nó.
    /// </summary>
    public interface IBotLocomotionDriver
    {
        bool IsBotLocomotionActive { get; }
        bool IsBotSwimming { get; }
        bool IsBotDead { get; }
        bool IsBotMovementTemporarilyPaused { get; }

        void SetBotMovementCommand(BotMovementCommand command);
        void ClearBotMovementCommand();
    }

    /// <summary>
    /// Giao diện chuẩn cho hệ thống chiến đấu & chiêu thức riêng của từng tướng khi được điều khiển bởi bot.
    /// Khi thêm tướng mới trong tương lai, chỉ cần implement giao diện này trên script Combat của tướng đó
    /// mà KHÔNG cần sửa BotAIController.
    /// </summary>
    public interface IBotCombatController
    {
        /// <summary>
        /// Thực thi chiến đấu với mục tiêu đối địch bằng toàn bộ tài nguyên/chiêu thức của tướng.
        /// Trả về true nếu tướng đang tấn công/dùng chiêu (AttackEnemy), false nếu đang áp sát (ChaseEnemy).
        /// </summary>
        bool UpdateBotCombat(
            PlayerEntity target,
            float deltaTime,
            float combatTimeOnTarget,
            out BotCombatDirective directive);

        /// <summary>Gọi khi đổi mục tiêu địch để reset bộ đếm theo mục tiêu.</summary>
        void OnBotTargetChanged(PlayerEntity newTarget);

        /// <summary>Gọi khi không còn mục tiêu địch trong tầm hoặc bot dừng chiến đấu (chết/choáng/hết trận).</summary>
        void OnBotCombatReset();
    }
}
