using System;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z3 상자 놓기·방패 꽂기 공유 상태 (2026-12-09). 오프라인 LocalZ3ArmoryState, 온라인 NetZ3ArmoryState.
    /// 상자마다 받침대 앞 구역에 "놓인 자세"(자리·방향)를 방장(권한 PC)이 정한다. 놓인 상자는 다시 들면 풀린다.
    /// 꽂힌 방패는 한 번 꽂히면 되돌리지 않는다.
    /// </summary>
    public interface IZ3ArmoryState
    {
        /// <summary>값을 믿어도 되나 (온라인은 Spawned 뒤)</summary>
        bool Ready { get; }
        /// <summary>상자가 놓여 있으면 true와 그 자리·방향(도)</summary>
        bool CratePose(int crate, out Vector3 position, out float yaw);
        /// <summary>꽂힌 방패 번호. -1 = 아직</summary>
        int SocketShield { get; }
        event Action Changed;
        /// <summary>상자를 그 자세로 놓기 (권한 PC가 Z3Armory.ValidatePlace로 검사)</summary>
        void RequestPlace(int crate, Vector3 position, float yaw);
        /// <summary>놓인 상자를 다시 들었다 → 놓임 해제 (권한 PC가 부름)</summary>
        void RequestLift(int crate);
        /// <summary>방패 꽂기 (권한 PC가 검사: 아직 안 꽂힘)</summary>
        void RequestInsert(int shield, PlayerRole requester);
    }

    public static class Z3ArmoryRules
    {
        public const int CrateCount = 3;
    }
}
