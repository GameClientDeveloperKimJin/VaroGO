using Unity.Cinemachine;
using UnityEngine;

namespace VaroGO.Client
{
    // 마우스·오른쪽 스틱으로 궤도 카메라를 돌린다. CameraRig에 붙인다.
    // CinemachineInputAxisController는 입력에 deltaTime을 곱해서 마우스(프레임당 픽셀)에 맞지 않고,
    // 복제된 입력 맵을 읽지 못하므로 PlayerInputReader 값을 직접 쓴다.
    [RequireComponent(typeof(CinemachineOrbitalFollow))]
    [DefaultExecutionOrder(10)] // PlayerInputReader.Update 다음에 읽는다
    public class PlayerCameraController : MonoBehaviour
    {
        [SerializeField] PlayerInputReader input;
        [SerializeField] PlayerTuning tuning;

        CinemachineOrbitalFollow orbit;
        CinemachineDeoccluder deoccluder;

        void Awake()
        {
            orbit = GetComponent<CinemachineOrbitalFollow>();
            deoccluder = GetComponent<CinemachineDeoccluder>();
            // 동굴이 있는 씬(Stage1 Z3)이면 카메라가 동굴 입구·출구 밖에 남지 않게 하는 보정을 런타임에 붙인다
            if (GetComponent<CaveCameraBounds>() == null && FindFirstObjectByType<VaroGO.Client.Map.CaveDarkness>(FindObjectsInactive.Include) != null)
                gameObject.AddComponent<CaveCameraBounds>();
            // 벽으로 둘러싸인 씬(StageCameraSettings, 예: Stage2)이면 벽 너머로 간 카메라를 벽면을 따라 미끄러뜨린다 (2026-12-11).
            // Deoccluder보다 먼저 돌아야 해서 붙인 뒤 Deoccluder를 껐다 켜 확장 순서를 뒤로 보낸다
            if (GetComponent<WallSlideCamera>() == null && FindFirstObjectByType<StageCameraSettings>(FindObjectsInactive.Exclude) != null)
            {
                gameObject.AddComponent<WallSlideCamera>();
                if (deoccluder != null && deoccluder.enabled) { deoccluder.enabled = false; deoccluder.enabled = true; }
            }
        }

        void Update()
        {
            // 플레이 중에 튜닝 값을 바꿔도 바로 반영되도록 매 프레임 맞춘다
            // 씬이 켜라고 하면(StageCameraSettings, 예: 벽으로 둘러싸인 Stage2 던전) 튜닝 값과 상관없이 벽 앞으로 당긴다
            bool avoidWanted = tuning.cameraAvoidObstacles || StageCameraSettings.AvoidObstacles;
            if (deoccluder != null && deoccluder.AvoidObstacles.Enabled != avoidWanted)
            {
                var avoid = deoccluder.AvoidObstacles;
                avoid.Enabled = avoidWanted;
                deoccluder.AvoidObstacles = avoid;
            }

            if (input == null || !input.enabled) return;
            // 엎드리기 1인칭 동안은 그쪽이 시선을 돌린다 (두 카메라가 같은 입력으로 따로 돌면 일어날 때 방향이 튄다)
            if (ProneFirstPersonCamera.DrivesLook(input)) return;

            Vector2 delta = input.LookIsPointer
                ? input.Look * (tuning.mouseSensitivity * GameSettings.MouseSensitivity) // 옵션 창 마우스 감도 (1 = 튜닝 그대로)
                : input.Look * (tuning.stickLookSpeed * Time.deltaTime);
            if (!tuning.invertY) delta.y = -delta.y;

            orbit.HorizontalAxis.Value = orbit.HorizontalAxis.ClampValue(orbit.HorizontalAxis.Value + delta.x);
            orbit.VerticalAxis.Value = orbit.VerticalAxis.ClampValue(orbit.VerticalAxis.Value + delta.y);
        }
    }
}
