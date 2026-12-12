using System;

namespace VaroGO.Client
{
    // Z5 요청 종류 (시제품 Z5Session.Execute kind 0~6과 같은 순서)
    public enum DoorMazeCommand { Enter = 0, Move = 1, Switch = 2, PickKey = 3, ReadClue = 4, Seal = 5, Portal = 6 }

    // Z5 진행 상태 (시제품 Z5Snapshot). 역할 0 = 레드, 1 = 블루. 온라인은 정수 몇 개로 묶어 보낸다(Pack*).
    public sealed class DoorMazeSnap
    {
        public int Open;            // 열린 문 색: 0 = 빨강 문 열림, 1 = 파랑 문 열림
        public int Keys;            // 주운 열쇠 비트 (팀 공용)
        public int Spent;           // 쓴 열쇠 수
        public int RoomA, RoomB;    // 판정상 지금 방
        public int PrevA, PrevB;    // 직전 방
        public int Entered;         // 입구 포털로 들어간 역할 비트 (1 = 레드, 2 = 블루)
        public int Clues;           // 읽은 단서 비트 (팀 공용)
        public bool Unlocked;       // 출구 방 봉인이 풀려 출구 포털이 열렸다
        public int Portal;          // 출구 포털에 들어간 역할 비트
        public bool Cleared;        // 두 사람 모두 포털에 들어갔다
        public bool Stuck;          // 남은 열쇠로는 두 사람이 출구에 모일 수 없다 → 잠시 뒤 새 배치
        public int WarpA, WarpB;    // 이 역할 캐릭터를 판정 방으로 옮겨야 할 때마다 1씩 증가 (입장)
        public int Collapse;        // 함정으로 천장이 무너진 횟수 (0~255 돌려 씀). 바뀌면 모든 PC가 붕괴 → 미로 안 전원 사망·부활

        public int Room(int actor) => actor == 0 ? RoomA : RoomB;
        public bool HasEntered(int actor) => (Entered & (1 << actor)) != 0;
        public int Inventory => DoorMazeModel.Count(Keys) - Spent;
        public int Warp(int actor) => actor == 0 ? WarpA : WarpB;

        public int PackRooms => (RoomA & 15) | ((RoomB & 15) << 4) | ((PrevA & 15) << 8) | ((PrevB & 15) << 12);
        public int PackFlags => (Entered & 3) | (Unlocked ? 4 : 0) | ((Portal & 3) << 3) | (Cleared ? 32 : 0) | (Stuck ? 64 : 0) | ((Open & 1) << 7) | ((Collapse & 255) << 8);
        public int PackWarps => (WarpA & 0xFFFF) | ((WarpB & 0xFFFF) << 16);

        public void Unpack(int rooms, int flags, int warps, int keys, int spent, int clues)
        {
            RoomA = rooms & 15; RoomB = (rooms >> 4) & 15; PrevA = (rooms >> 8) & 15; PrevB = (rooms >> 12) & 15;
            Entered = flags & 3; Unlocked = (flags & 4) != 0; Portal = (flags >> 3) & 3; Cleared = (flags & 32) != 0; Stuck = (flags & 64) != 0; Open = (flags >> 7) & 1; Collapse = (flags >> 8) & 255;
            WarpA = warps & 0xFFFF; WarpB = (warps >> 16) & 0xFFFF;
            Keys = keys; Spent = spent; Clues = clues;
        }

        public void CopyFrom(DoorMazeSnap s) => Unpack(s.PackRooms, s.PackFlags, s.PackWarps, s.Keys, s.Spent, s.Clues);
    }

    // Z5 미로의 판정 주인(오프라인 = 이 PC, 온라인 = 방장)이 쓰는 규칙 실행부 (시제품 Z5Session.Execute).
    // 거리 판정은 요청한 PC가 미리 한다. 여기서는 방·문 색·열쇠 수·라운드 같은 논리 조건과 문 끼임만 본다.
    public sealed class DoorMazeAuthority
    {
        // 기획 v1.0 Z5Config.seed (시험 고정 시드)
        public const int DesignerFirstSeed = 51204;

        public DoorMazeModel Model { get; private set; }
        public int Round { get; private set; }
        public readonly DoorMazeSnap Snap = new DoorMazeSnap();

        public int KeyCount = DoorMazeModel.DefaultKeys, TrapCount = DoorMazeModel.DefaultTraps;
        public bool RedOpenFirst = true;
        public float SwitchCooldown = 0.65f;
        // 열린 색(인자) 문 통로에 누가 서 있으면 true → 문 전환 거절, 열쇠 보존 (DoorMaze가 캐릭터 위치로 판정)
        public Func<int, bool> DoorwayBlocked;
        float nextSwitch;

