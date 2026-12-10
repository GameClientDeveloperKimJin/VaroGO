using Unity.Cinemachine;
using UnityEngine;

namespace VaroGO.Client
{
    // 벽에 붙어 선 플레이어를 찍을 때, 카메라 자리가 벽 너머로 가면 벽면을 따라 미끄러뜨려 통로 안에 둔다.
    // 기존 Deoccluder(벽 앞으로 당기기)만 쓰면 플레이어 쪽으로 곧장 당겨져 카메라가 머리·벽 장식 속에 들어갔다
    // (2026-12-11 사용자 지적: Stage2 Z7 롤러를 벽에 붙어 피할 때 카메라 문제).
    //  - 플레이어(바라보는 점)에서 카메라 자리로 광선을 쏴 수직에 가까운 벽에 걸리면, 카메라를 그 벽면 안쪽(반지름만큼)으로 민다
    //  - 모서리에서 두 벽에 걸릴 수 있어 두 번까지 반복. 그 뒤에도 가리면 Deoccluder가 처리한다 (Deoccluder보다 먼저 돈다)
    // 벽으로 둘러싸인 씬(StageCameraSettings가 있는 씬)에서만 PlayerCameraController가 런타임에 붙인다 (씬 수정 없음).
    public class WallSlideCamera : CinemachineExtension
    {
        [Tooltip("벽으로 볼 레이어 (Default·Ground·Obstacle). 굴러오는 롤러는 벽으로 보지 않는다")]
        [SerializeField] LayerMask walls = (1 << 0) | (1 << 7) | (1 << 9);
        [Tooltip("카메라가 벽면에서 떨어져 있을 거리 (m)")]
        [SerializeField, Min(0.05f)] float radius = 0.45f;
        [Tooltip("면의 위쪽 성분(법선 y)이 이보다 작으면 벽으로 본다 (바닥·천장·비탈은 제외)")]
        [SerializeField, Range(0f, 1f)] float maxNormalY = 0.5f;

        static readonly RaycastHit[] hits = new RaycastHit[16];

        protected override void PostPipelineStageCallback(CinemachineVirtualCameraBase vcam, CinemachineCore.Stage stage,
            ref CameraState state, float deltaTime)
        {
            if (stage != CinemachineCore.Stage.Body || vcam.Follow == null) return;
            Vector3 origin = state.HasLookAt() ? state.ReferenceLookAt : vcam.Follow.position;
            Vector3 cam = state.RawPosition;
            bool moved = false;
            for (int pass = 0; pass < 2; pass++)
            {
                if (!NearestWall(origin, cam, out var hit)) break;
                Vector3 n = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
                float inside = Vector3.Dot(cam - hit.point, n); // 벽면에서 통로 쪽으로 얼마나 (음수 = 벽 너머)
                if (inside >= radius) break;
                cam += n * (radius - inside);
                moved = true;
            }
            if (moved) state.RawPosition = cam;
        }

        // 플레이어 → 카메라 선에서 가장 가까운 수직 벽 (플레이어 자신·트리거 제외)
        bool NearestWall(Vector3 origin, Vector3 cam, out RaycastHit best)
        {
            best = default;
            Vector3 d = cam - origin;
            float len = d.magnitude;
            if (len < 0.01f) return false;
            int count = Physics.RaycastNonAlloc(origin, d / len, hits, len + radius, walls, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var h = hits[i];
                if (Mathf.Abs(h.normal.y) > maxNormalY || h.distance <= 0f) continue;
                if (h.collider.GetComponentInParent<PlayerController>() != null || h.collider.GetComponentInParent<RollingDebris>() != null) continue;
                if (h.distance < bestDist) { bestDist = h.distance; best = h; }
            }
            return bestDist < float.MaxValue;
        }
    }
}
