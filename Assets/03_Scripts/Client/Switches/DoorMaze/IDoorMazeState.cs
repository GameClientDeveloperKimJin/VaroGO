using System;

namespace VaroGO.Client
{
    // Stage2 Z5 거꾸로 문 미로 공유 상태. 온라인 구현: VaroGO.Net.NetDoorMazeState (같은 오브젝트),
    // 오프라인 구현: LocalDoorMazeState. 클라 코드는 Fusion을 모르고 이 인터페이스만 본다.
    // 역할 번호: 0 = 레드(A_Red), 1 = 블루(B_Blue). 요청에는 지금 라운드를 함께 보내 이전 라운드 요청을 버린다.
    public interface IDoorMazeState
    {
        bool Ready { get; }          // 첫 배치가 정해졌는가
        int Round { get; }           // 1부터. 함정으로 실패할 때마다 1씩 증가 (새 배치)
        int Seed { get; }            // 배치(문 색·함정·출구)는 시드로 모든 PC에서 같게 만들어진다
        int OpenMask { get; }        // 열린 문 비트 (24개)
        bool Credit { get; }         // 공동 문 열기 기회가 남았는가
        int MovedMask { get; }       // 기회를 쓴 뒤 방을 옮긴 역할 비트 (1 = 레드, 2 = 블루)
        int RoomRed { get; }
        int RoomBlue { get; }
        int EnteredMask { get; }     // 자기 시작 방에 들어간 역할 비트 → 그 입구가 닫힌다
        int FailCount { get; }
        bool Cleared { get; }        // 두 사람이 출구 방에 모였다 (한 번 켜지면 그대로)
        event Action Changed;        // 모든 PC. 값이 바뀌면
        event Action Failed;         // 모든 PC. 누군가 함정방에 들어가 새 배치가 시작됨 → 붕괴 연출 후 각자 시작 방으로

        void RequestOpen(int actor, int edge, int round);
        void ReportRoom(int actor, int room, int round);
        void ReportEnter(int actor, int round);
    }
}
