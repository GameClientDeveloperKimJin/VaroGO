using UnityEngine;

namespace VaroGO.Client
{
    [CreateAssetMenu(menuName = "VaroGO/PlayerTuning")]
    public class PlayerTuning : ScriptableObject
    {
        [Header("이동")]
        [Tooltip("최고 이동 속도 (m/s)")]
        public float moveSpeed = 6f;
        [Tooltip("최고 속도까지 가속·감속하는 정도 (m/s²). 클수록 반응이 즉각적이다")]
        public float acceleration = 40f;
        [Tooltip("이동 방향으로 몸을 돌리는 속도 (초당 각도)")]
        public float turnSpeed = 720f;

        [Header("점프")]
        [Tooltip("점프 최고 높이 (m)")]
        public float jumpHeight = 1.6f;
        [Tooltip("중력 가속도 (m/s², 음수). 클수록 빨리 떨어진다")]
        public float gravity = -25f;
        [Tooltip("발판에서 떨어진 직후에도 점프를 허용하는 시간 (초)")]
        public float coyoteTime = 0.1f;
        [Tooltip("착지 직전에 누른 점프를 기억해 두는 시간 (초)")]
        public float jumpBuffer = 0.1f;

        [Header("카메라 (C-04)")]
        [Tooltip("마우스 1픽셀 이동당 카메라 회전 각도")]
        public float mouseSensitivity = 0.12f;
        [Tooltip("오른쪽 스틱을 끝까지 기울였을 때 카메라 회전 속도 (초당 각도)")]
        public float stickLookSpeed = 180f;
        [Tooltip("켜면 마우스·스틱 위아래 방향을 반대로 한다")]
        public bool invertY = false;
        [Tooltip("켜면 벽이 캐릭터를 가릴 때 카메라를 벽 앞으로 당긴다. 기획 미정")]
        public bool cameraAvoidObstacles = true;

        [Header("넉백 (C-09)")]
        [Tooltip("약한 장애물에 밀릴 때 속도 (m/s)")]
        public float lightPushSpeed = 3f;
        [Tooltip("약하게 밀린 속도가 0으로 줄어드는 시간 (초)")]
        public float lightPushDuration = 0.25f;
        [Tooltip("강한 넉백의 수평 속도 (m/s)")]
        public float heavyKnockbackSpeed = 14f;
        [Tooltip("강한 넉백의 위로 튀는 속도 (m/s)")]
        public float heavyKnockbackUp = 6f;
        [Tooltip("넉백 중 공중 조작 비율 (0~1). 매우 작게 둔다")]
        [Range(0f, 1f)]
        public float airControlDuringKnockback = 0.08f;
        [Tooltip("장애물 속도가 이 값(m/s)을 넘으면 강한 넉백")]
        public float heavySpeedThreshold = 5f;

        [Header("밀기 (C2-09)")]
        [Tooltip("파트너를 밀 수 있는 거리 (m, 몸 중심 사이)")]
        public float pushRange = 1.6f;
        [Tooltip("앞쪽 몇 도 안에 있어야 밀리는지 (좌우 각각)")]
        [Range(10f, 180f)]
        public float pushAngle = 70f;
        [Tooltip("한 번 밀고 다시 밀 수 있기까지 (초)")]
        public float pushCooldown = 1f;
        [Tooltip("밀린 쪽이 뒤로 밀려나는 속도 (m/s). 클수록 멀리 밀린다")]
        public float pushForce = 5f;
        [Tooltip("밀릴 때 위로 살짝 뜨는 속도 (m/s). 0이면 땅에 붙어 미끄러진다")]
        public float pushUp = 3f;

        [Header("물건 밀기 (P18)")]
        [Tooltip("밀기 키를 누른 채 앞으로 걸으면, 몸 앞 이 거리(m) 안의 돌·바위·통나무를 민다")]
        public float objectPushReach = 0.6f;
        [Tooltip("물건을 미는 동안 걷는 속도 (m/s)")]
        public float objectPushWalkSpeed = 1.8f;

