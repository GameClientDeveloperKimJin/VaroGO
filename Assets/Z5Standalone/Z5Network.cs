using Fusion;
using UnityEngine;
using VaroGO.Net;
using VaroGO.Shared;
namespace HiddenPath.Z5Standalone
{
    [RequireComponent(typeof(Z5Session),typeof(NetworkObject))]
    public sealed class Z5Network : NetworkBehaviour
    {
        [Networked,OnChangedRender(nameof(Changed))] NetworkString<_512> Snapshot {get;set;}
        Z5Session session;bool ready;
        public override void Spawned()
        {
            session=GetComponent<Z5Session>();session.network=this;ready=true;
            if(HasStateAuthority){session.Initialize(session.config.randomSeedOnPlay?System.Environment.TickCount:session.config.seed);Write();}
            Changed();
        }
        public void Request(int actor,int kind,int index,int revision){if(ready)RPC_Command(actor,kind,index,revision);}
        [Rpc(RpcSources.All,RpcTargets.StateAuthority)]
        void RPC_Command(int actor,int kind,int index,int revision,RpcInfo info=default)
        {
            if(actor<0||actor>1||!ready)return;
            var player=NetPlayer.Find(actor==0?PlayerRole.A_Red:PlayerRole.B_Blue);
            if(!player||!player.Object||player.Object.StateAuthority!=info.Source)return;
            for(int a=0;a<2;a++){var p=NetPlayer.Find(a==0?PlayerRole.A_Red:PlayerRole.B_Blue);if(p)session.actors[a]=p.GetComponent<VaroGO.Client.PlayerController>();}
            if(session.Execute(actor,kind,index,revision)){session.Apply();Write();}
        }
        void Write(){Snapshot=JsonUtility.ToJson(session.State);}
        void Changed(){if(session!=null&&!string.IsNullOrEmpty(Snapshot.ToString()))session.Receive(Snapshot.ToString());}
        public override void Despawned(NetworkRunner runner,bool hasState){ready=false;}
    }
}
