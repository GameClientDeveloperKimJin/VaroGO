using DG.Tweening;
using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client.UI
{
    /// <summary>
    /// 상호작용 가능 표시(InteractPromptUI) 연출. UI_InteractPrompt 프리팹 루트에 붙인다. 로컬 연출, timeScale 무관.
    ///  - 멀리(Stage 1): 작은 링이 켜질 때 톡 나타나고, 평소에는 천천히 숨쉰다
    ///  - 가까이(Stage 2): 표시 전체가 튀어나오듯 등장, 링이 천천히 돌고, 화살표가 위아래로 둥실, E 키(또는 알약)가 맥박
    /// InteractPromptUI가 위치(Marker·FarRing anchoredPosition)를 매 프레임 쓰므로, 이쪽은 크기·회전과 자식 오프셋만 덧씌운다.
    /// </summary>
    [RequireComponent(typeof(InteractPromptUI))]
    public class InteractPromptFx : MonoBehaviour
    {
        [Header("가까이")]
        [SerializeField] float popFrom = 0.55f;
        [SerializeField] float popTime = 0.25f;
        [Tooltip("링 회전 (초당 각도)")]
        [SerializeField] float ringSpin = 40f;
        [Tooltip("화살표 둥실 (px, 초당 횟수)")]
        [SerializeField] float arrowBob = 6f;
        [SerializeField] float arrowHz = 1.4f;
        [Tooltip("E 키 맥박 (크기 폭, 초당 횟수)")]
        [SerializeField] float keyPulse = 0.08f;
        [SerializeField] float keyHz = 1.6f;

        [Header("멀리")]
        [SerializeField] float farPopTime = 0.2f;
        [SerializeField] float farBreath = 0.08f;
        [SerializeField] float farHz = 0.8f;

        InteractPromptUI ui;
        int lastStage;
        float popScale = 1f;
        Tween pop;
        Transform ring, arrow;
        Vector2 arrowBase;
        bool found;
        readonly Dictionary<Transform, float> farShownAt = new();

        void Awake() => ui = GetComponent<InteractPromptUI>();

        void OnDisable()
        {
            pop?.Kill();
            popScale = 1f;
        }

        void LateUpdate()
        {
            if (ui == null) return;
            var marker = ui.MarkerRoot;
            if (marker == null) return;
            if (!found)
            {
                ring = marker.Find("Ring");
                arrow = marker.Find("Arrow");
                if (arrow is RectTransform a) arrowBase = a.anchoredPosition;
                found = true;
            }

            int stage = ui.Stage;
            if (stage == 2 && lastStage != 2)
            {
                pop?.Kill();
                popScale = popFrom;
                pop = DOTween.To(() => popScale, v => popScale = v, 1f, popTime).SetEase(Ease.OutBack, 2.2f).SetUpdate(true).SetLink(gameObject);
            }
            lastStage = stage;

            float t = Time.unscaledTime;
            if (stage == 2)
            {
                marker.localScale = Vector3.one * popScale;
                if (ring != null) ring.localRotation = Quaternion.Euler(0f, 0f, -t * ringSpin);
                if (arrow is RectTransform ar) ar.anchoredPosition = arrowBase + Vector2.up * (Mathf.Sin(t * arrowHz * Mathf.PI * 2f) * arrowBob);
                float k = 1f + keyPulse * (0.5f + 0.5f * Mathf.Sin(t * keyHz * Mathf.PI * 2f));
                if (ui.KeyRoot != null) ui.KeyRoot.localScale = Vector3.one * k;
                if (ui.PillRoot != null) ui.PillRoot.localScale = Vector3.one * Mathf.Lerp(1f, k, 0.5f);
            }

            var far = ui.FarRoot;
            if (far == null) return;
            foreach (Transform r in far)
            {
                bool on = r.gameObject.activeSelf;
                if (!on) { farShownAt.Remove(r); continue; }
                if (!farShownAt.TryGetValue(r, out float at)) { at = t; farShownAt[r] = at; }
                float appear = farPopTime > 0f ? Mathf.Clamp01((t - at) / farPopTime) : 1f;
                float breath = 1f - farBreath * (0.5f + 0.5f * Mathf.Sin((t + r.GetSiblingIndex() * 0.37f) * farHz * Mathf.PI * 2f));
                r.localScale = Vector3.one * (OutBack(appear) * breath);
            }
        }

        static float OutBack(float x)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
        }
    }
}
