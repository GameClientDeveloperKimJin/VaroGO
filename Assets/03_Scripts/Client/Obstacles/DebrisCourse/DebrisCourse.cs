using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z7 교차 롤러 (사다리꼴 오르막). 누가 오르막에 있으면 꼭대기에서 예고 표시 → 물건 하나를 굴려 보낸다.
    // 크기 0.8~1.7 (20%는 거대 2.5~3), 25%는 튀는 물건, 40%는 비스듬히(예고 원판에 화살표). 모든 물건은 엎드린 사람을 넘어간다. 레드만/블루만 보이는 물건은 칸마다 정해 둔다(RollingDebris의 Visual).
    // 판정 주인(오프라인 = 이 PC, 온라인 = 방장)만 고르고 굴린다. 다른 PC는 공유 상태와 NetworkTransform으로 같은 것을 본다.
    // 출처: 기획자 시제품 Assets/Stage2_Z7/Z7Course.cs (2026-12-02), 좌표는 z +64.
    public class DebrisCourse : MonoBehaviour
    {
        [SerializeField] RollingDebris[] pool = new RollingDebris[0];
        [Tooltip("예고 표시 원판")]
        [SerializeField] Transform warning;
        [Tooltip("누군가 이 z 범위(월드)에 있으면 굴린다")]
        [SerializeField] Vector2 activeZ = new Vector2(294f, 360f);
        [Tooltip("출발 z (월드)")]
        [SerializeField] float spawnZ = 355f;
        [Tooltip("출발 높이 기준 (오르막 꼭대기 바닥)")]
        [SerializeField] float spawnBaseY = 20.4f;
        [Tooltip("예고 원판 높이")]
        [SerializeField] float warningY = 20.45f;
        [Tooltip("이 z보다 내려가면 사라진다 (월드)")]
        [SerializeField] float despawnZ = 297f;
        [Tooltip("굴러가는 줄의 최대 폭 (가운데에서 m, 물건 크기만큼 줄어든다)")]
        [SerializeField] float laneHalfWidth = 3.9f;
        [Tooltip("거대 물건 확률")]
        [SerializeField, Range(0, 1)] float giantChance = 0.2f;
        [Tooltip("튀는 물건 확률")]
        [SerializeField, Range(0, 1)] float hopChance = 0.25f;
        [Tooltip("다음 물건까지 쉬는 시간 범위 (초)")]
        [SerializeField] Vector2 gapSeconds = new Vector2(1.2f, 3.3f);
        [Tooltip("예고 시간: 보통 / 거대 (초)")]
        [SerializeField] float warnSeconds = 1.6f, giantWarnSeconds = 2.5f;
        [Header("대각선 굴림 (5단계 평가 1회차, 사용자 결정 2026-12-02)")]
        [Tooltip("비스듬히 굴러오는 물건 확률")]
        [SerializeField, Range(0, 1)] float diagonalChance = 0.4f;
        [Tooltip("비스듬한 물건의 출발 옆 빠르기 범위 (m/s)")]
        [SerializeField] Vector2 diagonalSpeed = new Vector2(1.2f, 2.6f);
        [Tooltip("예고 원판 위 방향 화살표 (비스듬할 때만 켜짐). 원판 크기가 바뀌므로 원판의 자식이 아니라 따로 둔다")]
        [SerializeField] Transform warningArrow;
        [Tooltip("떠오른 물건이 떨어질 자리 표시 원판 (물건마다 하나씩 복제해서 쓴다)")]
        [SerializeField] Transform landingMarker;

        LocalDebrisCourseState local;
        IDebrisCourseState net;
        bool netResolved;
        double next;
        bool hadState;

        public IDebrisCourseState State
        {
            get
            {
                if (!GameServices.IsOnline) return local ?? (local = new LocalDebrisCourseState());
                if (!netResolved) { netResolved = true; net = GetComponent<IDebrisCourseState>(); }
                return net != null && net.Ready ? net : null;
            }
        }

        public int SpawnCount { get; private set; }
        double Now => GameServices.Clock != null ? GameServices.Clock.Now : 0.0;

        void Awake()
        {
            // 떨어질 자리 표시: 물건마다 하나 (물건은 크기가 바뀌므로 이 오브젝트 아래에 둔다)
            if (landingMarker == null) return;
            landingMarker.gameObject.SetActive(false);
            foreach (var d in pool)
            {
                if (d == null) continue;
                var m = Instantiate(landingMarker, landingMarker.parent);
                m.name = "Landing_" + d.name;
                d.SetLandingMarker(m);
            }
        }

        bool Occupied()
        {
            foreach (var p in PlayerController.All)
            {
                if (p == null || p.IsDead) continue;
                var pos = p.transform.position;
                if (pos.z >= activeZ.x && pos.z < activeZ.y && Mathf.Abs(pos.x) < 14f) return true;
            }
            return false;
        }

        void Update()
        {
            var s = State;
            if (s == null) { if (warning) warning.gameObject.SetActive(false); return; }
            if (!hadState) { hadState = true; next = Now + 1.0; }

            if (s.IsAuthority) Spawn(s);

            // 모든 PC: 공유 상태 반영
            for (int i = 0; i < pool.Length; i++)
            {
                if (pool[i] == null) continue;
                bool on = (s.ActiveMask & (1 << i)) != 0;
                pool[i].ApplyState(on, s.SizeOf(i), (s.HopMask & (1 << i)) != 0, s.IsAuthority);
            }
            bool warn = s.PendingSlot >= 0 && Now < s.WarnUntil;
            if (warning)
            {
                if (warning.gameObject.activeSelf != warn) warning.gameObject.SetActive(warn);
                if (!warn && warningArrow && warningArrow.gameObject.activeSelf) warningArrow.gameObject.SetActive(false);
                if (warn)
                {
                    warning.position = new Vector3(s.PendingLane, warningY, spawnZ);
                    warning.localScale = new Vector3(s.PendingSize * 2f, 0.04f, s.PendingSize * 2f);
                    if (warningArrow)
                    {
                        // 화살표: 굴러갈 방향 (아래쪽 -z + 옆 속도). 원판 크기와 상관없이 같은 크기로
                        bool diag = Mathf.Abs(s.PendingDir) > 0.01f;
                        if (warningArrow.gameObject.activeSelf != diag) warningArrow.gameObject.SetActive(diag);
                        if (diag)
                        {
                            warningArrow.rotation = Quaternion.LookRotation(new Vector3(s.PendingDir, 0f, -4f).normalized, Vector3.up);
                            warningArrow.position = warning.position + Vector3.up * 0.05f;
                        }
                    }
                }
            }
        }

        // 판정 주인만: 시제품 Z7Course.Update와 같은 순서 (예고 → 굴리기 → 쉬기)
        void Spawn(IDebrisCourseState s)
        {
            for (int i = 0; i < pool.Length; i++)
                if (pool[i] != null && (s.ActiveMask & (1 << i)) != 0 && pool[i].ShouldDespawn(despawnZ))
                    s.SetActive(i, false, 1f, false);

            if (!Occupied())
            {
                if (s.PendingSlot >= 0) s.SetPending(-1, 0f, 0f, 0f, 0.0);
                next = Now + 1.0;
                return;
            }
            if (s.PendingSlot < 0 && Now >= next)
            {
                int count = 0;
                for (int i = 0; i < pool.Length; i++) if ((s.ActiveMask & (1 << i)) == 0) count++;
                if (count == 0) return;
                int pick = Random.Range(0, count), slot = -1;
                for (int i = 0; i < pool.Length; i++) if ((s.ActiveMask & (1 << i)) == 0 && pick-- == 0) { slot = i; break; }
                bool giant = Random.value < giantChance;
                float size = giant ? Random.Range(2.5f, 3f) : Random.Range(0.8f, 1.7f);
                float lane = Random.Range(-1f, 1f) * Mathf.Max(0.25f, laneHalfWidth - size);
                pendingHop = Random.value < hopChance;
                // 비스듬히: 가장자리 쪽에서 반대편으로 (벽에 맞고 튕겨 지그재그)
                float dir = 0f;
                if (Random.value < diagonalChance)
                {
                    float sign = Mathf.Abs(lane) > 0.3f ? -Mathf.Sign(lane) : (Random.value < 0.5f ? -1f : 1f);
                    dir = sign * Random.Range(diagonalSpeed.x, diagonalSpeed.y);
                }
                double until = Now + (giant ? giantWarnSeconds : warnSeconds);
                s.SetPending(slot, lane, size, dir, until);
                next = until;
            }
            else if (s.PendingSlot >= 0 && Now >= next)
            {
                int slot = s.PendingSlot;
                float size = s.PendingSize, lane = s.PendingLane;
                pool[slot].AuthorityLaunch(new Vector3(lane, spawnBaseY + size + 0.5f, spawnZ), size, pendingHop, s.PendingDir);
                s.SetActive(slot, true, size, pendingHop);
                s.SetPending(-1, 0f, 0f, 0f, 0.0);
                SpawnCount++;
                next = Now + Random.Range(gapSeconds.x, gapSeconds.y);
            }
        }

        bool pendingHop;
    }
}
