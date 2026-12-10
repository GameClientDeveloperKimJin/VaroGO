using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z7 교차 롤러 (사다리꼴 오르막). 누가 오르막에 있으면 꼭대기에서 예고 표시 → 물건을 하나씩 굴려 보낸다.
    // 2026-12-09 빌드 테스트 피드백: 예고가 3개까지 겹치게 더 자주, 비탈 아래로 빠르기를 주어 출발, 맨 아래 낭떠러지에 떨어지면 사라진다.
    // 2026-12-09 팀 테스트: 거대 롤러(2.5~3)만, 예고·떨어질 자리 표시 없음(showWarnings). 2026-12-10: 무작위 튀기 대신 오르막 턱 2줄에서 튐(ridgeZ). 예고는 롤러 모양 유령(2026-12-04 2차 피드백: 원판·화살표 대신). 모든 물건은 두 사람 모두에게 보인다.
    // 2026-12-11 밸런스: 계속 좌·우·엎드리기로 피하게 — 롤러 7.2×3.8, z 362 출발, 대부분 한쪽 벽에 붙여 출발(sideChance·maxSameSide), 쪽이 바뀌면 최소 switchSeconds 간격, 비스듬히 없음. 엎드려도 닿으면 맞는다(턱에서 튄 롤러 밑만 통과).
    // 판정 주인(오프라인 = 이 PC, 온라인 = 방장)만 고르고 굴린다. 다른 PC는 공유 상태와 NetworkTransform으로 같은 것을 본다.
    // 출처: 기획자 시제품 Assets/Stage2_Z7/Z7Course.cs (2026-12-02), 좌표는 z +64.
    public class DebrisCourse : MonoBehaviour
    {
        [SerializeField] RollingDebris[] pool = new RollingDebris[0];
        [Tooltip("출발 예고: 롤러 모양 유령 (Ghost_Body 아래 롤러 메시 + Footprint 바닥 그림자). 떨어질 자리 표시와 같은 구조")]
        [SerializeField] Transform warning;
        [Tooltip("누군가 이 z 범위(월드)에 있으면 굴린다")]
        [SerializeField] Vector2 activeZ = new Vector2(306.4f, 374.4f);
        [Tooltip("출발 z (월드). 2026-12-11 사용자 결정: 369.4 → 362 (통로가 10m인 곳. 꼭대기는 8.5m로 좁아 7.2m 롤러가 벽 쪽에 붙지 못했다)")]
        [SerializeField] float spawnZ = 362f;
        [Tooltip("출발 높이 기준 (오르막 꼭대기 바닥)")]
        [SerializeField] float spawnBaseY = 20.27f;
        [Tooltip("예고 바닥 높이 (아래로 쏜 광선이 바닥을 못 찾을 때)")]
        [SerializeField] float warningY = 20.32f;
        [Tooltip("이 z보다 내려가면 사라진다 (월드)")]
        [SerializeField] float despawnZ = 304.4f;
        [Tooltip("굴러가는 줄의 최대 폭 (가운데에서 m). 롤러 양 끝이 이 안에 들어오게 출발 자리를 정한다.\n2026-12-11 밸런스: 3.9 → 4.95 (출발 자리 z 362 통로 반폭 5, 7.2m 롤러가 ±1.35까지 벽에 붙음)")]
        [SerializeField] float laneHalfWidth = 4.95f;
        [Tooltip("롤러 가로 길이 (m, 통로를 가로지르는 축). 굵기(지름)와 따로 정한다. 0이면 굵기 × 1.8.\n2026-12-11 사용자 결정: 8.4 → 7.5 → 7.2 (통로 10m에 2.8m 남음)")]
        [SerializeField] float rollerLength = 7.2f;
        [Tooltip("거대 롤러 굵기(지름, m) 범위. 2026-12-11 사용자 결정: 3.8 고정 (전: 3.5, 그 전: 2.5~3 무작위)")]
        [SerializeField] Vector2 giantSize = new Vector2(3.8f, 3.8f);
        [Tooltip("롤러 무게 (kg). 0이면 굵기로 계산(35 × 굵기³). 2026-12-11: 1500 → 1700 (7.2m·3.8m로 커진 만큼 같은 밀도)")]
        [SerializeField] float rollerMass = 1700f;
        [Tooltip("거대 물건 확률")]
        [SerializeField, Range(0, 1)] float giantChance = 1f; // 2026-12-09 팀 테스트: 큰 롤러만 (0.2 → 1)
        [Tooltip("튀는 물건 확률 (튀는 물리 재질로 아무 데서나 튐). 2026-12-10 팀 테스트: 무작위 튀기 뺌 → 0, 대신 오르막 턱에서 튄다")]
        [SerializeField, Range(0, 1)] float hopChance = 0f;
        [Tooltip("다음 물건까지 쉬는 시간 범위 (초). 2026-12-11 사용자 요청: 롤러를 더 많이 → 1.6~2.6 → 1.0~1.6 (반대쪽으로 옮겨야 할 땐 switchSeconds가 최소로 보장)")]
        [SerializeField] Vector2 gapSeconds = new Vector2(1.0f, 1.6f);
        [Tooltip("동시에 떠 있을 수 있는 예고 수 (1~3). 2026-12-09 팀 테스트: 큰 롤러 2~3개가 이어 오게 2 → 3")]
        [SerializeField, Range(1, DebrisPending.Max)] int maxPending = 3;
        [Tooltip("출발 예고 유령·떨어질 자리 표시를 보일까. 2026-12-09 팀 테스트: 전조 없앰 (예고 시간은 출발 대기로 그대로 남는다)")]
        [SerializeField] bool showWarnings;
        [Tooltip("예고 시간: 보통 / 거대 (초). 2026-12-11 사용자 결정: 둘 다 0.5 (전: 1.6 / 2.5)")]
        [SerializeField] float warnSeconds = 0.5f, giantWarnSeconds = 0.5f;
        [Header("대각선 굴림 (5단계 평가 1회차, 사용자 결정 2026-12-02)")]
        [Tooltip("비스듬히 굴러오는 물건 확률. 2026-12-11 사용자 결정: 0 (긴 롤러는 옆으로 미끄러지면 바닥 마찰로 3m 안에 멈춰 효과가 없었다)")]
        [SerializeField, Range(0, 1)] float diagonalChance = 0f;
        [Tooltip("비스듬한 물건의 출발 옆 빠르기 범위 (m/s)")]
        [SerializeField] Vector2 diagonalSpeed = new Vector2(1.2f, 2.6f);
        [Header("출발 자리 고르기 (2026-12-11 사용자 결정: 계속 좌·우·엎드리기로 피하게)")]
        [Tooltip("롤러가 왼쪽 또는 오른쪽 벽에 붙어 출발할 확률. 붙은 쪽은 사람이 못 지나가고 반대쪽만 열린다.\n나머지는 가운데로 출발 (양쪽 벽 옆이 다 열림 = 숨 돌리는 롤러)")]
        [SerializeField, Range(0, 1)] float sideChance = 0.7f;
        [Tooltip("벽에 붙는 롤러가 같은 쪽으로 연달아 나올 수 있는 최대 횟수. 2면 세 번째는 반드시 반대쪽 (한쪽 벽에 붙어 버티지 못하게)")]
        [SerializeField, Min(1)] int maxSameSide = 2;        [Tooltip("앞 롤러와 반대쪽에 붙는 롤러는 앞 롤러보다 최소 이 시간(초) 뒤에 출발 준비를 시작한다 (반대편으로 건너갈 시간 보장)")]
        [SerializeField] float switchSeconds = 1.4f;
        [Tooltip("출발 자리 바로 아래 이 거리(m) 안에 사람이 있으면, 롤러를 그 사람 반대쪽 벽에 붙여 출발시킨다.\n출발 자리 근처에서는 롤러가 갑자기 나타나 피할 틈이 없어서 (2026-12-11 밸런스 측정). 0이면 끔")]
        [SerializeField] float spawnClearance = 8f;
        [Tooltip("떠오른 물건이 떨어질 자리 표시 유령 (물건마다 하나씩 복제해서 쓴다)")]
        [SerializeField] Transform landingMarker;

        [Header("출발 빠르기·끝 처리 (2026-12-09 빌드 테스트 피드백)")]
        [Tooltip("출발할 때 비탈 아래쪽으로 주는 빠르기 범위 (m/s). 0이면 가만히 놓고 중력으로만 굴린다")]
        [SerializeField] Vector2 launchSpeed = new Vector2(3f, 5f);
        [Tooltip("굴러가는 목표 빠르기 범위 (m/s). 이보다 느리면 비탈 아래로 밀어 준다. 0이면 중력으로만 (약 7m/s)")]
        [SerializeField] Vector2 rollSpeed = new Vector2(8f, 11f);
        [Tooltip("오르막 기울기 (z 1m당 높이 m). 출발·굴림 빠르기 방향에 쓴다")]
        [SerializeField] float slope = 0.2f;
        [Tooltip("이 높이(월드 y)보다 내려가면 사라진다 (오르막 아래 낭떠러지에 떨어진 물건)")]
        [SerializeField] float despawnY = 5.35f;
        [Tooltip("오르막 아래 낭떠러지의 z 범위 (월드). 물건이 이 위에 오면 곧장 떨어진다")]
        [SerializeField] Vector2 pitZ = new Vector2(309.4f, 312.4f);

        [Header("오르막 가로 턱 (2026-12-10 팀 테스트, 사용자 결정)")]
        [Tooltip("턱이 있는 z (월드). 물건 앞면이 여기 닿으면 한 번 튀어 오른다 (판정 주인 PC 물리 → 다른 PC는 위치를 받아 같게 보임)")]
        [SerializeField] float[] ridgeZ = { 332.4f, 352.4f };
        [Tooltip("턱에서 튀는 높이 (m, 비탈 바닥에서 물건 아랫면까지 가장 높을 때). 2.2면 턱 뒤에 선 사람(키 1.8) 머리 위로 넘어갈 때가 있다")]
        [SerializeField] float ridgeHopHeight = 2.2f;
        [Tooltip("턱 충돌체. 물건은 이것과 부딪히지 않는다 (걸려서 멈추거나 들쭉날쭉 튀지 않게). 사람은 걸어서 넘는다")]
        [SerializeField] Collider[] ridges = new Collider[0];

        LocalDebrisCourseState local;
        IDebrisCourseState net;
        bool netResolved;
        double next;
        bool hadState;
        int nextSide;           // 판정 주인: 다음 롤러가 붙을 쪽 (-1 왼쪽, 0 가운데, 1 오른쪽). 미리 정해 두고 쉬는 시간에 반영
        int lastSide, sameSideRun; // 마지막으로 벽에 붙은 쪽과 연달아 나온 횟수
        Transform[] warnings = new Transform[0];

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
        Vector3 Downhill => new Vector3(0f, -slope, -1f).normalized;
        double Now => GameServices.Clock != null ? GameServices.Clock.Now : 0.0;

        void Awake()
        {
            foreach (var d in pool) if (d != null) { d.SetCourse(pitZ.x, pitZ.y, Downhill); d.SetRidges(ridgeZ, ridgeHopHeight, ridges); d.SetLength(rollerLength, rollerMass); }
            // 출발 예고 유령: 예고 칸마다 하나 (첫 칸은 원본, 나머지는 복제)
            if (!showWarnings)
            {
                if (warning != null) warning.gameObject.SetActive(false);
                if (landingMarker != null) landingMarker.gameObject.SetActive(false);
                return;
            }
            if (warning != null)
            {
                warning.gameObject.SetActive(false);
                warnings = new Transform[DebrisPending.Max];
                warnings[0] = warning;
                for (int i = 1; i < warnings.Length; i++)
                {
                    warnings[i] = Instantiate(warning, warning.parent);
                    warnings[i].name = warning.name + "_" + i;
                }
            }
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

        void HideWarnings()
        {
            foreach (var w in warnings) if (w != null && w.gameObject.activeSelf) w.gameObject.SetActive(false);
        }

        void Update()
        {
            var s = State;
            if (s == null) { HideWarnings(); return; }
            if (!hadState) { hadState = true; next = Now + 1.0; nextSide = PickSide(); }

            if (s.IsAuthority) Spawn(s);

            // 모든 PC: 공유 상태 반영
            for (int i = 0; i < pool.Length; i++)
            {
                if (pool[i] == null) continue;
                bool on = (s.ActiveMask & (1 << i)) != 0;
                pool[i].ApplyState(on, s.SizeOf(i), (s.HopMask & (1 << i)) != 0, s.IsAuthority);
            }
            for (int i = 0; i < warnings.Length; i++)
            {
                var w = warnings[i];
                if (w == null) continue;
                bool warn = s.PendingSlotOf(i) >= 0 && Now < s.WarnUntilOf(i);
                if (w.gameObject.activeSelf != warn) w.gameObject.SetActive(warn);
                if (!warn) continue;
                // 롤러가 놓일 자리 바로 아래 바닥에, 출발 때 축 방향(월드 X) 그대로
                float size = s.PendingSizeOf(i);
                var top = new Vector3(s.PendingLaneOf(i), spawnBaseY + size + 0.5f, spawnZ);
                Vector3 ground = new Vector3(top.x, warningY, top.z), normal = Vector3.up;
                if (Physics.Raycast(top, Vector3.down, out var hit, size + 4f, ~0, QueryTriggerInteraction.Ignore)
                    && hit.collider.GetComponentInParent<PlayerController>() == null && hit.collider.GetComponentInParent<RollingDebris>() == null)
                { ground = hit.point; normal = hit.normal; }
                RollingDebris.PlaceGhost(w, ground, normal, Vector3.right, size, rollerLength);
            }
        }

        float GiantSize => Mathf.Min(giantSize.x, giantSize.y);

        // 판정 주인만: 예고는 gapSeconds마다 하나씩 시작해 겹치고(최대 DebrisPending.Max), 각 예고는 자기 시간이 끝나면 굴린다
        void Spawn(IDebrisCourseState s)
        {
            for (int i = 0; i < pool.Length; i++)
                if (pool[i] != null && (s.ActiveMask & (1 << i)) != 0 && pool[i].ShouldDespawn(despawnZ, despawnY))
                    s.SetActive(i, false, 1f, false);

            if (!Occupied())
            {
                for (int i = 0; i < DebrisPending.Max; i++)
                    if (s.PendingSlotOf(i) >= 0) s.SetPending(i, -1, 0f, 0f, 0f, false, 0.0);
                next = Now + 1.0;
                return;
            }

            // 예고가 끝난 칸 → 굴리기
            for (int i = 0; i < DebrisPending.Max; i++)
            {
                int slot = s.PendingSlotOf(i);
                if (slot < 0 || Now < s.WarnUntilOf(i)) continue;
                float size = s.PendingSizeOf(i), lane = s.PendingLaneOf(i);
                bool hop = s.PendingHopOf(i);
                if (slot < pool.Length && pool[slot] != null)
                {
                    // 비탈 아래 방향 빠르기 + 비스듬한 물건의 옆 빠르기
                    float down = Random.Range(launchSpeed.x, launchSpeed.y);
                    var velocity = Downhill * down + Vector3.right * s.PendingDirOf(i);
                    pool[slot].AuthorityLaunch(new Vector3(lane, spawnBaseY + size + 0.5f, spawnZ), size, hop, velocity, Random.Range(rollSpeed.x, rollSpeed.y));
                    s.SetActive(slot, true, size, hop);
                    SpawnCount++;
                }
                s.SetPending(i, -1, 0f, 0f, 0f, false, 0.0);
            }

            // 새 예고 시작
            if (Now < next) return;
            int free = -1, used = 0, pendingCount = 0; bool giantPending = false;
            for (int i = 0; i < DebrisPending.Max; i++)
            {
                int ps = s.PendingSlotOf(i);
                if (ps < 0) { if (free < 0) free = i; continue; }
                pendingCount++;
                used |= 1 << ps;
                if (s.PendingSizeOf(i) >= GiantSize) giantPending = true;
            }
            int busy = s.ActiveMask | used, count = 0;
            for (int i = 0; i < pool.Length; i++) if (pool[i] != null && (busy & (1 << i)) == 0) count++;
            if (free < 0 || pendingCount >= maxPending || count == 0) { next = Now + 0.2; return; }

            int pick = Random.Range(0, count), chosen = -1;
            for (int i = 0; i < pool.Length; i++) if (pool[i] != null && (busy & (1 << i)) == 0 && pick-- == 0) { chosen = i; break; }
            bool giant = giantChance >= 1f || (!giantPending && Random.value < giantChance); // 섞일 때만 거대 예고는 동시에 하나까지
            float newSize = giant ? Random.Range(giantSize.x, giantSize.y) : Random.Range(0.8f, 1.7f);
            int guard = AwayFromNearSpawn();
            if (guard != 0) nextSide = guard;
            if (!TryPickLane(s, newSize, nextSide, out float newLane)) { next = Now + 0.2; return; }
            bool newHop = Random.value < hopChance;
            // 비스듬히: 가장자리 쪽에서 반대편으로 (벽에 맞고 튕겨 지그재그)
            float dir = 0f;
            if (guard == 0 && Random.value < diagonalChance) // 출발 자리 근처에 사람이 있으면 똑바로만 (그 사람 쪽으로 밀려오지 않게)
            {
                float sign = Mathf.Abs(newLane) > 0.3f ? -Mathf.Sign(newLane) : (Random.value < 0.5f ? -1f : 1f);
                dir = sign * Random.Range(diagonalSpeed.x, diagonalSpeed.y);
            }            s.SetPending(free, chosen, newLane, newSize, dir, newHop, Now + (giant ? giantWarnSeconds : warnSeconds));
            if (nextSide != 0) { sameSideRun = nextSide == lastSide ? sameSideRun + 1 : 1; lastSide = nextSide; }
            nextSide = PickSide();
            // 반대쪽으로 붙는 다음 롤러는 건너갈 시간을 보장
            float gap = Random.Range(gapSeconds.x, gapSeconds.y);
            if (nextSide != 0 && lastSide != 0 && nextSide != lastSide) gap = Mathf.Max(gap, switchSeconds);
            next = Now + gap;
        }

        // 출발 자리 바로 아래에 있는 사람(가장 가까운 한 명)의 반대쪽 (-1/1). 없으면 0
        int AwayFromNearSpawn()
        {
            if (spawnClearance <= 0f) return 0;
            float bestDz = float.MaxValue, x = 0f;
            foreach (var p in PlayerController.All)
            {
                if (p == null || p.IsDead) continue;
                var pos = p.transform.position;
                float dz = spawnZ - pos.z;
                if (dz < -4f || dz > spawnClearance || Mathf.Abs(pos.x) > 14f || dz >= bestDz) continue;
                bestDz = dz; x = pos.x;
            }
            return bestDz == float.MaxValue ? 0 : (x >= 0f ? -1 : 1);
        }

        // 다음 롤러가 붙을 쪽: sideChance로 벽(왼/오른쪽 반반), 아니면 가운데. 같은 쪽이 maxSameSide번 넘게 이어지지 않게
        int PickSide()
        {
            if (Random.value >= sideChance) return 0;
            int side = Random.value < 0.5f ? -1 : 1;
            if (side == lastSide && sameSideRun >= maxSameSide) side = -side;
            return side;
        }

        // 다른 예고·방금 출발해 아직 꼭대기 근처에 있는 물건과 겹치지 않는 줄을 고른다 (몇 번 해 보고 없으면 false)
        // 줄 고르기에 쓰는 가로 폭: 길이를 정했으면 그 길이, 아니면 예전처럼 크기
        float LaneWidth(float size) => rollerLength > 0f ? rollerLength : size;

        bool TryPickLane(IDebrisCourseState s, float size, int side, out float lane)
        {
            // 길이를 정했으면 양 끝이 laneHalfWidth를 넘지 않는 만큼만 옆으로 (7.2m, 4.6이면 ±1.0)
            float half = rollerLength > 0f ? Mathf.Max(0f, laneHalfWidth - rollerLength * 0.5f) : Mathf.Max(0.25f, laneHalfWidth - size);
            float width = LaneWidth(size);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                // 벽에 붙음: 끝까지 붙이되 조금 흔들기, 가운데: ±0.2 안
                lane = side != 0 ? side * half * Random.Range(0.92f, 1f) : Random.Range(-1f, 1f) * Mathf.Min(0.2f, half);
                bool clash = false;
                for (int i = 0; i < DebrisPending.Max && !clash; i++)
                    if (s.PendingSlotOf(i) >= 0 && Mathf.Abs(s.PendingLaneOf(i) - lane) < (LaneWidth(s.PendingSizeOf(i)) + width) * 0.5f + 0.3f) clash = true;
                for (int i = 0; i < pool.Length && !clash; i++)
                {
                    if (pool[i] == null || (s.ActiveMask & (1 << i)) == 0) continue;
                    var p = pool[i].transform.position;
                    float other = s.SizeOf(i);
                    if (p.z > spawnZ - (other + size) && Mathf.Abs(p.x - lane) < (LaneWidth(other) + width) * 0.5f + 0.3f) clash = true;
                }
                if (!clash) return true;
            }
            lane = 0f;
            return false;
        }
    }
}
