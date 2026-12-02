using UnityEngine;

namespace VaroGO.Client
{
    // 줄 활강(짚라인) 설정값. 2인 협동: 조타수(먼저 잡은 사람, W 부스트 / S 브레이크) + 방어수(나중에 잡은 사람, E·Space 쳐내기).
    // ZipRope가 참조한다. 비워 두면 기본값으로 동작한다.
    [CreateAssetMenu(menuName = "VaroGO/Zipline Config", fileName = "ZipRopeConfig")]
    public class ZipRopeConfig : ScriptableObject
    {
        [Header("이동")]
        [Tooltip("기본 자동 이동 속도 (m/s)")]
        public float baseSpeed = 12f;
        [Tooltip("조타수가 S(브레이크)를 누르는 동안 속도 (m/s)")]
        public float brakeSpeed = 4f;
        [Tooltip("조타수가 W(부스트)를 누르는 동안 속도 (m/s)")]
        public float boostSpeed = 18f;
        [Tooltip("속도가 목표 속도로 바뀌는 빠르기 (m/s²)")]
        public float accelRate = 15f;
        [Tooltip("끝에 다가가면 이 감속도(m/s²)로 부드럽게 멈춘다")]
        public float arriveDecel = 9f;

        [Header("방어 · 내구도")]
        [Tooltip("딱따구리가 밧줄을 끝까지 갉아먹은 횟수가 이만큼 되면 끊어져 두 사람 모두 추락. 1 = 한 번 갉아먹히면 바로 추락")]
        public int maxHealth = 1;
        [Tooltip("방어수 쳐내기 판정 반경 (m). 손잡이 기준")]
        public float repelRadius = 3.5f;
        [Tooltip("온라인에서 판정 반경 추가 여유 (0.12 = 12%). 네트워크 지연 보정")]
        public float onlineRepelMargin = 0.12f;
        [Tooltip("쳐내기 쿨타임 (초)")]
        public float repelCooldown = 0.6f;
        [Tooltip("쳐내기 입력 유예 (초). 누른 뒤 이 시간 안에 딱따구리가 반경에 들어오면 격퇴")]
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

        [Header("화난 딱따구리")]
        [Tooltip("딱따구리가 도르래에 닿는 지점 (진행도 0~1). 개수만큼 나온다 (최대 8)")]
        public float[] hazardImpactT = { 0.25f, 0.55f, 0.8f };
        [Tooltip("예고 시간 (초). 나뭇가지가 흔들리고 울음소리가 난 뒤 튀어나온다")]
        public float warnTime = 1.5f;
        [Tooltip("튀어나와 도르래까지 날아가 내려앉는 최소 시간 (초)")]
        public float dashTime = 0.9f;
        [Tooltip("날아가는 속도 (m/s). 숨은 자리가 멀면 거리/속도만큼 더 걸린다 (예고 시점도 그만큼 앞당겨짐)")]
        public float dashSpeed = 8f;
        [Tooltip("내려앉은 뒤 밧줄을 갉아먹는 시간 (초). 이 안에 방어수가 쫓아내지 못하면 밧줄이 끊어진다")]
        public float gnawTime = 3f;
        [Tooltip("내려앉는 자리: 도르래 기준 (오른쪽, 위, 앞). 도르래 위 — 손잡이를 매단 부분을 갉아먹는다")]
        public Vector3 perchOffset = new Vector3(0f, 0.28f, 0f);
        [Tooltip("숨어 있는 자리: 예상 충돌 지점 기준 (오른쪽, 위, 앞). 자리 오브젝트를 따로 지정하면 그쪽을 쓴다")]
        public Vector3 hazardSpawnOffset = new Vector3(4f, 3f, 2f);
        [Tooltip("격퇴 히트스톱 (초). 딱따구리·카메라만 잠깐 멈춘다 (게임 시간은 그대로)")]
        public float repelHitStop = 0.05f;
    }
}
