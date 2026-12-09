using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z6 용암 위 철 그네 구역 관리 (Z6 루트에 붙는다). 그네·박쥐 목록, 코스 안 판정, 잡히지 않는 보호 시간, 박쥐 공유 상태를 가진다.
    // 그네·톱·용암탄은 각자 시계로 움직이고, 박쥐만 '잡힘'을 공유한다. 용암에 떨어지면 KillZone → 체크포인트 부활.
    public class ChainChasm : MonoBehaviour
    {
        [SerializeField] IronSwing[] swings = new IronSwing[0];
        [SerializeField] CarrierBat[] bats = new CarrierBat[0];
        [Tooltip("코스 구간 z 범위 (월드). 이 안에 있는 사람을 박쥐가 노린다. 출입 발판은 빼고 그네 구간만 (2026-12-02)")]
        [SerializeField] Vector2 courseZ = new Vector2(250.5f, 293.9f);
        [Tooltip("코스 구간 x 반폭 (m)")]
        [SerializeField] float courseHalfWidth = 13f;
        [Tooltip("부활·박쥐에서 풀려난 뒤 다시 잡히지 않는 시간 (초)")]
        [SerializeField] float protectSeconds = 3f;

        LocalChainChasmState local;
        IChainChasmState net;
        bool netResolved;
        readonly Dictionary<PlayerController, float> protectedUntil = new Dictionary<PlayerController, float>();
        readonly HashSet<PlayerController> hooked = new HashSet<PlayerController>();

        public IChainChasmState State
        {
            get
            {
                if (!GameServices.IsOnline) return local ?? (local = new LocalChainChasmState());
                if (!netResolved) { netResolved = true; net = GetComponent<IChainChasmState>(); }
                return net != null && net.Ready ? net : null;
            }
        }

        public double Now => GameServices.Clock != null ? GameServices.Clock.Now : 0.0;
        public IReadOnlyList<CarrierBat> Bats => bats;
        public float StartZ => courseZ.x;

        public bool InCourse(PlayerController p)
        {
            if (p == null || p.IsDead) return false;
            var pos = p.transform.position;
            return pos.z > courseZ.x && pos.z < courseZ.y && Mathf.Abs(pos.x - transform.position.x) < courseHalfWidth;
        }

        public void Protect(PlayerController p) { if (p != null) protectedUntil[p] = Time.time + protectSeconds; }

        public bool CanGrab(PlayerController p) =>
            p != null && p.IsLocal && !p.IsDead && !p.IsSeated && InCourse(p)
            && (!protectedUntil.TryGetValue(p, out float until) || Time.time >= until);

        public IronSwing NearestSwing(Vector3 p)
        {
            IronSwing best = null; float bestD = float.MaxValue;
            foreach (var s in swings)
            {
                if (s == null) continue;
                float d = Vector3.Distance(p, s.transform.position);
                if (d < bestD) { bestD = d; best = s; }
            }
            return best;
        }

        void Update()
        {
            // 부활하면 잠깐 보호 (시제품과 같음)
            foreach (var p in PlayerController.All)
            {
                if (p == null || !p.IsLocal || hooked.Contains(p)) continue;
                hooked.Add(p);
                var who = p;
                p.EventRaised += e => { if (e == PlayerEvent.Respawned) Protect(who); };
            }
        }
    }
}