        [Header("엎드리기")]
        [Tooltip("엎드린 동안 이동 속도 비율 (0~1). 0.2면 평소 속도(6)의 20% = 1.2m/s. 포복 애니(ProneCrawl_1p2)가 1.2m/s 기준이라 바꾸면 손발이 미끄러져 보인다")]
        [Range(0f, 1f)] public float proneSpeedMultiplier = 0.2f;
        [Tooltip("일어난 뒤 이 시간(초) 동안 엎드린 속도에서 평소 속도로 천천히 돌아온다 (일어나는 애니 동안 미끄러지지 않게)")]
        public float proneStandUpTime = 0.6f;
        [Tooltip("엎드린 동안 몸(충돌) 높이 (m). 서 있을 때는 1.8. 포복 애니 최고점(1.27m)에 맞춘 값 — 틈 높이가 이보다 높아야 기어서 지나간다")]
        public float proneHeight = 1.28f;
        [Tooltip("켜면(기본) 엎드리기 키(C)를 한 번 눌러 엎드리고 다시 눌러 일어난다. 끄면 누르고 있는 동안만 엎드린다")]
        public bool proneToggle = true;

        [Header("절벽 붙잡기 (P18)")]
        [Tooltip("끄면 떨어질 때 절벽 끝을 잡지 않는다")]
        public bool ledgeGrabEnabled = true;
        [Tooltip("몸 앞 몇 m 안의 벽 끝을 잡을 수 있는지")]
        public float ledgeReach = 0.5f;
        [Tooltip("손 높이(머리 근처)보다 이만큼(m) 위에 있는 끝까지 잡는다")]
        public float ledgeGrabAbove = 0.35f;
        [Tooltip("손 높이보다 이만큼(m) 아래에 있는 끝까지 잡는다. 클수록 빨리 떨어질 때도 잘 잡힌다")]
        public float ledgeGrabBelow = 0.6f;
        [Tooltip("매달린 뒤 올라가는 데 걸리는 시간 (초)")]
        public float ledgeClimbTime = 0.45f;
        [Tooltip("손을 놓은 뒤 다시 잡을 수 있기까지 (초)")]
        public float ledgeRegrabCooldown = 0.5f;
        [Tooltip("잡을 수 있는 벽 레이어")]
        public LayerMask ledgeMask = ~0;
        [Tooltip("걷다가·밀려서 절벽 끝에서 떨어지면 방금 밟던 끝에 매달린다")]
        public bool ledgeFallGrab = true;
        [Tooltip("끝 바깥 아래가 이 깊이(m)까지 비어 있어야 '절벽'으로 본다. 계단·턱·낮은 단차에서는 매달리지 않는다")]
        public float ledgeMinDrop = 5f;
        [Tooltip("절벽 끝에서 이 거리(m) 안에서 떨어질 때만 잡는다")]
        public float ledgeFallReach = 1.2f;
        [Tooltip("켜면 점프해서 앞쪽 벽 끝도 잡는다")]
        public bool ledgeJumpGrab = false;
        [Tooltip("켜면 매달린 사람이 혼자 올라가고(W/Space) 놓을(S) 수 있다. 끄면 파트너가 구해 줄 때까지 기다린다")]
        public bool ledgeSelfClimb = false;
        [Tooltip("켜면 매달린 사람이 Space를 눌러 스스로 손을 놓고 떨어질 수 있다 (혼자 올라가기가 켜져 있으면 Space는 올라가기라 무시)")]
        public bool ledgeJumpRelease = true;
        [Tooltip("매달린 파트너를 끌어올리려면 상호작용 키(E)를 몇 번 눌러야 하는지")]
        public int ledgeRescuePresses = 1;
        [Tooltip("매달린 파트너와 이 거리(m) 안에 있어야 끌어올릴 수 있다")]
        public float ledgeRescueRange = 2.2f;
        [Tooltip("0보다 크면 이 시간(초) 동안 아무도 안 구하면 손을 놓고 떨어진다. 0 = 계속 매달려 있음")]
        public float ledgeHangMaxSeconds = 0f;

