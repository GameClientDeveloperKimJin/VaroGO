using System;
using System.Collections.Generic;
using System.Linq;

namespace VaroGO.Client
{
    // Stage2 Z5 거꾸로 문 미로 배치·풀이 (Unity 없음 → 에디터에서 시드 1,000개 점검 가능).
    // 출처: 기획자 시제품 Assets/Z5Standalone/Z5Model.cs (기획 v1.0, 2026-12-04, hsh000724)의 생성·경로 탐색을 옮기고,
    //   막힘 감지용으로 "지금 상태에서 시작하는 탐색"을 더했다.
    // 방 번호 (기획서 기준): 방 = 줄 × 4 + 칸. 0번 줄 = 북쪽, 0번 칸 = 서쪽. 기획서 R01 = 방 0 (북서쪽), R16 = 방 15.
    //   게임 씬 오브젝트 이름 Room_NN_* 은 예전 번호(남쪽이 0번 줄)라 다르다: 예전 번호 = (3 - 줄) × 4 + 칸.
    // 문 24개: 0~11 = 가로로 이웃한 방 사이(줄마다 3개), 12~23 = 세로로 이웃한 방 사이. 색 0 = 빨강, 1 = 파랑, -1 = 문 없는 통로(늘 열림).
    //   -1은 기획 v1.0에서 고정 벽이었으나 늘 지나갈 수 있는 통로로 바꿨다 (사용자 결정 2026-12-12).
    public sealed class DoorMazeModel
    {
        public const int Rooms = 16, Edges = 24;
        public const int DefaultKeys = 8, DefaultTraps = 1; // 열쇠 4 → 8 (사용자 결정 2026-12-12), 함정 2 → 1 (사용자 결정 2026-12-13)
        public const int MaxKeys = 8;
        const int SpentBits = 4, MaxSpent = (1 << SpentBits) - 1; // 탐색 상태에 쓴 열쇠 수를 담는 칸

        // 기획 v1.0 고정 문 색 (Z5Config.horizontal / vertical). 문 없는 통로: R06↔R07, R09↔R10, R11↔R12, R10↔R14
        static readonly int[] Horizontal = { 1, 1, 0, 1, -1, 0, -1, 1, -1, 1, 0, 1 };
        static readonly int[] Vertical = { 0, 0, 0, 1, 1, 0, 1, 1, 0, -1, 0, 0 };

        public readonly int[] From = new int[Edges], To = new int[Edges], Color = new int[Edges];
        public readonly bool[] Trap = new bool[Rooms];
        public int Seed { get; private set; }
        public int Exit { get; private set; }
        public int[] Starts { get; private set; }     // [0] = 레드, [1] = 블루 시작 방
        public int[] Traps { get; private set; }
        public int[] Keys { get; private set; }       // 열쇠 k가 놓인 방
        public int[] ClueRooms { get; private set; }  // 단서 n이 놓인 방 (단서 수 = 2 × (함정 수 + 1))
        public List<int> Solution { get; private set; } // 생성 검사 경로: < 200 = 이동(역할×100+방), ≥ 200 = 문 전환(200+역할×24+문)

        public DoorMazeModel(int seed, int keys = DefaultKeys, int traps = DefaultTraps, bool redOpenFirst = true)
        {
            if (keys < 1 || keys > MaxKeys || traps < 0 || traps > 4) throw new ArgumentException("열쇠 1~8, 함정 0~4만 지원");
            Seed = seed;
            int e = 0;
            for (int r = 0; r < 4; r++) for (int c = 0; c < 3; c++, e++) { From[e] = r * 4 + c; To[e] = From[e] + 1; Color[e] = Horizontal[e]; }
            for (int r = 0; r < 3; r++) for (int c = 0; c < 4; c++, e++) { From[e] = r * 4 + c; To[e] = From[e] + 4; Color[e] = Vertical[e - 12]; }

            var rng = new Random(seed);
            for (int attempt = 0; attempt < 500; attempt++)
            {
                Starts = Enumerable.Range(0, Rooms).OrderBy(_ => rng.Next()).Take(2).ToArray();
                // 시작 방과 문으로 이어진 이웃 방에는 출구·함정을 두지 않는다 (문 없는 통로로 이어진 이웃도 포함)
                var candidates = Enumerable.Range(0, Rooms).Where(n => !Starts.Contains(n) && !Starts.Any(s => DoorNeighbours(s).Contains(n))).OrderBy(_ => rng.Next()).ToArray();
                if (candidates.Length < traps + 1) continue;
                Exit = candidates[0];
                Traps = candidates.Skip(1).Take(traps).ToArray();
                Keys = Enumerable.Range(0, Rooms).Where(n => !Traps.Contains(n) && n != Exit).OrderBy(_ => rng.Next()).Take(keys).ToArray();
                ClueRooms = Enumerable.Range(0, 2 * (traps + 1)).Select(n => Keys[n % keys]).ToArray();
                Array.Clear(Trap, 0, Rooms);
                foreach (int t in Traps) Trap[t] = true;
                Solution = Solve(Starts[0], Starts[1], redOpenFirst ? 0 : 1, 0, 0, true);
                if (Solution != null) return;
            }
            throw new InvalidOperationException("Z5 미로를 만들지 못했다 seed=" + seed);
        }

