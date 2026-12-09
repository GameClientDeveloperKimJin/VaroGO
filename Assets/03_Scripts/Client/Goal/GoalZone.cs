using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // C-12: 로컬 플레이어가 들어오거나 나가면 IGoalState에 알린다. 트리거 Collider와 함께 쓴다.
    // 원격 플레이어는 각자 자기 PC에서 알린다.
    // requiredRole을 정하면 그 색의 사람만 인정한다 (Stage2 Z8: 레드는 빨간 발판, 블루는 파란 발판 — 2026-12-09).
    [RequireComponent(typeof(Collider))]
    public class GoalZone : MonoBehaviour
    {
        [Tooltip("연결할 골 상태 오브젝트 (골 상태 컴포넌트가 붙은 GameObject)")]
        [SerializeField] GameObject stateObject;
        [SerializeField, HideInInspector] MonoBehaviour stateSource; // 예전 참조. OnValidate에서 stateObject로 옮긴다

        [Tooltip("이 역할만 인정한다 (None = 누구나). Stage2 Z8 색 발판: 레드 발판은 A_Red, 블루 발판은 B_Blue")]
        [SerializeField] PlayerRole requiredRole = PlayerRole.None;

        [Tooltip("색 발판 전용: 몸 중심이 발판 가운데에서 이 거리(m) 안에 와야 올라선 것으로 본다 (0 = 구역에 닿기만 하면 인정). " +
                 "발판 모서리만 밟고 끝나지 않게 한다 (2026-12-09 사용자 결정)")]
        [SerializeField, Min(0f)] float centerRadius = 0f;

        IGoalState state;
        PlayerRole reportedRole;
        // 색 전용 구역: 지금 안에 있는 내 PC의 캐릭터 (보통 1명. 오프라인 2인 봇은 두 몸 모두 로컬이라 2명일 수 있다)
        readonly System.Collections.Generic.List<PlayerController> inside = new();

        void Reset()
        {
            GetComponent<Collider>().isTrigger = true;
        }

        void Awake()
        {
            state = SwitchStates.ResolveGoal(stateObject, stateSource, this);
        }

        void OnValidate()
        {
            if (stateObject == null && stateSource != null) stateObject = stateSource.gameObject;
        }

        void OnTriggerEnter(Collider other)
        {
            var player = LocalPlayerOf(other);
            if (state == null || player == null) return;
            if (requiredRole != PlayerRole.None)
            {
                if (!inside.Contains(player)) inside.Add(player);
                SyncRequired();
                return;
            }
            // 들어올 때의 역할을 기억해 둔다. 안에서 역할이 바뀌어도 나갈 때 같은 역할로 알린다
            reportedRole = SwitchStates.LocalRole;
            state.ReportInGoal(reportedRole, true);
        }

        void OnTriggerExit(Collider other)
        {
            var player = LocalPlayerOf(other);
            if (state == null || player == null) return;
            if (requiredRole != PlayerRole.None)
            {
                inside.Remove(player);
                SyncRequired();
                return;
            }
            if (reportedRole == PlayerRole.None) return;
            state.ReportInGoal(reportedRole, false);
            reportedRole = PlayerRole.None;
        }

        // 색 전용 구역: 안에 선 채 역할이 바뀌어도(오프라인 역할 전환 키) 따라간다
        void Update()
        {
            if (requiredRole != PlayerRole.None && state != null && (inside.Count > 0 || reportedRole != PlayerRole.None)) SyncRequired();
        }

        void OnDisable()
        {
            if (requiredRole == PlayerRole.None || state == null) return;
            inside.Clear();
            SyncRequired();
        }

        // 이 구역의 색과 같은 역할의 내 캐릭터가 안에 있을 때만 "들어옴"으로 알린다. 다른 색이 서면 아무 일도 없다
        void SyncRequired()
        {
            var want = PlayerRole.None;
            for (int i = inside.Count - 1; i >= 0; i--)
            {
                var p = inside[i];
                if (p == null || !p.isActiveAndEnabled) { inside.RemoveAt(i); continue; }
                var role = p.Role;
                if (role == PlayerRole.None && !GameServices.IsOnline) role = PlayerRole.A_Red; // 오프라인에서 역할이 없으면 레드로 본다
                if (role == requiredRole && NearCenter(p)) want = requiredRole;
            }
            if (want == reportedRole) return;
            if (reportedRole != PlayerRole.None) state.ReportInGoal(reportedRole, false);
            reportedRole = want;
            if (want != PlayerRole.None) state.ReportInGoal(want, true);
        }

        // 수평 거리만 잰다 (발판 높이 차이는 구역 상자가 이미 거른다)
        bool NearCenter(PlayerController p)
        {
            if (centerRadius <= 0f) return true;
            Vector3 d = p.transform.position - GetComponent<Collider>().bounds.center;
            d.y = 0f;
            return d.sqrMagnitude <= centerRadius * centerRadius;
        }

        static PlayerController LocalPlayerOf(Collider other)
        {
            var player = other.GetComponent<PlayerController>();
            return player != null && player.IsLocal ? player : null;
        }

        void OnDrawGizmos()
        {
            var box = GetComponent<BoxCollider>();
            if (box == null) return;
            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.8f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(box.center, box.size);
        }
    }
}
