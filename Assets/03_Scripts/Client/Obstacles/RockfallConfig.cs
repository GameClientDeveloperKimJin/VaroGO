using UnityEngine;

namespace VaroGO.Client
{
    // 낙석(한 번에 1개씩 굴러 내려오는 돌) + 버티기 교대 설정값. RockfallZone이 참조한다. 비워 두면 기본값.
    [CreateAssetMenu(menuName = "VaroGO/Rockfall Config", fileName = "RockfallConfig")]
    public class RockfallConfig : ScriptableObject
    {
        [Header("돌 순서 (여러 개가 줄지어 굴러옴)")]
        [Tooltip("(쓰지 않음 — 예전 한 번에 1개일 때 값)")]
        public float nextSpawnDelay = 1.5f;
        [Tooltip("아무도 안 버틸 때 다음 돌 예고까지 간격 (초). 회피 지점 사이를 혼자 달리는 시간보다 짧게 → 혼자서는 못 지나감")]
        public float streamInterval = 3f;
        [Tooltip("두 명이 다 낙석 구간 안(경로 근처)에 있으면 Stream Interval에서 이만큼(초) 줄인다. 예: 5 - 1.5 = 3.5초. 최소 0.5초")]
        public float duoIntervalCut = 1.5f;
        [Tooltip("누가 버티는 동안은 새 돌이 안 떨어진다. 파트너가 버티는 돌을 옆에서 밀어 떨어뜨릴 때마다 이만큼(초) 새 돌이 안 온다 → 줄을 다 비우면 이 틈에 둘이 다음 회피 지점으로. 혼자 놓거나 가드 브레이크로 풀리면 틈이 없다")]
        public float clearGap = 6f;
        [Tooltip("버티는 돌 뒤에 줄 서는 돌 사이 틈 (m)")]
        public float queueGap = 0.4f;
        [Tooltip("예고 시간 (초). 산에서 자갈·먼지가 떨어지고 윗 지점 그림자가 커진 뒤 돌이 떨어진다")]
        public float telegraphDuration = 1.2f;

        [Header("떨어짐 (산 → 윗 지점)")]
        [Tooltip("산에서 윗 지점까지 날아오는 속도 (m/s)")]
        public float fallSpeed = 18f;
        [Tooltip("날아올 때 위로 솟는 높이 (m)")]
        public float fallArc = 3f;

        [Header("굴러 내려옴 (윗 지점 → 아랫 지점)")]
        [Tooltip("길을 따라 굴러 내려오는 속도 (m/s)")]
        public float rockMoveSpeed = 10f;
        [Tooltip("돌 반지름 (m). 2.4 = 지름 4.8m로 점프해도 못 넘는 거대한 돌")]
        public float rockRadius = 2.4f;
        [Tooltip("길 끝(아랫 지점)을 넘은 뒤 앞으로 나가는 최대 거리 (m). 길 끝과 출발 섬 사이 틈 안으로 떨어지게 (틈 폭 − 돌 지름 안쪽)")]
        public float endDropForward = 3f;
        [Tooltip("돌이 빠지는 물 높이 (y)")]
        public float waterY = -12.5f;