        public DoorMazeAuthority(int seed, int keys = DoorMazeModel.DefaultKeys, int traps = DoorMazeModel.DefaultTraps, bool redOpenFirst = true)
        {
            KeyCount = keys; TrapCount = traps; RedOpenFirst = redOpenFirst;
            Model = new DoorMazeModel(seed, keys, traps, redOpenFirst);
            Round = 1;
            ResetSnap();
        }

        // 방장이 바뀌었을 때 공유 값에서 다시 만든다
        public DoorMazeAuthority(int seed, int round, DoorMazeSnap shared, int keys, int traps, bool redOpenFirst)
        {
            KeyCount = keys; TrapCount = traps; RedOpenFirst = redOpenFirst;
            Model = new DoorMazeModel(seed, keys, traps, redOpenFirst);
            Round = round;
            Snap.CopyFrom(shared);
        }

        void ResetSnap()
        {
            int warpA = Snap.WarpA, warpB = Snap.WarpB, collapse = Snap.Collapse;
            Snap.Unpack(0, 0, 0, 0, 0, 0);
            Snap.Open = RedOpenFirst ? 0 : 1;
            Snap.RoomA = Snap.PrevA = Model.Starts[0];
            Snap.RoomB = Snap.PrevB = Model.Starts[1];
            Snap.Collapse = collapse;
            Snap.WarpA = warpA; Snap.WarpB = warpB; // 순간이동 횟수는 이어서 센다 (각 PC가 바뀐 것만 보고 옮긴다)
            nextSwitch = 0f;
        }

        // 막힘 뒤 새 배치 (시제품 F8): 시작 방·열쇠·단서·출구·함정 갱신, 입구부터 다시
        public void Restart()
        {
            Model = DoorMazeModel.Reroll(Model, KeyCount, TrapCount, RedOpenFirst);
            Round++;
            ResetSnap();
        }

        public void CheckStuck()
        {
            Snap.Stuck = !Snap.Unlocked && Model.Solve(Snap.RoomA, Snap.RoomB, Snap.Open, Snap.Keys, Snap.Spent, false) == null;
        }

        // 함정 (사용자 결정 2026-12-12): 미로 전체 천장이 무너지고, 들어와 있는 사람 모두 자기 시작 방에서 부활한다.
        // 배치·주운 열쇠·열린 색·단서는 그대로. 시작 방에서 다시 모일 수 없으면 막힘 → 새 배치.
        // 출구 봉인이 이미 풀렸으면 문을 더 바꿀 수 없으므로 출구 방에서 부활한다 (갇힘 방지).
        void CollapseAll()
        {
            if (Snap.HasEntered(0)) Snap.RoomA = Snap.PrevA = Snap.Unlocked ? Model.Exit : Model.Starts[0];
            if (Snap.HasEntered(1)) Snap.RoomB = Snap.PrevB = Snap.Unlocked ? Model.Exit : Model.Starts[1];
            Snap.Collapse = (Snap.Collapse + 1) & 255;
            CheckStuck();
        }

        void Warp(int actor) { if (actor == 0) Snap.WarpA++; else Snap.WarpB++; }

        // 시험용 치트 (기획서 F3 열쇠 충전 / F8 새 퍼즐 / F7 출구 방 이동 / 열쇠 낭비 → 막힘). 에디터 봇에서만 부른다.
        public bool DebugApply(string what)
        {
            switch (what)
            {
                case "fillkeys": Snap.Keys = (1 << Model.Keys.Length) - 1; Snap.Spent = 0; Snap.Stuck = false; return true;
                case "reroll": Restart(); return true;
                case "toexit": Snap.Entered = 3; Snap.RoomA = Snap.RoomB = Snap.PrevA = Snap.PrevB = Model.Exit; Snap.WarpA++; Snap.WarpB++; return true;
                case "wastekeys": Snap.Keys = (1 << Model.Keys.Length) - 1; Snap.Spent = Model.Keys.Length; CheckStuck(); return true;
                case "stuck": Snap.Stuck = true; return true;
            }
            return false;
        }

