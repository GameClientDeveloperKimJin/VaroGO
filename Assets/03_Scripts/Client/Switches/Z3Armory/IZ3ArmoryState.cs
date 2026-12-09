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

        // ---- 22번 Z3 화살 개편 (2026-12-10): 방장이 정한 발사 정보 ----
        /// <summary>이 PC가 발사를 정하나 (오프라인 true, 온라인 방장)</summary>
        bool CanDecideShots { get; }
        /// <summary>발사대마다 마지막 발사: x 좌우각(도, 발사대 앞 기준) · y 위아래각(도, 위 +) · z 날아가는 거리(m) · w 예고 시작 시각(공유 시계). 없으면 false</summary>
        bool Shot(int launcher, out Vector4 shot);
        /// <summary>발사 정보 쓰기 (CanDecideShots인 PC만)</summary>
        void PublishShot(int launcher, Vector4 shot);
    }

    public static class Z3ArmoryRules
    {
        public const int CrateCount = 6; // 2026-12-10 팀 테스트: 3 → 6 (쌓기는 3개, 나머지는 여분)
        public const int LauncherCount = 12; // 2026-12-10 팀 테스트: 층마다 6개 (Z3ArrowDirector 발사대 번호 0~11)
    }
}
