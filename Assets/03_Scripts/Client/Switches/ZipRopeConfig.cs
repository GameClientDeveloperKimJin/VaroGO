using UnityEngine;

namespace VaroGO.Client
{
    // 줄 활강(짚라인) 설정값. 2인 협동: 속도는 자동, 두 사람이 같은 방향(A/D)을 길게 눌러 밧줄을 옆으로 흔든다(딱따구리 피하기·털어내기).
    // ZipRope가 참조한다. 비워 두면 기본값으로 동작한다.
    [CreateAssetMenu(menuName = "VaroGO/Zipline Config", fileName = "ZipRopeConfig")]
    public class ZipRopeConfig : ScriptableObject
    {
        [Header("이동")]
        [Tooltip("자동 이동 속도 (m/s). 조작 없이 이 속도로 간다")]
        public float baseSpeed = 12f;
        [Tooltip("(쓰지 않음 — 예전 조타수 S 브레이크) 속도 (m/s)")]
        public float brakeSpeed = 4f;
        [Tooltip("(예전 조타수 W 부스트 속도, 지금은 화면 속도 게이지·화각 기준으로만 씀) (m/s)")]
        public float boostSpeed = 18f;
        [Tooltip("속도가 목표 속도로 바뀌는 빠르기 (m/s²)")]
        public float accelRate = 15f;
        [Tooltip("끝에 다가가면 이 감속도(m/s²)로 부드럽게 멈춘다")]
        public float arriveDecel = 9f;

        [Header("좌우 흔들기 (두 사람이 같은 방향 A/D 홀드)")]
        [Tooltip("두 사람이 같은 방향을 누를 때 밧줄이 옆으로 밀리는 거리 (m, 흔들림 1 기준)")]
        public float swingSideOffset = 1.6f;
        [Tooltip("흔들림 1일 때 손잡이가 옆으로 기우는 각도 (도)")]
        public float swingMaxAngle = 35f;
        [Tooltip("한 번 왕복하는 시간 (초). 클수록 천천히 크게 흔들린다 = 길게 눌러야 한다")]
        public float swingPeriod = 2.4f;
        [Tooltip("흔들림이 줄어드는 정도 (0~1). 작을수록 손을 떼도 오래 출렁인다")]
        [Range(0.05f, 1f)] public float swingDamping = 0.35f;
        [Tooltip("한 사람만 누를 때 힘 (0~1). 1 = 혼자서도 끝까지 흔들어 피할 수 있음, 작게 두면 혼자서는 못 피한다. 서로 반대로 누르면 0 (제자리)")]
        [Range(0f, 1f)] public float soloLeanPower = 1f;
        [Tooltip("딱따구리가 밧줄에 닿는 순간 흔들림이 이 값 이상이고, 새가 오는 반대쪽으로 흔들려 있으면 피한다 (0~1)")]
        [Range(0.1f, 1f)] public float dodgeThreshold = 0.6f;
        [Tooltip("새가 정면(좌우 차이 이 거리 m 이하)에서 오면 어느 쪽으로 흔들어도 피한다")]
        public float dodgeAnySideWithin = 0.75f;
        [Tooltip("밧줄에 앉아 갉아먹는 새: 흔들림이 이 값 이상인 시간이 Shake Off Time만큼 쌓이면 떨어져 나간다 (0~1)")]
        [Range(0.1f, 1f)] public float shakeOffThreshold = 0.6f;
        [Tooltip("앉은 새를 털어내는 데 필요한 큰 흔들림 시간 (초)")]
        public float shakeOffTime = 0.6f;

        [Header("방어 · 내구도")]
        [Tooltip("딱따구리가 밧줄을 끝까지 갉아먹은 횟수가 이만큼 되면 끊어져 두 사람 모두 추락. 1 = 한 번 갉아먹히면 바로 추락")]
        public int maxHealth = 1;
        [Tooltip("(쓰지 않음 — 예전 E 쳐내기) 판정 반경 (m)")]
        public float repelRadius = 3.5f;
        [Tooltip("(쓰지 않음 — 예전 E 쳐내기)")]
        public float onlineRepelMargin = 0.12f;
        [Tooltip("(쓰지 않음 — 예전 E 쳐내기) 쿨타임 (초)")]
        public float repelCooldown = 0.6f;
        [Tooltip("(쓰지 않음 — 예전 E 쳐내기) 입력 유예 (초)")]
        public float inputBufferTime = 0.25f;

        [Header("갉아먹힘 · 추락 (Max Health가 2 이상일 때만 경직·무적이 쓰인다)")]
        [Tooltip("갉아먹혔지만 아직 안 끊어졌을 때 경직 시간 (초). 이 동안 속도가 강제로 줄어든다")]
        public float damagedTime = 1.5f;
        [Tooltip("경직 동안 속도 (m/s)")]
        public float damagedSpeed = 3f;
        [Tooltip("피격 뒤 무적 시간 (초). 연속 피격 방지")]
        public float invulnerableTime = 2f;
        [Tooltip("끝까지 이 거리(m) 안(도착 지형 위)이면 딱따구리가 다 갉아먹어도 끊어지지 않는다 (도착했는데 실패하는 일 방지)")]
        public float safeArriveDistance = 5f;
        [Tooltip("추락(실패) 뒤 시작점에서 다시 시작하기까지 (초)")]
        public float failRespawnDelay = 1.2f;
        [Tooltip("추락 뒤 (조작 불가) 물에 닿으면 일반 낙사 → 짚라인 시작점에서 부활. 물에 안 닿은 채 이 시간(초)이 지나거나 땅에 내려앉으면 그 자리에서 낙사 처리 (2026-12-11 KJ)")]
        public float failFallTimeout = 8f;

