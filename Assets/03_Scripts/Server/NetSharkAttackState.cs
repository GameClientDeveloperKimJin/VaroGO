using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using VaroGO.Client;
using VaroGO.Shared;

namespace VaroGO.Net
{
    /// <summary>
    /// 청상아리 공격(SharkAttackZone) 온라인 공유 상태. SharkAttackZone과 같은 오브젝트(씬에 놓인 NetworkObject 루트)에 붙는다.
    /// 점프 번호·단계·단계 시작 시각·물린 사람·점프할 발판·방향만 동기화한다 (상어 위치는 각 PC가 계산).
    /// '물림'·'떼어내기' 요청은 RPC로 방장에게 모이고, 방장의 SharkAttackZone이 받아들여 단계를 바꾼다.
    /// </summary>
    [RequireComponent(typeof(SharkAttackZone))]
    public class NetSharkAttackState : NetworkBehaviour, ISharkAttackState
    {
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int SeqNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] byte PhaseNet { get; set; }
        [Networked] double StartNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] PlayerRole TargetNet { get; set; }
        [Networked] int SpotNet { get; set; }
        [Networked] float AngleNet { get; set; }

        bool spawned;
        readonly Queue<(PlayerRole, int, int)> requests = new Queue<(PlayerRole, int, int)>();
        bool Valid => spawned && Object != null && Object.IsValid;

        public bool Ready => Valid;
        public bool HasAuthority => Valid && HasStateAuthority;
        public int Seq => Valid ? SeqNet : 0;
        public SharkPhase Phase => Valid ? (SharkPhase)PhaseNet : SharkPhase.Idle;
        public double PhaseStart => Valid ? StartNet : 0;
        public PlayerRole Target => Valid ? TargetNet : PlayerRole.None;
        public int Spot => Valid ? SpotNet : 0;
        public float Angle => Valid ? AngleNet : 0f;
        public event Action Changed;

        public override void Spawned()
        {
            spawned = true;
            Changed?.Invoke();
        }

        public override void Despawned(NetworkRunner runner, bool hasState) => spawned = false;

        public void RequestBite(PlayerRole role, int seq) => Request(role, seq, 1);
        public void RequestRelease(PlayerRole helper, int seq) => Request(helper, seq, 2);

        void Request(PlayerRole role, int seq, int kind)
        {
            if (!Valid) return;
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

        public void SetAttack(int seq, SharkPhase phase, double start, PlayerRole target, int spot, float angle)
        {
            if (!HasAuthority) return;
            SeqNet = seq;
            PhaseNet = (byte)phase;
            StartNet = start;
            TargetNet = target;
            SpotNet = spot;
            AngleNet = angle;
            Changed?.Invoke();
        }

        void OnValuesChanged()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Net] 청상아리 점프#{SeqNet} {(SharkPhase)PhaseNet} 발판={SpotNet} 물림={TargetNet} (권한={HasStateAuthority})");
#endif
            Changed?.Invoke();
        }
    }
}