        // 막힘 뒤 새 배치: 시드를 넘겨 출구나 시작 방이 이전과 달라질 때까지 (시제품 F8 = seed + 7919)
        public static DoorMazeModel Reroll(DoorMazeModel old, int keys = DefaultKeys, int traps = DefaultTraps, bool redOpenFirst = true)
        {
            int seed = unchecked(old.Seed + 7919);
            var next = new DoorMazeModel(seed, keys, traps, redOpenFirst);
            while (next.Exit == old.Exit && next.Starts.SequenceEqual(old.Starts))
                next = new DoorMazeModel(++seed, keys, traps, redOpenFirst);
            return next;
        }

        public IEnumerable<int> DoorNeighbours(int r)
        {
            for (int e = 0; e < Edges; e++)
                if (From[e] == r) yield return To[e]; else if (To[e] == r) yield return From[e];
        }

        // 이 역할(0 = 레드, 1 = 블루)이 열쇠로 열 수 있는 문인가: 자기 색 문만 (사용자 결정 2026-12-12)
        public bool CanUnlock(int e, int actor) => Color[e] == actor;

        // 지금 열린 색에서 지나갈 수 있는가 (문 없는 통로는 늘 열림)
        public bool Passable(int e, int openColor) => Color[e] < 0 || Color[e] == openColor;

        public int Edge(int a, int b)
        {
            for (int e = 0; e < Edges; e++) if ((From[e] == a && To[e] == b) || (To[e] == a && From[e] == b)) return e;
            return -1;
        }

        public int KeyIndexIn(int room) { for (int k = 0; k < Keys.Length; k++) if (Keys[k] == room) return k; return -1; }

        // 단서 n이 가리키는 방: 0·1 = 출구, 2·3 = 함정①, 4·5 = 함정② … 짝수 = 줄(태양 순서), 홀수 = 칸(인물 수)
        public int ClueTarget(int n) => n < 2 ? Exit : Traps[(n - 2) / 2];
        public int ClueAmount(int n) { int t = ClueTarget(n); return n % 2 == 0 ? t / 4 + 1 : t % 4 + 1; }
        public bool ClueIsSun(int n) => n < 2;        // 황금 태양(출구) / 흠집 달(함정)
        public int ClueScratches(int n) => n < 2 ? 0 : (n - 2) / 2 + 1;
        public bool ClueIsRow(int n) => n % 2 == 0;

        int Collect(int mask, int a, int b)
        {
            for (int k = 0; k < Keys.Length; k++) if (Keys[k] == a || Keys[k] == b) mask |= 1 << k;
            return mask;
        }

        public static int Count(int x) { int n = 0; while (x != 0) { n += x & 1; x >>= 1; } return n; }

        // 두 사람 위치·열린 색·주운 열쇠·쓴 열쇠를 함께 탐색 (시제품 Solve를 지금 상태에서 시작하게 일반화).
        // allKeys = true: 열쇠를 다 줍고 출구에서 합류 (생성 검사). false: 출구에서 합류만 (막힘 감지).
        // 지금 방의 열쇠는 주운 것으로 친다 (낙관적 → 막힘 오탐이 없다). 함정 방에는 들어가지 않는다.
        int[] prevBuf, actionBuf;
        readonly Queue<int> queue = new Queue<int>();

