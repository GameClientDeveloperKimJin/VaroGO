using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using VaroGO.Client;
using VaroGO.Shared;

namespace VaroGO.Net
{
    /// <summary>
    /// 낙석(RockfallZone) 온라인 공유 상태. RockfallZone과 같은 오브젝트(씬에 놓인 NetworkObject 루트)에 붙는다.
    /// 돌 여러 개(칸 6개)가 동시에 굴러온다. 칸마다 번호·단계·단계 시작 시각·단계 시작 위치·버티는 사람만 동기화한다 (위치는 각 PC가 계산).
    /// 각 PC의 버티기·밀기 요청은 RPC로 방장에게 모이고, 방장의 RockfallZone이 받아들여 단계를 바꾼다.
    /// </summary>
    [RequireComponent(typeof(RockfallZone))]
    public class NetRockfallState : NetworkBehaviour, IRockfallState
    {
        const int Slots = 6;
        [Networked, Capacity(Slots), OnChangedRender(nameof(OnValuesChanged))] NetworkArray<int> SeqNet => default;
        [Networked, Capacity(Slots), OnChangedRender(nameof(OnValuesChanged))] NetworkArray<byte> PhaseNet => default;
        [Networked, Capacity(Slots)] NetworkArray<double> StartNet => default;
        [Networked, Capacity(Slots)] NetworkArray<float> SNet => default;
        [Networked, Capacity(Slots), OnChangedRender(nameof(OnValuesChanged))] NetworkArray<PlayerRole> HolderNet => default;

        bool spawned;
        readonly Queue<(int, PlayerRole, int, int)> requests = new Queue<(int, PlayerRole, int, int)>();
        bool Valid => spawned && Object != null && Object.IsValid;

        public bool Ready => Valid;
        public bool HasAuthority => Valid && HasStateAuthority;
        public int SlotCount => Slots;
        public int Seq(int i) => Valid ? SeqNet[i] : 0;
        public RockPhase Phase(int i) => Valid ? (RockPhase)PhaseNet[i] : RockPhase.Idle;
        public double PhaseStart(int i) => Valid ? StartNet[i] : 0;
        public float PhaseS(int i) => Valid ? SNet[i] : 0f;
        public PlayerRole Holder(int i) => Valid ? HolderNet[i] : PlayerRole.None;
        public event Action Changed;

        public override void Spawned()
        {
            spawned = true;
            Changed?.Invoke();
        }

        public override void Despawned(NetworkRunner runner, bool hasState) => spawned = false;

        public void RequestHold(int slot, PlayerRole role, int seq) => Request(slot, role, seq, 1);
        public void RequestRelease(int slot, PlayerRole role, int seq, bool guardBreak) => Request(slot, role, seq, guardBreak ? 3 : 2);
        public void RequestPushOff(int slot, PlayerRole role, int seq, int sideSign) => Request(slot, role, seq, sideSign >= 0 ? 4 : 5);

        void Request(int slot, PlayerRole role, int seq, int kind)
        {
            if (!Valid) return;
            if (HasStateAuthority) requests.Enqueue((slot, role, seq, kind));
            else RPC_Request(slot, role, seq, kind);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Request(int slot, PlayerRole role, int seq, int kind) => requests.Enqueue((slot, role, seq, kind));

        public bool TakeRequest(out int slot, out PlayerRole role, out int seq, out int kind)
        {
            if (requests.Count == 0) { slot = 0; role = PlayerRole.None; seq = 0; kind = 0; return false; }
            (slot, role, seq, kind) = requests.Dequeue();
            return true;
        }

        public void SetRock(int i, int seq, RockPhase phase, double start, float s, PlayerRole holder)
        {
            if (!HasAuthority) return;
            SeqNet.Set(i, seq);
            PhaseNet.Set(i, (byte)phase);
            StartNet.Set(i, start);
            SNet.Set(i, s);
            HolderNet.Set(i, holder);
            Changed?.Invoke();
        }

        void OnValuesChanged() => Changed?.Invoke();
    }
}
