using System;
using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    [RequireComponent(typeof(CharacterController))]
    public partial class PlayerController : MonoBehaviour, IPlayerSimulation
    {
        [SerializeField] PlayerTuning tuning;
        [SerializeField] PlayerInputReader input;
        [SerializeField] GameObject cameraRig;      // SetLocal(false)이면 비활성화
        [SerializeField] Transform cameraTransform; // 이동 기준. 비어 있으면 Camera.main
        [SerializeField] Animator animator;
        [Tooltip("넉백을 일으키는 이동 장애물을 찾을 레이어 (C-09)")]
        [SerializeField] LayerMask obstacleMask = ~0;

        // 파라미터 이름을 바꾸면 서버 담당에게 알린다 (NetworkMecanimAnimator)
        static readonly int SpeedHash = Animator.StringToHash("Speed");
        static readonly int GroundedHash = Animator.StringToHash("Grounded");
        static readonly int JumpHash = Animator.StringToHash("Jump");
        static readonly int AirborneHash = Animator.StringToHash("Airborne");

        CharacterController cc;
        Vector3 horizontalVelocity;
        float verticalVelocity;
        // 이번 프레임 시작 때 세로 속도 (중력 더하기 전). 이동은 시작·끝 속도의 평균으로 해서 fps와 상관없이 점프 높이가 같게 (2026-12-03: 28fps에서 0.16m 낮아지던 문제)
        float verticalStartVelocity;
        float simTime;
        float lastGroundedTime = float.NegativeInfinity;
        float lastJumpPressedTime = float.NegativeInfinity;
        bool grounded;
        bool jumping;

        // C-07: 안 보이는 마법과 마지막으로 닿은 시간. 계속 닿아 있으면 갱신만 하고 다시 터뜨리지 않는다.
        const float InvisibleHitCooldown = 0.2f;
        const float LandingNormalY = 0.7f;
        readonly Dictionary<Collider, MagicVisibility> magicCache = new Dictionary<Collider, MagicVisibility>();
        readonly Dictionary<Collider, float> lastInvisibleContact = new Dictionary<Collider, float>();

        // C-08: 밟고 있는 이동 장애물. 다음 틱에 그 속도만큼 함께 옮긴다.
        readonly Dictionary<Collider, ClockDrivenObstacle> obstacleCache = new Dictionary<Collider, ClockDrivenObstacle>();
        ClockDrivenObstacle groundObstacle;

        // C-09: 이동 장애물에 맞았는지는 매 틱 몸 주변을 겹침 검사한다.
        // 장애물이 다가와서 부딪히는 경우는 OnControllerColliderHit가 불리지 않기 때문이다.
        const float HitProbePadding = 0.05f;
        const float MinObstacleSpeed = 0.2f;      // 이보다 느리면 정지 장애물로 보고 막기만 한다
        const float ObstacleHitCooldown = 0.3f;   // 같은 장애물에 다시 맞기까지
        const float KnockbackMinAirTime = 0.1f;
        readonly Collider[] hitBuffer = new Collider[8];
        readonly Dictionary<ClockDrivenObstacle, float> lastObstacleHit = new Dictionary<ClockDrivenObstacle, float>();
        Vector3 pushVelocity;
        Vector3 knockbackHorizontal;
        float knockbackStartTime;
        bool knockedBack;
        // 시소 등으로 높이 날아간 동안: 떨어지는 구간에서만 방향키로 착지점을 조금 옮길 수 있다 (0이면 조종 없음)
        float launchSteerSpeed;
        float launchSteerAccel;
        bool facingLocked; // C2-10: 밀려나는 동안 몸을 돌리지 않는다

        // C-10: 죽은 동안에는 시뮬레이션을 멈춘다. 부활은 PlayerRespawn이 Respawn()으로 한다.
        bool dead;

        // C2-09·10: 밀기. 미는 PC는 앞쪽 파트너를 찾아 RequestPush, 밀린 PC는 Pushed를 받아 다음 틱에 넉백한다
        static readonly List<PlayerController> all = new List<PlayerController>();
        public static IReadOnlyList<PlayerController> All => all; // 켜져 있는 플레이어 전부 (C2-11 파트너 화살표)
        static PlayerController offlinePushTarget; // 오프라인: Pushed에 대상이 없어서 마지막으로 민 대상을 기억한다
        IPlayerInteraction interaction;
        float lastPushTime = float.NegativeInfinity;
        bool pushedPending;
        PlayerRole pushedFrom;
        Vector3 pushedDir;
        bool simulateWithoutInput;

        public bool IsLocal { get; private set; }
        public bool IsDead => dead || remoteDead; // remoteDead: 상대 PC가 [Networked]로 보낸 값 (Gimmicks.cs)
        public bool IsGrounded => grounded;
        public bool IsKnockedBack => knockedBack;
        public PlayerTuning Tuning => tuning;
        // C2-07용: 마지막으로 나를 민 역할과 그 시각(Time.time). 밀린 적 없으면 None
        public PlayerRole LastPushedBy { get; private set; }
        public float LastPushedAt { get; private set; } = float.NegativeInfinity;

        public event Action<Vector3> Teleported;
        public event Action<PlayerEvent> EventRaised;
        // 로컬 전용 (네트워크로 보내지 않는다). 위치, 법선, 착지 여부
        public event Action<Vector3, Vector3, bool> InvisibleHit;
        // 로컬 전용. Interact 입력을 틱에서 소비해 알린다 (C-11 레버)
        public event Action Interacted;
        /// <summary>좌석(짚라인 손잡이·비행 뗏목)에 붙어 있는 동안 상호작용 키를 누른 순간. 좌석에선 Interacted가 안 불려서 따로 알린다 (짚라인 대기 중 손 놓기)</summary>
        public event Action SeatInteracted;

        void Awake()
        {
            cc = GetComponent<CharacterController>();
            CaptureStandShape();
            if (input == null) input = GetComponent<PlayerInputReader>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            SetLocal(false);
        }

        // 역할별 캐릭터 모델을 바꿀 때 PlayerModelSwap이 보이는 모델의 Animator로 바꿔 준다
        public void SetAnimator(Animator value)
        {
            animator = value;
            carryHand = value != null ? FindChildRecursive(value.transform, CarryHandBone) : null;
            carryHandL = value != null ? FindChildRecursive(value.transform, CarryHandBoneL) : null;
            carryBack = value != null ? FindChildRecursive(value.transform, CarryBackBone) : null;
            stunHead = value != null ? FindChildRecursive(value.transform, StunHeadBone) : null;
        }

        static Transform FindChildRecursive(Transform root, string childName)
        {
            if (root.name == childName) return root;
            foreach (Transform c in root)
            {
                var found = FindChildRecursive(c, childName);
                if (found != null) return found;
            }
            return null;
        }

        void OnEnable() => all.Add(this);

        void OnDisable()
        {
            all.Remove(this);
            if (offlinePushTarget == this) offlinePushTarget = null;
        }

        void OnDestroy()
        {
            SubscribeInteraction(null);
            if (assistHint != null) Destroy(assistHint.gameObject);
            if (powerGauge != null) Destroy(powerGauge.gameObject);
            OnDestroyQteUi();
        }

        // 오프라인 테스트용 원격 플레이어: 입력 없이 중력·넉백만 돌린다 (OfflinePlayerDriver)
        public void SetSimulateWithoutInput(bool value) => simulateWithoutInput = value;

        public bool Simulated => IsLocal || simulateWithoutInput;

        public void SetLocal(bool isLocal)
        {
            IsLocal = isLocal;
            if (input != null) input.enabled = isLocal;
            if (cameraRig != null) cameraRig.SetActive(isLocal);
            // 네트워크 스폰은 원점에서 만든 뒤 transform만 옮긴다. autoSyncTransforms가 꺼져 있어
            // CharacterController가 옛 위치(원점)를 들고 있다가 첫 Move에서 되돌아간다. 껐다 켜서 현재 위치로 맞춘다
            if (isLocal && cc != null && cc.enabled)
            {
                cc.enabled = false;
                cc.enabled = true;
            }
            if (!isLocal)
            {
                horizontalVelocity = Vector3.zero;
                verticalVelocity = 0f;
            }
            // 로컬↔원격이 바뀌면 엎드림 상태를 처음부터 다시 받는다
            prone = proneToggled = remoteProne = false;
            if (cc != null) ApplyProneShape(false);
        }

        public void Simulate(float deltaTime)
        {
            if (!Simulated || deltaTime <= 0f) return;
            simTime += deltaTime;
            // 온라인은 접속 뒤에 등록되므로 매 틱 확인한다
            SubscribeInteraction(GameServices.Interaction);
            bool interact = input.ConsumeInteract(); // 죽은 동안 누른 입력이 부활 뒤에 터지지 않게 먼저 비운다
            bool push = input.ConsumePush();
            bool dropKey = input.ConsumeDrop(); // 든 돌 내려놓기 (G)
            EnsureQteUi();
            EnsurePauseMenu();
            UpdateQteOwnerSafety(); // 구출 QTE 중 매달림이 풀렸으면(죽음 등) 실패로 닫는다
            if (dead)
            {
                pushedPending = false;
                return;
            }
            // P19: 비행 뗏목 좌석에 앉아 있으면 움직이지 않고 좌석에 붙는다 (A/D 조작은 FlightCourse가 직접 읽는다)
            // 좌석에서 누른 E: 좌석 주인(짚라인)이 처리. 그 자리에서 내려 줬으면(seat == null) 이번 틱은 평소대로 서서 움직인다
            if (seat != null && interact && IsLocal)
            {
                SeatInteracted?.Invoke();
                interact = false;
            }
            if (seat != null)
            {
                ResetProne();
                SimulateSeated();
                return;
            }
            // 연출 중 입력 잠금: 누른 상호작용·밀기는 위에서 이미 비웠다. 제자리에 서서 중력만 받는다
            if (InputLocked)
            {
                SimulateInputLocked(deltaTime);
                return;
            }
            // P18: 묶임 판정(구출 횟수·둘 다 묶임)은 입력보다 먼저. 둘 다 묶이면 여기서 Die()가 불릴 수 있다
            UpdateBound(deltaTime);
            if (dead) return;
            UpdateCarry();
            bool ledgeBusy = hanging || climbing;
            // 혼자 테스트(오프라인): 묶였을 때 상호작용 키(E)로 스스로 푼다. 온라인에서는 동료가 A/D로 풀어 줘야 한다
            if (interact && bound && !stunned && IsLocal && !GameServices.IsOnline) Free();
            if (interact && !bound && !ledgeBusy)
            {
                if (!TryCarryInteract()) Interacted?.Invoke();
            }
            UpdateThrowCharge(); // 든 돌: 상호작용 키를 누르는 동안 파워 충전, 떼면 던지기
            if (dropKey && !bound && !ledgeBusy) PlaceCarried(); // G: 던지지 않고 내려놓기 (줍기 역재생)
            UpdatePutDown();
            if (push && !bound && !ledgeBusy && FindPushable() == null) TryPush();
            if (pushedPending) ApplyPushed();

            if (interact && (hanging || (bound && stunned))) QtePressHanger(); // 구출 QTE: 매달린(기절한) 쪽 타이밍 입력

            onPlayerHead = false; // 아래 일반 이동에서 다시 정한다 (매달림·끌어올리기 중에는 꺼 둔다)
            // P18: 절벽에 매달리거나 올라가는 동안에는 일반 이동을 하지 않는다
            if (climbing || hanging)
            {
                if (climbing) UpdateClimb(deltaTime);
                else UpdateHang(deltaTime);
                UpdateAnimator();
                return;
            }
            // P18: 매달린 파트너를 끌어올리는 동안 제자리 (구출 QTE 중에도)
            UpdateQteRescuer();
            if (UpdatePullUp(deltaTime))
            {
                UpdateAnimator();
                return;
            }

            // P18 붙잡기 점프: 끝자락에서 손 표시를 띄운다. 점프는 일반 점프 그대로이고, 뜬 상태로 점프하면 공중에서 그 끝을 잡는다
            UpdateLedgeAssist();
            UpdateProne(); // 엎드리기: 이동 속도·몸 높이를 이동 계산 전에 정한다
            // 강한 넉백 중에는 점프를 받지 않는다 (버퍼에도 남기지 않음). 묶인 동안에도 받지 않는다
            // 엎드린 동안에도 점프하지 않는다 (토글 방식이면 점프 키로 일어난다)
            if (input.ConsumeJump() && !knockedBack && !bound)
            {
                if (prone) proneToggled = false;
                else lastJumpPressedTime = simTime;
            }

            UpdateHorizontal(deltaTime);
            UpdateVertical(deltaTime);

            Vector3 motion = (horizontalVelocity + pushVelocity + Vector3.up * (0.5f * (verticalStartVelocity + verticalVelocity))) * deltaTime;
            ClockDrivenObstacle riding = grounded ? groundObstacle : null;
            if (riding != null) { motion += riding.RiderVelocityAt(transform.position) * deltaTime; leaveVelocity = Vector3.zero; lastRide = riding; }
            // 발판을 막 떠남 (2026-12-10 Z6 그네 관성). 걸어 나갈 땐 이 프레임 grounded가 아직 참이라 조건을 두지 않는다 —
            // 다른 바닥에 바로 내렸으면 아래 "다른 바닥에 내림"에서 0이 된다 (2026-12-11)
            else if (lastRide != null) { leaveVelocity = lastRide.LeaveVelocityAt(transform.position); leaveStartTime = simTime; lastRide = null; }
            if (leaveVelocity != Vector3.zero)
            {
                motion += leaveVelocity * deltaTime;
                leaveVelocity = Vector3.MoveTowards(leaveVelocity, Vector3.zero, LeaveVelocityDecay * deltaTime);
            }
            groundObstacle = null; // cc.Move 안의 OnControllerColliderHit가 다시 채운다
            cc.Move(motion);
            // 오르내리는 발판: 발판(물리 단계)과 캐릭터(프레임) 박자가 달라 한 프레임 발이 뜨면 낙하 애니가 깜빡인다 → 같은 발판으로 다시 붙인다
            if (riding != null && !cc.isGrounded && verticalVelocity <= 0f && !jumping) StickToRide(riding, deltaTime);
            pushVelocity = Vector3.MoveTowards(pushVelocity, Vector3.zero, tuning.lightPushSpeed / Mathf.Max(0.01f, tuning.lightPushDuration) * deltaTime);

            bool wasGrounded = grounded;
            grounded = cc.isGrounded;
            // 다른 바닥에 내림. 떠난 직후 잠깐은 그네 모서리를 스쳐도 바닥으로 잡히므로 지우지 않는다 (2026-12-11)
            if (grounded && riding == null && groundObstacle == null && simTime - leaveStartTime > LeaveGraceSeconds) leaveVelocity = Vector3.zero;
            // 넉백 직후에는 장애물에 눌려 바닥에 닿아도 착지로 보지 않는다 (Landed가 바로 나면 연출이 끊긴다)
            if (grounded && knockedBack && simTime - knockbackStartTime < KnockbackMinAirTime) grounded = false;
            if (grounded)
            {
                lastGroundedTime = simTime;
                if (verticalVelocity < 0f) verticalVelocity = -2f; // 경사·계단에서 바닥에 붙어 있게
                jumping = false;
                knockedBack = false;
                if (!wasGrounded) Raise(PlayerEvent.Landed);
            }
            else if (verticalVelocity > 0f && (cc.collisionFlags & CollisionFlags.Above) != 0)
            {
                verticalVelocity = 0f; // 천장에 머리를 박으면 바로 낙하
            }
            // 상대 머리 위: 둥근 캡슐이라 땅 판정이 안 잡혀도 서 있는 것으로 본다 (애니 Idle, 떨어지는 속도가 쌓이지 않게)
            onPlayerHead = !grounded && verticalVelocity <= 0f && !knockedBack && StandingOnPlayer(0.15f);
            if (onPlayerHead) verticalVelocity = Mathf.Max(verticalVelocity, -2f);
            ApplyMushroomLaunch();

            CheckObstacleHits();
            UpdateObjectPush(deltaTime);
            UpdateRescuer();
            UpdateLedgeRescuer();
            TryLedgeGrab();
            UpdateFacing(deltaTime);
            UpdateAnimator();
        }

        void UpdateHorizontal(float dt)
        {
            if (knockedBack && launchSteerSpeed > 0f)
            {
                // 발사: 올라가는 동안은 조종 불가, 떨어지는 동안만 방향키로 착지점을 옮긴다.
                // 입력이 없으면 날아가던 속도 그대로 → 손을 떼면 원래 포물선으로 떨어진다
                Vector3 input = verticalVelocity < 0f ? GetMoveDirection() : Vector3.zero;
                Vector3 launchTarget = knockbackHorizontal + Vector3.ClampMagnitude(input, 1f) * launchSteerSpeed;
                horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, launchTarget, launchSteerAccel * dt);
                return;
            }
            if (knockedBack)
            {
                // 날아가는 속도는 유지하고, 입력은 아주 조금만 더한다 → 방향을 뒤집을 수 없다
                Vector3 steer = knockbackHorizontal + GetMoveDirection() * (tuning.moveSpeed * tuning.airControlDuringKnockback);
                horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, steer, tuning.acceleration * dt);
                return;
            }
            Vector3 target = AdjustMoveForGimmicks(GetMoveDirection(), out float speed) * speed;
            if (DevFlying) target *= DevCheats.FlySpeedMultiplier;
            horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, target, tuning.acceleration * dt);
        }

        void UpdateVertical(float dt)
        {
            // 개발 치트: 무중력 비행 (PlayerController.DevCheats.cs)
            if (DevFlying)
            {
                verticalVelocity = DevFlyVertical();
                verticalStartVelocity = verticalVelocity;
                jumping = false;
                lastJumpPressedTime = float.NegativeInfinity;
                return;
            }
            bool buffered = simTime - lastJumpPressedTime <= tuning.jumpBuffer;
            bool coyote = simTime - lastGroundedTime <= tuning.coyoteTime;
            if (buffered && coyote && !jumping && !knockedBack && (carried == null || carried.CarryAllowsJump))
            {
                verticalVelocity = Mathf.Sqrt(2f * tuning.jumpHeight * SapJumpMultiplier * -tuning.gravity);
                lastJumpPressedTime = float.NegativeInfinity;
                lastGroundedTime = float.NegativeInfinity;
                jumping = true;
                SetAnimTrigger(JumpHash);
                Raise(PlayerEvent.Jumped);
                ArmLedgeAssist(); // P18: 손 표시가 떠 있었으면 그 끝을 붙잡을 대상으로 기억
            }
            verticalStartVelocity = verticalVelocity;
            verticalVelocity += tuning.gravity * dt;
        }

        Vector3 GetMoveDirection()
        {
            Vector2 move = GimmickMoveInput();
            if (move.sqrMagnitude < 0.0001f) return Vector3.zero;

            Transform cam = cameraTransform != null ? cameraTransform : Camera.main != null ? Camera.main.transform : null;
            Vector3 forward = cam != null ? Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized : Vector3.forward;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.ProjectOnPlane(cam.up, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            return forward * move.y + right * move.x;
        }

        void UpdateFacing(float dt)
        {
            // 밀린 뒤에는 이동 입력이 들어올 때까지 방향을 유지한다 (밀려 미끄러지는 동안 뒤돌지 않게)
            if (FaceGimmickTarget(dt)) return;
            if (facingLocked)
            {
                if (knockedBack || GetMoveDirection().sqrMagnitude < 0.0001f) return;
                facingLocked = false;
            }
            Vector3 dir = horizontalVelocity;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return;
            Quaternion target = Quaternion.LookRotation(dir);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, tuning.turnSpeed * dt);
        }

        bool onPlayerHead;

        void UpdateAnimator()
        {
            if (animator == null || animator.runtimeAnimatorController == null) return;
            Vector3 flat = horizontalVelocity;
            flat.y = 0f;
            SetAnimFloat(SpeedHash, flat.magnitude);
            SetGroundAnim(grounded || onPlayerHead || NearGroundForAnim(), simTime);
            UpdateGimmickAnimator();
            FallDiagTick(); // [임시 진단] PlayerController.FallDiag.cs
        }

        // 발판 모서리·턱을 오르내릴 때 CharacterController 땅 판정이 몇 틱 꺼져도 발밑 가까이에 바닥이 있으면 낙하(Fall) 애니를 내지 않는다.
        // 온라인 참가자(비방장) PC에서 공용 발판(Platform_Common)을 밟을 때 Fall이 살짝 보였다 (2026-12-09 KJ 보고).
        // 점프·넉백 중이거나 올라가는 중이면 쓰지 않는다 (그때는 원래 판정). 애니 전용, 이동·점프 판정은 그대로
        const float NearGroundReach = 0.35f;

        bool NearGroundForAnim()
        {
            if (grounded || jumping || knockedBack || verticalVelocity > 0f) return false;
            Vector3 feet = transform.position + cc.center - Vector3.up * (cc.height * 0.5f - cc.radius);
            // 캡슐 안에서 시작하므로 자기 몸(cc)은 맞지 않는다
            return Physics.SphereCast(feet, cc.radius * 0.9f, Vector3.down, out RaycastHit _, cc.radius * 0.1f + NearGroundReach,
                ~0, QueryTriggerInteraction.Ignore);
        }

        // 발판을 떠날 때 받은 속도 (ClockDrivenObstacle.LeaveVelocityAt). 공중에서 초당 이만큼(m/s) 줄어든다
        Vector3 leaveVelocity;
        float leaveStartTime;
        const float LeaveGraceSeconds = 0.15f;
        ClockDrivenObstacle lastRide;
        const float LeaveVelocityDecay = 1.25f; // 2026-12-11 2.5 → 1.25 (Z6 그네 B 방식이 약 2초 남게)

        void StickToRide(ClockDrivenObstacle riding, float deltaTime)
        {
            float speed = Mathf.Abs(riding.GetVelocityAt(transform.position).y);
            float reach = speed * deltaTime * 2f + 0.12f;
            Vector3 feet = transform.position + cc.center - Vector3.up * (cc.height * 0.5f - cc.radius);
            // 캡슐 안에서 시작하면 맞지 않으므로 조금 위에서 쏜다 (발판이 먼저 올라와 발이 살짝 파묻힌 경우도 잡는다)
            const float lift = 0.3f;
            if (!Physics.SphereCast(feet + Vector3.up * lift, cc.radius * 0.9f, Vector3.down, out RaycastHit hit, lift + reach, ~0, QueryTriggerInteraction.Ignore)) return;
            if (hit.collider == cc || hit.collider.GetComponentInParent<ClockDrivenObstacle>() != riding) return;
            float down = hit.distance - lift;
            cc.Move(Vector3.up * -Mathf.Max(down, 0f) + Vector3.down * 0.02f);
            if (cc.isGrounded) groundObstacle = riding;
        }

        // 부활 등 순간이동. CharacterController를 끄고 옮긴 뒤 다시 켠다.
        public void Teleport(Vector3 position, Quaternion rotation)
        {
            cc.enabled = false;
            transform.SetPositionAndRotation(position, rotation);
            cc.enabled = true;
            horizontalVelocity = Vector3.zero;
            verticalVelocity = 0f;
            jumping = false;
            groundObstacle = null;
            leaveVelocity = Vector3.zero; lastRide = null;
            knockedBack = false;
            pushVelocity = Vector3.zero;
            pushedPending = false;
            facingLocked = false;
            ResetLedge();
            ReleaseObjectPush();
            ResetProne();
            saps.Clear(); // 순간이동은 트리거 Exit가 안 온다. 아직 수액 안이면 SapZone.OnTriggerStay가 다시 건다
            Teleported?.Invoke(position);
        }

        // 맞은 사람의 PC에서만 판정한다 (계약 §3.5). 원격 캐릭터는 서버가 상태를 덮어쓴다
        public void Die()
        {
            if (dead || !IsLocal) return;
            dead = true;
            horizontalVelocity = Vector3.zero;
            leaveVelocity = Vector3.zero; lastRide = null;
            verticalVelocity = 0f;
            knockedBack = false;
            pushVelocity = Vector3.zero;
            DropCarried();
            ReleaseObjectPush();
            ResetLedge();
            ResetProne();
            bound = false;
            stunned = false;
            bothStunLatched = false;
            Raise(PlayerEvent.Died);
        }

        const float RespawnBindImmunity = 1f; // 부활 직후 묶이지 않는 시간 (초)

        // Teleported → Respawned 순서로 정확히 한 번씩 발생한다
        public void Respawn(Vector3 position, Quaternion rotation)
        {
            Teleport(position, rotation);
            grounded = false;
            dead = false;
            // 온라인은 틱 밖 순간이동이 다음 틱에 적용돼, 그 사이 잠깐 죽은 자리(가시 넝쿨 위)에 산 채로 있다 → 다시 묶여
            // 둘 다 묶임 → 또 부활이 한 번 더 일어났다 (2026-12-07 #16). 부활 직후 잠깐은 묶이지 않는다
            immuneUntil = Mathf.Max(immuneUntil, simTime + RespawnBindImmunity);
            Raise(PlayerEvent.Respawned);
        }

        void CheckObstacleHits()
        {
            Vector3 center = transform.position + cc.center;
            float half = Mathf.Max(0f, cc.height * 0.5f - cc.radius);
            int count = Physics.OverlapCapsuleNonAlloc(center + Vector3.up * half, center - Vector3.up * half,
                cc.radius + cc.skinWidth + HitProbePadding, hitBuffer, obstacleMask, QueryTriggerInteraction.Ignore);

            for (int i = 0; i < count; i++)
            {
                Collider col = hitBuffer[i];
                if (col == cc) continue;
                ClockDrivenObstacle obstacle = FindObstacle(col);
                if (obstacle == null || obstacle == groundObstacle) continue; // 타고 있는 발판은 넉백하지 않는다
                if (lastObstacleHit.TryGetValue(obstacle, out float last) && simTime - last < ObstacleHitCooldown) continue;

                Vector3 point = col.ClosestPoint(center);
                Vector3 v = obstacle.GetVelocityAt(point);
                Vector3 away = center - point;
                away.y = 0f;
                if (away.sqrMagnitude < 0.0001f) away = new Vector3(v.x, 0f, v.z); // 몸 안쪽까지 들어온 경우
                // 정지했거나 멀어지는 장애물은 이동만 막는다
                if (v.sqrMagnitude < MinObstacleSpeed * MinObstacleSpeed || Vector3.Dot(v, away) <= 0f) continue;

                lastObstacleHit[obstacle] = simTime;
                Vector3 flat = new Vector3(v.x, 0f, v.z);
                Vector3 dir = flat.sqrMagnitude > 0.0001f ? flat.normalized : away.normalized;
                if (v.magnitude >= tuning.heavySpeedThreshold) StartHeavyKnockback(dir, tuning.heavyKnockbackSpeed, tuning.heavyKnockbackUp);
                else
                {
                    pushVelocity = dir * tuning.lightPushSpeed; // 조작은 그대로
                    Raise(PlayerEvent.KnockbackLight);
                }
                return; // 한 틱에 하나만
            }
        }

        void StartHeavyKnockback(Vector3 dir, float speed, float up)
        {
            knockbackHorizontal = dir * speed;
            horizontalVelocity = knockbackHorizontal;
            verticalVelocity = up;
            facingLocked = false;
            pushVelocity = Vector3.zero;
            knockedBack = true;
            launchSteerSpeed = 0f; // 일반 넉백은 조종 없음. 발사 조종은 Launch가 이 뒤에 켠다
            knockbackStartTime = simTime;
            grounded = false; // 다음 착지에서 Landed가 나도록
            animGroundAt = float.NegativeInfinity; // 날아가는 동안은 낙하(Fall) 애니: AirborneDelay 없이 바로 Airborne
            jumping = false;
            lastGroundedTime = float.NegativeInfinity;
            lastJumpPressedTime = float.NegativeInfinity;
            Raise(PlayerEvent.KnockbackHeavy);
        }

        // 레벨 오브젝트(시소 등)가 정해진 속도로 날린다. 강한 넉백과 같은 상태라 착지할 때까지 조작이 거의 안 되고 점프도 안 된다
        // → 날아가는 거리 = 수평 속도 × 체공 시간으로 미리 계산할 수 있다.
        // 내 PC에서 시뮬레이션하는 플레이어만 (R6). 날릴 수 없는 상태면 false
        public bool Launch(Vector3 velocity)
        {
            if (!Simulated || dead || bound || hanging || climbing || seat != null || DevFlying) return false;
            Vector3 flat = new Vector3(velocity.x, 0f, velocity.z);
            float speed = flat.magnitude;
            Vector3 dir = speed > 0.0001f ? flat / speed : Vector3.zero;
            DisarmLedgeAssist();
            ReleaseObjectPush();
            StartHeavyKnockback(dir, speed, velocity.y);
            return true;
        }

        // 위와 같지만, 떨어지는 동안 방향키로 착지점을 옮길 수 있다 (올라가는 동안은 조종 불가, 점프도 여전히 불가).
        // fallSteerSpeed = 방향키를 끝까지 눌렀을 때 더해지는 수평 속도 (m/s), fallSteerAccel = 그 속도에 이르는 빠르기 (m/s²)
        public bool Launch(Vector3 velocity, float fallSteerSpeed, float fallSteerAccel)
        {
            if (!Launch(velocity)) return false;
            launchSteerSpeed = Mathf.Max(0f, fallSteerSpeed);
            launchSteerAccel = Mathf.Max(0.01f, fallSteerAccel);
            return true;
        }

        void SubscribeInteraction(IPlayerInteraction next)
        {
            if (interaction == next) return;
            if (interaction != null)
            {
                interaction.Pushed -= OnPushed;
                interaction.RescueShaken -= OnRescueShaken;
            }
            interaction = next;
            if (interaction != null)
            {
                interaction.Pushed += OnPushed;
                interaction.RescueShaken += OnRescueShaken;
            }
        }

        // C2-09: 앞쪽 범위 안의 가장 가까운 파트너를 민다. 대상이 없으면 쿨다운을 쓰지 않는다
        void TryPush()
        {
            if (!IsLocal || simTime - lastPushTime < tuning.pushCooldown) return;
            var service = GameServices.Interaction;
            var role = GameServices.Role != null ? GameServices.Role.LocalRole : PlayerRole.None;
            if (service == null || role == PlayerRole.None) return;

            PlayerController target = null;
            Vector3 targetDir = Vector3.zero;
            float best = tuning.pushRange;
            float minDot = Mathf.Cos(tuning.pushAngle * Mathf.Deg2Rad);
            Vector3 forward = transform.forward;
            foreach (var other in all)
            {
                if (other == this || other.IsDead) continue; // 죽어 있는 상대는 밀 수 없다 (원격 dead는 동기값)
                Vector3 to = other.transform.position - transform.position;
                if (Mathf.Abs(to.y) > cc.height) continue; // 위·아래 층은 제외
                to.y = 0f;
                float dist = to.magnitude;
                if (dist > best || dist < 0.0001f) continue;
                Vector3 dir = to / dist;
                if (Vector3.Dot(forward, dir) < minDot) continue;
                best = dist;
                target = other;
                targetDir = dir;
            }
            if (target == null) return;

            lastPushTime = simTime;
            offlinePushTarget = target;
            var partner = role == PlayerRole.A_Red ? PlayerRole.B_Blue : PlayerRole.A_Red;
            service.RequestPush(partner, targetDir);
        }

        // 네트워크 콜백 등 틱 밖에서 불릴 수 있어 다음 틱에 적용한다
        void OnPushed(PlayerRole from, Vector3 dir)
        {
            // 온라인: 이 PC의 로컬 플레이어가 밀린 사람. 오프라인: 한 PC에 둘 다 있으므로 민 대상을 쓴다
            bool mine = GameServices.IsOnline ? IsLocal : offlinePushTarget == this;
            if (!mine || dead) return;
            pushedPending = true;
            pushedFrom = from;
            pushedDir = dir;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // 개발용 (C2-07 테스트): 로컬 플레이어가 파트너에게 밀린 것처럼 처리한다. 오프라인은 밀리는 쪽이 더미라 죽음 판정을 볼 수 없어서
        public void DebugReceivePush(PlayerRole from, Vector3 dir)
        {
            if (!IsLocal || dead) return;
            pushedPending = true;
            pushedFrom = from;
            pushedDir = dir;
        }
#endif

        // C2-10: 장애물 넉백을 그대로 쓴다. Pushed는 상대 화면 연출용으로 따로 알린다
        void ApplyPushed()
        {
            pushedPending = false;
            Vector3 dir = new Vector3(pushedDir.x, 0f, pushedDir.z);
            if (dir.sqrMagnitude < 0.0001f) return;
            dir.Normalize();
            LastPushedBy = pushedFrom;
            LastPushedAt = Time.time;
            ResetLedge();          // P18: 매달려 있다가 밀리면 손을 놓는다
            ReleaseObjectPush();
            StartHeavyKnockback(dir, tuning.pushForce, tuning.pushUp);
            facingLocked = true; // 민 쪽을 바라본 채 뒤로 밀린다
            Raise(PlayerEvent.Pushed);
        }

        ClockDrivenObstacle FindObstacle(Collider col)
        {
            if (!obstacleCache.TryGetValue(col, out ClockDrivenObstacle obstacle))
            {
                obstacle = col.GetComponentInParent<ClockDrivenObstacle>();
                obstacleCache[col] = obstacle;
            }
            return obstacle;
        }

        // cc.Move 안에서 불린다
        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (!Simulated) return;
            Collider col = hit.collider;
            bool landing = hit.normal.y >= LandingNormalY;

            if (landing)
            {
                ClockDrivenObstacle obstacle = FindObstacle(col);
                if (obstacle != null) groundObstacle = obstacle;
                CheckMushroom(col);
            }
            else PushStone(hit);

            if (!magicCache.TryGetValue(col, out MagicVisibility magic))
            {
                magic = col.GetComponentInParent<MagicVisibility>();
                magicCache[col] = magic;
            }
            if (magic == null || magic.IsVisibleToLocal) return;

            bool fresh = !lastInvisibleContact.TryGetValue(col, out float last) || simTime - last > InvisibleHitCooldown;
            lastInvisibleContact[col] = simTime;
            if (!fresh) return;

            InvisibleHit?.Invoke(hit.point, hit.normal, landing);
            Raise(PlayerEvent.HitInvisible);
        }

        // 바닥에 놓인 돌멩이는 걸어서 밀 수 있다 (CharacterController는 리지드바디를 밀지 않으므로 직접 민다).
        // 물리를 돌리는 PC(오프라인 = 나, 온라인 = 방장)에서만 리지드바디가 움직이므로 그 밖에서는 무시된다
        const float StonePushSpeed = 3f;

        void PushStone(ControllerColliderHit hit)
        {
            Rigidbody rb = hit.collider.attachedRigidbody;
            if (rb == null || rb.isKinematic || rb.GetComponent<ThrowableStone>() == null) return;
            Vector3 dir = new Vector3(hit.moveDirection.x, 0f, hit.moveDirection.z);
            if (dir.sqrMagnitude < 0.01f) return;
            dir.Normalize();
            rb.linearVelocity = new Vector3(dir.x * StonePushSpeed, rb.linearVelocity.y, dir.z * StonePushSpeed);
        }

        // C-15: 서버가 원격 플레이어에게 받은 이벤트를 전달한다. 로컬은 자기 시뮬레이션에서 이미 발생시키므로 무시한다
        public void PlayRemoteEvent(PlayerEvent e)
        {
            if (IsLocal) return;
            if (ConsumeSynthEvent(e)) return; // 동기값으로 이미 합성 재생한 이벤트
            if (IsDuplicateRemoteLifeEvent(e)) return;
            // Animator 트리거는 네트워크로 동기화되지 않으므로 이벤트로 재생한다 (계약명세 §5)
            // 버섯 수직 점프는 점프 모션 대신 낙하(Fall) 애니. Jumped에는 구분 정보가 없어 NetPlayer의 MushroomJumpCount 변화와 맞춰 가른다 (Gimmicks.cs)
            if (e == PlayerEvent.Jumped) OnRemoteJumped();
            // 연출을 미룬 부활이 남은 채 또 죽으면 부활을 먼저 내보낸다 (죽음·부활이 짝을 이루게)
            if (remoteRespawnPending && e == PlayerEvent.Died) FlushRemoteRespawn();
            ApplyRemoteGimmickEvent(e);
            if (e == PlayerEvent.Respawned) { HoldRemoteRespawn(); return; } // 위치가 체크포인트로 옮겨진 뒤 연출 (Gimmicks.cs)
            if (e == PlayerEvent.Landed && remoteRespawnPending) { remoteLandAfterRespawn = true; return; } // 부활 착지도 같이 미룸
            Raise(e);
        }

        // 원격 사망·부활은 동기값(Dead) 합성과 RPC 두 길로 온다. 합성 중복 제거 창(0.5초)보다 RPC가 늦으면 부활이 두 번 재생됐다
        // (반짝임·모델 튀어나옴 두 번, Stage2 2026-12-11 KJ #15). 같은 사망·부활이 짧은 시간 안에 연달아 오면 뒤의 것은 버린다.
        // 실제로는 사망 → 부활 사이에 가루 연출 대기(2초)가 있어서 진짜 연속 부활은 이 창 안에 올 수 없다
        const float RemoteLifeDedupeWindow = 1.5f;
        PlayerEvent lastRemoteLifeEvent = PlayerEvent.Respawned;
        float lastRemoteLifeEventAt = float.NegativeInfinity;

        bool IsDuplicateRemoteLifeEvent(PlayerEvent e)
        {
            if (e != PlayerEvent.Died && e != PlayerEvent.Respawned) return false;
            bool dup = e == lastRemoteLifeEvent && Time.time - lastRemoteLifeEventAt < RemoteLifeDedupeWindow;
            if (dup) return true;
            lastRemoteLifeEvent = e;
            lastRemoteLifeEventAt = Time.time;
            return false;
        }

        void Raise(PlayerEvent e)
        {
            EventRaised?.Invoke(e);
            StepFx.Notify(this, e); // 밟기 이펙트 (원격 이벤트도 여기로 오므로 상대 화면에도 보인다)
        }
    }
}
