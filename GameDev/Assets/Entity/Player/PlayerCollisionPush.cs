using System.Collections.Generic;
using UnityEngine;

namespace Game.Entity.Player
{
    /// <summary>Shared collision response for player entities that use CharacterController.</summary>
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(PlayerEntity))]
    [RequireComponent(typeof(CharacterController))]
    public sealed class PlayerCollisionPush : MonoBehaviour
    {
        [SerializeField, Min(0f)] private float pushMultiplier = 0.5f;
        [SerializeField, Min(0f)] private float maxPushSpeed = 4f;
        [SerializeField, Min(0.05f)] private float pushDuration = 0.4f;
        [SerializeField, Min(0f)] private float pushCooldown = 0.18f;

        private PlayerEntity entity;
        private CharacterController characterController;
        private Vector3 pushDirection;
        private Vector3 pushVelocity;
        private float pushDistance;
        private float pushElapsed;
        private Vector3 knockbackDirection;
        private float knockbackDistance;
        private float knockbackDuration;
        private float knockbackElapsed;
        private bool movementConsumedPush;
        private readonly Dictionary<EntityId, float> lastPushTimeByEntity = new Dictionary<EntityId, float>();

        public bool IsBeingKnockedBack => knockbackDistance > 0.0001f && knockbackDirection != Vector3.zero;

        private void Awake()
        {
            entity = GetComponent<PlayerEntity>();
            characterController = GetComponent<CharacterController>();
            if (entity != null)
                entity.CachedCollisionPush = this;
        }

        private void OnDisable()
        {
            ClearKnockback();
        }

        private void OnDestroy()
        {
            if (entity != null && ReferenceEquals(entity.CachedCollisionPush, this))
                entity.CachedCollisionPush = null;
        }

        private void Update()
        {
            if (entity != null && entity.IsRemoteNetworkPlayer)
            {
                movementConsumedPush = false;
                return;
            }

            if (!movementConsumedPush && characterController != null && characterController.enabled)
            {
                Vector3 displacement = ConsumePushDisplacement(Time.deltaTime);
                pushVelocity = Time.deltaTime > 0f ? displacement / Time.deltaTime : Vector3.zero;
                if (displacement.sqrMagnitude > 0f)
                    characterController.Move(displacement);
            }

            movementConsumedPush = false;
        }

        /// <summary>Combines a movement controller's velocity with this entity's shared, eased push.</summary>
        public Vector3 GetPlanarVelocityWithPush(Vector3 movementVelocity, float deltaTime)
        {
            movementConsumedPush = true;
            if (deltaTime <= 0f)
            {
                pushVelocity = Vector3.zero;
                return movementVelocity;
            }

            Vector3 displacement = ConsumePushDisplacement(deltaTime);
            pushVelocity = displacement / deltaTime;
            if (displacement.sqrMagnitude < 0.000001f)
                return movementVelocity;

            Vector3 direction = displacement.normalized;
            float velocityAgainstPush = Vector3.Dot(movementVelocity, direction);
            if (velocityAgainstPush < 0f)
                movementVelocity -= direction * velocityAgainstPush;

            return movementVelocity + pushVelocity;
        }

        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (hit.collider == null || entity == null || !entity.CollisionEnabled)
                return;

            if (!PlayerEntity.TryGetEntityByCollider(hit.collider, out PlayerEntity otherEntity))
            {
                if (hit.collider is TerrainCollider || hit.gameObject.isStatic)
                    return;
                otherEntity = hit.collider.GetComponentInParent<PlayerEntity>();
            }
            if (otherEntity == null || otherEntity == entity || !otherEntity.CollisionEnabled)
                return;

            Vector3 pushDirection = otherEntity.transform.position - transform.position;
            pushDirection.y = 0f;
            if (pushDirection.sqrMagnitude < 0.0001f)
            {
                pushDirection = -hit.normal;
                pushDirection.y = 0f;
            }
            if (pushDirection.sqrMagnitude < 0.0001f)
                return;
            pushDirection.Normalize();

            Vector3 sourceVelocity = entity.PlanarVelocity + pushVelocity;
            float impactSpeed = Vector3.Dot(sourceVelocity, pushDirection);
            if (impactSpeed <= 0.1f && hit.moveLength > 0f && Time.deltaTime > 0f)
            {
                Vector3 hitMoveDirection = hit.moveDirection;
                hitMoveDirection.y = 0f;
                if (hitMoveDirection.sqrMagnitude > 0.0001f)
                {
                    float estimatedSpeed = hit.moveLength / Time.deltaTime;
                    impactSpeed = estimatedSpeed * Vector3.Dot(hitMoveDirection.normalized, pushDirection);
                }
            }
            if (impactSpeed <= 0.1f)
                return;

            EntityId otherId = otherEntity.GetEntityId();
            float now = Time.time;
            if (lastPushTimeByEntity.TryGetValue(otherId, out float previousPushTime) &&
                now - previousPushTime < pushCooldown)
                return;

            lastPushTimeByEntity[otherId] = now;
            float speed = Mathf.Min(impactSpeed * pushMultiplier, maxPushSpeed);

            PlayerCollisionPush otherPush = otherEntity.CachedCollisionPush;
            if (otherPush == null)
            {
                otherPush = otherEntity.gameObject.AddComponent<PlayerCollisionPush>();
                otherEntity.CachedCollisionPush = otherPush;
            }
            otherPush.ApplyPush(pushDirection, speed);
        }

        /// <summary>Áp dụng lực đẩy lùi mượt từ đòn đánh hoặc kỹ năng theo hướng phẳng, quãng đường và thời lượng chỉ định.</summary>
        public void ApplyKnockback(Vector3 direction, float distance, float duration = 0.22f)
        {
            if (entity == null) entity = GetComponent<PlayerEntity>();
            if (characterController == null) characterController = GetComponent<CharacterController>();
            if (distance <= 0.0001f || direction.sqrMagnitude < 0.0001f)
                return;
            if (entity != null && (!entity.IsAlive || entity.IsInvulnerable))
                return;

            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
                return;
            direction.Normalize();

            float safeDuration = Mathf.Max(0.04f, duration);
            Vector3 remaining = Vector3.zero;
            if (knockbackDistance > 0.0001f && knockbackDuration > 0.0001f)
            {
                float prevProgress = Mathf.Clamp01(knockbackElapsed / knockbackDuration);
                float remainingFraction = 1f - EaseOutQuad(prevProgress);
                remaining = knockbackDirection * (knockbackDistance * remainingFraction);
            }

            Vector3 combined = remaining + direction * distance;
            float maxCombined = Mathf.Max(distance * 1.5f, knockbackDistance);
            if (combined.magnitude > maxCombined)
                combined = combined.normalized * maxCombined;

            knockbackDistance = combined.magnitude;
            knockbackDirection = knockbackDistance > 0.0001f ? combined / knockbackDistance : Vector3.zero;
            knockbackDuration = safeDuration;
            knockbackElapsed = 0f;
        }

        /// <summary>Xóa lực đẩy lùi kỹ năng đang hoạt động.</summary>
        public void ClearKnockback()
        {
            knockbackDirection = Vector3.zero;
            knockbackDistance = 0f;
            knockbackDuration = 0f;
            knockbackElapsed = 0f;
        }

        /// <summary>Hỗ trợ EditMode test cập nhật bước đẩy lùi khi không có vòng lặp Update.</summary>
        public Vector3 StepPushForTest(float deltaTime)
        {
            if (characterController == null) characterController = GetComponent<CharacterController>();
            Vector3 displacement = ConsumePushDisplacement(deltaTime);
            pushVelocity = deltaTime > 0f ? displacement / deltaTime : Vector3.zero;
            if (displacement.sqrMagnitude > 0f && characterController != null && characterController.enabled)
                characterController.Move(displacement);
            return displacement;
        }

        private void ApplyPush(Vector3 direction, float speed)
        {
            if (entity == null || !entity.CollisionEnabled || speed <= 0f || direction.sqrMagnitude < 0.0001f)
                return;

            direction.y = 0f;
            direction.Normalize();

            float duration = Mathf.Max(0.05f, pushDuration);
            float progress = Mathf.Clamp01(pushElapsed / duration);
            float remainingFraction = 1f - SmoothProgress(progress);
            Vector3 remaining = pushDirection * pushDistance * remainingFraction;
            Vector3 incoming = direction * speed * duration * 0.5f;
            Vector3 combined = Vector3.ClampMagnitude(remaining + incoming, maxPushSpeed * duration * 0.5f);

            pushDistance = combined.magnitude;
            pushDirection = pushDistance > 0.0001f ? combined / pushDistance : Vector3.zero;
            pushElapsed = 0f;
        }

        private Vector3 ConsumePushDisplacement(float deltaTime)
        {
            if (deltaTime <= 0f)
                return Vector3.zero;

            return ConsumeCollisionPushDisplacement(deltaTime) + ConsumeKnockbackDisplacement(deltaTime);
        }

        private Vector3 ConsumeCollisionPushDisplacement(float deltaTime)
        {
            if (pushDistance <= 0.0001f || pushDirection == Vector3.zero)
                return Vector3.zero;

            float duration = Mathf.Max(0.05f, pushDuration);
            float previousProgress = Mathf.Clamp01(pushElapsed / duration);
            pushElapsed = Mathf.Min(pushElapsed + deltaTime, duration);
            float currentProgress = Mathf.Clamp01(pushElapsed / duration);

            float previousDistance = SmoothProgress(previousProgress) * pushDistance;
            float currentDistance = SmoothProgress(currentProgress) * pushDistance;
            Vector3 displacement = pushDirection * (currentDistance - previousDistance);

            if (pushElapsed >= duration)
            {
                pushDirection = Vector3.zero;
                pushDistance = 0f;
                pushElapsed = 0f;
            }

            return displacement;
        }

        private Vector3 ConsumeKnockbackDisplacement(float deltaTime)
        {
            if (knockbackDistance <= 0.0001f || knockbackDirection == Vector3.zero)
                return Vector3.zero;

            if (entity != null && !entity.IsAlive)
            {
                ClearKnockback();
                return Vector3.zero;
            }

            float duration = Mathf.Max(0.04f, knockbackDuration);
            float previousProgress = Mathf.Clamp01(knockbackElapsed / duration);
            knockbackElapsed = Mathf.Min(knockbackElapsed + deltaTime, duration);
            float currentProgress = Mathf.Clamp01(knockbackElapsed / duration);

            float previousDistance = EaseOutQuad(previousProgress) * knockbackDistance;
            float currentDistance = EaseOutQuad(currentProgress) * knockbackDistance;
            Vector3 displacement = knockbackDirection * (currentDistance - previousDistance);

            if (knockbackElapsed >= duration)
            {
                ClearKnockback();
            }

            return displacement;
        }

        private static float SmoothProgress(float progress)
        {
            return progress * progress * (3f - 2f * progress);
        }

        private static float EaseOutQuad(float progress)
        {
            float inv = 1f - progress;
            return 1f - inv * inv;
        }
    }
}
