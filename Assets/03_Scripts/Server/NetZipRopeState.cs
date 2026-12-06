using System;
using Fusion;
using UnityEngine;
using VaroGO.Client;
using VaroGO.Shared;

namespace VaroGO.Net
{
    /// <summary>
    /// 줄 활강(ZipRope) 온라인 공유 상태. ZipRope와 같은 오브젝트(씬에 놓인 NetworkObject 루트)에 붙는다.
    /// 방장(상태 권한)이 상태·진행도·속도·체력·흔들림·딱따구리 결과를 쓴다. 각 PC는 잡기/좌우 흔들기만 요청한다.
    /// </summary>
    [RequireComponent(typeof(ZipRope))]
    public class NetZipRopeState : NetworkBehaviour, IZipRopeState
    {
        [Networked, OnChangedRender(nameof(OnValuesChanged))] NetworkBool HeldRed { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] NetworkBool HeldBlue { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] PlayerRole DriverNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] byte StateNet { get; set; }
        [Networked] double StateStartNet { get; set; }
        [Networked] int RideCountNet { get; set; }
        [Networked] float TNet { get; set; }
        [Networked] float SpeedNet { get; set; }
        [Networked, OnChangedRender(nameof(OnValuesChanged))] int HealthNet { get; set; }
        [Networked] int ThrottleNet { get; set; }
        [Networked] int SwatCountNet { get; set; }
        [Networked] sbyte LeanRedNet { get; set; }
        [Networked] sbyte LeanBlueNet { get; set; }
        [Networked] float SwingNet { get; set; }
        [Networked, Capacity(ZipHazard.Max), OnChangedRender(nameof(OnValuesChanged))] NetworkArray<byte> HazardNet => default;
        [Networked, Capacity(ZipHazard.Max)] NetworkArray<double> HazardStartNet => default;
        [Networked] NetworkBool Initialized { get; set; }

        bool spawned;
        float repelAt = float.NegativeInfinity;
        bool Valid => spawned && Object != null && Object.IsValid;

        public bool Ready => Valid;
        public bool HasAuthority => Valid && HasStateAuthority;
        public PlayerRole Driver => Valid ? DriverNet : PlayerRole.None;
        public ZipRideState State => Valid ? (ZipRideState)StateNet : ZipRideState.Idle;
        public double StateStart => Valid ? StateStartNet : 0;
        public int RideCount => Valid ? RideCountNet : 0;
        public float T => Valid ? TNet : 0f;
        public float Speed => Valid ? SpeedNet : 0f;
        public int Health => Valid ? HealthNet : 0;
        public int Throttle => Valid ? ThrottleNet : 0;
        public int SwatCount => Valid ? SwatCountNet : 0;
        public int Lean(PlayerRole role) => !Valid ? 0 : role == PlayerRole.A_Red ? LeanRedNet : role == PlayerRole.B_Blue ? LeanBlueNet : 0;
        public float Swing => Valid ? SwingNet : 0f;
        public byte HazardStatus(int i) => Valid && i >= 0 && i < ZipHazard.Max ? HazardNet[i] : ZipHazard.None;
        public double HazardStart(int i) => Valid && i >= 0 && i < ZipHazard.Max ? HazardStartNet[i] : 0;
        public float LastRepelAt => repelAt;
        public event Action Changed;

        public override void Spawned()
        {
            if (HasStateAuthority && !Initialized)
            {
                StateNet = (byte)ZipRideState.Idle;
                HealthNet = 3;
                Initialized = true;
            }
            spawned = true;
            Changed?.Invoke();
        }

        public override void Despawned(NetworkRunner runner, bool hasState) => spawned = false;

        public bool IsHeld(PlayerRole role)
        {
            if (!Valid) return false;
            return role == PlayerRole.A_Red ? HeldRed : role == PlayerRole.B_Blue && HeldBlue;
        }

        // ---- 각 PC → 권한 PC ----
        public void RequestHold(PlayerRole role, bool held)
        {
            if (!Valid) return;
            if (HasStateAuthority) ApplyHold(role, held);
            else RPC_Hold(role, held);
        }

        public void RequestThrottle(PlayerRole role, int throttle)
        {
            if (!Valid) return;
            if (HasStateAuthority) ApplyThrottle(role, throttle);
            else RPC_Throttle(role, throttle);
        }

        public void RequestRepel(PlayerRole role)
        {
            if (!Valid) return;
            if (HasStateAuthority) ApplyRepel(role);
            else RPC_Repel(role);
        }