        [Header("구출 QTE (ui_4.md 1안 맞잡은 원형 링)")]
        [Tooltip("켜면 E로 손을 잡은 뒤 두 사람이 타이밍 맞춰 E를 눌러야 끌어올린다. 한 명이라도 놓치면 떨어진다. 끄면 예전처럼 E 한 번에 끌어올림")]
        public bool ledgeRescueQte = true;
        [Tooltip("손을 잡고 링이 줄어들기 시작할 때까지 (초). 두 화면이 같이 시작하도록 네트워크 여유도 겸한다")]
        public float rescueQteLead = 0.6f;
        [Tooltip("링이 다 줄어드는 시간 (초)")]
        public float rescueQteDuration = 1.6f;
        [Tooltip("성공 구간 가운데 (0~1, 링이 줄어든 비율)")]
        [Range(0.2f, 0.95f)] public float rescueQteTarget = 0.7f;
        [Tooltip("성공 구간 반폭 (0~1). 클수록 쉽다")]
        [Range(0.02f, 0.3f)] public float rescueQteWindow = 0.09f;
        [Tooltip("링이 끝난 뒤 상대 입력을 기다리는 여유 (초, 네트워크 지연)")]
        public float rescueQteGrace = 0.35f;
        [Tooltip("판정 표시를 보여 주는 시간 (초)")]
        public float rescueQteResultHold = 0.9f;
        [Tooltip("구출 기회 횟수. 둘 중 한 명이라도 놓치면 기회 하나를 쓰고, 남아 있으면 손을 놓지 않고 바로 다시 한다. 다 쓰면 떨어진다 (1 = 한 번에 실패)")]
        [Range(1, 5)] public int rescueQteAttempts = 2;
        [Tooltip("실패 표시 뒤 다음 기회가 시작될 때까지 (초)")]
        public float rescueQteRetryDelay = 0.8f;
        [Tooltip("구출 QTE 화면 프리팹 4종. 순서 = 시안 번호 (0: 1안 맞잡은 원형 링, 1: 2안 양방향 합류 슬라이더, 2: 3안 반원 진자, 3: 4안 세로 게이지). 비어 있는 칸은 뽑지 않는다")]
        public GameObject[] rescueQteUis = new GameObject[4];
        [Tooltip("매달린 동료 옆에서 구하는 사람 화면에 뜨는 '[E] 끌어올리기' 안내 프리팹 (UI_RescuePrompt). 비우면 예전 회색 글상자")]
        public GameObject rescuePromptUi;
        [Tooltip("가시 넝쿨 묶임 안내 프리팹 (UI_ThornPrompt). 묶인 사람 '동료를 기다려요' / 구하는 사람 '가시 풀기 [A]⇄[D]'. 비우면 예전 회색 글상자")]
        public GameObject thornPromptUi;
        [Tooltip("상호작용 가능 표시 프리팹 (UI_InteractPrompt). 레버 등이 InteractPrompt.Show를 부르면 그 지점 위에 링+E 키. 비우면 오브젝트별 회색 글자")]
        public GameObject interactPromptUi;
        [Tooltip("줄 활강 화면 안내 프리팹 (UI_ZipRope). 잡는 자리 표시 + 오른쪽 아래 '파트너를 기다리는 중'·'E 놓기'. 비우면 줄 활강의 임시 글자")]
        public GameObject zipRopeUi;
        [Tooltip("줄 활강 주행 화면 프리팹 (UI_ZipRide). 역할 배지·조작 안내·체력 하트·딱따구리 경고·쿨타임·추락")]
        public GameObject zipRideUi;
        [Tooltip("낙석 경사로 화면 프리팹 (UI_Rockfall). 막는 중 게이지·'지금 올라가!'·낙석 예고 '!'·피격 번쩍")]
        public GameObject rockfallUi;
        [Tooltip("매달려 있을 때 '[Space] 놓고 떨어지기' 안내 프리팹 (UI_HangPrompt). 비우면 예전 회색 글상자")]
        public GameObject hangPromptUi;
        [Tooltip("핑 원형 메뉴·찍힌 핑 그림 묶음 (PingSkin). 비우면 그레이박스(OnGUI)로 그린다")]
        public PingSkin pingSkin;
        [Tooltip("일시정지·음성 설정 메뉴 프리팹 (UI_PauseVoice). 씬에 메뉴가 없으면(코스 씬 바로 Play) 로컬 플레이어가 하나 만든다")]
        public GameObject pauseMenuUi;
        [Tooltip("'파트너 재접속 대기 중' 화면 그림 묶음 (PartnerLostSkin, 로비 세트). 비우면 회색 상자")]
        public UI.PartnerLostSkin partnerLostSkin;
        [Tooltip("0 = 채워진 시안 중 무작위. 1~4 = 그 시안만 (테스트용)")]
        [Range(0, 4)] public int rescueQteForceVariant = 0;

