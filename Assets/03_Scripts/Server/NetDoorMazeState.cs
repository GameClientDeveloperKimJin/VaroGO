using System;
using Fusion;
using UnityEngine;
using VaroGO.Client;

namespace VaroGO.Net
{
    /// <summary>
    /// Stage2 Z5 거꾸로 문 미로 온라인 공유 상태. DoorMaze와 같은 오브젝트(씬에 놓인 NetworkObject 루트)에 붙는다.
    /// 방장(상태 권한)이 문 열기·방 이동·입장을 판정한다(DoorMazeAuthority). 배치는 시드 하나로 모든 PC가 같게 만든다.
    /// 함정방에 들어가면 방장이 새 배치를 뽑고 FailCount를 올린다 → 모든 PC가 붕괴 연출 후 각자 자기 캐릭터를 시작 방으로 보낸다.
    /// 방장이 바뀌면 공유 값에서 판정부를 다시 만든다.
    /// </summary>
    [RequireComponent(typeof(DoorMaze))]
    public class NetDoorMazeState : NetworkBehaviour, IDoorMazeState
    {
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int SeedNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int RoundNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int OpenNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] NetworkBool CreditNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int MovedNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int RoomsNet { get; set; } // 레드 | 블루 << 8
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int EnteredNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] NetworkBool ClearedNet { get; set; }
        [Networked, OnChangedRender(nameof(OnFailChanged))] int FailNet { get; set; }

        bool spawned;
        DoorMazeAuthority authority;

        public bool Ready => spawned && RoundNet > 0;
        public int Round => spawned ? RoundNet : 0;
        public int Seed => spawned ? SeedNet : 0;
        public int OpenMask => spawned ? OpenNet : 0;
        public bool Credit => spawned && CreditNet;
        public int MovedMask => spawned ? MovedNet : 0;
        public int RoomRed => spawned ? RoomsNet & 0xFF : 0;
        public int RoomBlue => spawned ? (RoomsNet >> 8) & 0xFF : 3;
        public int EnteredMask => spawned ? EnteredNet : 0;
        public int FailCount => spawned ? FailNet : 0;
        public bool Cleared => spawned && ClearedNet;
        public event Action Changed;
        public event Action Failed;

        public override void Spawned()
        {
            spawned = true;
            if (HasStateAuthority && RoundNet == 0)
            {
                authority = new DoorMazeAuthority(GetComponent<DoorMaze>().FirstSeed());
                Write();
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Net] Z5 미로 접속 시 라운드={RoundNet} 시드={SeedNet} 열림={OpenNet:X} 기회={CreditNet} 입장={EnteredNet} (권한={HasStateAuthority})");
#endif
            Changed?.Invoke();
        }

        public override void Despawned(NetworkRunner runner, bool hasState) => spawned = false;

        bool Valid => spawned && Object != null && Object.IsValid;

        public void RequestOpen(int actor, int edge, int round) { if (Valid) RPC_Open(actor, edge, round); }
        public void ReportRoom(int actor, int room, int round) { if (Valid) RPC_Room(actor, room, round); }
        public void ReportEnter(int actor, int round) { if (Valid) RPC_Enter(actor, round); }

        // 방장이 바뀌었거나(공유 값과 판정부가 다름) 처음이면 공유 값에서 판정부를 만든다
        DoorMazeAuthority Authority()
        {
            if (authority == null || authority.Round != RoundNet || authority.Model.Seed != SeedNet
                || authority.Model.OpenMask != OpenNet || authority.EnteredMask != EnteredNet)
            {
                authority = new DoorMazeAuthority(SeedNet, RoundNet, OpenNet, CreditNet, MovedNet,
                    RoomsNet & 0xFF, (RoomsNet >> 8) & 0xFF, EnteredNet, FailNet, ClearedNet);
            }
            return authority;
        }

        // 요청한 역할이 실제로 그 역할의 플레이어인지 확인한다 (다른 PC가 남의 역할로 보내는 것을 막음). Z2NetState와 같은 방식
        static bool FromRole(RpcInfo info, int actor)
        {
            var role = actor == 0 ? VaroGO.Shared.PlayerRole.A_Red : VaroGO.Shared.PlayerRole.B_Blue;
            var p = NetPlayer.Find(role);
            return p && p.Object && p.Object.StateAuthority == info.Source;
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Open(int actor, int edge, int round, RpcInfo info = default)
        {
            if (RoundNet == 0 || !FromRole(info, actor)) return;
            if (Authority().Open(actor, edge, round)) Write();
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Room(int actor, int room, int round, RpcInfo info = default)
        {
            if (RoundNet == 0 || !FromRole(info, actor)) return;
            if (Authority().Move(actor, room, round)) Write();
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Enter(int actor, int round, RpcInfo info = default)
        {
            if (RoundNet == 0 || !FromRole(info, actor)) return;
            if (Authority().Enter(actor, round)) Write();
        }

        void Write()
        {
            var a = authority;
            SeedNet = a.Model.Seed;
            OpenNet = a.Model.OpenMask;
            CreditNet = a.Model.Credit;
            MovedNet = a.Model.MovedMask;
            RoomsNet = (a.Model.Room[0] & 0xFF) | ((a.Model.Room[1] & 0xFF) << 8);
            EnteredNet = a.EnteredMask;
            ClearedNet = a.Cleared;
            RoundNet = a.Round;
            FailNet = a.FailCount;
        }

        void OnValuesChanged()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Net] Z5 미로 라운드={RoundNet} 시드={SeedNet} 열림={OpenNet:X} 기회={CreditNet} 이동={MovedNet} 방=레드{RoomsNet & 0xFF}/블루{(RoomsNet >> 8) & 0xFF} 입장={EnteredNet} 통과={ClearedNet} (권한={HasStateAuthority})");
#endif
            Changed?.Invoke();
        }

        void OnFailChanged()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Net] Z5 미로 함정 → 붕괴, 새 배치 라운드={RoundNet} (권한={HasStateAuthority})");
#endif
            Failed?.Invoke();
        }
    }
}
