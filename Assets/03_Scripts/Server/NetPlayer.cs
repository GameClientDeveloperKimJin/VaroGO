using System.Collections.Generic;
using Fusion;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Net
{
    /// <summary>
    /// Player_Net에 붙는 네트워크 래퍼(S-05, S-06). 게임플레이는 IPlayerSimulation(클라)이 하고,
    /// 여기서는 호출 순서와 역할 배정, 순간이동 보간 끊기, 원격 이벤트·밀기·핑 전달만 한다 (계약 §3.5, §3.9, §3.11).
    /// </summary>
    [RequireComponent(typeof(NetworkTransform))]
    public class NetPlayer : NetworkBehaviour
    {
        const float MinPushInterval = 0.5f; // S2-10: 밀린 PC에서 이보다 짧은 간격의 밀기는 버린다

        /// <summary>이 PC의 로컬 플레이어. 스폰되면 설정, 사라지면 해제.</summary>
        public static NetPlayer Local { get; private set; }

        /// <summary>이 PC에 스폰돼 있는 모든 플레이어(로컬·원격).</summary>
        public static readonly List<NetPlayer> All = new List<NetPlayer>();

        [Networked] public PlayerRole Role { get; set; }
        // 엎드리기: 로컬 PC의 PlayerController.IsProne을 매 틱 올리고, 상대 PC는 Render에서 받아 적용한다
        [Networked] public NetworkBool Prone { get; set; }
        // 던지기 준비 자세·밀기 자세: Prone과 같은 방식 (로컬이 올리고 상대가 Render에서 애니메이터에 반영)
        [Networked] public NetworkBool ThrowCharging { get; set; }
        [Networked] public NetworkBool Pushing { get; set; }
        // 현재 상태 기준값 (S2-05 재접속·놓친 이벤트 대비). 이벤트 RPC는 연출용으로 그대로 두고, 상태는 이 값을 따른다
        [Networked] public NetworkBool Bound { get; set; }
        [Networked] public NetworkBool Hanging { get; set; }
        [Networked] public NetworkBool Carrying { get; set; }
        [Networked] public NetworkBool Dead { get; set; }
        // 기절 (Z7 롤러, 2026-12-04): Bound의 한 종류. 상대 화면의 깨우기 안내·별 표시 기준
        [Networked] public NetworkBool Stunned { get; set; }
        // 버섯 수직 점프 횟수: 상대 PC가 Jumped 이벤트를 일반 점프와 구분하는 기준 (값이 바뀌면 버섯 점프)
        [Networked] public int MushroomJumpCount { get; set; }
        // 관전 멀티뷰(2026-12-11): 로컬 궤도 카메라(CameraRig의 CinemachineOrbitalFollow) 각도. 관전자 화면이 이 값으로 같은 시점을 그린다.
        // CamYaw = HorizontalAxis(도, -180~180), CamPitch = VerticalAxis(도, Sphere 궤도라 -10~45)
        [Networked] public float CamYaw { get; set; }
        [Networked] public float CamPitch { get; set; }
        // 관전 멀티뷰(2026-12-13): 내 화면에만 뜨는 수정구 탑뷰·미로 읽기 창을 관전자도 보게
        [Networked] public NetworkBool TopViewing { get; set; }
        [Networked] public int MazeReading { get; set; }

        /// <summary>스폰될 때(로컬·원격 모두). 관전자 멀티뷰가 늦게 들어와도 붙을 수 있게 All과 같이 본다.</summary>
        public static event System.Action<NetPlayer> PlayerSpawned;
        /// <summary>사라질 때(이탈·씬 전환).</summary>
        public static event System.Action<NetPlayer> PlayerDespawned;

        IPlayerSimulation sim;
        Unity.Cinemachine.CinemachineOrbitalFollow localOrbit;
        VaroGO.Client.PlayerController controller;
        NetworkTransform netTransform;
        float lastPushTime = float.NegativeInfinity;

        void Awake()
        {
            sim = GetComponent<IPlayerSimulation>();
            controller = GetComponent<VaroGO.Client.PlayerController>();
            netTransform = GetComponent<NetworkTransform>();
        }

        public override void Spawned()
        {
            All.Add(this);

            // 계약 §2: OfflinePlayerDriver가 먼저 SetLocal을 불렀어도 덮어쓴다
            sim.SetLocal(HasStateAuthority);
            PlayerSpawned?.Invoke(this);
            if (!HasStateAuthority) return;

            Local = this;
            var camCtrl = GetComponentInChildren<VaroGO.Client.PlayerCameraController>(true);
            localOrbit = camCtrl != null ? camCtrl.GetComponent<Unity.Cinemachine.CinemachineOrbitalFollow>() : null;
            sim.Teleported += OnTeleported;
            sim.EventRaised += OnLocalEvent;

            spawnedAt = Time.unscaledTime;
            TryAssignRole();
        }

        // S2-05: 역할은 NetSession의 역할 칸에서 받는다(재접속하면 비어 있던 역할). Solo는 항상 A.
        // 칸이 아직 안 왔으면 None으로 두고(계약 §3.1 허용) 틱마다 다시 본다. 한 번 정하면 바꾸지 않는다.
        float spawnedAt;

        void TryAssignRole()
        {
            if (Role != PlayerRole.None) return;
            PlayerRole value;
            if (Runner.GameMode == GameMode.Single) value = PlayerRole.A_Red;
            else if (NetSession.Instance != null) value = NetSession.Instance.RoleOf(Runner.LocalPlayer);
            else if (Time.unscaledTime - spawnedAt >= NetSession.RoleFallbackDelay)
            {
                // NetSession이 끝내 없을 때(프리팹 미연결 등) 예전 규칙: 마스터 = A
                value = Runner.IsSharedModeMasterClient ? PlayerRole.A_Red : PlayerRole.B_Blue;
                Debug.LogWarning($"[Net] NetSession 없음 → 마스터 기준으로 역할 {value}");
            }
            else value = PlayerRole.None;

            if (value == PlayerRole.None) return;
            Role = value;
            Debug.Log($"[Net] 내 역할 = {value}");
            NetBootstrap.Instance?.SetLocalRole(value);
        }

        public override void Despawned(NetworkRunner runner, bool hasState)
        {
            All.Remove(this);
            PlayerDespawned?.Invoke(this);
            if (sim != null)
            {
                sim.Teleported -= OnTeleported;
                sim.EventRaised -= OnLocalEvent;
            }
            if (Local == this) Local = null;
        }

        public override void FixedUpdateNetwork()
        {
            if (!HasStateAuthority) return;
            TryAssignRole();
            ApplyPendingTeleport();
            // 공유 모드 보간이 Render에서 내 transform을 화면용 중간값(뒤처진 위치)으로 바꾸고, 틱 전에 시뮬레이션 값으로 되돌린다.
            // 그런데 CharacterController는 물리 쪽 위치를 따로 들고 있어서 되돌린 값이 반영되지 않으면 뒤처진 위치에서 이동을 시작한다
            // → 틱마다 이동이 깎여 온라인에서 걷기 4.1m/s·점프 1.15m로 줄었다 (2026-12-03 MPPM 측정, 정상 6m/s·1.6m).
            // 이동 계산 직전에 물리 위치를 transform에 맞춘다.
            Physics.SyncTransforms();
            inTick = true;
            try { sim.Simulate(Runner.DeltaTime); }
            finally { inTick = false; }
            if (controller != null)
            {
                Prone = controller.IsProne;
                ThrowCharging = controller.IsThrowCharging;
                Pushing = controller.IsPushingNow;
                Bound = controller.IsBoundNow;
                Hanging = controller.IsHangingNow;
                Carrying = controller.IsCarryingNow;
                Dead = controller.IsDead;
                Stunned = controller.IsStunnedLocal;
                MushroomJumpCount = controller.MushroomJumpCount;
                TopViewing = controller.TopViewing;
                MazeReading = controller.MazeReading;
            }
            if (localOrbit != null)
            {
                CamYaw = localOrbit.HorizontalAxis.Value;
                CamPitch = localOrbit.VerticalAxis.Value;
            }
        }

        public override void Render()
        {
            if (HasStateAuthority || controller == null) return;
            controller.NetworkRole = Role; // 관전자 PC에서도 캐릭터 색·역할이 맞게
            controller.SetRemoteProne(Prone);
            controller.SetRemoteGimmickPose(ThrowCharging, Pushing);
            controller.SetRemoteLifeState(Bound, Hanging, Carrying, Dead);
            controller.SetRemoteStunned(Stunned);
            controller.SetRemoteMushroomJumps(MushroomJumpCount);
            controller.TopViewing = TopViewing;
            controller.MazeReading = MazeReading;
        }

        // 순간이동은 틱 안에서 다시 적용한다.
        // Fusion 2.1 NetworkTransform은 상태 권한 PC에서도 틱 전에 transform을 마지막 시뮬레이션 값으로 되돌린다.
        // 그래서 틱 밖(Update·OnGUI: 부활, 빠른 이동, 디버그 move)에서 한 Teleport는 되돌려질 수 있다 (2026-11-03 MPPM에서 확인).
        // 틱 밖 Teleport는 기억해 두고, 다음 FixedUpdateNetwork에서 PlayerController.Teleport(§5 화이트리스트)로 다시 적용한다.
        bool hasPendingTeleport;
        bool applyingTeleport;
        bool inTick;
        Vector3 pendingPosition;
        Quaternion pendingRotation;

        void OnTeleported(Vector3 position)
        {
            if (applyingTeleport || inTick)
            {
                // 틱 안: 바로 확정하고 보간을 끊는다
                netTransform.Teleport(position, transform.rotation);
                return;
            }
            hasPendingTeleport = true;
            pendingPosition = position;
            pendingRotation = transform.rotation;
            // 2026-12-11: 다음 틱까지 기다리는 사이 이번 프레임 화면 보간이 예전 자리(죽은 곳)를 보여 줘서
            // 부활한 모델이 한 프레임 죽은 자리에 나타나고, 카메라도 거기 머물러 내 부활 소리가 멀리서 재생됐다.
            // 보간만 지금 끊는다. 확정은 그대로 다음 틱 ApplyPendingTeleport가 한다
            netTransform.Teleport(position, transform.rotation);
        }

        void ApplyPendingTeleport()
        {
            if (!hasPendingTeleport) return;
            hasPendingTeleport = false;
            applyingTeleport = true;
            try { controller.Teleport(pendingPosition, pendingRotation); } // 다시 OnTeleported → netTransform.Teleport
            finally { applyingTeleport = false; }
        }

        // ---- 원격 이벤트 (계약 §3.5) ----
        // 로컬 플레이어(상태 권한)에서 난 이벤트만 보낸다. 원격 쪽 PlayRemoteEvent가 다시 낸 이벤트는 구독하지 않으므로 되돌아오지 않는다

        void OnLocalEvent(PlayerEvent e)
        {
            RPC_RemoteEvent(e);
        }

        [Rpc(RpcSources.StateAuthority, RpcTargets.All, InvokeLocal = false)]
        void RPC_RemoteEvent(PlayerEvent e)
        {
            sim.PlayRemoteEvent(e);
        }

        // ---- 밀기 (S2-09·10, 계약 §3.9) ----

        /// <summary>role 역할의 플레이어를 찾는다(스폰된 것만). 없으면 null.</summary>
        public static NetPlayer Find(PlayerRole role)
        {
            foreach (var p in All)
                if (p != null && p.Object != null && p.Object.IsValid && p.Role == role) return p;
            return null;
        }

        /// <summary>미는 PC에서 호출. 대상 플레이어의 상태 권한(= 밀린 사람 PC)으로 보낸다.</summary>
        public void SendPush(PlayerRole from, Vector3 dir)
        {
            RPC_Push(from, dir);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Push(PlayerRole from, Vector3 dir)
        {
            float now = Time.unscaledTime;
            if (now - lastPushTime < MinPushInterval) return;
            lastPushTime = now;
            NetPlayerInteraction.RaisePushed(from, dir);
        }

        // ---- 구출 (P18: 묶임·매달림) ----

        /// <summary>구하는 PC에서 호출. 대상 플레이어의 상태 권한(= 구출받는 사람 PC)으로 보낸다. 횟수 판정은 그 PC의 클라 코드.</summary>
        public void SendRescueShake(PlayerRole from)
        {
            RPC_RescueShake(from);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_RescueShake(PlayerRole from)
        {
            NetPlayerInteraction.RaiseRescueShaken(from);
        }

        // ---- 핑 (C-1101-3, 계약 §3.11) ----

        /// <summary>핑을 찍은 PC의 로컬 플레이어에서 호출. 보낸 PC 포함 모든 PC에서 PingReceived 1회.</summary>
        public void SendPing(PingType type, Vector3 position, Vector3 normal, PlayerRole sender)
        {
            RPC_Ping(type, position, normal, sender);
        }

        [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
        void RPC_Ping(PingType type, Vector3 position, Vector3 normal, PlayerRole sender)
        {
            NetPingSystem.RaiseReceived(type, position, normal, sender);
        }
    }
}
