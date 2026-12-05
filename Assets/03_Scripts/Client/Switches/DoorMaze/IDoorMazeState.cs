using System;

namespace VaroGO.Client
{
    // Stage2 Z5 거꾸로 문 미로 공유 상태 (기획 v1.0). 온라인 구현: VaroGO.Net.NetDoorMazeState (같은 오브젝트),
    // 오프라인 구현: LocalDoorMazeState. 클라 코드는 Fusion을 모르고 이 인터페이스만 본다.
    // 역할 번호: 0 = 레드(A_Red), 1 = 블루(B_Blue). 요청에는 지금 라운드를 함께 보내 이전 배치의 요청을 버린다.
    public interface IDoorMazeState
    {
        bool Ready { get; }          // 첫 배치가 정해졌는가
        int Round { get; }           // 1부터. 막힘으로 새 배치가 될 때마다 1씩 증가
        int Seed { get; }            // 배치(시작 방·출구·함정·열쇠·단서)는 시드로 모든 PC에서 같게 만들어진다
        DoorMazeSnap Snap { get; }   // 진행 상태 (읽기만)
        float StuckRemaining { get; } // 막힘 → 새 배치까지 남은 초 (막힘이 아니면 0)
        event Action Changed;        // 모든 PC. 값이 바뀌면

        void Request(DoorMazeCommand cmd, int actor, int index, int round);
        void SetDoorwayCheck(Func<int, bool> check); // 판정 주인이 쓰는 문 끼임 검사 (DoorMaze가 넣는다)
        void Tick();                 // 매 프레임 (오프라인: 막힘 대기 시간 처리)
#if UNITY_EDITOR
        bool DebugCommand(string what); // 시험용 치트 (오프라인 또는 온라인 방장만)
#endif
    }
}
