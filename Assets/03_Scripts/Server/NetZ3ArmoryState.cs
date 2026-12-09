using System;
using Fusion;
using UnityEngine;
using VaroGO.Client;
using VaroGO.Shared;

namespace VaroGO.Net
{
    /// <summary>
    /// Stage2 Z3 상자 놓기·방패 꽂기 온라인 공유 상태 (2026-12-09). Z3Armory와 같은 오브젝트(씬에 놓인 NetworkObject)에 붙는다.
    /// 방장(상태 권한)이 상자마다 놓인 자세(xyz 자리, w 방향)와 놓임 비트, 꽂힌 방패를 정한다.
    /// </summary>
    [RequireComponent(typeof(LocalZ3ArmoryState))]
    public class NetZ3ArmoryState : NetworkBehaviour, IZ3ArmoryState
    {
        [Networked, OnChangedRender(nameof(OnValuesChanged))] Vector4 Crate0Pose { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] Vector4 Crate1Pose { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] Vector4 Crate2Pose { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] Vector4 Crate3Pose { get; set; } // 2026-12-10 상자 6개
        [Networked, OnChangedRender(nameof(OnValuesChanged))] Vector4 Crate4Pose { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] Vector4 Crate5Pose { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int PlacedMask { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int SocketNet { get; set; }
        // 22번 Z3 화살 개편 (2026-12-10): 발사대마다 방장이 정한 마지막 발사 (좌우각·위아래각·거리·예고 시작 시각). 0 = 아직 안 쏨
        [Networked, Capacity(Z3ArmoryRules.LauncherCount)] NetworkArray<Vector4> Shots => default;

        bool spawned;
        Z3Armory armory;

        public bool Ready => spawned;
        public int SocketShield => spawned ? SocketNet - 1 : -1;
        public event Action Changed;

        static bool Ok(int crate) => crate >= 0 && crate < Z3ArmoryRules.CrateCount;

        Vector4 PoseOf(int crate)
        {
            switch (crate)
            {
                case 0: return Crate0Pose;
                case 1: return Crate1Pose;
                case 2: return Crate2Pose;
                case 3: return Crate3Pose;
                case 4: return Crate4Pose;
                default: return Crate5Pose;
            }
        }

        public bool CratePose(int crate, out Vector3 position, out float yaw)
        {
            position = default; yaw = 0f;
            if (!spawned || !Ok(crate) || (PlacedMask & (1 << crate)) == 0) return false;
            var v = PoseOf(crate);
            position = new Vector3(v.x, v.y, v.z); yaw = v.w;
            return true;
        }

        public override void Spawned()
        {
            spawned = true;
            Changed?.Invoke();
        }

        public override void Despawned(NetworkRunner runner, bool hasState) => spawned = false;

        bool Live => spawned && Object != null && Object.IsValid;

        public void RequestPlace(int crate, Vector3 position, float yaw)
        {
            if (Live) RPC_Place(crate, position, yaw);
        }

        public void RequestLift(int crate)
        {
            if (Live) RPC_Lift(crate);
        }

        public void RequestInsert(int shield, PlayerRole requester)
        {
            if (Live) RPC_Insert(shield, requester);
        }

        public bool CanDecideShots => Live && HasStateAuthority;

        public bool Shot(int launcher, out Vector4 shot)
        {
            shot = default;
            if (!Live || launcher < 0 || launcher >= Z3ArmoryRules.LauncherCount) return false;
            shot = Shots[launcher];
            return shot.w != 0f;
        }

        public void PublishShot(int launcher, Vector4 shot)
        {
            if (!CanDecideShots || launcher < 0 || launcher >= Z3ArmoryRules.LauncherCount) return;
            Shots.Set(launcher, shot);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Place(int crate, Vector3 position, float yaw)
        {
            if (!Ok(crate)) return;
            if (armory == null) armory = GetComponent<Z3Armory>();
            if (armory != null && !armory.ValidatePlace(crate, position, yaw)) return;
            var v = new Vector4(position.x, position.y, position.z, yaw);
            switch (crate)
            {
                case 0: Crate0Pose = v; break;
                case 1: Crate1Pose = v; break;
                case 2: Crate2Pose = v; break;
                case 3: Crate3Pose = v; break;
                case 4: Crate4Pose = v; break;
                case 5: Crate5Pose = v; break;
            }
            PlacedMask |= 1 << crate;
            OnValuesChanged(); // 방장 자신에게도 바로 알림 (OnChangedRender는 다음 렌더에 온다)
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Lift(int crate)
        {
            if (!Ok(crate) || (PlacedMask & (1 << crate)) == 0) return;
            PlacedMask &= ~(1 << crate);
            OnValuesChanged();
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Insert(int shield, PlayerRole requester)
        {
            if (SocketNet != 0 || shield < 0) return;
            SocketNet = shield + 1;
            OnValuesChanged();
        }

        void OnValuesChanged()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Net] Z3 놓인 상자 비트={PlacedMask} 꽂힌 방패={SocketNet - 1} (권한={HasStateAuthority})");
#endif
            Changed?.Invoke();
        }
    }
}