        [Header("붙잡기 점프 (P18)")]
        [Tooltip("켜면 발판 끝자락에서, 일반 점프로 발은 못 올라서지만 손은 닿는 건너편 끝에 손 표시가 뜬다. 그때 점프하면 공중에서 그 끝을 붙잡는다 (점프 자체는 일반 점프)")]
        public bool ledgeAssist = true;
        [Tooltip("내 발판 끝이 몸 앞 이 거리(m) 안에 있어야 '끝자락'으로 본다. 클수록 끝에서 조금 멀어도 손 표시가 뜬다")]
        public float ledgeAssistEdgeDistance = 0.6f;
        [Tooltip("건너편 벽을 찾는 최대 수평 거리 (m). 실제로 뜨는지는 점프로 손이 닿는지로 정해진다")]
        public float ledgeAssistRange = 7f;
        [Tooltip("내 발보다 이만큼(m) 위에 있는 끝까지 본다")]
        public float ledgeAssistAbove = 2.5f;
        [Tooltip("내 발보다 이만큼(m) 아래에 있는 끝까지 본다")]
        public float ledgeAssistBelow = 2f;
        [Tooltip("켜면 일반 점프로 발이 올라설 수 있는 곳에는 손 표시를 띄우지 않는다")]
        public bool ledgeAssistOnlyUnreachable = true;
        [Tooltip("붙잡기 점프 전용 손 닿는 거리 보너스 (m). 손 표시가 뜬 점프에서만, 벽에서 이만큼 더 멀리서도 손을 뻗어 붙잡는다. 클수록 먼 절벽도 잡힌다 (일반 점프는 그대로)")]
        public float ledgeAssistExtraReach = 1f;
        [Tooltip("붙잡기 점프용: 앞 절벽 아래가 이 깊이(m)까지 비어 있어야 손 표시가 뜬다. 얕은 구덩이도 잡게 하려면 줄인다 (걷다 떨어질 때 붙잡기는 ledgeMinDrop을 따로 쓴다)")]
        public float ledgeAssistMinDrop = 2.5f;
        [Tooltip("손 표시 프리팹 (LedgeGrabHint)")]
        public GameObject ledgeAssistHint;
        [Tooltip("손 표시를 절벽 끝보다 이만큼(m) 위에 띄운다")]
        public float ledgeAssistHintHeight = 0.5f;

        [Header("돌멩이 줍기·던지기 (P18)")]
        [Tooltip("상호작용 키로 주울 수 있는 거리 (m)")]
        public float pickUpRange = 1.6f;
        [Tooltip("파워 게이지 최대일 때 던지는 속도 (m/s). 클수록 멀리 날아간다")]
        public float throwSpeed = 13f;
        [Tooltip("(더 이상 쓰지 않음 — throwArcAngle로 대체. 시트 호환용으로 남겨 둠)")]
        public float throwUpAngle = 10f;
        [Tooltip("파워 게이지 최소(살짝 눌렀다 뗌)일 때 던지는 속도 (m/s)")]
        public float throwMinSpeed = 5f;
        [Tooltip("던지는 각도 (도, 땅과 수평 기준). 방향은 카메라가 보는 수평 방향. 45에 가까울수록 같은 힘으로 멀리, 크면 높이 뜬다")]
        public float throwArcAngle = 35f;
        [Tooltip("카메라를 위·아래로 돌린 만큼 던지는 각도에 더하는 비율. 0 = 항상 throwArcAngle, 1 = 카메라 각도 그대로, 1.5 = 더 크게")]
        [Range(0f, 3f)] public float throwAimPitchInfluence = 1.5f;
        [Tooltip("이 카메라 각도(도, 위 +, 아래 -)일 때 throwArcAngle로 던진다. 기본 카메라가 17.5도 내려다보므로 -17.5")]
        public float throwAimNeutralPitch = -17.5f;
        [Tooltip("던지는 각도 하한 (도). 카메라를 많이 내려도 이 아래로는 안 던진다")]
        public float throwMinArcAngle = 5f;
        [Tooltip("던지는 각도 상한 (도). 하늘을 봐도 이 위로는 안 던진다")]
        public float throwMaxArcAngle = 75f;
        [Tooltip("파워 게이지가 0에서 최대까지 차는 시간 (초)")]
        public float throwChargeTime = 0.8f;
        [Tooltip("켜면 게이지가 최대에서 다시 내려갔다 올라간다(타이밍 맞춰 떼기). 끄면 최대에서 멈춘다")]
        public bool throwChargePingPong = true;
        [Tooltip("파워 게이지 UI 프리팹 (ThrowPowerGauge)")]
        public GameObject throwPowerGauge;
        [Tooltip("켜면 든 돌이 캐릭터 오른손에 붙어 손을 따라 움직인다. 끄면 아래 carryOffset 자리(머리 위)에 뜬다")]
        public bool carryInHand = true;
        [Tooltip("든 자세(오른손바닥 위)에서 오른손목(hand.R)부터 돌 중심까지 — 빨강(C1). (m, 캐릭터 기준. x 오른쪽, y 위, z 앞). 돌 지름 0.5m 기준")]
        public Vector3 carryHandOffset = new Vector3(0.061f, 0.339f, 0.053f);
        [Tooltip("위와 같음 — 파랑(C2) 든 자세 (한 손바닥 위)")]
        public Vector3 carryHandOffsetBlue = new Vector3(0.071f, 0.308f, 0.088f);
        [Tooltip("던지기 준비(E 누르는 중) 자세에서 오른손목부터 돌 중심까지 — 빨강(C1). 손이 머리 옆, 손바닥 안쪽")]
        public Vector3 throwChargeHandOffset = new Vector3(-0.177f, 0.300f, 0.105f);
        [Tooltip("위와 같음 — 파랑(C2)")]
        public Vector3 throwChargeHandOffsetBlue = new Vector3(-0.074f, 0.314f, 0.096f);
        [Tooltip("든 자세 ↔ 던지기 준비 자세 사이 돌 위치가 바뀌는 시간 (초). 짧으면 돌이 튀어 보인다")]
        public float throwChargeBlendTime = 0.15f;
        [Tooltip("줍는 동안(손이 바닥 근처, 줍기 0.57~1.0초) 오른손목에서 돌을 옮기는 양. 1.0초쯤 위 든 자세 값으로 부드럽게 바뀐다")]
        public Vector3 carryPickUpOffset = new Vector3(-0.23f, -0.08f, 0.05f);
        [Tooltip("켜면 든 돌을 두 손바닥 가운데(아래 두 값)에 얹는다. 끄면(기본, 2026-12-07 KJ) 오른손 한 손 + Carry Hand Offset")]
        public bool carryTwoHands = false;
        [Tooltip("든 자세(두 손바닥 위에 받침): 두 손목 가운데에서 돌 중심을 이만큼 옮긴다 — 빨강(C1). (m, 캐릭터 기준. x 오른쪽, y 위, z 앞). 돌 지름 0.5m 기준")]
        public Vector3 carryTwoHandOffset = new Vector3(0f, 0.20f, 0.17f);
        [Tooltip("위와 같음 — 파랑(C2). 손 높이가 달라 y가 조금 크다")]
        public Vector3 carryTwoHandOffsetBlue = new Vector3(0f, 0.255f, 0.17f);
        [Tooltip("손에 들지 않을 때(carryInHand 끔, 또는 캐릭터 모델 없음) 든 돌의 위치 (캐릭터 기준. x 오른쪽, y 위, z 앞)")]
        public Vector3 carryOffset = new Vector3(0f, 1.9f, 0.1f);