        public void RequestLean(PlayerRole role, int dir)
        {
            if (!Valid) return;
            if (HasStateAuthority) ApplyLean(role, dir);
            else RPC_Lean(role, (sbyte)Math.Sign(dir));
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Lean(PlayerRole role, sbyte dir) => ApplyLean(role, dir);

        void ApplyLean(PlayerRole role, int dir)
        {
            if (role == PlayerRole.A_Red) LeanRedNet = (sbyte)Math.Sign(dir);
            else if (role == PlayerRole.B_Blue) LeanBlueNet = (sbyte)Math.Sign(dir);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Hold(PlayerRole role, NetworkBool held) => ApplyHold(role, held);

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Throttle(PlayerRole role, int throttle) => ApplyThrottle(role, throttle);

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        void RPC_Repel(PlayerRole role) => ApplyRepel(role);

        void ApplyHold(PlayerRole role, bool held)
        {
            if (held && StateNet != (byte)ZipRideState.Idle) return; // 출발 뒤에는 새로 못 잡는다
            if (role == PlayerRole.A_Red) HeldRed = held;
            else if (role == PlayerRole.B_Blue) HeldBlue = held;
            else return;
            // 동시에 잡아도 권한 PC에 먼저 도착한 쪽이 먼저 잡은 사람 (기록용)
            if (held && DriverNet == PlayerRole.None) DriverNet = role;
            if (!held && DriverNet == role) DriverNet = HeldRed ? PlayerRole.A_Red : HeldBlue ? PlayerRole.B_Blue : PlayerRole.None;
            Changed?.Invoke();
        }

        void ApplyThrottle(PlayerRole role, int throttle)
        {
            if (role != DriverNet && !(DriverNet == PlayerRole.None)) return;
            ThrottleNet = Math.Sign(throttle);
        }

        void ApplyRepel(PlayerRole role)
        {
            repelAt = Time.time;
            SwatCountNet++;
        }

        // ---- 권한 PC ----
        public void ConsumeRepel() => repelAt = float.NegativeInfinity;

        public void SetRide(ZipRideState state, double start)
        {
            if (!HasAuthority) return;
            StateNet = (byte)state;
            StateStartNet = start;
            Changed?.Invoke();
        }

        public void SetMotion(float t, float speed)
        {
            if (!HasAuthority) return;
            TNet = t;
            SpeedNet = speed;
        }

        public void SetSwing(float swing)
        {
            if (!HasAuthority) return;
            SwingNet = swing;
        }

        public void SetHealth(int health)
        {
            if (!HasAuthority) return;
            HealthNet = health;
            Changed?.Invoke();
        }

        public void SetHazard(int i, byte status, double start)
        {
            if (!HasAuthority || i < 0 || i >= ZipHazard.Max) return;
            HazardNet.Set(i, status);
            HazardStartNet.Set(i, start);
            Changed?.Invoke();
        }

        public void StartRide(double at, int health)
        {
            if (!HasAuthority || StateNet != (byte)ZipRideState.Idle) return;
            RideCountNet++;
            HealthNet = health;
            TNet = 0f; SpeedNet = 0f; ThrottleNet = 0; SwingNet = 0f; LeanRedNet = 0; LeanBlueNet = 0;
            for (int i = 0; i < ZipHazard.Max; i++) { HazardNet.Set(i, 0); HazardStartNet.Set(i, 0); }
            StateNet = (byte)ZipRideState.Moving;
            StateStartNet = at;
            Changed?.Invoke();
        }

        public void ResetRide(int health)
        {
            if (!HasAuthority) return;
            HeldRed = false; HeldBlue = false;
            DriverNet = PlayerRole.None;
            StateNet = (byte)ZipRideState.Idle;
            TNet = 0f; SpeedNet = 0f; ThrottleNet = 0; HealthNet = health; SwingNet = 0f; LeanRedNet = 0; LeanBlueNet = 0;
            for (int i = 0; i < ZipHazard.Max; i++) { HazardNet.Set(i, 0); HazardStartNet.Set(i, 0); }
            Changed?.Invoke();
        }

        void OnValuesChanged()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Net] 줄 활강 상태={(ZipRideState)StateNet} 빨강={HeldRed} 파랑={HeldBlue} 먼저잡음={DriverNet} 체력={HealthNet} (권한={HasStateAuthority})");
#endif
            Changed?.Invoke();
        }
    }
}
