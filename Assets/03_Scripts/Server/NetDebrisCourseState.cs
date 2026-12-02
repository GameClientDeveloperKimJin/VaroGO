using Fusion;
using UnityEngine;
using VaroGO.Client;

namespace VaroGO.Net
{
    /// <summary>
    /// Stage2 Z7 굴러오는 물건 온라인 공유 상태. DebrisCourse와 같은 오브젝트(씬에 놓인 NetworkObject)에 붙는다.
    /// 방장(상태 권한)이 물건을 고르고 굴린다. 켜진 칸·크기·튀는지·예고(대각선 방향 포함)만 공유하고, 위치는 물건마다 붙은 NetworkTransform이 보낸다.
    /// 방장이 바뀌면 새 방장이 이어서 굴린다 (물건 NetworkObject도 방장 오브젝트).
    /// </summary>
    [RequireComponent(typeof(DebrisCourse))]
    public class NetDebrisCourseState : NetworkBehaviour, IDebrisCourseState
    {
        const int Max = 16;
        [Networked] int ActiveNet { get; set; }
        [Networked] int HopNet { get; set; }
        [Networked, Capacity(Max)] NetworkArray<float> Sizes => default;
        [Networked] int PendingSlotNet { get; set; }
        [Networked] float PendingLaneNet { get; set; }
        [Networked] float PendingSizeNet { get; set; }
        [Networked] float PendingDirNet { get; set; }
        [Networked] double WarnUntilNet { get; set; }
        [Networked] NetworkBool Initialized { get; set; }

        bool spawned;

        public bool Ready => spawned && Initialized;
        public bool IsAuthority => spawned && HasStateAuthority;
        public int ActiveMask => spawned ? ActiveNet : 0;
        public int HopMask => spawned ? HopNet : 0;
        public float SizeOf(int slot) => spawned && slot >= 0 && slot < Max ? Mathf.Max(0.1f, Sizes[slot]) : 1f;
        public int PendingSlot => spawned ? PendingSlotNet : -1;
        public float PendingLane => spawned ? PendingLaneNet : 0f;
        public float PendingSize => spawned ? PendingSizeNet : 0f;
        public float PendingDir => spawned ? PendingDirNet : 0f;
        public double WarnUntil => spawned ? WarnUntilNet : 0.0;

        public override void Spawned()
        {
            spawned = true;
            if (HasStateAuthority && !Initialized)
            {
                ActiveNet = 0; HopNet = 0; PendingSlotNet = -1;
                Initialized = true;
            }
        }

        public override void Despawned(NetworkRunner runner, bool hasState) => spawned = false;

        public void SetPending(int slot, float lane, float size, float dir, double warnUntil)
        {
            if (!IsAuthority) return;
            PendingSlotNet = slot; PendingLaneNet = lane; PendingSizeNet = size; PendingDirNet = dir; WarnUntilNet = warnUntil;
        }

        public void SetActive(int slot, bool active, float size, bool hop)
        {
            if (!IsAuthority || slot < 0 || slot >= Max) return;
            int bit = 1 << slot;
            if (active) Sizes.Set(slot, size);
            HopNet = active && hop ? HopNet | bit : HopNet & ~bit;
            ActiveNet = active ? ActiveNet | bit : ActiveNet & ~bit;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (active) Debug.Log($"[Net] Z7 물건 {slot} 굴림 크기={size:F2} 튐={hop}");
#endif
        }
    }
}