        [Header("묶임·구출 (P18)")]
        [Tooltip("묶인 파트너를 풀어주려면 A/D를 몇 번 번갈아 눌러야 하는지")]
        public int rescuePresses = 10;
        [Tooltip("파트너와 이 거리(m) 안에 있어야 A/D로 풀어줄 수 있다")]
        public float rescueRange = 2.2f;
        [Tooltip("풀린 뒤 다시 묶이지 않는 시간 (초)")]
        public float rescueImmunity = 1.5f;
        [Tooltip("둘 다 묶이면 이 시간(초) 뒤 체크포인트에서 다시 시작한다")]
        public float bothBoundRespawnDelay = 2f;
        [Tooltip("0보다 크면 이 시간(초)이 지나면 혼자서도 풀린다. 0 = 파트너가 풀어줘야만 풀림")]
        public float boundAutoFreeSeconds = 0f;

        [Header("기절 (Stage2 Z7 롤러, 2026-12-04)")]
        [Tooltip("기절한 직후 이 시간(초) 동안은 또 맞아도 처음으로 돌아가지 않는다 (같은 롤러에 연달아 맞는 것 방지)")]
        public float stunHitGrace = 1f;
        [Tooltip("혼자 테스트(오프라인)에서 기절이 저절로 풀리는 시간 (초). 0 = 안 풀림")]
        public float stunOfflineAutoWake = 4f;
        [Tooltip("둘 다 기절하면 이 시간(초) 뒤 둘 다 체크포인트에서 다시 시작한다 (한 명이 먼저 또 맞아 사라져도 나머지도 따라간다)")]
        public float bothStunResetDelay = 0.8f;
        [Tooltip("기절한 동안 머리 위에 도는 별 (없으면 안 보임)")]
        public GameObject stunFx;
        [Tooltip("별 높이 (발에서 m). 캐릭터 머리뼈를 못 찾을 때만 쓴다")]
        public float stunFxHeight = 1.95f;
        [Tooltip("별이 머리를 따라다닐 때 높이 (m). 올리면 별이 머리에서 더 위로 뜬다")]
        public float stunFxHeadGap = 0.62f;
    }
}
