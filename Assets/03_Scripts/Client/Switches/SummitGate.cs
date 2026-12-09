using System;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z7→Z8 문 (2026-12-09). 닫힘 → 둘 다 앞 구역(꼭대기)에 오면 열림 → 둘 다 뒤 구역(Z8)에 들어가면 다시 닫힘(계속).
    // 단계는 한 방향 스위치 2개(열림·봉인)로 공유한다: 둘 다 꺼짐→켜짐으로만 가서 늦게 들어온 PC도 같은 결과를 본다.
    // Door는 이 컴포넌트를 ISwitchState로 본다: on = 열림 && !봉인. 이 오브젝트에 다른 ISwitchState를 붙이지 않는다.
    public class SummitGate : MonoBehaviour, ISwitchState
    {
        [Tooltip("열림 스위치 오브젝트 (둘 다 앞 구역에 오면 켜진다)")]
        [SerializeField] GameObject openedObject;
        [Tooltip("봉인 스위치 오브젝트 (둘 다 뒤 구역에 들어가면 켜진다)")]
        [SerializeField] GameObject sealedObject;
        [Header("구역 (이 오브젝트 기준 위치)")]
        [Tooltip("앞 구역 중심: 두 사람이 모두 여기 서면 문이 열린다")]
        [SerializeField] Vector3 frontCenter = new Vector3(0f, 2f, -3f);
        [Tooltip("앞 구역 크기")]
        [SerializeField] Vector3 frontSize = new Vector3(9f, 6f, 6f);
        [Tooltip("뒤 구역 중심: 두 사람이 모두 여기 들어오면 문이 닫힌다. 문에 끼지 않게 문에서 조금 떨어뜨린다")]
        [SerializeField] Vector3 backCenter = new Vector3(0f, 2f, 17.5f);
        [Tooltip("뒤 구역 크기")]
        [SerializeField] Vector3 backSize = new Vector3(32f, 8f, 32f);

        const float CheckInterval = 0.25f;
        const float RetryInterval = 1f; // 요청이 아직 반영되지 않았을 때 다시 보내는 간격

        ISwitchState opened, sealedState;
        bool resolved, subscribed, lastOn;
        float nextCheck, nextRequest;

        public bool IsOn { get { Resolve(); return Compute(); } }
        public event Action<bool> Changed;

        // 문 상태는 구역 판정으로만 바뀐다
        public void RequestSet(bool on, PlayerRole requester) { }

        bool Compute() => opened != null && sealedState != null && opened.IsOn && !sealedState.IsOn;

        void Resolve()
        {
            if (resolved) return;
            resolved = true;
            opened = SwitchStates.Resolve(openedObject, null, this);
            sealedState = SwitchStates.Resolve(sealedObject, null, this);
        }

        void OnEnable()
        {
            Resolve();
            if (opened == null || sealedState == null) return;
            opened.Changed += OnPartChanged;
            sealedState.Changed += OnPartChanged;
            subscribed = true;
            lastOn = Compute();
        }

        void OnDisable()
        {
            if (!subscribed) return;
            opened.Changed -= OnPartChanged;
            sealedState.Changed -= OnPartChanged;
            subscribed = false;
        }

        void OnPartChanged(bool _)
        {
            bool on = Compute();
            if (on == lastOn) return;
            lastOn = on;
            Changed?.Invoke(on);
        }

        void Update()
        {
            if (!subscribed || sealedState.IsOn || Time.time < nextCheck) return;
            nextCheck = Time.time + CheckInterval;
            if (Time.time < nextRequest) return;

            bool open = opened.IsOn;
            if (!Everyone(open ? backCenter : frontCenter, open ? backSize : frontSize)) return;
            nextRequest = Time.time + RetryInterval;
            (open ? sealedState : opened).RequestSet(true, SwitchStates.LocalRole);
        }

        // 온라인은 두 사람 모두, 오프라인은 내 캐릭터만 센다 (FlightPortal과 같은 규칙)
        bool Everyone(Vector3 center, Vector3 size)
        {
            bool online = GameServices.IsOnline;
            int inside = 0;
            foreach (var p in PlayerController.All)
            {
                if (p == null || p.Role == PlayerRole.None || p.IsDead) continue;
                if (!online && !p.IsLocal) continue;
                Vector3 d = transform.InverseTransformPoint(p.transform.position) - center;
                if (Mathf.Abs(d.x) > size.x * 0.5f || Mathf.Abs(d.y) > size.y * 0.5f || Mathf.Abs(d.z) > size.z * 0.5f) continue;
                inside++;
            }
            return inside >= (online ? 2 : 1);
        }

        // 앞 구역은 초록, 뒤 구역은 파랑 상자로 표시
        void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = Color.green;
            Gizmos.DrawWireCube(frontCenter, frontSize);
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireCube(backCenter, backSize);
        }
    }
}
