using System;
using UnityEngine;
using Game.Entity.Player;

namespace Game.Champions.Hsin
{
    /// <summary>
    /// Đạn vật lý của chiêu E (Spell2) của Hsin:
    /// bay theo đường cong Bezier bậc 3 uốn lượn ngẫu nhiên tới mục tiêu, mang theo VFX Spell2 lặp liên tục,
    /// gây 35% AD sát thương vật lý khi chạm mục tiêu rồi tự hủy.
    /// </summary>
    public sealed class HsinSpell2MagicProjectile : MonoBehaviour
    {
        private PlayerEntity caster;
        private IAimAssistTarget target;
        private Vector3 startPos;
        private Vector3 lastKnownTargetPos;
        private Vector3 controlOffset1Local; // (right, up, forwardRatio)
        private Vector3 controlOffset2Local; // (right, up, forwardRatio)
        private float duration = 0.65f;
        private float elapsed;
        private float adRatio = 0.35f;
        private float hitDistance = 0.35f;
        private bool initialized;
        private bool completed;
        private Action<HsinSpell2MagicProjectile> returnToPool;
        private HsinContinuousOverlapAudio cachedOverlapAudio;

        internal GameObject PoolPrefabKey { get; set; }
        internal HsinContinuousOverlapAudio CachedOverlapAudio
        {
            get => cachedOverlapAudio;
            set => cachedOverlapAudio = value;
        }

        private void Awake()
        {
            cachedOverlapAudio = GetComponent<HsinContinuousOverlapAudio>();
        }

        public bool IsCompleted => completed;
        public float Progress => duration > 0f ? Mathf.Clamp01(elapsed / duration) : 1f;
        public Vector3 ControlPoint1World { get; private set; }
        public Vector3 ControlPoint2World { get; private set; }
        public IAimAssistTarget Target => target;

        public event Action<HsinSpell2MagicProjectile, Vector3, int> Impacted;

        public void Initialize(
            PlayerEntity sourceCaster,
            IAimAssistTarget targetRef,
            Vector3 spawnWorldPos,
            float flightDuration,
            float physicalAdRatio,
            Vector3 randomOffset1,
            Vector3 randomOffset2,
            Action<HsinSpell2MagicProjectile> poolReturnCallback = null)
        {
            caster = sourceCaster;
            target = targetRef;
            startPos = spawnWorldPos;
            lastKnownTargetPos = ResolveTargetPosition(spawnWorldPos + Vector3.forward * 5f);
            controlOffset1Local = randomOffset1;
            controlOffset2Local = randomOffset2;
            duration = Mathf.Max(0.15f, flightDuration);
            adRatio = Mathf.Max(0f, physicalAdRatio);
            returnToPool = poolReturnCallback;
            elapsed = 0f;
            completed = false;
            initialized = true;

            transform.position = startPos;
            ComputeControlPoints(lastKnownTargetPos, out Vector3 p1, out Vector3 p2);
            ControlPoint1World = p1;
            ControlPoint2World = p2;
        }

        private void Update()
        {
            if (!initialized || completed)
                return;

            Step(Time.deltaTime);
        }

        /// <summary>Cập nhật vị trí Bezier từng bước (hỗ trợ cả PlayMode và EditMode test).</summary>
        public void Step(float deltaTime)
        {
            if (!initialized || completed)
                return;

            float dt = Mathf.Max(0f, deltaTime);
            elapsed += dt;

            Vector3 endPos = ResolveTargetPosition(lastKnownTargetPos);
            lastKnownTargetPos = endPos;

            ComputeControlPoints(endPos, out Vector3 p1, out Vector3 p2);
            ControlPoint1World = p1;
            ControlPoint2World = p2;

            float t = Mathf.Clamp01(elapsed / duration);
            Vector3 nextPos = EvaluateCubicBezier(startPos, p1, p2, endPos, t);
            Vector3 moveDelta = nextPos - transform.position;
            if (moveDelta.sqrMagnitude > 0.00001f)
            {
                transform.rotation = Quaternion.LookRotation(moveDelta.normalized, Vector3.up);
            }
            transform.position = nextPos;

            if (t >= 1f || Vector3.Distance(nextPos, endPos) <= hitDistance)
            {
                CompleteImpact(endPos);
            }
        }

