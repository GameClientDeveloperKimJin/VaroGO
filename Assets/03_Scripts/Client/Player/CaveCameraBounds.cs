using Unity.Cinemachine;
using UnityEngine;
using VaroGO.Client.Map;

namespace VaroGO.Client
{
    // 동굴 안에 들어간 플레이어를 찍는 카메라가 동굴 입구·출구 밖에 머물지 않게 한다.
    // 동굴 산 지형은 콜라이더가 꺼져 있어 CinemachineDeoccluder가 산을 못 본다 → 입구·출구 면을 직접 계산한다.
    //  - 입구 면 = 동굴 중심선 첫 점에서 진행 방향에 수직인 면, 출구 면 = 마지막 점의 면
    //  - 플레이어가 동굴 안이면, 카메라가 그 면 바깥으로 나갔을 때 플레이어-카메라 선을 따라 면 안쪽으로 당긴다 (구도 중심 유지)
    //  - 입구·출구를 막 나온 플레이어(면 바깥 outsideZone 이내)는 반대로, 카메라가 면 안쪽(산 속)에 남아 있으면 면 바깥으로 끌어낸다
    //  - 들어가고 나갈 때 화면이 튀지 않게 영향(blend)을 천천히 올리고 내린다
    // 벽·천장은 기존 Deoccluder(Z3_CaveTunnel 메시 콜라이더)가 맡는다. 동굴이 있는 씬(CaveDarkness)에서만
    // PlayerCameraController가 런타임에 붙인다 (씬 수정 없음).
    public class CaveCameraBounds : CinemachineExtension
    {
        [Tooltip("카메라가 입구·출구 면 안쪽으로 최소 이만큼(m) 들어와 있게 한다")]
        [SerializeField, Min(0f)] float margin = 0.6f;
        [Tooltip("카메라가 플레이어에게 최소로 붙는 거리 (m). 입구에 막 들어섰을 때도 이보다 가까워지지 않는다")]
        [SerializeField, Min(0.3f)] float minDistance = 3.5f;
        [Tooltip("동굴 밖으로 나온 플레이어에게도 이 거리(m) 안에서는 카메라를 같이 밖으로 끌어낸다 (입구·출구 면에서 바깥쪽으로)")]
        [SerializeField, Min(0f)] float outsideZone = 8f;
        [Tooltip("입구·출구 중심에서 옆으로 이 거리(m) 안일 때만 바깥 끌어내기를 적용")]
        [SerializeField, Min(0f)] float outsideLateral = 20f;
        [Tooltip("당기는 영향이 0→1이 되는 데 걸리는 시간 (초). 클수록 천천히 들어온다")]
        [SerializeField, Min(0.05f)] float blendTime = 0.5f;

        CaveDarkness cave;
        float blend;
        float lastTime = -1f;

        protected override void PostPipelineStageCallback(CinemachineVirtualCameraBase vcam, CinemachineCore.Stage stage,
            ref CameraState state, float deltaTime)
        {
            if (stage != CinemachineCore.Stage.Body || vcam.Follow == null) return;
            if (cave == null) cave = FindFirstObjectByType<CaveDarkness>();
            if (cave == null || cave.path == null || cave.path.Length < 2) return;

            float dt = Application.isPlaying ? Mathf.Max(0f, Time.unscaledTime - lastTime) : 0f;
            if (lastTime < 0f) dt = 0f;
            lastTime = Time.unscaledTime;

            Vector3 target = vcam.Follow.position;
            Vector3 cam = state.RawPosition;
            Vector3 pulled = cam;
            bool active = false;
            int n = cave.path.Length;
            Vector3 entrance = cave.path[0], entranceIn = FlatDir(cave.path[0], cave.path[1]);          // 입구: 진행 방향 쪽이 안
            Vector3 exit = cave.path[n - 1], exitIn = FlatDir(cave.path[n - 1], cave.path[n - 2]);      // 출구: 되돌아오는 방향 쪽이 안

            if (cave.IsInside(target))
            {
                // 동굴 안: 카메라는 입구·출구 면 안쪽에 있어야 한다
                pulled = ClampToPlane(target, pulled, entrance, entranceIn);
                pulled = ClampToPlane(target, pulled, exit, exitIn);
                active = true;
            }
            else
            {
                // 입구·출구를 막 나온 플레이어: 카메라도 같이 밖으로 나온다 (안쪽 산 속에 남아 가려지지 않게)
                if (InOutsideZone(target, entrance, entranceIn)) { pulled = ClampToPlane(target, pulled, entrance, -entranceIn); active = true; }
                if (InOutsideZone(target, exit, exitIn)) { pulled = ClampToPlane(target, pulled, exit, -exitIn); active = true; }
            }

            blend = Mathf.MoveTowards(blend, active ? 1f : 0f, dt / blendTime);
            if (blend <= 0.0001f) return;
            state.RawPosition = Vector3.Lerp(cam, pulled, blend);
        }

        // 플레이어가 입구·출구 면 바로 바깥(outsideZone 이내, 동굴 폭 안)에 있는가
        bool InOutsideZone(Vector3 target, Vector3 planePoint, Vector3 inwardDir)
        {
            Vector3 d = Vector3.ProjectOnPlane(target - planePoint, Vector3.up);
            float along = Vector3.Dot(d, inwardDir);
            if (along >= 0f || along < -outsideZone) return false;
            float lateral = (d - inwardDir * along).magnitude;
            return lateral <= outsideLateral;
        }

        static Vector3 FlatDir(Vector3 from, Vector3 to)
        {
            Vector3 d = Vector3.ProjectOnPlane(to - from, Vector3.up);
            return d.sqrMagnitude < 0.0001f ? Vector3.forward : d.normalized;
        }

        // inwardDir 쪽이 동굴 안. 카메라가 면 바깥(margin 안쪽까지)이면 플레이어-카메라 선을 따라 안쪽으로 당긴다
        Vector3 ClampToPlane(Vector3 target, Vector3 cam, Vector3 planePoint, Vector3 inwardDir)
        {
            float sTarget = Vector3.Dot(target - planePoint, inwardDir);
            float sCam = Vector3.Dot(cam - planePoint, inwardDir);
            if (sCam >= margin) return cam; // 이미 안쪽
            Vector3 toCam = cam - target;
            float dist = toCam.magnitude;
            if (dist < 0.0001f) return cam;
            // 플레이어가 면에서 margin 이상 안쪽이면 선이 면과 만나는 곳까지, 아니면(막 들어선 때) 최소 거리까지
            float t = sTarget > margin + 0.01f ? (sTarget - margin) / (sTarget - sCam) : 0f;
            t = Mathf.Clamp01(Mathf.Max(t, minDistance / dist));
            return target + toCam * t;
        }
    }
}
