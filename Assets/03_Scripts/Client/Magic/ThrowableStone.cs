using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // P18: 줍고 던지는 돌멩이 (활 대신). E로 줍고 E로 카메라 방향으로 던진다.
    // 숨겨진 발판(RevealablePlatform)에 맞으면 그 발판이 잠시 보인다.
    // 돌이 박히는 발판(StoneStickPlatform)에 맞으면 발판이 계속 보이고 돌은 그 자리에 붙는다 (다시 못 주움).
    // 날아가는 물리는 권한 PC(오프라인 = 나, 온라인 = 방장)만 돌리고, 위치는 NetworkTransform이 맞춘다
    [RequireComponent(typeof(Rigidbody))]
    public class ThrowableStone : MonoBehaviour
    {
        static readonly List<ThrowableStone> all = new List<ThrowableStone>();
        /// <summary>씬의 모든 돌 (상호작용 먼 표시용, 읽기 전용)</summary>
        public static IReadOnlyList<ThrowableStone> All => all;
        /// <summary>아무도 안 들고, 박혀 있지도 않아 주울 수 있는 상태</summary>
        public bool Pickable => Holder == PlayerRole.None && !Stuck;

        [Tooltip("이 거리보다 아래로 떨어지면 처음 자리로 돌아온다 (m)")]
        [SerializeField] float resetFallDistance = 25f;
        [Tooltip("상태 오브젝트. 비우면 자기 자신")]
        [SerializeField] GameObject stateObject;

        Rigidbody rb;
        Collider[] colliders;
        ICarryState state;
        bool subscribed;
        PlayerRole lastHolder;
        Vector3 startPos;
        Quaternion startRot;
        float radius = 0.25f;
        bool stuck; // 권한 PC: 지금 발판에 붙어 물리를 멈춘 상태
        float stuckAt = float.NegativeInfinity;

        public PlayerRole Holder => State != null ? State.Holder : PlayerRole.None;
        /// <summary>이 PC가 돌 물리를 돌리는가 (오프라인 = 항상, 온라인 = 방장)</summary>
        public bool HasAuthority => State != null && State.HasAuthority;
        // 드러난 "돌이 박히는 발판"에 붙어 있는가 (모든 PC에서 같은 답)
        public bool Stuck => StickToPlatforms && Holder == PlayerRole.None && StoneStickPlatform.AnyHolds(transform.position, radius);

        ICarryState State
        {
            get
            {
                if (state == null)
                {
                    state = SwitchStates.Pick<ICarryState, LocalCarryState>(stateObject != null ? stateObject : gameObject, null, this);
                    if (state != null && !subscribed)
                    {
                        state.HolderChanged += OnHolderChanged;
                        state.Thrown += OnThrown;
                        subscribed = true;
                        OnHolderChanged();
                    }
                }
                return state;
            }
        }

        void Awake()
        {
            rb = GetComponent<Rigidbody>();
            colliders = GetComponentsInChildren<Collider>();
            if (colliders.Length > 0)
            {
                var e = colliders[0].bounds.extents;
                radius = Mathf.Max(e.x, Mathf.Max(e.y, e.z));
            }
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.sleepThreshold = 0f; // 잠들면 받치던 숨겨진 발판이 사라져도 공중에 떠 있는다
            startPos = transform.position;
            startRot = transform.rotation;
        }

        void OnEnable()
        {
            all.Add(this);
            GameServices.Registered += ResetState;
        }

        void OnDisable()
        {
            all.Remove(this);
            GameServices.Registered -= ResetState;
            Unsubscribe();
        }

        void ResetState()
        {
            Unsubscribe();
            ApplyPhysics();
        }

        void Unsubscribe()
        {
            if (state != null && subscribed)
            {
                state.HolderChanged -= OnHolderChanged;
                state.Thrown -= OnThrown;
            }
            state = null;
            subscribed = false;
        }

        // 바닥에 있고 누구도 들고 있지 않은 가장 가까운 돌멩이
        public static ThrowableStone FindNearest(Vector3 position, float range)
        {
            ThrowableStone best = null;
            float bestSqr = range * range;
            foreach (var s in all)
            {
                if (s == null || s.Holder != PlayerRole.None || s.Stuck) continue;
                float d = (s.transform.position - position).sqrMagnitude;
                if (d > bestSqr) continue;
                best = s;
                bestSqr = d;
            }
            return best;
        }

        public void RequestPickUp(PlayerRole role) => State?.RequestPickUp(role);
        public void RequestThrow(PlayerRole role, Vector3 origin, Vector3 velocity) => State?.RequestThrow(role, origin, velocity);

        void OnHolderChanged()
        {
            var h = Holder;
            if (h != PlayerRole.None) lastHolder = h;
            ApplyPhysics();
        }

        // 권한 PC에서 바닥에 있을 때만 물리. 들고 있는 동안은 충돌 끔
        void ApplyPhysics()
        {
            if (rb == null) return;
            bool held = Holder != PlayerRole.None;
            bool authority = State != null && State.HasAuthority;
            bool dynamic = authority && !held && !stuck;
            if (rb.isKinematic == dynamic)
            {
                if (!rb.isKinematic) rb.linearVelocity = rb.angularVelocity = Vector3.zero;
                rb.isKinematic = !dynamic;
            }
            rb.interpolation = authority ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
            foreach (var c in colliders)
                if (c != null) c.enabled = !held;
        }

        void OnThrown(Vector3 origin, Vector3 velocity)
        {
            if (State == null || !State.HasAuthority) return;
            ApplyPhysics();
            rb.position = origin;
            transform.position = origin;
            rb.linearVelocity = velocity;
            rb.angularVelocity = Random.insideUnitSphere * 4f;
        }

        void LateUpdate()
        {
            var h = Holder;
            if (h != PlayerRole.None)
            {
                var holder = PlayerController.FindByRole(h);
                if (holder != null)
                {
                    transform.SetPositionAndRotation(holder.CarryPointFor(transform.position), holder.transform.rotation);
                    if (rb.isKinematic) rb.position = transform.position;
                }
                return;
            }
            if (State != null && State.HasAuthority)
            {
                // 붙음 상태를 규칙과 맞춘다: 방장이 바뀌었거나(늦게 권한 받음) 구역 리셋으로 발판이 숨으면 풀린다
                // 붙인 직후 잠깐은 발판 켜짐이 상태에 반영되기를 기다린다
                bool should = Stuck || (stuck && Time.time - stuckAt < 0.5f);
                if (should != stuck) { stuck = should; if (stuck) stuckAt = Time.time; ApplyPhysics(); }
            }
            if (stuck) return;
            if (State != null && State.HasAuthority && startPos.y - transform.position.y > resetFallDistance)
            {
                rb.linearVelocity = rb.angularVelocity = Vector3.zero;
                rb.position = startPos;
                rb.rotation = startRot;
                transform.SetPositionAndRotation(startPos, startRot);
            }
        }

        // 이 속도(m/초)보다 느리게 닿으면 발판을 드러내지 않는다.
        // 놓여 있던 돌이 숨는 발판(트리거)과 겹쳐 다시 드러내는 것을 막는다. 던지기·밀기만 인정
        const float MinRevealSpeed = 1.5f;

        void OnCollisionEnter(Collision collision) => TryReveal(collision.collider, collision.relativeVelocity.magnitude);

        // 숨겨진 발판이 통과형(트리거)일 때
        void OnTriggerEnter(Collider other) => TryReveal(other, rb != null ? rb.linearVelocity.magnitude : 0f);

        void TryReveal(Collider other, float speed)
        {
            if (Holder != PlayerRole.None || State == null || !State.HasAuthority || stuck) return;
            if (speed < MinRevealSpeed) return;
            GameAudio.PlayAtEvery(this, 0.4f, "sfx_s1_stone_hit", transform.position, 0.9f);
            var platform = other.GetComponentInParent<RevealablePlatform>();
            if (platform != null) platform.Reveal(lastHolder);
            // KJ 2026-12-03: 돌은 어떤 발판에도 붙지 않는다 (돌이 박히는 발판도 드러나기만 하고 돌은 튕겨 나감)
            if (StickToPlatforms)
            {
                var sticky = StoneStickPlatform.Of(other);
                if (sticky != null) StickTo(sticky, other);
            }
        }

        // 돌이 '돌이 박히는 발판'에 붙는 기능. 꺼 두면 그 발판도 숨겨진 발판처럼 드러나기만 한다
        const bool StickToPlatforms = false;

        // 권한 PC: 맞은 자리에 붙인다. 물리를 멈추고 위치는 NetworkTransform으로 다른 PC에 전달된다
        void StickTo(StoneStickPlatform sticky, Collider hit)
        {
            Vector3 p = sticky.SnapPoint(hit, transform.position, radius);
            rb.linearVelocity = rb.angularVelocity = Vector3.zero;
            stuck = true;
            stuckAt = Time.time;
            ApplyPhysics();
            rb.position = p;
            transform.position = p;
        }
    }
}