        public List<int> Solve(int roomA, int roomB, int color, int keyMask, int spent, bool allKeys)
        {
            int bits = Keys.Length, all = (1 << bits) - 1;
            int limit = 1 << (9 + bits + SpentBits);
            if (spent > MaxSpent) return null;
            if (prevBuf == null || prevBuf.Length != limit) { prevBuf = new int[limit]; actionBuf = new int[limit]; }
            var prev = prevBuf; var action = actionBuf;
            for (int n = 0; n < limit; n++) prev[n] = -1;
            queue.Clear();
            int Pack(int a, int b, int c, int m, int u) => a | (b << 4) | (c << 8) | (m << 9) | (u << (9 + bits));
            int start = Pack(roomA, roomB, color, Collect(keyMask & all, roomA, roomB), spent);
            queue.Enqueue(start); prev[start] = start;
            while (queue.Count > 0)
            {
                int s = queue.Dequeue(), a = s & 15, b = (s >> 4) & 15, c = (s >> 8) & 1, m = (s >> 9) & all, u = s >> (9 + bits);
                if (a == Exit && b == Exit && (!allKeys || m == all))
                {
                    var route = new List<int>();
                    while (s != start) { route.Add(action[s]); s = prev[s]; }
                    route.Reverse();
                    return route;
                }
                for (int actor = 0; actor < 2; actor++)
                    for (int e = 0; e < Edges; e++)
                    {
                        int room = actor == 0 ? a : b, dest = From[e] == room ? To[e] : To[e] == room ? From[e] : -1;
                        if (dest < 0) continue;
                        int next, cmd;
                        if (Passable(e, c))
                        {
                            if (Trap[dest]) continue;
                            int na = actor == 0 ? dest : a, nb = actor == 1 ? dest : b;
                            next = Pack(na, nb, c, Collect(m, na, nb), u); cmd = actor * 100 + dest;
                        }
                        else
                        {
                            if (!CanUnlock(e, actor) || u >= Count(m) || u >= MaxSpent) continue;
                            next = Pack(a, b, 1 - c, m, u + 1); cmd = 200 + actor * 24 + e;
                        }
                        if (prev[next] >= 0) continue;
                        prev[next] = s; action[next] = cmd; queue.Enqueue(next);
                    }
            }
            return null;
        }

