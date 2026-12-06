using System;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // 줄 활강 진행 상태 (권한 PC가 정한다). 기다림(Waiting)은 Idle + 누가 잡고 있음으로 본다.
    public enum ZipRideState : byte { Idle = 0, Moving = 1, Damaged = 2, Failed = 3, Arrived = 4, Returning = 5 }

    // 딱따구리 하나의 결과. 0 아직, 1 나옴(예고→돌진), 2 털어냄(앉은 새를 흔들어 떨어뜨림), 3 피격, 4 빗나감(무적·도착 등), 5 피함(흔들어서 돌진을 피함)
    public static class ZipHazard
    {
        public const byte None = 0, Started = 1, Repelled = 2, Hit = 3, Missed = 4, Dodged = 5;
        public const int Max = 8;
    }

    // 줄 활강(ZipRope) 공유 상태. 온라인 구현: VaroGO.Net.NetZipRopeState (같은 오브젝트). 오프라인은 LocalZipRopeState.
    // 동기화 값: 잡은 사람·먼저 잡은 사람, 상태·상태 시작 시각, 진행도 T·속도·체력, 조타 입력, 좌우 흔들기 입력(역할별)·흔들림, 딱따구리 결과.
    // 위치 계산·판정은 ZipRope가 한다 (권한 PC가 값을 쓰고, 다른 PC는 받아서 그린다).
    public interface IZipRopeState
    {
        bool Ready { get; }
        bool HasAuthority { get; }

        bool IsHeld(PlayerRole role);
        PlayerRole Driver { get; }          // 먼저 잡은 사람 (기록용, 역할 구분 없음)
        ZipRideState State { get; }
        double StateStart { get; }          // 지금 상태가 시작된 GameClock 시각 (Moving은 출발 시각)
        int RideCount { get; }              // 출발할 때마다 1 증가
        float T { get; }                    // 진행도 0~1
        float Speed { get; }                // 현재 속도 (m/s)
        int Health { get; }
        int Throttle { get; }               // (예전 조타수 W/S 입력, 쓰지 않음 — 속도는 자동)
        int SwatCount { get; }              // (예전 쳐내기 횟수, 쓰지 않음)
        int Lean(PlayerRole role);          // 그 사람이 누르고 있는 좌우 방향: -1 왼쪽(A), 0, +1 오른쪽(D)
        float Swing { get; }                // 밧줄 좌우 흔들림 (-1 왼쪽 끝 ~ +1 오른쪽 끝, 넘칠 수 있음). 권한 PC가 계산
        byte HazardStatus(int i);
        double HazardStart(int i);
        event Action Changed;

        // 각 PC → 권한 PC
        void RequestHold(PlayerRole role, bool held);
        void RequestThrottle(PlayerRole role, int throttle);
        void RequestRepel(PlayerRole role); // (예전 쳐내기, 쓰지 않음)
        void RequestLean(PlayerRole role, int dir);

        // 권한 PC만
        float LastRepelAt { get; }          // 권한 PC 로컬 Time.time. 쳐내기 요청을 받은 시각
        void ConsumeRepel();
        void SetRide(ZipRideState state, double start);
        void SetMotion(float t, float speed);
        void SetSwing(float swing);
        void SetHealth(int health);
        void SetHazard(int i, byte status, double start);
        void StartRide(double at, int health);
        void ResetRide(int health);
    }

    sealed class LocalZipRopeState : IZipRopeState
    {
        bool red, blue;
        PlayerRole driver;
        ZipRideState state;
        double stateStart;
        int rideCount, health = 3, throttle, swat, leanRed, leanBlue;
        float t, speed, swing, repelAt = float.NegativeInfinity;
        readonly byte[] hz = new byte[ZipHazard.Max];
        readonly double[] hzStart = new double[ZipHazard.Max];

        public bool Ready => true;
        public bool HasAuthority => true;
        public bool IsHeld(PlayerRole role) => role == PlayerRole.A_Red ? red : role == PlayerRole.B_Blue && blue;
        public PlayerRole Driver => driver;
        public ZipRideState State => state;
        public double StateStart => stateStart;
        public int RideCount => rideCount;
        public float T => t;
        public float Speed => speed;
        public int Health => health;
        public int Throttle => throttle;
        public int SwatCount => swat;
        public int Lean(PlayerRole role) => role == PlayerRole.A_Red ? leanRed : role == PlayerRole.B_Blue ? leanBlue : 0;
        public float Swing => swing;
        public byte HazardStatus(int i) => i >= 0 && i < ZipHazard.Max ? hz[i] : ZipHazard.None;
        public double HazardStart(int i) => i >= 0 && i < ZipHazard.Max ? hzStart[i] : 0;
        public event Action Changed;
        public float LastRepelAt => repelAt;

        public void RequestHold(PlayerRole role, bool held)
        {
            if (held && state != ZipRideState.Idle) return;
            if (role == PlayerRole.A_Red) red = held;
            else if (role == PlayerRole.B_Blue) blue = held;
            else return;
            if (held && driver == PlayerRole.None) driver = role;
            if (!held && driver == role) driver = red ? PlayerRole.A_Red : blue ? PlayerRole.B_Blue : PlayerRole.None;
            Changed?.Invoke();
        }

        public void RequestThrottle(PlayerRole role, int value) => throttle = Math.Sign(value);
        public void RequestRepel(PlayerRole role) { repelAt = UnityEngine.Time.time; swat++; }
        public void RequestLean(PlayerRole role, int dir)
        {
            if (role == PlayerRole.A_Red) leanRed = Math.Sign(dir);
            else if (role == PlayerRole.B_Blue) leanBlue = Math.Sign(dir);
        }
        public void SetSwing(float s) => swing = s;
        public void ConsumeRepel() => repelAt = float.NegativeInfinity;
        public void SetRide(ZipRideState s, double start) { state = s; stateStart = start; Changed?.Invoke(); }
        public void SetMotion(float tt, float sp) { t = tt; speed = sp; }
        public void SetHealth(int h) { health = h; Changed?.Invoke(); }
        public void SetHazard(int i, byte status, double start) { if (i < 0 || i >= ZipHazard.Max) return; hz[i] = status; hzStart[i] = start; Changed?.Invoke(); }

        public void StartRide(double at, int hp)
        {
            if (state != ZipRideState.Idle) return;
            rideCount++;
            health = hp;
            t = 0f; speed = 0f; throttle = 0; swing = 0f; leanRed = leanBlue = 0;
            for (int i = 0; i < ZipHazard.Max; i++) { hz[i] = 0; hzStart[i] = 0; }
            state = ZipRideState.Moving;
            stateStart = at;
            Changed?.Invoke();
        }

        public void ResetRide(int hp)
        {
            red = blue = false;
            driver = PlayerRole.None;
            state = ZipRideState.Idle;
            t = 0f; speed = 0f; throttle = 0; health = hp; swing = 0f; leanRed = leanBlue = 0;
            for (int i = 0; i < ZipHazard.Max; i++) { hz[i] = 0; hzStart[i] = 0; }
            Changed?.Invoke();
        }
    }
}
