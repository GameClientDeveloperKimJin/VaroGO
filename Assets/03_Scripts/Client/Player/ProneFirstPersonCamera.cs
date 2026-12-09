using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Rendering;

namespace VaroGO.Client
{
    // 엎드리기 1인칭 (사용자 결정 2026-12-09): 내 캐릭터가 엎드리면 이 카메라가 켜져 0.25초 동안 머리 자리로 들어가고,
    // 내 몸은 내 화면에서 숨긴다(그림자만 남김). 일어나면 꺼져서 궤도 카메라(CameraRig)로 돌아간다.
    // 플레이어 프리팹의 자식 ProneCameraRig에 붙인다. 내 PC 화면만의 일이라 네트워크와 무관하다 — 상대 화면에는 엎드린 모습이 그대로 보인다.
    // 위치·방향은 Cinemachine 부품 없이 이 스크립트가 직접 넣는다(눈 위치 = 발 + 위 eyeHeight + 보는 쪽 eyeForward).
    // 이동은 원래 화면 방향 기준(PlayerController.GetMoveDirection)이라 보는 쪽으로 긴다.
    [RequireComponent(typeof(CinemachineCamera))]
    [DefaultExecutionOrder(10)] // PlayerInputReader.Update 다음
    public class ProneFirstPersonCamera : MonoBehaviour
    {
        [SerializeField] PlayerController player;
        [SerializeField] PlayerInputReader input;
        [SerializeField] PlayerTuning tuning;
        [Tooltip("평소 궤도 카메라 (CameraRig). 이게 꺼져 있으면(상대 캐릭터) 1인칭도 켜지 않는다")]
        [SerializeField] CinemachineCamera thirdPerson;
        [Tooltip("내 모델이 들어 있는 곳 (Visual). 1인칭 동안 그림자만 남기고 숨긴다")]
        [SerializeField] Transform visualRoot;
        [Tooltip("눈 높이 (발에서, m)")]
        [SerializeField] float eyeHeight = 0.55f;
        [Tooltip("눈이 몸 중심에서 앞으로 나온 거리 (m). 캡슐 반지름(0.4)보다 작아야 벽을 뚫지 않는다")]
        [SerializeField] float eyeForward = 0.2f;
        [Tooltip("위로 볼 수 있는 각도 (도)")]
        [SerializeField] float pitchUp = 60f;
        [Tooltip("아래로 볼 수 있는 각도 (도)")]
        [SerializeField] float pitchDown = 40f;
        [Tooltip("3인칭 ↔ 1인칭 전환 시간 (초)")]
        [SerializeField] float blendSeconds = 0.25f;

        CinemachineCamera vcam;
        CinemachineOrbitalFollow orbit;
        bool active;
        float yaw, pitch, orbitOffset, nextScan;
        readonly List<(Renderer r, ShadowCastingMode mode, bool forcedOff)> hidden = new();

        static readonly List<ProneFirstPersonCamera> all = new();
        static bool hooked;
        static CinemachineCore.GetBlendOverrideDelegate previousBlendOverride;

        /// <summary>이 입력의 주인이 지금 1인칭인지 (궤도 카메라가 같은 입력으로 따로 돌지 않게 PlayerCameraController가 본다)</summary>
        public static bool DrivesLook(PlayerInputReader reader)
        {
            foreach (var c in all) if (c != null && c.active && c.input == reader) return true;
            return false;
        }

        void Awake()
        {
            vcam = GetComponent<CinemachineCamera>();
            vcam.enabled = false; // 엎드릴 때만 켠다
            if (thirdPerson != null) orbit = thirdPerson.GetComponent<CinemachineOrbitalFollow>();
        }

        void OnEnable()
        {
            all.Add(this);
            if (hooked) return;
            // 이 카메라가 낀 전환만 짧게 바꾼다. 다른 전환은 먼저 걸려 있던 규칙(TopViewConsole의 컷 등)에 넘긴다
            previousBlendOverride = CinemachineCore.GetBlendOverride;
            CinemachineCore.GetBlendOverride = BlendForProne;
            hooked = true;
        }

        void OnDisable()
        {
            SetActive(false);
            all.Remove(this);
        }

