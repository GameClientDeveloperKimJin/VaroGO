using Fusion;
using UnityEngine;
using VaroGO.Client;

namespace VaroGO.Net
{
    /// <summary>
    /// Stage2 Z7 굴러오는 물건 온라인 공유 상태. DebrisCourse와 같은 오브젝트(씬에 놓인 NetworkObject)에 붙는다.
    /// 방장(상태 권한)이 물건을 고르고 굴린다. 켜진 칸·크기·튀는지·예고(대각선 방향·튀는지 포함, 3칸까지 겹침)만 공유하고, 위치는 물건마다 붙은 NetworkTransform이 보낸다.
    /// 방장이 바뀌면 새 방장이 이어서 굴린다 (물건 NetworkObject도 방장 오브젝트).
    /// </summary>
    [RequireComponent(typeof(DebrisCourse))]
    public class NetDebrisCourseState : NetworkBehaviour, IDebrisCourseState
    {
        const int Max = 16;
        const int PMax = DebrisPending.Max;
        [Networked] int ActiveNet { get; set; }
        [Networked] int HopNet { get; set; }
        [Networked, Capacity(Max)] NetworkArray<float> Sizes => default;
        // 예고 칸: 풀 칸 번호는 +1 해서 넣는다 (0 = 없음. 새로 만든 상태가 0으로 차 있어도 '예고 없음'으로 읽힌다)
        [Networked, Capacity(PMax)] NetworkArray<int> PendingSlotPlus1 => default;
        [Networked, Capacity(PMax)] NetworkArray<float> PendingLanes => default;
        [Networked, Capacity(PMax)] NetworkArray<float> PendingSizes => default;
        [Networked, Capacity(PMax)] NetworkArray<float> PendingDirs => default;
        [Networked] int PendingHopNet { get; set; }
        [Networked] double WarnUntil0 { get; set; }
        [Networked] double WarnUntil1 { get; set; }
        [Networked] double WarnUntil2 { get; set; }
        [Networked] NetworkBool Initialized { get; set; }

        bool spawned;

        public bool Ready => spawned && Initialized;
        public bool IsAuthority => spawned && HasStateAuthority;
        public int ActiveMask => spawned ? ActiveNet : 0;
        public int HopMask => spawned ? HopNet : 0;
        public float SizeOf(int slot) => spawned && slot >= 0 && slot < Max ? Mathf.Max(0.1f, Sizes[slot]) : 1f;

        bool Ok(int i) => spawned && i >= 0 && i < PMax;
        public int PendingSlotOf(int i) => Ok(i) ? PendingSlotPlus1[i] - 1 : -1;
        public float PendingLaneOf(int i) => Ok(i) ? PendingLanes[i] : 0f;
        public float PendingSizeOf(int i) => Ok(i) ? PendingSizes[i] : 0f;
        public float PendingDirOf(int i) => Ok(i) ? PendingDirs[i] : 0f;
        public bool PendingHopOf(int i) => Ok(i) && (PendingHopNet & (1 << i)) != 0;
        public double WarnUntilOf(int i) => !Ok(i) ? 0.0 : i == 0 ? WarnUntil0 : i == 1 ? WarnUntil1 : WarnUntil2;

        public override void Spawned()
        {
            spawned = true;
            if (HasStateAuthority && !Initialized)
            {
                ActiveNet = 0; HopNet = 0; PendingHopNet = 0;
                for (int i = 0; i < PMax; i++) PendingSlotPlus1.Set(i, 0);
                Initialized = true;
            }
        }

        public override void Despawned(NetworkRunner runner, bool hasState) => spawned = false;

        public void SetPending(int i, int slot, float lane, float size, float dir, bool hop, double warnUntil)
        {
            if (!IsAuthority || i < 0 || i >= PMax) return;
            PendingSlotPlus1.Set(i, slot + 1);
            PendingLanes.Set(i, lane); PendingSizes.Set(i, size); PendingDirs.Set(i, dir);
            int bit = 1 << i;
            PendingHopNet = hop ? PendingHopNet | bit : PendingHopNet & ~bit;
            if (i == 0) WarnUntil0 = warnUntil; else if (i == 1) WarnUntil1 = warnUntil; else WarnUntil2 = warnUntil;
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
