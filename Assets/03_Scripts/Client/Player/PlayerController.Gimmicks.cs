using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // P18 상호작용·기믹: 물건 밀기, 절벽 붙잡기, 돌멩이 줍기·던지기, 묶임·구출(A/D), 수액 감속, 점프 버섯.
    // 판정은 모두 해당 플레이어의 PC에서 한다 (R4·R6). 원격 플레이어는 PlayerEvent로 연출만 따라 한다
    public partial class PlayerController
    {
        // 선택 Animator 파라미터. 컨트롤러에 없으면 건드리지 않는다 (이름을 바꾸면 서버 담당에게 알린다)
        static readonly int HangingHash = Animator.StringToHash("Hanging");
        static readonly int ClimbHash = Animator.StringToHash("Climb");
        static readonly int BoundHash = Animator.StringToHash("Bound");
        static readonly int StunnedHash = Animator.StringToHash("Stunned");
        static readonly int StruggleHash = Animator.StringToHash("Struggle");
        static readonly int CarryingHash = Animator.StringToHash("Carrying");
        static readonly int PushingHash = Animator.StringToHash("Pushing");
        static readonly int PullUpHash = Animator.StringToHash("PullUp");
        static readonly int PutDownHash = Animator.StringToHash("PutDown");           // G 놓기 (줍기 역재생, 로컬 + 원격 PutDown 이벤트)
        static readonly int PickUpHash = Animator.StringToHash("PickUp");               // 줍기 시작 (로컬 + 원격 PickedUp 이벤트)
        static readonly int ThrowHash = Animator.StringToHash("Throw");                 // 손을 떠나는 순간 (로컬 + 원격 Thrown 이벤트)
        static readonly int ThrowChargingHash = Animator.StringToHash("ThrowCharging"); // 파워 충전 중 (로컬만)
        // 든 물건 종류별 윗몸 자세 (2026-12-09): 0 = 한 손 들기(돌 등), 1 = 상자(두 손), 2 = 방패(왼손).
        // 동기화하지 않는다: 이 역할이 든 물건(CarryItem.Holder)은 모든 PC에서 같으므로 각 PC가 직접 정한다
        static readonly int CarryPoseHash = Animator.StringToHash("CarryPose");

        RuntimeAnimatorController animParamsFor;
        readonly Dictionary<int, AnimatorControllerParameterType> animParams = new Dictionary<int, AnimatorControllerParameterType>();

        // 묶임·구출
        bool bound;
        bool remoteBound;
        int rescueCount;
        int pendingShakes;
        float boundFor;
        float bothBoundFor;
        const float BothBoundFollowTolerance = 0.6f; // 파트너 PC가 먼저 다 세고 부활했을 때 이만큼(초) 덜 셌어도 같이 부활
        float immuneUntil = float.NegativeInfinity;
        bool rescuing;
        int lastShakeSign;
        int rescueSent;

        // 절벽 붙잡기
        bool hanging;
        bool climbing;
        bool remoteHanging;
        float ledgeRegrabAt = float.NegativeInfinity;
        Vector3 ledgeNormal;
        Vector3 ledgeProbe;
        Collider ledgeCollider;
        Vector3 climbStart, climbEnd;
        float climbT;
        readonly Collider[] ledgeBuffer = new Collider[8];
        Vector3 lastGroundFeet;
        bool hasGroundFeet;
        float hangFor;
        int ledgeRescueShakes;
        bool ledgeRescuer;   // 매달린 파트너 옆이라 E로 끌어올릴 수 있음
        int ledgeRescueSent;

        // 붙잡기 점프 (끝자락에서 손 표시 → 일반 점프 → 손이 닿으면 매달림)
        bool assistReady;
        Vector3 assistNormal, assistWall;
        RaycastHit assistTop;
        float assistReadyAt = float.NegativeInfinity;
        bool assistArmed;
        float armedAt;
        Vector3 armedNormal, armedWall;
        RaycastHit armedTop;
        LedgeGrabHint assistHint;

        // 물건 밀기
        Pushable pushTarget;
        Pushable grabbedPushable; // E로 잡은 물건. 잡은 상태에서만 밀린다
        Vector3 lastPushDir;
        float lastPushReport = float.NegativeInfinity;
        readonly RaycastHit[] pushHits = new RaycastHit[8];
        const float PushReportInterval = 0.1f;

        // 줍기·던지기 (돌·상자·방패 — CarryItem, 2026-12-09 일반화)
        CarryItem carried;
        float carryRequestTime;
        bool remoteCarrying;

        /// <summary>내가(이 PC가 조종하는 캐릭터가) 들고 있는 물건</summary>
        public CarryItem CarriedItem => carried;
        /// <summary>이 캐릭터가 든 물건 (로컬·원격 모두, 물건의 공유 상태 기준)</summary>
        public CarryItem HeldItem
        {
            get
            {
                if (carried != null) return carried;
                var role = Role;
                if (role == PlayerRole.None) return null;
                foreach (var it in CarryItem.All)
                    if (it != null && it.Holder == role) return it;
                return null;
            }
        }
        // 든 물건 때문에 턱 매달리기를 못 하는가 (방패는 들고도 매달린다)
        bool CarryBlocksLedge => carried != null && !carried.CarryAllowsLedge;

        // 화면 알림 한 줄 (방패 "한 명만" 등). LedgeRescuePromptUI가 띄운다
        string notice;
        float noticeUntil = float.NegativeInfinity;
        public string NoticeText => IsLocal && Time.time < noticeUntil ? notice : null;
        public void ShowNotice(string text, float seconds = 2.2f)
        {
            if (string.IsNullOrEmpty(text)) return;
            notice = text;
            noticeUntil = Time.time + seconds;
        }

        // 수액
        readonly List<SapZone> saps = new List<SapZone>();

        // 점프 버섯
        JumpMushroom pendingMushroom;
        readonly Dictionary<Collider, JumpMushroom> mushroomCache = new Dictionary<Collider, JumpMushroom>();

        // ---------- 공개 정보 ----------

        // 이 캐릭터의 역할. 로컬 = 내 역할, 원격(오프라인 더미 포함) = 상대 역할
        public PlayerRole Role
        {
            get
            {
                // 한 에디터 2인 테스트(DuoPlaytest): 오프라인에서 몸마다 역할을 정해 둔다. 온라인에서는 쓰지 않는다
                if (DebugRoleOverride != PlayerRole.None && !GameServices.IsOnline) return DebugRoleOverride;
                var local = SwitchStates.LocalRole;
                if (IsLocal) return local;
                // 온라인 원격 캐릭터: 그 플레이어가 동기화한 역할 (관전자는 내 역할이 None이라 "내 반대"로 구할 수 없다, 2026-12-11)
                if (NetworkRole != PlayerRole.None) return NetworkRole;
                return Other(local);
            }
        }

        /// <summary>온라인 원격 캐릭터의 동기화된 역할 (NetPlayer.Render가 넣는다). 오프라인·로컬은 None</summary>
        [System.NonSerialized] public PlayerRole NetworkRole = PlayerRole.None;

        // 한 에디터 2인 테스트 전용 (기본 None = 기존 규칙)
        [System.NonSerialized] public PlayerRole DebugRoleOverride = PlayerRole.None;

        public static PlayerRole Other(PlayerRole role)
        {
            switch (role)
            {
                case PlayerRole.A_Red: return PlayerRole.B_Blue;
                case PlayerRole.B_Blue: return PlayerRole.A_Red;
                default: return PlayerRole.None;
            }
        }

        public static PlayerController FindByRole(PlayerRole role)
        {
            if (role == PlayerRole.None) return null;
            foreach (var p in all)
                if (p.Role == role) return p;
            return null;
        }

        public PlayerController Partner
        {
            get
            {
                foreach (var p in all)
                    if (p != this) return p;
                return null;
            }
        }

        public bool IsBound => bound || remoteBound;
        public bool IsHanging => hanging || climbing || remoteHanging;
        public bool IsCarrying => carried != null || remoteCarrying;
        public bool IsPushingObject => pushTarget != null && lastPushDir != Vector3.zero;
        public Pushable PushTargetDebug => pushTarget; // 밀기 진단 표시용
        public bool InSap => saps.Count > 0;
        public int RescueCount => rescueCount;
        // 가시 풀기 UI(ThornRescuePromptUI)용: 필요한 번갈아 누르기 횟수 / 지금까지 횟수(묶인 쪽 = 받은 수, 구하는 쪽 = 보낸 수) / 누를 때마다 +1 / 마지막 방향(-1 A, +1 D)
        public int RescuePressesNeeded => Mathf.Max(1, tuning != null ? tuning.rescuePresses : 10);
        public int RescueProgressCount => bound ? rescueCount : (rescuing ? rescueSent : 0);
        public int RescuePressSerial { get; private set; }
        public int RescueLastSign => lastShakeSign;
        // 든 돌멩이가 따라갈 위치. 캐릭터 모델이 있으면 오른손(애니메이션을 따라 움직임), 없으면 carryOffset(머리 위)
        const string CarryHandBone = "hand.R", CarryHandBoneL = "hand.L";
        // 가슴 뼈 (어깨·가슴의 부모). 엎드린 동작에서는 등이 위를 본다 → 방패를 등에 붙이는 기준 (2026-12-09)
        const string CarryBackBone = "spine.003";
        Transform carryHand, carryHandL, carryBack;

        static Transform ActiveOrNull(Transform t) => t != null && t.gameObject.activeInHierarchy ? t : null;
        /// <summary>보이는 모델의 왼손 뼈 (없으면 null). 방패가 붙는다</summary>
        public Transform LeftHandBone => ActiveOrNull(carryHandL);
        /// <summary>보이는 모델의 오른손 뼈 (없으면 null)</summary>
        public Transform RightHandBone => ActiveOrNull(carryHand);
        /// <summary>보이는 모델의 가슴(등) 뼈 spine.003 (없으면 null). 엎드렸을 때 방패가 붙는다</summary>
        public Transform BackBone => ActiveOrNull(carryBack);

        // 줍기 애니(PickUp 1.14초): 0.57초에 오른손이 바닥에 닿는다. 그때까지 돌은 제자리에 두고, 그 뒤 손에 붙인다.
        // 끝(약 1초)에 가슴 앞에 든 자세로 이어지므로 위팔 레이어의 "든 자세"(Carrying)도 그때 켠다
        const float PickUpContactTime = 0.57f;
        const float PickUpCarryBlendTime = 1.0f;
        float pickUpStartedAt = float.NegativeInfinity;
        // 원격: 든 물건 짐작 (줍기 신호 때 앞에 있던 물건, 공유 상태로 알게 되면 그것). 들기 신호와 공유 상태가 따로 와서 생기는 틈에 팔 자세가 풀리지 않게
        CarryItem remoteHeldGuess;

        void StartPickUpAnim()
        {
            pickUpStartedAt = Time.time;
            // 숙이지 않는 물건(상자): 줍기 동작 없이 바로 든 자세 (손이 닿은 것으로, 든 자세 켜는 시각도 지난 것으로)
            var held = HeldItem;
            // 원격: 줍기 신호(PickedUp)가 물건의 공유 상태(Holder)보다 0.1~0.2초 먼저 오면 든 물건을 아직 모른다
            // → 그 캐릭터 앞에 있는 물건으로 판단 (모르면 상자도 숙이는 줍기 동작이 나와 머리가 상자에 박혔다, 2026-12-10 3-B 온라인 시험)
            if (held == null && !Simulated) held = CarryItem.FindNearestInFront(transform.position, transform.forward, tuning.pickUpRange + 0.5f);
            if (!Simulated) remoteHeldGuess = held;
            if (held != null && !held.BendToPickUp) { pickUpStartedAt = Time.time - PickUpCarryBlendTime; return; }
            SetAnimTrigger(PickUpHash);
        }

        /// <summary>줍는 동안 돌이 따라갈 위치. 손이 바닥에 닿기 전에는 돌 자리(current) 그대로, 닿은 뒤에는 손</summary>
        public Vector3 CarryPointFor(Vector3 current) => HandReachedItem ? CarryPoint : current;
        /// <summary>줍기 동작에서 손이 물건에 닿았나 (그 전까지 물건은 제자리)</summary>
        public bool HandReachedItem => Time.time - pickUpStartedAt >= PickUpContactTime;
        public Vector3 CarryPoint
        {
            get
            {
                if (!tuning.carryInHand || carryHand == null || !carryHand.gameObject.activeInHierarchy)
                    return transform.position + transform.rotation * tuning.carryOffset;
                // 줍는 중(손이 바닥 근처)은 줍기용 오프셋, 든 자세로 이어지는 0.9~1.1초에 든 자세 오프셋으로 옮긴다. 놓기는 반대
                Vector3 one = carryHand.position + transform.rotation * tuning.carryPickUpOffset;
                if (!tuning.carryTwoHands || carryHandL == null || !carryHandL.gameObject.activeInHierarchy)
                {
                    // 한 손 들기(기본): 오른손바닥 위에 얹는다
                    bool blue = Role == PlayerRole.B_Blue;
                    Vector3 hold = blue ? tuning.carryHandOffsetBlue : tuning.carryHandOffset;
                    // 던지기 준비(E 누르는 중): 손이 머리 옆으로 가고 손바닥이 안쪽 → 전용 오프셋으로 짧게 옮긴다
                    hold = Vector3.Lerp(hold, blue ? tuning.throwChargeHandOffsetBlue : tuning.throwChargeHandOffset, ChargeWeight());
                    return Vector3.Lerp(one, carryHand.position + transform.rotation * hold, TwoHandWeight());
                }
                // 든 자세(CarryHold): 두 손바닥 위에 받쳐 든다 → 두 손목 가운데 + 위·앞 (2026-12-07 손바닥 위 자세, 리그가 Generic이라 뼈 이름으로 찾음)
                Vector3 off = Role == PlayerRole.B_Blue ? tuning.carryTwoHandOffsetBlue : tuning.carryTwoHandOffset;
                Vector3 two = (carryHand.position + carryHandL.position) * 0.5f + transform.rotation * off;
                // 던지기 준비(힘 게이지, E 누르는 중): 두 손이 벌어지므로 돌을 오른손(던지는 손)으로 옮긴다 (2026-12-11 KJ)
                float charge = ChargeWeight();
                if (charge > 0f)
                {
                    Vector3 chargeOff = Role == PlayerRole.B_Blue ? tuning.throwChargeHandOffsetBlue : tuning.throwChargeHandOffset;
                    two = Vector3.Lerp(two, carryHand.position + transform.rotation * chargeOff, charge);
                }
                return Vector3.Lerp(one, two, TwoHandWeight());
            }
        }

        // 줍는 중(손이 벌어짐)은 오른손, 든 자세로 이어지는 1.0초쯤 두 손 가운데로 옮긴다. 놓기(줍기 역재생)는 반대로
        float TwoHandWeight()
        {
            float since = Time.time - pickUpStartedAt;
            float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TwoHandBlendStart, TwoHandBlendEnd, since));
            float put = Time.time - putDownStartedAt;
            if (put >= 0f && put < PutDownAnimTime)
                w = Mathf.Min(w, 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(PutDownAnimTime - TwoHandBlendEnd, PutDownAnimTime - TwoHandBlendStart, put)));
            return w;
        }
        const float TwoHandBlendStart = 0.9f, TwoHandBlendEnd = 1.1f;

        // 던지기 준비 자세 비중 (0 = 든 자세, 1 = 준비 자세). 한 프레임에 한 번만 갱신
        float chargeWeight; int chargeWeightFrame = -1;
        float ChargeWeight()
        {
            if (chargeWeightFrame == Time.frameCount) return chargeWeight;
            chargeWeightFrame = Time.frameCount;
            bool charging = Simulated ? throwCharging : remoteThrowCharging;
            float rate = Time.deltaTime / Mathf.Max(0.01f, tuning.throwChargeBlendTime);
            chargeWeight = Mathf.MoveTowards(chargeWeight, charging ? 1f : 0f, rate);
            return chargeWeight;
        }

        // ---------- 외부 연출용 (Z3 밧줄 구조 등, 2026-12-04) ----------
        // 동기화하지 않는다: 각 PC가 공유 단계·이벤트를 보고 자기 화면의 캐릭터(로컬·원격 모두)에 직접 켠다.
        /// <summary>오른손 위치 (모델이 없으면 가슴 높이 오른쪽)</summary>
        public Vector3 RightHandPoint => carryHand != null && carryHand.gameObject.activeInHierarchy
            ? carryHand.position
            : transform.position + Vector3.up * 1.1f + transform.right * 0.3f;
        /// <summary>켜 두는 동안 매달림 자세(두 손을 위로)를 보인다</summary>
        public bool ExternalHangPose { get; set; }
        /// <summary>턱 위로 넘어 올라가는 동작 한 번</summary>
        public void PlayClimbAnim() => SetAnimTrigger(ClimbHash);
        /// <summary>파트너를 끌어올리는 동작 한 번</summary>
        public void PlayPullUpAnim() => SetAnimTrigger(PullUpHash);

        float SapSpeedMultiplier
        {
            get
            {
                float m = 1f;
                for (int i = saps.Count - 1; i >= 0; i--)
                {
                    if (saps[i] == null) { saps.RemoveAt(i); continue; }
                    m = Mathf.Min(m, saps[i].SpeedMultiplier);
                }
                return m;
            }
        }

        float SapJumpMultiplier
        {
            get
            {
                float m = 1f;
                for (int i = saps.Count - 1; i >= 0; i--)
                {
                    if (saps[i] == null) { saps.RemoveAt(i); continue; }
                    m = Mathf.Min(m, saps[i].JumpMultiplier);
                }
                return m;
            }
        }

        // ---------- 묶임·구출 ----------

        // 거대 나뭇가지 등에 맞았을 때. 판정하는 PC(맞은 사람)에서만 효과가 있다
        public bool Bind()
        {
            if (!Simulated || dead || bound || simTime < immuneUntil) return false;
            bound = true;
            rescueCount = 0;
            pendingShakes = 0;
            boundFor = 0f;
            horizontalVelocity = Vector3.zero;
            pushVelocity = Vector3.zero;
            if (verticalVelocity > 0f) verticalVelocity = 0f;
            lastJumpPressedTime = float.NegativeInfinity;
            ResetLedge();
            ReleaseObjectPush();
            DropCarried();
            Raise(PlayerEvent.Bound);
            return true;
        }

        void Free()
        {
            if (!bound) return;
            bound = false;
            stunned = false;
            bothStunLatched = false;
            rescueCount = 0;
            pendingShakes = 0;
            immuneUntil = simTime + tuning.rescueImmunity;
            Raise(PlayerEvent.Freed);
        }

        // 네트워크 콜백. 다음 틱에 반영한다
        void OnRescueShaken(PlayerRole from)
        {
            // 온라인: 이 PC의 로컬이 묶인 사람 / 오프라인: 보낸 역할이 아닌 쪽(더미)
            bool mine = GameServices.IsOnline ? IsLocal : Role != from;
            if (!mine) return;
            if (bound && stunned) { ledgeRescueShakes++; ledgeRescueFrom = from; } // 기절(Z7 롤러): 매달림 구출 QTE와 같은 요청
            else if (bound) pendingShakes++;
            else if (hanging) { ledgeRescueShakes++; ledgeRescueFrom = from; } // 매달림 구출도 같은 요청을 쓴다 (계약 §3.9)
        }

        void UpdateBound(float dt)
        {
            if (bound && stunned) UpdateStun(dt);
            else if (bound)
            {
                boundFor += dt;
                if (pendingShakes > 0)
                {
                    rescueCount += pendingShakes;
                    pendingShakes = 0;
                }
                bool autoFree = tuning.boundAutoFreeSeconds > 0f && boundFor >= tuning.boundAutoFreeSeconds;
                if (rescueCount >= Mathf.Max(1, tuning.rescuePresses) || autoFree) Free();
            }
            else pendingShakes = 0;

            // 둘 다 묶이거나 매달리면(서로 구해 줄 수 없음) 잠시 뒤 체크포인트에서 부활 (각 PC가 자기 플레이어를 Die)
            if (!IsLocal) return;
            var partner = Partner;
            if (UpdateBothStunned(partner, dt)) return;
            bool stuck = bound || hanging;
            if (stuck && partner != null && (partner.IsBound || partner.IsHanging))
            {
                bothBoundFor += dt;
                if (bothBoundFor >= tuning.bothBoundRespawnDelay)
                {
                    bothBoundFor = 0f;
                    if (!GameServices.IsOnline && partner.bound) partner.Free(); // 오프라인 더미는 죽지 않으므로 풀어 준다
                    Die();
                }
            }
            // 파트너 PC가 먼저 2초를 채워 죽으면(죽으면서 묶임이 풀림) 이쪽은 '파트너 안 묶임'으로 보고 타이머가 0으로 돌아가
            // 혼자 묶인 채 남았다 (2026-12-07 KJ #16). 같이 세던 중에 파트너가 풀렸으면(죽음·부활 — 둘 다 묶이면 서로 못 풀어 줌) 이쪽도 바로 부활한다.
            // 파트너의 죽음은 아주 짧아 못 볼 수 있으니 죽음 여부가 아니라 '같이 세던 중 풀림'으로 판단한다.
            // 단 거의 다 센 경우만 (파트너 PC가 조금 먼저 다 센 것). 파트너가 잠깐 매달렸다가 그냥 떨어진 경우엔 묶인 사람은 그대로 (2026-12-07 KJ)
            else if (stuck && partner != null && bothBoundFor > 0f && bothBoundFor >= tuning.bothBoundRespawnDelay - BothBoundFollowTolerance)
            {
                bothBoundFor = 0f;
                Die();
            }
            else bothBoundFor = 0f;
        }

        // 묶인 파트너 옆에서 A/D를 번갈아 누르면 한 번 바뀔 때마다 1회 보낸다
        void UpdateRescuer()
        {
            rescuing = false;
            if (!IsLocal || bound || dead) { lastShakeSign = 0; return; }
            var partner = Partner;
            if (partner == null || !partner.IsBound || partner.IsStunned ||
                (partner.transform.position - transform.position).sqrMagnitude > tuning.rescueRange * tuning.rescueRange)
            {
                lastShakeSign = 0;
                rescueSent = 0;
                return;
            }
            rescuing = true;
            float x = input.Move.x;
            int sign = x > 0.5f ? 1 : x < -0.5f ? -1 : 0;
            if (sign == 0 || sign == lastShakeSign) return;
            lastShakeSign = sign;
            var service = GameServices.Interaction;
            if (service == null) return;
            service.RequestRescueShake(partner.Role);
            rescueSent++;
            RescuePressSerial++;
        }

        // 묶인 동안 이동 없음, 구출 중에는 좌우 입력을 흔들기에만 쓴다
        Vector2 GimmickMoveInput()
        {
            if (bound || input == null) return Vector2.zero;
            Vector2 move = input.Move;
            if (rescuing) move.x = 0f;
            return move;
        }

        // ---------- 절벽 붙잡기 ----------

        // 이 시간(초) 동안 절벽·가장자리를 붙잡지 못하게 한다 (예: Z1 가짜 유리 칸을 밟아 떨어질 때 옆 칸을 잡지 못하게)
        public void BlockLedgeGrab(float seconds)
        {
            ledgeRegrabAt = Mathf.Max(ledgeRegrabAt, simTime + Mathf.Max(0f, seconds));
            DisarmLedgeAssist();
        }

        void TryLedgeGrab()
        {
            if (!IsLocal || DevFlying) return; // 비행 치트 중에는 절벽을 잡지 않는다
            float r = cc.radius, h = cc.height;
            Vector3 center = transform.position + cc.center;
            float feetY = center.y - h * 0.5f;
            if (grounded)
            {
                lastGroundFeet = new Vector3(center.x, feetY, center.z);
                hasGroundFeet = true;
                if (assistArmed && simTime - armedAt > 0.1f) DisarmLedgeAssist(); // 붙잡기 점프 실패 후 착지
                return;
            }
            if (bound || CarryBlocksLedge || knockedBack) DisarmLedgeAssist();
            if (TryAssistGrab(center, feetY, r, h)) return; // 붙잡기 점프는 올라가는 중에도 잡는다
            if (!tuning.ledgeGrabEnabled || verticalVelocity > 0f) return;
            if (bound || CarryBlocksLedge || simTime < ledgeRegrabAt) return;
            if (tuning.ledgeFallGrab && TryFallGrab(center, feetY, r, h)) return;
            if (tuning.ledgeJumpGrab && !knockedBack) TryJumpGrab(center, feetY, r, h);
        }

        // 걷다가·밀려서 절벽 끝을 벗어나 떨어지면, 방금 밟던 끝을 붙잡는다
        bool TryFallGrab(Vector3 center, float feetY, float r, float h)
        {
            if (!hasGroundFeet) return false;
            float groundY = lastGroundFeet.y;
            // 방금 밟던 높이보다 조금 내려갔을 때 잡는다 (너무 많이 떨어졌으면 포기).
            // 프레임이 끊기면 한 번에 많이 떨어지므로 여유를 둔다 (판정은 밟던 높이 기준이라 상관없다)
            float drop = groundY - feetY;
            if (drop < 0.15f) return false;
            if (drop > h * 2f) { hasGroundFeet = false; return false; }

            Vector3 back = lastGroundFeet - new Vector3(center.x, groundY, center.z);
            back.y = 0f;
            float flatDist = back.magnitude;
            back =flatDist > 0.01f ? back / flatDist : -Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            if (back.sqrMagnitude < 0.0001f) return false;

            // 절벽 벽면: 밟던 높이 조금 아래에서 밟던 쪽으로 쏜다
            Vector3 rayOrigin = new Vector3(center.x, groundY - 0.1f, center.z);
            if (!Physics.Raycast(rayOrigin, back, out RaycastHit wall, flatDist + r + 0.5f, tuning.ledgeMask, QueryTriggerInteraction.Ignore)) return false;
            if (wall.collider is CharacterController || Mathf.Abs(wall.normal.y) > 0.3f) return false;
            // 끝(벽면)에서 너무 멀리 날아갔으면 잡지 않는다
            if (wall.distance > tuning.ledgeFallReach + r) { hasGroundFeet = false; return false; }
            Vector3 n = new Vector3(wall.normal.x, 0f, wall.normal.z);
            if (n.sqrMagnitude < 0.0001f) return false;
            n.Normalize();

            // 끝 바깥이 깊게 비어 있어야 절벽. 계단·턱처럼 조금 아래에 바닥이 이어지면 매달리지 않는다
            if (!DeepDropBelow(wall.point, n, groundY, r)) return false;

            Vector3 probe = wall.point - n * 0.15f;
            probe.y = groundY + 0.5f;
            if (!Physics.Raycast(probe, Vector3.down, out RaycastHit top, 1.2f, tuning.ledgeMask, QueryTriggerInteraction.Ignore)) return false;
            if (top.normal.y < 0.7f || top.collider is CharacterController || Mathf.Abs(top.point.y - groundY) > 0.5f) return false;
            if (top.collider.GetComponentInParent<Pushable>() != null) return false;

            hasGroundFeet = false;
            return Hang(n, wall.point, top, r, h);
        }

        // 끝(wallPoint)에서 바깥(n)으로 몇 군데 내려다봐서, 밟던 높이 아래 ledgeMinDrop 안에 바닥이 하나라도 있으면 절벽이 아니다
        bool DeepDropBelow(Vector3 wallPoint, Vector3 n, float groundY, float r)
        {
            float startY = groundY - 0.05f;
            float depth = tuning.ledgeMinDrop;
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = wallPoint + n * (r + 0.1f + i * 0.6f);
                p.y = startY + r;
                if (Physics.SphereCast(p, r * 0.9f, Vector3.down, out RaycastHit hit, r + depth, tuning.ledgeMask, QueryTriggerInteraction.Ignore) &&
                    !(hit.collider is CharacterController))
                    return false;
            }
            return true;
        }

        // 점프해서 앞쪽 벽 끝을 붙잡는다 (PlayerTuning.ledgeJumpGrab)
        void TryJumpGrab(Vector3 center, float feetY, float r, float h)
        {
            Vector3 fwd = GetMoveDirection();
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.0001f) return;
            fwd.Normalize();

            float handY = feetY + h * 0.95f;
            float rayY = Mathf.Max(feetY + h * 0.3f, handY - tuning.ledgeGrabBelow + 0.05f);
            Vector3 rayOrigin = new Vector3(center.x, rayY, center.z);

            if (!Physics.Raycast(rayOrigin, fwd, out RaycastHit wall, r + tuning.ledgeReach, tuning.ledgeMask, QueryTriggerInteraction.Ignore)) return;
            if (wall.collider is CharacterController || Mathf.Abs(wall.normal.y) > 0.3f) return;
            Vector3 n = new Vector3(wall.normal.x, 0f, wall.normal.z);
            if (n.sqrMagnitude < 0.0001f) return;
            n.Normalize();

            Vector3 probe = wall.point - n * 0.15f;
            probe.y = handY + tuning.ledgeGrabAbove;
            if (!Physics.Raycast(probe, Vector3.down, out RaycastHit top, tuning.ledgeGrabAbove + tuning.ledgeGrabBelow, tuning.ledgeMask, QueryTriggerInteraction.Ignore)) return;
            if (top.normal.y < 0.7f || top.collider is CharacterController || top.point.y <= rayY) return;
            if (top.collider.GetComponentInParent<Pushable>() != null) return; // 굴러가는 바위는 붙잡지 않는다
            Hang(n, wall.point, top, r, h);
        }

        // wallPoint: 벽면, top: 끝 윗면, n: 벽에서 바깥(허공) 방향
        bool Hang(Vector3 n, Vector3 wallPoint, RaycastHit top, float r, float h)
        {
            // 올라선 자리에 몸이 들어갈 공간이 있는가 (파트너가 서 있는 건 괜찮다)
            Vector3 standFeet = new Vector3(top.point.x, top.point.y + 0.02f, top.point.z) - n * (r + 0.1f);
            if (Blocked(standFeet, r, h)) return false;

            ledgeNormal = n;
            ledgeProbe = new Vector3(top.point.x, top.point.y + 0.5f, top.point.z);
            ledgeCollider = top.collider;
            climbEnd = standFeet - (cc.center - Vector3.up * h * 0.5f); // 발 위치 → transform 위치

            Vector3 hangFeet = wallPoint + n * (r + 0.05f);
            hangFeet.y = top.point.y - h * 0.95f;
            Vector3 hangPos = hangFeet - (cc.center - Vector3.up * h * 0.5f);
            cc.enabled = false;
            transform.SetPositionAndRotation(hangPos, Quaternion.LookRotation(-n));
            cc.enabled = true;

            hanging = true;
            hangFor = 0f;
            ledgeRescueShakes = 0;
            horizontalVelocity = Vector3.zero;
            verticalVelocity = 0f;
            pushVelocity = Vector3.zero;
            jumping = false;
            knockedBack = false;
            lastJumpPressedTime = float.NegativeInfinity;
            ReleaseObjectPush();
            Raise(PlayerEvent.LedgeGrab);
            return true;
        }

        bool Blocked(Vector3 feet, float r, float h)
        {
            Vector3 a = feet + Vector3.up * (r + 0.05f);
            Vector3 b = feet + Vector3.up * Mathf.Max(r + 0.05f, h - r);
            int count = Physics.OverlapCapsuleNonAlloc(a, b, r * 0.95f, ledgeBuffer, tuning.ledgeMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (ledgeBuffer[i] != cc && !(ledgeBuffer[i] is CharacterController)) return true;
            return false;
        }

        // 매달린 동안 움직일 수 없다. 파트너가 E로 끌어올려 줄 때까지 기다린다
        void UpdateHang(float dt)
        {
            horizontalVelocity = Vector3.zero;
            verticalVelocity = 0f;
            hangFor += dt;
            bool jump = input.ConsumeJump();
            if (ledgeRescueShakes >= Mathf.Max(1, tuning.ledgeRescuePresses))
            {
                ledgeRescueShakes = 0;
                // 구출 QTE: 손을 잡고 두 사람 타이밍 판정. 꺼져 있거나 네트워크 준비 전이면 예전처럼 바로 올라간다
                if (!QteBegin()) { StartClimb(true); return; }
            }
            if (UpdateQteHanger()) return;
            bool selfClimb = tuning.ledgeSelfClimb || DevCheats.SelfClimb;
            // Space = 스스로 손을 놓고 떨어진다 (구출 QTE 중에는 위에서 이미 걸러진다). 혼자 올라가기가 켜져 있으면 Space는 올라가기
            if (jump && !selfClimb && tuning.ledgeJumpRelease) { ReleaseLedge(); return; }
            if (selfClimb) // 개발 치트: 혼자 올라가기
            {
                Vector3 move = GetMoveDirection();
                float toward = Vector3.Dot(move, -ledgeNormal);
                if (jump || toward > 0.5f) { StartClimb(); return; }
                if (toward < -0.5f) { ReleaseLedge(); return; }
            }
            if (tuning.ledgeHangMaxSeconds > 0f && hangFor >= tuning.ledgeHangMaxSeconds) { ReleaseLedge(); return; }
            // 붙잡은 곳이 사라졌으면(숨겨진 발판 등) 떨어진다
            if (ledgeCollider == null || !ledgeCollider.enabled || ledgeCollider.isTrigger ||
                !Physics.Raycast(ledgeProbe, Vector3.down, out RaycastHit hit, 1f, tuning.ledgeMask, QueryTriggerInteraction.Ignore) ||
                hit.collider != ledgeCollider)
                ReleaseLedge();
        }

        // 매달린 파트너 옆에서 E. 처리했으면 줍기·레버에는 넘기지 않는다
        bool TryLedgeRescue()
        {
            if (TryQtePressRescuer()) return true; // 구출 QTE 중: E = 타이밍 입력
            UpdateLedgeRescuer();
            if (!ledgeRescuer) return false;
            var service = GameServices.Interaction;
            if (service == null) return false;
            service.RequestRescueShake(Partner.Role);
            ledgeRescueSent++;
            rescuePressedAt = Time.time;
            return true;
        }

        void UpdateLedgeRescuer()
        {
            var partner = Partner;
            ledgeRescuer = IsLocal && !bound && !hanging && !climbing && !dead && partner != null && (partner.HangingForRescue || partner.IsStunned) &&
                (partner.transform.position - transform.position).sqrMagnitude <= tuning.ledgeRescueRange * tuning.ledgeRescueRange;
            if (!ledgeRescuer) ledgeRescueSent = 0;
        }

        // 구해 줄 수 있는 매달림 (올라가는 중은 제외)
        bool HangingForRescue => hanging || remoteHanging;

        // "Space 놓고 떨어지기" 안내를 띄울 때: 내가 매달려 있고, 놓기가 켜져 있고, 혼자 올라가기가 꺼져 있고, 구출 QTE 중이 아닐 때.
        // UI 세션이 이 값을 보고 안내 UI를 켜고 끈다 (UI가 붙으면 hasHangPromptUi를 true로 → 임시 글상자 숨김)
        public bool HangReleasePrompt => IsLocal && hanging && !dead && tuning.ledgeJumpRelease && !tuning.ledgeSelfClimb && !DevCheats.SelfClimb
            && !(HasQteUi && TryGetRescueQteView(out _));
        bool hasHangPromptUi;

        void ReleaseLedge()
        {
            hanging = false;
            ledgeRegrabAt = simTime + tuning.ledgeRegrabCooldown;
            grounded = false;
            lastGroundedTime = float.NegativeInfinity;
        }

        // rescued: 파트너가 구해 줘서 올라가는가 (혼자 올라가기면 false)
        void StartClimb(bool rescued = false)
        {
            hanging = false;
            climbing = true;
            climbT = 0f;
            climbStart = transform.position;
            cc.enabled = false;
            SetAnimTrigger(ClimbHash);
            Raise(PlayerEvent.LedgeClimb);
            if (rescued) Partner?.PlayPullUp(this, true);
        }

        // ---------- 파트너 끌어올리기 연출 ----------
        // 새 네트워크 이벤트 없이, 각 PC가 매달린 사람의 올라가기 시작(로컬 StartClimb / 원격 LedgeClimb)을 보고 구출한 쪽 PullUp을 재생한다.
        // 구출한 사람이 내 로컬이면: 턱 옆으로 짧게 붙고 벽 바깥을 바라본 채 잠깐 멈춘다 (위치·방향은 transform 동기화로 상대 화면에도 보인다)
        const float PullUpLock = 0.5f;      // 이 시간(초) 동안 제자리 (애니 0.6초, 파트너 Climb 0.45초)
        const float PullUpSnapTime = 0.1f;  // 끌어올리는 자리로 붙는 시간
        const float PullUpInward = 0.5f;    // 턱 모서리에서 안쪽으로 (m)
        const float PullUpSide = 0.6f;      // 파트너 정면에서 옆으로 (올라온 파트너와 몸이 겹치지 않게)
        float rescuePressedAt = float.NegativeInfinity;
        float pullUpUntil = float.NegativeInfinity;
        float pullSnapUntil = float.NegativeInfinity;
        Vector3 pullSnapTo;

        void PlayPullUp(PlayerController hanger, bool rescued)
        {
            if (hanger == null || IsDead || bound || hanging || climbing || seat != null) return;
            float range = tuning.ledgeRescueRange + 1f;
            if ((hanger.transform.position - transform.position).sqrMagnitude > range * range) return;
            if (IsLocal)
            {
                if (Time.time - rescuePressedAt > 1.5f) return; // 내가 E로 구한 게 아니면 (혼자 올라가기 등)
                StartPullUpPose(hanger);
            }
            else if (!rescued) return;
            SetAnimTrigger(PullUpHash);
        }

        void StartPullUpPose(PlayerController hanger)
        {
            float r = cc.radius, h = cc.height;
            // 매달린 사람은 벽을 바라본다 → 벽 바깥(허공) 방향 n = 그 사람 뒤쪽
            Vector3 n = -Vector3.ProjectOnPlane(hanger.transform.forward, Vector3.up);
            if (n.sqrMagnitude < 0.0001f) return;
            n.Normalize();
            Vector3 hangFeet = hanger.transform.position + cc.center - Vector3.up * (h * 0.5f);
            Vector3 edge = hangFeet - n * (r + 0.05f); // 벽면 = 턱 모서리 (Hang()의 hangFeet 기준)
            edge.y = hangFeet.y + h * 0.95f;

            pullUpUntil = simTime + PullUpLock;
            horizontalVelocity = Vector3.zero;
            transform.rotation = Quaternion.LookRotation(n);
            facingLocked = true;

            // 턱 안쪽, 파트너 옆 중 내가 있던 쪽. 바닥이 있고 비어 있을 때만 붙는다
            Vector3 side = Vector3.Cross(Vector3.up, n);
            if (Vector3.Dot(transform.position - edge, side) < 0f) side = -side;
            // 옆 간격은 몸 두 개(반지름 2배)보다 넓게. 좁으면 올라온 파트너와 몸이 겹친다
            Vector3 targetFeet = edge - n * PullUpInward + side * Mathf.Max(PullUpSide, r * 2f + 0.05f);
            pullSnapUntil = float.NegativeInfinity;
            if (!Physics.Raycast(targetFeet + Vector3.up * 1f, Vector3.down, out RaycastHit ground, 1.5f, tuning.ledgeMask, QueryTriggerInteraction.Ignore) ||
                ground.normal.y < 0.7f || ground.collider is CharacterController)
                return;
            targetFeet.y = ground.point.y + 0.02f;
            if (Blocked(targetFeet, r, h)) return;
            pullSnapTo = targetFeet - (cc.center - Vector3.up * h * 0.5f);
            pullSnapUntil = simTime + PullUpSnapTime;
        }

        // 끌어올리는 동안 제자리. true면 이번 틱 일반 이동을 하지 않는다
        bool UpdatePullUp(float dt)
        {
            if (simTime >= pullUpUntil) return false;
            horizontalVelocity = Vector3.zero;
            Vector3 motion = Vector3.down * 2f * dt;
            if (pullSnapUntil > float.NegativeInfinity)
            {
                float left = pullSnapUntil - (simTime - dt);
                Vector3 delta = pullSnapTo - transform.position;
                delta.y = 0f;
                motion += left > dt ? delta * (dt / left) : delta;
                if (simTime >= pullSnapUntil) pullSnapUntil = float.NegativeInfinity;
            }
            cc.Move(motion);
            grounded = cc.isGrounded;
            if (grounded) lastGroundedTime = simTime;
            input.ConsumeJump(); // 끌어올리는 중 누른 점프는 버린다
            return true;
        }

        void UpdateClimb(float dt)
        {
            climbT += dt / Mathf.Max(0.05f, tuning.ledgeClimbTime);
            Vector3 mid = new Vector3(climbStart.x, climbEnd.y, climbStart.z);
            const float upPart = 0.6f;
            transform.position = climbT < upPart
                ? Vector3.Lerp(climbStart, mid, climbT / upPart)
                : Vector3.Lerp(mid, climbEnd, Mathf.Clamp01((climbT - upPart) / (1f - upPart)));
            if (climbT < 1f) return;
            climbing = false;
            cc.enabled = true;
            grounded = true;
            lastGroundedTime = simTime;
            verticalVelocity = -2f;
            ledgeRegrabAt = simTime + tuning.ledgeRegrabCooldown;
        }

        void ResetLedge()
        {
            if ((hanging || climbing) && cc != null) cc.enabled = true;
            hanging = false;
            climbing = false;
            assistReady = false;
            DisarmLedgeAssist();
            pullUpUntil = pullSnapUntil = float.NegativeInfinity;
        }

        // ---------- 붙잡기 점프 ----------
        // 점프 자체는 일반 점프 그대로. 발판 끝자락에서 "여기서 점프하면 손이 저 끝에 닿는다"면 손 표시를 띄우고,
        // 그 상태에서 점프하면 공중에서 손이 그 끝 높이에 왔을 때 붙잡는다 (발은 못 올라서는 거리)

        // 매 틱 (땅): 앞쪽 건너편 끝을 찾아 손 표시. 공중: 점프할 때 고른 끝을 계속 표시
        void UpdateLedgeAssist()
        {
            if (assistArmed)
            {
                assistReady = false;
                ShowAssistHint(armedTop.point);
                return;
            }
            bool usable = IsLocal && tuning.ledgeAssist && !bound && !CarryBlocksLedge && !knockedBack && !dead && simTime >= ledgeRegrabAt;
            if (usable && grounded && FindAssistLedge()) assistReadyAt = simTime;
            // 끝에서 발이 막 떨어진 직후(코요테 시간)에 점프해도 잡히게, 마지막으로 찾은 끝을 잠깐 유지한다
            assistReady = usable && simTime - assistReadyAt <= (grounded ? 0f : tuning.coyoteTime);
            if (assistReady) ShowAssistHint(assistTop.point);
        }

        void ShowAssistHint(Vector3 ledgeTop)
        {
            var hint = AssistHint();
            if (hint != null) hint.Show(ledgeTop + Vector3.up * tuning.ledgeAssistHintHeight);
        }

        LedgeGrabHint AssistHint()
        {
            if (assistHint == null && tuning.ledgeAssistHint != null)
            {
                var go = Instantiate(tuning.ledgeAssistHint);
                go.name = "LedgeGrabHint (" + name + ")";
                assistHint = go.GetComponent<LedgeGrabHint>();
                if (assistHint == null) assistHint = go.AddComponent<LedgeGrabHint>();
            }
            return assistHint;
        }

        // 일반 점프가 시작된 틱에 불린다. 손 표시가 떠 있었으면 그 끝을 붙잡을 대상으로 기억한다
        void ArmLedgeAssist()
        {
            if (!assistReady) return;
            assistReady = false;
            assistArmed = true;
            armedAt = simTime;
            armedNormal = assistNormal;
            armedWall = assistWall;
            armedTop = assistTop;
        }

        void DisarmLedgeAssist()
        {
            assistArmed = false;
            if (assistHint != null) assistHint.Hide();
        }

        // 공중: 기억한 끝 앞에 몸이 닿았고 손이 끝 높이 근처면 매달린다. 손이 끝보다 많이 내려가면 놓친 것
        bool TryAssistGrab(Vector3 center, float feetY, float r, float h)
        {
            if (!assistArmed) return false;
            if (grounded)
            {
                if (simTime - armedAt > 0.1f) DisarmLedgeAssist(); // 착지했으면 끝
                return false;
            }
            float handY = feetY + h * 0.95f;
            float topY = armedTop.point.y;
            if (handY < topY - tuning.ledgeGrabBelow - 0.3f) { DisarmLedgeAssist(); return false; }
            if (handY > topY + tuning.ledgeGrabAbove || handY < topY - tuning.ledgeGrabBelow) return false;
            float dist = Vector3.Dot(new Vector3(center.x - armedWall.x, 0f, center.z - armedWall.z), armedNormal);
            if (dist > r + tuning.ledgeReach + Mathf.Max(0f, tuning.ledgeAssistExtraReach) || dist < 0f) return false;

            // 끝이 아직 있는지 다시 확인한다 (숨겨진 발판 등)
            var col = armedTop.collider;
            RaycastHit top = default;
            bool there = col != null && col.enabled && !col.isTrigger &&
                Physics.Raycast(armedTop.point + Vector3.up * 0.5f, Vector3.down, out top, 1f, tuning.ledgeMask, QueryTriggerInteraction.Ignore) &&
                top.collider == col;
            if (!there) { DisarmLedgeAssist(); return false; }
            Vector3 wallAtMe = armedWall + Vector3.ProjectOnPlane(center - armedWall, armedNormal);
            wallAtMe.y = armedWall.y;
            DisarmLedgeAssist();
            return Hang(armedNormal, wallAtMe, top, r, h);
        }

        // 발판 끝자락에서, 걷는(바라보는) 방향으로 여러 높이로 쏴서 아래가 깊게 빈 건너편 벽의 윗끝을 찾는다. 가장 가까운 것
        bool FindAssistLedge()
        {
            float r = cc.radius, h = cc.height;
            Vector3 center = transform.position + cc.center;
            float feetY = center.y - h * 0.5f;
            Vector3 fwd = GetMoveDirection();
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.0001f) return false;
            fwd.Normalize();
            if (!AtEdge(center, fwd, feetY, r)) return false;

            float above = Mathf.Max(0f, tuning.ledgeAssistAbove), below = Mathf.Max(0f, tuning.ledgeAssistBelow);
            float lowY = feetY - below - 0.3f, highY = feetY + above - 0.1f;
            float range = r + Mathf.Max(0f, tuning.ledgeAssistRange);
            float best = float.PositiveInfinity;
            const int Rays = 6;
            for (int i = 0; i < Rays; i++)
            {
                Vector3 origin = new Vector3(center.x, Mathf.Lerp(highY, lowY, i / (Rays - 1f)), center.z);
                if (!Physics.Raycast(origin, fwd, out RaycastHit wall, range, tuning.ledgeMask, QueryTriggerInteraction.Ignore)) continue;
                if (wall.distance >= best || wall.collider is CharacterController || Mathf.Abs(wall.normal.y) > 0.3f) continue;
                Vector3 n = new Vector3(wall.normal.x, 0f, wall.normal.z);
                if (n.sqrMagnitude < 0.0001f) continue;
                n.Normalize();
                if (Vector3.Dot(n, -fwd) < 0.5f) continue; // 비스듬한 벽은 제외

                Vector3 probe = wall.point - n * 0.15f;
                probe.y = feetY + above + 0.3f;
                if (!Physics.Raycast(probe, Vector3.down, out RaycastHit top, above + below + 0.6f, tuning.ledgeMask, QueryTriggerInteraction.Ignore)) continue;
                if (top.normal.y < 0.7f || top.collider is CharacterController) continue;
                if (top.point.y > feetY + above || top.point.y < feetY - below || top.point.y < wall.point.y - 0.05f) continue;
                if (top.collider.GetComponentInParent<Pushable>() != null) continue;

                // 벽과 나 사이가 깊게 비어 있어야 한다 (계단·턱·평지 벽 제외)
                if (!GapBeforeWall(wall.point, n, wall.distance, top.point.y, r)) continue;
                // 일반 점프로 발이 올라설 수 있으면 손 표시를 띄우지 않는다
                if (tuning.ledgeAssistOnlyUnreachable && NormalJumpReaches(feetY, top.point.y, wall.distance + r + 0.1f)) continue;
                // 일반 점프로 손조차 안 닿으면 띄우지 않는다
                if (!JumpHandsReach(feetY, top.point.y, wall.distance, r, h)) continue;
                // 올라선 자리에 몸이 들어갈 공간
                Vector3 standFeet = new Vector3(top.point.x, top.point.y + 0.02f, top.point.z) - n * (r + 0.1f);
                if (Blocked(standFeet, r, h)) continue;

                best = wall.distance;
                assistNormal = n;
                assistWall = wall.point;
                assistTop = top;
            }
            return best < float.PositiveInfinity;
        }

        // 내 발판이 몸 앞 ledgeAssistEdgeDistance 안에서 끝나는가 (끝자락에 서 있나)
        bool AtEdge(Vector3 center, Vector3 fwd, float feetY, float r)
        {
            Vector3 p = center + fwd * (r + Mathf.Max(0.05f, tuning.ledgeAssistEdgeDistance));
            p.y = feetY + 0.3f + r * 0.5f;
            return !Physics.SphereCast(p, r * 0.5f, Vector3.down, out RaycastHit hit, 0.3f + 1f, tuning.ledgeMask, QueryTriggerInteraction.Ignore) ||
                hit.collider is CharacterController;
        }

        // 벽 바로 앞(내 쪽) 몇 군데를 내려다봐서, 끝 높이 아래 ledgeAssistMinDrop 안에 바닥이 있으면 틈이 아니다
        bool GapBeforeWall(Vector3 wallPoint, Vector3 n, float wallDist, float topY, float r)
        {
            float startY = Mathf.Min(topY, transform.position.y + cc.center.y - cc.height * 0.5f) - 0.05f;
            float maxOut = wallDist - r - 0.2f; // 내 발밑까지는 보지 않는다
            int samples = 0;
            for (int i = 0; i < 3; i++)
            {
                float d = r + 0.1f + i * 0.5f;
                if (d > maxOut) break;
                Vector3 p = wallPoint + n * d;
                p.y = startY + r;
                samples++;
                if (Physics.SphereCast(p, r * 0.9f, Vector3.down, out RaycastHit hit, r + Mathf.Max(0f, tuning.ledgeAssistMinDrop), tuning.ledgeMask, QueryTriggerInteraction.Ignore) &&
                    !(hit.collider is CharacterController))
                    return false;
            }
            return samples > 0;
        }

        float JumpStartSpeed => Mathf.Sqrt(2f * tuning.jumpHeight * SapJumpMultiplier * Mathf.Max(0.0001f, -tuning.gravity));

        // 일반 점프(최고 속도로 달려서)로 targetY 높이에 내려앉기 전까지 dist만큼 갈 수 있나 = 발로 올라설 수 있나
        bool NormalJumpReaches(float feetY, float targetY, float dist)
        {
            float g = -tuning.gravity;
            if (g <= 0.0001f) return false;
            float v = JumpStartSpeed;
            float disc = v * v - 2f * g * (targetY - feetY);
            if (disc < 0f) return false; // 그 높이까지 못 올라간다
            float t = (v + Mathf.Sqrt(disc)) / g;
            return tuning.moveSpeed * SapSpeedMultiplier * t >= dist;
        }

        // 일반 점프(최고 속도)로 손이 닿는 곳(벽 - ExtraReach)에 왔을 때, 손이 끝 높이(ledgeGrabBelow 여유)까지 와 있나.
        // 손이 끝보다 높으면 벽을 타고 내려오다 끝에서 잡히므로 괜찮다
        bool JumpHandsReach(float feetY, float topY, float wallDist, float r, float h)
        {
            float g = -tuning.gravity;
            if (g <= 0.0001f) return false;
            float v = JumpStartSpeed;
            // 붙잡기 점프는 벽에서 ledgeAssistExtraReach만큼 떨어진 곳에서도 손을 뻗어 잡는다
            float t = Mathf.Max(0f, wallDist - r - Mathf.Max(0f, tuning.ledgeAssistExtraReach)) / Mathf.Max(0.01f, tuning.moveSpeed * SapSpeedMultiplier);
            float handAtWall = feetY + v * t - 0.5f * g * t * t + h * 0.95f;
            float handPeak = feetY + v * v / (2f * g) + h * 0.95f;
            return handPeak >= topY - tuning.ledgeGrabBelow && handAtWall >= topY - tuning.ledgeGrabBelow;
        }

        // ---------- 물건 밀기 ----------

        Pushable FindPushable()
        {
            Vector3 center = transform.position + cc.center;
            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            int count = Physics.SphereCastNonAlloc(center, cc.radius * 0.5f, fwd, pushHits, cc.radius + tuning.objectPushReach, ~0, QueryTriggerInteraction.Ignore);
            Pushable best = null;
            float bestDist = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                if (pushHits[i].collider == cc) continue;
                var p = pushHits[i].collider.GetComponentInParent<Pushable>();
                if (p == null || pushHits[i].distance >= bestDist || !p.CanBePushedBy(Role)) continue;
                best = p;
                bestDist = pushHits[i].distance;
            }
            return best;
        }

        // 잡기(E)로 바위를 잡은 상태에서 바위 쪽으로 걸어 들어가면 미는 방향을 주기적으로 알린다. 움직이는 판정은 권한 PC의 Pushable.
        // 잡은 동안은 몸이 안 돌아간다. 걷는 방향이 바위에서 벗어나면 미는 신호만 멈추고 잡기는 유지한다.
        // 다시 E, 점프·낙하, 바위에서 멀어짐, 묶임·넉백·들기 → 놓는다
        void UpdateObjectPush(float dt)
        {
            if (grabbedPushable != null && !CanHoldPushable(grabbedPushable)) ReleaseObjectPush();
            if (grabbedPushable == null)
            {
                if (pushTarget != null) ReleaseObjectPush();
                return;
            }
            pushTarget = grabbedPushable;
            Vector3 dir = Vector3.zero;
            Vector3 move = GetMoveDirection();
            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            if (move.sqrMagnitude > 0.01f && Vector3.Dot(move.normalized, fwd) > 0.5f)
                dir = pushTarget.SnapDirection(fwd);
            if (dir != lastPushDir || (dir != Vector3.zero && simTime - lastPushReport >= PushReportInterval))
            {
                pushTarget.Report(Role, dir);
                lastPushDir = dir;
                lastPushReport = simTime;
            }
        }

        bool CanHoldPushable(Pushable p)
        {
            if (p == null || !p.isActiveAndEnabled) return false;
            if (!IsLocal || dead || bound || hanging || carried != null || knockedBack) return false;
            if (simTime - lastGroundedTime > 0.25f) return false; // 점프·낙하 (잠깐 뜨는 건 봐준다)
            Vector3 center = transform.position + cc.center;
            return p.SurfaceDistance(center) <= cc.radius + tuning.objectPushReach + 0.35f;
        }

        // E: 앞에 밀 수 있는 물건이 있으면 잡는다. 잡은 상태면 놓는다
        bool TryGrabPushable()
        {
            if (grabbedPushable != null) { ReleaseObjectPush(); return true; }
            if (!grounded || bound || hanging || carried != null || knockedBack) return false;
            var p = FindPushable();
            if (p == null) return false;
            grabbedPushable = p;
            pushTarget = p;
            // 바위의 면을 똑바로 보게 돌린다 (미는 방향이 4방향으로 맞춰지므로)
            Vector3 face = p.SnapDirection(Vector3.ProjectOnPlane(transform.forward, Vector3.up));
            if (face.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(face);
            return true;
        }

        void ReleaseObjectPush()
        {
            if (pushTarget != null && lastPushDir != Vector3.zero) pushTarget.Report(Role, Vector3.zero);
            pushTarget = null;
            grabbedPushable = null;
            lastPushDir = Vector3.zero;
            lastPushReport = float.NegativeInfinity;
        }

        Vector3 AdjustMoveForGimmicks(Vector3 dir, out float speed)
        {
            speed = tuning.moveSpeed * SapSpeedMultiplier;
            if (pushTarget != null) speed = Mathf.Min(speed, tuning.objectPushWalkSpeed);
            if (carried != null) speed *= carried.CarrySpeedMultiplier; // 무거운 물건(상자)은 느리게
            speed *= ProneSpeedMultiplier; // 엎드리기
            return dir;
        }

        // true면 이번 틱에는 몸을 돌리지 않는다
        bool FaceGimmickTarget(float dt)
        {
            if (bound || pushTarget != null) return true;
            // 던질 힘을 모으는 동안: 화면 가운데 에임이 가리키는 쪽으로 몸을 돌린다 (던지는 방향과 같음)
            if (throwCharging && Simulated)
            {
                Vector3 aim = ThrowAimFlat();
                if (aim.sqrMagnitude > 0.0001f)
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(aim), tuning.turnSpeed * dt);
                return true;
            }
            return false;
        }

        // 던지는 수평 방향: 화면 가운데(에임)로 쏜 광선이 닿는 곳을 향한다. 카메라가 어깨 옆에 있어도 에임과 어긋나지 않게
        // 플레이어보다 앞쪽에서만 찾고, 아무것도 안 맞으면 카메라 정면
        const float ThrowAimRange = 80f;
        readonly RaycastHit[] aimHits = new RaycastHit[16];
        Vector3 ThrowAimFlat()
        {
            Transform cam = cameraTransform != null ? cameraTransform : Camera.main != null ? Camera.main.transform : null;
            if (cam == null) return Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            Vector3 camFlat = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
            if (camFlat.sqrMagnitude < 0.0001f) camFlat = Vector3.ProjectOnPlane(cam.up, Vector3.up);
            camFlat.Normalize();

            float skip = Mathf.Max(0f, Vector3.Dot(transform.position - cam.position, cam.forward)) + 1f; // 플레이어 몸 너머부터
            int n = Physics.RaycastNonAlloc(cam.position + cam.forward * skip, cam.forward, aimHits, ThrowAimRange, ~0, QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity;
            Vector3 point = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                var h = aimHits[i];
                if (h.collider.transform.IsChildOf(transform)) continue;
                if (carried != null && h.collider.transform.IsChildOf(carried.transform)) continue;
                if (h.distance < best) { best = h.distance; point = h.point; }
            }
            if (float.IsPositiveInfinity(best)) return camFlat;
            Vector3 flat = Vector3.ProjectOnPlane(point - transform.position, Vector3.up);
            return flat.sqrMagnitude > 1f ? flat.normalized : camFlat; // 너무 가까우면(발밑) 카메라 정면
        }

        // ---------- 줍기·던지기 ----------

        // Interact 키. 들고 있으면 던지고, 없으면 가까운 돌멩이를 줍는다. 처리했으면 레버 등에는 넘기지 않는다
        bool TryCarryInteract()
        {
            if (!IsLocal) return false;
            if (TryLedgeRescue()) return true;
            if (TryGrabPushable()) return true;
            if (carried != null)
            {
                if (puttingDown) return true; // 놓는 중에는 던지기 안 함
                // 던질 수 없는 물건(상자·방패): E는 꽂는 곳 등 다른 상호작용으로 넘긴다
                if (!carried.CanThrow) return false;
                // 누르고 있는 동안 파워를 모으고, 떼면 던진다 (UpdateThrowCharge)
                throwCharging = true;
                throwChargeStart = simTime;
                return true;
            }
            var item = PickUpTarget();
            if (item == null) return false;
            if (!item.CanPickUp(this, out string reason))
            {
                ShowNotice(reason);
                return true;
            }
            item.RequestPickUp(Role);
            carried = item;
            carryRequestTime = simTime;
            StartPickUpAnim();
            Raise(PlayerEvent.PickedUp);
            return true;
        }

        // ---------- 던지기 파워 ----------
        bool throwCharging;
        float throwChargeStart;
        ThrowPowerGauge powerGauge;

        // 현재 파워 (0~1). 왕복이면 최대에서 다시 내려간다
        float ThrowPower
        {
            get
            {
                float x = (simTime - throwChargeStart) / Mathf.Max(0.05f, tuning.throwChargeTime);
                return tuning.throwChargePingPong ? Mathf.PingPong(x, 1f) : Mathf.Clamp01(x);
            }
        }

        // 매 틱: 충전 중이면 게이지 표시, 키를 떼면 던진다. 메뉴가 열리는 등 입력이 막히면 던지지 않고 취소
        void UpdateThrowCharge()
        {
            if (!throwCharging) return;
            if (carried == null || !carried.CanThrow || bound || hanging || climbing || dead || seat != null ||
                PlayerInputReader.Blocked || PlayerInputReader.MenuOpen || PlayerInputReader.PauseOpen)
            {
                CancelThrowCharge();
                return;
            }
            float power = ThrowPower;
            if (input.InteractHeld)
            {
                var gauge = PowerGauge();
                if (gauge != null) gauge.Show(power);
                return;
            }
            throwCharging = false;
            if (powerGauge != null) powerGauge.Hide();
            ThrowCarried(power);
        }

        void CancelThrowCharge()
        {
            throwCharging = false;
            if (powerGauge != null) powerGauge.Hide();
        }

        void ThrowCarried(float power)
        {
            Vector3 velocity = ThrowVelocity(power);
            carried.RequestThrow(Role, ReleasePoint(velocity), velocity);
            Vector3 face = new Vector3(velocity.x, 0f, velocity.z);
            if (face.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(face);
            carried = null;
            SetAnimTrigger(ThrowHash);
            Raise(PlayerEvent.Thrown);
        }

        // G 놓기: 던지지 않고 발 앞에 살짝 내려놓는다. 던지기와 같은 동기화(RequestThrow)를 속도 거의 0으로 쓴다 → 다시 주울 수 있다
        const float PlaceAhead = 0.75f, PlaceHeight = 0.35f;
        // G 놓기: 줍기 애니를 거꾸로 재생(PutDown)하고, 손이 바닥에 닿는 순간(PutDownReleaseTime) 돌을 그 자리에 내려놓는다
        const float PutDownReleaseTime = 0.57f; // 줍기 1.14초 중 손이 바닥에 닿는 0.57초를 거꾸로 = 시작 0.57초 뒤
        const float PutDownAnimTime = 1.14f;
        float putDownStartedAt = float.NegativeInfinity;
        bool puttingDown;
        public bool IsPuttingDown => puttingDown;

        // G를 누른 순간 정해진 놓을 자세 (Z3 상자 미리보기). 없으면 평소처럼 손 자리에 놓는다
        bool hasPutDownPose;
        Vector3 putDownPos;
        Quaternion putDownRot;

        void PlaceCarried()
        {
            if (carried == null || !IsLocal || dead || seat != null || puttingDown) return;
            if (!carried.CanPutDown(this, out string reason))
            {
                ShowNotice(reason);
                return;
            }
            hasPutDownPose = carried.PutDownPose(this, out putDownPos, out putDownRot);
            CancelThrowCharge();
            puttingDown = true;
            if (carried.BendToPickUp)
            {
                putDownStartedAt = Time.time;
                SetAnimTrigger(PutDownHash);
            }
            else putDownStartedAt = Time.time - PutDownAnimTime - 0.01f; // 숙이지 않는 물건(상자): 바로 놓는다 (든 자세 유지)
            Raise(PlayerEvent.PutDown);
        }

        // 놓는 중: 돌은 손을 따라 내려가다가 손이 바닥에 닿으면 놓는다. 죽음·좌석 등으로 끊기면 바로 놓는다
        void UpdatePutDown()
        {
            if (!puttingDown) return;
            if (carried == null) { puttingDown = false; return; }
            bool cut = dead || seat != null || bound || hanging || climbing;
            if (!cut && Time.time - putDownStartedAt < PutDownReleaseTime) return;
            puttingDown = false;
            if (hasPutDownPose && !cut)
            {
                hasPutDownPose = false;
                carried.OnPutDownAt(this, putDownPos, putDownRot); // 놓기 요청 먼저 → 손에서 놓이면 바로 그 자세로 고정
                carried.RequestThrow(Role, putDownPos, Vector3.zero);
                carried = null;
                return;
            }
            hasPutDownPose = false;
            Vector3 origin = carried.transform.position;
            if (cut || !tuning.carryInHand || carryHand == null) origin = PlaceFallbackPoint();
            // 손 자리가 바닥보다 낮으면 바닥 위로 올린다 (돌 반지름만큼)
            if (Physics.Raycast(origin + Vector3.up * 0.6f, Vector3.down, out var g, 1.5f, ~0, QueryTriggerInteraction.Ignore) && g.collider != cc)
                origin.y = Mathf.Max(origin.y, g.point.y + 0.26f);
            carried.AdjustPutDown(this, ref origin); // 큰 물건(상자)은 몸 앞 바닥에
            carried.RequestThrow(Role, origin, Vector3.down * 0.3f);
            carried = null; // Thrown 이벤트는 안 쓴다. 상대 화면의 '들고 있음'은 NetPlayer의 carrying 값으로 풀린다
        }

        // 애니 없이 놓을 때(손 모델 없음·끊김) 발 앞 자리
        Vector3 PlaceFallbackPoint()
        {
            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 feet = transform.position;
            float ahead = cc.radius + PlaceAhead;
            // 앞이 벽이면 그만큼 덜 나가서 놓는다 (벽 속에 박히지 않게)
            Vector3 from = feet + Vector3.up * PlaceHeight;
            if (Physics.SphereCast(from, 0.2f, fwd, out var hit, ahead, ~0, QueryTriggerInteraction.Ignore) && hit.collider != cc)
                ahead = Mathf.Max(0f, hit.distance - 0.05f);
            return from + fwd * ahead;
        }

        ThrowPowerGauge PowerGauge()
        {
            if (powerGauge == null && IsLocal && tuning.throwPowerGauge != null)
            {
                var go = Instantiate(tuning.throwPowerGauge);
                go.name = "ThrowPowerGauge (" + name + ")";
                powerGauge = go.GetComponent<ThrowPowerGauge>();
                if (powerGauge == null) powerGauge = go.AddComponent<ThrowPowerGauge>();
            }
            return powerGauge;
        }

        // 포물선 던지기: 카메라가 보는 수평 방향으로, throwArcAngle만큼 올려서. 속도는 파워로 최소~최대 사이.
        // 돌은 Rigidbody 중력으로 날아가므로 궤적은 실제 물리 포물선이다 (가이드라인은 그리지 않는다)
        Vector3 ThrowVelocity(float power)
        {
            Transform cam = cameraTransform != null ? cameraTransform : Camera.main != null ? Camera.main.transform : null;
            Vector3 flat = ThrowAimFlat(); // 에임이 가리키는 수평 방향
            Vector3 right = Vector3.Cross(Vector3.up, flat);
            // 카메라를 위로 올리면 높이, 내리면 낮게 던진다 (궤적 미리보기는 일부러 없음)
            float camPitch = cam != null ? Mathf.Asin(Mathf.Clamp(cam.forward.y, -1f, 1f)) * Mathf.Rad2Deg : tuning.throwAimNeutralPitch;
            float arc = tuning.throwArcAngle + (camPitch - tuning.throwAimNeutralPitch) * tuning.throwAimPitchInfluence;
            float lo = Mathf.Clamp(Mathf.Min(tuning.throwMinArcAngle, tuning.throwMaxArcAngle), -30f, 85f);
            float hi = Mathf.Clamp(Mathf.Max(tuning.throwMinArcAngle, tuning.throwMaxArcAngle), -30f, 85f);
            Vector3 dir = Quaternion.AngleAxis(-Mathf.Clamp(arc, lo, hi), right) * flat;
            float speed = Mathf.Lerp(Mathf.Min(tuning.throwMinSpeed, tuning.throwSpeed), tuning.throwSpeed, Mathf.Clamp01(power));
            return dir * speed;
        }

        void UpdateCarry()
        {
            if (carried == null) { carried = null; return; } // 파괴된 경우 정리
            // 다른 사람이 먼저 주웠으면 요청이 거절된다 (온라인은 응답이 늦게 오므로 잠시 기다린다)
            if (simTime - carryRequestTime > 1f && carried.Holder != Role) carried = null;
        }

        // 손에서 놓는 위치. 손은 몸(CharacterController) 안쪽일 수 있어서, 그대로 놓으면 돌이 몸에 끼어 튕겨 나간다 →
        // 던지는 방향(없으면 정면)으로 몸 바깥까지 밀어낸다
        Vector3 ReleasePoint(Vector3 velocity)
        {
            Vector3 p = CarryPoint;
            Vector3 dir = new Vector3(velocity.x, 0f, velocity.z);
            if (dir.sqrMagnitude < 0.0001f) dir = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (dir.sqrMagnitude < 0.0001f) return p;
            dir.Normalize();
            Vector3 center = transform.position + cc.center;
            float ahead = Vector3.Dot(new Vector3(p.x - center.x, 0f, p.z - center.z), dir);
            float need = cc.radius + ReleaseClearance;
            if (ahead < need) p += dir * (need - ahead);
            return p;
        }

        const float ReleaseClearance = 0.35f; // 몸 바깥 여유 (돌 반지름 0.25 + 여유)

        /// <summary>든 물건을 그 자리에 바로 놓는다 (Z3 방패 꽂기 등, 애니 없음). 내 캐릭터만</summary>
        public void ReleaseCarriedTo(Vector3 position)
        {
            if (!IsLocal || carried == null) return;
            CancelThrowCharge();
            puttingDown = false;
            carried.RequestThrow(Role, position, Vector3.zero);
            carried = null;
            Raise(PlayerEvent.PutDown);
        }

        void DropCarried()
        {
            CancelThrowCharge();
            if (carried == null) { carried = null; return; }
            Vector3 origin = ReleasePoint(Vector3.zero);
            carried.AdjustPutDown(this, ref origin);
            carried.RequestThrow(Role, origin, Vector3.zero);
            carried = null;
        }

        // ---------- 수액 ----------

        public void EnterSap(SapZone zone)
        {
            if (zone != null && !saps.Contains(zone)) saps.Add(zone);
        }

        public void ExitSap(SapZone zone) => saps.Remove(zone);

        // ---------- 점프 버섯 ----------

        void CheckMushroom(Collider col)
        {
            if (!mushroomCache.TryGetValue(col, out JumpMushroom m))
            {
                m = col.GetComponentInParent<JumpMushroom>();
                mushroomCache[col] = m;
            }
            if (m != null && m.isActiveAndEnabled) pendingMushroom = m;
        }

        void ApplyMushroomLaunch()
        {
            var m = pendingMushroom;
            pendingMushroom = null;
            if (m == null || bound) return;
            Vector3 lateral = m.LateralLaunchVelocity;
            if (lateral.sqrMagnitude > 0.01f)
            {
                ResetLedge();
                ReleaseObjectPush();
                StartHeavyKnockback(lateral.normalized, lateral.magnitude, m.LaunchSpeed);
                // 버섯을 밟고 튕기는 건 점프 모션 (JumpUp → 다 끝나면 Fall). 일반 강한 넉백은 낙하(Fall) 그대로
                SetAnimTrigger(JumpHash);
                mushroomJumpCount++; // 상대 화면이 버섯 점프로 알아보는 기준 (아래 Jumped와 짝)
                Raise(PlayerEvent.Jumped);
                m.PlayBounce();
                return;
            }
            verticalVelocity = m.LaunchSpeed;
            grounded = false;
            jumping = true;
            lastGroundedTime = float.NegativeInfinity;
            lastJumpPressedTime = float.NegativeInfinity;
            SetAnimTrigger(JumpHash); // 버섯을 밟고 튕기는 건 점프 모션
            mushroomJumpCount++; // NetPlayer가 [Networked]로 보낸다: 상대 화면이 일반 점프와 구분하는 기준
            Raise(PlayerEvent.Jumped);
            m.PlayBounce();
        }

        // ---------- 원격 연출 ----------

        void ApplyRemoteGimmickEvent(PlayerEvent e)
        {
            switch (e)
            {
                case PlayerEvent.Bound: remoteBound = true; break;
                case PlayerEvent.Freed: remoteBound = false; break;
                case PlayerEvent.Died:
                case PlayerEvent.Respawned:
                    remoteDead = e == PlayerEvent.Died;
                    remoteBound = false;
                    remoteHanging = false;
                    remoteCarrying = false;
                    break;
                case PlayerEvent.LedgeGrab: remoteHanging = true; break;
                case PlayerEvent.LedgeClimb:
                    remoteHanging = false;
                    SetAnimTrigger(ClimbHash);
                    Partner?.PlayPullUp(this, false); // 내 로컬이 E로 구했으면 끌어올리기 연출
                    break;
                case PlayerEvent.KnockbackHeavy:
                    animGroundAt = float.NegativeInfinity; // 원격도 날아가는 동안 바로 낙하(Fall) 애니
                    remoteHanging = false; // 버섯 옆 발사는 같이 오는 Jumped에서 점프 모션·찌그러짐 처리
                    break;
                case PlayerEvent.Jumped:
                    remoteHanging = false;
                    break;
                case PlayerEvent.Landed:
                case PlayerEvent.Pushed:
                    remoteHanging = false;
                    break;
                case PlayerEvent.PickedUp:
                    remoteCarrying = true;
                    StartPickUpAnim();
                    break;
                case PlayerEvent.Thrown:
                    remoteCarrying = false;
                    SetAnimTrigger(ThrowHash);
                    break;
                case PlayerEvent.PutDown:
                    {
                        var held = HeldItem;
                        if (held != null && !held.BendToPickUp) break; // 상자: 숙이는 동작 없음 (상자 쪽에서 겉모습을 부드럽게 옮김)
                        putDownStartedAt = Time.time; // 원격: 애니만 (돌 위치는 손을 따라가다 권한 PC가 놓은 자리로)
                        SetAnimTrigger(PutDownHash);
                    }
                    break;
            }
            UpdateGimmickAnimator();
        }

        // 던지기 준비·밀기 자세는 상대 PC의 NetPlayer가 [Networked]로 보낸 값을 받는다
        bool remoteThrowCharging, remotePushing;

        // ---- 버섯 점프 판별 (원격, 수직·옆 발사 공통) ----
        // 버섯 점프도 점프 모션이라 애니는 일반 점프와 같고, 판별은 버섯 찌그러짐을 일반 점프에서 안 나게 하는 데 쓴다.
        // Jumped(RPC)와 MushroomJumpCount(동기값)는 도착 순서가 정해져 있지 않다.
        // · 값이 먼저: Jumped가 오면 바로 버섯 점프로 처리
        // · Jumped가 먼저: JumpHoldTime만큼 보류했다가 그 안에 값이 오면 버섯 점프, 안 오면 일반 Jump 트리거
        // 어느 쪽이든 한 번만 재생된다. 버섯 위치(PlayNearest)는 찌그러질 버섯을 고르는 데만 쓴다.
        int mushroomJumpCount;
        public int MushroomJumpCount => mushroomJumpCount;
        bool netMushroomInit;
        int netMushroomCount;
        float mushroomCountAt = float.NegativeInfinity;
        float pendingJumpAt = float.NegativeInfinity;
        const float JumpHoldTime = 0.15f;
        const float MushroomCountWindow = 0.3f;

        public void SetRemoteMushroomJumps(int count)
        {
            if (Simulated) return;
            if (!netMushroomInit) { netMushroomInit = true; netMushroomCount = count; return; } // 중간 접속: 지난 점프는 무시
            if (count == netMushroomCount) return;
            netMushroomCount = count;
            if (!float.IsNegativeInfinity(pendingJumpAt))
            {
                pendingJumpAt = float.NegativeInfinity;
                PlayRemoteMushroomJump();
            }
            else mushroomCountAt = Time.time;
        }

        void OnRemoteJumped()
        {
            if (Time.time - mushroomCountAt <= MushroomCountWindow)
            {
                mushroomCountAt = float.NegativeInfinity;
                PlayRemoteMushroomJump();
            }
            else pendingJumpAt = Time.time;
        }

        void PlayRemoteMushroomJump()
        {
            SetAnimTrigger(JumpHash); // 버섯 점프도 점프 모션 (보류 없이 바로)
            JumpMushroom.PlayNearest(transform.position);
        }

        void UpdateRemoteJumpHold()
        {
            if (float.IsNegativeInfinity(pendingJumpAt) || Time.time - pendingJumpAt < JumpHoldTime) return;
            pendingJumpAt = float.NegativeInfinity;
            SetAnimTrigger(JumpHash);
        }

        // 묶임·매달림·들기·죽음 "현재 상태": 상대 PC의 NetPlayer가 [Networked]로 보낸 값이 기준이다.
        // 값이 바뀐 순간(edge)에만 적용한다 → 같은 변화가 RPC 이벤트로 먼저 와서 이미 반영돼 있으면 아무것도 안 한다.
        // 이벤트를 놓쳤거나 중간에 들어온 쪽만 값으로 따라잡는다 (Bound·Died는 연출까지 합성 이벤트로 재생).
        bool remoteDead, netBound, netHanging, netCarrying, netDead;
        const float SynthDedupeWindow = 0.5f;
        float synthBoundAt = float.NegativeInfinity, synthFreedAt = float.NegativeInfinity;
        float synthDiedAt = float.NegativeInfinity, synthRespawnedAt = float.NegativeInfinity;

        public bool IsBoundNow => IsBound;
        public bool IsHangingNow => IsHanging;
        public bool IsCarryingNow => IsCarrying;

        public void SetRemoteLifeState(bool boundValue, bool hangingValue, bool carryingValue, bool deadValue)
        {
            if (Simulated) return;
            if (boundValue != netBound)
            {
                netBound = boundValue;
                if (remoteBound != boundValue)
                {
                    PlayRemoteEvent(boundValue ? PlayerEvent.Bound : PlayerEvent.Freed);
                    if (boundValue) synthBoundAt = Time.time; else synthFreedAt = Time.time;
                }
            }
            if (hangingValue != netHanging) { netHanging = hangingValue; remoteHanging = hangingValue; }
            if (carryingValue != netCarrying) { netCarrying = carryingValue; remoteCarrying = carryingValue; }
            if (deadValue != netDead)
            {
                netDead = deadValue;
                if (remoteDead != deadValue)
                {
                    PlayRemoteEvent(deadValue ? PlayerEvent.Died : PlayerEvent.Respawned);
                    if (deadValue) synthDiedAt = Time.time; else synthRespawnedAt = Time.time;
                }
            }
        }

        // 합성 이벤트 직후 진짜 RPC 이벤트가 따라오면 한 번만 재생되도록 버린다
        bool ConsumeSynthEvent(PlayerEvent e)
        {
            switch (e)
            {
                case PlayerEvent.Bound: return ConsumeSynth(ref synthBoundAt);
                case PlayerEvent.Freed: return ConsumeSynth(ref synthFreedAt);
                case PlayerEvent.Died: return ConsumeSynth(ref synthDiedAt);
                case PlayerEvent.Respawned: return ConsumeSynth(ref synthRespawnedAt);
                default: return false;
            }
        }

        static bool ConsumeSynth(ref float at)
        {
            if (Time.time - at > SynthDedupeWindow) return false;
            at = float.NegativeInfinity;
            return true;
        }

        // 원격 부활 연출 보류 (2026-12-11 온라인 "부활 2번" 수정).
        // 상대 PC에서 죽음 값(Dead)은 최신값으로 바로 읽히지만 위치는 보간 때문에 약 0.4초 늦게 따라온다.
        // 그래서 Respawned를 바로 내면 죽은 자리(용암 속 등)에서 모델이 다시 보이고 튀어나옴·반짝이·소리가 난 뒤
        // 체크포인트로 또 나타났다. 위치가 실제로 옮겨지거나(RemoteRespawnMinMove 이상) RemoteRespawnMaxWait가 지나면 그때 낸다.
        // 상태(remoteDead 등)는 ApplyRemoteGimmickEvent에서 바로 바꾸고, 연출 이벤트만 미룬다.
        const float RemoteRespawnMinMove = 1.5f, RemoteRespawnMaxWait = 0.6f;
        bool remoteRespawnPending, remoteLandAfterRespawn;
        Vector3 remoteRespawnFrom;
        float remoteRespawnSince;

        void HoldRemoteRespawn()
        {
            remoteRespawnPending = true;
            remoteLandAfterRespawn = false;
            remoteRespawnFrom = transform.position;
            remoteRespawnSince = Time.time;
        }

        void FlushRemoteRespawn()
        {
            remoteRespawnPending = false;
            Raise(PlayerEvent.Respawned);
            if (remoteLandAfterRespawn) { remoteLandAfterRespawn = false; Raise(PlayerEvent.Landed); }
        }

        // 온라인 내 캐릭터: 부활은 틱 밖 순간이동이라 다음 틱에 확정되기 전 한 프레임쯤 화면(모델·카메라)이 죽은 자리에 머문다.
        // 그 프레임에 모델이 보이고 부활 소리가 멀리서(카메라 기준 수백 m) 재생됐다 (2026-12-11 측정).
        // 부활 연출(모델 다시 보이기·소리·반짝이)은 자리가 맞은 뒤 한다. Respawned 이벤트 자체(부활 직후 보호 등 로직)는 그대로 바로 난다.
        const float RespawnSettleMaxWait = 0.3f;

        public void AfterRespawnSettled(System.Action action)
        {
            if (!IsLocal || !GameServices.IsOnline || !isActiveAndEnabled) { action(); return; }
            StartCoroutine(WaitRespawnSettled(transform.position, action));
        }

        System.Collections.IEnumerator WaitRespawnSettled(Vector3 target, System.Action action)
        {
            float until = Time.time + RespawnSettleMaxWait;
            yield return null;
            while (Time.time < until && (transform.position - target).sqrMagnitude > 0.25f) yield return null;
            if (!dead) action(); // 그 사이 또 죽었으면 생략
        }

        // LateUpdate(Seat.cs): 네트워크 위치가 이번 프레임에 반영된 뒤 본다
        void UpdateRemoteRespawnHold()
        {
            if (!remoteRespawnPending) return;
            if (IsLocal) { remoteRespawnPending = false; return; }
            bool moved = (transform.position - remoteRespawnFrom).sqrMagnitude >= RemoteRespawnMinMove * RemoteRespawnMinMove;
            if (moved || Time.time - remoteRespawnSince >= RemoteRespawnMaxWait) FlushRemoteRespawn();
        }
        public bool IsThrowCharging => throwCharging;
        public bool IsPushingNow => IsPushingObject;

        /// <summary>원격 플레이어: 상대 PC가 보낸 던지기 준비·밀기 상태 (NetPlayer가 Render에서 부름)</summary>
        public void SetRemoteGimmickPose(bool throwChargingValue, bool pushingValue)
        {
            if (Simulated) return;
            remoteThrowCharging = throwChargingValue;
            remotePushing = pushingValue;
        }

        void UpdateGimmickAnimator()
        {
            if (animator == null || animator.runtimeAnimatorController == null) return;
            SetAnimBool(HangingHash, IsHanging || ExternalHangPose);
            // 기절도 내부로는 묶임이지만 애니는 따로 (가시 = Bound, 롤러·불화살 = Stunned, 2026-12-12 KJ)
            bool stunAnim = IsStunned && !IsDead;
            SetAnimBool(StunnedHash, stunAnim);
            SetAnimBool(BoundHash, IsBound && !stunAnim);
            UpdateStunFx();
            SetAnimBool(StruggleHash, InSap);
            int carryPose = HeldCarryPose();
            // 원격: 놓기 신호가 공유 상태보다 먼저 오면 든 자세가 먼저 풀려 상자가 손을 따라 내려간 뒤 바닥으로 튄다
            // → 숙이지 않는 물건(상자)은 공유 상태로 아직 들고 있으면 든 자세 유지 (상자가 놓일 때 한 번에 0.25초 옮겨 감)
            bool carrying = IsCarrying;
            if (!carrying && !Simulated) { var h = HeldItem; carrying = h != null && !h.BendToPickUp; }
            bool carryAnim = carrying && Time.time - pickUpStartedAt >= PickUpCarryBlendTime && Time.time - putDownStartedAt >= PutDownAnimTime;
            // 방패를 든 채 엎드리면 방패는 등에 붙고, 팔은 기어가는 동작 그대로 둔다
            if (carryPose == 2 && IsProne) carryAnim = false;
            SetAnimInt(CarryPoseHash, carryPose);
            SetAnimBool(CarryingHash, carryAnim);
            SetAnimBool(ThrowChargingHash, Simulated ? throwCharging : remoteThrowCharging);
            SetAnimBool(PushingHash, Simulated ? IsPushingObject : remotePushing);
            SetAnimBool(ProneHash, IsProne);
        }

        bool HasAnimParam(int hash, AnimatorControllerParameterType type)
        {
            if (animator == null || !animator.isActiveAndEnabled) return false;
            var controller = animator.runtimeAnimatorController;
            if (controller == null) return false;
            if (controller != animParamsFor)
            {
                // 모델을 바꾼 직후 등 Animator가 아직 준비되지 않으면 파라미터 목록이 비어 온다.
                // 빈 목록을 기억하면 그 뒤로 Carrying 등을 영영 못 넣으므로(2026-12-09 레드 봇에서 발견) 다음 프레임에 다시 읽는다
                var ps = animator.parameters;
                if (ps.Length == 0) return false;
                animParamsFor = controller;
                animParams.Clear();
                foreach (var p in ps) animParams[p.nameHash] = p.type;
            }
            return animParams.TryGetValue(hash, out var t) && t == type;
        }

        void SetAnimBool(int hash, bool value)
        {
            if (HasAnimParam(hash, AnimatorControllerParameterType.Bool)) animator.SetBool(hash, value);
        }

        void SetAnimFloat(int hash, float value)
        {
            if (HasAnimParam(hash, AnimatorControllerParameterType.Float)) animator.SetFloat(hash, value);
        }

        void SetAnimTrigger(int hash)
        {
            if (HasAnimParam(hash, AnimatorControllerParameterType.Trigger)) animator.SetTrigger(hash);
        }

        void SetAnimInt(int hash, int value)
        {
            if (HasAnimParam(hash, AnimatorControllerParameterType.Int)) animator.SetInteger(hash, value);
        }

        /// <summary>이 역할이 든 물건 종류: 0 = 한 손(돌 등), 1 = 상자, 2 = 방패. 로컬은 들고 있는 물건, 원격은 물건의 Holder로 찾는다</summary>
        int HeldCarryPose()
        {
            if (!IsCarrying && Simulated) return 0; // 원격은 공유 상태(Holder)로 아직 든 물건이 있으면 그 자세 유지 (놓기 신호가 먼저 와도 손이 먼저 풀리지 않게)
            CarryItem held = HeldItem;
            if (!Simulated)
            {
                if (held != null) remoteHeldGuess = held;
                else if (IsCarrying) held = remoteHeldGuess; // 들기 신호는 왔는데 공유 상태가 아직(줍기) / 이미 풀림(놓기): 짐작한 물건 자세 유지
            }
            if (held is CarryShield) return 2;
            if (held is CarryCrate) return 1;
            return 0;
        }

        // 원격 캐릭터는 시뮬레이션하지 않으므로, 동기화된 위치가 움직인 만큼으로 달리기 애니 Speed를 정한다
        Vector3 remoteLastPos;
        bool remoteHasLast;
        float remoteSpeed;

        // 2026-12-10 팀 테스트: 발판에 실려 가기만 해도 달리는 모습이었다 → 발밑 발판이 실어 준 빠르기는 빼고 센다.
        // 발판 빠르기는 지금 시각 기준이고 원격 위치는 조금 늦게 오므로, 발판 위에서는 이 값(m/s) 아래를 0으로 본다 (출발·멈춤 때 다리 꿈틀거림 방지)
        const float RemoteRideDeadZone = 0.8f;  // 발판 위 원격: 부드럽게 한 남는 걸음이 이보다 작으면 서 있음 (걷기 6m/s, 2026-12-10 0.3→0.8)
        const int RemoteLagSteps = 8;          // 늦음 후보: 0, 0.05, … 0.4초
        float remoteRideWalk;
        const double RemoteLagStep = 0.05;

        /// <summary>원격 캐릭터 애니용 수평 빠르기: 위치 변화 빠르기에서 발판이 실어 준 수평 빠르기를 뺀 크기 (테스트에서도 부른다)</summary>
        public static float RemoteWalkSpeed(Vector3 displacement, float dt, Vector3 rideVelocity, bool onRide) =>
            RemoteWalkSpeed(displacement, dt, rideVelocity, onRide, RemoteRideDeadZone);

        public static float RemoteWalkSpeed(Vector3 displacement, float dt, Vector3 rideVelocity, bool onRide, float deadZone)
        {
            if (dt <= 0f) return 0f;
            Vector3 v = displacement / dt;
            v.y = 0f;
            if (!onRide) return v.magnitude;
            rideVelocity.y = 0f;
            float walk = (v - rideVelocity).magnitude;
            return walk < deadZone ? 0f : walk;
        }

        void UpdateRemoteSpeed()
        {
            Vector3 pos = transform.position;
            float dt = Time.deltaTime;
            // 원격은 발밑을 짧게 내려다봐서 땅에 있는지 본다 (CharacterController 안에서 시작하므로 자기 몸은 안 맞는다)
            Vector3 feet = pos + cc.center - Vector3.up * (cc.height * 0.5f - cc.radius);
            bool onGround = Physics.SphereCast(feet, cc.radius * 0.9f, Vector3.down, out RaycastHit groundHit, cc.radius * 0.1f + 0.15f,
                ~0, QueryTriggerInteraction.Ignore);
            // 발밑 시계 발판: 오르내리는 발판 위에서 원격 위치는 네트워크로 조금 늦게 와서 발판 속에 파묻히거나(올라갈 때) 떠 보인다(내려갈 때).
            // 시계로 움직이는 발판일 때만 위아래 0.5m 여유를 둔다 (일반 점프 판정은 그대로)
            ClockDrivenObstacle ride = onGround && groundHit.collider != cc ? groundHit.collider.GetComponentInParent<ClockDrivenObstacle>() : null;
            if (!onGround && Physics.SphereCast(feet + Vector3.up * 0.5f, cc.radius * 0.9f, Vector3.down, out RaycastHit rideHit, 1.0f,
                    ~0, QueryTriggerInteraction.Ignore)
                && rideHit.collider != cc && (ride = rideHit.collider.GetComponentInParent<ClockDrivenObstacle>()) != null)
                onGround = true;
            if (remoteHasLast && dt > 0f)
            {
                Vector3 d = pos - remoteLastPos;
                remoteVerticalSpeed = d.y / dt;
                // 점프 중(올라가는 중)에는 발판 빠르기를 빼지 않는다 (내 캐릭터도 공중에서는 발판 이동을 받지 않는다)
                bool onRide = ride != null && remoteVerticalSpeed <= 0.5f + Mathf.Max(0f, ride.GetVelocityAt(pos).y);
                // 원격 위치는 네트워크로 0.1~0.3초 늦게 온다 → 가속하는 발판(Z2 가로 발판 등)에서는 지금 시각의 발판 빠르기와 어긋나 걷는 것처럼 보였다.
                // 늦음 0~0.3초 중 남는 걸음이 가장 작은 값을 쓴다 (실려 가기만 하면 거의 0, 실제로 걸으면 걸음 빠르기가 그대로 남는다) (2026-12-10 온라인 시험)
                // 그래도 원격 위치가 프레임마다 조금씩 들쭉날쭉해 0.2~0.5로 튀었다(걷기 기준 0.1) → 발판 위에서는 남는 걸음을 먼저 부드럽게 한 뒤 0.8m/s 밑은 서 있는 것으로 본다
                float v = RemoteWalkSpeed(d, dt, Vector3.zero, false);
                if (onRide)
                {
                    float raw = float.MaxValue;
                    for (int k = 0; k <= RemoteLagSteps; k++)
                        raw = Mathf.Min(raw, RemoteWalkSpeed(d, dt, ride.RiderVelocityAt(pos, k * RemoteLagStep), true, 0f));
                    remoteRideWalk = Mathf.Lerp(remoteRideWalk, raw, 1f - Mathf.Exp(-6f * dt));
                    v = remoteRideWalk < RemoteRideDeadZone ? 0f : remoteRideWalk;
                }
                else remoteRideWalk = 0f;
                if (v > tuning.moveSpeed * 4f) v = 0f; // 순간이동·부활은 달리기로 치지 않는다
                remoteSpeed = Mathf.Lerp(remoteSpeed, v, 1f - Mathf.Exp(-15f * dt)); // 네트워크 보간 떨림 완화
            }
            remoteLastPos = pos;
            remoteHasLast = true;
            if (animator == null || animator.runtimeAnimatorController == null) return;
            SetAnimFloat(SpeedHash, remoteSpeed);
            // 상대 머리 위: 원격 위치가 조금 늦게 와서 머리에서 살짝 떠 보일 수 있다 → 여유를 더 준다. 올라가는 중(점프)은 제외
            if (!onGround && remoteVerticalSpeed <= 0.5f && StandingOnPlayer(0.35f)) onGround = true;
            SetGroundAnim(onGround, Time.time);
        }

        float remoteVerticalSpeed;

        // 다른 플레이어 머리 위에 서 있는지. 캡슐 머리가 둥글어 CharacterController 땅 판정(cc.isGrounded)이 꺼지거나 깜빡여서
        // 머리 위에 서 있는데도 낙하(Fall) 애니가 나왔다 → 이 판정으로 애니는 서 있는 것(Idle)으로 본다
        static readonly RaycastHit[] playerProbeHits = new RaycastHit[8];

        bool StandingOnPlayer(float reach)
        {
            Vector3 feet = transform.position + cc.center - Vector3.up * (cc.height * 0.5f - cc.radius);
            const float lift = 0.3f;
            int n = Physics.SphereCastNonAlloc(feet + Vector3.up * lift, cc.radius * 0.9f, Vector3.down, playerProbeHits,
                lift + reach, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = playerProbeHits[i];
                if (h.collider == null || h.collider == cc || h.distance <= 0f) continue; // 시작부터 겹친 것(옆에 붙은 상대 등)은 제외
                if (h.point.y > feet.y) continue; // 발 아래가 아니라 옆에 닿은 것
                var other = h.collider.GetComponentInParent<PlayerController>();
                if (other != null && other != this) return true;
            }
            return false;
        }

        // Airborne은 잠깐(AirborneDelay) 이상 공중일 때만 켠다. 계단·비탈에서 땅 판정이 한 틱 꺼져도 낙하 애니가 깜빡이지 않게
        const float AirborneDelay = 0.1f;
        float animGroundAt = float.NegativeInfinity;

        // 켜면 땅 판정과 상관없이 낙하(Fall) 애니를 유지한다. 좌석에 앉혀 아래로 옮기는 연출(Z3 붕괴 등)에서 쓴다
        public bool ForceFallAnim { get; set; }

        void SetGroundAnim(bool onGround, float now)
        {
            if (ForceFallAnim) { animGroundAt = float.NegativeInfinity; SetAnimBool(GroundedHash, false); SetAnimBool(AirborneHash, true); return; }
            if (onGround) animGroundAt = now;
            SetAnimBool(GroundedHash, onGround);
            SetAnimBool(AirborneHash, !onGround && now - animGroundAt >= AirborneDelay);
        }

        // ---------- 개발 키 · 안내 ----------

        void Update()
        {
            if (!Simulated)
            {
                UpdateGimmickAnimator(); // 원격: 수액 발버둥 등은 각 PC에서 직접 판정한다
                UpdateRemoteSpeed();
                UpdateRemoteJumpHold();
            }
            else remoteHasLast = false;
            if (IsLocal && !dead) UpdatePickUpPrompt();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (IsLocal && !dead && !PlayerInputReader.Blocked && !PlayerInputReader.MenuOpen && !PlayerInputReader.PauseOpen)
            {
                var kb = Keyboard.current;
                if (kb != null && kb.f4Key.wasPressedThisFrame) DebugBindKey();
            }
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // F4: 내가 묶였거나 매달렸으면 구출 1회 / 오프라인이면 더미 파트너를 묶기 / 그 외에는 나를 묶기
        void DebugBindKey()
        {
            if (bound) { pendingShakes++; return; }
            if (hanging) { ledgeRescueShakes++; ledgeRescueFrom = Partner != null ? Partner.Role : PlayerRole.None; return; }
            var partner = Partner;
            if (!GameServices.IsOnline && partner != null && !partner.bound && partner.Bind()) return;
            Bind();
        }
#endif

        // E로 주울 물건: 줍기 거리 안 + 바라보는 쪽 (안내 표시와 실제 줍기가 같은 조건)
        CarryItem PickUpTarget() => CarryItem.FindNearestInFront(transform.position, transform.forward, tuning.pickUpRange);

        // 주울 수 있는 돌 위에 상호작용 표시 (InteractPromptUI). E 우선순위(끌어올리기·밀기 잡기 > 줍기)와 맞춘다
        void UpdatePickUpPrompt()
        {
            if (carried != null || bound || hanging || climbing) return;
            // 2026-12-09: 먼 물건 표시는 없앰. 줍기 거리 안 + 바라보는 쪽일 때만 표시 (E 줍기 조건과 같음)
            if (ledgeRescuer || grabbedPushable != null) return;
            if (grounded && FindPushable() != null) return;
            var item = PickUpTarget();
            if (item == null) return;
            InteractPrompt.Show(this, item.PromptPoint);
        }

        GUIStyle promptStyle;

        void OnGUI()
        {
            if (!IsLocal || dead || PlayerInputReader.Blocked || PlayerInputReader.MenuOpen || PlayerInputReader.PauseOpen) return;
            string text = null;
            if (HasQteUi && TryGetRescueQteView(out _)) return; // 구출 QTE는 링 UI가 안내한다
            // 새 안내는 ThornRescuePromptUI (숫자 없음). 프리팹이 없을 때만 예전 글상자
            if (bound) { if (!hasThornPromptUi) text = $"묶였어요! 파트너가 옆에서 A/D를 번갈아 눌러 구해 줘야 해요  ({rescueCount}/{tuning.rescuePresses})"; }
            else if (rescuing) { if (!hasThornPromptUi) text = $"A/D 번갈아 눌러 구출!  ({rescueSent})"; }
            // 매달린 사람 화면에는 구출 안내를 띄우지 않는다 (2026-11-30 KJ). 혼자 올라가기 치트일 때만 조작 안내
            else if (hanging) { if (tuning.ledgeSelfClimb) text = "W/Space 올라가기 · S 놓기"; else if (HangReleasePrompt && !hasHangPromptUi) text = "Space 놓고 떨어지기"; }
            else if (hasRescuePromptUi)
            {
                // 끌어올리기·던지기·잡기·놓기는 E 안내 알약(LedgeRescuePromptUI). 돌 위 표시 UI가 없을 때만 회색 "E 줍기"
                if (Event.current.type == EventType.Repaint && !InteractPrompt.HasUi && !TryGetKeyPrompt(out _, out _)
                    && PickUpTarget() != null) text = "E 줍기";
            }
            else if (ledgeRescuer) text = "E 끌어올리기";
            else if (carried != null) text = carried.CanThrow ? $"E 던지기 · {input.DropKeyName} 놓기" : $"{input.DropKeyName} {carried.DropLabel}";
            else if (grabbedPushable != null)
                text = grabbedPushable.RequiredPushers >= 2 && !grabbedPushable.VisiblyMoving
                    ? "무거워요! 파트너도 잡고 같은 방향으로 같이 밀어요 · E 놓기"
                    : "앞으로 걸어 밀기 · E 놓기";
            else if (Event.current.type == EventType.Repaint && grounded && FindPushable() != null) text = "E 잡기";
            else if (Event.current.type == EventType.Repaint && !InteractPrompt.HasUi && PickUpTarget() != null) text = "E 줍기";
            if (text == null && !hasRescuePromptUi) text = NoticeText;
            if (text == null) return;
            if (promptStyle == null)
            {
                promptStyle = new GUIStyle(GUI.skin.box) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
                promptStyle.normal.textColor = Color.white;
            }
            var size = promptStyle.CalcSize(new GUIContent(text));
            float w = size.x + 24f, h = size.y + 12f;
            GUI.Box(new Rect((Screen.width - w) * 0.5f, Screen.height * 0.72f, w, h), text, promptStyle);
        }
    }
}
