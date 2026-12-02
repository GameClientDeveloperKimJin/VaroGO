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
    /// 한 번에 돌 1개: 번호·단계·단계 시작 시각·단계 시작 위치·버티는 사람만 동기화한다 (위치는 각 PC가 계산).
    /// 각 PC의 버티기 요청은 RPC로 방장에게 모이고, 방장의 RockfallZone이 받아들여 단계를 바꾼다.
    /// </summary>
    [RequireComponent(typeof(RockfallZone))]
    public class NetRockfallState : NetworkBehaviour, IRockfallState
    {
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int SeqNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] byte PhaseNet { get; set; }
        [Networked] double StartNet { get; set; }
        [Networked] float SNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] PlayerRole HolderNet { get; set; }

        bool spawned;
        readonly Queue<(PlayerRole, int, int)> requests = new Queue<(PlayerRole, int, int)>();
        bool Valid => spawned && Object != null && Object.IsValid;

        public bool Ready => Valid;
        public bool HasAuthority => Valid && HasStateAuthority;
        public int Seq => Valid ? SeqNet : 0;
        public RockPhase Phase => Valid ? (RockPhase)PhaseNet : RockPhase.Idle;
        public double PhaseStart => Valid ? StartNet : 0;
        public float PhaseS => Valid ? SNet : 0f;
        public PlayerRole Holder => Valid ? HolderNet : PlayerRole.None;
        public event Action Changed;

        public override void Spawned()
        {
            spawned = true;
            Changed?.Invoke();
        }

        public override void Despawned(NetworkRunner runner, bool hasState) => spawned = false;

        public void RequestHold(PlayerRole role, int seq)
        {
            if (!Valid) return;
            if (HasStateAuthority) requests.Enqueue((role, seq, 1));
            else RPC_Request(role, seq, 1);
        }

        public void RequestRelease(PlayerRole role, int seq, bool guardBreak)
        {
            if (!Valid) return;
            int kind = guardBreak ? 3 : 2;
            if (HasStateAuthority) requests.Enqueue((role, seq, kind));
            else RPC_Request(role, seq, kind);
        }

        public void RequestPushOff(PlayerRole role, int seq, int sideSign)
        {
            if (!Valid) return;
            int kind = sideSign >= 0 ? 4 : 5;
            if (HasStateAuthority) requests.Enqueue((role, seq, kind));
            else RPC_Request(role, seq, kind);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Request(PlayerRole role, int seq, int kind) => requests.Enqueue((role, seq, kind));

        public bool TakeRequest(out PlayerRole role, out int seq, out int kind)
        {
            if (requests.Count == 0) { role = PlayerRole.None; seq = 0; kind = 0; return false; }
            (role, seq, kind) = requests.Dequeue();
            return true;
        }

        public void SetRock(int seq, RockPhase phase, double start, float s, PlayerRole holder)
        {
            if (!HasAuthority) return;
            SeqNet = seq;
            PhaseNet = (byte)phase;
            StartNet = start;
            SNet = s;
            HolderNet = holder;
            Changed?.Invoke();
        }

        void OnValuesChanged()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Net] 낙석 돌#{SeqNet} {(RockPhase)PhaseNet} s={SNet:F1} 버팀={HolderNet} (권한={HasStateAuthority})");
#endif
            Changed?.Invoke();
        }
    }
}
