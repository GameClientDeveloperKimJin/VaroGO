using System;

namespace VaroGO.Client
{
    // Z5 미로의 판정 주인(오프라인 = 이 PC, 온라인 = 방장)이 쓰는 규칙 실행부. 오프라인 상태와 NetDoorMazeState가 함께 쓴다.
    public sealed class DoorMazeAuthority
    {
        // 기획자 시제품의 첫 시드 (MapDesign_Stage2 Z5Maze.initialSeed)
        public const int DesignerFirstSeed = 51201;

        public DoorMazeModel Model { get; private set; }
        public int Round { get; private set; }
        public int EnteredMask { get; private set; }
        public int FailCount { get; private set; }
        public bool Cleared { get; private set; }

        public DoorMazeAuthority(int seed)
        {
            Model = new DoorMazeModel(seed);
            Round = 1;
        }

        // 방장이 바뀌었을 때 공유 값에서 다시 만든다
        public DoorMazeAuthority(int seed, int round, int openMask, bool credit, int movedMask, int roomRed, int roomBlue, int entered, int failCount, bool cleared)
        {
            Model = new DoorMazeModel(seed);
            Model.Restore(openMask, credit, movedMask, roomRed, roomBlue);
            Round = round; EnteredMask = entered; FailCount = failCount; Cleared = cleared;
        }

        public bool Open(int actor, int edge, int round)
        {
            if (round != Round || Cleared) return false;
            return Model.TryOpen(actor, edge);
        }

        public bool Enter(int actor, int round)
        {
            if (round != Round || actor < 0 || actor > 1) return false;
            int bit = 1 << actor;
            if ((EnteredMask & bit) != 0) return false;
            EnteredMask |= bit;
            return true;
        }

        // 옮겼으면 true. 함정이면 바로 새 배치로 넘어간다 (FailCount 증가)
        public bool Move(int actor, int room, int round)
        {
            if (round != Round || Cleared) return false;
            if (!Model.TryMove(actor, room)) return false;
            if (Model.Failed) Fail();
            else if (Model.Cleared) Cleared = true;
            return true;
        }

        void Fail()
        {
            Model = DoorMazeModel.Reroll(Model);
            Round++;
            FailCount++;
            EnteredMask = 3; // 붕괴 뒤에는 두 사람 모두 자기 시작 방에서 다시 시작한다
        }
    }

    // 오프라인(혼자 테스트·한 에디터 2인 봇) 공유 상태. 요청을 바로 처리한다.
    public sealed class LocalDoorMazeState : IDoorMazeState
    {
        DoorMazeAuthority a;

        public LocalDoorMazeState(int seed) { a = new DoorMazeAuthority(seed); }

        public bool Ready => true;
        public int Round => a.Round;
        public int Seed => a.Model.Seed;
        public int OpenMask => a.Model.OpenMask;
        public bool Credit => a.Model.Credit;
        public int MovedMask => a.Model.MovedMask;
        public int RoomRed => a.Model.Room[0];
        public int RoomBlue => a.Model.Room[1];
        public int EnteredMask => a.EnteredMask;
        public int FailCount => a.FailCount;
        public bool Cleared => a.Cleared;
        public event Action Changed;
        public event Action Failed;

        public void RequestOpen(int actor, int edge, int round)
        {
            if (a.Open(actor, edge, round)) Changed?.Invoke();
        }

        public void ReportRoom(int actor, int room, int round)
        {
            int fails = a.FailCount;
            if (!a.Move(actor, room, round)) return;
            if (a.FailCount != fails) Failed?.Invoke();
            Changed?.Invoke();
        }

        public void ReportEnter(int actor, int round)
        {
            if (a.Enter(actor, round)) Changed?.Invoke();
        }
    }
}
