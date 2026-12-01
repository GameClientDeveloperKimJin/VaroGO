using Fusion;
using UnityEngine;
using VaroGO.Client;
using VaroGO.Shared;

namespace VaroGO.Net
{
    /// <summary>
    /// 매달림 구출 QTE 온라인 상태 (ui_4.md). Player_Net에 붙는다. 매달린 사람 PC(자기 플레이어의 상태 권한)가 시작·판정을 정하고,
    /// 구하는 PC는 자기 입력 결과만 RPC로 보낸다. 두 PC 모두 StartTime·GameClock으로 같은 링을 그린다.
    /// </summary>
    public class NetRescueQteState : NetworkBehaviour, IRescueQteState
    {
        [Networked] int SeqNet { get; set; }
        [Networked] double StartTimeNet { get; set; }
        [Networked] PlayerRole RescuerNet { get; set; }
        [Networked] int HangerResultNet { get; set; }
        [Networked] int RescuerResultNet { get; set; }
        [Networked] int OutcomeNet { get; set; }
        [Networked] double OutcomeTimeNet { get; set; }
        [Networked] int VariantNet { get; set; }
        [Networked] int AttemptNet { get; set; }

        bool spawned;

        public bool Ready => spawned;
        public int Seq => spawned ? SeqNet : 0;
        public double StartTime => spawned ? StartTimeNet : 0d;
        public PlayerRole Rescuer => spawned ? RescuerNet : PlayerRole.None;
        public int HangerResult => spawned ? HangerResultNet : 0;
        public int RescuerResult => spawned ? RescuerResultNet : 0;
        public int Outcome => spawned ? OutcomeNet : 0;
        public double OutcomeTime => spawned ? OutcomeTimeNet : 0d;
        public int Variant => spawned ? VariantNet : 0;
        public int Attempt => spawned ? AttemptNet : 0;

        public override void Spawned() => spawned = true;
        public override void Despawned(NetworkRunner runner, bool hasState) => spawned = false;

        public void Begin(double startTime, PlayerRole rescuer, int variant, int attempt)
        {
            if (!spawned || !HasStateAuthority) return;
            SeqNet++;
            VariantNet = variant;
            AttemptNet = attempt;
            StartTimeNet = startTime;
            RescuerNet = rescuer;
            HangerResultNet = 0;
            RescuerResultNet = 0;
            OutcomeNet = 0;
            OutcomeTimeNet = 0d;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Net] 구출 QTE 시작 #{SeqNet} 화면={variant} 기회={attempt} 구하는 사람={rescuer}");
#endif
        }

        public void SetHangerResult(int result)
        {
            if (!spawned || !HasStateAuthority || HangerResultNet != 0 || OutcomeNet != 0) return;
            HangerResultNet = result;
        }

        public void SetOutcome(int outcome, double time)
        {
            if (!spawned || !HasStateAuthority || OutcomeNet != 0) return;
            OutcomeNet = outcome;
            OutcomeTimeNet = time;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Net] 구출 QTE #{SeqNet} 판정={(outcome == 1 ? "성공" : "실패")} (매달린 {HangerResultNet}, 구하는 {RescuerResultNet})");
#endif
        }

        public void SendRescuerResult(int seq, int result)
        {
            if (!spawned || Object == null || !Object.IsValid) return;
            RPC_RescuerResult(seq, result);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_RescuerResult(int seq, int result)
        {
            if (seq != SeqNet || RescuerResultNet != 0 || OutcomeNet != 0) return;
            RescuerResultNet = result;
        }
    }
}