        [Header("화난 딱따구리")]
        [Tooltip("딱따구리가 도르래에 닿는 지점 (진행도 0~1). 개수만큼 나온다 (최대 8)")]
        public float[] hazardImpactT = { 0.25f, 0.55f, 0.8f };
        [Tooltip("예고 시간 (초). 나뭇가지가 흔들리고 울음소리가 난 뒤 튀어나온다")]
        public float warnTime = 1.5f;
        [Tooltip("튀어나와 도르래까지 날아가 내려앉는 최소 시간 (초)")]
        public float dashTime = 0.9f;
        [Tooltip("날아가는 속도 (m/s). 숨은 자리가 멀면 거리/속도만큼 더 걸린다 (예고 시점도 그만큼 앞당겨짐)")]
        public float dashSpeed = 8f;
        [Tooltip("내려앉은 뒤 밧줄을 갉아먹는 시간 (초). 이 안에 둘이 크게 흔들어 털어내지 못하면 밧줄이 끊어진다")]
        public float gnawTime = 3f;
        [Tooltip("내려앉는 자리: 도르래 기준 (오른쪽, 위, 앞). 도르래 위 — 손잡이를 매단 부분을 갉아먹는다")]
        public Vector3 perchOffset = new Vector3(0f, 0.28f, 0f);
        [Tooltip("숨어 있는 자리: 예상 충돌 지점 기준 (오른쪽, 위, 앞). 자리 오브젝트를 따로 지정하면 그쪽을 쓴다")]
        public Vector3 hazardSpawnOffset = new Vector3(4f, 3f, 2f);
        [Tooltip("털어낼 때 히트스톱 (초). 딱따구리·카메라만 잠깐 멈춘다 (게임 시간은 그대로)")]
        public float repelHitStop = 0.05f;

        [Header("플레이어 노리기 (2026-12-07)")]
        [Tooltip("켜면 딱따구리가 도르래 대신 빨강·파랑 중 한 사람을 노린다 (번갈아). 그 사람 몸이 새가 오는 반대쪽으로 비켜나게 흔들어야 피함. 못 피하면 그 사람 머리에 붙어 쪼고, 둘이 흔들어 털어내지 못하면 추락. 끄면 예전처럼 도르래를 갉아먹음")]
        public bool targetPlayers = true;
        [Tooltip("켜면 딱따구리가 날아오는 동안(붙기 전) 털어낼 방향 칸 강조가 노림당한 사람 화면에만 나온다. 붙은 뒤에는 두 사람 모두 보임. 털어내는 건 파트너 몫이라 기본 끔")]
        public bool onlyTargetSeesDirection = false;
        [Tooltip("(이제 안 씀, 2026-12-11) 예전: 새가 날아오는 가슴 높이. 지금은 처음부터 머리 위(Target Head Height)로 날아온다")]
        public float targetBodyDrop = 0.35f;
        [Tooltip("못 피했을 때 새가 붙는 자리: 그 사람 발밑 기준 위로 (m). 정수리 위 (캐릭터 키 약 1.8m). 2026-12-11 KJ: 1.05(목 높이) → 1.85 — 머리 꼭대기를 쪼아 짚라인 카메라에 잘 보이게")]
        public float targetHeadHeight = 1.85f;
        [Tooltip("플레이어 노리기: 딱따구리는 미리 피할 수 없고 항상 노린 사람 머리에 붙는다. 붙은 뒤 이 시간(초) 안에 털어내야 함 — 화면에 3,2,1 카운트. 못 하면 추락")]
        public float peckCountdown = 3f;
        [Tooltip("켜면 딱따구리가 노린 사람은 노려진 순간(예고)부터 털어낼 때까지 A/D 입력이 막힌다 (파트너가 흔들어야 함). 빨강(왼쪽)이 붙잡히면 오른쪽(D), 파랑(오른쪽)이 붙잡히면 왼쪽(A)으로 크게 흔들어야 털어냄. 오프라인 혼자면 막지 않음")]
        public bool lockPeckedPlayerInput = true;
        [Tooltip("플레이어 노리기: 딱따구리는 한 번에 한 마리만 달려든다. 앞 새가 끝난 뒤 이 시간(초)이 지나야 다음 새가 나온다 (늦어진 새는 그만큼 뒤에 나옴, 도착까지 시간이 모자라면 안 나옴)")]
        public float hazardGap = 1f;
        [Tooltip("2인일 때 한쪽 키만: 빨강(왼쪽 자리)은 A(왼쪽)만, 파랑(오른쪽 자리)은 D(오른쪽)만 누를 수 있다. 빨강이 붙잡히면 D가 필요하니 파랑만, 파랑이 붙잡히면 A가 필요하니 빨강만 털어낼 수 있다. 오프라인 혼자면 둘 다 누름")]
        public bool oneSidePerPlayer = true;
        [Tooltip("플레이어 노리기: 날아오는 시간 최대 (초). 숨은 자리가 멀어도 이 안에 도착한다")]
        public float maxDashTime = 1.5f;
    }
}
