using Unity.Cinemachine;
using UnityEngine;
using VaroGO.Net;
using VaroGO.Shared;

namespace VaroGO.Client.Multiview
{
    /// <summary>
    /// 관전자 PC에서 한 플레이어의 시점을 그리는 카메라 (멀티뷰·관전 개발 문서 7~8장).
    /// 따로 거리·높이·FOV를 정하지 않고, 그 플레이어 프리팹 안에 이미 있는 궤도 카메라(CameraRig:
    /// CinemachineCamera + OrbitalFollow + Deoccluder)를 다시 켜서 쓴다 → 플레이어 화면과 설정이 항상 같다.
    /// 마우스 대신 NetPlayer.CamYaw/CamPitch(네트워크 각도)를 부드럽게 따라간다.
    /// 브레인 두 개가 섞이지 않게 리그마다 Cinemachine 출력 채널을 나눈다 (A = Channel01, B = Channel02).
    /// 네트워크 오브젝트가 아니다. 관전자 PC에만 있다.
    /// </summary>
    [DefaultExecutionOrder(10)]
    public class SpectatorCameraRig : MonoBehaviour
    {
        [Tooltip("네트워크 각도를 따라가는 빠르기. 클수록 바로 붙는다 (틱 사이 끊김을 부드럽게)")]
        public float followSharpness = 14f;
        [Tooltip("한 프레임에 이만큼(m) 이상 움직이면 순간이동(부활·체크포인트)으로 보고 카메라를 바로 맞춘다")]
        public float teleportDistance = 6f;

        public Camera Cam { get; private set; }
        public PlayerRole Role { get; private set; }
        public NetPlayer Target { get; private set; }
        public bool HasTarget => Target != null && Target.Object != null && Target.Object.IsValid;

        OutputChannels channel;
        CinemachineCamera vcam;
        CinemachineOrbitalFollow orbit;
        GameObject rigObject;
        OutputChannels rigOriginalChannel;
        float yaw, pitch;
        Vector3 lastPos;
        PlayerController viewed; // 구출 화면을 띄운 플레이어

        public void Init(Camera cam, PlayerRole role, OutputChannels outputChannel)
        {
            Cam = cam;
            Role = role;
            channel = outputChannel;
            var brain = cam.GetComponent<CinemachineBrain>();
            if (brain == null) brain = cam.gameObject.AddComponent<CinemachineBrain>();
            brain.ChannelMask = outputChannel;
            TeamView.ManualCameras.Add(cam);
            ApplyMask();
        }

        /// <summary>이 팀 기준 cullingMask (상대 팀 전용 그래픽 빼기). F3 디버그가 바뀌면 다시 부른다</summary>
        public void ApplyMask()
        {
            if (Cam != null) Cam.cullingMask = TeamView.MaskFor(Role, Cam.cullingMask);
        }

        public void Follow(NetPlayer p)
        {
            if (p == Target) return;
            Release();
            Target = p;
            if (p == null) return;
            var ctrl = p.GetComponentInChildren<PlayerCameraController>(true);
            if (ctrl == null) { Debug.LogWarning($"[Multiview] {p.name}에 CameraRig(PlayerCameraController) 없음"); return; }
            rigObject = ctrl.gameObject;
            vcam = rigObject.GetComponent<CinemachineCamera>();
            orbit = rigObject.GetComponent<CinemachineOrbitalFollow>();
            if (vcam == null || orbit == null) { Debug.LogWarning("[Multiview] CameraRig에 CinemachineCamera/OrbitalFollow 없음"); return; }
            rigOriginalChannel = vcam.OutputChannel;
            vcam.OutputChannel = channel;
            rigObject.SetActive(true); // 원격 플레이어라 SetLocal(false)로 꺼져 있던 것
            yaw = p.CamYaw;
            pitch = p.CamPitch;
            Snap();
            viewed = p.GetComponentInChildren<PlayerController>(true);
            if (viewed != null) viewed.SetSpectatorView(Cam);
            Debug.Log($"[Multiview] {Role} 카메라 → {p.name}");
        }

        /// <summary>대상이 사라졌거나 바뀔 때. 원격 플레이어 리그는 원래대로 끈다</summary>
        public void Release()
        {
            if (rigObject != null)
            {
                if (vcam != null) vcam.OutputChannel = rigOriginalChannel;
                rigObject.SetActive(false);
            }
            if (viewed != null) viewed.SetSpectatorView(null);
            viewed = null;
            rigObject = null; vcam = null; orbit = null; Target = null;
        }

        void Update()
        {
            if (!HasTarget || orbit == null) return;
            float k = 1f - Mathf.Exp(-followSharpness * Time.deltaTime);
            yaw = Mathf.LerpAngle(yaw, Target.CamYaw, k);
            pitch = Mathf.Lerp(pitch, Target.CamPitch, k);

            var pos = Target.transform.position;
            if ((pos - lastPos).sqrMagnitude > teleportDistance * teleportDistance)
            {
                yaw = Target.CamYaw; pitch = Target.CamPitch;
                Snap();
            }
            lastPos = pos;

            orbit.HorizontalAxis.Value = orbit.HorizontalAxis.ClampValue(yaw);
            orbit.VerticalAxis.Value = orbit.VerticalAxis.ClampValue(pitch);
        }

        // 순간이동: 감쇠로 미끄러지지 않게 다음 계산에서 바로 제자리
        void Snap()
        {
            if (Target != null) lastPos = Target.transform.position;
            if (vcam != null) vcam.PreviousStateIsValid = false;
        }

        void OnDestroy()
        {
            Release();
            if (Cam != null) TeamView.ManualCameras.Remove(Cam);
        }
    }
}
