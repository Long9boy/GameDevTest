using Game.Entity.Player;
using UnityEngine;

namespace Game.Networking
{
    /// <summary>
    /// Nội suy vị trí, góc quay và đồng bộ Animator cho nhân vật người chơi từ xa (hoặc bot do Host mô phỏng)
    /// khi nhận gói tin EntityState / CombatEvent trực tiếp qua P2P UDP.
    /// Chạy ở order -90 (sau P2PNetworkManager -120 và HsinMovement/NakrothBattleController -100,
    /// trước FootIK / AoVShowBattleModelDriver / Camera) để mọi hệ thống đọc đúng vị trí mới nhất trong cùng frame
    /// và bảo vệ transform khỏi root-curve drift của Animator trong LateUpdate.
    /// </summary>
    [DefaultExecutionOrder(-90)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerEntity))]
    public sealed class P2PRemotePlayerProxy : MonoBehaviour
    {
        private static readonly int P_Gait = Animator.StringToHash("Gait");
        private static readonly int P_IsMoving = Animator.StringToHash("IsMoving");
        private static readonly int P_Grounded = Animator.StringToHash("Grounded");
        private static readonly int P_Swimming = Animator.StringToHash("Swimming");
        private static readonly int P_AnimSpeed = Animator.StringToHash("AnimSpeed");
        private static readonly int P_Attack = Animator.StringToHash("Attack");
        private static readonly int P_AttackIndex = Animator.StringToHash("AttackIndex");
        private static readonly int P_Spell2 = Animator.StringToHash("Spell2");
        private static readonly int P_Spell3 = Animator.StringToHash("Spell3");

        private PlayerEntity entity;
        private CharacterController characterController;
        private Animator animator;
        private HsinMovement hsinMovement;
        private IChampionLifecycleDriver championDriver;

        private Vector3 targetPosition;
        private float targetYaw;
        private Vector3 targetPlanarVelocity;
        private byte targetGait;
        private bool targetGrounded = true;
        private bool targetSwimming;
        private bool targetDashing;
        private bool targetFoxForm;
        private bool targetSpawnHidden;
        private bool hasState;
        private float snapshotElapsed;

        private Vector3 appliedPosition;
        private Quaternion appliedRotation = Quaternion.identity;
        private bool hasAppliedTransform;

        [SerializeField] private float positionLerpSpeed = 16f;
        [SerializeField] private float rotationLerpSpeed = 18f;
        [SerializeField] private float snapTeleportDistance = 12f;

        public bool HasReceivedState => hasState;
        public bool TargetSpawnHidden => targetSpawnHidden;
        public Vector3 TargetPosition => targetPosition;

        private void Awake()
        {
            CacheReferences();
            targetPosition = transform.position;
            targetYaw = transform.eulerAngles.y;
            appliedPosition = transform.position;
            appliedRotation = transform.rotation;
        }

        private void CacheReferences()
        {
            if (entity == null) entity = GetComponent<PlayerEntity>();
            if (characterController == null) characterController = GetComponent<CharacterController>();
            if (hsinMovement == null) hsinMovement = GetComponent<HsinMovement>();
            if (championDriver == null) championDriver = GetComponent<IChampionLifecycleDriver>();
            if (animator == null)
            {
                animator = hsinMovement != null && hsinMovement.animator != null
                    ? hsinMovement.animator
                    : (GetComponent<Animator>() ?? GetComponentInChildren<Animator>(true));
            }
        }

        public void ApplySnapshot(
            Vector3 position,
            float yaw,
            Vector3 planarVelocity,
            byte gait,
            bool grounded,
            bool swimming,
            bool dashing,
            bool foxForm,
            bool isDead,
            bool spawnHidden)
        {
            CacheReferences();

            bool spawnHiddenChanged = !hasState || targetSpawnHidden != spawnHidden;
            targetPosition = position;
            targetYaw = yaw;
            targetPlanarVelocity = planarVelocity;
            targetGait = gait;
            targetGrounded = grounded;
            targetSwimming = swimming;
            targetDashing = dashing;
            targetFoxForm = foxForm;
            targetSpawnHidden = spawnHidden;
            snapshotElapsed = 0f;

            if (!hasState || Vector3.Distance(transform.position, position) > snapTeleportDistance)
            {
                TeleportImmediate(position, yaw);
            }
            hasState = true;

            if (entity != null)
            {
                entity.SetPlanarVelocity(planarVelocity);
                if (isDead && entity.IsAlive)
                {
                    entity.SetHealth(0, allowRevive: false);
                }

                if (spawnHiddenChanged || entity.IsSpawnHidden != spawnHidden)
                {
                    entity.IsSpawnHidden = spawnHidden;
                    ApplyRemoteVisualVisibility(spawnHidden);
                }
            }
        }

        public void TriggerRemoteCombatAnimation(byte eventKind, byte attackIndex)
        {
            CacheReferences();
            if (championDriver != null)
            {
                championDriver.TriggerRemoteNetworkCombat(eventKind, attackIndex);
                return;
            }

            if (animator == null || animator.runtimeAnimatorController == null)
                return;

            switch (eventKind)
            {
                case 1: // BasicAttack
                    animator.SetInteger(P_AttackIndex, Mathf.Clamp(attackIndex, 1, 4));
                    animator.SetTrigger(P_Attack);
                    break;
                case 3: // Spell2
                    animator.SetTrigger(P_Spell2);
                    break;
                case 4: // Spell3
                    animator.SetTrigger(P_Spell3);
                    break;
            }
        }

        private void Update()
        {
            StepInterpolation(Time.deltaTime);
        }

        /// <summary>Bước nội suy vị trí, góc quay và Animator cho nhân vật từ xa (hỗ trợ gọi trực tiếp trong EditMode test).</summary>
        public void StepInterpolation(float dt)
        {
            CacheReferences();
            if (!hasState || entity == null || !entity.IsRemoteNetworkPlayer)
                return;

            if (dt <= 0f) return;

            snapshotElapsed = Mathf.Min(snapshotElapsed + dt, 0.25f);

            // Nội suy vị trí mượt kết hợp dự đoán nhẹ theo vận tốc ngang (giới hạn 100ms để không vượt lố khi dừng)
            Vector3 predicted = targetPosition + targetPlanarVelocity * Mathf.Min(0.10f, snapshotElapsed);
            Vector3 nextPos = Vector3.Lerp(transform.position, predicted, 1f - Mathf.Exp(-positionLerpSpeed * dt));
            Quaternion targetRot = Quaternion.Euler(0f, targetYaw, 0f);
            Quaternion nextRot = Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-rotationLerpSpeed * dt));

            ApplyTransform(nextPos, nextRot);

            if (championDriver != null && entity.IsAlive)
            {
                championDriver.ApplyRemoteNetworkState(targetGait, targetGrounded, targetSwimming, targetDashing);
            }
            else if (hsinMovement != null)
            {
                hsinMovement.ApplyRemoteNetworkState(
                    targetGait,
                    targetGrounded,
                    targetSwimming,
                    targetDashing,
                    targetFoxForm,
                    targetPlanarVelocity);
            }
            else if (animator != null && animator.runtimeAnimatorController != null && entity.IsAlive)
            {
                animator.SetBool(P_Grounded, targetGrounded);
                animator.SetBool(P_Swimming, targetSwimming);
                animator.SetInteger(P_Gait, targetSwimming ? 0 : targetGait);
                animator.SetBool(P_IsMoving, targetGait != 0 || targetPlanarVelocity.sqrMagnitude > 0.05f);
                animator.SetFloat(P_AnimSpeed, targetDashing ? 1.85f : 1.0f);
            }
        }

        private void LateUpdate()
        {
            if (!hasAppliedTransform || entity == null || !entity.IsRemoteNetworkPlayer)
                return;

            // Bảo vệ nhân vật từ xa khỏi curve vị trí gốc trong clip animation (Blender) mà không khóa chuyển động P2P
            Vector3 drift = transform.position - appliedPosition;
            bool rotDrift = Mathf.Abs(Quaternion.Dot(transform.rotation, appliedRotation)) < 0.9999999f;
            if (drift.sqrMagnitude < 0.0000001f && !rotDrift)
                return;

            ApplyTransform(appliedPosition, appliedRotation);
        }

        private void ApplyRemoteVisualVisibility(bool hidden)
        {
            if (hsinMovement != null)
            {
                hsinMovement.SetAllVisualRenderersHidden(hidden);
            }
            else if (championDriver != null)
            {
                championDriver.SetVisualRenderersHidden(hidden);
            }
            else
            {
                Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] != null)
                        renderers[i].forceRenderingOff = hidden;
                }
            }

            EntityStreamingManager.Instance?.ForceRefresh();
        }

        private void ApplyTransform(Vector3 pos, Quaternion rot)
        {
            if (characterController != null && characterController.enabled)
            {
                characterController.enabled = false;
                transform.SetPositionAndRotation(pos, rot);
                characterController.enabled = true;
            }
            else
            {
                transform.SetPositionAndRotation(pos, rot);
            }

            appliedPosition = pos;
            appliedRotation = rot;
            hasAppliedTransform = true;
        }

        private void TeleportImmediate(Vector3 pos, float yaw)
        {
            ApplyTransform(pos, Quaternion.Euler(0f, yaw, 0f));
        }
    }
}