        // 기획자 Z5StandaloneBuilder.Audit + Z5PlayAudit.ReferenceExample + 상태 규칙(DoorMazeAuthority) 점검
        public static string Audit(int seeds = 1000)
        {
            int max = 0, stuckFound = 0;
            for (int seed = 0; seed < seeds; seed++)
            {
                var l = new DoorMazeModel(seed);
                if (l.Color.Count(x => x == 0) != 10 || l.Color.Count(x => x == 1) != 10 || l.Color.Count(x => x < 0) != 4 || l.Solution == null)
                    throw new Exception("배치 이상 seed=" + seed);
                if (l.Starts[0] == l.Starts[1]) throw new Exception("시작 방 겹침 seed=" + seed);
                foreach (int r in l.Traps.Concat(new[] { l.Exit }))
                    if (l.Starts.Contains(r) || l.Starts.Any(s => l.DoorNeighbours(s).Contains(r))) throw new Exception("시작 방 이웃 조건 seed=" + seed);
                if (l.Keys.Any(k => l.Trap[k] || k == l.Exit) || l.ClueRooms.Any(k => l.Trap[k])) throw new Exception("열쇠·단서 위치 seed=" + seed);
                max = Math.Max(max, l.Solution.Count);

                // 규칙 실행부로 생성 경로를 끝까지 따라간다 (열쇠 줍기·단서·봉인·포털 포함)
                var a = new DoorMazeAuthority(seed);
                for (int actor = 0; actor < 2; actor++) if (!a.Execute(DoorMazeCommand.Enter, actor, 0, a.Round, 0f)) throw new Exception("입장 실패 seed=" + seed);
                float now = 0f;
                void PickHere()
                {
                    for (int actor = 0; actor < 2; actor++)
                    {
                        int k = l.KeyIndexIn(a.Snap.Room(actor));
                        if (k >= 0 && (a.Snap.Keys & (1 << k)) == 0)
                        {
                            if (!a.Execute(DoorMazeCommand.PickKey, actor, k, a.Round, now)) throw new Exception("열쇠 실패 seed=" + seed);
                            if (a.Execute(DoorMazeCommand.PickKey, actor, k, a.Round, now)) throw new Exception("열쇠 중복 seed=" + seed);
                        }
                        for (int c = 0; c < l.ClueRooms.Length; c++)
                            if (l.ClueRooms[c] == a.Snap.Room(actor)) a.Execute(DoorMazeCommand.ReadClue, actor, c, a.Round, now);
                    }
                }
                PickHere();
                foreach (int cmd in l.Solution)
                {
                    now += 1f;
                    if (cmd < 200)
                    {
                        if (!a.Execute(DoorMazeCommand.Move, cmd / 100, cmd % 100, a.Round, now)) throw new Exception("이동 실패 seed=" + seed);
                    }
                    else
                    {
                        int actor = (cmd - 200) / 24, edge = (cmd - 200) % 24, before = a.Snap.Inventory;
                        if (a.Execute(DoorMazeCommand.Switch, 1 - actor, edge, a.Round, now)) throw new Exception("남의 색 문 열림 seed=" + seed);
                        if (!a.Execute(DoorMazeCommand.Switch, actor, edge, a.Round, now)) throw new Exception("문 전환 실패 seed=" + seed);
                        if (a.Snap.Inventory != before - 1) throw new Exception("열쇠 소비 이상 seed=" + seed);
                        if (a.Execute(DoorMazeCommand.Switch, actor, edge, a.Round, now)) throw new Exception("열린 문 재요청 허용 seed=" + seed);
                        if (a.Snap.Stuck) throw new Exception("정답 경로에서 막힘 오탐 seed=" + seed);
                    }
                    PickHere();
                }
                if (a.Snap.RoomA != l.Exit || a.Snap.RoomB != l.Exit) throw new Exception("합류 실패 seed=" + seed);
                if (a.Snap.Clues != (1 << l.ClueRooms.Length) - 1) throw new Exception("단서 누락 seed=" + seed);
                if (!a.Execute(DoorMazeCommand.Seal, 0, 0, a.Round, now) || !a.Snap.Unlocked) throw new Exception("봉인 실패 seed=" + seed);
                if (!a.Execute(DoorMazeCommand.Portal, 0, 0, a.Round, now) || a.Snap.Cleared) throw new Exception("포털 한 명 판정 seed=" + seed);
                if (!a.Execute(DoorMazeCommand.Portal, 1, 0, a.Round, now) || !a.Snap.Cleared) throw new Exception("공동 통과 실패 seed=" + seed);

                // 함정: 천장 붕괴 1회, 새 배치로 통째로 초기화, 입장도 풀려 입구 포털부터 다시
                var t = new DoorMazeAuthority(seed);
                t.Execute(DoorMazeCommand.Enter, 0, 0, t.Round, 0f); t.Execute(DoorMazeCommand.Enter, 1, 0, t.Round, 0f);
                int trap = l.Traps[0], edgeToTrap = -1;
                for (int e = 0; e < Edges; e++) if (l.Color[e] >= 0 && (l.From[e] == trap || l.To[e] == trap)) { edgeToTrap = e; break; }
                if (edgeToTrap >= 0)
                {
                    int beside = l.From[edgeToTrap] == trap ? l.To[edgeToTrap] : l.From[edgeToTrap];
                    t.Snap.RoomA = beside; t.Snap.Open = l.Color[edgeToTrap];
                    t.Snap.Keys = 3; t.Snap.Spent = 1; t.Snap.Clues = 5; // 초기화되는지 보려고 채워 둔다
                    int collapse = t.Snap.Collapse, round = t.Round;
                    if (!t.Execute(DoorMazeCommand.Move, 0, trap, t.Round, 0f)) throw new Exception("함정 이동 거절 seed=" + seed);
                    if (t.Snap.RoomA != t.Model.Starts[0] || t.Snap.RoomB != t.Model.Starts[1] || t.Snap.Collapse != collapse + 1 || t.Snap.Entered != 0) throw new Exception("함정 복귀 이상 seed=" + seed);
                    if (t.Round != round + 1 || t.Model.Seed == l.Seed || t.Snap.Keys != 0 || t.Snap.Spent != 0 || t.Snap.Clues != 0 || t.Snap.Open != 0 || t.Snap.Stuck) throw new Exception("함정 초기화 이상 seed=" + seed);
                    if (t.Execute(DoorMazeCommand.Move, 0, trap, round, 0f)) throw new Exception("함정 뒤 지난 라운드 요청 허용 seed=" + seed);
                    var packed = new DoorMazeSnap(); packed.CopyFrom(t.Snap);
                    if (packed.Collapse != t.Snap.Collapse || packed.Open != t.Snap.Open || packed.Stuck != t.Snap.Stuck) throw new Exception("붕괴 값 전송 이상 seed=" + seed);
                }
                // 잘못된 방 봉인은 반응 없음
                var w = new DoorMazeAuthority(seed);
                w.Execute(DoorMazeCommand.Enter, 0, 0, w.Round, 0f); w.Execute(DoorMazeCommand.Enter, 1, 0, w.Round, 0f);
                if (w.Execute(DoorMazeCommand.Seal, 0, 0, w.Round, 0f)) throw new Exception("시작 방 봉인 열림 seed=" + seed);

                // 막힘 감지: 열쇠 없이 문을 바꿀 수 없는 상태로 만들어 본다 (가진 열쇠 0, 남은 열쇠 0, 출구가 닫힌 색 너머)
                var s = new DoorMazeAuthority(seed);
                s.Execute(DoorMazeCommand.Enter, 0, 0, s.Round, 0f); s.Execute(DoorMazeCommand.Enter, 1, 0, s.Round, 0f);
                s.Snap.Keys = (1 << l.Keys.Length) - 1; s.Snap.Spent = l.Keys.Length;
                bool reach = l.Solve(s.Snap.RoomA, s.Snap.RoomB, s.Snap.Open, s.Snap.Keys, s.Snap.Spent, false) != null;
                s.CheckStuck();
                if (s.Snap.Stuck == reach) throw new Exception("막힘 판정 불일치 seed=" + seed);
                if (s.Snap.Stuck) stuckFound++;

                // 다시 뽑기: 출구나 시작 방이 달라야 하고, 같은 시드는 같은 배치
                var next = Reroll(l);
                if (next.Exit == l.Exit && next.Starts.SequenceEqual(l.Starts)) throw new Exception("다시 뽑기 이상 seed=" + seed);
                var copy = new DoorMazeModel(next.Seed);
                if (copy.Exit != next.Exit || !copy.Traps.SequenceEqual(next.Traps) || !copy.Keys.SequenceEqual(next.Keys) || !copy.Starts.SequenceEqual(next.Starts))
                    throw new Exception("같은 시드 배치 불일치 seed=" + seed);
            }
            return seeds + "개 시드 통과 (생성 조건·전체 경로 실행·열쇠 중복·열린 문 재요청·함정 복귀·잘못된 봉인·공동 통과·다시 뽑기). 최장 경로 "
                + max + "수, 열쇠 다 쓴 상태에서 막힘 " + stuckFound + "/" + seeds + "건 감지. " + ReferenceExample();
        }

        // 기획서 예시 배치(R13/R16 시작 → R05 출구) 연결·문 색 순서 확인 (Z5PlayAudit.ReferenceExample)
        static string ReferenceExample()
        {
            var l = new DoorMazeModel(1);
            int[] ra = { 12, 8, 4, 5 }, rb = { 15, 11, 7, 6, 2, 1, 0, 4 };
            int[] expected = { 0, 1, 1, 0, 1, 0, 0, 1, 1, 0 };
            var actual = new List<int>();
            for (int i = 1; i < ra.Length; i++) { int e = l.Edge(ra[i - 1], ra[i]); if (e < 0) throw new Exception("예시 A 연결 없음"); actual.Add(l.Color[e]); }
            for (int i = 1; i < rb.Length; i++) { int e = l.Edge(rb[i - 1], rb[i]); if (e < 0) throw new Exception("예시 B 연결 없음"); actual.Add(l.Color[e]); }
            if (!actual.SequenceEqual(expected)) throw new Exception("예시 문 색 다름: " + string.Join(",", actual));
            return "기획서 예시 배치 문 색 일치.";
        }
    }
}
