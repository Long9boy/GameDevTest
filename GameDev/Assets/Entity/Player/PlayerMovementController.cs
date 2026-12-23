using UnityEngine;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Game.Entity.Player
{
    /// <summary>Default shared WASD movement for player entities without champion-specific locomotion.</summary>
    [DefaultExecutionOrder(-100)]
    [RequireComponent(typeof(PlayerEntity))]
    [RequireComponent(typeof(CharacterController))]
    public sealed class PlayerMovementController : MonoBehaviour, IBotLocomotionDriver
    {
        [Header("Movement")]
        [SerializeField, Min(0f)] private float acceleration = 20f;
        [SerializeField, Min(0f)] private float deceleration = 12f;
        [SerializeField, Min(0f)] private float gravity = -15f;
        [SerializeField, Min(0f)] private float jumpHeight = 1.2f;
        [SerializeField] private bool toggleWalk = true;
        [SerializeField, Min(0f)] private float rotationSpeed = 720f;

        private PlayerEntity entity;
        private PlayerCollisionPush collisionPush;
        private PlayerStamina stamina;
        private CharacterController characterController;
        private Transform cameraTransform;
        private Vector3 lastMoveDirection;
        private float currentSpeed;
        private float verticalVelocity = -2f;
        private bool walkToggled;
        private bool hasBotControlInput;
        private BotMovementCommand botControlInput;

        public bool IsBotLocomotionActive => isActiveAndEnabled;
        public bool IsBotSwimming => false;
        public bool IsBotDead => entity != null && !entity.IsAlive;
        public bool IsBotMovementTemporarilyPaused => false;

        public void SetBotMovementCommand(BotMovementCommand command)
        {
            hasBotControlInput = true;
            botControlInput = command;
        }

        public void ClearBotMovementCommand()
        {
            hasBotControlInput = false;
            botControlInput = default;
        }

        private void Awake()
        {
            entity = GetComponent<PlayerEntity>();
            collisionPush = GetComponent<PlayerCollisionPush>();
            stamina = GetComponent<PlayerStamina>();
            if (stamina == null && entity != null)
                stamina = gameObject.AddComponent<PlayerStamina>();
            characterController = GetComponent<CharacterController>();
            if (Camera.main != null)
                cameraTransform = Camera.main.transform;
        }

        private void OnDisable()
        {
            ClearBotMovementCommand();
        }

        private void Update()
        {
            if (characterController == null || !characterController.enabled || Time.deltaTime <= 0f)
                return;
            if (entity == null || entity.IsRemoteNetworkPlayer)
                return;

            Vector2 input = Vector2.zero;
            bool sprintHeld = false;
            bool walkHeld = false;
            bool walkPressed = false;
            bool jumpPressed = false;
            bool dashPressed = false;
            bool useWorldMove = false;
            Vector3 worldMoveDir = Vector3.zero;
            bool hasFacingOverride = false;
            Vector3 facingDir = Vector3.zero;

            if (entity.IsLocalPlayer)
            {
                ReadInput(out input, out sprintHeld, out walkHeld, out walkPressed, out jumpPressed, out dashPressed);
                if (MatchManager.IsInputBlocked || entity.IsSpawnControlLocked || entity.IsStunned || !entity.IsAlive)
                {
                    input = Vector2.zero;
                    sprintHeld = false;
                    walkHeld = false;
                    walkPressed = false;
                    jumpPressed = false;
                    dashPressed = false;
                    if (entity.IsStunned)
                        entity.AimAssist?.CancelPendingApproach();
                }
            }
            else if (hasBotControlInput
                && entity.IsAlive
                && !entity.IsStunned
                && !entity.IsSpawnControlLocked
                && !MatchManager.IsMatchLoading
                && (MatchManager.Instance == null || !MatchManager.Instance.isGameOver))
            {
                useWorldMove = true;
                worldMoveDir = botControlInput.WorldMoveDirection;
                worldMoveDir.y = 0f;
                if (worldMoveDir.sqrMagnitude > 1f)
                    worldMoveDir.Normalize();
                sprintHeld = botControlInput.Sprint;
                walkHeld = botControlInput.Walk;
                jumpPressed = botControlInput.JumpPressed;
                hasFacingOverride = botControlInput.HasFacingOverride;
                facingDir = botControlInput.FacingDirection;
                botControlInput.JumpPressed = false;
            }

            if (toggleWalk && entity.IsLocalPlayer)
            {
                if (walkPressed)
                    walkToggled = !walkToggled;
                // Shift (bấm hoặc giữ) hủy chế độ đi bộ, quay lại Run; xử lý sau Ctrl nên Shift thắng nếu bấm cùng lúc.
                if (sprintHeld)
                    walkToggled = false;
                walkHeld = walkToggled || walkHeld;
            }

            Vector3 moveDirection = useWorldMove
                ? (worldMoveDir.sqrMagnitude > 0.001f ? worldMoveDir.normalized : Vector3.zero)
                : CameraRelative(input);

            if (dashPressed && stamina != null)
            {
                Vector3 dashDir = moveDirection.sqrMagnitude > 0.001f ? moveDirection : transform.forward;
                if (stamina.TryStartDash(dashDir, out Vector3 resolved))
                {
                    walkToggled = false;
                    lastMoveDirection = resolved;
                    transform.rotation = Quaternion.LookRotation(resolved, Vector3.up);
                }
            }

            if (stamina != null && stamina.IsDashing)
            {
                stamina.Tick(Time.deltaTime, false);
                lastMoveDirection = stamina.DashDirection;
                currentSpeed = entity.Stats.sprintSpeed * stamina.DashSpeedMultiplier;
                if (characterController.isGrounded)
                {
                    if (verticalVelocity < 0f) verticalVelocity = -2f;
                }
                else
                {
                    verticalVelocity += gravity * Time.deltaTime;
                }
                Vector3 dashPlanar = lastMoveDirection * currentSpeed;
                entity.SetPlanarVelocity(dashPlanar);
                if (collisionPush == null) collisionPush = GetComponent<PlayerCollisionPush>();
                Vector3 dashVel = collisionPush != null
                    ? collisionPush.GetPlanarVelocityWithPush(dashPlanar, Time.deltaTime)
                    : dashPlanar;
                characterController.Move((dashVel + Vector3.up * verticalVelocity) * Time.deltaTime);
                return;
            }

            bool isExhausted = stamina != null && stamina.IsSystemActive && stamina.IsExhausted;
            bool isSprintingNow = moveDirection.sqrMagnitude > 0.001f && sprintHeld && !isExhausted && (stamina == null || stamina.CanSprint);
            stamina?.Tick(Time.deltaTime, isSprintingNow);
            isExhausted = stamina != null && stamina.IsSystemActive && stamina.IsExhausted;
            if (isExhausted)
            {
                sprintHeld = false;
                walkHeld = true;
            }
            else if (!isSprintingNow)
            {
                sprintHeld = false;
            }
            PlayerAimAssist aimAssist = entity.AimAssist;
            bool isAutoApproaching = false;

            if (aimAssist != null && aimAssist.IsApproachingTarget)
            {
                if (jumpPressed)
                {
                    aimAssist.CancelPendingApproach();
                }
                else if (moveDirection.sqrMagnitude > 0.001f)
                {
                    if (aimAssist.TryGetAutoApproachDirection(out Vector3 toTargetDir)
                        && Vector3.Dot(moveDirection, toTargetDir) < 0.35f)
                    {
                        aimAssist.CancelPendingApproach();
                    }
                }
                else if (aimAssist.TryGetAutoApproachDirection(out Vector3 approachDir))
                {
                    moveDirection = approachDir;
                    isAutoApproaching = true;
                }
            }

            if (moveDirection.sqrMagnitude > 0.001f)
            {
                lastMoveDirection = moveDirection.normalized;
                Quaternion targetRotation = Quaternion.LookRotation(lastMoveDirection, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRotation, rotationSpeed * Time.deltaTime);
            }
            else if (hasFacingOverride)
            {
                facingDir.y = 0f;
                if (facingDir.sqrMagnitude > 0.001f)
                {
                    Quaternion targetRotation = Quaternion.LookRotation(facingDir.normalized, Vector3.up);
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRotation, rotationSpeed * Time.deltaTime);
                }
            }

            float targetSpeed = 0f;
            if (moveDirection.sqrMagnitude > 0.001f)
            {
                if (sprintHeld) targetSpeed = entity.Stats.sprintSpeed;
                else if (!isAutoApproaching && walkHeld) targetSpeed = entity.Stats.walkSpeed;
                else targetSpeed = entity.Stats.moveSpeed;
            }

            float rate = targetSpeed > currentSpeed ? acceleration : deceleration;
            currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, rate * Time.deltaTime);

            if (characterController.isGrounded)
            {
                if (verticalVelocity < 0f)
                    verticalVelocity = -2f;
                if (jumpPressed)
                    verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
            }
            else
            {
                verticalVelocity += gravity * Time.deltaTime;
            }

            Vector3 planarVelocity = lastMoveDirection * currentSpeed;
            entity.SetPlanarVelocity(planarVelocity);
            if (collisionPush == null) collisionPush = GetComponent<PlayerCollisionPush>();
            Vector3 movementVelocity = collisionPush != null
                ? collisionPush.GetPlanarVelocityWithPush(planarVelocity, Time.deltaTime)
                : planarVelocity;
            characterController.Move((movementVelocity + Vector3.up * verticalVelocity) * Time.deltaTime);
        }

        private Vector3 CameraRelative(Vector2 input)
        {
            if (input.sqrMagnitude < 0.001f)
                return Vector3.zero;

            if (cameraTransform == null && Camera.main != null)
                cameraTransform = Camera.main.transform;

            if (cameraTransform == null)
                return new Vector3(input.x, 0f, input.y).normalized;

            Vector3 forward = cameraTransform.forward;
            Vector3 right = cameraTransform.right;
            forward.y = 0f;
            right.y = 0f;
            forward.Normalize();
            right.Normalize();
            return (forward * input.y + right * input.x).normalized;
        }

        private static void ReadInput(
            out Vector2 move,
            out bool sprintHeld,
            out bool walkHeld,
            out bool walkPressed,
            out bool jumpPressed,
            out bool dashPressed)
        {
            move = Vector2.zero;
            sprintHeld = false;
            walkHeld = false;
            walkPressed = false;
            jumpPressed = false;
            dashPressed = false;

#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) move.y += 1f;
                if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) move.y -= 1f;
                if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) move.x -= 1f;
                if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) move.x += 1f;
                sprintHeld = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
                walkHeld = keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed;
                walkPressed = keyboard.leftCtrlKey.wasPressedThisFrame || keyboard.rightCtrlKey.wasPressedThisFrame;
                jumpPressed = keyboard.spaceKey.wasPressedThisFrame;
            }
            if (Mouse.current != null)
            {
                dashPressed = Mouse.current.rightButton.wasPressedThisFrame;
            }
#endif

            try
            {
                if (move == Vector2.zero)
                {
                    float horizontal = Input.GetAxisRaw("Horizontal");
                    float vertical = Input.GetAxisRaw("Vertical");
                    if (Mathf.Abs(horizontal) > 0.05f || Mathf.Abs(vertical) > 0.05f)
                        move = new Vector2(horizontal, vertical);
                }

                sprintHeld |= Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                walkHeld |= Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                walkPressed |= Input.GetKeyDown(KeyCode.LeftControl) || Input.GetKeyDown(KeyCode.RightControl);
                jumpPressed |= Input.GetKeyDown(KeyCode.Space);
                dashPressed |= Input.GetMouseButtonDown(1);
            }
            catch
            {
                // The legacy input backend may be disabled; Input System values above remain valid.
            }
        }
    }
}
