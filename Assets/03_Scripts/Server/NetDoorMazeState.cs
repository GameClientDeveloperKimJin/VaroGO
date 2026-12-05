using System;
using Fusion;
using UnityEngine;
using VaroGO.Client;

namespace VaroGO.Net
{
    /// <summary>
    /// Stage2 Z5 거꾸로 문 미로(기획 v1.0) 온라인 공유 상태. DoorMaze와 같은 오브젝트(씬에 놓인 NetworkObject 루트)에 붙는다.
    /// 방장(상태 권한)이 입장·이동·문 전환·열쇠·단서·봉인·포털을 판정한다(DoorMazeAuthority). 배치는 시드 하나로 모든 PC가 같게 만든다.
    /// 막힘(남은 열쇠로 출구에 못 모임)이면 대기 타이머 뒤 방장이 새 배치를 뽑는다. 타이머도 공유 값이라 방장이 바뀌어도 이어진다.
    /// 방장이 바뀌면 공유 값에서 판정부를 다시 만든다.
    /// </summary>
    [RequireComponent(typeof(DoorMaze))]
    public class NetDoorMazeState : NetworkBehaviour, IDoorMazeState
    {
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int SeedNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int RoundNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int RoomsNet { get; set; } // DoorMazeSnap.PackRooms
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int FlagsNet { get; set; } // DoorMazeSnap.PackFlags
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int WarpsNet { get; set; } // DoorMazeSnap.PackWarps
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int KeysNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int SpentNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int CluesNet { get; set; }
        [Networked] TickTimer StuckTimer { get; set; }

        bool spawned;
        DoorMaze maze;
        DoorMazeAuthority authority;
        Func<int, bool> doorwayCheck;
        readonly DoorMazeSnap snap = new DoorMazeSnap();

        public bool Ready => spawned && RoundNet > 0;
        public int Round => spawned ? RoundNet : 0;
        public int Seed => spawned ? SeedNet : 0;
        public DoorMazeSnap Snap
        {
            get { if (spawned) snap.Unpack(RoomsNet, FlagsNet, WarpsNet, KeysNet, SpentNet, CluesNet); return snap; }
        }
        public float StuckRemaining => spawned && Runner != null && (FlagsNet & 64) != 0 ? (StuckTimer.RemainingTime(Runner) ?? 0f) : 0f;
        public event Action Changed;

        public void SetDoorwayCheck(Func<int, bool> check) { doorwayCheck = check; if (authority != null) authority.DoorwayBlocked = check; }
        public void Tick() { } // 막힘 대기는 FixedUpdateNetwork에서 방장이 처리

        public override void Spawned()
        {
            spawned = true;
            maze = GetComponent<DoorMaze>();
            if (HasStateAuthority && RoundNet == 0)
            {
                authority = NewAuthority(maze.FirstSeed());
                Write();
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Net] Z5 미로 접속 시 라운드={RoundNet} 시드={SeedNet} 방={RoomsNet:X} 상태={FlagsNet:X} 열쇠={KeysNet}/{SpentNet} (권한={HasStateAuthority})");
#endif
            Changed?.Invoke();
        }

        public override void Despawned(NetworkRunner runner, bool hasState) => spawned = false;

        DoorMazeAuthority NewAuthority(int seed)
        {
            var a = new DoorMazeAuthority(seed, maze.KeyCount, maze.TrapCount, maze.RedOpenFirst) { SwitchCooldown = maze.SwitchCooldown, DoorwayBlocked = doorwayCheck };
            return a;
        }

        // 방장이 바뀌었거나(공유 값과 판정부가 다름) 처음이면 공유 값에서 판정부를 만든다
        DoorMazeAuthority Authority()
        {
            var shared = Snap;
            if (authority == null || authority.Round != RoundNet || authority.Model.Seed != SeedNet
                || authority.Snap.PackRooms != shared.PackRooms || authority.Snap.PackFlags != shared.PackFlags
                || authority.Snap.PackWarps != shared.PackWarps || authority.Snap.Keys != KeysNet || authority.Snap.Spent != SpentNet || authority.Snap.Clues != CluesNet)
            {
                authority = new DoorMazeAuthority(SeedNet, RoundNet, shared, maze.KeyCount, maze.TrapCount, maze.RedOpenFirst)
                { SwitchCooldown = maze.SwitchCooldown, DoorwayBlocked = doorwayCheck };
            }
            return authority;
        }

        bool Valid => spawned && Object != null && Object.IsValid;

        public void Request(DoorMazeCommand cmd, int actor, int index, int round)
        {
            if (Valid) RPC_Request((int)cmd, actor, index, round);
        }

        // 요청한 역할이 실제로 그 역할의 플레이어인지 확인한다 (다른 PC가 남의 역할로 보내는 것을 막음). Z2NetState와 같은 방식
        static bool FromRole(RpcInfo info, int actor)
        {
            var role = actor == 0 ? VaroGO.Shared.PlayerRole.A_Red : VaroGO.Shared.PlayerRole.B_Blue;
            var p = NetPlayer.Find(role);
            return p && p.Object && p.Object.StateAuthority == info.Source;
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Request(int cmd, int actor, int index, int round, RpcInfo info = default)
        {
            if (RoundNet == 0 || cmd < 0 || cmd > (int)DoorMazeCommand.Portal || !FromRole(info, actor)) return;
            var a = Authority();
            if (a.Execute((DoorMazeCommand)cmd, actor, index, round, Runner.SimulationTime)) Write();
        }

        public override void FixedUpdateNetwork()
        {
            if (!HasStateAuthority || RoundNet == 0 || (FlagsNet & 64) == 0) return;
            if (!StuckTimer.IsRunning) { StuckTimer = TickTimer.CreateFromSeconds(Runner, maze.StuckWait); return; }
            if (!StuckTimer.Expired(Runner)) return;
            var a = Authority();
            a.Restart();
            StuckTimer = TickTimer.None;
            Write();
        }

        void Write()
        {
            var a = authority;
            SeedNet = a.Model.Seed;
            RoomsNet = a.Snap.PackRooms;
            WarpsNet = a.Snap.PackWarps;
            KeysNet = a.Snap.Keys;
            SpentNet = a.Snap.Spent;
            CluesNet = a.Snap.Clues;
            FlagsNet = a.Snap.PackFlags;
            if (a.Snap.Stuck && !StuckTimer.IsRunning) StuckTimer = TickTimer.CreateFromSeconds(Runner, maze.StuckWait);
            if (!a.Snap.Stuck) StuckTimer = TickTimer.None;
            RoundNet = a.Round;
        }

#if UNITY_EDITOR
        public bool DebugCommand(string what)
        {
            if (!HasStateAuthority || RoundNet == 0) return false;
            if (!Authority().DebugApply(what)) return false;
            Write();
            return true;
        }
#endif

        void OnValuesChanged()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var s = Snap;
            Debug.Log($"[Net] Z5 미로 라운드={RoundNet} 시드={SeedNet} 열린색={s.Open} 열쇠={s.Inventory}(주움 {KeysNet:X}/씀 {SpentNet}) 방=레드{s.RoomA}/블루{s.RoomB} 입장={s.Entered} 봉인={s.Unlocked} 포털={s.Portal} 통과={s.Cleared} 막힘={s.Stuck} (권한={HasStateAuthority})");
#endif
            Changed?.Invoke();
        }
    }
}
