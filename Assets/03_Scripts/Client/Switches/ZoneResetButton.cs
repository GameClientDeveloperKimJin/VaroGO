using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // C2-06: 퍼즐 리셋 장치. 범위(트리거) 안에서 Interact를 누르면 같은 구역 스위치를 처음 상태로 돌린다.
    // 죽음은 부활만 한다. 퍼즐을 되돌리는 건 이 장치뿐 → IZoneReset.RequestReset (로컬 플레이어만, R4)
    [RequireComponent(typeof(Collider))]
    public class ZoneResetButton : MonoBehaviour
    {
        [Tooltip("되돌릴 퍼즐 구역 번호. 스위치(LocalSwitchState)의 Zone과 같은 번호를 넣는다")]
        [SerializeField] int zone;
        [Tooltip("한 번 누른 뒤 다시 누를 수 있을 때까지 (초)")]
        [SerializeField] float cooldown = 1f;
        [Tooltip("누르면 잠깐 눌리는 버튼 머리 (비워도 됨)")]
        [SerializeField] Transform buttonHead;
        [SerializeField] float pressDepth = 0.08f;
        [Tooltip("상호작용 표시(링+E)를 띄울 지점. 비우면 버튼 머리, 그것도 없으면 장치 모델 윗면")]
        [SerializeField] Transform promptPoint;
        [Tooltip("표시에 붙일 동작 문구. 비우면 링+화살표+E 키만")]
        [SerializeField] string promptLabel = "퍼즐 리셋";
        Renderer[] modelRenderers;
        [SerializeField] AudioSource audioSource;
        [Range(0f, 1f)]
        [SerializeField] float volume = 0.6f;

        PlayerController inRange;
        float lastPressTime = -999f;
        Vector3 headRest;

        public int Zone => zone;

        void Reset()
        {
            GetComponent<Collider>().isTrigger = true;
        }

        void Awake()
        {
            if (audioSource == null) audioSource = GetComponent<AudioSource>();
            if (buttonHead != null) headRest = buttonHead.localPosition;
        }

        void OnDisable()
        {
            SetInRange(null);
        }

        void OnTriggerEnter(Collider other)
        {
            var player = other.GetComponent<PlayerController>();
            if (player != null && player.IsLocal) SetInRange(player);
        }

        void OnTriggerExit(Collider other)
        {
            if (inRange != null && other.gameObject == inRange.gameObject) SetInRange(null);
        }

        void SetInRange(PlayerController player)
        {
            if (inRange != null) inRange.Interacted -= OnInteract;
            inRange = player;
            if (inRange != null) inRange.Interacted += OnInteract;
        }

        void OnInteract()
        {
            if (Time.time - lastPressTime < cooldown) return;
            var reset = GameServices.ZoneReset;
            var role = SwitchStates.LocalRole;
            if (reset == null || role == PlayerRole.None)
            {
                Play(TempSfx.Beep); // 온라인에서 서버 구현이 아직 없을 때
                return;
            }
            lastPressTime = Time.time;
            reset.RequestReset(zone, role);
            Play(TempSfx.Chime);
            Debug.Log($"[ZoneReset] 구역 {zone} 리셋 요청 ({role})");
        }

        void Update()
        {
            if (inRange != null && !inRange.isActiveAndEnabled) SetInRange(null);
            if (inRange != null) InteractPrompt.Show(inRange, PromptPoint(), promptLabel);
            else InteractPrompt.Hint(PromptPoint()); // 먼 표시 (거리 컷은 UI가)
            if (buttonHead == null) return;
            bool pressed = Time.time - lastPressTime < 0.25f;
            var target = pressed ? headRest + Vector3.down * pressDepth : headRest;
            buttonHead.localPosition = Vector3.MoveTowards(buttonHead.localPosition, target, Time.deltaTime);
        }

        void Play(AudioClip clip)
        {
            if (audioSource != null) audioSource.PlayOneShot(clip, volume);
            else AudioSource.PlayClipAtPoint(clip, transform.position, volume);
        }

        Vector3 PromptPoint()
        {
            if (promptPoint != null) return promptPoint.position;
            if (buttonHead != null) return buttonHead.position;
            if (modelRenderers == null) modelRenderers = GetComponentsInChildren<Renderer>(true);
            return PromptPoints.TopOf(modelRenderers, transform.position + Vector3.up);
        }

        // 상호작용 표시 UI가 없을 때만 그레이박스 글자
        void OnGUI()
        {
            if (inRange == null || InteractPrompt.HasUi) return;
            var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 20 };
            GUI.Label(new Rect(0, Screen.height * 0.65f, Screen.width, 30), $"E: 퍼즐 리셋 (구역 {zone})", style);
        }
    }
}
