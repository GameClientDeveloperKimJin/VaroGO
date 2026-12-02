using UnityEngine;

namespace VaroGO.Client
{
    // C-11: 범위(트리거) 안에서 Interact를 누르면 토글한다.
    [RequireComponent(typeof(Collider))]
    public class Lever : SwitchInputBase
    {
        [Tooltip("레버 손잡이. 상태에 따라 기울인다 (비워도 됨)")]
        [SerializeField] Transform handle;
        [SerializeField] float handleAngle = 35f;
        [Tooltip("상호작용 표시(링+E)를 띄울 지점. 비우면 손잡이, 그것도 없으면 레버 위")]
        [SerializeField] Transform promptPoint;
        [Tooltip("표시에 붙일 동작 문구 (예 \"당기기\"). 비우면 링+화살표+E 키만")]
        [SerializeField] string promptLabel = "";

        PlayerController inRange;

        void Reset()
        {
            GetComponent<Collider>().isTrigger = true;
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            SetInRange(null);
        }

        void OnTriggerEnter(Collider other)
        {
            var player = LocalPlayerOf(other);
            if (player != null) SetInRange(player);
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
            if (state != null) TryRequest(!state.IsOn);
        }

        void Update()
        {
            if (inRange != null) InteractPrompt.Show(inRange, PromptPoint(), promptLabel);
            else if (state != null && SwitchStates.CanUse(state, SwitchStates.LocalRole)) InteractPrompt.Hint(PromptPoint()); // 먼 표시: 내가 쓸 수 있는 레버만
            if (handle == null || state == null) return;
            var target = Quaternion.Euler(state.IsOn ? -handleAngle : handleAngle, 0f, 0f);
            handle.localRotation = Quaternion.RotateTowards(handle.localRotation, target, 360f * Time.deltaTime);
        }

        Vector3 PromptPoint()
        {
            if (promptPoint != null) return promptPoint.position;
            if (handle != null) return handle.position;
            var b = GetComponent<Collider>().bounds;
            return new Vector3(b.center.x, b.max.y, b.center.z);
        }

        // 상호작용 표시 UI(InteractPromptUI)가 없을 때만 그레이박스 글자
        void OnGUI()
        {
            if (inRange == null || InteractPrompt.HasUi) return;
            var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 20 };
            GUI.Label(new Rect(0, Screen.height * 0.65f, Screen.width, 30), "E: 레버", style);
        }
    }
}
