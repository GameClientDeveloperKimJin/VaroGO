using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z1 관측 장치. 범위(트리거) 안에서 상호작용 키(E)를 누르면 내 화면만 위에서 내려다보는 시점으로 바뀐다.
    // 화면은 바로 바뀌고(컷) 카메라가 수정구 뒤(startPoint)에서 천장 위 내려다보는 자리(Top Camera 위치·방향)까지 날아가 멈춘다. 돌아갈 때도 컷.
    // 켜져 있는 동안: 움직일 수 없고, GlassBridge의 내 색 안전 칸 표시가 보인다. 다시 E를 누르면 돌아온다.
    // 각자 화면 연출이라 동기화하지 않는다. 횟수 제한 없음.
    [RequireComponent(typeof(Collider))]
    public class TopViewConsole : MonoBehaviour
    {
        [Tooltip("내려다보는 카메라 (CinemachineCamera). 평소에는 꺼져 있다")]
        [SerializeField] CinemachineCamera topCamera;
        [Tooltip("탑뷰에서 칸 표시를 켤 유리 다리")]
        [SerializeField] GlassBridge bridge;
        [Tooltip("탑뷰 동안 내 화면에서만 숨길 것 (천장 등). 켜 있던 렌더러만 숨겼다가 돌려 놓는다")]
        [SerializeField] Renderer[] hideWhileViewing;
        [Tooltip("상호작용 표시(링+E)를 띄울 지점. 비우면 장치 모델 윗면")]
        [SerializeField] Transform promptPoint;
        [Tooltip("표시에 붙일 동작 문구. 비우면 링+화살표+E 키만")]
        [SerializeField] string promptLabel = "위에서 보기";
        [Tooltip("탑뷰 동안 화면 아래에 띄우는 '[E] 돌아가기' 안내 프리팹 (UI_TopViewReturnPrompt). 비우면 안내 없음")]
        [SerializeField] GameObject returnPromptUi;
        HangReleasePromptUI returnPrompt;

        [Header("카메라 연출")]
        // E → 화면이 바로 바뀌고(컷), 카메라가 제자리에서 위로만 올라가 씬에 놓인 위치에서 멈춘다. 돌아갈 때도 컷.
        // 예전에는 플레이어 카메라에서 2초 동안 부드럽게 넘어가 옆으로 끌려가며 멀미가 났다 (2026-12-09 빌드 테스트)
        // 2026-12-10 팀 피드백: 아래에서 올라오기(1.2초) → 수정구 뒤 카메라(startPoint)에서 천장(지금 도착 자리)까지 0.9초 비행
        [Tooltip("출발 자리·방향 (수정구 뒤 카메라). 비우면 예전처럼 Top Camera 위치보다 riseDistance 아래에서 위로만 올라간다")]
        [SerializeField] Transform startPoint;
        [Tooltip("startPoint에서 도착 자리(Top Camera)까지 걸리는 시간 (초). 0이면 바로 도착")]
        [SerializeField, Min(0f)] float flySeconds = 0.9f;
        [Tooltip("비행 빠르기 곡선 (가로 0~1 = 시간, 세로 0~1 = 진행). 기본은 처음·끝 감속")]
        [SerializeField] AnimationCurve flyCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [Tooltip("startPoint가 비었을 때만: 올라가는 거리 (m)")]
        [SerializeField, Min(0f)] float riseDistance = 22f;
        [Tooltip("startPoint가 비었을 때만: 올라가는 시간 (초)")]
        [SerializeField, Min(0f)] float riseSeconds = 1.2f;
        Vector3 cameraEnd;
        Quaternion cameraEndRot;
        bool cameraEndKnown;
        float riseStartedAt;
        CinemachineCore.GetBlendOverrideDelegate previousBlendOverride, myBlendOverride;
        bool blendHooked;

        bool[] hiddenStates;
        Renderer[] modelRenderers;

        PlayerController inRange;
        PlayerController viewer;
        int openedFrame = -1;
        PlayerInputReader reader;
        bool wasHeld;
        const float ReopenGuard = 0.3f;
        float closedAt = float.NegativeInfinity;
        Collider rangeCollider;

        void Reset()
        {
            GetComponent<Collider>().isTrigger = true;
        }

        void Awake()
        {
            if (topCamera != null)
            {
                topCamera.Priority = 50;
                topCamera.enabled = false;
                cameraEnd = topCamera.transform.position;
                cameraEndRot = topCamera.transform.rotation;
                cameraEndKnown = true;
            }
        }

        void OnEnable()
        {
            if (blendHooked) return;
            previousBlendOverride = CinemachineCore.GetBlendOverride;
            myBlendOverride = CutForTopCamera;
            CinemachineCore.GetBlendOverride = myBlendOverride;
            blendHooked = true;
        }

        void OnDisable()
        {
            Close();
            StopSpectate();
            SetInRange(null);
            // 내가 건 가로채기가 아직 맨 앞일 때만 되돌린다 (그 뒤에 다른 것이 걸었으면 그대로 둔다)
            if (blendHooked && CinemachineCore.GetBlendOverride == myBlendOverride)
                CinemachineCore.GetBlendOverride = previousBlendOverride;
            blendHooked = false;
            previousBlendOverride = null;
        }

        // 탑뷰 카메라가 낀 화면 전환만 컷으로 바꾼다. 다른 카메라끼리의 전환은 그대로
        CinemachineBlendDefinition CutForTopCamera(ICinemachineCamera from, ICinemachineCamera to, CinemachineBlendDefinition blend, Object owner)
        {
            if (previousBlendOverride != null) blend = previousBlendOverride(from, to, blend, owner);
            if (topCamera != null && (ReferenceEquals(from, topCamera) || ReferenceEquals(to, topCamera)))
                return new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f);
            return blend;
        }

        // 카메라를 비행 중의 자리로 옮긴다: startPoint → 도착 자리 (위치는 직선, 방향은 회전 보간)
        void PlaceCamera()
        {
            if (topCamera == null || !cameraEndKnown) return;
            if (startPoint != null)
            {
                float u = flySeconds > 0.001f ? Mathf.Clamp01((Time.time - riseStartedAt) / flySeconds) : 1f;
                float k = flyCurve != null && flyCurve.length > 0 ? Mathf.Clamp01(flyCurve.Evaluate(u)) : u;
                topCamera.transform.SetPositionAndRotation(
                    Vector3.Lerp(startPoint.position, cameraEnd, k),
                    Quaternion.Slerp(startPoint.rotation, cameraEndRot, k));
                return;
            }
            float r = riseSeconds > 0.001f ? Mathf.Clamp01((Time.time - riseStartedAt) / riseSeconds) : 1f;
            r = r * r * (3f - 2f * r); // 처음·끝 감속
            topCamera.transform.SetPositionAndRotation(cameraEnd + Vector3.down * (riseDistance * (1f - r)), cameraEndRot);
        }

        void OnTriggerEnter(Collider other)
        {
            var player = other.GetComponent<PlayerController>();
            if (player != null && player.IsLocal) SetInRange(player);
        }

        void OnTriggerExit(Collider other)
        {
            if (inRange != null && other.gameObject == inRange.gameObject && viewer == null) SetInRange(null);
        }

        void SetInRange(PlayerController player)
        {
            if (inRange != null) inRange.Interacted -= OnInteract;
            inRange = player;
            if (inRange != null) inRange.Interacted += OnInteract;
        }

        bool StillInRange(PlayerController p)
        {
            if (p == null || !p.isActiveAndEnabled || p.IsDead) return false;
            if (rangeCollider == null) rangeCollider = GetComponent<Collider>();
            if (rangeCollider == null || !rangeCollider.enabled) return false;
            var b = rangeCollider.bounds;
            b.Expand(0.5f);
            return b.Contains(p.transform.position + Vector3.up * 0.5f);
        }

        void OnInteract()
        {
            if (inRange == null || !StillInRange(inRange)) return;
            // 끄는 E가 같은 순간 플레이어 쪽 상호작용으로도 들어와 바로 다시 켜지는 것을 막는다
            if (Time.unscaledTime - closedAt < ReopenGuard) return;
            if (viewer == null && inRange != null) Open(inRange);
        }

        void Open(PlayerController player)
        {
            viewer = player;
            viewer.TopViewing = true;
            openedFrame = Time.frameCount;
            wasHeld = true; // 켤 때 누른 키를 떼기 전까지는 끄지 않는다
            riseStartedAt = Time.time;
            GameAudio.Play2D("sfx_s2_topview_on", 0.8f);
            PlaceCamera(); // 켜기 전에 시작 높이에 놓는다 → 컷으로 바뀐 첫 화면이 시작 자리
            if (topCamera != null)
            {
                topCamera.PreviousStateIsValid = false;
                topCamera.enabled = true;
            }
            if (bridge != null) bridge.SetHintsVisible(true, player.Role);
            if (returnPrompt == null && returnPromptUi != null)
            {
                var go = Instantiate(returnPromptUi);
                go.name = returnPromptUi.name + " (" + name + ")";
                returnPrompt = go.GetComponent<HangReleasePromptUI>();
            }
            if (returnPrompt != null) returnPrompt.SetVisible(true);
            if (hideWhileViewing != null)
            {
                hiddenStates = new bool[hideWhileViewing.Length];
                for (int i = 0; i < hideWhileViewing.Length; i++)
                {
                    var r = hideWhileViewing[i];
                    if (r == null) continue;
                    hiddenStates[i] = r.enabled;
                    r.enabled = false;
                }
            }
        }

        void Close()
        {
            if (viewer == null) return;
            GameAudio.Play2D("sfx_s2_topview_off", 0.8f);
            viewer.InputLocked = false;
            viewer.TopViewing = false;
            // 컷으로 돌아온 플레이어 카메라가 예전 자리에서 미끄러져 오지 않게 (GlassBridge.ReleaseCamera와 같은 방식)
            var playerCam = viewer.GetComponentInChildren<CinemachineCamera>(true);
            if (playerCam != null) playerCam.PreviousStateIsValid = false;
            viewer = null;
            closedAt = Time.unscaledTime;
            if (returnPrompt != null) returnPrompt.SetVisible(false);
            if (hideWhileViewing != null && hiddenStates != null)
                for (int i = 0; i < hideWhileViewing.Length && i < hiddenStates.Length; i++)
                    if (hideWhileViewing[i] != null) hideWhileViewing[i].enabled = hiddenStates[i];
            hiddenStates = null;
            if (topCamera != null)
            {
                topCamera.enabled = false;
                if (cameraEndKnown) topCamera.transform.SetPositionAndRotation(cameraEnd, cameraEndRot);
            }
            if (bridge != null) bridge.SetHintsVisible(false);
        }

        // ---- 관전 멀티뷰 ----
        // 탑뷰를 보는 플레이어 쪽 관전 카메라에만 탑뷰 카메라를 연결한다(출력 채널: A = 01, B = 02).
        // 천장은 상대 팀 전용 레이어(VisRed/VisBlue)로 옮겨 숨긴다 → 보는 쪽 카메라 마스크에서만 빠지고 다른 쪽 화면은 그대로
        // (카메라가 그릴 때 렌더러를 껐다 켜는 방식은 GPU Resident Drawer에서 반영되지 않을 수 있다)
        int[] spectateLayers;
        bool[] spectateEnabled;
        OutputChannels spectateChannels, originalChannel;
        bool spectating;
        PlayerRole spectateRole;
        bool spectateBoth;

        void UpdateSpectate()
        {
            OutputChannels channels = 0;
            var role = PlayerRole.None;
            int count = 0;
            if (TeamView.SpectatorView)
                foreach (var p in PlayerController.All)
                {
                    if (p == null || !p.SpectatorViewed || !p.TopViewing || !StillInRange(p)) continue;
                    channels |= p.Role == PlayerRole.A_Red ? OutputChannels.Channel01 : OutputChannels.Channel02;
                    role = p.Role;
                    count++;
                }
            if (count == 0 || topCamera == null) { StopSpectate(); return; }

            if (!spectating)
            {
                spectating = true;
                originalChannel = topCamera.OutputChannel;
                spectateChannels = 0;
                riseStartedAt = Time.time;
                SaveCeiling();
            }
            PlaceCamera();
            bool both = count > 1;
            if (spectateChannels != channels || spectateRole != role || spectateBoth != both)
            {
                spectateChannels = channels;
                spectateRole = role;
                spectateBoth = both;
                topCamera.OutputChannel = channels;
                topCamera.PreviousStateIsValid = false;
                topCamera.enabled = true;
                if (bridge != null) bridge.SetHintsVisible(true, role, both);
                HideCeiling(role, both);
            }
        }

        void StopSpectate()
        {
            if (!spectating) return;
            spectating = false;
            RestoreCeiling();
            spectateRole = PlayerRole.None;
            if (topCamera != null)
            {
                topCamera.enabled = false;
                topCamera.OutputChannel = originalChannel;
                if (cameraEndKnown) topCamera.transform.SetPositionAndRotation(cameraEnd, cameraEndRot);
            }
            if (bridge != null) bridge.SetHintsVisible(false);
        }

        void SaveCeiling()
        {
            int n = hideWhileViewing != null ? hideWhileViewing.Length : 0;
            spectateLayers = new int[n];
            spectateEnabled = new bool[n];
            for (int i = 0; i < n; i++)
            {
                var r = hideWhileViewing[i];
                if (r == null) continue;
                spectateLayers[i] = r.gameObject.layer;
                spectateEnabled[i] = r.enabled;
            }
        }

        // viewerRole 카메라에서만 숨긴다. 둘 다 보는 중이거나 팀 레이어가 없으면 그냥 끈다
        void HideCeiling(PlayerRole viewerRole, bool both)
        {
            int layer = viewerRole == PlayerRole.A_Red ? TeamView.BlueLayer : TeamView.RedLayer;
            bool byLayer = !both && TeamView.Available;
            for (int i = 0; i < spectateLayers.Length; i++)
            {
                var r = hideWhileViewing[i];
                if (r == null) continue;
                r.gameObject.layer = byLayer ? layer : spectateLayers[i];
                r.enabled = byLayer && spectateEnabled[i];
            }
        }

        void RestoreCeiling()
        {
            if (spectateLayers == null) return;
            for (int i = 0; i < spectateLayers.Length; i++)
            {
                var r = hideWhileViewing[i];
                if (r == null) continue;
                r.gameObject.layer = spectateLayers[i];
                r.enabled = spectateEnabled[i];
            }
            spectateLayers = null;
        }

        void Update()
        {
            UpdateSpectate();
            // 순간이동(추락 복귀·디버그 move 등)으로 범위를 벗어나면 OnTriggerExit가 오지 않는다 → 직접 거리로 확인
            if (inRange != null && viewer == null && !StillInRange(inRange)) SetInRange(null);
            if (inRange != null && viewer == null) InteractPrompt.Show(inRange, PromptPoint(), promptLabel);
            else if (viewer == null) InteractPrompt.Hint(PromptPoint()); // 먼 표시 (거리 컷은 UI가)
            if (viewer == null) return;
            // 죽거나 다른 연출(좌석 등)에 들어가면 닫는다
            if (viewer.IsDead || viewer.IsSeated || !viewer.isActiveAndEnabled) { Close(); return; }
            viewer.InputLocked = true; // 잠그는 쪽이 매 프레임 정한다 (PlayerController.InputLocked 규칙)
            PlaceCamera();
            // 잠긴 동안은 Interacted가 오지 않으므로 상호작용 입력을 직접 읽는다 (새로 눌렀을 때만). 켠 프레임의 같은 입력은 무시
            if (reader == null || reader.gameObject != viewer.gameObject) reader = viewer.GetComponent<PlayerInputReader>();
            bool held = reader != null ? reader.InteractHeld : (Keyboard.current != null && Keyboard.current.eKey.isPressed);
            bool pressed = held && !wasHeld;
            wasHeld = held;
            if (Time.frameCount != openedFrame && pressed) Close();
        }

        Vector3 PromptPoint()
        {
            if (promptPoint != null) return promptPoint.position;
            if (modelRenderers == null) modelRenderers = GetComponentsInChildren<Renderer>(true);
            return PromptPoints.TopOf(modelRenderers, transform.position + Vector3.up);
        }

        void OnDestroy()
        {
            if (returnPrompt != null) Destroy(returnPrompt.gameObject);
        }

        // 상호작용 표시 UI가 없을 때만 회색 글자. 탑뷰 중 "돌아가기"는 화면 아래 알약(returnPromptUi)이 맡는다
        void OnGUI()
        {
            if (inRange == null || viewer != null || InteractPrompt.HasUi) return;
            var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 20 };
            GUI.Label(new Rect(0, Screen.height * 0.65f, Screen.width, 30), "E: 위에서 보기", style);
        }
    }
}