        [Header("버티기 (E 홀드)")]
        [Tooltip("최대 버티기 시간 (초). 다 닳으면 가드 브레이크: 돌은 부서지지 않고 다시 굴러가며 버티던 사람을 밀어 내려감 (Push Time 동안)")]
        public float maxHoldDuration = 4f;
        [Tooltip("버티는 동안 돌이 사람을 밀고 내려가는 처음 속도 (m/s). 완전히 멈추지 않는다")]
        public float holdCreepSpeed = 0.4f;
        [Tooltip("밀고 내려가는 속도가 늘어나는 정도 (m/s²). 오래 버틸수록 점점 더 밀림")]
        public float holdCreepAccel = 0.5f;
        [Tooltip("E를 누르고 있을 때 돌을 붙잡는 거리: 돌 겉면에서 몸까지 (m)")]
        public float blockCatchRadius = 2f;
        [Tooltip("버티기 게이지가 이 비율 아래면 돌이 크게 떨리고 경고 (파트너에게 '빨리 숨어!')")]
        [Range(0f, 1f)] public float holdWarnRatio = 0.3f;
        [Tooltip("Space로 비킬 때 옆으로 비키는 거리 (m). E를 떼면 비키지 않고 돌에 밀려 내려간다 (2026-12-09)")]
        public float releaseDodge = 1.2f;
        [Tooltip("Space로 비킨 뒤 돌에 안 맞는 시간 (초)")]
        public float releaseImmunity = 1.2f;
        [Tooltip("붙잡는 순간 돌·막는 사람만 잠깐 멈칫 (초, 게임 시간은 그대로)")]
        public float catchHitStop = 0.05f;

        [Header("옆에서 밀어 떨어뜨리기 (회피 지점에서 E)")]
        [Tooltip("돌 옆에서 E로 밀 수 있는 거리: 돌 겉면에서 몸까지 옆으로 (m)")]
        public float shoveReach = 1.8f;
        [Tooltip("돌과 앞뒤로 이만큼(m) 안에 나란히 있을 때 밀 수 있다 (돌 반지름에 더함)")]
        public float shoveWindow = 0.6f;
        [Tooltip("밀린 돌이 옆으로 나가는 속도 (m/s)")]
        public float pushOffSpeed = 7f;
        [Tooltip("밀린 돌이 내려가던 방향으로 계속 나가는 속도 (m/s)")]
        public float pushOffForward = 2f;

        [Header("맞았을 때 · 가드 브레이크")]
        [Tooltip("맞았다고 보는 거리: 돌 겉면에서 몸 중심까지 (m)")]
        public float impactRadius = 0.7f;
        [Tooltip("굴러오는 돌은 길 폭 전체 + 길 밖 이만큼(m) 허공까지 맞힌다. 길 밖으로 점프해 돌을 흘려보내고 돌아오는 회피 방지 (점프 한 번에 옆으로 약 2.2m 나감)")]
        public float edgeHitMargin = 2.5f;
        [Tooltip("막지 않고 맞으면 돌 앞에 붙어 조작과 상관없이 밀려 내려가는 시간 (초)")]
        public float pushTime = 2f;
        [Tooltip("밀리기가 끝날 때 길 옆으로 튕겨 나가는 힘 (m/s). 돌이 그대로 지나가므로 가까운 가장자리 쪽으로 (길 밖으로 떨어지면 일반 낙사 → 체크포인트에서 다시)")]
        public float knockbackForce = 8f;
        [Tooltip("위로 튀는 힘 (m/s)")]
        public float knockbackUp = 4f;
        [Tooltip("돌에 밀려 길 끝까지 온 사람을 끝 너머(아랫끝 틈)로 밀어내는 앞 속도 (m/s). 너무 크면 틈을 건너뛰어 버린다 (틈 6m)")]
        public float endPushSpeed = 4f;
        [Tooltip("길 끝에서 밀려 나갈 때 위로 뜨는 속도 (m/s)")]
        public float endPushUp = 1f;
        [Tooltip("가드 브레이크로 밀려난 뒤 다시 버티기까지 추가 대기 (초)")]
        public float guardBreakStun = 1f;
        [Tooltip("맞은 뒤 다시 맞지 않는 시간 (초)")]
        public float hitCooldown = 1f;

        [Header("안내 · 켜짐")]
        [Tooltip("굴러오는 돌이 내 앞 이 거리(m) 안으로 오면 '버티기 (E 홀드)' 안내")]
        public float promptDistance = 8f;
        [Tooltip("플레이어가 길 근처(이 거리 m 안)에 오면 낙석 시작")]
        public float activateMargin = 6f;
        [Tooltip("아무도 근처에 없으면 이 시간(초) 뒤 멈춤")]
        public float idleTimeout = 5f;
    }
}
