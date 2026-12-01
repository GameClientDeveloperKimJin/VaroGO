using System;
using System.Collections.Generic;
using System.Linq;

namespace HiddenPath.Stage2Z5
{
    // No Unity dependencies: generation and interaction rules can be audited independently.
    public sealed class Z5MazeState
    {
        public readonly int[] From = new int[24], To = new int[24], Color = new int[24];
        public readonly bool[] Open = new bool[24], Trap = new bool[16];
        public readonly int[] Room = { 0, 3 };
        public int Exit { get; private set; }
        public int MovedMask { get; private set; }
        public bool Credit { get; private set; } = true;
        public bool Failed { get; private set; }
        public bool Cleared => !Failed && Room[0] == Exit && Room[1] == Exit;
        public int Seed { get; private set; }
        public Z5MazeState(int seed)
        {
            Seed=seed; int n=0;
            for(int r=0;r<16;r++)
            {
                if(r%4<3){From[n]=r;To[n++]=r+1;}
                if(r<12){From[n]=r;To[n++]=r+4;}
            }
            var rng=new Random(seed);
            for(int attempt=0;attempt<20000;attempt++)
            {
                Array.Clear(Trap,0,16);
                foreach(int r in Enumerable.Range(1,15).Where(r=>r!=3).OrderBy(_=>rng.Next()).Take(3)) Trap[r]=true;
                for(int e=0;e<24;e++){Color[e]=rng.Next(2);Open[e]=Color[e]==0;}
                Exit=Enumerable.Range(8,8).Where(r=>!Trap[r]).OrderBy(_=>rng.Next()).First();
                // Both starts can safely meet before changing color; the exit requires interaction.
                if(Path(3,0,true)!=null && Path(0,Exit,false)!=null && Path(0,Exit,true)==null) return;
            }
            throw new InvalidOperationException("Could not generate a solvable Z5 maze");
        }
        public int Edge(int a,int b)
        {for(int e=0;e<24;e++)if((From[e]==a&&To[e]==b)||(To[e]==a&&From[e]==b))return e;return -1;}
        public bool TryOpen(int actor,int edge)
        {
            if(actor<0||actor>1||edge<0||edge>=24||Failed||Cleared||!Credit||Open[edge]||Color[edge]!=actor)return false;
            if(Room[actor]!=From[edge]&&Room[actor]!=To[edge])return false;
            for(int e=0;e<24;e++)Open[e]=Color[e]==actor;
            Credit=false;MovedMask=0;return true;
        }
        public bool TryMove(int actor,int next)
        {
            if(actor<0||actor>1||next<0||next>=16||Failed||Cleared)return false;
            int e=Edge(Room[actor],next);if(e<0||!Open[e])return false;
            Room[actor]=next;
            if(!Credit){MovedMask|=1<<actor;if(MovedMask==3){Credit=true;MovedMask=0;}}
            if(Trap[next])Failed=true;
            return true;
        }
        public int[] Path(int start,int end,bool onlyOpen)
        {
            var q=new Queue<int>();var previous=Enumerable.Repeat(-1,16).ToArray();previous[start]=start;q.Enqueue(start);
            while(q.Count>0)
            {
                int a=q.Dequeue();if(a==end)break;
                for(int e=0;e<24;e++)
                {
                    int b=From[e]==a?To[e]:To[e]==a?From[e]:-1;
                    if(b<0||Trap[b]||previous[b]>=0||(onlyOpen&&!Open[e]))continue;
                    previous[b]=a;q.Enqueue(b);
                }
            }
            if(previous[end]<0)return null;var path=new List<int>();
            for(int n=end;;n=previous[n]){path.Add(n);if(n==start)break;}
            path.Reverse();return path.ToArray();
        }
    }
}
