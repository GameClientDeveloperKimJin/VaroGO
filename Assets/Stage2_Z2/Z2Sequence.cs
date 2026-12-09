using System;
using UnityEngine;
using VaroGO.Client;
using VaroGO.Shared;

namespace HiddenPath.Stage2Z2
{
    public interface IZ2Transport
    {
        void RequestStep(PlayerRole role,int index);
        void RequestReset(Vector3 at); // at = 죽은 순간의 내 위치 (방장이 보는 위치는 늦어서 쓰지 않는다)
    }
    public class Z2Sequence : MonoBehaviour
    {
        public Z2Platform[] redPlatforms,bluePlatforms;
        public Transform redStart,blueStart;
        public int RedIndex {get;private set;}
        public int BlueIndex {get;private set;}
        public int RedUsed {get;private set;}
        public int BlueUsed {get;private set;}
        public double RedTime {get;private set;}
        public double BlueTime {get;private set;}
        public int Revision {get;private set;}
        public event Action Changed;
        public IZ2Transport Transport {get;set;}
        public static double Now => GameServices.Clock!=null?GameServices.Clock.Now:Time.timeAsDouble;
        public int Count => Mathf.Min(redPlatforms.Length,bluePlatforms.Length);
        void Start(){if(!GameServices.IsOnline)ResetLocal();else Refresh();}
        // Z2 범위: 낙하 구역(Fall_Reset, x ±18 · z 62~98)에 여유 2m. 이 안에서 죽으면 처음부터 다시 한다
        public static bool InArea(Vector3 p)=>Mathf.Abs(p.x)<=20f&&p.z>=60f&&p.z<=100f;
        // 2026-12-09: 내 캐릭터가 Z2 안에서 어떤 이유로든 죽으면 리셋을 요청한다.
        // 예전에는 Fall_Reset 트리거만 요청해서, 다른 낙사 구역에 먼저 닿으면 단계가 그대로 남아 입구에 첫 발판이 없었다.
        readonly System.Collections.Generic.HashSet<PlayerController> deadSeen=new System.Collections.Generic.HashSet<PlayerController>();
        void Update()
        {
            foreach(var p in PlayerController.All)
            {
                if(p==null||!p.IsLocal)continue;
                if(!p.IsDead){deadSeen.Remove(p);continue;}
                if(!deadSeen.Add(p))continue;
                if(InArea(p.transform.position))RequestReset(p.transform.position);
            }
        }
        public bool TryStep(PlayerRole role,int index)
        {
            if(GameServices.IsOnline){Transport?.RequestStep(role,index);return false;}
            return ApplyStep(role,index,Now);
        }
        public bool ApplyStep(PlayerRole role,int index,double now)
        {
            if(index<0||index>=Count||index>30)return false;
            bool red=role==PlayerRole.A_Red;
            if(!red&&role!=PlayerRole.B_Blue)return false;
            if(index!=(red?RedIndex:BlueIndex)||(((red?RedUsed:BlueUsed)&(1<<index))!=0))return false;
            if(red){RedUsed|=1<<index;if(BlueIndex<Count-1){BlueIndex++;BlueTime=now;}}
            else{BlueUsed|=1<<index;if(RedIndex<Count-1){RedIndex++;RedTime=now;}}
            Revision++;Refresh();return true;
        }
        public void RequestReset(Vector3 at){if(GameServices.IsOnline)Transport?.RequestReset(at);else ResetLocal();}
        public void ResetLocal(){SetSnapshot(0,0,0,0,Now,Now,Revision+1);}
        public void SetSnapshot(int r,int b,int rm,int bm,double rt,double bt,int revision)
        {RedIndex=r;BlueIndex=b;RedUsed=rm;BlueUsed=bm;RedTime=rt;BlueTime=bt;Revision=revision;Refresh();}
        public void Refresh()
        {
            for(int i=0;i<redPlatforms.Length;i++)if(redPlatforms[i])redPlatforms[i].SetState(i==RedIndex,RedTime,(RedUsed&(1<<i))!=0);
            for(int i=0;i<bluePlatforms.Length;i++)if(bluePlatforms[i])bluePlatforms[i].SetState(i==BlueIndex,BlueTime,(BlueUsed&(1<<i))!=0);
            Changed?.Invoke();
        }
    }
}
