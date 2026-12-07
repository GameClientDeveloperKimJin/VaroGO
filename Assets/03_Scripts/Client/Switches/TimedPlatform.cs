using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // C-11: 상태가 on인 동안만 Collider와 Renderer가 켜진다. 꺼지기 직전에 깜빡인다.
    // 남은 시간은 ISwitchDetails(자동 꺼짐 시간)가 있을 때만 알 수 있다.
    // MagicVisibility와 같은 오브젝트에 붙이지 않는다 (둘 다 Renderer를 켜고 끈다).
    // 추가 스위치(extraStateObjects)를 넣으면 연결된 스위치 중 하나라도 켜져 있으면 켜진다 (2026-12-07, 양쪽 발판으로 같은 다리 켜기).
    public class TimedPlatform : MonoBehaviour
    {
        [Tooltip("연결할 스위치 오브젝트 (상태 컴포넌트가 붙은 GameObject)")]
        [SerializeField] GameObject stateObject;
        [SerializeField, HideInInspector] MonoBehaviour stateSource; // 예전 참조. OnValidate에서 stateObject로 옮긴다
        [Tooltip("(선택) 같이 연결할 스위치들. 위 스위치와 이것들 중 하나라도 켜져 있으면 발판이 켜진다")]
        [SerializeField] GameObject[] extraStateObjects;
        [Tooltip("꺼지기 몇 초 전부터 깜빡일지")]
        [SerializeField] float blinkBefore = 1f;
        [Tooltip("초당 깜빡임 횟수")]
        [SerializeField] float blinkRate = 8f;

        ISwitchState state;
        readonly System.Collections.Generic.List<ISwitchState> states = new System.Collections.Generic.List<ISwitchState>();
        Renderer[] renderers;
        Collider[] colliders;
        bool on;
        bool started;

        void Awake()
        {
            state = SwitchStates.Resolve(stateObject, stateSource, this);
            if (state != null) states.Add(state);
            if (extraStateObjects != null)
                foreach (var go in extraStateObjects)
                {
                    if (go == null) continue;
                    var s = SwitchStates.Resolve(go, null, this);
                    if (s != null && !states.Contains(s)) states.Add(s);
                }
            renderers = GetComponentsInChildren<Renderer>(true);
            colliders = GetComponentsInChildren<Collider>(true);
        }

        void OnValidate()
        {
            if (stateObject == null && stateSource != null) stateObject = stateSource.gameObject;
        }

        void OnEnable()
        {
            if (states.Count == 0) return;
            foreach (var s in states) s.Changed += OnAnyChanged;
            OnChanged(AnyOn());
        }

        void OnDisable()
        {
            foreach (var s in states) s.Changed -= OnAnyChanged;
        }

        bool AnyOn()
        {
            foreach (var s in states) if (s.IsOn) return true;
            return false;
        }

        void OnAnyChanged(bool _) => OnChanged(AnyOn());

        void OnChanged(bool isOn)
        {
            if (started && on == isOn) return;
            if (started && on != isOn)
                GameAudio.PlayAt(isOn ? "sfx_s1_timed_platform_on" : "sfx_s1_timed_platform_off", transform.position, 0.8f, 1f, null, 5f, 35f);
            started = true;
            on = isOn;
            foreach (var c in colliders) c.enabled = isOn;
            SetRenderers(isOn);
        }

        void Update()
        {
            if (!on) return;
            // 켜진 스위치 중 가장 늦게 꺼지는 것 기준. 계속 켜져 있는(자동 꺼짐 없는) 스위치가 하나라도 있으면 깜빡이지 않는다
            double remaining = double.NegativeInfinity;
            foreach (var s in states)
            {
                if (!s.IsOn) continue;
                if (!(s is ISwitchDetails details) || details.AutoOffSeconds <= 0f) return;
                remaining = System.Math.Max(remaining, details.LastOnTime + details.AutoOffSeconds - SwitchStates.Now);
            }
            if (double.IsNegativeInfinity(remaining)) return;
            bool visible = remaining > blinkBefore || Mathf.Repeat((float)remaining * blinkRate, 1f) > 0.5f;
            SetRenderers(visible);
        }

        void SetRenderers(bool visible)
        {
            foreach (var r in renderers)
                if (r.enabled != visible) r.enabled = visible;
        }
    }
}