        static CinemachineBlendDefinition BlendForProne(ICinemachineCamera from, ICinemachineCamera to, CinemachineBlendDefinition blend, Object owner)
        {
            foreach (var c in all)
                if (c != null && c.vcam != null && (ReferenceEquals(from, c.vcam) || ReferenceEquals(to, c.vcam)))
                    return new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, c.blendSeconds);
            return previousBlendOverride != null ? previousBlendOverride(from, to, blend, owner) : blend;
        }

        void LateUpdate()
        {
            bool want = player != null && player.IsLocal && player.IsProne && !player.IsDead
                && thirdPerson != null && thirdPerson.isActiveAndEnabled;
            if (want != active) SetActive(want);
            if (!active) return;

            if (input != null && input.enabled && tuning != null)
            {
                // PlayerCameraController와 같은 감도·반전 규칙
                Vector2 delta = input.LookIsPointer
                    ? input.Look * (tuning.mouseSensitivity * GameSettings.MouseSensitivity)
                    : input.Look * (tuning.stickLookSpeed * Time.deltaTime);
                if (!tuning.invertY) delta.y = -delta.y;
                yaw = Mathf.Repeat(yaw + delta.x, 360f);
                pitch = Mathf.Clamp(pitch + delta.y, -pitchUp, pitchDown);
            }
            Place();
            if (Time.unscaledTime >= nextScan) HideBody(); // 엎드린 동안 모델이 바뀌어도(역할 전환) 새 모델을 숨긴다
        }

        void Place()
        {
            var flat = Quaternion.Euler(0f, yaw, 0f);
            transform.SetPositionAndRotation(
                player.transform.position + Vector3.up * eyeHeight + flat * Vector3.forward * eyeForward,
                Quaternion.Euler(pitch, yaw, 0f));
        }

        void SetActive(bool value)
        {
            if (active == value) return;
            active = value;
            if (value)
            {
                // 지금 화면이 보던 방향 그대로 시작한다 → 전환 중 화면이 돌지 않는다
                var cam = Camera.main;
                Vector3 f = cam != null ? cam.transform.forward : player.transform.forward;
                Vector3 flat = Vector3.ProjectOnPlane(f, Vector3.up);
                yaw = flat.sqrMagnitude > 0.0001f ? Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg : player.transform.eulerAngles.y;
                yaw = Mathf.Repeat(yaw, 360f);
                pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(f.normalized.y, -1f, 1f)) * Mathf.Rad2Deg, -pitchUp, pitchDown);
                // 궤도 카메라의 가로축 값과 실제 방향의 차이를 기억해 두었다가 돌아갈 때 쓴다
                if (orbit != null) orbitOffset = Mathf.DeltaAngle(yaw, orbit.HorizontalAxis.Value);
                Place();
                vcam.PreviousStateIsValid = false;
                vcam.enabled = true;
                HideBody();
            }
            else
            {
                if (vcam != null) vcam.enabled = false;
                // 1인칭에서 보던 쪽으로 궤도 카메라를 맞춘다
                if (orbit != null)
                {
                    var axis = orbit.HorizontalAxis;
                    float v = yaw + orbitOffset;
                    float span = axis.Range.y - axis.Range.x;
                    if (axis.Wrap && span > 0.01f) v = axis.Range.x + Mathf.Repeat(v - axis.Range.x, span);
                    axis.Value = axis.ClampValue(v);
                    orbit.HorizontalAxis = axis;
                }
                ShowBody();
            }
        }

        // 몸은 숨기고 그림자만 남긴다. 원래 그림자를 안 만들던 렌더러는 통째로 안 그린다
        void HideBody()
        {
            nextScan = Time.unscaledTime + 0.5f;
            if (visualRoot == null) return;
            foreach (var r in visualRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                bool known = false;
                foreach (var h in hidden) if (h.r == r) { known = true; break; }
                if (known) continue;
                hidden.Add((r, r.shadowCastingMode, r.forceRenderingOff));
                if (r.shadowCastingMode == ShadowCastingMode.Off) r.forceRenderingOff = true;
                else r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
        }

        void ShowBody()
        {
            foreach (var (r, mode, forcedOff) in hidden)
            {
                if (r == null) continue;
                r.shadowCastingMode = mode;
                r.forceRenderingOff = forcedOff;
            }
            hidden.Clear();
        }
    }
}
