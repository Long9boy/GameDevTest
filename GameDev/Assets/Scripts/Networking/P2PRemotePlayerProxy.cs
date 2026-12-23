using Game.Entity.Player;
using UnityEngine;

namespace Game.Networking
{
    /// <summary>
    /// Nội suy vị trí, góc quay và đồng bộ Animator cho nhân vật người chơi từ xa (hoặc bot do Host mô phỏng)
    /// khi nhận gói tin EntityState / CombatEvent trực tiếp qua P2P UDP.
    /// </summary>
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
        private bool hasState;

        [SerializeField] private float positionLerpSpeed = 16f;
        [SerializeField] private float rotationLerpSpeed = 18f;
        [SerializeField] private float snapTeleportDistance = 12f;

        private void Awake()
        {
            entity = GetComponent<PlayerEntity>();
            characterController = GetComponent<CharacterController>();
            hsinMovement = GetComponent<HsinMovement>();
            championDriver = GetComponent<IChampionLifecycleDriver>();
            animator = hsinMovement != null && hsinMovement.animator != null
                ? hsinMovement.animator
                : (GetComponent<Animator>() ?? GetComponentInChildren<Animator>(true));
            targetPosition = transform.position;
            targetYaw = transform.eulerAngles.y;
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
            if (entity == null) entity = GetComponent<PlayerEntity>();

            targetPosition = position;
            targetYaw = yaw;
            targetPlanarVelocity = planarVelocity;
            targetGait = gait;
            targetGrounded = grounded;
            targetSwimming = swimming;
            targetDashing = dashing;

            if (!hasState || Vector3.Distance(transform.position, position) > snapTeleportDistance)
            {
                TeleportImmediate(position, yaw);
            }
            hasState = true;

            if (entity != null)
            {
                entity.SetPlanarVelocity(planarVelocity);
                entity.IsSpawnHidden = spawnHidden;
            }

            if (hsinMovement != null)
            {
                hsinMovement.isFoxForm = foxForm;
                if (hsinMovement.foxModelInstance != null && hsinMovement.foxModelInstance.activeSelf != foxForm)
                {
                    hsinMovement.foxModelInstance.SetActive(foxForm);
                    if (hsinMovement.humanMeshes != null)
                    {
                        for (int i = 0; i < hsinMovement.humanMeshes.Length; i++)
                            if (hsinMovement.humanMeshes[i] != null)
                                hsinMovement.humanMeshes[i].enabled = !foxForm;
                    }
                }
            }
        }

        public void TriggerRemoteCombatAnimation(byte eventKind, byte attackIndex)
        {
            if (championDriver == null)
                championDriver = GetComponent<IChampionLifecycleDriver>();
            if (championDriver != null)
            {
                championDriver.TriggerRemoteNetworkCombat(eventKind, attackIndex);
                return;
            }

            if (animator == null)
                animator = GetComponent<Animator>() ?? GetComponentInChildren<Animator>(true);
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
            if (!hasState || entity == null || !entity.IsRemoteNetworkPlayer)
                return;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // Nội suy vị trí mượt kết hợp dự đoán nhẹ theo vận tốc ngang
            Vector3 predicted = targetPosition + targetPlanarVelocity * Mathf.Min(0.06f, dt);
            Vector3 nextPos = Vector3.Lerp(transform.position, predicted, 1f - Mathf.Exp(-positionLerpSpeed * dt));
            Quaternion targetRot = Quaternion.Euler(0f, targetYaw, 0f);
            Quaternion nextRot = Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-rotationLerpSpeed * dt));

            if (characterController != null && characterController.enabled)
            {
                characterController.enabled = false;
                transform.SetPositionAndRotation(nextPos, nextRot);
                characterController.enabled = true;
            }
            else
            {
                transform.SetPositionAndRotation(nextPos, nextRot);
            }

            if (championDriver != null && entity.IsAlive)
            {
                championDriver.ApplyRemoteNetworkState(targetGait, targetGrounded, targetSwimming, targetDashing);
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

        private void TeleportImmediate(Vector3 pos, float yaw)
        {
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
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
        }
    }
}
