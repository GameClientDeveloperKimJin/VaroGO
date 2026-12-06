using UnityEngine;

namespace VaroGO.Client
{
    // 폭포 맞춤. 폭포 프리팹(Waterfall_Stage1) 맨 위 오브젝트에 붙는다.
    // 이 오브젝트 위치 = 물이 쏟아지는 절벽 끝(윗 지점). 끌어다 놓으면 에디터에서 바로:
    //   ① 아래 수면(또는 바닥)까지 폭포 길이를 늘이고 줄인다
    //   ② (켜 두면) 가장 가까운 절벽면을 찾아 폭포가 절벽 밖을 향해 붙게 돌린다
    //   ③ 바닥에 물안개를 놓는다
    // 게임 중에는 아무것도 하지 않는다 (겉모습 전용, 판정 없음).
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class WaterfallFit : MonoBehaviour
    {
        const float MeshHeight = 18f; // WaterfallWater 원본 높이 (m)

        [Tooltip("폭포 물줄기 (WaterfallWater 프리팹)")]
        [SerializeField] Transform water;
        [Tooltip("바닥 물안개 (WaterfallMist 프리팹). 비우면 없음")]
        [SerializeField] Transform mist;

        [Header("길이")]
        [Tooltip("수면 높이 (Y). 아래에 땅이 수면보다 높게 있으면 그 땅까지만 떨어진다")]
        [SerializeField] float waterLevel = -12.85f;
        [Tooltip("폭포 아래 끝을 수면보다 이만큼 더 내린다 (m). 물속에 박혀 이음매가 안 보이게")]
        [SerializeField] float sinkBelowSurface = 0.6f;
        [Tooltip("폭포 윗 끝을 절벽 끝보다 이만큼 올린다 (m). 땅에 묻혀 물이 땅에서 솟는 것처럼 보이게")]
        [SerializeField] float lipOverlap = 0.4f;

        [Header("모양")]
        [Tooltip("폭포 폭 배율 (1 = 약 7.6m)")]
        [SerializeField, Min(0.1f)] float width = 1f;
        [Tooltip("폭포 두께 배율 (1 = 약 4m)")]
        [SerializeField, Min(0.1f)] float thickness = 0.6f;
        [Tooltip("물줄기를 절벽면에서 앞으로 띄우는 거리 (m). 두께의 절반쯤이면 절벽에 붙어 흐른다")]
        [SerializeField] float offsetFromCliff = 1.3f;

        [Header("절벽 맞추기")]
        [Tooltip("켜면 놓을 때마다 가장 가까운 절벽면을 찾아 그 바깥을 바라보게 돌린다. 끄면 직접 돌린 방향 그대로")]
        [SerializeField] bool autoFaceCliff = true;
        [Tooltip("절벽면을 찾는 반경 (m)")]
        [SerializeField] float cliffSearchRadius = 6f;

        [SerializeField, HideInInspector] Vector3 lastPos;
        [SerializeField, HideInInspector] Quaternion lastRot;
        [SerializeField, HideInInspector] string lastSettings;

        public float Height { get; private set; }

#if UNITY_EDITOR
        void OnValidate() { lastSettings = null; }

        void Update()
        {
            if (Application.isPlaying) return;
            string settings = $"{waterLevel}{sinkBelowSurface}{lipOverlap}{width}{thickness}{offsetFromCliff}{autoFaceCliff}{cliffSearchRadius}";
            if (transform.position == lastPos && transform.rotation == lastRot && settings == lastSettings) return;
            Fit();
            lastPos = transform.position; lastRot = transform.rotation; lastSettings = settings;
        }
#endif

        [ContextMenu("다시 맞추기")]
        public void Fit()
        {
            if (water == null) return;
            if (autoFaceCliff) FaceCliff();

            Vector3 top = transform.position;
            Vector3 fwd = Flat(transform.forward);
            Vector3 fallPoint = top + fwd * offsetFromCliff;

            // 떨어지는 곳: 물줄기 앞쪽 아래의 땅 또는 수면 중 높은 쪽
            float bottom = waterLevel;
            if (Physics.Raycast(fallPoint + Vector3.down * 0.5f, Vector3.down, out RaycastHit hit, 500f, ~0, QueryTriggerInteraction.Ignore)
                && hit.point.y > bottom && !hit.collider.transform.IsChildOf(transform))
                bottom = hit.point.y;
            bottom -= sinkBelowSurface;

            float height = Mathf.Max(1f, top.y + lipOverlap - bottom);
            Height = height;

            // WaterfallWater: 원점 = 아래 끝 가운데, 위로 18m
            water.SetPositionAndRotation(new Vector3(fallPoint.x, bottom, fallPoint.z), Quaternion.LookRotation(fwd, Vector3.up));
            water.localScale = new Vector3(width, height / MeshHeight, thickness);

            if (mist != null)
                mist.SetPositionAndRotation(new Vector3(fallPoint.x, bottom + sinkBelowSurface, fallPoint.z), Quaternion.LookRotation(fwd, Vector3.up));
        }

        // 둘레를 수평으로 쏴서 가장 가까운 벽(절벽면)을 찾고, 그 바깥 방향을 바라보게 돈다
        void FaceCliff()
        {
            Vector3 origin = transform.position + Vector3.down * 1.5f; // 절벽 끝 바로 아래 높이에서
            float best = float.MaxValue; Vector3 normal = Vector3.zero;
            for (int a = 0; a < 360; a += 15)
            {
                Vector3 d = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
                // 바깥(허공)에서 안쪽으로 쏴야 절벽 바깥면이 맞는다
                Vector3 from = origin + d * cliffSearchRadius;
                if (Physics.Raycast(from, -d, out RaycastHit hit, cliffSearchRadius, ~0, QueryTriggerInteraction.Ignore)
                    && !hit.collider.transform.IsChildOf(transform))
                {
                    float dist = Vector3.Distance(Flat(hit.point), Flat(origin));
                    Vector3 n = Flat(hit.normal);
                    if (n.sqrMagnitude < 0.25f) continue; // 수평에 가까운 면(땅)은 제외
                    if (dist < best && Vector3.Dot(n, d) > 0.3f) { best = dist; normal = n.normalized; }
                }
            }
            if (normal.sqrMagnitude > 0.5f) transform.rotation = Quaternion.LookRotation(normal, Vector3.up);
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-6f ? v.normalized * v.magnitude : v; }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.4f, 0.8f, 1f);
            Vector3 top = transform.position;
            Gizmos.DrawWireSphere(top, 0.4f);
            Gizmos.DrawLine(top, top + Flat(transform.forward).normalized * 2f);
            Gizmos.DrawLine(top + Flat(transform.forward).normalized * offsetFromCliff, top + Flat(transform.forward).normalized * offsetFromCliff + Vector3.down * Height);
        }
    }
}