        // 상태가 바뀌었으면 true
        public bool Execute(DoorMazeCommand cmd, int actor, int index, int round, float now)
        {
            if (round != Round || actor < 0 || actor > 1) return false;
            var s = Snap;
            if (cmd == DoorMazeCommand.Enter)
            {
                if (s.HasEntered(actor) || s.Stuck) return false;
                s.Entered |= 1 << actor;
                Warp(actor);
                return true;
            }
            if (!s.HasEntered(actor) || s.Cleared) return false;
            int room = s.Room(actor);
            switch (cmd)
            {
                case DoorMazeCommand.Move:
                {
                    if (index < 0 || index >= DoorMazeModel.Rooms || index == room) return false;
                    int edge = Model.Edge(room, index);
                    if (edge < 0 || !Model.Passable(edge, s.Open)) return false;
                    if (Model.Trap[index]) { CollapseAll(); return true; }
                    if (actor == 0) { s.PrevA = room; s.RoomA = index; } else { s.PrevB = room; s.RoomB = index; }
                    return true;
                }
                case DoorMazeCommand.Switch:
                {
                    if (s.Stuck || s.Unlocked || index < 0 || index >= DoorMazeModel.Edges) return false;
                    if (Model.Color[index] < 0 || Model.Color[index] == s.Open || s.Inventory <= 0 || now < nextSwitch) return false;
                    if (!Model.CanUnlock(index, actor)) return false; // 자기 색 문만 열 수 있다
                    if (Model.From[index] != room && Model.To[index] != room) return false;
                    if (DoorwayBlocked != null && DoorwayBlocked(s.Open)) return false;
                    s.Spent++;
                    s.Open = 1 - s.Open;
                    nextSwitch = now + SwitchCooldown;
                    CheckStuck();
                    return true;
                }
                case DoorMazeCommand.PickKey:
                {
                    if (index < 0 || index >= Model.Keys.Length || (s.Keys & (1 << index)) != 0 || Model.Keys[index] != room) return false;
                    s.Keys |= 1 << index;
                    return true;
                }
                case DoorMazeCommand.ReadClue:
                {
                    if (index < 0 || index >= Model.ClueRooms.Length || Model.ClueRooms[index] != room || (s.Clues & (1 << index)) != 0) return false;
                    s.Clues |= 1 << index;
                    return true;
                }
                case DoorMazeCommand.Seal:
                {
                    if (s.Unlocked || room != Model.Exit || s.Entered != 3 || s.RoomA != Model.Exit || s.RoomB != Model.Exit) return false;
                    s.Unlocked = true;
                    s.Stuck = false;
                    return true;
                }
                case DoorMazeCommand.Portal:
                {
                    if (!s.Unlocked || room != Model.Exit || (s.Portal & (1 << actor)) != 0) return false;
                    s.Portal |= 1 << actor;
                    s.Cleared = s.Portal == 3;
                    return true;
                }
            }
            return false;
        }
    }

    // 오프라인(혼자 테스트·한 에디터 2인 봇) 공유 상태. 요청을 바로 처리한다.
    public sealed class LocalDoorMazeState : IDoorMazeState
    {
        readonly DoorMazeAuthority a;
        readonly float stuckWait;
        float stuckAt = -1f;

        public LocalDoorMazeState(int seed, int keys, int traps, bool redOpenFirst, float switchCooldown, float stuckWait)
        {
            a = new DoorMazeAuthority(seed, keys, traps, redOpenFirst) { SwitchCooldown = switchCooldown };
            this.stuckWait = stuckWait;
        }

        public bool Ready => true;
        public int Round => a.Round;
        public int Seed => a.Model.Seed;
        public DoorMazeSnap Snap => a.Snap;
        public float StuckRemaining => a.Snap.Stuck && stuckAt >= 0f ? Math.Max(0f, stuckAt + stuckWait - UnityEngine.Time.time) : 0f;
        public event Action Changed;

        public void SetDoorwayCheck(Func<int, bool> check) => a.DoorwayBlocked = check;

        public void Request(DoorMazeCommand cmd, int actor, int index, int round)
        {
            if (!a.Execute(cmd, actor, index, round, UnityEngine.Time.time)) return;
            if (a.Snap.Stuck && stuckAt < 0f) stuckAt = UnityEngine.Time.time;
            Changed?.Invoke();
        }

        public void Tick()
        {
            if (!a.Snap.Stuck) { stuckAt = -1f; return; }
            if (stuckAt < 0f) stuckAt = UnityEngine.Time.time;
            if (UnityEngine.Time.time < stuckAt + stuckWait) return;
            a.Restart();
            stuckAt = -1f;
            Changed?.Invoke();
        }

#if UNITY_EDITOR
        public bool DebugCommand(string what)
        {
            if (!a.DebugApply(what)) return false;
            if (a.Snap.Stuck && stuckAt < 0f) stuckAt = UnityEngine.Time.time;
            Changed?.Invoke();
            return true;
        }
#endif
    }
}
