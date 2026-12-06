using System;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // 낙석 돌 하나의 단계. 값은 뒤에만 추가
    public enum RockPhase : byte
    {
        Idle = 0,       // (칸 비어 있음) 아무도 근처에 없음
        Wait = 1,       // (칸 비어 있음) 앞 돌 처리 끝
        Telegraph = 2,  // 예고: 산에서 자갈·먼지, 윗 지점 그림자, 구르는 소리
        Falling = 3,    // 산에서 윗 지점으로 떨어지는 중
        Moving = 4,     // 길을 따라 굴러 내려오는 중 (PhaseS에서 시작해 일정 속도)
        Held = 5,       // 누가 버텨서 PhaseS 자리 근처에 멈춤 (점점 밀고 내려감)
        Dropping = 6,   // 길 끝을 넘어 틈으로 떨어져 물로
        Shattered = 7,  // (예전 값, 쓰지 않음)
        PushedRight = 8, // 옆에서 밀려 +Side 쪽 물로 (Holder = 민 사람)
        PushedLeft = 9,  // 옆에서 밀려 -Side 쪽 물로 (Holder = 민 사람)
        Queued = 10,     // 앞 돌(버티는 돌·줄 선 돌) 바로 뒤에 멈춰 줄 섬. PhaseS = 앞 돌의 칸 번호
    }

    // 낙석(RockfallZone) 공유 상태. 돌 여러 개(칸 SlotCount개)가 동시에 굴러온다.
    // 온라인 구현: VaroGO.Net.NetRockfallState (같은 오브젝트). 오프라인은 LocalRockfallState.
    // 칸마다 동기화: 돌 번호·단계·단계 시작 시각·단계 시작 위치·버티는 사람. 위치는 각 PC가 이 값으로 계산한다.
    // 각 PC는 버티기 시작/끝·옆에서 밀기만 요청하고, 권한 PC가 받아들여 단계를 바꾼다.
    public interface IRockfallState
    {
        bool Ready { get; }
        bool HasAuthority { get; }
        int SlotCount { get; }
        int Seq(int slot);
        RockPhase Phase(int slot);
        double PhaseStart(int slot);
        float PhaseS(int slot);
        PlayerRole Holder(int slot);
        event Action Changed;

        void RequestHold(int slot, PlayerRole role, int seq);                    // 돌 앞에서 붙잡기
        void RequestRelease(int slot, PlayerRole role, int seq, bool guardBreak); // 놓기 (guardBreak = 한계 초과)
        void RequestPushOff(int slot, PlayerRole role, int seq, int sideSign);    // 회피 지점에서 돌 옆을 밀기 (sideSign +1 = +Side 쪽으로)

        // 권한 PC만
        void SetRock(int slot, int seq, RockPhase phase, double start, float s, PlayerRole holder);
        bool TakeRequest(out int slot, out PlayerRole role, out int seq, out int kind); // kind 1 = 붙잡기, 2 = 놓기, 3 = 한계 초과, 4 = +Side로 밀기, 5 = -Side로 밀기
    }

    sealed class LocalRockfallState : IRockfallState
    {
        public const int Slots = 6;
        readonly int[] seq = new int[Slots];
        readonly RockPhase[] phase = new RockPhase[Slots];
        readonly double[] start = new double[Slots];
        readonly float[] s = new float[Slots];
        readonly PlayerRole[] holder = new PlayerRole[Slots];
        readonly System.Collections.Generic.Queue<(int, PlayerRole, int, int)> requests = new System.Collections.Generic.Queue<(int, PlayerRole, int, int)>();

        public bool Ready => true;
        public bool HasAuthority => true;
        public int SlotCount => Slots;
        public int Seq(int i) => seq[i];
        public RockPhase Phase(int i) => phase[i];
        public double PhaseStart(int i) => start[i];
        public float PhaseS(int i) => s[i];
        public PlayerRole Holder(int i) => holder[i];
        public event Action Changed;

        public void RequestHold(int slot, PlayerRole role, int sq) => requests.Enqueue((slot, role, sq, 1));
        public void RequestRelease(int slot, PlayerRole role, int sq, bool guardBreak) => requests.Enqueue((slot, role, sq, guardBreak ? 3 : 2));
        public void RequestPushOff(int slot, PlayerRole role, int sq, int sideSign) => requests.Enqueue((slot, role, sq, sideSign >= 0 ? 4 : 5));

        public void SetRock(int i, int sq, RockPhase ph, double st, float pos, PlayerRole h)
        {
            seq[i] = sq; phase[i] = ph; start[i] = st; s[i] = pos; holder[i] = h;
            Changed?.Invoke();
        }

        public bool TakeRequest(out int slot, out PlayerRole role, out int sq, out int kind)
        {
            if (requests.Count == 0) { slot = 0; role = PlayerRole.None; sq = 0; kind = 0; return false; }
            (slot, role, sq, kind) = requests.Dequeue();
            return true;
        }
    }
}
