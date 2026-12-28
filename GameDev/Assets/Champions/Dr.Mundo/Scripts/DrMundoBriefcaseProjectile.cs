using Game.Entity.Player;
using UnityEngine;

namespace Game.Champions.DrMundo
{
    /// <summary>
    /// Chiếc cặp giám đốc xoay tròn được ném ra từ chiêu Q (Infected Bonesaw / Briefcase Throw) của Dr. Mundo.
    /// Bay thẳng theo hướng ngắm, gây sát thương phép + làm choáng ngắn + hồi máu cho Mundo khi trúng mục tiêu.
    /// </summary>
    public sealed class DrMundoBriefcaseProjectile : MonoBehaviour
    {
        [Header("Motion")]
        [SerializeField] private float speed = 22f;
        [SerializeField] private float maxDistance = 14.5f;
        [SerializeField] private float hitRadius = 0.72f;
        [SerializeField] private float spinSpeedDeg = 960f;
        [SerializeField] private LayerMask obstacleMask = ~0;

        private PlayerEntity _owner;
        private DrMundoBattleController _controller;
        private Vector3 _direction = Vector3.forward;
        private int _damage;
        private PlayerDamageType _damageType = PlayerDamageType.Magical;
        private float _stunDuration = 0.45f;
        private int _healOnHit;
        private float _traveled;
        private bool _launched;
        private bool _impacted;
        private Transform _visualSpinTarget;

        public void Launch(
            PlayerEntity owner,
            DrMundoBattleController controller,
            Vector3 direction,
            float travelSpeed,
            float range,
            int rawDamage,
            PlayerDamageType damageType,
            float stunDuration,
            int healOnHitAmount)
        {
            _owner = owner;
            _controller = controller;
            direction.y = 0f;
            _direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : transform.forward;
            speed = Mathf.Max(4f, travelSpeed);
            maxDistance = Mathf.Max(2f, range);
            _damage = Mathf.Max(1, rawDamage);
            _damageType = damageType;
            _stunDuration = Mathf.Max(0f, stunDuration);
            _healOnHit = Mathf.Max(0, healOnHitAmount);
            _traveled = 0f;
            _impacted = false;
            _launched = true;

            transform.rotation = Quaternion.LookRotation(_direction, Vector3.up);
            _visualSpinTarget = transform.childCount > 0 ? transform.GetChild(0) : transform;
        }

        private void Update()
        {
            if (!_launched || _impacted)
                return;

            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            float step = speed * dt;
            Vector3 pos = transform.position;

            // Spin briefcase visually around forward/up axis
            if (_visualSpinTarget != null)
            {
                _visualSpinTarget.Rotate(Vector3.up, spinSpeedDeg * dt, Space.Self);
            }

            // 1. Check enemy entities along segment using SphereCast + overlap
            if (CheckEntityHit(pos, step, out PlayerEntity hitEnemy, out Vector3 hitPoint))
            {
                HandleEnemyHit(hitEnemy, hitPoint);
                return;
            }

            // 2. Check world obstacle collision (ignore triggers, ground planes below, and own colliders)
            if (Physics.SphereCast(pos, hitRadius * 0.45f, _direction, out RaycastHit envHit, step, obstacleMask, QueryTriggerInteraction.Ignore))
            {
                Collider col = envHit.collider;
                if (col != null && !IsOwnerOrEntityCollider(col) && envHit.normal.y < 0.65f)
                {
                    HandleGroundOrWallMiss(envHit.point);
                    return;
                }
            }

            transform.position = pos + _direction * step;
            _traveled += step;

            if (_traveled >= maxDistance)
            {
                HandleGroundOrWallMiss(transform.position);
            }
        }

        private bool CheckEntityHit(Vector3 origin, float step, out PlayerEntity bestTarget, out Vector3 bestPoint)
        {
            bestTarget = null;
            bestPoint = origin;
            float bestDistSq = float.MaxValue;

            Vector3 end = origin + _direction * step;
            var all = PlayerEntity.AllActiveEntities;
            for (int i = 0; i < all.Count; i++)
            {
                PlayerEntity candidate = all[i];
                if (candidate == null || candidate == _owner)
                    continue;
                if (!candidate.IsAlive || candidate.IsInvulnerable || candidate.IsSpawnHidden || !candidate.gameObject.activeInHierarchy)
                    continue;
                if (_owner != null && !_owner.IsHostileTo(candidate))
                    continue;

                Vector3 targetCenter = candidate.GetAimWorldPosition();
                // Horizontal capsule proximity check against segment [origin -> end]
                Vector3 seg = end - origin;
                seg.y = 0f;
                Vector3 toTarget = targetCenter - origin;
                toTarget.y = 0f;
                float segLenSq = seg.sqrMagnitude;
                float t = segLenSq > 0.00001f ? Mathf.Clamp01(Vector3.Dot(toTarget, seg) / segLenSq) : 0f;
                Vector3 closest = origin + seg * t;
                float dx = targetCenter.x - closest.x;
                float dz = targetCenter.z - closest.z;
                float horizDistSq = dx * dx + dz * dz;
                float heightDelta = Mathf.Abs(targetCenter.y - origin.y);
                float combinedRadius = hitRadius + 0.55f;

                if (horizDistSq <= combinedRadius * combinedRadius && heightDelta <= 2.1f)
                {
                    float dSq = (targetCenter - origin).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestTarget = candidate;
                        bestPoint = new Vector3(targetCenter.x, Mathf.Clamp(origin.y, targetCenter.y - 0.5f, targetCenter.y + 0.5f), targetCenter.z);
                    }
                }
            }

            return bestTarget != null;
        }

        private bool IsOwnerOrEntityCollider(Collider col)
        {
            if (col == null) return false;
            if (_owner != null && col.transform.root == _owner.transform.root)
                return true;
            if (PlayerEntity.TryGetEntityByCollider(col, out _))
                return true;
            return col.GetComponentInParent<PlayerEntity>() != null;
        }

        private void HandleEnemyHit(PlayerEntity target, Vector3 hitPoint)
        {
            _impacted = true;
            if (target != null && target.IsAlive)
            {
                target.ApplyDamage(_damage, _owner, "DrMundo.Q", _damageType, hitPosition: hitPoint);
                if (target.IsAlive && _stunDuration > 0.01f)
                    target.ApplyStun(_stunDuration, _owner, "DrMundo.Q");
            }

            if (_owner != null && _owner.IsAlive && _healOnHit > 0)
                _owner.Heal(_healOnHit);

            if (_controller != null)
                _controller.NotifyQProjectileHit(hitPoint, hitEnemy: true);

            Destroy(gameObject);
        }

        private void HandleGroundOrWallMiss(Vector3 endPoint)
        {
            _impacted = true;
            if (_controller != null)
                _controller.NotifyQProjectileHit(endPoint, hitEnemy: false);
            Destroy(gameObject);
        }
    }
}
