using System;
using UnityEngine;

namespace VaroGO.Client
{
    // Stage2 Z6 박쥐 잡기 공유 상태. 박쥐가 누구를 언제 잡았는지만 공유한다 (비행·운반 경로는 시계로 각 PC가 계산).
    // 온라인 구현: VaroGO.Net.NetChainChasmState (Z6 루트), 오프라인 구현: LocalChainChasmState.
    // 박쥐 주기(cycle)마다 한 번만 잡을 수 있다. role: 0 = 레드, 1 = 블루. offset = 그 주기 시작부터 잡은 순간까지 (초).
    public interface IChainChasmState
    {
        bool Ready { get; }
        bool TryGetGrab(int bat, out int cycle, out int role, out Vector3 start, out Vector3 end, out float offset);
        void RequestGrab(int bat, int cycle, int role, Vector3 start, Vector3 end, float offset);
        event Action Changed;
    }

    public sealed class LocalChainChasmState : IChainChasmState
    {
        const int Max = 8;
        readonly int[] cycles = new int[Max], roles = new int[Max];
        readonly Vector3[] starts = new Vector3[Max], ends = new Vector3[Max];
        readonly float[] offsets = new float[Max];

        public LocalChainChasmState() { for (int i = 0; i < Max; i++) cycles[i] = int.MinValue; }

        public bool Ready => true;
        public event Action Changed;

        public bool TryGetGrab(int bat, out int cycle, out int role, out Vector3 start, out Vector3 end, out float offset)
        {
            bool ok = bat >= 0 && bat < Max && cycles[bat] != int.MinValue;
            cycle = ok ? cycles[bat] : int.MinValue; role = ok ? roles[bat] : -1;
            start = ok ? starts[bat] : Vector3.zero; end = ok ? ends[bat] : Vector3.zero; offset = ok ? offsets[bat] : 0f;
            return ok;
        }

        public void RequestGrab(int bat, int cycle, int role, Vector3 start, Vector3 end, float offset)
        {
            if (bat < 0 || bat >= Max || cycles[bat] == cycle) return;
            cycles[bat] = cycle; roles[bat] = role; starts[bat] = start; ends[bat] = end; offsets[bat] = offset;
            Changed?.Invoke();
        }
    }
}
