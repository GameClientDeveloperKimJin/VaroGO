using System;

namespace VaroGO.Client
{
    // Stage2 Z7 굴러오는 물건 공유 상태. 판정 주인(오프라인 = 이 PC, 온라인 = 방장)이 물건을 고르고 굴린다(물리).
    // 다른 PC는 켜진 칸·크기·튀는지·예고 표시만 받고, 위치는 물건마다 붙은 NetworkTransform으로 받는다.
    // 예고는 PendingMax개까지 겹친다 (2026-12-09: 하나씩 따로, 더 자주 출발).
    // 온라인 구현: VaroGO.Net.NetDebrisCourseState, 오프라인 구현: LocalDebrisCourseState.
    public interface IDebrisCourseState
    {
        bool Ready { get; }
        bool IsAuthority { get; }
        int ActiveMask { get; }       // 굴러가는 칸 비트
        int HopMask { get; }          // 튀는 물건 비트 (엎드리면 넘어간다)
        float SizeOf(int slot);

        // 예고 칸 i (0 ~ DebrisPending.Max-1)
        int PendingSlotOf(int i);     // 예고 중인 풀 칸 (-1 = 없음)
        float PendingLaneOf(int i);
        float PendingSizeOf(int i);
        float PendingDirOf(int i);    // 대각선 굴림: 출발 옆 속도 (m/s, 0 = 곧게)
        bool PendingHopOf(int i);     // 튀는 물건으로 출발할지
        double WarnUntilOf(int i);    // 게임 시계 기준 예고가 끝나는 시각

        void SetPending(int i, int slot, float lane, float size, float dir, bool hop, double warnUntil);
        void SetActive(int slot, bool active, float size, bool hop);

        // 대피 홈 배치 (2026-12-10, Z7RefugeLayout): 0 = 아직 없음, 1 = A, 2 = B. 처음은 무작위.
        int RefugeLayout { get; }
        /// <summary>둘 다 기절해 돌아갈 때 반대 배치로. 어느 PC에서 불러도 된다 (온라인은 방장에게 요청, 겹친 요청은 한 번만)</summary>
        void RequestRefugeSwap();
    }

    public static class DebrisPending
    {
        /// <summary>겹쳐 뜰 수 있는 예고 수</summary>
        public const int Max = 3;
    }

    public sealed class LocalDebrisCourseState : IDebrisCourseState
    {
        readonly float[] sizes = new float[32];
        readonly int[] pSlot = { -1, -1, -1 };
        readonly float[] pLane = new float[DebrisPending.Max], pSize = new float[DebrisPending.Max], pDir = new float[DebrisPending.Max];
        readonly bool[] pHop = new bool[DebrisPending.Max];
        readonly double[] pUntil = new double[DebrisPending.Max];

        public bool Ready => true;
        public bool IsAuthority => true;
        public int RefugeLayout { get; private set; } = UnityEngine.Random.value < 0.5f ? 1 : 2;
        float nextSwap;
        public void RequestRefugeSwap()
        {
            if (UnityEngine.Time.time < nextSwap) return;
            nextSwap = UnityEngine.Time.time + 3f;
            RefugeLayout = RefugeLayout == 1 ? 2 : 1;
        }
        public int ActiveMask { get; private set; }
        public int HopMask { get; private set; }
        public float SizeOf(int slot) => slot >= 0 && slot < sizes.Length ? sizes[slot] : 1f;

        static bool Ok(int i) => i >= 0 && i < DebrisPending.Max;
        public int PendingSlotOf(int i) => Ok(i) ? pSlot[i] : -1;
        public float PendingLaneOf(int i) => Ok(i) ? pLane[i] : 0f;
        public float PendingSizeOf(int i) => Ok(i) ? pSize[i] : 0f;
        public float PendingDirOf(int i) => Ok(i) ? pDir[i] : 0f;
        public bool PendingHopOf(int i) => Ok(i) && pHop[i];
        public double WarnUntilOf(int i) => Ok(i) ? pUntil[i] : 0.0;

        public void SetPending(int i, int slot, float lane, float size, float dir, bool hop, double warnUntil)
        {
            if (!Ok(i)) return;
            pSlot[i] = slot; pLane[i] = lane; pSize[i] = size; pDir[i] = dir; pHop[i] = hop; pUntil[i] = warnUntil;
        }

        public void SetActive(int slot, bool active, float size, bool hop)
        {
            if (slot < 0 || slot >= sizes.Length) return;
            int bit = 1 << slot;
            ActiveMask = active ? ActiveMask | bit : ActiveMask & ~bit;
            HopMask = active && hop ? HopMask | bit : HopMask & ~bit;
            if (active) sizes[slot] = size;
        }
    }
}