        private void ComputeControlPoints(Vector3 endPos, out Vector3 p1, out Vector3 p2)
        {
            Vector3 chord = endPos - startPos;
            float dist = chord.magnitude;
            Vector3 forward = dist > 0.001f ? chord / dist : transform.forward;
            if (forward.sqrMagnitude < 0.001f)
                forward = Vector3.forward;

            Vector3 right = Vector3.Cross(Vector3.up, forward);
            if (right.sqrMagnitude < 0.001f)
                right = Vector3.right;
            else
                right.Normalize();

            Vector3 up = Vector3.Cross(forward, right).normalized;

            float f1 = Mathf.Clamp(controlOffset1Local.z, 0.15f, 0.55f);
            float f2 = Mathf.Clamp(controlOffset2Local.z, 0.45f, 0.88f);
            p1 = startPos + forward * (dist * f1) + right * controlOffset1Local.x + up * controlOffset1Local.y;
            p2 = startPos + forward * (dist * f2) + right * controlOffset2Local.x + up * controlOffset2Local.y;
        }

        private Vector3 ResolveTargetPosition(Vector3 fallback)
        {
            if (target == null)
                return fallback;
            if (target is UnityEngine.Object uo && uo == null)
                return fallback;
            if (target.TargetTransform == null)
                return fallback;
            return target.AimWorldPosition;
        }

        private void CompleteImpact(Vector3 impactPos)
        {
            if (completed)
                return;
            completed = true;

            StopAttachedChakramAudio();

            int appliedDamage = 0;
            if (caster != null && target is PlayerEntity targetEntity && targetEntity != null && targetEntity.IsAlive)
            {
                int fallbackDamage = Mathf.Max(0, Mathf.RoundToInt(caster.Stats.ad * adRatio));
                int rawDamage = caster.CalculateAbilityDamage("spell2", out PlayerDamageType dmgType, PlayerDamageType.Physical, fallbackDamage);
                if (rawDamage > 0)
                {
                    appliedDamage = targetEntity.ApplyDamage(rawDamage, caster, "Spell2", dmgType, hitPosition: impactPos);
                }
            }

            Impacted?.Invoke(this, impactPos, appliedDamage);
            Impacted = null;

            VfxPool.ReleaseChildren(transform);

            if (Application.isPlaying)
            {
                if (returnToPool != null)
                {
                    initialized = false;
                    caster = null;
                    target = null;
                    Action<HsinSpell2MagicProjectile> callback = returnToPool;
                    returnToPool = null;
                    callback(this);
                }
                else
                {
                    Destroy(gameObject);
                }
            }
            else
            {
                DestroyImmediate(gameObject);
            }
        }

        private void OnDestroy()
        {
            StopAttachedChakramAudio();
            VfxPool.ReleaseChildren(transform);
        }

        private void StopAttachedChakramAudio()
        {
            if (cachedOverlapAudio != null)
                cachedOverlapAudio.StopPlayback();
        }

