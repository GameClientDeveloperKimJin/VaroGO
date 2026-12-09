using System;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z3 상자 쌓기·방패 꽂기 공유 상태 (2026-12-09). 오프라인 LocalZ3ArmoryState, 온라인 NetZ3ArmoryState.
    /// 칸마다 놓인 상자 번호, 꽂힌 방패 번호를 방장(권한 PC)이 정한다. 한 번 놓이거나 꽂히면 되돌리지 않는다.
    /// </summary>
    public interface IZ3ArmoryState
    {
        /// <summary>값을 믿어도 되나 (온라인은 Spawned 뒤)</summary>
        bool Ready { get; }
        /// <summary>칸에 놓인 상자 번호. -1 = 빈 칸</summary>
        int SlotCrate(int slot);
        /// <summary>꽂힌 방패 번호. -1 = 아직</summary>
        int SocketShield { get; }
        event Action Changed;
        /// <summary>상자를 칸에 놓기 (권한 PC가 검사: 칸이 비어 있고, 위 칸이면 아래가 차 있고, 그 상자가 다른 칸에 없음)</summary>
        void RequestPlace(int slot, int crate);
        /// <summary>방패 꽂기 (권한 PC가 검사: 아직 안 꽂힘)</summary>
        void RequestInsert(int shield, PlayerRole requester);
    }

    /// <summary>칸 규칙 (Local·Net 공용)</summary>
    public static class Z3ArmoryRules
    {
        public const int SlotCount = 3;
        /// <summary>칸 0 = 앞 칸(1층), 1 = 뒤 칸 아래, 2 = 뒤 칸 위 (1이 차 있어야 놓인다)</summary>
        public static bool CanPlace(Func<int, int> slotCrate, int slot, int crate)
        {
            if (slot < 0 || slot >= SlotCount || crate < 0) return false;
            if (slotCrate(slot) >= 0) return false;
            if (slot == 2 && slotCrate(1) < 0) return false;
            for (int i = 0; i < SlotCount; i++) if (slotCrate(i) == crate) return false;
            return true;
        }
    }
}
