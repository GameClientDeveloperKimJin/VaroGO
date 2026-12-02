using System;
using Fusion;
using UnityEngine;
using VaroGO.Client;

namespace VaroGO.Net
{
    /// <summary>
    /// Stage2 Z6 박쥐 잡기 온라인 공유 상태. ChainChasm과 같은 오브젝트(씬에 놓인 NetworkObject 루트)에 붙는다.
    /// 잡힌 사람의 PC가 잡은 순간·출발점·도착점을 보내고, 방장이 박쥐마다 주기당 한 번만 받아들인다.
    /// 모든 PC는 같은 값으로 운반 경로를 그린다 (잡힌 캐릭터 위치는 플레이어 동기화로 간다).
    /// </summary>
    [RequireComponent(typeof(ChainChasm))]
    public class NetChainChasmState : NetworkBehaviour, IChainChasmState
    {
        const int Max = 4;
        [Networked, Capacity(Max), OnChangedRender(nameof(OnValuesChanged))] NetworkArray<int> GrabCycle => default;
        [Networked, Capacity(Max)] NetworkArray<int> GrabRole => default;
        [Networked, Capacity(Max)] NetworkArray<Vector3> GrabStart => default;
        [Networked, Capacity(Max)] NetworkArray<Vector3> GrabEnd => default;
        [Networked, Capacity(Max)] NetworkArray<float> GrabOffset => default;
        [Networked] NetworkBool Initialized { get; set; }

        bool spawned;

        public bool Ready => spawned && Initialized;
        public event Action Changed;

        public override void Spawned()
        {
            spawned = true;
            if (HasStateAuthority && !Initialized)
            {
                for (int i = 0; i < Max; i++) GrabCycle.Set(i, int.MinValue);
                Initialized = true;
            }
        }

        public override void Despawned(NetworkRunner runner, bool hasState) => spawned = false;

        public bool TryGetGrab(int bat, out int cycle, out int role, out Vector3 start, out Vector3 end, out float offset)
        {
            bool ok = Ready && bat >= 0 && bat < Max && GrabCycle[bat] != int.MinValue;
            cycle = ok ? GrabCycle[bat] : int.MinValue;
            role = ok ? GrabRole[bat] : -1;
            start = ok ? GrabStart[bat] : Vector3.zero;
            end = ok ? GrabEnd[bat] : Vector3.zero;
            offset = ok ? GrabOffset[bat] : 0f;
            return ok;
        }

        public void RequestGrab(int bat, int cycle, int role, Vector3 start, Vector3 end, float offset)
        {
            if (!spawned || Object == null || !Object.IsValid) return;
            RPC_Grab(bat, cycle, role, start, end, offset);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Grab(int bat, int cycle, int role, Vector3 start, Vector3 end, float offset, RpcInfo info = default)
        {
            if (!Initialized || bat < 0 || bat >= Max || GrabCycle[bat] == cycle) return; // 이 주기에 이미 누가 잡힘
            var p = NetPlayer.Find(role == 0 ? VaroGO.Shared.PlayerRole.A_Red : VaroGO.Shared.PlayerRole.B_Blue);
            if (!p || !p.Object || p.Object.StateAuthority != info.Source) return; // 잡힌 본인만 보낼 수 있다
            GrabRole.Set(bat, role);
            GrabStart.Set(bat, start);
            GrabEnd.Set(bat, end);
            GrabOffset.Set(bat, offset);
            GrabCycle.Set(bat, cycle); // 마지막에 바꿔 OnChangedRender 때 값이 다 들어가 있게
        }

        void OnValuesChanged()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Net] Z6 박쥐 잡기 갱신 (권한={HasStateAuthority})");
#endif
            Changed?.Invoke();
        }
    }
}
