using System;

namespace VaroGO.Client
{
    // Stage2 Z7 굴러오는 물건 공유 상태. 판정 주인(오프라인 = 이 PC, 온라인 = 방장)이 물건을 고르고 굴린다(물리).
    // 다른 PC는 켜진 칸·크기·튀는지·예고 표시만 받고, 위치는 물건마다 붙은 NetworkTransform으로 받는다.
    // 온라인 구현: VaroGO.Net.NetDebrisCourseState, 오프라인 구현: LocalDebrisCourseState.
    public interface IDebrisCourseState
    {
        bool Ready { get; }
        bool IsAuthority { get; }
        int ActiveMask { get; }       // 굴러가는 칸 비트
        int HopMask { get; }          // 튀는 물건 비트 (엎드리면 넘어간다)
        float SizeOf(int slot);
        int PendingSlot { get; }      // 예고 중인 칸 (-1 = 없음)
        float PendingLane { get; }
        float PendingSize { get; }
        float PendingDir { get; }     // 대각선 굴림: 출발 옆 속도 (m/s, 0 = 곧게)
        double WarnUntil { get; }     // 게임 시계 기준 예고가 끝나는 시각

        void SetPending(int slot, float lane, float size, float dir, double warnUntil);
        void SetActive(int slot, bool active, float size, bool hop);
    }

    public sealed class LocalDebrisCourseState : IDebrisCourseState
    {
        readonly float[] sizes = new float[32];
        public bool Ready => true;
        public bool IsAuthority => true;
        public int ActiveMask { get; private set; }
        public int HopMask { get; private set; }
        public float SizeOf(int slot) => slot >= 0 && slot < sizes.Length ? sizes[slot] : 1f;
        public int PendingSlot { get; private set; } = -1;
        public float PendingLane { get; private set; }
        public float PendingSize { get; private set; }
        public float PendingDir { get; private set; }
        public double WarnUntil { get; private set; }

        public void SetPending(int slot, float lane, float size, float dir, double warnUntil)
        { PendingSlot = slot; PendingLane = lane; PendingSize = size; PendingDir = dir; WarnUntil = warnUntil; }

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
