using System;
using System.Collections.Generic;
using System.Linq;

namespace VaroGO.Client
{
    // Stage2 Z5 거꾸로 문 미로 규칙 (Unity 없음 → 에디터에서 시드 1,000개 점검 가능).
    // 출처: 기획자 시제품 Assets/Stage2_Z5/Z5MazeState.cs (2026-12-02, hsh000724)를 그대로 옮기고
    //   네트워크 값에서 상태를 되살리는 Restore, 죽은 뒤 다시 뽑는 Reroll(시제품 Z5Maze.ResetRound 규칙)을 더했다.
    // 규칙 (사용자 확정 2026-12-02: 기획자 코드대로)
    //   - 4×4 방(방 번호 = 줄 × 4 + 칸), 문 24개. 문 색 0 = 레드, 1 = 블루. 역할 0 = 레드, 1 = 블루.
    //   - 자기 색 닫힌 문만 열 수 있다. 문을 열면 그 색 문이 모두 열리고 반대 색 문은 모두 닫힌다.
    //   - 문 열기 기회는 공동 1회. 연 뒤 두 사람이 각각 다른 방으로 옮기면 다시 1회.
    //   - 함정방 3곳에 들어가면 실패(두 사람 모두 사망, 배치 다시 뽑기). 두 사람이 출구 방에 모이면 통과.
    //   - 처음엔 레드 문이 모두 열려 있고, 두 시작 방(0, 3)은 열린 길로 합류할 수 있다. 출구는 열린 길만으로는 못 간다.
    public sealed class DoorMazeModel
    {
        public const int Rooms = 16, Edges = 24, TrapCount = 3;
        public static readonly int[] StartRoom = { 0, 3 };

        public readonly int[] From = new int[Edges], To = new int[Edges], Color = new int[Edges];
        public readonly bool[] Open = new bool[Edges], Trap = new bool[Rooms];
        public readonly int[] Room = { 0, 3 };
        public int Exit { get; private set; }
        public int MovedMask { get; private set; }
        public bool Credit { get; private set; } = true;
        public bool Failed { get; private set; }
        public bool Cleared => !Failed && Room[0] == Exit && Room[1] == Exit;
        public int Seed { get; private set; }

        public DoorMazeModel(int seed)
        {
            Seed = seed; int n = 0;
            for (int r = 0; r < Rooms; r++)
            {
                if (r % 4 < 3) { From[n] = r; To[n++] = r + 1; }
                if (r < 12) { From[n] = r; To[n++] = r + 4; }
            }
            var rng = new Random(seed);
            for (int attempt = 0; attempt < 20000; attempt++)
            {
                Array.Clear(Trap, 0, Rooms);
                foreach (int r in Enumerable.Range(1, 15).Where(r => r != 3).OrderBy(_ => rng.Next()).Take(TrapCount)) Trap[r] = true;
                for (int e = 0; e < Edges; e++) { Color[e] = rng.Next(2); Open[e] = Color[e] == 0; }
                Exit = Enumerable.Range(8, 8).Where(r => !Trap[r]).OrderBy(_ => rng.Next()).First();
                // 두 시작 방은 색을 바꾸기 전에 안전하게 만날 수 있고, 출구는 문을 열어야만 갈 수 있다
                if (Path(3, 0, true) != null && Path(0, Exit, false) != null && Path(0, Exit, true) == null) return;
            }
            throw new InvalidOperationException("Z5 미로를 만들지 못했다 seed=" + seed);
        }

        // 죽은 뒤 새 배치: 출구·함정·문 색이 모두 이전과 달라질 때까지 시드를 넘긴다 (시제품 ResetRound와 같은 규칙)
        public static DoorMazeModel Reroll(DoorMazeModel old)
        {
            int seed = unchecked(old.Seed + 7919);
            var next = new DoorMazeModel(seed);
            while (next.Exit == old.Exit || next.Trap.SequenceEqual(old.Trap) || next.Color.SequenceEqual(old.Color))
                next = new DoorMazeModel(++seed);
            return next;
        }

        // 네트워크로 받은 진행 상태를 덮어쓴다 (배치는 시드로 같게 만들어진다)
        public void Restore(int openMask, bool credit, int movedMask, int roomRed, int roomBlue)
        {
            for (int e = 0; e < Edges; e++) Open[e] = (openMask & (1 << e)) != 0;
            Credit = credit;
            MovedMask = movedMask;
            Room[0] = roomRed;
            Room[1] = roomBlue;
            Failed = false;
        }

        public int OpenMask
        {
            get { int m = 0; for (int e = 0; e < Edges; e++) if (Open[e]) m |= 1 << e; return m; }
        }

        public int Edge(int a, int b)
        { for (int e = 0; e < Edges; e++) if ((From[e] == a && To[e] == b) || (To[e] == a && From[e] == b)) return e; return -1; }

        public bool TryOpen(int actor, int edge)
        {
            if (actor < 0 || actor > 1 || edge < 0 || edge >= Edges || Failed || Cleared || !Credit || Open[edge] || Color[edge] != actor) return false;
            if (Room[actor] != From[edge] && Room[actor] != To[edge]) return false;
            for (int e = 0; e < Edges; e++) Open[e] = Color[e] == actor;
            Credit = false; MovedMask = 0; return true;
        }

