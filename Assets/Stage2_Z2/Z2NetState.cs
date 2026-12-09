using Fusion;
using UnityEngine;
using VaroGO.Shared;
using VaroGO.Net;
namespace HiddenPath.Stage2Z2
{
    [RequireComponent(typeof(Z2Sequence))]
    public class Z2NetState:NetworkBehaviour,IZ2Transport
    {
        [Networked] int Red {get;set;}
        [Networked] int Blue {get;set;}
        [Networked] int RedMask {get;set;}
        [Networked] int BlueMask {get;set;}
        [Networked] double RedAt {get;set;}
        [Networked] double BlueAt {get;set;}
        [Networked] int Revision {get;set;}
        [Networked] NetworkBool Initialized {get;set;}
        Z2Sequence sequence;bool ready;int seen=-1;
        void Awake(){sequence=GetComponent<Z2Sequence>();sequence.Transport=this;}
        public override void Spawned(){ready=true;if(HasStateAuthority&&!Initialized){sequence.ResetLocal();Publish();Initialized=true;}Sync();}
        public override void Despawned(NetworkRunner runner,bool hasState){ready=false;}
        public override void Render(){Sync();}
        void Sync(){if(!ready||seen==Revision)return;seen=Revision;sequence.SetSnapshot(Red,Blue,RedMask,BlueMask,RedAt,BlueAt,Revision);}
        void Publish(){Red=sequence.RedIndex;Blue=sequence.BlueIndex;RedMask=sequence.RedUsed;BlueMask=sequence.BlueUsed;RedAt=sequence.RedTime;BlueAt=sequence.BlueTime;Revision++;seen=Revision;}
        public void RequestStep(PlayerRole role,int index){if(ready)RPC_Step(role,index);}
        public void RequestReset(Vector3 at){if(ready)RPC_Reset(at);}
        bool Sender(PlayerRole role,RpcInfo info,out NetPlayer player)
        {player=NetPlayer.Find(role);return player&&player.Object&&player.Object.StateAuthority==info.Source;}
        [Rpc(RpcSources.All,RpcTargets.StateAuthority)]
        void RPC_Step(PlayerRole role,int index,RpcInfo info=default)
        {
            if(!Sender(role,info,out var player)||index<0||index>=sequence.Count){Reject("밟음: 보낸 사람·번호가 맞지 않음",role,index,0);return;}
            var platform=(role==PlayerRole.A_Red?sequence.redPlatforms:sequence.bluePlatforms)[index];
            // 엉뚱한 발판 요청은 막되, 위치 지연은 봐준다: 발판의 "지금 위치"가 아니라 발판이 오가는 길(출발점~끝점)까지의 거리로 잰다.
            // 예전에는 지금 위치와 4.5m를 쟀는데, 수평 발판은 초속 3m라 방장이 보는 위치가 늦으면 밟아도 거부됐다 (2026-12-09)
            Vector3 a=platform.Origin,b=platform.motion==Z2Motion.Spawn?a:a+platform.transform.rotation*platform.travel,ab=b-a,pp=player.transform.position;
            float u=ab.sqrMagnitude>1e-4f?Mathf.Clamp01(Vector3.Dot(pp-a,ab)/ab.sqrMagnitude):0f;
            float dist=Vector3.Distance(pp,a+ab*u);
            if(dist>4.5f){Reject("밟음: 발판 길에서 멀다",role,index,dist);return;}
            Sync();if(sequence.ApplyStep(role,index,Z2Sequence.Now))Publish();
        }
        [Rpc(RpcSources.All,RpcTargets.StateAuthority)]
        void RPC_Reset(Vector3 at,RpcInfo info=default)
        {
            NetPlayer player=null;foreach(var p in NetPlayer.All)if(p&&p.Object&&p.Object.IsValid&&p.Object.StateAuthority==info.Source)player=p;
            if(!player){Reject("리셋: 보낸 사람을 모름",PlayerRole.None,-1,0);return;}
            // 보낸 사람이 죽은 자리(at)로 검사한다. 방장이 보는 위치는 늦어서(떨어지는 중이면 몇 m 위) 예전 조건(y ≤ 1)에 걸려 거부되곤 했다 (2026-12-09)
            if(!Z2Sequence.InArea(at)){Reject("리셋: Z2 밖 "+at,PlayerRole.None,-1,0);return;}
            Sync();sequence.ResetLocal();Publish();
        }
        [System.Diagnostics.Conditional("UNITY_EDITOR"),System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        static void Reject(string why,PlayerRole role,int index,float dist){Debug.Log("[Z2] 거부 — "+why+" (역할 "+role+", 번호 "+index+", 거리 "+dist.ToString("F1")+")");}
    }
}
