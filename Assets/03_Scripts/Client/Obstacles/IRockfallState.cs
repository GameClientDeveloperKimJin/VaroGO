using System;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // 낙석 돌 하나의 단계. 한 번에 1개만 있다. 값은 뒤에만 추가
    public enum RockPhase : byte
    {
        Idle = 0,       // 아무도 근처에 없음 (멈춤)
        Wait = 1,       // 앞 돌이 처리된 뒤 다음 돌까지 대기
        Telegraph = 2,  // 예고: 산에서 자갈·먼지, 윗 지점 그림자, 구르는 소리
        Falling = 3,    // 산에서 윗 지점으로 떨어지는 중
        Moving = 4,     // 길을 따라 굴러 내려오는 중 (PhaseS에서 시작해 일정 속도)
        Held = 5,       // 누가 버텨서 PhaseS 자리에 멈춤
        Dropping = 6,   // 길 끝 앞에서 옆으로 굴러떨어져 물로
        Shattered = 7,  // 버티기 한계 초과(가드 브레이크)로 그 자리에서 부서짐
        PushedRight = 8, // 옆에서 밀려 +Side 쪽 물로 (Holder = 민 사람)
        PushedLeft = 9,  // 옆에서 밀려 -Side 쪽 물로 (Holder = 민 사람)
    }

    // 낙석(RockfallZone) 공유 상태. 온라인 구현: VaroGO.Net.NetRockfallState (같은 오브젝트). 오프라인은 LocalRockfallState.
    // 동기화 값: 돌 번호·단계·단계 시작 시각·단계 시작 위치·버티는 사람. 위치는 각 PC가 이 값으로 계산한다.
    // 각 PC는 버티기 시작/끝만 요청하고, 권한 PC가 받아들여 단계를 바꾼다.
    public interface IRockfallState
    {
        bool Ready { get; }
        bool HasAuthority { get; }
        int Seq { get; }
        RockPhase Phase { get; }
        double PhaseStart { get; }
        float PhaseS { get; }
        PlayerRole Holder { get; }
        event Action Changed;

        void RequestHold(PlayerRole role, int seq);                    // 돌 앞에서 붙잡기
        void RequestRelease(PlayerRole role, int seq, bool guardBreak); // 놓기 (guardBreak = 한계 초과)
        void RequestPushOff(PlayerRole role, int seq, int sideSign);    // 회피 지점에서 돌 옆을 밀기 (sideSign +1 = +Side 쪽으로)

        // 권한 PC만
        void SetRock(int seq, RockPhase phase, double start, float s, PlayerRole holder);
        bool TakeRequest(out PlayerRole role, out int seq, out int kind); // kind 1 = 붙잡기, 2 = 놓기, 3 = 한계 초과, 4 = +Side로 밀기, 5 = -Side로 밀기
    }

    sealed class LocalRockfallState : IRockfallState
    {
        int seq;
        RockPhase phase;
        double start;
        float s;
        PlayerRole holder;
        readonly System.Collections.Generic.Queue<(PlayerRole, int, int)> requests = new System.Collections.Generic.Queue<(PlayerRole, int, int)>();

        public bool Ready => true;
        public bool HasAuthority => true;
        public int Seq => seq;
        public RockPhase Phase => phase;
        public double PhaseStart => start;
        public float PhaseS => s;
        public PlayerRole Holder => holder;
        public event Action Changed;

        public void RequestHold(PlayerRole role, int sq) => requests.Enqueue((role, sq, 1));
        public void RequestRelease(PlayerRole role, int sq, bool guardBreak) => requests.Enqueue((role, sq, guardBreak ? 3 : 2));
        public void RequestPushOff(PlayerRole role, int sq, int sideSign) => requests.Enqueue((role, sq, sideSign >= 0 ? 4 : 5));

        public void SetRock(int sq, RockPhase ph, double st, float pos, PlayerRole h)
        {
            seq = sq; phase = ph; start = st; s = pos; holder = h;
            Changed?.Invoke();
        }

        public bool TakeRequest(out PlayerRole role, out int sq, out int kind)
        {
            if (requests.Count == 0) { role = PlayerRole.None; sq = 0; kind = 0; return false; }
            (role, sq, kind) = requests.Dequeue();
            return true;
        }
    }
}
