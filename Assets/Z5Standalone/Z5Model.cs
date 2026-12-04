using System;
using System.Collections.Generic;
using System.Linq;
namespace HiddenPath.Z5Standalone
{
    public sealed class Z5Layout
    {
        public int Seed, Exit; public int[] Starts,Traps,Keys,ClueRooms;
        public int[] From=new int[24],To=new int[24],Color=new int[24];
        public List<int> Solution;
        public Z5Layout(int seed,int keys,int traps,int[] horizontal,int[] vertical,bool red)
        {
            if(keys<1||keys>6||traps<0||traps>4)throw new ArgumentException("Keys 1..6, traps 0..4 supported");
            Seed=seed;int e=0;
            for(int r=0;r<4;r++)for(int c=0;c<3;c++,e++){From[e]=r*4+c;To[e]=From[e]+1;Color[e]=horizontal[e];}
            for(int r=0;r<3;r++)for(int c=0;c<4;c++,e++){From[e]=r*4+c;To[e]=From[e]+4;Color[e]=vertical[e-12];}
            var rng=new Random(seed);
            for(int attempt=0;attempt<500;attempt++)
            {
                Starts=Enumerable.Range(0,16).OrderBy(_=>rng.Next()).Take(2).ToArray();
                var candidates=Enumerable.Range(0,16).Where(n=>!Starts.Contains(n)&&!Starts.Any(s=>DoorNeighbours(s).Contains(n))).OrderBy(_=>rng.Next()).ToArray();
                if(candidates.Length<traps+1)continue;
                Exit=candidates[0];Traps=candidates.Skip(1).Take(traps).ToArray();
                Keys=Enumerable.Range(0,16).Where(n=>!Traps.Contains(n)&&n!=Exit).OrderBy(_=>rng.Next()).Take(keys).ToArray();
                ClueRooms=Enumerable.Range(0,2*(traps+1)).Select(n=>Keys[n%keys]).ToArray();
                Solution=Solve(red?0:1);if(Solution!=null)return;
            }
            throw new InvalidOperationException("No verified Z5 layout: change seed or settings");
        }
        public IEnumerable<int> DoorNeighbours(int r){for(int e=0;e<24;e++)if(Color[e]>=0){if(From[e]==r)yield return To[e];else if(To[e]==r)yield return From[e];}}
        public int Edge(int a,int b){for(int e=0;e<24;e++)if((From[e]==a&&To[e]==b)||(To[e]==a&&From[e]==b))return e;return -1;}
        int Collect(int mask,int a,int b){for(int k=0;k<Keys.Length;k++)if(Keys[k]==a||Keys[k]==b)mask|=1<<k;return mask;}
        public List<int> Solve(int initialColor)
        {
            int bits=Keys.Length, limit=1<<(9+bits+3), all=(1<<bits)-1;
            var prev=new int[limit];for(int n=0;n<limit;n++)prev[n]=-1;
            var action=new int[limit];var q=new Queue<int>();
            Func<int,int,int,int,int,int> pack=(a,b,c,m,u)=>a|(b<<4)|(c<<8)|(m<<9)|(u<<(9+bits));
            int start=pack(Starts[0],Starts[1],initialColor,Collect(0,Starts[0],Starts[1]),0);q.Enqueue(start);prev[start]=start;
            while(q.Count>0)
            {
                int s=q.Dequeue(),a=s&15,b=(s>>4)&15,c=(s>>8)&1,m=(s>>9)&all,u=s>>(9+bits);
                if(a==Exit&&b==Exit&&m==all){var route=new List<int>();while(s!=start){route.Add(action[s]);s=prev[s];}route.Reverse();return route;}
                for(int actor=0;actor<2;actor++)for(int e=0;e<24;e++)
                {
                    int room=actor==0?a:b, dest=From[e]==room?To[e]:To[e]==room?From[e]:-1;
                    if(dest<0||Color[e]<0)continue;
                    int next,cmd;
                    if(Color[e]==c){if(Traps.Contains(dest))continue;int na=actor==0?dest:a,nb=actor==1?dest:b;next=pack(na,nb,c,Collect(m,na,nb),u);cmd=actor*100+dest;}
                    else{if(u>=Count(m))continue;next=pack(a,b,1-c,m,u+1);cmd=200+actor*24+e;}
                    if(prev[next]>=0)continue;prev[next]=s;action[next]=cmd;q.Enqueue(next);
                }
            }
            return null;
        }
        public static int Count(int x){int n=0;while(x!=0){n+=x&1;x>>=1;}return n;}
    }
    [Serializable] public sealed class Z5Snapshot
    {
        public int seed,revision=1,open,keys,spent,roomA,roomB,previousA,previousB,entered,clues,portalMask,warpA,warpB;
        public bool unlocked,cleared;
        public int Room(int actor)=>actor==0?roomA:roomB;
        public void SetRoom(int actor,int room){if(actor==0)roomA=room;else roomB=room;}
        public void Warp(int actor){if(actor==0)warpA++;else warpB++;}
        public int Inventory=>Z5Layout.Count(keys)-spent;
    }
}
