using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // UI용 단계. 값은 뒤에만 추가한다 (UI가 비교에 쓴다)
    public enum ZipPhase { Idle, Waiting, Sliding, Arrived, Returning, Damaged, Failed }

    // 딱따구리 하나가 지금 보이는 단계 (UI 경고 표시용)
    // Active = 날아오는 중, Gnawing = 밧줄에 내려앉아 갉아먹는 중, Repelled = 흔들어 털어냄, Dodged = 흔들어 피함(새가 지나감) (값은 뒤에만 추가)
    public enum ZipHazardPhase { None, Warning, Active, Repelled, Hit, Gone, Gnawing, Dodged }

    // 2인 협동 줄 활강(짚라인). 두 기둥 사이 밧줄에 도르래(Trolley)와 가로 손잡이(Handle)가 매달려 있다.
    //   1) 손잡이 아래에서 E → 내 자리(빨강 왼쪽 / 파랑 오른쪽)를 잡고 매달림. 역할 구분 없음 (조타수 없음).
    //      혼자 기다리는 동안 E로 놓기. 두 번째 사람이 잡으면 바로 출발 (오프라인 혼자면 잡자마자 출발, 두 역할을 혼자 함)
    //   2) 이동: 속도는 자동 (Base Speed). 진행도 T(0~1)가 속도만큼 늘어난다. 끝에서 부드럽게 멈춘다
    //   3) 화난 딱따구리: 정해진 지점마다 예고(가지 흔들림·울음) → 밧줄로 돌진.
    //      파훼: 두 사람이 같은 방향(A 왼쪽 / D 오른쪽)을 길게 눌러 밧줄을 옆으로 크게 흔든다(진자). 서로 반대로 누르면 상쇄돼 제자리.
    //      새가 닿는 순간 새가 오는 반대쪽으로 크게 흔들려 있으면 피함(새가 지나감). 못 피하면 도르래에 앉아 갉아먹고,
    //      그동안 둘이 크게 흔들면 털어낼 수 있다. 다 갉아먹히면 밧줄이 끊어져 추락 → 시작점에서 다시
    //   4) 끝(T=1)에 닿으면 손을 놓고 공중제비로 뛰어내려 착지 → 빈 도르래는 출발점으로 돌아감
    // 권한 PC(오프라인은 내 PC)가 상태·T·속도·체력·딱따구리 결과를 정하고(IZipRopeState), 다른 PC는 받아서 그린다.
    // 내 캐릭터는 내 PC가 좌석에 붙이고(위치는 플레이어 동기화로 전달), 상대 캐릭터는 내 화면의 손잡이에 붙여 그린다.
    // 애니메이션 파라미터(없으면 건너뜀): Bool RopeHang / RopeSlide, Int RopeLean(-1 브레이크, +1 부스트), Float RopeSway(-1 왼쪽 ~ +1 오른쪽, 흔들기 방향),
    //   Trigger RopeSwat(쳐내기) / RopeHit(피격) / RopeFail(추락) / RopeDismount / RopeLand
    public class ZipRope : MonoBehaviour
    {
        [Tooltip("이동·방어·딱따구리 설정 (비우면 기본값)")]
        [SerializeField] ZipRopeConfig config;

        [Header("밧줄 경로")]
        [Tooltip("밧줄 시작 고정점 (시작 기둥 꼭대기)")]
        [SerializeField] Transform ropeStart;
        [Tooltip("밧줄 끝 고정점 (끝 기둥 꼭대기)")]
        [SerializeField] Transform ropeEnd;
        [Tooltip("밧줄 가운데가 처지는 깊이 (m)")]
        [SerializeField, Min(0f)] float sag = 2f;
        [Tooltip("도르래가 시작 기둥에서 떨어져 기다리는 거리 (m)")]
        [SerializeField, Min(0f)] float startInset = 1.2f;
        [Tooltip("도르래가 끝 기둥 앞에서 멈추는 거리 (m)")]
        [SerializeField, Min(0f)] float endInset = 2.5f;

        [Header("손잡이")]
        [SerializeField] Transform trolley;
        [SerializeField] Transform handle;
        [Tooltip("도르래 아래로 손잡이가 매달린 길이 (m)")]
        [SerializeField, Min(0.1f)] float hangLength = 1.2f;
        [Tooltip("손잡이 가운데에서 각 자리까지 옆 거리 (m). 빨강 왼쪽, 파랑 오른쪽")]
        [SerializeField, Min(0.1f)] float gripOffset = 0.45f;
        [Tooltip("빨강(C1) 매달림 손 위치: x = 발밑에서 막대까지 높이, y = 막대가 몸 앞으로 떨어진 거리 (m). 애니메이션 값")]
        [SerializeField] Vector2 redHand = new Vector2(1.177f, 0.385f);
        [Tooltip("파랑(C2) 매달림 손 위치: x = 높이, y = 앞 거리 (m)")]
        [SerializeField] Vector2 blueHand = new Vector2(1.157f, 0.346f);
        [Tooltip("잡을 수 있는 거리 (자리 아래에서 옆으로 m)")]
        [SerializeField, Min(0.3f)] float grabRange = 1.6f;

        [Header("출발 · 도착")]
        [Tooltip("모두 잡은 뒤 출발까지 (초)")]
        [SerializeField, Min(0f)] float launchDelay = 0.8f;
        [Tooltip("끝에 닿은 뒤 빈 도르래가 머무는 시간 (초)")]
        [SerializeField, Min(0f)] float arriveHold = 1.5f;
        [Tooltip("빈 도르래가 출발점으로 돌아가는 시간 (초)")]
        [SerializeField, Min(0.5f)] float returnSeconds = 5f;

        [Header("흔들림 (손잡이)")]
        [Tooltip("가속·감속 때 손잡이가 뒤/앞으로 젖혀지는 정도 (0~1)")]
        [SerializeField, Range(0f, 1.5f)] float swingByAccel = 0.45f;
        [SerializeField, Min(0.5f)] float swingSpring = 5f;
        [SerializeField, Min(0f)] float swingDamping = 1.2f;
        [SerializeField, Range(0f, 60f)] float maxSwing = 22f;
        [Tooltip("미끄러지는 중 좌우 흔들림 (도)")]
        [SerializeField, Range(0f, 15f)] float rollAmount = 3f;
        [Tooltip("딱따구리에 맞았을 때 손잡이가 크게 흔들리는 세기 (도/초)")]
        [SerializeField, Min(0f)] float hitWobble = 160f;

        [Header("밧줄 모양")]
        [SerializeField, Min(0.01f)] float ropeWidth = 0.07f;
        [SerializeField] Material ropeMaterial;
        [Tooltip("도르래에서 손잡이 양 끝까지 끈을 그린다 (손잡이 모델에 끈이 있으면 끈다)")]
        [SerializeField] bool drawHandleStrings = true;
        [Tooltip("끈 윗끝: 도르래 기준 (모델의 놋쇠 고리 아래끝)")]
        [SerializeField] Vector3 stringTop = new Vector3(0f, -0.776f, 0f);
        [Tooltip("끈 아랫끝: 손잡이 기준 (가운데 고리 윗끝)")]
        [SerializeField] Vector3 stringBottom = new Vector3(0f, 0.076f, 0f);
        [Tooltip("돌아가는 바퀴 (선택). 이동 거리만큼 X축으로 돈다")]
        [SerializeField] Transform wheel;
        [SerializeField, Min(0.05f)] float wheelRadius = 0.25f;

        [Header("카메라 연출 (매달린 내 화면만)")]
        [SerializeField] CinemachineCamera rideCam;
        [Tooltip("따라가는 장면: 도르래 기준 카메라 위치 (오른쪽, 위, 앞). 기본 = 도르래보다 조금 아래·뒤 — 밧줄을 따라 앞을 거의 수평으로 멀리 보는 시점")]
        [SerializeField] Vector3 chaseOffset = new Vector3(0f, -0.6f, -5f);
        [Tooltip("따라갈 때 바라보는 곳: 도르래 기준 (오른쪽, 위, 앞). 멀리 앞(20m)을 보면 거의 수평 시점, 가까이·아래를 보면 내려다보는 시점")]
        [SerializeField] Vector3 chaseLookAt = new Vector3(0f, -1.8f, 20f);
        [Tooltip("손잡이가 끝에 도착한 순간부터 카메라가 가는 자리: 도르래가 멈추는 곳 기준 (오른쪽, 위, 앞). 같은 방향을 본 채 위로 올라 착지할 땅과 뛰어내리는 두 사람을 내려다본다")]
        [SerializeField] Vector3 overlookOffset = new Vector3(0f, 4.5f, -4.5f);
        [Tooltip("내려다볼 곳: 착지점 기준 (오른쪽, 위, 앞)")]
        [SerializeField] Vector3 overlookLook = new Vector3(0f, 0f, 1.5f);
        [Tooltip("도착 장면으로 옮겨 가는 빠르기 (따라붙는 부드러움 배율)")]
        [SerializeField, Min(1f)] float overtakeBoost = 1.8f;
        [Tooltip("착지한 뒤 착지 장면을 보여 주는 시간 (초)")]
        [SerializeField, Min(0f)] float arriveHoldShot = 1.6f;
        [Tooltip("카메라가 따라붙는 부드러움 (클수록 바로 붙음)")]
        [SerializeField, Min(0.5f)] float camFollow = 3.5f;
        [Tooltip("가장 빠를 때 넓어지는 화각 (도)")]
        [SerializeField, Range(0f, 30f)] float fovBoost = 12f;
        [Tooltip("딱따구리에 맞았을 때만 짧게 흔들림 (m). 0 = 없음. 평소에는 흔들리지 않는다")]
        [SerializeField, Range(0f, 0.5f)] float hitShake = 0.12f;

        [Header("내리기 · 착지 (액션)")]
        [Tooltip("끝에 닿으면 손을 놓고 앞으로 뛰어내리는 거리 (m)")]
        [SerializeField, Min(0f)] float dismountForward = 2.2f;
        [Tooltip("뛰어내리는 시간 (초)")]
        [SerializeField, Min(0.1f)] float dismountTime = 0.5f;
        [Tooltip("뛰어내릴 때 위로 솟는 높이 (m)")]
        [SerializeField, Min(0f)] float dismountArc = 0.8f;
        [Tooltip("착지한 뒤 조작이 잠기는 시간 (초). 착지 애니가 끝까지 보이게")]
        [SerializeField, Min(0f)] float landLock = 0.7f;

        [Header("화난 딱따구리")]
        [Tooltip("딱따구리가 숨어 있다 튀어나오는 자리 (나뭇가지). 순서 = 설정의 충돌 지점 순서. 비우면 예상 충돌 지점 옆 위")]
        [SerializeField] Transform[] hazardPoints;
        [Tooltip("딱따구리 모델 (선택). 자식 WingL·WingR(퍼덕임), EyesNormal·EyesDizzy(격퇴 때 바뀜), WingTipL·WingTipR(바람 궤적). 비우면 임시 도형")]
        [SerializeField] GameObject woodpeckerPrefab;
        [Tooltip("날개 끝 바람 궤적 재질 (선택)")]
        [SerializeField] Material trailMaterial;
        [Tooltip("격퇴 깃털 이펙트 (선택, 비우면 임시 반짝임)")]
        [SerializeField] GameObject featherVfx;
        [Tooltip("피격 나무 파편 이펙트 (선택)")]
        [SerializeField] GameObject woodVfx;
        [Tooltip("갉아먹는 동안 0.3초마다 나는 작은 나무 부스러기 이펙트 (선택)")]
        [SerializeField] GameObject nibbleVfx;
        [Tooltip("딱따구리가 플레이어 머리를 쫄 때 0.3초마다 나는 이펙트 (선택, 비우면 이펙트 없음). 4초 뒤 자동 삭제 (2026-12-11 아트 VARCO 요청)")]
        [SerializeField] GameObject headPeckVfx;
        [Tooltip("딱따구리가 머리를 쫄 때 빠져 떨어지는 머리카락 — 레드(C1) / 블루(C2) 캐릭터용. 쫄 때마다(0.3초) 정수리에서 2~3가닥 (2026-12-11 KJ)")]
        [SerializeField] GameObject hairFallRed;
        [SerializeField] GameObject hairFallBlue;
        [Tooltip("예고 나뭇잎 이펙트 (선택)")]
        [SerializeField] GameObject leafVfx;
        [Tooltip("울음소리 / 쳐내기 타격음 / 피격음 (선택, 비우면 임시음)")]
        [SerializeField] AudioClip cryClip, repelClip, hitClip;

        [Header("상호작용 표시 (링+E)")]
        [Tooltip("표시 지점. 비우면 내 자리 손잡이 위치")]
        [SerializeField] Transform promptPoint;
        [SerializeField] string promptLabel = "손잡이 잡기";

        // =====================================================================
        // UI용
        // =====================================================================
        static readonly List<ZipRope> all = new List<ZipRope>();
        public static IReadOnlyList<ZipRope> All => all;
        // 상호작용 UI(ZipRopeUI)가 켜지면 true → 아래 OnGUI 임시 글자를 끈다
        public static bool HasUi { get; set; }

        public ZipPhase Phase
        {
            get
            {
                var s = S;
                if (s == null) return ZipPhase.Idle;
                switch (s.State)
                {
                    case ZipRideState.Moving: return ZipPhase.Sliding;
                    case ZipRideState.Damaged: return ZipPhase.Damaged;
                    case ZipRideState.Failed: return ZipPhase.Failed;
                    case ZipRideState.Arrived: return ZipPhase.Arrived;
                    case ZipRideState.Returning: return ZipPhase.Returning;
                    default: return HeldCount > 0 ? ZipPhase.Waiting : ZipPhase.Idle;
                }
            }
        }
        public bool IsHeld(PlayerRole role) => S != null && S.IsHeld(role);
        public Vector3 GripPoint(PlayerRole role) => handle != null ? handle.TransformPoint(GripLocal(role)) : transform.position;
        public bool LocalHanging { get { foreach (var p in PlayerController.All) if (p != null && p.IsLocal && OnMySeat(p)) return true; return false; } }
        public int HeldCount => (IsHeld(PlayerRole.A_Red) ? 1 : 0) + (IsHeld(PlayerRole.B_Blue) ? 1 : 0);
        public int NeededCount => GameServices.IsOnline ? 2 : 1;
        public float Progress { get; private set; }

        /// <summary>먼저 잡은 사람 (기록용). 조타수 역할은 없어졌다 — 속도는 자동, 두 사람 모두 흔들기</summary>
        public PlayerRole DriverRole => S != null ? S.Driver : PlayerRole.None;
        /// <summary>조타수 없음 → 항상 false (UI의 W/S 판이 안 나온다)</summary>
        public bool IsDriver(PlayerRole role) => false;
        /// <summary>두 사람 모두 흔들기 담당 → 탄 사람이면 true</summary>
        public bool IsDefender(PlayerRole role) => role != PlayerRole.None;
        /// <summary>내 캐릭터가 이번에 타고 있는지 (출발 뒤 ~ 내릴 때까지)</summary>
        public bool LocalRiding => S != null && riddenCount == S.RideCount && S.State != ZipRideState.Idle;
        public PlayerRole LocalRole { get { foreach (var p in PlayerController.All) if (p != null && p.IsLocal) return RoleOf(p); return PlayerRole.None; } }
        public int Health => S != null ? S.Health : Cfg.maxHealth;
        public int MaxHealth => Cfg.maxHealth;
        public float Speed => S != null ? S.Speed : 0f;
        public float Speed01 => Mathf.Clamp01(Speed / Mathf.Max(0.1f, Cfg.boostSpeed));
        public int Throttle => S != null ? S.Throttle : 0;
        /// <summary>쳐내기 쿨타임 남은 비율 (1 = 방금 씀, 0 = 다시 쓸 수 있음). 내 PC 기준</summary>
        public float RepelCooldown01 => Cfg.repelCooldown <= 0f ? 0f : Mathf.Clamp01(1f - (Time.time - localRepelAt) / Cfg.repelCooldown);
        public int HazardCount => Mathf.Min(ZipHazard.Max, Cfg.hazardImpactT != null ? Cfg.hazardImpactT.Length : 0);
        /// <summary>밧줄 좌우 흔들림 (화면 기준, -1 왼쪽 끝 ~ +1 오른쪽 끝, 출렁이면 조금 넘침)</summary>
        public float Swing01 => dispSwing;
        /// <summary>그 사람이 지금 누르는 좌우 방향 (-1 왼쪽, 0, +1 오른쪽). UI가 두 사람 방향을 보여 줄 때</summary>
        public int LeanOf(PlayerRole role) => S != null ? S.Lean(role) : 0;
        /// <summary>두 사람 입력을 합친 힘 (-1~+1). 같은 방향 = ±1, 반대 = 0, 한 사람만 = ±Solo Lean Power</summary>
        public float SwingDrive => S != null ? Drive(S) : 0f;
        /// <summary>피하거나 털어낼 만큼 흔들리는 값 (UI 게이지 눈금)</summary>
        public float DodgeThreshold => Cfg.dodgeThreshold;
        /// <summary>파트너를 노릴 때 피할 방향을 숨길지 (노림당한 사람 화면에만 방향)</summary>
        public bool OnlyTargetSeesDirection => Cfg.targetPlayers && Cfg.onlyTargetSeesDirection;
        /// <summary>딱따구리 i를 피하려면 흔들 방향: -1 왼쪽, +1 오른쪽, 0 아무 쪽 (새가 오는 반대쪽). 모든 PC 같은 값</summary>
        public int DodgeSide(int i)
        {
            if (i < 0 || i >= HazardCount) return 0;
            if (HazardTarget(i) != PlayerRole.None) return ShakeSide(i); // 플레이어 노리기: 미리 피하기 없음 → 털어낼 방향을 미리 알려 줌
            var right = Vector3.Cross(Vector3.up, FlatForward);
            // 플레이어를 노리면 그 사람 자리 기준 (새가 그 사람 쪽에서 오면 반대로 비켜야 함)
            float d = Vector3.Dot(HazardHome(i) - (TrolleyAt(Cfg.hazardImpactT[i]) + RoleSide(HazardTarget(i))), right);
            if (Mathf.Abs(d) <= Cfg.dodgeAnySideWithin) return 0;
            return d > 0f ? -1 : 1;
        }
        /// <summary>딱따구리 i가 노리는 사람 (Config.targetPlayers 꺼져 있으면 None = 도르래). 탈 때마다 빨강·파랑 번갈아, 모든 PC 같은 값. 오프라인 혼자면 탄 사람</summary>
        public PlayerRole HazardTarget(int i)
        {
            if (!Cfg.targetPlayers || i < 0) return PlayerRole.None;
            if (NeededCount == 1)
            {
                var s = S;
                if (s != null && s.IsHeld(PlayerRole.B_Blue) && !s.IsHeld(PlayerRole.A_Red)) return PlayerRole.B_Blue;
                return PlayerRole.A_Red;
            }
            int ride = S != null ? Mathf.Max(0, S.RideCount) : 0;
            return ((i + ride) & 1) == 0 ? PlayerRole.A_Red : PlayerRole.B_Blue;
        }
        /// <summary>플레이어 노리기: 머리에 붙은 딱따구리 i를 털어낼 흔들기 방향. 빨강(왼쪽)이 붙잡히면 +1(오른쪽, D), 파랑(오른쪽)이면 -1(왼쪽, A). 도르래 모드면 0(아무 쪽)</summary>
        public int ShakeSide(int i)
        {
            var t = HazardTarget(i);
            return t == PlayerRole.A_Red ? 1 : t == PlayerRole.B_Blue ? -1 : 0;
        }
        /// <summary>붙은 뒤 털어내기까지 주어진 시간 (초). 플레이어 노리기 = Peck Countdown(5), 도르래 = Gnaw Time</summary>
        public float LatchSeconds => Cfg.targetPlayers ? Cfg.peckCountdown : Cfg.gnawTime;
        /// <summary>그 사람이 이 방향(x: -왼쪽 A / +오른쪽 D)을 누를 수 있는지. 2인이면 빨강 = A만, 파랑 = D만 (Config.oneSidePerPlayer). 혼자면 둘 다</summary>
        public bool AllowedKey(PlayerRole role, float x)
        {
            if (!Cfg.oneSidePerPlayer || NeededCount == 1 || x == 0f) return true;
            if (role == PlayerRole.A_Red) return x < 0f;
            if (role == PlayerRole.B_Blue) return x > 0f;
            return true;
        }
        /// <summary>딱따구리가 노리는 중(예고~붙어 있는 동안)이라 A/D 입력이 막힌 사람인지 (모든 PC 같은 판정)</summary>
        public bool IsPecked(PlayerRole role) => S != null && IsPecked(S, role, Now);
        bool IsPecked(IZipRopeState s, PlayerRole role, double now)
        {
            if (!Cfg.targetPlayers || !Cfg.lockPeckedPlayerInput || NeededCount == 1 || role == PlayerRole.None) return false;
            if (s.State != ZipRideState.Moving && s.State != ZipRideState.Damaged) return false;
            for (int i = 0; i < HazardCount; i++)
            {
                // 노려진 순간(예고)부터 털어내거나 추락할 때까지 막는다 — 날아오는 동안 미리 누르는 것도 못 하게
                if (s.HazardStatus(i) == ZipHazard.Started && HazardTarget(i) == role) return true;
            }
            return false;
        }
        /// <summary>못 피한 딱따구리 i가 붙어 있는 자리 (플레이어 노리기면 그 사람 머리 위, 아니면 도르래 위) — 연출용</summary>
        public Vector3 PerchPositionOf(int i) => i >= 0 && i < HazardCount ? PerchPoint(i) : PerchPoint();
        /// <summary>털어내기 진행 (0~1). 앉은 새를 크게 흔든 시간 / 필요 시간. 권한 PC만 정확, 다른 PC는 화면 흔들림으로 추정</summary>
        public float GetShakeOff01(int i) => i >= 0 && i < shakeAcc.Length ? Mathf.Clamp01(shakeAcc[i] / Mathf.Max(0.05f, Cfg.shakeOffTime)) : 0f;
        /// <summary>딱따구리 i가 밧줄을 갉아먹은 정도 (0~1). 1이 되면 끊어진다. 갉아먹는 중이 아니면 0</summary>
        public float GetGnaw01(int i) => i >= 0 && i < birds.Length && birds[i] != null && birds[i].phase == ZipHazardPhase.Gnawing ? birds[i].gnaw01 : 0f;
        /// <summary>딱따구리 i의 지금 상태. position = 위치(예고 중엔 숨은 자리). timeToImpact = Warning·Active: 내려앉기까지 남은 초, Gnawing: 밧줄이 끊어지기까지 남은 초</summary>
        public ZipHazardPhase GetHazard(int i, out Vector3 position, out float timeToImpact)
        {
            position = Vector3.zero;
            timeToImpact = 0f;
            if (i < 0 || i >= HazardCount || i >= birds.Length || birds[i] == null) return ZipHazardPhase.None;
            var b = birds[i];
            position = b.pos;
            timeToImpact = b.timeToImpact;
            return b.phase;
        }
        /// <summary>털어냄(앉은 새를 흔들어 떨어뜨림) / 피격(딱따구리 번호) / 피함(흔들어서 돌진을 피함) / 추락 — 모든 PC에서 상태가 바뀐 걸 본 순간</summary>
        public event Action<int> Repelled, Hit, Dodged;
        public event Action Failed;
        /// <summary>줄 활강 단계가 바뀔 때마다 (모든 PC, 연출용)</summary>
        public event Action<ZipRideState> RideStateChanged;
        /// <summary>내 캐릭터가 도착해 뛰어내린 뒤 땅에 닿은 순간 (이 PC의 내 캐릭터만, 연출용). 상대 캐릭터 착지는 Arrived + DismountTime으로 맞춘다</summary>
        public event Action<PlayerRole> Dismounted;
        /// <summary>밧줄 시작·끝 고정점 (월드)</summary>
        public Vector3 StartPoint => A;
        public Vector3 EndPoint => B;
        /// <summary>지금 손잡이 위치 (월드)</summary>
        public Vector3 HandlePosition => handle != null ? handle.position : transform.position;
        /// <summary>도착 후 뛰어내려 착지까지 걸리는 시간 (초)</summary>
        public float DismountTime => dismountTime;
        /// <summary>딱따구리 i의 지금 위치 (보이면 현재, 아니면 날아간 출발점) — 연출용</summary>
        public Vector3 HazardPosition(int i) => i >= 0 && i < birds.Length && birds[i] != null ? (birds[i].root != null && birds[i].root.gameObject.activeSelf ? birds[i].root.position : birds[i].flyFrom) : HandlePosition;
        /// <summary>딱따구리가 내려앉아 갉는 자리 (도르래 위) — 연출용</summary>
        public Vector3 PerchPosition { get { for (int i = 0; i < HazardCount; i++) if (i < birds.Length && birds[i] != null && birds[i].phase == ZipHazardPhase.Gnawing) return PerchPoint(i); return PerchPoint(); } }
        /// <summary>지금 단계</summary>
        public ZipRideState CurrentRideState => S != null ? S.State : ZipRideState.Idle;

        // =====================================================================
        // 상태
        // =====================================================================
        static ZipRopeConfig defaultConfig;
        ZipRopeConfig Cfg
        {
            get
            {
                if (config != null) return config;
                if (defaultConfig == null) defaultConfig = ScriptableObject.CreateInstance<ZipRopeConfig>();
                return defaultConfig;
            }
        }

        IZipRopeState net;
        bool netResolved;
        readonly LocalZipRopeState local = new LocalZipRopeState();
        IZipRopeState S
        {
            get
            {
                if (!GameServices.IsOnline) return local;
                if (!netResolved) { netResolved = true; net = GetComponent<IZipRopeState>(); }
                return net != null && net.Ready ? net : null;
            }
        }

        Transform seatRed, seatBlue;
        LineRenderer rope, strings;
        const int RopePoints = 48, Table = 96;
        readonly float[] arc = new float[Table + 1];
        Vector3 arcA, arcB;
        float arcSag = -1f, totalLength;
        float lastDistance;
        float pitch, pitchVel, roll;
        float baseFov = 60f;
        bool camActive, overlookLatched;
        int riddenCount = -1;
        float dispT, dispSpeed, prevDispSpeed, accelSmoothed;
        float invulnerableUntil = float.NegativeInfinity;
        float localRepelAt = float.NegativeInfinity;
        float hitStopUntil = float.NegativeInfinity;
        float shakeUntil = float.NegativeInfinity;
        int lastThrottleSent;
        // 좌우 흔들기: 권한 PC가 진자로 계산(swingSim) → 공유. 화면은 dispSwing (다른 PC는 받은 값 쪽으로 부드럽게)
        float swingSim, swingVel, dispSwing;
        Vector3 trolleyCenter; // 흔들리기 전 밧줄 위 도르래 자리 (딱따구리가 노리는 곳)
        readonly int[] leanSent = new int[3];
        readonly bool[] arrivalChecked = new bool[ZipHazard.Max];
        readonly float[] shakeAcc = new float[ZipHazard.Max];
        int authRide = -1;
        int seenSwat = -1, seenHealth = -1, seenRideForFx = -1;
        ZipRideState seenState = ZipRideState.Idle;

        readonly Dictionary<PlayerController, Action> handlers = new Dictionary<PlayerController, Action>();
        readonly List<PlayerController> stale = new List<PlayerController>();
        readonly Dictionary<PlayerController, float> grabbedAt = new Dictionary<PlayerController, float>();
        readonly Dictionary<PlayerController, Animator> animators = new Dictionary<PlayerController, Animator>();
        readonly Dictionary<PlayerController, int> animState = new Dictionary<PlayerController, int>();
        readonly Dictionary<PlayerController, int> leanState = new Dictionary<PlayerController, int>();
        readonly Dictionary<PlayerController, float> failRespawnAt = new Dictionary<PlayerController, float>();
        readonly Dictionary<PlayerController, float> failStartAt = new Dictionary<PlayerController, float>();
        readonly Dictionary<PlayerController, float> failStartY = new Dictionary<PlayerController, float>();
        readonly float[] missingSince = { -1f, -1f };
        GUIStyle style;

        static readonly int RopeHangHash = Animator.StringToHash("RopeHang");
        static readonly int RopeSlideHash = Animator.StringToHash("RopeSlide");
        static readonly int RopeLeanHash = Animator.StringToHash("RopeLean");
        static readonly int RopeSwayHash = Animator.StringToHash("RopeSway");
        static readonly int RopeSwatHash = Animator.StringToHash("RopeSwat");
        static readonly int RopeHitHash = Animator.StringToHash("RopeHit");
        static readonly int RopeFailHash = Animator.StringToHash("RopeFail");
        static readonly int RopeDismountHash = Animator.StringToHash("RopeDismount");
        static readonly int RopeLandHash = Animator.StringToHash("RopeLand");

        // 뛰어내리는 중인 내 캐릭터 (좌석 대신 이 운반체에 붙여 포물선으로 옮긴다)
        sealed class Dismount { public Transform carrier; public Vector3 from, to; public Quaternion rot; public float startAt; public PlayerRole role; }
        readonly Dictionary<PlayerController, Dismount> dismounts = new Dictionary<PlayerController, Dismount>();
        readonly Dictionary<PlayerController, float> landLockUntil = new Dictionary<PlayerController, float>();
        readonly Dictionary<PlayerController, int> dismountFired = new Dictionary<PlayerController, int>();
        readonly Dictionary<PlayerController, int> landFired = new Dictionary<PlayerController, int>();
        readonly Dictionary<PlayerController, int> failFired = new Dictionary<PlayerController, int>();
        readonly bool[] rodeRole = new bool[3]; // 이번 출발에 탄 역할 (상대 화면 애니용)
        int rodeCount = -1;

        // 딱따구리 (각 PC가 상태를 보고 그린다)
        sealed class Bird
        {
            public Transform root, wingL, wingR, eyesNormal, eyesDizzy;
            public TrailRenderer trailL, trailR;
            public byte seenStatus;
            public int seenRide = -1;
            public float flyAwayAt = -1f;
            public Vector3 flyFrom, flyDir;
            public Vector3 pos;
            public float timeToImpact, gnaw01, nextChipAt;
            public Transform head;
            public ZipHazardPhase phase;
            public bool warnedFx, emergedFx;
        }
        readonly Bird[] birds = new Bird[ZipHazard.Max];
        readonly Quaternion[] pointRest = new Quaternion[ZipHazard.Max];
        readonly bool[] pointRestSaved = new bool[ZipHazard.Max];

        static double Now => SwitchStates.Now;

        // =====================================================================
        // 초기화
        // =====================================================================
        void Awake()
        {
            if (trolley == null) trolley = transform.Find("Trolley");
            if (handle == null && trolley != null) handle = trolley.Find("Handle");
            if (wheel == null && trolley != null) wheel = trolley.Find("Wheel");
            if (handle != null)
            {
                seatRed = MakeSeat("SeatRed", PlayerRole.A_Red);
                seatBlue = MakeSeat("SeatBlue", PlayerRole.B_Blue);
            }
            rope = MakeLine("RopeLine", RopePoints);
            if (drawHandleStrings) strings = MakeLine("HandleStrings", 2);
            if (rideCam != null)
            {
                baseFov = rideCam.Lens.FieldOfView;
                rideCam.Priority = 50;
                rideCam.enabled = false;
            }
            local.ResetRide(Cfg.maxHealth);
        }

        Transform MakeSeat(string name, PlayerRole role)
        {
            var t = new GameObject(name).transform;
            t.SetParent(handle, false);
            var hand = role == PlayerRole.B_Blue ? blueHand : redHand;
            t.localPosition = GripLocal(role) + new Vector3(0f, -hand.x, -hand.y);
            return t;
        }

        LineRenderer MakeLine(string name, int count)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = count;
            lr.widthMultiplier = ropeWidth;
            lr.numCapVertices = 2;
            lr.numCornerVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            if (ropeMaterial != null) lr.sharedMaterial = ropeMaterial;
            return lr;
        }

        float handHeight => (redHand.x + blueHand.x) * 0.5f;

        Vector3 GripLocal(PlayerRole role) => new Vector3(role == PlayerRole.B_Blue ? gripOffset : -gripOffset, 0f, 0f);

        void OnEnable()
        {
            all.Add(this);
            UnityEngine.Rendering.RenderPipelineManager.beginContextRendering += OnBeginRendering;
        }

        void OnDisable()
        {
            all.Remove(this);
            UnityEngine.Rendering.RenderPipelineManager.beginContextRendering -= OnBeginRendering;
            foreach (var kv in handlers) if (kv.Key != null) { kv.Key.Interacted -= kv.Value; kv.Key.SeatInteracted -= kv.Value; }
            handlers.Clear();
            foreach (var p in PlayerController.All) if (p != null && OnMySeat(p)) p.SetSeat(null);
            foreach (var kv in dismounts)
            {
                if (kv.Key != null && kv.Key.Seat == kv.Value.carrier) { kv.Key.SetSeat(null); kv.Key.Teleport(kv.Value.to, kv.Value.rot); }
                if (kv.Value.carrier != null) Destroy(kv.Value.carrier.gameObject);
            }
            dismounts.Clear();
            foreach (var kv in landLockUntil) if (kv.Key != null) kv.Key.InputLocked = false;
            landLockUntil.Clear();
            if (rideCam != null) rideCam.enabled = false;
            camActive = false;
        }

        // =====================================================================
        // 경로
        // =====================================================================
        Vector3 A => ropeStart != null ? ropeStart.position : transform.position;
        Vector3 B => ropeEnd != null ? ropeEnd.position : transform.position + transform.forward * 20f;

        Vector3 RopePoint(float u) => Vector3.Lerp(A, B, u) + Vector3.down * (sag * 4f * u * (1f - u));

        Vector3 FlatForward
        {
            get
            {
                var d = B - A;
                d.y = 0f;
                return d.sqrMagnitude > 1e-4f ? d.normalized : transform.forward;
            }
        }

        void BuildArc()
        {
            var a = A; var b = B;
            if (a == arcA && b == arcB && Mathf.Approximately(arcSag, sag)) return;
            arcA = a; arcB = b; arcSag = sag;
            arc[0] = 0f;
            var prev = RopePoint(0f);
            for (int i = 1; i <= Table; i++)
            {
                var p = RopePoint(i / (float)Table);
                arc[i] = arc[i - 1] + Vector3.Distance(prev, p);
                prev = p;
            }
            totalLength = arc[Table];
        }

        float UAtDistance(float d)
        {
            if (d <= 0f) return 0f;
            if (d >= totalLength) return 1f;
            int lo = 0, hi = Table;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (arc[mid] < d) lo = mid; else hi = mid;
            }
            float seg = arc[hi] - arc[lo];
            float f = seg > 1e-5f ? (d - arc[lo]) / seg : 0f;
            return (lo + f) / Table;
        }

        float DStart => Mathf.Min(startInset, totalLength * 0.4f);
        float DEnd => Mathf.Max(DStart, totalLength - endInset);
        float Span => Mathf.Max(0.5f, DEnd - DStart);

        /// <summary>진행도 t(0~1)에서 도르래 위치</summary>
        Vector3 TrolleyAt(float t) => RopePoint(UAtDistance(Mathf.Lerp(DStart, DEnd, Mathf.Clamp01(t))));

        // =====================================================================
        // 매 프레임
        // =====================================================================
        void Update()
        {
            if (trolley == null || handle == null) return;
            BuildArc();
            var s = S;
            double now = Now;
            if (s != null && s.HasAuthority) UpdateAuthority(s, now, Time.deltaTime);
            UpdateDisplayT(s, now);

            PoseTrolley(s);
            DrawRope();

            if (s == null) return;
            ObserveEvents(s);
            SubscribeLocals();
            UpdateLocalPlayers(s, now);
            UpdateDismounts();
            UpdatePrompt();
            UpdateAnimators(s, now);
            UpdateBirds(s, now);
        }

        // 화면에 그릴 진행도: 권한 PC는 그대로, 다른 PC는 받은 속도로 앞으로 가며 받은 T 쪽으로 당겨 맞춘다
        void UpdateDisplayT(IZipRopeState s, double now)
        {
            float dt = Time.deltaTime;
            prevDispSpeed = dispSpeed;
            if (s == null) { dispT = 0f; dispSpeed = 0f; Progress = 0f; return; }
            switch (s.State)
            {
                case ZipRideState.Idle:
                    dispT = 0f; dispSpeed = 0f;
                    break;
                case ZipRideState.Returning:
                {
                    float r = Mathf.Clamp01((float)(now - s.StateStart) / returnSeconds);
                    dispT = s.T * (1f - r * r * (3f - 2f * r));
                    dispSpeed = 0f;
                    break;
                }
                default:
                    if (s.HasAuthority) { dispT = s.T; dispSpeed = s.Speed; }
                    else
                    {
                        dispSpeed = s.Speed;
                        dispT += dispSpeed / Span * dt;
                        float err = s.T - dispT;
                        if (Mathf.Abs(err) > 0.05f) dispT = s.T;
                        else dispT += err * (1f - Mathf.Exp(-6f * dt));
                        dispT = Mathf.Clamp01(dispT);
                    }
                    break;
            }
            Progress = dispT;
        }

        void PoseTrolley(IZipRopeState s)
        {
            float dist = Mathf.Lerp(DStart, DEnd, Progress);
            float u = UAtDistance(dist);
            var pos = RopePoint(u);
            var tangent = RopePoint(Mathf.Min(1f, u + 0.01f)) - RopePoint(Mathf.Max(0f, u - 0.01f));
            var fwd = FlatForward;
            // 좌우 흔들기: 권한 PC는 계산한 값, 다른 PC는 받은 값 쪽으로 부드럽게. 밧줄째 옆으로 밀린다
            float target01 = s != null ? s.Swing : 0f;
            if (s != null && s.HasAuthority) dispSwing = target01;
            else dispSwing = Mathf.Lerp(dispSwing, target01, 1f - Mathf.Exp(-12f * Time.deltaTime));
            trolleyCenter = pos;
            pos += Vector3.Cross(Vector3.up, fwd) * (Cfg.swingSideOffset * dispSwing);
            trolley.SetPositionAndRotation(pos,Quaternion.LookRotation(tangent.sqrMagnitude > 1e-6f ? tangent : fwd, Vector3.up));
            if (wheel != null) wheel.Rotate(Vector3.right, (dist - lastDistance) / wheelRadius * Mathf.Rad2Deg, Space.Self);
            lastDistance = dist;

            // 진자 흔들림: 가속하면 뒤로, 감속하면 앞으로 젖혀진다 (각 PC 화면만 따로 계산)
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            float rawAccel = (dispSpeed - prevDispSpeed) / dt;
            accelSmoothed = Mathf.Lerp(accelSmoothed, rawAccel, 1f - Mathf.Exp(-8f * dt));
            float target = Mathf.Clamp(Mathf.Atan2(accelSmoothed, 9.81f) * Mathf.Rad2Deg * swingByAccel, -maxSwing, maxSwing);
            var state = s != null ? s.State : ZipRideState.Idle;
            if (state == ZipRideState.Failed) target = Mathf.Sin(Time.time * 9f) * maxSwing; // 추락: 크게 요동
            pitchVel += ((target - pitch) * swingSpring * swingSpring - pitchVel * 2f * swingDamping) * dt;
            pitch += pitchVel * dt;
            pitch = Mathf.Clamp(pitch, -maxSwing * 1.6f, maxSwing * 1.6f);

            float speed01 = Speed01;
            bool idle = state == ZipRideState.Idle;
            bool damaged = state == ZipRideState.Damaged || state == ZipRideState.Failed;
            float targetRoll = Mathf.Sin(Time.time * 2.3f) * rollAmount * speed01 + (idle ? Mathf.Sin(Time.time * 1.1f) * 1.2f : 0f)
                + (damaged ? Mathf.Sin(Time.time * 17f) * 8f : 0f);
            roll = Mathf.Lerp(roll, targetRoll, 1f - Mathf.Exp(-10f * dt));
            float idlePitch = idle ? Mathf.Sin(Time.time * 0.9f) * 1.5f : 0f;

            var rot = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(pitch + idlePitch, 0f, roll + dispSwing * Cfg.swingMaxAngle);
            var handlePos = pos + rot * (Vector3.down * hangLength);
            // 밧줄(손잡이를 매단 부분)이 끊어짐: 손잡이가 두 사람과 함께 떨어진다. 돌아올 때(Returning) 다시 붙는다
            bool snapped = state == ZipRideState.Failed;
            if (snapped)
            {
                float ft = Mathf.Min(3f, (float)(Now - s.StateStart));
                handlePos += Vector3.down * (0.5f * 9.81f * ft * ft);
            }
            if (strings != null) strings.enabled = !snapped;
            handle.SetPositionAndRotation(handlePos, rot);
        }

        void DrawRope()
        {
            if (rope != null)
            {
                rope.widthMultiplier = ropeWidth;
                // 도르래가 있는 곳은 무게로 조금 더 처진다
                float ut = UAtDistance(Mathf.Lerp(DStart, DEnd, Progress));
                // 옆으로 흔들림: 양 끝 기둥은 고정, 도르래 자리가 가장 많이 밀린다 (꺾인 선)
                var side = Vector3.Cross(Vector3.up, FlatForward) * (Cfg.swingSideOffset * dispSwing);
                for (int i = 0; i < RopePoints; i++)
                {
                    float u = i / (float)(RopePoints - 1);
                    float k = 1f - Mathf.Clamp01(Mathf.Abs(u - ut) * 6f);
                    float w = u <= ut ? (ut > 1e-4f ? u / ut : 0f) : (ut < 1f - 1e-4f ? (1f - u) / (1f - ut) : 0f);
                    rope.SetPosition(i, RopePoint(u) + Vector3.down * (0.08f * k * k) + side * w);
                }
            }
            if (strings != null)
            {
                strings.widthMultiplier = ropeWidth * 0.6f;
                strings.SetPosition(0, trolley.TransformPoint(stringTop));   // 도르래 아래 놋쇠 고리
                strings.SetPosition(1, handle.TransformPoint(stringBottom)); // 손잡이 가운데 고리
            }
        }

        // =====================================================================
        // 권한 PC: 출발·이동·딱따구리 판정·피격·추락·도착·초기화
        // =====================================================================
        // 두 사람 입력을 합친 흔들기 힘. 같은 방향 = ±1, 반대 = 0(상쇄), 한 사람만 = ±Solo Lean Power. 오프라인 혼자면 내 입력 그대로
        float Drive(IZipRopeState s)
        {
            bool moving = s.State == ZipRideState.Moving || s.State == ZipRideState.Damaged;
            if (!moving) return 0f;
            int r = s.Lean(PlayerRole.A_Red), b = s.Lean(PlayerRole.B_Blue);
            if (NeededCount == 1) return r != 0 ? r : b;
            // 딱따구리에 붙잡힌 사람은 입력이 막힌다 → 파트너 혼자 흔든다
            double now = Now;
            if (IsPecked(s, PlayerRole.A_Red, now)) r = 0;
            if (IsPecked(s, PlayerRole.B_Blue, now)) b = 0;
            // 한쪽 키만: 빨강은 A(왼쪽)만, 파랑은 D(오른쪽)만 (권한 PC에서도 한 번 더 거른다)
            if (Cfg.oneSidePerPlayer) { r = Mathf.Min(r, 0); b = Mathf.Max(b, 0); }
            if (r != 0 && b != 0) return r == b ? r : 0f;
            return (r + b) * Cfg.soloLeanPower;
        }

        // 진자: 힘 쪽으로 끌려가며 출렁인다. 길게 눌러야 크게 흔들린다
        void UpdateSwingAuthority(IZipRopeState s, float dt)
        {
            var c = Cfg;
            float w = 2f * Mathf.PI / Mathf.Max(0.3f, c.swingPeriod);
            float drive = s.State == ZipRideState.Moving || s.State == ZipRideState.Damaged ? Drive(s) : 0f;
            if (s.State == ZipRideState.Idle || s.State == ZipRideState.Returning) { swingSim = Mathf.MoveTowards(swingSim, 0f, dt); swingVel = 0f; }
            else
            {
                swingVel += (w * w * (drive - swingSim) - 2f * c.swingDamping * w * swingVel) * dt;
                swingSim = Mathf.Clamp(swingSim + swingVel * dt, -1.25f, 1.25f);
            }
            s.SetSwing(swingSim);
        }

        void UpdateAuthority(IZipRopeState s, double now, float dt)
        {
            var c = Cfg;
            if (authRide != s.RideCount)
            {
                authRide = s.RideCount;
                for (int i = 0; i < ZipHazard.Max; i++) { arrivalChecked[i] = false; shakeAcc[i] = 0f; }
            }
            UpdateSwingAuthority(s, dt);
            switch (s.State)
            {
                case ZipRideState.Idle:
                    if (HeldCount >= NeededCount) s.StartRide(now + launchDelay, c.maxHealth);
                    CheckMissingHolders(s);
                    break;

                case ZipRideState.Moving:
                case ZipRideState.Damaged:
                {
                    if (now < s.StateStart) { s.SetMotion(0f, 0f); break; } // 출발 카운트다운
                    if (s.State == ZipRideState.Damaged && now >= s.StateStart + c.damagedTime) s.SetRide(ZipRideState.Moving, now);

                    // 속도는 자동 (W/S 조작 없음)
                    float target = s.State == ZipRideState.Damaged ? c.damagedSpeed : c.baseSpeed;
                    float remaining = (1f - s.T) * Span;
                    target = Mathf.Min(target, Mathf.Sqrt(2f * c.arriveDecel * remaining) + 0.6f); // 끝에서 부드럽게 멈춤
                    float speed = Mathf.MoveTowards(s.Speed, target, c.accelRate * dt);
                    float t = s.T + speed / Span * dt;
                    // 도착이 먼저: 같은 프레임에 끝에 닿았으면 딱따구리 판정보다 도착을 우선한다 (도착했는데 추락 X)
                    if (t >= 1f)
                    {
                        s.SetMotion(1f, 0f);
                        s.SetRide(ZipRideState.Arrived, now);
                        for (int i = 0; i < HazardCount; i++)
                            if (s.HazardStatus(i) == ZipHazard.Started || s.HazardStatus(i) == ZipHazard.None) s.SetHazard(i, ZipHazard.Missed, now);
                        break;
                    }
                    UpdateHazardsAuthority(s, now, t, speed, dt);
                    if (s.State == ZipRideState.Failed) break; // 방금 추락
                    s.SetMotion(t, speed);
                    break;
                }

                case ZipRideState.Failed:
                    s.SetMotion(s.T, 0f);
                    if (now >= s.StateStart + c.failRespawnDelay + 0.5f) s.SetRide(ZipRideState.Returning, now);
                    break;

                case ZipRideState.Arrived:
                    if (now >= s.StateStart + dismountTime + arriveHold) s.SetRide(ZipRideState.Returning, now);
                    break;

                case ZipRideState.Returning:
                    if (now >= s.StateStart + returnSeconds) s.ResetRide(c.maxHealth);
                    break;
            }
        }

        void UpdateHazardsAuthority(IZipRopeState s, double now, float t, float speed, float dt)
        {
            var c = Cfg;
            // 플레이어 노리기: 한 번에 한 마리만. 앞 새가 끝나고(털어냄·추락) Hazard Gap 초 뒤에 다음 새가 나온다
            // (동시에 둘 다 붙잡히면 둘 다 입력이 막혀 아무도 못 흔든다)
            bool oneAtATime = c.targetPlayers;
            bool busy = false;
            if (oneAtATime)
                for (int j = 0; j < HazardCount; j++)
                {
                    byte sj = s.HazardStatus(j);
                    if (sj == ZipHazard.Started) busy = true;
                    else if (sj != ZipHazard.None && sj != ZipHazard.Missed && now - s.HazardStart(j) < c.hazardGap) busy = true;
                }
            bool waitingEarlier = false;
            for (int i = 0; i < HazardCount; i++)
            {
                byte st = s.HazardStatus(i);
                float lead = c.warnTime + DashFor(i);
                if (st == ZipHazard.None)
                {
                    if (oneAtATime && busy) continue; // 앞 새 처리 중 → 기다렸다가 나온다
                    if (oneAtATime && waitingEarlier) continue; // 순서대로: 앞 번호 새가 아직 안 나왔으면 뒤 번호는 기다린다
                    waitingEarlier = oneAtATime;
                    // 지금 속도로 충돌 지점까지 남은 시간이 예고+돌진 시간 이하이면 등장 시작
                    float impactT = c.hazardImpactT[i];
                    if (impactT <= t)
                    {
                        // 플레이어 노리기: 늦어진 새는 지금 바로 나온다. 단 붙은 뒤 털어낼 시간(2초)도 없으면 건너뜀
                        float left = (1f - t) * Span / Mathf.Max(speed, c.baseSpeed * 0.5f);
                        if (oneAtATime && left > lead + 2f) { s.SetHazard(i, ZipHazard.Started, now); busy = true; }
                        else s.SetHazard(i, ZipHazard.Missed, now);
                        continue;
                    }
                    float eta = (impactT - t) * Span / Mathf.Max(speed, c.baseSpeed * 0.5f);
                    if (eta <= lead)
                    {
                        // 플레이어 노리기: 도착 직전이라 붙어도 털어낼 시간이 없으면(2초 미만) 안 나온다
                        float remain = (1f - t) * Span / Mathf.Max(speed, c.baseSpeed * 0.5f);
                        if (oneAtATime && remain < lead + 2f) { s.SetHazard(i, ZipHazard.Missed, now); continue; }
                        s.SetHazard(i, ZipHazard.Started, now); busy = true;
                    }
                    continue;
                }
                if (st != ZipHazard.Started) continue;
                float pt = (float)(now - s.HazardStart(i));
                if (pt < lead) continue; // 예고·날아오는 중
                // 밧줄에 닿는 순간: 새가 오는 반대쪽으로 크게 흔들려 있으면 피한다 (새는 그대로 지나감)
                if (!arrivalChecked[i])
                {
                    arrivalChecked[i] = true;
                    int side = DodgeSide(i);
                    bool dodged = HazardTarget(i) != PlayerRole.None ? false // 플레이어 노리기: 항상 붙는다 (카운트 안에 털어내기)
                        : side == 0 ? Mathf.Abs(swingSim) >= c.dodgeThreshold : swingSim * side >= c.dodgeThreshold;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    Debug.Log($"[ZipRope] 딱따구리 {i} 도착: 흔들림 {swingSim:0.00}, 피할 방향 {side} → {(dodged ? "피함" : "앉음")}");
#endif
                    if (dodged) { s.SetHazard(i, ZipHazard.Dodged, now); continue; }
                }
                // 앉아서 갉아먹는 중: 크게 흔든 시간이 쌓이면 털어낸다
                int need = ShakeSide(i); // 플레이어 노리기: 정해진 방향으로만 털어냄
                if (need == 0 ? Mathf.Abs(swingSim) >= c.shakeOffThreshold : swingSim * need >= c.shakeOffThreshold) shakeAcc[i] += dt;
                else shakeAcc[i] = Mathf.Max(0f, shakeAcc[i] - dt * 0.5f);
                if (shakeAcc[i] >= c.shakeOffTime) { s.SetHazard(i, ZipHazard.Repelled, now); continue; }
                if (pt < lead + LatchSeconds) continue; // 아직 갉아먹는(쪼는) 중
                // 끝까지 갉아먹음 → 밧줄 끊어짐 (Max Health가 남아 있으면 경직만)
                // 예외: 이미 도착 지형 위(끝까지 Safe Arrive Distance 안)면 끊어지지 않고 새가 날아간다
                if ((1f - t) * Span <= c.safeArriveDistance) { s.SetHazard(i, ZipHazard.Missed, now); continue; }
                if (Time.time < invulnerableUntil) { s.SetHazard(i, ZipHazard.Missed, now); continue; }
                s.SetHazard(i, ZipHazard.Hit, now);
                invulnerableUntil = Time.time + c.invulnerableTime;
                int hp = s.Health - 1;
                s.SetHealth(hp);
                if (hp <= 0)
                {
                    s.SetRide(ZipRideState.Failed, now);
                    for (int j = 0; j < HazardCount; j++)
                        if (s.HazardStatus(j) == ZipHazard.Started || s.HazardStatus(j) == ZipHazard.None) s.SetHazard(j, ZipHazard.Missed, now);
                    return;
                }
                s.SetRide(ZipRideState.Damaged, now);
            }
        }

        void CheckMissingHolders(IZipRopeState s)
        {
            // 잡은 채 나간 사람: 3초 넘게 그 역할 캐릭터가 없으면 자리 비움
            if (!GameServices.IsOnline) { missingSince[0] = missingSince[1] = -1f; return; }
            CheckMissing(s, PlayerRole.A_Red, 0);
            CheckMissing(s, PlayerRole.B_Blue, 1);
        }

        void CheckMissing(IZipRopeState s, PlayerRole role, int i)
        {
            if (!s.IsHeld(role)) { missingSince[i] = -1f; return; }
            foreach (var p in PlayerController.All) if (p != null && p.Role == role) { missingSince[i] = -1f; return; }
            if (missingSince[i] < 0f) missingSince[i] = Time.time;
            else if (Time.time - missingSince[i] > 3f) { s.RequestHold(role, false); missingSince[i] = -1f; }
        }

        // =====================================================================
        // 모든 PC: 상태 변화 연출 (격퇴·피격·추락)
        // =====================================================================
        void ObserveEvents(IZipRopeState s)
        {
            if (seenRideForFx != s.RideCount) { seenRideForFx = s.RideCount; seenHealth = s.Health; seenSwat = s.SwatCount; }
            // 체력이 줄었다 = 피격
            if (seenHealth >= 0 && s.Health < seenHealth && s.State != ZipRideState.Idle)
            {
                if (LocalRiding && hitShake > 0f) shakeUntil = Time.time + 0.25f;
                pitchVel += hitWobble;
                FireRiders(RopeHitHash);
            }
            seenHealth = s.Health;
            // 쳐내기 (방어수 애니)
            if (seenSwat >= 0 && s.SwatCount > seenSwat)
            {
                foreach (var p in PlayerController.All)
                    if (p != null && HangingVisual(p, s) && IsDefender(RoleOfAny(p))) FireTrigger(p, RopeSwatHash);
            }
            seenSwat = s.SwatCount;
            // 추락
            if (s.State != seenState)
            {
                RideStateChanged?.Invoke(s.State);
                if (s.State == ZipRideState.Failed)
                {
                    Failed?.Invoke();
                    AudioSource.PlayClipAtPoint(TempSfx.Scream, handle.position, 0.6f);
                }
                seenState = s.State;
            }
        }

        void FireRiders(int hash)
        {
            var s = S;
            foreach (var p in PlayerController.All)
                if (p != null && s != null && HangingVisual(p, s)) FireTrigger(p, hash);
        }

        // =====================================================================
        // 플레이어
        // =====================================================================
        Transform SeatFor(PlayerRole role) => role == PlayerRole.B_Blue ? seatBlue : seatRed;

        static PlayerRole RoleOf(PlayerController p)
        {
            var r = p.Role;
            if (r == PlayerRole.None && !GameServices.IsOnline) r = PlayerRole.A_Red;
            return r;
        }

        static PlayerRole RoleOfAny(PlayerController p) => p.IsLocal ? RoleOf(p) : p.Role;

        bool OnMySeat(PlayerController p) => p != null && p.Seat != null && (p.Seat == seatRed || p.Seat == seatBlue);

        void SubscribeLocals()
        {
            stale.Clear();
            foreach (var kv in handlers)
                if (kv.Key == null || !kv.Key.IsLocal || !kv.Key.isActiveAndEnabled) stale.Add(kv.Key);
            foreach (var p in stale)
            {
                if (p != null) { p.Interacted -= handlers[p]; p.SeatInteracted -= handlers[p]; }
                handlers.Remove(p);
            }
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || handlers.ContainsKey(p)) continue;
                var who = p;
                Action h = () => OnInteract(who);
                handlers[p] = h;
                p.Interacted += h;
                p.SeatInteracted += h; // 손잡이를 잡은 채(좌석) 누른 E — 파트너 기다리는 동안 손 놓기
            }
        }

        bool CanGrab(PlayerController p)
        {
            var s = S;
            if (s == null || s.State != ZipRideState.Idle) return false;
            if (p == null || p.IsSeated || p.IsDead || p.IsBound) return false;
            var role = RoleOf(p);
            if (role == PlayerRole.None || IsHeld(role)) return false;
            var seat = SeatFor(role);
            if (seat == null) return false;
            var d = p.transform.position - seat.position;
            if (d.y < -1.2f || d.y > 1.6f) return false;
            d.y = 0f;
            return d.magnitude <= grabRange;
        }

        void OnInteract(PlayerController p)
        {
            var s = S;
            if (s == null || p == null) return;
            var role = RoleOf(p);
            if (OnMySeat(p))
            {
                if (s.State == ZipRideState.Idle)
                {
                    // 파트너를 기다리는 동안만 놓을 수 있다
                    if (grabbedAt.TryGetValue(p, out float at) && Time.time - at < 0.3f) return;
                    Release(p, role);
                    return;
                }
                // 이동 중 E: 아무 일 없음 (중도 하차 잠금). 딱따구리는 A/D 흔들기로 피한다
                return;
            }
            if (!CanGrab(p)) return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[ZipRope] {p.name} 손잡이 잡음 ({role})");
#endif
            s.RequestHold(role, true);
            grabbedAt[p] = Time.time;
            p.SetSeat(SeatFor(role), false);
            GameAudio.PlayAt("sfx_s1_zip_grab", p.transform.position, 0.7f, 1f, TempSfx.Beep);
        }

        void SendLean(IZipRopeState s, PlayerRole role, int dir)
        {
            int k = (int)role;
            if (k < 0 || k >= leanSent.Length || leanSent[k] == dir) return;
            leanSent[k] = dir;
            s.RequestLean(role, dir);
        }

        void Release(PlayerController p, PlayerRole role)
        {
            p.SetSeat(null);
            Upright(p);
            grabbedAt.Remove(p);
            S?.RequestHold(role, false);
        }

        void Upright(PlayerController p)
        {
            // 손잡이와 같이 기울어 있던 몸을 바로 세운다 (방향만 유지)
            var f = p.transform.forward;
            f.y = 0f;
            p.Teleport(p.transform.position, Quaternion.LookRotation(f.sqrMagnitude > 1e-4f ? f.normalized : FlatForward, Vector3.up));
        }

        void UpdateLocalPlayers(IZipRopeState s, double now)
        {
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal) continue;
                var role = RoleOf(p);

                // 추락 뒤 (2026-12-11 KJ): 조작이 막힌 채 그대로 물로 떨어진다 → 물(낙사 구역·바닥 높이)에 닿으면 일반 낙사.
                // 부활은 짚라인 시작점으로 예약해 둔다. 물에 안 닿고 땅에 내려앉거나 Fail Fall Timeout이 지나면 그 자리에서 낙사 처리
                if (failRespawnAt.TryGetValue(p, out float respawnAt))
                {
                    if (p.IsDead) { failRespawnAt.Remove(p); failStartAt.Remove(p); failStartY.Remove(p); p.InputLocked = false; continue; } // 물에 빠져 낙사 → 예약된 시작점에서 부활
                    failStartAt.TryGetValue(p, out float fs);
                    // IsGrounded는 조작 잠금 중엔 갱신되지 않아(좌석에 있을 때 값이 남음) 공중에서 '착지'로 잘못 봤다 → CharacterController 실제 접지로 본다
                    var fcc = p.GetComponent<CharacterController>();
                    bool landed = Time.time - fs > 0.6f && fcc != null && fcc.enabled && fcc.isGrounded;
                    if (landed || Time.time >= respawnAt)
                    {
                        failRespawnAt.Remove(p); failStartAt.Remove(p); failStartY.Remove(p);
                        p.InputLocked = false;
                        var right = Vector3.Cross(Vector3.up, FlatForward);
                        var at = transform.position + right * (role == PlayerRole.B_Blue ? gripOffset : -gripOffset);
                        var rot = Quaternion.LookRotation(FlatForward, Vector3.up);
                        var pr = p.GetComponent<PlayerRespawn>();
                        if (pr != null) pr.KillAndRespawnAt(at, rot);
                        else p.Respawn(at, rot);
                    }
                    continue;
                }

                if (!OnMySeat(p)) continue;
                bool held = s.IsHeld(role);
                grabbedAt.TryGetValue(p, out float at0);
                switch (s.State)
                {
                    case ZipRideState.Arrived:
                        StartDismount(p, role); // 끝: 손 놓고 앞으로 뛰어내린다
                        continue;
                    case ZipRideState.Failed:
                        // 추락: 손을 놓치고 떨어진다 → 잠시 뒤 시작점에서 다시
                        p.SetSeat(null);
                        Upright(p);
                        grabbedAt.Remove(p);
                        PlayFall(p);
                        failFired[p] = s.RideCount;
                        failStartAt[p] = Time.time;
                        failStartY[p] = p.transform.position.y;
                        p.InputLocked = true; // 털어내지 못함 → 조작 불가로 그대로 물에 떨어진다
                        {
                            var right = Vector3.Cross(Vector3.up, FlatForward);
                            var at = transform.position + right * (role == PlayerRole.B_Blue ? gripOffset : -gripOffset);
                            p.GetComponent<PlayerRespawn>()?.SetNextRespawnAt(at, Quaternion.LookRotation(FlatForward, Vector3.up));
                        }
                        failRespawnAt[p] = Time.time + Mathf.Max(Cfg.failRespawnDelay, Cfg.failFallTimeout);
                        continue;
                    case ZipRideState.Returning:
                        Release(p, role);
                        continue;
                }
                if (p.IsDead) { Release(p, role); continue; }
                // 서버가 받아주지 않았거나(이미 출발 등) 초기화됨 → 내린다
                if (!held && Time.time - at0 > 1f) { Release(p, role); continue; }

                bool moving = s.State == ZipRideState.Moving || s.State == ZipRideState.Damaged;
                if (moving) riddenCount = s.RideCount;
                else { lastThrottleSent = 0; if ((int)role < leanSent.Length) leanSent[(int)role] = 0; } // 출발 때 공유 상태도 0으로 시작한다
                if (!moving) continue;
                if (PlayerInputReader.Blocked || PlayerInputReader.MenuOpen || PlayerInputReader.PauseOpen) { SendLean(s, role, 0); continue; }

                var reader = p.GetComponent<PlayerInputReader>();
                // 두 사람 모두: A/D(홀드)로 밧줄을 옆으로 흔든다. 같은 방향이어야 크게 흔들린다
                float x = reader != null ? reader.Move.x : 0f;
                if (IsPecked(s, role, now)) x = 0f; // 딱따구리에 붙잡힘: 입력 막힘
                if (!AllowedKey(role, x)) x = 0f;   // 빨강은 D, 파랑은 A를 못 누른다
                SendLean(s, role, x > 0.5f ? 1 : x < -0.5f ? -1 : 0);

            }
        }

        // =====================================================================
        // 내리기 · 착지
        // =====================================================================
        void StartDismount(PlayerController p, PlayerRole role)
        {
            var fwd = FlatForward;
            var from = p.transform.position;
            var to = GroundBelow(from + fwd * dismountForward, from.y);
            var d = new Dismount { from = from, to = to, rot = Quaternion.LookRotation(fwd, Vector3.up), startAt = Time.time, role = role };
            d.carrier = new GameObject("ZipRopeDismount_" + role).transform;
            d.carrier.SetParent(transform, true);
            d.carrier.SetPositionAndRotation(from, d.rot);
            dismounts[p] = d;
            grabbedAt.Remove(p);
            p.SetSeat(d.carrier, false);
            S?.RequestHold(role, false);
        }

        // 착지할 바닥 높이 (플레이어 자신의 콜라이더는 건너뜀). 못 찾으면 출발 높이에서 1.2m 아래
        static Vector3 GroundBelow(Vector3 at, float fromY)
        {
            var origin = new Vector3(at.x, fromY + 1f, at.z);
            float best = float.NegativeInfinity;
            foreach (var h in Physics.RaycastAll(origin, Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.GetComponentInParent<PlayerController>() != null) continue;
                if (h.point.y > best) best = h.point.y;
            }
            return new Vector3(at.x, best > float.NegativeInfinity ? best + 0.02f : fromY - 1.2f, at.z);
        }

        static readonly List<PlayerController> doneList = new List<PlayerController>();

        void UpdateDismounts()
        {
            doneList.Clear();
            foreach (var kv in dismounts)
            {
                var p = kv.Key; var d = kv.Value;
                if (p == null || p.Seat != d.carrier) { doneList.Add(p); continue; }
                float u = Mathf.Clamp01((Time.time - d.startAt) / dismountTime);
                d.carrier.SetPositionAndRotation(Vector3.Lerp(d.from, d.to, u) + Vector3.up * (dismountArc * 4f * u * (1f - u)), d.rot);
                if (u < 1f) continue;
                // 착지: 내려 놓고 착지 애니 + 잠깐 조작 잠금
                p.SetSeat(null);
                p.Teleport(d.to, d.rot);
                p.InputLocked = true;
                landLockUntil[p] = Time.time + landLock;
                FireTrigger(p, RopeLandHash);
                landFired[p] = rodeCount;
                GameAudio.PlayAt("sfx_s1_zip_land", d.to, 0.7f, 1f, TempSfx.Thud);
                Dismounted?.Invoke(d.role);
                doneList.Add(p);
            }
            foreach (var p in doneList)
            {
                if (p != null && dismounts.TryGetValue(p, out var d) && d.carrier != null) Destroy(d.carrier.gameObject);
                dismounts.Remove(p);
            }
            doneList.Clear();
            foreach (var kv in landLockUntil) if (kv.Key != null && Time.time >= kv.Value) doneList.Add(kv.Key);
            foreach (var p in doneList) { p.InputLocked = false; landLockUntil.Remove(p); }
        }

        void UpdatePrompt()
        {
            var s = S;
            if (s == null || s.State != ZipRideState.Idle) return;
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || p.IsSeated) continue;
                var role = RoleOf(p);
                if (role == PlayerRole.None || IsHeld(role)) continue;
                var point = promptPoint != null ? promptPoint.position : GripPoint(role);
                if (CanGrab(p)) InteractPrompt.Show(p, point, promptLabel);
                else InteractPrompt.Hint(point);
                return;
            }
        }

        // =====================================================================
        // 애니메이션
        // =====================================================================
        // 화면에 보이는 '손잡이에 매달림' — 내 캐릭터는 좌석, 상대는 공유 상태 기준
        bool HangingVisual(PlayerController p, IZipRopeState s)
        {
            if (p.IsLocal || (!GameServices.IsOnline && p.Simulated)) return OnMySeat(p);
            if (!GameServices.IsOnline) return false;
            var st = s.State;
            return (st == ZipRideState.Idle || st == ZipRideState.Moving || st == ZipRideState.Damaged) && s.IsHeld(p.Role);
        }

        void UpdateAnimators(IZipRopeState s, double now)
        {
            bool moving = (s.State == ZipRideState.Moving || s.State == ZipRideState.Damaged) && now >= s.StateStart;
            // 이번 출발에 탄 역할을 기억 (끝에서는 잡은 상태가 풀리므로 달리는 동안 적어 둔다)
            if (moving)
            {
                if (rodeCount != s.RideCount) { rodeCount = s.RideCount; rodeRole[1] = rodeRole[2] = false; }
                if (s.IsHeld(PlayerRole.A_Red)) rodeRole[1] = true;
                if (s.IsHeld(PlayerRole.B_Blue)) rodeRole[2] = true;
            }
            bool ended = rodeCount == s.RideCount && (s.State == ZipRideState.Arrived || s.State == ZipRideState.Returning);
            bool failed = rodeCount == s.RideCount && s.State == ZipRideState.Failed;
            float sinceState = (float)(now - s.StateStart);

            foreach (var p in PlayerController.All)
            {
                if (p == null) continue;
                bool mine = p.IsLocal || (!GameServices.IsOnline && p.Simulated);
                int r = (int)p.Role;
                bool rodeRemote = !mine && r > 0 && r < 3 && rodeRole[r];
                // 상대: 끝에 닿는 순간 뛰어내리기, 뛰어내리는 시간 뒤 착지 / 추락 — 출발마다 한 번 (내 캐릭터는 직접 부름)
                if (ended)
                {
                    bool rode = mine ? dismounts.ContainsKey(p) || landFired.TryGetValue(p, out int lf0) && lf0 == rodeCount : rodeRemote;
                    if (rode && (!dismountFired.TryGetValue(p, out int df) || df != rodeCount)) { dismountFired[p] = rodeCount; FireTrigger(p, RopeDismountHash); }
                    if (rodeRemote && sinceState >= dismountTime && (!landFired.TryGetValue(p, out int lf) || lf != rodeCount)) { landFired[p] = rodeCount; FireTrigger(p, RopeLandHash); }
                }
                if (failed && rodeRemote && (!failFired.TryGetValue(p, out int ff) || ff != rodeCount)) { failFired[p] = rodeCount; PlayFall(p); }

                bool hang = HangingVisual(p, s);
                int v = !hang ? 0 : moving ? 2 : 1;
                int lean = hang && moving && IsDriver(RoleOfAny(p)) ? s.Throttle : 0;
                // 좌우 흔들기: 그 사람이 누르는 방향으로 몸을 기울임 (Float RopeSway -1~+1, 파라미터 있을 때만)
                if (hang)
                {
                    var sa = AnimatorOf(p);
                    if (sa != null && HasParam(sa, RopeSwayHash, AnimatorControllerParameterType.Float))
                        sa.SetFloat(RopeSwayHash, moving ? s.Lean(RoleOfAny(p)) : 0f, 0.15f, Time.deltaTime);
                }
                animState.TryGetValue(p, out int prev);
                leanState.TryGetValue(p, out int prevLean);
                if (v == prev && lean == prevLean) continue;
                animState[p] = v;
                leanState[p] = lean;
                var anim = AnimatorOf(p);
                if (anim == null) continue;
                if (HasParam(anim, RopeHangHash, AnimatorControllerParameterType.Bool)) anim.SetBool(RopeHangHash, v > 0);
                if (HasParam(anim, RopeSlideHash, AnimatorControllerParameterType.Bool)) anim.SetBool(RopeSlideHash, v == 2);
                if (HasParam(anim, RopeLeanHash, AnimatorControllerParameterType.Int)) anim.SetInteger(RopeLeanHash, lean);
            }
        }

        // 추락: 밧줄 매달림 자세를 풀고 평소 낙하 애니(Fall → FallLoop, 땅에 닿으면 Land)로 바로 넘긴다 (2026-12-11 KJ: 짚라인 추락 = 낙하 애니)
        static readonly int FallStateHash = Animator.StringToHash("Fall");
        void PlayFall(PlayerController p)
        {
            var anim = AnimatorOf(p);
            if (anim == null) return;
            if (HasParam(anim, RopeHangHash, AnimatorControllerParameterType.Bool)) anim.SetBool(RopeHangHash, false);
            if (HasParam(anim, RopeSlideHash, AnimatorControllerParameterType.Bool)) anim.SetBool(RopeSlideHash, false);
            if (HasParam(anim, RopeFailHash, AnimatorControllerParameterType.Trigger)) anim.ResetTrigger(RopeFailHash);
            if (anim.HasState(0, FallStateHash)) anim.CrossFadeInFixedTime(FallStateHash, 0.15f, 0);
            else FireTrigger(p, RopeFailHash); // 낙하 상태가 없는 컨트롤러면 예전처럼
        }

        void FireTrigger(PlayerController p, int hash)
        {
            var anim = AnimatorOf(p);
            if (anim != null && HasParam(anim, hash, AnimatorControllerParameterType.Trigger)) anim.SetTrigger(hash);
        }

        Animator AnimatorOf(PlayerController p)
        {
            // 캐릭터 모델(C1/C2)이 바뀌면 켜진 쪽 Animator를 다시 찾는다
            if (!animators.TryGetValue(p, out var anim) || anim == null || !anim.isActiveAndEnabled) animators[p] = anim = p.GetComponentInChildren<Animator>();
            return anim != null && anim.runtimeAnimatorController != null ? anim : null;
        }

        static bool HasParam(Animator anim, int hash, AnimatorControllerParameterType type)
        {
            foreach (var p in anim.parameters) if (p.nameHash == hash && p.type == type) return true;
            return false;
        }

        // =====================================================================
        // 화난 딱따구리 (그리기)
        // =====================================================================
        // 숨은 자리: 지정한 나뭇가지, 없으면 예상 충돌 지점 옆 위
        Vector3 HazardHome(int i)
        {
            if (hazardPoints != null && i < hazardPoints.Length && hazardPoints[i] != null) return hazardPoints[i].position;
            var c = Cfg;
            var impact = TrolleyAt(c.hazardImpactT[i]) + Vector3.down * hangLength;
            return impact + Quaternion.LookRotation(FlatForward, Vector3.up) * c.hazardSpawnOffset;
        }

        // 날아오는 시간: 숨은 자리 ~ 충돌 지점 거리 / 비행 속도 (최소 Dash Time). 자리가 멀수록 길다. 모든 PC가 같은 값
        float DashFor(int i)
        {
            var c = Cfg;
            var impact = TrolleyAt(c.hazardImpactT[i]);
            float dist = Vector3.Distance(HazardHome(i), impact);
            float dash = Mathf.Max(Mathf.Max(0.05f, c.dashTime), dist / Mathf.Max(1f, c.dashSpeed));
            // 플레이어 노리기: 늦게 나온 새는 숨은 자리가 멀어질 수 있다 → 너무 오래 날아오지 않게 자른다
            return c.targetPlayers ? Mathf.Min(dash, Mathf.Max(c.dashTime, c.maxDashTime)) : dash;
        }

        // 내려앉는 자리: 도르래 위 (내 화면의 도르래 기준)
        Vector3 PerchPoint() => trolley.position + Quaternion.LookRotation(FlatForward, Vector3.up) * Cfg.perchOffset;
        // 날아올 때 노리는 자리: 흔들리기 전 밧줄 위 도르래 (옆으로 크게 흔들어 두면 새가 빈 자리를 지나간다)
        Vector3 AimPoint() => trolleyCenter + Quaternion.LookRotation(FlatForward, Vector3.up) * Cfg.perchOffset;

        // ---- 플레이어 노리기 (Config.targetPlayers) ----
        // 손잡이 기준 그 사람 쪽 옆 거리 (빨강 왼쪽 -, 파랑 오른쪽 +)
        Vector3 RoleSide(PlayerRole role) => Vector3.Cross(Vector3.up, FlatForward) * (role == PlayerRole.B_Blue ? gripOffset : role == PlayerRole.A_Red ? -gripOffset : 0f);
        // 날아올 때 노리는 자리: 처음부터 그 사람 머리 위(붙을 자리)로 곧장 (2026-12-11 KJ: 가슴 쪽으로 오다가 머리로 튀어 오르는 게 부자연스러움)
        Vector3 AimPoint(int i)
        {
            var role = HazardTarget(i);
            if (role == PlayerRole.None) return AimPoint();
            return PerchPoint(i);
        }
        // 못 피했을 때 붙는 자리: 그 사람 머리 위 (내 화면의 좌석 기준)
        Vector3 PerchPoint(int i)
        {
            var role = HazardTarget(i);
            var seat = role == PlayerRole.None ? null : SeatFor(role);
            if (seat == null) return PerchPoint();
            // 좌석(손잡이에 매달림)이 A/D 흔들기로 기울면 몸·머리도 같이 기운다 → 좌석의 위쪽 방향으로 (2026-12-11 KJ: 흔들어도 머리 위에 붙어 있게)
            return seat.position + seat.up * Cfg.targetHeadHeight;
        }

        // 그 사람 머리의 위쪽 방향 (기울기 포함). 없으면 월드 위
        Vector3 PerchUp(int i)
        {
            var role = HazardTarget(i);
            var seat = role == PlayerRole.None ? null : SeatFor(role);
            return seat != null ? seat.up : Vector3.up;
        }

        // 나온 뒤 pt초 위치. 날아오기 = 숨은 자리 → 밧줄(도르래가 속도를 바꿔도 따라간다), 그 뒤 = 밧줄 위에 앉아 있음
        Vector3 BirdFlightPos(int i, float pt)
        {
            var c = Cfg;
            var target = AimPoint(i);
            float dash = DashFor(i);
            if (pt >= c.warnTime + dash) return PerchPoint(i);
            var home = HazardHome(i);
            float u = Mathf.Clamp01((pt - c.warnTime) / dash);
            var ctrl = Vector3.Lerp(home, target, 0.5f) + Vector3.up * 1.5f;
            float e = u * u * (3f - 2f * u);
            float a = 1f - e;
            return a * a * home + 2f * a * e * ctrl + e * e * target;
        }

        void UpdateBirds(IZipRopeState s, double now)
        {
            var c = Cfg;
            bool frozen = Time.time < hitStopUntil;
            for (int i = 0; i < HazardCount; i++)
            {
                byte st = s.HazardStatus(i);
                var b = birds[i];
                if (st == ZipHazard.None || s.State == ZipRideState.Idle)
                {
                    if (b != null) { b.root.gameObject.SetActive(false); b.phase = ZipHazardPhase.None; b.seenStatus = 0; b.warnedFx = b.emergedFx = false; }
                    RestPoint(i);
                    continue;
                }
                if (b == null) b = birds[i] = MakeBird(i);
                if (b.seenRide != s.RideCount) { b.seenRide = s.RideCount; b.seenStatus = 0; b.warnedFx = b.emergedFx = false; b.flyAwayAt = -1f; }
                float pt = (float)(now - s.HazardStart(i));

                // 결과가 바뀐 순간 (모든 PC 각자)
                if (st != b.seenStatus)
                {
                    if (st == ZipHazard.Repelled || st == ZipHazard.Hit || st == ZipHazard.Missed || st == ZipHazard.Dodged)
                    {
                        b.flyFrom = b.root.gameObject.activeSelf && b.emergedFx ? b.root.position : HazardHome(i);
                        b.flyAwayAt = Time.time;
                        var fwd = FlatForward;
                        var side = Vector3.Cross(Vector3.up, fwd) * (Vector3.Dot(b.flyFrom - handle.position, Vector3.Cross(Vector3.up, fwd)) >= 0f ? 1f : -1f);
                        b.flyDir = st == ZipHazard.Repelled ? (side * 9f + Vector3.up * 6f - fwd * 4f)
                                 : st == ZipHazard.Hit ? (-fwd * 7f + Vector3.up * 5f + side * 2f)
                                 : st == ZipHazard.Dodged ? DodgeFlyDir(i)
                                 : (fwd * 6f + Vector3.up * 5f);
                        if (st == ZipHazard.Dodged)
                        {
                            // 피함: 빈 자리를 휙 지나간다 (소리·흔들림은 GimmickFxDirector가 Dodged 이벤트로)
                            Dodged?.Invoke(i);
                        }
                        if (st == ZipHazard.Repelled)
                        {
                            Spawn(featherVfx, b.flyFrom, new Color(1f, 0.25f, 0.2f));
                            GameAudio.PlayAt("sfx_s1_zip_swat", b.flyFrom, 0.9f, 1f, repelClip != null ? repelClip : TempSfx.Click);
                            hitStopUntil = Time.time + c.repelHitStop;
                            Repelled?.Invoke(i);
                        }
                        else if (st == ZipHazard.Hit)
                        {
                            // 밧줄이 끊어짐
                            // 플레이어 노리기면 쪼인 사람이 손을 놓침 (둘 다 추락)
                            var hitAt = PerchPoint(i);
                            if (HazardTarget(i) == PlayerRole.None) Spawn(woodVfx, hitAt, new Color(0.6f, 0.4f, 0.2f));
                            Spawn(featherVfx, hitAt, new Color(1f, 0.25f, 0.2f));
                            GameAudio.PlayAt("sfx_s1_zip_rope_snap", hitAt, 1f, 1f, hitClip != null ? hitClip : TempSfx.Thud);
                            Hit?.Invoke(i);
                        }
                    }
                    b.seenStatus = st;
                }

                if (frozen && b.root.gameObject.activeSelf) continue; // 히트스톱: 딱따구리만 잠깐 멈춤

                if (st == ZipHazard.Started)
                {
                    float lead = c.warnTime + DashFor(i);
                    b.timeToImpact = Mathf.Max(0f, lead - pt);
                    b.gnaw01 = 0f;
                    if (pt >= lead)
                    {
                        // 갉아먹기: 밧줄 위에 앉아 부리로 쪼는 중. 나무 부스러기·쪼는 소리
                        b.phase = ZipHazardPhase.Gnawing;
                        b.gnaw01 = Mathf.Clamp01((pt - lead) / Mathf.Max(0.1f, LatchSeconds));
                        b.timeToImpact = Mathf.Max(0f, lead + LatchSeconds - pt);
                        var perch = PerchPoint(i);
                        bool onPlayer = HazardTarget(i) != PlayerRole.None;
                        // 플레이어: 머리 위에서 앞을 보며 정수리를 쪼아 내림
                        var headUp = PerchUp(i);
                        var peckFace = onPlayer ? Quaternion.LookRotation(Vector3.ProjectOnPlane(FlatForward, headUp).normalized, headUp) * Quaternion.Euler(32f, 0f, 0f)
                                                : Quaternion.LookRotation(FlatForward * -1f, Vector3.up) * Quaternion.Euler(8f, 0f, 0f); // 도르래 위에 앉아 뒤(손잡이 끈) 쪽을 봄, 쪼기는 머리만
                        PoseBird(b, perch + (onPlayer ? headUp : Vector3.up) * (Mathf.Abs(Mathf.Sin(Time.time * 9f)) * 0.03f), peckFace, 2.5f, false, 0f);
                        if (b.head != null) b.head.localRotation = Quaternion.Euler(Mathf.Max(0f, Mathf.Sin(Time.time * 16f)) * 40f, 0f, 0f);
                        if (Time.time >= b.nextChipAt)
                        {
                            b.nextChipAt = Time.time + 0.3f;
                            // 머리 쪼기: 아트 이펙트(Head Peck Vfx)가 연결되면 그걸 쓴다. 없으면 아무것도 안 튐 (2026-12-11 KJ: 코드 사각형 가루 제거)
                            if (onPlayer)
                            {
                                if (headPeckVfx != null) Spawn(headPeckVfx, perch, Color.clear);
                                var hair = HazardTarget(i) == PlayerRole.B_Blue ? hairFallBlue : hairFallRed;
                                if (hair != null) Spawn(hair, perch - PerchUp(i) * 0.12f, Color.clear); // 정수리(새 발밑 살짝 아래)에서 빠짐
                            }
                            else if (nibbleVfx != null) Spawn(nibbleVfx, perch, Color.clear); else FlightFx.Burst(perch, new Color(0.55f, 0.38f, 0.2f), 0.7f, 0.35f);
                            if (!GameAudio.Has("sfx_s1_woodpecker_gnaw")) AudioSource.PlayClipAtPoint(TempSfx.Click, perch, 0.35f + 0.4f * b.gnaw01);
                            else GameAudio.PlayAtEvery(b, 1.5f, "sfx_s1_woodpecker_gnaw", perch, 0.5f + 0.4f * b.gnaw01);
                        }
                        continue;
                    }
                    if (b.head != null) b.head.localRotation = Quaternion.identity;
                    if (pt < c.warnTime)
                    {
                        // 예고: 가지가 흔들리고 나뭇잎·울음소리
                        b.phase = ZipHazardPhase.Warning;
                        b.pos = HazardHome(i);
                        b.root.gameObject.SetActive(false);
                        ShakePoint(i, pt);
                        if (!b.warnedFx)
                        {
                            b.warnedFx = true;
                            Spawn(leafVfx, b.pos, new Color(0.35f, 0.7f, 0.25f));
                            GameAudio.PlayAt("sfx_s1_woodpecker_warn", b.pos, 0.8f, 1f, cryClip != null ? cryClip : TempSfx.Scream);
                        }
                    }
                    else
                    {
                        // 날아옴: 퍼덕이며 밧줄(도르래 앞)로
                        b.phase = ZipHazardPhase.Active;
                        RestPoint(i);
                        if (!b.emergedFx) { b.emergedFx = true; Spawn(leafVfx, HazardHome(i), new Color(0.35f, 0.7f, 0.25f)); }
                        var pos = BirdFlightPos(i, pt);
                        var ahead = BirdFlightPos(i, pt + 0.05f) - pos;
                        PoseBird(b, pos, ahead.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(ahead, Vector3.up) : b.root.rotation, 26f, false, 0f);
                    }
                    continue;
                }

                // 격퇴·피격·빗나감: 날아가 사라짐
                RestPoint(i);
                b.timeToImpact = 0f;
                b.phase = st == ZipHazard.Repelled ? ZipHazardPhase.Repelled : st == ZipHazard.Hit ? ZipHazardPhase.Hit
                        : st == ZipHazard.Dodged ? ZipHazardPhase.Dodged : ZipHazardPhase.Gone;
                float ft = b.flyAwayAt < 0f ? 99f : Time.time - b.flyAwayAt;
                float life = st == ZipHazard.Repelled ? 1.3f : st == ZipHazard.Dodged ? 1.4f : 0.8f;
                if (ft > life || !b.emergedFx) { b.root.gameObject.SetActive(false); continue; }
                var p2 = b.flyFrom + b.flyDir * ft + Vector3.down * ((st == ZipHazard.Dodged ? 1f : 4f) * ft * ft);
                float spin = st == ZipHazard.Repelled ? 900f * ft : 0f;
                var face = b.flyDir.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(b.flyDir, Vector3.up) : b.root.rotation;
                PoseBird(b, p2, face, st == ZipHazard.Repelled ? 8f : 30f, st == ZipHazard.Repelled, spin);
            }
        }

        // 피한 새: 날아오던 방향 그대로 빈 자리를 지나 반대편으로 (살짝 위로 솟구침)
        Vector3 DodgeFlyDir(int i)
        {
            var dir = AimPoint(i) - HazardHome(i);
            dir.y = Mathf.Max(dir.y, 0f);
            if (dir.sqrMagnitude < 1e-4f) dir = FlatForward;
            return dir.normalized * 11f + Vector3.up * 2f;
        }

        void PoseBird(Bird b, Vector3 pos, Quaternion rot, float flapHz, bool dizzy, float spinDeg)
        {
            if (!b.root.gameObject.activeSelf)
            {
                b.root.gameObject.SetActive(true);
                if (b.trailL != null) b.trailL.Clear();
                if (b.trailR != null) b.trailR.Clear();
            }
            b.pos = pos;
            b.root.SetPositionAndRotation(pos, rot * Quaternion.Euler(0f, 0f, spinDeg));
            float flap = Mathf.Sin(Time.time * flapHz * Mathf.PI * 2f) * 55f;
            if (b.wingL != null) b.wingL.localRotation = Quaternion.Euler(0f, 0f, flap);
            if (b.wingR != null) b.wingR.localRotation = Quaternion.Euler(0f, 0f, -flap);
            if (b.eyesNormal != null) b.eyesNormal.gameObject.SetActive(!dizzy);
            if (b.eyesDizzy != null) b.eyesDizzy.gameObject.SetActive(dizzy);
        }

        void ShakePoint(int i, float pt)
        {
            if (hazardPoints == null || i >= hazardPoints.Length || hazardPoints[i] == null) return;
            var t = hazardPoints[i];
            if (!pointRestSaved[i]) { pointRest[i] = t.localRotation; pointRestSaved[i] = true; }
            float k = Mathf.Clamp01(pt / Cfg.warnTime);
            t.localRotation = pointRest[i] * Quaternion.Euler(Mathf.Sin(Time.time * 31f) * 6f * k, 0f, Mathf.Sin(Time.time * 27f) * 8f * k);
        }

        void RestPoint(int i)
        {
            if (!pointRestSaved[i] || hazardPoints == null || i >= hazardPoints.Length || hazardPoints[i] == null) return;
            hazardPoints[i].localRotation = pointRest[i];
        }

        void Spawn(GameObject prefab, Vector3 at, Color fallback)
        {
            if (prefab != null)
            {
                var go = Instantiate(prefab, at, Quaternion.identity);
                Destroy(go, 4f);
            }
            else FlightFx.Burst(at, fallback, 2.5f, 0.6f);
        }

        Bird MakeBird(int i)
        {
            var b = new Bird();
            GameObject go;
            if (woodpeckerPrefab != null) go = Instantiate(woodpeckerPrefab, transform);
            else go = MakePlaceholderBird();
            go.name = "Woodpecker_" + i;
            b.root = go.transform;
            b.wingL = FindDeep(b.root, "WingL");
            b.wingR = FindDeep(b.root, "WingR");
            b.head = FindDeep(b.root, "Head");
            b.eyesNormal = FindDeep(b.root, "EyesNormal");
            b.eyesDizzy = FindDeep(b.root, "EyesDizzy");
            b.trailL = MakeTrail(FindDeep(b.root, "WingTipL"));
            b.trailR = MakeTrail(FindDeep(b.root, "WingTipR"));
            foreach (var col in go.GetComponentsInChildren<Collider>()) col.enabled = false;
            go.SetActive(false);
            return b;
        }

        TrailRenderer MakeTrail(Transform tip)
        {
            if (tip == null) return null;
            var tr = tip.gameObject.AddComponent<TrailRenderer>();
            tr.time = 0.25f;
            tr.widthMultiplier = 0.08f;
            tr.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
            tr.minVertexDistance = 0.05f;
            tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.35f, 0.15f), 0f), new GradientColorKey(new Color(1f, 0.7f, 0.2f), 1f) },
                      new[] { new GradientAlphaKey(0.7f, 0f), new GradientAlphaKey(0f, 1f) });
            tr.colorGradient = g;
            if (trailMaterial != null) tr.sharedMaterial = trailMaterial;
            else
            {
                var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
                if (sh != null) tr.material = new Material(sh);
            }
            return tr;
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            return null;
        }

        // 모델이 오기 전 임시 딱따구리: 검은 몸통, 빨간 머리·벼슬, 흰 배, 노란 부리, 날개 둘
        GameObject MakePlaceholderBird()
        {
            var root = new GameObject("Woodpecker");
            root.transform.SetParent(transform, false);
            Prim(PrimitiveType.Sphere, root.transform, "Body", new Vector3(0f, 0f, 0f), new Vector3(0.32f, 0.3f, 0.5f), new Color(0.08f, 0.08f, 0.1f));
            Prim(PrimitiveType.Sphere, root.transform, "Belly", new Vector3(0f, -0.06f, 0.04f), new Vector3(0.24f, 0.2f, 0.38f), Color.white);
            var head = Prim(PrimitiveType.Sphere, root.transform, "Head", new Vector3(0f, 0.12f, 0.28f), new Vector3(0.26f, 0.26f, 0.26f), new Color(0.9f, 0.1f, 0.1f));
            Prim(PrimitiveType.Cube, head, "Crest", new Vector3(0f, 0.55f, -0.2f), new Vector3(0.25f, 0.5f, 0.7f), new Color(1f, 0.15f, 0.1f));
            Prim(PrimitiveType.Cylinder, head, "Beak", new Vector3(0f, -0.05f, 0.85f), new Vector3(0.18f, 0.5f, 0.18f), new Color(1f, 0.8f, 0.2f)).localRotation = Quaternion.Euler(90f, 0f, 0f);
            var eyes = new GameObject("EyesNormal").transform; eyes.SetParent(head, false);
            Prim(PrimitiveType.Cube, eyes, "BrowL", new Vector3(-0.25f, 0.25f, 0.42f), new Vector3(0.35f, 0.08f, 0.1f), Color.black).localRotation = Quaternion.Euler(0f, 0f, -25f);
            Prim(PrimitiveType.Cube, eyes, "BrowR", new Vector3(0.25f, 0.25f, 0.42f), new Vector3(0.35f, 0.08f, 0.1f), Color.black).localRotation = Quaternion.Euler(0f, 0f, 25f);
            var dizzy = new GameObject("EyesDizzy").transform; dizzy.SetParent(head, false);
            Prim(PrimitiveType.Sphere, dizzy, "SwirlL", new Vector3(-0.22f, 0.12f, 0.45f), new Vector3(0.2f, 0.2f, 0.05f), Color.white);
            Prim(PrimitiveType.Sphere, dizzy, "SwirlR", new Vector3(0.22f, 0.12f, 0.45f), new Vector3(0.2f, 0.2f, 0.05f), Color.white);
            dizzy.gameObject.SetActive(false);
            foreach (var side in new[] { -1f, 1f })
            {
                var wing = new GameObject(side < 0 ? "WingL" : "WingR").transform;
                wing.SetParent(root.transform, false);
                wing.localPosition = new Vector3(0.14f * side, 0.05f, 0f);
                Prim(PrimitiveType.Cube, wing, "Feathers", new Vector3(0.22f * side, 0f, -0.04f), new Vector3(0.44f, 0.04f, 0.26f), new Color(0.1f, 0.1f, 0.12f));
                var tip = new GameObject(side < 0 ? "WingTipL" : "WingTipR").transform;
                tip.SetParent(wing, false);
                tip.localPosition = new Vector3(0.44f * side, 0f, -0.05f);
            }
            return root;
        }

        static Material placeholderMat;

        static Transform Prim(PrimitiveType type, Transform parent, string name, Vector3 pos, Vector3 scale, Color color)
        {
            var g = GameObject.CreatePrimitive(type);
            g.name = name;
            var col = g.GetComponent<Collider>();
            if (col != null) Destroy(col);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localScale = scale;
            var r = g.GetComponent<Renderer>();
            if (placeholderMat == null)
            {
                var sh = Shader.Find("Universal Render Pipeline/Lit");
                if (sh != null) placeholderMat = new Material(sh);
            }
            if (placeholderMat != null)
            {
                r.sharedMaterial = placeholderMat;
                var mpb = new MaterialPropertyBlock();
                mpb.SetColor("_BaseColor", color);
                r.SetPropertyBlock(mpb);
            }
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return g.transform;
        }

        // =====================================================================
        // 상대 캐릭터는 내 화면의 손잡이 자리에 붙인다 (보간이 LateUpdate 뒤에 옮겨도 붙어 보이게 그리기 직전 한 번 더)
        // =====================================================================
        void LateUpdate()
        {
            StickPlayers();
            UpdateCamera();
        }

        void OnBeginRendering(UnityEngine.Rendering.ScriptableRenderContext ctx, List<Camera> cams) => StickPlayers();

        void StickPlayers()
        {
            var s = S;
            if (s == null || handle == null) return;
            foreach (var p in PlayerController.All)
            {
                if (p == null) continue;
                if (!HangingVisual(p, s)) continue;
                var seat = p.IsLocal ? p.Seat : SeatFor(p.Role);
                if (seat != null) p.transform.SetPositionAndRotation(seat.position, seat.rotation);
            }
        }

        // =====================================================================
        // 카메라: 시작부터 끝까지 밧줄 방향(앞)만 본다. 돌지 않는다. 평소 흔들림 없음 (피격 때만 짧게)
        // =====================================================================
        void UpdateCamera()
        {
            if (rideCam == null || trolley == null) return;
            var s = S;
            double now = Now;
            bool rodeThis = s != null && riddenCount == s.RideCount;
            bool want = false;
            if (rodeThis)
            {
                float since = (float)(now - s.StateStart);
                switch (s.State)
                {
                    case ZipRideState.Moving:
                    case ZipRideState.Damaged: want = true; break;
                    case ZipRideState.Arrived: want = since < dismountTime + arriveHoldShot; break;
                    // 추락: 짚라인 카메라를 바로 놓는다 → 평소 카메라가 떨어지는 플레이어를 따라가 물에 빠지는 게 보인다 (2026-12-11 KJ)
                    case ZipRideState.Failed: want = false; break;
                }
            }
            var rot = Quaternion.LookRotation(FlatForward, Vector3.up);
            var tp = trolley.position;

            // 손잡이가 끝(지형)에 정확히 도착한 순간부터: 같은 방향 그대로 위로 올라 착지할 땅과 뛰어내리는 두 사람을 내려다봄
            bool overlook = s != null && s.State == ZipRideState.Arrived;

            Vector3 pos, look;
            float follow = camFollow;
            if (overlook)
            {
                var stop = RopePoint(UAtDistance(DEnd));
                var land = stop + Vector3.down * (hangLength + handHeight) + rot * new Vector3(0f, 0f, dismountForward);
                pos = stop + rot * overlookOffset;
                look = land + rot * overlookLook;
                follow = camFollow * overtakeBoost;
            }
            else
            {
                pos = tp + rot * chaseOffset;
                look = tp + rot * chaseLookAt;
            }

            if (want != camActive)
            {
                camActive = want;
                rideCam.enabled = want;
                if (want)
                {
                    rideCam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos));
                    rideCam.PreviousStateIsValid = false;
                    camBase = pos;
                }
            }
            if (!camActive) return;
            if (Time.time < hitStopUntil) return; // 격퇴 히트스톱

            float k = 1f - Mathf.Exp(-follow * Time.deltaTime);
            var cur = rideCam.transform;
            // 따라붙기는 흔들림 없는 기준 위치(camBase)로 계산하고, 피격 흔들림은 그 위에만 얹는다
            var p = Vector3.Lerp(camBase, pos, k);
            camBase = p;
            var r = Quaternion.Slerp(cur.rotation, Quaternion.LookRotation(look - p), k * 1.5f);
            var final = p;
            if (hitShake > 0f && Time.time < shakeUntil)
            {
                float a = hitShake * (shakeUntil - Time.time) / 0.25f;
                final += r * new Vector3(UnityEngine.Random.Range(-a, a), UnityEngine.Random.Range(-a, a), 0f);
            }
            cur.SetPositionAndRotation(final, r);

            var lens = rideCam.Lens;
            lens.FieldOfView = Mathf.Lerp(lens.FieldOfView, baseFov + fovBoost * Speed01, k);
            rideCam.Lens = lens;
        }

        Vector3 camBase;

        // =====================================================================
        // 임시 글자 (상호작용 UI가 없을 때)
        // =====================================================================
        void OnGUI()
        {
            if (HasUi) return;
            var s = S;
            if (s == null) return;
            string text = null;
            if (LocalHanging && s.State == ZipRideState.Idle)
                text = HeldCount < NeededCount ? $"파트너를 기다리는 중… ({HeldCount}/{NeededCount})   E: 놓기" : "E: 놓기";
            else if (LocalRiding && (s.State == ZipRideState.Moving || s.State == ZipRideState.Damaged))
            {
                var role = LocalRole;
                string swing = "A/D 길게: 둘이 같은 방향으로 흔들기";
                string job = swing;
                text = Cfg.maxHealth > 1 ? $"{job}    밧줄 {s.Health}/{Cfg.maxHealth}" : job;
                text += $"   흔들림 {(dispSwing < 0 ? "◀" : "▶")}{Mathf.RoundToInt(Mathf.Abs(dispSwing) * 100f)}%";
                for (int i = 0; i < HazardCount; i++)
                {
                    if (birds[i] == null) continue;
                    if (birds[i].phase == ZipHazardPhase.Gnawing) { text += $"   ⚠ 밧줄을 갉아먹는 중! {Mathf.RoundToInt(birds[i].gnaw01 * 100f)}% — 둘이 크게 흔들어!"; break; }
                    if (birds[i].phase == ZipHazardPhase.Warning || birds[i].phase == ZipHazardPhase.Active)
                    {
                        int side = DodgeSide(i);
                        text += side < 0 ? "   ⚠ 딱따구리! 왼쪽(A)으로!" : side > 0 ? "   ⚠ 딱따구리! 오른쪽(D)으로!" : "   ⚠ 딱따구리! 한쪽으로 크게!";
                        break;
                    }
                }
            }
            else if (LocalRiding && s.State == ZipRideState.Failed) text = "추락! 시작점에서 다시";
            if (text == null) return;
            style ??= new GUIStyle(GUI.skin.box) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
            var size = style.CalcSize(new GUIContent(text));
            GUI.Box(new Rect(Screen.width - size.x - 48f, Screen.height - size.y - 48f, size.x + 24f, size.y + 12f), text, style);
        }

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.75f, 0.3f, 0.9f);
            var prev = RopePoint(0f);
            for (int i = 1; i <= 32; i++)
            {
                var p = RopePoint(i / 32f);
                Gizmos.DrawLine(prev, p);
                prev = p;
            }
            if (Application.isPlaying || trolley == null) return;
            BuildArc();
            var fwd = FlatForward;
            var right = Vector3.Cross(Vector3.up, fwd);
            foreach (var d in new[] { DStart, DEnd })
            {
                var foot = RopePoint(UAtDistance(d)) + Vector3.down * (hangLength + handHeight);
                Gizmos.color = Color.red; Gizmos.DrawWireSphere(foot - right * gripOffset, 0.25f);
                Gizmos.color = new Color(0.3f, 0.5f, 1f); Gizmos.DrawWireSphere(foot + right * gripOffset, 0.25f);
            }
            // 딱따구리: 숨은 자리(빨강 큐브) → 충돌 지점
            var c = Cfg;
            for (int i = 0; i < HazardCount; i++)
            {
                var home = HazardHome(i);
                var impact = TrolleyAt(c.hazardImpactT[i]) + Vector3.down * hangLength;
                Gizmos.color = new Color(1f, 0.2f, 0.1f);
                Gizmos.DrawWireCube(home, Vector3.one * 0.5f);
                Gizmos.DrawLine(home, impact);
                Gizmos.DrawWireSphere(impact, 0.3f);
            }
        }
    }
}
