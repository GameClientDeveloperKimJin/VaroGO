using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // C-10 / C2-05: 트리거 영역. 로컬 플레이어가 지나가면 ICheckpointState에 내 역할 도착을 알린다.
    // 두 역할이 모두 도착하면 둘의 공용 부활 지점이 된다 (오프라인은 혼자 도착 = 활성).
    // 표시: 대기 / 한 명 도착(반 점등) / 활성
    [RequireComponent(typeof(Collider))]
    public class Checkpoint : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        [Tooltip("코스 순서. 0, 1, 2… 로 늘려가며 준다. 더 큰 값이 활성되면 작은 값은 다시 저장되지 않는다")]
        [SerializeField] int order;
        [Tooltip("부활 위치·방향. 비어 있으면 이 오브젝트 위치")]
        [SerializeField] Transform spawnPoint;
        [Tooltip("부활 위치를 Spawn Point(예: 선돌) 둘레 이 거리(m) 안의 빈자리로 비켜 잡는다. 돌 같은 충돌체에 끼지 않게. 0이면 Spawn Point 그대로")]
        [SerializeField, Min(0f)] float spawnNear = 3f;
        [Tooltip("Spawn Point(선돌) 둘레 이 거리(m) 안에 들어와도 도착으로 친다. 판정 상자 가장자리에 놓인 돌 옆에 서도 체크포인트가 되게 (2026-12-11 KJ: 돌 옆에 둘 다 섰는데 안 켜지던 문제). 0이면 상자만")]
        [SerializeField, Min(0f)] float stoneReachRadius = 6f;
        [Tooltip("상태 색을 바꿀 Renderer. 비어 있으면 자식에서 찾는다")]
        [SerializeField] Renderer indicator;
        [Tooltip("아무도 안 밟았을 때 색")]
        [SerializeField] Color idleColor = new Color(0.45f, 0.45f, 0.45f);
        [Tooltip("한 명만 밟았을 때 색 (반 점등)")]
        [SerializeField] Color halfColor = new Color(0.9f, 0.75f, 0.2f);
        [Tooltip("둘 다 밟아 저장됐을 때 색")]
        [SerializeField] Color activeColor = new Color(0.3f, 1f, 0.4f);

        static readonly List<Checkpoint> all = new List<Checkpoint>();

        ICheckpointState subscribed;
        MaterialPropertyBlock block;

        public int Order => order;
        public Transform SpawnPoint => spawnPoint != null ? spawnPoint : transform;

        // 이 체크포인트에서 누가 부활했을 때 (그 플레이어의 PC에서만 불린다). 연출(돌 문양 반짝임 등)용
        public static event System.Action<Checkpoint, PlayerController> PlayerRespawnedHere;
        public void NotifyRespawned(PlayerController player) => PlayerRespawnedHere?.Invoke(this, player);

        // 캐릭터 몸 크기 (빈자리 검사용)
        const float BodyRadius = 0.45f, BodyHeight = 1.8f, Clearance = 1.0f;

        // 실제로 내려놓을 위치·방향. Spawn Point가 돌처럼 충돌체가 있는 물체면 그 둘레 spawnNear(m) 안의 빈자리를 고른다.
        // 방향은 섬 안쪽(이 체크포인트 판정 상자 중심 쪽)을 우선하고, 두 역할은 좌우로 갈라 서로 겹치지 않게 한다
        public Pose GetSpawnPose(PlayerRole role)
        {
            // 파랑은 빨강 자리와 겹치지 않게 (빨강 자리를 먼저 구해 피한다)
            if (role == PlayerRole.B_Blue) return ComputeSpawnPose(role, ComputeSpawnPose(PlayerRole.A_Red, null).position);
            return ComputeSpawnPose(role, null);
        }

        const float PartnerGap = 1.3f;

        Pose ComputeSpawnPose(PlayerRole role, Vector3? avoid)
        {
            Transform sp = SpawnPoint;
            Vector3 center = sp.position;
            if (spawnNear <= 0f || sp == transform) return new Pose(center, sp.rotation);

            float radius = 0f;
            foreach (var col in sp.GetComponentsInChildren<Collider>())
            {
                if (col.isTrigger) continue;
                var e = col.bounds.extents;
                radius = Mathf.Max(radius, Mathf.Max(e.x, e.z));
            }
            foreach (var r in sp.GetComponentsInChildren<Renderer>())
            {
                var e = r.bounds.extents;
                radius = Mathf.Max(radius, Mathf.Max(e.x, e.z));
            }
            float dist = Mathf.Clamp(radius + Clearance, 1.2f, spawnNear);

            Vector3 baseDir = Vector3.ProjectOnPlane(transform.position - center, Vector3.up);
            if (baseDir.sqrMagnitude < 0.25f) baseDir = Vector3.ProjectOnPlane(sp.forward, Vector3.up);
            if (baseDir.sqrMagnitude < 0.0001f) baseDir = Vector3.forward;
            baseDir.Normalize();

            // 기준 높이 = 돌이 서 있는 땅 (돌 원점이 땅에 묻혀 있어도 맞게)
            float top = center.y;
            foreach (var col in sp.GetComponentsInChildren<Collider>())
                if (!col.isTrigger) top = Mathf.Max(top, col.bounds.max.y);
            foreach (var r in sp.GetComponentsInChildren<Renderer>())
                top = Mathf.Max(top, r.bounds.max.y);
            float baseY = GroundY(center, top, sp, top - 1f, center.y);

            float side = role == PlayerRole.A_Red ? -35f : role == PlayerRole.B_Blue ? 35f : 0f;
            // 기본 자리부터, 막혀 있으면 같은 쪽으로 돌아가며 찾는다
            for (int i = 0; i < 12; i++)
            {
                float step = (i + 1) / 2 * 30f * (i % 2 == 0 ? 1f : -1f);
                if (side < 0f) step = -step;
                Vector3 dir = Quaternion.Euler(0f, side + step, 0f) * baseDir;
                if (TryGround(center + dir * dist, sp, baseY, out Vector3 pos) && FarFrom(pos, avoid))
                    return new Pose(pos, Quaternion.LookRotation(dir));
            }
            // 돌 둘레가 막혀 있으면 조금 더 멀리 (spawnNear + 2m까지)
            for (int i = 0; i < 12; i++)
            {
                Vector3 dir = Quaternion.Euler(0f, side + i * 30f, 0f) * baseDir;
                if (TryGround(center + dir * (spawnNear + 2f), sp, baseY, out Vector3 pos) && FarFrom(pos, avoid))
                    return new Pose(pos, Quaternion.LookRotation(dir));
            }
            // 그래도 없으면 체크포인트(섬) 가운데 땅
            Vector3 mid = transform.position;
            float midY = GroundY(mid, Mathf.Max(top, mid.y) + 2f, sp, float.PositiveInfinity, float.NaN);
            if (!float.IsNaN(midY)) return new Pose(new Vector3(mid.x, midY + 0.05f, mid.z), Quaternion.LookRotation(baseDir));
            return new Pose(new Vector3(center.x, top + 0.05f, center.z), Quaternion.LookRotation(baseDir));
        }

        // 위에서 아래로 쏴서 돌이 아닌 땅 중 가장 높은 곳. 단 below보다 낮은 것만 (돌 꼭대기 근처에 걸친 옆 바위·나무는 제외). 못 찾으면 fallback
        static float GroundY(Vector3 at, float fromY, Transform stone, float below, float fallback)
        {
            var hits = Physics.RaycastAll(new Vector3(at.x, fromY + 1f, at.z), Vector3.down, fromY - at.y + 12f, ~0, QueryTriggerInteraction.Ignore);
            bool any = false; float best = 0f;
            foreach (var h in hits)
            {
                if (h.collider.transform.IsChildOf(stone) || h.point.y >= below) continue;
                if (!any || h.point.y > best) { best = h.point.y; any = true; }
            }
            return any ? best : fallback;
        }

        static bool FarFrom(Vector3 p, Vector3? avoid)
            => !avoid.HasValue || Vector3.Distance(p, avoid.Value) >= PartnerGap;

        static bool TryGround(Vector3 at, Transform stone, float baseY, out Vector3 pos)
        {
            pos = at;
            if (!Physics.Raycast(at + Vector3.up * 4f, Vector3.down, out RaycastHit hit, 9f, ~0, QueryTriggerInteraction.Ignore)) return false;
            if (hit.collider.transform.IsChildOf(stone)) return false;          // 돌 위
            if (Mathf.Abs(hit.point.y - baseY) > 2f) return false;               // 절벽 아래·위
            pos = hit.point + Vector3.up * 0.05f;
            Vector3 a = pos + Vector3.up * (BodyRadius + 0.05f), b = pos + Vector3.up * (BodyHeight - BodyRadius);
            return !Physics.CheckCapsule(a, b, BodyRadius, ~0, QueryTriggerInteraction.Ignore);
        }

        // order 순으로 정렬된 목록
        public static IReadOnlyList<Checkpoint> All => all;

        // Order가 같은 체크포인트가 여러 개면 먼저 찾은 것
        public static Checkpoint Find(int order)
        {
            for (int i = 0; i < all.Count; i++)
                if (all[i].order == order) return all[i];
            return null;
        }

        void Reset()
        {
            GetComponent<Collider>().isTrigger = true;
        }

        void Awake()
        {
            if (indicator == null) indicator = GetComponentInChildren<Renderer>();
            AddStoneReach();
        }

        // 선돌 둘레 원기둥 판정을 하나 더 붙인다 (같은 오브젝트라 OnTrigger가 그대로 온다). 판정 상자와 겹쳐도 상관없음
        void AddStoneReach()
        {
            var sp = SpawnPoint;
            if (stoneReachRadius <= 0f || sp == transform) return;
            var cap = gameObject.AddComponent<CapsuleCollider>();
            cap.isTrigger = true;
            cap.direction = 1; // 세로
            var s = transform.lossyScale;
            float sx = Mathf.Max(1e-4f, Mathf.Abs(s.x)), sy = Mathf.Max(1e-4f, Mathf.Abs(s.y)), sz = Mathf.Max(1e-4f, Mathf.Abs(s.z));
            cap.center = transform.InverseTransformPoint(sp.position + Vector3.up * 1.5f);
            cap.radius = stoneReachRadius / Mathf.Max(sx, sz);
            cap.height = Mathf.Max(6f / sy, cap.radius * 2f + 0.01f); // 돌 바닥 아래 1.5m ~ 위 4.5m 정도
        }

        void OnEnable()
        {
            all.Add(this);
            all.Sort((a, b) => a.order.CompareTo(b.order));
            Subscribe();
        }

        void OnDisable()
        {
            all.Remove(this);
            Unsubscribe();
        }

        // 씬마다 상태 구현이 새로 등록되므로(오프라인 → 온라인 덮어쓰기) 바뀌면 다시 구독한다
        void Update()
        {
            if (subscribed != GameServices.Checkpoints) Subscribe();
        }

        void Subscribe()
        {
            Unsubscribe();
            subscribed = GameServices.Checkpoints;
            if (subscribed != null) subscribed.Changed += Refresh;
            Refresh();
        }

        void Unsubscribe()
        {
            if (subscribed != null) subscribed.Changed -= Refresh;
            subscribed = null;
        }

        void OnTriggerEnter(Collider other)
        {
            var respawn = other.GetComponent<PlayerRespawn>();
            if (respawn != null) respawn.ReachCheckpoint(this);
        }

        // 들어오는 순간만 보면 놓친다: 죽어 있던 동안 들어옴 / 온라인 상태가 아직 준비 안 됨 / 줄·좌석에서 내리며 안에서 나타남 / 부활해 안에서 시작.
        // 안에 있는 동안 계속 알린다 (이미 기록됐으면 ReachCheckpoint가 바로 돌아가므로 가볍다)
        readonly Dictionary<Collider, float> nextStayCheck = new Dictionary<Collider, float>();
        void OnTriggerStay(Collider other)
        {
            // 온라인 기록이 돌아오기 전 RPC를 매 물리 틱 보내지 않게 사람마다 0.3초 간격
            if (nextStayCheck.TryGetValue(other, out float t) && Time.time < t) return;
            var respawn = other.GetComponent<PlayerRespawn>();
            if (respawn == null) return;
            nextStayCheck[other] = Time.time + 0.3f;
            respawn.ReachCheckpoint(this);
        }

        void Refresh()
        {
            if (indicator == null) return;
            var state = subscribed;
            Color color = idleColor;
            if (state != null)
            {
                if (order <= state.ActiveOrder && (state.IsReached(order, PlayerRole.A_Red) || state.IsReached(order, PlayerRole.B_Blue)))
                    color = activeColor;
                else if (state.IsReached(order, PlayerRole.A_Red) || state.IsReached(order, PlayerRole.B_Blue))
                    color = halfColor;
            }
            if (block == null) block = new MaterialPropertyBlock();
            indicator.GetPropertyBlock(block);
            block.SetColor(BaseColorId, color);
            block.SetColor(ColorId, color);
            indicator.SetPropertyBlock(block);
        }

        void OnDrawGizmos()
        {
            var p = SpawnPoint;
            Gizmos.color = new Color(0.3f, 1f, 0.4f);
            Gizmos.DrawWireSphere(p.position + Vector3.up * 0.9f, 0.4f);
            Gizmos.DrawLine(p.position + Vector3.up * 0.9f, p.position + Vector3.up * 0.9f + p.forward);
        }

        void OnDrawGizmosSelected()
        {
            // 선택하면 두 역할이 실제로 내려설 자리를 보여준다
            if (spawnNear <= 0f) return;
            var a = GetSpawnPose(PlayerRole.A_Red);
            var b = GetSpawnPose(PlayerRole.B_Blue);
            Gizmos.color = new Color(1f, 0.3f, 0.3f);
            Gizmos.DrawWireSphere(a.position + Vector3.up * 0.9f, 0.45f);
            Gizmos.color = new Color(0.3f, 0.5f, 1f);
            Gizmos.DrawWireSphere(b.position + Vector3.up * 0.9f, 0.45f);
        }
    }
}
