using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // C-08: 위치·회전을 GameServices.Clock.Now의 순수 함수로만 계산한다. 상태를 누적하지 않으므로
    // 두 PC의 시계가 같으면 같은 자리에 있고, 시계가 튀어도 그 시간에 맞는 자리로 바로 간다.
    // 시작 위치·회전(origin)은 씬에 놓인 그대로를 기준으로 쓴다.
    // Clock이 아직 등록되지 않았으면 시작 위치에 멈춰 있는다 (계약 §2, 예외 금지).
    [RequireComponent(typeof(Rigidbody))]
    public abstract class ClockDrivenObstacle : MonoBehaviour
    {
        [Tooltip("시간 어긋남 (초). 같은 장애물을 여러 개 놓을 때 타이밍을 다르게 한다")]
        [SerializeField] protected float phaseOffset;

        const double VelocitySampleDelta = 0.005;

        protected Vector3 originPos;
        protected Quaternion originRot;
        Rigidbody rb;

        protected virtual void Awake()
        {
            originPos = transform.position;
            originRot = transform.rotation;
            rb = GetComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        public bool HasClock => GameServices.Clock != null;
        public double LocalTime => (HasClock ? GameServices.Clock.Now : 0.0) + phaseOffset;

        // t: phaseOffset이 더해진 시간
        protected abstract void Evaluate(double t, out Vector3 position, out Quaternion rotation);

        protected virtual void FixedUpdate()
        {
            if (!HasClock)
            {
                rb.MovePosition(originPos);
                rb.MoveRotation(originRot);
                return;
            }
            Evaluate(LocalTime, out Vector3 pos, out Quaternion rot);
            rb.MovePosition(pos);
            rb.MoveRotation(rot);
        }

        // 넉백(C-09)·발판 태우기용. 포즈 함수의 앞뒤 시간을 비교하므로 상태 없이 어느 시점이든 구할 수 있다.
        public Vector3 GetVelocityAt(Vector3 worldPoint) => GetVelocityAt(worldPoint, 0.0);

        /// <summary>lag초 전의 발판 이동 (원격 캐릭터 위치는 네트워크로 늦게 오므로 그 시각의 발판과 비교한다, 2026-12-10)</summary>
        public Vector3 GetVelocityAt(Vector3 worldPoint, double lag)
        {
            if (!HasClock) return Vector3.zero;
            double t = LocalTime - lag;
            Evaluate(t, out Vector3 pos, out Quaternion rot);
            Vector3 local = Quaternion.Inverse(rot) * (worldPoint - pos);
            Evaluate(t - VelocitySampleDelta, out Vector3 p0, out Quaternion r0);
            Evaluate(t + VelocitySampleDelta, out Vector3 p1, out Quaternion r1);
            return ((p1 + r1 * local) - (p0 + r0 * local)) / (float)(2.0 * VelocitySampleDelta);
        }

        /// <summary>위에 선 플레이어에게 전해 줄 이동. 기본은 발판 이동 그대로 (싣고 간다). 싣지 않는 발판은 재정의한다</summary>
        public Vector3 RiderVelocityAt(Vector3 worldPoint) => RiderVelocityAt(worldPoint, 0.0);

        /// <summary>lag초 전 시각 기준의 실어 주는 이동 (원격 애니용). 재정의는 이쪽을 한다</summary>
        public virtual Vector3 RiderVelocityAt(Vector3 worldPoint, double lag) => GetVelocityAt(worldPoint, lag);

        /// <summary>발판을 떠나는 순간(점프·걸어 나감) 플레이어가 받는 속도. 공중에서 줄어든다 (PlayerController). 기본 없음 (2026-12-10)</summary>
        public virtual Vector3 LeaveVelocityAt(Vector3 worldPoint) => Vector3.zero;

        // 발판 위 한 점의 가속도 (앞뒤 시간 속도 차이)
        public Vector3 AccelerationAt(Vector3 worldPoint)
        {
            if (!HasClock) return Vector3.zero;
            const double d = 0.02;
            double t = LocalTime;
            Evaluate(t, out Vector3 pos, out Quaternion rot);
            Vector3 local = Quaternion.Inverse(rot) * (worldPoint - pos);
            Vector3 Point(double time) { Evaluate(time, out Vector3 p, out Quaternion r); return p + r * local; }
            Vector3 v0 = (Point(t) - Point(t - 2 * d)) / (float)(2 * d);
            Vector3 v1 = (Point(t + 2 * d) - Point(t)) / (float)(2 * d);
            return (v1 - v0) / (float)(2 * d);
        }

        // 음수 시간에서도 0 ~ period 사이 값
        protected static double Repeat(double t, double period) => t - System.Math.Floor(t / period) * period;
    }
}
