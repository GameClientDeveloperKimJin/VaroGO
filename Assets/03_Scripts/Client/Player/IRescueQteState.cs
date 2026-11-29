using VaroGO.Shared;

namespace VaroGO.Client
{
    // 매달림 구출 QTE 공유 상태 (구출 UI 4종 공통, ui_4.md). 매달린 사람의 플레이어 오브젝트에 붙는다.
    // 온라인 구현: VaroGO.Net.NetRescueQteState (Player_Net, 매달린 PC가 상태 권한).
    // 오프라인: LocalRescueQteState (PlayerController가 직접 만든다).
    // 결과 값: 0 아직, 1 성공, 2 실패
    public interface IRescueQteState
    {
        bool Ready { get; }
        int Seq { get; }                 // QTE 번호. 시작할 때마다 1씩 증가 (0 = 한 번도 없음)
        double StartTime { get; }        // GameClock 기준 시작 시각 (준비 시간 포함 전)
        PlayerRole Rescuer { get; }
        int HangerResult { get; }
        int RescuerResult { get; }
        int Outcome { get; }
        double OutcomeTime { get; }      // 판정이 난 GameClock 시각
        int Variant { get; }
        int Attempt { get; }             // 이번이 몇 번째 기회인지 (1부터). 실패해도 기회가 남으면 같은 손잡기로 다시 한다             // 이번 QTE 화면 시안 (1 링, 2 합류 슬라이더, 3 진자, 4 세로 게이지). 두 PC가 같은 걸 본다

        // 매달린 PC(상태 권한)만
        void Begin(double startTime, PlayerRole rescuer, int variant, int attempt);
        void SetHangerResult(int result);
        void SetOutcome(int outcome, double time);

        // 구하는 PC → 매달린 PC
        void SendRescuerResult(int seq, int result);
    }

    // 오프라인·네트워크 미준비용. 값만 들고 있다
    public class LocalRescueQteState : IRescueQteState
    {
        public bool Ready => true;
        public int Seq { get; private set; }
        public double StartTime { get; private set; }
        public PlayerRole Rescuer { get; private set; }
        public int HangerResult { get; private set; }
        public int RescuerResult { get; private set; }
        public int Outcome { get; private set; }
        public double OutcomeTime { get; private set; }
        public int Variant { get; private set; }
        public int Attempt { get; private set; }

        public void Begin(double startTime, PlayerRole rescuer, int variant, int attempt)
        {
            Seq++;
            Variant = variant;
            Attempt = attempt;
            StartTime = startTime;
            Rescuer = rescuer;
            HangerResult = RescuerResult = Outcome = 0;
            OutcomeTime = 0d;
        }

        public void SetHangerResult(int result) { if (HangerResult == 0 && Outcome == 0) HangerResult = result; }
        public void SetOutcome(int outcome, double time) { if (Outcome != 0) return; Outcome = outcome; OutcomeTime = time; }
        public void SendRescuerResult(int seq, int result) { if (seq == Seq && RescuerResult == 0 && Outcome == 0) RescuerResult = result; }
    }
}
