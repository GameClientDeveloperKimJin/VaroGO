using System;
using Fusion;
using UnityEngine;
using VaroGO.Client;
using VaroGO.Shared;

namespace VaroGO.Net
{
    /// <summary>
    /// Stage2 Z3 상자 쌓기·방패 꽂기 온라인 공유 상태 (2026-12-09). Z3Armory와 같은 오브젝트(씬에 놓인 NetworkObject)에 붙는다.
    /// 방장(상태 권한)이 칸·꽂는 곳 값을 정한다. 값은 번호+1로 저장(0 = 비어 있음). 한 번 채워지면 되돌리지 않는다.
    /// </summary>
    [RequireComponent(typeof(LocalZ3ArmoryState))]
    public class NetZ3ArmoryState : NetworkBehaviour, IZ3ArmoryState
    {
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int Slot0Net { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int Slot1Net { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int Slot2Net { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int SocketNet { get; set; }

        bool spawned;

        public bool Ready => spawned;
        public int SlotCrate(int slot)
        {
            if (!spawned) return -1;
            switch (slot)
            {
                case 0: return Slot0Net - 1;
                case 1: return Slot1Net - 1;
                case 2: return Slot2Net - 1;
                default: return -1;
            }
        }
        public int SocketShield => spawned ? SocketNet - 1 : -1;
        public event Action Changed;

        public override void Spawned()
        {
            spawned = true;
            Changed?.Invoke();
        }

        public override void Despawned(NetworkRunner runner, bool hasState) => spawned = false;

        public void RequestPlace(int slot, int crate)
        {
            if (!spawned || Object == null || !Object.IsValid) return;
            RPC_Place(slot, crate);
        }

        public void RequestInsert(int shield, PlayerRole requester)
        {
            if (!spawned || Object == null || !Object.IsValid) return;
            RPC_Insert(shield, requester);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Place(int slot, int crate)
        {
            if (!Z3ArmoryRules.CanPlace(SlotCrate, slot, crate)) return;
            switch (slot)
            {
                case 0: Slot0Net = crate + 1; break;
                case 1: Slot1Net = crate + 1; break;
                case 2: Slot2Net = crate + 1; break;
            }
            OnValuesChanged(); // 방장 자신에게도 바로 알림 (OnChangedRender는 다음 렌더에 온다)
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Insert(int shield, PlayerRole requester)
        {
            if (SocketNet != 0 || shield < 0) return;
            SocketNet = shield + 1;
            OnValuesChanged();
        }

        void OnValuesChanged()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Net] Z3 칸={Slot0Net - 1},{Slot1Net - 1},{Slot2Net - 1} 꽂힌 방패={SocketNet - 1} (권한={HasStateAuthority})");
#endif
            Changed?.Invoke();
        }
    }
}
