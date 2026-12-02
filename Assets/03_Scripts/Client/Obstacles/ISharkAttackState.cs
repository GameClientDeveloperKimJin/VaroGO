using System;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // 청상아리 점프 한 번의 단계. 한 번에 상어 1마리. 값은 뒤에만 추가
    public enum SharkPhase : byte
    {
        Idle = 0,       // 쉬는 중 (다음 점프 대기)
        Telegraph = 1,  // 점프할 발판 옆 바다에서 등지느러미가 맴돎 (예고)
        Leap = 2,       // 물에서 뛰쳐나와 발판 위를 넘어 반대편 바다로 (이때 발판 위에 있으면 물림)
        Bitten = 3,     // 물었다 (피격 상태). 시간이 다 되면 Dragged, 파트너가 E로 떼면 Released
        Dragged = 4,    // 문 채로 같이 바다로 떨어짐 (물린 사람은 낙사)
        Released = 5,   // 파트너가 떼어내서 상어 혼자 바다로 떨어짐
        Missed = 6,     // (예전 값, 쓰지 않음)
    }

    // 청상아리 공격(SharkAttackZone) 공유 상태. 온라인 구현: VaroGO.Net.NetSharkAttackState (같은 오브젝트). 오프라인은 LocalSharkAttackState.
    // 동기화 값: 점프 번호·단계·단계 시작 시각·물린 사람·점프할 발판 번호·점프 방향(각도). 상어 위치는 각 PC가 이 값으로 계산한다.
    // 각 PC는 자기 캐릭터가 상어에 닿으면 '물림', 파트너를 도우면 '떼어내기'를 요청하고, 권한 PC(방장)가 받아들여 단계를 바꾼다.
    public interface ISharkAttackState
    {
        bool Ready { get; }
        bool HasAuthority { get; }
        int Seq { get; }
        SharkPhase Phase { get; }
        double PhaseStart { get; }
        PlayerRole Target { get; } // 물린 사람 (Bitten 이후)
        int Spot { get; }          // 점프할 발판 번호
        float Angle { get; }       // 점프 방향 (도, 월드 Y축): 발판에서 이 방향 바다에서 나와 반대편으로
        event Action Changed;

        void RequestBite(PlayerRole role, int seq);      // 내 캐릭터가 점프하는 상어에 닿음
        void RequestRelease(PlayerRole helper, int seq); // 물린 파트너에게서 상어 떼어내기 (E)

        // 권한 PC만
        void SetAttack(int seq, SharkPhase phase, double start, PlayerRole target, int spot, float angle);
        bool TakeRequest(out PlayerRole role, out int seq, out int kind); // kind 1 = 물림, 2 = 떼어내기
    }

    sealed class LocalSharkAttackState : ISharkAttackState
    {
        int seq, spot;
        SharkPhase phase;
        double start;
        PlayerRole target;
        float angle;
        readonly System.Collections.Generic.Queue<(PlayerRole, int, int)> requests = new System.Collections.Generic.Queue<(PlayerRole, int, int)>();

        public bool Ready => true;
        public bool HasAuthority => true;
        public int Seq => seq;
        public SharkPhase Phase => phase;
        public double PhaseStart => start;
        public PlayerRole Target => target;
        public int Spot => spot;
        public float Angle => angle;
        public event Action Changed;

        public void RequestBite(PlayerRole role, int sq) => requests.Enqueue((role, sq, 1));
        public void RequestRelease(PlayerRole helper, int sq) => requests.Enqueue((helper, sq, 2));

        public void SetAttack(int sq, SharkPhase ph, double st, PlayerRole t, int sp, float a)
        {
            seq = sq; phase = ph; start = st; target = t; spot = sp; angle = a;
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