        public bool TryMove(int actor, int next)
        {
            if (actor < 0 || actor > 1 || next < 0 || next >= Rooms || Failed || Cleared) return false;
            int e = Edge(Room[actor], next); if (e < 0 || !Open[e]) return false;
            Room[actor] = next;
            if (!Credit) { MovedMask |= 1 << actor; if (MovedMask == 3) { Credit = true; MovedMask = 0; } }
            if (Trap[next]) Failed = true;
            return true;
        }

        public int[] Path(int start, int end, bool onlyOpen)
        {
            var q = new Queue<int>(); var previous = Enumerable.Repeat(-1, Rooms).ToArray(); previous[start] = start; q.Enqueue(start);
            while (q.Count > 0)
            {
                int a = q.Dequeue(); if (a == end) break;
                for (int e = 0; e < Edges; e++)
                {
                    int b = From[e] == a ? To[e] : To[e] == a ? From[e] : -1;
                    if (b < 0 || Trap[b] || previous[b] >= 0 || (onlyOpen && !Open[e])) continue;
                    previous[b] = a; q.Enqueue(b);
                }
            }
            if (previous[end] < 0) return null; var path = new List<int>();
            for (int n = end; ; n = previous[n]) { path.Add(n); if (n == start) break; }
            path.Reverse(); return path.ToArray();
        }

        // 기획자 Z5MazeBuilder.Audit와 같은 점검 (+ 다시 뽑기 규칙)
        public static string Audit(int seeds = 1000)
        {
            int actions = 0;
            for (int seed = 0; seed < seeds; seed++)
            {
                var s = new DoorMazeModel(seed);
                if (s.Trap.Count(t => t) != TrapCount || s.Room[0] == s.Room[1]) throw new Exception("초기 배치 이상 seed=" + seed);
                var meet = s.Path(3, 0, true); foreach (int room in meet.Skip(1)) if (!s.TryMove(1, room)) throw new Exception("합류 실패 seed=" + seed);
                var path = s.Path(0, s.Exit, false);
                foreach (int room in path.Skip(1))
                {
                    int e = s.Edge(s.Room[0], room);
                    if (!s.Open[e])
                    {
                        if (s.TryOpen(1 - s.Color[e], e)) throw new Exception("다른 역할이 열림 seed=" + seed);
                        if (!s.TryOpen(s.Color[e], e) || s.Credit) throw new Exception("열기/기회 이상 seed=" + seed);
                        if (Enumerable.Range(0, Edges).Any(i => s.Color[i] != s.Color[e] && s.Open[i])) throw new Exception("반대 색이 안 닫힘 seed=" + seed);
                        if (Enumerable.Range(0, Edges).Any(i => s.Color[i] == s.Color[e] && !s.Open[i])) throw new Exception("같은 색이 안 열림 seed=" + seed);
                        if (!s.TryMove(0, room) || s.Credit) throw new Exception("기회가 너무 일찍 회복 seed=" + seed);
                        if (!s.TryMove(1, room) || !s.Credit) throw new Exception("기회 회복 실패 seed=" + seed); actions++;
                    }
                    else if (!s.TryMove(0, room) || !s.TryMove(1, room)) throw new Exception("열린 길 통과 실패 seed=" + seed);
                }
                if (!s.Cleared || s.Failed) throw new Exception("출구 도달 실패 seed=" + seed);
                var trap = new DoorMazeModel(seed); int t0 = Enumerable.Range(0, Rooms).First(i => trap.Trap[i]); int edge = Enumerable.Range(0, Edges).First(i => trap.From[i] == t0 || trap.To[i] == t0);
                trap.Room[0] = trap.From[edge] == t0 ? trap.To[edge] : trap.From[edge]; trap.Open[edge] = true;
                if (!trap.TryMove(0, t0) || !trap.Failed || trap.Cleared) throw new Exception("함정 실패 판정 이상 seed=" + seed);
                // 다시 뽑기: 출구·함정·색이 모두 달라야 한다. 네트워크 복원 후 같은 상태여야 한다
                var next = Reroll(s);
                if (next.Exit == s.Exit || next.Trap.SequenceEqual(s.Trap) || next.Color.SequenceEqual(s.Color)) throw new Exception("다시 뽑기 이상 seed=" + seed);
                var copy = new DoorMazeModel(next.Seed); copy.Restore(next.OpenMask, next.Credit, next.MovedMask, next.Room[0], next.Room[1]);
                if (copy.Exit != next.Exit || !copy.Trap.SequenceEqual(next.Trap) || !copy.Color.SequenceEqual(next.Color) || copy.OpenMask != next.OpenMask) throw new Exception("복원 이상 seed=" + seed);
            }
            return seeds + "개 시드 통과, 공동 기회 사용 " + actions + "회 (합류·출구 경로, 역할 제한, 반대 색 닫힘, 같은 색 열림, 함정 실패, 다시 뽑기, 복원)";
        }
    }
}