        public static Vector3 EvaluateCubicBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float u = 1f - t;
            float tt = t * t;
            float uu = u * u;
            float uuu = uu * u;
            float ttt = tt * t;
            return (uuu * p0) + (3f * uu * t * p1) + (3f * u * tt * p2) + (ttt * p3);
        }
    }

    /// <summary>
    /// Đạn phép chiêu R (Spell3) của Hsin:
    /// bay từ vị trí vũ khí tới mục tiêu; khi trúng phát VFX Spell3-Hit,
    /// làm choáng 1.25s và gây 225% AD sát thương phép cho mọi mục tiêu địch trong bán kính 1.5m quanh vị trí trúng.
    /// </summary>
    public sealed class HsinSpell3Projectile : MonoBehaviour
    {
        private PlayerEntity caster;
        private IAimAssistTarget target;
        private Vector3 lastKnownTargetPos;
        private float speed = 24f;
        private float hitDistance = 0.45f;
        private float maxLifetime = 5f;
        private float elapsed;
        private Action<Vector3> onImpact;
        private Action<Vector3, HsinSpell3Projectile> onImpactWithSelf;
        private Action<HsinSpell3Projectile> returnToPool;
        private bool initialized;
        private bool completed;

        public bool IsCompleted => completed;
        public IAimAssistTarget Target => target;

        public void Initialize(
            PlayerEntity sourceCaster,
            IAimAssistTarget targetRef,
            Vector3 spawnWorldPos,
            float projectileSpeed,
            Action<Vector3> impactCallback,
            Action<HsinSpell3Projectile> poolReturnCallback = null)
        {
            onImpact = impactCallback;
            onImpactWithSelf = null;
            InitializeCommon(sourceCaster, targetRef, spawnWorldPos, projectileSpeed, poolReturnCallback);
        }

        internal void InitializeWithSelfCallback(
            PlayerEntity sourceCaster,
            IAimAssistTarget targetRef,
            Vector3 spawnWorldPos,
            float projectileSpeed,
            Action<Vector3, HsinSpell3Projectile> impactCallback,
            Action<HsinSpell3Projectile> poolReturnCallback = null)
        {
            onImpact = null;
            onImpactWithSelf = impactCallback;
            InitializeCommon(sourceCaster, targetRef, spawnWorldPos, projectileSpeed, poolReturnCallback);
        }

        private void InitializeCommon(
            PlayerEntity sourceCaster,
            IAimAssistTarget targetRef,
            Vector3 spawnWorldPos,
            float projectileSpeed,
            Action<HsinSpell3Projectile> poolReturnCallback)
        {
            caster = sourceCaster;
            target = targetRef;
            speed = Mathf.Max(2f, projectileSpeed);
            returnToPool = poolReturnCallback;
            lastKnownTargetPos = ResolveTargetPosition(spawnWorldPos + Vector3.forward * 6f);
            elapsed = 0f;
            completed = false;
            initialized = true;

            transform.position = spawnWorldPos;
            Vector3 initialDir = lastKnownTargetPos - spawnWorldPos;
            if (initialDir.sqrMagnitude > 0.0001f)
                transform.rotation = Quaternion.LookRotation(initialDir.normalized, Vector3.up);
        }

        private void Update()
        {
            if (!initialized || completed)
                return;

            Step(Time.deltaTime);
        }

        public void Step(float deltaTime)
        {
            if (!initialized || completed)
                return;

            float dt = Mathf.Max(0f, deltaTime);
            elapsed += dt;

            Vector3 dest = ResolveTargetPosition(lastKnownTargetPos);
            lastKnownTargetPos = dest;

            Vector3 toDest = dest - transform.position;
            float dist = toDest.magnitude;
            float maxStep = speed * dt;

            if (dist <= hitDistance || dist <= maxStep || elapsed >= maxLifetime)
            {
                transform.position = dest;
                CompleteImpact(dest);
                return;
            }

            Vector3 dir = toDest / dist;
            transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            transform.position += dir * maxStep;
        }

        private Vector3 ResolveTargetPosition(Vector3 fallback)
        {
            if (target == null)
                return fallback;
            if (target is UnityEngine.Object uo && uo == null)
                return fallback;
            if (target.TargetTransform == null)
                return fallback;
            return target.AimWorldPosition;
        }

        private void CompleteImpact(Vector3 impactPos)
        {
            if (completed)
                return;
            completed = true;

            onImpact?.Invoke(impactPos);
            onImpact = null;
            onImpactWithSelf?.Invoke(impactPos, this);
            onImpactWithSelf = null;

            VfxPool.ReleaseChildren(transform);

            if (Application.isPlaying)
            {
                if (returnToPool != null)
                {
                    initialized = false;
                    caster = null;
                    target = null;
                    Action<HsinSpell3Projectile> callback = returnToPool;
                    returnToPool = null;
                    callback(this);
                }
                else
                {
                    Destroy(gameObject);
                }
            }
            else
            {
                DestroyImmediate(gameObject);
            }
        }

        private void OnDestroy()
        {
            VfxPool.ReleaseChildren(transform);
        }
    }

    /// <summary>
    /// Giúp VFX (như Spell3-Trails) bám theo vị trí một xương trên rig ở world space
    /// mà KHÔNG bị kế thừa scale phóng đại (ví dụ 100x) từ hierarchy của xương FBX.
    /// </summary>
    public sealed class HsinTransformFollower : MonoBehaviour
    {
        private Transform target;
        private bool matchRotation;
        private Quaternion rotationOffset = Quaternion.identity;

        public Transform Target => target;

        public void Follow(Transform followTarget, bool followRotation = false, Quaternion localRotationOffset = default)
        {
            target = followTarget;
            matchRotation = followRotation;
            bool isZeroQuat = localRotationOffset.x == 0f
                && localRotationOffset.y == 0f
                && localRotationOffset.z == 0f
                && localRotationOffset.w == 0f;
            rotationOffset = isZeroQuat ? Quaternion.identity : localRotationOffset;
            SyncNow();
        }

        public void ClearTarget()
        {
            target = null;
        }

        private void LateUpdate()
        {
            SyncNow();
        }

        private void OnDisable()
        {
            target = null;
        }

        public void SyncNow()
        {
            if (target == null)
                return;
            transform.position = target.position;
            if (matchRotation)
                transform.rotation = target.rotation * rotationOffset;
        }
    }
}
